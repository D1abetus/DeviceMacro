namespace DeviceMacro.Core;

/// <summary>Changes how a voice sounds. Only the part is changed, and it stays as loud as it was.</summary>
public static class VoiceEffects
{
    static SoundData Each(SoundData s, Func<float[], float[]> edit) => s with { Channels = [.. s.Channels.Select(edit)] };

    public static SoundData Backwards(SoundData s, int from, int to) => Each(s, x =>
    {
        x = [.. x];
        Array.Reverse(x, from, to - from);
        return x;
    });

    /// <summary>Every sound of the voice gets the same tone.</summary>
    /// <param name="hz">How high the tone is.</param>
    public static SoundData Robot(SoundData s, int from, int to, double hz) => Each(s, x =>
    {
        int size = s.Rate >= 32000 ? 1024 : s.Rate >= 16000 ? 512 : 256;
        // One beat of the tone comes from each piece, so their distance makes the tone.
        double step = s.Rate / hz;
        var window = Fft.Hann(size);
        var fft = new Fft(size);
        float[] piece = new float[size], made = [.. x];
        double[] power = new double[size / 2 + 1], beat = new double[size];
        var sum = new double[to - from];
        for (double middle = from; middle < to + size / 2; middle += step)
        {
            int start = (int)middle - size / 2;
            for (int i = 0; i < size; i++) piece[i] = start + i >= from && start + i < to ? x[start + i] : 0;
            fft.Power(piece, window, power);
            fft.Flat(beat);
            for (int i = Math.Max(0, from - start); i < size && start + i < to; i++) sum[start + i - from] += beat[i] * window[i];
        }
        for (int i = 0; i < sum.Length; i++) made[from + i] = (float)sum[i];
        return AsLoud(x, made, from, to);
    });

    /// <summary>A small loudspeaker: no bass, no treble, and a little broken.</summary>
    /// <param name="strength">From 0 to 1.</param>
    public static SoundData Radio(SoundData s, int from, int to, double strength) => Each(s, x =>
    {
        float[] made = [.. x];
        var part = made.AsSpan(from, to - from);
        double low = 200 + 300 * strength, high = Math.Min(s.Rate * 0.45, 5000 - 2400 * strength), push = 1 + 9 * strength;
        for (int i = 0; i < 2; i++)
        {
            Pass(part, s.Rate, low, false);
            Pass(part, s.Rate, high, true);
        }
        float top = 0;
        foreach (float v in part) top = Math.Max(top, Math.Abs(v));
        if (top > 0) foreach (ref float v in part) v = (float)Math.Tanh(v / top * push);
        // What breaks up has new high sounds in it, which a radio does not play either.
        Pass(part, s.Rate, high, true);
        return AsLoud(x, made, from, to);
    });

    /// <summary>The sound comes back again and again, quieter each time. At the end of the whole sound the last echoes make it longer.</summary>
    /// <param name="seconds">The time between the echoes.</param>
    /// <param name="strength">How loud each one is compared to the one before it, from 0 to less than 1.</param>
    public static SoundData Echo(SoundData s, int from, int to, double seconds, double strength)
    {
        int gap = Math.Max(1, (int)(seconds * s.Rate)), times = strength <= 0.01 ? 0 : (int)Math.Ceiling(Math.Log(0.02) / Math.Log(strength));
        int length = to == s.Length ? s.Length + gap * times : s.Length;
        var made = Each(s, x =>
        {
            var y = new float[length];
            x.CopyTo(y, 0);
            double loud = 1;
            for (int t = 1; t <= times; t++)
            {
                loud *= strength;
                for (int i = from, at = from + gap * t; i < to && at < length; i++, at++) y[at] += (float)(x[i] * loud);
            }
            return y;
        });
        return SoundEdit.Peak(made, from, length) > 1 ? SoundEdit.Boost(made, from, length, 0) : made;
    }

    /// <summary>A usual filter of the Audio EQ Cookbook, which lets through what is below or above a frequency.</summary>
    static void Pass(Span<float> x, int rate, double hz, bool below)
    {
        double w = 2 * Math.PI * hz / rate, cos = Math.Cos(w), a = Math.Sin(w) / Math.Sqrt(2), b1 = below ? 1 - cos : -1 - cos, b0 = Math.Abs(b1) / 2, a0 = 1 + a, a1 = -2 * cos, a2 = 1 - a;
        double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
        foreach (ref float v in x)
        {
            double y = (b0 * v + b1 * x1 + b0 * x2 - a1 * y1 - a2 * y2) / a0;
            (x2, x1, y2, y1) = (x1, v, y1, y);
            v = (float)y;
        }
    }

    /// <summary>Gives the changed part the loudness of the old one, but not over the top.</summary>
    static float[] AsLoud(float[] old, float[] made, int from, int to)
    {
        double was = 0, now = 0;
        float top = 0;
        for (int i = from; i < to; i++) (was, now, top) = (was + old[i] * old[i], now + made[i] * made[i], Math.Max(top, Math.Abs(made[i])));
        if (now <= 0) return made;
        float gain = (float)Math.Min(Math.Sqrt(was / now), 0.95 / top);
        for (int i = from; i < to; i++) made[i] *= gain;
        return made;
    }
}
