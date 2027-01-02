namespace DeviceMacro.Core;

/// <summary>How strong the low, middle and high sounds are that the computer plays now. It listens only while somebody asks, and keeps nothing.</summary>
public sealed class SoundMeter(IAudioFinder audio) : IDisposable
{
    public const int Count = 16;
    const int Rate = 48000, Size = 2048, Step = 1024, IdleMs = 3000;
    const double Lowest = 40, Highest = 14000, QuietDb = 48, FallPerSecond = 2.2;

    readonly AutoResetEvent _wake = new(false);
    readonly CancellationTokenSource _quit = new();
    volatile double[] _bands = [];
    long _asked;
    Thread? _thread;

    /// <summary>It can't be listened to, and why. Told once for each reason.</summary>
    public event Action<string>? Problem;
    string _told = "";

    public IReadOnlyList<double> Bands
    {
        get
        {
            Interlocked.Exchange(ref _asked, Environment.TickCount64);
            if (_thread == null)
                lock (_wake)
                    if (_thread == null && !_quit.IsCancellationRequested)
                    {
                        _thread = new Thread(Loop) { IsBackground = true, Name = "Sound meter" };
                        _thread.Start();
                    }
            _wake.Set();
            return _bands;
        }
    }

    bool Wanted => !_quit.IsCancellationRequested && Environment.TickCount64 - Interlocked.Read(ref _asked) < IdleMs;

    void Loop()
    {
        while (!_quit.IsCancellationRequested)
        {
            try { if (Wanted) Listen(); }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                if (e.Message != _told) Problem?.Invoke(_told = e.Message);
                // The output may have been changed or unplugged.
                _quit.Token.WaitHandle.WaitOne(2000);
            }
            _bands = [];
            if (!Wanted) _wake.WaitOne();
        }
    }

    void Listen()
    {
        using var input = audio.Open(new("", true), Rate);
        var bars = new SoundBars(Rate, Size, Count, Lowest, Highest);
        float[] block = new float[Step], window = new float[Size];
        while (Wanted)
        {
            input.Read(block, _quit.Token);
            _told = "";
            Array.Copy(window, Step, window, 0, Size - Step);
            block.CopyTo(window, Size - Step);
            _bands = bars.Next(window, (double)Step / Rate);
        }
    }

    /// <summary>Turns sound into bars that jump up at once and fall slowly.</summary>
    internal sealed class SoundBars(int rate, int size, int count, double lowest, double highest)
    {
        readonly Fft _fft = new(size);
        readonly double[] _hann = Fft.Hann(size), _power = new double[size / 2 + 1];
        double[] _last = new double[count];
        /// <summary>The loudest of the latest times, so that quiet music fills the bars too.</summary>
        double _top = -30;

        public double[] Next(ReadOnlySpan<float> samples, double seconds)
        {
            _fft.Power(samples, _hann, _power);
            var db = new double[count];
            for (int i = 0; i < count; i++)
            {
                double At(int edge) => lowest * Math.Pow(highest / lowest, edge / (double)count) * size / rate;
                int from = Math.Max(1, (int)At(i)), to = Math.Min(_power.Length - 1, Math.Max(from + 1, (int)At(i + 1)));
                double most = 0;
                for (int k = from; k < to; k++) most = Math.Max(most, _power[k]);
                // A full sine gives 0. High sounds have less strength in all music, so they are lifted.
                db[i] = 10 * Math.Log10(most * 16 / ((double)size * size) + 1e-12) + i * 1.2;
            }
            _top = Math.Max(Math.Max(db.Max(), -45), _top - 4 * seconds);
            var now = new double[count];
            for (int i = 0; i < count; i++) now[i] = Math.Max(Math.Clamp(1 - (_top - db[i]) / QuietDb, 0, 1), _last[i] - FallPerSecond * seconds);
            return _last = now;
        }
    }

    public void Dispose()
    {
        _quit.Cancel();
        _wake.Set();
        _thread?.Join(1000);
    }
}
