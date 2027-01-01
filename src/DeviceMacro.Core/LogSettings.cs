namespace DeviceMacro.Core;

/// <summary>The person's choices for the log. Faults and messages are written whatever is chosen.</summary>
public sealed record LogSettings
{
    public static readonly int[] Sizes = [2, 10, 50];

    /// <summary>Which macros start and end, and by what.</summary>
    public bool Macros { get; set; } = true;
    /// <summary>What was found in the devices, and some of what they send.</summary>
    public bool Devices { get; set; } = true;
    /// <summary>The most that the log takes.</summary>
    public int Megabytes { get; set => field = Math.Clamp(value, 1, 1000); } = Sizes[0];
}
