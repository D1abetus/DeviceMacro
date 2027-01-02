using System.Text.Json;

namespace DeviceMacro.Core;

/// <summary>A press sends out a ring of light with the ripple effects and lines of light with the line effects. With "Off" the pad itself stays dark.</summary>
public enum PadEffect
{
    Off, Steady, Pulse, Blink, Rainbow, Ripple, RippleOff,
    Lines, LinesOff, LinesUpDown, LinesUpDownOff, LinesSides, LinesSidesOff
}

/// <summary>How one pad looks. A record, so that two looks can be compared.</summary>
public sealed record PadLook
{
    public const string FirstColor = "#2563EB";
    public string Label { get; init; } = "";
    public string Color { get; init; } = FirstColor;
    public PadEffect Effect { get; init; }
}

/// <summary>One page of pads. What the pads do is in the profile's buttons; this holds how they look.</summary>
public sealed class PadPage
{
    /// <summary>The next and the previous page, in steps that open a page.</summary>
    public const string Next = "+", Previous = "-";
    /// <summary>Pads and "Go to page" steps point to a page by this, so it can be renamed.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Looks by place, such as "3,1".</summary>
    public Dictionary<string, PadLook> Pads { get; set; } = [];
    /// <summary>The pads show bars of the sound that the computer plays, instead of their own lights. They work as before.</summary>
    public bool Music { get; set; }
    /// <summary>The colors of the bars at the bottom and at the top.</summary>
    public string MusicLow { get; set; } = "#22C55E";
    public string MusicHigh { get; set; } = "#EF4444";
}

/// <summary>
/// One pad on one page. (0, 0) is the top left. Row 0 is the round buttons above the grid and column 8 those to its right.
/// </summary>
public readonly record struct PadPlace(string Page, int X, int Y)
{
    public const int Size = 9;
    public static readonly IReadOnlyList<(int X, int Y)> All =
        [.. from y in Enumerable.Range(0, Size) from x in Enumerable.Range(0, Size) where Exists(x, y) select (x, y)];

    /// <summary>The top right corner has the logo instead of a pad.</summary>
    public static bool Exists(int x, int y) => x is >= 0 and < Size && y is >= 0 and < Size && (x, y) != (8, 0);

    public string Key => $"{X},{Y}";
    /// <summary>The name settings use for this pad's action.</summary>
    public string Id => $"{Page}/{Key}";
    public bool IsRound => X == 8 || Y == 0;
    public string Name => Y == 0 ? $"Top button {X + 1}" : X == 8 ? $"Side button {Y}" : $"Pad {X + 1}, row {Y}";

    public static PadPlace? Parse(string id)
    {
        int cut = id.LastIndexOf('/');
        return cut > 0 && ParseKey(id[(cut + 1)..]) is var (x, y) ? new(id[..cut], x, y) : null;
    }

    public static (int X, int Y)? ParseKey(string key) =>
        key.Length == 3 && key[1] == ',' && Exists(key[0] - '0', key[2] - '0') ? (key[0] - '0', key[2] - '0') : null;
}

public static class PadLights
{
    public const int FramesPerSecond = 20;

    /// <summary>The pad itself never lights up, not even while its macro runs.</summary>
    public static bool IsDark(PadEffect effect) => effect is PadEffect.Off or PadEffect.RippleOff or PadEffect.LinesOff or PadEffect.LinesUpDownOff or PadEffect.LinesSidesOff;

    /// <summary>What a press sends out, or null when nothing.</summary>
    public static RippleShape? Sends(PadEffect effect) => effect switch
    {
        PadEffect.Ripple or PadEffect.RippleOff => RippleShape.Ring,
        PadEffect.Lines or PadEffect.LinesOff => RippleShape.UpDown | RippleShape.Sides,
        PadEffect.LinesUpDown or PadEffect.LinesUpDownOff => RippleShape.UpDown,
        PadEffect.LinesSides or PadEffect.LinesSidesOff => RippleShape.Sides,
        _ => null
    };

    public static Rgb At(PadLook look, int x, int y, double seconds)
    {
        seconds = Math.Floor(seconds * FramesPerSecond) / FramesPerSecond;
        if (IsDark(look.Effect) || !Rgb.TryParse(look.Color, out var c)) return Rgb.Black;
        return look.Effect switch
        {
            // The colors move across the pads.
            PadEffect.Rainbow => Rgb.FromHue(seconds / 4 - (x + y) / 18.0),
            PadEffect.Pulse => c.Scale(0.55 + 0.45 * Math.Cos(2 * Math.PI * seconds / 1.6)),
            PadEffect.Blink => seconds % 1 < 0.5 ? c : Rgb.Black,
            _ => c
        };
    }
}

/// <summary>The MIDI messages of each Launchpad family. No input or output here.</summary>
public sealed record LaunchpadModel(string Name, string[] PortNames, LaunchpadModel.Family Kind, byte SysexId = 0, bool SecondPort = false)
{
    public enum Family { Classic, Mk2, Pro, Mk3 }

    public static readonly LaunchpadModel MiniMk3 = new("Launchpad Mini MK3", ["lpminimk3", "launchpad mini mk3"], Family.Mk3, 0x0D, true);
    // The first match wins, so the general "launchpad" must stay last.
    public static readonly LaunchpadModel[] All =
    [
        MiniMk3,
        new("Launchpad X", ["lpx", "launchpad x"], Family.Mk3, 0x0C, true),
        new("Launchpad Pro MK3", ["lppromk3", "launchpad pro mk3"], Family.Mk3, 0x0E),
        new("Launchpad MK2", ["launchpad mk2"], Family.Mk2, 0x18),
        new("Launchpad Pro", ["launchpad pro"], Family.Pro, 0x10),
        new("Launchpad / Mini / S", ["launchpad"], Family.Classic)
    ];

    /// <summary>The names of the places for custom modes that the app can write to. The Pro models keep theirs another way, and older ones have none.</summary>
    public IReadOnlyList<string> MemorySlots => SysexId switch { 0x0D => ["Drums", "Keys", "User"], 0x0C => ["Custom 1", "Custom 2", "Custom 3", "Custom 4"], _ => [] };

    /// <summary>Lights set by one message. The newer models take up to about 80.</summary>
    const int Batch = 40;

    public static LaunchpadModel? Identify(string port) =>
        All.FirstOrDefault(m => m.PortNames.Any(p => port.Contains(p, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// The port that carries the pads, or -1. The MK3 models have them on the second one, which Windows calls "MIDIIN2 (LPX MIDI)".
    /// </summary>
    public int ChoosePort(IReadOnlyList<string> names)
    {
        int Rank(string name)
        {
            bool Has(params string[] parts) => parts.Any(p => name.Contains(p, StringComparison.OrdinalIgnoreCase));
            bool second = Has("midiin2", "midiout2"), side = Has("daw", "din", "midiin3", "midiout3");
            return (side ? 2 : 0) + (second != SecondPort ? 1 : 0);
        }
        var ours = Enumerable.Range(0, names.Count).Where(i => Identify(names[i]) == this).OrderBy(i => Rank(names[i])).ToList();
        return ours.Count == 0 ? -1 : ours[0];
    }

    byte[] Sysex(params byte[] data) => [0xF0, 0x00, 0x20, 0x29, 0x02, SysexId, .. data, 0xF7];

    /// <summary>Gives the pads and lights to this app.</summary>
    public byte[] Enter() => Kind switch
    {
        Family.Mk3 => Sysex(0x0E, 1), // programmer mode
        Family.Pro => Sysex(0x21, 0),
        Family.Mk2 => Sysex(0x22, 0),
        _ => [0xB0, 0, 0]
    };

    /// <summary>Hands the device back to its normal state.</summary>
    public byte[] Leave() => Kind switch
    {
        Family.Mk3 => Sysex(0x0E, 0),
        Family.Pro => Sysex(0x21, 1),
        Family.Mk2 => Sysex(0x0E, 0),
        _ => [0xB0, 0, 0]
    };

    /// <summary>Which pad a message is about, or null when it is about something else.</summary>
    public (int X, int Y, bool Down)? Decode(byte status, byte number, byte value)
    {
        int kind = status & 0xF0;
        if (kind == 0x80) (kind, value) = (0x90, 0);
        if (kind is not (0x90 or 0xB0)) return null;
        var (x, y) = kind == 0xB0 && Kind is (Family.Classic or Family.Mk2) ? (number - 104, 0)
            : Kind == Family.Classic ? (number % 16, number / 16 + 1)
            : (number % 10 - 1, 9 - number / 10);
        return PadPlace.Exists(x, y) ? (x, y, value > 0) : null;
    }

    /// <summary>A color as it is sent at this brightness, 0 to 100. Every model gets it this way, so nothing in the device has to be set or put back.</summary>
    public Rgb Dim(Rgb color, int brightness) =>
        // The oldest models have only three levels of each light, and below this the lowest one would go out.
        color.Scale((Kind == Family.Classic ? Math.Max(brightness, 20) : brightness) / 100.0);

    /// <summary>The messages that set these lights.</summary>
    public IEnumerable<byte[]> Lights(IReadOnlyList<(int X, int Y, Rgb Color)> pads)
    {
        if (Kind == Family.Classic)
        {
            // Only red and green lights, so blue shows as green.
            static int Level(int v) => (v + 42) / 85;
            foreach (var (x, y, c) in pads)
            {
                byte color = (byte)(Level(Math.Max(c.G, c.B)) << 4 | 0x0C | Level(c.R));
                yield return y == 0 ? [0xB0, (byte)(104 + x), color] : [0x90, (byte)((y - 1) * 16 + x), color];
            }
            yield break;
        }
        foreach (var part in pads.Chunk(Batch))
            yield return Sysex(
            [
                Kind == Family.Mk3 ? (byte)0x03 : (byte)0x0B,
                .. part.SelectMany(p =>
                {
                    byte number = (byte)(Kind == Family.Mk2 && p.Y == 0 ? 104 + p.X : (9 - p.Y) * 10 + p.X + 1);
                    var c = p.Color;
                    return Kind == Family.Mk3 ? new byte[] { 3, number, (byte)(c.R >> 1), (byte)(c.G >> 1), (byte)(c.B >> 1) }
                        : [number, (byte)(c.R >> 2), (byte)(c.G >> 2), (byte)(c.B >> 2)];
                })
            ]);
    }
}

/// <summary>What the Launchpad plays and shows, handed to its session. Nobody changes it afterwards.</summary>
public sealed record LaunchpadSetup(IReadOnlyList<PadPage> Pages, IReadOnlyDictionary<string, Macro?> Buttons, int Brightness = 100);

public sealed partial class Config
{
    public const int LeastPadBrightness = 5;
    /// <summary>How bright all lights of the Launchpad are, 5 to 100.</summary>
    public int PadBrightness { get; set; } = 100;

    /// <summary>The place in the Launchpad's memory that was used last, and the color that pads show there when pressed.</summary>
    public int PadSlot { get; set; } = 2;
    public string PadPressed { get; set; } = "#FFFFFF";

    public LaunchpadSetup LaunchpadSetup(string device = DeviceIds.Launchpad) =>
        new([.. CurrentOf(device).SettingsOf(device).PadPages.Select(p => new PadPage { Id = p.Id, Name = p.Name, Music = p.Music, MusicLow = p.MusicLow, MusicHigh = p.MusicHigh,
            Pads = SameLightsOf(device) is { } same ? p.Pads.ToDictionary(x => x.Key, x => same.Put(x.Value)) : new(p.Pads) })], SetupFor(device).Buttons, BrightnessOf(device));
}

/// <summary>The file that the Launchpad's pads are exported to: every profile with pads, and the macros they use.</summary>
public sealed class PadFile
{
    public const string Mark = "LaunchpadPads";
    /// <summary>The version of the file, and what tells it apart from other files.</summary>
    public int LaunchpadPads { get; set; } = 1;
    public int Active { get; set; }
    public List<PadFileProfile> Profiles { get; set; } = [];
    public List<Macro> Macros { get; set; } = [];
}

public sealed class PadFileProfile
{
    public string Name { get; set; } = "";
    public PadState Pads { get; set; } = new();
}

/// <summary>Everything a profile holds for the Launchpad, for undoing changes.</summary>
public sealed class PadState
{
    public List<PadPage> Pages { get; set; } = [];
    public Dictionary<string, ButtonAction> Buttons { get; set; } = [];
}

public sealed partial class Profile
{
    public const int MaxPadPages = 16;

    /// <summary>The Launchpad's pages. There is always at least one.</summary>
    public List<PadPage> PadPages { get; set; } = [new() { Id = "1", Name = "Main" }];

    public bool HasPads => PadPages.Any(p => p.Pads.Count > 0) || Buttons.GetValueOrDefault(DeviceIds.Launchpad) is { Count: > 0 };

    public PadPage AddPadPage(string name)
    {
        // Never an id that is still in use, and no gaps to fill, so that old "Go to page" steps don't end up on a new page.
        int id = PadPages.Max(p => int.TryParse(p.Id, out int n) ? n : 0) + 1;
        var page = new PadPage { Id = id.ToString(), Name = name };
        PadPages.Add(page);
        return page;
    }

    public void DeletePadPage(PadPage page)
    {
        if (PadPages.Count < 2 || !PadPages.Remove(page)) return;
        var buttons = ButtonsOf(DeviceIds.Launchpad);
        foreach (string id in buttons.Keys.Where(k => k.StartsWith(page.Id + "/")).ToList()) buttons.Remove(id);
    }

    public PadLook? LookOf(PadPlace p) => PadPages.FirstOrDefault(x => x.Id == p.Page)?.Pads.GetValueOrDefault(p.Key);

    /// <summary>Null puts the pad back to how it was at first.</summary>
    public void SetLook(PadPlace p, PadLook? look)
    {
        if (PadPages.FirstOrDefault(x => x.Id == p.Page) is not { } page) return;
        if (look == null || look == new PadLook()) page.Pads.Remove(p.Key);
        else page.Pads[p.Key] = look;
    }

    public void SwapPads(PadPlace a, PadPlace b)
    {
        var (lookA, lookB) = (LookOf(a), LookOf(b));
        SetLook(a, lookB);
        SetLook(b, lookA);
        var buttons = ButtonsOf(DeviceIds.Launchpad);
        buttons.Remove(a.Id, out var actionA);
        buttons.Remove(b.Id, out var actionB);
        if (actionB != null) buttons[a.Id] = actionB;
        if (actionA != null) buttons[b.Id] = actionA;
    }

    /// <summary>All pads as text, which can be compared and put back.</summary>
    public string SavePads() => JsonSerializer.Serialize(new PadState { Pages = PadPages, Buttons = ButtonsOf(DeviceIds.Launchpad) }, ConfigJson.Default.PadState);

    public void RestorePads(string saved)
    {
        var s = JsonSerializer.Deserialize(saved, ConfigJson.Default.PadState)!;
        PadPages = s.Pages;
        Buttons[DeviceIds.Launchpad] = s.Buttons;
    }

    void RepairPads()
    {
        PadPages = PadPages?.Where(p => p != null && !string.IsNullOrEmpty(p.Id)).DistinctBy(p => p.Id).ToList() ?? [];
        if (PadPages.Count == 0) PadPages.Add(new() { Id = "1", Name = "Main" });
        foreach (var p in PadPages)
        {
            p.Name ??= "";
            p.Pads = (p.Pads ?? []).Where(x => x.Value != null && PadPlace.ParseKey(x.Key) != null)
                .ToDictionary(x => x.Key, x => Rgb.TryParse(x.Value.Color, out _) && x.Value.Label != null ? x.Value
                    : x.Value with { Label = x.Value.Label ?? "", Color = Rgb.TryParse(x.Value.Color, out _) ? x.Value.Color : PadLook.FirstColor });
        }
    }
}
