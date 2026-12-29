using System.Globalization;
using System.Text.RegularExpressions;

namespace DeviceMacro.Core;

public enum ClockStyle { Time, Seconds, Date }

/// <summary>The text of a clock on a key.</summary>
public static partial class DeckClock
{
    static string _time = "", _seconds = "", _date = "";

    static DeckClock() => UseFormats(null, null, null);

    /// <summary>Takes the formats of the computer. One that is missing or broken is replaced by a common one.</summary>
    public static void UseFormats(string? time, string? seconds, string? date)
    {
        _time = Working(time, "HH:mm");
        _seconds = Working(seconds, "HH:mm:ss");
        // The year takes room and is known. In "d.M.yyyy" the point after the month belongs to it.
        string day = Year().Replace(date ?? "", "");
        _date = Working(day.Contains('d') && day.Contains('M') ? day : null, "d.M.");
    }

    static string Working(string? format, string standard)
    {
        // One letter alone means something else.
        if (string.IsNullOrWhiteSpace(format) || format.Length < 2) return standard;
        try { return DateTime.UnixEpoch.ToString(format, CultureInfo.InvariantCulture).Trim().Length > 0 ? format : standard; }
        catch (FormatException) { return standard; }
    }

    [GeneratedRegex(@"^y+\W*|(?<=\.)y+\W*$|[^\w.]+y+\W*$")]
    private static partial Regex Year();

    /// <summary>The time on the first line, and below it the person's own text or the date.</summary>
    public static string Text(ClockStyle style, string label, DateTime now)
    {
        string time = now.ToString(style == ClockStyle.Seconds ? _seconds : _time, CultureInfo.InvariantCulture).Trim();
        string below = label.Trim();
        if (below.Length == 0 && style == ClockStyle.Date) below = $"{now.ToString("ddd", CultureInfo.InvariantCulture)} {now.ToString(_date, CultureInfo.InvariantCulture)}";
        // AM and PM go below when there is room, so that the time can be bigger.
        if (below.Length == 0 && time.LastIndexOf(' ') is > 0 and var cut) return $"{time[..cut]}\n{time[(cut + 1)..]}";
        return below.Length > 0 ? $"{time}\n{below}" : time;
    }
}
