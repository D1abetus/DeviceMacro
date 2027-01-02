using System.Globalization;
using System.Text.RegularExpressions;

namespace DeviceMacro.Core;

/// <summary>What is done to a text, see <see cref="TextWork"/>.</summary>
public enum TextChange { Replace, Split, Part, Find, Upper, Lower, Trim, Length }

/// <summary>Changes a text for <see cref="StepKind.ChangeText"/>: Text is the text, Arguments what is looked for or what is between the parts, and To what comes in its place.</summary>
public static class TextWork
{
    /// <summary>A pattern can be one that would take years.</summary>
    static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);

    public static string Do(MacroStep s)
    {
        string text = s.Text ?? "";
        switch (s.Edit ?? TextChange.Replace)
        {
            case TextChange.Upper: return text.ToUpper(CultureInfo.CurrentCulture);
            case TextChange.Lower: return text.ToLower(CultureInfo.CurrentCulture);
            case TextChange.Trim: return text.Trim();
            case TextChange.Length: return new StringInfo(text).LengthInTextElements.ToString(CultureInfo.InvariantCulture);
            case TextChange.Part:
                int start = s.X ?? 1, from = start < 0 ? Math.Max(0, text.Length + start) : Math.Min(text.Length, Math.Max(1, start) - 1);
                return s.Count is > 0 and var many ? text.Substring(from, Math.Min(many, text.Length - from)) : text[from..];
            case TextChange.Split:
                // Without anything between the parts they are on lines of their own.
                string[] parts = Between(s) is { Length: > 0 } between ? text.Split(between, StringSplitOptions.None) : text.ReplaceLineEndings("\n").Split('\n');
                if (s.X is null or 0) return string.Join("\n", parts.Select(p => p.Trim()));
                int at = s.X < 0 ? parts.Length + s.X.Value : s.X.Value - 1;
                return at >= 0 && at < parts.Length ? parts[at].Trim() : "";
            case TextChange.Find:
                return Run(s, pattern =>
                {
                    // What is in the brackets of a pattern is the part that the person wants.
                    static string Wanted(Match m) => m.Groups.Count > 1 ? m.Groups[1].Value : m.Value;
                    return s.AllMatches == true ? string.Join("\n", pattern.Matches(text).Select(Wanted)) : pattern.Match(text) is { Success: true } m ? Wanted(m) : "";
                });
            default:
                return Run(s, pattern => s.Pattern == true ? pattern.Replace(text, s.To ?? "") : pattern.Replace(text, _ => s.To ?? ""));
        }
    }

    /// <summary>A tab and a new line can't be written in a field of one line.</summary>
    static string? Between(MacroStep s) => s.Arguments?.Replace("\\t", "\t").Replace("\\n", "\n");

    static string Run(MacroStep s, Func<Regex, string> work)
    {
        if (string.IsNullOrEmpty(s.Arguments)) throw new InvalidOperationException("The text to look for is not given.");
        try { return work(new(s.Pattern == true ? s.Arguments : Regex.Escape(s.Arguments), (s.MatchCase == true ? 0 : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant, Limit)); }
        catch (RegexParseException e) { throw new InvalidOperationException($"The pattern {s.Arguments} is not right: {e.Message}", e); }
        catch (RegexMatchTimeoutException e) { throw new InvalidOperationException("The pattern took too long to look for. Make it simpler.", e); }
    }
}
