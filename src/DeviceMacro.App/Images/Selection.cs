using SkiaSharp;

namespace DeviceMacro.App.Images;

public enum SelectHow { New, Add, Subtract }

/// <summary>A part of the image. Its edge can be soft.</summary>
public sealed unsafe class Selection
{
    /// <summary>How much of each pixel is selected, as big as the image.</summary>
    public SKBitmap Mask { get; }
    public SKRectI Bounds { get; }

    Selection(SKBitmap mask, SKRectI bounds) => (Mask, Bounds) = (mask, bounds);

    /// <summary>Null when nothing is selected in the mask.</summary>
    public static Selection? Of(SKBitmap mask) => Pixel.Bounds(mask) is { IsEmpty: false } b ? new(mask, b) : null;

    public static Selection? Of(SKPath path, int width, int height)
    {
        var mask = Pixel.NewMask(width, height);
        using var canvas = new SKCanvas(mask);
        // The sides of a box are on whole pixels, and others are smooth.
        using var paint = new SKPaint { Color = SKColors.White, IsAntialias = !path.IsRect };
        canvas.DrawPath(path, paint);
        canvas.Flush();
        return Of(mask);
    }

    public static Selection All(int width, int height) => new(Pixel.NewMask(width, height, 255), new(0, 0, width, height));

    public static Selection? Join(Selection? old, Selection? more, SelectHow how)
    {
        if (how == SelectHow.New || old == null) return how == SelectHow.Subtract ? null : more;
        if (more == null) return old;
        var mask = Pixel.Copy(old.Mask);
        for (int y = more.Bounds.Top; y < more.Bounds.Bottom; y++)
        {
            byte* a = Pixel.Row(mask, y), b = Pixel.Row(more.Mask, y);
            for (int x = more.Bounds.Left; x < more.Bounds.Right; x++) a[x] = how == SelectHow.Add ? Math.Max(a[x], b[x]) : Math.Min(a[x], (byte)(255 - b[x]));
        }
        return Of(mask);
    }

    public static Selection? Invert(Selection? old, int width, int height)
    {
        if (old == null) return All(width, height);
        return Of(Inverted(old.Mask));
    }

    public static SKBitmap Inverted(SKBitmap mask)
    {
        var to = Pixel.Copy(mask);
        for (int y = 0; y < to.Height; y++)
        {
            byte* p = Pixel.Row(to, y);
            for (int x = 0; x < to.Width; x++) p[x] = (byte)(255 - p[x]);
        }
        return to;
    }

    /// <summary>Makes the edge soft.</summary>
    public Selection? Feather(float pixels)
    {
        var to = Pixel.NewMask(Mask.Width, Mask.Height);
        using (var canvas = new SKCanvas(to))
        {
            using var filter = SKImageFilter.CreateBlur(pixels / 2, pixels / 2);
            using var paint = new SKPaint { ImageFilter = filter, Color = SKColors.White };
            canvas.DrawBitmap(Mask, 0, 0, paint);
        }
        return Of(to);
    }

    /// <summary>The magic wand: what has nearly the same color as the pixel at the place.</summary>
    /// <param name="tolerance">0 to 100. 0 takes only the same color.</param>
    /// <param name="touching">Only what the place reaches without going over other colors.</param>
    public static Selection? Wand(SKBitmap image, int x, int y, int tolerance, bool touching)
    {
        int w = image.Width, h = image.Height;
        if (x < 0 || y < 0 || x >= w || y >= h) return null;
        byte* c = Pixel.Row(image, y) + x * 4;
        int b = c[0], g = c[1], r = c[2], a = c[3], most = (int)(tolerance * 2.55);
        // Called for every pixel, so the channels are compared one by one.
        bool Same(byte* p) => Math.Abs(p[0] - b) <= most && Math.Abs(p[1] - g) <= most && Math.Abs(p[2] - r) <= most && Math.Abs(p[3] - a) <= most;
        var mask = Pixel.NewMask(w, h);
        if (!touching)
        {
            Parallel.For(0, h, row =>
            {
                byte* p = Pixel.Row(image, row), m = Pixel.Row(mask, row);
                for (int i = 0; i < w; i++) if (Same(p + i * 4)) m[i] = 255;
            });
            return Of(mask);
        }
        var next = new Stack<(int X, int Y)>();
        next.Push((x, y));
        while (next.TryPop(out var at))
        {
            byte* p = Pixel.Row(image, at.Y), m = Pixel.Row(mask, at.Y);
            if (m[at.X] != 0) continue;
            int left = at.X, right = at.X;
            while (left > 0 && m[left - 1] == 0 && Same(p + (left - 1) * 4)) left--;
            while (right < w - 1 && m[right + 1] == 0 && Same(p + (right + 1) * 4)) right++;
            for (int i = left; i <= right; i++) m[i] = 255;
            foreach (int near in new[] { at.Y - 1, at.Y + 1 })
            {
                if (near < 0 || near >= h) continue;
                byte* q = Pixel.Row(image, near), n = Pixel.Row(mask, near);
                bool inside = false;
                for (int i = left; i <= right; i++)
                {
                    bool good = n[i] == 0 && Same(q + i * 4);
                    if (good && !inside) next.Push((i, near));
                    inside = good;
                }
            }
        }
        return Of(mask);
    }

    List<(int X1, int Y1, int X2, int Y2)>? _outline;

    /// <summary>The lines around what is at least half selected, along the sides of the pixels.</summary>
    public IReadOnlyList<(int X1, int Y1, int X2, int Y2)> Outline => _outline ??= Lines();

    List<(int, int, int, int)> Lines()
    {
        var all = new List<(int, int, int, int)>();
        bool In(int x, int y) => x >= 0 && y >= 0 && x < Mask.Width && y < Mask.Height && Pixel.Row(Mask, y)[x] > 127;
        for (int y = Bounds.Top; y <= Bounds.Bottom; y++)
            for (int x = Bounds.Left, start = -1; x <= Bounds.Right; x++)
            {
                bool edge = x < Bounds.Right && In(x, y - 1) != In(x, y);
                if (edge && start < 0) start = x;
                if (edge || start < 0) continue;
                all.Add((start, y, x, y));
                start = -1;
            }
        for (int x = Bounds.Left; x <= Bounds.Right; x++)
            for (int y = Bounds.Top, start = -1; y <= Bounds.Bottom; y++)
            {
                bool edge = y < Bounds.Bottom && In(x - 1, y) != In(x, y);
                if (edge && start < 0) start = y;
                if (edge || start < 0) continue;
                all.Add((x, start, x, y));
                start = -1;
            }
        return all;
    }
}
