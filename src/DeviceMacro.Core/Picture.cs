using System.IO.Compression;

namespace DeviceMacro.Core;

/// <summary>A rectangle of the screen in pixels.</summary>
public readonly record struct Area(int X, int Y, int Width, int Height)
{
    public (int X, int Y) Middle => (X + Width / 2, Y + Height / 2);
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>A spot of it. The edges are the last pixels that are still in it.</summary>
    public (int X, int Y) At(SpotOn spot)
    {
        if (spot == SpotOn.Any) return (X + Random.Shared.Next(Math.Max(1, Width)), Y + Random.Shared.Next(Math.Max(1, Height)));
        int right = X + Math.Max(0, Width - 1), bottom = Y + Math.Max(0, Height - 1);
        int x = spot is SpotOn.TopLeft or SpotOn.Left or SpotOn.BottomLeft ? X : spot is SpotOn.TopRight or SpotOn.Right or SpotOn.BottomRight ? right : Middle.X;
        int y = spot is SpotOn.TopLeft or SpotOn.Top or SpotOn.TopRight ? Y : spot is SpotOn.BottomLeft or SpotOn.Bottom or SpotOn.BottomRight ? bottom : Middle.Y;
        return (x, y);
    }

    public Area Within(Area other)
    {
        int x = Math.Max(X, other.X), y = Math.Max(Y, other.Y);
        return new(x, y, Math.Max(0, Math.Min(X + Width, other.X + other.Width) - x), Math.Max(0, Math.Min(Y + Height, other.Y + other.Height) - y));
    }
}

/// <summary>A piece of the screen or an image to find there: blue, green, red and one more byte for each pixel, row by row from the top.</summary>
public sealed class Picture
{
    /// <summary>Bigger images make the settings file large and searching slow.</summary>
    public const int MostSide = 600;

    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }
    /// <summary>Whether the fourth byte tells which pixels are see-through: 0 matches anything on the screen. What is read from the screen has nothing useful in it.</summary>
    public bool HasHoles { get; }

    public Picture(int width, int height, byte[] pixels, bool hasHoles = false)
    {
        HasHoles = hasHoles;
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
        return new(a.Width, a.Height, cut, HasHoles);
    }

    /// <summary>"width x height:" and the packed colors, for the settings file. An "a" after the size tells that the fourth bytes are there too.</summary>
    public string ToText()
    {
        int each = HasHoles ? 4 : 3;
        var colors = new byte[Width * Height * each];
        for (int i = 0; i < Width * Height; i++) Pixels.AsSpan(i * 4, each).CopyTo(colors.AsSpan(i * each));
        var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.SmallestSize, true)) z.Write(colors);
        return $"{Width}x{Height}{(HasHoles ? "a" : "")}:{Convert.ToBase64String(packed.GetBuffer(), 0, (int)packed.Length)}";
    }

    /// <summary>Null when the text is not a picture.</summary>
    public static Picture? Parse(string? text)
    {
        if (text?.Split(':', 2) is not [var size, var data]) return null;
        bool holes = size.EndsWith('a');
        if (size.TrimEnd('a').Split('x') is not [var ws, var hs] || !int.TryParse(ws, out int w) || !int.TryParse(hs, out int h)) return null;
        if (w is < 1 or > 4096 || h is < 1 or > 4096) return null;
        try
        {
            using var z = new ZLibStream(new MemoryStream(Convert.FromBase64String(data)), CompressionMode.Decompress);
            int each = holes ? 4 : 3;
            var colors = new byte[w * h * each];
            z.ReadExactly(colors);
            var pixels = new byte[w * h * 4];
            for (int i = 0; i < w * h; i++)
            {
                pixels[i * 4 + 3] = 255;
                colors.AsSpan(i * each, each).CopyTo(pixels.AsSpan(i * 4));
            }
            return new(w, h, pixels, holes);
        }
        catch (Exception e) when (e is FormatException or InvalidDataException or EndOfStreamException) { return null; }
    }

    static bool Near(byte[] a, int i, byte[] b, int j, int tolerance) =>
        Math.Abs(a[i] - b[j]) <= tolerance && Math.Abs(a[i + 1] - b[j + 1]) <= tolerance && Math.Abs(a[i + 2] - b[j + 2]) <= tolerance;

    public static bool Near(Rgb a, Rgb b, int tolerance) => Math.Abs(a.R - b.R) <= tolerance && Math.Abs(a.G - b.G) <= tolerance && Math.Abs(a.B - b.B) <= tolerance;

    /// <summary>How many pixels differ from a picture of the same size. What is a hole in either does not count.</summary>
    public int Changed(Picture now, int tolerance = 0)
    {
        if (Pixels.AsSpan().SequenceEqual(now.Pixels)) return 0;
        int changed = 0;
        for (int i = 0; i < Pixels.Length; i += 4)
            if (!IsHole(i) && !now.IsHole(i) && !Near(Pixels, i, now.Pixels, i, tolerance)) changed++;
        return changed;
    }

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
        if (order.Length == 0) return null;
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
                if (!IsHole(own + i) && !Near(big.Pixels, at + i, Pixels, own + i, tolerance)) return false;
        }
        return true;
    }

    /// <summary>The part inside the frame, given as left, top, width and height. All of the picture without a usable frame.</summary>
    public Area FrameOf(List<int>? frame)
    {
        var all = new Area(0, 0, Width, Height);
        var part = frame is [var x, var y, var w, var h] ? new Area(x, y, w, h).Within(all) : all;
        return part.IsEmpty ? all : part;
    }

    internal bool IsHole(int at) => HasHoles && Pixels[at + 3] == 0;

    /// <summary>Pixels that differ most from the rest. Trying them first rules out nearly every wrong place at once.</summary>
    int[] TellingPixels()
    {
        long b = 0, g = 0, r = 0;
        int[] solid = [.. Enumerable.Range(0, Width * Height).Where(i => !IsHole(i * 4))];
        int n = solid.Length;
        if (n == 0) return [];
        foreach (int i in solid) (b, g, r) = (b + Pixels[i * 4], g + Pixels[i * 4 + 1], r + Pixels[i * 4 + 2]);
        int Odd(int i) => (int)(Math.Abs(Pixels[i * 4] - b / n) + Math.Abs(Pixels[i * 4 + 1] - g / n) + Math.Abs(Pixels[i * 4 + 2] - r / n));
        var most = solid.OrderByDescending(Odd).Take(6);
        return [.. most, solid[0], solid[^1], solid[n / 2], solid[Math.Min(n, Width) - 1], solid[Math.Max(0, n - Width)]];
    }
}
