using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <summary>What happens to the old selection: it goes away, grows, shrinks, keeps what is in both, or keeps what is in only one of them.</summary>
public enum SelectHow { New, Add, Subtract, Both, One }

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
        if (how == SelectHow.New) return more;
        if (more == null) return old;
        if (old == null) return how is SelectHow.Add or SelectHow.One ? more : null;
        var mask = how == SelectHow.Both ? Pixel.NewMask(old.Mask.Width, old.Mask.Height) : Pixel.Copy(old.Mask);
        for (int y = more.Bounds.Top; y < more.Bounds.Bottom; y++)
        {
            byte* to = Pixel.Row(mask, y), a = Pixel.Row(old.Mask, y), b = Pixel.Row(more.Mask, y);
            for (int x = more.Bounds.Left; x < more.Bounds.Right; x++)
                to[x] = how switch
                {
                    SelectHow.Add => Math.Max(a[x], b[x]), SelectHow.Subtract => Math.Min(a[x], (byte)(255 - b[x])), SelectHow.Both => Math.Min(a[x], b[x]),
                    _ => (byte)(a[x] + b[x] - 2 * a[x] * b[x] / 255)
                };
        }
        return Of(mask);
    }

    /// <summary>The same shape in another place and size. What goes over the edge of the image is left out.</summary>
    public Selection? Moved(SKRect to)
    {
        int w = Mask.Width, h = Mask.Height;
        if (Contours is [{ Length: 4 }])
        {
            using var box = new SKPath();
            box.AddRect(to);
            return Of(box, w, h);
        }
        var mask = Pixel.NewMask(w, h);
        using (var canvas = new SKCanvas(mask))
        {
            bool same = to.Width == Bounds.Width && to.Height == Bounds.Height;
            using var paint = new SKPaint { FilterQuality = same ? SKFilterQuality.None : SKFilterQuality.High, Color = SKColors.White };
            canvas.DrawBitmap(Mask, (SKRect)Bounds, to, paint);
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

    List<SKPointI[]>? _contours;

    /// <summary>The corners of each closed line around what is at least half selected, along the sides of the pixels.</summary>
    public IReadOnlyList<SKPointI[]> Contours => _contours ??= Trace();

    List<SKPointI[]> Trace()
    {
        var all = new List<SKPointI[]>();
        int w = Mask.Width, h = Mask.Height;
        byte* first = Pixel.Row(Mask, 0);
        long row = Mask.RowBytes;
        bool In(int x, int y) => x >= 0 && y >= 0 && x < w && y < h && first[y * row + x] > 127;
        // Every closed line goes to the right along the top of some pixel, so those are where they are looked for.
        var seen = new System.Collections.BitArray(Bounds.Width * Bounds.Height);
        var line = new List<SKPointI>();
        for (int top = Bounds.Top; top < Bounds.Bottom; top++)
            for (int left = Bounds.Left; left < Bounds.Right; left++)
            {
                if (!In(left, top) || In(left, top - 1) || seen[(top - Bounds.Top) * Bounds.Width + left - Bounds.Left]) continue;
                line.Clear();
                int x = left, y = top, dx = 1, dy = 0;
                do
                {
                    if (dx == 1) seen[(y - Bounds.Top) * Bounds.Width + x - Bounds.Left] = true;
                    (x, y) = (x + dx, y + dy);
                    // What is selected stays on the right-hand side.
                    var (rx, ry) = (-dy, dx);
                    bool right = In(x + (dx + rx - 1) / 2, y + (dy + ry - 1) / 2), ahead = In(x + (dx - rx - 1) / 2, y + (dy - ry - 1) / 2);
                    if (right && !ahead) continue;
                    line.Add(new(x, y));
                    (dx, dy) = right ? (-rx, -ry) : (rx, ry);
                }
                while (x != left || y != top || dx != 1);
                all.Add([.. line]);
            }
        return all;
    }

    /// <summary>Leaves out the corners that are not seen, so that a slanted or round edge does not look like stairs.</summary>
    /// <param name="far">How far from the true line the new one may go, in pixels.</param>
    public static SKPointI[] Smooth(SKPointI[] line, float far)
    {
        if (line.Length <= 8) return line;
        var keep = new bool[line.Length + 1];
        SKPointI At(int i) => line[i % line.Length];
        // It is closed, so it is cut in two at the corner that is the farthest from the first one.
        int half = Enumerable.Range(1, line.Length - 1).MaxBy(i => Math.Abs(line[i].X - line[0].X) + Math.Abs(line[i].Y - line[0].Y));
        keep[0] = keep[half] = keep[line.Length] = true;
        var parts = new Stack<(int From, int To)>([(0, half), (half, line.Length)]);
        while (parts.TryPop(out var p))
        {
            SKPointI a = At(p.From), b = At(p.To);
            float dx = b.X - a.X, dy = b.Y - a.Y, length = MathF.Sqrt(dx * dx + dy * dy), most = far;
            int worst = -1;
            for (int i = p.From + 1; i < p.To; i++)
            {
                float d = length == 0 ? MathF.Abs(At(i).X - a.X) + MathF.Abs(At(i).Y - a.Y) : MathF.Abs((At(i).X - a.X) * dy - (At(i).Y - a.Y) * dx) / length;
                if (d > most) (most, worst) = (d, i);
            }
            if (worst < 0) continue;
            keep[worst] = true;
            parts.Push((p.From, worst));
            parts.Push((worst, p.To));
        }
        return [.. line.Where((_, i) => keep[i])];
    }
}
