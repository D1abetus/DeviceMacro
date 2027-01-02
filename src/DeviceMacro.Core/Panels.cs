namespace DeviceMacro.Core;

/// <summary>How a device that is only listened to lays out its reports.</summary>
public enum PanelWay
{
    /// <summary>A list of bits, each of which is a button.</summary>
    Bits,
    /// <summary>The way the device itself describes its reports. Its buttons are numbered from one.</summary>
    Described
}

/// <summary>Where a button is in a report: the byte, counted so that the first after the report's number is 1, and its bit.</summary>
public sealed record PanelKey(string Id, string Name, int Byte, byte Mask);

/// <summary>A command that makes the G-keys stop typing F1, F2 and so on. The keyboard forgets it when it is unplugged.</summary>
public sealed record PanelStart(bool Feature, byte[] Report);

/// <summary>A keypad, jog wheel, knob, foot pedal or older gaming keyboard, whose own keys are told in reports of their own.</summary>
/// <param name="Report">The number of the report that has the keys, or 0 when the reports have no numbers.</param>
/// <param name="Length">How many bytes the report has at least, with its number.</param>
/// <param name="Rows">How many keys are on top of each other in a column, or 0 when the keys go from left to right.</param>
/// <param name="Jog">The byte with a wheel that turns without end, and counts from 0 to 255 and over again.</param>
/// <param name="Spin">The byte that tells how many steps a knob has turned since the last report.</param>
/// <param name="Ring">The byte of a ring or lever that springs back to the middle, which is zero.</param>
/// <param name="StickAt">The first of the two bytes of a small stick, which are 0 to 255.</param>
/// <param name="MostKind">X-keys number their reports in their second byte. Higher ones than this are answers and not keys.</param>
public sealed record PanelModel(string Name, int Vendor, int[] Products, IReadOnlyList<PanelKey> Keys, PanelWay Way = PanelWay.Bits, byte Report = 0, int Length = 2, int Rows = 0,
    int Jog = 0, int Spin = 0, int Ring = 0, int StickAt = 0, int MostKind = 0, PanelStart? Start = null, bool IsKeyboard = false)
{
    public bool Has(string id) => Keys.Any(k => k.Id == id) || Turns.Any(t => t.Id == id);
    /// <summary>What can be turned or tilted.</summary>
    public IReadOnlyList<BoxControl> Turns =>
    [
        .. Jog + Spin > 0 ? Panels.Wheel : [],
        .. Ring > 0 ? Panels.Spring : [],
        .. StickAt > 0 ? Panels.Tilts : []
    ];
}

/// <summary>
/// Keypads, jog wheels, knobs, foot pedals and older Logitech gaming keyboards. They are only listened to, and only the keyboards get one command
/// (<see cref="PanelStart"/>). The reports are facts from the Linux kernel (hid-lg-g15, hid-lg-g13, powermate), the xkeys project of SuperFlyTV (MIT),
/// and from people who have written down what a ShuttleXpress and an Infinity pedal send. None of these has been tried on a real one.
/// </summary>
public static class Panels
{
    public const int Logitech = 0x046D, Contour = 0x0B33, Griffin = 0x077D, PiEngineering = 0x05F3;

    internal static readonly BoxControl[] Wheel = [new("WheelLeft", "Dial turned left"), new("WheelRight", "Dial turned right")],
        Spring = [new("RingLeft", "Ring turned left"), new("RingRight", "Ring turned right")],
        Tilts = [new("StickUp", "Stick up"), new("StickLeft", "Stick left"), new("StickRight", "Stick right"), new("StickDown", "Stick down")];

    /// <summary>Keys in the order of the bits, from the lowest one of the first byte on.</summary>
    static IEnumerable<PanelKey> Row(int first, int bit, params string[] names) => names.Select((name, i) => Key(name, first + (bit + i) / 8, 1 << (bit + i) % 8));
    /// <summary>The id is the name without spaces, and never changes.</summary>
    static PanelKey Key(string name, int at, int mask) => new(name.Replace(" ", ""), name, at, (byte)mask);
    static string[] G(int from, int to) => [.. Enumerable.Range(from, to - from + 1).Select(n => $"G{n}")];
    static string[] Numbers(int from, int to) => [.. Enumerable.Range(from, to - from + 1).Select(n => $"Button {n}")];

    // --- Logitech: the G11 and the first G15 spread their keys over the whole report -----------------------
    static readonly PanelKey[] SplitG =
    [
        .. Enumerable.Range(0, 6).Select(i => Key($"G{i + 1}", i + 1, 1 << i)), .. Enumerable.Range(0, 6).Select(i => Key($"G{i + 7}", i + 2, 1 << i)),
        .. Enumerable.Range(0, 5).Select(i => Key($"G{i + 13}", i + 1, 4 << i)), Key("G18", 8, 0x40),
        .. Enumerable.Range(0, 3).Select(i => Key($"M{i + 1}", i + 6, 1 << i)), Key("MR", 7, 0x40)
    ];
    static readonly PanelKey[] SplitDisplay = [Key("Display key 1", 8, 0x80), .. Enumerable.Range(2, 4).Select(i => Key($"Display key {i}", i, 0x80))];

    static PanelModel Keyboard(string name, int[] products, byte report, int length, PanelStart start, IEnumerable<PanelKey> keys) =>
        new(name, Logitech, products, [.. keys], Report: report, Length: length, Start: start, IsKeyboard: true);
    static PanelStart Zeros(bool feature, byte report, int keys) => new(feature, [report, .. new byte[keys]]);

    // --- X-keys: the report begins with the number of the unit and the kind of the report, and then has a byte for each column ---
    /// <param name="off">Places without a key, counted down each column from one.</param>
    static PanelModel Xk(string name, int[] products, int columns, int rows, int[]? off = null, int jog = 0, int ring = 0, bool program = true) =>
        new($"X-keys {name}", PiEngineering, products,
        [
            .. from x in Enumerable.Range(0, columns) from y in Enumerable.Range(0, rows) let n = x * rows + y + 1 where off?.Contains(n) != true select Key($"Button {n}", 3 + x, 1 << y),
            .. program ? [Key("Program switch", 2, 1)] : Array.Empty<PanelKey>()
        ], Length: 3 + Math.Max(columns, Math.Max(jog, ring) - 2), Rows: rows, Ring: ring, Spin: jog, MostKind: 3);

    public static readonly IReadOnlyList<PanelModel> Models =
    [
        Keyboard("Logitech G11", [0xC225], 2, 9, Zeros(false, 2, 18), SplitG),
        Keyboard("Logitech G15", [0xC222], 2, 9, Zeros(false, 2, 18), [.. SplitG, .. SplitDisplay]),
        Keyboard("Logitech G15 (second version)", [0xC227], 2, 5, Zeros(false, 2, 6), [.. Row(1, 0, [.. G(1, 6), "M1", "M2"]), Key("M3", 2, 0x20), Key("MR", 2, 0x40)]),
        Keyboard("Logitech G510", [0xC22D, 0xC22E], 3, 5, Zeros(true, 1, 18),
            [.. Row(1, 0, G(1, 18)), .. Row(3, 4, "M1", "M2", "M3", "MR"), .. Row(4, 0, "Display key 1", "Display key 2", "Display key 3", "Display key 4", "Display key 5", "Headphones key", "Microphone key")]),
        Keyboard("Logitech G710+", [0xC24D], 3, 4, Zeros(true, 9, 12), [.. Row(1, 0, G(1, 6)), .. Row(2, 4, "M1", "M2", "M3", "MR")]),
        new("Logitech G13", Logitech, [0xC21C],
            [.. Row(3, 0, G(1, 22)), .. Row(6, 1, "Display key 1", "Display key 2", "Display key 3", "Display key 4", "M1", "M2", "M3"), .. Row(7, 0, "MR", "Thumb button left", "Thumb button down", "Stick pressed"), Key("Display menu key", 6, 1)],
            Report: 1, Length: 8, StickAt: 1),
        new("Contour ShuttleXpress", Contour, [0x0020], [.. Row(4, 4, Numbers(1, 5))], Length: 6, Jog: 2, Ring: 1),
        new("Contour ShuttlePRO v2", Contour, [0x0030], [.. Row(4, 0, Numbers(1, 15))], Length: 6, Jog: 2, Ring: 1),
        new("Griffin PowerMate", Griffin, [0x0410], [Key("Dial pressed", 1, 1)], Length: 3, Spin: 2),
        new("Infinity foot pedal", PiEngineering, [0x00FF], [Key("Left pedal", 1, 1), Key("Middle pedal", 1, 2), Key("Right pedal", 1, 4)], PanelWay.Described),
        Xk("XK-3 foot pedal", [1080, 1082], 1, 4, program: false) is var feet ? feet with { Keys = [Key("Left pedal", 3, 2), Key("Middle pedal", 3, 4), Key("Right pedal", 3, 8)], Rows = 0 } : null!,
        Xk("XK-4", [1127, 1129], 4, 1),
        Xk("XK-12 Jog and Shuttle", [1062, 1064], 4, 3, jog: 7, ring: 8),
        Xk("XK-12 Joystick", [1065, 1067], 4, 3),
        Xk("XK-24", [1027, 1029, 1404], 4, 6),
        Xk("XK-60", [1121, 1123, 1231, 1234], 10, 8),
        Xk("XK-68 Jog and Shuttle", [1114, 1116], 10, 8, [30, 31, 32, 38, 39, 40, 46, 47, 48, 54, 55, 56], 17, 18),
        Xk("XK-68 Joystick", [1117, 1119], 10, 8, [28, 29, 30, 36, 37, 38, 44, 45, 46, 52, 53, 54]),
        Xk("XK-80", [1089, 1091, 1217, 1220], 10, 8),
        Xk("XKE-64 Jog T-bar", [.. Enumerable.Range(1325, 7)], 10, 8, jog: 19, ring: 20),
        Xk("XKE-124 T-bar", [1275, 1278], 16, 8, [109, 110, 111, 112]),
        Xk("XKE-128", [1227, 1230], 16, 8, program: false),
        Xk("XBK-4x6", [.. Enumerable.Range(1365, 7)], 4, 6),
        Xk("XBK-3x6", [.. Enumerable.Range(1378, 7)], 3, 6),
        Xk("XBA-4x3 Jog and Shuttle", [.. Enumerable.Range(1388, 7)], 4, 3, jog: 13, ring: 14)
    ];

    public static PanelModel? Find(int vendor, int product) => Models.FirstOrDefault(m => m.Vendor == vendor && m.Products.Contains(product));
    public static PanelModel? Of(string? name) => name == null ? null : Models.FirstOrDefault(m => m.Name == name);

    /// <summary>The name of a button while the model is not known.</summary>
    public static string NameOf(string id) => Models.SelectMany(m => m.Keys).FirstOrDefault(k => k.Id == id)?.Name ?? Wheel.Concat(Spring).Concat(Tilts).FirstOrDefault(c => c.Id == id)?.Name ?? id;

    internal const uint KeyPage = 0xFF00_0000, WheelUsage = 0xFF01_0000, RingUsage = 0xFF01_0001, StickX = 0xFF01_0002, StickY = 0xFF01_0003, ButtonPage = 0x0009_0000;
    /// <summary>A small stick does nothing before it is this far from the middle, and ends when it is back at the other one.</summary>
    const int Tilted = 72, Back = 48;

    /// <summary>Which buttons a value tells about. A dial that has turned is pressed and let go at once.</summary>
    public static IEnumerable<(string Id, bool Down)> Read(BoxValue v, PanelModel model, Func<string, bool> wasDown)
    {
        switch (v.Usage)
        {
            case >= KeyPage and < WheelUsage: yield return (model.Keys[(int)(v.Usage - KeyPage)].Id, v.Value != 0); break;
            case > ButtonPage and var b when model.Way == PanelWay.Described && b - ButtonPage <= (uint)model.Keys.Count: yield return (model.Keys[(int)(b - ButtonPage) - 1].Id, v.Value != 0); break;
            case WheelUsage when v.Value != 0:
                string id = Wheel[v.Value > 0 ? 1 : 0].Id;
                yield return (id, true);
                yield return (id, false);
                break;
            case RingUsage:
                yield return ("RingLeft", v.Value < 0);
                yield return ("RingRight", v.Value > 0);
                break;
            case StickX or StickY:
                foreach (var (way, far) in v.Usage == StickX ? [("StickLeft", 128 - v.Value), ("StickRight", v.Value - 127)] : new[] { ("StickUp", 128 - v.Value), ("StickDown", v.Value - 127) })
                    yield return (way, far >= (wasDown(way) ? Back : Tilted));
                break;
        }
    }
}

/// <summary>Turns the reports of one device into values. It remembers where a wheel without an end was.</summary>
public sealed class PanelReader(PanelModel model)
{
    int? _jog;

    /// <param name="report">With its number first, or 0 when it has none.</param>
    public IReadOnlyList<BoxValue> Read(byte[] report)
    {
        if (report.Length < model.Length || report[0] != model.Report || model.MostKind > 0 && report[2] > model.MostKind) return [];
        var values = new List<BoxValue>(model.Keys.Count + 3);
        for (int i = 0; i < model.Keys.Count; i++) values.Add(new(Panels.KeyPage + (uint)i, (report[model.Keys[i].Byte] & model.Keys[i].Mask) != 0 ? 1 : 0, 0, 1));
        int turned = model.Spin > 0 ? (sbyte)report[model.Spin] : 0;
        if (model.Jog > 0)
        {
            int now = report[model.Jog];
            // The shorter way around. Where the wheel was before the first report is not known.
            turned = _jog is { } was ? (sbyte)(now - was) : 0;
            _jog = now;
        }
        if (turned != 0) values.Add(new(Panels.WheelUsage, turned, -128, 127));
        if (model.Ring > 0) values.Add(new(Panels.RingUsage, (sbyte)report[model.Ring], -128, 127));
        if (model.StickAt > 0) values.AddRange([new(Panels.StickX, report[model.StickAt], 0, 255), new(Panels.StickY, report[model.StickAt + 1], 0, 255)]);
        return values;
    }
}

/// <summary>A link to a <see cref="PanelModel"/>.</summary>
public interface IPanelLink : IBoxLink
{
    /// <summary>Gives a setting that the device keeps while it has power. The first byte is the report's number.</summary>
    void SetFeature(byte[] report);
}

/// <summary>Keeps a keypad, dial, pedal or older gaming keyboard connected and turns its buttons into macros.</summary>
public sealed class PanelSession(IBoxFinder finder, MacroPlayer player, DeviceSetup setup, string device = DeviceIds.Panel)
    : BoxSession(finder, player, setup, device, "keypad or dial", "Keypad, dial or pedal not found. Check its cable.")
{
    volatile PanelModel? _model;

    /// <summary>The one that is connected, or was last.</summary>
    public PanelModel? Model => _model;

    protected override void Begin(IBoxLink link)
    {
        _model = Panels.Find(link.Product >> 16, link.Product & 0xFFFF);
        if (_model?.Start is not { } start) return;
        try
        {
            if (!start.Feature) link.Write(start.Report);
            else if (link is IPanelLink panel) panel.SetFeature(start.Report);
            Say($"{_model.Name}: the G-keys no longer type F1, F2 and so on");
        }
        // The keys are still told, but they also type.
        catch (Exception e) when (e is IOException or InvalidOperationException or TimeoutException or NotSupportedException or UnauthorizedAccessException) { Say($"{_model.Name}: the G-keys go on typing F1, F2 and so on: {e.Message}"); }
    }

    protected override string Title(int product) => _model?.Name ?? base.Title(product);
    protected override IEnumerable<(string Id, bool Down)> Read(BoxValue value, Func<string, bool> wasDown) => _model is { } m ? Panels.Read(value, m, wasDown) : [];
}
