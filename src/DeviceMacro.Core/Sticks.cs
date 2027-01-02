namespace DeviceMacro.Core;

/// <summary>A steering wheel, shifter or flight stick that tells its buttons in ordinary reports.</summary>
/// <param name="Count">How many buttons it has, until its first report tells.</param>
/// <param name="Names">What is known of its buttons, by their numbers from 1. The others only have a number.</param>
/// <param name="Pedals">Which axis each pedal is. Empty when it has none, or when their places are not known.</param>
/// <param name="RestsLow">A pedal that is up gives its lowest value, and not its highest.</param>
/// <param name="Gears">Buttons that stay down while a gear is in.</param>
public sealed record StickModel(string Name, bool IsWheel, int Count, IReadOnlyDictionary<int, string>? Names = null, IReadOnlyDictionary<uint, string>? Pedals = null, bool RestsLow = false, IReadOnlyList<int>? Gears = null)
{
    public string NameOf(string id) =>
        Sticks.NumberOf(id) is { } n ? Names?.GetValueOrDefault(n) is { } name ? $"Button {n}, {name}" : $"Button {n}" : Sticks.Others.First(o => o.Id == id).Name;

    /// <summary>What the page shows besides the numbered buttons.</summary>
    public IReadOnlyList<BoxControl> Rest => [.. Sticks.Others.Where(o => !G27.IsPedal(o.Id) || Pedals?.Values.Contains(o.Id) == true)];
}

/// <summary>
/// Steering wheels, shifters and flight sticks other than the G27. Nothing is ever sent to them: they are read the way they describe themselves.
/// The numbers of the Logitech wheels are from SDL and the Linux kernel, and they and the others from https://docs.librecorsa.org/porting/wheel-hardware/,
/// the lists of linux-steering-wheels and SDL, and public lists of USB numbers. Pedals are left out when sources do not agree about them.
/// None of these has been tried on a real one, so a button always shows its number too.
/// </summary>
public static class Sticks
{
    public const int Logitech = 0x046D, Thrustmaster = 0x044F, Moza = 0x346E, Saitek = 0x06A3, Fanatec = 0x0EB7, MostButtons = 128;
    const uint ButtonPage = 0x0009_0000, Hat = 0x0001_0039, X = 0x0001_0030, Y = 0x0001_0031, Z = 0x0001_0032, Rx = 0x0001_0033, Ry = 0x0001_0034, Rz = 0x0001_0035, Slider = 0x0001_0036;

    internal static readonly IReadOnlyList<BoxControl> Others = [new("PadUp", "D-pad up"), new("PadLeft", "D-pad left"), new("PadRight", "D-pad right"), new("PadDown", "D-pad down"), .. G27.Feet];

    static Dictionary<int, string> Numbered(int first, params string[] names) => names.Select((name, i) => (Number: first + i, name)).ToDictionary(n => n.Number, n => n.name);
    static readonly string[] SixGears = ["1st gear", "2nd gear", "3rd gear", "4th gear", "5th gear", "6th gear"];

    static readonly Dictionary<int, string> PlayStationWheel = Numbered(1, ["cross", "square", "circle", "triangle", "right paddle", "left paddle", "R2", "L2", "Share", "Options", "R3", "L3", .. SixGears, "reverse", "plus", "minus", "dial right", "dial left", "dial pressed", "PS"]);
    static readonly Dictionary<int, string> XboxWheel = Numbered(1, ["A", "B", "X", "Y", "right paddle", "left paddle", "Menu", "View", "RSB", "LSB", "Xbox", "reverse", .. SixGears]);
    static readonly Dictionary<int, string> T248 = new()
    {
        [1] = "left paddle", [2] = "right paddle", [3] = "triangle", [4] = "square", [5] = "circle", [6] = "cross", [7] = "Create", [8] = "Options", [9] = "R2", [10] = "L2", [13] = "PS", [22] = "L3", [23] = "R3"
    };
    static readonly Dictionary<uint, string> LogitechPedals = new() { [Y] = "Clutch", [Z] = "Throttle", [Rz] = "Brake" }, XboxPedals = new() { [Y] = "Throttle", [Z] = "Brake", [Rz] = "Clutch" },
        // Logitech's driver tells the pedals of all its wheels in the same way.
        DriverPedals = new() { [Y] = "Throttle", [Rz] = "Brake", [Slider] = "Clutch" },
        ThrustmasterPedals = new() { [Y] = "Brake", [Rz] = "Throttle", [Slider] = "Clutch" }, MozaPedals = new() { [Z] = "Throttle", [Rz] = "Brake", [Slider] = "Clutch" },
        LatePedals = new() { [Rx] = "Throttle", [Ry] = "Brake", [Rz] = "Clutch" };
    static readonly Dictionary<int, string> FirstPaddles = new() { [1] = "paddle", [2] = "paddle" }, LatePaddles = new() { [5] = "paddle", [6] = "paddle" },
        MozaPaddles = new() { [13] = "left paddle", [14] = "right paddle" };

    static StickModel Wheel(string name, int count = 32) => new(name, true, count);
    static StickModel Stick(string name, int count = 32) => new(name, false, count);
    static StickModel OfThrustmaster(string name) => new($"Thrustmaster {name}", true, 16, FirstPaddles, ThrustmasterPedals);
    static StickModel OfMoza(string name) => new($"Moza {name}", true, MostButtons, MozaPaddles, MozaPedals, RestsLow: true);

    static readonly StickModel SolR = new("Thrustmaster Sol-R", false, 44);

    static readonly (int Vendor, int[] Products, StickModel Model)[] Known =
    [
        (Logitech, [0xC24F], new("Logitech G29", true, 25, PlayStationWheel, LogitechPedals, Gears: [.. Enumerable.Range(13, 7)])),
        (Logitech, [0xC266], new("Logitech G923", true, 25, PlayStationWheel, LogitechPedals, Gears: [.. Enumerable.Range(13, 7)])),
        (Logitech, [0xC262], new("Logitech G920", true, 18, XboxWheel, XboxPedals, Gears: [.. Enumerable.Range(12, 7)])),
        (Thrustmaster, [0xB696], new("Thrustmaster T248", true, 26, T248, ThrustmasterPedals)),
        (Thrustmaster, [0xB697], new("Thrustmaster T98", true, 16)),
        (Thrustmaster, [0xB660], new("Thrustmaster TH8S", true, 10, Numbered(1, [.. SixGears, "7th gear", "reverse"]), Gears: [.. Enumerable.Range(1, 8)])),
        (Thrustmaster, [0xB108], new("Thrustmaster T.Flight Hotas X", false, 12)),
        (Thrustmaster, [0x0422], SolR with { Name = "Thrustmaster Sol-R stick" }),
        (Thrustmaster, [0x042A], SolR with { Name = "Thrustmaster Sol-R left stick" }),
        // The second number is what newer firmware shows.
        (Moza, [0x0004, 0x0014], OfMoza("R5")),
        (Moza, [0x0000, 0x0010], OfMoza("R16 or R21")), (Moza, [0x0002, 0x0012], OfMoza("R9")), (Moza, [0x0005, 0x0015], OfMoza("R3")), (Moza, [0x0006, 0x0016], OfMoza("R12")),
        (Logitech, [0xC299], new("Logitech G25", true, 19, null, LogitechPedals)),
        (Logitech, [0xC29A], new("Logitech Driving Force GT", true, 21, null, new Dictionary<uint, string> { [Y] = "Throttle", [Z] = "Brake" })),
        (Logitech, [0xC298], Wheel("Logitech Driving Force Pro", 14)),
        (Logitech, [0xC295, 0xCA03], Wheel("Logitech MOMO", 10)),
        (Logitech, [0xC268, 0xC272, 0xC276], new("Logitech G PRO or RS50", true, 32, LatePaddles, LatePedals, RestsLow: true)),
        (Logitech, [0xC26D, 0xC26E], Wheel("Logitech G923 (Xbox)", 18) with { Names = XboxWheel, Gears = [.. Enumerable.Range(12, 7)] }),
        (Logitech, [0xC215], Stick("Logitech Extreme 3D PRO", 12)),
        (Thrustmaster, [0xB677], OfThrustmaster("T150")), (Thrustmaster, [0xB67F], OfThrustmaster("TMX")), (Thrustmaster, [0xB66D, 0xB66E, 0xB66F], OfThrustmaster("T300RS")),
        (Thrustmaster, [0xB65E], OfThrustmaster("T500RS")), (Thrustmaster, [0xB669], OfThrustmaster("TX")), (Thrustmaster, [0xB689], OfThrustmaster("TS-PC")), (Thrustmaster, [0xB692], OfThrustmaster("TS-XW")),
        (Thrustmaster, [0xB65A], Wheel("Thrustmaster F430", 16)),
        (Thrustmaster, [0xB695], Stick("Thrustmaster TSS handbrake", 16)),
        (Thrustmaster, [0xB10A], Stick("Thrustmaster T.16000M", 16)), (Thrustmaster, [0xB687], Stick("Thrustmaster TWCS throttle", 14)),
        (Thrustmaster, [0x0402], Stick("Thrustmaster Warthog stick", 19)), (Thrustmaster, [0x0404], Stick("Thrustmaster Warthog throttle", 32)),
        (Thrustmaster, [0x0400], Stick("Thrustmaster HOTAS Cougar", 32)), (Thrustmaster, [0xB351, 0xB352], Stick("Thrustmaster F16 MFD", 28)),
        (Saitek, [0x075C, 0x0255], Stick("Saitek X52", 34)), (Saitek, [0x0762], Stick("Saitek X52 Pro", 39)), (Saitek, [0x053C, 0x2541], Stick("Saitek X45")), (Saitek, [0x803F], Stick("Saitek X36")),
        (Saitek, [0x0BAC], Stick("Saitek Pro Flight Yoke", 23)), (Saitek, [0x0C2D], Stick("Saitek Pro Flight throttle quadrant", 9)), (Saitek, [0x0464], Stick("Saitek Cyborg Evo", 12)),
        (0x0738, [0x2221], Stick("Saitek X-56 stick")),
        (0x231D, [0x0126, 0x0127], Stick("VKB Gunfighter")),
        (0x3344, [0x4391, 0x8390, 0x0196], Stick("Virpil VPC stick or throttle")),
        (Fanatec, [0x0020], Wheel("Fanatec CSL DD or GT DD Pro")), (Fanatec, [0x0001], Wheel("Fanatec ClubSport V2")), (Fanatec, [0x0004], Wheel("Fanatec ClubSport V2.5")),
        (Fanatec, [0x0006, 0x0007], Wheel("Fanatec Podium DD1 or DD2")), (Fanatec, [0x0005, 0x0E03], Wheel("Fanatec CSL Elite")), (Fanatec, [0x0011], Wheel("Fanatec CSR Elite")),
        (0x0483, [0x0522], Wheel("Simagic Alpha")), (0x3670, [0x0500, 0x0501, 0x0502], Wheel("Simagic Alpha EVO")),
        (0x16D0, [0x0D5A], Wheel("Simucube 1")), (0x16D0, [0x0D5F, 0x0D60, 0x0D61], Wheel("Simucube 2")),
        (0x2433, [0xF300, 0xF301, 0xF303, 0xF306], Wheel("Asetek SimSports wheelbase")),
        (0x3416, [0x0301, 0x0302], Wheel("Cammus C5 or C12")),
        (0x11FF, [0x3245, 0x1212, 0x1112, 0x1211], Wheel("PXN V10 or V12")), (0x36E6, [0x400F], new("PXN VD6", true, 32, null, MozaPedals, RestsLow: true)),
        (0x0483, [0xA355], Wheel("VRS DirectForce Pro")), (0x1FC9, [0x804C], Wheel("SimXperience AccuForce")),
        (0x10F5, [0x7077], new("Turtle Beach VelocityOne Race", true, 32, LatePaddles, LatePedals, RestsLow: true))
    ];

    public static IEnumerable<(int Vendor, int Product)> Products => Known.SelectMany(k => k.Products.Select(p => (k.Vendor, p)));
    public static IEnumerable<StickModel> Models => Known.Select(k => k.Model);
    public static bool IsMaker(int vendor) => Known.Any(k => k.Vendor == vendor);

    /// <param name="product">What the device calls itself. The parts of the Sol-R series have many numbers, and not all of them are known.</param>
    public static StickModel? Find(int vendor, int product, string? name = null) =>
        Known.FirstOrDefault(k => k.Vendor == vendor && k.Products.Contains(product)).Model
        ?? (vendor == Thrustmaster && name?.Contains("Sol-R", StringComparison.OrdinalIgnoreCase) == true ? Named(name) : null);

    static StickModel Named(string name) => SolR with { Name = name.StartsWith("Thrustmaster", StringComparison.OrdinalIgnoreCase) ? name.Trim() : $"Thrustmaster {name.Trim()}" };

    /// <summary>The model that the settings remember by its name.</summary>
    public static StickModel? Of(string? name) => name == null ? null : Models.FirstOrDefault(m => m.Name == name) ?? Find(Thrustmaster, 0, name);

    /// <summary>Vendor and product as one number, for <see cref="IBoxLink.Product"/>.</summary>
    public static int Code(int vendor, int product) => vendor << 16 | product;

    public static bool IsStick(uint usage) => usage is 0x0001_0004 or 0x0001_0005 or 0x0001_0008;
    public static int? NumberOf(string id) => id.StartsWith('B') && int.TryParse(id.AsSpan(1), out int n) ? n : null;
    /// <summary>The name of a button while the model is not known.</summary>
    public static string NameOf(string id) => SolR.NameOf(id);

    internal static bool HasSteering(IEnumerable<BoxValue> report) => report.Any(v => v.Usage == X);
    internal static int CountOf(IEnumerable<BoxValue> report) => (int)report.Where(v => v.Usage is > ButtonPage and <= ButtonPage + MostButtons).Select(v => v.Usage - ButtonPage).DefaultIfEmpty().Max();
    internal static IReadOnlyDictionary<uint, string>? PedalsOf(StickModel model, IReadOnlyList<BoxValue> report) =>
        model is { Pedals: not null, RestsLow: false } && model.Name.StartsWith("Logitech") && report.Any(v => v.Usage == Slider) ? DriverPedals : model.Pedals;

    static readonly PedalPoints HalfWay = new();

    public static IEnumerable<(string Id, bool Down)> Read(BoxValue v, StickModel model, IReadOnlyDictionary<uint, string>? pedals, Func<string, bool> wasDown)
    {
        if (v.Usage is > ButtonPage and <= ButtonPage + MostButtons) yield return ($"B{v.Usage - ButtonPage}", v.Value != 0);
        else if (v.Usage == Hat)
        {
            // Eight directions, clockwise from up. Between two, both are down. Some count from one.
            int way = v.Value - v.Least;
            foreach (var (id, at) in new[] { ("PadUp", 0), ("PadRight", 2), ("PadDown", 4), ("PadLeft", 6) }) yield return (id, way is >= 0 and < 8 && (way - at + 8) % 8 is 0 or 1 or 7);
        }
        else if (v.Most > v.Least && pedals?.GetValueOrDefault(v.Usage) is { } pedal)
        {
            double share = (double)(v.Value - v.Least) / (v.Most - v.Least);
            yield return (pedal, HalfWay.IsDown(pedal, model.RestsLow ? share : 1 - share, wasDown(pedal)));
        }
    }
}

/// <summary>A link that knows which wheel or stick it is.</summary>
public interface IStickLink : IBoxLink
{
    StickModel Model { get; }
}

/// <summary>Leaves out what is as it was. Wheels report up to a thousand times in a second, with more than a hundred buttons each time.</summary>
public sealed class OnlyChanges(Func<byte[], IReadOnlyList<BoxValue>> read)
{
    readonly Dictionary<uint, int> _before = [];

    public IReadOnlyList<BoxValue> Read(byte[] report)
    {
        var changed = new List<BoxValue>();
        foreach (var v in read(report))
        {
            if (_before.TryGetValue(v.Usage, out int old) && old == v.Value) continue;
            _before[v.Usage] = v.Value;
            changed.Add(v);
        }
        return changed;
    }
}

/// <summary>Keeps a wheel, shifter or flight stick connected and turns its buttons and pedals into macros. Games go on seeing them too.</summary>
public sealed class StickSession(IBoxFinder finder, MacroPlayer player, DeviceSetup setup, string device = DeviceIds.Stick)
    : BoxSession(finder, player, setup, device, "wheel or flight stick", "Wheel or flight stick not found. Check its cable, and that it is in its PC mode.")
{
    volatile StickModel? _model;
    volatile IReadOnlyDictionary<uint, string>? _pedals;
    volatile bool _told;
    volatile int _count;

    /// <summary>The one that is connected, or was last.</summary>
    public StickModel? Model => _model;
    /// <summary>How many buttons it has by its own reports, or zero before the first one.</summary>
    public int Count => _count;
    /// <summary>The first report has told how many buttons there are.</summary>
    public event Action? Counted;

    protected override void Begin(IBoxLink link)
    {
        _model = (link as IStickLink)?.Model ?? Sticks.Find(link.Product >> 16, link.Product & 0xFFFF);
        (_pedals, _told, _count) = (_model?.Pedals, false, 0);
    }

    protected override void Look(IReadOnlyList<BoxValue> report)
    {
        if (_model is not { } model) return;
        if (Sticks.CountOf(report) is var count && count > _count)
        {
            _count = count;
            Counted?.Invoke();
        }
        if (_told || !Sticks.HasSteering(report)) return;
        _told = true;
        _pedals = Sticks.PedalsOf(model, report);
        Say($"{model.Name}: {count} buttons, axes {string.Join(", ", report.Where(v => v.Usage >> 16 == 1).Select(v => $"{v.Usage & 0xFFFF:X2} = {v.Value} of {v.Least} to {v.Most}"))}");
    }

    protected override string Title(int product) => _model?.Name ?? base.Title(product);
    /// <summary>A gear can be in, a pedal can be without power, and a throttle can have switches that stay on.</summary>
    protected override bool CanRestDown(string id) => G27.IsPedal(id) || Sticks.NumberOf(id) is { } n && (_model is not { IsWheel: true } m || m.Gears?.Contains(n) == true);
    protected override IEnumerable<(string Id, bool Down)> Read(BoxValue value, Func<string, bool> wasDown) => _model is { } m ? Sticks.Read(value, m, _pedals, wasDown) : [];
}
