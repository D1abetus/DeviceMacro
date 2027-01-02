namespace DeviceMacro.Core;

/// <summary>Turns lighting settings and a time into one color per LED.</summary>
public static class LightRenderer
{
    static readonly KeyInfo?[] ByLed = BuildByLed();

    static KeyInfo?[] BuildByLed()
    {
        var map = new KeyInfo?[Protocol.LedCount];
        foreach (var k in KeyMap.All) map[k.Led] ??= k;
        return map;
    }

    public static bool IsMoving(Lighting l) => l.Effect is LightEffect.Breathing or LightEffect.Wave or LightEffect.Cycle or LightEffect.Rain or LightEffect.Fire or LightEffect.Stars or LightEffect.Music;

    /// <summary>The lights must be drawn again soon, because something in them changes by itself.</summary>
    public static bool Changes(Lighting l, Ripples? ripples, LightPaint? paint) => IsMoving(l) || l.FollowsKeys && ripples?.Any == true || paint?.Moves == true || KeyMeters.On(l);

    /// <summary>With rings, the ripple effect moves for as long as one of them shows.</summary>
    /// <param name="feed">What music and meters show.</param>
    /// <param name="paint">What macros have changed.</param>
    public static void Render(Lighting l, double seconds, Span<Rgb> leds, Ripples? ripples = null, ILightFeed? feed = null, LightPaint? paint = null)
    {
        var rings = l.FollowsKeys ? ripples?.Now(l.RippleSeconds) ?? [] : [];
        long now = Environment.TickCount64;
        double phase = seconds / Math.Max(0.1, l.Seconds);
        double brightness = l.Brightness / 100.0;
        if (!Rgb.TryParse(l.BaseColor, out var baseColor)) baseColor = new(255, 255, 255);
        if (!Rgb.TryParse(l.SecondColor, out var second)) second = new(255, 255, 255);
        if (l.Effect == LightEffect.Breathing) brightness *= 0.5 - 0.5 * Math.Cos(phase * 2 * Math.PI);
        var bands = l.Effect == LightEffect.Music ? feed?.Bands ?? [] : [];
        var meter = KeyMeters.Of(l, feed, now);
        var over = paint is { Any: true } ? paint.At(now) : null;

        for (int i = 0; i < leds.Length; i++)
        {
            var key = ByLed[i];
            double x = key == null ? 0 : (key.X + key.W / 2) / KeyMap.Width, y = key == null ? 0 : (key.Y + key.H / 2) / KeyMap.Height;
            Rgb c = l.Effect switch
            {
                LightEffect.Off => Rgb.Black,
                LightEffect.Cycle => Rgb.FromHue(phase),
                LightEffect.Wave => Rgb.FromHue(x - phase),
                LightEffect.Gradient => Mix(baseColor, second, x),
                LightEffect.Rain => Mix(baseColor, second, Drop(key?.X ?? 0, y, phase)),
                LightEffect.Stars => Mix(baseColor, second, Star(i, phase)),
                LightEffect.Fire => Flame(x, y, phase),
                LightEffect.Music => Bar(bands, x, y, baseColor, second),
                _ => key != null && l.Keys.TryGetValue(key.Id, out var hex) && Rgb.TryParse(hex, out var own) ? own : baseColor
            };
            if (rings.Length > 0 && key != null)
                c = Ripples.Over(c, rings, key.X + key.W / 2, l.Effect == LightEffect.PressWave ? rings[0].Y : key.Y + key.H / 2, l.RippleSeconds, KeyMap.Width, 1.6, now);
            c = c.Scale(brightness);
            if (key != null && meter?.Invoke(key.Id) is { } shown) c = shown.Scale(l.Brightness / 100.0);
            if (over?.Invoke(key?.Id) is { } painted) c = painted;
            leds[i] = c;
        }
    }

    public static Rgb Mix(Rgb a, Rgb b, double part)
    {
        part = Math.Clamp(part, 0, 1);
        byte At(byte from, byte to) => (byte)Math.Round(from + (to - from) * part);
        return new(At(a.R, b.R), At(a.G, b.G), At(a.B, b.B));
    }

    /// <summary>The same number for the same place and round every time, from 0 to 1.</summary>
    static double Chance(int a, int b)
    {
        uint h = unchecked((uint)(a * 374761393 + b * 668265263));
        h = unchecked((h ^ h >> 13) * 1274126177);
        return ((h ^ h >> 16) & 0xFFFF) / 65535.0;
    }

    /// <summary>A drop falls down each column, and each time at a moment of its own.</summary>
    static double Drop(double x, double y, double phase)
    {
        int column = (int)x;
        double t = phase * 2 + Chance(column, 7) * 5;
        int round = (int)Math.Floor(t);
        if (Chance(column, round) > 0.6) return 0;
        double head = (t - round) * 1.7, behind = head - y;
        return behind is < 0 or > 0.5 ? 0 : 1 - behind / 0.5;
    }

    static double Star(int led, double phase)
    {
        double t = phase * 2 + Chance(led, 3) * 4;
        int round = (int)Math.Floor(t);
        return Chance(led, round + 11) > 0.35 ? 0 : Math.Sin((t - round) * Math.PI);
    }

    /// <summary>Hot at the bottom, and licking up in slow waves of different lengths.</summary>
    static Rgb Flame(double x, double y, double phase)
    {
        double t = phase * 6, w = x * 14;
        double lick = 0.5 + 0.22 * Math.Sin(w + t) + 0.16 * Math.Sin(w * 2.3 - t * 1.7) + 0.12 * Math.Sin(w * 4.1 + t * 2.9);
        double heat = Math.Clamp(lick - (1 - y) * 0.75 + 0.35, 0, 1);
        return new((byte)(255 * Math.Min(1, heat * 1.6)), (byte)(190 * heat * heat), (byte)(30 * Math.Pow(heat, 4)));
    }

    /// <summary>Bars from the bottom up, one beside another.</summary>
    static Rgb Bar(IReadOnlyList<double> bands, double x, double y, Rgb low, Rgb high)
    {
        if (bands.Count == 0) return low.Scale(0.06);
        double level = bands[Math.Clamp((int)(x * bands.Count), 0, bands.Count - 1)], up = 1 - y;
        return Mix(low, high, up).Scale(0.04 + 0.96 * Math.Clamp((level - up) * 6 + 0.5, 0, 1));
    }
}
