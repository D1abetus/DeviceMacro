using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeviceMacro.Core;

/// <summary>How an image is turned before it is sent. Mirrored swaps rows and columns.</summary>
public enum DeckTurn { None, Half, Left, Mirrored }

/// <summary>What a report from the Stream Deck tells. Only one of these is set.</summary>
/// <param name="Keys">Which keys are down, touch keys last.</param>
/// <param name="Dials">Which dials are pressed.</param>
/// <param name="Turns">How many notches each dial turned, right being positive.</param>
/// <param name="Touch">Where the touch strip was tapped, in pixels from the left.</param>
/// <param name="Tapped">A key that only tells that it was pressed, and never when it comes up.</param>
/// <param name="Long">The finger stayed on the strip.</param>
/// <param name="Swipe">1 for a swipe to the next page, -1 to the previous one.</param>
public sealed record DeckReport(bool[]? Keys = null, bool[]? Dials = null, int[]? Turns = null, int? Touch = null, int Swipe = 0, bool Long = false, int? Tapped = null);

/// <summary>
/// The sizes and messages of each Stream Deck, from https://docs.elgato.com/streamdeck/hid and the python-elgato-streamdeck project. No input or output here.
/// </summary>
/// <param name="WindowWidth">The strip above the dials, or the small display of the Neo.</param>
/// <param name="PingMs">How often it must hear that a program is there, or 0. Without that it goes back to its own pictures.</param>
public sealed record DeckModel(string Name, int[] Products, int Columns, int Rows, DeckModel.Family Kind = DeckModel.Family.Current,
    int KeyWidth = 0, int KeyHeight = 0, DeckTurn Turn = DeckTurn.Half, int Dials = 0, int TouchKeys = 0, int WindowWidth = 0, int WindowHeight = 0, int PingMs = 0)
{
    public enum Family { Original, Mini, Current, Dock }

    public const int Vendor = 0x0FD9, Corsair = 0x1B1C, Ajazz = 0x0300, Mirabox = 0x5548;

    public static readonly DeckModel Standard = new("Stream Deck", [0x006D, 0x0080, 0x00A5, 0x00B9], 5, 3, KeyWidth: 72, KeyHeight: 72);
    public static readonly DeckModel Xl = new("Stream Deck XL", [0x006C, 0x008F, 0x00BA], 8, 4, KeyWidth: 96, KeyHeight: 96);
    /// <summary>The right end of Corsair's keyboard. The rest of it is an ordinary keyboard. Its messages are from the node-elgato-stream-deck project (MIT).</summary>
    public static readonly DeckModel Galleon = new("Corsair Galleon 100 SD", [0x2B18], 3, 4, KeyWidth: 160, KeyHeight: 160, Turn: DeckTurn.None, Dials: 2, WindowWidth: 720, WindowHeight: 384, PingMs: 500);
    /// <summary>
    /// The same device under several names. Its messages are from deck-commander and ajazz-control-center, which agree about them. It has 15 keys and never tells
    /// when one comes up. The command that changes its own start picture is left out on purpose, because that is written for good.
    /// </summary>
    public static readonly DeckModel Dock = new("Ajazz AKP153 / Mirabox HSV293S", [0x1001, 0x1002, 0x1010, 0x1020, MiraboxDock], 5, 3, Family.Dock, 85, 85, DeckTurn.Left, PingMs: 10_000);
    const int MiraboxDock = 0x6674;

    public static readonly DeckModel[] All =
    [
        Standard,
        new("Stream Deck (first model)", [0x0060], 5, 3, Family.Original, 72, 72),
        new("Stream Deck Mini", [0x0063, 0x0090, 0x00B3, 0x00B8], 3, 2, Family.Mini, 80, 80, DeckTurn.Mirrored),
        Xl,
        new("Stream Deck Neo", [0x009A], 4, 2, KeyWidth: 96, KeyHeight: 96, TouchKeys: 2, WindowWidth: 248, WindowHeight: 58),
        new("Stream Deck +", [0x0084], 4, 2, KeyWidth: 120, KeyHeight: 120, Turn: DeckTurn.None, Dials: 4, WindowWidth: 800, WindowHeight: 100),
        new("Stream Deck + XL", [0x00C6], 9, 4, KeyWidth: 112, KeyHeight: 112, Turn: DeckTurn.Left, Dials: 6, WindowWidth: 1200, WindowHeight: 100),
        new("Stream Deck Studio", [0x00AA], 16, 2, KeyWidth: 80, KeyHeight: 120, Turn: DeckTurn.None, Dials: 2),
        new("Stream Deck Pedal", [0x0086], 3, 1),
        Galleon,
        Dock
    ];

    public static DeckModel? Find(int product) => All.FirstOrDefault(m => m.Products.Contains(product));
    public static DeckModel? Find(int vendor, int product) => Find(product) is { } m && m.MakerOf(product) == vendor ? m : null;

    int MakerOf(int product) => this == Galleon ? Corsair : this != Dock ? Vendor : product == MiraboxDock ? Mirabox : Ajazz;
    /// <summary>Its big display is above the keys and can't be touched.</summary>
    public bool HasScreen => WindowHeight > KeyHeight && HasStrip;

    public int KeyCount => Columns * Rows;
    public bool HasImages => KeyWidth > 0;
    /// <summary>The touch strip above the dials shows and does something for each dial.</summary>
    public bool HasStrip => Dials > 0 && WindowWidth > 0;
    /// <summary>The first two families take plain bitmaps, the rest JPEG.</summary>
    public bool IsBitmap => Kind is Family.Original or Family.Mini;
    public bool IsDock => Kind == Family.Dock;

    /// <summary>Everything on it that can be set up, by its place on a page.</summary>
    public IEnumerable<string> Places =>
    [
        .. from y in Enumerable.Range(0, Rows) from x in Enumerable.Range(0, Columns) select $"{x},{y}",
        .. Enumerable.Range(1, TouchKeys).Select(i => $"n{i}"),
        .. Enumerable.Range(1, HasStrip ? Dials : 0).Select(i => $"t{i}"),
        .. Enumerable.Range(1, Dials).SelectMany(i => new[] { $"d{i}-", $"d{i}", $"d{i}+" })
    ];

    /// <summary>The first model counts its keys from the right.</summary>
    int Wire(int key) => Kind == Family.Original ? key / Columns * Columns + Columns - 1 - key % Columns : key;

    /// <summary>A Stream Dock counts its keys down each column, from the right, from one.</summary>
    int DockKey(int key) => (Columns - 1 - key % Columns) * Rows + key / Columns + 1;

    public DeckReport? Decode(byte[] r)
    {
        if (IsDock)
        {
            // An answer to a command looks the same, but without a key.
            if (r.Length < 11 || r[0] != 0 || r[1] != 'A' || r[2] != 'C' || r[3] != 'K') return null;
            return Enumerable.Range(0, KeyCount).Where(k => DockKey(k) == r[10]).Select(k => new DeckReport(Tapped: k)).FirstOrDefault();
        }
        if (r.Length < 2 || r[0] != 1) return null;
        bool[] Down(int from, int count) => [.. Enumerable.Range(0, count).Select(i => from + i < r.Length && r[from + i] != 0)];
        if (Kind != Family.Current)
        {
            var raw = Down(1, KeyCount);
            return new(Keys: [.. Enumerable.Range(0, KeyCount).Select(k => raw[Wire(k)])]);
        }
        if (r[1] == 0) return new(Keys: Down(4, KeyCount + TouchKeys));
        if (r.Length < 14) return null;
        int Word(int at) => r[at] | r[at + 1] << 8;
        return (r[1], r[4]) switch
        {
            (2, 1 or 2) => new(Touch: Word(6), Long: r[4] == 2),
            (2, 3) when Math.Abs(Word(10) - Word(6)) > 40 => new(Swipe: Word(10) < Word(6) ? 1 : -1),
            (3, 0) => new(Dials: Down(5, Dials)),
            (3, 1) => new(Turns: [.. Enumerable.Range(0, Dials).Select(i => (int)(sbyte)r[5 + i])]),
            _ => null
        };
    }

    static byte[] Feature(int length, params byte[] start)
    {
        Array.Resize(ref start, length);
        return start;
    }

    // --- the commands of a Stream Dock: 512 bytes after the number of the report, which is zero ---
    static byte[] DockCommand(string name, params byte[] values) => Feature(513, [0, .. "CRT"u8, 0, 0, .. System.Text.Encoding.ASCII.GetBytes(name), .. values]);
    static readonly byte[] DockClear = [0, 0, 0, 0xFF];
    /// <summary>Makes what was sent visible.</summary>
    public static byte[] DockShow() => DockCommand("STP");
    /// <summary>Wakes it up and empties its keys.</summary>
    public static byte[][] DockStart() => [DockCommand("DIS"), DockCommand("CLE", DockClear), DockShow()];

    public byte[] Brightness(int percent) => IsDock ? DockCommand("LIG", 0, 0, (byte)Math.Clamp(percent, 0, 100)) : IsBitmap
        ? Feature(17, 0x05, 0x55, 0xAA, 0xD1, 0x01, (byte)Math.Clamp(percent, 0, 100))
        : Feature(32, 0x03, 0x08, (byte)Math.Clamp(percent, 0, 100));

    /// <summary>Shows Elgato's logo, as before any program used the device.</summary>
    public byte[] Logo() => IsDock ? DockCommand("CLE", DockClear) : IsBitmap ? Feature(17, 0x0B, 0x63) : Feature(32, 0x03, 0x02);

    /// <summary>The light of a touch key, counted from 0.</summary>
    public byte[] TouchKeyLight(int key, Rgb c) => Feature(32, 0x03, 0x06, (byte)(KeyCount + key), c.R, c.G, c.B);

    /// <summary>The messages that put an image on a key.</summary>
    public IEnumerable<byte[]> KeyImage(int key, byte[] image)
    {
        if (IsDock) return [DockCommand("BAT", 0, 0, (byte)(image.Length >> 8), (byte)image.Length, (byte)DockKey(key)), .. image.Chunk(512).Select(part => Feature(513, [0, .. part]))];
        int size = Kind == Family.Original ? 8191 : 1024, head = IsBitmap ? 16 : 8;
        // The first model wants exactly two halves.
        int most = Kind == Family.Original ? (image.Length + 1) / 2 : size - head;
        return Parts(image, size, most, (part, last, length) => Kind switch
        {
            Family.Original => [0x02, 0x01, (byte)(part + 1), 0, last, (byte)(Wire(key) + 1), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
            Family.Mini => [0x02, 0x01, (byte)part, 0, last, (byte)(key + 1), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
            _ => [0x02, 0x07, (byte)key, last, (byte)length, (byte)(length >> 8), (byte)part, (byte)(part >> 8)]
        });
    }

    public byte[] Ping() => IsDock ? DockCommand("CONNECT") : Feature(32, 0x03, 0x27);

    /// <summary>The messages that fill the strip above the dials or the small display.</summary>
    public IEnumerable<byte[]> WindowImage(byte[] image) => HasScreen
        // An image for a part of the display, which here is all of it: its place, size and then the same as below.
        ? Parts(image, 1024, 1008, (part, last, length) => [0x02, 0x0C, 0, 0, 0, 0, (byte)WindowWidth, (byte)(WindowWidth >> 8), (byte)WindowHeight, (byte)(WindowHeight >> 8),
            last, (byte)part, (byte)(part >> 8), (byte)length, (byte)(length >> 8), 0])
        : Parts(image, 1024, 1016, (part, last, length) => [0x02, 0x0B, 0, last, (byte)length, (byte)(length >> 8), (byte)part, (byte)(part >> 8)]);

    static IEnumerable<byte[]> Parts(byte[] image, int size, int most, Func<int, byte, int, byte[]> head)
    {
        for (int part = 0; part * most < image.Length; part++)
        {
            int from = part * most, length = Math.Min(most, image.Length - from);
            var message = new byte[size];
            byte[] start = head(part, from + length == image.Length ? (byte)1 : (byte)0, length);
            start.CopyTo(message, 0);
            image.AsSpan(from, length).CopyTo(message.AsSpan(start.Length));
            yield return message;
        }
    }
}

/// <summary>
/// One key, dial or touch key on one page. Keys are "column,row" from 0, so that they stay in place on a bigger Stream Deck.
/// "d1" is pressing the first dial, "d1-" and "d1+" turning it left and right, "t1" the touch strip above it, "n1" the first touch key.
/// </summary>
public readonly record struct DeckPlace(string Page, string Key)
{
    /// <summary>The name settings use for this place's action.</summary>
    public string Id => $"{Page}/{Key}";
    public (int X, int Y)? Cell => Key.Split(',') is [var a, var b] && int.TryParse(a, out int x) && int.TryParse(b, out int y) && x is >= 0 and < 16 && y is >= 0 and < 16 ? (x, y) : null;

    public string Name => Cell is var (x, y) ? $"Key {x + 1}, row {y + 1}" : Key[0] switch
    {
        'n' => Key == "n1" ? "Left touch key" : "Right touch key",
        't' => $"Touch strip {Key[1..]}",
        _ => Key[^1] switch { '-' => $"Dial {Key[1..^1]} left", '+' => $"Dial {Key[1..^1]} right", _ => $"Dial {Key[1..]} press" }
    };

    /// <summary>What it does until something is chosen.</summary>
    public string Default => Key switch { "n1" => "Previous page", "n2" => "Next page", _ => "Nothing" };

    public static DeckPlace? Parse(string id)
    {
        int cut = id.LastIndexOf('/');
        return cut > 0 && new DeckPlace(id[..cut], id[(cut + 1)..]) is var p && IsKey(p.Key) ? p : null;
    }

    public static bool IsKey(string key) => new DeckPlace("", key).Cell != null
        || key.Length is 2 or 3 && key[0] is 'd' or 't' or 'n' && key[1] is >= '1' and <= '6' && (key.Length == 2 || key[0] == 'd' && key[2] is '-' or '+');
}

/// <summary>How a key looks, as far as the person chose it. A record, so that two looks can be compared.</summary>
public sealed record DeckLook
{
    public const string FirstColor = "#000000";
    /// <summary>What <see cref="FirstColor"/> was in version 0.25.0 and older.</summary>
    internal const string OldFirstColor = "#1E3A5F";
    /// <summary>Empty shows what the key does.</summary>
    public string Label { get; init; } = "";
    public string Color { get; init; } = FirstColor;
    /// <summary>The name of a file in the app's own folder of key images.</summary>
    public string? Image { get; init; }
    /// <summary>An icon of the library, by its name, and its own color, or null for one that is seen well on the key.</summary>
    public string? Icon { get; init; }
    public string? IconColor { get; init; }
    /// <summary>How much of the key the icon fills, in percent.</summary>
    public int IconSize { get; init; } = FirstIconSize;
    public const int FirstIconSize = 60, LeastIconSize = 25, MostIconSize = 100;
    public DeckStyle Style { get; init; }
    /// <summary>A key that turns something on or off in OBS or Discord does not change its look by that.</summary>
    public bool Still { get; init; }
    /// <summary>The look while that is on or muted. Without an icon, the own one is crossed over if it can be.</summary>
    public string OnColor { get; init; } = FirstOnColor;
    public const string FirstOnColor = "#B91C1C";
    public string? OnIcon { get; init; }
    public string? OnImage { get; init; }

    internal DeckLook Repaired() => this with
    {
        Label = Label ?? "", Color = Rgb.TryParse(Color, out _) ? Color : FirstColor, OnColor = Rgb.TryParse(OnColor, out _) ? OnColor : FirstOnColor,
        IconColor = Rgb.TryParse(IconColor, out _) ? IconColor : null, IconSize = IconSize == 0 ? FirstIconSize : Math.Clamp(IconSize, LeastIconSize, MostIconSize), Style = Enum.IsDefined(Style) ? Style : DeckStyle.Plain
    };
}

/// <summary>One page of the Stream Deck. What the keys do is in the profile's buttons; this holds how they look.</summary>
public sealed class DeckPage
{
    /// <summary>The next and the previous page, in steps and actions that open a page.</summary>
    public const string Next = "+", Previous = "-";
    /// <summary>For a key that opens nothing and shows which page is open.</summary>
    public const string Indicator = "#";
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public Dictionary<string, DeckLook> Keys { get; set; } = [];
    /// <summary>The look that keys on this page get at first, chosen with "Style". Null for the color is the usual one.</summary>
    public DeckStyle Style { get; set; }
    public string? StyleColor { get; set; }

    /// <summary>How a key looks for which nothing else has been chosen.</summary>
    [JsonIgnore] public DeckLook FirstLook => new() { Style = Style, Color = StyleColor ?? DeckLook.FirstColor };

    /// <summary>Gives all keys of the page the same style.</summary>
    /// <param name="color">Null lets each key keep its own.</param>
    public void UseStyle(DeckStyle style, string? color)
    {
        (Style, StyleColor) = (style, color ?? StyleColor);
        foreach (var (key, look) in Keys.ToList()) Keys[key] = look with { Style = style, Color = color ?? look.Color, IconColor = color == null ? look.IconColor : null };
    }
}

/// <summary>Everything that is drawn on a key.</summary>
/// <param name="Text">Each line of it starts a new line on the key.</param>
/// <param name="Active">Its macro is running.</param>
/// <param name="Clock">The first line is the time, which is big. The session fills it in.</param>
/// <param name="Tool">A counter, stopwatch or timer, whose first line is big too.</param>
/// <param name="Load">How busy a part of the computer is, whose first line is big too.</param>
/// <param name="Frame">Which image of an animation is shown. Null for a picture that stands still.</param>
public sealed record DeckFace(string Text, string Color, string? Image = null, bool Active = false, int? Frame = null, ClockStyle? Clock = null, DeckTool? Tool = null, Load? Load = null)
{
    public string? Icon { get; init; }
    public string? IconColor { get; init; }
    public int IconSize { get; init; } = DeckLook.FirstIconSize;
    public DeckStyle Style { get; init; }
    public DeckWatch? Watch { get; init; }
    /// <summary>The look while what it follows is on.</summary>
    public string? OnColor { get; init; }
    public string? OnIcon { get; init; }
    public string? OnImage { get; init; }
    /// <summary>What it follows is on now.</summary>
    public bool Lit { get; init; }

    public static DeckFace Of(DeckLook l) => new(l.Label, l.Color, l.Image) { Icon = l.Icon, IconColor = l.IconColor, IconSize = l.IconSize, Style = l.Style };
    /// <summary>Lights up with what it follows.</summary>
    public DeckFace Following(DeckWatch watch, DeckLook? l) => this with { Watch = watch, OnColor = l?.OnColor ?? DeckLook.FirstOnColor, OnIcon = l?.OnIcon, OnImage = l?.OnImage };

    /// <summary>The first line is big, because it is what the key is for.</summary>
    public bool IsBig => Clock != null || Tool != null || Load != null || Watch is { Kind: DeckWatchKind.Variable } or { Claude: ClaudeKey.FiveHours or ClaudeKey.Week };

    public static readonly DeckFace Empty = new("", "#000000");
}

public sealed record DeckPageSetup(string Id, string Name, IReadOnlyDictionary<string, DeckFace> Faces);

/// <summary>What the Stream Deck plays and shows, handed to its session. Nobody changes it afterwards.</summary>
public sealed record DeckSetup(IReadOnlyList<DeckPageSetup> Pages, IReadOnlyDictionary<string, Macro?> Buttons, int Brightness, IReadOnlyDictionary<string, DeckTally>? Tallies = null);

/// <summary>Everything a profile holds for the Stream Deck, for undoing changes.</summary>
public sealed class DeckState
{
    public List<DeckPage> Pages { get; set; } = [];
    public Dictionary<string, ButtonAction> Buttons { get; set; } = [];
}

public sealed partial class Config
{
    /// <summary>How bright the Stream Deck is, 0 to 100.</summary>
    public int DeckBrightness { get; set; } = 70;

    /// <summary>The keys that had the old first color have been made black. Done once, so that the color can still be chosen.</summary>
    public bool DeckKeysBlack { get; set; }

    /// <summary>A key with a text or a picture was saved with its color, also when nobody had chosen one.</summary>
    void BlackenDeckKeys()
    {
        if (DeckKeysBlack) return;
        DeckKeysBlack = true;
        foreach (var page in Profiles.SelectMany(p => p.DeckPages))
            foreach (var (key, look) in page.Keys.ToList())
                if (look.Color.Equals(DeckLook.OldFirstColor, StringComparison.OrdinalIgnoreCase)) page.Keys[key] = look with { Color = DeckLook.FirstColor };
    }

    /// <summary>What a button turns on or off in OBS or Discord, also when that is the only step of its macro.</summary>
    public DeckWatch? StateOf(ButtonAction a) => a.Kind == ActionKind.Step ? DeckWatch.Of(a.Step) : a.Kind == ActionKind.Macro && FindMacro(a.MacroId) is { Steps: [var only], Branches: null } ? DeckWatch.Of(only) : null;

    /// <param name="describe">Says what the button with this id does, for keys without a text of their own.</param>
    public DeckSetup DeckSetup(Func<string, string> describe, string device = DeviceIds.StreamDeck)
    {
        var profile = CurrentOf(device).SettingsOf(device);
        var actions = profile.ButtonsOf(DeviceIds.StreamDeck);
        DeckPageSetup Page(DeckPage p)
        {
            var faces = p.Keys.ToDictionary(k => k.Key, k => DeckFace.Of(k.Value));
            foreach (var (id, a) in actions)
            {
                if (DeckPlace.Parse(id) is not { } place || place.Page != p.Id || a.Kind == ActionKind.Disabled) continue;
                var face = faces.GetValueOrDefault(place.Key) ?? DeckFace.Of(p.FirstLook);
                if (a is { Kind: ActionKind.Page, Page: DeckPage.Indicator })
                {
                    // The number comes first, because the end of a long text may be cut.
                    faces[place.Key] = face with { Text = $"{profile.DeckPages.IndexOf(p) + 1}/{profile.DeckPages.Count}\n{(face.Text.Length > 0 ? face.Text : p.Name)}" };
                    continue;
                }
                if (a.Kind == ActionKind.Clock)
                {
                    faces[place.Key] = face with { Clock = a.Clock ?? ClockStyle.Time };
                    continue;
                }
                if (a.Kind == ActionKind.Load)
                {
                    faces[place.Key] = face with { Load = a.Load ?? Core.Load.Cpu };
                    continue;
                }
                if (DeckTool.Of(a) is { } tool)
                {
                    faces[place.Key] = face with { Tool = tool };
                    continue;
                }
                var look = p.Keys.GetValueOrDefault(place.Key);
                if (a.Kind == ActionKind.Variable)
                {
                    string variable = MacroVariables.Clean(a.Variable);
                    faces[place.Key] = (face.Text.Length > 0 ? face : face with { Text = variable }) with { Watch = new(DeckWatchKind.Variable, variable) };
                    continue;
                }
                if (a.Kind == ActionKind.Song)
                {
                    faces[place.Key] = face with { Watch = new(DeckWatchKind.Song) };
                    continue;
                }
                if (a.Kind is ActionKind.ClaudeUse or ActionKind.ClaudeAnswer)
                {
                    faces[place.Key] = face.Following(new(DeckWatchKind.Claude, Claude: a.Claude ?? (a.Kind == ActionKind.ClaudeUse ? ClaudeKey.FiveHours : ClaudeKey.Allow)), look) with { OnColor = look?.OnColor is { } on && on != DeckLook.FirstOnColor ? on : a.Claude == ClaudeKey.Deny ? DeckLook.FirstOnColor : a.Kind == ActionKind.ClaudeUse ? "#B45309" : "#15803D" };
                    continue;
                }
                if (look?.Still != true && StateOf(a) is { } state) face = face.Following(state, look);
                // A picture says enough by itself.
                faces[place.Key] = face.Text.Length > 0 || face.Image != null || face.Icon != null ? face : face with { Text = describe(id) };
            }
            return new(p.Id, p.Name, faces);
        }
        return new([.. profile.DeckPages.Select(Page)], SetupFor(device).Buttons, BrightnessOf(device), TalliesOf(device));
    }
}

public sealed partial class Profile
{
    public const int MaxDeckPages = 32;

    /// <summary>The Stream Deck's pages. There is always at least one.</summary>
    public List<DeckPage> DeckPages { get; set; } = [new() { Id = "1", Name = "Main" }];

    public DeckPage AddDeckPage(string name)
    {
        // Never an id that is still in use, and no gaps to fill, so that old "Go to page" steps don't end up on a new page.
        int id = DeckPages.Max(p => int.TryParse(p.Id, out int n) ? n : 0) + 1;
        var page = new DeckPage { Id = id.ToString(), Name = name };
        DeckPages.Add(page);
        return page;
    }

    public void DeleteDeckPage(DeckPage page)
    {
        if (DeckPages.Count < 2 || !DeckPages.Remove(page)) return;
        var buttons = ButtonsOf(DeviceIds.StreamDeck);
        foreach (string id in buttons.Keys.Where(k => k.StartsWith(page.Id + "/")).ToList()) buttons.Remove(id);
    }

    public DeckLook? DeckLookOf(DeckPlace p) => DeckPages.FirstOrDefault(x => x.Id == p.Page)?.Keys.GetValueOrDefault(p.Key);

    /// <summary>The look of a key, or the one that it has while nothing is chosen for it.</summary>
    public DeckLook DeckLookNow(DeckPlace p) => DeckLookOf(p) ?? DeckPages.FirstOrDefault(x => x.Id == p.Page)?.FirstLook ?? new();

    /// <summary>Null puts the key back to how it was at first.</summary>
    public void SetDeckLook(DeckPlace p, DeckLook? look)
    {
        if (DeckPages.FirstOrDefault(x => x.Id == p.Page) is not { } page) return;
        if (look == null || look == page.FirstLook) page.Keys.Remove(p.Key);
        else page.Keys[p.Key] = look;
    }

    public void SwapDeckKeys(DeckPlace a, DeckPlace b)
    {
        var (lookA, lookB) = (DeckLookOf(a), DeckLookOf(b));
        SetDeckLook(a, lookB);
        SetDeckLook(b, lookA);
        var buttons = ButtonsOf(DeviceIds.StreamDeck);
        buttons.Remove(a.Id, out var actionA);
        buttons.Remove(b.Id, out var actionB);
        if (actionB != null) buttons[a.Id] = actionB;
        if (actionA != null) buttons[b.Id] = actionA;
    }

    /// <summary>All keys as text, which can be compared and put back.</summary>
    public string SaveDeck() => JsonSerializer.Serialize(new DeckState { Pages = DeckPages, Buttons = ButtonsOf(DeviceIds.StreamDeck) }, ConfigJson.Default.DeckState);

    public void RestoreDeck(string saved)
    {
        var s = JsonSerializer.Deserialize(saved, ConfigJson.Default.DeckState)!;
        DeckPages = s.Pages;
        Buttons[DeviceIds.StreamDeck] = s.Buttons;
    }

    void RepairDeck()
    {
        DeckPages = DeckPages?.Where(p => p != null && !string.IsNullOrEmpty(p.Id)).DistinctBy(p => p.Id).ToList() ?? [];
        if (DeckPages.Count == 0) DeckPages.Add(new() { Id = "1", Name = "Main" });
        foreach (var p in DeckPages)
        {
            p.Name ??= "";
            if (!Enum.IsDefined(p.Style)) p.Style = DeckStyle.Plain;
            if (!Rgb.TryParse(p.StyleColor, out _)) p.StyleColor = null;
            p.Keys = (p.Keys ?? []).Where(k => k.Value != null && DeckPlace.IsKey(k.Key))
                .ToDictionary(k => k.Key, k => k.Value.Repaired());
        }
    }
}
