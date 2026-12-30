namespace DeviceMacro.Core;

/// <summary>Makes the echo of a room quieter. How fast the room goes quiet is heard from the sound itself.</summary>
public static class Dereverb
{
    /// <summary>An echo is what is left of the sound this long ago. The first echoes only make a voice fuller, so they stay.</summary>
    const double Late = 0.04;
    /// <summary>A sound that never goes quiet faster than this is a long tone, not an echo.</summary>
    const double LongestRoom = 2.5;

    public static SoundData Apply(SoundData s, int from, int to, NoiseStrength strength)
    {
        if (to - from < s.Rate / 2) throw new InvalidOperationException("The part is too short to tell what is echo. Select at least half a second.");
        var (limit, least) = strength switch { NoiseStrength.Light => (1.5, 0.3), NoiseStrength.Strong => (6.0, 0.07), _ => (3.0, 0.15) };
        bool heard = false, sound = false;
        var made = s with
        {
            Channels = [.. s.Channels.Select(x =>
            {
                if (x.AsSpan(from, to - from).IndexOfAnyExceptInRange(-1e-4f, 1e-4f) < 0) return (float[])[.. x];
                sound = true;
                var steps = new Steps(s.Rate);
                if (Room(x, from, to, steps, s.Rate) is not { } room) return [.. x];
                heard = true;
                return Clean(x, from, to, steps, room, limit, least);
            })]
        };
        if (!sound) throw new InvalidOperationException("There is only silence here.");
        return heard ? made : throw new InvalidOperationException("No echo was found. It is heard best where a sound stops, so select a longer part.");
    }

    /// <summary>The sound in short steps that overlap by three fourths, and the smooth power of each frequency.</summary>
    sealed class Steps
    {
        public readonly int Size, Hop, Bins, Back;
        public readonly double[] Window, Power, Smooth;
        public readonly Fft Fft;
        readonly double _keep;
        readonly float[] _frame;

        public Steps(int rate)
        {
            Size = rate >= 32000 ? 2048 : rate >= 16000 ? 1024 : 512;
            (Hop, Bins) = (Size / 4, Size / 2 + 1);
            Back = Math.Max(1, (int)Math.Round(Late * rate / Hop));
            _keep = Math.Exp(-Hop / (0.02 * rate));
            Window = [.. Enumerable.Range(0, Size).Select(i => Math.Sin(Math.PI * i / Size))];
            (Power, Smooth, _frame, Fft) = (new double[Bins], new double[Bins], new float[Size], new(Size));
        }

        public void See(float[] x, long start)
        {
            for (int i = 0; i < Size; i++) _frame[i] = start + i >= 0 && start + i < x.Length ? x[start + i] : 0;
            Fft.Power(_frame, Window, Power);
            for (int k = 0; k < Bins; k++) Smooth[k] = _keep * Smooth[k] + (1 - _keep) * Power[k];
        }
    }

    /// <summary>How much of the power is left after <see cref="Late"/>, at each frequency. Null when no echo is found.
    /// Nothing can go quiet faster than the room does, so the fastest drops of the sound tell it.</summary>
    static double[]? Room(float[] x, int from, int to, Steps steps, int rate)
    {
        // A minute, in pieces from all over the sound, is enough.
        int frames = (to - from) / steps.Hop, wide = Math.Min(frames, 8 * rate / steps.Hop), pieces = Math.Clamp(frames / wide, 1, 8);
        var seen = new List<float[][]>();
        for (int p = 0; p < pieces; p++)
        {
            long at = from + (pieces == 1 ? 0 : (long)(frames - wide) * p / (pieces - 1) * steps.Hop);
            Array.Clear(steps.Smooth);
            var piece = new float[wide][];
            for (int t = 0; t < wide; t++)
            {
                steps.See(x, at + (long)t * steps.Hop);
                piece[t] = [.. steps.Smooth.Select(v => (float)v)];
            }
            seen.Add(piece);
        }
        Array.Clear(steps.Smooth);

        double[] left = new double[steps.Bins];
        double most = Math.Pow(10, -6 * Late / LongestRoom);
        bool any = false;
        var line = new float[pieces * wide];
        for (int low = 0, high = 16; low < steps.Bins; (low, high) = (high, high * 2))
        {
            high = Math.Min(high, steps.Bins);
            var drops = new List<float>();
            for (int k = low; k < high; k++)
            {
                for (int i = 0; i < line.Length; i++) line[i] = seen[i / wide][i % wide][k];
                Array.Sort(line);
                // Steady noise under the sound does not go quiet, so only what is well above it counts.
                float enough = Math.Max(Math.Max(line[line.Length / 10] * 30, line[^1] * 1e-3f), 1e-9f);
                foreach (var piece in seen)
                    for (int t = steps.Back; t < wide; t++)
                        if (piece[t - steps.Back][k] is var before && before > enough) drops.Add(piece[t][k] / before);
            }
            if (drops.Count < 20) continue;
            drops.Sort();
            double drop = drops[drops.Count / 10];
            if (drop > most) continue;
            any = true;
            Array.Fill(left, drop, low, high - low);
        }
        return any ? left : null;
    }

    static float[] Clean(float[] x, int from, int to, Steps steps, double[] room, double limit, double least)
    {
        int size = steps.Size, hop = steps.Hop, bins = steps.Bins;
        var result = (float[])[.. x];
        var past = new double[steps.Back][];
        for (int i = 0; i < past.Length; i++) past[i] = new double[bins];
        double[] gain = new double[bins], piece = new double[size], sum = new double[size];
        Array.Fill(gain, 1);
        // Begins a little earlier, so that the echo of what is before the part is known.
        long start = from - size - (long)hop * 4 * steps.Back;
        for (int t = 0; start < to; start += hop, t++)
        {
            steps.See(x, start);
            var before = past[t % past.Length];
            for (int k = 0; k < bins; k++)
            {
                double now = steps.Power[k], open = now <= 0 ? 0 : Math.Clamp(1 - limit * room[k] * before[k] / now, 0, 1);
                // It closes slowly, or what is left would twitter.
                gain[k] = Math.Max(Math.Max(least, Math.Sqrt(open)), gain[k] * 0.7);
            }
            steps.Smooth.CopyTo(before, 0);
            steps.Fft.Filtered(gain, piece);
            // Four overlapping windows add up to two.
            for (int i = 0; i < size; i++) sum[i] += piece[i] * steps.Window[i] / 2;
            for (int i = 0; i < hop; i++)
                if (start + i >= from && start + i < to) result[start + i] = (float)sum[i];
            Array.Copy(sum, hop, sum, 0, size - hop);
            Array.Clear(sum, size - hop, hop);
        }
        return result;
    }
}
