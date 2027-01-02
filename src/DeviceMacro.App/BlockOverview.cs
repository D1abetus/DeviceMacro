using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The small map in the corner of Block mode: all boxes, and a frame around those that are in sight. A click goes there, and the frame can be dragged.</summary>
sealed class BlockOverview : Control
{
    const double Gap = 6;
    readonly Func<(MacroMap Map, IReadOnlyList<MacroStep> Steps, Rect Seen)> _now;
    readonly Action<Point> _go;
    bool _down;

    /// <param name="now">What is shown, and which part of it is in the view.</param>
    /// <param name="go">Brings a place of the map to the middle of the view.</param>
    public BlockOverview(Func<(MacroMap, IReadOnlyList<MacroStep>, Rect)> now, Action<Point> go)
    {
        (_now, _go) = (now, go);
        (Width, Height, HorizontalAlignment, VerticalAlignment, Margin, ClipToBounds) = (190, 130, HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 10, 10), true);
        Avalonia.Automation.AutomationProperties.SetName(this, "Small map");
        ToolTip.SetTip(this, "Click to go there");
    }

    /// <summary>The boxes, and at least a part of the view, so that the frame is there also when the view is far from them.</summary>
    static Rect All(MacroMap map)
    {
        var (left, top, right, bottom) = map.Edges;
        return new(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
    }

    (double Scale, Vector Move) Fit(Rect all)
    {
        double scale = Math.Min((Width - 2 * Gap) / all.Width, (Height - 2 * Gap) / all.Height);
        return (scale, new((Width - all.Width * scale) / 2 - all.X * scale, (Height - all.Height * scale) / 2 - all.Y * scale));
    }

    internal Point ToMap(Point at)
    {
        var (scale, move) = Fit(All(_now().Map));
        return (at - move) / scale;
    }

    internal Point PlaceOf(Point onMap)
    {
        var (scale, move) = Fit(All(_now().Map));
        return onMap * scale + move;
    }

    public override void Render(DrawingContext dc)
    {
        var (map, steps, seen) = _now();
        dc.DrawRectangle(Ui.Panel, new Pen(Ui.Line, 1), new RoundedRect(new Rect(0.5, 0.5, Width - 1, Height - 1), 6));
        var (scale, move) = Fit(All(map));
        foreach (var b in map.Boxes)
        {
            var at = new Rect(b.X * scale + move.X, b.Y * scale + move.Y, Math.Max(2, MacroMap.Width * scale), Math.Max(1.5, MacroMap.Height * scale));
            dc.DrawRectangle(b.Step >= 0 && b.Step < steps.Count ? StepCatalog.GroupOf(steps[b.Step]).Brush : BigButton.Orange, null, new RoundedRect(at, Math.Min(2, at.Height / 3)));
        }
        var frame = new Rect(seen.X * scale + move.X, seen.Y * scale + move.Y, seen.Width * scale, seen.Height * scale).Intersect(new Rect(2, 2, Width - 4, Height - 4));
        if (frame is { Width: > 0, Height: > 0 }) dc.DrawRectangle(new SolidColorBrush(Color.Parse("#1E88E5"), 0.12), new Pen(Ui.Accent, 1.5), new RoundedRect(frame, 2));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        e.Handled = true;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _down = true;
        e.Pointer.Capture(this);
        _go(ToMap(e.GetPosition(this)));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_down) _go(ToMap(e.GetPosition(this)));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        _down = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => _down = false;
}
