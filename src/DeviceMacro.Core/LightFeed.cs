namespace DeviceMacro.Core;

/// <summary>What the row of F keys shows instead of its own colors.</summary>
public enum KeyMeter { None, Volume, Timer, Cpu, Gpu, Ram }

/// <summary>What the lights show of the computer. Asked from the threads of the devices many times a second, so it only tells what is known already.</summary>
public interface ILightFeed
{
    /// <summary>How strong each part of the sound is now, low sounds first, from 0 to 1. Empty while nothing is heard.</summary>
    IReadOnlyList<double> Bands { get; }
    /// <summary>From 0 to 1, or null when it is not known or no timer runs.</summary>
    double? Meter(KeyMeter what);
    /// <summary>The battery of some device is low.</summary>
    bool BatteryLow { get; }
}

/// <summary>What a macro does to the lights of a keyboard. A step without this changes the color.</summary>
public enum LightStep { Color, Flash, Back }

/// <summary>Colors that macros give to keys, over the lights that the person has chosen. Can be used from several threads.</summary>
public sealed class LightPaint
{
    /// <summary>One flash is this long lit and as long dark.</summary>
    internal const int FlashMs = 160;
    /// <summary>The name of the color that all keys have.</summary>
    const string Every = "";

    readonly Lock _lock = new();
    readonly Dictionary<string, (Rgb Color, long Until)> _keys = [];
    (Rgb Color, long From, int Times)? _flash;

    public static int MostFlashes => 20;

    /// <param name="keys">Null is the whole keyboard.</param>
    /// <param name="ms">How long the colors stay, or 0 for as long as nothing changes them.</param>
    public void Do(LightStep what, IReadOnlyList<string>? keys, Rgb color, int ms, int times)
    {
        long now = Environment.TickCount64;
        lock (_lock)
        {
            if (what == LightStep.Flash) _flash = (color, now, Math.Clamp(times, 1, MostFlashes));
            else if (keys is not { Count: > 0 })
            {
                _keys.Clear();
                if (what == LightStep.Back) _flash = null;
                else _keys[Every] = (color, ms > 0 ? now + ms : long.MaxValue);
            }
            else
                foreach (string k in keys)
                    if (what == LightStep.Back) _keys.Remove(k);
                    else _keys[k] = (color, ms > 0 ? now + ms : long.MaxValue);
        }
    }

    public bool Any { get { lock (_lock) return _flash != null || _keys.Count > 0; } }
    /// <summary>It changes by itself soon.</summary>
    public bool Moves { get { lock (_lock) return _flash != null || _keys.Values.Any(k => k.Until != long.MaxValue); } }

    /// <summary>What is over the lights at a moment: a color for each painted key, one for all others, or null for those that keep their own.</summary>
    public Func<string?, Rgb?> At(long now)
    {
        lock (_lock)
        {
            if (_flash is var (flash, from, times))
            {
                long part = (now - from) / FlashMs;
                if (part >= times * 2) _flash = null;
                else if (part >= 0) return _ => part % 2 == 0 ? flash : Rgb.Black;
            }
            foreach (string gone in _keys.Where(k => k.Value.Until <= now).Select(k => k.Key).ToList()) _keys.Remove(gone);
            var keys = _keys.ToDictionary(k => k.Key, k => k.Value.Color);
            Rgb? every = keys.TryGetValue(Every, out var all) ? all : null;
            return id => id != null && keys.TryGetValue(id, out var own) ? own : every;
        }
    }
}

/// <summary>The meter in the row of F keys, and the key that blinks when a battery is low.</summary>
static class KeyMeters
{
    static readonly Dictionary<string, int> Row = Enumerable.Range(1, 12).ToDictionary(i => $"F{i}", i => i - 1);
    public const string UsualBatteryKey = "Pause";

    /// <summary>The color of a key that shows something, or null for the others.</summary>
    public static Func<string, Rgb?>? Of(Lighting l, ILightFeed? feed, long now)
    {
        if (feed == null) return null;
        double? level = l.Meter == KeyMeter.None ? null : feed.Meter(l.Meter);
        bool low = l.BatteryKey != null && feed.BatteryLow;
        if (level == null && !low) return null;
        if (!Rgb.TryParse(l.MeterColor, out var color)) color = new(61, 255, 0);
        return id =>
        {
            if (low && id == l.BatteryKey) return now / 500 % 2 == 0 ? new(255, 0, 0) : Rgb.Black;
            if (level is not { } part || !Row.TryGetValue(id, out int at)) return null;
            // The key at the edge is as bright as the part of it that is reached.
            return color.Scale(Math.Clamp(part * Row.Count - at, 0, 1));
        };
    }

    public static bool On(Lighting l) => l.Meter != KeyMeter.None || l.BatteryKey != null;
}
