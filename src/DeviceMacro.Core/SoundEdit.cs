namespace DeviceMacro.Core;

/// <summary>A sound in memory. It is never changed: every edit makes a new one, so that undo only has to keep the old one.</summary>
/// <param name="Channels">One or two channels of the same length, with samples from -1 to 1.</param>
public sealed record SoundData(float[][] Channels, int Rate)
{
    /// <summary>What is loaded stays in memory, so there is a limit.</summary>
    public static int LongestMinutes(int channels) => 60 / channels;
    public static bool TooLong(long length, int channels, int rate) => length > 60L * LongestMinutes(channels) * rate;

    public int Length => Channels[0].Length;
    public double Seconds => (double)Length / Rate;
    public long Bytes => (long)Length * Channels.Length * sizeof(float);
}

/// <summary>A place on the volume line: how many times louder the sound is there.</summary>
public readonly record struct EnvelopePoint(int At, float Gain);

public enum NoiseStrength { Light, Normal, Strong }

/// <summary>The edits of the sound editor. Places are samples, and "to" is the first one after the part.</summary>
public static class SoundEdit
{
    /// <summary>Normalize leaves this much room, because MP3 files can come out a little louder.</summary>
    const double Top = 0.891; // -1 dB

    static SoundData Each(SoundData s, Func<float[], float[]> edit) => s with { Channels = [.. s.Channels.Select(edit)] };

    static SoundData Part(SoundData s, int from, int to, Action<Span<float>> edit) => Each(s, x =>
    {
        x = [.. x];
        edit(x.AsSpan(from, to - from));
        return x;
    });

    public static SoundData Keep(SoundData s, int from, int to) => Each(s, x => x[from..to]);
    public static SoundData Delete(SoundData s, int from, int to) => Each(s, x => [.. x.AsSpan(0, from), .. x.AsSpan(to)]);
    public static SoundData Silence(SoundData s, int from, int to) => Part(s, from, to, x => x.Clear());

    /// <summary>Puts a sound of the same rate in place of a part. The result has two channels when either of them does.</summary>
    public static SoundData Replace(SoundData s, int from, int to, SoundData with)
    {
        if (s.Rate != with.Rate) throw new ArgumentException("The sounds have different rates.");
        int channels = Math.Max(s.Channels.Length, with.Channels.Length);
        return s with
        {
            Channels = [.. Enumerable.Range(0, channels).Select(c =>
            {
                float[] x = s.Channels[c % s.Channels.Length], y = with.Channels[c % with.Channels.Length];
                return (float[])[.. x.AsSpan(0, from), .. y, .. x.AsSpan(to)];
            })]
        };
    }

    /// <summary>What is left when a sound of the same length is taken out of another.</summary>
    public static SoundData Minus(SoundData s, SoundData other) => s with { Channels = [.. s.Channels.Zip(other.Channels, (x, y) =>
    {
        var left = new float[x.Length];
        for (int i = 0; i < left.Length; i++) left[i] = x[i] - y[i];
        return left;
    })] };

    /// <summary>Cuts the end or adds silence to it. Changing the rate of a sound can leave it some samples off.</summary>
    public static SoundData WithLength(SoundData s, int length) => s.Length == length ? s : Each(s, x =>
    {
        Array.Resize(ref x, length);
        return x;
    });

    /// <summary>The loudest sample of a part.</summary>
    public static float Peak(SoundData s, int from, int to)
    {
        float top = 0;
        foreach (var x in s.Channels)
            foreach (float v in x.AsSpan(from, to - from)) top = Math.Max(top, Math.Abs(v));
        return top;
    }

    static SoundData Times(SoundData s, int from, int to, float gain) => Part(s, from, to, x => { foreach (ref float v in x) v *= gain; });

    public static SoundData Volume(SoundData s, int from, int to, double decibels) => Times(s, from, to, (float)Math.Pow(10, decibels / 20));

    /// <summary>The loudest that a point can be, which is about +6 dB.</summary>
    public const float MostGain = 2;

    /// <summary>The volume at a place. It goes straight from one point to the next, and stays the same outside them.</summary>
    /// <param name="points">In order of place.</param>
    public static float GainAt(IReadOnlyList<EnvelopePoint> points, double at)
    {
        if (points.Count == 0) return 1;
        if (at <= points[0].At) return points[0].Gain;
        // The first point after the place.
        int low = 0, high = points.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (points[middle].At > at) high = middle;
            else low = middle + 1;
        }
        if (low == points.Count) return points[^1].Gain;
        var (a, b) = (points[low - 1], points[low]);
        return (float)(a.Gain + (b.Gain - a.Gain) * (at - a.At) / (b.At - a.At));
    }

    /// <summary>Changes the volume over time.</summary>
    public static SoundData Envelope(SoundData s, IReadOnlyList<EnvelopePoint> points) => points.Count == 0 ? s : Part(s, 0, s.Length, x =>
    {
        for (int i = 0; i <= points.Count; i++)
        {
            int from = i == 0 ? 0 : points[i - 1].At, to = i == points.Count ? x.Length : points[i].At;
            float a = points[Math.Max(0, i - 1)].Gain, b = points[Math.Min(points.Count - 1, i)].Gain;
            for (int k = from; k < Math.Min(to, x.Length); k++) x[k] *= a + (b - a) * ((float)(k - from) / (to - from));
        }
    });

    /// <summary>Makes the part louder, but turns the moments down that would go over the top.</summary>
    public static SoundData Boost(SoundData s, int from, int to, double decibels)
    {
        float gain = (float)Math.Pow(10, decibels / 20);
        int n = to - from, near = Math.Max(1, s.Rate / 200);
        // Both channels are turned down together, or the sound would jump from side to side.
        var hold = new float[n];
        for (int i = 0; i < n; i++)
        {
            float top = 0;
            foreach (var x in s.Channels) top = Math.Max(top, Math.Abs(x[from + i]));
            hold[i] = top * gain > Top ? (float)Top / (top * gain) : 1;
        }
        // The lowest within 5 ms to both sides, so that it is already turned down when the loud moment comes.
        var low = new float[n];
        var line = new int[n];
        for (int i = 0, first = 0, last = 0, next = 0; i < n; i++)
        {
            for (; next < n && next <= i + near; next++)
            {
                while (last > first && hold[line[last - 1]] >= hold[next]) last--;
                line[last++] = next;
            }
            while (line[first] < i - near) first++;
            low[i] = hold[line[first]];
        }
        // It comes back slowly, in about a tenth of a second.
        float back = 1 - MathF.Exp(-1f / (0.08f * s.Rate)), now = 1;
        for (int i = 0; i < n; i++) low[i] = now = Math.Min(low[i], now + (1 - now) * back);
        // The average over 5 ms takes the corners away, and is never more than what each moment allows.
        int half = near / 2;
        double sum = 0;
        for (int i = 0; i < Math.Min(half, n); i++) sum += low[i];
        for (int i = 0; i < n; i++)
        {
            if (i + half < n) sum += low[i + half];
            if (i - half - 1 >= 0) sum -= low[i - half - 1];
            hold[i] = (float)(sum / (Math.Min(n - 1, i + half) - Math.Max(0, i - half) + 1));
        }
        return Part(s, from, to, x => { for (int i = 0; i < x.Length; i++) x[i] *= gain * hold[i]; });
    }

    /// <summary>Makes the part as loud as it can be without breaking up.</summary>
    public static SoundData Normalize(SoundData s, int from, int to)
    {
        float peak = Peak(s, from, to);
        if (peak < 1e-5) throw new InvalidOperationException("There is only silence here.");
        return Times(s, from, to, (float)(Top / peak));
    }

    public static SoundData Fade(SoundData s, int from, int to, bool fadeIn) => Part(s, from, to, x =>
    {
        for (int i = 0; i < x.Length; i++) x[i] *= (float)(fadeIn ? i : x.Length - 1 - i) / Math.Max(1, x.Length - 1);
    });

    /// <summary>
    /// Takes away steady noise such as a fan, hum or hiss. The noise is measured from a part where nothing else is heard,
    /// and each frequency is turned down while it is not clearly louder than that.
    /// </summary>
    /// <param name="noise">Where only the noise is heard. Null finds the quietest moments by itself.</param>
    /// <param name="search">Where they are looked for. Null is the part itself.</param>
    public static SoundData ReduceNoise(SoundData s, int from, int to, (int From, int To)? noise, NoiseStrength strength, (int From, int To)? search = null)
    {
        int size = s.Rate >= 32000 ? 2048 : s.Rate >= 16000 ? 1024 : 512, hop = size / 2, bins = hop + 1;
        // Used before and after the transform, so the halves that overlap add up to exactly one.
        double[] window = [.. Enumerable.Range(0, size).Select(i => Math.Sin(Math.PI * i / size))];
        var (limit, least) = strength switch { NoiseStrength.Light => (2.0, 0.25), NoiseStrength.Strong => (6.0, 0.03), _ => (3.5, 0.1) };
        return Each(s, x =>
        {
            var fft = new Fft(size);
            var steady = NoiseOf(x, fft, window, noise ?? search ?? (from, to), noise == null);
            var result = (float[])[.. x];
            if (steady == null) return result;
            // A little is read from around the part, so that its ends are treated like the rest.
            double[] power = new double[bins], gain = new double[bins], piece = new double[size], sum = new double[size];
            var frame = new float[size];
            Array.Fill(gain, 1);
            for (long start = (long)from - size; start < to; start += hop)
            {
                for (int i = 0; i < size; i++) frame[i] = start + i >= 0 && start + i < x.Length ? x[start + i] : 0;
                fft.Power(frame, window, power);
                for (int k = 0; k < bins; k++)
                {
                    int a = Math.Max(0, k - 1), b = Math.Min(bins - 1, k + 1);
                    double now = 0, usual = 0;
                    for (int j = a; j <= b; j++) (now, usual) = (now + power[j], usual + steady[j]);
                    double open = now <= 0 ? least : Math.Clamp(1 - limit * usual / now, 0, 1);
                    // It closes slowly, or what is left of the noise would twitter.
                    gain[k] = Math.Max(Math.Max(least, Math.Sqrt(open)), gain[k] * 0.6);
                }
                fft.Filtered(gain, piece);
                for (int i = 0; i < size; i++) sum[i] += piece[i] * window[i];
                for (int i = 0; i < hop; i++)
                    if (start + i >= from && start + i < to) result[start + i] = (float)sum[i];
                Array.Copy(sum, hop, sum, 0, hop);
                Array.Clear(sum, hop, hop);
            }
            return result;
        });
    }

    /// <summary>The usual power of the noise at each frequency. Null when the channel is silent.</summary>
    static double[]? NoiseOf(float[] x, Fft fft, double[] window, (int From, int To) part, bool find)
    {
        int size = window.Length, bins = size / 2 + 1;
        var power = new double[bins];
        var frames = new List<(int At, double Loud)>();
        // Every fourth of a frame in a short sample, and at most some thousands of them in a long sound.
        int step = Math.Max(size / 4, (part.To - part.From) / 20_000);
        for (int at = part.From; at + size <= part.To; at += step)
        {
            double loud = 0;
            foreach (float v in x.AsSpan(at, size)) loud += v * v;
            // Complete silence, such as between two sounds of a program, tells nothing about the noise.
            if (loud / size > 1e-10) frames.Add((at, loud));
        }
        if (frames.Count == 0)
        {
            if (part.To - part.From < size) throw new InvalidOperationException("The part is too short to tell what is noise.");
            return null;
        }
        if (find)
        {
            frames.Sort((a, b) => a.Loud.CompareTo(b.Loud));
            var quiet = frames.Take(Math.Max(4, frames.Count / 10)).ToList();
            // Something that is equally loud all the time could just as well be music.
            if (quiet.Average(f => f.Loud) * 4 > frames[(int)(frames.Count * 0.95)].Loud)
                throw new InvalidOperationException("No quiet moment was found. Select a spot where only the noise is heard, and press Use as noise sample.");
            frames = quiet;
        }
        var sum = new double[bins];
        foreach (var (at, _) in frames)
        {
            fft.Power(x.AsSpan(at, size), window, power);
            for (int k = 0; k < bins; k++) sum[k] += power[k] / frames.Count;
        }
        return sum;
    }
}

/// <summary>The lowest and highest sample and the average loudness of each short piece, so that a long sound can be drawn at once.</summary>
public sealed class SoundPeaks
{
    public const int Piece = 256;
    readonly SoundData _sound;
    readonly (float Low, float High, float Power)[][] _pieces;
    public float Loudest { get; }

    public SoundPeaks(SoundData sound)
    {
        _sound = sound;
        _pieces = [.. sound.Channels.Select(x => Enumerable.Range(0, (x.Length + Piece - 1) / Piece).Select(i => Look(x.AsSpan(i * Piece, Math.Min(Piece, x.Length - i * Piece)))).ToArray())];
        Loudest = _pieces.SelectMany(p => p).Select(p => Math.Max(-p.Low, p.High)).DefaultIfEmpty().Max();
    }

    static (float, float, float) Look(ReadOnlySpan<float> x)
    {
        float low = float.MaxValue, high = float.MinValue, power = 0;
        foreach (float v in x) (low, high, power) = (Math.Min(low, v), Math.Max(high, v), power + v * v);
        return (low, high, power / Math.Max(1, x.Length));
    }

    public (float Low, float High) Between(int channel, int from, int to) => Look(channel, from, to) is var (low, high, _) ? (low, high) : default;

    /// <summary>The same with the average loudness, which tells better than the peaks how loud it sounds.</summary>
    public (float Low, float High, float Average) Look(int channel, int from, int to)
    {
        var x = _sound.Channels[channel];
        from = Math.Clamp(from, 0, x.Length - 1);
        to = Math.Clamp(to, from + 1, x.Length);
        float low = float.MaxValue, high = float.MinValue, power = 0;
        if (to - from < 2 * Piece) (low, high, power) = Look(x.AsSpan(from, to - from));
        else
        {
            var pieces = _pieces[channel].AsSpan(from / Piece, (to - 1) / Piece - from / Piece + 1);
            foreach (var p in pieces) (low, high, power) = (Math.Min(low, p.Low), Math.Max(high, p.High), power + p.Power);
            power /= pieces.Length;
        }
        return (low, high, MathF.Sqrt(power));
    }
}
