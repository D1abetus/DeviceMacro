namespace DeviceMacro.Core;

/// <summary>Keeps the last half a minute of a device in the memory, so that it can be saved after it was heard. Nothing is written to the disk, and the device is listened to only until this is disposed.</summary>
public sealed class SoundMemory : IDisposable
{
    public const int Seconds = 30;
    readonly CancellationTokenSource _stop = new();
    readonly Lock _lock = new();
    /// <summary>A ring: the oldest sample is at <see cref="_at"/> once it has gone around.</summary>
    float[] _ring = [];
    int _at, _count, _rate, _channels;
    volatile string? _problem;

    /// <param name="setup">It is asked all the time, so that a new device is heard at once.</param>
    public SoundMemory(IAudioFinder audio, Func<RecordingSetup> setup) =>
        Task.Factory.StartNew(() =>
        {
            while (!_stop.IsCancellationRequested)
            {
                try { Listen(audio, setup); }
                catch (OperationCanceledException) { }
                // A device can come back, such as a headset that was turned off.
                catch (Exception e)
                {
                    _problem = e.Message;
                    _stop.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(3));
                }
            }
            lock (_lock) (_ring, _at, _count) = ([], 0, 0);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>Why nothing is heard now.</summary>
    public string? Problem => _problem;
    /// <summary>How much there is now.</summary>
    public double Kept { get { lock (_lock) return _count == 0 ? 0 : (double)_count / _channels / _rate; } }

    void Listen(IAudioFinder audio, Func<RecordingSetup> setup)
    {
        var how = setup();
        using var input = audio.Open(how.Source, how.Rate, how.Channels);
        lock (_lock) (_ring, _at, _count, _rate, _channels) = (new float[Seconds * how.Rate * how.Channels], 0, 0, how.Rate, how.Channels);
        var block = new float[how.Rate / 50 * how.Channels];
        var boost = new Boost(how.Boost, how.Rate, how.Channels);
        while (true)
        {
            input.Read(block, _stop.Token);
            _problem = null;
            var now = setup();
            if ((now.Source, now.Rate, now.Channels) != (how.Source, how.Rate, how.Channels)) return;
            if (now.Boost != how.Boost) boost = new(now.Boost, how.Rate, how.Channels);
            how = now;
            if (how.Boost > 0) boost.Raise(block);
            lock (_lock)
            {
                int first = Math.Min(block.Length, _ring.Length - _at);
                block.AsSpan(0, first).CopyTo(_ring.AsSpan(_at));
                block.AsSpan(first).CopyTo(_ring);
                (_at, _count) = ((_at + block.Length) % _ring.Length, Math.Min(_ring.Length, _count + block.Length));
            }
        }
    }

    /// <summary>What has been heard, or null when there is nothing yet.</summary>
    public SoundData? Take()
    {
        lock (_lock)
        {
            if (_count == 0) return null;
            int length = _count / _channels, start = (_at - _count + _ring.Length) % _ring.Length;
            var x = Enumerable.Range(0, _channels).Select(_ => new float[length]).ToArray();
            for (int i = 0; i < length * _channels; i++) x[i % _channels][i / _channels] = _ring[(start + i) % _ring.Length];
            return new(x, _rate);
        }
    }

    public void Dispose() => _stop.Cancel();
}
