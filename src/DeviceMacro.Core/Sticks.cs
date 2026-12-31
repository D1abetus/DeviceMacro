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
/// The numbers of the Logitech wheels are from SDL and the Linux kernel, and they and the others from https://docs.librecorsa.org/porting/wheel-hardware/.
/// None of these has been tried on a real one, so a button always shows its number too.
/// </summary>
public static class Sticks
{
    public const int Logitech = 0x046D, Thrustmaster = 0x044F, Moza = 0x346E, MostButtons = 128;
    const uint ButtonPage = 0x0009_0000, Hat = 0x0001_0039, X = 0x0001_0030, Y = 0x0001_0031, Z = 0x0001_0032, Rz = 0x0001_0035, Slider = 0x0001_0036;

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
        DriverPedals = new() { [Y] = "Throttle", [Rz] = "Brake", [Slider] = "Clutch" };

    static readonly StickModel SolR = new("Thrustmaster Sol-R", false, 44);

    static readonly (int Vendor, int[] Products, StickModel Model)[] Known =
    [
        (Logitech, [0xC24F], new("Logitech G29", true, 25, PlayStationWheel, LogitechPedals, Gears: [.. Enumerable.Range(13, 7)])),
        (Logitech, [0xC266], new("Logitech G923", true, 25, PlayStationWheel, LogitechPedals, Gears: [.. Enumerable.Range(13, 7)])),
        (Logitech, [0xC262], new("Logitech G920", true, 18, XboxWheel, XboxPedals, Gears: [.. Enumerable.Range(12, 7)])),
        (Thrustmaster, [0xB696], new("Thrustmaster T248", true, 26, T248, new Dictionary<uint, string> { [Y] = "Brake", [Rz] = "Throttle", [Slider] = "Clutch" })),
        (Thrustmaster, [0xB697], new("Thrustmaster T98", true, 16)),
        (Thrustmaster, [0xB660], new("Thrustmaster TH8S", true, 10, Numbered(1, [.. SixGears, "7th gear", "reverse"]), Gears: [.. Enumerable.Range(1, 8)])),
        (Thrustmaster, [0xB108], new("Thrustmaster T.Flight Hotas X", false, 12)),
        (Thrustmaster, [0x0422], SolR with { Name = "Thrustmaster Sol-R stick" }),
        (Thrustmaster, [0x042A], SolR with { Name = "Thrustmaster Sol-R left stick" }),
        // The second number is what newer firmware shows.
        (Moza, [0x0004, 0x0014], new("Moza R5", true, MostButtons, new Dictionary<int, string> { [13] = "left paddle", [14] = "right paddle" }, new Dictionary<uint, string> { [Z] = "Throttle", [Rz] = "Brake", [Slider] = "Clutch" }, RestsLow: true))
    ];

    public static IEnumerable<StickModel> Models => Known.Select(k => k.Model);
    public static bool IsMaker(int vendor) => vendor is Logitech or Thrustmaster or Moza;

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
        model.Name.StartsWith("Logitech") && report.Any(v => v.Usage == Slider) ? DriverPedals : model.Pedals;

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
