namespace DeviceMacro.Core;

/// <summary>How the wheels and the haptic panel of an MX Master feel in one profile. Anything that is null stays as the mouse itself has it.</summary>
public sealed record MxTuning
{
    /// <summary>The thumb wheel speed that is the same as the mouse's own.</summary>
    public const int OwnSpeed = 50;

    public bool? WheelInverted { get; set; }
    /// <summary>Scrolls in small steps instead of whole notches.</summary>
    public bool? Smooth { get; set; }
    /// <summary>The wheel lets go of its notches when it is turned fast.</summary>
    public bool? SmartShift { get; set; }
    /// <summary>How firm the notches of the wheel are, from 1 to 100.</summary>
    public int? Force { get; set; }
    public bool? ThumbInverted { get; set; }
    /// <summary>From 1 to 100.</summary>
    public int? ThumbSpeed { get; set; }
    /// <summary>How hard the haptic panel must be pressed, from 0 to 100.</summary>
    public int? Press { get; set; }

    internal void Repair()
    {
        if (Force is { } f) Force = Math.Clamp(f, 1, 100);
        if (ThumbSpeed is { } s) ThumbSpeed = Math.Clamp(s, 1, 100);
        if (Press is { } p) Press = Math.Clamp(p, 0, 100);
    }
}

public sealed partial class Profile
{
    /// <summary>Null leaves the wheels and the haptic panel of the MX Master as the mouse has them.</summary>
    public MxTuning? MxTuning { get; set; }
}
