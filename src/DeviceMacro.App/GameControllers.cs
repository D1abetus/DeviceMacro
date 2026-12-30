using System.Runtime.InteropServices;
using DeviceMacro.Core;
using HidSharp;

namespace DeviceMacro.App;

/// <summary>Finds the game controller of the person: PlayStation and Switch Pro ones by their own reports, and all others through XInput, which Windows has for Xbox controllers.</summary>
public sealed partial class ControllerFinder : IBoxFinder
{
    readonly HashSet<string> _described = [];

    public IBoxLink? Open(out string problem)
    {
        problem = "";
        if (!OperatingSystem.IsWindows()) return null;
        // First, because Steam also shows its controller as an Xbox one, which has no back buttons.
        if (OpenSteam(ref problem) is { } steam) return steam;
        // Not while our own controller is being plugged in, because it can't be told from a real one before that is done.
        lock (OwnController.Gate)
        {
            foreach (var d in DeviceList.Local.GetHidDevices())
            {
                if (d.VendorID == Controllers.Valve || Controllers.KindOf(d.VendorID, d.ProductID) is not { } kind || OwnController.IsOwn(d.DevicePath)) continue;
                try
                {
                    if (d.GetMaxInputReportLength() >= 10 && d.TryOpen(out HidStream s)) return new HidControllerLink(kind, s);
                    problem = $"The {Controllers.TitleOf(kind)} is there, but it can't be opened. Close other programs that use it, such as DS4Windows.";
                }
                catch (Exception e) { Log.Once($"Skipped {d.DevicePath}: {e.Message}"); }
            }
            foreach (int slot in Slots())
                if (slot != OwnController.Slot)
                {
                    problem = "";
                    return new XboxLink(slot);
                }
        }
        return null;
    }

    /// <summary>A receiver is there also without its controller, and has a place for many. So the one that talks is taken.</summary>
    IBoxLink? OpenSteam(ref string problem)
    {
        foreach (var model in DeviceList.Local.GetHidDevices(Controllers.Valve).GroupBy(d => d.ProductID).OrderBy(m => IsReceiver(m.Key)))
        {
            if (Controllers.KindOf(Controllers.Valve, model.Key) is not { } kind) continue;
            var open = new List<HidStream>();
            foreach (var d in model)
                try
                {
                    int most = d.GetMaxInputReportLength();
                    if (_described.Add(d.DevicePath)) Log.Write($"Found {d.ProductID:X4}, in {most}, out {d.GetMaxOutputReportLength()}, feature {d.GetMaxFeatureReportLength()}, {d.DevicePath}");
                    // The mouse and the keyboard of the controller have short reports, and Windows keeps those to itself.
                    if (most >= 40 && d.TryOpen(out HidStream s)) open.Add(s);
                }
                catch (Exception e) { Log.Once($"Skipped {d.DevicePath}: {e.Message}"); }
            if (open.Count == 0)
            {
                problem = $"The {Controllers.TitleOf(kind)} is there, but it can't be opened. Unplug it and plug it back in.";
                continue;
            }
            var talking = Task.WhenAll(open.Select(s => Task.Run(() => Talks(kind, s, IsReceiver(model.Key))))).Result;
            var mine = open.Where((_, i) => talking[i]).Take(1).ToList();
            foreach (var s in open.Except(mine)) s.Dispose();
            if (mine.Count > 0)
            {
                problem = "";
                return new HidControllerLink(kind, mine[0]);
            }
            problem = $"The {Controllers.TitleOf(kind)} is off or asleep. Press its Steam button.";
        }
        return null;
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

sealed class HidControllerLink(ControllerKind kind, HidStream stream) : IMotionLink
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
            foreach (byte command in new byte[] { 2, 4 }) Write([0x80, command]);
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
            if (IsSteam && Controllers.ReadMotion(kind, report, motion) is var moved && moved != motion)
            {
                motion = moved;
                try { Moved?.Invoke(motion); }
                catch (Exception e) { Log.Write($"Controller stick handling failed: {e}"); }
            }
            // They come up to a thousand times in a second, and mostly only the sticks have moved.
            if (Controllers.Read(kind, report, _bluetooth) is not { } down || before?.SetEquals(down) == true) continue;
            before = down;
            // Each button once. Helps to find one that is in another place than expected.
            if (IsSteam && down.Any(b => !_seen.Contains(b)))
            {
                _seen.UnionWith(down);
                Log.Write($"Steam Controller, {string.Join("+", down)}: {Convert.ToHexString(report.AsSpan(0, Math.Min(16, report.Length)))}");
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
    }
}

/// <summary>Windows does not tell when an Xbox controller changes, so it is asked a hundred times in a second.</summary>
sealed class XboxLink(int slot) : IBoxLink
{
    volatile bool _closed;

    public int Product => (int)ControllerKind.Xbox;
    public event Action<IReadOnlyList<BoxValue>>? Report;
    public event Action? Lost;

    public void Start() => new Thread(Poll) { IsBackground = true, Name = "Xbox controller" }.Start();

    void Poll()
    {
        IReadOnlySet<GamepadButton> before = new HashSet<GamepadButton>();
        bool first = true;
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
            Thread.Sleep(10);
        }
    }

    public void Write(byte[] report) { }
    public void Dispose() => _closed = true;
}
