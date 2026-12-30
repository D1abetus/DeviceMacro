namespace DeviceMacro.Core;

/// <summary>What is between the words: long silences and breaths.</summary>
public static class Pauses
{
    /// <summary>Shortens every part that is quieter than the level for longer than the limit.</summary>
    /// <param name="leave">How many seconds of each silence stay.</param>
    /// <returns>The sound, and where it was cut.</returns>
    public static (SoundData Sound, List<Splice> Cuts) Shorten(SoundData s, int from, int to, double decibels, double longest, double leave)
    {
        int step = Math.Max(1, s.Rate / 100), stay = (int)(leave * s.Rate);
        float level = (float)Math.Pow(10, decibels / 20);
        var cuts = new List<Splice>();
        int start = -1;
        for (int at = from; ; at += step)
        {
            bool end = at >= to, quiet = !end && SoundEdit.Peak(s, at, Math.Min(to, at + step)) < level;
            if (quiet && start < 0) start = at;
            if (quiet) continue;
            if (start >= 0 && Math.Min(at, to) is var stop && stop - start > longest * s.Rate && stop - start > stay)
            {
                // At the very start and end of the sound, what stays is beside the sound.
                int before = start == 0 ? 0 : stop == s.Length ? stay : stay / 2, after = stay - before;
                if (start == 0 && stop == s.Length) throw new InvalidOperationException("All of it is quieter than that. Choose a lower level.");
                cuts.Add(new(start + before, stop - after, 0));
            }
            start = -1;
            if (end) break;
        }
        if (cuts.Count == 0) return (s, cuts);
        int soft = s.Rate / 200;
        return (s with
        {
            Channels = [.. s.Channels.Select(x =>
            {
                var made = new float[x.Length - cuts.Sum(c => c.To - c.From)];
                int put = 0, read = 0;
                foreach (var c in cuts)
                {
                    x.AsSpan(read, c.From - read).CopyTo(made.AsSpan(put));
                    put += c.From - read;
                    // The end of one side changes softly into what is just before the other, so the joint does not click.
                    int n = Math.Min(soft, c.From - read);
                    for (int i = 0; i < n; i++)
                    {
                        float part = (i + 1f) / (n + 1);
                        made[put - n + i] += (x[c.To - n + i] - made[put - n + i]) * part;
                    }
                    read = c.To;
                }
                x.AsSpan(read).CopyTo(made.AsSpan(put));
                return made;
            })]
        }, cuts);
    }

    /// <summary>Makes breaths as quiet as the room is between the words. The length stays, so the speech keeps its rhythm.</summary>
    /// <returns>The sound, and how many breaths were found.</returns>
    public static (SoundData Sound, int Count) QuietBreaths(SoundData s, int from, int to)
    {
        var breaths = Breaths(s, from, to);
        int soft = s.Rate / 60;
        return (s with
        {
            Channels = [.. s.Channels.Select(old =>
            {
                float[] x = [.. old];
                foreach (var (a, b, gain) in breaths)
                    for (int i = a; i < b; i++)
                    {
                        double part = Math.Min(1, Math.Min(i - a + 1, b - i) / (double)Math.Min(soft, (b - a + 1) / 2));
                        x[i] *= (float)Math.Pow(gain, part);
                    }
                return x;
            })]
        }, breaths.Count);
    }

    /// <summary>A breath is a noise without a tone. It is quieter than the words, lower than an s, and lasts longer than the noises inside a word.</summary>
    internal static List<(int From, int To, double Gain)> Breaths(SoundData s, int from, int to)
    {
        // About 8 kHz is enough for telling whether there is a tone, and the rest is measured at the full rate.
        int step = Math.Max(1, s.Rate / 100), less = Math.Max(1, s.Rate / 8000), count = (to - from) / step, low = s.Rate / less;
        double[] level = new double[count], tone = new double[count], dark = new double[count];
        var mono = new float[to - from];
        foreach (var c in s.Channels) for (int i = 0; i < mono.Length; i++) mono[i] += c[from + i] / s.Channels.Length;
        // Hum and rumble below a voice would look like a tone.
        double keep = Math.Exp(-2 * Math.PI * 80 / s.Rate), last = 0, value = 0;
        for (int i = 0; i < mono.Length; i++)
        {
            double now = mono[i];
            value = keep * (value + now - last);
            last = now;
            mono[i] = (float)value;
        }
        var small = new float[mono.Length / less];
        for (int i = 0; i < small.Length; i++)
        {
            float sum = 0;
            for (int k = 0; k < less; k++) sum += mono[i * less + k];
            small[i] = sum / less;
        }
        for (int t = 0; t < count; t++)
        {
            double power = 0, below = 0;
            int first = t * step / less, after = Math.Min(small.Length, (t + 1) * step / less);
            for (int i = t * step; i < (t + 1) * step; i++) power += mono[i] * mono[i];
            for (int i = first; i < after; i++) below += small[i] * small[i];
            level[t] = 10 * Math.Log10(power / step + 1e-12);
            // An s is nearly all above 4 kHz.
            dark[t] = power > 0 ? below * less / power : 0;
            int wide = low / 25, a = Math.Clamp((int)((t + 0.5) * step / less) - wide, 0, Math.Max(0, small.Length - 2 * wide));
            if (small.Length < 2 * wide) continue;
            for (int lag = low / 400; lag <= low / 70; lag++)
            {
                double both = 0, one = 1e-9, two = 1e-9;
                for (int i = a; i < a + 2 * wide - lag; i++) (both, one, two) = (both + small[i] * small[i + lag], one + small[i] * small[i], two + small[i + lag] * small[i + lag]);
                tone[t] = Math.Max(tone[t], both / Math.Sqrt(one * two));
            }
        }
        var found = new List<(int, int, double)>();
        if (count < 50) return found;
        double quiet = level.Order().ElementAt(count / 20);
        double[] voice = [.. level.Where((v, t) => tone[t] > 0.7 && v > quiet + 15).Order()];
        if (voice.Length < 20) return found;
        double loud = voice[voice.Length / 2];
        bool Breath(int t) => level[t] > quiet + 6 && level[t] < loud - 6 && tone[t] < 0.6 && dark[t] > 0.35;
        for (int t = 0; t < count; t++)
        {
            if (!Breath(t)) continue;
            int end = t, voiced = 0;
            // One odd moment does not end it.
            while (end < count && (Breath(end) || end + 2 < count && Breath(end + 1) && Breath(end + 2))) voiced += Breath(end++) ? 0 : 1;
            if (end - t is >= 15 and <= 150 && voiced * 5 < end - t)
            {
                double itself = 10 * Math.Log10(Enumerable.Range(t, end - t).Average(i => Math.Pow(10, level[i] / 10)));
                // Its quiet ends are a part of it too.
                int a = t, b = end;
                while (a > 0 && t - a < 5 && tone[a - 1] < 0.6 && level[a - 1] < level[a]) a--;
                while (b < count && b - end < 5 && tone[b] < 0.6 && level[b] < level[b - 1]) b++;
                found.Add((from + a * step, Math.Min(to, from + b * step), Math.Clamp(Math.Pow(10, (quiet - itself) / 20), 0.01, 0.5)));
            }
            t = end;
        }
        return found;
    }
}
