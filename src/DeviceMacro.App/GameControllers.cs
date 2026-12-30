using System.Runtime.InteropServices;
using DeviceMacro.Core;
using HidSharp;

namespace DeviceMacro.App;

/// <summary>Finds the game controller of the person: PlayStation and Switch Pro ones by their own reports, and all others through XInput, which Windows has for Xbox controllers.</summary>
public sealed partial class ControllerFinder : IBoxFinder
{
    public IBoxLink? Open(out string problem)
    {
        problem = "";
        if (!OperatingSystem.IsWindows()) return null;
        // Not while our own controller is being plugged in, because it can't be told from a real one before that is done.
        lock (OwnController.Gate)
        {
            foreach (var d in DeviceList.Local.GetHidDevices())
            {
                if (Controllers.KindOf(d.VendorID, d.ProductID) is not { } kind || OwnController.IsOwn(d.DevicePath)) continue;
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

sealed class HidControllerLink(ControllerKind kind, HidStream stream) : IBoxLink
{
    volatile bool _closed;
    readonly bool _bluetooth = stream.Device.GetMaxInputReportLength() > 64;

    public int Product => (int)kind;
    public event Action<IReadOnlyList<BoxValue>>? Report;
    public event Action? Lost;

    public void Start()
    {
        stream.ReadTimeout = Timeout.Infinite;
        stream.WriteTimeout = 1000;
        // On the cable a Switch Pro controller tells nothing before it is asked to talk over USB.
        if (kind == ControllerKind.SwitchPro && !_bluetooth)
            foreach (byte command in new byte[] { 2, 4 }) Write([0x80, command]);
        new Thread(ReadLoop) { IsBackground = true, Name = "Controller reports" }.Start();
    }

    void ReadLoop()
    {
        IReadOnlySet<GamepadButton>? before = null;
        while (!_closed)
        {
            byte[] report;
            try { report = stream.Read(); }
            catch (TimeoutException) { continue; }
            catch (Exception e)
            {
                if (_closed) return;
                Log.Write($"Reading the controller stopped: {e.Message}");
                Lost?.Invoke();
                return;
            }
            // They come up to a thousand times in a second, and mostly only the sticks have moved.
            if (Controllers.Read(kind, report, _bluetooth) is not { } down || before?.SetEquals(down) == true) continue;
            before = down;
            try { Report?.Invoke(Controllers.Values(down)); }
            catch (Exception e) { Log.Write($"Controller report handling failed: {e}"); }
        }
    }

    public void Write(byte[] report) => stream.Write([.. report, .. new byte[Math.Max(0, stream.Device.GetMaxOutputReportLength() - report.Length)]]);

    public void Dispose()
    {
        _closed = true;
        try { if (kind == ControllerKind.SwitchPro && !_bluetooth) Write([0x80, 5]); }
        catch (Exception) { } // It is unplugged already.
        stream.Dispose();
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
