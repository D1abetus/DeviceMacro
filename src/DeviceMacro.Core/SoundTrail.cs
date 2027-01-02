namespace DeviceMacro.Core;

/// <summary>The loudness of the last seconds of what is listened to, and what was heard in them.</summary>
public sealed class SoundTrail
{
    /// <summary>How many points are kept, and how many of them there are in a second.</summary>
    public const int Kept = 600, PerSecond = 50;

    readonly Lock _lock = new();
    readonly float[] _peaks = new float[Kept];
    readonly Queue<(long At, string Name)> _marks = [];
    long _count;
    int _left;
    float _peak;

    /// <param name="Count">How many points have come since the start. The last of Peaks is the newest.</param>
    /// <param name="Marks">At which point, counted like Count, something was heard.</param>
    public sealed record Look(long Count, float[] Peaks, (long At, string Name)[] Marks);

    public void Push(ReadOnlySpan<float> block, int rate)
    {
        int size = rate / PerSecond;
        lock (_lock)
            foreach (float x in block)
            {
                _peak = Math.Max(_peak, Math.Abs(x));
                if (++_left < size) continue;
                _peaks[_count++ % Kept] = _peak;
                (_left, _peak) = (0, 0);
            }
    }

    public void Mark(string name)
    {
        lock (_lock)
        {
            // Without a cooldown one sound is heard many times in a row, and one mark tells of it.
            if (_marks.Any(m => m.Name == name && m.At > _count - PerSecond / 2)) return;
            _marks.Enqueue((_count, name));
            while (_marks.Peek().At <= _count - Kept) _marks.Dequeue();
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _marks.Clear();
            (_count, _left, _peak) = (0, 0, 0);
        }
    }

    public Look Get()
    {
        lock (_lock)
        {
            int n = (int)Math.Min(_count, Kept);
            var peaks = new float[n];
            for (int i = 0; i < n; i++) peaks[i] = _peaks[(_count - n + i) % Kept];
            return new(_count, peaks, [.. _marks.Where(m => m.At > _count - Kept)]);
        }
    }
}
