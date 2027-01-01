using System.Globalization;
using System.Text.RegularExpressions;

namespace DeviceMacro.Core;

/// <summary>The time of a "Wait for a clock time" step.</summary>
public static partial class ClockTime
{
    /// <summary>Reads 8:30, 08.30, 8:30:15 and 8:30 PM. Null when it is not a time.</summary>
    public static TimeSpan? Read(string? text)
    {
        if (Shape().Match(text ?? "") is not { Success: true } m) return null;
        int Part(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture) : 0;
        var (h, min, s) = (Part(1), Part(2), Part(3));
        if (m.Groups[4].Success)
        {
            if (h is < 1 or > 12) return null;
            h = h % 12 + (m.Groups[4].Value.StartsWith("p", StringComparison.OrdinalIgnoreCase) ? 12 : 0);
        }
        return h < 24 && min < 60 && s < 60 ? new(h, min, s) : null;
    }

    /// <summary>When the waiting ends. A time that has passed today comes tomorrow, or with GoOn is not waited for.</summary>
    public static DateTime Next(MacroStep s, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(s.Text)) throw new InvalidOperationException("No clock time is given.");
        var time = Read(s.Text) ?? throw new InvalidOperationException($"\"{s.Text.Trim()}\" is not a clock time. Write it like 08:30 or 08:30:15.");
        var today = now.Date + time;
        return today > now ? today : s.GoOn == true ? now : now.Date.AddDays(1) + time;
    }

    [GeneratedRegex(@"^\s*(\d{1,2})[:.](\d{2})(?:[:.](\d{2}))?\s*([ap]\.?m\.?)?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shape();
}
