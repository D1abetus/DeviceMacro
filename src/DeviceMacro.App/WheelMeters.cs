using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Shows how far a G27 is turned and how deep each pedal is. A slider beside each pedal chooses where its macro starts.</summary>
public sealed class WheelMeters : Control
{
    const double Middle = 60, Rim = 44, BarTop = 14, BarHeight = 86, BarWidth = 30, Gap = 130, FirstBar = 245, Track = BarWidth + 18, Beside = Track + 14, Whole = 620;

    static readonly IBrush Back = MouseLook.Always("#0E1012"), Empty = MouseLook.Always("#1F2227"), Red = MouseLook.Always("#E5484D"), Green = MouseLook.Always("#3DD68C"), Blue = MouseLook.Always("#3D9BE9");
    static readonly IPen RimPen = new Pen(Red, 7), Spoke = new Pen(MouseLook.Always("#C9CED4"), 5), Mark = new Pen(MouseLook.Always("#6B737D"), 1.5, DashStyle.Dash), Edge = MouseLook.Edge;
    static readonly Typeface Face = new("Inter"), Bold = new("Inter", FontStyle.Normal, FontWeight.SemiBold);

    static readonly IPen TrackPen = new Pen(Red, 3), KnobPen = new Pen(Red, 3);
    static readonly Cursor Hand = new(StandardCursorType.Hand);
    static readonly string[] Pedals = ["Clutch", "Brake", "Throttle"];

    readonly AppModel _model;
    readonly G27Session _session;
    int? _held;
    int _waiting;

    public WheelMeters(AppModel model, G27Session session)
    {
        _model = model;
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

    double Left => Math.Max(0, (Bounds.Width - Whole) / 2);
    PedalPoints Points => _model.SettingsOf(_session.Device).PedalPoints ?? new();

    /// <summary>What the pedal moves on the game controller. It has no macro then, and so no slider.</summary>
    GamepadAxis? AxisOf(int pedal) => _model.SettingsOf(_session.Device).Buttons.GetValueOrDefault(DeviceIds.G27)?.GetValueOrDefault(Pedals[pedal]) is { Kind: ActionKind.Axis } a ? a.Axis : null;

    /// <summary>The middle of a pedal's knob. It is at the same height as the line on the bar.</summary>
    public Point Knob(int pedal) => new(Left + FirstBar + pedal * Gap + Track, BarTop + BarHeight * (1 - Points[Pedals[pedal]] / 100.0));

    /// <summary>The pedal whose slider is here. The clutch has none in the simple mode, where it does not work.</summary>
    int? SliderAt(Point p)
    {
        if (p.Y is < BarTop - 10 or > BarTop + BarHeight + 10) return null;
        for (int i = _session.IsSimple ? 1 : 0; i < Pedals.Length; i++)
            if (Math.Abs(p.X - Knob(i).X) <= 13 && AxisOf(i) == null) return i;
        return null;
    }

    void Drag(int pedal, double y)
    {
        var points = Points;
        int before = points[Pedals[pedal]];
        points[Pedals[pedal]] = (int)Math.Round(100 * (1 - (y - BarTop) / BarHeight));
        if (points[Pedals[pedal]] == before) return;
        _model.SettingsOf(_session.Device).PedalPoints = points;
        _model.Touch();
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var at = e.GetCurrentPoint(this);
        if (!at.Properties.IsLeftButtonPressed || SliderAt(at.Position) is not { } pedal) return;
        _held = pedal;
        e.Pointer.Capture(this);
        e.Handled = true;
        Drag(pedal, at.Position.Y);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        if (_held is { } pedal) Drag(pedal, at.Y);
        else Cursor = SliderAt(at) == null ? null : Hand;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _held = null;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _held = null;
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
        double degrees = now.Turn * _session.Range / 2, left = Left;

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
        Text(dc, "Steering", Face, 12, Ui.DarkMuted, left + 125, 40, false);
        Text(dc, whole == 0 ? "0\u00b0" : $"{Math.Abs(whole)}\u00b0 {(whole < 0 ? "left" : "right")}", Bold, 18, Brushes.White, left + 125, 58, false);

        var points = Points;
        Bar(0, now.Clutch, Blue, _session.IsSimple);
        Bar(1, now.Brake, Red);
        Bar(2, now.Throttle, Green);

        void Bar(int i, double pressed, IBrush color, bool missing = false)
        {
            using var dim = dc.PushOpacity(missing ? 0.4 : 1);
            double x = left + FirstBar + i * Gap;
            var all = new Rect(x, BarTop, BarWidth, BarHeight);
            dc.DrawRectangle(Empty, Edge, all, 5, 5);
            using (dc.PushClip(new RoundedRect(all, 5)))
                dc.FillRectangle(color, new Rect(x, all.Bottom - BarHeight * pressed, BarWidth, BarHeight * pressed));
            Text(dc, Pedals[i], Face, 12, Ui.DarkMuted, x + BarWidth / 2, 106, true);
            Text(dc, missing ? "Off" : $"{Math.Round(pressed * 100)}%", Bold, 12, Brushes.White, x + Beside, BarTop, false);
            if (AxisOf(i) is { } axis)
            {
                Text(dc, "Game gets", Face, 11, Ui.DarkMuted, x + BarWidth + 9, 68, false);
                Text(dc, MacroText.AxisName(axis), Bold, 12, Brushes.White, x + BarWidth + 9, 83, false);
                return;
            }
            // Past this line the pedal's macro starts.
            var knob = Knob(i);
            dc.DrawLine(Mark, new(x - 5, knob.Y), new(knob.X, knob.Y));
            dc.DrawLine(TrackPen, new(knob.X, BarTop), new(knob.X, all.Bottom));
            dc.DrawEllipse(Back, KnobPen, knob, 7, 7);
            Text(dc, "Macro at", Face, 11, Ui.DarkMuted, x + Beside, 68, false);
            Text(dc, $"{points[Pedals[i]]}%", Bold, 12, Brushes.White, x + Beside, 83, false);
        }
    }

    static void Text(DrawingContext dc, string text, Typeface face, double size, IBrush brush, double x, double y, bool center)
    {
        var t = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush);
        dc.DrawText(t, new(center ? x - t.Width / 2 : x, y));
    }
}
