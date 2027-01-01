using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <summary>Chooses what comes behind the see-through parts of an image in a file that can't have them, such as JPG.</summary>
public static unsafe class BackColor
{
    public static bool IsNeeded(SKBitmap b)
    {
        for (int y = 0; y < b.Height; y++)
        {
            byte* p = Pixel.Row(b, y) + 3;
            for (int x = 0; x < b.Width; x++, p += 4)
                if (*p != 255) return true;
        }
        return false;
    }

    /// <summary>The color of the background that is left at the edges of the image. Without one it is white, or black when white would hide the image.</summary>
    public static SKColor For(SKBitmap b) => IsNeeded(b) ? AtEdges(b) ?? Behind(b) : SKColors.White;

    /// <summary>The image's own background goes around it, so the same color is found on at least three sides.</summary>
    static SKColor? AtEdges(SKBitmap b)
    {
        int w = b.Width, h = b.Height;
        var sides = new List<(byte R, byte G, byte B)>[4];
        (int X, int Y)[][] places =
        [
            [.. Enumerable.Range(0, w).Select(x => (x, 0))], [.. Enumerable.Range(0, h).Select(y => (w - 1, y))],
            [.. Enumerable.Range(0, w).Select(x => (x, h - 1))], [.. Enumerable.Range(0, h).Select(y => (0, y))]
        ];
        for (int s = 0; s < 4; s++)
        {
            sides[s] = [];
            foreach (var (x, y) in places[s])
            {
                byte* p = Pixel.Row(b, y) + x * 4;
                if (p[3] == 255) sides[s].Add((p[2], p[1], p[0]));
            }
        }
        var all = sides.SelectMany(s => s).ToList();
        if (all.Count == 0) return null;
        var most = all.GroupBy(c => (c.R >> 4, c.G >> 4, c.B >> 4)).MaxBy(g => g.Count())!.ToList();
        (double R, double G, double B) Mean(List<(byte R, byte G, byte B)> of) => (of.Average(c => c.R), of.Average(c => c.G), of.Average(c => c.B));
        var middle = Mean(most);
        bool Near((byte R, byte G, byte B) c) => Math.Abs(c.R - middle.R) < 20 && Math.Abs(c.G - middle.G) < 20 && Math.Abs(c.B - middle.B) < 20;
        var near = all.Where(Near).ToList();
        // A shirt at the bottom of a portrait is not a background.
        if (near.Count < 0.4 * 2 * (w + h) || sides.Select((s, i) => s.Count(Near) >= 0.1 * places[i].Length).Count(on => on) < 3) return null;
        var (r, g, blue) = Mean(near);
        // A white paper in a photo is seldom quite white, but a background that nearly is looks better so.
        if (Math.Min(r, Math.Min(g, blue)) > 250) return SKColors.White;
        if (Math.Max(r, Math.Max(g, blue)) < 5) return SKColors.Black;
        return new((byte)Math.Round(r), (byte)Math.Round(g), (byte)Math.Round(blue));
    }

    static SKColor Behind(SKBitmap b)
    {
        long edge = 0, light = 0;
        // A few pixels away, because a soft edge is neither.
        const int Step = 3;
        for (int y = 0; y < b.Height; y++)
        {
            byte* row = Pixel.Row(b, y);
            for (int x = 0; x < b.Width; x++)
            {
                byte* p = row + x * 4;
                if (p[3] < 200) continue;
                bool open = x >= Step && p[3 - Step * 4] < 60 || x + Step < b.Width && p[3 + Step * 4] < 60 || y >= Step && Pixel.Row(b, y - Step)[x * 4 + 3] < 60 || y + Step < b.Height && Pixel.Row(b, y + Step)[x * 4 + 3] < 60;
                if (!open) continue;
                edge++;
                if ((p[2] * 299 + p[1] * 587 + p[0] * 114) / 1000 > 225) light++;
            }
        }
        return light * 2 > edge ? SKColors.Black : SKColors.White;
    }

    /// <summary>The image with the color behind it.</summary>
    public static SKBitmap Flat(SKBitmap b, SKColor back)
    {
        var to = Pixel.New(b.Width, b.Height);
        using var canvas = new SKCanvas(to);
        canvas.Clear(back);
        canvas.DrawBitmap(b, 0, 0);
        return to;
    }
}
