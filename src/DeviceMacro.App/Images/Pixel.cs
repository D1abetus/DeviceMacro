using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <summary>Works on the pixels of whole bitmaps. The ones it gets are never changed.</summary>
public static unsafe class Pixel
{
    public static SKBitmap New(int width, int height)
    {
        var b = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        b.Erase(SKColors.Transparent);
        return b;
    }

    public static SKBitmap NewMask(int width, int height, byte value = 0)
    {
        var b = new SKBitmap(new SKImageInfo(width, height, SKColorType.Alpha8, SKAlphaType.Premul));
        for (int y = 0; y < height; y++) new Span<byte>(Row(b, y), width).Fill(value);
        return b;
    }

    public static SKBitmap Copy(SKBitmap from)
    {
        var b = new SKBitmap(from.Info);
        long bytes = Math.Min((long)b.RowBytes, from.RowBytes);
        for (int y = 0; y < from.Height; y++) Buffer.MemoryCopy(Row(from, y), Row(b, y), bytes, bytes);
        return b;
    }

    public static byte* Row(SKBitmap b, int y) => (byte*)b.GetPixels() + (long)y * b.RowBytes;

    /// <summary>The color of one pixel, not weakened by its opacity.</summary>
    public static SKColor At(SKBitmap b, int x, int y) => b.GetPixel(x, y);

    public delegate void Change(ref byte r, ref byte g, ref byte b);

    /// <summary>Changes the color of every pixel by itself. The opacity stays.</summary>
    public static SKBitmap Each(SKBitmap from, Change change)
    {
        var to = Copy(from);
        Parallel.For(0, to.Height, y =>
        {
            byte* p = Row(to, y);
            for (int x = 0; x < to.Width; x++, p += 4)
            {
                int a = p[3];
                if (a == 0) continue;
                if (a == 255) change(ref p[2], ref p[1], ref p[0]);
                else
                {
                    byte r = (byte)Math.Min(255, (p[2] * 255 + a / 2) / a), g = (byte)Math.Min(255, (p[1] * 255 + a / 2) / a), b = (byte)Math.Min(255, (p[0] * 255 + a / 2) / a);
                    change(ref r, ref g, ref b);
                    (p[2], p[1], p[0]) = (Part(r, a), Part(g, a), Part(b, a));
                }
            }
        });
        return to;
    }

    public static byte Part(int value, int of255) => (byte)((value * of255 + 127) / 255);

    /// <summary>The new pixels where something is selected, and the old ones elsewhere.</summary>
    public static SKBitmap Within(SKBitmap old, SKBitmap now, Selection? where)
    {
        if (where == null) return now;
        var to = Copy(old);
        var b = where.Bounds;
        Parallel.For(b.Top, b.Bottom, y =>
        {
            byte* t = Row(to, y) + b.Left * 4, n = Row(now, y) + b.Left * 4, m = Row(where.Mask, y) + b.Left;
            for (int x = b.Left; x < b.Right; x++, t += 4, n += 4, m++)
                for (int c = 0; c < 4; c++) t[c] = (byte)((t[c] * (255 - *m) + n[c] * *m + 127) / 255);
        });
        return to;
    }

    /// <summary>The same for a mask.</summary>
    public static SKBitmap MaskWithin(SKBitmap old, SKBitmap now, Selection where)
    {
        var to = Copy(old);
        var b = where.Bounds;
        for (int y = b.Top; y < b.Bottom; y++)
        {
            byte* t = Row(to, y), n = Row(now, y), m = Row(where.Mask, y);
            for (int x = b.Left; x < b.Right; x++) t[x] = (byte)((t[x] * (255 - m[x]) + n[x] * m[x] + 127) / 255);
        }
        return to;
    }

    public static SKBitmap Blur(SKBitmap from, float sigma)
    {
        var to = New(from.Width, from.Height);
        using var canvas = new SKCanvas(to);
        using var filter = SKImageFilter.CreateBlur(sigma, sigma);
        // The pixels at the edges go on outside the image, or its edges would become see-through.
        using var all = from.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp);
        using var paint = new SKPaint { ImageFilter = filter, BlendMode = SKBlendMode.Src, Shader = all };
        canvas.DrawRect(SKRect.Inflate(from.Info.Rect, 3 * sigma + 1, 3 * sigma + 1), paint);
        return to;
    }

    public static SKBitmap Sharpen(SKBitmap from, int percent)
    {
        using var soft = Blur(from, 1.5f);
        var to = Copy(from);
        Parallel.For(0, to.Height, y =>
        {
            byte* t = Row(to, y), s = Row(soft, y);
            for (int x = 0; x < to.Width; x++, t += 4, s += 4)
                for (int c = 0; c < 3; c++) t[c] = (byte)Math.Clamp(t[c] + (t[c] - s[c]) * percent / 50, 0, t[3]);
        });
        return to;
    }

    /// <summary>Makes big squares of one color. Each has the average of what was in it, so the squares tell little of it.</summary>
    public static SKBitmap Pixelate(SKBitmap from, int side, SKRectI area)
    {
        var to = Copy(from);
        area = SKRectI.Intersect(area, from.Info.Rect);
        for (int top = area.Top; top < area.Bottom; top += side)
            for (int left = area.Left; left < area.Right; left += side)
            {
                int right = Math.Min(left + side, area.Right), bottom = Math.Min(top + side, area.Bottom), count = (right - left) * (bottom - top);
                long a = 0, r = 0, g = 0, b = 0;
                for (int y = top; y < bottom; y++)
                {
                    byte* p = Row(from, y) + left * 4;
                    for (int x = left; x < right; x++, p += 4) (b, g, r, a) = (b + p[0], g + p[1], r + p[2], a + p[3]);
                }
                for (int y = top; y < bottom; y++)
                {
                    byte* p = Row(to, y) + left * 4;
                    for (int x = left; x < right; x++, p += 4) (p[0], p[1], p[2], p[3]) = ((byte)(b / count), (byte)(g / count), (byte)(r / count), (byte)(a / count));
                }
            }
        return to;
    }

    /// <summary>The smallest box around what is not fully see-through. Empty when there is nothing.</summary>
    public static SKRectI Bounds(SKBitmap b)
    {
        int each = b.BytesPerPixel, left = b.Width, right = 0, top = b.Height, bottom = 0;
        for (int y = 0; y < b.Height; y++)
        {
            byte* p = Row(b, y) + each - 1;
            int first = 0, last = b.Width - 1;
            while (first <= last && p[first * each] == 0) first++;
            if (first > last) continue;
            while (p[last * each] == 0) last--;
            (left, right, top, bottom) = (Math.Min(left, first), Math.Max(right, last + 1), Math.Min(top, y), y + 1);
        }
        return right == 0 ? SKRectI.Empty : new(left, top, right, bottom);
    }

    /// <summary>How many pixels there are of each brightness, for levels and curves.</summary>
    public static int[] Histogram(SKBitmap b, Selection? where = null)
    {
        var all = new int[256];
        int step = Math.Max(1, (int)Math.Sqrt((double)b.Width * b.Height / 1_000_000));
        for (int y = 0; y < b.Height; y += step)
        {
            byte* p = Row(b, y);
            byte* m = where == null ? null : Row(where.Mask, y);
            for (int x = 0; x < b.Width; x += step)
            {
                int a = p[x * 4 + 3];
                if (a < 128 || m != null && m[x] < 128) continue;
                all[Math.Min(255, (p[x * 4 + 2] * 299 + p[x * 4 + 1] * 587 + p[x * 4] * 114) / 1000 * 255 / a)]++;
            }
        }
        return all;
    }
}

/// <summary>Changes of light and color.</summary>
public static class Adjust
{
    static Pixel.Change Table(byte[] t) => (ref byte r, ref byte g, ref byte b) => (r, g, b) = (t[r], t[g], t[b]);
    static byte[] Make(Func<double, double> f) => [.. Enumerable.Range(0, 256).Select(i => (byte)Math.Clamp(Math.Round(f(i / 255.0) * 255), 0, 255))];

    /// <param name="bright">-100 to 100.</param>
    /// <param name="contrast">-100 to 100.</param>
    public static Pixel.Change Light(int bright, int contrast)
    {
        double slope = contrast < 0 ? 1 + contrast / 100.0 : 1 + contrast / 100.0 * 3;
        return Table(Make(v => (v - 0.5) * slope + 0.5 + bright / 200.0));
    }

    public static Pixel.Change Levels(int black, int white, double gamma) => Table(LevelTable(black, white, gamma));
    public static byte[] LevelTable(int black, int white, double gamma) => Make(v => Math.Pow(Math.Clamp((v * 255 - black) / Math.Max(1, white - black), 0, 1), 1 / gamma));

    /// <summary>Spreads the brightness over the whole scale. A few odd pixels at the ends do not count.</summary>
    public static (int Black, int White) AutoLevels(int[] histogram)
    {
        long all = histogram.Sum(v => (long)v), skip = all / 200;
        int black = 0, white = 255;
        for (long n = 0; black < 255 && (n += histogram[black]) <= skip; black++) { }
        for (long n = 0; white > 0 && (n += histogram[white]) <= skip; white--) { }
        return white - black < 8 ? (0, 255) : (black, white);
    }

    /// <summary>One curve for everything, and one for each color after it.</summary>
    public static Pixel.Change Curves(byte[] all, byte[] red, byte[] green, byte[] blue) => (ref byte r, ref byte g, ref byte b) => (r, g, b) = (red[all[r]], green[all[g]], blue[all[b]]);

    /// <summary>A smooth curve through the points, which never goes past them on the way.</summary>
    public static byte[] Curve(IReadOnlyList<(double X, double Y)> points)
    {
        var p = points.OrderBy(a => a.X).ToArray();
        int n = p.Length;
        if (n == 0) return Make(v => v);
        var slope = new double[Math.Max(1, n - 1)];
        for (int i = 0; i < n - 1; i++) slope[i] = (p[i + 1].Y - p[i].Y) / Math.Max(1e-6, p[i + 1].X - p[i].X);
        // Fritsch and Carlson's monotone cubic curve.
        var tangent = new double[n];
        for (int i = 0; i < n; i++)
            tangent[i] = n == 1 ? 0 : i == 0 ? slope[0] : i == n - 1 ? slope[^1] : slope[i - 1] * slope[i] <= 0 ? 0 : 2 / (1 / slope[i - 1] + 1 / slope[i]);
        return Make(v =>
        {
            if (v <= p[0].X) return p[0].Y;
            if (v >= p[^1].X) return p[^1].Y;
            int i = 0;
            while (v > p[i + 1].X) i++;
            double h = p[i + 1].X - p[i].X, t = (v - p[i].X) / h, t2 = t * t, t3 = t2 * t;
            return (2 * t3 - 3 * t2 + 1) * p[i].Y + (t3 - 2 * t2 + t) * h * tangent[i] + (3 * t2 - 2 * t3) * p[i + 1].Y + (t3 - t2) * h * tangent[i + 1];
        });
    }

    /// <param name="hue">-180 to 180 degrees.</param>
    /// <param name="strong">-100 to 100: gray, or stronger colors.</param>
    /// <param name="light">-100 to 100: black or white.</param>
    public static Pixel.Change Color(int hue, int strong, int light) => (ref byte r, ref byte g, ref byte b) =>
    {
        new SKColor(r, g, b).ToHsl(out float h, out float s, out float l);
        s = strong < 0 ? s * (100 + strong) / 100 : Math.Min(100, s * (1 + strong / 50f));
        l = light < 0 ? l * (100 + light) / 100 : l + (100 - l) * light / 100;
        var c = SKColor.FromHsl((h + hue + 360) % 360, s, l);
        (r, g, b) = (c.Red, c.Green, c.Blue);
    };

    public static readonly Pixel.Change Gray = (ref byte r, ref byte g, ref byte b) => r = g = b = (byte)((r * 299 + g * 587 + b * 114 + 500) / 1000);
    public static readonly Pixel.Change Invert = (ref byte r, ref byte g, ref byte b) => (r, g, b) = ((byte)(255 - r), (byte)(255 - g), (byte)(255 - b));
    public static readonly Pixel.Change Sepia = (ref byte r, ref byte g, ref byte b) =>
        (r, g, b) = ((byte)Math.Min(255, (r * 393 + g * 769 + b * 189) / 1000), (byte)Math.Min(255, (r * 349 + g * 686 + b * 168) / 1000), (byte)Math.Min(255, (r * 272 + g * 534 + b * 131) / 1000));
}
