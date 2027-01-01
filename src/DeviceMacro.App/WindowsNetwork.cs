using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using DeviceMacro.Core;
using NAudio.CoreAudioApi;
using static DeviceMacro.App.WindowsText;

// Everything here is only called on Windows.
#pragma warning disable CA1416

namespace DeviceMacro.App;

/// <summary>
/// Wi-Fi and Bluetooth through Windows. Like in <see cref="WindowsText"/>, the functions of Windows.Devices and Windows.Networking are called by their place.
/// The name of the Wi-Fi network in use is asked from Windows.Networking, because asking it from wlanapi.dll needs the person's location.
/// </summary>
sealed unsafe partial class WindowsNetwork : INetworkControl
{
    [LibraryImport("wlanapi.dll")]
    private static partial uint WlanOpenHandle(uint version, nint reserved, out uint negotiated, out nint client);
    [LibraryImport("wlanapi.dll")]
    private static partial uint WlanCloseHandle(nint client, nint reserved);
    [LibraryImport("wlanapi.dll")]
    private static partial uint WlanEnumInterfaces(nint client, nint reserved, out nint list);
    [LibraryImport("wlanapi.dll")]
    private static partial uint WlanQueryInterface(nint client, in Guid card, uint what, nint reserved, out uint size, out nint data, nint kind);
    [LibraryImport("wlanapi.dll")]
    private static partial uint WlanGetProfileList(nint client, in Guid card, nint reserved, out nint list);
    [LibraryImport("wlanapi.dll")]
    private static partial uint WlanConnect(nint client, in Guid card, in WlanWish wish, nint reserved);
    [LibraryImport("wlanapi.dll")]
    private static partial uint WlanRegisterNotification(nint client, uint source, int ignoreDuplicate, delegate* unmanaged<WlanNews*, nint, void> told, nint context, nint reserved, nint previous);
    [LibraryImport("wlanapi.dll")]
    private static partial uint WlanReasonCodeToString(uint reason, uint size, char* text, nint reserved);
    [LibraryImport("wlanapi.dll")]
    private static partial void WlanFreeMemory(nint memory);
    [LibraryImport("wlanapi.dll")]
    private static partial uint WlanScan(nint client, in Guid card, nint ssid, nint data, nint reserved);
    [LibraryImport("wlanapi.dll")]
    private static partial uint WlanGetAvailableNetworkList(nint client, in Guid card, uint flags, nint reserved, out nint list);
    [LibraryImport("wlanapi.dll")]
    private static partial uint WlanGetNetworkBssList(nint client, in Guid card, nint ssid, int kind, int secure, nint reserved, out nint list);
    [LibraryImport("ws2_32.dll")]
    private static partial int WSAStartup(ushort version, byte* data);
    [LibraryImport("ws2_32.dll")]
    private static partial int WSALookupServiceBeginW(ServiceQuery* query, uint flags, out nint lookup);
    [LibraryImport("ws2_32.dll")]
    private static partial int WSALookupServiceEnd(nint lookup);
    [LibraryImport("iphlpapi.dll")]
    private static partial uint SendARP(uint to, uint from, [Out] byte[] mac, ref uint length);
    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid what, nint outer, uint context, in Guid seenAs, out nint made);

    [StructLayout(LayoutKind.Sequential)]
    struct WlanWish { public int Mode; public char* Profile; public nint Ssid, Bssids; public int BssType; public uint Flags; }
    /// <summary>WSAQUERYSETW.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct ServiceQuery { public uint Size; public nint Name; public Guid* Class; public nint Version, Comment; public uint Space; public nint Provider; public char* Context; public uint Protocols; public nint ProtocolList, Query; public uint Addresses; public nint AddressList; public uint Output; public nint Blob; }
    [StructLayout(LayoutKind.Sequential)]
    struct WlanNews { public uint Source, Code; public Guid Card; public uint Size; public byte* Data; }

    static readonly Guid RadioStatics = new("5fb6a12e-67cb-46ae-aae9-65919f86eff4"), ClassicStatics = new("c29e8e2f-4e14-4477-aa1b-b8b47e5b7ece"), LowEnergyStatics = new("5f12c06b-3bac-43e8-ad16-563271bd41c2"),
        DeviceStatics = new("c17f100e-3a46-4a78-8013-769dc9b97390"), ConnectionStatics = new("5074f851-950d-4165-9c15-365619481eea"), Connection2 = new("e2045145-4c9f-400c-9150-7ec7d6e2888a"),
        AudioDevicesClass = new("bcde0395-e52f-467c-8e3d-c4579291692e"), AudioDevices = new("a95664d2-9614-4f35-a746-de8db63617e6"), Topology = new("2a07407e-6497-4a18-9787-32f79bd0d98f"),
        KsControl = new("28f54685-06fd-11d2-b27a-00a0c9223196"), BluetoothAudio = new("7fa06c40-b8f6-4c7e-8556-e8c33a12e54d");

    static string NameOf(Wireless what) => what == Wireless.Wifi ? "Wi-Fi" : "Bluetooth";
    static bool Same(string a, string b) => a.Equals(b.Trim(), StringComparison.OrdinalIgnoreCase);

    // --- on and off --------------------------------------------------------------------

    public Task Switch(Wireless what, Turn turn, CancellationToken stop) => Task.Run(() =>
    {
        const uint allowed = 1, on = 1, off = 2, disabled = 3;
        uint kind = what == Wireless.Wifi ? 1u : 3u;
        Ready();
        using var things = new Things();
        nint statics = things.Keep(Factory("Windows.Devices.Radios.Radio", RadioStatics));
        void Allowed(nint asking)
        {
            things.Keep(asking);
            Finish(asking, things, stop);
            if (Number(asking, 8) != allowed) throw new InvalidOperationException($"Windows does not let DeviceMacro turn {NameOf(what)} on or off. Allow it in the settings of Windows, in Privacy & security > Radios.");
        }
        Allowed(Get(statics, 9));
        nint finding = things.Keep(Get(statics, 6));
        Finish(finding, things, stop);
        var radios = Members(things.Keep(Get(finding, 8)), things).Where(r => Number(r, 11) == kind).ToList();
        if (radios.Count == 0) throw new InvalidOperationException($"This computer has no {NameOf(what)}.");
        uint to = turn == Turn.On || turn == Turn.Toggle && radios.All(r => Number(r, 9) != on) ? on : off;
        foreach (nint radio in radios)
        {
            uint now = Number(radio, 9);
            if (now == to) continue;
            if (now == disabled)
            {
                if (to == off) continue;
                throw new InvalidOperationException($"{NameOf(what)} can't be turned on. It has been turned off with a switch of the computer or by its administrator.");
            }
            nint setting;
            Try(((delegate* unmanaged<nint, uint, nint*, int>)Function(radio, 6))(radio, to, &setting));
            Allowed(setting);
        }
    }, stop);

    // --- both --------------------------------------------------------------------------

    public Task<IReadOnlyList<string>> Known(Wireless what, CancellationToken stop) => Task.Run(() =>
    {
        IEnumerable<string> names;
        if (what == Wireless.Bluetooth) names = Paired(stop).Select(d => d.Name);
        else
        {
            using var wifi = new Wlan();
            names = [.. wifi.Cards().SelectMany(c => wifi.Saved(c.Id))];
        }
        return (IReadOnlyList<string>)[.. names.Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
    }, stop);

    public Task<bool> IsConnected(Wireless what, string name, CancellationToken stop) => Task.Run(() =>
    {
        var now = what == Wireless.Bluetooth ? Bluetooth(true, stop).Select(d => d.Name) : Networks();
        return string.IsNullOrWhiteSpace(name) ? now.Any() : now.Any(n => Same(n, name));
    }, stop);

    public Task<string?> Connect(Wireless what, string name, CancellationToken stop) => Task.Run(() => what == Wireless.Wifi ? ConnectWifi(name.Trim(), stop) : ConnectBluetooth(name.Trim(), stop), stop);

    // --- Wi-Fi -------------------------------------------------------------------------

    /// <summary>The names of the Wi-Fi networks that are in use now. One can have two: its own, and the one that Windows has saved it with.</summary>
    static List<string> Networks()
    {
        const uint none = 0;
        Ready();
        using var things = new Things();
        nint statics = things.Keep(Factory("Windows.Networking.Connectivity.NetworkInformation", ConnectionStatics));
        List<string> names = [];
        foreach (nint connection in Members(things.Keep(Get(statics, 6)), things))
        {
            nint more = As(connection, Connection2, things);
            byte wifi;
            Try(((delegate* unmanaged<nint, byte*, int>)Function(more, 7))(more, &wifi));
            if (wifi == 0 || Number(connection, 7) == none) continue;
            names.Add(Words(connection, 6));
            // Windows can refuse this one, and the other name is nearly always the same.
            try { if (things.Keep(Get(more, 9)) is var details and not 0) names.Add(Words(details, 6)); }
            catch (Exception e) when (e is COMException or UnauthorizedAccessException) { }
        }
        return names;
    }

    readonly record struct Card(Guid Id, int State)
    {
        public bool Ready => State != 0;
        public bool Connected => State == 1;
    }

    /// <summary>A connection to the Wi-Fi service of Windows.</summary>
    sealed class Wlan : IDisposable
    {
        readonly nint _client;

        public Wlan()
        {
            // Windows Server does not have the library, and the service does not run on a computer without Wi-Fi.
            try { if (WlanOpenHandle(2, 0, out _, out _client) == 0) return; }
            catch (DllNotFoundException) { }
            throw new InvalidOperationException("This computer has no Wi-Fi.");
        }

        public void Dispose() => WlanCloseHandle(_client, 0);

        public List<Card> Cards()
        {
            const int first = 8, size = 532, state = 528;
            Check(WlanEnumInterfaces(_client, 0, out nint list));
            try { return [.. Enumerable.Range(0, Marshal.ReadInt32(list)).Select(i => list + first + i * size).Select(c => new Card(Marshal.PtrToStructure<Guid>(c), Marshal.ReadInt32(c, state)))]; }
            finally { WlanFreeMemory(list); }
        }

        public List<string> Saved(Guid card)
        {
            const int first = 8, size = 516;
            Check(WlanGetProfileList(_client, in card, 0, out nint list));
            try { return [.. Enumerable.Range(0, Marshal.ReadInt32(list)).Select(i => Marshal.PtrToStringUni(list + first + i * size) ?? "")]; }
            finally { WlanFreeMemory(list); }
        }

        /// <summary>In dBm. Null when the card does not tell. Unlike the name of the network, Windows gives this without the person's location.</summary>
        public int? Strength(Guid card)
        {
            const uint strength = 0x10000102;
            if (WlanQueryInterface(_client, in card, strength, 0, out uint size, out nint data, 0) != 0) return null;
            try { return size >= 4 ? Marshal.ReadInt32(data) : null; }
            finally { WlanFreeMemory(data); }
        }

        /// <summary>Looks for networks again, and waits until that is done.</summary>
        public void Scan(Guid card, CancellationToken stop)
        {
            const uint fromWindows = 8;
            // Every driver must be ready in 4 seconds.
            const int longest = 4000;
            using var outcome = new Outcome(card, "");
            var handle = GCHandle.Alloc(outcome);
            try
            {
                Check(WlanRegisterNotification(_client, fromWindows, 1, &Scanned, GCHandle.ToIntPtr(handle), 0, 0));
                uint error = WlanScan(_client, in card, 0, 0, 0);
                if (error == Denied) Check(error);
                // Another program can be scanning already, so what Windows has is used after the same wait.
                outcome.Came.Wait(longest, stop);
            }
            finally
            {
                WlanRegisterNotification(_client, 0, 1, null, 0, 0, 0);
                handle.Free();
            }
        }

        /// <summary>What Windows found in its last scan. A network can be there twice, with and without what is saved of it.</summary>
        public List<Nearby> Around(Guid card)
        {
            const int first = 8, size = 628, ssid = 512, signal = 604, secure = 608, login = 612, flags = 620, saved = 2;
            const int bssSize = 360, mac = 40, strength = 56;
            Dictionary<string, (string Mac, int Strength)> strongest = [];
            Check(WlanGetNetworkBssList(_client, in card, 0, 3, 0, 0, out nint points));
            try
            {
                for (int i = 0, n = Marshal.ReadInt32(points, 4); i < n; i++)
                {
                    nint p = points + first + i * bssSize;
                    int dBm = Marshal.ReadInt32(p, strength);
                    string name = NameAt(p);
                    if (!strongest.TryGetValue(name, out var best) || dBm > best.Strength) strongest[name] = (WakeOnLan.Text(new(new ReadOnlySpan<byte>((void*)(p + mac), 6).ToArray())), dBm);
                }
            }
            finally { WlanFreeMemory(points); }
            List<Nearby> found = [];
            Check(WlanGetAvailableNetworkList(_client, in card, 0, 0, out nint list));
            try
            {
                for (int i = 0, n = Marshal.ReadInt32(list); i < n; i++)
                {
                    nint p = list + first + i * size;
                    string name = NameAt(p + ssid);
                    found.Add(new(name, (Marshal.ReadInt32(p, flags) & saved) != 0, strongest.TryGetValue(name, out var best) ? best.Mac : "", Math.Clamp(Marshal.ReadInt32(p, signal), 0, 100),
                        SecurityOf(Marshal.ReadInt32(p, login), Marshal.ReadInt32(p, secure) != 0)));
                }
            }
            finally { WlanFreeMemory(list); }
            return found;
        }

        /// <summary>A name is up to 32 bytes, after their number.</summary>
        static string NameAt(nint ssid) => System.Text.Encoding.UTF8.GetString(new ReadOnlySpan<byte>((void*)(ssid + 4), Math.Clamp(Marshal.ReadInt32(ssid), 0, 32))).TrimEnd('\0');

        const uint Denied = 5;

        static void Check(uint error)
        {
            if (error == Denied) throw new InvalidOperationException("Windows does not let DeviceMacro look for Wi-Fi networks. In the settings of Windows, in Privacy & security > Location, turn on Location services and let desktop apps access your location. Then try again.");
            if (error != 0) throw new InvalidOperationException($"Windows did not tell about Wi-Fi: {Marshal.GetPInvokeErrorMessage((int)error)}");
        }

        /// <summary>Connects with what Windows has saved of the network, and waits for how it went. Null when it is connected.</summary>
        public string? Connect(Guid card, string profile, CancellationToken stop)
        {
            const uint fromWindows = 8;
            const int anyKind = 3, longest = 20_000;
            using var outcome = new Outcome(card, profile);
            var handle = GCHandle.Alloc(outcome);
            try
            {
                Check(WlanRegisterNotification(_client, fromWindows, 1, &Told, GCHandle.ToIntPtr(handle), 0, 0));
                fixed (char* name = profile)
                {
                    uint error = WlanConnect(_client, in card, new WlanWish { Profile = name, BssType = anyKind }, 0);
                    if (error != 0) return $"Wi-Fi did not begin to connect to {profile}: {Marshal.GetPInvokeErrorMessage((int)error)}";
                }
                if (!outcome.Came.Wait(longest, stop)) return outcome.Reason == 0 ? $"{profile} did not answer." : $"Wi-Fi did not connect to {profile}: {Reason(outcome.Reason)}";
                return outcome.Reason == 0 ? null : $"Wi-Fi did not connect to {profile}: {Reason(outcome.Reason)}";
            }
            finally
            {
                // Windows waits for a call that is going on, so nothing comes after this.
                WlanRegisterNotification(_client, 0, 1, null, 0, 0, 0);
                handle.Free();
            }
        }

        static string Reason(uint reason)
        {
            char* text = stackalloc char[512];
            return WlanReasonCodeToString(reason, 512, text, 0) == 0 ? new string(text) : $"code {reason}";
        }
    }

    sealed class Outcome(Guid card, string profile) : IDisposable
    {
        public bool IsFor(Guid c) => c == card;
        public readonly ManualResetEventSlim Came = new();
        public volatile uint Reason;
        public bool IsFor(Guid c, string p) => c == card && p == profile;
        public void Dispose() => Came.Dispose();
    }

    [UnmanagedCallersOnly]
    static void Scanned(WlanNews* news, nint context)
    {
        const uint done = 7, failed = 8;
        if (news->Code is done or failed && GCHandle.FromIntPtr(context).Target is Outcome outcome && outcome.IsFor(news->Card)) outcome.Came.Set();
    }

    [UnmanagedCallersOnly]
    static void Told(WlanNews* news, nint context)
    {
        const uint done = 10, failed = 11;
        const int name = 4, reason = 560;
        if (news->Code is not (done or failed) || news->Data == null || news->Size < reason + 4 || GCHandle.FromIntPtr(context).Target is not Outcome outcome) return;
        if (outcome.Came.IsSet || !outcome.IsFor(news->Card, new string((char*)(news->Data + name)))) return;
        uint why = *(uint*)(news->Data + reason);
        // Windows can try again after a failed try, and tells at the end how it all went.
        if (news->Code == done || why != 0) outcome.Reason = why;
        if (news->Code == done) outcome.Came.Set();
    }

    /// <param name="login">DOT11_AUTH_ALGORITHM.</param>
    internal static WifiSecurity? SecurityOf(int login, bool secure) => login switch
    {
        1 => secure ? WifiSecurity.Wep : WifiSecurity.Open,
        2 => WifiSecurity.Wep,
        3 or 4 or 5 => WifiSecurity.Wpa,
        6 or 7 => WifiSecurity.Wpa2,
        8 or 9 or 11 => WifiSecurity.Wpa3,
        10 => WifiSecurity.Open, // Encrypted, but without a password.
        _ => null
    };

    /// <summary>One of each name: the strongest, which is known when any of them is.</summary>
    internal static List<Nearby> OneOfEach(IEnumerable<Nearby> found) => [.. found.Where(n => n.Name.Length > 0).GroupBy(n => n.Name)
        .Select(g => g.MaxBy(n => n.Signal)! with { Known = g.Any(n => n.Known), Address = g.Select(n => n.Address).FirstOrDefault(a => a.Length > 0) ?? "" })
        .OrderByDescending(n => n.Signal).ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase)];

    static List<Nearby> ScanWifi(bool again, CancellationToken stop)
    {
        using var wifi = new Wlan();
        var cards = wifi.Cards();
        if (cards.Count == 0) throw new InvalidOperationException("This computer has no Wi-Fi.");
        List<Nearby> found = [];
        // With Wi-Fi off, Windows could still tell what was near before.
        foreach (var card in cards.Where(c => c.Ready))
        {
            if (again) wifi.Scan(card.Id, stop);
            found.AddRange(wifi.Around(card.Id));
        }
        return OneOfEach(found);
    }

    public Task<IReadOnlyList<Nearby>> Scan(Wireless what, bool again, CancellationToken stop) => Task.Run(() => (IReadOnlyList<Nearby>)(what == Wireless.Wifi ? ScanWifi(again, stop) : ScanBluetooth(stop)), stop);

    public Task<Nearby?> Find(Wireless what, string name, bool again, CancellationToken stop) => Task.Run(() =>
    {
        bool Fits(Nearby n) => name.Length == 0 ? n.Known : Same(n.Name, name);
        if (what == Wireless.Wifi) return ScanWifi(again, stop).FirstOrDefault(Fits);
        // A device that is connected or paired is found without the long scan.
        if (Bluetooth(true, stop).FirstOrDefault(d => name.Length == 0 || Same(d.Name, name)) is { Name: not null } connected) return new(connected.Name, true, Dashes(connected.Address));
        foreach (var d in Paired(stop).Where(d => d.Classic && (name.Length == 0 || Same(d.Name, name))))
            if (Answers(d.Address, stop)) return new(d.Name, true, Dashes(d.Address));
        return name.Length == 0 ? null : ScanAir(stop).FirstOrDefault(Fits);
    }, stop);

    public int WifiSignal()
    {
        Wlan wifi;
        try { wifi = new Wlan(); }
        catch (InvalidOperationException) { return 0; } // No Wi-Fi is no signal.
        using (wifi)
        {
            var used = wifi.Cards().Where(c => c.Connected).ToList();
            if (used.Count == 0) return 0;
            return used.Max(c => wifi.Strength(c.Id) is { } dBm ? (int?)NetworkSteps.Percent(dBm) : null) ?? throw new InvalidOperationException("The Wi-Fi of this computer does not tell how strong its signal is.");
        }
    }

    static string? ConnectWifi(string name, CancellationToken stop)
    {
        if (Networks().Any(n => Same(n, name))) return null;
        using var wifi = new Wlan();
        var cards = wifi.Cards();
        if (cards.Count == 0) throw new InvalidOperationException("This computer has no Wi-Fi.");
        foreach (var card in cards)
        {
            if (wifi.Saved(card.Id).FirstOrDefault(n => Same(n, name)) is not { } profile) continue;
            if (!card.Ready) return "Wi-Fi is off.";
            if (wifi.Connect(card.Id, profile, stop) is { } why) return why;
            // The next steps can use the network only when it has given an address.
            const int longest = 15_000, look = 200;
            for (int waited = 0; waited < longest; waited += look)
            {
                if (Networks().Any(n => Same(n, name))) return null;
                if (stop.WaitHandle.WaitOne(look)) stop.ThrowIfCancellationRequested();
            }
            return $"{profile} did not give this computer an address.";
        }
        throw new InvalidOperationException($"Windows has not saved a Wi-Fi network called {name}. Connect to it once in Windows first.");
    }

    // --- Bluetooth ---------------------------------------------------------------------

    /// <param name="Address">12 letters and numbers, or empty.</param>
    /// <param name="Classic">Not a low energy device.</param>
    readonly record struct Near(string Name, string Address, bool Classic);

    static List<Near> Paired(CancellationToken stop) => Bluetooth(false, stop);

    /// <summary>The devices that are paired, or those that are connected now. Nothing is searched for over the air.</summary>
    static List<Near> Bluetooth(bool connected, CancellationToken stop)
    {
        Ready();
        using var things = new Things();
        nint all = things.Keep(Factory("Windows.Devices.Enumeration.DeviceInformation", DeviceStatics));
        List<Near> found = [];
        // Most mice, keyboards and pens are of the other kind.
        foreach (var (kind, id) in new[] { ("Windows.Devices.Bluetooth.BluetoothDevice", ClassicStatics), ("Windows.Devices.Bluetooth.BluetoothLEDevice", LowEnergyStatics) })
        {
            nint statics = things.Keep(Factory(kind, id)), filter, finding;
            if (connected) Try(((delegate* unmanaged<nint, int, nint*, int>)Function(statics, 7))(statics, 1, &filter));
            else Try(((delegate* unmanaged<nint, byte, nint*, int>)Function(statics, 6))(statics, 1, &filter));
            try { Try(((delegate* unmanaged<nint, nint, nint*, int>)Function(all, 10))(all, filter, &finding)); }
            finally { Drop(filter); }
            things.Keep(finding);
            Finish(finding, things, stop);
            foreach (nint device in Members(things.Keep(Get(finding, 8)), things)) found.Add(new(Words(device, 7).Trim(), AddressOf(Words(device, 6)), id == ClassicStatics));
        }
        return found;
    }

    static string Dashes(string address) => WakeOnLan.Read(address) is { } mac ? WakeOnLan.Text(mac) : "";

    /// <summary>The devices near the computer that are not paired. Asking for those makes Windows look for them over the air.</summary>
    static List<Nearby> ScanAir(CancellationToken stop)
    {
        Ready();
        using var things = new Things();
        nint all = things.Keep(Factory("Windows.Devices.Enumeration.DeviceInformation", DeviceStatics));
        List<nint> both = [];
        foreach (var (kind, id) in new[] { ("Windows.Devices.Bluetooth.BluetoothDevice", ClassicStatics), ("Windows.Devices.Bluetooth.BluetoothLEDevice", LowEnergyStatics) })
        {
            nint statics = things.Keep(Factory(kind, id)), filter, finding;
            Try(((delegate* unmanaged<nint, byte, nint*, int>)Function(statics, 6))(statics, 0, &filter));
            try { Try(((delegate* unmanaged<nint, nint, nint*, int>)Function(all, 10))(all, filter, &finding)); }
            finally { Drop(filter); }
            both.Add(things.Keep(finding));
        }
        List<Nearby> found = [];
        // Both look at the same time, which takes about half a minute.
        foreach (nint finding in both)
        {
            Finish(finding, things, stop);
            foreach (nint device in Members(things.Keep(Get(finding, 8)), things)) found.Add(new(Words(device, 7).Trim(), false, Dashes(AddressOf(Words(device, 6)))));
        }
        return found;
    }

    static List<Nearby> ScanBluetooth(CancellationToken stop)
    {
        var connected = Bluetooth(true, stop);
        var found = ScanAir(stop);
        foreach (var d in connected.Concat(Paired(stop).Where(d => d.Classic && !connected.Contains(d) && Answers(d.Address, stop)))) found.Insert(0, new(d.Name, true, Dashes(d.Address)));
        // Two devices can have the same name, and one device can be of both kinds.
        return [.. found.Where(n => n.Name.Length > 0).DistinctBy(n => (n.Name, n.Address)).OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Whether a paired device that is not connected is near. It is asked for its services, which it tells also when it is not set to be found. One that is away takes about 5 seconds.</summary>
    internal static bool Answers(string address, CancellationToken stop)
    {
        const uint bluetooth = 16, askAgain = 0x1000, names = 0x10;
        stop.ThrowIfCancellationRequested();
        if (WakeOnLan.Read(address) is not { } mac) return false;
        byte* data = stackalloc byte[512];
        if (WSAStartup(0x202, data) != 0) return false;
        // Every service has this one below it.
        Guid any = new("00000100-0000-1000-8000-00805f9b34fb");
        fixed (char* device = $"({WakeOnLan.Text(mac).Replace('-', ':')})")
        {
            var query = new ServiceQuery { Size = (uint)sizeof(ServiceQuery), Class = &any, Space = bluetooth, Context = device };
            if (WSALookupServiceBeginW(&query, askAgain | names, out nint lookup) != 0) return false;
            WSALookupServiceEnd(lookup);
            return true;
        }
    }

    /// <summary>The address at the end of an id, such as Bluetooth#Bluetooth00:11:22:33:44:55-66:77:88:99:aa:bb.</summary>
    internal static string AddressOf(string id) => WakeOnLan.Read(id[(id.LastIndexOf('-') + 1)..]) is { } address ? address.ToString() : "";

    static string? ConnectBluetooth(string name, CancellationToken stop)
    {
        if (Bluetooth(true, stop).Any(d => Same(d.Name, name))) return null;
        var devices = Paired(stop).Where(d => Same(d.Name, name)).ToList();
        if (devices.Count == 0) throw new InvalidOperationException($"No Bluetooth device called {name} is paired with this computer. Pair it once in Windows first.");
        if (!AskAudio(devices)) return $"{name} is not connected. Windows lets programs connect only headphones, speakers and other sound devices. Others connect by themselves when they are turned on.";
        const int longest = 10_000, look = 250;
        for (int waited = 0; waited < longest; waited += look)
        {
            if (stop.WaitHandle.WaitOne(look)) stop.ThrowIfCancellationRequested();
            if (Bluetooth(true, stop).Any(d => Same(d.Name, name))) return null;
        }
        return $"{name} did not answer. Check that it is on, near and not connected to another device, and that Bluetooth is on.";
    }

    /// <summary>Asks the Bluetooth sound driver to connect, as the Connect button of Windows does. False when none of the devices is for sound.</summary>
    static bool AskAudio(List<Near> devices)
    {
        const int render = 0, allStates = 15;
        Ready();
        using var things = new Things();
        using var names = new MMDeviceEnumerator();
        Try(CoCreateInstance(AudioDevicesClass, 0, 1, AudioDevices, out nint audio));
        things.Keep(audio);
        nint list;
        Try(((delegate* unmanaged<nint, int, uint, nint*, int>)Function(audio, 3))(audio, render, allStates, &list));
        things.Keep(list);
        HashSet<string> drivers = new(StringComparer.OrdinalIgnoreCase);
        uint count = Number(list, 3);
        for (uint i = 0; i < count; i++)
        {
            nint output;
            if (((delegate* unmanaged<nint, uint, nint*, int>)Function(list, 4))(list, i, &output) < 0) continue;
            things.Keep(output);
            if (DriverOf(output, things) is not { } id || !id.StartsWith(@"{2}.\\?\bth", StringComparison.OrdinalIgnoreCase)) continue;
            string name = NameOfOutput(names, output);
            if (devices.Any(d => d.Address.Length > 0 && id.Contains(d.Address, StringComparison.OrdinalIgnoreCase) || name.StartsWith(d.Name, StringComparison.OrdinalIgnoreCase))) drivers.Add(id);
        }
        // The set of properties, the one that connects (0), and that it is read (1).
        byte* wish = stackalloc byte[24];
        *(Guid*)wish = BluetoothAudio;
        *(uint*)(wish + 16) = 0;
        *(uint*)(wish + 20) = 1;
        foreach (string id in drivers)
        {
            nint driver, control;
            fixed (char* text = id)
                if (((delegate* unmanaged<nint, char*, nint*, int>)Function(audio, 5))(audio, text, &driver) < 0) continue;
            things.Keep(driver);
            if (Activate(driver, KsControl, &control) < 0) continue;
            things.Keep(control);
            uint returned;
            int result = ((delegate* unmanaged<nint, byte*, uint, void*, uint, uint*, int>)Function(control, 3))(control, wish, 24, null, 0, &returned);
            if (result < 0) Log.Write($"A Bluetooth sound device could not be asked to connect: {result:X8}");
        }
        return drivers.Count > 0;
    }

    static int Activate(nint device, in Guid what, nint* made)
    {
        fixed (Guid* id = &what) return ((delegate* unmanaged<nint, Guid*, uint, nint, nint*, int>)Function(device, 3))(device, id, 23, 0, made);
    }

    /// <summary>The id of the driver behind a sound output, or null when it has none now.</summary>
    static string? DriverOf(nint output, Things things)
    {
        nint topology, connector;
        char* id;
        if (Activate(output, Topology, &topology) < 0) return null;
        things.Keep(topology);
        if (((delegate* unmanaged<nint, uint, nint*, int>)Function(topology, 4))(topology, 0, &connector) < 0) return null;
        things.Keep(connector);
        if (((delegate* unmanaged<nint, char**, int>)Function(connector, 10))(connector, &id) < 0 || id == null) return null;
        try { return new string(id); }
        finally { Marshal.FreeCoTaskMem((nint)id); }
    }

    static string NameOfOutput(MMDeviceEnumerator all, nint output)
    {
        char* id;
        if (((delegate* unmanaged<nint, char**, int>)Function(output, 5))(output, &id) < 0) return "";
        try
        {
            using var device = all.GetDevice(new string(id));
            return device.DeviceFriendlyName;
        }
        catch (COMException) { return ""; }
        finally { Marshal.FreeCoTaskMem((nint)id); }
    }
}

// A part without "unsafe", where waiting is allowed.
sealed partial class WindowsNetwork
{
    // --- other computers ---------------------------------------------------------------

    public Task Wake(PhysicalAddress mac, CancellationToken stop) => WakeOnLan.Send(mac, stop);

    public async Task<PhysicalAddress?> FindMac(string host, CancellationToken stop)
    {
        IPAddress[] addresses;
        try { addresses = await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, stop); }
        catch (SocketException) { return null; }
        return await Task.Run(() => addresses.Select(Ask).FirstOrDefault(m => m != null), stop);

        static PhysicalAddress? Ask(IPAddress address)
        {
            var mac = new byte[6];
            uint length = 6;
            return SendARP(BitConverter.ToUInt32(address.GetAddressBytes()), 0, mac, ref length) == 0 && length == 6 && mac.Any(b => b != 0) ? new(mac) : null;
        }
    }
}
