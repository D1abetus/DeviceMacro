using System.Globalization;

namespace DeviceMacro.Core;

/// <summary>What the person can choose in a <see cref="StepKind.Choose"/> step.</summary>
public static class Choices
{
    public const string UsualDate = "yyyy-MM-dd";
    /// <summary>Until the step says another one.</summary>
    public const int UsualDurationMs = 300_000;

    /// <summary>How a duration can be saved. Milliseconds are first, because the waits of macros are in them.</summary>
    public static readonly IReadOnlyList<(string Format, string Name)> Durations = [("ms", "milliseconds"), ("s", "seconds"), ("min", "minutes"), ("h:mm:ss", "hours, minutes and seconds")];

    /// <summary>A duration as it goes to the variable.</summary>
    public static string Duration(TimeSpan t, string? format) => format switch
    {
        "s" => t.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture),
        "min" => t.TotalMinutes.ToString("0.###", CultureInfo.InvariantCulture),
        "h:mm:ss" => string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"),
        _ => t.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture)
    };

    /// <summary>The lines of the list. One whose variable has many lines gives all of them.</summary>
    public static List<string> Lines(MacroStep s) =>
        [.. (s.Texts ?? []).SelectMany(t => t.ReplaceLineEndings("\n").Split('\n')).Select(t => t.Trim()).Where(t => t.Length > 0).Distinct()];

    /// <summary>File types as people write them, such as ".png, *.jpg", without what is around their letters. Empty is any file.</summary>
    public static List<string> Types(string? text) =>
        [.. (text ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries).Select(t => t.TrimStart('*', '.').ToLowerInvariant()).Where(t => t.Length > 0).Distinct()];

    public static string FormatOf(MacroStep s) => string.IsNullOrWhiteSpace(s.Format) ? UsualDate : s.Format;
    public static bool HasDate(string format) => format.AsSpan().IndexOfAny('y', 'M', 'd') >= 0;
    public static bool HasTime(string format) => format.AsSpan().IndexOfAny('H', 'h', 'm') >= 0;
}
