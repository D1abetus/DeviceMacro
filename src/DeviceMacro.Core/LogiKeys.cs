namespace DeviceMacro.Core;

/// <summary>One of Logitech's keyboards with G-keys. Cable and Paired are its ids on USB and on the radio.</summary>
public sealed record LogiKeysModel(string Name, int Cable, params int[] Paired);

/// <summary>What is known of the G915, G913 and G815, from the Solaar project and https://gist.github.com/myaiexp/ce62498e0d702f2a3b289be58218822c.</summary>
public static class LogiKeys
{
    /// <summary>In the order in which the keyboard numbers them, first the G-keys and then the M-keys.</summary>
    public static readonly string[] GKeys = ["G1", "G2", "G3", "G4", "G5"], MKeys = ["M1", "M2", "M3"];
    public const string Record = "MR";
    public static readonly string[] All = [.. GKeys, .. MKeys, Record];

    public static readonly LogiKeysModel G915 = new("G915", 0xC33E, 0x407C, 0x407E), G815 = new("G815", 0xC33F);
    static readonly LogiKeysModel G913 = new("G913", 0);
    static readonly LogiKeysModel[] Models = [G915, G815, G913];

    public static bool IsCable(int product) => product != 0 && Models.Any(m => m.Cable == product);
    public static LogiKeysModel? ByProduct(int id) => id == 0 ? null : Models.FirstOrDefault(m => m.Cable == id || m.Paired.Contains(id));

    /// <summary>How the keyboards are told apart.</summary>
    public static readonly HidppFamily Family = new(DeviceIds.LogiKeys, id => ByProduct(id)?.Name, name => ByName(name)?.Name, 2, "The keyboard is asleep or off. Press a key to wake it up.") { IsOther = G502X.IsPaired };

    /// <summary>The small TKL models have no G-keys of their own, and the G915 X has not been seen by any of the sources.</summary>
    public static LogiKeysModel? ByName(string name)
    {
        bool Has(string part) => name.Contains(part, StringComparison.OrdinalIgnoreCase);
        return Has("TKL") || Has("G915 X") ? null : Models.FirstOrDefault(m => Has(m.Name));
    }
}

/// <summary>
/// Keeps a G915, G913 or G815 connected and turns its G-keys and M-keys into macros.
/// It changes only the keyboard's working state, so switching the keyboard off undoes everything.
/// </summary>
public sealed class LogiKeysSession(IMouseFinder finder, MacroPlayer player, DeviceSetup setup, string device = DeviceIds.LogiKeys)
    : HidppSession(finder, player, setup, device, "keyboard", "G915 not found. Check its cable or receiver.", 2)
{
    const ushort GKeys = 0x8010, MKeys = 0x8020, RecordKey = 0x8030;

    byte _g, _m, _record;
    volatile bool _taken;

    /// <summary>The keyboard that was seen last.</summary>
    public LogiKeysModel Model { get; private set; } = LogiKeys.G915;
    protected override string ModelName => Model.Name;
    protected override string WakeUp => "Press a key to wake it up.";

    protected override bool? Knows(int product)
    {
        if (LogiKeys.ByProduct(product) is { } known) Model = known;
        else return G502X.IsPaired(product) ? false : null;
        return true;
    }

    protected override bool Knows(string name)
    {
        if (LogiKeys.ByName(name) is not { } keyboard) return false;
        Model = keyboard;
        return true;
    }

    protected override void Learn(HidppChannel keys)
    {
        _g = keys.FeatureIndex(GKeys);
        _m = keys.FeatureIndex(MKeys);
        _record = keys.FeatureIndex(RecordKey);
        if (_g == 0) throw new HidppException($"The {Model.Name} does not let programs use its G-keys.", false);
        Say($"{Model.Name}: G-keys at {_g}, M-keys at {_m}, MR at {_record}");
    }

    protected override void Forget() => _taken = false;

    /// <summary>The ordinary keys are taken elsewhere, see <see cref="TakenKeys"/>.</summary>
    static bool Takes(DeviceSetup setup) => setup.Buttons.Keys.Any(LogiKeys.All.Contains);

    /// <summary>The keyboard gives all its G-keys and M-keys to programs or none. With nothing set, nothing is changed.</summary>
    protected override void Apply(HidppChannel keys, DeviceSetup setup)
    {
        bool want = Takes(setup);
        if (want == _taken) return;
        keys.Call(_g, 2, want ? (byte)1 : (byte)0);
        _taken = want;
        if (!want) LetGo();
    }

    protected override void OnEvent(byte feature, int number, byte[] data)
    {
        if (feature == 0 || number != 0 || !_taken && !Takes(Setup)) return;
        if (feature == _g) Hold(LogiKeys.GKeys, data[0]);
        else if (feature == _m) Hold(LogiKeys.MKeys, data[0]);
        else if (feature == _record) Hold([LogiKeys.Record], data[0]);
    }
}
