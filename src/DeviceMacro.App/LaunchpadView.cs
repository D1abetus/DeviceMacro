using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>What the picture shows of one pad.</summary>
public readonly record struct PadFace(string Text, Rgb Light, bool HasAction, bool Used);

/// <summary>Draws the pads of one Launchpad page. A pad can be clicked, or dragged onto another one.</summary>
public sealed class LaunchpadView : Control
{
    static readonly IBrush Back = Brush("#0E1012"), Empty = Brush("#30343B");
    static readonly IPen DarkEdge = new Pen(Brush("#3A4049"), 1), Chosen = new Pen(Brushes.White, 2.5), Target = new Pen(Brush("#F0A63A"), 2.5);
    static readonly Typeface Face = new("Inter");
    const double DragStart = 8;

    static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color)).ToImmutable();

    readonly Dictionary<(int, int), PadFace> _shown = [];
    (int X, int Y)? _pressed, _over;
    Point _from;
    bool _dragging;

    public Func<int, int, PadFace> FaceOf { get; set; } = (_, _) => default;
    public (int X, int Y) Selected { get; private set; } = (0, 1);
    public event Action? SelectionChanged;
    /// <summary>A pad was clicked, also when it was chosen already. Carries the point below it.</summary>
    public event Action<Point>? Clicked;
    public event Action<(int X, int Y), (int X, int Y)>? Dropped;
    /// <summary>Sound files were dropped on a pad from outside. Carries the point below it.</summary>
    public event Action<(int X, int Y), IReadOnlyList<string>, Point>? SoundsDropped;
    (int X, int Y)? _soundOver;

    public LaunchpadView()
    {
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            var over = SoundsIn(e).Count > 0 ? Hit(e.GetPosition(this)) : null;
            e.DragEffects = over == null ? DragDropEffects.None : DragDropEffects.Copy;
            e.Handled = true;
            ShowSoundOver(over);
        });
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => ShowSoundOver(null));
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            ShowSoundOver(null);
            e.Handled = true;
            var files = SoundsIn(e);
            if (files.Count == 0 || Hit(e.GetPosition(this)) is not var (x, y)) return;
            Select(x, y);
            SoundsDropped?.Invoke((x, y), files, Below(x, y));
        });
    }

    static List<string> SoundsIn(DragEventArgs e) =>
        [.. (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().Where(Sounds.IsSound)];

    void ShowSoundOver((int X, int Y)? over)
    {
        if (over == _soundOver) return;
        _soundOver = over;
        InvalidateVisual();
    }

    Point Below(int x, int y) => Area(x, y).BottomLeft + new Point(0, 4);

    double Cell => Math.Max(0, Math.Min(Bounds.Width, Bounds.Height) - 20) / PadPlace.Size;
    Rect Area(int x, int y)
    {
        double side = Cell * PadPlace.Size;
        return new Rect((Bounds.Width - side) / 2 + x * Cell, (Bounds.Height - side) / 2 + y * Cell, Cell, Cell).Deflate(Math.Min(4, Cell / 4));
    }

    /// <summary>Where a pad is in this control.</summary>
    public Point PointOf(int x, int y) => Area(x, y).Center;

    (int X, int Y)? Hit(Point p)
    {
        foreach (var (x, y) in PadPlace.All) if (Area(x, y).Contains(p)) return (x, y);
        return null;
    }

    public void Select(int x, int y)
    {
        if ((x, y) == Selected) return;
        Selected = (x, y);
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    /// <summary>Draws again if any pad looks different now.</summary>
    public void Update()
    {
        bool changed = false;
        foreach (var (x, y) in PadPlace.All)
        {
            var face = FaceOf(x, y);
            if (_shown.TryGetValue((x, y), out var old) && old == face) continue;
            _shown[(x, y)] = face;
            changed = true;
        }
        if (changed) InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Back, null, new Rect(Bounds.Size), 10, 10);
        foreach (var (x, y) in PadPlace.All)
        {
            var face = _shown.GetValueOrDefault((x, y));
            var area = Area(x, y);
            double radius = new PadPlace("", x, y).IsRound ? area.Width / 2 : 7;
            var light = Color.FromRgb(face.Light.R, face.Light.G, face.Light.B);
            bool lit = face.Light != Rgb.Black;
            // Grey means that the pad does nothing. Its light then shows as an edge.
            var fill = face.HasAction ? new SolidColorBrush(light) : Empty;
            dc.DrawRectangle(fill, face.HasAction && Math.Max(light.R, Math.Max(light.G, light.B)) < 40 ? DarkEdge : null, area, radius, radius);
            if (!face.HasAction && lit) dc.DrawRectangle(null, new Pen(new SolidColorBrush(light), 3), area.Deflate(1.5), radius - 1.5, radius - 1.5);
            if ((x, y) == Selected) dc.DrawRectangle(null, Chosen, area.Inflate(2), radius + 2, radius + 2);
            if (_dragging && _over == (x, y) && _over != _pressed || _soundOver == (x, y)) dc.DrawRectangle(null, Target, area.Inflate(2), radius + 2, radius + 2);
            if (string.IsNullOrEmpty(face.Text)) continue;
            bool bright = face.HasAction && 0.3 * light.R + 0.59 * light.G + 0.11 * light.B > 120;
            var text = new FormattedText(face.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 11, bright ? Brushes.Black : Brushes.White)
            {
                MaxTextWidth = Math.Max(1, area.Width - 6), MaxLineCount = 3, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center
            };
            dc.DrawText(text, new(area.X + 3, area.Center.Y - text.Height / 2));
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _from = e.GetPosition(this);
        _pressed = Hit(_from);
        _dragging = false;
        if (_pressed is var (x, y)) Select(x, y);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var at = e.GetPosition(this);
        var over = Hit(at);
        if (_pressed is { } p && !_dragging && Point.Distance(at, _from) > DragStart && _shown.GetValueOrDefault(p).Used) _dragging = true;
        if (over == _over) return;
        _over = over;
        Cursor = over == null ? Cursor.Default : new Cursor(StandardCursorType.Hand);
        if (_dragging) InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_pressed is not { } from) return;
        bool dragged = _dragging;
        (_pressed, _dragging) = (null, false);
        InvalidateVisual();
        if (Hit(e.GetPosition(this)) is not { } to) return;
        if (from != to)
        {
            if (!dragged) return;
            Dropped?.Invoke(from, to);
            Select(to.X, to.Y);
        }
        else if (!dragged) Clicked?.Invoke(Below(to.X, to.Y));
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        (_pressed, _dragging) = (null, false);
        InvalidateVisual();
    }
}
