namespace DeviceMacro.Core;

/// <summary>How loud a sound is to the ear, in LUFS, as in the standard ITU-R BS.1770 that radio and music services use.</summary>
public static class Loudness
{
    /// <summary>What music services aim for.</summary>
    public const double Good = -14;

    /// <summary>Null when there is nothing to hear.</summary>
    public static double? Of(SoundData s)
    {
        // Two filters: the head makes high sounds louder, and the ear hears low ones less.
        var high = Filter(1681.974450955533, 0.7071752369554196, 3.999843853973347, s.Rate);
        var low = Filter(38.13547087602444, 0.5003270373238773, null, s.Rate);
        // Pieces of 0.4 s that start every 0.1 s.
        int step = Math.Max(1, s.Rate / 10), steps = Math.Max(1, s.Length / step), wide = Math.Min(4, steps);
        var power = new double[steps];
        foreach (var x in s.Channels)
        {
            double a1 = 0, a2 = 0, b1 = 0, b2 = 0;
            for (int i = 0; i < s.Length; i++)
            {
                double y = high.B0 * x[i] + a1;
                (a1, a2) = (high.B1 * x[i] - high.A1 * y + a2, high.B2 * x[i] - high.A2 * y);
                double z = low.B0 * y + b1;
                (b1, b2) = (low.B1 * y - low.A1 * z + b2, low.B2 * y - low.A2 * z);
                if (i / step is var k && k < steps) power[k] += z * z;
            }
        }
        // One channel is heard from both speakers.
        double scale = (s.Channels.Length == 1 ? 2.0 : 1) / (wide * Math.Min(step, s.Length));
        double[] pieces = [.. Enumerable.Range(0, steps - wide + 1).Select(i => power.AsSpan(i, wide).ToArray().Sum() * scale)];
        // Silence and quiet moments do not count, or a pause would make the rest too loud.
        double[] heard = [.. pieces.Where(p => Lufs(p) > -70)];
        if (heard.Length == 0) return null;
        double least = Lufs(heard.Average()) - 10;
        return Lufs(heard.Where(p => Lufs(p) > least).Average());
    }

    static double Lufs(double power) => -0.691 + 10 * Math.Log10(Math.Max(power, 1e-20));

    /// <param name="decibels">How much louder the sounds above the frequency get. Null takes away the ones below it.</param>
    static (double B0, double B1, double B2, double A1, double A2) Filter(double hz, double q, double? decibels, int rate)
    {
        double k = Math.Tan(Math.PI * Math.Min(hz, rate * 0.45) / rate), a0 = 1 + k / q + k * k, a1 = 2 * (k * k - 1) / a0, a2 = (1 - k / q + k * k) / a0;
        if (decibels is not { } db) return (1, -2, 1, a1, a2);
        double top = Math.Pow(10, db / 20), middle = Math.Pow(top, 0.4996667741545416);
        return ((top + middle * k / q + k * k) / a0, 2 * (k * k - top) / a0, (top - middle * k / q + k * k) / a0, a1, a2);
    }

    /// <summary>Sets a part to a good loudness. Its loudest moments are held back, so that it never breaks up.</summary>
    public static SoundData Level(SoundData s, int from, int to)
    {
        var part = SoundEdit.Keep(s, from, to);
        double gain = Good - (Of(part) ?? throw new InvalidOperationException("There is only silence here."));
        var made = SoundEdit.Boost(part, 0, part.Length, gain);
        // Holding back takes some of the loudness away again.
        if (Of(made) is { } now && Good - now > 0.3) made = SoundEdit.Boost(part, 0, part.Length, gain + Math.Min(6, Good - now));
        return SoundEdit.Replace(s, from, to, made);
    }
}
