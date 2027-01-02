using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>
/// Block mode of the macro editor: the steps as boxes that are joined with lines. The places come from <see cref="MacroMap"/>.
/// It is drawn as one picture and only where it is in sight, because a recording can have thousands of steps.
/// The area has no edges: the view and the boxes can be moved to every side without an end.
/// </summary>
sealed class BlockView : Panel
{
    const double Dot = 18, Shake = 6, Edge = 30, Smallest = 0.25, Biggest = 2;

    static readonly Color Blue = Color.Parse("#1E88E5"), Green = Color.Parse("#43A047"), Red = Color.Parse("#E53935");

    sealed class Board(BlockView view) : Control
    {
        public override void Render(DrawingContext dc) => view.Draw(dc);
    }

    readonly Board _board;
    readonly BlockOverview _overview;
    internal BlockOverview Overview => _overview;
    readonly TextBlock _percent = new() { MinWidth = 44, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly DispatcherTimer _along = new() { Interval = TimeSpan.FromMilliseconds(20) };
    readonly HashSet<int> _picked = [];
    IReadOnlyList<MacroStep> _steps = [];
    IReadOnlyList<int>? _start;
    /// <summary>The steps that are not played.</summary>
    bool[] _off = [];
    /// <summary>All that goes when a selected IF or REPEAT is deleted or copied.</summary>
    HashSet<int> _with = [];
    int _marked = -2, _playing = -2;
    double _zoom = 1;

    enum Doing { Nothing, Pressing, Moving, Joining, Painting, Panning }
    Doing _doing;
    int _at = -2;
    BlockPort? _port;
    bool _only;
    /// <summary>The right button has moved the view, so no menu opens when it is let go.</summary>
    bool _panned;
    /// <summary>Where the place 0, 0 of the map is in the view. Moving the view changes only this.</summary>
    Vector _origin;
    Point _from, _now, _inView;
    Vector _before;
    Point _grip;
    HashSet<int> _kept = [];
    Dictionary<int, (int X, int Y)> _places = [];

    public MacroMap Map { get; private set; } = new([]);
    public double Zoom => _zoom;

    /// <summary>The selected steps in order, without the Start box.</summary>
    public List<int> Selected => [.. _picked.Where(i => i >= 0).Order()];

    public event Action? SelectionChanged;
    /// <summary>A double click on a box.</summary>
    public event Action<int>? Opened;
    /// <summary>A click on the dot that a line leaves from.</summary>
    public event Action<int, BlockPort>? PortPressed;
    /// <summary>A line was drawn from a dot to another box.</summary>
    public event Action<int, BlockPort, int>? Joined;
    /// <summary>Boxes were dragged to new places.</summary>
    public event Action<IReadOnlyDictionary<int, (int X, int Y)>>? Moved;
    public event Action? ArrangePressed;
    /// <summary>A right click on a box, or on the empty area with the place there (-2). The place is null when a key asked for the menu.</summary>
    public event Action<int, (int X, int Y)?>? MenuAsked;

    /// <summary>Tells whether the mouse has dragged boxes over another list, which then shows them. Null ends that.</summary>
    public Func<PointerEventArgs?, bool>? Away;
    /// <summary>What to do when the boxes are let go there.</summary>
    public Func<Action?>? LeftTo;
    bool _away;
    /// <summary>Boxes of another list that are over this one: the mouse, and how far from it each box is.</summary>
    (Point At, IReadOnlyList<(int Step, Vector By)> Boxes)? _guests;

    /// <summary>The dragged boxes, with those inside a dragged IF or REPEAT, from where the mouse took hold of them.</summary>
    public IReadOnlyList<(int Step, Vector By)> Carried => [.. _places.Where(p => p.Key >= 0 && _with.Contains(p.Key)).Select(p => (p.Key, new Vector(p.Value.X - _from.X, p.Value.Y - _from.Y)))];

    public void Visit(PointerEventArgs? e, IReadOnlyList<(int Step, Vector By)> boxes)
    {
        if (e == null && _guests == null) return;
        _guests = e == null ? null : (OnMap(e), boxes);
        _board.InvalidateVisual();
    }

    /// <summary>Where the boxes of another list land: on a box after it, and on the empty area last, in the places where they are seen.</summary>
    public (int Before, IReadOnlyDictionary<int, (int X, int Y)>? Places)? Landing => _guests is not var (at, boxes) || boxes.Count == 0 ? null
        : TargetAt(at) is > -2 and var box ? (box + 1, null) : (_steps.Count, boxes.ToDictionary(b => b.Step, b => MacroMap.Snap(at.X + b.By.X, at.Y + b.By.Y)));

    public BlockView()
    {
        _board = new(this) { Focusable = true, ClipToBounds = true, FocusAdorner = null };
        Avalonia.Automation.AutomationProperties.SetName(_board, "Blocks");
        Button Small(string text, string tip, Action act)
        {
            var b = Ui.Button(text, act, tip);
            (b.MinWidth, b.HorizontalContentAlignment, b.Focusable) = (34, HorizontalAlignment.Center, false);
            Avalonia.Automation.AutomationProperties.SetName(b, tip);
            return b;
        }
        var all = Small("", "Show all boxes (Home)", ShowAll);
        all.Content = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(ClipTools.ZoomAll), Width = 13, Height = 13, Stretch = Stretch.Uniform, Stroke = Ui.Ink, StrokeThickness = 1.6 };
        all.VerticalAlignment = VerticalAlignment.Stretch;
        var tools = Ui.Row(Small("Arrange", "Puts all boxes back in order", () => ArrangePressed?.Invoke()), all, Small("−", "Smaller (the wheel)", () => ZoomBy(1 / 1.25)), _percent, Small("+", "Bigger (the wheel)", () => ZoomBy(1.25)));
        _overview = new(() => (Map, _steps, Seen), p => MoveView(new Point(_board.Bounds.Width / 2, _board.Bounds.Height / 2) - PlaceOf(p.X, p.Y))) { IsVisible = false };
        Children.Add(_board);
        Children.Add(_overview);
        Children.Add(new Border
        {
            Child = tools, Background = Ui.Panel, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(6), Margin = new Thickness(0, 10, 10, 0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top
        });
        _board.PointerWheelChanged += Wheel;
        _board.KeyDown += Keys;
        _board.SizeChanged += (_, e) =>
        {
            // What is in the middle stays there when the window changes its size.
            if (!_placed) Center();
            else if (e.PreviousSize is { Width: > 0, Height: > 0 } old && !Busy) MoveView(new(Math.Round((e.NewSize.Width - old.Width) / 2), Math.Round((e.NewSize.Height - old.Height) / 2)));
        };
        ActualThemeVariantChanged += (_, _) => _board.InvalidateVisual();
        _board.PointerPressed += Pressed;
        _board.PointerMoved += (_, e) => Move(e);
        _board.PointerReleased += Released;
        _board.ContextRequested += AskMenu;
        _board.PointerCaptureLost += (_, _) => Cancel();
        _along.Tick += (_, _) => ScrollAlong();
        DetachedFromVisualTree += (_, _) => Cancel();
        ShowZoom();
    }

    public bool HasFocus => _board.IsKeyboardFocusWithin;
    public void TakeFocus() => _board.Focus();
    /// <summary>The mouse holds something.</summary>
    public bool Busy => _doing != Doing.Nothing;

    public void Show(IReadOnlyList<MacroStep> steps, IReadOnlyList<int>? start)
    {
        Cancel();
        bool seen = AnyInSight;
        (_steps, _start, _off) = (steps, start, MacroBlocks.Off(steps));
        Map = new(steps, start);
        _picked.RemoveWhere(i => Map.Find(i) == null);
        CountWith();
        // After Arrange or Undo the boxes can be far away, and nobody would know where.
        if (seen && !AnyInSight) Center();
    }

    public void Select(IEnumerable<int> steps)
    {
        HashSet<int> now = [.. steps.Where(i => Map.Find(i) != null)];
        if (now.SetEquals(_picked)) return;
        _picked.Clear();
        _picked.UnionWith(now);
        CountWith();
        SelectionChanged?.Invoke();
    }

    void CountWith()
    {
        _with = [.. _picked.SelectMany(Map.Whole)];
        _board.InvalidateVisual();
    }

    /// <summary>Every step of the selected boxes, with what is inside a selected IF or REPEAT.</summary>
    public List<int> Whole => [.. _with.Order()];

    /// <summary>The step that a debugged macro does next, or null.</summary>
    public void Mark(int? step)
    {
        int now = step is { } s ? BoxOf(s) : -2;
        if (now == _marked) return;
        _marked = now;
        if (now >= 0) ScrollTo(now);
        _board.InvalidateVisual();
    }

    /// <summary>The step that is played now, or null.</summary>
    public void Play(int? step, bool follow)
    {
        int now = step is { } s ? BoxOf(s) : -2;
        if (now == _playing) return;
        _playing = now;
        if (now >= 0 && follow) ScrollTo(now);
        _board.InvalidateVisual();
    }

    /// <summary>The box of a step. An END REPEAT is shown by its REPEAT.</summary>
    int BoxOf(int step)
    {
        if (step < 0 || step >= _steps.Count) return -2;
        if (Map.Find(step) != null) return step;
        if (Map.Shown(step) is var shown && shown != step) return shown;
        int partner = MacroBlocks.Partners(_steps)[step];
        return _steps[step].Kind == StepKind.EndRepeat && partner >= 0 ? partner : -2;
    }

    public void ScrollTo(int step)
    {
        if (Map.Find(step) is not { } b) return;
        _board.UpdateLayout();
        var (view, room) = (_board.Bounds.Size, 40 * _zoom);
        if (view.Width <= 0 || view.Height <= 0) return;
        if (!_placed) Center();
        // How far the view has to move so that the box and some room around it are in sight.
        double By(double size, double from, double to) => to + room > size ? Math.Min(from - room, to + room - size) : from - room < 0 ? from - room : 0;
        var (from, to) = (PlaceOf(b.X, b.Y), PlaceOf(b.X + MacroMap.Width, b.Y + MacroMap.Height));
        MoveView(-new Vector(By(view.Width, from.X, to.X), By(view.Height, from.Y, to.Y)));
    }

    // --- the view ----------------------------------------------------------------------

    void MoveView(Vector by)
    {
        _origin += by;
        _board.InvalidateVisual();
    }

    /// <summary>The small map is there only when something is out of sight, and never over a small view.</summary>
    void ShowOverview()
    {
        var (seen, view) = (Seen, _board.Bounds.Size);
        bool on = view is { Width: > 480, Height: > 320 } && _steps.Count > 0 && Map.Boxes.Any(b => !seen.Contains(RectOf(b)));
        if (_overview.IsVisible != on) _overview.IsVisible = on;
        if (on) _overview.InvalidateVisual();
    }

    /// <summary>The part of the map that is in the view.</summary>
    Rect Seen => new(ToMap(default), ToMap(new(_board.Bounds.Width, _board.Bounds.Height)));
    bool AnyInSight => Seen is { Width: > 0, Height: > 0 } seen && Map.Boxes.Any(b => seen.Intersects(RectOf(b)));

    /// <summary>All boxes in the view, in their own size at most. Of a very long macro its beginning.</summary>
    public void ShowAll()
    {
        if (Busy) return;
        var (left, top, right, bottom) = Map.Edges;
        var view = _board.Bounds.Size;
        if (view.Width <= 0 || view.Height <= 0) return;
        _zoom = Math.Clamp(Math.Min((view.Width - 2 * Beside) / (right - left), (view.Height - Over - Beside) / (bottom - top)), Smallest, 1);
        ShowZoom();
        Center();
    }

    /// <summary>Empty room around the boxes in the middle. Above them are the buttons.</summary>
    const double Beside = 30, Over = 70;
    /// <summary>The boxes have been put in the middle once. After that the view moves only when something moves it.</summary>
    bool _placed;

    /// <summary>The boxes go to the middle of the view. When they do not fit, the Start box is in the middle, at the top.</summary>
    void Center()
    {
        var view = _board.Bounds.Size;
        if (view.Width <= 0 || view.Height <= 0 || Map.Find(MacroMap.Start) is not { } s) return;
        _placed = true;
        var (left, top, right, bottom) = Map.Edges;
        bool wide = (right - left) * _zoom > view.Width - 2 * Beside + 1, tall = (bottom - top) * _zoom > view.Height - Over - Beside + 1;
        double x = wide ? s.X + MacroMap.Width / 2.0 : (left + right) / 2.0;
        double y = tall ? Over - s.Y * _zoom : Math.Max(Over - top * _zoom, view.Height / 2 - (top + bottom) / 2.0 * _zoom);
        // Whole pixels, so that the lines are sharp.
        _origin = new Vector(Math.Round(view.Width / 2 - x * _zoom), Math.Round(y));
        _board.InvalidateVisual();
    }

    /// <summary>Where a place of the map is in the view.</summary>
    public Point PlaceOf(double x, double y) => new Point(x, y) * _zoom + _origin;
    Point ToMap(Point p) => (p - _origin) / _zoom;
    Point OnMap(PointerEventArgs e) => ToMap(e.GetPosition(_board));

    void ShowZoom() => _percent.Text = $"{Math.Round(_zoom * 100)} %";

    public void ZoomBy(double by) => ZoomBy(by, new Point(_board.Bounds.Width / 2, _board.Bounds.Height / 2));

    /// <param name="around">This place of the view stays where it is.</param>
    void ZoomBy(double by, Point around)
    {
        double next = Math.Clamp(_zoom * by, Smallest, Biggest);
        if (Math.Abs(next - 1) < 0.02) next = 1;
        if (next == _zoom || Busy) return;
        var place = ToMap(around);
        _zoom = next;
        ShowZoom();
        MoveView(around - PlaceOf(place.X, place.Y));
    }

    void Wheel(object? sender, PointerWheelEventArgs e)
    {
        e.Handled = true;
        // With Shift, and with a wheel that turns sideways, the view moves sideways.
        double sideways = e.KeyModifiers.HasFlag(KeyModifiers.Shift) && e.Delta.X == 0 ? e.Delta.Y : e.Delta.X;
        if (sideways != 0)
        {
            if (!Busy) MoveView(new(sideways * 50, 0));
        }
        else if (e.Delta.Y != 0) ZoomBy(Math.Pow(1.12, e.Delta.Y), e.GetPosition(_board));
    }

    void Keys(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || Busy) return;
        switch (e.Key)
        {
            case Key.Home: ShowAll(); break;
            case Key.PageDown: MoveView(new(0, -_board.Bounds.Height * 0.8)); break;
            case Key.PageUp: MoveView(new(0, _board.Bounds.Height * 0.8)); break;
            default: return;
        }
        e.Handled = true;
    }

    // --- the mouse ---------------------------------------------------------------------

    static Rect RectOf(BlockBox b) => new(b.X, b.Y, MacroMap.Width, MacroMap.Height);
    static Point PortOf(BlockBox b, BlockPort port) => MacroMap.PortAt(b, port) is var (x, y) ? new(x, y) : default;

    int BoxAt(Point p) => Map.Boxes.Where(b => RectOf(b).Contains(p)).Select(b => (int?)b.Step).LastOrDefault() ?? -2;

    /// <summary>A line can be dropped on the IN dot too, which reaches over the top of the box.</summary>
    int TargetAt(Point p) => BoxAt(p) is > -2 and var at ? at : Map.Boxes.Where(b => Near(new(b.X + MacroMap.Width / 2.0, b.Y), p)).Select(b => (int?)b.Step).LastOrDefault() ?? -2;

    (int Step, BlockPort Port)? PortUnder(Point p)
    {
        foreach (var b in Map.Boxes)
            if (RectOf(b).Inflate(Dot).Contains(p))
                foreach (var port in Map.Ports(b.Step))
                    if (Near(PortOf(b, port), p)) return (b.Step, port);
        return null;
    }

    static bool Near(Point a, Point b) => Point.Distance(a, b) <= Dot + 1;

    void Pressed(object? sender, PointerPressedEventArgs e)
    {
        if (Busy) return;
        _board.Focus();
        var about = e.GetCurrentPoint(_board).Properties;
        _from = _now = OnMap(e);
        _inView = e.GetPosition(_board);
        _panned = false;
        if (about.IsMiddleButtonPressed || about.IsRightButtonPressed)
        {
            (_doing, _before, _grip) = (Doing.Panning, _origin, _inView);
            e.Pointer.Capture(_board);
            e.Handled = true;
            return;
        }
        var port = PortUnder(_from);
        int at = port?.Step ?? BoxAt(_from);
        if (!about.IsLeftButtonPressed) return;
        e.Handled = true;
        bool add = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (port == null && at >= 0 && e.ClickCount == 2 && !add)
        {
            Select([at]);
            // After this click is over, so that the window does not open in the middle of it.
            Dispatcher.UIThread.Post(() => Opened?.Invoke(at));
            return;
        }
        (_at, _port, _doing, _only) = (at, port?.Port, Doing.Pressing, false);
        _kept = add ? [.. _picked] : [];
        if (port == null && at > -2)
        {
            if (add) Select(_picked.Contains(at) ? _picked.Where(i => i != at) : _picked.Append(at));
            // Pressing one of many may start dragging them all, so the others are let go only on release.
            else if (_picked.Contains(at)) _only = true;
            else Select([at]);
        }
        else if (at == -2 && !add) Select([]);
        e.Pointer.Capture(_board);
    }

    void Move(PointerEventArgs e)
    {
        _inView = e.GetPosition(_board);
        if (_doing == Doing.Nothing)
        {
            var p = OnMap(e);
            _board.Cursor = PortUnder(p) != null ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
            return;
        }
        e.Handled = true;
        if (_doing == Doing.Panning)
        {
            var by = _inView - _grip;
            // A hand that shakes a little during a right click still gets the menu.
            if (!_panned && Math.Abs(by.X) < Shake && Math.Abs(by.Y) < Shake) return;
            if (!_panned) _board.Cursor = new Cursor(StandardCursorType.SizeAll);
            _panned = true;
            MoveView(_before + by - _origin);
            return;
        }
        Follow(OnMap(e));
        if (_doing != Doing.Moving) return;
        _away = Away?.Invoke(e) == true;
        // They are seen in the other list now.
        if (_away) Map = new(_steps, _start);
    }

    void Follow(Point to)
    {
        _now = to;
        if (_doing == Doing.Pressing)
        {
            // A hand that shakes a little during a click is not dragging.
            if (Math.Abs(_now.X - _from.X) * _zoom < Shake && Math.Abs(_now.Y - _from.Y) * _zoom < Shake) return;
            _doing = _port != null ? Doing.Joining : _at > -2 && _picked.Contains(_at) ? Doing.Moving : _at > -2 ? Doing.Nothing : Doing.Painting;
            if (_doing == Doing.Nothing) return;
            _places = Map.Boxes.ToDictionary(b => b.Step, b => (b.X, b.Y));
            _along.Start();
        }
        if (_doing == Doing.Moving)
        {
            // The others stand still until the boxes are let go.
            Map = new(_steps, _start, Dragged(true));
        }
        else if (_doing == Doing.Painting)
        {
            var box = new Rect(_from, _now).Normalize();
            Select(Map.Boxes.Where(b => box.Intersects(RectOf(b))).Select(b => b.Step).Union(_kept));
        }
        _board.InvalidateVisual();
    }

    Dictionary<int, (int X, int Y)> Dragged(bool all)
    {
        var by = _now - _from;
        var now = _places.Where(p => _picked.Contains(p.Key)).ToDictionary(p => p.Key, p => MacroMap.Snap(p.Value.X + by.X, p.Value.Y + by.Y));
        if (all) foreach (var (step, place) in _places) now.TryAdd(step, place);
        return now;
    }

    void Released(object? sender, PointerReleasedEventArgs e)
    {
        var (doing, at, port, only) = (_doing, _at, _port, _only);
        if (doing == Doing.Nothing) return;
        e.Handled = true;
        var places = doing == Doing.Moving ? Dragged(false).Where(p => p.Value != _places[p.Key]).ToDictionary() : [];
        int target = doing == Doing.Joining ? TargetAt(_now) : -2;
        bool away = _away;
        var leave = away ? LeftTo?.Invoke() : null;
        Cancel();
        e.Pointer.Capture(null);
        if (away) leave?.Invoke();
        else if (doing == Doing.Pressing && port is { } pressed) PortPressed?.Invoke(at, pressed);
        else if (doing == Doing.Pressing && only) Select([at]);
        else if (doing == Doing.Joining && target > -2 && target != at) Joined?.Invoke(at, port!.Value, target);
        else if (places.Count > 0) Moved?.Invoke(places);
    }

    void AskMenu(object? sender, ContextRequestedEventArgs e)
    {
        e.Handled = true;
        if (!e.TryGetPosition(_board, out var at))
        {
            MenuAsked?.Invoke(_picked.Count > 0 ? _picked.Max() : -2, null);
            return;
        }
        if (_panned) return;
        Cancel();
        var p = ToMap(at);
        int box = PortUnder(p)?.Step ?? BoxAt(p);
        // The menu is for the box under the mouse.
        if (box > -2 && !_picked.Contains(box)) Select([box]);
        MenuAsked?.Invoke(box, MacroMap.Snap(p.X - MacroMap.Width / 2.0, p.Y - MacroMap.Height / 2.0));
    }

    /// <summary>Lets go of what the mouse holds, and everything is as before.</summary>
    public void Cancel()
    {
        if (_doing == Doing.Nothing) return;
        bool moving = _doing == Doing.Moving;
        _doing = Doing.Nothing;
        _along.Stop();
        _board.Cursor = Cursor.Default;
        if (moving) Map = new(_steps, _start);
        if (_away) Away?.Invoke(null);
        _away = false;
        _board.InvalidateVisual();
    }

    /// <summary>Near an edge of the view it moves along.</summary>
    void ScrollAlong()
    {
        if (_away) return;
        static double By(double at, double size) => Math.Clamp((at < Edge ? at - Edge : Math.Max(0, at - (size - Edge))) / 2, -16, 16);
        var by = new Vector(By(_inView.X, _board.Bounds.Width), By(_inView.Y, _board.Bounds.Height));
        if (by == default) return;
        MoveView(-by);
        Follow(_now + by / _zoom);
    }

    // --- the picture -------------------------------------------------------------------

    static (string Text, Color Color) Look(BlockPort port) => port switch
    {
        BlockPort.Yes => ("YES", Green), BlockPort.No => ("NO", Red), BlockPort.Round => ("LOOP", Green), BlockPort.Done => ("DONE", Blue), BlockPort.Jump => ("GO", Blue), BlockPort.Fail => ("FAIL", Red), _ => ("OK", Blue)
    };

    static readonly Dictionary<Color, (IBrush Fill, IPen Line, IPen Dashed)> Inks = new[] { Blue, Green, Red }.ToDictionary(c => c, c =>
    {
        var line = new SolidColorBrush(c, 0.8).ToImmutable();
        return ((IBrush)new SolidColorBrush(c).ToImmutable(), (IPen)new Pen(line, 2.5).ToImmutable(), (IPen)new Pen(line, 2.5, new DashStyle([3, 2], 0)).ToImmutable());
    });

    FormattedText Write(string text, double size, IBrush brush, double width = 0, int lines = 1, FontWeight weight = FontWeight.Normal)
    {
        var t = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(TextElement.GetFontFamily(this), FontStyle.Normal, weight), size, brush);
        if (width > 0) (t.MaxTextWidth, t.MaxLineCount, t.Trimming, t.TextAlignment) = (width, lines, TextTrimming.CharacterEllipsis, TextAlignment.Center);
        return t;
    }

    void Draw(DrawingContext dc)
    {
        // After this picture, because nothing may be changed in the middle of it.
        Dispatcher.UIThread.Post(ShowOverview);
        // Also the empty parts take the mouse.
        dc.FillRectangle(Brushes.Transparent, new Rect(_board.Bounds.Size));
        var seen = Seen;
        using var _ = dc.PushTransform(Matrix.CreateScale(_zoom, _zoom) * Matrix.CreateTranslation(_origin));
        // The dots are wherever the view is. When it is small there are fewer of them.
        double gap = _zoom < 0.5 ? 80 : 40, dot = Math.Max(2, 1.2 / _zoom);
        for (double x = Math.Floor(seen.X / gap) * gap; x < seen.Right + dot; x += gap)
            for (double y = Math.Floor(seen.Y / gap) * gap; y < seen.Bottom + dot; y += gap) dc.FillRectangle(Ui.Edge, new Rect(x - dot / 2, y - dot / 2, dot, dot));

        foreach (var g in Map.Groups) DrawGroup(dc, g.Start, g.End);
        foreach (var l in Map.Lines) DrawLine(dc, l, seen);
        foreach (var b in Map.Boxes) if (seen.Intersects(RectOf(b).Inflate(Dot))) DrawBox(dc, b);
        // On top, because a dot can reach over the next box.
        HashSet<int> entered = [.. Map.Lines.Where(l => !l.Back).Select(l => l.To)];
        foreach (var b in Map.Boxes)
        {
            if (!seen.Intersects(RectOf(b).Inflate(Dot))) continue;
            if (b.Step >= 0) DrawDot(dc, new(b.X + MacroMap.Width / 2.0, b.Y), "IN", Blue, entered.Contains(b.Step) ? 1 : 0.4);
            foreach (var port in Map.Ports(b.Step)) DrawDot(dc, PortOf(b, port), Look(port).Text, Look(port).Color);
        }
        if (_steps.Count == 0 && Map.Find(MacroMap.Start) is { } start)
            dc.DrawText(Write("No steps yet. Press RECORD, click OK to choose a step, or add steps from the pictures on the left.", 14, Ui.Muted), new Point(start.X, start.Y + MacroMap.Height + 40));
        if (_doing == Doing.Joining && _port is { } from && Map.Find(_at) is { } source)
        {
            var (_, color) = Look(from);
            dc.DrawLine(Inks[color].Line, PortOf(source, from), _now);
            dc.DrawEllipse(Inks[color].Fill, null, _now, 5, 5);
            if (TargetAt(_now) is > -2 and var t && t != _at && Map.Find(t) is { } target) dc.DrawRectangle(null, new Pen(Inks[color].Fill, 3), new RoundedRect(RectOf(target), 10));
        }
        if (_guests is var (mouse, guests))
        {
            var edge = new Pen(Ui.Accent, 3);
            if (TargetAt(mouse) is > -2 and var under && Map.Find(under) is { } on) dc.DrawRectangle(null, edge, new RoundedRect(RectOf(on), 10));
            else foreach (var (_, by) in guests) dc.DrawRectangle(new SolidColorBrush(Blue, 0.2), edge, new RoundedRect(new Rect(mouse + by, new Size(MacroMap.Width, MacroMap.Height)), 10));
        }
        if (_doing == Doing.Painting) dc.DrawRectangle(new SolidColorBrush(Blue, 0.2), new Pen(Inks[Blue].Fill, 1), new Rect(_from, _now).Normalize());
    }

    /// <summary>A frame in the color of the group around its boxes.</summary>
    void DrawGroup(DrawingContext dc, int start, int end)
    {
        var inside = Enumerable.Range(start, end - start + 1).Select(i => Map.Find(i)).OfType<BlockBox>().Select(RectOf).ToList();
        // A closed one is only its own box.
        if (inside.Count < 2) return;
        var g = StepCatalog.GroupOf(_steps[start]);
        dc.DrawRectangle(g.Tint, new Pen(g.Brush, 1.5), new RoundedRect(inside.Aggregate((a, b) => a.Union(b)).Inflate(14), 14));
    }

    void DrawLine(DrawingContext dc, BlockLine l, Rect seen)
    {
        var all = l.Points;
        double left = all.Min(p => p.X), top = all.Min(p => p.Y);
        if (!seen.Inflate(10).Intersects(new Rect(left, top, all.Max(p => p.X) - left + 1, all.Max(p => p.Y) - top + 1))) return;
        var ink = Inks[Look(l.Port).Color];
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(new(all[0].X, all[0].Y), false);
            for (int i = 1; i < all.Count - 1; i++)
            {
                // Round corners, smaller where the line is short.
                Point a = new(all[i - 1].X, all[i - 1].Y), b = new(all[i].X, all[i].Y), c = new(all[i + 1].X, all[i + 1].Y);
                double before = Point.Distance(a, b), after = Point.Distance(b, c), r = Math.Min(12, Math.Min(before, after) / 2);
                if (r <= 0) continue;
                g.LineTo(b + (a - b) * (r / before));
                g.QuadraticBezierTo(b, b + (c - b) * (r / after));
            }
            g.LineTo(new(all[^1].X, all[^1].Y));
            g.EndFigure(false);
        }
        dc.DrawGeometry(null, l.Port is BlockPort.Jump or BlockPort.Fail ? ink.Dashed : ink.Line, shape);
        if (!l.Back) return;
        var arrow = new StreamGeometry();
        using (var g = arrow.Open())
        {
            var (x, y) = all[^1];
            g.BeginFigure(new(x, y), true);
            g.LineTo(new(x - 11, y - 7));
            g.LineTo(new(x - 11, y + 7));
            g.EndFigure(true);
        }
        dc.DrawGeometry(ink.Fill, null, arrow);
    }

    void DrawDot(DrawingContext dc, Point at, string text, Color color, double opacity = 1)
    {
        using var _ = dc.PushOpacity(opacity);
        dc.DrawEllipse(Inks[color].Fill, null, at, Dot, Dot);
        var t = Write(text, text.Length > 3 ? 11 : 12, Brushes.White, weight: FontWeight.SemiBold);
        dc.DrawText(t, new Point(at.X - t.Width / 2, at.Y - t.Height / 2));
    }

    static readonly Geometry StartShape = Geometry.Parse("M7,4 L20,12 L7,20 Z");

    void DrawBox(DrawingContext dc, BlockBox b)
    {
        var box = new RoundedRect(RectOf(b), 10);
        var s = b.Step >= 0 ? _steps[b.Step] : null;
        using var pale = dc.PushOpacity(b.Step >= 0 && b.Step < _off.Length && _off[b.Step] ? 0.45 : 1);
        var group = s != null ? StepCatalog.GroupOf(s) : null;
        dc.DrawRectangle(Ui.Line, null, box);
        if (group != null) dc.DrawRectangle(group.Tint, null, box);
        bool picked = _picked.Contains(b.Step);
        var edge = b.Step == _marked ? new Pen(BigButton.Orange, 3.5) : b.Step == _playing ? new Pen(FolderLooks.Tone(StepRow.Green), 3.5) : picked ? new Pen(Ui.Accent, 3) : _with.Contains(b.Step) ? new Pen(Ui.Accent, 1.5, new DashStyle([3, 2], 0)) : null;
        if (edge != null) dc.DrawRectangle(null, edge, box);
        if (s != null) dc.DrawText(Write($"{b.Step + 1}{(b.Step < _off.Length && _off[b.Step] ? "  off" : "")}", 12, Ui.Muted), new Point(b.X + 9, b.Y + 6));
        if (s?.Breakpoint == true) dc.DrawEllipse(BigButton.Red, null, new Point(b.X + MacroMap.Width - 14, b.Y + 14), 5, 5);
        if (s != null && StepPicture.Of(s) is { } picture)
        {
            double scale = Math.Min(1, Math.Min(56 / picture.Size.Width, 34 / picture.Size.Height));
            dc.DrawImage(picture, new Rect(b.X + 10, b.Y + 22, picture.Size.Width * scale, picture.Size.Height * scale));
        }
        if (s != null && StepWords.Of(s, StepWords.Color) == null && Ui.ColorOf(s.Color ?? "") is { } swatch && s.Kind is not StepKind.Group) dc.DrawRectangle(swatch, new Pen(Ui.Muted, 1), new RoundedRect(new Rect(b.X + 12, b.Y + 26, 20, 20), 4));
        using (dc.PushTransform(Matrix.CreateScale(28 / 24.0, 28 / 24.0) * Matrix.CreateTranslation(b.X + MacroMap.Width / 2.0 - 14, b.Y + 22)))
            dc.DrawGeometry(null, new Pen(group?.Brush ?? BigButton.Orange, 1.8, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), group?.Shape ?? StartShape);
        const int margin = 12;
        var what = Write(s != null ? MacroText.Describe(s).ReplaceLineEndings(" ") : "Start", 13, Ui.Ink, MacroMap.Width - 2 * margin, 2, s?.IsCondition == true || s?.Kind is StepKind.Repeat or StepKind.Label or StepKind.Group ? FontWeight.SemiBold : FontWeight.Normal);
        dc.DrawText(what, new Point(b.X + margin, b.Y + 56));
        // The settings fit only under a short text.
        string details = s == null ? "" : s is { Kind: StepKind.Group, IsFolded: true } && Map.Groups.FirstOrDefault(g => g.Start == b.Step) is { End: > 0 } closed ? $"{closed.End - closed.Start - 1} {(closed.End - closed.Start == 2 ? "step" : "steps")} hidden" : MacroText.Details(s);
        if (what.Height < 24 && details.Length > 0) dc.DrawText(Write(details.ReplaceLineEndings(" "), 11.5, Ui.Muted, MacroMap.Width - 2 * margin), new Point(b.X + margin, b.Y + 56 + what.Height + 1));
    }
}
