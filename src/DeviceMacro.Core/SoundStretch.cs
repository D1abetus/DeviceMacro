using System.Numerics;

namespace DeviceMacro.Core;

/// <summary>Makes a sound slower or faster without changing how high it is.</summary>
public static class SoundStretch
{
    /// <summary>How many times longer or shorter a sound can be made at once.</summary>
    public const double Shortest = 0.25, Longest = 4;

    /// <summary>
    /// Pieces of the sound are laid over each other closer together or farther apart than they were. Each piece is taken from
    /// the place near its own time that goes on most like the piece before it, so that the waves meet.
    /// </summary>
    /// <param name="times">The new length compared to the old one: 2 is twice as long, so half the speed.</param>
    public static SoundData Stretch(SoundData s, double times)
    {
        if (times is < Shortest or > Longest) throw new ArgumentOutOfRangeException(nameof(times));
        int n = s.Length, made = Math.Max(1, (int)Math.Round(n * times));
        // A piece is about 45 ms with both halves, and the search covers a whole wave of a deep voice or a bass.
        int half = Math.Max(16, s.Rate / 44), reach = s.Rate * 12 / 1000, step = Math.Max(1, s.Rate / 6000);
        // Silence around the sound, so that no place is outside of it.
        int pad = (6 * half + 2 * reach) / step * step + step;
        float[][] x = [.. s.Channels.Select(c =>
        {
            var wide = new float[n + 2 * pad];
            c.CopyTo(wide, pad);
            return wide;
        })];
        float[] mix = x[0];
        if (x.Length > 1)
        {
            // Both channels are cut at the same places, or the sound would wander from side to side.
            mix = new float[x[0].Length];
            for (int i = 0; i < mix.Length; i++) mix[i] = (x[0][i] + x[1][i]) / 2;
        }
        // A rough search first, with fewer samples.
        var rough = new float[mix.Length / step];
        for (int i = 0; i < rough.Length; i++)
        {
            float sum = 0;
            for (int k = 0; k < step; k++) sum += mix[i * step + k];
            rough[i] = sum / step;
        }
        var rise = new float[half];
        for (int i = 0; i < half; i++) rise[i] = 0.5f - 0.5f * MathF.Cos(MathF.PI * i / half);
        float[][] y = [.. x.Select(_ => new float[made])];
        for (int at = 0, goes = pad; at < made; at += half)
        {
            int own = pad + (int)Math.Round((at + half) / times) - half, next = own;
            if (own != goes)
            {
                int near = Best(rough, goes / step, own / step, reach / step, half / step) * step + goes % step;
                next = Best(mix, goes, Math.Clamp(near, own - reach, own + reach), step, half);
            }
            for (int c = 0; c < x.Length; c++)
                for (int i = 0; i < half && at + i < made; i++) y[c][at + i] = x[c][goes + i] * (1 - rise[i]) + x[c][next + i] * rise[i];
            goes = next + half;
        }
        // It ends exactly as before, so that a stretched part goes on into the rest without a click.
        int end = Math.Min(s.Rate / 200, Math.Min(n, made));
        for (int c = 0; c < x.Length; c++)
            for (int i = 0; i < end; i++)
            {
                float part = (i + 1f) / end;
                y[c][made - end + i] = y[c][made - end + i] * (1 - part) + s.Channels[c][n - end + i] * part;
            }
        return s with { Channels = y };
    }

    /// <summary>The place around "middle" where the sound is most like it is at "like".</summary>
    static int Best(float[] x, int like, int middle, int reach, int length)
    {
        var wanted = x.AsSpan(like, length);
        double Score(int at, Span<float> wanted)
        {
            var here = x.AsSpan(at, length);
            return Times(wanted, here) / Math.Sqrt(Times(here, here) + 1e-6);
        }
        int best = middle;
        double top = Score(middle, wanted) + 1e-9;
        for (int at = middle - reach; at <= middle + reach; at++)
            if (Score(at, wanted) is var score && score > top) (best, top) = (at, score);
        return best;
    }

    static float Times(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var sum = Vector<float>.Zero;
        int i = 0;
        for (; i + Vector<float>.Count <= a.Length; i += Vector<float>.Count) sum += new Vector<float>(a[i..]) * new Vector<float>(b[i..]);
        float all = Vector.Sum(sum);
        for (; i < a.Length; i++) all += a[i] * b[i];
        return all;
    }
}
