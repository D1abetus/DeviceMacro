using System.Runtime.InteropServices;
using DeviceMacro.Core;
using HidSharp;

namespace DeviceMacro.App;

/// <summary>Finds the game controllers of the person: PlayStation, Switch Pro, 8BitDo and Logitech ones by their own reports, and all others through XInput, which Windows has for Xbox controllers.</summary>
public sealed partial class ControllerFinder : IBoxFinder
{
    readonly Seen _described = new();

    /// <summary>A Steam Controller, which can be behind a receiver, or a PlayStation or Switch Pro one, and the parts of it that may be the right one.</summary>
    sealed record Found(string Key, ControllerKind Kind, IReadOnlyList<HidDevice> Parts);

    readonly Lock _lock = new();
    /// <summary>The receivers whose controller is used now, so that it is not disturbed by asking whether it is on.</summary>
    readonly HashSet<string> _used = [];
    readonly Dictionary<string, string> _addresses = [];

    public IReadOnlyList<Unit> Units()
    {
        if (!OperatingSystem.IsWindows()) return [];
        // A receiver is there also without its controller.
        var units = SteamControllers().Where(IsOn).Select(f => new Unit(f.Key, Controllers.TitleOf(f.Kind))).ToList();
        // Not while our own controller is being plugged in, because it can't be told from a real one before that is done.
        lock (OwnController.Gate)
        {
            var others = Others().ToLookup(f => f.Parts.Any(CanOpen));
            units.AddRange(others[true].Select(f => new Unit(f.Key, Controllers.TitleOf(f.Kind))));
            // Steam and other programs show other controllers also as Xbox ones, and those would do everything twice.
            if (units.Count == 0) units.AddRange(Slots().Where(s => s != OwnController.Slot).Select(s => new Unit($"@xbox {s}", Controllers.TitleOf(ControllerKind.Xbox))));
            // These are held by another program, which often shows them as Xbox ones.
            if (units.Count == 0) units.AddRange(others[false].Select(f => new Unit(f.Key, Controllers.TitleOf(f.Kind))));
        }
        return units;
    }

    /// <summary>Tells why there is none.</summary>
    public IBoxLink? Open(out string problem)
    {
        problem = OperatingSystem.IsWindows() && SteamControllers().FirstOrDefault() is { } f ? $"The {Controllers.TitleOf(f.Kind)} is off or asleep. Press its Steam button." : "";
        return null;
    }

    public IBoxLink? Open(string key, out string problem)
    {
        problem = "";
        if (!OperatingSystem.IsWindows()) return null;
        if (SteamControllers().FirstOrDefault(f => f.Key == key) is { } steam) return OpenSteam(steam, ref problem);
        lock (OwnController.Gate)
        {
            if (Others().FirstOrDefault(f => f.Key == key) is { } other)
            {
                foreach (var d in other.Parts)
                    try { if (ReaderOf(d) is var read && d.TryOpen(out HidStream s)) return new HidControllerLink(other.Kind, s, read: read.Down, move: read.Motion); }
                    catch (Exception e) { Log.Once($"Skipped {d.DevicePath}: {e.Message}"); }
                problem = $"The {Controllers.TitleOf(other.Kind)} is there, but it can't be opened. Close other programs that use it, such as DS4Windows.";
                return null;
            }
            return key.StartsWith("@xbox ") && int.Parse(key[6..]) is var slot && slot != OwnController.Slot && TryRead(slot, out _) ? new XboxLink(slot) : null;
        }
    }

    static List<Found> SteamControllers() =>
        [.. DeviceList.Local.GetHidDevices(Controllers.Valve).Where(d => Controllers.KindOf(d.VendorID, d.ProductID) != null).GroupBy(d => Containers.KeyOf(d.DevicePath))
            .Select(g => new Found(g.Key, Controllers.KindOf(Controllers.Valve, g.First().ProductID)!.Value, [.. g])).OrderBy(f => IsReceiver(f.Parts[0].ProductID))];

    List<Found> Others() =>
        [.. DeviceList.Local.GetHidDevices().Where(d => d.VendorID != Controllers.Valve && Controllers.KindOf(d.VendorID, d.ProductID) != null && !HidUsage.IsXbox(d) && !OwnController.IsOwn(d.DevicePath) && IsMain(d))
            .GroupBy(KeyOf).Select(g => new Found(g.Key, Controllers.KindOf(g.First().VendorID, g.First().ProductID)!.Value, [.. g]))];

    /// <summary>The part of a controller that has its buttons.</summary>
    static bool IsMain(HidDevice d) => PadMap.Find(d.VendorID, d.ProductID) == null ? Length(d) >= 10 : HidUsage.Of(d) is { } usage && Sticks.IsStick(usage);

    /// <summary>How the reports of this controller are read when their layout is not fixed.</summary>
    static (Func<byte[], IReadOnlySet<GamepadButton>?>? Down, Func<byte[], PadMotion, PadMotion>? Motion) ReaderOf(HidDevice d)
    {
        if (PadMap.Find(d.VendorID, d.ProductID) is not { } map) return (null, null);
        var reader = new BoxReader(d.GetReportDescriptor());
        return (report => map.Read(reader.Read(report)), (report, before) => map.ReadMotion(reader.Read(report), before));
    }

    static bool CanOpen(HidDevice d)
    {
        try
        {
            if (!d.TryOpen(out HidStream s)) return false;
            s.Dispose();
            return true;
        }
        catch (Exception e)
        {
            Log.Once($"Skipped {d.DevicePath}: {e.Message}");
            return false;
        }
    }

    static int Length(HidDevice d)
    {
        try { return d.GetMaxInputReportLength(); }
        catch (Exception e)
        {
            Log.Once($"Skipped {d.DevicePath}: {e.Message}");
            return 0;
        }
    }

    /// <summary>On the cable a PlayStation controller tells its Bluetooth address, so it is the same one in both ways.</summary>
    string KeyOf(HidDevice d)
    {
        string key = Containers.KeyOf(d.DevicePath);
        if (Unit.IsSure(key) || Controllers.AddressReport(Controllers.KindOf(d.VendorID, d.ProductID)) is not { } report) return key;
        lock (_lock)
            if (_addresses.TryGetValue(d.DevicePath, out string? known)) return known;
        try
        {
            if (d.TryOpen(out HidStream s))
                using (s)
                {
                    var answer = new byte[d.GetMaxFeatureReportLength()];
                    answer[0] = report;
                    s.GetFeature(answer);
                    if (Controllers.ReadAddress(answer) is { } address) key = Containers.Address(address);
                }
        }
        catch (Exception e) { Log.Once($"The address of {d.DevicePath} was not read: {e.Message}"); }
        lock (_lock) return _addresses[d.DevicePath] = key;
    }

    bool IsOn(Found f)
    {
        if (!IsReceiver(f.Parts[0].ProductID)) return true;
        lock (_lock) if (_used.Contains(f.Key)) return true;
        string problem = "";
        using var link = OpenSteam(f, ref problem);
        return link != null;
    }

    /// <summary>A receiver has a place for many controllers. The one that talks is taken.</summary>
    IBoxLink? OpenSteam(Found found, ref string problem)
    {
        var open = new List<HidStream>();
        foreach (var d in found.Parts)
            try
            {
                int most = d.GetMaxInputReportLength();
                if (_described.Add(d.DevicePath)) Log.Device($"Found {d.ProductID:X4}, in {most}, out {d.GetMaxOutputReportLength()}, feature {d.GetMaxFeatureReportLength()}, {d.DevicePath}");
                // The mouse and the keyboard of the controller have short reports, and Windows keeps those to itself.
                if (most >= 40 && d.TryOpen(out HidStream s)) open.Add(s);
            }
            catch (Exception e) { Log.Once($"Skipped {d.DevicePath}: {e.Message}"); }
        if (open.Count == 0)
        {
            problem = $"The {Controllers.TitleOf(found.Kind)} is there, but it can't be opened. Unplug it and plug it back in.";
            return null;
        }
        var talking = Task.WhenAll(open.Select(s => Task.Run(() => Talks(found.Kind, s, IsReceiver(found.Parts[0].ProductID))))).Result;
        var mine = open.Where((_, i) => talking[i]).Take(1).ToList();
        foreach (var s in open.Except(mine)) s.Dispose();
        if (mine.Count == 0)
        {
            problem = $"The {Controllers.TitleOf(found.Kind)} is off or asleep. Press its Steam button.";
            return null;
        }
        lock (_lock) _used.Add(found.Key);
        return new HidControllerLink(found.Kind, mine[0], () => { lock (_lock) _used.Remove(found.Key); });
    }

    static bool IsReceiver(int product) => product is 0x1142 or 0x1304 or 0x1305;

    static bool Talks(ControllerKind kind, HidStream s, bool receiver)
    {
        // On a cable there is only one place, and the controller may be silent until it is touched.
        if (!receiver) return true;
        try
        {
            int length = s.Device.GetMaxFeatureReportLength();
            byte[] ask = Controllers.SteamAsk(kind), answer = new byte[length];
            s.SetFeature([.. ask, .. new byte[Math.Max(0, length - ask.Length)]]);
            answer[0] = ask[0];
            s.GetFeature(answer);
            if (Controllers.SteamAnswer(answer) is { } on) return on;
        }
        catch (Exception e) { Log.Once($"The receiver did not answer: {e.Message}"); }
        // Then what comes from it tells.
        long end = Environment.TickCount64 + 1500;
        while (end - Environment.TickCount64 is > 0 and var left)
            try
            {
                s.ReadTimeout = (int)left;
                if (Controllers.IsHere(kind, s.Read())) return true;
            }
            catch (TimeoutException) { return false; }
            catch (IOException) { return false; }
        return false;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XState { public uint Packet; public ushort Buttons; public byte LeftTrigger, RightTrigger; public short LeftX, LeftY, RightX, RightY; public uint Spare; }

    // Number 100 is XInputGetState with the Xbox button, which the function with a name leaves out.
    [LibraryImport("xinput1_4.dll", EntryPoint = "#100")]
    private static partial uint GetState(uint slot, out XState state);

    internal static bool TryRead(int slot, out XState state)
    {
        try { return GetState((uint)slot, out state) == 0; }
        // Some editions of Windows come without it.
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Once($"XInput is missing: {e.Message}");
            state = default;
            return false;
        }
    }

    internal static List<int> Slots() => [.. Enumerable.Range(0, 4).Where(i => TryRead(i, out _))];
}

/// <summary>Which controller is the one that macros press, so that it never starts macros itself.</summary>
static class OwnController
{
    public static readonly Lock Gate = new();
    static string? _path;
    public static int Slot { get; private set; } = -1;
    public static bool IsOwn(string path) => path == _path;

    static HashSet<string> Paths() => [.. DeviceList.Local.GetHidDevices(Controllers.Sony).Select(d => d.DevicePath)];

    /// <summary>Plugs the controller in and remembers which one came.</summary>
    public static IGamepadLink Plug(GamepadLook look, Func<IGamepadLink> plug)
    {
        lock (Gate)
        {
            (_path, Slot) = (null, -1);
            var paths = Paths();
            var slots = ControllerFinder.Slots();
            var link = plug();
            for (int i = 0; i < 60; i++)
            {
                if (look == GamepadLook.Xbox) Slot = ControllerFinder.Slots().Except(slots).FirstOrDefault(-1);
                else _path = Paths().Except(paths).FirstOrDefault();
                if (Slot >= 0 || _path != null) return new Own(link);
                Thread.Sleep(50);
            }
            link.Dispose();
            throw new InvalidOperationException("Windows did not take the game controller into use.");
        }
    }

    /// <summary>After it is taken out, a real controller can come to its place.</summary>
    sealed class Own(IGamepadLink link) : IGamepadLink
    {
        public void Send(GamepadState state) => link.Send(state);
        public void Dispose()
        {
            lock (Gate)
            {
                try { link.Dispose(); }
                finally { (_path, Slot) = (null, -1); }
            }
        }
    }
}

sealed class HidControllerLink(ControllerKind kind, HidStream stream, Action? closed = null, Func<byte[], IReadOnlySet<GamepadButton>?>? read = null, Func<byte[], PadMotion, PadMotion>? move = null) : IMotionLink
{
    volatile bool _closed;
    readonly HidStream _stream = stream;
    readonly bool _bluetooth = stream.Device.GetMaxInputReportLength() > 64;
    bool IsSteam => kind is ControllerKind.Steam or ControllerKind.Steam2015;
    readonly HashSet<GamepadButton> _seen = [];

    public int Product => (int)kind;
    public event Action<IReadOnlyList<BoxValue>>? Report;
    public event Action<PadMotion>? Moved;
    public event Action? Lost;

    public void Start()
    {
        _stream.ReadTimeout = Timeout.Infinite;
        _stream.WriteTimeout = 1000;
        // On the cable a Switch Pro controller tells nothing before it is asked to talk over USB.
        if (kind == ControllerKind.SwitchPro && !_bluetooth)
        {
            foreach (byte command in new byte[] { 2, 4 }) Write([0x80, command]);
            // Then it is asked for the full report with all buttons, and no rumble.
            Write([1, 0, 0, 1, 0x40, 0x40, 0, 1, 0x40, 0x40, 3, 0x30]);
        }
        new Thread(ReadLoop) { IsBackground = true, Name = "Controller reports" }.Start();
    }

    void ReadLoop()
    {
        IReadOnlySet<GamepadButton>? before = null;
        PadMotion motion = default;
        while (!_closed)
        {
            byte[] report;
            try { report = _stream.Read(); }
            catch (TimeoutException) { continue; }
            catch (Exception e)
            {
                if (_closed) return;
                Log.Write($"Reading the controller stopped: {e.Message}");
                Lost?.Invoke();
                return;
            }
            if (Controllers.IsGoodbye(kind, report))
            {
                Lost?.Invoke();
                return;
            }
            if ((move != null ? move(report, motion) : Controllers.ReadMotion(kind, report, motion)) is var moved && moved != motion)
            {
                motion = moved;
                try { Moved?.Invoke(motion); }
                catch (Exception e) { Log.Write($"Controller stick handling failed: {e}"); }
            }
            // They come up to a thousand times in a second, and mostly only the sticks have moved.
            if ((read != null ? read(report) : Controllers.Read(kind, report, _bluetooth)) is not { } down || before?.SetEquals(down) == true) continue;
            before = down;
            // Each button once. Helps to find one that is in another place than expected.
            if (IsSteam && down.Any(b => !_seen.Contains(b)))
            {
                _seen.UnionWith(down);
                Log.Device($"Steam Controller, {string.Join("+", down)}: {Convert.ToHexString(report.AsSpan(0, Math.Min(16, report.Length)))}");
            }
            try { Report?.Invoke(Controllers.Values(down)); }
            catch (Exception e) { Log.Write($"Controller report handling failed: {e}"); }
        }
    }

    public void Write(byte[] report)
    {
        int length = IsSteam ? _stream.Device.GetMaxFeatureReportLength() : _stream.Device.GetMaxOutputReportLength();
        byte[] whole = [.. report, .. new byte[Math.Max(0, length - report.Length)]];
        if (IsSteam) _stream.SetFeature(whole);
        else _stream.Write(whole);
    }

    public void Dispose()
    {
        _closed = true;
        try { if (kind == ControllerKind.SwitchPro && !_bluetooth) Write([0x80, 5]); }
        catch (Exception) { } // It is unplugged already.
        _stream.Dispose();
        closed?.Invoke();
    }
}

/// <summary>Windows does not tell when an Xbox controller changes, so it is asked a hundred times in a second.</summary>
sealed class XboxLink(int slot) : IMotionLink
{
    volatile bool _closed;

    public int Product => (int)ControllerKind.Xbox;
    public event Action<IReadOnlyList<BoxValue>>? Report;
    public event Action<PadMotion>? Moved;
    public event Action? Lost;

    public void Start() => new Thread(Poll) { IsBackground = true, Name = "Xbox controller" }.Start();

    void Poll()
    {
        IReadOnlySet<GamepadButton> before = new HashSet<GamepadButton>();
        bool first = true;
        PadMotion motion = default;
        while (!_closed)
        {
            if (!ControllerFinder.TryRead(slot, out var s))
            {
                Lost?.Invoke();
                return;
            }
            var down = Controllers.ReadXbox(s.Buttons, s.LeftTrigger, s.RightTrigger, before);
            if (first || !down.SetEquals(before))
            {
                (first, before) = (false, down);
                try { Report?.Invoke(Controllers.Values(down)); }
                catch (Exception e) { Log.Write($"Controller report handling failed: {e}"); }
            }
            static double At(short v) => Math.Max(-1, v / 32767.0);
            var now = new PadMotion(At(s.LeftX), At(s.LeftY), At(s.RightX), At(s.RightY), s.LeftTrigger / 255.0, s.RightTrigger / 255.0);
            if (now != motion)
            {
                motion = now;
                try { Moved?.Invoke(motion); }
                catch (Exception e) { Log.Write($"Controller stick handling failed: {e}"); }
            }
            Thread.Sleep(10);
        }
    }

    public void Write(byte[] report) { }
    public void Dispose() => _closed = true;
}
