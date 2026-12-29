namespace DeviceMacro.Core;

/// <summary>
/// The two versions of the M705. The first one (M-R0009) is from before HID++ 2.0. It gives programs only the buttons that Windows has no
/// place for: the thumb button and the wheel's sides. Known from the Linux kernel, https://lkml.iu.edu/hypermail/linux/kernel/1307.0/01408.html and Solaar.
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

    public static readonly IReadOnlyList<MxControl> OfOld = [.. All.Select(c => c with { Locked = c.Id is not (Thumb or TiltLeft or TiltRight) })], OfNew = [.. All.Where(c => c.Id != Thumb)];

    public static MxControl Find(string id, bool old) => (old ? OfOld : OfNew).FirstOrDefault(c => c.Id == id) ?? All.First(c => c.Id == id);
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

    public MarathonSession(IMouseFinder finder, MacroPlayer player, IInputSender sender, DeviceSetup setup)
        : base(finder, player, setup, DeviceIds.Marathon, "mouse", "M705 not found. Check its receiver.", 6)
    {
        _sender = sender;
        _tilt = new Timer(_ =>
        {
            try { _sender.Scroll(0, _tiltBy); }
            catch (Exception e) { Say($"Scrolling failed: {e.Message}"); }
        });
    }

    /// <summary>The first version, which has the thumb button.</summary>
    public bool IsOld { get; private set; } = true;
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
            mouse.ExtraButtons += OnExtra;
            return;
        }
        _buttons = mouse.FeatureIndex(ButtonControl);
        if (_buttons == 0) throw new HidppException("The M705 does not let programs use its buttons.", false);
        Say($"M705 (new): buttons at {_buttons}");
    }

    protected override BatteryLevel? AskBattery(HidppChannel mouse) => IsOld ? mouse.ReadRegister(ChargeLeft)[0] is > 0 and <= 100 and var left ? new(left, false) : null : base.AskBattery(mouse);

    protected override void Forget()
    {
        _taken.Clear();
        _heard = 0;
        _tilt.Change(Timeout.Infinite, Timeout.Infinite);
    }

    protected override void Apply(HidppChannel mouse, DeviceSetup setup)
    {
        if (IsOld)
        {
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
            mouse.Call(_buttons, 3, (byte)(c.Code >> 8), (byte)c.Code, want ? (byte)3 : (byte)2);
            if (want) _taken.Add(c.Id);
            else _taken.Remove(c.Id);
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
        _tilt.Dispose();
    }
}
