using System.Text;

namespace DeviceMacro.Core;

/// <summary>A few letters that turn into a longer text, or start a macro, when they are typed.</summary>
public sealed class Abbreviation
{
    public const int MostLetters = 40;
    /// <summary>What is typed, such as ";address". Capitals count.</summary>
    public string Short { get; set; } = "";
    /// <summary>What comes in its place. Not used when there is a macro.</summary>
    public string Text { get; set; } = "";
    public string? MacroId { get; set; }
    public bool On { get; set; } = true;
}

/// <summary>What the window for automatic clicks was set to.</summary>
public sealed class AutoClick
{
    public const int LeastMs = 1, MostMs = 24 * 3_600_000;
    public MouseButton Button { get; set; } = MouseButton.Left;
    public bool Double { get; set; }
    public int Ms { get; set; } = 1000;
    /// <summary>Each pause is longer by a random time up to this.</summary>
    public int RandomMs { get; set; }
    /// <summary>Null clicks where the mouse is.</summary>
    public int? X { get; set; }
    public int? Y { get; set; }
    /// <summary>0 is until stopped.</summary>
    public int Count { get; set; }
    public List<string> Keys { get; set; } = ["F6"];

    /// <summary>The clicks as a macro.</summary>
    public Macro ToMacro() => new()
    {
        Id = "autoclick", Name = "Auto clicker", Repeat = RepeatMode.Once,
        Steps =
        [
            new() { Kind = StepKind.Repeat, Count = Count },
            new() { Kind = StepKind.Click, Button = Button, X = X, Y = X == null ? null : Y ?? 0, Count = Double ? 2 : null },
            new() { Kind = StepKind.Wait, Ms = Math.Clamp(Ms, LeastMs, MostMs), RandomMs = RandomMs > 0 ? RandomMs : null },
            new() { Kind = StepKind.EndRepeat }
        ]
    };

    internal void Repair()
    {
        if (!Enum.IsDefined(Button)) Button = MouseButton.Left;
        (Ms, RandomMs, Count) = (Math.Clamp(Ms, LeastMs, MostMs), Math.Clamp(RandomMs, 0, MostMs), Math.Clamp(Count, 0, 1_000_000));
        Keys = RecorderSettings.Known(Keys);
    }
}

public sealed partial class Config
{
    /// <summary>Off until the person turns it on, because the app then has to see every key that is pressed.</summary>
    public bool AbbreviationsOn { get; set; }
    public List<Abbreviation> Abbreviations { get; set; } = [];

    /// <summary>The ids of the macros of the wheel menu, from the top and clockwise. Null is an empty place.</summary>
    public List<string?> Wheel { get; set; } = [];
    public List<string> WheelKeys { get; set; } = [];
    public AutoClick AutoClick { get; set; } = new();

    internal void RepairTools()
    {
        Abbreviations = [.. (Abbreviations ?? []).Where(a => a != null)];
        foreach (var a in Abbreviations)
        {
            a.Short = (a.Short ?? "").Trim();
            if (a.Short.Length > Abbreviation.MostLetters) a.Short = a.Short[..Abbreviation.MostLetters];
            a.Text ??= "";
        }
        Wheel = [.. (Wheel ?? []).Take(WheelPlace.Count)];
        WheelKeys = RecorderSettings.Known(WheelKeys);
        (AutoClick ??= new()).Repair();
    }
}

/// <summary>The places of the wheel menu.</summary>
public static class WheelPlace
{
    public const int Count = 8;

    /// <summary>The place that the mouse points at, from the top and clockwise, or null when it is too near to the middle.</summary>
    public static int? At(double x, double y, double hole) =>
        x * x + y * y < hole * hole ? null : (int)Math.Floor((Math.Atan2(x, -y) / Math.Tau + 1 + 0.5 / Count) * Count) % Count;
}

/// <summary>
/// Follows what is typed, only to see when an abbreviation is complete. The letters are in memory as long as an abbreviation can still come of them, and nowhere else.
/// </summary>
/// <param name="items">Those that are in use now.</param>
/// <param name="letter">What a key writes in the keyboard language of now, with Shift and AltGr as told. Null when it writes nothing.</param>
/// <param name="found">Gets the abbreviation and how many of its letters are in the text already. Must not wait.</param>
public sealed class TypedWatch(Func<IReadOnlyList<Abbreviation>> items, Func<string, bool, bool, string?> letter, Action<Abbreviation, int> found)
{
    readonly StringBuilder _typed = new();
    readonly HashSet<string> _down = [];
    bool _altGr;
    string? _kept;

    public void Forget()
    {
        _typed.Clear();
        _down.Clear();
        (_altGr, _kept) = (false, null);
    }

    /// <summary>True when the key must not reach other programs: the last letter, in whose place the text comes.</summary>
    public bool Seen(SeenInput e)
    {
        if (e.Kind != SeenKind.Key || e.Ours) return false;
        if (e.Key is not { } key)
        {
            if (e.Other != SeenInput.AltGr) _typed.Clear();
            return false;
        }
        if (InputKeys.IsModifier(key))
        {
            if (e.Down) _down.Add(key); else _down.Remove(key);
            if (key == "AltRight") _altGr = e.Down;
            return false;
        }
        if (!e.Down)
        {
            if (_kept == key) _kept = null;
            return false;
        }
        if (_kept == key) return true;
        if (key == "Backspace")
        {
            if (_typed.Length > 0) _typed.Length--;
            return false;
        }
        bool shift = _down.Contains("ShiftLeft") || _down.Contains("ShiftRight");
        bool command = _down.Contains("MetaLeft") || _down.Contains("MetaRight") || _down.Contains("AltLeft") || !_altGr && (_down.Contains("ControlLeft") || _down.Contains("ControlRight"));
        if (command || letter(key, shift, _altGr) is not { Length: > 0 } text || text.Any(char.IsControl))
        {
            _typed.Clear();
            return false;
        }
        _typed.Append(text);
        if (_typed.Length > Abbreviation.MostLetters + 1) _typed.Remove(0, _typed.Length - Abbreviation.MostLetters - 1);
        string now = _typed.ToString();
        if (items().Where(a => a.On && a.Short.Length > 0 && IsTyped(now, a.Short)).MaxBy(a => a.Short.Length) is not { } hit) return false;
        _typed.Clear();
        _kept = key;
        found(hit, Math.Max(0, hit.Short.Length - text.Length));
        return true;
    }

    /// <summary>"btw" is not a part of a longer word, but ";a" can come right after one.</summary>
    static bool IsTyped(string now, string wanted) =>
        now.EndsWith(wanted, StringComparison.Ordinal) && (!char.IsLetterOrDigit(wanted[0]) || now.Length == wanted.Length || !char.IsLetterOrDigit(now[^(wanted.Length + 1)]));
}
