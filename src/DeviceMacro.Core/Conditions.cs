namespace DeviceMacro.Core;

/// <summary>What a macro can ask about the network. Any is a network of any kind, also one without the internet.</summary>
public enum NetworkKind { Internet, Any, WiFi, Cable }

public static partial class DeviceIds
{
    /// <summary>The computer itself, where a step asks about a battery.</summary>
    public const string Computer = "computer";
}

/// <summary>The answers to the conditions that compare a number of the computer or its devices.</summary>
public static class Conditions
{
    public const int UsualLow = 20, UsualHigh = 80;

    /// <summary>Whether any of the batteries is as the step asks. A charge that is not known is not.</summary>
    public static bool BatteryIs(MacroStep s, IEnumerable<BatteryLevel> levels) => levels.Any(l => s.Kind == StepKind.IfCharging ? l.Charging : Is(l.Percent, s.Test ?? TextTest.Less, s.Count ?? UsualLow));

    /// <summary>Whether the computer is as busy or as warm as the step asks. What is not known is not.</summary>
    public static bool LoadIs(MacroStep s, int? now) => now is { } n && Is(n, s.Test ?? TextTest.More, s.Count ?? UsualHigh);

    static bool Is(int now, TextTest test, int wanted) => test switch
    {
        TextTest.More => now > wanted,
        TextTest.AtLeast => now >= wanted,
        TextTest.AtMost => now <= wanted,
        _ => now < wanted
    };
}

/// <summary>
/// Tells how long the person has been away. Windows knows when something was last pressed or moved, but counts what programs send too,
/// so this remembers the last time that was not this app's own. All times are in the milliseconds of <see cref="Environment.TickCount64"/>.
/// </summary>
public sealed class IdleClock
{
    /// <summary>Windows can handle what was sent a moment later.</summary>
    const int Late = 30;
    readonly Lock _lock = new();
    long? _person;
    long _ours = long.MinValue;

    /// <summary>Call with the time of the last input before this app sends its own, which would cover it.</summary>
    public void Look(long last)
    {
        lock (_lock) if (last > _ours || _person == null) _person = last;
    }

    /// <summary>Call when this app has sent something.</summary>
    public void Sent(long now)
    {
        lock (_lock) _ours = now + Late;
    }

    public long Idle(long last, long now)
    {
        Look(last);
        lock (_lock) return Math.Max(0, now - _person!.Value);
    }
}
