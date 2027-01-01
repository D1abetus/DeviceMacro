using System.Globalization;
using System.Text.RegularExpressions;

namespace DeviceMacro.Core;

/// <summary>The times and days of the steps "Wait for a clock time" and "IF time or day", and the time zone.</summary>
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

    /// <summary>What can be saved of the time zone of the computer.</summary>
    public static readonly IReadOnlyList<(string Value, string Name)> ZoneValues = [("id", "its name"), ("offset", "its difference from UTC as hours and minutes"), ("min", "its difference from UTC in minutes")];

    /// <summary>The time zone of the computer now, which can have changed after the app was started.</summary>
    public static string Zone(string? what)
    {
        TimeZoneInfo.ClearCachedData();
        return Zone(what, TimeZoneInfo.Local, DateTimeOffset.UtcNow);
    }

    internal static string Zone(string? what, TimeZoneInfo zone, DateTimeOffset now)
    {
        var offset = zone.GetUtcOffset(now);
        return what switch
        {
            "offset" => (offset < TimeSpan.Zero ? "-" : "+") + offset.ToString("hh\\:mm", CultureInfo.InvariantCulture),
            "min" => offset.TotalMinutes.ToString("0", CultureInfo.InvariantCulture),
            _ => zone.Id
        };
    }

    /// <summary>When the waiting ends, by the clock of the computer. A time that has passed today comes on the next day that suits, or with GoOn is not waited for.</summary>
    public static DateTime Next(MacroStep s, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(s.Text)) throw new InvalidOperationException("No clock time is given.");
        var time = Time(s.Text);
        var zone = ZoneOf(s);
        var clock = In(zone, now);
        if (s.On == DaysOf.Date && Date(s.Title) is { Year: { } year } day)
        {
            var end = new DateTime(year, day.Month, day.Day) + time;
            return end > clock ? Back(zone, end) : s.GoOn == true ? now : throw new InvalidOperationException($"The time {s.Text.Trim()} on {s.Title!.Trim()} has passed.");
        }
        var suits = Days(s);
        if (s.GoOn == true && suits(clock.Date) && clock.Date + time <= clock) return now;
        // The longest way is to the next 29th of February, which can be eight years away.
        for (int i = 0; i < 3000; i++)
            if (clock.Date.AddDays(i) is var d && suits(d) && d + time > clock) return Back(zone, d + time);
        throw new InvalidOperationException("No day suits.");
    }

    /// <summary>The answer of an "IF time or day" step. The end is not in it any more. When it goes over midnight, it belongs to the day when it began.</summary>
    public static bool IsNow(MacroStep s, DateTime now)
    {
        var clock = In(ZoneOf(s), now);
        var start = string.IsNullOrWhiteSpace(s.Text) ? TimeSpan.Zero : Time(s.Text);
        var end = string.IsNullOrWhiteSpace(s.To) ? TimeSpan.FromDays(1) : Time(s.To);
        var suits = Days(s);
        var (day, time) = (clock.Date, clock.TimeOfDay);
        return start < end ? time >= start && time < end && suits(day) : time >= start && suits(day) || time < end && suits(day.AddDays(-1));
    }

    static TimeSpan Time(string text) => Read(text) ?? throw new InvalidOperationException($"\"{text.Trim()}\" is not a clock time. Write it like 08:30 or 08:30:15.");

    static Func<DateTime, bool> Days(MacroStep s)
    {
        switch (s.On)
        {
            case null: return _ => true;
            case DaysOf.Weekdays:
                if (s.Weekdays is not { Count: > 0 } wanted) throw new InvalidOperationException("No weekday is chosen.");
                return d => wanted.Contains(d.DayOfWeek);
            case DaysOf.MonthDay:
                if (!int.TryParse(s.Title, NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out int n) || n is < 1 or > 31)
                    throw new InvalidOperationException($"\"{s.Title?.Trim()}\" is not a day of the month. Write a number from 1 to 31.");
                // A month that is shorter has its last day instead.
                return d => d.Day == Math.Min(n, DateTime.DaysInMonth(d.Year, d.Month));
            default:
                var (year, month, day) = Date(s.Title);
                return d => d.Month == month && d.Day == day && (year == null || d.Year == year);
        }
    }

    /// <summary>Reads 2027-01-31, 31.1.2027, 31 January 2027 and January 31, 2027, and 31.1. without a year for every year. With / nobody knows which one is the month.</summary>
    static (int? Year, int Month, int Day) Date(string? text)
    {
        string t = (text ?? "").Trim();
        if (DateTime.TryParseExact(t, ["yyyy-M-d", "d.M.yyyy", "d MMMM yyyy", "MMMM d, yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return (d.Year, d.Month, d.Day);
        // 2028 has the 29th of February.
        if (DateTime.TryParseExact(t.TrimEnd('.') + ".2028", "d.M.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return (null, d.Month, d.Day);
        throw new InvalidOperationException(t.Length == 0 ? "No date is given." : $"\"{t}\" is not a date. Write it like 2027-01-31 or 31.1.2027, or 31.1. for every year.");
    }

    static TimeZoneInfo? ZoneOf(MacroStep s)
    {
        if (string.IsNullOrWhiteSpace(s.Target)) return null;
        return TimeZoneInfo.TryFindSystemTimeZoneById(s.Target.Trim(), out var zone) ? zone : throw new InvalidOperationException($"This computer does not know the time zone \"{s.Target.Trim()}\".");
    }

    static DateTime In(TimeZoneInfo? zone, DateTime now) => zone == null ? now : TimeZoneInfo.ConvertTime(now, TimeZoneInfo.Local, zone);

    static DateTime Back(TimeZoneInfo? zone, DateTime there)
    {
        if (zone == null) return there;
        // The hour that is skipped when summer time begins.
        if (zone.IsInvalidTime(there)) there = there.AddHours(1);
        return TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(there, DateTimeKind.Unspecified), zone, TimeZoneInfo.Local);
    }

    [GeneratedRegex(@"^\s*(\d{1,2})[:.](\d{2})(?:[:.](\d{2}))?\s*([ap]\.?m\.?)?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shape();
}
