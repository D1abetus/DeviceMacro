using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace DeviceMacro.App.Images;

public enum ImageTool { Move, Pan, SelectBox, SelectEllipse, Lasso, Wand, MoveSelection, Crop, Picker, Brush, Eraser, Fill, Text, Arrow, Line, Rectangle, Ellipse, Figure, Step, Bubble, Highlight, Hide, Clone, Heal, Gradient }

/// <summary>How the size of a selection is decided while it is drawn.</summary>
public enum SelectSize { Any, Fixed, Ratio }

/// <summary>Where Blur and pixelate is used: under a brush, in a box, or on the whole layer.</summary>
public enum HideWith { Pen, Box, Layer }

/// <summary>What the tools use. They keep it until the app closes.</summary>
public sealed class ImageSettings
{
    public SKColor Color { get; set; } = new(0xEF, 0x53, 0x50);
    public SKColor MarkerColor { get; set; } = new(0xFF, 0xE9, 0x3B);
    public int BrushSize { get; set; } = 24;
    public int LineSize { get; set; } = 6;
    /// <summary>In percent.</summary>
    public int Opacity { get; set; } = 100;
    public int Hardness { get; set; } = 80;
    public int Tolerance { get; set; } = 15;
    public bool Touching { get; set; } = true;
    public SelectHow How { get; set; }
    public SelectSize Size { get; set; }
    /// <summary>In pixels for a fixed size, and as parts of each other for a fixed shape.</summary>
    public (int Width, int Height) FixedSize { get; set; } = (400, 300);
    public (int Width, int Height) FixedRatio { get; set; } = (16, 9);
    /// <summary>The eraser is a box instead of a circle.</summary>
    public bool SquareEraser { get; set; }
    public HideWith HideWith { get; set; }
    /// <summary>Blurs instead of making squares.</summary>
    public bool Blurs { get; set; }
    public int FontSize { get; set; } = 32;
    public string Font { get; set; } = "";
    public Letters Letters { get; set; }
    /// <summary>What the next numbered steps look like.</summary>
    public StepShape Shape { get; set; }
    /// <summary>What the Shapes tool draws, and how many quarters it is turned.</summary>
    public Figure Figure { get; set; } = Figure.Triangle;
    public int Quarters { get; set; }
    public bool Filled { get; set; }
    /// <summary>Where a gradient ends.</summary>
    public SKColor SecondColor { get; set; } = new(0x3D, 0x9B, 0xE9);
    /// <summary>The gradient ends in nothing instead of the second color.</summary>
    public bool Fades { get; set; }
    /// <summary>The gradient goes around its beginning instead of along a line.</summary>
    public bool Round { get; set; }
    public int Strength { get; set; } = 12;
    /// <summary>Width divided by height for cropping. 0 is free.</summary>
    public double Ratio { get; set; }
}

/// <summary>Shows the image, and has the tools that are used on it with the mouse.</summary>
public sealed partial class ImageView : Control
{
    static readonly IBrush Dark = new SolidColorBrush(Color.Parse("#111316")), Shade = new SolidColorBrush(Color.Parse("#99000000"));
    /// <summary>Around the image, for the squares that change the size of the canvas.</summary>
    const double Room = 56, CanvasGap = 12;
    static readonly IPen Accent = new Pen(new SolidColorBrush(Color.Parse("#2EC4D6")), 1.5);
    static readonly Lazy<IBrush> Checks = new(MakeChecks);
    const double HandleSize = 9, Least = 0.02, Most = 32;

    WriteableBitmap? _frame;
    ImageDoc? _doc, _shown;
    double _zoom = 1;
    Point _at;
    bool _fit = true;
    /// <summary>A small image stays where it is, instead of in the middle, after it or its edge was dragged.</summary>
    bool _free;
    /// <summary>What each image was before its edge was dragged, and how far its corner moved, so that undoing keeps it in its place too.</summary>
    readonly ConditionalWeakTable<object, Tuple<WeakReference, Point>> _dragged = [];
    Point? _mouse;
    ImageTool _tool = ImageTool.Move;

    public ImageSettings Settings { get; } = new();
    /// <summary>The brush changes the mask of the layer instead of its pixels.</summary>
    public bool OnMask { get; set; }
    /// <summary>The tools wait, while something is chosen for the whole image beside it.</summary>
    public bool Locked { get; set; }

    /// <summary>An edit that is ready, and its name for Undo.</summary>
    public event Action<ImageDoc, string>? Edited;
    public event Action<SKColor>? Picked;
    /// <summary>A text is to be written. The mark is not in the image yet when the flag is set.</summary>
    public event Action<Mark, bool>? TextAsked;
    /// <summary>The text that is being written was moved, turned or stretched.</summary>
    public event Action<Mark>? WritingChanged;
    /// <summary>A click outside ends the writing.</summary>
    public event Action? WritingDone;
    /// <summary>The selection changes again because of the same click of the magic wand.</summary>
    public event Action<ImageDoc>? Reselected;
    public event Action<string, bool>? Said;
    public event Action? ViewChanged;
    public event Action? CropChanged;
    /// <summary>A layer was chosen by clicking it in the image.</summary>
    public event Action<int>? Chosen;

    public ImageView()
    {
        (ClipToBounds, Focusable) = (true, true);
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
    }

    public double Zoomed => _zoom;
    /// <summary>The pixel under the mouse, or null when it is not on the image.</summary>
    public (int X, int Y)? Under => _doc is { } d && _mouse is { } m && ToImage(m) is var p && p.X >= 0 && p.Y >= 0 && p.X < d.Width && p.Y < d.Height ? ((int)p.X, (int)p.Y) : null;
    /// <summary>The box that was drawn with the crop tool.</summary>
    public SKRectI? CropBox { get; private set; }

    public ImageTool Tool
    {
        get => _tool;
        set
        {
            if (_tool == value) return;
            Cancel();
            _tool = value;
            SetCursor();
            InvalidateVisual();
        }
    }

    // --- what shows --------------------------------------------------------------------

    /// <summary>Shows a version of the image. Null when nothing is open.</summary>
    public void Show(ImageDoc? doc)
    {
        bool other = doc?.Width != _doc?.Width || doc?.Height != _doc?.Height;
        Cancel();
        if (!ReferenceEquals(doc?.Layers, _doc?.Layers)) _whole = null;
        var moved = other ? Dragged(_doc, doc) ?? -Dragged(doc, _doc) : null;
        _doc = doc;
        Paint(doc);
        if (moved is { } by)
        {
            _at += by * _zoom;
            (_fit, _free) = (false, true);
            Keep();
        }
        else if (other) Fit();
        InvalidateVisual();
    }

    /// <summary>How far the corner moved, when one came from the other by dragging an edge of the canvas.</summary>
    Point? Dragged(ImageDoc? from, ImageDoc? to) => from != null && to != null && _dragged.TryGetValue(to.Layers, out var d) && ReferenceEquals(d.Item1.Target, from.Layers) ? d.Item2 : null;

    /// <summary>Shows something else for a while, without changing what the tools work on.</summary>
    public void Preview(ImageDoc? doc)
    {
        Paint(doc ?? _doc);
        InvalidateVisual();
    }

    void Paint(ImageDoc? doc, SKRectI? only = null)
    {
        _shown = doc;
        if (doc == null)
        {
            _frame?.Dispose();
            _frame = null;
            return;
        }
        if (_frame == null || _frame.PixelSize != new PixelSize(doc.Width, doc.Height))
        {
            _frame?.Dispose();
            _frame = new(new PixelSize(doc.Width, doc.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            only = null;
        }
        using var f = _frame.Lock();
        using var surface = SKSurface.Create(new SKImageInfo(doc.Width, doc.Height, SKColorType.Bgra8888, SKAlphaType.Premul), f.Address, f.RowBytes);
        if (only is { } r) surface.Canvas.ClipRect(r);
        surface.Canvas.Clear();
        doc.Draw(surface.Canvas);
        surface.Canvas.Flush();
    }

    /// <summary>The color that shows at a pixel of the image now.</summary>
    internal SKColor ColorAt(int x, int y)
    {
        using var f = _frame!.Lock();
        using var b = new SKBitmap();
        b.InstallPixels(new SKImageInfo(f.Size.Width, f.Size.Height, SKColorType.Bgra8888, SKAlphaType.Premul), f.Address, f.RowBytes);
        return b.GetPixel(x, y);
    }

    public void Fit()
    {
        if (_doc is not { } d || Bounds.Width < 1) return;
        _zoom = Math.Clamp(Math.Min(Math.Min((Bounds.Width - Inset - Room) / d.Width, (Bounds.Height - Inset - Room) / d.Height), 1), Least, Most);
        Middle();
        _fit = true;
    }

    /// <summary>What is seen of the image, to come back to it later.</summary>
    public (double Zoom, Point At, bool Fit, bool Free) Look
    {
        get => (_zoom, _at, _fit, _free);
        set
        {
            (_zoom, _at, _fit, _free) = value;
            if (_fit) Fit();
            else Keep();
        }
    }

    public void ZoomTo(double zoom, Point? around = null)
    {
        var p = around ?? new Point(Bounds.Width / 2, Bounds.Height / 2);
        var at = ToImage(p);
        _zoom = Math.Clamp(zoom, Least, Most);
        _at = new(p.X - at.X * _zoom, p.Y - at.Y * _zoom);
        _fit = false;
        Keep();
    }

    void Middle()
    {
        _free = false;
        if (_doc is { } d) _at = new((Bounds.Width + Inset - d.Width * _zoom) / 2, (Bounds.Height + Inset - d.Height * _zoom) / 2);
        Keep();
    }

    /// <summary>Some of the image always stays in sight. A small one is in the middle until it is dragged.</summary>
    void Keep()
    {
        if (_doc is not { } d) return;
        double Side(double at, double size, double room) => Inset + Within(at - Inset, size, room - Inset);
        double Within(double at, double size, double room) => _free ? Math.Clamp(at, Math.Min(0, 40 - size), Math.Max(0, room - 40)) : size <= room ? (room - size) / 2 : Math.Clamp(at, room * 0.5 - size, room * 0.5);
        _at = new(Side(_at.X, d.Width * _zoom, Bounds.Width), Side(_at.Y, d.Height * _zoom, Bounds.Height));
        RenderOptions.SetBitmapInterpolationMode(this, _zoom >= 2 ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality);
        InvalidateVisual();
        ViewChanged?.Invoke();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (_fit) Fit();
        else Keep();
    }

    public SKPoint ToImage(Point p) => new((float)((p.X - _at.X) / _zoom), (float)((p.Y - _at.Y) / _zoom));
    public Point ToView(SKPoint p) => new(p.X * _zoom + _at.X, p.Y * _zoom + _at.Y);
    Rect ToView(SKRect r) => new(ToView(new SKPoint(r.Left, r.Top)), ToView(new SKPoint(r.Right, r.Bottom)));

    static IBrush MakeChecks()
    {
        var tile = new WriteableBitmap(new PixelSize(16, 16), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var f = tile.Lock())
        using (var s = SKSurface.Create(new SKImageInfo(16, 16, SKColorType.Bgra8888, SKAlphaType.Premul), f.Address, f.RowBytes))
        {
            s.Canvas.Clear(new SKColor(0xFF, 0xFF, 0xFF));
            using var gray = new SKPaint { Color = new SKColor(0xD5, 0xD8, 0xDC) };
            s.Canvas.DrawRect(0, 0, 8, 8, gray);
            s.Canvas.DrawRect(8, 8, 8, 8, gray);
            s.Canvas.Flush();
        }
        return new ImageBrush(tile) { TileMode = TileMode.Tile, DestinationRect = new RelativeRect(0, 0, 16, 16, RelativeUnit.Absolute), Stretch = Stretch.None };
    }

    public override void Render(DrawingContext dc)
    {
        dc.FillRectangle(Dark, new Rect(Bounds.Size));
        if (_shown is not { } d || _frame == null)
        {
            var text = new FormattedText("Open, paste, capture or drop an image here", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Inter"), 17, Ui.DarkMuted);
            dc.DrawText(text, new((Bounds.Width - text.Width) / 2, (Bounds.Height - text.Height) / 2));
            return;
        }
        var all = ToView(new SKRect(0, 0, d.Width, d.Height));
        dc.FillRectangle(Checks.Value, all);
        dc.DrawImage(_frame, new Rect(0, 0, d.Width, d.Height), all);
        foreach (var f in Frames) dc.DrawRectangle(null, Found, ToView(f).Inflate(4), 3, 3);
        if (Locked || _doc == null)
        {
            DrawRulers(dc);
            return;
        }

        Aids(dc, _doc, all);
        if ((_tool == ImageTool.MoveSelection ? _pending ?? _doc : _doc).Selected is { } s && !(_moving is { Selection: true } || _groupMoves is { } g && g.Now.Any(m => m.Pixels?.Selection == true))) Ants(dc, s);
        if (_path is { Count: > 1 }) Dashed(dc, Line(_path.Select(ToView), false));
        if (_box is { Width: > 0, Height: > 0 } box && _tool is ImageTool.SelectBox or ImageTool.Hide) Dashed(dc, new RectangleGeometry(Sharp(ToView(_box!.Value))));
        if (_box is { } round && _tool == ImageTool.SelectEllipse) Dashed(dc, new EllipseGeometry(ToView(round)));
        if (_tool == ImageTool.MoveSelection && SelectionBox() is { } sel)
            foreach (var (p, _) in Squares(ToView(sel))) Square(dc, p);
        if (_tool == ImageTool.Crop && (_box ?? (CropBox is { } c ? (SKRect)c : null)) is { } keep)
        {
            var r = ToView(keep);
            foreach (var dark in new[] { new Rect(all.Left, all.Top, all.Width, Math.Max(0, r.Top - all.Top)), new Rect(all.Left, r.Bottom, all.Width, Math.Max(0, all.Bottom - r.Bottom)), new Rect(all.Left, r.Top, Math.Max(0, r.Left - all.Left), r.Height), new Rect(r.Right, r.Top, Math.Max(0, all.Right - r.Right), r.Height) })
                dc.FillRectangle(Shade, dark);
            dc.DrawRectangle(null, Accent, r);
        }
        if (Shown is { Kind: MarkKind.Text } words && (_writing != null || _tool == ImageTool.Move && !_doc.Many)) TextFrame(dc, words);
        else if (_tool == ImageTool.Move && HandleBox() is { } h)
        {
            dc.DrawRectangle(null, Accent, ToView(h));
            foreach (var (p, _) in Handles()) Square(dc, p);
        }
        if (_tool == ImageTool.Wand && Wand is { } w)
        {
            var p = ToView(w.At);
            dc.DrawRectangle(Brushes.White, BlackLine, Sharp(new Rect(p.X - 4, p.Y - 4, 8, 8)));
            var sign = WandSign(p);
            dc.DrawRectangle(Brushes.White, BlackLine, Sharp(sign), 3, 3);
            using var _ = dc.PushTransform(Matrix.CreateTranslation(sign.X + 3, sign.Y + 3));
            dc.DrawGeometry(null, BlackLine, MoveSign);
        }
        CanvasSquares(dc);
        if (_mouse is { } m && IsBrush && !_panning)
        {
            double radius = Math.Max(1, Settings.BrushSize * _zoom / 2);
            if (_tool == ImageTool.Eraser && Settings.SquareEraser)
            {
                var tip = new Rect(m.X - radius, m.Y - radius, 2 * radius, 2 * radius);
                dc.DrawRectangle(null, WhiteLine, tip);
                dc.DrawRectangle(null, BlackLine, tip.Inflate(1));
            }
            else
            {
                dc.DrawEllipse(null, WhiteLine, m, radius, radius);
                dc.DrawEllipse(null, BlackLine, m, radius + 1, radius + 1);
            }
        }
        if (_tool == ImageTool.Gradient && _down is { } begins && _pending != null)
        {
            Point a = ToView(begins), b = ToView(_last);
            dc.DrawLine(new Pen(Brushes.Black, 3), a, b);
            dc.DrawLine(WhiteLine, a, b);
            foreach (var p in new[] { a, b }) dc.DrawEllipse(Brushes.White, Accent, p, 5.5, 5.5);
        }
        if (_tool == ImageTool.Clone && CloneFrom() is { } from)
        {
            var p = ToView(from);
            dc.DrawLine(Accent, new(p.X - 8, p.Y), new(p.X + 8, p.Y));
            dc.DrawLine(Accent, new(p.X, p.Y - 8), new(p.X, p.Y + 8));
        }
        DrawRulers(dc);
    }

    static readonly IPen WhiteLine = new Pen(Brushes.White, 1), BlackLine = new Pen(Brushes.Black, 1), Found = new Pen(new SolidColorBrush(Color.Parse("#3CCB7F")), 3);
    static readonly Geometry MoveSign = Geometry.Parse("M6,0.5 V11.5 M0.5,6 H11.5 M4.5,2 L6,0.5 L7.5,2 M4.5,10 L6,11.5 L7.5,10 M2,4.5 L0.5,6 L2,7.5 M10,4.5 L11.5,6 L10,7.5");

    /// <summary>Boxes of the image that are shown with a frame, such as the codes that were found.</summary>
    public IReadOnlyList<SKRect> Frames { get; set; } = [];

    /// <summary>How many pixels of the screen there are in one of the window.</summary>
    double Dense => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
    /// <summary>To the middle of a pixel of the screen, so that a thin line is not spread over two.</summary>
    double Sharp(double v) => (Math.Floor(v * Dense) + 0.5) / Dense;
    Rect Sharp(Rect r) => new(new Point(Sharp(r.X), Sharp(r.Y)), new Point(Sharp(r.Right), Sharp(r.Bottom)));

    /// <summary>A thin line of black and white, which is seen on every color. The whole line is one shape, or each short part of it would begin with the same color.</summary>
    void Dashed(DrawingContext dc, Geometry line)
    {
        double thin = Math.Max(1, Math.Round(Dense)) / Dense;
        dc.DrawGeometry(null, new Pen(Brushes.White, thin), line);
        dc.DrawGeometry(null, new Pen(Brushes.Black, thin, new DashStyle([4, 4], 0)), line);
    }

    static StreamGeometry Line(IEnumerable<Point> points, bool closed)
    {
        var g = new StreamGeometry();
        using var to = g.Open();
        Draw(to, points, closed);
        return g;
    }

    static void Draw(StreamGeometryContext to, IEnumerable<Point> points, bool closed)
    {
        bool first = true;
        foreach (var p in points)
        {
            if (first) to.BeginFigure(p, false);
            else to.LineTo(p);
            first = false;
        }
        if (!first) to.EndFigure(closed);
    }

    (Selection Of, double Zoom, StreamGeometry Shape)? _ants;

    void Ants(DrawingContext dc, Selection s)
    {
        if (_ants is not { } a || a.Of != s || a.Zoom != _zoom)
        {
            var g = new StreamGeometry();
            using (var to = g.Open())
                foreach (var line in s.Contours)
                {
                    // Close up the pixels themselves are seen, and the line goes around each of them.
                    var corners = _zoom < 4 ? Selection.Smooth(line, 0.75f) : line;
                    Draw(to, corners.Select((p, i) =>
                    {
                        var (before, after) = (corners[(i + corners.Length - 1) % corners.Length], corners[(i + 1) % corners.Length]);
                        bool straight = before.X == p.X || before.Y == p.Y || after.X == p.X || after.Y == p.Y;
                        return straight ? new Point(Sharp(p.X * _zoom), Sharp(p.Y * _zoom)) : new Point(p.X * _zoom, p.Y * _zoom);
                    }), true);
                }
            _ants = a = (s, _zoom, g);
        }
        using var _ = dc.PushTransform(Matrix.CreateTranslation(Math.Round(_at.X * Dense) / Dense, Math.Round(_at.Y * Dense) / Dense));
        Dashed(dc, a.Shape);
    }

    static void Square(DrawingContext dc, Point p) => dc.DrawRectangle(Brushes.White, Accent, new Rect(p.X - HandleSize / 2, p.Y - HandleSize / 2, HandleSize, HandleSize), 2, 2);

    /// <summary>The corners and the middles of the sides, and which sides each of them moves: -1 is left or top, 1 right or bottom.</summary>
    static IEnumerable<(Point At, (int X, int Y) Side)> Squares(Rect r)
    {
        for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
                if ((x, y) != (0, 0)) yield return (new(r.Center.X + x * r.Width / 2, r.Center.Y + y * r.Height / 2), (x, y));
    }

    static (int X, int Y)? Hit(IEnumerable<(Point At, (int X, int Y) Side)> squares, Point p, double near = HandleSize) =>
        squares.Where(h => Math.Abs(h.At.X - p.X) <= near && Math.Abs(h.At.Y - p.Y) <= near).Select(h => ((int, int)?)h.Side).FirstOrDefault();

    // --- the size of the canvas --------------------------------------------------------

    /// <summary>The side of the canvas that is dragged, and the box of the image that it will be.</summary>
    ((int X, int Y) Side, SKRectI To)? _canvas;

    IEnumerable<(Point At, (int X, int Y) Side)> CanvasHandles() => _doc is { } d ? Squares(ToView(new SKRect(0, 0, d.Width, d.Height)).Inflate(CanvasGap)) : [];

    void CanvasSquares(DrawingContext dc)
    {
        if (_writing != null) return;
        foreach (var (p, _) in CanvasHandles()) dc.DrawRectangle(Brushes.White, CanvasEdge, Sharp(new Rect(p.X - 3.5, p.Y - 3.5, 7, 7)));
        if (_canvas is not var (_, to)) return;
        var r = ToView((SKRect)to);
        Dashed(dc, new RectangleGeometry(Sharp(r)));
        var size = new FormattedText($"{to.Width} x {to.Height}", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Inter"), 13, Brushes.White);
        var at = _mouse ?? r.BottomRight;
        var box = new Rect(Math.Clamp(at.X + 16, 0, Math.Max(0, Bounds.Width - size.Width - 12)), Math.Clamp(at.Y + 16, 0, Math.Max(0, Bounds.Height - size.Height - 8)), size.Width + 12, size.Height + 8);
        dc.DrawRectangle(new SolidColorBrush(Color.Parse("#E0202429")), null, box, 4, 4);
        dc.DrawText(size, new(box.X + 6, box.Y + 4));
    }
    static readonly IPen CanvasEdge = new Pen(new SolidColorBrush(Color.Parse("#5A6470")), 1);

    void DragCanvas(ImageDoc d, SKPoint p)
    {
        var (side, _) = _canvas!.Value;
        int dx = (int)MathF.Round(p.X - _down!.Value.X), dy = (int)MathF.Round(p.Y - _down.Value.Y);
        int left = side.X < 0 ? Math.Min(dx, d.Width - 1) : 0, right = side.X > 0 ? Math.Max(d.Width + dx, 1) : d.Width, top = side.Y < 0 ? Math.Min(dy, d.Height - 1) : 0, bottom = side.Y > 0 ? Math.Max(d.Height + dy, 1) : d.Height;
        _canvas = (side, new(left, top, right, bottom));
    }

    // --- writing -----------------------------------------------------------------------

    const double TextEdge = 9, TurnAway = 26;
    /// <summary>Stands for the handle that turns a text.</summary>
    static readonly (int, int) Turns = (0, -2);
    Mark? _writing;

    /// <summary>The text that is written on the image now. Its frame can be dragged meanwhile.</summary>
    public Mark? Writing
    {
        get => _writing;
        set
        {
            _writing = value;
            InvalidateVisual();
        }
    }

    Mark? Shown => _writing ?? ((_pending ?? _doc)?.Layer is { Visible: true } l ? l.Mark : null);

    /// <summary>A place of a text's frame in the window. The frame has some room around the letters.</summary>
    Point TextPoint(Mark m, double x, double y, double up = 0)
    {
        var f = m.Frame;
        double w = f.Width * _zoom, h = f.Height * _zoom, a = m.Angle * Math.PI / 180;
        double px = w / 2 + x * (w / 2 + TextEdge), py = h / 2 + y * (h / 2 + TextEdge) - up;
        var at = ToView(m.A);
        return new(at.X + px * Math.Cos(a) - py * Math.Sin(a), at.Y + px * Math.Sin(a) + py * Math.Cos(a));
    }

    IEnumerable<(Point At, (int X, int Y) Side)> TextHandles(Mark m)
    {
        yield return (TextPoint(m, 0, -1, TurnAway), Turns);
        for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
                if ((x, y) != (0, 0)) yield return (TextPoint(m, x, y), (x, y));
    }

    void TextFrame(DrawingContext dc, Mark m)
    {
        Dashed(dc, Line([TextPoint(m, -1, -1), TextPoint(m, 1, -1), TextPoint(m, 1, 1), TextPoint(m, -1, 1)], true));
        dc.DrawLine(WhiteLine, TextPoint(m, 0, -1), TextPoint(m, 0, -1, TurnAway));
        foreach (var (p, side) in TextHandles(m))
            if (side == Turns) dc.DrawEllipse(Brushes.White, Accent, p, 5.5, 5.5);
            else Square(dc, p);
    }

    /// <summary>On the frame or the room inside it, where the text is moved.</summary>
    bool OnFrame(Mark m, Point p)
    {
        var at = ToView(m.A);
        double a = -m.Angle * Math.PI / 180, x = p.X - at.X, y = p.Y - at.Y;
        return new Rect((m.Frame.Left - m.A.X) * _zoom, (m.Frame.Top - m.A.Y) * _zoom, m.Frame.Width * _zoom, m.Frame.Height * _zoom).Inflate(TextEdge + 4).Contains(new Point(x * Math.Cos(a) - y * Math.Sin(a), x * Math.Sin(a) + y * Math.Cos(a)));
    }

    // --- the magic wand ----------------------------------------------------------------

    sealed record WandPoint(SKPoint At, Selection? Before, SelectHow How, Selection? Now);
    WandPoint? _wand;
    /// <summary>All layers together, kept while the point moves.</summary>
    SKBitmap? _whole;

    /// <summary>The last click of the wand, as long as its selection is there.</summary>
    WandPoint? Wand => _wand is { Now: { } now } w && ((_pending ?? _doc)?.Selected == now) ? w : null;

    static Rect WandSign(Point p) => new(p.X + 11, p.Y + 11, 18, 18);

    Selection? Wanded(ImageDoc d, WandPoint w)
    {
        _whole ??= d.Render();
        return Selection.Join(w.Before, Selection.Wand(_whole, Math.Clamp((int)w.At.X, 0, d.Width - 1), Math.Clamp((int)w.At.Y, 0, d.Height - 1), Settings.Tolerance, Settings.Touching), w.How);
    }

    /// <summary>The settings of the wand changed, and so does what it selected last.</summary>
    public void Rewand()
    {
        if (_doc is not { } d || Wand is not { } w || _down != null) return;
        var now = Wanded(d, w);
        _wand = w with { Now = now };
        Reselected?.Invoke(d with { Selected = now });
    }

    // --- moving the selection ----------------------------------------------------------

    /// <summary>The selection as it was before it was moved, so that stretching it again does not wear it.</summary>
    (Selection From, SKRect To, Selection? Now)? _shape;

    SKRect? SelectionBox() => (_pending ?? _doc) is { } d ? SelectionBoxOf(d) : null;
    SKRect? SelectionBoxOf(ImageDoc d) => d.Selected is not { } s ? null : _shape is { } m && m.Now == s ? m.To : s.Bounds;

    void Reshape(ImageDoc d, SKRect to)
    {
        var from = _shape is { } old && old.Now == d.Selected ? old.From : d.Selected!;
        _shaped = (from, to, from.Moved(to));
    }
    (Selection From, SKRect To, Selection? Now)? _shaped;

    // --- moving and making bigger ------------------------------------------------------

    /// <summary>What the move tool has in its hand. The pixels are kept as they were, so moving again and again does not wear them.</summary>
    sealed class Floating
    {
        public required SKBitmap Source { get; init; }
        public SKBitmap? Rest { get; init; }
        public SKBitmap? Mask { get; init; }
        public Selection? Was { get; init; }
        public required SKRect From { get; init; }
        public SKRect To { get; set; }
        /// <summary>The pixels that came of it. When the layer has others, something else has changed them.</summary>
        public SKBitmap? Result { get; set; }
        public Selection? Now { get; set; }
        public bool Selection => Was != null;
        public Floating At(SKRect to) => new() { Source = Source, Rest = Rest, Mask = Mask, Was = Was, From = From, To = to, Result = Result, Now = Now };
    }
    Floating? _floating;
    Floating? _moving;

    /// <summary>Puts an image on a layer of its own, and it can be moved and made smaller without losing anything.</summary>
    /// <param name="whole">It keeps its own size also when it is bigger than the canvas. What is over the edges is there when it is moved.</param>
    public ImageDoc Place(ImageDoc on, SKBitmap image, string name, bool whole = false)
    {
        float fits = whole ? 1 : Math.Min(1, Math.Min((float)on.Width / image.Width, (float)on.Height / image.Height)), w = image.Width * fits, h = image.Height * fits;
        float left = MathF.Round((on.Width - w) / 2), top = MathF.Round((on.Height - h) / 2);
        var f = new Floating { Source = image, From = new(0, 0, image.Width, image.Height), To = new(left, top, left + w, top + h) };
        var doc = Made(on.Add(new() { Name = name, Pixels = image }) with { Selected = null }, f);
        f.Result = doc.Layer.Pixels;
        _floating = f;
        return doc;
    }

    Floating? Float() => _doc == null ? null : Float(_doc) is { } f ? _floating = f : null;

    Floating? Float(ImageDoc d)
    {
        if (d.Layer.Pixels is not { } pixels) return null;
        if (_held.Append(_floating).FirstOrDefault(f => f != null && f.Result == pixels && f.Now == d.Selected) is { } known) return known;
        var only = ImageEdit.Only(pixels, d.Selected);
        var from = Pixel.Bounds(only);
        if (from.IsEmpty) return null;
        return new()
        {
            Source = only, From = from, To = from, Was = d.Selected, Now = d.Selected, Mask = d.Selected == null ? d.Layer.Mask : null, Result = pixels,
            Rest = d.Selected is { } s ? ImageEdit.Fill(pixels, s, SKColors.Transparent) : null
        };
    }

    static SKBitmap Drawn(SKBitmap from, SKRect part, SKRect to, SKBitmap on, SKBlendMode mode = SKBlendMode.SrcOver)
    {
        using var canvas = new SKCanvas(on);
        bool same = part.Width == to.Width && part.Height == to.Height;
        using var paint = new SKPaint { FilterQuality = same ? SKFilterQuality.None : SKFilterQuality.High, IsAntialias = !same, Color = SKColors.White, BlendMode = mode };
        if (to.Width < part.Width / 2 && to.Height < part.Height / 2 && to.Width >= 1 && to.Height >= 1)
        {
            // Made smaller in halves first, or thin lines would be lost.
            using var cut = new SKBitmap();
            from.ExtractSubset(cut, SKRectI.Round(part));
            using var small = ImageEdit.Scaled(cut, (int)Math.Ceiling(to.Width), (int)Math.Ceiling(to.Height));
            canvas.DrawBitmap(small, to, paint);
        }
        else canvas.DrawBitmap(from, part, to, paint);
        return on;
    }

    static ImageDoc Made(ImageDoc d, Floating f)
    {
        var pixels = Drawn(f.Source, f.From, f.To, f.Rest != null ? Pixel.Copy(f.Rest) : Pixel.New(d.Width, d.Height));
        var layer = d.Layer with { Pixels = pixels, Mark = null };
        if (f.Mask != null) layer = layer with { Mask = Drawn(f.Mask, f.From, f.To, Pixel.NewMask(d.Width, d.Height, 255), SKBlendMode.Src) };
        d = d.With(layer);
        if (f.Was != null) d = d with { Selected = Selection.Of(Drawn(f.Was.Mask, f.From, f.To, Pixel.NewMask(d.Width, d.Height))) };
        return d;
    }

    // --- many layers together ----------------------------------------------------------

    /// <summary>One of the layers that move together: a mark, or pixels.</summary>
    readonly record struct Member(int Layer, Mark? Mark, Floating? Pixels)
    {
        public SKRect Box => Mark?.Bounds ?? Pixels!.To;
        public Member Moved(float x, float y) => new(Layer, Mark?.Moved(x, y), Pixels?.At(Dragged(Pixels.To, (0, 0), x, y, true)));
    }
    (ImageDoc Of, List<Member> All)? _group;
    /// <summary>They are where they were when the mouse was pressed, and where they are now.</summary>
    (List<Member> From, List<Member> Now)? _groupMoves;
    /// <summary>What was moved together the last time, so that moving again does not wear it or lose what went over the edge.</summary>
    List<Floating?> _held = [];

    /// <summary>The chosen layers that have something in sight.</summary>
    List<Member> Group(ImageDoc d)
    {
        if (_group is { } g && ReferenceEquals(g.Of, d)) return g.All;
        List<Member> all = [];
        foreach (int i in d.Chosen)
        {
            if (!d.Layers[i].Visible) continue;
            if (d.Layers[i].Mark is { } m) all.Add(new(i, m, null));
            else if (Float(d with { Active = i }) is { } f) all.Add(new(i, null, f));
        }
        _held = [.. all.Select(m => m.Pixels)];
        _group = (d, all);
        return all;
    }

    static ImageDoc Made(ImageDoc d, List<Member> group)
    {
        int active = d.Active;
        foreach (var m in group)
        {
            d = d with { Active = m.Layer };
            d = m.Mark != null ? d.With(d.Layer with { Mark = m.Mark }) : Made(d, m.Pixels!);
        }
        return d with { Active = active };
    }

    void FinishGroup(ImageDoc doc, List<Member> group)
    {
        foreach (var m in group) if (m.Pixels is { } f) (f.Result, f.Now) = (doc.Layers[m.Layer].Pixels, doc.Selected);
        _held = [.. group.Select(m => m.Pixels)];
        Edited?.Invoke(doc, "Move layers");
    }

    SKRect? HandleBox()
    {
        var d = _pending ?? _doc;
        if (d?.Many == true)
        {
            var all = _groupMoves?.Now ?? Group(_doc!);
            return all.Count == 0 ? null : all.Select(m => m.Box).Aggregate(SKRect.Union);
        }
        if (d == null || !d.Layer.Visible) return null;
        if (d.Layer.Mark is { } mark) return mark.Bounds;
        return _moving?.To ?? Float()?.To;
    }

    /// <summary>Where the small squares are, and which sides they move: -1 is left or top, 1 right or bottom. Of lines they are the ends.</summary>
    IEnumerable<(Point At, (int X, int Y) Side)> Handles()
    {
        var d = _pending ?? _doc;
        // Many layers are only moved.
        if (d?.Many == true && _writing == null) yield break;
        if (d?.Layer.Mark is { } m)
        {
            if (m.Kind == MarkKind.Step) yield break;
            if (m.Kind == MarkKind.Text)
            {
                foreach (var h in TextHandles(m)) yield return h;
                yield break;
            }
            if (m.Kind != MarkKind.Bubble) yield return (ToView(m.A), (-1, 0));
            yield return (ToView(m.B), (1, 0));
            yield break;
        }
        if (HandleBox() is not { } b) yield break;
        foreach (var h in Squares(ToView(b))) yield return h;
    }

    static SKRect Dragged(SKRect r, (int X, int Y) side, float dx, float dy, bool free)
    {
        if (side == (0, 0)) return new(r.Left + dx, r.Top + dy, r.Right + dx, r.Bottom + dy);
        float left = side.X < 0 ? Math.Min(r.Left + dx, r.Right - 1) : r.Left, right = side.X > 0 ? Math.Max(r.Right + dx, r.Left + 1) : r.Right;
        float top = side.Y < 0 ? Math.Min(r.Top + dy, r.Bottom - 1) : r.Top, bottom = side.Y > 0 ? Math.Max(r.Bottom + dy, r.Top + 1) : r.Bottom;
        if (side.X != 0 && side.Y != 0 && !free)
        {
            // The corners keep the shape.
            float scale = Math.Max((right - left) / r.Width, (bottom - top) / r.Height), w = Math.Max(1, r.Width * scale), h = Math.Max(1, r.Height * scale);
            if (side.X < 0) left = right - w; else right = left + w;
            if (side.Y < 0) top = bottom - h; else bottom = top + h;
        }
        return new(left, top, right, bottom);
    }

    /// <summary>The arrow keys move the layer or the selected part.</summary>
    public void Nudge(int x, int y)
    {
        if (_doc is not { } d || Locked || _down != null || _writing != null) return;
        if (_tool == ImageTool.MoveSelection)
        {
            if (SelectionBox() is not { } box) return;
            Reshape(d, Dragged(box, (0, 0), x, y, true));
            EndShape(d);
        }
        else if (d.Many)
        {
            List<Member> all = [.. Group(d).Select(m => m.Moved(x, y))];
            if (all.Count > 0) FinishGroup(Made(d, all), all);
        }
        else if (d.Layer.Mark is { } m) Edited?.Invoke(d.With(d.Layer with { Mark = m.Moved(x, y) }), "Move");
        else if (Float() is { } f)
        {
            f.To = Dragged(f.To, (0, 0), x, y, true);
            Finish(Made(d, f), f, "Move");
        }
    }

    void Finish(ImageDoc doc, Floating f, string what)
    {
        (f.Result, f.Now) = (doc.Layer.Pixels, doc.Selected);
        Edited?.Invoke(doc, what);
        // What moved is still in the hand, also when showing the new version cleared it.
        _floating = f;
    }

    // --- the mouse ---------------------------------------------------------------------

    SKPoint? _down;
    SKPoint _last;
    SKRect? _box;
    List<SKPoint>? _path;
    Mark? _old;
    SKRect _start;
    (int X, int Y) _side;
    ImageDoc? _pending;
    bool _panning, _spaceDown;
    Point _panFrom;
    Stroke? _stroke;
    SKBitmap? _work;
    SelectHow _how;
    /// <summary>Where the clone stamp copies from, and how far that is from the brush once the first stroke has begun.</summary>
    (SKPoint Spot, SKPointI? Away)? _clone;

    bool IsBrush => _tool is ImageTool.Brush or ImageTool.Eraser or ImageTool.Clone or ImageTool.Heal || _tool == ImageTool.Hide && Settings.HideWith == HideWith.Pen;
    public bool Busy => _down != null;

    SKPoint? CloneFrom() => _clone is not { } c ? null : c.Away is { } a && _mouse is { } m && ToImage(m) is var p ? new(p.X + a.X, p.Y + a.Y) : c.Spot;

    /// <summary>The space bar moves the view while it is down.</summary>
    public void Space(bool down)
    {
        _spaceDown = down;
        SetCursor();
    }

    (int X, int Y)? _over;
    /// <summary>Whether the guide under the mouse is an upright one.</summary>
    bool? _overGuide;

    /// <summary>The mouse shows what the square under it does.</summary>
    void Hover(Point p)
    {
        var guide = Locked || _panning || _spaceDown || _down != null ? _overGuide : GuideAt(p) is { } g ? g.Upright : null;
        if (guide != _overGuide)
        {
            _overGuide = guide;
            SetCursor();
        }
        (int X, int Y)? now = Locked || _panning || _spaceDown || _down != null ? _over : HandleAt(p)?.Side ?? (MovesText(p) ? (0, 0) : null);
        if (now == _over) return;
        _over = now;
        SetCursor();
    }

    /// <summary>The frame around a text moves it. Inside it, the field for writing has the mouse.</summary>
    bool MovesText(Point p) => (_writing ?? (_tool == ImageTool.Move && _doc?.Layer is { Visible: true, Mark: { Kind: MarkKind.Text } m } ? m : null)) is { } text && (_writing != null || _doc?.Many != true) && OnFrame(text, p);

    /// <summary>The square at a place, and whether it changes the canvas.</summary>
    ((int X, int Y) Side, bool Canvas)? HandleAt(Point p)
    {
        if (_writing is { } w) return Hit(w.Kind == MarkKind.Text ? TextHandles(w) : [], p) is { } t ? (t, false) : null;
        if (_tool == ImageTool.Move && Hit(Handles(), p) is { } a) return (a, false);
        if (_tool == ImageTool.MoveSelection && SelectionBox() is { } b && Hit(Squares(ToView(b)), p) is { } s) return (s, false);
        return Hit(CanvasHandles(), p, 7) is { } c ? (c, true) : null;
    }

    void SetCursor()
    {
        if (_overGuide is { } upright && !_spaceDown) Cursor = new Cursor(upright ? StandardCursorType.SizeWestEast : StandardCursorType.SizeNorthSouth);
        else if (_over is { } side && !_spaceDown)
            Cursor = new Cursor(side == Turns ? StandardCursorType.Hand : side == (0, 0) ? StandardCursorType.SizeAll : side.X == 0 ? StandardCursorType.SizeNorthSouth : side.Y == 0 ? StandardCursorType.SizeWestEast : side.X == side.Y ? StandardCursorType.TopLeftCorner : StandardCursorType.TopRightCorner);
        else SetToolCursor();
    }

    void SetToolCursor() => Cursor = new Cursor(_spaceDown || _tool == ImageTool.Pan ? StandardCursorType.Hand : _tool switch
    {
        ImageTool.Move => StandardCursorType.Arrow,
        ImageTool.MoveSelection => StandardCursorType.SizeAll,
        ImageTool.Text => StandardCursorType.Ibeam,
        _ => StandardCursorType.Cross
    });

    /// <summary>Forgets what was begun and is not ready.</summary>
    public void Cancel()
    {
        bool begun = _pending != null || _stroke != null;
        // What was dragged and not let go is where it was. After an edit it has other pixels than the image here, and stays.
        if (_moving is { } f && f.Result == _doc?.Layer.Pixels && _down != null) f.To = _start;
        _groupMoves = null;
        _guide = null;
        _stuck.Clear();
        _targets.Clear();
        (_canvas, _shaped, _wandFrom, _wrote, _hidden) = (null, null, null, null, null);
        (_down, _box, _path, _old, _pending, _stroke, _work, _moving, _panning) = (null, null, null, null, null, null, null, null, false);
        if (CropBox != null)
        {
            CropBox = null;
            CropChanged?.Invoke();
        }
        if (begun) Paint(_doc);
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_doc == null) return;
        e.Handled = true;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) ZoomTo(_zoom * Math.Pow(1.2, e.Delta.Y), e.GetPosition(this));
        else
        {
            bool across = e.KeyModifiers.HasFlag(KeyModifiers.Shift) && e.Delta.X == 0;
            _at += across ? new Point(e.Delta.Y * 60, 0) : new Point(e.Delta.X * 60, e.Delta.Y * 60);
            _fit = false;
            Keep();
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _mouse = null;
        InvalidateVisual();
        ViewChanged?.Invoke();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        _mouse = e.GetPosition(this);
        if (_doc is not { } d || _down != null) return;
        var how = e.GetCurrentPoint(this).Properties;
        if (how.IsMiddleButtonPressed || how.IsLeftButtonPressed && (_spaceDown || _tool == ImageTool.Pan))
        {
            (_panning, _panFrom) = (true, _mouse.Value);
            e.Handled = true;
            return;
        }
        if (!how.IsLeftButtonPressed || Locked) return;
        e.Handled = true;
        if (GuideAt(_mouse.Value) is { } guide)
        {
            (_guide, _down) = (guide, ToImage(_mouse.Value));
            return;
        }
        if (OnRuler(_mouse.Value)) return;
        try { Begin(d, ToImage(_mouse.Value), e.KeyModifiers, e.ClickCount); }
        catch (InvalidOperationException x)
        {
            Cancel();
            Said?.Invoke(x.Message, true);
        }
        InvalidateVisual();
    }

    void Begin(ImageDoc d, SKPoint p, KeyModifiers keys, int clicks)
    {
        var s = Settings;
        bool shift = keys.HasFlag(KeyModifiers.Shift), alt = keys.HasFlag(KeyModifiers.Alt);
        _how = shift && alt ? SelectHow.Both : shift ? SelectHow.Add : alt ? SelectHow.Subtract : s.How;
        if (_writing is { } writing)
        {
            var at = writing.Kind == MarkKind.Text ? HandleAt(_mouse!.Value)?.Side : null;
            if (at == null && !OnFrame(writing, _mouse!.Value)) WritingDone?.Invoke();
            else (_side, _wrote, _down, _last) = (at ?? (0, 0), writing, p, p);
            return;
        }
        if (HandleAt(_mouse!.Value) is (var edge, true))
        {
            (_canvas, _down, _last) = ((edge, new(0, 0, d.Width, d.Height)), p, p);
            return;
        }
        bool inside = p.X >= 0 && p.Y >= 0 && p.X < d.Width && p.Y < d.Height;
        switch (_tool)
        {
            case ImageTool.Move:
                var handle = Hit(Handles(), _mouse!.Value);
                if (handle == null)
                {
                    // The topmost mark under the mouse is taken, and otherwise the layer that is chosen.
                    int mark = Enumerable.Range(0, d.Layers.Count).Reverse().FirstOrDefault(i => d.Layers[i] is { Visible: true, Mark: { } m } && m.IsAt(p, (float)(5 / _zoom)), -1);
                    if (mark < 0 && d.Layer.Mark != null) mark = Enumerable.Range(0, d.Layers.Count).Reverse().FirstOrDefault(i => d.Layers[i] is { Visible: true, Pixels: { } b } && inside && Pixel.At(b, (int)p.X, (int)p.Y).Alpha > 0, -1);
                    // One of many that are chosen takes the others with it. Two clicks are for it alone.
                    if (mark >= 0 && mark != d.Active && !(clicks < 2 && d.Chosen.Contains(mark)))
                    {
                        Chosen?.Invoke(mark);
                        d = _doc!;
                    }
                    if (clicks == 2 && d.Layer.Mark is { HasText: true } text && text.IsAt(p, 0))
                    {
                        TextAsked?.Invoke(text, false);
                        return;
                    }
                }
                if (d.Many)
                {
                    var group = Group(d);
                    if (group.Count == 0) throw new InvalidOperationException("There is nothing to move on the chosen layers.");
                    (_groupMoves, _down, _last) = ((group, group), p, p);
                    break;
                }
                if (!d.Layer.Visible) throw new InvalidOperationException("The layer is hidden. Show it first with the eye in the list of layers.");
                (_side, _old) = (handle ?? (0, 0), d.Layer.Mark);
                if (_old == null)
                {
                    if (Float() is not { } f) throw new InvalidOperationException("There is nothing on this layer here.");
                    (_moving, _start) = (f, f.To);
                }
                (_down, _last) = (p, p);
                break;
            case ImageTool.Wand:
                if (Wand is { } wand && ToView(wand.At) is var spot && _mouse!.Value is var m && (Point.Distance(m, spot) <= 9 || WandSign(spot).Contains(m)))
                {
                    // The sign is beside the point, which stays as far from the mouse as it was.
                    (_wandFrom, _down, _last) = (new(wand.At.X - p.X, wand.At.Y - p.Y), p, p);
                    return;
                }
                if (!inside) return;
                var click = new WandPoint(p, _how == SelectHow.New ? null : d.Selected, _how, null);
                _wand = click with { Now = Wanded(d, click) };
                if (_wand.Now != d.Selected) Edited?.Invoke(d with { Selected = _wand.Now }, "Select");
                break;
            case ImageTool.MoveSelection:
                if (SelectionBox() is not { } whole) throw new InvalidOperationException("Select a part of the image first. This tool then moves the selection, and not what is in it.");
                (_side, _start, _down, _last) = (Hit(Squares(ToView(whole)), _mouse!.Value) ?? (0, 0), whole, p, p);
                break;
            case ImageTool.Picker:
                if (inside) Picked?.Invoke(ColorAt((int)p.X, (int)p.Y));
                break;
            case ImageTool.Fill:
                if (!inside) return;
                using (var all = d.Render())
                {
                    var area = Selection.Wand(all, (int)p.X, (int)p.Y, s.Tolerance, s.Touching);
                    if (d.Selected is { } only && area != null) area = Selection.Join(area, Selection.Invert(only, d.Width, d.Height), SelectHow.Subtract);
                    if (area == null) return;
                    d = Paintable(d);
                    var painted = new SKPaint { Color = s.Color.WithAlpha((byte)(s.Opacity * 255 / 100)) };
                    var full = Pixel.Copy(d.Layer.Pixels!);
                    using (var canvas = new SKCanvas(full)) canvas.DrawRect(0, 0, d.Width, d.Height, painted);
                    Edited?.Invoke(d.With(d.Layer with { Pixels = Pixel.Within(d.Layer.Pixels!, full, area) }), "Fill");
                }
                break;
            case ImageTool.Text:
                // A click on an older text changes it.
                for (int i = d.Layers.Count - 1; i >= 0; i--)
                    if (d.Layers[i] is { Visible: true, Mark: { Kind: MarkKind.Text } old } && old.IsAt(p, 0))
                    {
                        Chosen?.Invoke(i);
                        TextAsked?.Invoke(old, false);
                        return;
                    }
                TextAsked?.Invoke(NewMark(MarkKind.Text, new(p.X, p.Y - s.FontSize * 0.6f), p), true);
                break;
            case ImageTool.Step:
                int next = d.Layers.Select(l => l.Mark is { Kind: MarkKind.Step } m && int.TryParse(m.Text, out int n) ? n : 0).Max() + 1;
                AddMark(d, NewMark(MarkKind.Step, p, p) with { Text = next.ToString(CultureInfo.InvariantCulture) });
                break;
            case ImageTool.Clone when keys.HasFlag(KeyModifiers.Control):
                if (inside) _clone = (p, null);
                break;
            case ImageTool.Hide when s.HideWith == HideWith.Layer:
                throw new InvalidOperationException("It is used on the whole layer now. Press Apply above the image, or choose Pen to draw with it.");
            case ImageTool.Hide when s.HideWith == HideWith.Pen:
                BeginHiding(d, p);
                break;
            case ImageTool.Brush or ImageTool.Eraser or ImageTool.Clone or ImageTool.Heal:
                BeginStroke(d, p);
                break;
            case ImageTool.Lasso:
                (_down, _path) = (p, [p]);
                break;
            case ImageTool.SelectBox or ImageTool.SelectEllipse when s.Size == SelectSize.Fixed:
                (_down, _last, _box) = (p, p, Sized(p));
                break;
            default:
                if (_tool is not (ImageTool.Wand or ImageTool.Bubble)) p = Stuck(d, p, [], keys, true);
                (_down, _last) = (p, p);
                break;
        }
    }

    /// <summary>A box of the fixed size with its corner at the mouse.</summary>
    SKRect Sized(SKPoint p) => SKRect.Create(MathF.Round(p.X), MathF.Round(p.Y), Settings.FixedSize.Width, Settings.FixedSize.Height);

    SKPoint? _wandFrom;
    Mark? _wrote;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var now = e.GetPosition(this);
        if (_panning)
        {
            _at += now - _panFrom;
            // Also an image that fits in the view goes where it is dragged.
            (_panFrom, _fit, _free, _mouse) = (now, false, true, now);
            Keep();
            return;
        }
        _mouse = now;
        Hover(now);
        if (_doc is { } d && _down != null) Drag(d, ToImage(now), e.KeyModifiers);
        InvalidateVisual();
        ViewChanged?.Invoke();
    }

    void Drag(ImageDoc d, SKPoint p, KeyModifiers keys)
    {
        var from = _down!.Value;
        bool shift = keys.HasFlag(KeyModifiers.Shift);
        _last = p;
        _stuck.Clear();
        if (_guide != null)
        {
            DragGuide(d, p, Snaps && !keys.HasFlag(KeyModifiers.Control));
            return;
        }
        if (_stroke != null)
        {
            StrokeTo(p);
            return;
        }
        if (_canvas != null)
        {
            DragCanvas(d, p);
            return;
        }
        float dx = p.X - from.X, dy = p.Y - from.Y;
        if (_wrote is { } text)
        {
            if (_side == (0, 0)) (dx, dy) = Stuck(d, text.Bounds, dx, dy, d.Layer.Mark != null ? [d.Active] : [], keys);
            WritingChanged?.Invoke(_side == Turns ? text.TurnedTo(p, shift) : _side == (0, 0) ? text.Moved(dx, dy) : text.Stretched(_side, text.Angle == 0 ? Stuck(d, p, [d.Active], keys, false, _side.X != 0, _side is (0, _)) : p));
            return;
        }
        switch (_tool)
        {
            case ImageTool.Move when _groupMoves is { } group:
                (dx, dy) = Stuck(d, group.From.Select(m => m.Box).Aggregate(SKRect.Union), MathF.Round(dx), MathF.Round(dy), d.Chosen, keys);
                _groupMoves = (group.From, [.. group.From.Select(m => m.Moved(MathF.Round(dx), MathF.Round(dy)))]);
                Pending(Made(d, _groupMoves.Value.Now));
                break;
            case ImageTool.Move when _old is { Kind: MarkKind.Text } words && _side != (0, 0):
                Pending(d.With(d.Layer with { Mark = _side == Turns ? words.TurnedTo(p, shift) : words.Stretched(_side, words.Angle == 0 ? Stuck(d, p, [d.Active], keys, false, _side.X != 0, _side is (0, _)) : p) }));
                break;
            case ImageTool.Wand when _wandFrom is { } away && _wand is { } wand:
                wand = wand with { At = new(Math.Clamp(p.X + away.X, 0, d.Width - 1), Math.Clamp(p.Y + away.Y, 0, d.Height - 1)) };
                // A big image is selected again when the point is let go.
                if ((long)d.Width * d.Height <= 3_000_000) wand = wand with { Now = Wanded(d, wand) };
                _wand = wand;
                _pending = d with { Selected = wand.Now };
                break;
            case ImageTool.MoveSelection:
                if (_side == (0, 0)) (dx, dy) = Stuck(d, _start, MathF.Round(dx), MathF.Round(dy), [], keys);
                Reshape(d, Dragged(_start, _side, MathF.Round(dx), MathF.Round(dy), !shift));
                // It keeps its old shape in sight when all of it is over the edge.
                _pending = d with { Selected = _shaped!.Value.Now };
                break;
            case ImageTool.Move when _old is { } mark:
                if (_side == (0, 0)) (dx, dy) = Stuck(d, mark.Bounds, dx, dy, [d.Active], keys);
                else if (!shift)
                {
                    var end = _side.X < 0 ? mark.A : mark.B;
                    var to = Stuck(d, new SKPoint(end.X + dx, end.Y + dy), [d.Active], keys);
                    (dx, dy) = (to.X - end.X, to.Y - end.Y);
                }
                mark = _side switch { (-1, _) => mark with { A = Straight(mark.B, new(mark.A.X + dx, mark.A.Y + dy), mark.Kind, shift) }, (1, _) => mark with { B = Straight(mark.A, new(mark.B.X + dx, mark.B.Y + dy), mark.Kind, shift) }, _ => mark.Moved(dx, dy) };
                Pending(d.With(d.Layer with { Mark = mark.Looking(_old.B.X < _old.A.X) }));
                break;
            case ImageTool.Move when _moving is { } f:
                // Whole pixels, or moving would make the image softer.
                (dx, dy) = (MathF.Round(dx), MathF.Round(dy));
                if (_side == (0, 0)) (dx, dy) = Stuck(d, _start, dx, dy, [d.Active], keys);
                f.To = _side == (0, 0) ? Dragged(_start, _side, MathF.Round(dx), MathF.Round(dy), shift) : StuckSides(d, _start, _side, dx, dy, shift, keys);
                Pending(Made(d, f));
                break;
            case ImageTool.Lasso:
                if (SKPoint.Distance(_path![^1], p) * _zoom >= 2) _path.Add(p);
                break;
            case ImageTool.SelectBox or ImageTool.SelectEllipse or ImageTool.Hide:
                p = Stuck(d, p, [], keys, true);
                _box = _tool == ImageTool.Hide ? Box(from, p, 0) : Settings.Size == SelectSize.Fixed ? Sized(p)
                    : Box(from, p, Settings.Size == SelectSize.Ratio ? (double)Settings.FixedRatio.Width / Settings.FixedRatio.Height : 0);
                break;
            case ImageTool.Crop:
                p = Stuck(d, p, [], keys, true);
                _box = SKRect.Intersect(Box(from, p, Settings.Ratio), new(0, 0, d.Width, d.Height));
                CropChanged?.Invoke();
                break;
            case ImageTool.Gradient:
                _last = shift ? Straight(from, p, MarkKind.Line, true) : Stuck(d, p, [], keys, true);
                if (from != _last) Pending(Graded(d, from, _last));
                break;
            case ImageTool.Arrow or ImageTool.Line or ImageTool.Rectangle or ImageTool.Ellipse or ImageTool.Figure or ImageTool.Highlight or ImageTool.Bubble:
                if (!shift && _tool != ImageTool.Bubble) p = Stuck(d, p, [], keys, true);
                Pending(With(d, NewMark(KindOf(_tool), from, Straight(from, p, KindOf(_tool), shift)).Looking(false)));
                break;
        }
    }

    void Pending(ImageDoc doc)
    {
        _pending = doc;
        Paint(doc);
    }

    static SKRect Box(SKPoint a, SKPoint b, double ratio)
    {
        float left = MathF.Round(Math.Min(a.X, b.X)), right = MathF.Round(Math.Max(a.X, b.X)), top = MathF.Round(Math.Min(a.Y, b.Y)), bottom = MathF.Round(Math.Max(a.Y, b.Y));
        if (ratio > 0)
        {
            float w = Math.Max(right - left, (float)((bottom - top) * ratio)), h = (float)(w / ratio);
            if (b.X < a.X) left = right - w; else right = left + w;
            if (b.Y < a.Y) top = bottom - h; else bottom = top + h;
        }
        return new(left, top, right, bottom);
    }

    /// <summary>With Shift a line goes straight and a box has equal sides.</summary>
    static SKPoint Straight(SKPoint a, SKPoint b, MarkKind kind, bool on)
    {
        if (!on) return b;
        float dx = b.X - a.X, dy = b.Y - a.Y;
        if (kind is MarkKind.Line or MarkKind.Arrow)
        {
            double angle = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) * Math.PI / 4, length = Math.Sqrt(dx * dx + dy * dy);
            return new(a.X + (float)(Math.Cos(angle) * length), a.Y + (float)(Math.Sin(angle) * length));
        }
        float side = Math.Max(Math.Abs(dx), Math.Abs(dy));
        return new(a.X + (dx < 0 ? -side : side), a.Y + (dy < 0 ? -side : side));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_panning)
        {
            _panning = false;
            return;
        }
        if (_doc is not { } d || _down is not { } from || e.InitialPressMouseButton != MouseButton.Left) return;
        try { End(d, from); }
        catch (InvalidOperationException x) { Said?.Invoke(x.Message, true); }
        // A new version clears these too.
        bool crop = _tool == ImageTool.Crop;
        var box = CropBox;
        CropBox = null;
        Cancel();
        if (crop) CropBox = box;
        InvalidateVisual();
        CropChanged?.Invoke();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _panning = false;
        if (_down != null) Cancel();
    }

    void End(ImageDoc d, SKPoint from)
    {
        if (_guide != null)
        {
            EndGuide(d);
            return;
        }
        float far = SKPoint.Distance(from, _last) * (float)_zoom;
        if (_stroke != null)
        {
            if (_tool == ImageTool.Hide) EndHiding(d);
            else EndStroke(d);
            return;
        }
        if (_canvas is var (_, to) && _canvas != null)
        {
            if (to != new SKRectI(0, 0, d.Width, d.Height))
            {
                var made = ImageEdit.Canvas(d, to);
                _dragged.AddOrUpdate(made.Layers, Tuple.Create(new WeakReference(d.Layers), new Point(to.Left, to.Top)));
                Edited?.Invoke(made, "Change the canvas");
            }
            return;
        }
        if (_wrote != null) return;
        switch (_tool)
        {
            case ImageTool.Move:
                if (_groupMoves is { } group)
                {
                    if (_pending is { } all && far >= 2) FinishGroup(all, group.Now);
                }
                else if (_pending is not { } moved || far < 2) { if (_moving != null) _moving.To = _start; }
                else if (_moving is { } f) Finish(moved, f, _side == (0, 0) ? "Move" : "Change size");
                else Edited?.Invoke(moved, "Move");
                break;
            case ImageTool.Wand:
                if (_wandFrom == null || _wand is not { } w) break;
                _wand = w with { Now = Wanded(d, w) };
                if (_wand.Now != d.Selected) Edited?.Invoke(d with { Selected = _wand.Now }, "Select");
                break;
            case ImageTool.MoveSelection:
                EndShape(d);
                break;
            case ImageTool.SelectBox or ImageTool.SelectEllipse or ImageTool.Lasso:
                using (var path = new SKPath())
                {
                    if (_path is { Count: > 2 }) path.AddPoly([.. _path]);
                    else if (_box is { Width: > 0, Height: > 0 } b)
                    {
                        if (_tool == ImageTool.SelectBox) path.AddRect(b);
                        else path.AddOval(b);
                    }
                    Choose(d, path.IsEmpty ? null : Selection.Of(path, d.Width, d.Height));
                }
                break;
            case ImageTool.Crop:
                CropBox = _box is { Width: >= 1, Height: >= 1 } keep ? SKRectI.Round(keep) : null;
                break;
            case ImageTool.Hide:
                if (_box is not { Width: > 1, Height: > 1 } hide || SKRectI.Intersect(SKRectI.Round(hide), new(0, 0, d.Width, d.Height)) is not { IsEmpty: false } area) break;
                using (var path = new SKPath())
                {
                    path.AddRect(area);
                    Hide(d, Selection.Of(path, d.Width, d.Height)!, area);
                }
                break;
            default:
                if (_pending == null || far < 3) break;
                if (_tool == ImageTool.Gradient) Edited?.Invoke(_pending, _pending.Layer.Mask != d.Layer.Mask ? "Change the mask" : "Gradient");
                else if (_tool == ImageTool.Bubble) TextAsked?.Invoke(NewMark(MarkKind.Bubble, from, _last) is var m ? m with { A = _last, B = from } : m, true);
                else Edited?.Invoke(_pending, _pending.Layer.Name);
                break;
        }
    }

    void EndShape(ImageDoc d)
    {
        if (_shaped is not { } made || made.To == SelectionBoxOf(d)) return;
        if (made.Now == null) throw new InvalidOperationException("The selection would be outside the image.");
        Edited?.Invoke(d with { Selected = made.Now }, "Move selection");
        // Kept also when all of it is not in the image now.
        _shape = made;
    }

    void Choose(ImageDoc d, Selection? more)
    {
        var now = Selection.Join(d.Selected, more, _how);
        if (now != d.Selected) Edited?.Invoke(d with { Selected = now }, "Select");
    }

    static MarkKind KindOf(ImageTool tool) => Enum.Parse<MarkKind>(tool.ToString());

    Mark NewMark(MarkKind kind, SKPoint a, SKPoint b) => new()
    {
        Kind = kind, A = a, B = b, Color = kind == MarkKind.Highlight ? Settings.MarkerColor : Settings.Color, Size = Settings.LineSize, Filled = Settings.Filled, Font = Settings.Font, FontSize = Settings.FontSize, Letters = Settings.Letters, Shape = Settings.Shape, Figure = Settings.Figure, Quarters = Settings.Quarters
    };

    public static ImageDoc With(ImageDoc d, Mark m) => d.Add(new() { Name = m.Name, Mark = m, Blend = m.Kind == MarkKind.Highlight ? SKBlendMode.Multiply : SKBlendMode.SrcOver });

    public void AddMark(ImageDoc d, Mark m) => Edited?.Invoke(With(d, m), m.Name);

    /// <summary>Marks are not painted on, so they get an empty layer above them.</summary>
    static ImageDoc Paintable(ImageDoc d)
    {
        if (!d.Layer.Visible) throw new InvalidOperationException("The layer is hidden. Show it first with the eye in the list of layers.");
        return d.Layer.Pixels != null ? d : d.Add(new() { Name = "Paint", Pixels = Pixel.New(d.Width, d.Height) });
    }

    /// <summary>A gradient over the layer, or over the selected part of it. On a mask the layer shows where it begins and is hidden where it ends.</summary>
    ImageDoc Graded(ImageDoc d, SKPoint from, SKPoint to)
    {
        var s = Settings;
        bool mask = OnMask && d.Layer.Mask != null;
        d = mask ? d : Paintable(d);
        if (mask && !d.Layer.Visible) throw new InvalidOperationException("The layer is hidden. Show it first with the eye in the list of layers.");
        // The same color without opacity, or the middle would be gray.
        SKColor[] colors = mask ? [SKColors.White, SKColors.Transparent] : [s.Color, s.Fades ? s.Color.WithAlpha(0) : s.SecondColor];
        var old = mask ? d.Layer.Mask! : d.Layer.Pixels!;
        var now = mask ? Pixel.NewMask(d.Width, d.Height) : Pixel.Copy(old);
        using (var canvas = new SKCanvas(now))
        using (var shader = s.Round ? SKShader.CreateRadialGradient(from, Math.Max(1, SKPoint.Distance(from, to)), colors, null, SKShaderTileMode.Clamp) : SKShader.CreateLinearGradient(from, to, colors, null, SKShaderTileMode.Clamp))
        using (var paint = new SKPaint { Shader = shader, IsDither = true, Color = SKColors.White.WithAlpha((byte)(mask ? 255 : s.Opacity * 255 / 100)) })
        {
            if (d.Selected is { } only) canvas.ClipRect(only.Bounds);
            canvas.DrawPaint(paint);
        }
        if (mask) return d.With(d.Layer with { Mask = d.Selected is { } part ? Pixel.MaskWithin(old, now, part) : now });
        return d.With(d.Layer with { Pixels = Pixel.Within(old, now, d.Selected) });
    }

    /// <summary>The pixels as they are when they are hidden.</summary>
    public static SKBitmap Hidden(SKBitmap from, bool blurs, int strength, SKRectI? area = null) => blurs ? Pixel.Blur(from, strength) : Pixel.Pixelate(from, Math.Max(2, strength), area ?? from.Info.Rect);

    /// <summary>Hides private things. It goes into the pixels for good, on every layer that shows, so nothing of them stays in the file below.</summary>
    /// <param name="area">Where the squares begin.</param>
    void Hide(ImageDoc d, Selection where, SKRectI area)
    {
        var (blurs, strength) = (Settings.Blurs, Settings.Strength);
        ImageLayer Change(ImageLayer l)
        {
            if (!l.Visible || l.Mark is { } m && !m.Bounds.IntersectsWith(where.Bounds)) return l;
            var old = l.ToPixels(d.Width, d.Height);
            return l with { Mark = null, Pixels = Pixel.Within(old, Hidden(old, blurs, strength, area), where) };
        }
        Edited?.Invoke(d with { Layers = [.. d.Layers.Select(Change)] }, blurs ? "Blur" : "Pixelate");
    }

    /// <summary>The whole image hidden, and the pen brings it out.</summary>
    SKBitmap? _hidden;

    void BeginHiding(ImageDoc d, SKPoint p)
    {
        // Shown on all layers together, and done to each of them when the pen goes up.
        var all = d.Render();
        _hidden = Hidden(all, Settings.Blurs, Settings.Strength);
        _base = ImageDoc.Of(all);
        _work = Pixel.Copy(all);
        _pending = ImageDoc.Of(_work) with { Selected = d.Selected };
        _stroke = new(d.Width, d.Height, Settings.BrushSize, 1);
        (_down, _last) = (p, p);
        StrokeTo(p);
    }

    void EndHiding(ImageDoc d)
    {
        var where = _stroke!.Covered();
        if (where != null && d.Selected is { } only) where = Selection.Join(only, where, SelectHow.Both);
        if (where != null) Hide(d, where, new(0, 0, d.Width, d.Height));
    }

    // --- brushes -----------------------------------------------------------------------

    void BeginStroke(ImageDoc d, SKPoint p)
    {
        if (OnMask && d.Layer.Mask != null && (_tool is ImageTool.Brush or ImageTool.Eraser))
        {
            if (!d.Layer.Visible) throw new InvalidOperationException("The layer is hidden. Show it first with the eye in the list of layers.");
            _work = Pixel.Copy(d.Layer.Mask);
            _pending = d.With(d.Layer with { Mask = _work });
        }
        else
        {
            if (_tool == ImageTool.Clone && _clone == null) throw new InvalidOperationException("First hold Ctrl and click the place to copy from.");
            if (d.Layer.Mark != null && _tool == ImageTool.Eraser) d = d.With(d.Layer with { Pixels = d.Layer.ToPixels(d.Width, d.Height), Mark = null });
            else if (d.Layer.Mark != null && (_tool is ImageTool.Clone or ImageTool.Heal)) throw new InvalidOperationException("Choose a layer with an image in the list of layers first.");
            d = Paintable(d);
            _base = d;
            _work = Pixel.Copy(d.Layer.Pixels!);
            _pending = d.With(d.Layer with { Pixels = _work });
            if (_clone is { } c && c.Away == null) _clone = (c.Spot, new((int)MathF.Round(c.Spot.X - p.X), (int)MathF.Round(c.Spot.Y - p.Y)));
        }
        _stroke = new(d.Width, d.Height, Settings.BrushSize, _tool == ImageTool.Heal ? 0.9f : Settings.Hardness / 100f, _tool == ImageTool.Eraser && Settings.SquareEraser);
        (_down, _last) = (p, p);
        StrokeTo(p);
    }

    /// <summary>The image as the stroke began. It can have a new layer already.</summary>
    ImageDoc? _base;

    void StrokeTo(SKPoint p)
    {
        var area = _stroke!.To(p);
        if (area.IsEmpty || _pending is not { } d || _work == null) return;
        int opacity = Settings.Opacity * 255 / 100;
        if (_hidden != null) _stroke.Show(_base!.Layer.Pixels!, _hidden, _work, area, d.Selected);
        else if (d.Layer.Mask == _work) _stroke.PaintMask(_doc!.Layer.Mask!, _work, area, (byte)(_tool == ImageTool.Brush ? 255 : 0), opacity, d.Selected);
        else
        {
            var old = _base!.Layer.Pixels!;
            switch (_tool)
            {
                case ImageTool.Clone: _stroke.Clone(old, _work, area, _clone!.Value.Away!.Value, opacity, d.Selected); break;
                // Only shows where it will be repaired. That is done when the whole place is known.
                case ImageTool.Heal: _stroke.Paint(old, _work, area, new SKColor(0x2E, 0xC4, 0xD6), 130, d.Selected); break;
                default: _stroke.Paint(old, _work, area, _tool == ImageTool.Brush ? Settings.Color : null, opacity, d.Selected); break;
            }
        }
        _work.NotifyPixelsChanged();
        if (d.Layer.Effects.Any)
        {
            LayerEffects.Forget(_work);
            Paint(d);
        }
        else Paint(d, area);
    }

    void EndStroke(ImageDoc d)
    {
        var (stroke, now) = (_stroke!, _pending!);
        if (stroke.All.IsEmpty) return;
        if (_tool == ImageTool.Heal) now = now.With(now.Layer with { Pixels = stroke.Heal(_base!.Layer.Pixels!, d.Selected) });
        Edited?.Invoke(now, now.Layer.Mask == _work && _work != null ? "Change the mask" : _tool switch { ImageTool.Brush => "Paint", ImageTool.Eraser => "Erase", ImageTool.Clone => "Clone", _ => "Repair" });
    }
}
