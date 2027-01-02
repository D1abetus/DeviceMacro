using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <summary>A line that helps to put things in the same place. It is not in the ready image.</summary>
/// <param name="Upright">It goes from the top down, and At is counted from the left.</param>
public readonly record struct Guide(bool Upright, int At)
{
    /// <summary>The guides after the image was turned or cut. Those that are not straight any more, or are outside, go away.</summary>
    public static ImmutableArray<Guide> Through(ImmutableArray<Guide> all, SKMatrix m, int width, int height) => all.IsEmpty ? all : [.. all.Select(g =>
    {
        SKPoint a = m.MapPoint(g.Upright ? new(g.At, 0) : new(0, g.At)), b = m.MapPoint(g.Upright ? new(g.At, 100) : new(100, g.At));
        return MathF.Abs(a.X - b.X) < 0.01f ? new Guide(true, (int)MathF.Round(a.X)) : MathF.Abs(a.Y - b.Y) < 0.01f ? new Guide(false, (int)MathF.Round(a.Y)) : new(true, -1);
    }).Where(g => g.At >= 0 && g.At <= (g.Upright ? width : height))];
}

/// <summary>Rulers, guides and the grid, and how things stick to them and to each other.</summary>
public sealed partial class ImageView
{
    const double RulerSize = 20, SnapNear = 7;
    static readonly IPen GuideLine = new Pen(new SolidColorBrush(Color.Parse("#3D9BE9")), 1), SnapLine = new Pen(new SolidColorBrush(Color.Parse("#FF4FA3")), 1),
        GridDark = new Pen(new SolidColorBrush(Color.Parse("#48000000")), 1), GridLight = new Pen(new SolidColorBrush(Color.Parse("#48FFFFFF")), 1), Tick = new Pen(new SolidColorBrush(Color.Parse("#5A6470")), 1);
    static readonly IBrush RulerBack = new SolidColorBrush(Color.Parse("#1B1F24"));

    bool _rulers, _grid;
    int _gridSize = 50;

    public bool Rulers
    {
        get => _rulers;
        set
        {
            if (_rulers == value) return;
            _rulers = value;
            if (_fit) Fit();
            else Keep();
        }
    }

    public bool Grid
    {
        get => _grid;
        set { _grid = value; InvalidateVisual(); }
    }

    /// <summary>In pixels of the image.</summary>
    public int GridSize
    {
        get => _gridSize;
        set { _gridSize = Math.Clamp(value, 2, 5000); InvalidateVisual(); }
    }

    /// <summary>What moves sticks to edges and middles. Ctrl stops it for a while.</summary>
    public bool Snaps { get; set; } = true;

    /// <summary>The room that the rulers take.</summary>
    double Inset => _rulers ? RulerSize : 0;

    /// <summary>The grid that is seen. From far away only some of its lines are.</summary>
    double GridStep
    {
        get
        {
            double step = _gridSize;
            while (step * _zoom < 8) step *= 2;
            return step;
        }
    }

    // --- what shows --------------------------------------------------------------------

    void Aids(DrawingContext dc, ImageDoc d, Rect all)
    {
        if (_grid)
        {
            double step = GridStep;
            for (double x = Math.Max(1, Math.Ceiling(-_at.X / _zoom / step)) * step; x < d.Width && x * _zoom + _at.X < Bounds.Width; x += step) Both(x, true);
            for (double y = Math.Max(1, Math.Ceiling(-_at.Y / _zoom / step)) * step; y < d.Height && y * _zoom + _at.Y < Bounds.Height; y += step) Both(y, false);
        }
        foreach (var (i, g) in d.Guides.Index())
            if (_guide?.Index != i) Across(GuideLine, g.Upright, g.At);
        if (_guide is { At: { } at } moved) Across(GuideLine, moved.Upright, at);
        foreach (var (upright, place) in _stuck) Across(SnapLine, upright, place);

        // A dark line beside a light one is seen on every color.
        void Both(double at, bool upright)
        {
            double p = Sharp(at * _zoom + (upright ? _at.X : _at.Y)), thin = 1 / Dense;
            if (upright) { dc.DrawLine(GridDark, new(p, all.Top), new(p, all.Bottom)); dc.DrawLine(GridLight, new(p + thin, all.Top), new(p + thin, all.Bottom)); }
            else { dc.DrawLine(GridDark, new(all.Left, p), new(all.Right, p)); dc.DrawLine(GridLight, new(all.Left, p + thin), new(all.Right, p + thin)); }
        }

        void Across(IPen pen, bool upright, double at)
        {
            double p = Sharp(at * _zoom + (upright ? _at.X : _at.Y));
            dc.DrawLine(pen, upright ? new(p, 0) : new(0, p), upright ? new(p, Bounds.Height) : new(Bounds.Width, p));
        }
    }

    void DrawRulers(DrawingContext dc)
    {
        if (!_rulers) return;
        dc.FillRectangle(RulerBack, new Rect(0, 0, Bounds.Width, RulerSize));
        dc.FillRectangle(RulerBack, new Rect(0, 0, RulerSize, Bounds.Height));
        // Numbers have room when they are this far from each other.
        double most = 64 / _zoom, ten = Math.Pow(10, Math.Floor(Math.Log10(most))), big = Math.Max(1, new[] { 1, 2, 5, 10 }.Select(n => n * ten).First(n => n >= most));
        double small = big >= 10 ? big / 10 : 1;
        Side(true);
        Side(false);
        dc.FillRectangle(RulerBack, new Rect(0, 0, RulerSize, RulerSize));
        dc.DrawLine(Tick, new(0, RulerSize - 0.5), new(Bounds.Width, RulerSize - 0.5));
        dc.DrawLine(Tick, new(RulerSize - 0.5, 0), new(RulerSize - 0.5, Bounds.Height));
        if (_mouse is not { } m) return;
        if (m.X > RulerSize) dc.DrawLine(Accent, new(Sharp(m.X), 0), new(Sharp(m.X), RulerSize));
        if (m.Y > RulerSize) dc.DrawLine(Accent, new(0, Sharp(m.Y)), new(RulerSize, Sharp(m.Y)));

        void Side(bool top)
        {
            double zero = top ? _at.X : _at.Y, end = top ? Bounds.Width : Bounds.Height;
            for (double i = Math.Floor((RulerSize - zero) / _zoom / small); i * small * _zoom + zero < end; i++)
            {
                double value = i * small, p = Sharp(value * _zoom + zero);
                long parts = (long)Math.Round(big / small), part = ((long)i % parts + parts) % parts;
                double length = part == 0 ? RulerSize : part * 2 == parts ? 8 : 4;
                dc.DrawLine(Tick, top ? new(p, RulerSize - length) : new(RulerSize - length, p), top ? new(p, RulerSize) : new(RulerSize, p));
                if (part != 0) continue;
                var text = new FormattedText(Math.Round(value).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Inter"), 10, Ui.DarkMuted);
                if (top) dc.DrawText(text, new(p + 3, 0));
                else
                {
                    using var _ = dc.PushTransform(Matrix.CreateRotation(-Math.PI / 2) * Matrix.CreateTranslation(0, p - 3));
                    dc.DrawText(text, default);
                }
            }
        }
    }

    // --- guides with the mouse ---------------------------------------------------------

    /// <summary>The guide that is dragged. Index is -1 for a new one, and no place means that it goes away.</summary>
    (int Index, bool Upright, int? At)? _guide;

    /// <summary>A guide begins from a ruler, and the move tool takes an older one.</summary>
    (int Index, bool Upright, int? At)? GuideAt(Point p)
    {
        if (_doc is not { } d || _writing != null) return null;
        if (_rulers && (p.X < RulerSize || p.Y < RulerSize)) return p.X < RulerSize && p.Y < RulerSize ? null : (-1, p.X < RulerSize, null);
        if (_tool != ImageTool.Move || HandleAt(p) != null) return null;
        int near = Enumerable.Range(0, d.Guides.Length).FirstOrDefault(i => d.Guides[i] is var g && Math.Abs(g.At * _zoom + (g.Upright ? _at.X - p.X : _at.Y - p.Y)) <= 3, -1);
        return near < 0 ? null : (near, d.Guides[near].Upright, d.Guides[near].At);
    }

    bool OnRuler(Point p) => _rulers && (p.X < RulerSize || p.Y < RulerSize);

    void DragGuide(ImageDoc d, SKPoint p, bool sticks)
    {
        var g = _guide!.Value;
        float at = g.Upright ? p.X : p.Y;
        if (sticks && Nearest(Targets(d, [], false, g.Upright), at) is { } edge) at = edge;
        int place = (int)MathF.Round(at);
        bool gone = place < 0 || place > (g.Upright ? d.Width : d.Height) || _mouse is { } m && _rulers && (g.Upright ? m.X : m.Y) < RulerSize;
        _guide = g with { At = gone ? null : place };
    }

    void EndGuide(ImageDoc d)
    {
        var (index, upright, at) = _guide!.Value;
        var all = index < 0 ? d.Guides : d.Guides.RemoveAt(index);
        if (at is { } place && !all.Contains(new(upright, place))) all = all.Add(new(upright, place));
        if (index < 0 && at == null || index >= 0 && at == d.Guides[index].At) return;
        Edited?.Invoke(d with { Guides = all }, index < 0 ? "Add a guide" : at == null ? "Remove a guide" : "Move a guide");
    }

    // --- sticking ----------------------------------------------------------------------

    /// <summary>The lines that something sticks to now. They are shown while the mouse is down.</summary>
    readonly List<(bool Upright, float At)> _stuck = [];
    static readonly ConditionalWeakTable<SKBitmap, Tuple<SKRect>> Filled = [];
    /// <summary>Places on one side that things stick to. They are the same as long as the mouse is down.</summary>
    readonly Dictionary<(bool All, bool Upright), List<float>> _targets = [];

    static SKRect BoxOf(ImageLayer l) => l.Mark is { } m ? m.Bounds : l.Pixels is { } p ? Filled.GetValue(p, b => Tuple.Create((SKRect)Pixel.Bounds(b))).Item1 : SKRect.Empty;

    /// <param name="moving">The layers that move, which are not places for themselves.</param>
    /// <param name="aids">Only the edges of the image and the guides, and not the other layers.</param>
    List<float> Targets(ImageDoc d, IEnumerable<int> moving, bool aids, bool upright)
    {
        if (_targets.TryGetValue((!aids, upright), out var all)) return all;
        int size = upright ? d.Width : d.Height;
        all = [0, size];
        for (int i = 0; i < d.Guides.Length; i++) if (d.Guides[i].Upright == upright && _guide?.Index != i) all.Add(d.Guides[i].At);
        if (!aids)
        {
            all.Add(size / 2f);
            foreach (var box in d.Layers.Where((l, i) => l.Visible && !moving.Contains(i)).Select(BoxOf))
                if (box is { Width: > 0, Height: > 0 }) all.AddRange(upright ? [box.Left, box.MidX, box.Right] : [box.Top, box.MidY, box.Bottom]);
        }
        return _targets[(!aids, upright)] = all;
    }

    float? Nearest(List<float> places, float at)
    {
        float near = (float)(SnapNear / _zoom);
        float? best = null;
        void Try(float place) { if (Math.Abs(place - at) is var far && far <= near) (near, best) = (far, place); }
        foreach (float p in places) Try(p);
        // The grid gives way to what is as near.
        if (_grid && best == null) Try((float)(Math.Round(at / GridStep) * GridStep));
        return best;
    }

    /// <summary>How much a box still moves so that one of its edges, or its middle, is where something else has one.</summary>
    SKPoint Stick(ImageDoc d, SKRect box, IEnumerable<int> moving, bool aids = false)
    {
        float One(bool upright, params float[] edges)
        {
            var places = Targets(d, moving, aids, upright);
            float? by = null;
            foreach (float e in edges)
                if (Nearest(places, e) is { } to && (by == null || Math.Abs(to - e) < Math.Abs(by.Value))) by = to - e;
            if (by is not { } b) return 0;
            foreach (float e in edges)
                if (Nearest(places, e + b) is { } to && Math.Abs(to - e - b) < 0.05f && !_stuck.Contains((upright, to))) _stuck.Add((upright, to));
            return b;
        }
        return new(One(true, box.Left, box.Right, box.MidX), One(false, box.Top, box.Bottom, box.MidY));
    }

    /// <summary>A move by the mouse, which sticks.</summary>
    (float X, float Y) Stuck(ImageDoc d, SKRect box, float dx, float dy, IEnumerable<int> moving, KeyModifiers keys, bool aids = false)
    {
        if (!Snaps || keys.HasFlag(KeyModifiers.Control)) return (dx, dy);
        box.Offset(dx, dy);
        var more = Stick(d, box, moving, aids);
        return (dx + more.X, dy + more.Y);
    }

    /// <summary>A place under the mouse, such as the corner of a new shape.</summary>
    SKPoint Stuck(ImageDoc d, SKPoint p, IEnumerable<int> moving, KeyModifiers keys, bool aids = false, bool x = true, bool y = true)
    {
        if (!Snaps || keys.HasFlag(KeyModifiers.Control)) return p;
        if (x && Nearest(Targets(d, moving, aids, true), p.X) is { } left) { p.X = left; _stuck.Add((true, left)); }
        if (y && Nearest(Targets(d, moving, aids, false), p.Y) is { } top) { p.Y = top; _stuck.Add((false, top)); }
        return p;
    }

    /// <summary>A box whose side or corner is dragged. A corner that keeps the shape sticks with the edge that is nearer.</summary>
    SKRect StuckSides(ImageDoc d, SKRect from, (int X, int Y) side, float dx, float dy, bool free, KeyModifiers keys)
    {
        var to = Dragged(from, side, dx, dy, free);
        if (!Snaps || keys.HasFlag(KeyModifiers.Control)) return to;
        float ex = side.X < 0 ? to.Left : to.Right, ey = side.Y < 0 ? to.Top : to.Bottom;
        float? x = side.X == 0 ? null : Nearest(Targets(d, [d.Active], false, true), ex), y = side.Y == 0 ? null : Nearest(Targets(d, [d.Active], false, false), ey);
        if (side.X != 0 && side.Y != 0 && !free && x != null && y != null) { if (Math.Abs(x.Value - ex) <= Math.Abs(y.Value - ey)) y = null; else x = null; }
        if (x == null && y == null) return to;
        if (x is { } left)
        {
            dx = left - (side.X < 0 ? from.Left : from.Right);
            _stuck.Add((true, left));
        }
        if (y is { } top)
        {
            dy = top - (side.Y < 0 ? from.Top : from.Bottom);
            _stuck.Add((false, top));
        }
        if (side.X != 0 && side.Y != 0 && !free)
        {
            // The other edge follows, or it would decide the size.
            if (x != null) dy = side.Y * ((from.Width + side.X * dx) / from.Width - 1) * from.Height;
            else dx = side.X * ((from.Height + side.Y * dy) / from.Height - 1) * from.Width;
        }
        return Dragged(from, side, dx, dy, free);
    }
}
