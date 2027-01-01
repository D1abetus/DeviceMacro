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
    [LibraryImport("iphlpapi.dll")]
    private static partial uint SendARP(uint to, uint from, [Out] byte[] mac, ref uint length);
    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid what, nint outer, uint context, in Guid seenAs, out nint made);

    [StructLayout(LayoutKind.Sequential)]
    struct WlanWish { public int Mode; public char* Profile; public nint Ssid, Bssids; public int BssType; public uint Flags; }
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

        static void Check(uint error)
        {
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
        public readonly ManualResetEventSlim Came = new();
        public volatile uint Reason;
        public bool IsFor(Guid c, string p) => c == card && p == profile;
        public void Dispose() => Came.Dispose();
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
    readonly record struct Near(string Name, string Address);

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
            foreach (nint device in Members(things.Keep(Get(finding, 8)), things)) found.Add(new(Words(device, 7).Trim(), AddressOf(Words(device, 6))));
        }
        return found;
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
