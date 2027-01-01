namespace DeviceMacro.Core;

/// <summary>Listens to what would be recorded and tells how loud it is without and with the boost. Nothing is saved.</summary>
public sealed class LevelTest : IDisposable
{
    readonly CancellationTokenSource _stop = new();
    readonly Lock _lock = new();
    (float Before, float After) _loudest = (-1, -1);
    volatile string? _problem;

    /// <param name="setup">It is asked all the time, so that a new device or boost is heard at once.</param>
    internal LevelTest(IAudioFinder audio, Func<RecordingSetup> setup) =>
        Task.Factory.StartNew(() =>
        {
            try { while (!_stop.IsCancellationRequested) Listen(audio, setup); }
            catch (OperationCanceledException) { }
            catch (Exception e) { _problem = e.Message; }
            _stop.Dispose();
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>Why it ended by itself, such as a device that can't be used.</summary>
    public string? Problem => _problem;

    /// <summary>The loudest samples since the last call, 0 to 1. Null when nothing has come after it.</summary>
    public (float Before, float After)? Take()
    {
        lock (_lock)
        {
            var now = _loudest;
            _loudest = (-1, -1);
            return now.Before < 0 ? null : now;
        }
    }

    /// <summary>Returns when the device or the format was changed.</summary>
    void Listen(IAudioFinder audio, Func<RecordingSetup> setup)
    {
        var how = setup();
        using var input = audio.Open(how.Source, how.Rate, how.Channels);
        var block = new float[how.Rate / 50 * how.Channels];
        var boost = new Boost(how.Boost, how.Rate, how.Channels);
        while (true)
        {
            input.Read(block, _stop.Token);
            var now = setup();
            if ((now.Source, now.Rate, now.Channels) != (how.Source, how.Rate, how.Channels)) return;
            if (now.Boost != how.Boost) boost = new(now.Boost, how.Rate, how.Channels);
            how = now;
            float before = block.Max(Math.Abs);
            if (how.Boost > 0) boost.Raise(block);
            float after = block.Max(Math.Abs);
            lock (_lock) _loudest = (Math.Max(_loudest.Before, before), Math.Max(_loudest.After, after));
        }
    }

    public void Dispose()
    {
        // It is disposed by its own thread, which can have ended already.
        try { _stop.Cancel(); }
        catch (ObjectDisposedException) { }
    }
}
