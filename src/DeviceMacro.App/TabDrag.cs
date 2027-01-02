using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace DeviceMacro.App;

/// <summary>Lets the mouse drag the tabs of a panel into another order, also between its rows. A line shows where the tab would go. A click stays a click.</summary>
sealed class TabDrag : Panel
{
    /// <summary>How far the mouse moves before a press is a drag, and how far from the tabs a drop still counts.</summary>
    const double Start = 8, Near = 40;

    readonly Panel _tabs;
    readonly double _gap;
    /// <summary>Whether the mouse can drag them now.</summary>
    public bool Able { get; set; } = true;
    readonly Rectangle _line = new() { Width = 3, RadiusX = 1.5, RadiusY = 1.5, Fill = Ui.Accent, IsVisible = false, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    Control? _pressed;
    Point _from;
    bool _dragging;
    (bool Inside, Control? Before) _to;

    /// <summary>The tab was dropped right before the second one, or at the end when that is null.</summary>
    public event Action<Control, Control?>? Dropped;

    /// <summary>The mouse holds a tab, so they must not be made again now.</summary>
    public bool Busy => _pressed != null;
    /// <summary>The mouse let go, and what came of it is done.</summary>
    public event Action? Ended;

    public TabDrag(WrapPanel tabs) : this(tabs, tabs.ItemSpacing) { }

    /// <param name="tabs">Those of a row have the same top.</param>
    /// <param name="gap">The space between them.</param>
    public TabDrag(Panel tabs, double gap)
    {
        (_tabs, _gap) = (tabs, gap);
        Children.AddRange([tabs, _line]);
        AddHandler(PointerPressedEvent, Pressed, RoutingStrategies.Tunnel, true);
        AddHandler(PointerMovedEvent, Moved, RoutingStrategies.Tunnel, true);
        AddHandler(PointerReleasedEvent, Released, RoutingStrategies.Tunnel, true);
        PointerCaptureLost += (_, _) => Cancel();
    }

    void Pressed(object? sender, PointerPressedEventArgs e)
    {
        Cancel();
        if (!Able || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _from = e.GetPosition(_tabs);
        _pressed = _tabs.Children.FirstOrDefault(t => t.Bounds.Contains(_from));
    }

    void Moved(object? sender, PointerEventArgs e)
    {
        if (_pressed is not { } tab) return;
        // Let go of somewhere that did not tell.
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            Cancel();
            return;
        }
        var at = e.GetPosition(_tabs);
        if (!_dragging)
        {
            if (Point.Distance(at, _from) <= Start || _tabs.Children.Count < 2) return;
            _dragging = true;
            // The button lets go, so that it is not clicked.
            e.Pointer.Capture(this);
            // Without the button's animation, which would hold the tab in its place.
            (tab.Transitions, tab.Opacity, tab.ZIndex) = (null, 0.7, 1);
        }
        tab.RenderTransform = new TranslateTransform(at.X - _from.X, at.Y - _from.Y);
        Aim(at);
        e.Handled = true;
    }

    void Released(object? sender, PointerReleasedEventArgs e)
    {
        var (tab, dragging, to) = (_pressed, _dragging, _to);
        Cancel();
        if (!dragging) return;
        e.Pointer.Capture(null);
        e.Handled = true;
        if (to.Inside && to.Before != tab && Next(tab!) != to.Before) Dropped?.Invoke(tab!, to.Before);
    }

    Control? Next(Control tab) => _tabs.Children.ElementAtOrDefault(_tabs.Children.IndexOf(tab) + 1);

    public void Cancel()
    {
        if (_dragging && _pressed is { } tab)
        {
            tab.ClearValue(RenderTransformProperty);
            tab.ClearValue(OpacityProperty);
            tab.ClearValue(ZIndexProperty);
            tab.ClearValue(TransitionsProperty);
        }
        if (_pressed != null) Dispatcher.UIThread.Post(() => Ended?.Invoke());
        (_pressed, _dragging, _to, _line.IsVisible) = (null, false, default, false);
    }

    /// <summary>Finds the row at the mouse, and in it the first tab whose middle is to the right of the mouse.</summary>
    void Aim(Point at)
    {
        _to = default;
        _line.IsVisible = false;
        if (!new Rect(_tabs.Bounds.Size).Inflate(Near).Contains(at)) return;
        var row = _tabs.Children.GroupBy(t => t.Bounds.Y).MinBy(r => Math.Abs(r.First().Bounds.Center.Y - at.Y))!.OrderBy(t => t.Bounds.X).ToList();
        var right = row.FirstOrDefault(t => t.Bounds.Center.X > at.X);
        _to = (true, right ?? Next(row[^1]));
        double x = right != null ? right.Bounds.X - _gap / 2 : row[^1].Bounds.Right + _gap / 2;
        (_line.Margin, _line.Height, _line.IsVisible) = (new(Math.Max(0, x - _line.Width / 2), row[0].Bounds.Y, 0, 0), row[0].Bounds.Height, true);
    }
}
