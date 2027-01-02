namespace DeviceMacro.Core;

/// <summary>How loud each frequency is at each moment, for a picture where a hum or a whistle can be seen.</summary>
public static class Spectrogram
{
    /// <summary>The lowest and highest frequency of the picture. Each octave is equally high in it.</summary>
    public const double Lowest = 30;
    public static double Highest(int rate) => Math.Min(20000, rate / 2.0);

    /// <summary>Quieter than this is dark, and louder than the other is the brightest color.</summary>
    const double Dark = -95, Bright = -15;

    /// <summary>Where a frequency is, from 0 at the bottom to 1 at the top.</summary>
    public static double PlaceOf(double hz, int rate) => Math.Log(hz / Lowest) / Math.Log(Highest(rate) / Lowest);
    public static double FrequencyAt(double place, int rate) => Lowest * Math.Pow(Highest(rate) / Lowest, place);

    /// <summary>The brightness from 0 to 1 of each point, row by row from the top.</summary>
    /// <param name="first">The sample at the left edge, which can be before the start.</param>
    /// <param name="shown">How many samples the whole width is.</param>
    public static float[] Make(SoundData s, int channel, double first, double shown, int width, int height, CancellationToken stop = default)
    {
        var x = s.Channels[channel];
        int size = s.Rate >= 32000 ? 4096 : s.Rate >= 16000 ? 2048 : 1024, bins = size / 2 + 1;
        var window = Fft.Hann(size);
        var picture = new float[width * height];
        // The frequencies of each row, as places among those of the transform.
        var rows = Enumerable.Range(0, height + 1).Select(y => FrequencyAt(1 - (double)y / height, s.Rate) * size / s.Rate).ToArray();
        double each = shown / width, top = 20 * Math.Log10(size / 4.0);
        // Far out, one column is a long time. Some moments of it are enough to show what goes on in it.
        int looks = (int)Math.Clamp(Math.Ceiling(each / size), 1, 4);
        Parallel.For(0, width, new ParallelOptions { CancellationToken = stop }, () => (new Fft(size), new float[size], new double[bins], new double[bins]), (column, _, mine) =>
        {
            var (fft, piece, power, loudest) = mine;
            Array.Clear(loudest);
            for (int l = 0; l < looks; l++)
            {
                long middle = (long)(first + (column + (l + 0.5) / looks) * each), from = middle - size / 2;
                if (middle < 0 || middle >= x.Length) continue;
                for (int i = 0; i < size; i++) piece[i] = from + i >= 0 && from + i < x.Length ? x[from + i] : 0;
                fft.Power(piece, window, power);
                for (int k = 0; k < bins; k++) loudest[k] = Math.Max(loudest[k], power[k]);
            }
            double Decibels(int k) => 10 * Math.Log10(loudest[Math.Min(k, bins - 1)] + 1e-20) - top;
            for (int y = 0; y < height; y++)
            {
                double high = rows[y], low = rows[y + 1], db;
                int a = (int)Math.Ceiling(low), b = (int)Math.Floor(high);
                if (b >= a)
                {
                    db = double.NegativeInfinity;
                    for (int k = a; k <= b; k++) db = Math.Max(db, Decibels(k));
                }
                else
                {
                    double at = (low + high) / 2;
                    int k = (int)at;
                    db = Decibels(k) + (Decibels(k + 1) - Decibels(k)) * (at - k);
                }
                picture[y * width + column] = (float)Math.Clamp((db - Dark) / (Bright - Dark), 0, 1);
            }
            return mine;
        }, _ => { });
        return picture;
    }
}
