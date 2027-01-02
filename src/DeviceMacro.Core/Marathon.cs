namespace DeviceMacro.Core;

/// <summary>
/// The two versions of the M705. The first one (M-R0009) is from before HID++ 2.0. It gives programs only the buttons that Windows has no
/// place for: the thumb button and the wheel's sides. Known from the Linux kernel, https://lkml.iu.edu/hypermail/linux/kernel/1307.0/01408.html and Solaar.
/// Some of them, such as those with firmware 17.01, don't report these to programs at all. From those only the thumb button can be had, see <see cref="INamelessButtons"/>.
/// </summary>
public static class Marathon
{
    public const int Old = 0x101B, New = 0x406D;
    public const string Name = "M705", Thumb = "Thumb", TiltLeft = "TiltLeft", TiltRight = "TiltRight";

    /// <summary>Code is the number that the newer version knows the button by.</summary>
    static readonly MxControl[] All =
    [
        new("Left", "Left button", "Left click", Locked: true),
        new("Right", "Right button", "Right click", Locked: true),
        new("Middle", "Middle button", "Middle click", 0x0052),
        new("Back", "Back button", "Back", 0x0053),
        new("Forward", "Forward button", "Forward", 0x0056),
        new(TiltLeft, "Wheel left", "Scroll left", 0x005B),
        new(TiltRight, "Wheel right", "Scroll right", 0x005D),
        new(Thumb, "Thumb button", "Nothing")
    ];

    public static readonly IReadOnlyList<MxControl> OfOld = [.. All.Select(c => c with { Locked = c.Id is not (Thumb or TiltLeft or TiltRight) })], OfNew = [.. All.Where(c => c.Id != Thumb)],
        OfSilent = [.. All.Select(c => c with { Locked = c.Id != Thumb })];

    /// <summary>How the mice are told apart. The old one can't tell its name.</summary>
    public static readonly HidppFamily Family = new(DeviceIds.Marathon, id => id is Old or New ? Name : null, name => name.Contains(Name, StringComparison.OrdinalIgnoreCase) ? Name : null, 6, "The mouse is asleep or off. Move it to wake it up.")
        { AskUnknown = false, IsOther = id => id is not (Old or New), IsMute = id => id == Old };

    public static MxControl Find(string id, IReadOnlyList<MxControl> controls) => controls.FirstOrDefault(c => c.Id == id) ?? All.First(c => c.Id == id);
}

/// <summary>
/// Keeps an M705 connected behind its Unifying receiver and turns its buttons into macros.
/// It changes only the mouse's working state, so switching the mouse off undoes everything.
/// </summary>
public sealed class MarathonSession : HidppSession
{
    const ushort ButtonControl = 0x1B04;
    const byte Reports = 0x00, ButtonFlags = 0x01, ChargeLeft = 0x0D;
    // Report the buttons that Windows has no place for, and let the wheel's sides do their own work instead of being buttons.
    const byte ExtraButtons = 0x08, OwnFunctions = 0x02;
    // The mouse numbers its buttons from the left one up. These are the sixth, seventh and eighth.
    static readonly string[] Extra = ["", "", "", "", "", Marathon.Thumb, Marathon.TiltLeft, Marathon.TiltRight];

    readonly IInputSender _sender;
    readonly Timer _tilt;
    readonly HashSet<string> _taken = [];
    byte _buttons;
    int _tiltBy, _heard;
    /// <summary>The old mouse's settings before this app changed them.</summary>
    byte[]? _ownReports, _ownFlags;

    readonly INamelessButtons? _nameless;
    readonly Lock _thumb = new();
    readonly Timer _thumbUp;
    bool _tiltsRight;
    /// <summary>Until this time the next event is taken as the release of the last press.</summary>
    long _releaseUntil;
    /// <summary>Null until the mouse has been tried.</summary>
    bool? _silent;
    IDisposable? _watch;
    long _deafUntil;

    /// <summary>
    /// A press or release that comes while the mouse moves can't be seen. So each press is made a short one of this many milliseconds,
    /// and nothing can stay down because the release was missed.
    /// </summary>
    internal static int PressMs { get; set; } = 80;
    /// <summary>An event that comes later than this after a press is a new press and not its release.</summary>
    internal static int LongestPress { get; set; } = 1000;
    /// <summary>The mouse also sends an empty event when its settings change.</summary>
    internal static int DeafMs { get; set; } = 500;

    public MarathonSession(IMouseFinder finder, MacroPlayer player, IInputSender sender, DeviceSetup setup, INamelessButtons? nameless = null, string device = DeviceIds.Marathon)
        : base(finder, player, setup, device, "mouse", "M705 not found. Check its receiver.", 6)
    {
        _sender = sender;
        _nameless = nameless;
        _thumbUp = new Timer(_ => { lock (_thumb) Hold(Marathon.Thumb, false); });
        _tilt = new Timer(_ =>
        {
            try { _sender.Scroll(0, _tiltBy); }
            catch (Exception e) { Say($"Scrolling failed: {e.Message}"); }
        });
    }

    /// <summary>The first version, which has the thumb button.</summary>
    public bool IsOld { get; private set; } = true;
    /// <summary>An old one that does not report its buttons to programs.</summary>
    public bool IsSilent => IsOld && _silent == true;
    public IReadOnlyList<MxControl> Controls => IsSilent ? Marathon.OfSilent : IsOld ? Marathon.OfOld : Marathon.OfNew;
    protected override string ModelName => Marathon.Name;
    protected override string WakeUp => "Move it to wake it up.";
    protected override bool HasFeatures => !IsOld;

    protected override bool? Knows(int product)
    {
        if (product is not (Marathon.Old or Marathon.New)) return false;
        IsOld = product == Marathon.Old;
        return true;
    }

    protected override bool Knows(string name) => name.Contains(Marathon.Name, StringComparison.OrdinalIgnoreCase);

    protected override void Learn(HidppChannel mouse)
    {
        if (IsOld)
        {
            byte[] reports = mouse.ReadRegister(Reports), flags = mouse.ReadRegister(ButtonFlags);
            // Only the first time, because later it can be what this app has set.
            _ownReports ??= reports;
            _ownFlags ??= flags;
            Say($"M705 (old): reports {Convert.ToHexString(reports)}, buttons {Convert.ToHexString(flags)}");
            _silent ??= !TakesReports(mouse, reports);
            if (_silent == false) mouse.ExtraButtons += OnExtra;
            return;
        }
        _buttons = mouse.FeatureIndex(ButtonControl);
        if (_buttons == 0) throw new HidppException("The M705 does not let programs use its buttons.", false);
        Say($"M705 (new): buttons at {_buttons}");
    }

    /// <summary>Whether the mouse can report its extra buttons. One that can't says yes to the command but does not keep it.</summary>
    bool TakesReports(HidppChannel mouse, byte[] now)
    {
        if ((now[0] & ExtraButtons) != 0) return true;
        bool takes = false;
        Volatile.Write(ref _deafUntil, Environment.TickCount64 + DeafMs);
        try
        {
            mouse.WriteRegister(Reports, [(byte)(now[0] | ExtraButtons), .. now[1..]]);
            takes = (mouse.ReadRegister(Reports)[0] & ExtraButtons) != 0;
            if (takes) mouse.WriteRegister(Reports, now);
        }
        catch (HidppException e) when (!e.Unreachable) { Say($"M705: {e.Message}"); }
        Say(takes ? "M705 reports its extra buttons" : "M705 does not report its extra buttons, so the thumb button is heard through Windows");
        return takes;
    }

    protected override BatteryLevel? AskBattery(HidppChannel mouse) => IsOld ? mouse.ReadRegister(ChargeLeft)[0] is > 0 and <= 100 and var left ? new(left, false) : null : base.AskBattery(mouse);

    protected override void Forget()
    {
        _taken.Clear();
        _heard = 0;
        _tiltsRight = false;
        Unwatch();
        _tilt.Change(Timeout.Infinite, Timeout.Infinite);
    }

    protected override void Apply(HidppChannel mouse, DeviceSetup setup)
    {
        if (IsOld)
        {
            if (IsSilent)
            {
                ApplySilent(mouse, setup);
                return;
            }
            // The three come together.
            bool want = Extra.Any(id => id.Length > 0 && setup.Buttons.ContainsKey(id));
            if (want == _taken.Count > 0) return;
            byte[] reports = [.. _ownReports!], flags = [.. _ownFlags!];
            if (want)
            {
                reports[0] |= ExtraButtons;
                flags[0] = (byte)(flags[0] & ~OwnFunctions);
                _taken.UnionWith(Extra.Where(id => id.Length > 0));
            }
            else _taken.Clear();
            mouse.WriteRegister(Reports, reports);
            mouse.WriteRegister(ButtonFlags, flags);
            if (!want) LetGo();
            return;
        }
        foreach (var c in Marathon.OfNew.Where(c => c.Code != 0))
        {
            bool want = setup.Buttons.ContainsKey(c.Id);
            if (want == _taken.Contains(c.Id)) continue;
            // One button that the mouse refuses does not take the others along.
            try { mouse.Call(_buttons, 3, (byte)(c.Code >> 8), (byte)c.Code, want ? (byte)3 : (byte)2); }
            catch (HidppException e) when (!e.Unreachable) { Say($"M705: {c.Name} was refused: {e.Message}"); }
            if (want) _taken.Add(c.Id);
            else _taken.Remove(c.Id);
        }
    }

    void ApplySilent(HidppChannel mouse, DeviceSetup setup)
    {
        if (!_tiltsRight)
        {
            // Otherwise the sides of the wheel look the same as the thumb button. Earlier versions of this app left the mouse so.
            var flags = mouse.ReadRegister(ButtonFlags);
            if ((flags[0] & OwnFunctions) == 0)
            {
                Volatile.Write(ref _deafUntil, Environment.TickCount64 + DeafMs);
                flags[0] |= OwnFunctions;
                mouse.WriteRegister(ButtonFlags, flags);
            }
            _tiltsRight = true;
        }
        bool want = setup.Buttons.ContainsKey(Marathon.Thumb);
        if (want == (_watch != null)) return;
        if (want) _watch = _nameless?.Watch(mouse.Product, mouse.Plug, OnNameless);
        else
        {
            Unwatch();
            LetGo();
        }
    }

    void Unwatch()
    {
        _watch?.Dispose();
        lock (_thumb)
        {
            _watch = null;
            _releaseUntil = 0;
            _thumbUp.Change(Timeout.Infinite, Timeout.Infinite);
            Hold(Marathon.Thumb, false);
        }
    }

    void OnNameless()
    {
        if (Environment.TickCount64 < Volatile.Read(ref _deafUntil)) return;
        lock (_thumb)
        {
            long now = Environment.TickCount64;
            bool release = now < _releaseUntil;
            if (Interlocked.Increment(ref _heard) <= 6) Say($"M705 thumb button {(release ? "up" : "down")}");
            _releaseUntil = release ? 0 : now + LongestPress;
            // When a release was missed, the next press is taken for it. The release after that then makes the press, so none is lost.
            if (release || _watch == null) return;
            Hold(Marathon.Thumb, true);
            _thumbUp.Change(PressMs, Timeout.Infinite);
        }
    }

    void OnExtra(int bits)
    {
        if (Interlocked.Increment(ref _heard) <= 5) Say($"M705 buttons: {bits:X4}");
        if (_taken.Count > 0) Hold(Extra, bits);
    }

    protected override void OnEvent(byte feature, int number, byte[] data)
    {
        if (IsOld || feature != _buttons || number != 0) return;
        // The report lists up to four buttons that are down now.
        var down = Enumerable.Range(0, 4).Select(i => data[i * 2] << 8 | data[i * 2 + 1]).ToHashSet();
        foreach (var c in Marathon.OfNew.Where(c => c.Code != 0)) Hold(c.Id, down.Contains(c.Code));
    }

    protected override void Default(string id, bool down)
    {
        if (!IsOld || id == Marathon.Thumb) return;
        _tiltBy = id == Marathon.TiltLeft ? -120 : 120;
        _tilt.Change(down ? 0 : Timeout.Infinite, down ? 120 : Timeout.Infinite);
    }

    public override void Dispose()
    {
        base.Dispose();
        Unwatch();
        _thumbUp.Dispose();
        _tilt.Dispose();
    }
}
