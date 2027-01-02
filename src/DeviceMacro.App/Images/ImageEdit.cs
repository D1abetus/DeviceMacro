using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <summary>Edits of a whole image, with all its layers.</summary>
public static class ImageEdit
{
    static SKBitmap Redraw(SKBitmap from, int width, int height, SKMatrix m, bool smooth)
    {
        bool mask = from.ColorType == SKColorType.Alpha8;
        var to = mask ? Pixel.NewMask(width, height) : Pixel.New(width, height);
        using var canvas = new SKCanvas(to);
        canvas.SetMatrix(m);
        using var paint = new SKPaint { FilterQuality = smooth ? SKFilterQuality.High : SKFilterQuality.None, IsAntialias = smooth, Color = SKColors.White };
        canvas.DrawBitmap(from, 0, 0, paint);
        return to;
    }

    /// <param name="scale">How much bigger marks become.</param>
    static ImageDoc Through(ImageDoc doc, int width, int height, SKMatrix m, float scale, bool smooth, Func<SKBitmap, SKBitmap>? pixels = null)
    {
        ImageDoc.Check(width, height);
        pixels ??= b => Redraw(b, width, height, m, smooth);
        return new(width, height, [.. doc.Layers.Select(l => l with
        {
            Pixels = l.Pixels == null ? null : pixels(l.Pixels), Mask = l.Mask == null ? null : pixels(l.Mask), Mark = l.Mark?.Through(m, scale), Effects = l.Effects.Scaled(scale)
        })], doc.Active) { Guides = Guide.Through(doc.Guides, m, width, height) };
    }

    public static ImageDoc Crop(ImageDoc doc, SKRectI to)
    {
        to = SKRectI.Intersect(to, new(0, 0, doc.Width, doc.Height));
        if (to.IsEmpty) throw new InvalidOperationException("There is nothing to keep.");
        return Through(doc, to.Width, to.Height, SKMatrix.CreateTranslation(-to.Left, -to.Top), 1, false);
    }

    /// <summary>More or less room around the image.</summary>
    /// <param name="x">Where the image goes across the new room, 0 to 1.</param>
    public static ImageDoc Canvas(ImageDoc doc, int width, int height, double x = 0.5, double y = 0.5) =>
        Through(doc, width, height, SKMatrix.CreateTranslation((int)Math.Round((width - doc.Width) * x), (int)Math.Round((height - doc.Height) * y)), 1, false);

    /// <summary>The canvas takes another box of the image, which can go over its edges.</summary>
    public static ImageDoc Canvas(ImageDoc doc, SKRectI to) => Through(doc, to.Width, to.Height, SKMatrix.CreateTranslation(-to.Left, -to.Top), 1, false);

    public static ImageDoc Resize(ImageDoc doc, int width, int height, bool smooth = true)
    {
        float x = (float)width / doc.Width, y = (float)height / doc.Height;
        return Through(doc, width, height, SKMatrix.CreateScale(x, y), (x + y) / 2, smooth, b => Scaled(b, width, height, smooth));
    }

    /// <summary>In halves when it gets much smaller, or thin lines would be lost on the way.</summary>
    public static SKBitmap Scaled(SKBitmap from, int width, int height, bool smooth = true)
    {
        var now = from;
        while (smooth && now.Width >= width * 2 && now.Height >= height * 2)
        {
            var (w, h) = ((now.Width + 1) / 2, (now.Height + 1) / 2);
            now = Stretch(now, w, h, SKFilterQuality.Low);
        }
        return now.Width == width && now.Height == height ? now == from ? Pixel.Copy(from) : now : Stretch(now, width, height, !smooth ? SKFilterQuality.None : width > now.Width ? SKFilterQuality.High : SKFilterQuality.Medium);
    }

    static SKBitmap Stretch(SKBitmap from, int width, int height, SKFilterQuality quality)
    {
        var to = from.ColorType == SKColorType.Alpha8 ? Pixel.NewMask(width, height) : Pixel.New(width, height);
        using var canvas = new SKCanvas(to);
        using var image = SKImage.FromBitmap(from);
        // Clamped at the edges, or they would become see-through.
        using var shader = image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, SKMatrix.CreateScale((float)width / from.Width, (float)height / from.Height));
        using var paint = new SKPaint { Shader = shader, FilterQuality = quality, Color = SKColors.White };
        canvas.DrawRect(0, 0, width, height, paint);
        return to;
    }

    /// <summary>A quarter of a turn.</summary>
    public static ImageDoc Turn(ImageDoc doc, bool right)
    {
        var m = right ? SKMatrix.CreateTranslation(doc.Height, 0).PreConcat(SKMatrix.CreateRotationDegrees(90)) : SKMatrix.CreateTranslation(0, doc.Width).PreConcat(SKMatrix.CreateRotationDegrees(-90));
        return Through(doc, doc.Height, doc.Width, Whole(m), 1, false);
    }

    /// <summary>A sine of 90 degrees has an error in its last digits, which would move the pixels.</summary>
    static SKMatrix Whole(SKMatrix m) => new(MathF.Round(m.ScaleX), MathF.Round(m.SkewX), MathF.Round(m.TransX), MathF.Round(m.SkewY), MathF.Round(m.ScaleY), MathF.Round(m.TransY), 0, 0, 1);

    public static ImageDoc Flip(ImageDoc doc, bool across) =>
        Through(doc, doc.Width, doc.Height, across ? new(-1, 0, doc.Width, 0, 1, 0, 0, 0, 1) : new(1, 0, 0, 0, -1, doc.Height, 0, 0, 1), 1, false);

    /// <summary>Turns by any angle. The image grows so that its corners fit.</summary>
    public static ImageDoc Rotate(ImageDoc doc, double degrees)
    {
        double a = degrees * Math.PI / 180, cos = Math.Abs(Math.Cos(a)), sin = Math.Abs(Math.Sin(a));
        int w = (int)Math.Ceiling(doc.Width * cos + doc.Height * sin - 0.01), h = (int)Math.Ceiling(doc.Width * sin + doc.Height * cos - 0.01);
        var m = SKMatrix.CreateTranslation(w / 2f, h / 2f).PreConcat(SKMatrix.CreateRotationDegrees((float)degrees)).PreConcat(SKMatrix.CreateTranslation(-doc.Width / 2f, -doc.Height / 2f));
        return Through(doc, w, h, m, 1, true);
    }

    /// <summary>Turned in the middle of an image that stays as big as it was.</summary>
    public static ImageDoc Turned(ImageDoc doc, double degrees) => Through(doc, doc.Width, doc.Height, SKMatrix.CreateRotationDegrees((float)degrees, doc.Width / 2f, doc.Height / 2f), 1, true);

    /// <summary>Takes away the see-through or one-colored edges around the image.</summary>
    public static ImageDoc Trim(ImageDoc doc)
    {
        using var all = doc.Render();
        var box = Pixel.Bounds(all);
        if (box == all.Info.Rect)
        {
            // Nothing see-through, so the color of the corner is the edge.
            using var edge = Selection.Wand(all, 0, 0, 2, false)!.Mask;
            box = Pixel.Bounds(Selection.Inverted(edge));
        }
        if (box.IsEmpty || box == all.Info.Rect) throw new InvalidOperationException("There is no empty edge around the image.");
        return Crop(doc, box);
    }

    /// <summary>Rounds the corners of the layer.</summary>
    public static SKBitmap Round(SKBitmap from, float radius)
    {
        var to = Pixel.New(from.Width, from.Height);
        using var canvas = new SKCanvas(to);
        using var shape = new SKRoundRect(new(0, 0, from.Width, from.Height), radius);
        canvas.ClipRoundRect(shape, antialias: true);
        canvas.DrawBitmap(from, 0, 0);
        return to;
    }

    /// <summary>Fills the selection, or everything.</summary>
    public static SKBitmap Fill(SKBitmap from, Selection? where, SKColor color)
    {
        var full = Pixel.New(from.Width, from.Height);
        full.Erase(color);
        return Pixel.Within(from, full, where);
    }

    /// <summary>Only what is selected, and nothing around it.</summary>
    public static SKBitmap Only(SKBitmap from, Selection? where) => where == null ? from : Pixel.Within(Pixel.New(from.Width, from.Height), from, where);
}

/// <summary>Paints with a round or a square brush. It counts how much of each pixel the whole stroke covers, so that a stroke does not get darker where it goes over itself.</summary>
public sealed unsafe class Stroke
{
    readonly byte[] _cover;
    readonly int _width, _height;
    readonly float _radius, _hard;
    readonly bool _square;
    SKPoint? _last;
    public SKRectI All { get; private set; }

    /// <param name="hard">0 to 1. 1 has a sharp edge.</param>
    public Stroke(int width, int height, float size, float hard, bool square = false) =>
        (_width, _height, _radius, _hard, _square, _cover) = (width, height, Math.Max(0.5f, size / 2), Math.Clamp(hard, 0, 1), square, new byte[width * height]);

    public byte At(int x, int y) => _cover[y * _width + x];

    /// <summary>Goes on to a place, and tells what changed.</summary>
    public SKRectI To(SKPoint p)
    {
        var from = _last ?? p;
        _last = p;
        float length = SKPoint.Distance(from, p), step = Math.Max(0.5f, _radius * 0.15f);
        int count = (int)Math.Ceiling(length / step);
        for (int i = 0; i <= count; i++) Dab(count == 0 ? p : new(from.X + (p.X - from.X) * i / count, from.Y + (p.Y - from.Y) * i / count));
        int reach = (int)Math.Ceiling(_radius) + 2;
        var changed = SKRectI.Intersect(new((int)Math.Min(from.X, p.X) - reach, (int)Math.Min(from.Y, p.Y) - reach, (int)Math.Max(from.X, p.X) + reach, (int)Math.Max(from.Y, p.Y) + reach), new(0, 0, _width, _height));
        if (!changed.IsEmpty) All = All.IsEmpty ? changed : SKRectI.Union(All, changed);
        return changed;
    }

    void Dab(SKPoint p)
    {
        int reach = (int)Math.Ceiling(_radius) + 1, left = Math.Max(0, (int)p.X - reach), right = Math.Min(_width - 1, (int)p.X + reach);
        float soft = Math.Max(1, _radius * (1 - _hard)), inner = _radius + 0.5f - soft;
        for (int y = Math.Max(0, (int)p.Y - reach); y <= Math.Min(_height - 1, (int)p.Y + reach); y++)
            for (int x = left; x <= right; x++)
            {
                float dx = x + 0.5f - p.X, dy = y + 0.5f - p.Y, d = _square ? Math.Max(Math.Abs(dx), Math.Abs(dy)) : MathF.Sqrt(dx * dx + dy * dy);
                if (d >= inner + soft) continue;
                float v = d <= inner ? 1 : 1 - (d - inner) / soft;
                if (_hard < 1) v = v * v * (3 - 2 * v);
                byte now = (byte)(v * 255 + 0.5f);
                ref byte old = ref _cover[y * _width + x];
                if (now > old) old = now;
            }
    }

    /// <summary>How much is painted on a pixel, 0 to 255.</summary>
    int Strength(int x, int y, byte* selected, int opacity)
    {
        int v = _cover[y * _width + x] * opacity / 255;
        return selected == null ? v : v * selected[x] / 255;
    }

    /// <summary>Paints a color, or takes away when there is none.</summary>
    public void Paint(SKBitmap old, SKBitmap to, SKRectI area, SKColor? color, int opacity, Selection? where)
    {
        for (int y = area.Top; y < area.Bottom; y++)
        {
            byte* o = Pixel.Row(old, y) + area.Left * 4, t = Pixel.Row(to, y) + area.Left * 4, m = where == null ? null : Pixel.Row(where.Mask, y);
            for (int x = area.Left; x < area.Right; x++, o += 4, t += 4)
            {
                int a = Strength(x, y, m, opacity);
                if (color is { } c)
                {
                    a = a * c.Alpha / 255;
                    (t[0], t[1], t[2], t[3]) = (Mix(o[0], c.Blue, a), Mix(o[1], c.Green, a), Mix(o[2], c.Red, a), Mix(o[3], 255, a));
                }
                else (t[0], t[1], t[2], t[3]) = (Mix(o[0], 0, a), Mix(o[1], 0, a), Mix(o[2], 0, a), Mix(o[3], 0, a));
            }
        }
    }

    /// <summary>What the whole stroke covers, as a selection.</summary>
    public Selection? Covered()
    {
        var mask = Pixel.NewMask(_width, _height);
        for (int y = 0; y < _height; y++) _cover.AsSpan(y * _width, _width).CopyTo(new Span<byte>(Pixel.Row(mask, y), _width));
        return Selection.Of(mask);
    }

    /// <summary>Brings out another version of the image under the brush.</summary>
    public void Show(SKBitmap old, SKBitmap other, SKBitmap to, SKRectI area, Selection? where)
    {
        for (int y = area.Top; y < area.Bottom; y++)
        {
            byte* o = Pixel.Row(old, y) + area.Left * 4, n = Pixel.Row(other, y) + area.Left * 4, t = Pixel.Row(to, y) + area.Left * 4, m = where == null ? null : Pixel.Row(where.Mask, y);
            for (int x = area.Left; x < area.Right; x++, o += 4, n += 4, t += 4)
            {
                int a = Strength(x, y, m, 255);
                for (int c = 0; c < 4; c++) t[c] = Mix(o[c], n[c], a);
            }
        }
    }

    /// <summary>Copies from another place of the image.</summary>
    public void Clone(SKBitmap old, SKBitmap to, SKRectI area, SKPointI from, int opacity, Selection? where)
    {
        for (int y = area.Top; y < area.Bottom; y++)
        {
            byte* o = Pixel.Row(old, y) + area.Left * 4, t = Pixel.Row(to, y) + area.Left * 4, m = where == null ? null : Pixel.Row(where.Mask, y);
            for (int x = area.Left; x < area.Right; x++, o += 4, t += 4)
            {
                int sx = x + from.X, sy = y + from.Y, a = sx < 0 || sy < 0 || sx >= _width || sy >= _height ? 0 : Strength(x, y, m, opacity);
                byte* s = a == 0 ? o : Pixel.Row(old, sy) + sx * 4;
                for (int c = 0; c < 4; c++) t[c] = Mix(o[c], s[c], a);
            }
        }
    }

    /// <summary>Paints on a mask: shows or hides.</summary>
    public void PaintMask(SKBitmap old, SKBitmap to, SKRectI area, byte value, int opacity, Selection? where)
    {
        for (int y = area.Top; y < area.Bottom; y++)
        {
            byte* o = Pixel.Row(old, y), t = Pixel.Row(to, y), m = where == null ? null : Pixel.Row(where.Mask, y);
            for (int x = area.Left; x < area.Right; x++) t[x] = Mix(o[x], value, Strength(x, y, m, opacity));
        }
    }

    static byte Mix(int old, int now, int a) => (byte)((old * (255 - a) + now * a + 127) / 255);

    /// <summary>
    /// Repairs what the stroke covers with a near part of the image that fits there best, and fits its colors to what is around the place.
    /// </summary>
    public SKBitmap Heal(SKBitmap old, Selection? where)
    {
        var to = Pixel.Copy(old);
        var area = All;
        if (area.IsEmpty) return to;
        area.Inflate(2, 2);
        area = SKRectI.Intersect(area, new(0, 0, _width, _height));
        int w = area.Width, h = area.Height;
        var inside = new bool[w * h];
        var edge = new List<(int X, int Y)>();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) inside[y * w + x] = At(x + area.Left, y + area.Top) > 0;
        bool Inside(int x, int y) => x >= 0 && y >= 0 && x < w && y < h && inside[y * w + x];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (!inside[y * w + x] && (Inside(x - 1, y) || Inside(x + 1, y) || Inside(x, y - 1) || Inside(x, y + 1))) edge.Add((x, y));
        if (edge.Count == 0 || Best(old, area, inside, edge) is not { } from) throw new InvalidOperationException("There is not enough of the image around the place to repair it with. Use a smaller brush.");

        // The difference at the edge spreads smoothly inwards, as in Poisson image editing.
        var off = new float[3][];
        for (int c = 0; c < 3; c++)
        {
            var d = off[c] = new float[w * h];
            float mean = 0;
            foreach (var (x, y) in edge) mean += d[y * w + x] = Value(old, x + area.Left, y + area.Top, c) - Value(old, x + area.Left + from.X, y + area.Top + from.Y, c);
            mean /= edge.Count;
            for (int i = 0; i < d.Length; i++) if (inside[i]) d[i] = mean;
        }
        int rounds = Math.Clamp(Math.Max(w, h), 40, 400);
        Parallel.For(0, 3, c =>
        {
            var d = off[c];
            for (int n = 0; n < rounds; n++)
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int i = y * w + x;
                        if (!inside[i]) continue;
                        float sum = 0;
                        int count = 0;
                        if (x > 0) { sum += d[i - 1]; count++; }
                        if (x < w - 1) { sum += d[i + 1]; count++; }
                        if (y > 0) { sum += d[i - w]; count++; }
                        if (y < h - 1) { sum += d[i + w]; count++; }
                        d[i] += 1.85f * (sum / count - d[i]);
                    }
        });
        for (int y = 0; y < h; y++)
        {
            byte* m = where == null ? null : Pixel.Row(where.Mask, y + area.Top);
            for (int x = 0; x < w; x++)
            {
                if (!inside[y * w + x]) continue;
                int px = x + area.Left, py = y + area.Top, a = Strength(px, py, m, 255);
                byte* o = Pixel.Row(old, py) + px * 4, t = Pixel.Row(to, py) + px * 4, s = Pixel.Row(old, py + from.Y) + (px + from.X) * 4;
                for (int c = 0; c < 3; c++) t[c] = Mix(o[c], (int)Math.Clamp(s[c] + off[c][y * w + x], 0, s[3]), a);
                t[3] = Mix(o[3], s[3], a);
            }
        }
        return to;
    }

    static float Value(SKBitmap b, int x, int y, int c) => (Pixel.Row(b, y) + x * 4)[c];

    /// <summary>How far away the part is whose edge is the most like the edge of the place.</summary>
    SKPointI? Best(SKBitmap old, SKRectI area, bool[] inside, List<(int X, int Y)> edge)
    {
        int w = area.Width, h = area.Height, skip = Math.Max(1, edge.Count / 160);
        double best = double.MaxValue;
        SKPointI? found = null;
        var tries = new List<SKPointI>();
        foreach (double far in new[] { 0.6, 0.8, 1.05, 1.4, 1.9, 2.6 })
            for (int i = 0; i < 32; i++) tries.Add(new((int)Math.Round(Math.Cos(i * Math.PI / 16) * w * far), (int)Math.Round(Math.Sin(i * Math.PI / 16) * h * far)));
        for (int round = 0; round < 2; round++)
        {
            foreach (var t in tries)
            {
                if (area.Left + t.X < 0 || area.Top + t.Y < 0 || area.Right + t.X > _width || area.Bottom + t.Y > _height || Meets(t)) continue;
                double sum = 0;
                int count = 0;
                for (int i = 0; i < edge.Count && sum < best * (edge.Count / skip); i += skip, count++)
                {
                    byte* a = Pixel.Row(old, edge[i].Y + area.Top) + (edge[i].X + area.Left) * 4, b = Pixel.Row(old, edge[i].Y + area.Top + t.Y) + (edge[i].X + area.Left + t.X) * 4;
                    for (int c = 0; c < 4; c++) sum += (a[c] - b[c]) * (a[c] - b[c]);
                }
                sum /= count;
                // The nearer of two that are as good.
                sum += (Math.Abs(t.X) + Math.Abs(t.Y)) * 0.02;
                if (sum < best) (best, found) = (sum, t);
            }
            if (found is not { } f) return null;
            // Then around the best one, pixel by pixel.
            tries.Clear();
            for (int y = -6; y <= 6; y++) for (int x = -6; x <= 6; x++) tries.Add(new(f.X + x, f.Y + y));
        }
        return found;

        // What is repaired can't be used for the repair.
        bool Meets(SKPointI t)
        {
            if (Math.Abs(t.X) >= w || Math.Abs(t.Y) >= h) return false;
            int step = Math.Max(1, Math.Min(w, h) / 40);
            for (int y = Math.Max(0, t.Y); y < Math.Min(h, h + t.Y); y += step)
                for (int x = Math.Max(0, t.X); x < Math.Min(w, w + t.X); x += step)
                    if (inside[y * w + x] && inside[(y - t.Y) * w + x - t.X]) return true;
            return false;
        }
    }
}
