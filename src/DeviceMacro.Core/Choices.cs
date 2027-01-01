namespace DeviceMacro.Core;

/// <summary>What the person can choose in a <see cref="StepKind.Choose"/> step.</summary>
public static class Choices
{
    public const string UsualDate = "yyyy-MM-dd";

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
