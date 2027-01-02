namespace DeviceMacro.Core;

/// <summary>One color or effect on the lights of all devices at once. The own lights of the devices stay in the settings and come back when this is turned off.</summary>
public sealed class SameLights
{
    public bool On { get; set; }
    public LightEffect Effect { get; set; } = LightEffect.Static;
    public string Color { get; set; } = "#00A3FF";
    public string SecondColor { get; set; } = "#FF00C8";
    public int Brightness { get; set; } = 100;
    public double Seconds { get; set; } = 5;

    internal void Repair()
    {
        if (!Rgb.TryParse(Color, out _)) Color = "#00A3FF";
        if (!Rgb.TryParse(SecondColor, out _)) SecondColor = "#FF00C8";
        Brightness = Math.Clamp(Brightness, 0, 100);
        Seconds = Math.Clamp(Seconds, 1, 20);
    }

    /// <summary>For a keyboard. What its keys show of the computer stays.</summary>
    public void Put(Lighting l)
    {
        (l.Effect, l.BaseColor, l.SecondColor, l.RippleColor, l.Brightness, l.Seconds) = (Effect, Color, SecondColor, SecondColor, Brightness, Seconds);
        l.Keys.Clear();
    }

    /// <summary>For a mouse or a mat, which has only the simplest effects.</summary>
    public MouseLight ForMouse() => new()
    {
        Color = Color, Brightness = Math.Max(1, Brightness), Seconds = Seconds,
        Effect = Brightness == 0 ? MouseLightEffect.Off : Effect switch { LightEffect.Off => MouseLightEffect.Off, LightEffect.Breathing => MouseLightEffect.Breathing, LightEffect.Cycle or LightEffect.Wave => MouseLightEffect.Cycle, _ => MouseLightEffect.Static }
    };

    /// <summary>For a pad that is lit. Dark pads stay dark, because that tells that they do nothing.</summary>
    public PadLook Put(PadLook l)
    {
        if (PadLights.IsDark(l.Effect)) return l;
        if (Effect == LightEffect.Off) return l with { Effect = PadEffect.Off };
        return l with { Color = Color, Effect = Effect switch { LightEffect.Breathing => PadEffect.Pulse, LightEffect.Wave or LightEffect.Cycle => PadEffect.Rainbow, LightEffect.Ripple or LightEffect.PressWave => PadEffect.Ripple, _ => PadEffect.Steady } };
    }
}

public sealed partial class Profile
{
    /// <summary>Null until it has been used.</summary>
    public SameLights? SameLights { get; set; }
}

public sealed partial class Config
{
    /// <summary>The common lights of the profile that the device uses, when they are on.</summary>
    public SameLights? SameLightsOf(string device) => CurrentOf(device).SameLights is { On: true } s ? s : null;

    /// <summary>The lights of a keyboard as they are to be now, for a picture of them.</summary>
    public Lighting LightingNow(string device)
    {
        var own = CurrentOf(device).SettingsOf(device).Lighting;
        if (SameLightsOf(device) is not { } same) return own;
        var l = new Lighting { RippleSeconds = own.RippleSeconds, Meter = own.Meter, MeterColor = own.MeterColor, BatteryKey = own.BatteryKey };
        same.Put(l);
        return l;
    }

    /// <summary>The light of a mouse.</summary>
    /// <param name="own">What it has when the lights are not common.</param>
    public MouseLight? LightOf(string device, MouseLight? own) => SameLightsOf(device)?.ForMouse() ?? own;

    /// <summary>The light of the mat, as it is to be now.</summary>
    public MouseLight? MatLightNow => SameLightsOf(DeviceIds.Powerplay)?.ForMouse() ?? CurrentOf(DeviceIds.Powerplay).MatLight;
}
