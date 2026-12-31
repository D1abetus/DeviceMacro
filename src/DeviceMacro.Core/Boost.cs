namespace DeviceMacro.Core;

/// <summary>Makes a sound louder while it is recorded. Quiet parts rise by all of it, and loud ones only as much as there is room for, so they do not break up.</summary>
/// <param name="channels">Their samples take turns. All get the same gain, so that the sound does not move to a side.</param>
public sealed class Boost(int decibels, int rate, int channels)
{
    /// <summary>The largest boost in decibels.</summary>
    public const int Most = 40;
    /// <summary>The loudest that a boosted sound gets, about -0.4 dB.</summary>
    const float Top = 0.95f;

    readonly float _full = (float)Math.Pow(10, decibels / 20.0);
    /// <summary>After a loud sound the gain comes back over about 0.3 seconds.</summary>
    readonly float _back = 1 - (float)Math.Exp(-1 / (0.3 * rate));
    float _gain = (float)Math.Pow(10, decibels / 20.0);

    public void Raise(Span<float> x)
    {
        for (int i = 0; i + channels <= x.Length; i += channels)
        {
            var now = x.Slice(i, channels);
            float peak = 0;
            foreach (float v in now) peak = Math.Max(peak, Math.Abs(v));
            _gain += (_full - _gain) * _back;
            // A sound that was louder than the top already stays as it was.
            if (peak * _gain > Top) _gain = Math.Max(1, Top / peak);
            foreach (ref float v in now) v *= _gain;
        }
    }
}
