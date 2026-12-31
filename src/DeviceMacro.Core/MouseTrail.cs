using System.Globalization;

namespace DeviceMacro.Core;

/// <summary>A point on the way of the mouse, and the pause before it.</summary>
public readonly record struct TrailPoint(int X, int Y, int Ms);

/// <summary>Recorded and made-up ways of the mouse.</summary>
public static class MouseTrail
{
    /// <summary>"x,y,ms" for each point. After the first one x and y are steps from the point before, which keeps the text short.</summary>
    public static string ToText(IEnumerable<TrailPoint> points)
    {
        var parts = new List<string>();
        var (x, y) = (0, 0);
        foreach (var p in points)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{p.X - x},{p.Y - y},{p.Ms}"));
            (x, y) = (p.X, p.Y);
        }
        return string.Join(' ', parts);
    }

    public static List<TrailPoint> Parse(string? text)
    {
        var points = new List<TrailPoint>();
        var (x, y) = (0, 0);
        foreach (string part in (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Split(',') is not [var a, var b, var c] || !int.TryParse(a, CultureInfo.InvariantCulture, out int dx) || !int.TryParse(b, CultureInfo.InvariantCulture, out int dy)
                || !int.TryParse(c, CultureInfo.InvariantCulture, out int ms)) continue;
            (x, y) = (x + dx, y + dy);
            points.Add(new(x, y, Math.Clamp(ms, 0, 3_600_000)));
        }
        return points;
    }

    const int StepMs = 8;

    /// <param name="chance">0 to 1. A longer way takes longer, and the same way not always as long.</param>
    static int Steps(double length, double chance) => Math.Clamp((int)((120 + 90 * Math.Log2(1 + length / 40)) * (0.85 + chance * 0.3) / StepMs), 4, 150);

    /// <summary>The shortest and longest time in milliseconds that <see cref="Between"/> takes.</summary>
    public static (int Least, int Most) Time((int X, int Y) from, (int X, int Y) to)
    {
        double dx = to.X - from.X, dy = to.Y - from.Y, length = Math.Sqrt(dx * dx + dy * dy);
        return length < 2 ? (0, 0) : (Steps(length, 0) * StepMs, Steps(length, 1) * StepMs);
    }

    /// <summary>How far to the side the two points that pull the curve can be.</summary>
    internal static double MostBend(double length, int wander) => length * Math.Clamp(wander, 0, 100) / 100 * 0.6;

    /// <summary>A way between two spots. It bends more the more it may wander, and never goes the same way twice.</summary>
    public static List<TrailPoint> Between((int X, int Y) from, (int X, int Y) to, int wander, Random random)
    {
        double dx = to.X - from.X, dy = to.Y - from.Y, length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 2) return [new(to.X, to.Y, 0)];
        double bend = MostBend(length, wander);
        double Side() => (random.NextDouble() * 2 - 1) * bend;
        // Two points beside the straight line pull the curve.
        double sx = -dy / length, sy = dx / length, first = Side(), second = Side();
        double ax = from.X + dx * 0.3 + sx * first, ay = from.Y + dy * 0.3 + sy * first, bx = from.X + dx * 0.7 + sx * second, by = from.Y + dy * 0.7 + sy * second;
        int steps = Steps(length, random.NextDouble());
        var points = new List<TrailPoint>();
        for (int i = 1; i <= steps; i++)
        {
            // Slow at both ends and fast in the middle.
            double t = (double)i / steps, s = t * t * (3 - 2 * t), u = 1 - s;
            double x = u * u * u * from.X + 3 * u * u * s * ax + 3 * u * s * s * bx + s * s * s * to.X;
            double y = u * u * u * from.Y + 3 * u * u * s * ay + 3 * u * s * s * by + s * s * s * to.Y;
            points.Add(new((int)Math.Round(x), (int)Math.Round(y), StepMs));
        }
        return points;
    }
}
