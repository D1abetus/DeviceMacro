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

    public static bool IsMoving(Lighting l) => l.Effect is LightEffect.Breathing or LightEffect.Wave or LightEffect.Cycle;

    /// <summary>With rings, the ripple effect moves for as long as one of them shows.</summary>
    public static void Render(Lighting l, double seconds, Span<Rgb> leds, Ripples? ripples = null)
    {
        var rings = l.Effect == LightEffect.Ripple ? ripples?.Now(l.RippleSeconds) ?? [] : [];
        long now = Environment.TickCount64;
        double phase = seconds / Math.Max(0.1, l.Seconds);
        double brightness = l.Brightness / 100.0;
        if (!Rgb.TryParse(l.BaseColor, out var baseColor)) baseColor = new(255, 255, 255);
        if (l.Effect == LightEffect.Breathing) brightness *= 0.5 - 0.5 * Math.Cos(phase * 2 * Math.PI);

        for (int i = 0; i < leds.Length; i++)
        {
            var key = ByLed[i];
            Rgb c = l.Effect switch
            {
                LightEffect.Off => Rgb.Black,
                LightEffect.Cycle => Rgb.FromHue(phase),
                LightEffect.Wave => Rgb.FromHue((key == null ? 0 : (key.X + key.W / 2) / KeyMap.Width) - phase),
                _ => key != null && l.Keys.TryGetValue(key.Id, out var hex) && Rgb.TryParse(hex, out var own) ? own : baseColor
            };
            if (rings.Length > 0 && key != null) c = Ripples.Over(c, rings, key.X + key.W / 2, key.Y + key.H / 2, l.RippleSeconds, KeyMap.Width, 1.6, now);
            leds[i] = c.Scale(brightness);
        }
    }
}
