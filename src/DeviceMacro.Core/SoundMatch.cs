using System.Numerics.Tensors;

namespace DeviceMacro.Core;

// The detection comes from SoundClicker by remon2208 (MIT, see THIRD-PARTY.txt), by way of SoundMacro.

/// <summary>Turns sound into a picture of 64 frequency bands for every 10 ms.</summary>
public sealed class SoundFeatures
{
    public const int Rate = 48000, Hop = 480, Bands = 64;
    const int Window = 2048;
    const double Lowest = 60, Highest = 16000;
    public const float Floor = -100;

    static readonly double[] Hann = Fft.Hann(Window);
    static readonly double Scale = 2 / Hann.Sum();
    static readonly (int First, double[] Weights)[] Filters = MelFilters();

    readonly Fft _fft = new(Window);
    readonly double[] _power = new double[Window / 2 + 1];
    readonly List<float> _waiting = [.. new float[Window - Hop]];

    static (int, double[])[] MelFilters()
    {
        static double ToMel(double f) => 2595 * Math.Log10(1 + f / 700);
        static double ToHz(double m) => 700 * (Math.Pow(10, m / 2595) - 1);
        double low = ToMel(Lowest), step = (ToMel(Highest) - low) / (Bands + 1);
        var at = Enumerable.Range(0, Bands + 2).Select(i => ToHz(low + i * step)).ToArray();
        return [.. Enumerable.Range(0, Bands).Select(b =>
        {
            var w = Enumerable.Range(0, Window / 2 + 1).Select(k => k * (double)Rate / Window)
                .Select(f => Math.Max(0, Math.Min((f - at[b]) / (at[b + 1] - at[b]), (at[b + 2] - f) / (at[b + 2] - at[b + 1])))).ToArray();
            // The lowest bands are narrower than one step of the transform.
            if (w.Sum() == 0) w[(int)Math.Round(at[b + 1] * Window / Rate)] = 1;
            int first = Array.FindIndex(w, x => x > 0), last = Array.FindLastIndex(w, x => x > 0);
            return (first, w[first..(last + 1)]);
        })];
    }

    /// <summary>Takes more sound and returns the frames that are complete now.</summary>
    public List<float[]> Push(ReadOnlySpan<float> samples)
    {
        _waiting.AddRange(samples);
        var frames = new List<float[]>();
        var all = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_waiting);
        int at = 0;
        for (; at + Window <= all.Length; at += Hop)
        {
            _fft.Power(all.Slice(at, Window), Hann, _power);
            var frame = new float[Bands];
            for (int b = 0; b < Bands; b++)
            {
                var (first, w) = Filters[b];
                double sum = TensorPrimitives.Dot<double>(w, _power.AsSpan(first, w.Length)) * Scale * Scale;
                frame[b] = (float)Math.Max(Floor, 10 * Math.Log10(sum + 1e-12));
            }
            frames.Add(frame);
        }
        _waiting.RemoveRange(0, at);
        return frames;
    }
}

/// <summary>The start of a recording, ready to be compared with what is heard.</summary>
public sealed class SoundTemplate
{
    /// <summary>Only the top 60 dB matter.</summary>
    const float Range = 60;
    /// <summary>The main energy is within 20 dB of the loudest. The rest counts a little, so that music behind the sound hurts less.</summary>
    const float Main = 20, Rest = 0.03f;

    readonly float[] _weights, _pattern;
    [ThreadStatic] static float[]? _shape, _squares;

    public int Frames { get; }

    SoundTemplate(int frames, float[] weights, float[] pattern) => (Frames, _weights, _pattern) = (frames, weights, pattern);

    /// <summary>Takes the loudest event of a recording, at most so many seconds of it.</summary>
    public static SoundTemplate From(ReadOnlySpan<float> recording, double seconds)
    {
        var x = SoundClips.Trim(recording, seconds);
        var frames = new SoundFeatures().Push([.. x, .. new float[2048]]);
        int n = Math.Min(frames.Count, Math.Max(5, (int)Math.Ceiling(x.Length / (double)SoundFeatures.Hop)));
        float[] all = [.. frames.Take(n).SelectMany(f => f)];
        float top = TensorPrimitives.Max<float>(all);
        const string silent = "The recording is almost silent. Record it again.";
        if (top < -80) throw new InvalidDataException(silent);
        var w = new float[all.Length];
        for (int i = 0; i < w.Length; i++) w[i] = (all[i] >= top - Main ? 1 : 0) + Rest;
        TensorPrimitives.Divide(w, TensorPrimitives.Sum<float>(w), w);
        var shape = new float[all.Length];
        Shape(all, top, shape);
        TensorPrimitives.Subtract(shape, TensorPrimitives.Dot<float>(w, shape), shape);
        double size = 0;
        for (int i = 0; i < w.Length; i++) size += w[i] * shape[i] * shape[i];
        if (size < 1e-12) throw new InvalidDataException(silent);
        var pattern = new float[w.Length];
        for (int i = 0; i < w.Length; i++) pattern[i] = (float)(w[i] * shape[i] / Math.Sqrt(size));
        return new(n, w, pattern);
    }

    /// <summary>Lifts what is too quiet to matter, and blurs neighboring bands a little.</summary>
    static void Shape(ReadOnlySpan<float> window, float top, Span<float> to)
    {
        float low = top - Range;
        for (int start = 0; start < window.Length; start += SoundFeatures.Bands)
        {
            var row = window.Slice(start, SoundFeatures.Bands);
            var result = to.Slice(start, SoundFeatures.Bands);
            float before = Math.Max(row[0], low), now = before;
            for (int b = 0; b < row.Length; b++)
            {
                float next = b + 1 < row.Length ? Math.Max(row[b + 1], low) : now;
                result[b] = b == 0 || b == row.Length - 1 ? now : 0.25f * before + 0.5f * now + 0.25f * next;
                (before, now) = (now, next);
            }
        }
    }

    /// <summary>How well the newest frames match, up to 1.</summary>
    public double Score(ReadOnlySpan<float> window)
    {
        if (_shape == null || _shape.Length < window.Length) (_shape, _squares) = (new float[window.Length], new float[window.Length]);
        var x = _shape.AsSpan(0, window.Length);
        var squares = _squares.AsSpan(0, window.Length);
        Shape(window, TensorPrimitives.Max(window), x);
        double mean = TensorPrimitives.Dot<float>(_weights, x);
        TensorPrimitives.Subtract(x, (float)mean, x);
        TensorPrimitives.Multiply(x, x, squares);
        double spread = TensorPrimitives.Dot<float>(_weights, squares);
        return spread < 1e-6 ? 0 : TensorPrimitives.Dot<float>(_pattern, x) / Math.Sqrt(spread);
    }
}

public static class SoundClips
{
    public const double LongestSaved = 3;
    const int Rate = SoundFeatures.Rate;

    /// <summary>Finds the loudest event and cuts away the quiet parts around it.</summary>
    public static float[] Trim(ReadOnlySpan<float> x, double seconds)
    {
        const int hop = 240, longestGap = 30; // 5 ms, 0.15 s
        const double within = 30;
        int n = x.Length / hop;
        if (n == 0) return x.ToArray();
        var db = new double[n];
        for (int i = 0; i < n; i++) db[i] = 10 * Math.Log10(TensorPrimitives.SumOfSquares(x.Slice(i * hop, hop)) / hop + 1e-12);
        int peak = Array.IndexOf(db, db.Max());
        int Edge(int by, int last)
        {
            int edge = peak;
            for (int i = peak, gap = 0; i != last && gap <= longestGap;)
            {
                i += by;
                if (db[i] >= db[peak] - within) (edge, gap) = (i, 0);
                else gap++;
            }
            return edge;
        }
        int start = Math.Max(0, Edge(-1, 0) * hop - hop * 2), end = Math.Min(x.Length, (Edge(1, n - 1) + 1) * hop + hop * 2);
        return x[start..Math.Min(end, start + (int)(seconds * Rate))].ToArray();
    }
}

/// <summary>Compares the newest sound with every template. Several templates can be of the same sound, and then the best of them counts.</summary>
public sealed class SoundMatcher
{
    /// <summary>Quieter than this never counts as a sound.</summary>
    const float Quietest = -65;

    readonly IReadOnlyList<SoundTemplate> _templates;
    readonly float[] _heard;
    readonly int _longest;
    readonly IReadOnlyList<int>? _owners;
    readonly long[] _lastHit;
    int _filled;

    /// <summary>Frames of 10 ms since the start.</summary>
    public long Frame { get; private set; }

    /// <param name="owners">The number of the sound that each template is of, from 0 up. Null is one template for each sound.</param>
    public SoundMatcher(IReadOnlyList<SoundTemplate> templates, IReadOnlyList<int>? owners = null)
    {
        (_templates, _owners) = (templates, owners);
        _longest = templates.Count == 0 ? 1 : templates.Max(t => t.Frames);
        // Twice as long as needed, so that the frames only have to be moved now and then.
        _heard = new float[2 * _longest * SoundFeatures.Bands];
        _lastHit = new long[owners == null ? templates.Count : owners.Count == 0 ? 0 : owners.Max() + 1];
        Array.Fill(_lastHit, long.MinValue / 2);
    }

    /// <summary>Scores one frame. Returns the sound that was heard, or -1.</summary>
    /// <param name="limits">For each sound its threshold, or null when it is off, and its cooldown in seconds.</param>
    public int Push(float[] frame, Func<int, (double? Threshold, double Cooldown)> limits, float[] scores)
    {
        const int bands = SoundFeatures.Bands;
        if (_filled == 2 * _longest)
        {
            Array.Copy(_heard, _longest * bands, _heard, 0, _longest * bands);
            _filled = _longest;
        }
        frame.CopyTo(_heard, _filled++ * bands);
        Frame++;
        Array.Clear(scores);
        for (int i = 0; i < _templates.Count; i++)
        {
            var t = _templates[i];
            if (Frame < t.Frames) continue;
            var window = _heard.AsSpan((_filled - t.Frames) * bands, t.Frames * bands);
            int sound = _owners?[i] ?? i;
            if (TensorPrimitives.Max<float>(window) >= Quietest) scores[sound] = Math.Max(scores[sound], (float)t.Score(window));
        }
        int best = -1;
        double by = 0;
        for (int i = 0; i < _lastHit.Length; i++)
        {
            double score = scores[i];
            var (threshold, cooldown) = limits(i);
            // Of several sounds at once, the one furthest above its own threshold wins.
            if (threshold is { } least && score >= least && Frame - _lastHit[i] >= cooldown * SoundFeatures.Rate / SoundFeatures.Hop && (best < 0 || score - least > by)) (best, by) = (i, score - least);
        }
        if (best >= 0) _lastHit[best] = Frame;
        return best;
    }

    /// <summary>
    /// How well the templates of one sound match, frame by frame, when a recording plays between silences. The recording starts at frame Lead.
    /// </summary>
    public static (float[] Scores, int Lead) Track(IReadOnlyList<SoundTemplate> templates, float[] recording)
    {
        int lead = templates.Max(t => t.Frames) + 10;
        var frames = new SoundFeatures().Push([.. new float[lead * SoundFeatures.Hop], .. recording, .. new float[SoundFeatures.Rate / 2]]);
        var matcher = new SoundMatcher(templates, [.. templates.Select(_ => 0)]);
        var one = new float[1];
        return ([.. frames.Select(f => { matcher.Push(f, _ => (null, 0), one); return one[0]; })], lead);
    }
}
