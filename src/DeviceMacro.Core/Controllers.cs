namespace DeviceMacro.Core;

/// <summary>The kinds of game controllers that can start macros.</summary>
public enum ControllerKind { Xbox, PlayStation4, PlayStation5, SwitchPro }

/// <summary>
/// Reads the reports of common game controllers. The layouts are from the Linux kernel (hid-playstation, hid-nintendo) and
/// https://github.com/dekuNukem/Nintendo_Switch_Reverse_Engineering. Buttons go by their place, so the lowest of the four is always Cross.
/// </summary>
public static class Controllers
{
    public const int Sony = 0x054C, Nintendo = 0x057E, Microsoft = 0x045E;

    public static readonly IReadOnlyList<(GamepadButton Button, string Name)> Names =
    [
        (GamepadButton.Cross, "Cross / A"), (GamepadButton.Circle, "Circle / B"), (GamepadButton.Square, "Square / X"), (GamepadButton.Triangle, "Triangle / Y"),
        (GamepadButton.L1, "L1 / LB"), (GamepadButton.R1, "R1 / RB"), (GamepadButton.L2, "L2 / LT"), (GamepadButton.R2, "R2 / RT"),
        (GamepadButton.L3, "L3 / LS"), (GamepadButton.R3, "R3 / RS"),
        (GamepadButton.Up, "Arrow up"), (GamepadButton.Down, "Arrow down"), (GamepadButton.Left, "Arrow left"), (GamepadButton.Right, "Arrow right"),
        (GamepadButton.Options, "Options / Menu"), (GamepadButton.Share, "Share / View"), (GamepadButton.Ps, "PS / Xbox button"), (GamepadButton.Touchpad, "Touchpad")
    ];
    public static string NameOf(GamepadButton b) => Names.First(n => n.Button == b).Name;

    public static readonly IReadOnlyList<BoxControl> Controls = [.. Names.Select(n => new BoxControl(n.Button.ToString(), n.Name))];
    public static BoxControl Find(string id) => Controls.First(c => c.Id == id);

    public static ControllerKind? KindOf(int vendor, int product) => (vendor, product) switch
    {
        // The two DualShock 4 models and Sony's wireless adapter, then DualSense and DualSense Edge.
        (Sony, 0x05C4 or 0x09CC or 0x0BA0) => ControllerKind.PlayStation4,
        (Sony, 0x0CE6 or 0x0DF2) => ControllerKind.PlayStation5,
        (Nintendo, 0x2009) => ControllerKind.SwitchPro,
        _ => null
    };

    public static string TitleOf(ControllerKind kind) => kind switch
    {
        ControllerKind.PlayStation4 => "PlayStation 4 controller", ControllerKind.PlayStation5 => "PlayStation 5 controller", ControllerKind.SwitchPro => "Switch Pro controller", _ => "Xbox controller"
    };

    static void Add(HashSet<GamepadButton> to, int bits, params (int Bit, GamepadButton Button)[] map)
    {
        foreach (var (bit, button) in map) if ((bits & bit) != 0) to.Add(button);
    }

    /// <summary>Eight directions, clockwise from up. Between two, both are down.</summary>
    static void AddHat(HashSet<GamepadButton> to, int hat)
    {
        if (hat is 7 or 0 or 1) to.Add(GamepadButton.Up);
        if (hat is >= 1 and <= 3) to.Add(GamepadButton.Right);
        if (hat is >= 3 and <= 5) to.Add(GamepadButton.Down);
        if (hat is >= 5 and <= 7) to.Add(GamepadButton.Left);
    }

    /// <summary>The buttons that are down, or null when the report tells something else.</summary>
    /// <param name="bluetooth">The DualSense has the same report number with another layout on the cable and over Bluetooth.</param>
    public static IReadOnlySet<GamepadButton>? Read(ControllerKind kind, ReadOnlySpan<byte> r, bool bluetooth)
    {
        if (r.Length == 0) return null;
        int at = (kind, r[0], bluetooth) switch
        {
            (ControllerKind.PlayStation4, 0x01, _) => 5, (ControllerKind.PlayStation4, 0x11, _) => 7,
            // Until a game asks for more, the DualSense sends the short report of the DualShock 4 over Bluetooth.
            (ControllerKind.PlayStation5, 0x01, false) => 8, (ControllerKind.PlayStation5, 0x01, true) => 5, (ControllerKind.PlayStation5, 0x31, _) => 9,
            (ControllerKind.SwitchPro, 0x3F, _) => 1, (ControllerKind.SwitchPro, 0x30, _) => 3,
            _ => -1
        };
        if (at < 0 || r.Length < at + 3) return null;
        var down = new HashSet<GamepadButton>();
        int a = r[at], b = r[at + 1], c = r[at + 2];
        if (kind != ControllerKind.SwitchPro)
        {
            AddHat(down, a & 15);
            Add(down, a, (0x10, GamepadButton.Square), (0x20, GamepadButton.Cross), (0x40, GamepadButton.Circle), (0x80, GamepadButton.Triangle));
            Add(down, b, (0x01, GamepadButton.L1), (0x02, GamepadButton.R1), (0x04, GamepadButton.L2), (0x08, GamepadButton.R2),
                (0x10, GamepadButton.Share), (0x20, GamepadButton.Options), (0x40, GamepadButton.L3), (0x80, GamepadButton.R3));
            Add(down, c, (0x01, GamepadButton.Ps), (0x02, GamepadButton.Touchpad));
        }
        else if (r[0] == 0x3F)
        {
            Add(down, a, (0x01, GamepadButton.Cross), (0x02, GamepadButton.Circle), (0x04, GamepadButton.Square), (0x08, GamepadButton.Triangle),
                (0x10, GamepadButton.L1), (0x20, GamepadButton.R1), (0x40, GamepadButton.L2), (0x80, GamepadButton.R2));
            Add(down, b, (0x01, GamepadButton.Share), (0x02, GamepadButton.Options), (0x04, GamepadButton.L3), (0x08, GamepadButton.R3), (0x10, GamepadButton.Ps), (0x20, GamepadButton.Touchpad));
            AddHat(down, c & 15);
        }
        else
        {
            Add(down, a, (0x01, GamepadButton.Square), (0x02, GamepadButton.Triangle), (0x04, GamepadButton.Cross), (0x08, GamepadButton.Circle), (0x40, GamepadButton.R1), (0x80, GamepadButton.R2));
            Add(down, b, (0x01, GamepadButton.Share), (0x02, GamepadButton.Options), (0x04, GamepadButton.R3), (0x08, GamepadButton.L3), (0x10, GamepadButton.Ps), (0x20, GamepadButton.Touchpad));
            Add(down, c, (0x01, GamepadButton.Down), (0x02, GamepadButton.Up), (0x04, GamepadButton.Right), (0x08, GamepadButton.Left), (0x40, GamepadButton.L1), (0x80, GamepadButton.L2));
        }
        return down;
    }

    /// <summary>The buttons and triggers as the XInput functions of Windows give them. A trigger counts as pressed past half way, and as let go a little higher up.</summary>
    public static IReadOnlySet<GamepadButton> ReadXbox(int buttons, byte leftTrigger, byte rightTrigger, IReadOnlySet<GamepadButton> before)
    {
        var down = new HashSet<GamepadButton>();
        Add(down, buttons, (0x0001, GamepadButton.Up), (0x0002, GamepadButton.Down), (0x0004, GamepadButton.Left), (0x0008, GamepadButton.Right), (0x0010, GamepadButton.Options), (0x0020, GamepadButton.Share),
            (0x0040, GamepadButton.L3), (0x0080, GamepadButton.R3), (0x0100, GamepadButton.L1), (0x0200, GamepadButton.R1), (0x0400, GamepadButton.Ps),
            (0x1000, GamepadButton.Cross), (0x2000, GamepadButton.Circle), (0x4000, GamepadButton.Square), (0x8000, GamepadButton.Triangle));
        if (leftTrigger > (before.Contains(GamepadButton.L2) ? 100 : 127)) down.Add(GamepadButton.L2);
        if (rightTrigger > (before.Contains(GamepadButton.R2) ? 100 : 127)) down.Add(GamepadButton.R2);
        return down;
    }

    /// <summary>All buttons as values, numbered in the order of <see cref="GamepadButton"/>.</summary>
    public static IReadOnlyList<BoxValue> Values(IReadOnlySet<GamepadButton> down) => [.. Enum.GetValues<GamepadButton>().Select(b => new BoxValue((uint)b, down.Contains(b) ? 1 : 0, 0, 1))];
}

/// <summary>Keeps one game controller connected and turns its buttons into macros. Games go on seeing the buttons too.</summary>
public sealed class ControllerSession(IBoxFinder finder, MacroPlayer player, DeviceSetup setup)
    : BoxSession(finder, player, setup, DeviceIds.Controller, "game controller", "Game controller not found. Connect it with a cable or over Bluetooth.")
{
    protected override string Title(int product) => Controllers.TitleOf((ControllerKind)product);
    /// <summary>What is held while the controller connects, such as the button that switches it on, is not a press.</summary>
    protected override bool CanRestDown(string id) => true;
    protected override IEnumerable<(string Id, bool Down)> Read(BoxValue value, Func<string, bool> wasDown) => [(((GamepadButton)value.Usage).ToString(), value.Value != 0)];
}
