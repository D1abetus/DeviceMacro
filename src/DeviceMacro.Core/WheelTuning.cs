namespace DeviceMacro.Core;

/// <summary>How a G27 feels in one profile. The wheel makes these forces by itself, so they work without a game.</summary>
public sealed record WheelTuning
{
    public const int LeastRange = 40, MostRange = 900, MostPlay = 90;

    /// <summary>Degrees from end to end.</summary>
    public int Range { get; set; } = MostRange;
    /// <summary>Makes all of the forces below weaker together, from 0 to 100.</summary>
    public int Overall { get; set; } = 100;
    /// <summary>How heavy the wheel is to turn, from 0 to 100.</summary>
    public int Stiffness { get; set; }
    /// <summary>Resistance that grows with the speed of turning, from 0 to 100.</summary>
    public int Damping { get; set; }
    /// <summary>How hard the wheel turns back to the middle, from 0 to 100.</summary>
    public int Centering { get; set; } = 30;
    /// <summary>How many degrees in the middle have no force, both sides together.</summary>
    public int Play { get; set; }

    internal void Repair()
    {
        Range = Math.Clamp(Range, LeastRange, MostRange);
        Overall = Math.Clamp(Overall, 0, 100);
        Stiffness = Math.Clamp(Stiffness, 0, 100);
        Damping = Math.Clamp(Damping, 0, 100);
        Centering = Math.Clamp(Centering, 0, 100);
        Play = Math.Clamp(Play, 0, MostPlay);
    }

    /// <summary>A force after the overall strength. Rounded up, so that a small one does not vanish.</summary>
    internal int Of(int force) => (force * Overall + 99) / 100;

    /// <summary>The play can't be wider than what the wheel turns.</summary>
    internal double PlayShare => Math.Min(1, (double)Play / Range);
}

/// <summary>How deep each pedal of a G27 has to be before its macro starts, in percent.</summary>
public sealed record PedalPoints
{
    /// <summary>Never quite at an end, so that a pedal can always both start its macro and let it go.</summary>
    public const int Least = 5, Most = 95, Usual = 50;

    public int Clutch { get; set; } = Usual;
    public int Brake { get; set; } = Usual;
    public int Throttle { get; set; } = Usual;

    [System.Text.Json.Serialization.JsonIgnore]
    public int this[string pedal]
    {
        get => pedal switch { "Clutch" => Clutch, "Brake" => Brake, _ => Throttle };
        set
        {
            value = Math.Clamp(value, Least, Most);
            if (pedal == "Clutch") Clutch = value;
            else if (pedal == "Brake") Brake = value;
            else Throttle = value;
        }
    }

    internal void Repair()
    {
        foreach (var pedal in G27.Feet) this[pedal.Id] = this[pedal.Id];
    }

    /// <summary>Whether a pedal counts as pressed. It is let go a little higher up than where it was pressed, so that a foot that trembles does not start the macro again.</summary>
    internal bool IsDown(string pedal, double pressed, bool wasDown)
    {
        double point = this[pedal] / 100.0;
        return pressed > (wasDown ? point - Math.Min(0.1, point / 2) : point);
    }
}

public sealed partial class Profile
{
    /// <summary>Null starts the macros of the G27's pedals half way.</summary>
    public PedalPoints? PedalPoints { get; set; }

    /// <summary>Null leaves the forces of the G27 as the wheel has them.</summary>
    public WheelTuning? WheelTuning { get; set; }
}

/// <summary>
/// The force commands of a G27. The bytes are the ones that new-lg4ff (https://github.com/berarma/new-lg4ff) sends. The wheel plays up to four
/// forces at once, each in its own place. The first place is left alone, because drivers use it for the forces of games.
/// </summary>
public static class WheelForce
{
    const int Spring = 0x20, Damper = 0x40, Friction = 0x80, Play = 1, Stop = 3;

    /// <summary>The spring that the wheel has by itself. It has no play, so it is off while the app makes its own.</summary>
    public static readonly byte[] OwnSpringOff = [0, 0xF5, 0, 0, 0, 0, 0, 0], OwnSpringOn = [0, 0x14, 0, 0, 0, 0, 0, 0];

    public static byte[] Range(int degrees) => [0, 0xF8, 0x81, (byte)degrees, (byte)(degrees >> 8), 0, 0, 0];

    public static byte[] Centering(int percent, double playShare)
    {
        if (percent == 0) return Off(Spring);
        // The edges of the play, in 2048 steps from one end to the other. The force starts from them.
        int half = (int)Math.Round(playShare * 1023), left = 1023 - half, right = 1024 + half;
        int rise = Part(percent, 7);
        return [0, Spring | Play, 0x0B, (byte)(left >> 3), (byte)(right >> 3), (byte)(rise << 4 | rise), (byte)((right & 7) << 5 | (left & 7) << 1), (byte)Part(percent, 255)];
    }

    public static byte[] Damping(int percent) => percent == 0 ? Off(Damper) : [0, Damper | Play, 0x0C, (byte)Part(percent, 15), 0, (byte)Part(percent, 15), 0, (byte)Part(percent, 255)];

    public static byte[] Stiffness(int percent) => percent == 0 ? Off(Friction) : [0, Friction | Play, 0x0E, (byte)Part(percent, 255), (byte)Part(percent, 255), (byte)Part(percent, 255), 0, 0];

    static byte[] Off(int place) => [0, (byte)(place | Stop), 0, 0, 0, 0, 0, 0];
    /// <summary>Rounded up, so that the smallest setting still does something.</summary>
    static int Part(int percent, int most) => (percent * most + 99) / 100;
}
