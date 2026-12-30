namespace DeviceMacro.Core;

/// <summary>Makes low, middle and high sounds louder or quieter apart from each other.</summary>
public static class Equalizer
{
    /// <summary>The middle of each band. The first takes in everything below it and the last everything above.</summary>
    public static readonly (string Name, double Hz)[] Bands = [("Bass", 100), ("Low mid", 300), ("Mid", 1000), ("High mid", 3500), ("Treble", 9000)];
    public const double Most = 15;

    public static readonly (string Name, double[] Decibels)[] Presets =
    [
        ("Bass boost", [8, 2, 0, 0, 0]), ("Strong bass boost", [13, 4, 0, 0, 0]), ("Less bass", [-10, -3, 0, 0, 0]),
        ("Clear voice", [-8, -2, 1, 4, 2]), ("More treble", [0, 0, 0, 3, 7]), ("Flat", [0, 0, 0, 0, 0])
    ];

    /// <param name="decibels">One number for each band.</param>
    public static SoundData Apply(SoundData s, int from, int to, IReadOnlyList<double> decibels)
    {
        // A filter needs a moment before it sounds right, so it starts a little before the part.
        int start = Math.Max(0, from - s.Rate / 5), soft = Math.Min(s.Rate / 200, (to - from) / 2);
        var done = s with
        {
            Channels = [.. s.Channels.Select(old =>
            {
                double[] y = [.. old.AsSpan(start, to - start).ToArray().Select(v => (double)v)];
                for (int b = 0; b < Bands.Length; b++)
                    // Above half the rate there is no sound.
                    if (decibels[b] != 0 && Bands[b].Hz < s.Rate * 0.45) Filter(y, s.Rate, b, decibels[b]);
                float[] x = [.. old];
                for (int i = from; i < to; i++)
                {
                    // Goes over smoothly where the part meets the rest.
                    double mix = Math.Min(from > 0 ? (i - from + 1.0) / (soft + 1) : 1, to < x.Length ? (to - i) / (soft + 1.0) : 1);
                    x[i] = (float)(old[i] + (y[i - start] - old[i]) * Math.Min(1, mix));
                }
                return x;
            })]
        };
        // More bass is easily more than fits, and is held back like in a volume boost. What fits is not changed.
        return SoundEdit.Peak(done, from, to) > 1 ? SoundEdit.Boost(done, from, to, 0) : done;
    }

    /// <summary>The usual filters of the Audio EQ Cookbook: shelves at both ends and bells between them.</summary>
    static void Filter(double[] x, int rate, int band, double decibels)
    {
        double a = Math.Pow(10, decibels / 40), w = 2 * Math.PI * Bands[band].Hz / rate, cos = Math.Cos(w), sin = Math.Sin(w);
        double b0, b1, b2, a0, a1, a2;
        if (band == 0 || band == Bands.Length - 1)
        {
            double root = Math.Sqrt(a) * sin * Math.Sqrt(2), sign = band == 0 ? 1 : -1;
            b0 = a * (a + 1 - sign * (a - 1) * cos + root);
            b1 = sign * 2 * a * (a - 1 - sign * (a + 1) * cos);
            b2 = a * (a + 1 - sign * (a - 1) * cos - root);
            a0 = a + 1 + sign * (a - 1) * cos + root;
            a1 = -sign * 2 * (a - 1 + sign * (a + 1) * cos);
            a2 = a + 1 + sign * (a - 1) * cos - root;
        }
        else
        {
            double wide = sin / (2 * 0.8);
            (b0, b1, b2, a0, a1, a2) = (1 + wide * a, -2 * cos, 1 - wide * a, 1 + wide / a, -2 * cos, 1 - wide / a);
        }
        double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
        for (int i = 0; i < x.Length; i++)
        {
            double y = (b0 * x[i] + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2) / a0;
            (x2, x1, y2, y1) = (x1, x[i], y1, y);
            x[i] = y;
        }
    }
}
