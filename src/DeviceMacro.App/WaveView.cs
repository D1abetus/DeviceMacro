using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

public enum WaveTool { Select, Envelope, Stretch }

/// <summary>The curve of a sound, in a box from its start to its end. Drag to select, turn the wheel to move, and with Ctrl to zoom. With the envelope tool, dragging moves the points of the volume, and with the stretch tool the end of the box.</summary>
public sealed partial class WaveView : Control
{
    /// <summary>The times on top, the name of the sound in its box, and the room below the box.</summary>
    const double Ruler = 22, Head = 20, Top = Ruler + Head, LabelRow = 24;
    double Below => _labels.Count > 0 ? 5 + LabelRow : 5;
    /// <summary>The part of the view that stays empty on both sides, so that the ends of the box can be seen.</summary>
    const double Side = 0.02;
    static readonly IBrush Back = new SolidColorBrush(Color.Parse("#111316")), Wave = new SolidColorBrush(Color.Parse("#3CCB7F")), Tops = new SolidColorBrush(Color.Parse("#23784D")), Heard = new SolidColorBrush(Color.Parse("#D6F8E5")), HeardTops = new SolidColorBrush(Color.Parse("#74C79D")), Loud = new SolidColorBrush(Color.Parse("#EF5350")),
        Box = new SolidColorBrush(Color.Parse("#1B2530")), Strip = new SolidColorBrush(Color.Parse("#2B4A68")),
        Marked = new SolidColorBrush(Color.Parse("#27507A"), 0.75);
    static readonly IPen BoxEdge = new Pen(new SolidColorBrush(Color.Parse("#5B8FC4")), 2), BoxHeld = new Pen(new SolidColorBrush(Color.Parse("#FFB454")), 3);
    static readonly IPen Lines = new Pen(Ui.DarkLine), Edge = new Pen(Ui.DarkAccent), CursorLine = new Pen(Brushes.White, 1.5), PlayLine = new Pen(new SolidColorBrush(Color.Parse("#FFB454")), 2);

    SoundData? _sound;
    SoundPeaks? _peaks;
    int _fixed;
    /// <summary>The curve before the envelope, and the points on it.</summary>
    SoundPeaks? _plain;
    IReadOnlyList<EnvelopePoint> _kept = [];
    List<EnvelopePoint> _points = [];
    /// <summary>The point that is being dragged, or -1.</summary>
    int _held = -1;
    bool _selecting;
    IReadOnlyList<float>? _live;

    /// <summary>The first sample that shows, and how many do.</summary>
    public double First { get; private set; }
    public double Shown { get; private set; } = 1;
    public int From { get; private set; }
    /// <summary>The same as From when nothing is selected. Then it is only the cursor.</summary>
    public int To { get; private set; }
    public bool HasSelection => To > From;
    int Length => _sound?.Length ?? 0;

    double? _playing;
    /// <summary>The sample that is heard now.</summary>
    public double? Playing { get => _playing; set { _playing = value; InvalidateVisual(); } }

    int _playedFrom;
    /// <summary>Where the playing started. From there to the place that is heard now, the curve is lighter.</summary>
    public int PlayedFrom { get => _playedFrom; set { _playedFrom = value; InvalidateVisual(); } }

    int _room;
    /// <summary>How long the longest track is. The view goes at least that far, so that all tracks can be seen at the same place.</summary>
    public int Room { get => _room; set { _room = value; Look(First, Shown); } }
    int Whole => Math.Max(Length, _room);

    double? _drop;
    /// <summary>Where a file that is dragged over the page would go.</summary>
    public double? Drop { get => _drop; set { _drop = value; InvalidateVisual(); } }

    public event Action? SelectionChanged;
    public event Action? ViewChanged;
    /// <summary>A point was made, moved or taken away.</summary>
    public event Action<IReadOnlyList<EnvelopePoint>>? EnvelopeChanged;

    /// <summary>The end of the box was dragged: the new length compared to the old one. The box stays that long until the sound is shown again.</summary>
    public event Action<double>? Stretched;

    WaveTool _tool;
    bool _envelope;
    /// <summary>With the envelope tool, dragging along the times on top still selects.</summary>
    public WaveTool Tool
    {
        get => _tool;
        set
        {
            if (_tool == value) return;
            (_tool, _envelope) = (value, value == WaveTool.Envelope);
            LetGo();
            // The stretch tool needs room to make the box longer.
            Look(0, double.MaxValue);
            Point(false);
        }
    }

    readonly Cursor _text = new(StandardCursorType.Ibeam), _hand = new(StandardCursorType.Hand), _sides = new(StandardCursorType.SizeWestEast);
    void Point(bool end) => Cursor = _envelope ? _hand : end ? _sides : _text;

    /// <summary>How much longer the box is while its end is dragged, and whether it is held now.</summary>
    double _times = 1;
    bool _stretching;
    bool AtEnd(Point p) => _tool == WaveTool.Stretch && p.Y > Ruler && p.X > XOf(Length) - 12;

    /// <summary>16-bit files can't go over the top, so what is at the top has most likely been cut there.</summary>
    const float Clipped = 0.9999f;
    bool _clipping = true;
    /// <summary>Shows in red where the sound is too loud.</summary>
    public bool ShowClipping { get => _clipping; set { _clipping = value; InvalidateVisual(); } }

    IReadOnlyList<SoundLabel> _labels = [];
    /// <summary>In order of place.</summary>
    public IReadOnlyList<SoundLabel> Labels { get => _labels; set { _labels = value; InvalidateVisual(); } }
    /// <summary>A label was clicked twice, or with the right button.</summary>
    public event Action<SoundLabel>? LabelOpened;

    /// <summary>Where the labels are drawn. Each one ends at the latest where the next one starts, so all of them can be clicked.</summary>
    public IEnumerable<(SoundLabel Label, Rect Place)> LabelPlaces()
    {
        for (int i = 0; i < _labels.Count; i++)
        {
            double x = XOf(_labels[i].From), next = i + 1 < _labels.Count ? XOf(_labels[i + 1].From) : double.MaxValue;
            double wide = Math.Min(Math.Max(Text(_labels[i].Text).Width + 14, XOf(_labels[i].To) - x), Math.Max(6, next - x - 2));
            if (x + wide < 0 || x > Bounds.Width) continue;
            double left = Math.Max(0, x);
            yield return (_labels[i], new Rect(left, Bounds.Height - LabelRow + 1, Math.Max(6, Math.Min(x + wide, Bounds.Width) - left), LabelRow - 4));
        }
    }

    /// <summary>The cross on the corner of the box was clicked.</summary>
    public event Action? CloseAsked;
    bool _overCross, _crossing;
    /// <summary>The cross stays in sight when the end of the box is outside the view.</summary>
    public Rect Cross => new(Math.Min(Bounds.Width, XOf(Length)) - Head - 2, Ruler, Head, Head);
    bool OnCross(Point p) => Length > 0 && _live == null && CanChange && Cross.Contains(p) && XOf(Length) - XOf(0) > 3 * Head;

    string _title = "";
    public string Title { get => _title; set { _title = value; InvalidateVisual(); } }
    public string CrossTip { get; set; } = "";
    /// <summary>Only shows a track that is not the chosen one.</summary>
    public bool Still { get; init; }
    /// <summary>False while something else is being done with the sound.</summary>
    public bool CanChange { get; set; }

    public WaveView()
    {
        ClipToBounds = true;
        MinHeight = 120;
        Focusable = true;
        FocusAdorner = null;
        Point(false);
        PointerPressed += (_, e) =>
        {
            if (Length == 0 || _live != null) return;
            var (mouse, where) = (e.GetCurrentPoint(this).Properties, e.GetPosition(this));
            if (OnCross(where))
            {
                _crossing = mouse.IsLeftButtonPressed;
                return;
            }
            if (_labels.Count > 0 && where.Y >= Bounds.Height - LabelRow)
            {
                if (LabelPlaces().LastOrDefault(l => l.Place.Contains(where)).Label is not { } label) return;
                Select(label.From, label.To);
                if (CanChange && (mouse.IsRightButtonPressed || e.ClickCount == 2)) LabelOpened?.Invoke(label);
                return;
            }
            if (_envelope && where.Y > Top)
            {
                if (!CanChange || _held >= 0) return;
                int near = NearPoint(where.X);
                if (mouse.IsRightButtonPressed && near >= 0)
                {
                    _points.RemoveAt(near);
                    EnvelopeChanged?.Invoke([.. _points]);
                }
                if (!mouse.IsLeftButtonPressed) return;
                if (near < 0)
                {
                    int place = SampleAt(where.X);
                    // Two points at the same place would have no line between them.
                    if (_points.Any(p => p.At == place)) return;
                    near = _points.Count(p => p.At < place);
                    _points.Insert(near, new(place, GainAt(where.Y)));
                }
                _held = near;
                e.Pointer.Capture(this);
                InvalidateVisual();
                return;
            }
            if (!mouse.IsLeftButtonPressed) return;
            if (AtEnd(where))
            {
                if (!CanChange) return;
                _stretching = true;
                e.Pointer.Capture(this);
                InvalidateVisual();
                return;
            }
            int at = SampleAt(e.GetPosition(this).X);
            // Shift moves the nearer end of the selection.
            _fixed = !e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? at : Math.Abs(at - From) < Math.Abs(at - To) ? To : From;
            _selecting = true;
            e.Pointer.Capture(this);
            Select(_fixed, at);
        };
        PointerMoved += (_, e) =>
        {
            var where = e.GetPosition(this);
            Under(where);
            if (e.Pointer.Captured != this)
            {
                bool over = OnCross(where);
                if (!Still && over != _overCross)
                {
                    _overCross = over;
                    ToolTip.SetTip(this, over ? CrossTip : null);
                    InvalidateVisual();
                }
                if (over) Cursor = _hand;
                else Point(Length > 0 && AtEnd(where));
                return;
            }
            if (_stretching)
            {
                _times = Math.Clamp((First + where.X / Math.Max(1, Bounds.Width) * Shown) / Length, SoundStretch.Shortest, SoundStretch.Longest);
                // Back at the old end nothing changes.
                if (Math.Abs(XOf(Length * _times) - XOf(Length)) < 4) _times = 1;
                InvalidateVisual();
                return;
            }
            if (_held < 0)
            {
                if (_selecting) Select(_fixed, SampleAt(where.X));
                return;
            }
            // A point does not go past the ones beside it.
            int least = _held > 0 ? _points[_held - 1].At + 1 : 0, most = _held < _points.Count - 1 ? _points[_held + 1].At - 1 : Length;
            _points[_held] = new(Math.Clamp(SampleAt(where.X), least, Math.Max(least, most)), GainAt(where.Y));
            InvalidateVisual();
        };
        PointerExited += (_, _) =>
        {
            Under(null);
            if (!_overCross) return;
            _overCross = false;
            ToolTip.SetTip(this, null);
            InvalidateVisual();
        };
        PointerReleased += (_, e) =>
        {
            if (_crossing)
            {
                _crossing = false;
                e.Pointer.Capture(null);
                if (OnCross(e.GetPosition(this))) CloseAsked?.Invoke();
                return;
            }
            bool changed = _held >= 0 && !_points.SequenceEqual(_kept);
            bool stretched = _stretching && _times != 1;
            (_held, _selecting, _stretching) = (-1, false, false);
            e.Pointer.Capture(null);
            InvalidateVisual();
            if (changed) EnvelopeChanged?.Invoke([.. _points]);
            if (stretched) Stretched?.Invoke(_times);
        };
        PointerCaptureLost += (_, _) => { if (_held >= 0 || _stretching) LetGo(); };
        PointerWheelChanged += (_, e) =>
        {
            if (Length == 0) return;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) Zoom(Math.Pow(0.8, e.Delta.Y), e.GetPosition(this).X);
            else Look(First - (e.Delta.X + e.Delta.Y) * Shown / 10, Shown);
            e.Handled = true;
        };
    }

    public int SampleAt(double x) => (int)Math.Clamp(Math.Round(First + x / Math.Max(1, Bounds.Width) * Shown), 0, Length);
    double XOf(double sample) => (sample - First) / Shown * Bounds.Width;

    /// <summary>Puts the points back as they were before the dragging.</summary>
    void LetGo()
    {
        (_held, _points, _stretching, _times) = (-1, [.. _kept], false, 1);
        InvalidateVisual();
    }

    /// <summary>How far from the middle of its channel a point is: the middle is silent, halfway changes nothing.</summary>
    float GainAt(double y)
    {
        double lane = Lane, half = lane / 2 - 4;
        double inside = Math.Clamp(y - Top, 0, Bounds.Height - Top - Below - 0.01) % lane;
        double gain = Math.Clamp(Math.Abs(inside - lane / 2) / Math.Max(1, half), 0, 1) * SoundEdit.MostGain;
        return Math.Abs(gain - 1) < 0.04 ? 1 : gain < 0.03 ? 0 : (float)gain;
    }

    double Lane => (Bounds.Height - Top - Below) / (_sound?.Channels.Length ?? 1);

    /// <summary>Where a volume is on the curve.</summary>
    /// <param name="side">-1 is above the middle, 1 below it.</param>
    public Point PlaceOf(double sample, double gain, int channel = 0, int side = -1) => new(XOf(sample), Top + Lane * (channel + 0.5) + side * gain / SoundEdit.MostGain * (Lane / 2 - 4));

    int NearPoint(double x)
    {
        var near = _points.Index().Where(p => Math.Abs(XOf(p.Item.At) - x) <= 8).OrderBy(p => Math.Abs(XOf(p.Item.At) - x)).ToList();
        return near.Count > 0 ? near[0].Index : -1;
    }

    /// <param name="whole">Shows all of it. Otherwise the view stays where it is, as well as it can.</param>
    public void Show(SoundData? sound, SoundPeaks? peaks, int from, int to, bool whole, SoundPeaks? plain = null, IReadOnlyList<EnvelopePoint>? points = null)
    {
        bool all = whole || Length == 0 || _tool != WaveTool.Stretch && Shown >= Whole;
        (_sound, _peaks, _plain, _kept) = (sound, peaks, plain, points ?? []);
        LetGo();
        if (all || _tool == WaveTool.Stretch && First + Shown < Length * 1.1) Look(0, double.MaxValue);
        else Look(First, Shown);
        Select(from, to);
    }

    static readonly IBrush SmallWave = Themes.Brush(t => t.Light ? "#14834A" : "#52F09C");

    /// <summary>A small picture of the whole sound, for its tab.</summary>
    public static IImage Small(SoundData sound, SoundPeaks peaks)
    {
        const int wide = 60, high = 36, each = 3, tallest = 13;
        var bars = new GeometryGroup();
        for (int x = 0; x < wide; x += each)
        {
            int from = (int)((long)sound.Length * x / wide), to = Math.Max(from + 1, (int)((long)sound.Length * (x + each) / wide));
            float top = 0;
            for (int c = 0; c < sound.Channels.Length; c++) top = Math.Max(top, peaks.Between(c, from, to) is var (low, up) ? Math.Max(-low, up) : 0);
            double half = Math.Max(0.5, Math.Min(1, top) * tallest);
            bars.Children.Add(new RectangleGeometry(new Rect(x, high / 2 - half, 1.7, 2 * half)));
        }
        return new DrawingImage(new DrawingGroup { Children = { new GeometryDrawing { Brush = Brushes.Transparent, Geometry = new RectangleGeometry(new Rect(0, 0, wide, high)) }, new GeometryDrawing { Brush = SmallWave, Geometry = bars } } });
    }

    /// <summary>The loudness of a recording that is going on, or null when none is.</summary>
    public void ShowLive(IReadOnlyList<float>? levels)
    {
        _live = levels;
        InvalidateVisual();
    }

    public void Select(int a, int b)
    {
        (From, To) = (Math.Clamp(Math.Min(a, b), 0, Length), Math.Clamp(Math.Max(a, b), 0, Length));
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    double Least => Math.Min(50, Math.Max(1, Length));
    double Most => Math.Max(1, Whole * (_tool == WaveTool.Stretch ? 1.6 : 1 / (1 - 2 * Side)));
    /// <summary>Between these the view can be moved.</summary>
    public double FirstLeast => -Side * Shown;
    public double FirstMost => Math.Max(FirstLeast, Whole - (1 - Side) * Shown);

    public void Look(double first, double shown)
    {
        Shown = Math.Clamp(shown, Least, Most);
        First = Math.Clamp(first, FirstLeast, FirstMost);
        ViewChanged?.Invoke();
        InvalidateVisual();
    }

    /// <param name="at">The place in the view that stays put. Without one it is the cursor, or the middle when that does not show.</param>
    public void Zoom(double times, double? at = null)
    {
        double middle = (From + To) / 2.0, x = at ?? (middle >= First && middle <= First + Shown ? XOf(middle) : Bounds.Width / 2), part = x / Math.Max(1, Bounds.Width);
        double still = First + part * Shown, shown = Math.Clamp(Shown * times, Least, Most);
        Look(still - part * shown, shown);
    }

    static FormattedText Text(string s, double size = 12) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, Ui.DarkMuted);

    public static string Time(double seconds, int decimals = 2)
    {
        double unit = Math.Pow(10, decimals);
        seconds = Math.Round(seconds * unit) / unit;
        return $"{(int)(seconds / 60)}:{(seconds % 60).ToString(decimals == 0 ? "00" : "00." + new string('0', decimals), CultureInfo.InvariantCulture)}";
    }

    public override void Render(DrawingContext dc)
    {
        double width = Bounds.Width, height = Bounds.Height;
        dc.DrawRectangle(Back, null, new Rect(Bounds.Size), 6, 6);
        if (_live is { } live)
        {
            double middle = height / 2;
            dc.DrawLine(Lines, new(0, middle), new(width, middle));
            int n = Math.Min(live.Count, (int)(width / 3));
            for (int i = 0; i < n; i++)
            {
                float level = live[live.Count - n + i];
                double half = Math.Max(1, Math.Min(1, level) * (middle - 8));
                dc.FillRectangle(_clipping && level >= 0.99 ? Loud : Wave, new Rect(i * 3, middle - half, 2, 2 * half));
            }
            return;
        }
        if (_sound is not { Length: > 0 } sound || _peaks is not { } peaks)
        {
            var hint = Text("Press Record, or open or drop a sound or a video here", 15);
            dc.DrawText(hint, new((width - hint.Width) / 2, (height - hint.Height) / 2));
            return;
        }
        // Far outside the view the numbers would be too much for the drawing.
        double In(double sample) => Math.Clamp(XOf(sample), -20, width + 20);
        double start = In(0), stop = In(Length * _times);
        var box = new Rect(start, Ruler, Math.Max(2, stop - start), height - Ruler - Below + 2);
        dc.DrawRectangle(Box, null, box, 5, 5);
        if (HasSelection && _times == 1) dc.FillRectangle(Marked, new Rect(In(From), Top, In(To) - In(From), height - Top - Below));
        DrawRuler(dc, sound, width, height);
        double lane = Lane, each = Shown / Math.Max(1, width);
        bool spectrum = _spectrum && DrawSpectrum(dc, sound, box);
        for (int c = 0; c < sound.Channels.Length && !spectrum; c++)
        {
            double middle = Top + lane * (c + 0.5), half = lane / 2 - 4;
            dc.DrawLine(Lines, new(start, middle), new(stop, middle));
            for (int x = 0; x < width; x++)
            {
                double here = (First + x * each) / _times, next = (First + (x + 1) * each) / _times;
                if (next <= 0) continue;
                int from = (int)Math.Max(0, here), to = (int)next + 1;
                if (from >= sound.Length) break;
                var (low, high, average) = (_envelope ? _plain ?? peaks : peaks).Look(c, from, to);
                if (_envelope && _points.Count > 0 && SoundEdit.GainAt(_points, First + (x + 0.5) * each) is var gain) (low, high, average) = (low * gain, high * gain, average * gain);
                bool heard = Playing is { } playing && here >= PlayedFrom && here < playing;
                // Drawn over the edge it would run into the other channel.
                double top = middle - Math.Min(1, high) * half, bottom = middle - Math.Max(-1, low) * half;
                dc.FillRectangle(_clipping && (high >= Clipped || low <= -Clipped) ? Loud : heard ? HeardTops : Tops, new Rect(x, top, 1, Math.Max(1, bottom - top)));
                // The average inside the peaks. Very near there is only one line, and it is as bright as the average.
                double from2 = Math.Max(top, middle - Math.Min(1, average) * half), to2 = Math.Min(bottom, middle + Math.Min(1, average) * half);
                dc.FillRectangle(heard ? Heard : Wave, each < 4 ? new Rect(x, top, 1, Math.Max(1, bottom - top)) : new Rect(x, Math.Min(from2, bottom - 1), 1, Math.Max(1, to2 - from2)));
            }
        }
        // On the colors, the selection would not be seen behind them.
        if (spectrum && HasSelection && _times == 1) dc.FillRectangle(Seen, new Rect(In(From), Top, In(To) - In(From), height - Top - Below));
        if (_envelope) DrawEnvelope(dc, sound, width);
        DrawBox(dc, sound, box, start, stop, width);
        if (_times == 1) DrawLabels(dc);
        if (_times != 1) return;
        if (HasSelection)
            foreach (int end in new[] { From, To }) dc.DrawLine(Edge, new(In(end), Ruler), new(In(end), height));
        else if (!Still) dc.DrawLine(CursorLine, new(In(From), Ruler), new(In(From), height));
        if (Drop is { } drop) dc.DrawLine(BoxHeld, new(In(drop), Ruler), new(In(drop), height));
        if (Playing is { } now) dc.DrawLine(PlayLine, new(XOf(now), 0), new(XOf(now), height));
        if (spectrum) DrawFrequencies(dc, sound, width);
    }

    static readonly IBrush LabelBack = new SolidColorBrush(Color.Parse("#4A3A66"));
    static readonly IPen LabelLine = new Pen(new SolidColorBrush(Color.Parse("#B794F6")), 1);

    void DrawLabels(DrawingContext dc)
    {
        foreach (var (label, place) in LabelPlaces())
        {
            double a = XOf(label.From), b = XOf(label.To);
            foreach (double x in a == b ? [a] : new[] { a, b })
                if (x >= 0 && x <= Bounds.Width) dc.DrawLine(LabelLine, new(x, Ruler), new(x, place.Bottom));
            dc.DrawRectangle(LabelBack, LabelLine, place, 3, 3);
            if (place.Width < 20) continue;
            var text = new FormattedText(label.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 12, Brushes.White) { MaxTextWidth = place.Width - 10, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            dc.DrawText(text, new(place.X + 6, place.Y + (place.Height - text.Height) / 2));
        }
    }

    /// <summary>The name on top, the edges, and the handle of the stretch tool.</summary>
    void DrawBox(DrawingContext dc, SoundData sound, Rect box, double start, double stop, double width)
    {
        dc.DrawRectangle(Strip, null, new RoundedRect(box.WithHeight(Head), 5, 5, 0, 0));
        dc.DrawRectangle(null, _stretching ? BoxHeld : BoxEdge, box, 5, 5);
        string says = _times == 1 ? Title : $"{Time(sound.Seconds * _times)}  ·  speed {(100 / _times).ToString("0", CultureInfo.InvariantCulture)} %";
        double left = Math.Max(0, start) + 8, room = Math.Min(width, stop) - left - 8 - (_times == 1 ? Head : 0);
        if (room > 20)
        {
            var text = new FormattedText(says, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 12, Brushes.White) { MaxTextWidth = room, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            dc.DrawText(text, new(left, Ruler + (Head - text.Height) / 2));
        }
        if (_times == 1 && !Still && stop - start > 3 * Head)
        {
            if (_overCross) dc.DrawRectangle(Loud, null, Cross.Deflate(2), 3, 3);
            var (x, y) = (Cross.Center.X, Cross.Center.Y);
            foreach (int side in new[] { -1, 1 }) dc.DrawLine(_overCross ? CrossOver : CrossLine, new(x - 4.5, y - 4.5 * side), new(x + 4.5, y + 4.5 * side));
        }
        if (_tool != WaveTool.Stretch || stop > width) return;
        double middle = Top + (box.Bottom - Top) / 2;
        dc.DrawRectangle(BoxHeld.Brush, null, new Rect(stop - 6, middle - 26, 12, 52), 5, 5);
        foreach (int side in new[] { -1, 1 }) dc.DrawLine(Grip, new(stop + side * 2, middle - 10), new(stop + side * 2, middle + 10));
    }

    static readonly IPen CrossLine = new Pen(Loud, 2, lineCap: PenLineCap.Round), CrossOver = new Pen(Brushes.White, 2, lineCap: PenLineCap.Round);
    static readonly IPen Grip = new Pen(Back, 1.5);
    static readonly IBrush PointFill = new SolidColorBrush(Color.Parse("#7FB8FF"));
    static readonly IPen VolumeLine = new Pen(PointFill, 2), PointEdge = new Pen(Brushes.White, 1.5);

    void DrawEnvelope(DrawingContext dc, SoundData sound, double width)
    {
        // Only the points in sight and the ones next to them, because far away places are too much for the drawing.
        double left = Math.Max(0, First), right = Math.Min(Length, First + Shown);
        EnvelopePoint[] seen = [.. _points.Where(p => p.At >= left && p.At <= right)];
        (double At, float Gain)[] line = [(left, SoundEdit.GainAt(_points, left)), .. seen.Select(p => ((double)p.At, p.Gain)), (right, SoundEdit.GainAt(_points, right))];
        for (int c = 0; c < sound.Channels.Length; c++)
            foreach (int side in new[] { -1, 1 })
            {
                Point Place(double at, float gain) => PlaceOf(at, gain, c, side);
                for (int i = 1; i < line.Length; i++) dc.DrawLine(VolumeLine, Place(line[i - 1].At, line[i - 1].Gain), Place(line[i].At, line[i].Gain));
                foreach (var p in seen) dc.DrawEllipse(PointFill, PointEdge, Place(p.At, p.Gain), 5, 5);
            }
        if (_held < 0) return;
        var (at, times) = _points[_held];
        var text = Text(times == 0 ? "silent" : $"{(20 * Math.Log10(times)).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture)} dB");
        double x = XOf(at) + 12;
        if (x + text.Width > width) x -= text.Width + 24;
        double y = PlaceOf(at, times).Y;
        dc.FillRectangle(Back, new Rect(x - 4, y - 2, text.Width + 8, text.Height + 4), 4);
        dc.DrawText(text, new(x, y));
    }

    void DrawRuler(DrawingContext dc, SoundData sound, double width, double height)
    {
        double perPixel = Shown / sound.Rate / Math.Max(1, width);
        double step = new[] { 0.001, 0.002, 0.005, 0.01, 0.02, 0.05, 0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120 }.FirstOrDefault(s => s / perPixel >= 75, 300);
        int decimals = step >= 1 ? 0 : step >= 0.1 ? 1 : step >= 0.01 ? 2 : 3;
        for (long i = (long)Math.Max(0, Math.Ceiling(First / sound.Rate / step)); i * step * sound.Rate <= First + Shown; i++)
        {
            double x = XOf(i * step * sound.Rate);
            dc.DrawLine(Lines, new(x, 0), new(x, height));
            if (x < width - 40) dc.DrawText(Text(Time(i * step, decimals), 11), new(x + 4, 4));
        }
    }
}
