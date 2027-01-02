using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <summary>An image of an animation and how long it shows.</summary>
public readonly record struct GifFrame(SKBitmap Picture, int Ms);

/// <summary>Writes GIF files. Each image has its own 255 colors, and only what changed from the one before is written.</summary>
public static unsafe class GifWriter
{
    /// <summary>A change of color that is smaller than this is the noise of a video, and leaving it out makes the file much smaller.</summary>
    const int Noise = 6;
    const byte Nothing = 255;

    /// <param name="frames">All of one size.</param>
    public static byte[] Write(IReadOnlyList<GifFrame> frames, CancellationToken stop = default)
    {
        int w = frames[0].Picture.Width, h = frames[0].Picture.Height;
        var to = new MemoryStream();
        void Short(int v) { to.WriteByte((byte)v); to.WriteByte((byte)(v >> 8)); }
        to.Write("GIF89a"u8);
        Short(w);
        Short(h);
        to.Write([0x70, 0, 0]);
        // Goes round for ever.
        if (frames.Count > 1) to.Write([0x21, 0xFF, 11, .. "NETSCAPE2.0"u8, 3, 1, 0, 0, 0]);
        // An image with holes is drawn whole on an empty place. The others are drawn over the one before.
        bool holes = frames.Any(f => HasHoles(f.Picture));
        var shown = new uint[w * h];
        var dots = new byte[w * h];
        (byte[] Dots, byte[] Colors, SKRectI Place)? waits = null;
        long began = 0, now = 0;
        foreach (var f in frames)
        {
            stop.ThrowIfCancellationRequested();
            var place = holes || waits == null ? new SKRectI(0, 0, w, h) : Changed(f.Picture, shown);
            if (!place.IsEmpty)
            {
                Flush();
                byte[] colors = Paint(f.Picture, place, holes ? null : shown, waits == null, dots);
                waits = (dots[..(place.Width * place.Height)], colors, place);
                began = now;
            }
            now += f.Ms;
        }
        Flush();
        to.WriteByte(0x3B);
        return to.ToArray();

        void Flush()
        {
            if (waits is not var (d, colors, p)) return;
            // The ends are rounded and not the lengths, so that a long one keeps its speed. Programs slow down anything under 2.
            int length = Math.Clamp((int)((now + 5) / 10 - (began + 5) / 10), 2, 65535);
            to.Write([0x21, 0xF9, 4, (byte)((holes ? 2 : 1) << 2 | 1), (byte)length, (byte)(length >> 8), Nothing, 0, 0x2C]);
            Short(p.Left);
            Short(p.Top);
            Short(p.Width);
            Short(p.Height);
            to.WriteByte(0x87);
            to.Write(colors);
            Pack(d, to);
        }
    }

    static bool HasHoles(SKBitmap b)
    {
        for (int y = 0; y < b.Height; y++)
        {
            byte* p = Pixel.Row(b, y);
            for (int x = 0; x < b.Width; x++) if (p[x * 4 + 3] < 128) return true;
        }
        return false;
    }

    static bool Same(uint a, uint b)
    {
        static int Off(uint a, uint b, int shift) => Math.Abs((int)(a >> shift & 255) - (int)(b >> shift & 255));
        return a == b || Off(a, b, 0) <= Noise && Off(a, b, 8) <= Noise && Off(a, b, 16) <= Noise;
    }

    static SKRectI Changed(SKBitmap b, uint[] shown)
    {
        int left = b.Width, top = b.Height, right = 0, bottom = 0;
        for (int y = 0; y < b.Height; y++)
        {
            uint* p = (uint*)Pixel.Row(b, y);
            for (int x = 0; x < b.Width; x++)
            {
                if (Same(p[x], shown[y * b.Width + x])) continue;
                (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x + 1), y + 1);
            }
        }
        return right == 0 ? SKRectI.Empty : new(left, top, right, bottom);
    }

    /// <summary>Gives each pixel the number of a color, and returns the colors.</summary>
    /// <param name="shown">What is seen so far, or null when nothing is under the image.</param>
    static byte[] Paint(SKBitmap b, SKRectI place, uint[]? shown, bool first, byte[] dots)
    {
        int w = b.Width, at = 0;
        // Which pixels need a color at all.
        var few = new Dictionary<uint, byte>();
        var count = new int[32768];
        var sums = new long[32768 * 3];
        for (int y = place.Top; y < place.Bottom; y++)
        {
            uint* p = (uint*)Pixel.Row(b, y);
            for (int x = place.Left; x < place.Right; x++)
            {
                uint c = p[x];
                bool skip = c >> 24 < 128 || shown != null && !first && Same(c, shown[y * w + x]);
                dots[at++] = skip ? Nothing : (byte)0;
                if (skip) continue;
                c |= 0xFF000000;
                if (few.Count < Nothing) few.TryAdd(c, (byte)few.Count);
                int i = Bin(c);
                count[i]++;
                (sums[i * 3], sums[i * 3 + 1], sums[i * 3 + 2]) = (sums[i * 3] + (c >> 16 & 255), sums[i * 3 + 1] + (c >> 8 & 255), sums[i * 3 + 2] + (c & 255));
            }
        }
        var colors = new byte[768];
        // With few colors each can be exact.
        bool exact = few.Count < Nothing;
        if (exact)
            foreach (var (c, i) in few) (colors[i * 3], colors[i * 3 + 1], colors[i * 3 + 2]) = ((byte)(c >> 16), (byte)(c >> 8), (byte)c);
        int made = exact ? few.Count : Choose(count, sums, colors);
        var near = new short[32768];
        Array.Fill(near, (short)-1);
        at = 0;
        for (int y = place.Top; y < place.Bottom; y++)
        {
            uint* p = (uint*)Pixel.Row(b, y);
            for (int x = place.Left; x < place.Right; x++, at++)
            {
                if (dots[at] == Nothing) continue;
                uint c = p[x] | 0xFF000000;
                if (shown != null) shown[y * w + x] = p[x];
                if (exact)
                {
                    dots[at] = few[c];
                    continue;
                }
                // A little pattern in place of stripes. It stays where it is from image to image, so nothing flickers.
                int add = Pattern[(y & 3) * 4 + (x & 3)];
                int red = Math.Clamp((int)(c >> 16 & 255) + add, 0, 255), green = Math.Clamp((int)(c >> 8 & 255) + add, 0, 255), blue = Math.Clamp((int)(c & 255) + add, 0, 255);
                int bin = red >> 3 << 10 | green >> 3 << 5 | blue >> 3;
                if (near[bin] < 0) near[bin] = Nearest(colors, made, red & 0xF8 | 4, green & 0xF8 | 4, blue & 0xF8 | 4);
                dots[at] = (byte)near[bin];
            }
        }
        return colors;
    }

    static readonly int[] Pattern = [-8, 0, -6, 2, 4, -4, 6, -2, -5, 3, -7, 1, 7, -1, 5, -3];

    static int Bin(uint c) => (int)(c >> 19 & 31) << 10 | (int)(c >> 11 & 31) << 5 | (int)(c >> 3 & 31);

    static short Nearest(byte[] colors, int made, int r, int g, int b)
    {
        (int best, short which) = (int.MaxValue, 0);
        for (short i = 0; i < made; i++)
        {
            int x = colors[i * 3] - r, y = colors[i * 3 + 1] - g, z = colors[i * 3 + 2] - b;
            // The eye sees green best.
            int far = 2 * x * x + 4 * y * y + 3 * z * z;
            if (far < best) (best, which) = (far, i);
        }
        return which;
    }

    /// <summary>Cuts the colors in two again and again where they differ the most, until there are as many groups as there is room for.</summary>
    static int Choose(int[] count, long[] sums, byte[] colors)
    {
        int[] all = [.. Enumerable.Range(0, count.Length).Where(i => count[i] > 0)];
        static int Part(int bin, int which) => bin >> (10 - which * 5) & 31;
        (int From, int To, int Way, double Worth) Look(int from, int to)
        {
            int way = 0, widest = -1;
            long amount = 0;
            for (int k = 0; k < 3; k++)
            {
                int least = 31, most = 0;
                for (int i = from; i < to; i++) (least, most) = (Math.Min(least, Part(all[i], k)), Math.Max(most, Part(all[i], k)));
                if (most - least > widest) (widest, way) = (most - least, k);
            }
            for (int i = from; i < to; i++) amount += count[all[i]];
            return (from, to, way, widest * Math.Sqrt(amount));
        }
        var groups = new List<(int From, int To, int Way, double Worth)> { Look(0, all.Length) };
        while (groups.Count < Nothing)
        {
            int best = 0;
            for (int i = 1; i < groups.Count; i++) if (groups[i].Worth > groups[best].Worth) best = i;
            var (from, to, way, worth) = groups[best];
            if (worth <= 0) break;
            Array.Sort(all, from, to - from, Comparer<int>.Create((a, b) => (Part(a, way), a).CompareTo((Part(b, way), b))));
            long half = 0, sofar = 0;
            for (int i = from; i < to; i++) half += count[all[i]];
            int cut = from;
            while (cut < to - 2 && (sofar += count[all[cut]]) * 2 < half) cut++;
            groups[best] = Look(from, cut + 1);
            groups.Add(Look(cut + 1, to));
        }
        foreach (var (n, g) in groups.Index())
        {
            long amount = 0, r = 0, gr = 0, b = 0;
            for (int i = g.From; i < g.To; i++)
            {
                int c = all[i];
                (amount, r, gr, b) = (amount + count[c], r + sums[c * 3], gr + sums[c * 3 + 1], b + sums[c * 3 + 2]);
            }
            (colors[n * 3], colors[n * 3 + 1], colors[n * 3 + 2]) = ((byte)(r / amount), (byte)(gr / amount), (byte)(b / amount));
        }
        return groups.Count;
    }

    /// <summary>The packing of GIF, called LZW: what has been before gets a number of its own.</summary>
    static void Pack(byte[] dots, Stream to)
    {
        const int clear = 256, end = 257;
        to.WriteByte(8);
        var block = new byte[256];
        int used = 0, bits = 0, held = 0, size = 9, next = 258;
        void Byte(byte b)
        {
            block[++used] = b;
            if (used < 255) return;
            Block();
        }
        void Block()
        {
            if (used == 0) return;
            block[0] = (byte)used;
            to.Write(block, 0, used + 1);
            used = 0;
        }
        void Put(int code)
        {
            held |= code << bits;
            for (bits += size; bits >= 8; bits -= 8, held >>= 8) Byte((byte)held);
        }
        var known = new short[4096 * 256];
        Put(clear);
        int now = dots[0];
        foreach (byte d in dots.AsSpan(1))
        {
            int key = now << 8 | d;
            if (known[key] != 0)
            {
                now = known[key];
                continue;
            }
            Put(now);
            if (next < 4096)
            {
                known[key] = (short)next;
                if (next++ == 1 << size) size++;
            }
            else
            {
                Put(clear);
                Array.Clear(known);
                (size, next) = (9, 258);
            }
            now = d;
        }
        Put(now);
        // The reader has one number more by now.
        if (next == 1 << size && size < 12) size++;
        Put(end);
        if (bits > 0) Byte((byte)held);
        Block();
        to.WriteByte(0);
    }
}
