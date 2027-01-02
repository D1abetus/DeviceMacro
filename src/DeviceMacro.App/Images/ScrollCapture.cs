using DeviceMacro.Core;

namespace DeviceMacro.App.Images;

/// <summary>Joins pictures of the same place on the screen, taken while it scrolls down, into one long picture.</summary>
sealed class LongPicture
{
    /// <summary>Each row is this many numbers, the brightness of its parts.</summary>
    const int Parts = 48;
    readonly int _width, _high;
    readonly List<byte[]> _rows = [];
    byte[] _last;

    public LongPicture(Picture first)
    {
        (_width, _high) = (first.Width, first.Height);
        _last = Sketch(first);
        Add(first, 0);
    }

    public int Height => _rows.Count;

    void Add(Picture p, int from)
    {
        for (int y = from; y < p.Height; y++) _rows.Add(p.Pixels.AsSpan(y * _width * 4, _width * 4).ToArray());
    }

    /// <summary>Adds what came into sight. 0 when nothing moved, and null when the picture has nothing in common with the last one.</summary>
    /// <param name="expected">How far it probably moved, or 0. A page with many lines that look the same fits in many places.</param>
    public int? Join(Picture next, int expected = 0)
    {
        if ((next.Width, next.Height) != (_width, _high)) return null;
        var now = Sketch(next);
        if (Moved(_last, now, _high, expected) is not var (by, foot)) return null;
        if (by > 0)
        {
            // A row at the bottom that stays in its place, such as a bar of the page, goes last again.
            _rows.RemoveRange(_rows.Count - foot, foot);
            Add(next, _high - foot - by);
        }
        _last = now;
        return by;
    }

    public Picture Whole()
    {
        var all = new byte[_rows.Count * _width * 4];
        for (int y = 0; y < _rows.Count; y++) _rows[y].CopyTo(all, y * _width * 4);
        return new(_width, _rows.Count, all);
    }

    /// <summary>The same picture, apart from small things such as a blinking cursor.</summary>
    public static bool Same(Picture a, Picture b) => (a.Width, a.Height) == (b.Width, b.Height) && Moved(Sketch(a), Sketch(b), a.Height, 0) is (0, _);

    /// <summary>The mean brightness of the parts of each row. A scroll bar at the right edge is left out.</summary>
    static byte[] Sketch(Picture p)
    {
        int wide = p.Width > 200 ? p.Width - 24 : p.Width;
        var all = new byte[p.Height * Parts];
        Parallel.For(0, p.Height, y =>
        {
            for (int part = 0; part < Parts; part++)
            {
                int from = part * wide / Parts, to = Math.Max(from + 1, (part + 1) * wide / Parts), sum = 0;
                for (int x = from; x < Math.Min(to, p.Width); x++)
                {
                    int i = (y * p.Width + x) * 4;
                    sum += p.Pixels[i] + 2 * p.Pixels[i + 1] + p.Pixels[i + 2];
                }
                all[y * Parts + part] = (byte)(sum / (4 * (to - from)));
            }
        });
        return all;
    }

    static bool Near(byte a, byte b) => Math.Abs(a - b) <= 3;

    static bool SameRow(byte[] a, int ya, byte[] b, int yb)
    {
        int other = 0;
        for (int i = 0; i < Parts; i++) if (!Near(a[ya * Parts + i], b[yb * Parts + i]) && ++other > Parts / 12) return false;
        return true;
    }

    static (int By, int Foot)? Moved(byte[] old, byte[] now, int high, int expected)
    {
        // What stays at the top and the bottom, such as the menu of the page, tells nothing about the move.
        int head = 0, foot = 0;
        while (head < high && SameRow(old, head, now, head)) head++;
        if (head == high) return (0, 0);
        while (foot < high - head && SameRow(old, high - 1 - foot, now, high - 1 - foot)) foot++;
        int end = high - foot;
        int changed = 0;
        for (int y = head; y < end; y++) if (!SameRow(old, y, now, y)) changed++;
        // A blinking cursor, a clock or a picture that moves is not the page.
        if (changed < Math.Max(3, high / 40)) return (0, 0);

        // First as if nothing stays in its place. With rows that are alike, the edges only look as if they did.
        if (Best(old, now, 0, high, expected, 0.97) is { } whole) return (whole, 0);
        return Best(old, now, head, end, expected, 0.75) is { } by ? (by, foot) : null;
    }

    /// <summary>The move with which the most is the same between two rows, or null when too little is.</summary>
    /// <param name="least">The part of what can be seen in both that must be the same.</param>
    static int? Best(byte[] old, byte[] now, int head, int end, int expected, double least)
    {
        int room = end - head;
        var scores = new (int Good, int All)[room];
        Parallel.For(1, room, by =>
        {
            int good = 0, all = 0;
            for (int y = head; y < end - by; y++)
                for (int i = 0; i < Parts; i++)
                {
                    byte a = old[(y + by) * Parts + i], b = now[y * Parts + i];
                    // An empty part is the same as any other empty one.
                    bool tells = !Near(a, old[(y + by - 1) * Parts + i]) || y > 0 && !Near(b, now[(y - 1) * Parts + i]);
                    if (!tells) { if (!Near(a, b)) all++; continue; }
                    all++;
                    if (Near(a, b)) good++;
                }
            scores[by] = (good, all);
        });
        double Part(int by) => scores[by].All < Parts / 4 ? 0 : (double)scores[by].Good / scores[by].All;
        int best = 0;
        for (int by = 1; by < room; by++)
            if (Part(by) >= least && (best == 0 || scores[by].Good * 2 - scores[by].All > scores[best].Good * 2 - scores[best].All)) best = by;
        if (best == 0) return null;
        // Lists with equal rows: the usual step, when it is as good.
        if (expected > 0)
            for (int near = Math.Max(1, expected - 2); near <= Math.Min(room - 1, expected + 2); near++)
                if (Part(near) >= Part(best) - 0.01) return near;
        return best;
    }
}

/// <summary>Scrolls a place on the screen with the mouse wheel and takes pictures of it on the way.</summary>
static class ScrollCapture
{
    /// <summary>How long the page has to begin moving, and to stop.</summary>
    public static TimeSpan Settle { get; set; } = TimeSpan.FromMilliseconds(180);

    public enum End { Bottom, Stopped, Full, Lost }

    /// <param name="progress">How high the picture is now.</param>
    public static async Task<(Picture Picture, End Why)> Take(IDesktop desk, IInputSender input, IInputWatcher? keys, Area area, Action<int>? progress = null)
    {
        int middleX = area.X + area.Width / 2, middleY = area.Y + area.Height / 2;
        bool stop = false;
        // Esc stops it, and the page does not get it.
        using var watch = keys?.Watch(true, false, k => k.Key == "Escape" && (stop = true));
        bool Stopped() => stop || desk.MousePosition() is var (x, y) && Math.Max(Math.Abs(x - middleX), Math.Abs(y - middleY)) > 12;

        input.MoveMouse(middleX, middleY);
        await Task.Delay(Settle);
        var seen = desk.Look(area);
        var all = new LongPicture(seen);
        int most = (int)Math.Min(ImageDoc.MostSide, ImageDoc.MostPixels / area.Width) - area.Height, notches = 1, usual = 0;
        for (bool again = false; ;)
        {
            if (Stopped()) return (all.Whole(), End.Stopped);
            if (all.Height >= most) return (all.Whole(), End.Full);
            input.Scroll(-120 * notches, 0);
            var next = await Still(seen);
            if (all.Join(next, usual) is not { } by) return (all.Whole(), End.Lost);
            seen = next;
            if (by == 0)
            {
                // Some pages get more when their end is seen, so it is tried twice.
                if (again) return (all.Whole(), End.Bottom);
                again = true;
                await Task.Delay(Settle * 3);
                continue;
            }
            again = false;
            progress?.Invoke(all.Height);
            // Two thirds of the area in one go leaves enough that is in both pictures.
            int one = Math.Max(1, by / notches), best = Math.Clamp(area.Height * 2 / 3 / one, 1, 10);
            (usual, notches) = (by == usual || usual == 0 || best == notches ? one * best : 0, best);
        }

        // Many pages slide to their place.
        async Task<Picture> Still(Picture before)
        {
            long start = Environment.TickCount64;
            await Task.Delay(Settle);
            var now = desk.Look(area);
            while (Environment.TickCount64 - start < 1500)
            {
                await Task.Delay(Settle / 3);
                var next = desk.Look(area);
                if (LongPicture.Same(now, next)) return next;
                now = next;
            }
            return now;
        }
    }
}
