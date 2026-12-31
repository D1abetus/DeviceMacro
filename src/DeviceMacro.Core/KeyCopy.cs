namespace DeviceMacro.Core;

/// <summary>Where copied pads or keys go when they are pasted. Those in the grid are called "x,y", and others, such as dials, have names of their own.</summary>
public static class KeyCopy
{
    static (int X, int Y)? Cell(string key) => key.Split(',') is [var a, var b] && int.TryParse(a, out int x) && int.TryParse(b, out int y) ? (x, y) : null;

    /// <summary>The top left corner of the box around the keys, or null when none is in the grid.</summary>
    static (int X, int Y)? Corner(IEnumerable<string> keys)
    {
        var cells = keys.Select(Cell).OfType<(int X, int Y)>().ToList();
        return cells.Count == 0 ? null : (cells.Min(c => c.X), cells.Min(c => c.Y));
    }

    /// <summary>
    /// One copied key goes to every chosen one. Many keep their places beside each other and begin at the top left of the chosen ones.
    /// Those outside the grid go back to where they were, for example on another page.
    /// </summary>
    /// <returns>The places, which may be outside the device, and which of the copied ones goes there.</returns>
    public static List<(string To, int Copied)> Places(IReadOnlyList<string> copied, IReadOnlyList<string> chosen)
    {
        if (copied.Count == 1) return [.. chosen.Select(k => (k, 0))];
        var (dx, dy) = Corner(copied) is var (fromX, fromY) && Corner(chosen) is var (toX, toY) ? (toX - fromX, toY - fromY) : (0, 0);
        return [.. copied.Select((k, i) => (Cell(k) is var (x, y) ? $"{x + dx},{y + dy}" : k, i))];
    }
}
