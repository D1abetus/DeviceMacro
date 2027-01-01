using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace DeviceMacro.App.Images;

public enum ImageTool { Move, Hand, SelectBox, SelectEllipse, Lasso, Wand, Crop, Picker, Brush, Eraser, Fill, Text, Arrow, Line, Rectangle, Ellipse, Step, Bubble, Highlight, Blur, Pixelate, Clone, Heal }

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
    public int FontSize { get; set; } = 32;
    public string Font { get; set; } = "";
    public bool Bold { get; set; }
    public bool Filled { get; set; }
    public int Strength { get; set; } = 12;
    /// <summary>Width divided by height for cropping. 0 is free.</summary>
    public double Ratio { get; set; }
}

/// <summary>Shows the image, and has the tools that are used on it with the mouse.</summary>
public sealed class ImageView : Control
{
    static readonly IBrush Dark = new SolidColorBrush(Color.Parse("#111316")), Shade = new SolidColorBrush(Color.Parse("#99000000"));
    static readonly IPen Accent = new Pen(new SolidColorBrush(Color.Parse("#2EC4D6")), 1.5);
    static readonly Lazy<IBrush> Checks = new(MakeChecks);
    const double HandleSize = 9, Least = 0.02, Most = 32;

    WriteableBitmap? _frame;
    ImageDoc? _doc, _shown;
    double _zoom = 1;
    Point _at;
    bool _fit = true;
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
        _doc = doc;
        Paint(doc);
        if (other) Fit();
        InvalidateVisual();
    }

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

    SKColor ColorAt(int x, int y)
    {
        using var f = _frame!.Lock();
        using var b = new SKBitmap();
        b.InstallPixels(new SKImageInfo(f.Size.Width, f.Size.Height, SKColorType.Bgra8888, SKAlphaType.Premul), f.Address, f.RowBytes);
        return b.GetPixel(x, y);
    }

    public void Fit()
    {
        if (_doc is not { } d || Bounds.Width < 1) return;
        _zoom = Math.Clamp(Math.Min(Math.Min((Bounds.Width - 24) / d.Width, (Bounds.Height - 24) / d.Height), 1), Least, Most);
        Middle();
        _fit = true;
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
        if (_doc is { } d) _at = new((Bounds.Width - d.Width * _zoom) / 2, (Bounds.Height - d.Height * _zoom) / 2);
        Keep();
    }

    /// <summary>Some of the image always stays in sight. A small one is in the middle.</summary>
    void Keep()
    {
        if (_doc is not { } d) return;
        static double Side(double at, double size, double room) => size <= room ? (room - size) / 2 : Math.Clamp(at, room * 0.5 - size, room * 0.5);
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
        if (Locked || _doc == null) return;

        if (_doc.Selected is { } s && !(_moving is { Selection: true })) Ants(dc, s);
        if (_path is { Count: > 1 })
        {
            for (int i = 1; i < _path.Count; i++) Dashed(dc, ToView(_path[i - 1]), ToView(_path[i]));
        }
        if (_box is { } box && _tool is ImageTool.SelectBox or ImageTool.Blur or ImageTool.Pixelate) DashedBox(dc, ToView(_box!.Value));
        if (_box is { } round && _tool == ImageTool.SelectEllipse)
        {
            dc.DrawEllipse(null, White, ToView(round).Center, ToView(round).Width / 2, ToView(round).Height / 2);
            dc.DrawEllipse(null, Black, ToView(round).Center, ToView(round).Width / 2, ToView(round).Height / 2);
        }
        if (_tool == ImageTool.Crop && (_box ?? (CropBox is { } c ? (SKRect)c : null)) is { } keep)
        {
            var r = ToView(keep);
            foreach (var dark in new[] { new Rect(all.Left, all.Top, all.Width, Math.Max(0, r.Top - all.Top)), new Rect(all.Left, r.Bottom, all.Width, Math.Max(0, all.Bottom - r.Bottom)), new Rect(all.Left, r.Top, Math.Max(0, r.Left - all.Left), r.Height), new Rect(r.Right, r.Top, Math.Max(0, all.Right - r.Right), r.Height) })
                dc.FillRectangle(Shade, dark);
            dc.DrawRectangle(null, Accent, r);
        }
        if (_tool == ImageTool.Move && HandleBox() is { } h)
        {
            dc.DrawRectangle(null, Accent, ToView(h));
            foreach (var (p, _) in Handles()) dc.DrawRectangle(Brushes.White, Accent, new Rect(p.X - HandleSize / 2, p.Y - HandleSize / 2, HandleSize, HandleSize), 2, 2);
        }
        if (_mouse is { } m && IsBrush && !_panning)
        {
            double radius = Math.Max(1, Settings.BrushSize * _zoom / 2);
            dc.DrawEllipse(null, WhiteLine, m, radius, radius);
            dc.DrawEllipse(null, BlackLine, m, radius + 1, radius + 1);
        }
        if (_tool == ImageTool.Clone && CloneFrom() is { } from)
        {
            var p = ToView(from);
            dc.DrawLine(Accent, new(p.X - 8, p.Y), new(p.X + 8, p.Y));
            dc.DrawLine(Accent, new(p.X, p.Y - 8), new(p.X, p.Y + 8));
        }
    }

    static readonly IPen White = new Pen(Brushes.White, 1.2), Black = new Pen(Brushes.Black, 1.2, new DashStyle([4, 4], 0)), WhiteLine = new Pen(Brushes.White, 1), BlackLine = new Pen(Brushes.Black, 1);

    static void Dashed(DrawingContext dc, Point a, Point b)
    {
        dc.DrawLine(White, a, b);
        dc.DrawLine(Black, a, b);
    }

    static void DashedBox(DrawingContext dc, Rect r)
    {
        dc.DrawRectangle(null, White, r);
        dc.DrawRectangle(null, Black, r);
    }

    (Selection Of, StreamGeometry Shape)? _ants;

    void Ants(DrawingContext dc, Selection s)
    {
        if (_ants is not { } a || a.Of != s)
        {
            var g = new StreamGeometry();
            using (var to = g.Open())
                foreach (var (x1, y1, x2, y2) in s.Outline)
                {
                    to.BeginFigure(new(x1, y1), false);
                    to.LineTo(new(x2, y2));
                    to.EndFigure(false);
                }
            _ants = a = (s, g);
        }
        using var _ = dc.PushTransform(Matrix.CreateScale(_zoom, _zoom) * Matrix.CreateTranslation(_at.X, _at.Y));
        dc.DrawGeometry(null, new Pen(Brushes.White, 1.2 / _zoom), a.Shape);
        dc.DrawGeometry(null, new Pen(Brushes.Black, 1.2 / _zoom, new DashStyle([4, 4], 0)), a.Shape);
    }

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
    }
    Floating? _floating;
    Floating? _moving;

    /// <summary>Puts an image on a layer of its own, and it can be moved and made smaller without losing anything.</summary>
    public ImageDoc Place(ImageDoc on, SKBitmap image, string name)
    {
        float fits = Math.Min(1, Math.Min((float)on.Width / image.Width, (float)on.Height / image.Height)), w = image.Width * fits, h = image.Height * fits;
        float left = MathF.Round((on.Width - w) / 2), top = MathF.Round((on.Height - h) / 2);
        var f = new Floating { Source = image, From = new(0, 0, image.Width, image.Height), To = new(left, top, left + w, top + h) };
        var doc = Made(on.Add(new() { Name = name, Pixels = image }) with { Selected = null }, f);
        f.Result = doc.Layer.Pixels;
        _floating = f;
        return doc;
    }

    Floating? Float()
    {
        if (_doc is not { Layer.Pixels: { } pixels } d) return null;
        if (_floating is { } f && f.Result == pixels && f.Now == d.Selected) return f;
        var only = ImageEdit.Only(pixels, d.Selected);
        var from = Pixel.Bounds(only);
        if (from.IsEmpty) return null;
        return _floating = new()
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

    SKRect? HandleBox()
    {
        var d = _pending ?? _doc;
        if (d == null || !d.Layer.Visible) return null;
        if (d.Layer.Mark is { } mark) return mark.Bounds;
        return _moving?.To ?? Float()?.To;
    }

    /// <summary>Where the small squares are, and which sides they move: -1 is left or top, 1 right or bottom. Of lines they are the ends.</summary>
    IEnumerable<(Point At, (int X, int Y) Side)> Handles()
    {
        var d = _pending ?? _doc;
        if (d?.Layer.Mark is { } m)
        {
            if (m.Kind is MarkKind.Text or MarkKind.Step) yield break;
            if (m.Kind != MarkKind.Bubble) yield return (ToView(m.A), (-1, 0));
            yield return (ToView(m.B), (1, 0));
            yield break;
        }
        if (HandleBox() is not { } b) yield break;
        for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
                if ((x, y) != (0, 0)) yield return (ToView(new SKPoint(b.MidX + x * b.Width / 2, b.MidY + y * b.Height / 2)), (x, y));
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
        if (_doc is not { } d || Locked || _down != null) return;
        if (d.Layer.Mark is { } m) Edited?.Invoke(d.With(d.Layer with { Mark = m.Moved(x, y) }), "Move");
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

    bool IsBrush => _tool is ImageTool.Brush or ImageTool.Eraser or ImageTool.Clone or ImageTool.Heal;
    public bool Busy => _down != null;

    SKPoint? CloneFrom() => _clone is not { } c ? null : c.Away is { } a && _mouse is { } m && ToImage(m) is var p ? new(p.X + a.X, p.Y + a.Y) : c.Spot;

    /// <summary>The space bar moves the view while it is down.</summary>
    public void Space(bool down)
    {
        _spaceDown = down;
        SetCursor();
    }

    void SetCursor() => Cursor = new Cursor(_spaceDown || _tool == ImageTool.Hand ? StandardCursorType.Hand : _tool switch
    {
        ImageTool.Move => StandardCursorType.Arrow,
        ImageTool.Text => StandardCursorType.Ibeam,
        _ => StandardCursorType.Cross
    });

    /// <summary>Forgets what was begun and is not ready.</summary>
    public void Cancel()
    {
        bool begun = _pending != null || _stroke != null;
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
        if (how.IsMiddleButtonPressed || how.IsLeftButtonPressed && (_spaceDown || _tool == ImageTool.Hand))
        {
            (_panning, _panFrom) = (true, _mouse.Value);
            e.Handled = true;
            return;
        }
        if (!how.IsLeftButtonPressed || Locked) return;
        e.Handled = true;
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
        _how = shift ? SelectHow.Add : alt ? SelectHow.Subtract : s.How;
        bool inside = p.X >= 0 && p.Y >= 0 && p.X < d.Width && p.Y < d.Height;
        switch (_tool)
        {
            case ImageTool.Move:
                var handle = Handles().Where(h => Math.Abs(h.At.X - _mouse!.Value.X) <= HandleSize && Math.Abs(h.At.Y - _mouse!.Value.Y) <= HandleSize).Select(h => ((int, int)?)h.Side).FirstOrDefault();
                if (handle == null)
                {
                    // The topmost mark under the mouse is taken, and otherwise the layer that is chosen.
                    int mark = Enumerable.Range(0, d.Layers.Count).Reverse().FirstOrDefault(i => d.Layers[i] is { Visible: true, Mark: { } m } && m.IsAt(p, (float)(5 / _zoom)), -1);
                    if (mark < 0 && d.Layer.Mark != null) mark = Enumerable.Range(0, d.Layers.Count).Reverse().FirstOrDefault(i => d.Layers[i] is { Visible: true, Pixels: { } b } && inside && Pixel.At(b, (int)p.X, (int)p.Y).Alpha > 0, -1);
                    if (mark >= 0 && mark != d.Active)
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
                if (!inside) return;
                using (var all = d.Render()) Choose(d, Selection.Wand(all, (int)p.X, (int)p.Y, s.Tolerance, s.Touching));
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
            case ImageTool.Brush or ImageTool.Eraser or ImageTool.Clone or ImageTool.Heal:
                BeginStroke(d, p);
                break;
            case ImageTool.Lasso:
                (_down, _path) = (p, [p]);
                break;
            default:
                (_down, _last) = (p, p);
                break;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var now = e.GetPosition(this);
        if (_panning)
        {
            _at += now - _panFrom;
            (_panFrom, _fit, _mouse) = (now, false, now);
            Keep();
            return;
        }
        _mouse = now;
        if (_doc is { } d && _down != null) Drag(d, ToImage(now), e.KeyModifiers);
        InvalidateVisual();
        ViewChanged?.Invoke();
    }

    void Drag(ImageDoc d, SKPoint p, KeyModifiers keys)
    {
        var from = _down!.Value;
        bool shift = keys.HasFlag(KeyModifiers.Shift);
        _last = p;
        if (_stroke != null)
        {
            StrokeTo(p);
            return;
        }
        switch (_tool)
        {
            case ImageTool.Move when _old is { } mark:
                float dx = p.X - from.X, dy = p.Y - from.Y;
                mark = _side switch { (-1, _) => mark with { A = Straight(mark.B, new(mark.A.X + dx, mark.A.Y + dy), mark.Kind, shift) }, (1, _) => mark with { B = Straight(mark.A, new(mark.B.X + dx, mark.B.Y + dy), mark.Kind, shift) }, _ => mark.Moved(dx, dy) };
                Pending(d.With(d.Layer with { Mark = mark }));
                break;
            case ImageTool.Move when _moving is { } f:
                // Whole pixels, or moving would make the image softer.
                f.To = Dragged(_start, _side, MathF.Round(p.X - from.X), MathF.Round(p.Y - from.Y), shift);
                Pending(Made(d, f));
                break;
            case ImageTool.Lasso:
                if (SKPoint.Distance(_path![^1], p) * _zoom >= 2) _path.Add(p);
                break;
            case ImageTool.SelectBox or ImageTool.SelectEllipse or ImageTool.Blur or ImageTool.Pixelate:
                _box = Box(from, p, 0);
                break;
            case ImageTool.Crop:
                _box = SKRect.Intersect(Box(from, p, Settings.Ratio), new(0, 0, d.Width, d.Height));
                CropChanged?.Invoke();
                break;
            case ImageTool.Arrow or ImageTool.Line or ImageTool.Rectangle or ImageTool.Ellipse or ImageTool.Highlight or ImageTool.Bubble:
                Pending(With(d, NewMark(KindOf(_tool), from, Straight(from, p, KindOf(_tool), shift))));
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
        float far = SKPoint.Distance(from, _last) * (float)_zoom;
        if (_stroke != null)
        {
            EndStroke(d);
            return;
        }
        switch (_tool)
        {
            case ImageTool.Move:
                if (_pending is not { } moved || far < 2) { if (_moving != null) _moving.To = _start; }
                else if (_moving is { } f) Finish(moved, f, _side == (0, 0) ? "Move" : "Change size");
                else Edited?.Invoke(moved, "Move");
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
            case ImageTool.Blur or ImageTool.Pixelate:
                if (_box is { Width: > 1, Height: > 1 } hide) Hide(d, SKRectI.Round(hide), _tool == ImageTool.Pixelate);
                break;
            default:
                if (_pending == null || far < 3) break;
                if (_tool == ImageTool.Bubble) TextAsked?.Invoke(NewMark(MarkKind.Bubble, from, _last) is var m ? m with { A = _last, B = from } : m, true);
                else Edited?.Invoke(_pending, _pending.Layer.Name);
                break;
        }
    }

    void Choose(ImageDoc d, Selection? more)
    {
        var now = Selection.Join(d.Selected, more, _how);
        if (now != d.Selected) Edited?.Invoke(d with { Selected = now }, "Select");
    }

    static MarkKind KindOf(ImageTool tool) => Enum.Parse<MarkKind>(tool.ToString());

    Mark NewMark(MarkKind kind, SKPoint a, SKPoint b) => new()
    {
        Kind = kind, A = a, B = b, Color = kind == MarkKind.Highlight ? Settings.MarkerColor : Settings.Color, Size = Settings.LineSize, Filled = Settings.Filled, Font = Settings.Font, FontSize = Settings.FontSize, Bold = Settings.Bold
    };

    static ImageDoc With(ImageDoc d, Mark m) => d.Add(new() { Name = m.Name, Mark = m, Blend = m.Kind == MarkKind.Highlight ? SKBlendMode.Multiply : SKBlendMode.SrcOver });

    public void AddMark(ImageDoc d, Mark m) => Edited?.Invoke(With(d, m), m.Name);

    /// <summary>Marks are not painted on, so they get an empty layer above them.</summary>
    static ImageDoc Paintable(ImageDoc d)
    {
        if (!d.Layer.Visible) throw new InvalidOperationException("The layer is hidden. Show it first with the eye in the list of layers.");
        return d.Layer.Pixels != null ? d : d.Add(new() { Name = "Paint", Pixels = Pixel.New(d.Width, d.Height) });
    }

    /// <summary>Hides private things. It goes into the pixels for good, on every layer that shows, so nothing of them stays in the file below.</summary>
    void Hide(ImageDoc d, SKRectI area, bool squares)
    {
        area = SKRectI.Intersect(area, new(0, 0, d.Width, d.Height));
        if (area.IsEmpty) return;
        using var path = new SKPath();
        path.AddRect(area);
        var where = Selection.Of(path, d.Width, d.Height);
        ImageLayer Hidden(ImageLayer l)
        {
            if (!l.Visible || l.Mark is { } m && !m.Bounds.IntersectsWith(area)) return l;
            var old = l.ToPixels(d.Width, d.Height);
            return l with { Mark = null, Pixels = squares ? Pixel.Pixelate(old, Math.Max(2, Settings.Strength), area) : Pixel.Within(old, Pixel.Blur(old, Settings.Strength), where) };
        }
        Edited?.Invoke(d with { Layers = [.. d.Layers.Select(Hidden)] }, squares ? "Pixelate" : "Blur");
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
        _stroke = new(d.Width, d.Height, Settings.BrushSize, _tool == ImageTool.Heal ? 0.9f : Settings.Hardness / 100f);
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
        if (d.Layer.Mask == _work) _stroke.PaintMask(_doc!.Layer.Mask!, _work, area, (byte)(_tool == ImageTool.Brush ? 255 : 0), opacity, d.Selected);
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
        Paint(d, area);
    }

    void EndStroke(ImageDoc d)
    {
        var (stroke, now) = (_stroke!, _pending!);
        if (stroke.All.IsEmpty) return;
        if (_tool == ImageTool.Heal) now = now.With(now.Layer with { Pixels = stroke.Heal(_base!.Layer.Pixels!, d.Selected) });
        Edited?.Invoke(now, now.Layer.Mask == _work && _work != null ? "Change the mask" : _tool switch { ImageTool.Brush => "Paint", ImageTool.Eraser => "Erase", ImageTool.Clone => "Clone", _ => "Repair" });
    }
}
