namespace DeviceMacro.Core;

/// <summary>The kinds of game controllers that can start macros.</summary>
public enum ControllerKind { Xbox, PlayStation4, PlayStation5, SwitchPro, Steam2015, Steam, EightBitDo, LogitechPad }

/// <summary>
/// Reads the reports of common game controllers. The layouts are from the Linux kernel (hid-playstation, hid-nintendo) and
/// https://github.com/dekuNukem/Nintendo_Switch_Reverse_Engineering. The Steam Controllers are from the kernel's hid-steam and from SDL. Buttons go by their place, so the lowest of the four is always Cross.
/// </summary>
public static class Controllers
{
    public const int Sony = 0x054C, Nintendo = 0x057E, Microsoft = 0x045E, Valve = 0x28DE;

    public static readonly IReadOnlyList<(GamepadButton Button, string Name)> Names =
    [
        (GamepadButton.Cross, "Cross / A"), (GamepadButton.Circle, "Circle / B"), (GamepadButton.Square, "Square / X"), (GamepadButton.Triangle, "Triangle / Y"),
        (GamepadButton.L1, "L1 / LB"), (GamepadButton.R1, "R1 / RB"), (GamepadButton.L2, "L2 / LT"), (GamepadButton.R2, "R2 / RT"),
        (GamepadButton.L3, "L3 / LS"), (GamepadButton.R3, "R3 / RS"),
        (GamepadButton.Up, "Arrow up"), (GamepadButton.Down, "Arrow down"), (GamepadButton.Left, "Arrow left"), (GamepadButton.Right, "Arrow right"),
        (GamepadButton.Options, "Options / Menu"), (GamepadButton.Share, "Share / View"), (GamepadButton.Ps, "PS / Xbox button"), (GamepadButton.Touchpad, "Touchpad")
    ];
    public static string NameOf(GamepadButton b) => Names.First(n => n.Button == b).Name;

    /// <summary>What only some controllers have: the Steam Controllers, and the back buttons also the DualSense Edge and many from 8BitDo, whose 64 has the C buttons.</summary>
    public static readonly IReadOnlyList<(GamepadButton Button, string Name)> Extras =
    [
        (GamepadButton.L4, "L4, back left"), (GamepadButton.R4, "R4, back right"), (GamepadButton.L5, "L5, back left, lower"), (GamepadButton.R5, "R5, back right, lower"),
        (GamepadButton.Quick, "Quick access"), (GamepadButton.PadLeft, "Left pad pressed"), (GamepadButton.PadRight, "Right pad pressed"),
        (GamepadButton.CUp, "C up"), (GamepadButton.CDown, "C down"), (GamepadButton.CLeft, "C left"), (GamepadButton.CRight, "C right")
    ];

    public static readonly IReadOnlyList<BoxControl> Controls = [.. Names.Concat(Extras).Select(n => new BoxControl(n.Button.ToString(), n.Name))];
    public static BoxControl Find(string id) => Controls.First(c => c.Id == id);

    public static ControllerKind? KindOf(int vendor, int product) => (vendor, product) switch
    {
        // The two DualShock 4 models and Sony's wireless adapter, then DualSense and DualSense Edge.
        (Sony, 0x05C4 or 0x09CC or 0x0BA0) => ControllerKind.PlayStation4,
        (Sony, 0x0CE6 or 0x0DF2) => ControllerKind.PlayStation5,
        (Nintendo, 0x2009) => ControllerKind.SwitchPro,
        // The cable and the receiver of the first Steam Controller, then the cable, Bluetooth, the puck and the receiver in a Steam Machine.
        (Valve, 0x1102 or 0x1142) => ControllerKind.Steam2015,
        (Valve, 0x1302 or 0x1303 or 0x1304 or 0x1305) => ControllerKind.Steam,
        _ => PadMap.Find(vendor, product)?.Kind
    };

    /// <summary>The report with the controller's own Bluetooth address, or null when it has none. Known from the Linux kernel (hid-playstation).</summary>
    public static byte? AddressReport(ControllerKind? kind) => kind switch { ControllerKind.PlayStation4 => 0x12, ControllerKind.PlayStation5 => 0x09, _ => null };

    /// <summary>The address in that report, or null when it is not there.</summary>
    public static string? ReadAddress(byte[] report)
    {
        if (report.Length < 7) return null;
        var address = report[1..7];
        Array.Reverse(address);
        return address.All(b => b == address[0]) ? null : Convert.ToHexString(address);
    }

    public static string TitleOf(ControllerKind kind) => kind switch
    {
        ControllerKind.PlayStation4 => "PlayStation 4 controller", ControllerKind.PlayStation5 => "PlayStation 5 controller", ControllerKind.SwitchPro => "Switch Pro controller", ControllerKind.Steam2015 => "Steam Controller (2015)", ControllerKind.Steam => "Steam Controller", ControllerKind.EightBitDo => "8BitDo controller", ControllerKind.LogitechPad => "Logitech gamepad", _ => "Xbox controller"
    };

    static void Add(HashSet<GamepadButton> to, int bits, params (int Bit, GamepadButton Button)[] map)
    {
        foreach (var (bit, button) in map) if ((bits & bit) != 0) to.Add(button);
    }

    /// <summary>Eight directions, clockwise from up. Between two, both are down.</summary>
    internal static void AddHat(HashSet<GamepadButton> to, int hat)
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
        if (kind is ControllerKind.Steam or ControllerKind.Steam2015) return ReadSteam(kind, r);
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
            // Only the DualSense Edge has these. In the shorter reports the same bits count the reports.
            if (kind == ControllerKind.PlayStation5 && at > 5) Add(down, c, (0x40, GamepadButton.L4), (0x80, GamepadButton.R4));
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

    static HashSet<GamepadButton>? ReadSteam(ControllerKind kind, ReadOnlySpan<byte> r)
    {
        var down = new HashSet<GamepadButton>();
        if (kind == ControllerKind.Steam)
        {
            if (r[0] is not (0x42 or 0x45 or 0x47) || r.Length < 10) return null;
            int b = r[2] | r[3] << 8 | r[4] << 16 | r[5] << 24;
            Add(down, b, (0x1, GamepadButton.Cross), (0x2, GamepadButton.Circle), (0x4, GamepadButton.Square), (0x8, GamepadButton.Triangle), (0x10, GamepadButton.Quick),
                (0x20, GamepadButton.R3), (0x40, GamepadButton.Share), (0x80, GamepadButton.R4), (0x100, GamepadButton.R5), (0x200, GamepadButton.R1),
                (0x400, GamepadButton.Down), (0x800, GamepadButton.Right), (0x1000, GamepadButton.Left), (0x2000, GamepadButton.Up), (0x4000, GamepadButton.Options), (0x8000, GamepadButton.L3),
                (0x10000, GamepadButton.Ps), (0x20000, GamepadButton.L4), (0x40000, GamepadButton.L5), (0x80000, GamepadButton.L1),
                (0x400000, GamepadButton.PadRight), (0x800000, GamepadButton.R2), (0x4000000, GamepadButton.PadLeft), (0x8000000, GamepadButton.L2));
            return down;
        }
        // Windows puts a zero in front, for the number that these reports don't have.
        if (r.Length > 64) r = r[1..];
        if (r.Length < 13 || r[0] != 1 || r[2] != 1) return null;
        // The left pad has no arrows printed on it, but works as them. The levers on the back are L4 and R4.
        Add(down, r[8] | r[9] << 8 | r[10] << 16, (0x1, GamepadButton.R2), (0x2, GamepadButton.L2), (0x4, GamepadButton.R1), (0x8, GamepadButton.L1),
            (0x10, GamepadButton.Triangle), (0x20, GamepadButton.Circle), (0x40, GamepadButton.Square), (0x80, GamepadButton.Cross),
            (0x100, GamepadButton.Up), (0x200, GamepadButton.Right), (0x400, GamepadButton.Left), (0x800, GamepadButton.Down),
            (0x1000, GamepadButton.Share), (0x2000, GamepadButton.Ps), (0x4000, GamepadButton.Options), (0x8000, GamepadButton.L4),
            (0x10000, GamepadButton.R4), (0x40000, GamepadButton.PadRight), (0x400000, GamepadButton.L3));
        return down;
    }

    /// <summary>
    /// The sticks and triggers of a Steam Controller, or what they were before when the report tells something else. The first one has a pad for its right stick.
    /// </summary>
    public static PadMotion ReadMotion(ControllerKind kind, ReadOnlySpan<byte> r, PadMotion before)
    {
        static double At(ReadOnlySpan<byte> r, int at) => Math.Max(-1, (short)(r[at] | r[at + 1] << 8) / 32767.0);
        if (kind is ControllerKind.PlayStation4 or ControllerKind.PlayStation5 or ControllerKind.SwitchPro) return ReadSticks(kind, r, before);
        if (kind == ControllerKind.Steam)
            return r.Length < 18 || r[0] is not (0x42 or 0x45 or 0x47) ? before : new(At(r, 10), At(r, 12), At(r, 14), At(r, 16), Math.Max(0, At(r, 6)), Math.Max(0, At(r, 8)));
        if (r.Length > 64) r = r[1..];
        if (kind != ControllerKind.Steam2015 || r.Length < 24 || r[0] != 1 || r[2] != 1) return before;
        // The stick and the left pad share a place. With both in use they take turns.
        bool pad = (r[10] & 0x08) != 0, both = (r[10] & 0x80) != 0;
        var (x, y) = !pad ? (At(r, 16), At(r, 18)) : both ? (before.LeftX, before.LeftY) : (0, 0);
        return new(x, y, At(r, 20), At(r, 22), r[11] / 255.0, r[12] / 255.0);
    }

    /// <summary>The same places over the cable and over Bluetooth, after the bytes that differ.</summary>
    static PadMotion ReadSticks(ControllerKind kind, ReadOnlySpan<byte> r, PadMotion before)
    {
        static double Turned(int value, int middle, double reach) => Math.Clamp((value - middle) / reach, -1, 1);
        if (r.Length < 12) return before;
        if (kind == ControllerKind.SwitchPro)
        {
            // Two numbers of 12 bits for each stick. The ends are not the same in all of them, and these are well inside.
            if (r[0] != 0x30) return before;
            return new(Turned(r[6] | (r[7] & 15) << 8, 2048, 1500), Turned(r[7] >> 4 | r[8] << 4, 2048, 1500), Turned(r[9] | (r[10] & 15) << 8, 2048, 1500), Turned(r[10] >> 4 | r[11] << 4, 2048, 1500), 0, 0);
        }
        int at = (kind, r[0]) switch { (_, 0x01) => 1, (ControllerKind.PlayStation4, 0x11) => 3, (ControllerKind.PlayStation5, 0x31) => 2, _ => -1 };
        // Down is the bigger number.
        return at < 0 ? before : new(Turned(r[at], 128, 127), -Turned(r[at + 1], 128, 127), Turned(r[at + 2], 128, 127), -Turned(r[at + 3], 128, 127), 0, 0);
    }

    /// <summary>What a button is in games when nothing else is chosen for it, or null when games have no such button.</summary>
    public static GamepadButton? OwnButton(ControllerKind? kind, GamepadButton b) => b switch
    {
        // The first Steam Controller has a pad for its right stick, which is pressed the same way.
        GamepadButton.PadRight when kind == ControllerKind.Steam2015 => GamepadButton.R3,
        _ => Names.Any(n => n.Button == b) ? b : null
    };

    /// <summary>
    /// Whether a receiver's report comes from a controller that is on. One lying on the table may tell only about its battery.
    /// </summary>
    public static bool IsHere(ControllerKind kind, ReadOnlySpan<byte> r)
    {
        if (Read(kind, r, false) != null) return true;
        if (kind == ControllerKind.Steam) return r.Length > 1 && (r[0] == 0x43 || r[0] is 0x46 or 0x79 && r[1] == 2);
        if (r.Length > 64) r = r[1..];
        return kind == ControllerKind.Steam2015 && r.Length > 4 && r[0] == 1 && (r[2] == 4 || r[2] == 3 && r[4] == 2);
    }

    /// <summary>Asks a receiver if its controller is on. The answer is read back from the same feature report.</summary>
    public static byte[] SteamAsk(ControllerKind kind) => [(byte)(kind == ControllerKind.Steam ? 2 : 0), 0xB4];

    /// <summary>Null when the answer is to something else.</summary>
    public static bool? SteamAnswer(ReadOnlySpan<byte> r) => r.Length > 3 && r[1] == 0xB4 && r[2] >= 1 ? r[3] == 2 : null;

    /// <summary>A receiver tells that its controller was switched off.</summary>
    public static bool IsGoodbye(ControllerKind kind, ReadOnlySpan<byte> r)
    {
        if (kind == ControllerKind.Steam) return r.Length > 1 && r[0] is 0x46 or 0x79 && r[1] == 1;
        if (r.Length > 64) r = r[1..];
        return kind == ControllerKind.Steam2015 && r.Length > 4 && r[0] == 1 && r[2] == 3 && r[4] == 1;
    }

    /// <summary>Without Steam, a Steam Controller works as a mouse and keyboard. These feature reports turn that off or back on.</summary>
    public static IReadOnlyList<byte[]> SteamMouse(ControllerKind kind, bool on) => (kind, on) switch
    {
        (ControllerKind.Steam, _) => [[1, 0x87, 3, 9, (byte)(on ? 1 : 0), 0]],
        (ControllerKind.Steam2015, true) => [[0, 0x85], [0, 0x8E]],
        (ControllerKind.Steam2015, false) => [[0, 0x81], [0, 0x87, 6, 7, 7, 0, 8, 7, 0]],
        _ => []
    };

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

/// <summary>
/// The buttons of a controller that is read the way it describes itself, by their numbers from 1. These are the modes that Windows does not take for an Xbox
/// controller: D on 8BitDo and Logitech. The numbers are from SDL and https://github.com/mdqinc/SDL_GameControllerDB.
/// </summary>
public sealed record PadMap(ControllerKind Kind, IReadOnlyList<(int Number, GamepadButton Button)> Buttons, bool HasC = false)
{
    const uint ButtonPage = 0x0009_0000, Hat = 0x0001_0039, Z = 0x0001_0032, Rz = 0x0001_0035;

    static readonly (int, GamepadButton)[] Bitdo =
        [(7, GamepadButton.L1), (8, GamepadButton.R1), (9, GamepadButton.L2), (10, GamepadButton.R2), (11, GamepadButton.Share), (12, GamepadButton.Options), (13, GamepadButton.Ps), (14, GamepadButton.L3), (15, GamepadButton.R3)],
        // The names on the controller are either Nintendo's, with A on the right, or Xbox's, with A at the bottom.
        AOnTheRight = [(1, GamepadButton.Circle), (2, GamepadButton.Cross), (4, GamepadButton.Triangle), (5, GamepadButton.Square)],
        ABelow = [(1, GamepadButton.Cross), (2, GamepadButton.Circle), (4, GamepadButton.Square), (5, GamepadButton.Triangle)],
        TwoBack = [(6, GamepadButton.L4), (3, GamepadButton.R4)],
        FourBack = [(17, GamepadButton.L4), (18, GamepadButton.R4), (6, GamepadButton.L5), (3, GamepadButton.R5)];

    static readonly PadMap Sn30Pro = new(ControllerKind.EightBitDo, [.. Bitdo, .. AOnTheRight, (3, GamepadButton.Ps)]), Pro2 = new(ControllerKind.EightBitDo, [.. Bitdo, .. AOnTheRight, .. TwoBack]),
        Pro3 = new(ControllerKind.EightBitDo, [.. Bitdo, .. AOnTheRight, .. FourBack]), Ultimate = new(ControllerKind.EightBitDo, [.. Bitdo, .. ABelow, .. FourBack]),
        SixtyFour = new(ControllerKind.EightBitDo, [.. Bitdo, .. ABelow], true),
        Logitech = new(ControllerKind.LogitechPad, [(1, GamepadButton.Square), (2, GamepadButton.Cross), (3, GamepadButton.Circle), (4, GamepadButton.Triangle), (5, GamepadButton.L1), (6, GamepadButton.R1), (7, GamepadButton.L2), (8, GamepadButton.R2),
            (9, GamepadButton.Share), (10, GamepadButton.Options), (11, GamepadButton.L3), (12, GamepadButton.R3)]);

    public static PadMap? Find(int vendor, int product) => (vendor, product) switch
    {
        (0x2DC8, 0x6001 or 0x6101) => Sn30Pro,
        (0x2DC8, 0x6003 or 0x6006) => Pro2,
        (0x2DC8, 0x6009) => Pro3,
        // Ultimate 2 over Bluetooth and with its receiver, then Ultimate 3C+.
        (0x2DC8, 0x6011 or 0x6012 or 0x2067) => Ultimate,
        (0x2DC8, 0x3019) => SixtyFour,
        // F310 and F710.
        (0x046D, 0xC216 or 0xC219) => Logitech,
        _ => null
    };

    /// <summary>The sticks, or what they were before when the report tells something else.</summary>
    public PadMotion ReadMotion(IReadOnlyList<BoxValue> report, PadMotion before)
    {
        double? At(uint usage) => report.FirstOrDefault(v => v.Usage == usage) is { } v && v.Most > v.Least ? Math.Clamp(2.0 * (v.Value - v.Least) / (v.Most - v.Least) - 1, -1, 1) : null;
        return At(0x0001_0030) is { } x && At(0x0001_0031) is { } y ? new(x, -y, HasC ? 0 : At(Z) ?? 0, HasC ? 0 : -At(Rz) ?? 0, 0, 0) : before;
    }

    /// <summary>The buttons that are down, or null when the report tells something else.</summary>
    public IReadOnlySet<GamepadButton>? Read(IReadOnlyList<BoxValue> report)
    {
        if (report.All(v => v.Usage >> 16 != ButtonPage >> 16)) return null;
        var down = new HashSet<GamepadButton>();
        foreach (var v in report)
            if (v.Usage == Hat) Controllers.AddHat(down, v.Value - v.Least);
            else if (v.Value != 0 && v.Usage >> 16 == ButtonPage >> 16) down.UnionWith(Buttons.Where(b => b.Number == (v.Usage & 0xFFFF)).Select(b => b.Button));
            // The four C buttons are told as a stick that is pushed to its edge.
            else if (HasC && v.Usage is (Z or Rz) && v.Most > v.Least)
            {
                double share = (double)(v.Value - v.Least) / (v.Most - v.Least);
                if (share < 0.25) down.Add(v.Usage == Z ? GamepadButton.CLeft : GamepadButton.CUp);
                else if (share > 0.75) down.Add(v.Usage == Z ? GamepadButton.CRight : GamepadButton.CDown);
            }
        return down;
    }
}

/// <summary>Where the sticks are, from -1 to 1 with right and up positive, and how deep the triggers are, from 0 to 1.</summary>
public readonly record struct PadMotion(double LeftX, double LeftY, double RightX, double RightY, double LeftPull, double RightPull);

/// <summary>A link that also tells about the sticks and triggers.</summary>
public interface IMotionLink : IBoxLink
{
    /// <summary>Arrives on a background thread, up to hundreds of times a second.</summary>
    event Action<PadMotion>? Moved;
}

/// <summary>Keeps one game controller connected and turns its buttons into macros. Games go on seeing the buttons too.</summary>
public sealed class ControllerSession(IBoxFinder finder, MacroPlayer player, DeviceSetup setup, bool quiet = false, bool passOn = true, string device = DeviceIds.Controller)
    : BoxSession(finder, player, setup, device, "game controller", "Game controller not found. Connect it with a cable or over Bluetooth.")
{
    /// <summary>The Steam Controller turns its mouse and keyboard on again by itself, so it is told in turns.</summary>
    const int Again = 2500;
    readonly Lock _turning = new();
    volatile bool _quiet = quiet;
    bool _told;
    long _toldAt;

    public bool IsSteam => Kind is ControllerKind.Steam or ControllerKind.Steam2015;
    /// <summary>The controller that is connected, or was last.</summary>
    public ControllerKind? Kind { get; private set; }
    /// <summary>A Steam Controller stops working as a mouse and keyboard while it is used here.</summary>
    public bool Quiet
    {
        get => _quiet;
        set { _quiet = value; Wake(); }
    }
    /// <summary>A button or a macro has changed <see cref="Quiet"/>.</summary>
    public event Action? QuietTurned;

    /// <summary>On means that the Steam Controller works as a mouse and keyboard.</summary>
    public void TurnMouse(Turn turn)
    {
        if (!Status.Connected || !IsSteam) throw new InvalidOperationException("No Steam Controller is connected.");
        lock (_turning) Quiet = turn switch { Turn.On => false, Turn.Off => true, _ => !_quiet };
        QuietTurned?.Invoke();
    }

    // Games see other controllers themselves, but not this one without Steam. So its buttons, sticks and triggers go on to the controller that macros press.
    const int TryAgain = 15_000;
    readonly Lock _passing = new();
    volatile bool _passOn = passOn;
    IReadOnlySet<GamepadButton> _held = new HashSet<GamepadButton>();
    /// <summary>What was held when the controller connected, such as the button that switches it on. Null before the first report.</summary>
    HashSet<GamepadButton>? _resting;
    PadMotion _motion;
    bool _passes, _plugged;
    long _triedAt;
    GamepadLook _pluggedLook;

    /// <summary>Whether games see a Steam Controller as a game controller, with the buttons that nothing else is chosen for.</summary>
    public bool PassOn
    {
        get => _passOn;
        set { _passOn = value; Wake(); }
    }
    /// <summary>Why games can't see the Steam Controller, or null.</summary>
    public string? PassProblem { get; private set; }
    public event Action? PassChanged;

    protected override void Begin(IBoxLink link)
    {
        (_told, Kind) = (false, (ControllerKind)link.Product);
        _mouse.Use(Setup.Sticks);
        lock (_passing) (_resting, _motion, _plugged, _triedAt) = (null, default, false, 0);
        if (link is IMotionLink m)
            m.Moved += now =>
            {
                lock (_passing)
                {
                    _motion = now;
                    Pass();
                }
                _mouse.Move(now);
            };
    }

    protected override void Look(IReadOnlyList<BoxValue> report)
    {
        var down = report.Where(v => v.Value != 0).Select(v => (GamepadButton)v.Usage).ToHashSet();
        lock (_passing)
        {
            if (_resting == null) _resting = [.. down];
            else _resting.IntersectWith(down);
            _held = down;
            Pass();
        }
    }

    readonly StickMover _mouse = new(player);

    public override void SetUp(DeviceSetup now)
    {
        base.SetUp(now);
        _mouse.Use(now.Sticks);
        lock (_passing) Pass();
    }

    public override void Dispose()
    {
        _mouse.Dispose();
        base.Dispose();
    }

    protected override void Released()
    {
        _mouse.Move(default);
        lock (_passing)
        {
            (_held, _motion) = (new HashSet<GamepadButton>(), default);
            if (_passes) Player.Gamepad?.Follow(null);
        }
    }

    /// <summary>A button with a macro, or one that is disabled, is not passed on.</summary>
    void Pass()
    {
        if (!_passes) return;
        var setup = Setup.Buttons;
        bool Own(GamepadButton b) => !setup.ContainsKey(b.ToString());
        var down = _held.Where(b => Own(b) && _resting?.Contains(b) != true).Select(b => Controllers.OwnButton(Kind, b)).OfType<GamepadButton>().ToHashSet();
        var depths = new Dictionary<GamepadAxis, double>();
        void Tilt(double at, GamepadAxis more, GamepadAxis less)
        {
            if (at != 0) depths[at > 0 ? more : less] = Math.Abs(at);
        }
        void Pull(double depth, GamepadAxis axis, GamepadButton button)
        {
            if (!Own(button) || depth <= 0) return;
            depths[axis] = depth;
            down.Remove(button);
        }
        // Sticks that move the mouse do nothing in games.
        if (Setup.Sticks?.On != true)
        {
            Tilt(_motion.LeftX, GamepadAxis.LeftStickRight, GamepadAxis.LeftStickLeft);
            Tilt(_motion.LeftY, GamepadAxis.LeftStickUp, GamepadAxis.LeftStickDown);
            Tilt(_motion.RightX, GamepadAxis.RightStickRight, GamepadAxis.RightStickLeft);
            Tilt(_motion.RightY, GamepadAxis.RightStickUp, GamepadAxis.RightStickDown);
        }
        Pull(_motion.LeftPull, GamepadAxis.L2, GamepadButton.L2);
        Pull(_motion.RightPull, GamepadAxis.R2, GamepadButton.R2);
        Player.Gamepad?.Follow(new(down, depths));
    }

    /// <summary>Runs on the session's thread, because plugging a controller in takes a moment.</summary>
    void PlugIn()
    {
        if (Player.Gamepad is not { } pad) return;
        bool wanted = IsSteam && _passOn, was;
        lock (_passing) (was, _passes) = (_passes, wanted);
        string? problem = null;
        if (!wanted)
        {
            if (was) pad.ReleaseOwn();
            _plugged = false;
        }
        // Once it has been there, only the person takes it out. The other kind comes in its place.
        else if (!_plugged || _pluggedLook != pad.Look)
        {
            problem = PassProblem;
            if (_triedAt == 0 || _pluggedLook != pad.Look || Environment.TickCount64 - _triedAt >= TryAgain)
            {
                (_triedAt, _pluggedLook) = (Environment.TickCount64, pad.Look);
                try
                {
                    pad.PlugOwn();
                    (_plugged, problem) = (true, null);
                }
                catch (InvalidOperationException e) { problem = e.Message; }
            }
        }
        lock (_passing) Pass();
        if (problem == PassProblem) return;
        PassProblem = problem;
        if (problem != null) Say($"game controller: games can't see it: {problem}");
        PassChanged?.Invoke();
    }


    protected override void Work(IBoxLink link)
    {
        PlugIn();
        if (!IsSteam || !_quiet && !_told || _quiet && _told && Environment.TickCount64 - _toldAt < Again) return;
        foreach (var command in Controllers.SteamMouse((ControllerKind)link.Product, !_quiet)) link.Write(command);
        (_told, _toldAt) = (_quiet, Environment.TickCount64);
    }

    protected override void End(IBoxLink link)
    {
        if (!_told) return;
        foreach (var command in Controllers.SteamMouse((ControllerKind)link.Product, true)) link.Write(command);
    }

    protected override string Title(int product) => Controllers.TitleOf((ControllerKind)product);
    /// <summary>What is held while the controller connects, such as the button that switches it on, is not a press.</summary>
    protected override bool CanRestDown(string id) => true;
    protected override IEnumerable<(string Id, bool Down)> Read(BoxValue value, Func<string, bool> wasDown) => [(((GamepadButton)value.Usage).ToString(), value.Value != 0)];
}
