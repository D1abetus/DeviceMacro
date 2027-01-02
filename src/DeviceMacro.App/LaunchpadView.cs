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

/// <summary>Draws the pads of one Launchpad page. A pad can be clicked, or dragged onto another one, and a box drawn over several chooses them all.</summary>
public sealed class LaunchpadView : Control, ILivePicture
{
    static readonly IBrush Empty = KeyboardView.Shade("#373C44", "#282C32"), Shadow = Brush("#70000000");
    static readonly IPen DarkEdge = new Pen(Brush("#3A4049"), 1), Chosen = new Pen(Brushes.White, 2.5), Target = new Pen(Brush("#F0A63A"), 2.5);
    static readonly Typeface Face = new("Inter");
    static readonly IPen BoxEdge = new Pen(Brush("#AAFFFFFF"), 1, DashStyle.Dash);
    static readonly IBrush BoxFill = Brush("#22FFFFFF");
    const double DragStart = 8;

    static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color)).ToImmutable();

    readonly Cursor _hand = new(StandardCursorType.Hand);
    readonly Dictionary<(int, int), PadFace> _shown = [];
    (int X, int Y)? _pressed, _over;
    Point _from;
    bool _dragging;
    /// <summary>The box may start here: beside the pads, on a pad with nothing to drag, or anywhere with Ctrl or Shift.</summary>
    bool _mayBox, _adding;
    /// <summary>The other corner of the box, while one is drawn.</summary>
    Point? _boxTo;
    HashSet<(int X, int Y)> _group = [];

    public event Action<string?, Rect>? Hovered;
    public ButtonLife? Life
    {
        get;
        set
        {
            field = value;
            if (value != null) value.Changed += InvalidateVisual;
        }
    }
    /// <summary>The id of a place in the settings, which has the open page too.</summary>
    public Func<int, int, string> IdOf { get; set; } = (x, y) => $"{x},{y}";
    (int X, int Y)? _hovered;
    public Func<int, int, PadFace> FaceOf { get; set; } = (_, _) => default;
    public (int X, int Y) Selected { get; private set; } = (0, 1);
    /// <summary>All chosen pads. The selected one is always among them.</summary>
    public IReadOnlyList<(int X, int Y)> Group => _group.Count > 1 ? [.. PadPlace.All.Where(_group.Contains)] : [Selected];
    /// <summary>When set, pads are drawn on instead of chosen. Gets each pad that the mouse goes over while pressed, and whether the line begins there. The right button erases.</summary>
    public Action<int, int, bool>? Painted { get; set; }
    (int X, int Y)? _painting;
    public event Action? SelectionChanged;
    /// <summary>A pad was clicked, also when it was chosen already. Carries the point below it.</summary>
    public event Action<Point>? Clicked;
    public event Action<(int X, int Y), (int X, int Y)>? Dropped;
    /// <summary>The right mouse button was pressed on a chosen pad. Carries the place of the mouse.</summary>
    public event Action<Point>? MenuAsked;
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
        if ((x, y) == Selected && _group.Count == 0) return;
        Selected = (x, y);
        _group.Clear();
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    /// <summary>Chooses these pads, or keeps the choice when there are none.</summary>
    public void SelectMany(IEnumerable<(int X, int Y)> pads)
    {
        var all = pads.ToHashSet();
        if (all.Count == 0) return;
        if (!all.Contains(Selected)) Selected = PadPlace.All.First(all.Contains);
        _group = all.Count > 1 ? all : [];
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    /// <summary>The pads that the box touches, with the ones chosen before when Ctrl or Shift is down.</summary>
    IEnumerable<(int X, int Y)> Boxed(Point to)
    {
        var box = new Rect(_from, to).Normalize();
        var touched = PadPlace.All.Where(p => Area(p.X, p.Y).Intersects(box));
        return _adding ? Group.Union(touched) : touched;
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
        KeyboardView.DrawDarkBase(dc, new Rect(Bounds.Size));
        var chosen = Painted != null ? [] : (_boxTo is { } to ? Boxed(to) : Group).ToHashSet();
        foreach (var (x, y) in PadPlace.All)
        {
            var face = _shown.GetValueOrDefault((x, y));
            var area = Area(x, y);
            double radius = new PadPlace("", x, y).IsRound ? area.Width / 2 : 7;
            var light = Color.FromRgb(face.Light.R, face.Light.G, face.Light.B);
            bool lit = face.Light != Rgb.Black;
            // Grey means that the pad does nothing. Its light then shows as an edge.
            var fill = face.HasAction ? new SolidColorBrush(light) : Empty;
            string id = IdOf(x, y);
            dc.DrawRectangle(Shadow, null, area.Translate(new(0, 2.5)), radius, radius);
            if (Life?.Runs(id) == true) SortLook.Glow(dc, area, radius, ButtonLife.Green, 1);
            dc.DrawRectangle(fill, face.HasAction && Math.Max(light.R, Math.Max(light.G, light.B)) < 40 ? DarkEdge : null, area, radius, radius);
            if (!face.HasAction && lit) dc.DrawRectangle(null, new Pen(new SolidColorBrush(light), 3), area.Deflate(1.5), radius - 1.5, radius - 1.5);
            if (chosen.Contains((x, y))) dc.DrawRectangle(null, Chosen, area.Inflate(2), radius + 2, radius + 2);
            if (_dragging && _over == (x, y) && _over != _pressed || _soundOver == (x, y)) dc.DrawRectangle(null, Target, area.Inflate(2), radius + 2, radius + 2);
            DrawText(dc, face, light, area);
            Life?.LookOf(id)?.DrawBadge(dc, area);
            if (Life?.Flash(id) is > 0 and var flash) dc.DrawRectangle(new SolidColorBrush(Colors.White, flash * 0.6), null, area, radius, radius);
        }
        if (_boxTo is { } corner) dc.DrawRectangle(BoxFill, BoxEdge, new Rect(_from, corner).Normalize());
    }

    static void DrawText(DrawingContext dc, PadFace face, Color light, Rect area)
    {
        if (string.IsNullOrEmpty(face.Text)) return;
        bool bright = face.HasAction && 0.3 * light.R + 0.59 * light.G + 0.11 * light.B > 120;
        var text = new FormattedText(face.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 11, bright ? Brushes.Black : Brushes.White)
        {
            MaxTextWidth = Math.Max(1, area.Width - 6), MaxLineCount = 3, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center
        };
        dc.DrawText(text, new(area.X + 3, area.Center.Y - text.Height / 2));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var buttons = e.GetCurrentPoint(this).Properties;
        if (Painted != null)
        {
            if (Hit(_from = e.GetPosition(this)) is { } start && (buttons.IsLeftButtonPressed || buttons.IsRightButtonPressed))
            {
                Erasing = buttons.IsRightButtonPressed;
                _painting = start;
                Painted(start.X, start.Y, true);
            }
            return;
        }
        // A pad outside the chosen ones is chosen first, and among them all of them stay.
        if (buttons.IsRightButtonPressed && !buttons.IsLeftButtonPressed && Hit(e.GetPosition(this)) is { } asked && !Group.Contains(asked)) Select(asked.X, asked.Y);
        if (!buttons.IsLeftButtonPressed) return;
        _from = e.GetPosition(this);
        _pressed = Hit(_from);
        (_dragging, _boxTo) = (false, null);
        _adding = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift)) != 0;
        _mayBox = _adding || _pressed is not { } p || !_shown.GetValueOrDefault(p).Used;
        if (_pressed is var (x, y) && !_adding) Select(x, y);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var at = e.GetPosition(this);
        var over = Hit(at);
        if (Painted != null)
        {
            if (_painting != null)
            {
                // A quick mouse jumps over pads.
                double way = Point.Distance(_from, at);
                for (double d = 0; d <= way; d += Math.Max(2, Cell / 4))
                    if (Hit(_from + (at - _from) * (way == 0 ? 0 : d / way)) is { } on && on != _painting)
                    {
                        _painting = on;
                        Painted(on.X, on.Y, false);
                    }
                _from = at;
            }
            Cursor = over == null ? Cursor.Default : _hand;
            return;
        }
        Hover(_pressed == null && !_mayBox ? over : null);
        if (_mayBox)
        {
            if (_boxTo == null && Point.Distance(at, _from) <= DragStart) return;
            _boxTo = at;
            InvalidateVisual();
            return;
        }
        if (_pressed is { } p && !_dragging && Point.Distance(at, _from) > DragStart && _shown.GetValueOrDefault(p).Used) _dragging = true;
        if (over == _over) return;
        _over = over;
        Cursor = over == null ? Cursor.Default : _hand;
        if (_dragging) InvalidateVisual();
    }

    /// <summary>The line that is drawn now is drawn with the right button.</summary>
    public bool Erasing { get; private set; }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (Painted != null)
        {
            _painting = null;
            return;
        }
        if (e.InitialPressMouseButton == Avalonia.Input.MouseButton.Right)
        {
            if (_pressed == null && !_mayBox && Hit(e.GetPosition(this)) is { } on && Group.Contains(on)) MenuAsked?.Invoke(e.GetPosition(this));
            return;
        }
        if (_boxTo is { } corner)
        {
            var boxed = Boxed(corner).ToList();
            Forget();
            SelectMany(boxed);
            return;
        }
        _mayBox = false;
        if (_pressed is not { } from) return;
        if (_adding)
        {
            Forget();
            if (Hit(e.GetPosition(this)) == from) SelectMany(Group.Contains(from) ? Group.Where(p => p != from) : Group.Append(from));
            return;
        }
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

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => Forget();

    void Forget()
    {
        _painting = null;
        (_pressed, _dragging, _mayBox, _adding, _boxTo) = (null, false, false, false, null);
        InvalidateVisual();
    }

    void Hover((int X, int Y)? over)
    {
        if (over == _hovered) return;
        _hovered = over;
        Hovered?.Invoke(over is var (x, y) ? IdOf(x, y) : null, over is var (a, b) ? Area(a, b) : default);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Hover(null);
    }
}
