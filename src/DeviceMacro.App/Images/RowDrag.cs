using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace DeviceMacro.App.Images;

/// <summary>Lets the mouse drag the rows of a list up and down. A line shows where the row would go. It counts rows instead of keeping them, because a press can make the list again.</summary>
sealed class RowDrag : Panel
{
    const double Start = 6;
    readonly StackPanel _rows;
    readonly Action<int, int> _moved;
    readonly Rectangle _line = new() { Height = 3, RadiusX = 1.5, RadiusY = 1.5, Fill = Ui.Accent, IsVisible = false, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top };
    int _from = -1, _gap;
    double _y;
    bool _dragging;

    /// <param name="moved">Gets the old and the new number of the row, counted from the top.</param>
    public RowDrag(StackPanel rows, Action<int, int> moved)
    {
        (_rows, _moved, Background) = (rows, moved, Brushes.Transparent);
        Children.AddRange([rows, _line]);
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            Cancel();
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.Source is Visual v && v.FindAncestorOfType<Button>(true) != null) return;
            _y = e.GetPosition(rows).Y;
            _from = rows.Children.ToList().FindIndex(r => _y >= r.Bounds.Top && _y < r.Bounds.Bottom);
        }, RoutingStrategies.Tunnel, true);
        AddHandler(PointerMovedEvent, Moved, RoutingStrategies.Tunnel, true);
        AddHandler(PointerReleasedEvent, (_, e) =>
        {
            var (from, gap, dragging) = (_from, _gap, _dragging);
            Cancel();
            if (!dragging) return;
            e.Pointer.Capture(null);
            e.Handled = true;
            int to = gap > from ? gap - 1 : gap;
            if (to != from) _moved(from, to);
        }, RoutingStrategies.Tunnel, true);
        PointerCaptureLost += (_, e) => { if (_dragging && e.Source == this) Cancel(); };
    }

    void Moved(object? sender, PointerEventArgs e)
    {
        if (_from < 0) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            Cancel();
            return;
        }
        double y = e.GetPosition(_rows).Y;
        if (!_dragging)
        {
            if (Math.Abs(y - _y) <= Start || _rows.Children.Count < 2 || _from >= _rows.Children.Count) return;
            _dragging = true;
            e.Pointer.Capture(this);
            _rows.Children[_from].Opacity = 0.5;
        }
        int above = _rows.Children.Count(r => r.Bounds.Center.Y < y);
        _gap = above;
        double at = above < _rows.Children.Count ? _rows.Children[above].Bounds.Top - _rows.Spacing / 2 : _rows.Children[^1].Bounds.Bottom + _rows.Spacing / 2;
        (_line.Margin, _line.IsVisible) = (new(0, Math.Max(0, at - _line.Height / 2), 0, 0), true);
        e.Handled = true;
    }

    void Cancel()
    {
        if (_dragging && _from < _rows.Children.Count) _rows.Children[_from].Opacity = 1;
        (_from, _dragging, _line.IsVisible) = (-1, false, false);
    }
}
