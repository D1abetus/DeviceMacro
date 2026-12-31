namespace DeviceMacro.Core;

/// <summary>One of Logitech's keyboards with G-keys. Cable and Paired are its ids on USB and on the radio.</summary>
/// <param name="TypesOwn">Its G-keys G1 to G9 type F13 to F21 by themselves, and it has no command for them. It has no M-keys that programs can hear.</param>
public sealed record LogiKeysModel(string Name, bool TypesOwn, int Cable, params int[] Paired)
{
    public IReadOnlyList<string> Keys => TypesOwn ? LogiKeys.NineKeys : LogiKeys.All;
}

/// <summary>
/// What is known of the G915, G913 and G815, from the Solaar project and https://gist.github.com/myaiexp/ce62498e0d702f2a3b289be58218822c.
/// What the G-keys of the G915 X type is from the OpenGHub-g915-910 project, where it was seen on a real one.
/// </summary>
public static class LogiKeys
{
    /// <summary>In the order in which the keyboard numbers them, first the G-keys and then the M-keys.</summary>
    public static readonly string[] GKeys = ["G1", "G2", "G3", "G4", "G5"], MKeys = ["M1", "M2", "M3"];
    public const string Record = "MR";
    public static readonly string[] All = [.. GKeys, .. MKeys, Record];
    public static readonly string[] NineKeys = [.. Enumerable.Range(1, 9).Select(i => $"G{i}")];

    public static readonly LogiKeysModel G915 = new("G915", false, 0xC33E, 0x407C, 0x407E), G815 = new("G815", false, 0xC33F),
        G915X = new("G915 X", true, 0xC359), G915XWireless = new("G915 X LIGHTSPEED", true, 0xC356, 0x40B5);
    static readonly LogiKeysModel G913 = new("G913", false, 0), G913X = new("G913 X", true, 0), G815X = new("G815 X", true, 0);
    static readonly LogiKeysModel[] Models = [G915XWireless, G915X, G913X, G815X, G915, G815, G913]; // longer names first, because a part of the name is enough

    /// <summary>Which G-key of a G915 X types this key: F13 is the first. Null for other keys.</summary>
    public static string? KeyOf(string? typed) => Naga.ButtonOf(typed) is >= 0 and < 9 and var i ? NineKeys[i] : null;

    public static bool IsCable(int product) => product != 0 && Models.Any(m => m.Cable == product);
    public static LogiKeysModel? ByProduct(int id) => id == 0 ? null : Models.FirstOrDefault(m => m.Cable == id || m.Paired.Contains(id));

    /// <summary>How the keyboards are told apart.</summary>
    public static readonly HidppFamily Family = new(DeviceIds.LogiKeys, id => ByProduct(id)?.Name, name => ByName(name)?.Name, 2, "The keyboard is asleep or off. Press a key to wake it up.") { IsOther = G502X.IsPaired };

    /// <summary>The small TKL models have no G-keys of their own.</summary>
    public static LogiKeysModel? ByName(string name)
    {
        bool Has(string part) => name.Contains(part, StringComparison.OrdinalIgnoreCase);
        return Has("TKL") ? null : Models.FirstOrDefault(m => Has(m.Name));
    }
}

/// <summary>
/// Keeps a G915, G913, G815 or one of their X models connected and turns its G-keys and M-keys into macros.
/// It changes only the keyboard's working state, so switching the keyboard off undoes everything.
/// </summary>
public sealed class LogiKeysSession(IMouseFinder finder, MacroPlayer player, DeviceSetup setup, string device = DeviceIds.LogiKeys, IInputWatcher? watcher = null)
    : HidppSession(finder, player, setup, device, "keyboard", "G915 not found. Check its cable or receiver.", 2)
{
    const ushort GKeys = 0x8010, MKeys = 0x8020, RecordKey = 0x8030;

    byte _g, _m, _record;
    volatile bool _taken;
    IDisposable? _typed;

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
        if (Model.TypesOwn) return;
        _g = keys.FeatureIndex(GKeys);
        _m = keys.FeatureIndex(MKeys);
        _record = keys.FeatureIndex(RecordKey);
        if (_g == 0) throw new HidppException($"The {Model.Name} does not let programs use its G-keys.", false);
        Say($"{Model.Name}: G-keys at {_g}, M-keys at {_m}, MR at {_record}");
    }

    protected override void Forget() => _taken = false;

    /// <summary>The ordinary keys are taken elsewhere, see <see cref="TakenKeys"/>.</summary>
    bool Takes(DeviceSetup setup) => setup.Buttons.Keys.Any(Model.Keys.Contains);

    /// <summary>The keyboard gives all its G-keys and M-keys to programs or none. With nothing set, nothing is changed.</summary>
    protected override void Apply(HidppChannel keys, DeviceSetup setup)
    {
        bool want = Takes(setup);
        if (Model.TypesOwn)
        {
            // Nothing is sent to these. Their G-keys are taken from what is typed.
            if (want) _typed ??= watcher?.Watch(true, false, Hear);
            else Released();
            return;
        }
        if (want == _taken) return;
        keys.Call(_g, 2, want ? (byte)1 : (byte)0);
        _taken = want;
        if (!want) LetGo();
    }

    protected override void Released()
    {
        if (_typed == null) return;
        _typed.Dispose();
        _typed = null;
        LetGo();
    }

    /// <summary>Runs on the thread of the keyboard hook, which must not wait. A G-key with nothing set goes on typing its own key.</summary>
    bool Hear(SeenInput e)
    {
        if (e.Ours || e.Made || LogiKeys.KeyOf(e.Key) is not { } id) return false;
        Hold(id, e.Down);
        return Setup.Buttons.ContainsKey(id);
    }

    protected override void OnEvent(byte feature, int number, byte[] data)
    {
        if (feature == 0 || number != 0 || !_taken && !Takes(Setup)) return;
        if (feature == _g) Hold(LogiKeys.GKeys, data[0]);
        else if (feature == _m) Hold(LogiKeys.MKeys, data[0]);
        else if (feature == _record) Hold([LogiKeys.Record], data[0]);
    }
}
