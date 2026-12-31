namespace DeviceMacro.Core;

/// <summary>A ring, or lines of light to these directions.</summary>
[Flags]
public enum RippleShape { Ring = 0, UpDown = 1, Sides = 2 }

/// <summary>Rings and lines of light that start where something was pressed. Can be used from several threads.</summary>
public sealed class Ripples
{
    public readonly record struct Ring(double X, double Y, Rgb Color, long Start, string Place, RippleShape Shape = RippleShape.Ring);

    /// <summary>How long the light behind the tip of a line is.</summary>
    const double Tail = 3;

    const int Most = 12;
    readonly Lock _lock = new();
    Ring[] _rings = [];

    public void Add(double x, double y, Rgb color, string place = "", RippleShape shape = RippleShape.Ring)
    {
        lock (_lock) _rings = [.. _rings.TakeLast(Most - 1), new(x, y, color, Environment.TickCount64, place, shape)];
    }

    /// <summary>The rings that still show. Never changed afterwards.</summary>
    public Ring[] Now(double seconds)
    {
        var rings = _rings;
        if (rings.Length == 0) return rings;
        long oldest = Environment.TickCount64 - (long)(seconds * 1000);
        if (rings.All(r => r.Start > oldest)) return rings;
        lock (_lock) return _rings = [.. _rings.Where(r => r.Start > oldest)];
    }

    public bool Any => _rings.Length > 0;

    static bool OnLine(Ring ring, double x, double y) =>
        x == ring.X && ring.Shape.HasFlag(RippleShape.UpDown) || y == ring.Y && ring.Shape.HasFlag(RippleShape.Sides);

    /// <summary>The color of a spot with the rings over it.</summary>
    /// <param name="reach">How far a ring goes in its time.</param>
    /// <param name="width">Half of the ring's width.</param>
    public static Rgb Over(Rgb under, IEnumerable<Ring> rings, double x, double y, double seconds, double reach, double width, long now)
    {
        double r = under.R, g = under.G, b = under.B;
        foreach (var ring in rings)
        {
            double part = (now - ring.Start) / (seconds * 1000);
            if (part is < 0 or > 1) continue;
            if (ring.Shape != RippleShape.Ring && !OnLine(ring, x, y)) continue;
            double away = Math.Sqrt((x - ring.X) * (x - ring.X) + (y - ring.Y) * (y - ring.Y));
            double behind = part * reach - away;
            double strength = Math.Max(0, 1 - Math.Abs(behind) / (ring.Shape != RippleShape.Ring && behind > 0 ? Tail : width)) * (1 - part * part);
            (r, g, b) = (r + (ring.Color.R - r) * strength, g + (ring.Color.G - g) * strength, b + (ring.Color.B - b) * strength);
        }
        return new((byte)Math.Round(r), (byte)Math.Round(g), (byte)Math.Round(b));
    }
}
