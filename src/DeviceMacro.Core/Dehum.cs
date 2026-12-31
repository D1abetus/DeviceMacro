namespace DeviceMacro.Core;

/// <summary>Takes away the hum of the mains: 50 or 60 Hz and its multiples. Everything else stays as it is.</summary>
public static class Dehum
{
    /// <summary>The hum is a tone that does not change, so it is looked for in long pieces.</summary>
    const double Look = 4;
    /// <summary>How many times stronger than what is beside it a tone has to be.</summary>
    const double Clear = 15;
    const double Highest = 2500;

    public static SoundData Apply(SoundData s, int from, int to)
    {
        if (s.Length < s.Rate) throw new InvalidOperationException("The sound is too short to tell what is hum. It has to be at least a second.");
        return Find(s, from, to) ?? throw new InvalidOperationException("No hum was found. For other steady noise, choose Effect > Reduce noise.");
    }

    /// <summary>The sound without its hum, or null when it has none or is too short to tell.</summary>
    public static SoundData? Find(SoundData s, int from, int to)
    {
        // A short part is too little to tell the hum from, so some of what is around it is used too.
        int more = Math.Max(0, (int)(2 * Look * s.Rate) - (to - from)), a = Math.Max(0, from - more), b = Math.Min(s.Length, to + more);
        if (b - a < s.Rate) return null;
        bool heard = false;
        var made = s with
        {
            Channels = [.. s.Channels.Select(x =>
            {
                var result = (float[])[.. x];
                foreach (double tone in Find(x.AsSpan(a, b - a), s.Rate))
                {
                    heard = true;
                    // The second time takes what was left because the frequency of the mains moves a little.
                    var once = x[a..b];
                    Take(x.AsSpan(a, b - a), once, 2 * Math.PI * tone / s.Rate, s.Rate);
                    var twice = once[..];
                    Take(once, twice, 2 * Math.PI * tone / s.Rate, s.Rate);
                    for (int i = from; i < to; i++) result[i] -= x[i] - twice[i - a];
                }
                return result;
            })]
        };
        return heard ? made : null;
    }

    /// <summary>The tones of the hum. Empty when there is none.</summary>
    internal static List<double> Find(ReadOnlySpan<float> x, int rate)
    {
        int size = 1;
        while (size < Look * rate) size *= 2;
        int wide = Math.Min(size, x.Length), count = Math.Clamp(2 * (x.Length / wide) - 1, 1, 20);
        double[] window = [.. Enumerable.Range(0, size).Select(i => i < wide ? 0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / wide) : 0)];
        var fft = new Fft(size);
        double[] power = new double[size / 2 + 1], sum = new double[size / 2 + 1];
        var frame = new float[size];
        for (int p = 0; p < count; p++)
        {
            x.Slice(count == 1 ? 0 : (int)((long)(x.Length - wide) * p / (count - 1)), wide).CopyTo(frame);
            // The hum is clearest in the quiet moments, so they count the most.
            int block = Math.Max(1, rate / 100);
            var quiet = Quiet(frame.AsSpan(0, wide), block);
            for (int i = 0; i < wide; i++)
            {
                double place = Math.Clamp((i - block / 2.0) / block, 0, quiet.Length - 1);
                int j = (int)place, next = Math.Min(j + 1, quiet.Length - 1);
                frame[i] *= (float)(quiet[j] + (place - j) * (quiet[next] - quiet[j]));
            }
            fft.Power(frame, window, power);
            double all = power.Sum() + 1e-30;
            for (int k = 0; k < sum.Length; k++) sum[k] += power[k] / all;
        }
        double wideOf = (double)rate / size;
        double At(double hz)
        {
            double k = hz / wideOf;
            int i = (int)k;
            return i + 1 >= sum.Length ? 0 : sum[i] + (k - i) * (sum[i + 1] - sum[i]);
        }
        var beside = new double[24];
        double Over(double hz)
        {
            // What is from 4 to 10 Hz away on both sides.
            for (int i = 0; i < beside.Length; i++) beside[i] = At(hz + (4 + i / 2 * 6.0 / 11) * (i % 2 == 0 ? 1 : -1));
            Array.Sort(beside);
            return At(hz) / Math.Max((beside[11] + beside[12]) / 2, 1e-30);
        }

        double best = 0, main = 0;
        foreach (int mains in new[] { 50, 60 })
            for (double hz = mains - 0.5; hz <= mains + 0.5; hz += 0.01)
            {
                double score = 0;
                for (int n = 1; n <= 12 && n * hz < Highest; n++) score += Math.Log(Math.Max(Over(n * hz), 1));
                if (score > best) (best, main) = (score, hz);
            }
        var tones = new List<double>();
        if (main == 0) return tones;
        for (int n = 1; n * main < Math.Min(Highest, rate * 0.45); n++)
        {
            // The multiples tell the frequency more and more exactly, so each one is looked for near its place.
            double near = n * main, found = near;
            for (double hz = near - 0.3; hz <= near + 0.3; hz += 0.02) if (At(hz) > At(found)) found = hz;
            if (Over(found) <= Clear) continue;
            tones.Add(found);
            main = found / n;
        }
        // One tone at some multiple can be music. Hum is always there at the first ones.
        return tones.Any(t => t < 3.5 * main) ? tones : [];
    }

    /// <summary>How much each short block tells about the hum: 1 in the quietest ones, and less the louder it is.</summary>
    static double[] Quiet(ReadOnlySpan<float> x, int block)
    {
        var loud = new double[(x.Length + block - 1) / block];
        for (int j = 0; j < loud.Length; j++)
        {
            var part = x.Slice(j * block, Math.Min(block, x.Length - j * block));
            foreach (float v in part) loud[j] += v * v;
            loud[j] /= part.Length;
        }
        double least = loud.Order().ElementAt(loud.Length / 10) + 1e-10;
        return [.. loud.Select((_, j) =>
        {
            double most = 0;
            for (int k = Math.Max(0, j - 3); k <= Math.Min(loud.Length - 1, j + 3); k++) most = Math.Max(most, loud[k]);
            return Math.Min(1, 2 * least / (least + most));
        })];
    }

    /// <summary>Follows how strong one tone is, and takes just that away.</summary>
    static void Take(ReadOnlySpan<float> x, float[] result, double step, int rate)
    {
        int block = Math.Max(1, rate / 100), count = (x.Length + block - 1) / block, reach = 50;
        var (re, im) = (new double[count], new double[count]);
        // The hum shows best when nothing else is heard, so loud moments count less.
        var weight = Quiet(x, block);
        for (int j = 0; j < count; j++)
        {
            int end = Math.Min(x.Length, (j + 1) * block);
            for (int i = j * block; i < end; i++)
            {
                var (sin, cos) = Math.SinCos(step * i);
                (re[j], im[j]) = (re[j] + x[i] * cos, im[j] - x[i] * sin);
            }
        }
        double[] hann = [.. Enumerable.Range(-reach, 2 * reach + 1).Select(i => 0.5 + 0.5 * Math.Cos(Math.PI * i / (reach + 1)))];
        var (left, right, size) = (new double[count], new double[count], new double[count]);
        for (int j = 0; j < count; j++)
        {
            double r = 0, m = 0, all = 0;
            for (int k = Math.Max(0, j - reach); k <= Math.Min(count - 1, j + reach); k++)
            {
                double w = weight[k] * hann[k - j + reach];
                (r, m, all) = (r + w * re[k], m + w * im[k], all + w * (Math.Min(x.Length, (k + 1) * block) - k * block));
            }
            (left[j], right[j]) = (2 * r / all, 2 * m / all);
            size[j] = Math.Sqrt(left[j] * left[j] + right[j] * right[j]);
        }
        // Hum hardly changes. What goes far over the usual is something else at the same frequency.
        double most = 1.5 * size.Order().ElementAt(count / 2);
        for (int j = 0; j < count; j++)
            if (size[j] > most) (left[j], right[j]) = (left[j] * most / size[j], right[j] * most / size[j]);
        for (int i = 0; i < x.Length; i++)
        {
            double place = Math.Clamp((i - block / 2.0) / block, 0, count - 1);
            int j = Math.Min((int)place, Math.Max(0, count - 2)), next = Math.Min(j + 1, count - 1);
            double part = place - j;
            var (sin, cos) = Math.SinCos(step * i);
            result[i] -= (float)((left[j] + part * (left[next] - left[j])) * cos - (right[j] + part * (right[next] - right[j])) * sin);
        }
    }
}
