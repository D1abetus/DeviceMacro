using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace DeviceMacro.App.Videos;

/// <summary>The timeline: the main row in the middle, layers above it and sounds below it. Its background is dark in every theme, like that of sounds.</summary>
public sealed class TimelineView : Control
{
    const double Ruler = 24, Gap = 4, MainHigh = 66, LayerHigh = 34, SoundHigh = 40, Side = 14, EdgeGrip = 8, Sticky = 9, JoinSize = 9;
    static readonly IBrush Back = Of("#111316"), RulerBack = Of("#191C21"), RowBack = Of("#171A1F"), Video = Of("#1E4A63"), Picture = Of("#3F3A6E"), Letters = Of("#7A4B1E"), Sound = Of("#1D4D36"), Plain = Of("#4A4F57"), Gone = Of("#6B2730"),
        Wave = Of("#3CCB7F"), NameBack = Of("#A0101316"), Shade = Of("#80000000"), Accent = Of("#3D9BE9"), Place = Of("#FFB454"), JoinOn = Of("#F2C94C");
    static readonly IPen Chosen = new Pen(Of("#FFFFFF"), 2), Line = new Pen(Of("#282C32")), Head = new Pen(Of("#FF5F56"), 2), Drop = new Pen(Place, 3), FadeLine = new Pen(Of("#FFFFFF"), 1.3), Stick = new Pen(Place, 1, new DashStyle([4, 3], 0));
    static IBrush Of(string color) => new SolidColorBrush(Color.Parse(color)).ToImmutable();

    enum Hold { None, Line, Move, Start, End, View }

    VideoDoc _doc = new();
    /// <summary>What shows while something is dragged.</summary>
    VideoDoc? _live;
    readonly HashSet<string> _chosen = [];
    long _time;
    double _down;
    Hold _hold;
    string _held = "";
    Point _from, _at;
    bool _moved;
    long _heldStart;
    double _firstAtPress, _downAtPress;
    long? _stuck;
    (double X, double Top, double Bottom)? _dropLine;
    bool _shownAll;

    public SoundShelf? Shelf { get; set; }
    public VideoThumbs? Thumbs { get; set; }
    /// <summary>Moved ends stick to the ends of others and to the line.</summary>
    public bool Snaps { get; set; } = true;
    /// <summary>Texts and sounds go along when the clip under them moves.</summary>
    public bool Together { get; set; } = true;

    /// <summary>The time at the left edge, and how much shows.</summary>
    public long First { get; private set; }
    public long Shown { get; private set; } = 30 * VideoDoc.Second;
    public VideoDoc Doc => _live ?? _doc;
    public IReadOnlyCollection<string> Chosen_ => _chosen;
    public bool Dragging => _hold is Hold.Move or Hold.Start or Hold.End && _moved;

    public event Action<long>? Sought;
    public event Action? SelectionChanged;
    /// <summary>An edit is ready, and its name for Undo.</summary>
    public event Action<VideoDoc, string>? Edited;
    /// <summary>What the preview could show during a drag.</summary>
    public event Action<VideoDoc, long>? Previewed;
    /// <summary>A clip was clicked with the right button, or nothing was.</summary>
    public event Action<string?>? MenuAsked;
    public event Action<string>? Opened;
    /// <summary>The sign between two clips of the main row was clicked. It is the later one of them.</summary>
    public event Action<string, Rect>? JoinAsked;
    public event Action? ViewChanged;

    public TimelineView()
    {
        (ClipToBounds, Focusable, FocusAdorner, MinHeight) = (true, true, null, 150);
    }

    /// <param name="chosen">Null keeps what is chosen, apart from what is gone.</param>
    public void Show(VideoDoc d, IEnumerable<string>? chosen = null)
    {
        (_doc, _live, _stuck, _dropLine) = (d, null, null, null);
        // A drag can't go on in something else.
        if (_hold is Hold.Move or Hold.Start or Hold.End) _hold = Hold.None;
        if (chosen != null)
        {
            _chosen.Clear();
            _chosen.UnionWith(chosen);
        }
        _chosen.IntersectWith(d.All.Select(c => c.Id));
        KeepDown();
        InvalidateVisual();
    }

    public void Choose(params IEnumerable<string> ids)
    {
        _chosen.Clear();
        _chosen.UnionWith(ids);
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    /// <summary>The line that shows the moment.</summary>
    public long Time
    {
        get => _time;
        set
        {
            _time = value;
            InvalidateVisual();
        }
    }

    /// <summary>Turns the page when the line goes out of sight while it plays.</summary>
    public void Follow()
    {
        if (_hold != Hold.None) return;
        if (_time > First + Shown * 0.97 || _time < First) Look(_time - Shown / 20, Shown);
    }

    // --- places ------------------------------------------------------------------------

    double Wide => Math.Max(1, Bounds.Width - 2 * Side);
    public double XOf(long time) => Side + (double)(time - First) / Shown * Wide;
    public long TimeAt(double x) => First + (long)((x - Side) / Wide * Shown);

    public void Look(long first, long shown)
    {
        long all = Math.Max(Doc.Length, 10 * VideoDoc.Second);
        Shown = Math.Clamp(shown, VideoDoc.Second / 2, Math.Max(all * 2, 60 * VideoDoc.Second));
        First = Math.Clamp(first, 0, Math.Max(0, (long)(all * 1.15) - Shown / 2));
        _shownAll = false;
        InvalidateVisual();
        ViewChanged?.Invoke();
    }

    public void ShowAll()
    {
        Look(0, (long)(Math.Max(Doc.Length, 5 * VideoDoc.Second) * 1.08));
        _shownAll = true;
    }

    /// <summary>After new clips have come, when everything was in sight before.</summary>
    public void GrowView() { if (_shownAll || Doc.Length > First + Shown && First == 0) ShowAll(); }

    /// <param name="by">2 shows twice as much.</param>
    /// <param name="at">This time stays in its place. Null is the line, or the middle when the line is out of sight.</param>
    public void Zoom(double by, long? at = null)
    {
        long stays = at ?? (_time >= First && _time <= First + Shown ? _time : First + Shown / 2);
        double part = (double)(stays - First) / Shown;
        long shown = (long)(Shown * by);
        Look(0, shown);
        Look(stays - (long)(part * Shown), Shown);
    }

    static int Rows(IEnumerable<TimeClip> all) => all.Select(c => c.Row + 1).DefaultIfEmpty().Max();
    /// <summary>One empty row is always free for something new.</summary>
    int LayerRows => Math.Min(VideoDoc.MostRows, Rows(_doc.Layers) + 1);
    int SoundRows => Math.Min(VideoDoc.MostRows, Rows(_doc.Sounds) + 1);
    double MainTop => Ruler + Gap + LayerRows * (LayerHigh + Gap) - _down;
    double LayerTop(int row) => MainTop - (row + 1) * (LayerHigh + Gap);
    double SoundTop(int row) => MainTop + MainHigh + Gap + row * (SoundHigh + Gap);
    double Needed => Ruler + Gap + LayerRows * (LayerHigh + Gap) + MainHigh + Gap + SoundRows * (SoundHigh + Gap) + 8;
    void KeepDown() => _down = Math.Clamp(_down, 0, Math.Max(0, Needed - Bounds.Height));

    Rect RectOf(Placed p, bool main)
    {
        double x = XOf(p.Start), w = Math.Max(3, XOf(p.End) - x);
        return main ? new(x, MainTop, w, MainHigh) : p.Clip.Kind == ClipKind.Sound ? new(x, SoundTop(p.Clip.Row), w, SoundHigh) : new(x, LayerTop(p.Clip.Row), w, LayerHigh);
    }

    /// <summary>Everything with its place, the later ones on top.</summary>
    IEnumerable<(TimeClip Clip, long Start, Rect Where, bool Main)> Boxes(VideoDoc d)
    {
        foreach (var p in d.Places()) yield return (p.Clip, p.Start, RectOf(p, true), true);
        foreach (var c in d.Layers.Concat(d.Sounds)) yield return (c, c.Start, RectOf(new(c, c.Start, c.End, 0), false), false);
    }

    public Rect? RectOf(string id) => Boxes(Doc).Where(b => b.Clip.Id == id).Select(b => (Rect?)b.Where).FirstOrDefault();

    (TimeClip Clip, Hold Part)? Under(Point p)
    {
        if (p.Y < Ruler) return null;
        foreach (var (c, _, r, _) in Boxes(_doc).Reverse())
        {
            // The ends of a chosen clip can be taken also from a little outside of it.
            double outside = _chosen.Contains(c.Id) ? 5 : 1, inside = Math.Min(EdgeGrip, r.Width / 4);
            if (p.Y < r.Top || p.Y > r.Bottom || p.X < r.Left - outside || p.X > r.Right + outside) continue;
            return (c, p.X <= r.Left + inside ? Hold.Start : p.X >= r.Right - inside ? Hold.End : Hold.Move);
        }
        return null;
    }

    Rect JoinRect(Placed p) => new Rect(XOf(p.Start) + (XOf(p.Start + p.Passage) - XOf(p.Start)) / 2, MainTop + MainHigh / 2, 0, 0).Inflate(JoinSize);
    Placed? JoinAt(Point at)
    {
        var all = _doc.Places();
        foreach (var (i, p) in all.Index())
            if (i > 0 && XOf(p.End) - XOf(p.Start) > 30 && XOf(all[i - 1].End) - XOf(all[i - 1].Start) > 30 && JoinRect(p).Contains(at)) return p;
        return null;
    }

    /// <summary>Where files that are dropped here go.</summary>
    public (long Time, bool Main, int Row) DropAt(Point p) => (Math.Max(0, TimeAt(p.X)), p.Y >= MainTop - Gap, Math.Max(0, (int)((MainTop - p.Y) / (LayerHigh + Gap))));

    /// <summary>Shows where a dragged file would go. Null ends it.</summary>
    public void ShowDrop(Point? p)
    {
        _dropLine = p is not { } at ? null : DropAt(at) is var (time, main, row) && main ? IndexLine(_doc, _doc.IndexAt(time)) : (XOf(time), LayerTop(Math.Min(row, LayerRows - 1)), LayerTop(Math.Min(row, LayerRows - 1)) + LayerHigh);
        InvalidateVisual();
    }

    (double, double, double) IndexLine(VideoDoc d, int index)
    {
        var all = d.Places();
        return (XOf(index < all.Count ? all[index].Start : all.Count > 0 ? all[^1].End : 0), MainTop - 3, MainTop + MainHigh + 3);
    }

    // --- the mouse ---------------------------------------------------------------------

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var (p, mouse) = (e.GetPosition(this), e.GetCurrentPoint(this).Properties);
        (_from, _at, _moved, _firstAtPress, _downAtPress) = (p, p, false, First, _down);
        if (mouse.IsMiddleButtonPressed)
        {
            _hold = Hold.View;
            e.Pointer.Capture(this);
            return;
        }
        var under = Under(p);
        if (mouse.IsRightButtonPressed)
        {
            if (under is var (c, _) && !_chosen.Contains(c.Id)) Choose(c.Id);
            else if (under == null) Choose();
            // After the click is over, or it would close the menu.
            Dispatcher.UIThread.Post(() => MenuAsked?.Invoke(under?.Clip.Id));
            return;
        }
        if (!mouse.IsLeftButtonPressed) return;
        e.Handled = true;
        if (JoinAt(p) is { } join)
        {
            Dispatcher.UIThread.Post(() => JoinAsked?.Invoke(join.Clip.Id, JoinRect(join)));
            return;
        }
        e.Pointer.Capture(this);
        if (under is not var (clip, part))
        {
            _hold = Hold.Line;
            if (p.Y >= Ruler && _chosen.Count > 0) Choose();
            Seek(p);
            return;
        }
        if (e.ClickCount == 2)
        {
            Choose(clip.Id);
            Opened?.Invoke(clip.Id);
            return;
        }
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            if (!_chosen.Remove(clip.Id)) _chosen.Add(clip.Id);
            InvalidateVisual();
            SelectionChanged?.Invoke();
            return;
        }
        if (!_chosen.Contains(clip.Id)) Choose(clip.Id);
        (_hold, _held, _heldStart) = (part, clip.Id, _doc.PlaceOf(clip.Id)!.Value.Start);
    }

    void Seek(Point p)
    {
        long time = Math.Clamp(TimeAt(p.X), 0, _doc.Length);
        if (Snaps && Nearest(time, []) is { } edge && edge != _time) time = edge;
        _time = Math.Min(_doc.Snap(time), _doc.Length);
        InvalidateVisual();
        Sought?.Invoke(_time);
    }

    /// <summary>The nearest end of another clip that is close enough to stick to.</summary>
    long? Nearest(long time, IReadOnlyCollection<string> but, bool line = false)
    {
        long near = (long)(Sticky / Wide * Shown);
        long? best = null;
        foreach (long edge in _doc.Edges(but).Concat(line ? [_time] : []))
            if (Math.Abs(edge - time) <= near && (best == null || Math.Abs(edge - time) < Math.Abs(best.Value - time))) best = edge;
        return best;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_hold == Hold.None)
        {
            Cursor = new Cursor(JoinAt(p) != null ? StandardCursorType.Hand : Under(p)?.Part is Hold.Start or Hold.End ? StandardCursorType.SizeWestEast : p.Y < Ruler ? StandardCursorType.Ibeam : StandardCursorType.Arrow);
            return;
        }
        _at = p;
        if (_hold == Hold.View)
        {
            Look((long)(_firstAtPress - (p.X - _from.X) / Wide * Shown), Shown);
            _down = _downAtPress - (p.Y - _from.Y);
            KeepDown();
            return;
        }
        if (!_moved && Math.Abs(p.X - _from.X) < 4 && Math.Abs(p.Y - _from.Y) < 4 && _hold != Hold.Line) return;
        _moved = true;
        // Near the edge the view goes along.
        if (p.X > Bounds.Width - 20) Look(First + Shown / 60, Shown);
        else if (p.X < 20 && First > 0) Look(First - Shown / 60, Shown);
        if (_hold == Hold.Line) Seek(p);
        else Drag(p, e.KeyModifiers.HasFlag(KeyModifiers.Alt));
    }

    void Drag(Point p, bool loose)
    {
        bool snaps = Snaps && !loose;
        long by = (long)((p.X - _from.X) / Wide * Shown) + First - (long)_firstAtPress;
        (_stuck, _dropLine) = (null, null);
        if (_doc.PlaceOf(_held) is not { } was) return;
        var c = was.Clip;
        bool main = _doc.InMain(_held);
        VideoDoc made;
        long look;
        try
        {
            if (_hold is Hold.Start or Hold.End)
            {
                long edge = _hold == Hold.Start ? was.Start : was.End;
                // An end of the main row that is moved by its beginning stays in its place, so there is nothing to stick to.
                if (snaps && !(main && _hold == Hold.Start) && Nearest(edge + by, [_held], true) is { } near) (by, _stuck) = (near - edge, near);
                else by = _doc.Snap(edge + by) - edge;
                made = _hold == Hold.Start ? _doc.TrimStart(_held, by) : _doc.TrimEnd(_held, by);
                var now = made.PlaceOf(_held)!.Value;
                look = _hold == Hold.Start ? now.Start : now.End - 1;
            }
            else
            {
                long start = was.Start + by;
                if (snaps)
                {
                    long? a = Nearest(start, _chosen, true), b = Nearest(start + c.Duration, _chosen, true);
                    if (a != null && (b == null || Math.Abs(a.Value - start) <= Math.Abs(b.Value - start - c.Duration))) (start, _stuck) = (a.Value, a);
                    else if (b != null) (start, _stuck) = (b.Value - c.Duration, b);
                }
                int layer = (int)Math.Floor((MainTop - Gap / 2 - p.Y) / (LayerHigh + Gap)), sound = (int)Math.Floor((p.Y - SoundTop(0)) / (SoundHigh + Gap));
                bool overMain = p.Y >= MainTop - Gap && c.Kind is not (ClipKind.Text or ClipKind.Sound);
                if (_chosen.Count > 1 && !_chosen.Any(_doc.InMain))
                {
                    // All of them together, as far as the first one can go.
                    by = Math.Max(start - was.Start, -_doc.Layers.Concat(_doc.Sounds).Where(o => _chosen.Contains(o.Id)).Min(o => o.Start));
                    made = Together_(by);
                }
                else if (overMain)
                {
                    var others = _doc.Remove([_held]);
                    int to = others.IndexAt(TimeAt(p.X));
                    made = main ? _doc.MoveMain(_held, to) : _doc.ToMain(_held, to);
                    (_stuck, _dropLine) = (null, null);
                }
                else made = main ? _doc.ToLayer(_held, start, Math.Max(0, layer)) : _doc.MoveFree(_held, start, Math.Max(0, c.Kind == ClipKind.Sound ? sound : layer));
                look = _time;
            }
        }
        catch (InvalidOperationException) { return; } // No room there.
        if (Together) made = VideoEdit.Follow(_doc, made);
        _live = made;
        InvalidateVisual();
        Previewed?.Invoke(made, look);
    }

    VideoDoc Together_(long by)
    {
        var d = _doc.Remove(_chosen);
        foreach (var c in _doc.Layers.Concat(_doc.Sounds).Where(c => _chosen.Contains(c.Id)))
        {
            var to = c with { Start = _doc.Snap(c.Start + by) };
            d = c.Kind == ClipKind.Sound ? d.AddSound(to, c.Row) : d.AddLayer(to, c.Row);
        }
        return d;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var (hold, made) = (_hold, _live);
        bool moved = _moved;
        End();
        if (moved && made != null && hold is Hold.Move or Hold.Start or Hold.End) Edited?.Invoke(made.Tidy(), hold == Hold.Move ? "Move" : "Trim");
        else if (!moved && hold is Hold.Move or Hold.Start or Hold.End && _chosen.Count > 1) Choose(_held);
    }

    void End()
    {
        (_hold, _live, _stuck, _dropLine, _moved) = (Hold.None, null, null, null, false);
        KeepDown();
        InvalidateVisual();
    }

    /// <summary>Esc during a drag.</summary>
    public bool Cancel()
    {
        if (!Dragging) return false;
        End();
        Previewed?.Invoke(_doc, _time);
        return true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_hold != Hold.None) End();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        e.Handled = true;
        double turn = e.Delta.Y + e.Delta.X;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) Zoom(Math.Pow(0.8, turn), TimeAt(e.GetPosition(this).X));
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            _down -= turn * 40;
            KeepDown();
            InvalidateVisual();
        }
        else Look(First - (long)(turn * Shown / 10), Shown);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        KeepDown();
    }

    // --- drawing -----------------------------------------------------------------------

    static FormattedText Text(string text, IBrush brush, double size = 11) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Inter"), size, brush);

    public static string TimeText(long time, int fps = 0)
    {
        var t = TimeSpan.FromTicks(time);
        string all = t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
        return fps > 0 ? $"{all}.{t.Milliseconds / 10:00}" : all;
    }

    public override void Render(DrawingContext dc)
    {
        var d = Doc;
        double wide = Bounds.Width, high = Bounds.Height;
        dc.FillRectangle(Back, new(Bounds.Size));
        using (dc.PushClip(new Rect(0, Ruler, wide, Math.Max(0, high - Ruler))))
        {
            for (int i = 0; i < LayerRows; i++) dc.FillRectangle(RowBack, new(0, LayerTop(i), wide, LayerHigh));
            dc.FillRectangle(RowBack, new(0, MainTop, wide, MainHigh));
            for (int i = 0; i < SoundRows; i++) dc.FillRectangle(RowBack, new(0, SoundTop(i), wide, SoundHigh));
            if (d.IsEmpty)
            {
                var none = Text("Drop videos, images and sounds here, or press Add files", Ui.DarkMuted, 13);
                dc.DrawText(none, new((wide - none.Width) / 2, MainTop + (MainHigh - none.Height) / 2));
            }
            foreach (var (c, start, where, main) in Boxes(d).OrderBy(b => _hold == Hold.Move && b.Clip.Id == _held)) if (where.Right > 0 && where.Left < wide) Draw(dc, d, c, start, where, main);
            if (d.Main.Count > 0 && _hold != Hold.Move) Joins(dc, d);
            if (_dropLine is var (x, top, bottom)) dc.DrawLine(Drop, new(x, top), new(x, bottom));
            if (_stuck is { } at) dc.DrawLine(Stick, new(XOf(at), Ruler), new(XOf(at), high));
        }
        DrawRuler(dc, d, wide);
        double head = XOf(_time);
        dc.DrawLine(Head, new(head, 6), new(head, high));
        dc.DrawGeometry(Head.Brush, null, new PolylineGeometry([new(head - 6, 4), new(head + 6, 4), new(head + 6, 11), new(head, 17), new(head - 6, 11)], true));
        // How far the rows go, when they don't fit.
        if (Needed > high) dc.DrawRectangle(Plain, null, new Rect(wide - 6, Ruler + _down / Needed * (high - Ruler), 4, high / Needed * (high - Ruler)), 2, 2);
    }

    void DrawRuler(DrawingContext dc, VideoDoc d, double wide)
    {
        dc.FillRectangle(RulerBack, new(0, 0, wide, Ruler));
        double each = Shown / Wide * 90;
        long step = new[] { 0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800, 3600 }.Select(s => (long)(s * VideoDoc.Second)).FirstOrDefault(s => s >= each, 7200 * VideoDoc.Second);
        for (long t = First / step * step; t <= First + Shown * 1.05; t += step)
        {
            double x = XOf(t);
            dc.DrawLine(Line, new(x, 15), new(x, Ruler));
            dc.DrawText(Text(step < VideoDoc.Second ? TimeText(t, 1) : TimeText(t), Ui.DarkMuted), new(x + 4, 5));
        }
        double end = XOf(d.Length);
        if (!d.IsEmpty && end < wide) dc.FillRectangle(Shade, new(end, 0, wide - end, Ruler));
    }

    void Joins(DrawingContext dc, VideoDoc d)
    {
        var all = d.Places();
        for (int i = 1; i < all.Count; i++)
        {
            if (XOf(all[i].End) - XOf(all[i].Start) <= 30 || XOf(all[i - 1].End) - XOf(all[i - 1].Start) <= 30) continue;
            var r = JoinRect(all[i]);
            bool on = all[i].Passage > 0;
            var m = r.Center;
            dc.DrawGeometry(on ? JoinOn : RulerBack, new Pen(on ? RulerBack : JoinOn, 1.5), new PolylineGeometry([new(m.X, r.Top), new(r.Right, m.Y), new(m.X, r.Bottom), new(r.Left, m.Y)], true));
        }
    }

    void Draw(DrawingContext dc, VideoDoc d, TimeClip c, long start, Rect r, bool main)
    {
        // One pixel less, so that two that touch can be told apart.
        var box = new Rect(r.X + 0.5, r.Y, Math.Max(2, r.Width - 1), r.Height);
        bool chosen = _chosen.Contains(c.Id), bad = c.File.Length > 0 && Missing(c.File);
        using (dc.PushClip(new RoundedRect(box, 5)))
        {
            dc.FillRectangle(bad ? Gone : c.Kind switch { ClipKind.Video => Video, ClipKind.Image => Picture, ClipKind.Text => Letters, ClipKind.Sound => Sound, _ => Plain }, box);
            if (c.Kind == ClipKind.Color) dc.FillRectangle(new SolidColorBrush(Color.TryParse(c.Color, out var its) ? its : Colors.White), box.Deflate(new Thickness(0, 16, 0, 0)));
            double sound = c.Kind == ClipKind.Sound ? box.Height : main && c.HasSound ? 20 : 0;
            if (!bad && c.Kind is ClipKind.Video or ClipKind.Image) Pictures(dc, c, start, new(box.X, box.Y, box.Width, box.Height - sound));
            if (!bad && sound > 0) Waves(dc, c, start, new(box.X, box.Bottom - sound, box.Width, sound));
            if (c.Passage != Passage.None && main && d.Places().FirstOrDefault(p => p.Clip.Id == c.Id).Passage is > 0 and var over)
                dc.DrawGeometry(Shade, null, new PolylineGeometry([box.TopLeft, new(XOf(start + over), box.Top), box.BottomLeft], true));
            if (c.FadeIn > 0) dc.DrawLine(FadeLine, box.BottomLeft, new(XOf(start + Math.Min(c.FadeIn, c.Duration)), box.Top));
            if (c.FadeOut > 0) dc.DrawLine(FadeLine, new(XOf(start + Math.Max(0, c.Duration - c.FadeOut)), box.Top), box.BottomRight);
            string name = (c.Kind == ClipKind.Text ? c.Text.ReplaceLineEndings(" ") : c.Name) + (c.Speed != 1 ? $"  {c.Speed.ToString("0.##", CultureInfo.InvariantCulture)}x" : "") + (c.Muted && c.HasSound ? "  muted" : "") + (bad ? "  not found" : "");
            double left = Math.Max(box.X, 0);
            if (box.Right - left > 24 && name.Length > 0)
            {
                var text = Text(name, Brushes.White);
                text.MaxTextWidth = Math.Max(1, box.Right - left - 10);
                (text.MaxLineCount, text.Trimming) = (1, TextTrimming.CharacterEllipsis);
                dc.DrawRectangle(NameBack, null, new Rect(left + 3, box.Y + 2, text.Width + 6, text.Height + 1), 3, 3);
                dc.DrawText(text, new(left + 6, box.Y + 2));
            }
        }
        if (!chosen) return;
        dc.DrawRectangle(null, Chosen, box.Deflate(1), 5, 5);
        if (box.Width < 20) return;
        foreach (double x in new[] { box.Left + 4, box.Right - 7 }) dc.DrawRectangle(Brushes.White, null, new Rect(x, box.Center.Y - 7, 3, 14), 1.5, 1.5);
    }

    void Pictures(DrawingContext dc, TimeClip c, long start, Rect r)
    {
        if (Thumbs == null || c.FileHeight == 0) return;
        double tile = Math.Max(12, r.Height * c.FileWidth / c.FileHeight);
        for (double x = r.X + Math.Floor(Math.Max(0, -r.X) / tile) * tile; x < Math.Min(r.Right, Bounds.Width); x += tile)
            if (Thumbs.Of(c, c.InFile(start, TimeAt(x + tile / 2))) is { } b) dc.DrawImage(b, new(b.Size), new(x, r.Y, tile, r.Height));
    }

    void Waves(DrawingContext dc, TimeClip c, long start, Rect r)
    {
        if (c.Kind == ClipKind.Video) dc.FillRectangle(Sound, r);
        if (Shelf?.Of(c) is not { } tape) return;
        double middle = r.Center.Y, half = r.Height / 2 - 1, volume = c.Muted ? 0 : c.Volume * c.Volume / 10000.0;
        for (double x = Math.Max(r.X, 0); x < Math.Min(r.Right, Bounds.Width); x += 2)
        {
            double h = Math.Min(half, tape.Peak(c.InFile(start, TimeAt(x)), c.InFile(start, TimeAt(x + 2))) / 255.0 * volume * half);
            dc.FillRectangle(Wave, new(x, middle - h, 1.4, Math.Max(1, h * 2)));
        }
    }

    // Asking the disk at every drawing would be slow.
    readonly Dictionary<string, (bool Gone, long At)> _files = [];
    bool Missing(string file)
    {
        if (_files.TryGetValue(file, out var known) && Environment.TickCount64 - known.At < 5000) return known.Gone;
        _files[file] = (known.Gone, Environment.TickCount64);
        Task.Run(() => !File.Exists(file)).ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            if (_files.GetValueOrDefault(file).Gone == t.Result) return;
            _files[file] = (t.Result, Environment.TickCount64);
            InvalidateVisual();
        }), TaskScheduler.Default);
        return known.Gone;
    }
}
