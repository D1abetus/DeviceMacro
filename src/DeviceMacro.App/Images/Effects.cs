using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <param name="X">How far it is from the layer, in pixels to the right.</param>
/// <param name="Blur">How many pixels its edge fades over.</param>
/// <param name="Strength">In percent.</param>
public sealed record ShadowEffect(SKColor Color, int X = 8, int Y = 8, int Blur = 12, int Strength = 60);
public sealed record GlowEffect(SKColor Color, int Size = 20, int Strength = 80);
public sealed record BorderEffect(SKColor Color, int Width = 6);

/// <summary>What is around a layer. It follows what is on the layer, and the layer itself stays as it is.</summary>
public sealed record LayerEffects(ShadowEffect? Shadow = null, GlowEffect? Glow = null, BorderEffect? Border = null)
{
    public static readonly LayerEffects None = new();
    public bool Any => this != None;

    /// <summary>How far they go from the layer.</summary>
    int Reach => Math.Max(Shadow is { } s ? Math.Max(Math.Abs(s.X), Math.Abs(s.Y)) + s.Blur * 2 : 0, Glow is { } g ? g.Size * 2 : 0) + (Border?.Width ?? 0) + 2;

    public LayerEffects Scaled(float by)
    {
        int Of(int v, int least = 0) => by == 1 ? v : Math.Max(least, (int)MathF.Round(v * by));
        return !Any ? this : new(Shadow is { } s ? s with { X = (int)MathF.Round(s.X * by), Y = (int)MathF.Round(s.Y * by), Blur = Of(s.Blur) } : null, Glow is { } g ? g with { Size = Of(g.Size, 1) } : null, Border is { } b ? b with { Width = Of(b.Width, 1) } : null);
    }

    sealed record Ready(WeakReference Of, LayerEffects Effects, SKBitmap? Mask, SKBitmap Picture, SKPoint At);
    /// <summary>The newest ones, because a layer is drawn many times before it changes.</summary>
    static readonly List<Ready> Made = [];
    const int Kept = 24;

    /// <summary>Draws them. What is on the layer is then drawn over them.</summary>
    public void Draw(SKCanvas canvas, ImageLayer layer)
    {
        object of = (object?)layer.Mark ?? layer.Pixels!;
        Ready? ready;
        lock (Made)
        {
            Made.RemoveAll(r => !r.Of.IsAlive);
            ready = Made.Find(r => ReferenceEquals(r.Of.Target, of) && r.Effects == this && ReferenceEquals(r.Mask, layer.Mask));
        }
        if (ready == null)
        {
            if (Make(layer) is not var (picture, at)) return;
            ready = new(new(of), this, layer.Mask, picture, at);
            lock (Made)
            {
                Made.Insert(0, ready);
                if (Made.Count > Kept) Made.RemoveAt(Kept);
            }
        }
        canvas.DrawBitmap(ready.Picture, ready.At);
    }

    (SKBitmap, SKPoint)? Make(ImageLayer layer)
    {
        var box = layer.Mark is { } m ? SKRectI.Ceiling(m.Bounds) : Pixel.Bounds(layer.Pixels!);
        if (box.IsEmpty) return null;
        // Leaning letters go a little over their box.
        int more = Reach + (layer.Mark != null ? 8 + (int)(layer.Mark.FontSize / 4) : 0);
        box.Inflate(more, more);
        int w = box.Width, h = box.Height;
        if ((long)w * h > ImageDoc.MostPixels * 2) return null;
        using var alone = Pixel.New(w, h);
        using (var canvas = new SKCanvas(alone))
        {
            canvas.Translate(-box.Left, -box.Top);
            layer.DrawOwn(canvas);
        }
        var shape = Alpha(alone);
        bool far = Border != null || Glow != null;
        var away = far ? Distances(shape, w, h) : [];
        var to = Pixel.New(w, h);
        using var on = new SKCanvas(to);
        byte[]? border = Border is { } b ? Grown(away, b.Width) : null;
        if (border != null) for (int i = 0; i < shape.Length; i++) border[i] = Math.Max(border[i], shape[i]);
        if (Shadow is { } s) Paint(on, border ?? shape, w, h, s.Color, s.Strength, s.Blur / 2f, s.X, s.Y);
        // It is a little bigger than the shape before it is softened, or most of it would be behind the shape.
        if (Glow is { } g) Paint(on, Grown(away, (Border?.Width ?? 0) + g.Size * 0.3f), w, h, g.Color, g.Strength, g.Size * 0.4f);
        if (border != null) Paint(on, border, w, h, Border!.Color, 100, 0);
        return (to, new(box.Left, box.Top));
    }

    /// <summary>The pixels of a layer are painted on now, so what was made of them is old.</summary>
    public static void Forget(SKBitmap pixels)
    {
        lock (Made) Made.RemoveAll(r => ReferenceEquals(r.Of.Target, pixels) || ReferenceEquals(r.Mask, pixels));
    }

    static unsafe void Paint(SKCanvas on, byte[] alpha, int w, int h, SKColor color, int strength, float soft, int x = 0, int y = 0)
    {
        using var mask = Pixel.NewMask(w, h);
        for (int row = 0; row < h; row++) alpha.AsSpan(row * w, w).CopyTo(new Span<byte>(Pixel.Row(mask, row), w));
        using var blur = soft > 0 ? SKImageFilter.CreateBlur(soft, soft) : null;
        using var through = new SKPaint { ImageFilter = blur };
        using var paint = new SKPaint { Color = color.WithAlpha((byte)(color.Alpha * strength / 100)) };
        // Softened straight from the mask, it would be black.
        on.SaveLayer(through);
        on.DrawBitmap(mask, x, y, paint);
        on.Restore();
    }

    static unsafe byte[] Alpha(SKBitmap b)
    {
        var all = new byte[b.Width * b.Height];
        for (int y = 0; y < b.Height; y++)
        {
            byte* p = Pixel.Row(b, y) + 3;
            for (int x = 0; x < b.Width; x++) all[y * b.Width + x] = p[x * 4];
        }
        return all;
    }

    static byte[] Grown(float[] away, float by)
    {
        var all = new byte[away.Length];
        for (int i = 0; i < all.Length; i++) all[i] = (byte)(Math.Clamp(by + 0.5f - MathF.Sqrt(away[i]), 0, 1) * 255);
        return all;
    }

    const float Far = 1e12f;

    /// <summary>The square of how far each pixel is from the shape, so that what grows from it has round corners. First up and down, and then across (Felzenszwalb and Huttenlocher).</summary>
    static float[] Distances(byte[] shape, int w, int h)
    {
        var all = new float[shape.Length];
        for (int i = 0; i < all.Length; i++) all[i] = shape[i] == 0 ? Far : shape[i] >= 128 ? 0 : MathF.Pow(0.5f - shape[i] / 255f, 2);
        Parallel.For(0, w, () => new Line(h), (x, _, line) => { line.Go(all, x, w, h); return line; }, _ => { });
        Parallel.For(0, h, () => new Line(w), (y, _, line) => { line.Go(all, y * w, 1, w); return line; }, _ => { });
        return all;
    }

    /// <summary>One row or column. Its arrays are used again for the next ones.</summary>
    sealed class Line(int longest)
    {
        readonly float[] _from = new float[longest], _edge = new float[longest + 1];
        readonly int[] _at = new int[longest];

        public void Go(float[] all, int start, int step, int n)
        {
            for (int i = 0; i < n; i++) _from[i] = all[start + i * step];
            int k = -1;
            for (int i = 0; i < n; i++)
            {
                if (_from[i] >= Far) continue;
                float s = float.NegativeInfinity;
                while (k >= 0)
                {
                    int j = _at[k];
                    s = (_from[i] + (float)i * i - _from[j] - (float)j * j) / (2f * (i - j));
                    if (s > _edge[k]) break;
                    k--;
                }
                if (k < 0) s = float.NegativeInfinity;
                _at[++k] = i;
                _edge[k] = s;
                _edge[k + 1] = float.PositiveInfinity;
            }
            if (k < 0) return;
            for (int i = 0, near = 0; i < n; i++)
            {
                while (_edge[near + 1] < i) near++;
                float d = i - _at[near];
                all[start + i * step] = d * d + _from[_at[near]];
            }
        }
    }
}
