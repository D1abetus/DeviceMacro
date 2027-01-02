using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>A small line of how full a battery has been during the last days. The parts on the charger are green.</summary>
sealed class BatteryChart : Control
{
    const int Days = 7;
    const double Left = 38, Below = 18;
    static readonly IPen Line = new Pen(Ui.Accent, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Charging = new Pen(Ui.Good, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Grid = new Pen(Ui.Line, 1);
    static readonly Typeface Face = new("Inter");

    readonly IReadOnlyList<BatteryPoint> _points;
    readonly DateTime _now, _from;

    BatteryChart(IReadOnlyList<BatteryPoint> points, DateTime now)
    {
        _now = now;
        _from = points.Count == 0 || points[0].At > now.AddDays(-1) ? now.AddDays(-1) : points[0].At < now.AddDays(-Days) ? now.AddDays(-Days) : points[0].At;
        _points = points;
        (Width, Height) = (380, 130);
    }

    public static void Open(Control from, AppModel model, string device, string title)
    {
        var batteries = model.Batteries;
        var level = batteries.LevelOf(device);
        string? left = batteries.LeftOf(device);
        string now = level == null ? "" : level.Charging ? $"{level.Percent}%, on the charger" : left != null ? $"{level.Percent}%, lasts {left}" : $"{level.Percent}%";
        var hint = Ui.Hint(level?.Charging == true ? "How long it lasts is counted again when it is off the charger."
            : left == null ? "It is not yet known how long it lasts. That takes a few hours of use off the charger, and the estimate gets better day by day."
            : "Counted from how you have used it during the last days, so it gets better with use.");
        hint.MaxWidth = 380;
        new Flyout { Content = Ui.Column(Ui.Heading($"Battery of {title}"), new TextBlock { Text = now, FontSize = 18 }, new BatteryChart(batteries.History.Of(device), DateTime.UtcNow), hint) }.ShowAt(from);
    }

    double X(DateTime at) => Left + (Bounds.Width - Left - 4) * ((at - _from) / (_now - _from));
    double Y(double percent) => 6 + (Bounds.Height - Below - 12) * (1 - percent / 100);

    static FormattedText Text(string s) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 11, Ui.Muted);

    public override void Render(DrawingContext dc)
    {
        foreach (int p in new[] { 0, 50, 100 })
        {
            dc.DrawLine(Grid, new(Left, Y(p)), new(Bounds.Width, Y(p)));
            var t = Text($"{p}%");
            dc.DrawText(t, new(Left - 6 - t.Width, Y(p) - t.Height / 2));
        }
        // Each midnight, or some hours when there is only one day.
        var (start, end) = (_from.ToLocalTime(), _now.ToLocalTime());
        bool days = end - start > TimeSpan.FromDays(1.5);
        double free = Left;
        for (var at = days ? start.Date.AddDays(1) : start.Date.AddHours(Math.Ceiling(start.TimeOfDay.TotalHours / 6) * 6); at < end; at += days ? TimeSpan.FromDays(1) : TimeSpan.FromHours(6))
        {
            double x = X(at.ToUniversalTime());
            dc.DrawLine(Grid, new(x, Y(0)), new(x, Y(0) + 4));
            var t = Text(days ? at.ToString("ddd", CultureInfo.InvariantCulture) : at.ToString("HH:mm", CultureInfo.InvariantCulture));
            if (x - t.Width / 2 < free || x + t.Width / 2 > Bounds.Width) continue;
            dc.DrawText(t, new(x - t.Width / 2, Y(0) + 5));
            free = x + t.Width / 2 + 6;
        }
        using var _ = dc.PushClip(new Rect(Left, 0, Bounds.Width - Left, Bounds.Height));
        for (int i = 0; i < _points.Count; i++)
        {
            var a = _points[i];
            var b = i + 1 < _points.Count ? _points[i + 1] : a with { At = _now };
            if (b.At < _from) continue;
            dc.DrawLine(a.Charging || b.Percent > a.Percent ? Charging : Line, new(X(a.At), Y(a.Percent)), new(X(b.At), Y(b.Percent)));
        }
        if (_points is [.., var last]) dc.DrawEllipse(last.Charging ? Ui.Good : Ui.Accent, null, new(Bounds.Width - 4, Y(last.Percent)), 3.5, 3.5);
    }
}
