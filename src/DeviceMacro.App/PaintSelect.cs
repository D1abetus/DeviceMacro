using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DeviceMacro.App;

/// <summary>Selecting the rows of a list by drawing a box over them, as with files in Windows. A long list moves along at its edges.</summary>
/// <param name="area">What the mouse is followed in. The box must lie over it, in the same panel.</param>
/// <param name="scroll">What scrolls the rows.</param>
/// <param name="rows">The rows that are on the screen now, with their numbers.</param>
/// <param name="count">How many rows there are.</param>
/// <param name="cards">There are many in a row, so the box takes only those that it touches.</param>
/// <param name="show">Gets the rows that are selected, each time they change.</param>
public sealed class PaintSelect(Control area, Func<ScrollViewer?> scroll, Func<IEnumerable<(int Index, Control Row)>> rows, Func<int> count, Action<IReadOnlyCollection<int>> show, bool cards = false)
{
    const double Shake = 8, Edge = 30;

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(20) };
    IReadOnlyCollection<int> _kept = [];
    int[] _shown = [];
    int _from;
    Point _start, _now;
    double _startScroll;
    bool _ready;

    /// <summary>The box itself, to be put over the list.</summary>
    public Border Box { get; } = new()
    {
        Background = new SolidColorBrush(Color.Parse("#3D9BE9"), 0.22), BorderBrush = new SolidColorBrush(Color.Parse("#3D9BE9")), BorderThickness = new Thickness(1),
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, IsVisible = false
    };

    public bool Active { get; private set; }

    /// <summary>True for the bar beside the list, which must keep working as usual.</summary>
    public static bool IsScrollBar(object? source) => (source as Visual)?.FindAncestorOfType<ScrollBar>(true) != null;

    /// <summary>The button went down. Nothing shows before the mouse moves.</summary>
    /// <param name="kept">Rows that stay selected whatever the box covers.</param>
    public void Begin(PointerEventArgs e, IReadOnlyCollection<int> kept)
    {
        End();
        (_start, _kept, _ready) = (e.GetPosition(area), kept, true);
        _startScroll = scroll()?.Offset.Y ?? 0;
        _from = RowAt(_start.Y);
    }

    /// <summary>True when the movement was used for the box.</summary>
    public bool Move(PointerEventArgs e)
    {
        if (!_ready) return false;
        _now = e.GetPosition(area);
        if (!Active)
        {
            if (Math.Abs(_now.X - _start.X) < Shake && Math.Abs(_now.Y - _start.Y) < Shake) return false;
            Active = true;
            _shown = [-1]; // so that the first look is always told
            _timer.Tick += Scroll;
            _timer.Start();
            e.Pointer.Capture(area);
        }
        Draw();
        return true;
    }

    /// <summary>True when a box was drawn.</summary>
    public bool End()
    {
        bool was = Active;
        (_ready, Active, Box.IsVisible) = (false, false, false);
        _timer.Stop();
        _timer.Tick -= Scroll;
        return was;
    }

    /// <summary>The row at this height, or the number of rows when it is below them all.</summary>
    int RowAt(double y)
    {
        int last = -1;
        foreach (var (i, row) in rows().OrderBy(r => r.Index))
        {
            if (row.TranslatePoint(new Point(0, row.Bounds.Height), area) is not { } end) continue;
            if (y < end.Y) return i;
            last = i;
        }
        return last + 1;
    }

    void Draw()
    {
        var size = area.Bounds.Size;
        double top = _start.Y - ((scroll()?.Offset.Y ?? 0) - _startScroll);
        double x1 = Math.Clamp(Math.Min(_start.X, _now.X), 0, size.Width), x2 = Math.Clamp(Math.Max(_start.X, _now.X), 0, size.Width);
        double y1 = Math.Clamp(Math.Min(top, _now.Y), 0, size.Height), y2 = Math.Clamp(Math.Max(top, _now.Y), 0, size.Height);
        (Box.Margin, Box.Width, Box.Height, Box.IsVisible) = (new Thickness(x1, y1, 0, 0), Math.Max(1, x2 - x1), Math.Max(1, y2 - y1), true);

        int to = RowAt(Math.Clamp(_now.Y, 0, size.Height)), first = Math.Min(_from, to), last = Math.Min(Math.Max(_from, to), count() - 1);
        var box = new Rect(x1, y1, Box.Width, Box.Height);
        var inside = cards ? rows().Where(r => r.Row.TranslatePoint(default, area) is { } corner && new Rect(corner, r.Row.Bounds.Size).Intersects(box)).Select(r => r.Index) : Enumerable.Range(first, Math.Max(0, last - first + 1));
        int[] now = [.. _kept.Union(inside).Where(i => i < count()).Order()];
        if (now.SequenceEqual(_shown)) return;
        _shown = now;
        show(now);
    }

    void Scroll(object? sender, EventArgs e)
    {
        if (scroll() is not { } v) return;
        double by = _now.Y < Edge ? _now.Y - Edge : Math.Max(0, _now.Y - (area.Bounds.Height - Edge));
        double to = Math.Clamp(v.Offset.Y + Math.Clamp(by / 3, -14, 14), 0, Math.Max(0, v.Extent.Height - v.Viewport.Height));
        if (to == v.Offset.Y) return;
        v.Offset = v.Offset.WithY(to);
        Draw();
    }
}
