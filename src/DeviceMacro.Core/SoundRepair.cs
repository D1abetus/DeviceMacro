namespace DeviceMacro.Core;

/// <summary>
/// Takes clicks, pops and crackle away. A sound can be guessed quite well from what is just before each sample. A click is where the
/// guess goes wrong all at once, and it is replaced by what the sound around it leads to.
/// </summary>
public static class SoundRepair
{
    /// <summary>A part that is this short is taken as the fault itself.</summary>
    public const double ShortestSearch = 0.02;
    const int Order = 32, Block = 4096, Rounds = 5;
    /// <summary>How much worse than usual a guess must be, compared with its surroundings.</summary>
    const double Usual = 12, Near = 5;

    /// <returns>The sound, and how many faults were repaired in it.</returns>
    public static (SoundData Sound, int Count) Repair(SoundData s, int from, int to)
    {
        int count = 0;
        var channels = s.Channels.Select(old =>
        {
            float[] x = [.. old];
            if (to - from <= ShortestSearch * s.Rate)
            {
                Fill(x, from, to);
                count = 1;
                return x;
            }
            // Crackle is many small clicks. They hide each other, so more of them are found when some are gone. The bigger clicks come last.
            int found = 0;
            bool crackle = Find(x, from, to, s.Rate, false).Count > 10.0 * (to - from) / s.Rate;
            for (int round = crackle ? 0 : Rounds; round <= Rounds; round++)
            {
                var faults = Find(x, from, to, s.Rate, round < Rounds);
                foreach (var (a, b) in faults) Fill(x, a, b);
                found += faults.Count;
                if (faults.Count == 0 && round < Rounds) round = Rounds - 1;
            }
            count = Math.Max(count, found);
            return x;
        }).ToArray();
        return (s with { Channels = channels }, count);
    }

    static List<(int From, int To)> Find(float[] x, int from, int to, int rate, bool small)
    {
        var error = new double[to - from];
        for (int start = from; start < to; start += Block)
        {
            int end = Math.Min(start + Block, to), a = Math.Max(0, Math.Min(start, end - Block) - Order), b = Math.Min(x.Length, Math.Max(end, a + Block));
            var guess = Learn(x.AsSpan(a, b - a), Order);
            for (int i = Math.Max(start, Order); i < end; i++)
            {
                double e = 0;
                for (int k = 0; k <= Order; k++) e += guess[k] * x[i - k];
                error[i - from] = Math.Abs(e);
            }
        }
        var faults = new List<(int From, int To)>();
        int around = rate / 40, apart = rate / (small ? 3000 : 500), longest = rate / (small ? 1000 : 200);
        // The usual error is looked at again for each short piece, because a sound gets louder and quieter.
        for (int piece = 0; piece < error.Length; piece += around)
        {
            int a = Math.Max(0, piece - around), b = Math.Min(error.Length, piece + 2 * around);
            double[] sorted = [.. error.AsSpan(a, b - a)];
            Array.Sort(sorted);
            // Voices have a small jump in every wave, which must not be taken for a click. They come again and again, so they show here.
            double limit = Math.Max(Math.Max(Usual * sorted[sorted.Length / 2], Near * sorted[(int)(sorted.Length * 0.97)]), 0.002);
            for (int i = piece; i < Math.Min(piece + around, error.Length); i++)
            {
                if (error[i] <= limit || faults.Count > 0 && from + i < faults[^1].To) continue;
                // The whole fault is wider than its worst sample.
                int first = i, last = i;
                for (int k = i - 1; k >= Math.Max(0, first - apart / 4); k--) if (error[k] > limit / 4) first = k;
                for (int k = i + 1; k <= Math.Min(error.Length - 1, last + apart); k++) if (error[k] > limit / 4) last = k;
                if (faults.Count > 0 && from + first <= faults[^1].To) faults[^1] = (faults[^1].From, from + last + 1);
                else faults.Add((from + first, from + last + 1));
            }
        }
        // The guess is wrong for a while after a click too, so the end is not taken further. What is longer than 5 ms is not a click.
        return [.. faults.Where(f => f.To - f.From <= longest).Select(f => (Math.Max(from, f.From - 3), Math.Min(to, f.To + 3)))];
    }

    /// <summary>Works out how each sample follows from the ones before it. The first number is 1, and the rest are taken away.</summary>
    static double[] Learn(ReadOnlySpan<float> x, int order)
    {
        var like = new double[order + 1];
        for (int k = 0; k <= order; k++)
            for (int i = k; i < x.Length; i++) like[k] += Shade(i, x.Length) * x[i] * Shade(i - k, x.Length) * x[i - k];
        like[0] = like[0] * (1 + 1e-7) + 1e-9;
        double[] a = new double[order + 1], old = new double[order + 1];
        a[0] = 1;
        double error = like[0];
        for (int m = 1; m <= order; m++)
        {
            double sum = 0;
            for (int i = 0; i < m; i++) sum += a[i] * like[m - i];
            double turn = -sum / error;
            a.CopyTo(old, 0);
            for (int i = 1; i <= m; i++) a[i] = old[i] + turn * old[m - i];
            error *= 1 - turn * turn;
        }
        return a;
    }

    /// <summary>Quiet ends, so that where the piece is cut does not count as part of the sound.</summary>
    static double Shade(int i, int n) => 0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / n);

    /// <summary>Puts into a gap what fits the sound on both sides best.</summary>
    static void Fill(float[] x, int from, int to)
    {
        int n = to - from, a = Math.Max(0, from - Block / 2), b = Math.Min(x.Length, to + Block / 2);
        float before = from > 0 ? x[from - 1] : 0, after = to < x.Length ? x[to] : 0;
        for (int i = 0; i < n; i++) x[from + i] = before + (after - before) * (i + 1) / (n + 1);
        int order = Math.Min(Math.Clamp(3 * n, Order, 200), (b - a) / 4);
        // A sound can be louder than the top until it is saved.
        double top = 1;
        for (int i = a; i < b; i++) top = Math.Max(top, Math.Abs(x[i]));
        if (order < 1) return;
        // The second time the filled gap no longer disturbs what is learned.
        for (int round = 0; round < 2; round++)
        {
            var guess = Learn(x.AsSpan(a, b - a), order);
            var pull = new double[order + 1];
            for (int k = 0; k <= order; k++)
                for (int i = 0; i + k <= order; i++) pull[k] += guess[i] * guess[i + k];
            // Least squares: a matrix with numbers only near its diagonal, solved by Cholesky's way.
            var lower = new double[n, order + 1];
            var y = new double[n];
            for (int i = 0; i < n; i++)
            {
                for (int k = 1; k <= order; k++)
                {
                    int left = from + i - k, right = from + i + k;
                    if (left < from && left >= 0) y[i] -= pull[k] * x[left];
                    if (right >= to && right < x.Length) y[i] -= pull[k] * x[right];
                }
                for (int j = Math.Max(0, i - order); j <= i; j++)
                {
                    double v = pull[i - j];
                    for (int k = Math.Max(0, i - order); k < j; k++) v -= lower[i, i - k] * lower[j, j - k];
                    lower[i, i - j] = i == j ? Math.Sqrt(Math.Max(v, 1e-12)) : v / lower[j, 0];
                }
                for (int j = Math.Max(0, i - order); j < i; j++) y[i] -= lower[i, i - j] * y[j];
                y[i] /= lower[i, 0];
            }
            for (int i = n - 1; i >= 0; i--)
            {
                for (int j = i + 1; j <= Math.Min(n - 1, i + order); j++) y[i] -= lower[j, j - i] * y[j];
                y[i] /= lower[i, 0];
            }
            for (int i = 0; i < n; i++) x[from + i] = (float)Math.Clamp(y[i], -top, top);
        }
    }
}
