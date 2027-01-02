using System.Collections.Immutable;

namespace DeviceMacro.App.Videos;

/// <summary>What can be done to a project. The old one always stays as it was.</summary>
public static class VideoEdit
{
    public const double Slowest = 0.25, Fastest = 4, Smallest = 0.02, Biggest = 10;
    public const int Loudest = 200;
    public const long ImageLength = 5 * VideoDoc.Second, TextLength = 4 * VideoDoc.Second, PassageLength = VideoDoc.Second / 2;

    public static VideoDoc With(this VideoDoc d, TimeClip clip) => d.Change([clip.Id], _ => clip);

    public static VideoDoc Change(this VideoDoc d, IReadOnlyCollection<string> ids, Func<TimeClip, TimeClip> change)
    {
        ImmutableList<TimeClip> In(ImmutableList<TimeClip> all) => all.Any(c => ids.Contains(c.Id)) ? [.. all.Select(c => ids.Contains(c.Id) ? change(c) : c)] : all;
        return d with { Main = In(d.Main), Layers = In(d.Layers), Sounds = In(d.Sounds) };
    }

    public static VideoDoc Remove(this VideoDoc d, IReadOnlyCollection<string> ids) => d with { Main = d.Main.RemoveAll(c => ids.Contains(c.Id)), Layers = d.Layers.RemoveAll(c => ids.Contains(c.Id)), Sounds = d.Sounds.RemoveAll(c => ids.Contains(c.Id)) };

    /// <summary>The lowest row from the wanted one up where nothing else is at that time.</summary>
    public static int FreeRow(IEnumerable<TimeClip> all, TimeClip clip, int wanted = 0)
    {
        var others = all.Where(c => c.Id != clip.Id).ToList();
        for (int row = Math.Clamp(wanted, 0, VideoDoc.MostRows - 1); row < VideoDoc.MostRows; row++)
            if (!others.Any(c => c.Row == row && c.Start < clip.End && clip.Start < c.End)) return row;
        for (int row = Math.Clamp(wanted, 0, VideoDoc.MostRows) - 1; row >= 0; row--)
            if (!others.Any(c => c.Row == row && c.Start < clip.End && clip.Start < c.End)) return row;
        throw new InvalidOperationException($"There is no room here. {VideoDoc.MostRows} rows are the most.");
    }

    public static VideoDoc AddMain(this VideoDoc d, int at, params IEnumerable<TimeClip> clips) => d with { Main = d.Main.InsertRange(Math.Clamp(at, 0, d.Main.Count), clips) };
    public static VideoDoc AddLayer(this VideoDoc d, TimeClip clip, int row = 0) => d with { Layers = d.Layers.Add(clip with { Row = FreeRow(d.Layers, clip, row), Passage = Passage.None }) };
    public static VideoDoc AddSound(this VideoDoc d, TimeClip clip, int row = 0) => d with { Sounds = d.Sounds.Add(clip with { Row = FreeRow(d.Sounds, clip, row) }) };

    /// <summary>The place in the main row for something that is dropped at a time: before or after the piece that is there, whichever end is nearer.</summary>
    public static int IndexAt(this VideoDoc d, long time)
    {
        var all = d.Places();
        for (int i = 0; i < all.Count; i++) if (time < (all[i].Start + all[i].End) / 2) return i;
        return all.Count;
    }

    /// <summary>Cuts in two what is at the time. Without ids it cuts the main row, and with them only those.</summary>
    public static VideoDoc Split(this VideoDoc d, long time, IReadOnlyCollection<string>? ids = null)
    {
        time = d.Snap(time);
        var places = d.Places().ToDictionary(p => p.Clip.Id);
        bool any = false;
        ImmutableList<TimeClip> In(ImmutableList<TimeClip> all, bool main) => [.. all.SelectMany(c =>
        {
            long start = main ? places[c.Id].Start : c.Start, into = time - start;
            if (!(ids?.Contains(c.Id) ?? main) || into < VideoDoc.Shortest || c.Duration - into < VideoDoc.Shortest) return new[] { c };
            any = true;
            long length = Math.Min(c.Length, (long)Math.Round(into * c.Speed));
            double cut = c.PathFrom + (c.PathTo - c.PathFrom) * into / c.Duration;
            return [c with { Length = length, FadeOut = 0, PathTo = cut }, c with { PathFrom = cut, Id = TimeClip.NewId(), From = c.HasEnd ? c.From + length : c.From, Length = c.Length - length, Start = start + into, FadeIn = 0, Passage = Passage.None }];
        })];
        var made = d with { Main = In(d.Main, true), Layers = In(d.Layers, false), Sounds = In(d.Sounds, false) };
        return any ? made : throw new InvalidOperationException("There is nothing to cut here. Move the line inside a piece first.");
    }

    /// <summary>Moves the beginning of a piece by this much of the timeline. The end stays, apart from the main row, where everything after it follows.</summary>
    public static VideoDoc TrimStart(this VideoDoc d, string id, long by) => d.Change([id], c =>
    {
        long most = c.Duration - VideoDoc.Shortest, least = c.HasEnd ? -(long)(c.From / c.Speed) : long.MinValue / 4;
        if (!d.InMain(id)) least = Math.Max(least, Math.Max(EndBefore(d, c) - c.Start, -c.Start));
        by = Math.Clamp(by, Math.Min(least, 0), Math.Max(most, 0));
        long taken = (long)Math.Round(by * c.Speed);
        return c with { From = c.HasEnd ? Math.Max(0, c.From + taken) : c.From, Length = Math.Max(1, c.Length - taken), Start = c.Start + by };
    });

    public static VideoDoc TrimEnd(this VideoDoc d, string id, long by) => d.Change([id], c =>
    {
        long least = VideoDoc.Shortest - c.Duration, most = c.HasEnd ? (long)((c.FileLength - c.From - c.Length) / c.Speed) : long.MaxValue / 4;
        if (!d.InMain(id)) most = Math.Min(most, StartAfter(d, c) - c.End);
        by = Math.Clamp(by, Math.Min(least, 0), Math.Max(most, 0));
        return c with { Length = Math.Max(1, c.Length + (long)Math.Round(by * c.Speed)) };
    });

    static ImmutableList<TimeClip> Beside(VideoDoc d, TimeClip c) => c.Kind == ClipKind.Sound ? d.Sounds : d.Layers;
    static long EndBefore(VideoDoc d, TimeClip c) => Beside(d, c).Where(o => o.Id != c.Id && o.Row == c.Row && o.End <= c.Start).Select(o => o.End).DefaultIfEmpty().Max();
    static long StartAfter(VideoDoc d, TimeClip c) => Beside(d, c).Where(o => o.Id != c.Id && o.Row == c.Row && o.Start >= c.End).Select(o => o.Start).DefaultIfEmpty(long.MaxValue / 4).Min();

    /// <summary>Puts a piece of the main row somewhere else in it.</summary>
    /// <param name="to">The place among the others, when it is not there itself.</param>
    public static VideoDoc MoveMain(this VideoDoc d, string id, int to)
    {
        int from = d.Main.FindIndex(c => c.Id == id);
        if (from < 0) return d;
        var left = d.Main.RemoveAt(from);
        to = Math.Clamp(to, 0, left.Count);
        return to == from ? d : d with { Main = left.Insert(to, d.Main[from]) };
    }

    /// <summary>Moves a layer or a sound. When something is in its way, it goes to the nearest free row.</summary>
    public static VideoDoc MoveFree(this VideoDoc d, string id, long start, int row)
    {
        if (d.InMain(id) || d.Find(id) is not { } c) return d;
        c = c with { Start = Math.Max(0, d.Snap(start)) };
        return d.With(c with { Row = FreeRow(Beside(d, c), c, row) });
    }

    /// <summary>From the main row on top of it, where it was.</summary>
    public static VideoDoc ToLayer(this VideoDoc d, string id, long? start = null, int row = 0)
    {
        if (!d.InMain(id) || d.PlaceOf(id) is not { } p) return d;
        return d.Remove([id]).AddLayer(p.Clip with { Start = Math.Max(0, d.Snap(start ?? p.Start)) }, row);
    }

    public static VideoDoc ToMain(this VideoDoc d, string id, int? at = null)
    {
        if (d.Layers.Find(c => c.Id == id) is not { Kind: not ClipKind.Text } c) return d;
        return d.Remove([id]).AddMain(at ?? d.IndexAt(c.Start), c with { Start = 0, Row = 0 });
    }

    public static VideoDoc SetSpeed(this VideoDoc d, string id, double speed) => d.Change([id], c =>
    {
        // As much of the file as before, so the piece gets shorter or longer. Images and texts have no speed.
        if (!c.HasEnd) return c;
        speed = Math.Clamp(speed, Slowest, Fastest);
        var made = c with { Speed = speed };
        // One that would run into the next on its row moves to a free one.
        if (!d.InMain(id)) made = made with { Row = FreeRow(Beside(d, c), made, c.Row) };
        return made;
    });

    /// <summary>Takes the sound of a video to a row of its own, so that it can be cut and moved apart from the picture.</summary>
    public static VideoDoc TakeSound(this VideoDoc d, string id)
    {
        if (d.PlaceOf(id) is not { Clip: { Kind: ClipKind.Video, HasSound: true, Muted: false, Still: false } c } p) throw new InvalidOperationException("This piece has no sound to take.");
        var sound = new TimeClip { Kind = ClipKind.Sound, Name = c.Name, File = c.File, FileLength = c.FileLength, HasSound = true, From = c.From, Length = c.Length, Speed = c.Speed, Start = p.Start, Volume = c.Volume, FadeIn = c.FadeIn, FadeOut = c.FadeOut };
        return d.With(c with { Muted = true }).AddSound(sound);
    }

    // --- movement ----------------------------------------------------------------------

    /// <summary>How much of the movement is behind at a time, from 0 to 1.</summary>
    static double Gone(TimeClip c, long start, long time)
    {
        double p = Math.Clamp(c.PathFrom + (c.PathTo - c.PathFrom) * Math.Clamp((double)(time - start) / Math.Max(1, c.Duration), 0, 1), 0, 1);
        return c.Even ? p : p * p * (3 - 2 * p);
    }

    static Pose Between(Pose a, Pose b, double p) => new(a.X + (b.X - a.X) * p, a.Y + (b.Y - a.Y) * p, a.Size + (b.Size - a.Size) * p, a.Turn + (b.Turn - a.Turn) * p);
    static Pose First(TimeClip c) => new(c.X, c.Y, c.Size, c.Turn);
    static TimeClip From(TimeClip c, Pose p) => c with { X = p.X, Y = p.Y, Size = p.Size, Turn = p.Turn };

    /// <summary>The piece as it is at one moment, standing still.</summary>
    public static TimeClip At(this TimeClip c, long start, long time) => c.To is not { } to ? c : From(c, Between(First(c), to, Gone(c, start, time))) with { To = null, PathFrom = 0, PathTo = 1 };

    /// <summary>A piece that was cut in the middle of its movement gets a movement of its own.</summary>
    public static TimeClip OwnPath(this TimeClip c) => c.To == null || (c.PathFrom, c.PathTo) == (0, 1) ? c : c.At(0, 0) with { To = c.At(0, c.Duration) is var e ? First(e) : null };

    /// <summary>Whether what is changed at a time is the end of the movement and not its start.</summary>
    public static bool IsEnd(TimeClip c, long start, long time) => c.To != null && (time - start) * 2 >= c.Duration;

    /// <summary>Changes the nearer end of the movement so that the picture is as wanted at the time.</summary>
    /// <param name="now">The piece as it should be then, with everything else too.</param>
    public static TimeClip Put(this TimeClip c, long start, long time, TimeClip now)
    {
        if (c.To == null) return now with { To = null };
        c = c.OwnPath();
        var (a, b, want) = (First(c), c.To!, First(now));
        double p = Gone(c, start, time);
        bool end = IsEnd(c, start, time);
        // The wanted place is a part p of the way from the start to the end.
        var made = end ? Between(a, want, 1 / Math.Max(0.2, p)) : Between(b, want, 1 / Math.Max(0.2, 1 - p));
        made = made with { Size = Math.Clamp(made.Size, Smallest, Biggest) };
        now = now with { To = c.To, PathFrom = 0, PathTo = 1, Even = c.Even };
        return end ? From(now, a) with { To = made } : From(now, made);
    }

    /// <summary>A picture of one moment stays still for a while in the middle of the video.</summary>
    /// <param name="still">A piece that shows the moment.</param>
    public static VideoDoc Freeze(this VideoDoc d, long time, TimeClip still)
    {
        time = d.Snap(time);
        int at = d.Places().FindIndex(p => p.Has(time));
        if (at < 0) return d.AddMain(d.Main.Count, still);
        var p = d.Places()[at];
        if (time - p.Start < VideoDoc.Shortest) return d.AddMain(at, still);
        if (p.End - time < VideoDoc.Shortest) return d.AddMain(at + 1, still);
        return d.Split(time, [p.Clip.Id]).AddMain(at + 1, still);
    }

    /// <summary>Layers and sounds stay with the piece of the main row that they were over, when something before them is cut, moved or added.</summary>
    public static VideoDoc Follow(VideoDoc old, VideoDoc now)
    {
        if (ReferenceEquals(old.Main, now.Main)) return now;
        var (before, after) = (old.Places(), now.Places());
        long New(TimeClip c)
        {
            // What begins with the video, such as music, stays at the beginning.
            if (c.Start == 0 || before.Count == 0) return c.Start;
            int i = before.FindLastIndex(p => p.Start <= c.Start);
            if (c.Start >= before[^1].End) return Math.Max(0, c.Start + (after.Count > 0 ? after[^1].End : 0) - before[^1].End);
            var p = before[i];
            long inFile = p.Clip.InFile(p.Start, c.Start);
            foreach (var a in after.Where(a => a.Clip.Id == p.Clip.Id))
            {
                long from = p.Clip.HasEnd ? inFile - a.Clip.From : inFile - p.Clip.From;
                return a.Start + Math.Clamp((long)Math.Round(from / a.Clip.Speed), 0, a.Clip.Duration);
            }
            // Its piece is gone: to where the next one that is left begins now.
            foreach (var next in before.Skip(i + 1))
                if (after.FindIndex(a => a.Clip.Id == next.Clip.Id) is >= 0 and var at) return after[at].Start;
            return after.Count > 0 ? after[^1].End : 0;
        }
        ImmutableList<TimeClip> Moved(ImmutableList<TimeClip> was, ImmutableList<TimeClip> all)
        {
            var at = was.ToDictionary(c => c.Id, c => c.Start);
            // Only those that the edit itself did not touch.
            var made = all.Select(c => at.TryGetValue(c.Id, out long start) && start == c.Start ? c with { Start = now.Snap(New(c)) } : c).ToList();
            if (made.SequenceEqual(all)) return all;
            List<TimeClip> placed = [];
            foreach (var c in made.OrderBy(c => c.Row)) placed.Add(c with { Row = FreeRow(placed, c, c.Row) });
            return [.. placed.OrderBy(c => all.FindIndex(a => a.Id == c.Id))];
        }
        return now with { Layers = Moved(old.Layers, now.Layers), Sounds = Moved(old.Sounds, now.Sounds) };
    }

    /// <summary>Takes away rows that have become empty.</summary>
    public static VideoDoc Tidy(this VideoDoc d)
    {
        static ImmutableList<TimeClip> In(ImmutableList<TimeClip> all)
        {
            var used = all.Select(c => c.Row).Distinct().Order().ToList();
            return used.Count == 0 || used[^1] == used.Count - 1 ? all : [.. all.Select(c => c with { Row = used.IndexOf(c.Row) })];
        }
        return d with { Layers = In(d.Layers), Sounds = In(d.Sounds) };
    }

    /// <summary>The places that a moved edge sticks to: the ends of every piece and the line.</summary>
    public static IEnumerable<long> Edges(this VideoDoc d, IReadOnlyCollection<string> but)
    {
        yield return 0;
        foreach (var p in d.Places()) if (!but.Contains(p.Clip.Id)) { yield return p.Start; yield return p.End; }
        foreach (var c in d.Layers.Concat(d.Sounds)) if (!but.Contains(c.Id)) { yield return c.Start; yield return c.End; }
    }
}
