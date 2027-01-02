using System.Text.Json;

namespace DeviceMacro.Core;

/// <summary>How a key of MacroPad looks. A record, so that two looks can be compared.</summary>
public sealed record FloatLook
{
    public const string FirstColor = "#2F3640";
    /// <summary>More would hide the key, and it could not be found on the screen any more.</summary>
    public const int MostClear = 90;
    /// <summary>Empty shows what the key does.</summary>
    public string Label { get; init; } = "";
    public string Color { get; init; } = FirstColor;
    /// <summary>The name of a file in the app's own folder of key images.</summary>
    public string? Image { get; init; }
    /// <summary>How much shows through the key, in percent.</summary>
    public int Clear { get; init; }
}

/// <summary>A single button or a grid of them, which is on top of the other windows. What the keys do is in the profile's buttons; this holds the rest.</summary>
public sealed class FloatingPad
{
    public const int Most = 16, LeastSize = 32, MostSize = 240, MostGap = 40;
    public const string FirstPlate = "#17191D";

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Columns { get; set; } = 1;
    public int Rows { get; set; } = 1;
    /// <summary>The side of a key, before the scale of the screen.</summary>
    public int Size { get; set; } = 72;
    public int Gap { get; set; } = 8;
    /// <summary>The color of the plate behind the keys.</summary>
    public string Plate { get; set; } = FirstPlate;
    /// <summary>How much shows through the plate, in percent. At 100 there is none.</summary>
    public int PlateClear { get; set; } = 100;
    /// <summary>It is on the screen.</summary>
    public bool Shown { get; set; } = true;
    /// <summary>The mouse does not move it.</summary>
    public bool Locked { get; set; }
    /// <summary>The left top corner in pixels of the screen. Null until it has been moved.</summary>
    public int? X { get; set; }
    public int? Y { get; set; }
    /// <summary>The looks by "column,row" from 0. Those outside the grid wait until it is bigger again.</summary>
    public Dictionary<string, FloatLook> Keys { get; set; } = [];

    public IEnumerable<string> Places => from y in Enumerable.Range(0, Rows) from x in Enumerable.Range(0, Columns) select $"{x},{y}";
    public bool Has(string key) => new DeckPlace(Id, key).Cell is var (x, y) && x < Columns && y < Rows;
    public bool IsSingle => Columns == 1 && Rows == 1;

    internal void Repair()
    {
        Name ??= "";
        (Columns, Rows) = (Math.Clamp(Columns, 1, Most), Math.Clamp(Rows, 1, Most));
        (Size, Gap, PlateClear) = (Math.Clamp(Size, LeastSize, MostSize), Math.Clamp(Gap, 0, MostGap), Math.Clamp(PlateClear, 0, 100));
        if (!Rgb.TryParse(Plate ?? "", out _)) Plate = FirstPlate;
        if (X == null || Y == null) (X, Y) = (null, null);
        Keys = (Keys ?? []).Where(k => k.Value != null && new DeckPlace(Id, k.Key).Cell != null).ToDictionary(k => k.Key, k => k.Value with
        {
            Label = k.Value.Label ?? "", Color = Rgb.TryParse(k.Value.Color ?? "", out _) ? k.Value.Color! : FloatLook.FirstColor, Clear = Math.Clamp(k.Value.Clear, 0, FloatLook.MostClear)
        });
    }
}

/// <summary>Everything a profile holds for MacroPad, for undoing changes.</summary>
public sealed class FloatState
{
    public List<FloatingPad> Pads { get; set; } = [];
    public Dictionary<string, ButtonAction> Buttons { get; set; } = [];
}

public static partial class DeviceIds
{
    /// <summary>MacroPad, whose keys are on the screen.</summary>
    public const string MacroPad = "macropad";
}

public sealed partial class Profile
{
    public List<FloatingPad> FloatingPads { get; set; } = [];

    /// <summary>A new pad, with keys of the color that is in use when there is one.</summary>
    public FloatingPad AddFloatingPad(int columns, int rows)
    {
        string what = columns * rows == 1 ? "Button" : "Grid";
        int n = 1;
        while (FloatingPads.Any(p => p.Name == $"{what} {n}")) n++;
        // A plate holds a grid together, and a single button is alone on the screen.
        var pad = new FloatingPad { Id = Macro.NewId(), Name = $"{what} {n}", Columns = columns, Rows = rows, PlateClear = columns * rows == 1 ? 100 : 30 };
        pad.Repair();
        FloatingPads.Add(pad);
        return pad;
    }

    /// <summary>Takes away the pad and what its keys do. Macros stay in their folder.</summary>
    public void DeleteFloatingPad(FloatingPad pad)
    {
        FloatingPads.Remove(pad);
        var buttons = ButtonsOf(DeviceIds.MacroPad);
        foreach (string id in buttons.Keys.Where(id => DeckPlace.Parse(id)?.Page == pad.Id).ToList()) buttons.Remove(id);
    }

    public FloatLook? FloatLookOf(DeckPlace p) => FloatingPads.Find(x => x.Id == p.Page)?.Keys.GetValueOrDefault(p.Key);

    /// <summary>Null puts the key back to how it was at first.</summary>
    public void SetFloatLook(DeckPlace p, FloatLook? look)
    {
        if (FloatingPads.Find(x => x.Id == p.Page) is not { } pad) return;
        if (look == null || look == new FloatLook()) pad.Keys.Remove(p.Key);
        else pad.Keys[p.Key] = look;
    }

    public void SwapFloatKeys(DeckPlace a, DeckPlace b)
    {
        var (lookA, lookB) = (FloatLookOf(a), FloatLookOf(b));
        SetFloatLook(a, lookB);
        SetFloatLook(b, lookA);
        var buttons = ButtonsOf(DeviceIds.MacroPad);
        buttons.Remove(a.Id, out var actionA);
        buttons.Remove(b.Id, out var actionB);
        if (actionB != null) buttons[a.Id] = actionB;
        if (actionA != null) buttons[b.Id] = actionA;
    }

    /// <summary>Moves a key out of its grid, to be a button of its own beside the grid.</summary>
    public FloatingPad TakeOutFloatKey(DeckPlace from)
    {
        var old = FloatingPads.Find(p => p.Id == from.Page);
        var pad = AddFloatingPad(1, 1);
        if (old != null) pad.Size = old.Size;
        SwapFloatKeys(from, new(pad.Id, "0,0"));
        return pad;
    }

    /// <summary>What the keys show: the text of the person, or else what the key does when it has no picture.</summary>
    public DeckFace FloatFaceOf(DeckPlace p, Func<string, string> describe)
    {
        var look = FloatLookOf(p) ?? new();
        string text = look.Label.Length > 0 || look.Image != null ? look.Label : ButtonsOf(DeviceIds.MacroPad).GetValueOrDefault(p.Id) is { Kind: not ActionKind.Disabled } ? describe(p.Id) : "";
        return new(text, look.Color, look.Image);
    }

    /// <summary>All pads as text, which can be compared and put back. Where they are on the screen is not in it, so undoing never moves one.</summary>
    public string SaveFloatingPads()
    {
        var s = Copied(new() { Pads = FloatingPads, Buttons = ButtonsOf(DeviceIds.MacroPad) });
        foreach (var p in s.Pads) (p.X, p.Y) = (null, null);
        return JsonSerializer.Serialize(s, ConfigJson.Default.FloatState);
    }

    static FloatState Copied(FloatState s) => JsonSerializer.Deserialize(JsonSerializer.Serialize(s, ConfigJson.Default.FloatState), ConfigJson.Default.FloatState)!;

    public void RestoreFloatingPads(string saved)
    {
        var s = JsonSerializer.Deserialize(saved, ConfigJson.Default.FloatState)!;
        foreach (var p in s.Pads) if (FloatingPads.Find(x => x.Id == p.Id) is { } now) (p.X, p.Y) = (now.X, now.Y);
        FloatingPads = s.Pads;
        Buttons[DeviceIds.MacroPad] = s.Buttons;
    }

    void RepairFloatingPads()
    {
        // The id is a part of the names of its buttons.
        FloatingPads = FloatingPads?.Where(p => p != null && !string.IsNullOrEmpty(p.Id)).DistinctBy(p => p.Id).ToList() ?? [];
        foreach (var p in FloatingPads) p.Repair();
    }
}
