using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The curve of a sound. Drag to select, turn the wheel to move, and with Ctrl to zoom. With the envelope tool, dragging moves the points of the volume.</summary>
public sealed class WaveView : Control
{
    const double Ruler = 22;
    static readonly IBrush Back = new SolidColorBrush(Color.Parse("#111316")), Wave = new SolidColorBrush(Color.Parse("#3CCB7F")), Loud = new SolidColorBrush(Color.Parse("#EF5350")),
        Marked = new SolidColorBrush(Color.Parse("#27507A"), 0.75);
    static readonly IPen Lines = new Pen(Ui.Line), Edge = new Pen(Ui.Accent), CursorLine = new Pen(Brushes.White, 1.5), PlayLine = new Pen(new SolidColorBrush(Color.Parse("#FFB454")), 2);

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

    public event Action? SelectionChanged;
    public event Action? ViewChanged;
    /// <summary>A point was made, moved or taken away.</summary>
    public event Action<IReadOnlyList<EnvelopePoint>>? EnvelopeChanged;

    bool _envelope;
    /// <summary>The envelope tool is in use. Dragging along the times on top still selects.</summary>
    public bool Envelope
    {
        get => _envelope;
        set
        {
            _envelope = value;
            LetGo();
            Cursor = new Cursor(value ? StandardCursorType.Hand : StandardCursorType.Ibeam);
        }
    }
    /// <summary>False while something else is being done with the sound.</summary>
    public bool CanChange { get; set; }

    public WaveView()
    {
        ClipToBounds = true;
        MinHeight = 120;
        Focusable = true;
        FocusAdorner = null;
        Cursor = new Cursor(StandardCursorType.Ibeam);
        PointerPressed += (_, e) =>
        {
            if (Length == 0 || _live != null) return;
            var (mouse, where) = (e.GetCurrentPoint(this).Properties, e.GetPosition(this));
            if (_envelope && where.Y > Ruler)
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
            int at = SampleAt(e.GetPosition(this).X);
            // Shift moves the nearer end of the selection.
            _fixed = !e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? at : Math.Abs(at - From) < Math.Abs(at - To) ? To : From;
            _selecting = true;
            e.Pointer.Capture(this);
            Select(_fixed, at);
        };
        PointerMoved += (_, e) =>
        {
            if (e.Pointer.Captured != this) return;
            var where = e.GetPosition(this);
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
        PointerReleased += (_, e) =>
        {
            bool changed = _held >= 0 && !_points.SequenceEqual(_kept);
            (_held, _selecting) = (-1, false);
            e.Pointer.Capture(null);
            InvalidateVisual();
            if (changed) EnvelopeChanged?.Invoke([.. _points]);
        };
        PointerCaptureLost += (_, _) => { if (_held >= 0) LetGo(); };
        PointerWheelChanged += (_, e) =>
        {
            if (Length == 0) return;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) Zoom(Math.Pow(0.8, e.Delta.Y), e.GetPosition(this).X);
            else Look(First - (e.Delta.X + e.Delta.Y) * Shown / 10, Shown);
            e.Handled = true;
        };
    }

    int SampleAt(double x) => (int)Math.Clamp(Math.Round(First + x / Math.Max(1, Bounds.Width) * Shown), 0, Length);
    double XOf(double sample) => (sample - First) / Shown * Bounds.Width;

    /// <summary>Puts the points back as they were before the dragging.</summary>
    void LetGo()
    {
        (_held, _points) = (-1, [.. _kept]);
        InvalidateVisual();
    }

    /// <summary>How far from the middle of its channel a point is: the middle is silent, halfway changes nothing.</summary>
    float GainAt(double y)
    {
        double lane = (Bounds.Height - Ruler) / (_sound?.Channels.Length ?? 1), half = lane / 2 - 4;
        double inside = Math.Clamp(y - Ruler, 0, Bounds.Height - Ruler - 0.01) % lane;
        double gain = Math.Clamp(Math.Abs(inside - lane / 2) / Math.Max(1, half), 0, 1) * SoundEdit.MostGain;
        return Math.Abs(gain - 1) < 0.04 ? 1 : gain < 0.03 ? 0 : (float)gain;
    }

    int NearPoint(double x)
    {
        var near = _points.Index().Where(p => Math.Abs(XOf(p.Item.At) - x) <= 8).OrderBy(p => Math.Abs(XOf(p.Item.At) - x)).ToList();
        return near.Count > 0 ? near[0].Index : -1;
    }

    /// <param name="whole">Shows all of it. Otherwise the view stays where it is, as well as it can.</param>
    public void Show(SoundData? sound, SoundPeaks? peaks, int from, int to, bool whole, SoundPeaks? plain = null, IReadOnlyList<EnvelopePoint>? points = null)
    {
        bool all = whole || Length == 0 || Shown >= Length;
        (_sound, _peaks, _plain, _kept) = (sound, peaks, plain, points ?? []);
        LetGo();
        if (all) Look(0, Length);
        else Look(First, Shown);
        Select(from, to);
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

    public void Look(double first, double shown)
    {
        Shown = Math.Clamp(shown, Math.Min(50, Math.Max(1, Length)), Math.Max(1, Length));
        First = Math.Clamp(first, 0, Math.Max(0, Length - Shown));
        ViewChanged?.Invoke();
        InvalidateVisual();
    }

    /// <param name="at">The place in the view that stays put. Without one it is the cursor, or the middle when that does not show.</param>
    public void Zoom(double times, double? at = null)
    {
        double middle = (From + To) / 2.0, x = at ?? (middle >= First && middle <= First + Shown ? XOf(middle) : Bounds.Width / 2), part = x / Math.Max(1, Bounds.Width);
        double still = First + part * Shown, shown = Math.Clamp(Shown * times, Math.Min(50, Length), Length);
        Look(still - part * shown, shown);
    }

    static FormattedText Text(string s, double size = 12) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, Ui.Muted);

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
                dc.FillRectangle(level >= 0.99 ? Loud : Wave, new Rect(i * 3, middle - half, 2, 2 * half));
            }
            return;
        }
        if (_sound is not { Length: > 0 } sound || _peaks is not { } peaks)
        {
            var hint = Text("Press Record, or open a sound or a video", 15);
            dc.DrawText(hint, new((width - hint.Width) / 2, (height - hint.Height) / 2));
            return;
        }
        if (HasSelection) dc.FillRectangle(Marked, new Rect(Math.Max(-2, XOf(From)), Ruler, Math.Min(width + 2, XOf(To)) - Math.Max(-2, XOf(From)) is var w && w > 0 ? w : 0, height - Ruler));
        DrawRuler(dc, sound, width, height);
        double lane = (height - Ruler) / sound.Channels.Length, each = Shown / Math.Max(1, width);
        for (int c = 0; c < sound.Channels.Length; c++)
        {
            double middle = Ruler + lane * (c + 0.5), half = lane / 2 - 4;
            dc.DrawLine(Lines, new(0, middle), new(width, middle));
            for (int x = 0; x < width; x++)
            {
                int from = (int)(First + x * each), to = (int)(First + (x + 1) * each) + 1;
                if (from >= sound.Length) break;
                var (low, high) = (_envelope ? _plain ?? peaks : peaks).Between(c, from, to);
                if (_envelope && _points.Count > 0 && SoundEdit.GainAt(_points, First + (x + 0.5) * each) is var gain) (low, high) = (low * gain, high * gain);
                // Drawn over the edge it would run into the other channel.
                double top = middle - Math.Min(1, high) * half, bottom = middle - Math.Max(-1, low) * half;
                dc.FillRectangle(high > 1 || low < -1 ? Loud : Wave, new Rect(x, top, 1, Math.Max(1, bottom - top)));
            }
        }
        if (_envelope) DrawEnvelope(dc, sound, width, lane);
        if (HasSelection)
            foreach (int end in new[] { From, To }) dc.DrawLine(Edge, new(XOf(end), Ruler), new(XOf(end), height));
        else dc.DrawLine(CursorLine, new(XOf(From), Ruler), new(XOf(From), height));
        if (Playing is { } now) dc.DrawLine(PlayLine, new(XOf(now), 0), new(XOf(now), height));
    }

    static readonly IBrush PointFill = new SolidColorBrush(Color.Parse("#7FB8FF"));
    static readonly IPen VolumeLine = new Pen(PointFill, 2), PointEdge = new Pen(Brushes.White, 1.5);

    void DrawEnvelope(DrawingContext dc, SoundData sound, double width, double lane)
    {
        double half = lane / 2 - 4;
        // Only the points in sight and the ones next to them, because far away places are too much for the drawing.
        double left = First, right = First + Shown;
        EnvelopePoint[] seen = [.. _points.Where(p => p.At >= left && p.At <= right)];
        (double At, float Gain)[] line = [(left, SoundEdit.GainAt(_points, left)), .. seen.Select(p => ((double)p.At, p.Gain)), (right, SoundEdit.GainAt(_points, right))];
        for (int c = 0; c < sound.Channels.Length; c++)
            foreach (int side in new[] { -1, 1 })
            {
                double middle = Ruler + lane * (c + 0.5);
                Point Place(double at, float gain) => new(XOf(at), middle + side * gain / SoundEdit.MostGain * half);
                for (int i = 1; i < line.Length; i++) dc.DrawLine(VolumeLine, Place(line[i - 1].At, line[i - 1].Gain), Place(line[i].At, line[i].Gain));
                foreach (var p in seen) dc.DrawEllipse(PointFill, PointEdge, Place(p.At, p.Gain), 5, 5);
            }
        if (_held < 0) return;
        var (at, times) = _points[_held];
        var text = Text(times == 0 ? "silent" : $"{(20 * Math.Log10(times)).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture)} dB");
        double x = XOf(at) + 12;
        if (x + text.Width > width) x -= text.Width + 24;
        double y = Ruler + lane / 2 - times / SoundEdit.MostGain * half;
        dc.FillRectangle(Back, new Rect(x - 4, y - 2, text.Width + 8, text.Height + 4), 4);
        dc.DrawText(text, new(x, y));
    }

    void DrawRuler(DrawingContext dc, SoundData sound, double width, double height)
    {
        double perPixel = Shown / sound.Rate / Math.Max(1, width);
        double step = new[] { 0.001, 0.002, 0.005, 0.01, 0.02, 0.05, 0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120 }.FirstOrDefault(s => s / perPixel >= 75, 300);
        int decimals = step >= 1 ? 0 : step >= 0.1 ? 1 : step >= 0.01 ? 2 : 3;
        for (long i = (long)Math.Ceiling(First / sound.Rate / step); i * step * sound.Rate <= First + Shown; i++)
        {
            double x = XOf(i * step * sound.Rate);
            dc.DrawLine(Lines, new(x, 0), new(x, height));
            if (x < width - 40) dc.DrawText(Text(Time(i * step, decimals), 11), new(x + 4, 4));
        }
    }
}
