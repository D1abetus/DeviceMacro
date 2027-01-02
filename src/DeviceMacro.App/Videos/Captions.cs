using System.Globalization;
using System.Text;
using DeviceMacro.Core;

namespace DeviceMacro.App.Videos;

/// <summary>Writes what is said in a project as texts at the right moments.</summary>
public static class Captions
{
    /// <param name="From">In seconds.</param>
    public readonly record struct Line(string Text, double From, double To);

    const int Rate = ParakeetEngine.Rate, Ratio = SoundTape.Rate / Rate;
    /// <summary>A caption shows for at most this many seconds, and a pause this long always begins a new one.</summary>
    const double Longest = 6, Pause = 0.7, Shortest = 0.9;

    /// <summary>Listens to the sound of a project. Nothing leaves the computer.</summary>
    /// <returns>Every word, in seconds from the start of the project.</returns>
    public static List<SaidWord> Listen(VideoDoc d, long from, long to, SoundShelf shelf, ISpeechEngine engine, VoiceLanguage language, Action<double> progress, CancellationToken stop)
    {
        List<SaidWord> all = [];
        using var cutter = new SpeechCutter();
        const int block = SpeechCutter.Block;
        long first = SoundShelf.Samples(from), count = (SoundShelf.Samples(to) - first) / Ratio / block + 1;
        var sound = new float[(block * Ratio + Low.Length) * 2];
        void Heard(float[]? said, long blocks)
        {
            if (said == null) return;
            stop.ThrowIfCancellationRequested();
            double start = (double)first / SoundTape.Rate + (blocks - said.Length / block) * (double)block / Rate;
            foreach (var w in engine.Listen(said, language))
            {
                // A long speech is cut in parts that share a moment, so a word can come twice.
                var moved = new SaidWord(w.Text, start + w.From, start + w.To);
                if (all.Count == 0 || moved.From > all[^1].From + 0.02) all.Add(moved);
            }
        }
        for (long i = 0; i < count; i++)
        {
            stop.ThrowIfCancellationRequested();
            shelf.Mix(d, first + i * block * Ratio - Low.Length / 2, sound, true);
            var small = new float[block];
            for (int k = 0; k < block; k++)
            {
                float v = 0;
                for (int n = 0, at = k * Ratio * 2; n < Low.Length; n++, at += 2) v += (sound[at] + sound[at + 1]) * Low[n];
                small[k] = v / 2;
            }
            Heard(cutter.Push(small), i + 1);
            progress((i + 1.0) / count);
        }
        // Silence after the last one ends it.
        for (int i = 1; cutter.Speaking && i < 60; i++) Heard(cutter.Push(new float[block]), count + i);
        return all;
    }

    /// <summary>Leaves out what is too high for the lower rate.</summary>
    static readonly float[] Low = MakeLow();
    static float[] MakeLow()
    {
        var all = new double[49];
        for (int i = 0; i < all.Length; i++)
        {
            double x = i - all.Length / 2, c = 0.92 / Ratio;
            all[i] = (x == 0 ? c : Math.Sin(Math.PI * c * x) / (Math.PI * x)) * (0.5 - 0.5 * Math.Cos(Math.Tau * (i + 1) / (all.Length + 1)));
        }
        double sum = all.Sum();
        return [.. all.Select(v => (float)(v / sum))];
    }

    /// <summary>Puts words together to captions of at most two rows.</summary>
    /// <param name="wide">How many letters a row has room for.</param>
    public static List<Line> Lines(IReadOnlyList<SaidWord> words, int wide)
    {
        List<Line> all = [];
        // First whole sentences, and then those that are too long are cut in even parts.
        for (int first = 0, i = 1; i <= words.Count; i++)
        {
            int letters = words.Skip(first).Take(i - first).Sum(w => w.Text.Length + 1);
            if (i < words.Count && words[i].From - words[i - 1].To <= Pause && !(words[i - 1].Text[^1] is '.' or '?' or '!' && letters > wide / 2)) continue;
            Cut(first, i);
            first = i;
        }
        void Cut(int from, int to)
        {
            var part = words.Skip(from).Take(to - from).ToList();
            string text = Rows(part.Select(w => w.Text), wide);
            if (part.Count == 1 || text.Count(c => c == '\n') < 2 && part[^1].To - part[0].From <= Longest)
            {
                all.Add(new(text, part[0].From, part[^1].To));
                return;
            }
            int whole = part.Sum(w => w.Text.Length + 1), so = 0, best = from + 1;
            double least = double.MaxValue;
            for (int k = 1; k < part.Count; k++)
            {
                so += part[k - 1].Text.Length + 1;
                // Near the middle, and rather after a comma or where the speaker takes a breath.
                double bad = Math.Abs(so * 2.0 / whole - 1) - (part[k - 1].Text[^1] is ',' or ';' or ':' or '.' or '?' or '!' ? 0.35 : 0) - Math.Clamp(part[k].From - part[k - 1].To, 0, 0.5) * 0.6;
                if (bad < least) (least, best) = (bad, from + k);
            }
            Cut(from, best);
            Cut(best, to);
        }
        // Each one stays long enough to be read, but never over the next one.
        for (int i = 0; i < all.Count; i++)
        {
            double next = i + 1 < all.Count ? all[i + 1].From : double.MaxValue, to = Math.Max(all[i].To + 0.25, all[i].From + Math.Max(Shortest, all[i].Text.Length * 0.045));
            // A very short gap would only blink.
            all[i] = all[i] with { To = next - to < 0.25 ? next : to };
        }
        return all;
    }

    /// <summary>Cuts a text so that no row is too long and two rows are about as long.</summary>
    static string Rows(IEnumerable<string> words, int wide)
    {
        var all = words.ToList();
        int whole = all.Sum(w => w.Length + 1) - 1;
        if (whole <= wide) return string.Join(' ', all);
        (int Worst, int At) best = (int.MaxValue, 0);
        for (int i = 1, first = -1; i < all.Count; i++)
        {
            first += all[i - 1].Length + 1;
            int worst = Math.Max(first, whole - first - 1);
            if (worst < best.Worst) best = (worst, i);
        }
        if (best.Worst <= wide) return string.Join(' ', all[..best.At]) + "\n" + string.Join(' ', all[best.At..]);
        var made = new StringBuilder();
        int row = 0;
        foreach (string w in all)
        {
            if (row > 0 && row + 1 + w.Length > wide) { made.Append('\n'); row = 0; }
            else if (row > 0) { made.Append(' '); row++; }
            made.Append(w);
            row += w.Length;
        }
        return made.ToString();
    }

    /// <summary>How many letters of a text fit beside each other in the video.</summary>
    public static int Wide(VideoDoc d, TimeClip look) => Math.Clamp((int)(d.Width * 0.9 / (look.FontSize * d.Height / 1080.0 * 0.55)), 12, 42);

    /// <summary>A caption without a text, in the usual place for the shape of the video.</summary>
    public static TimeClip Plain(VideoDoc d) => new() { Kind = ClipKind.Text, Name = "Caption", Caption = true, Bold = true, FontSize = d.Height > d.Width ? 38 : 50, Y = d.Height > d.Width ? 0.76 : 0.88 };

    /// <summary>Puts captions on a row of their own in the place of the earlier ones between the same times.</summary>
    public static VideoDoc Add(VideoDoc d, IEnumerable<Line> lines, TimeClip look, long from, long to)
    {
        var left = d.Layers.RemoveAll(c => c.Caption && c.Start < to && c.End > from);
        List<TimeClip> made = [];
        foreach (var l in lines)
        {
            long start = d.Snap((long)(l.From * VideoDoc.Second)), end = Math.Min(d.Snap((long)(l.To * VideoDoc.Second)), Math.Max(to, start + VideoDoc.Shortest));
            if (made.Count > 0 && start < made[^1].End) start = made[^1].End;
            if (end - start >= VideoDoc.Shortest) made.Add(look with { Id = TimeClip.NewId(), Text = l.Text, Name = l.Text.Replace('\n', ' '), Start = start, Length = end - start });
        }
        for (int row = 0; row < VideoDoc.MostRows; row++)
        {
            var others = left.Where(c => c.Row == row).ToList();
            // In front of everything that shows at the same time.
            if (left.Any(c => c.Row > row && !c.Caption && made.Any(m => m.Start < c.End && c.Start < m.End)) || others.Any(c => made.Any(m => m.Start < c.End && c.Start < m.End))) continue;
            return d with { Layers = left.AddRange(made.Select(m => m with { Row = row })) };
        }
        throw new InvalidOperationException($"There is no room for the captions. {VideoDoc.MostRows} rows are the most.");
    }

    public static IEnumerable<TimeClip> Of(VideoDoc d) => d.Layers.Where(c => c.Caption).OrderBy(c => c.Start);

    /// <summary>As a file that YouTube and the players of videos know.</summary>
    public static string ToSrt(VideoDoc d)
    {
        static string Time(long t) => TimeSpan.FromTicks(t).ToString(@"hh\:mm\:ss\,fff", CultureInfo.InvariantCulture);
        var made = new StringBuilder();
        foreach (var (i, c) in Of(d).Where(c => c.Text.Trim().Length > 0).Index()) made.Append($"{i + 1}\r\n{Time(c.Start)} --> {Time(c.End)}\r\n{string.Join("\r\n", c.Text.ReplaceLineEndings("\n").Split('\n').Where(l => l.Trim().Length > 0))}\r\n\r\n");
        return made.ToString();
    }
}
