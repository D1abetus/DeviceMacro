using SkiaSharp;

namespace DeviceMacro.App.Videos;

/// <summary>Takes one color away from a picture, such as the green background behind a person.</summary>
public sealed class ColorKey : IDisposable
{
    SKBitmap? _made;
    (nint From, string Key, int Range, int Soft) _of;

    /// <summary>The same picture with holes. It is good until the next call.</summary>
    /// <param name="still">The pixels do not change, so what was made before is good when nothing else has changed.</param>
    public unsafe SKBitmap Of(SKBitmap from, TimeClip c, bool still)
    {
        var now = (from.Handle, c.Key, c.KeyRange, c.KeySoft);
        if (still && _made != null && _of == now) return _made;
        int w = from.Width, h = from.Height;
        if (_made == null || _made.Width != w || _made.Height != h)
        {
            _made?.Dispose();
            _made = new(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        }
        _of = now;
        var key = VideoPaint.Parse(c.Key, new(0, 200, 0));
        var (keyY, keyB, keyR) = Split(key.Red, key.Green, key.Blue);
        // The light tells gray ones apart. Colors are told by their color, because a background is never lit evenly.
        double strong = Math.Min(1, Math.Sqrt(keyB * keyB + keyR * keyR) / 40.0), light = 1.0 - 0.96 * strong;
        int lights = (int)(light * 256);
        // How much of a pixel stays, by how far it is from the color.
        double least = 4 + c.KeyRange * 1.3, soft = 1 + c.KeySoft * 1.2;
        var stays = new byte[8192];
        for (int i = 0; i < stays.Length; i++) stays[i] = (byte)Math.Round(255 * Math.Clamp((Math.Sqrt(i * 16) - least) / soft, 0, 1));
        // The background also shines on the edges of what is in front of it.
        int near = (int)((least + soft) * (least + soft) * 1.5) >> 4, spill = key.Green > Math.Max(key.Red, key.Blue) + 30 ? 1 : key.Blue > Math.Max(key.Red, key.Green) + 30 ? 0 : -1;
        byte* read = (byte*)from.GetPixels(), write = (byte*)_made.GetPixels();
        int fromRow = from.RowBytes, toRow = _made.RowBytes;
        Parallel.For(0, h, y =>
        {
            byte* p = read + (long)y * fromRow, q = write + (long)y * toRow;
            for (int x = 0; x < w; x++, p += 4, q += 4)
            {
                int b = p[0], g = p[1], r = p[2], a = p[3];
                var (light, cb, cr) = Split(r, g, b);
                int dy = light - keyY, db = cb - keyB, dr = cr - keyR;
                int far = Math.Min(stays.Length - 1, (db * db + dr * dr + (dy * dy * lights >> 8)) >> 4);
                int left = stays[far];
                if (spill == 1) g = Math.Min(g, Math.Max(r, b) + Math.Max(0, far - near));
                else if (spill == 0) b = Math.Min(b, Math.Max(r, g) + Math.Max(0, far - near));
                q[0] = (byte)(b * left / 255);
                q[1] = (byte)(g * left / 255);
                q[2] = (byte)(r * left / 255);
                q[3] = (byte)(a * left / 255);
            }
        });
        _made.NotifyPixelsChanged();
        return _made;
    }

    static (int Light, int Blue, int Red) Split(int r, int g, int b) => ((54 * r + 183 * g + 18 * b) >> 8, (-29 * r - 99 * g + 128 * b) >> 8, (128 * r - 116 * g - 12 * b) >> 8);

    /// <summary>The color that is most at the edges of a picture, which is a good guess of the background.</summary>
    public static SKColor Guess(SKBitmap b)
    {
        var seen = new Dictionary<int, (int Count, long R, long G, long B)>();
        void Look(int x, int y)
        {
            var c = b.GetPixel(x, y);
            if (c.Alpha < 200) return;
            int like = c.Red >> 5 << 10 | c.Green >> 5 << 5 | c.Blue >> 5;
            var (n, red, green, blue) = seen.GetValueOrDefault(like);
            seen[like] = (n + 1, red + c.Red, green + c.Green, blue + c.Blue);
        }
        for (int i = 0; i < 200; i++)
        {
            int x = i * (b.Width - 1) / 199, y = i * (b.Height - 1) / 199;
            Look(x, b.Height / 50);
            Look(b.Width / 50, y);
            Look(b.Width - 1 - b.Width / 50, y);
        }
        if (seen.Count == 0) return new(0, 200, 0);
        var most = seen.Values.MaxBy(v => v.Count);
        return new((byte)(most.R / most.Count), (byte)(most.G / most.Count), (byte)(most.B / most.Count));
    }

    /// <summary>The color around a place. One pixel alone can be anything.</summary>
    public static SKColor Around(SKBitmap b, int x, int y)
    {
        long r = 0, g = 0, bl = 0, n = 0;
        for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
            {
                var c = b.GetPixel(Math.Clamp(x + dx, 0, b.Width - 1), Math.Clamp(y + dy, 0, b.Height - 1));
                (r, g, bl, n) = (r + c.Red, g + c.Green, bl + c.Blue, n + 1);
            }
        return new((byte)(r / n), (byte)(g / n), (byte)(bl / n));
    }

    public void Dispose() => _made?.Dispose();
}
