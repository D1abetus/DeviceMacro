using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Shows how far a G27 is turned and how deep each pedal is, for trying them out.</summary>
public sealed class WheelMeters : Control
{
    const double Middle = 60, Rim = 44, BarTop = 14, BarHeight = 86, BarWidth = 30, Gap = 100;

    static readonly IBrush Back = MouseLook.Brush("#0E1012"), Empty = MouseLook.Brush("#1F2227"), Red = MouseLook.Brush("#E5484D"), Green = MouseLook.Brush("#3DD68C"), Blue = MouseLook.Brush("#3D9BE9");
    static readonly IPen RimPen = new Pen(Red, 7), Spoke = new Pen(MouseLook.Brush("#C9CED4"), 5), Mark = new Pen(MouseLook.Brush("#6B737D"), 1.5, DashStyle.Dash), Edge = MouseLook.Edge;
    static readonly Typeface Face = new("Inter"), Bold = new("Inter", FontStyle.Normal, FontWeight.SemiBold);

    readonly G27Session _session;
    int _waiting;

    public WheelMeters(G27Session session)
    {
        _session = session;
        Height = 128;
        Margin = new(0, 10, 0, 0);
        // The wheel reports faster than the screen can draw, so only the newest position is drawn.
        session.Moved += () =>
        {
            if (Interlocked.Exchange(ref _waiting, 1) == 0) Dispatcher.UIThread.Post(Draw, DispatcherPriority.Background);
        };
        session.StatusChanged += _ => Dispatcher.UIThread.Post(InvalidateVisual);
    }

    void Draw()
    {
        Interlocked.Exchange(ref _waiting, 0);
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Back, null, new Rect(Bounds.Size), 10, 10);
        bool on = _session.Status.Connected;
        var now = on ? _session.Position : new();
        using var _ = dc.PushOpacity(on ? 1 : 0.4);
        double degrees = now.Turn * _session.Range / 2, left = Math.Max(0, (Bounds.Width - 560) / 2);

        var hub = new Point(left + 60, Middle + 4);
        dc.DrawLine(Mark, new(hub.X, hub.Y - Rim - 10), new(hub.X, hub.Y));
        using (dc.PushTransform(Matrix.CreateTranslation(-hub.X, -hub.Y) * Matrix.CreateRotation(degrees * Math.PI / 180) * Matrix.CreateTranslation(hub.X, hub.Y)))
        {
            dc.DrawLine(Spoke, new(hub.X - Rim, hub.Y), new(hub.X + Rim, hub.Y));
            dc.DrawLine(Spoke, hub, new(hub.X, hub.Y + Rim));
            dc.DrawEllipse(null, RimPen, hub, Rim, Rim);
            // The top of the rim, so that it is seen which way up the wheel is.
            dc.DrawLine(Spoke, new(hub.X, hub.Y - Rim - 4), new(hub.X, hub.Y - Rim + 4));
        }
        // Rounded first, so that the middle does not show as minus zero.
        int whole = (int)Math.Round(degrees);
        Text(dc, "Steering", Face, 12, Ui.Muted, left + 125, 40, false);
        Text(dc, whole == 0 ? "0\u00b0" : $"{Math.Abs(whole)}\u00b0 {(whole < 0 ? "left" : "right")}", Bold, 18, Brushes.White, left + 125, 58, false);

        Bar(0, "Clutch", now.Clutch, Blue, _session.IsSimple);
        Bar(1, "Brake", now.Brake, Red);
        Bar(2, "Throttle", now.Throttle, Green);

        void Bar(int i, string name, double pressed, IBrush color, bool missing = false)
        {
            using var dim = dc.PushOpacity(missing ? 0.4 : 1);
            double x = left + 290 + i * Gap;
            var all = new Rect(x, BarTop, BarWidth, BarHeight);
            dc.DrawRectangle(Empty, Edge, all, 5, 5);
            using (dc.PushClip(new RoundedRect(all, 5)))
                dc.FillRectangle(color, new Rect(x, all.Bottom - BarHeight * pressed, BarWidth, BarHeight * pressed));
            // Past this line a pedal counts as pressed for macros.
            dc.DrawLine(Mark, new(x - 5, all.Center.Y), new(x + BarWidth + 5, all.Center.Y));
            Text(dc, name, Face, 12, Ui.Muted, x + BarWidth / 2, 106, true);
            Text(dc, missing ? "Off" : $"{Math.Round(pressed * 100)}%", Bold, 12, Brushes.White, x + BarWidth + 9, BarTop, false);
        }
    }

    static void Text(DrawingContext dc, string text, Typeface face, double size, IBrush brush, double x, double y, bool center)
    {
        var t = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush);
        dc.DrawText(t, new(center ? x - t.Width / 2 : x, y));
    }
}
