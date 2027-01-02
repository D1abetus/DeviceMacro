namespace DeviceMacro.Core;

/// <summary>One value from a device's report: what it is in the USB tables, and where it is in its range.</summary>
public readonly record struct BoxValue(uint Usage, int Value, int Least, int Most);

/// <summary>An open connection to a device that only tells which of its buttons are down.</summary>
public interface IBoxLink : IDisposable
{
    int Product { get; }
    /// <summary>All values of the part of the device that just reported. Arrives on a background thread.</summary>
    event Action<IReadOnlyList<BoxValue>>? Report;
    event Action? Lost;
    void Start();
    /// <summary>Sends a report. The first byte is its number, or 0 when the device has only one.</summary>
    void Write(byte[] report);
}

/// <summary>A device that answers each command.</summary>
public interface IAskLink : IBoxLink
{
    /// <summary>What the device calls itself.</summary>
    string Name { get; }
    /// <summary>Sends a report as <see cref="IBoxLink.Write"/> does and gives the answer without its number, or null when none came.</summary>
    byte[]? Ask(byte[] report);
}

public interface IBoxFinder : IUnitFinder<IBoxLink>;

/// <summary>
/// Shared by devices that tell their buttons in ordinary reports, without any command: keeps the device connected and turns its buttons into macros.
/// </summary>
public abstract class BoxSession(IBoxFinder finder, MacroPlayer player, DeviceSetup setup, string device, string name, string notFound) : IDeviceSession, IDisposable
{
    readonly AutoResetEvent _wake = new(false);
    readonly HashSet<string> _down = [];
    /// <summary>Buttons that have been seen up, for <see cref="CanRestDown"/>.</summary>
    readonly HashSet<string> _ready = [];
    Thread? _thread;
    volatile DeviceSetup _setup = setup;
    volatile bool _quit, _again, _lost, _off;
    int _reports;

    public string Device => device;
    public bool Off
    {
        get => _off;
        set { _off = value; _wake.Set(); }
    }

    public event Action<SessionStatus>? StatusChanged;
    public event Action<string>? ButtonPressed;
    /// <summary>Technical details for the log.</summary>
    public event Action<string>? Detail;
    public SessionStatus Status { get; private set; } = new(false, $"Looking for the {name}", false);

    /// <summary>Which of the device's buttons this value tells about, and whether each is down.</summary>
    protected abstract IEnumerable<(string Id, bool Down)> Read(BoxValue value, Func<string, bool> wasDown);
    /// <summary>A gear can be in, or a pedal without power, when the device is connected. That is not a press, so these must be seen up first.</summary>
    protected virtual bool CanRestDown(string id) => false;
    /// <summary>What is shown while this device is connected.</summary>
    protected virtual string Title(int product) => name;
    protected DeviceSetup Setup => _setup;
    /// <summary>The device was just connected.</summary>
    protected virtual void Begin(IBoxLink link) { }
    /// <summary>The device is let go while it is still there, so that it can get its own settings back.</summary>
    protected virtual void End(IBoxLink link) { }
    /// <summary>The longest time in milliseconds between two calls of <see cref="Work"/>.</summary>
    protected virtual int Rest => 1000;
    /// <summary>Runs on the session's thread after connecting and after each <see cref="Wake"/>.</summary>
    protected virtual void Work(IBoxLink link) { }

    /// <summary>The device is gone or let go, and nothing of it may stay down.</summary>
    protected virtual void Released() { }
    protected MacroPlayer Player => player;

    protected void Wake() => _wake.Set();
    protected void Say(string detail) => Detail?.Invoke(detail);

    public void Start()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = name };
        _thread.Start();
    }

    public void LookNow() => _wake.Set();

    public void Reconnect()
    {
        _again = true;
        _wake.Set();
    }

    public virtual void SetUp(DeviceSetup now)
    {
        _setup = now;
        _wake.Set();
    }

    void SetStatus(SessionStatus s)
    {
        if (s == Status) return;
        Status = s;
        StatusChanged?.Invoke(s);
    }

    void Loop()
    {
        while (!_quit)
        {
            if (_off)
            {
                SetStatus(new(false, SessionStatus.OffText, true));
                _wake.WaitOne();
                continue;
            }
            _again = _lost = false;
            try
            {
                using var link = finder.Open(out string problem);
                if (link != null) Use(link);
                else SetStatus(new(false, problem.Length > 0 ? problem : notFound, problem.Length > 0));
            }
            catch (Exception e) { SetStatus(new(false, $"Lost the {name}: {e.Message}", false)); }
            finally { LetGo(); }
            if (!_quit && !_again && !_off) _wake.WaitOne(3000);
        }
    }

    void Use(IBoxLink link)
    {
        _reports = 0;
        lock (_down) _ready.Clear();
        link.Lost += () => { _lost = true; _wake.Set(); };
        link.Report += Hear;
        try
        {
            // First, because the first report can come at once.
            Begin(link);
            link.Start();
            SetStatus(new(true, Title(link.Product), true));
            while (!_quit && !_lost && !_off && !_again)
            {
                Work(link);
                _wake.WaitOne(Rest);
            }
            if (_lost) SetStatus(new(false, $"The {name} was disconnected", false));
            else End(link);
        }
        finally { link.Report -= Hear; }
    }

    /// <summary>Sees a whole report before its values are read one by one.</summary>
    protected virtual void Look(IReadOnlyList<BoxValue> report) { }

    void Hear(IReadOnlyList<BoxValue> values)
    {
        Look(values);
        foreach (var v in values)
            foreach (var (id, down) in Read(v, id => { lock (_down) return _down.Contains(id); }).ToList())
                Hold(id, down);
    }

    protected void Hold(string id, bool down)
    {
        lock (_down)
        {
            if (!down) _ready.Add(id);
            else if (CanRestDown(id) && !_ready.Contains(id)) return;
            if (down ? !_down.Add(id) : !_down.Remove(id)) return;
        }
        if (Interlocked.Increment(ref _reports) <= 10) Say($"{name}: {id} {(down ? "down" : "up")}");
        string slot = MacroPlayer.Slot(device, id);
        if (!down)
        {
            player.Release(slot);
            return;
        }
        ButtonPressed?.Invoke(id);
        if (_setup.Buttons.GetValueOrDefault(id) is { } macro) player.Press(slot, macro);
    }

    void LetGo()
    {
        lock (_down) _down.Clear();
        player.StopAll(device);
        Released();
    }

    public virtual void Dispose()
    {
        _quit = true;
        _wake.Set();
        if (_thread is { IsAlive: true }) _thread.Join(3000);
        GC.SuppressFinalize(this);
    }
}

/// <summary>One button of a device in <see cref="BoxSession"/>.</summary>
public sealed record BoxControl(string Id, string Name, string Default = "Nothing");

/// <summary>
/// The Logitech G27 wheel with its pedals and shifter. Its commands are from the Linux kernel (hid-lg4ff). The numbers of its buttons are pieced
/// together from what players have written, so they need a try on a real one.
/// </summary>
public static class G27
{
    public const int Vendor = 0x046D, Full = 0xC29B, Simple = 0xC294;
    public const uint Steering = 0x0001_0030;
    const uint ButtonPage = 0x0009_0000, Hat = 0x0001_0039, Y = 0x0001_0031, Z = 0x0001_0032, Rz = 0x0001_0035, Slider = 0x0001_0036;

    /// <summary>Several old wheels start with the same number. The version tells which one it is.</summary>
    public static bool IsSimple(int product, int version) => product == Simple && (version & 0xFFF0) == 0x1230;

    static readonly BoxControl[] Buttons =
    [
        new("Red1", "Red button 1"), new("Red2", "Red button 2"), new("Red3", "Red button 3"), new("Red4", "Red button 4"),
        new("PaddleRight", "Right paddle"), new("PaddleLeft", "Left paddle"), new("Right1", "Right, top"), new("Left1", "Left, top"),
        new("Black1", "Black button 1"), new("Black2", "Black button 2"), new("Black3", "Black button 3"), new("Black4", "Black button 4"),
        new("Gear1", "1st gear"), new("Gear2", "2nd gear"), new("Gear3", "3rd gear"), new("Gear4", "4th gear"), new("Gear5", "5th gear"), new("Gear6", "6th gear"),
        new("Reverse", "Reverse"), new("Right2", "Right, middle"), new("Left2", "Left, middle"), new("Right3", "Right, bottom"), new("Left3", "Left, bottom")
    ];
    /// <summary>The wheel's own order of its buttons, without Logitech's driver. From https://github.com/Meudo31/ps5-wheel-adapter, which was tried on a real G27.</summary>
    static readonly string[] OwnOrder =
        ["Black4", "Black2", "Black3", "Black1", "PaddleRight", "PaddleLeft", "Right1", "Left1", "Red2", "Red3", "Red4", "Red1",
         "Gear1", "Gear2", "Gear3", "Gear4", "Gear5", "Gear6", "Right2", "Right3", "Left2", "Left3", "Reverse"];
    /// <summary>The order that players have written down with Logitech's driver, which tells everything in its own way.</summary>
    static readonly string[] DriverOrder = [.. Buttons.Select(b => b.Id)];

    static readonly BoxControl[] Pad = [new("PadUp", "D-pad up"), new("PadRight", "D-pad right"), new("PadDown", "D-pad down"), new("PadLeft", "D-pad left")];
    internal static readonly BoxControl[] Feet = [new("Clutch", "Clutch"), new("Brake", "Brake"), new("Throttle", "Throttle")];
    public static readonly IReadOnlyList<BoxControl> Controls = [.. Buttons, .. Pad, .. Feet];
    public static BoxControl Find(string id) => Controls.First(c => c.Id == id);
    public static bool CanRestDown(string id) => id.StartsWith("Gear") || id == "Reverse" || IsPedal(id);
    public static bool IsPedal(string id) => Feet.Any(f => f.Id == id);

    /// <summary>
    /// Finds the meaning of the axes. The wheel itself has the throttle on Z and the clutch on Y. The simple mode has no Z, and the throttle is on Y.
    /// Logitech's driver puts the clutch on a slider.
    /// </summary>
    public static WheelLayout LayoutOf(IEnumerable<BoxValue> report)
    {
        var axes = report.Select(v => v.Usage).ToHashSet();
        return new(axes.Contains(Z), axes.Contains(Slider));
    }

    static readonly PedalPoints HalfWay = new();

    static string? Pedal(uint usage, WheelLayout layout) => usage switch
    {
        Z => "Throttle",
        Rz => "Brake",
        Slider => "Clutch",
        Y when !layout.HasZ => "Throttle",
        Y when !layout.HasSlider => "Clutch",
        _ => null
    };

    internal static string? PedalOf(BoxValue v, WheelLayout layout) => v.Most > v.Least ? Pedal(v.Usage, layout) : null;

    public static IEnumerable<(string Id, bool Down)> Read(BoxValue v, WheelLayout layout, Func<string, bool> wasDown, PedalPoints? points = null)
    {
        var order = layout.HasSlider ? DriverOrder : OwnOrder;
        if (v.Usage > ButtonPage && v.Usage <= ButtonPage + order.Length) yield return (order[v.Usage - ButtonPage - 1], v.Value != 0);
        else if (v.Usage == Hat)
            // Eight directions, clockwise from up. Between two, both are down.
            for (int i = 0; i < 4; i++) yield return (Pad[i].Id, v.Value is >= 0 and < 8 && (v.Value - i * 2 + 8) % 8 is 0 or 1 or 7);
        else if (Pedal(v.Usage, layout) is { } pedal && v.Most > v.Least)
        {
            // A pedal that is up gives its highest value.
            double pressed = 1 - (double)(v.Value - v.Least) / (v.Most - v.Least);
            yield return (pedal, (points ?? HalfWay).IsDown(pedal, pressed, wasDown(pedal)));
        }
    }

    /// <summary>Makes the wheel show itself as a G27 with all its parts, until it is unplugged.</summary>
    public static readonly byte[][] ToFull = [[0, 0xF8, 0x0A, 0, 0, 0, 0, 0], [0, 0xF8, 0x09, 0x04, 0x01, 0, 0, 0]];
    /// <summary>Two and a half turns from end to end.</summary>
    public static readonly byte[] WholeTurn = WheelForce.Range(WheelTuning.MostRange);

    /// <summary>The wheel and pedals after this value. The same as before when the value is of something else.</summary>
    public static WheelPosition Move(WheelPosition now, BoxValue v, WheelLayout layout)
    {
        if (v.Most <= v.Least) return now;
        double share = (double)(v.Value - v.Least) / (v.Most - v.Least);
        if (v.Usage == Steering) return now with { Turn = 2 * share - 1 };
        // A pedal that is up gives its highest value.
        return Pedal(v.Usage, layout) switch
        {
            "Clutch" => now with { Clutch = 1 - share },
            "Brake" => now with { Brake = 1 - share },
            "Throttle" => now with { Throttle = 1 - share },
            _ => now
        };
    }
}

/// <summary>Which of the axes that change places a G27 has in its reports.</summary>
public readonly record struct WheelLayout(bool HasZ, bool HasSlider);

/// <summary>Where the wheel and the pedals are.</summary>
/// <param name="Turn">From -1 at the left end to 1 at the right end.</param>
/// <param name="Clutch">Like the other pedals, from 0 when it is up to 1 at the bottom.</param>
public sealed record WheelPosition(double Turn = 0, double Clutch = 0, double Brake = 0, double Throttle = 0)
{
    public double Of(string pedal) => pedal switch { "Clutch" => Clutch, "Brake" => Brake, _ => Throttle };
}

/// <summary>Keeps a G27 connected. Without Logitech's software it starts as a simple wheel without a shifter and clutch, and is switched when the person asks for it.</summary>
public sealed class G27Session(IBoxFinder finder, MacroPlayer player, DeviceSetup setup, bool full = false, string device = DeviceIds.G27)
    : BoxSession(finder, player, setup, device, "G27", "G27 not found. Check its USB cable and power supply.")
{
    volatile bool _full = full, _switched, _inPlay;
    /// <summary>The forces that the wheel has now, or none while it has its own.</summary>
    readonly Dictionary<string, byte[]> _sent = [];
    WheelTuning? _refused;
    WheelLayout? _layout;
    volatile WheelPosition _position = new();
    readonly Lock _padLock = new();
    /// <summary>Pedals that have been seen up. One without power looks like it is at the bottom.</summary>
    readonly HashSet<string> _free = [];
    Dictionary<GamepadAxis, double> _held = [];
    /// <summary>For which pedals the game controller was last plugged in, so that it is not tried again and again without the driver.</summary>
    string _plugged = "";

    public WheelPosition Position => _position;
    /// <summary>The wheel or a pedal moved. Arrives on a background thread, up to hundreds of times a second.</summary>
    public event Action? Moved;
    /// <summary>Degrees from end to end now. The simple mode turns less, by the Linux kernel's table.</summary>
    public int Range => IsSimple ? 270 : Setup.Wheel?.Range ?? WheelTuning.MostRange;

    /// <summary>The wheel is in its simple mode, where the shifter and the clutch do not work.</summary>
    public bool IsSimple { get; private set; }
    /// <summary>Whether the wheel is switched to its full mode every time it is connected.</summary>
    public bool Full
    {
        get => _full;
        set { _full = value; Wake(); }
    }

    protected override bool CanRestDown(string id) => G27.CanRestDown(id);

    protected override string Title(int product)
    {
        _switched &= !(IsSimple = product == G27.Simple);
        return IsSimple ? "G27, simple mode" : "G27";
    }

    protected override void Work(IBoxLink link)
    {
        if (IsSimple && _full && !_switched)
        {
            _switched = true;
            Say("G27: switching to its full mode");
            foreach (var command in G27.ToFull) link.Write(command);
        }
        else if (!IsSimple && _switched)
        {
            _switched = false;
            link.Write(G27.WholeTurn);
        }
        Lend();
        // The simple mode does not have all of the forces.
        if (!IsSimple) Feel(link);
    }

    protected override void Begin(IBoxLink link)
    {
        _sent.Clear();
        _refused = null;
        _layout = null;
        _inPlay = false;
        _plugged = "";
        lock (_padLock) _free.Clear();
        _position = new();
        Moved?.Invoke();
    }

    protected override void End(IBoxLink link) => GiveBack(link);

    protected override void Look(IReadOnlyList<BoxValue> report)
    {
        // A part of the wheel without the steering says nothing about the pedals.
        if (_layout != null || report.All(v => v.Usage != G27.Steering)) return;
        _layout = G27.LayoutOf(report);
        Say($"G27: axes {string.Join(", ", report.Where(v => v.Usage >> 16 == 1).Select(v => $"{v.Usage & 0xFFFF:X2} = {v.Value} of {v.Least} to {v.Most}"))}");
    }

    /// <summary>Plugs in the game controller when a pedal moves something on it, so that a game started later finds it.</summary>
    void Lend()
    {
        if (Player.Gamepad is not { } pad) return;
        var axes = Setup.Axes ?? new Dictionary<string, GamepadAxis>();
        string now = axes.Count == 0 ? "" : $"{pad.Look}: {string.Join(", ", axes.Select(a => $"{a.Key} {a.Value}"))}";
        if (now != _plugged)
        {
            _plugged = now;
            try { if (axes.Count > 0) pad.Plug(); }
            catch (Exception e) when (e is InvalidOperationException) { Player.Fail(MacroPlayer.Slot(Device, axes.Keys.First()), e.Message); }
        }
        Hold();
    }

    /// <summary>Gives the pedals' depths to the game controller.</summary>
    void Hold()
    {
        if (Player.Gamepad is not { } pad) return;
        lock (_padLock)
        {
            var position = _position;
            var held = new Dictionary<GamepadAxis, double>();
            foreach (var (pedal, axis) in Setup.Axes ?? new Dictionary<string, GamepadAxis>())
                // Two pedals can move the same thing, and the deeper one wins.
                if (_free.Contains(pedal)) held[axis] = Math.Max(held.GetValueOrDefault(axis), position.Of(pedal));
            if (held.Count == _held.Count && held.All(h => _held.TryGetValue(h.Key, out double before) && before == h.Value)) return;
            pad.Hold(_held = held);
        }
    }

    protected override void Released()
    {
        lock (_padLock) _free.Clear();
        Hold();
    }

    void Feel(IBoxLink link)
    {
        if (Setup.Wheel is not { } t)
        {
            GiveBack(link);
            return;
        }
        if (ReferenceEquals(t, _refused)) return;
        try
        {
            Send("own spring", WheelForce.OwnSpringOff);
            Send("range", WheelForce.Range(t.Range));
            Send("centering", WheelForce.Centering(t.Of(t.Centering), t.PlayShare));
            // Only the spring can have play in the wheel itself. The others are turned off here while the wheel is in the middle.
            bool loose = t.Play > 0 && _inPlay;
            Send("damping", WheelForce.Damping(loose ? 0 : t.Of(t.Damping)));
            Send("stiffness", WheelForce.Stiffness(loose ? 0 : t.Of(t.Stiffness)));
        }
        catch (Exception e) when (e is IOException or TimeoutException)
        {
            // The buttons go on working. The forces are tried again when they are changed.
            _refused = t;
            Say($"G27: the forces could not be set: {e.Message}");
        }

        void Send(string what, byte[] command)
        {
            if (_sent.TryGetValue(what, out var before) && before.SequenceEqual(command)) return;
            link.Write(command);
            _sent[what] = command;
        }
    }

    /// <summary>The wheel gets its own spring and whole turn back.</summary>
    void GiveBack(IBoxLink link)
    {
        if (_sent.Count == 0) return;
        _sent.Clear();
        foreach (var command in new[] { WheelForce.Stiffness(0), WheelForce.Damping(0), WheelForce.Centering(0, 0), WheelForce.OwnSpringOn, G27.WholeTurn }) link.Write(command);
    }

    protected override IEnumerable<(string Id, bool Down)> Read(BoxValue value, Func<string, bool> wasDown)
    {
        var before = _position;
        var position = G27.Move(before, value, _layout ?? default);
        if (position != before)
        {
            _position = position;
            Moved?.Invoke();
        }
        // Also when nothing moved, because a pedal that is up is where the position starts.
        if (G27.PedalOf(value, _layout ?? default) is { } pedal)
        {
            if (position.Of(pedal) < 0.5) lock (_padLock) _free.Add(pedal);
            Hold();
        }
        if (value.Usage == G27.Steering && Setup.Wheel is { Play: > 0 } t)
        {
            // Out of the play a little later than into it, so that the forces do not flicker at its edge.
            bool now = Math.Abs(position.Turn) <= t.PlayShare + (_inPlay ? 1.0 / t.Range : 0);
            if (now != _inPlay)
            {
                _inPlay = now;
                Wake();
            }
        }
        return G27.Read(value, _layout ?? default, wasDown, Setup.Pedals);
    }
}

/// <summary>The Microsoft SideWinder X4 keyboard. The numbers of its keys are from https://lkml.iu.edu/hypermail/linux/kernel/1404.1/01204.html, and its reports from https://github.com/tolga9009/sidewinderd.</summary>
public static class SideWinder
{
    public const int Vendor = 0x045E, X4 = 0x0768;
    const int FirstS = 0xFB01, RecordKey = 0xFD12, BankKey = 0xFD15;

    public static readonly IReadOnlyList<BoxControl> Controls =
        [.. Enumerable.Range(1, 6).Select(i => new BoxControl($"S{i}", $"S{i} key")), new("Bank", "Bank key"), new("Record", "Record key")];
    public static BoxControl Find(string id) => Controls.First(c => c.Id == id);

    /// <summary>
    /// Reads a report without the keyboard's own description of it, which can't be had on Windows. Report 8 has a bit for each macro key.
    /// Report 1 has the media keys, and in its seventh byte the special key that is down, counted from FD01.
    /// </summary>
    public static IReadOnlyList<BoxValue> ReadRaw(byte[] report)
    {
        BoxValue Key(int key, bool down) => new(0xFF00_0000 | (uint)key, down ? 1 : 0, 0, 1);
        return report switch
        {
            [8, var keys, ..] => [.. Enumerable.Range(0, 6).Select(i => Key(FirstS + i, (keys >> i & 1) != 0))],
            [1, _, _, _, _, _, var special, ..] => [Key(RecordKey, special == RecordKey - 0xFD01), Key(BankKey, special == BankKey - 0xFD01)],
            _ => []
        };
    }

    public static IEnumerable<(string Id, bool Down)> Read(BoxValue v)
    {
        // Only the maker's own pages, because the same numbers mean other things elsewhere.
        if (v.Usage >> 16 < 0xFF00) yield break;
        int key = (int)(v.Usage & 0xFFFF);
        if (key is >= FirstS and < FirstS + 6) yield return ($"S{key - FirstS + 1}", v.Value != 0);
        else if (key == RecordKey) yield return ("Record", v.Value != 0);
        else if (key == BankKey) yield return ("Bank", v.Value != 0);
    }
}

/// <summary>Keeps a SideWinder X4 connected and turns its macro keys into macros. Nothing is sent to the keyboard.</summary>
public sealed class SideWinderSession(IBoxFinder finder, MacroPlayer player, DeviceSetup setup, string device = DeviceIds.SideWinder)
    : BoxSession(finder, player, setup, device, "SideWinder X4", "SideWinder X4 not found. Check its cable.")
{
    protected override IEnumerable<(string Id, bool Down)> Read(BoxValue value, Func<string, bool> wasDown) => SideWinder.Read(value);
}
