namespace DeviceMacro.Core;

/// <summary>How a mouse is told what its buttons send.</summary>
public enum KeyMouseWay
{
    /// <summary>In the mouse's own memory, with Razer's command for it.</summary>
    Razer,
    /// <summary>In the working memory. The mouse can't tell what it has now.</summary>
    SteelSeries,
    /// <summary>In the working memory, and the mouse tells what it has now.</summary>
    Asus
}

/// <summary>One button. The place tells where it is in the pictures, and the code is the mouse's own number for it.</summary>
/// <param name="Own">What the button has in the mouse by itself, in the mouse's own form.</param>
public sealed record KeyMouseButton(string Id, string Place, string Name, string Default, byte Code, byte[] Own);

/// <param name="Wireless">The products that are a receiver or a cable to a mouse with a battery, and can answer that the mouse sleeps.</param>
/// <param name="Part">Which part of the device takes commands, or -1 to find it by its size.</param>
public sealed record KeyMouseModel(string Name, KeyMouseWay Way, int[] Products, IReadOnlyList<KeyMouseButton> Buttons, int[]? Wireless = null, bool Battery = false, int Part = -1)
{
    public int Vendor => Way switch { KeyMouseWay.Razer => Naga.Vendor, KeyMouseWay.SteelSeries => KeyMouse.SteelSeries, _ => KeyMouse.Asus };
    public bool IsWireless(int product) => Wireless?.Contains(product) == true;
    public bool IsStored => Way == KeyMouseWay.Razer;
}

public interface IKeyMouseFinder
{
    /// <summary>The channel of the first of these mice that is there.</summary>
    IRazerLink? Open(out KeyMouseModel? model, out string problem);
}

/// <summary>
/// Mice whose buttons can only be told to send keys. They get the keys F13 to F24, which keyboards don't have, and those are taken from
/// all keyboards. The products and commands are facts from OpenRazer, openrazer-win, rivalcfg and libratbag.
/// </summary>
public static class KeyMouse
{
    public const int SteelSeries = 0x1038, Asus = 0x0B05;
    public const int MostKeys = 12;
    const byte UsageF13 = 0x68;

    public static byte UsageOf(int key) => (byte)(UsageF13 + key);

    static KeyMouseButton[] Named(string model, params (string Place, string Name, string Default, byte Code, byte[] Own)[] all) =>
        [.. all.Select(b => new KeyMouseButton($"{model}.{b.Place}", b.Place, b.Name, b.Default, b.Code, b.Own))];

    // --- Razer: what a button does, how many bytes tell more, and those bytes ---
    static (string, string, string, byte, byte[]) Click(string place, string name, string does, byte code) => (place, name, does, code, [1, 1, code, 0, 0, 0, 0]);
    static readonly (string, string, string, byte, byte[]) Middle = Click("Middle", "Wheel button", "Middle click", 3), Back = Click("Back", "Left side, back", "Back", 4), Forward = Click("Forward", "Left side, front", "Forward", 5),
        TiltLeft = ("TiltLeft", "Wheel left", "Scroll left", 0x34, [1, 1, 0x68, 0, 0, 0, 0]), TiltRight = ("TiltRight", "Wheel right", "Scroll right", 0x35, [1, 1, 0x69, 0, 0, 0, 0]),
        Clutch = ("Clutch", "Thumb button in front", "Slow while held", 0x0F, [6, 5, 5, 1, 0x90, 1, 0x90]), WheelMode = ("WheelMode", "Behind the wheel, front", "Wheel mode", 0x6A, [0x12, 1, 1, 0, 0, 0, 0]);
    static (string, string, string, byte, byte[]) Dpi(string place, string name) => (place, name, "Next DPI", 0x60, [6, 1, 6, 0, 0, 0, 0]);
    static (string, string, string, byte, byte[]) Bottom => ("Bottom", "Button under the mouse", "Next profile", 0x0E, [7, 1, 4, 0, 0, 0, 0]);
    static KeyMouseButton[] Basilisk(string model) => Named(model, Middle, Back, Forward, TiltLeft, TiltRight, Clutch, WheelMode, Dpi("Top", "Behind the wheel, back"), Bottom);
    static KeyMouseButton[] Plain(string model) => Named(model, Middle, Back, Forward, Dpi("Bottom", "Button under the mouse"));

    static KeyMouseButton[] Sides(string model) => [.. Naga.Controls.Select((c, i) => new KeyMouseButton($"{model}.{c.Id}", c.Id, c.Name, c.Default, (byte)(0x40 + i), Naga.Factory(i)[3..]))];

    // --- SteelSeries: the kind and the number ---
    static (string, string, string, byte, byte[]) Steel(int number, string place, string name, string does, params byte[] own) => (place, name, does, (byte)number, own);
    static readonly (string, string, string, byte, byte[])[] SteelSides = [Steel(3, "Middle", "Wheel button", "Middle click", 3), Steel(4, "Back", "Left side, back", "Back", 4), Steel(5, "Forward", "Left side, front", "Forward", 5)];
    // rivalcfg gives these places only numbers, so the names say no more than that.
    static KeyMouseButton[] Aerox5(string model) => Named(model, [.. SteelSides, Steel(6, "Top", "Behind the wheel", "Next DPI", 0x30), Steel(7, "Extra1", "Button 7", "Nothing", 0), Steel(8, "Extra2", "Button 8", "Nothing", 0), Steel(9, "Extra3", "Button 9", "Nothing", 0)]);

    // --- ASUS: the button that it is by itself ---
    static (string, string, string, byte, byte[]) Rog(string place, string name, string does, byte code) => (place, name, does, code, [code, 1]);

    public static readonly KeyMouseModel NagaV2 = new("Naga V2 HyperSpeed", KeyMouseWay.Razer, [0x00B4], Sides("nagav2hs"), [0x00B4], true);
    public static readonly KeyMouseModel[] Models =
    [
        NagaV2,
        new("Naga V2 Pro", KeyMouseWay.Razer, [0x00A7, 0x00A8], Sides("nagav2pro"), [0x00A8], true),
        new("Naga Pro", KeyMouseWay.Razer, [0x008F, 0x0090], Sides("nagapro"), [0x0090], true),
        new("Naga X", KeyMouseWay.Razer, [0x0096], Sides("nagax")),
        new("Naga Left-Handed Edition", KeyMouseWay.Razer, [0x008D], Sides("nagaleft")),
        new("Basilisk V3", KeyMouseWay.Razer, [0x0099], Basilisk("basiliskv3first")),
        new("Basilisk V3 Pro", KeyMouseWay.Razer, [0x00AA, 0x00AB], Basilisk("basiliskv3profirst"), [0x00AB], true),
        new("Basilisk V3 X HyperSpeed", KeyMouseWay.Razer, [0x00B9], Named("basiliskv3x", Middle, Back, Forward, Clutch, Dpi("Top", "Behind the wheel")), [0x00B9], true),
        new("Cobra", KeyMouseWay.Razer, [0x00A3], Named("cobra", Middle, Back, Forward, Dpi("Top", "Behind the wheel"))),
        new("Cobra HyperSpeed", KeyMouseWay.Razer, [0x00DA, 0x00DB], Named("cobrahs", Middle, Back, Forward, Dpi("Top", "Behind the wheel")), [0x00DB], true),
        new("DeathAdder V3 Pro", KeyMouseWay.Razer, [0x00B6, 0x00B7, 0x00C2, 0x00C3], Plain("deathadderv3pro"), [0x00B7, 0x00C3], true),
        new("DeathAdder V4 Pro", KeyMouseWay.Razer, [0x00BE, 0x00BF], Plain("deathadderv4pro"), [0x00BF], true),
        new("Viper V2 Pro", KeyMouseWay.Razer, [0x00A5, 0x00A6], Plain("viperv2pro"), [0x00A6], true),
        new("Viper V3 Pro", KeyMouseWay.Razer, [0x00C0, 0x00C1], Plain("viperv3pro"), [0x00C1], true),
        new("Viper V3 Pro SE", KeyMouseWay.Razer, [0x00DE, 0x00DF], Plain("viperv3prose"), [0x00DF], true),
        new("Viper V4 Pro", KeyMouseWay.Razer, [0x00E5, 0x00E6], Plain("viperv4pro"), [0x00E6], true),
        new("Viper 8KHz", KeyMouseWay.Razer, [0x0091], Plain("viper8khz")),
        new("Orochi V2", KeyMouseWay.Razer, [0x0094], Named("orochiv2", Middle, Back, Forward, Dpi("Top", "Behind the wheel")), [0x0094], true),
        // Only this one takes commands on its fourth part.
        new("Basilisk V3 35K", KeyMouseWay.Razer, [0x00CB], Basilisk("basiliskv3"), Part: 3),
        new("Basilisk V3 Pro 35K", KeyMouseWay.Razer, [0x00CC, 0x00CD, 0x00D6, 0x00D7], Basilisk("basiliskv3pro"), [0x00CD, 0x00D7], true),
        new("Basilisk V4 Pro", KeyMouseWay.Razer, [0x00E2, 0x00E3], Basilisk("basiliskv4pro"), [0x00E3], true),
        new("Cobra Pro", KeyMouseWay.Razer, [0x00AF, 0x00B0], Named("cobrapro", Middle, Back, Forward, Dpi("Top", "Behind the wheel"), Bottom), [0x00B0], true),
        new("DeathAdder V3", KeyMouseWay.Razer, [0x00B2], Plain("deathadderv3")),
        new("DeathAdder V3 HyperSpeed", KeyMouseWay.Razer, [0x00C4, 0x00C5], Plain("deathadderv3hs"), [0x00C5], true),
        new("DeathAdder V2 X HyperSpeed", KeyMouseWay.Razer, [0x009C], Named("deathadderv2x", Middle, Back, Forward, Dpi("Top", "Behind the wheel")), [0x009C], true),
        new("Viper V3 HyperSpeed", KeyMouseWay.Razer, [0x00B8], Plain("viperv3hs"), [0x00B8], true),
        new("Aerox 5", KeyMouseWay.SteelSeries, [0x1850], Aerox5("aerox5"), Part: 3),
        new("Aerox 5 Wireless", KeyMouseWay.SteelSeries, [0x1854, 0x185E, 0x1862, 0x1852, 0x185C, 0x1860], Aerox5("aerox5w"), [0x1852, 0x185C, 0x1860], true, 3),
        new("Rival 5", KeyMouseWay.SteelSeries, [0x183C, 0x183E], Named("rival5",
            [.. SteelSides, Steel(6, "Extra1", "Button 6", "Nothing", 0), Steel(7, "Extra2", "Button 7", "Nothing", 0), Steel(8, "Extra3", "Button 8", "Nothing", 0), Steel(9, "Top", "Behind the wheel", "Next DPI", 0x30)]), Part: 0),
        new("ROG Spatha X", KeyMouseWay.Asus, [0x1977, 0x1979], Named("spathax",
            Rog("Middle", "Wheel button", "Middle click", 0xF2), Rog("Back", "Button E4", "Back", 0xE4), Rog("Forward", "Button E5", "Forward", 0xE5), Rog("Top", "Behind the wheel", "Next DPI", 0xE6),
            Rog("SideA", "Side button A", "As the mouse has it", 0xEA), Rog("SideB", "Side button B", "As the mouse has it", 0xEB), Rog("SideC", "Side button C", "As the mouse has it", 0xEC),
            Rog("SideD", "Side button D", "As the mouse has it", 0xED), Rog("SideE", "Side button E", "As the mouse has it", 0xEE), Rog("SideF", "Side button F", "As the mouse has it", 0xEF)))
    ];

    static readonly Dictionary<string, KeyMouseButton> ById = Models.SelectMany(m => m.Buttons).ToDictionary(b => b.Id);
    public static KeyMouseButton Find(string id) => ById[id];
    public static KeyMouseModel? ByProduct(int vendor, int product) => Models.FirstOrDefault(m => m.Vendor == vendor && m.Products.Contains(product));

    /// <summary>What the app does for a button that still sends its key, but has nothing set any more.</summary>
    public static Macro? OwnAction(KeyMouseButton b) => b.Place switch
    {
        "Middle" => Macro.Holding(new() { Kind = StepKind.MouseDown, Button = MouseButton.Middle }),
        "Back" => Macro.Holding(new() { Kind = StepKind.MouseDown, Button = MouseButton.Back }),
        "Forward" => Macro.Holding(new() { Kind = StepKind.MouseDown, Button = MouseButton.Forward }),
        _ => Naga.Controls.ToList().FindIndex(c => c.Id == b.Place) is >= 0 and var i ? Macro.Holding(new() { Kind = StepKind.KeyDown, Key = Naga.OwnKey(i) }) : null
    };
}

/// <summary>The keys F13 to F24 don't tell which mouse they are from, so only one mouse has them at a time.</summary>
static class FarKeys
{
    static object? _owner;
    static readonly Lock Gate = new();
    public static bool Take(object who)
    {
        lock (Gate) return (_owner ??= who) == who;
    }
    public static void Leave(object who)
    {
        lock (Gate) if (_owner == who) _owner = null;
    }
}

/// <summary>Talks to one mouse in its own way.</summary>
abstract class KeyMouseDriver(IRazerLink link, KeyMouseModel model, Action<string> detail)
{
    protected IRazerLink Link => link;
    protected KeyMouseModel Model => model;
    protected Action<string> Detail => detail;

    /// <summary>Which buttons can be changed. Only reads.</summary>
    public abstract bool[] Look();
    /// <summary>Which buttons send their key now.</summary>
    public bool[] Taken { get; protected set; } = new bool[model.Buttons.Count];
    /// <summary>Makes these buttons send their keys, and the others what they had.</summary>
    public abstract void Put(bool[] wanted);
    /// <summary>Throws a silent exception while the mouse sleeps.</summary>
    public abstract BatteryLevel? ReadBattery();

    public static KeyMouseDriver For(IRazerLink link, KeyMouseModel model, string backups, Action<string> detail) => model.Way switch
    {
        KeyMouseWay.Razer => new RazerDriver(link, model, Path.Combine(backups, $"{model.Name.ToLowerInvariant().Replace(' ', '-')}.txt"), detail),
        KeyMouseWay.SteelSeries => new SteelDriver(link, model, detail),
        _ => new RogDriver(link, model, detail)
    };
}

sealed class RazerDriver(IRazerLink link, KeyMouseModel model, string backup, Action<string> detail) : KeyMouseDriver(link, model, detail)
{
    /// <summary>The number that goes with every command to these mice.</summary>
    internal const byte Sender = 0x1F;
    byte _profile = 1;
    bool[] _can = new bool[model.Buttons.Count];

    byte[] Ask(byte group, byte id, byte size, params byte[] values) => NagaSession.Ask(Link, Naga.Command(group, id, size, Sender, values));

    byte[] Read(int i)
    {
        byte code = Model.Buttons[i].Code;
        var r = Ask(2, 0x8C, 10, _profile, code, 0)[..10];
        return r[0] == _profile && r[1] == code ? r : throw new RazerException("The mouse told about another button than the one it was asked about.");
    }

    byte[] Key(int i) => [_profile, Model.Buttons[i].Code, 0, 2, 2, 0, KeyMouse.UsageOf(i), 0, 0, 0];
    byte[] Own(int i) => [_profile, Model.Buttons[i].Code, 0, .. Model.Buttons[i].Own];
    bool IsTaken(int i, byte[] r) => Naga.Same(r, Key(i));

    public override bool[] Look()
    {
        var version = Ask(0, 0x81, 2);
        Detail($"{Model.Name}: {Link.Product:X4}, firmware {version[0]}.{version[1]}");
        // A mouse without a list of profiles has one, and that is the first.
        try { _profile = Ask(5, 0x84, 1)[0] is >= 1 and <= 5 and var now ? now : (byte)1; }
        catch (RazerException e) when (!e.Silent) { _profile = 1; }
        for (int i = 0; i < _can.Length; i++)
            try
            {
                var r = Read(i);
                (_can[i], Taken[i]) = (true, IsTaken(i, r));
                Detail($"{Model.Name} {Model.Buttons[i].Place}: {Convert.ToHexString(r)}");
            }
            catch (RazerException e)
            {
                // Some mice are silent instead of refusing. One that does not answer this either has fallen asleep.
                if (e.Silent) Ask(0, 0x81, 2);
                _can[i] = false;
                Detail($"{Model.Name} {Model.Buttons[i].Place}: {e.Message}");
                // A mouse without the command is not asked again for each button.
                if (e.Silent && i == 0) break;
            }
        return _can;
    }

    /// <summary>What the buttons had before this app changed them, one line for each.</summary>
    Dictionary<byte, byte[]> Backup()
    {
        var all = new Dictionary<byte, byte[]>();
        if (!File.Exists(backup)) return all;
        foreach (string line in File.ReadAllLines(backup))
            try { if (Convert.FromHexString(line) is { Length: 10 } r) all[r[1]] = r; }
            catch (FormatException) { } // a damaged line leaves its button to what the maker gave it
        return all;
    }

    void Keep(Dictionary<byte, byte[]> all) => SafeFile.Write(backup, all.Values.Select(Convert.ToHexString));

    public override void Put(bool[] wanted)
    {
        var before = Enumerable.Range(0, wanted.Length).Where(i => _can[i]).ToDictionary(i => i, Read);
        var kept = Backup();
        bool news = false;
        foreach (var (i, r) in before)
            // The keys of this app are never kept as what the person had.
            if (wanted[i] && !IsTaken(i, r))
            {
                kept[r[1]] = r;
                news = true;
            }
        if (news) Keep(kept);
        var written = new List<int>();
        try
        {
            foreach (var (i, r) in before)
            {
                if (wanted[i] == IsTaken(i, r)) continue;
                written.Add(i);
                Write(i, wanted[i] ? Key(i) : kept.TryGetValue(r[1], out var old) && !IsTaken(i, old) ? old : Own(i));
            }
        }
        catch (Exception e) when (e is RazerException or IOException)
        {
            Detail($"{Model.Name}: not written: {e.Message}");
            bool back = true;
            foreach (int i in written)
                try { Write(i, before[i]); }
                catch (Exception x) when (x is RazerException or IOException)
                {
                    back = false;
                    Detail($"{Model.Name} {Model.Buttons[i].Place} was not put back: {x.Message}");
                }
            throw new RazerException(back ? $"The buttons of the {Model.Name} were not changed. {e.Message}" : $"Changing the buttons of the {Model.Name} stopped half way. Move the mouse and try again. {e.Message}");
        }
        foreach (int i in before.Keys) Taken[i] = wanted[i];
    }

    /// <summary>Writes a button and reads it back, because a mouse can say yes and keep the old one.</summary>
    void Write(int i, byte[] record)
    {
        Ask(2, 0x0C, 10, [_profile, record[1], 0, .. record[3..]]);
        if (!Naga.Same(Read(i), record)) throw new RazerException("The mouse kept what it had.");
    }

    public override BatteryLevel? ReadBattery()
    {
        if (!Model.Battery) return null;
        try
        {
            int charge = Ask(7, 0x80, 2)[1];
            if (charge == 0) return null;
            bool charging = false;
            try { charging = Ask(7, 0x84, 2)[1] != 0; }
            catch (RazerException e) when (!e.Silent) { } // those with a changeable battery have no charger
            return new((int)Math.Round(charge / 2.55), charging);
        }
        catch (RazerException e) when (!e.Silent) { return null; }
    }
}

/// <summary>All buttons go in one command. It changes only the working memory, because the command that saves it is never sent.</summary>
sealed class SteelDriver(IRazerLink link, KeyMouseModel model, Action<string> detail) : KeyMouseDriver(link, model, detail)
{
    const byte Map = 0x2A, Battery = 0x92, ThroughReceiver = 0x40, Key = 0x51;
    const int Fields = 11, Size = 5;
    bool Far => Model.IsWireless(Link.Product);

    public override bool[] Look() => [.. Model.Buttons.Select(_ => true)];

    byte[] Send(params byte[] command)
    {
        if (Far) command[0] |= ThroughReceiver;
        Link.Send(command);
        // Only the receiver answers to what it is given.
        if (!Far && command[0] != Battery) return [];
        for (int i = 0; i < 4; i++)
            if (Link.Receive() is { Length: > 1 } a && a[0] == command[0]) return a;
        throw new RazerException("The mouse did not answer.", true);
    }

    internal static byte[] MapOf(KeyMouseModel model, bool[] wanted)
    {
        var p = new byte[1 + Fields * Size];
        p[0] = Map;
        void Put(int field, params byte[] what) => what.CopyTo(p, 1 + field * Size);
        Put(0, 1);
        Put(1, 2);
        for (int i = 0; i < wanted.Length; i++) Put(model.Buttons[i].Code - 1, wanted[i] ? [Key, KeyMouse.UsageOf(i)] : model.Buttons[i].Own);
        Put(9, 0x31);
        Put(10, 0x32);
        return p;
    }

    public override void Put(bool[] wanted)
    {
        Send(MapOf(Model, wanted));
        Taken = [.. wanted];
    }

    public override BatteryLevel? ReadBattery()
    {
        if (!Model.Battery) return null;
        int now = Send(Battery, 0)[1], level = now & 0x7F;
        // The receiver answers with nothing while the mouse is off.
        if (level == 0) throw new RazerException("The mouse did not answer.", true);
        return new(Math.Clamp((level - 1) * 5, 0, 100), (now & 0x80) != 0);
    }
}

/// <summary>Each button has its own command. They change only the working memory, because the command that saves it is never sent.</summary>
sealed class RogDriver(IRazerLink link, KeyMouseModel model, Action<string> detail) : KeyMouseDriver(link, model, detail)
{
    /// <summary>The order in which the mouse lists its buttons.</summary>
    internal static readonly byte[] Order = [0xF0, 0xF1, 0xF2, 0xE4, 0xE5, 0xE6, 0xE8, 0xE9, 0xEA, 0xEB, 0xEC, 0xED, 0xEE, 0xEF];
    /// <summary>What the buttons had when the mouse connected.</summary>
    (byte Does, byte Kind)[] _before = [];

    byte[] Ask(params byte[] command)
    {
        Link.Send(command);
        byte[]? other = null;
        for (int i = 0; i < 4; i++)
        {
            if (Link.Receive() is not { Length: >= 32 } a)
            {
                if (other != null) break;
                continue;
            }
            if (a[0] == 0xFF && a[1] == 0xAA) throw new RazerException("The mouse did not answer.", true);
            if (a[0] == command[0] && a[1] == command[1]) return a;
            other = a;
        }
        // It is not known for sure that every version repeats the command in its answer.
        if (other != null) return other;
        throw new RazerException("The mouse did not answer.", true);
    }

    (byte Does, byte Kind)[] Read()
    {
        var a = Ask(0x12, 0x05);
        return [.. Model.Buttons.Select(b => 4 + 2 * Array.IndexOf(Order, b.Code)).Select(at => (a[at], a[at + 1]))];
    }

    public override bool[] Look()
    {
        var now = Read();
        Detail($"{Model.Name}: {Link.Product:X4}, buttons {string.Join(' ', now.Select(b => $"{b.Does:X2}/{b.Kind}"))}");
        // Its own keys can still be there after the app was ended by force.
        _before = [.. now.Select((b, i) => b == (KeyMouse.UsageOf(i), (byte)0) ? (Model.Buttons[i].Own[0], Model.Buttons[i].Own[1]) : b)];
        Taken = [.. now.Select((b, i) => b == (KeyMouse.UsageOf(i), (byte)0))];
        return [.. now.Select(_ => true)];
    }

    public override void Put(bool[] wanted)
    {
        var goal = wanted.Select((w, i) => w ? (KeyMouse.UsageOf(i), (byte)0) : _before[i]).ToArray();
        void Give((byte Does, byte Kind)[] what)
        {
            var now = Read();
            for (int i = 0; i < what.Length; i++)
                if (now[i] != what[i]) Ask(0x51, 0x21, 0, 0, Model.Buttons[i].Code, 1, what[i].Does, what[i].Kind);
        }
        Give(goal);
        if (Read().SequenceEqual(goal))
        {
            Taken = [.. wanted];
            return;
        }
        Give(_before);
        Taken = new bool[wanted.Length];
        throw new RazerException($"The {Model.Name} does not take the keys F13 to F24, so its buttons can't have macros.");
    }

    public override BatteryLevel? ReadBattery()
    {
        // Only finds out whether the mouse is awake. How it tells its charge is not known.
        Ask(0x12, 0x05);
        return null;
    }
}

/// <summary>Keeps one of the mice of <see cref="KeyMouse"/> connected and starts the macros of its buttons.</summary>
public sealed class KeyMouseSession(IKeyMouseFinder finder, MacroPlayer player, IInputWatcher? watcher, DeviceSetup setup, string backups) : IDeviceSession, IDisposable
{
    readonly AutoResetEvent _wake = new(false);
    readonly HashSet<string> _down = [];
    Thread? _thread;
    volatile DeviceSetup _setup = setup;
    volatile bool _quit, _again, _off, _changed, _store;
    volatile bool[] _can = [], _taken = [];
    IDisposable? _keys;
    /// <summary>The set that the mouse refused, so that it is not tried again and again.</summary>
    bool[]? _refused;

    internal static int SettleMs { get; set; } = 300;
    internal static int RetryMs { get; set; } = 3000;
    /// <summary>How often a mouse is asked for its charge, which also tells that it has been off.</summary>
    internal static long BatteryEvery { get; set; } = 60 * 1000;

    public string Device => DeviceIds.KeyMouse;
    /// <summary>The mouse that was seen last.</summary>
    public KeyMouseModel Model { get; private set; } = KeyMouse.Models[0];
    public SessionStatus Status { get; private set; } = new(false, "Looking for the mouse", false);
    public BatteryLevel? Battery { get; private set; }
    /// <summary>Some button can have a macro. False also when the mouse is not connected.</summary>
    public bool CanSet => _can.Contains(true);
    public bool IsBusy => _store;
    /// <summary>The mouse's memory does not have the keys of the buttons that are set, or has some that are not set any more.</summary>
    public bool NeedsStoring => Model.IsStored && CanSet && !Wanted().SequenceEqual(_taken);
    public bool Off
    {
        get => _off;
        set { _off = value; _wake.Set(); }
    }

    public event Action<SessionStatus>? StatusChanged;
    public event Action<string>? ButtonPressed;
    public event Action? BatteryChanged;
    public event Action? Changed;
    /// <summary>The person has to know this.</summary>
    public event Action<string>? Problem;
    /// <summary>Technical details for the log.</summary>
    public event Action<string>? Detail;

    /// <summary>Which keyboard uses this key from F13 to F24, or null.</summary>
    public Func<string, string?>? UsedBy { get; init; }
    /// <summary>Some button of the mouse sends this key now.</summary>
    public bool Sends(string key) => _taken is var taken && Naga.ButtonOf(key) is >= 0 and var i && i < taken.Length && taken[i];

    public bool Can(string id) => Model.Buttons.ToList().FindIndex(b => b.Id == id) is >= 0 and var i && i < _can.Length && _can[i];

    public void Start()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "Key mouse" };
        _thread.Start();
    }

    public void LookNow() => _wake.Set();
    public void Reconnect()
    {
        _again = true;
        _wake.Set();
    }

    public void SetUp(DeviceSetup now)
    {
        _setup = now;
        _changed = true;
        Changed?.Invoke();
        _wake.Set();
    }

    /// <summary>Writes the keys of the set buttons in the memory of a mouse that keeps them there.</summary>
    public void Store()
    {
        if (!Status.Connected || !Model.IsStored || _store) return;
        _store = true;
        Changed?.Invoke();
        _wake.Set();
    }

    bool[] Wanted()
    {
        var (buttons, can) = (_setup.Buttons, _can);
        return [.. Model.Buttons.Select((b, i) => i < can.Length && can[i] && buttons.ContainsKey(b.Id))];
    }

    void SetStatus(SessionStatus s)
    {
        if (s == Status) return;
        Status = s;
        StatusChanged?.Invoke(s);
    }

    void SetBattery(BatteryLevel? now)
    {
        if (now == Battery) return;
        Battery = now;
        BatteryChanged?.Invoke();
    }

    /// <summary>Listens to the keys while some button sends one.</summary>
    void Listen(bool[] taken)
    {
        _taken = [.. taken];
        bool any = taken.Contains(true);
        if (any && _keys == null && FarKeys.Take(this)) _keys = watcher?.Watch(true, false, Hear);
        else if (!any)
        {
            _keys?.Dispose();
            _keys = null;
            FarKeys.Leave(this);
            LetGo();
        }
        Changed?.Invoke();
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
            _again = false;
            try
            {
                using var link = finder.Open(out var model, out string problem);
                if (link == null || model == null) SetStatus(new(false, problem.Length > 0 ? problem : "Mouse not found. Check its cable or receiver.", problem.Length > 0));
                else
                {
                    Model = model;
                    Use(link);
                }
            }
            catch (RazerException e) when (e.Silent) { SetStatus(new(false, $"The {Model.Name} is asleep or off. Move it to wake it up.", true)); }
            catch (Exception e)
            {
                Detail?.Invoke($"{Model.Name}: {e.Message}");
                SetStatus(new(false, $"Lost the {Model.Name}: {e.Message}", false));
            }
            finally
            {
                (_store, _can, _refused) = (false, [], null);
                Listen([]);
                SetBattery(null);
            }
            if (!_quit && !_again && !_off) _wake.WaitOne(RetryMs);
        }
    }

    void Use(IRazerLink link)
    {
        var mouse = KeyMouseDriver.For(link, Model, backups, text => Detail?.Invoke(text));
        var level = mouse.ReadBattery();
        _can = [.. mouse.Look()];
        Listen(mouse.Taken);
        _changed = true;
        SetStatus(new(true, Model.Name, true));
        SetBattery(level);
        long read = Environment.TickCount64;
        bool asleep = false;
        try
        {
            while (!_quit && !_off && !_again)
            {
                if (!link.Present)
                {
                    SetStatus(new(false, $"The {Model.Name} was disconnected", false));
                    return;
                }
                if (_store)
                    try { Give(mouse); }
                    finally
                    {
                        _store = false;
                        Changed?.Invoke();
                    }
                if (_changed)
                {
                    do _changed = false; while (_wake.WaitOne(SettleMs) && !_quit && !_store);
                    if (!Model.IsStored && !Wanted().SequenceEqual(_taken)) Give(mouse);
                    continue;
                }
                if (Environment.TickCount64 - read > BatteryEvery)
                {
                    read = Environment.TickCount64;
                    try
                    {
                        SetBattery(mouse.ReadBattery());
                        // One that has been off can have forgotten its working memory.
                        if (asleep && !Model.IsStored && _taken.Contains(true)) Give(mouse);
                        asleep = false;
                    }
                    catch (RazerException e) when (e.Silent) { asleep = true; }
                }
                _wake.WaitOne(1000);
            }
            // The working memory gets back what it had. A stored one stays.
            if (!Model.IsStored && _taken.Contains(true) && link.Present) mouse.Put(new bool[_taken.Length]);
        }
        catch (RazerException e) when (_quit || _off) { Detail?.Invoke($"{Model.Name} was not given back: {e.Message}"); }
    }

    void Give(KeyMouseDriver mouse)
    {
        var wanted = Wanted();
        if (_refused?.SequenceEqual(wanted) == true && !_store) return;
        if (wanted.Contains(true) && !FarKeys.Take(this))
        {
            _refused = wanted;
            Problem?.Invoke($"Another mouse is using the keys F13 to F24, so the {Model.Name} can't have macros now. Unplug the other one and press Reconnect.");
            return;
        }
        for (int i = 0; i < wanted.Length; i++)
            if (wanted[i] && !(i < _taken.Length && _taken[i]) && UsedBy?.Invoke($"F{13 + i}") is { } keyboard)
            {
                _refused = wanted;
                Problem?.Invoke($"The button {Model.Buttons[i].Name} of the {Model.Name} can't have a macro, because the {keyboard} uses the same hidden key F{13 + i}. Set the button to Default, or free the key on the keyboard and press Reconnect.");
                if (!_taken.Contains(true)) FarKeys.Leave(this);
                return;
            }
        _refused = null;
        try { mouse.Put(wanted); }
        catch (RazerException e) when (!e.Silent)
        {
            _refused = wanted;
            Problem?.Invoke(e.Message);
        }
        Listen(mouse.Taken);
    }

    /// <summary>Runs on the thread of the keyboard hook, which must not wait.</summary>
    bool Hear(SeenInput e)
    {
        var taken = _taken;
        if (e.Ours || e.Made || Naga.ButtonOf(e.Key) is not (>= 0 and var i) || i >= taken.Length || !taken[i]) return false;
        var button = Model.Buttons[i];
        string slot = MacroPlayer.Slot(Device, button.Id);
        lock (_down)
            if (e.Down ? !_down.Add(button.Id) : !_down.Remove(button.Id)) return true;
        if (!e.Down)
        {
            player.Release(slot);
            return true;
        }
        ButtonPressed?.Invoke(button.Id);
        if (!_setup.Buttons.TryGetValue(button.Id, out var macro)) macro = KeyMouse.OwnAction(button);
        if (macro != null) player.Press(slot, macro);
        return true;
    }

    void LetGo()
    {
        lock (_down) _down.Clear();
        player.StopAll(Device);
    }

    public void Dispose()
    {
        _quit = true;
        _wake.Set();
        if (_thread is { IsAlive: true }) _thread.Join(5000);
    }
}
