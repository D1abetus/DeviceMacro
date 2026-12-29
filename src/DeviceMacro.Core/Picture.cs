using System.IO.Compression;

namespace DeviceMacro.Core;

/// <summary>A rectangle of the screen in pixels.</summary>
public readonly record struct Area(int X, int Y, int Width, int Height)
{
    public (int X, int Y) Middle => (X + Width / 2, Y + Height / 2);
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public Area Within(Area other)
    {
        int x = Math.Max(X, other.X), y = Math.Max(Y, other.Y);
        return new(x, y, Math.Max(0, Math.Min(X + Width, other.X + other.Width) - x), Math.Max(0, Math.Min(Y + Height, other.Y + other.Height) - y));
    }
}

/// <summary>A piece of the screen: blue, green, red and an unused byte for each pixel, row by row from the top.</summary>
public sealed class Picture
{
    /// <summary>Bigger images make the settings file large and searching slow.</summary>
    public const int MostSide = 600;

    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }

    public Picture(int width, int height, byte[] pixels)
    {
        if (width <= 0 || height <= 0 || pixels.Length != width * height * 4) throw new ArgumentException("The size of the picture does not match its pixels.");
        (Width, Height, Pixels) = (width, height, pixels);
    }

    public Rgb this[int x, int y]
    {
        get
        {
            int i = (y * Width + x) * 4;
            return new(Pixels[i + 2], Pixels[i + 1], Pixels[i]);
        }
    }

    public Picture Cut(Area a)
    {
        var cut = new byte[a.Width * a.Height * 4];
        for (int y = 0; y < a.Height; y++) Pixels.AsSpan(((a.Y + y) * Width + a.X) * 4, a.Width * 4).CopyTo(cut.AsSpan(y * a.Width * 4));
        return new(a.Width, a.Height, cut);
    }

    /// <summary>"width x height:" and the packed colors, for the settings file.</summary>
    public string ToText()
    {
        var colors = new byte[Width * Height * 3];
        for (int i = 0; i < Width * Height; i++) Pixels.AsSpan(i * 4, 3).CopyTo(colors.AsSpan(i * 3));
        var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.SmallestSize, true)) z.Write(colors);
        return $"{Width}x{Height}:{Convert.ToBase64String(packed.GetBuffer(), 0, (int)packed.Length)}";
    }

    /// <summary>Null when the text is not a picture.</summary>
    public static Picture? Parse(string? text)
    {
        if (text?.Split(':', 2) is not [var size, var data] || size.Split('x') is not [var ws, var hs] || !int.TryParse(ws, out int w) || !int.TryParse(hs, out int h)) return null;
        if (w is < 1 or > 4096 || h is < 1 or > 4096) return null;
        try
        {
            using var z = new ZLibStream(new MemoryStream(Convert.FromBase64String(data)), CompressionMode.Decompress);
            var colors = new byte[w * h * 3];
            z.ReadExactly(colors);
            var pixels = new byte[w * h * 4];
            for (int i = 0; i < w * h; i++)
            {
                colors.AsSpan(i * 3, 3).CopyTo(pixels.AsSpan(i * 4));
                pixels[i * 4 + 3] = 255;
            }
            return new(w, h, pixels);
        }
        catch (Exception e) when (e is FormatException or InvalidDataException or EndOfStreamException) { return null; }
    }

    static bool Near(byte[] a, int i, byte[] b, int j, int tolerance) =>
        Math.Abs(a[i] - b[j]) <= tolerance && Math.Abs(a[i + 1] - b[j + 1]) <= tolerance && Math.Abs(a[i + 2] - b[j + 2]) <= tolerance;

    public static bool Near(Rgb a, Rgb b, int tolerance) => Math.Abs(a.R - b.R) <= tolerance && Math.Abs(a.G - b.G) <= tolerance && Math.Abs(a.B - b.B) <= tolerance;

    /// <summary>The first pixel of this color, from the top left.</summary>
    public (int X, int Y)? Find(Rgb color, int tolerance = 0)
    {
        byte[] wanted = [color.B, color.G, color.R];
        for (int i = 0; i < Pixels.Length; i += 4)
            if (Near(Pixels, i, wanted, 0, tolerance)) return (i / 4 % Width, i / 4 / Width);
        return null;
    }

    /// <summary>Where the top left corner of the smaller picture is, the topmost first.</summary>
    public (int X, int Y)? Find(Picture small, int tolerance = 0, CancellationToken stop = default)
    {
        if (small.Width > Width || small.Height > Height) return null;
        var order = small.TellingPixels();
        int best = int.MaxValue;
        var found = new int[Height - small.Height + 1];
        Array.Fill(found, -1);
        Parallel.For(0, found.Length, new ParallelOptions { CancellationToken = stop }, y =>
        {
            if (y > Volatile.Read(ref best)) return;
            for (int x = 0; x <= Width - small.Width; x++)
            {
                if (!small.IsAt(this, x, y, order, tolerance)) continue;
                found[y] = x;
                int now;
                while (y < (now = Volatile.Read(ref best)) && Interlocked.CompareExchange(ref best, y, now) != now) { }
                return;
            }
        });
        return best == int.MaxValue ? null : (found[best], best);
    }

    bool IsAt(Picture big, int x, int y, int[] order, int tolerance)
    {
        foreach (int p in order)
            if (!Near(big.Pixels, ((y + p / Width) * big.Width + x + p % Width) * 4, Pixels, p * 4, tolerance)) return false;
        for (int row = 0; row < Height; row++)
        {
            int at = ((y + row) * big.Width + x) * 4, own = row * Width * 4;
            for (int i = 0; i < Width * 4; i += 4)
                if (!Near(big.Pixels, at + i, Pixels, own + i, tolerance)) return false;
        }
        return true;
    }

    /// <summary>Pixels that differ most from the rest. Trying them first rules out nearly every wrong place at once.</summary>
    int[] TellingPixels()
    {
        long b = 0, g = 0, r = 0;
        int n = Width * Height;
        for (int i = 0; i < n; i++) (b, g, r) = (b + Pixels[i * 4], g + Pixels[i * 4 + 1], r + Pixels[i * 4 + 2]);
        int Odd(int i) => (int)(Math.Abs(Pixels[i * 4] - b / n) + Math.Abs(Pixels[i * 4 + 1] - g / n) + Math.Abs(Pixels[i * 4 + 2] - r / n));
        var most = Enumerable.Range(0, n).OrderByDescending(Odd).Take(6);
        return [.. most, 0, n - 1, n / 2, Width - 1, n - Width];
    }
}
