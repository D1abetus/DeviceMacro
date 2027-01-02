namespace DeviceMacro.Core;

/// <summary>What differs between Corsair's newer keyboards.</summary>
/// <param name="Head">What each command starts with.</param>
/// <param name="Packet">The length of a command with its empty report number.</param>
/// <param name="Commands">The USB interface that takes the commands. The keys are told on the next one.</param>
/// <param name="Keys">The macro keys with their numbers.</param>
/// <param name="EventAt">Where in a report of the keys its kind is.</param>
/// <param name="DialIsVolume">The dial is the volume dial, and does nothing by itself while a program has the keyboard.</param>
public sealed record BragiModel(string Name, int[] Products, byte[] Head, int Packet, int Commands, IReadOnlyList<(BoxControl Control, int Number)> Keys, int EventAt, bool HasDial = false, bool DialIsVolume = false)
{
    public IReadOnlyList<BoxControl> Controls { get; } =
        [.. Keys.Select(k => k.Control), .. HasDial ? [new(Bragi.DialLeft, "Dial left", DialIsVolume ? "Volume down" : "Nothing"), new BoxControl(Bragi.DialRight, "Dial right", DialIsVolume ? "Volume up" : "Nothing")] : Array.Empty<BoxControl>()];
}

/// <summary>
/// Corsair's newer keyboards, which take other commands than the K95. The facts are from the OpenLinkHub and ckb-next projects, where people use
/// them with real keyboards. No input or output here.
/// </summary>
public static class Bragi
{
    public const string DialLeft = "DialLeft", DialRight = "DialRight", DialPress = "DialPress";
    /// <summary>The usages of <see cref="Values"/>: the number of a key, or the dial.</summary>
    const uint KeyPage = 0xFFF1_0000, Dial = 0xFFF2_0000;
    const int KeyBits = 160;

    static IEnumerable<(BoxControl, int)> Six(string letter) => Enumerable.Range(0, 6).Select(i => (new BoxControl($"{letter}{i + 1}", $"{letter}{i + 1} key"), 131 + i));

    public static readonly BragiModel K100 = new("K100 RGB", [0x1B7C, 0x1B7D, 0x1BC5], [0x08], 1025, 1, [.. Six("G"), (new(DialPress, "Dial press"), 137)], 1, true);
    public static readonly BragiModel K55 = new("K55 RGB PRO", [0x1BA4], [0x08], 65, 1, [.. Six("G")], 1);
    public static readonly BragiModel Vanguard = new("Vanguard Air 99", [0x2B21], [0x00, 0x01, 0x01], 1025, 2, [.. Six("S"), (new("Deck", "Stream Deck key"), 138), (new(DialPress, "Dial press", "Mute"), 129)], 3, true, true);
    public static readonly BragiModel[] Models = [K100, K55, Vanguard];

    public static BragiModel? Find(int product) => Models.FirstOrDefault(m => m.Products.Contains(product));
    public static BragiModel? ByName(string? name) => Models.FirstOrDefault(m => m.Name == name);
    public static BoxControl Control(string id) => Models.SelectMany(m => m.Controls).First(c => c.Id == id);

    static byte[] Packet(BragiModel m, byte[] command, ReadOnlySpan<byte> data = default)
    {
        var p = new byte[m.Packet];
        m.Head.CopyTo(p, 1);
        command.CopyTo(p, 1 + m.Head.Length);
        data.CopyTo(p.AsSpan(1 + m.Head.Length + command.Length));
        return p;
    }

    /// <summary>Takes the keyboard from its own settings, or gives it back to them.</summary>
    public static IEnumerable<byte[]> Take(BragiModel m, bool on)
    {
        // The Vanguard wants a number first. Any will do.
        if (on && m == Vanguard) yield return Packet(m, [0x1B, 0x01, 0x4D, 0x61, 0x63, 0x72]);
        yield return Packet(m, [0x01, 0x03, 0x00, (byte)(on ? 2 : 1)]);
    }

    public static byte[] AskFirmware(BragiModel m) => Packet(m, [0x02, 0x13]);
    /// <summary>Without this now and then, the keyboard goes back to its own settings.</summary>
    public static byte[] StillHere(BragiModel m) => Packet(m, [0x12]);
    public static byte[] OpenLights(BragiModel m) => Packet(m, m == K55 ? [0x0D, 0x00, 0x01] : [0x0D, 0x01, 0x22]);

    /// <summary>All lights in one color.</summary>
    public static byte[] Color(BragiModel m, Rgb c)
    {
        if (m == K55)
        {
            // Five zones after an empty place, first all reds, then all greens and all blues.
            byte[] zones = [18, 0, 0, 0, .. new byte[18]];
            for (int i = 1; i < 6; i++) (zones[4 + i], zones[10 + i], zones[16 + i]) = (c.R, c.G, c.B);
            return Packet(m, [0x06, 0x00], zones);
        }
        int length = m == K100 ? 581 : 434;
        var data = new byte[6 + length];
        (data[0], data[1], data[4]) = ((byte)length, (byte)(length >> 8), 0x12);
        for (int i = 0; i + 2 < length; i += 3) (data[6 + i], data[7 + i], data[8 + i]) = (c.R, c.G, c.B);
        return Packet(m, [0x06, 0x01], data);
    }

    // The keys that the Vanguard has, by what they are told to do: two numbers for each group, for typing and for telling only the program.
    static readonly int[] Pairs59 = [.. Enumerable.Range(58, 12), 12, 18, 19, 95, 97, 56, 89, 91, 98], Pairs63 = [105, 106, 107, 110, 111],
        // The last two are the extra keys of European layouts. No source tells of them, so they are guessed to be like the letters.
        Pairs57 = [.. Enumerable.Range(4, 8), 13, 14, 15, 16, 17, .. Enumerable.Range(20, 30), 51, 52, 53, 54, 55, 57, .. Enumerable.Range(74, 15), 90, 92, 93, 94, 96, 99, 108, 122, .. Enumerable.Range(130, 9), 50, 100];

    /// <summary>For each key, whether it types or only tells this app.</summary>
    internal static byte[] Table(BragiModel m, Func<string, bool> isOurs)
    {
        var ours = m.Keys.Where(k => isOurs(k.Control.Id)).Select(k => k.Number).ToHashSet();
        var table = new byte[m == K100 ? 138 : m == K55 ? 137 : 141];
        if (m != Vanguard)
        {
            for (int i = 0; i < table.Length; i++) table[i] = ours.Contains(i) ? (byte)0 : (byte)1;
            return table;
        }
        foreach (var (keys, types) in new[] { (Pairs57, 57), (Pairs59, 59), (Pairs63, 63) })
            foreach (int k in keys) table[k] = (byte)(ours.Contains(k) ? types - 1 : types);
        return table;
    }

    /// <summary>The commands that tell which keys are for this app only.</summary>
    public static IEnumerable<byte[]> Keys(BragiModel m, Func<string, bool> isOurs)
    {
        byte place = m == K55 ? (byte)1 : (byte)2;
        var table = Table(m, isOurs);
        byte[] all = [(byte)table.Length, (byte)(table.Length >> 8), 0, 0, .. table];
        yield return Packet(m, [0x0D, place, 0x02]);
        int most = m.Packet - 1 - m.Head.Length - 2;
        for (int at = 0; at < all.Length; at += most)
            yield return Packet(m, [at == 0 ? (byte)0x06 : (byte)0x07, place], all.AsSpan(at, Math.Min(most, all.Length - at)));
        yield return Packet(m, [0x05, 0x01, place]);
    }

    /// <summary>Reads a report, without its number, from the interface that tells about keys.</summary>
    public static IReadOnlyList<BoxValue> Values(BragiModel m, ReadOnlySpan<byte> r)
    {
        int at = m.EventAt;
        if (r.Length < at + 1 + KeyBits / 8) return [];
        if (r[at] == 0x05 && m.HasDial) return [new(Dial, (sbyte)r[at + 3], -1, 1)];
        if (r[at] != 0x02) return [];
        var values = new List<BoxValue>();
        foreach (var (_, n) in m.Keys) values.Add(new(KeyPage | (uint)n, r[at + 1 + n / 8] >> n % 8 & 1, 0, 1));
        return values;
    }

    public static IEnumerable<(string Id, bool Down)> Read(BragiModel m, BoxValue v)
    {
        if (v.Usage == Dial && v.Value != 0)
        {
            string id = v.Value > 0 ? DialRight : DialLeft;
            yield return (id, true);
            yield return (id, false);
        }
        else if (v.Usage >> 16 == KeyPage >> 16)
            foreach (var (control, n) in m.Keys)
                if (n == (v.Usage & 0xFFFF)) yield return (control.Id, v.Value != 0);
    }
}

/// <summary>Keeps one of Corsair's newer keyboards connected: its macro keys, and its lights in one color.</summary>
public sealed class BragiSession(IBoxFinder finder, MacroPlayer player, DeviceSetup setup, string device = DeviceIds.Bragi, BragiModel? model = null)
    : BoxSession(finder, player, setup, device, "Corsair keyboard", "Corsair keyboard not found. Check its cable.")
{
    const int AliveMs = 20_000, FrameMs = 50;
    static Macro Media(MediaAction a) => new() { Steps = [new() { Kind = StepKind.Media, Media = a }] };
    static readonly Dictionary<string, Macro> Volume = new() { [Bragi.DialLeft] = Media(MediaAction.VolumeDown), [Bragi.DialRight] = Media(MediaAction.VolumeUp), [Bragi.DialPress] = Media(MediaAction.Mute) };

    string _ours = "";
    Rgb? _shown;
    long _told, _seen;
    bool _moving;

    /// <summary>How long the keyboard needs before it takes colors.</summary>
    internal static int LightsMs { get; set; } = 500;

    public BragiModel Model { get; private set; } = model ?? Bragi.K100;
    protected override string Title(int product) => Model.Name;
    protected override int Rest => _moving ? FrameMs : 1000;

    protected override void Begin(IBoxLink link)
    {
        Model = Bragi.Find(link.Product) ?? Model;
        Take(link);
    }

    void Take(IBoxLink link)
    {
        (_ours, _shown, _told, _seen) = ("", null, Environment.TickCount64, Environment.TickCount64);
        if (link is IAskLink talks && talks.Ask(Bragi.AskFirmware(Model)) is { } a) Say($"{Model.Name}: firmware {Convert.ToHexString(a.AsSpan(0, Math.Min(a.Length, 12)))}");
        foreach (var p in Bragi.Take(Model, true)) link.Write(p);
        link.Write(Bragi.OpenLights(Model));
        Thread.Sleep(LightsMs);
    }

    protected override void Work(IBoxLink link)
    {
        long now = Environment.TickCount64;
        // The PC slept, and the keyboard is back to its own settings.
        if (now - _seen > 10_000) Take(link);
        _seen = Environment.TickCount64;
        var setup = Setup;
        var ours = Model.Keys.Select(k => k.Control.Id).Where(setup.Buttons.ContainsKey).ToList();
        string text = string.Join(",", ours);
        if (text != _ours)
        {
            foreach (var p in Bragi.Keys(Model, ours.Contains)) link.Write(p);
            _ours = text;
        }
        var light = setup.Lighting;
        bool painted = Paint.Any;
        _moving = Paint.Moves || light.Effect is LightEffect.Breathing or LightEffect.Cycle or LightEffect.Wave or LightEffect.Music;
        var color = ColorAt(light, now / 1000.0, Feed);
        if (painted && Paint.At(now)(null) is { } over) color = over;
        if (color != _shown)
        {
            link.Write(Bragi.Color(Model, color));
            _shown = color;
        }
        if (now - _told < AliveMs) return;
        _told = now;
        link.Write(Bragi.StillHere(Model));
    }

    /// <summary>One color for the whole keyboard, so a wave goes through the same colors as the cycle.</summary>
    internal static Rgb ColorAt(Lighting l, double seconds, ILightFeed? feed = null)
    {
        double phase = seconds / Math.Max(0.1, l.Seconds), brightness = l.Brightness / 100.0;
        if (!Rgb.TryParse(l.BaseColor, out var color)) color = new(255, 255, 255);
        if (l.Effect is LightEffect.Cycle or LightEffect.Wave) color = Rgb.FromHue(phase);
        if (l.Effect == LightEffect.Breathing) brightness *= 0.5 - 0.5 * Math.Cos(phase * 2 * Math.PI);
        if (!Rgb.TryParse(l.SecondColor, out var second)) second = color;
        if (l.Effect == LightEffect.Gradient) color = LightRenderer.Mix(color, second, 0.5);
        if (l.Effect == LightEffect.Fire) color = new(255, 90, 0);
        // The beat is in the low sounds.
        if (l.Effect == LightEffect.Music) return LightRenderer.Mix(Rgb.Black, LightRenderer.Mix(color, second, Beat(feed)), 0.1 + 0.9 * Beat(feed)).Scale(brightness);
        return l.Effect == LightEffect.Off ? Rgb.Black : color.Scale(brightness);
    }

    static double Beat(ILightFeed? feed) => feed?.Bands is { Count: > 0 } b ? b.Take(Math.Max(1, b.Count / 3)).Max() : 0;

    /// <summary>What macros have changed in the lights.</summary>
    public LightPaint Paint { get; } = new();
    public ILightFeed? Feed { get; init; }

    public void Light(LightStep what, IReadOnlyList<string>? keys, Rgb color, int ms, int times)
    {
        // All keys have one color here, so single keys can't be told apart.
        if (keys is { Count: > 0 }) return;
        Paint.Do(what, null, color, ms, times);
        Wake();
    }

    protected override void End(IBoxLink link)
    {
        foreach (var p in Bragi.Take(Model, false)) link.Write(p);
    }

    protected override IEnumerable<(string Id, bool Down)> Read(BoxValue value, Func<string, bool> wasDown)
    {
        foreach (var (id, down) in Bragi.Read(Model, value))
        {
            // The dial only tells this app that it turned.
            if (down && !wasDown(id) && Model.DialIsVolume && !Setup.Buttons.ContainsKey(id) && Volume.TryGetValue(id, out var own)) Player.Press(MacroPlayer.Slot(Device, id), own);
            yield return (id, down);
        }
    }
}
