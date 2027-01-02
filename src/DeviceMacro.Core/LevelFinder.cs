namespace DeviceMacro.Core;

/// <summary>
/// Finds the threshold of a sound while it is played a few times. Every time the score rises and falls is one peak. The
/// highest peaks are the sound itself, and the widest gap below them separates it from everything else.
/// </summary>
/// <param name="others">How well the most similar other sound of the list matches.</param>
public sealed class LevelFinder(double others)
{
    /// <summary>How many times the sound must be heard before a level is suggested.</summary>
    public const int Wanted = 3;
    /// <summary>A peak is at least this high, and falls this much before the next one begins.</summary>
    const double Lowest = 0.35, Fall = 0.15;
    /// <summary>The least room between the sound and the others, and the usual floor for what has not been heard yet.</summary>
    const double LeastRoom = 0.06, Floor = 0.5;
    /// <summary>The same sound does not make two peaks within so many frames of 10 ms.</summary>
    const int Apart = 30;

    readonly List<double> _peaks = [];
    double _top, _low;
    int _since = Apart;
    bool _rising;

    /// <summary>Every peak so far, in the order they were heard.</summary>
    public IReadOnlyList<double> Peaks => _peaks;

    /// <summary>Takes the score of the next 10 ms. True when a peak ended.</summary>
    public bool Push(double score)
    {
        _since++;
        if (!_rising)
        {
            _low = Math.Min(_low, score);
            if (score < Lowest || score < _low + Fall) return false;
            (_rising, _top) = (true, score);
            return false;
        }
        _top = Math.Max(_top, score);
        if (score > _top - Fall) return false;
        (_rising, _low) = (false, score);
        // A sound with an echo or two parts can rise twice.
        if (_since < Apart && _peaks.Count > 0)
        {
            _since = 0;
            if (_top <= _peaks[^1]) return false;
            _peaks[^1] = _top;
            return true;
        }
        _since = 0;
        _peaks.Add(_top);
        return true;
    }

    /// <param name="Times">How many of the peaks are taken for the sound.</param>
    /// <param name="Least">The lowest of them. Lower peaks are something else.</param>
    /// <param name="Level">The threshold, or null when nothing separates the sound from the others, or it has not been heard enough.</param>
    /// <param name="Next">The highest match of anything else.</param>
    public sealed record Found(int Times, double Least, double? Level, double Next);

    public Found Look()
    {
        var all = _peaks.OrderDescending().ToList();
        if (all.Count == 0) return new(0, 0, null, others);
        double Below(int n) => Math.Max(others, n < all.Count ? all[n] : 0);
        // A quiet match leaves less room, and a good one more, for what may still come.
        double Room(int n) => all[n - 1] - Math.Max(Below(n), Math.Min(Floor, all[n - 1] - 0.2));
        int times = all.Count;
        // Too few yet: all of them may be the sound. Otherwise they end at the widest gap.
        if (all.Count >= Wanted) times = Enumerable.Range(Wanted, all.Count - Wanted + 1).MaxBy(n => all[n - 1] - (n < all.Count ? all[n] : Lowest));
        double least = all[times - 1], room = Room(times), next = Below(times);
        double? level = times < Wanted || room < LeastRoom ? null : Math.Round(Math.Clamp(least - room / 2, 0.4, 0.95), 2);
        return new(times, least, level, next);
    }
}
