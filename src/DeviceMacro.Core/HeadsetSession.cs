using System.Collections.Concurrent;

namespace DeviceMacro.Core;

public interface IHeadsetFinder
{
    /// <summary>Opens the base station, or returns null. The problem is empty when none is connected.</summary>
    IHeadsetLink? Open(out string problem);
}

public interface IHeadsetLink : IDisposable
{
    string Name { get; }
    /// <summary>Windows can split the base station into parts that look alike. Only one of them answers.</summary>
    int Parts { get; }
    /// <summary>Comes on a thread of its own, from any of the parts.</summary>
    event Action<byte[]>? Report;
    event Action? Lost;
    void Start();
    void Write(int part, byte[] report);
}

/// <summary>What macro steps can do to the headset.</summary>
public interface IHeadsetControl
{
    /// <summary>The value <see cref="HeadsetSession.Next"/> goes to the next one, and starts over after the last.</summary>
    void Change(HeadsetChange what, int value);
}

/// <summary>
/// Keeps an Arctis Nova Pro Wireless connected through its base station.
/// It never sends the command that stores settings in the headset.
/// </summary>
public sealed class HeadsetSession : IDeviceSession, IHeadsetControl, IDisposable
{
    public const int Next = -1;
    const string NotFound = "Arctis Nova Pro Wireless not found. Check the USB cable of its base station.", Sleeping = "The headset is off. Turn it on.";
    static readonly TimeSpan Between = TimeSpan.FromSeconds(10);

    readonly IHeadsetFinder _finder;
    readonly Thread _thread;
    readonly AutoResetEvent _wake = new(false);
    readonly ConcurrentQueue<Action> _jobs = new();
    readonly BlockingCollection<byte[]> _answers = [];
    volatile HeadsetSettings _wanted;
    volatile bool _quit, _again, _lost, _off, _ask;

    // Used on the session's thread only.
    IHeadsetLink _link = null!;
    int _part;
    /// <summary>The profile's settings that were sent since the headset was switched on.</summary>
    HeadsetSettings _given = new();
    /// <summary>What the headset has now. Macros change this too, and it lasts until the profile's settings change.</summary>
    HeadsetSettings _now = new();
    int _reports;

    public string Device => DeviceIds.Headset;
    public event Action<SessionStatus>? StatusChanged;
    /// <summary>The batteries or the noise control changed.</summary>
    public event Action? StateChanged;
    /// <summary>Technical details for the log.</summary>
    public event Action<string>? Detail;

    public SessionStatus Status { get; private set; } = new(false, "Looking for the headset", false);
    /// <summary>Null while no base station is connected.</summary>
    public HeadsetState? State { get; private set; }

    public bool Off
    {
        get => _off;
        set { _off = value; _wake.Set(); }
    }

    public HeadsetSession(IHeadsetFinder finder, HeadsetSettings? wanted)
    {
        (_finder, _wanted) = (finder, wanted?.Copy() ?? new());
        _thread = new Thread(Loop) { IsBackground = true, Name = "Headset" };
    }

    public void Start() => _thread.Start();

    public void LookNow() => _wake.Set();

    public void Reconnect()
    {
        _again = true;
        _wake.Set();
    }

    public void SetUp(HeadsetSettings? wanted)
    {
        _wanted = wanted?.Copy() ?? new();
        _wake.Set();
    }

    public void SetNoise(NoiseControl mode) => Later(() => Send(NovaPro.Noise(mode)));
    public void SetTransparency(int level) => Later(() => Send(NovaPro.Transparency(level)));

    public void Change(HeadsetChange what, int value)
    {
        if (!Status.Connected) throw new InvalidOperationException("The headset is not connected.");
        Later(() =>
        {
            // Without a known value, "next" starts from the first one.
            int Pick(int? now, int least, int most) => value != Next ? Math.Clamp(value, least, most) : now is { } n && n < most ? n + 1 : least;
            switch (what)
            {
                case HeadsetChange.Noise: Send(NovaPro.Noise((NoiseControl)Pick((int?)State?.Noise, 0, 2))); break;
                case HeadsetChange.Equalizer: SendEqualizer(Pick(_now.Equalizer, 0, NovaPro.Custom), _wanted.Bands); break;
                case HeadsetChange.Sidetone: Send(NovaPro.Sidetone((_now.Sidetone = Pick(_now.Sidetone, 0, 3)).Value)); break;
                case HeadsetChange.Microphone: Send(NovaPro.Microphone((_now.Microphone = Pick(_now.Microphone, 1, 10)).Value)); break;
            }
        });
    }

    void Later(Action job)
    {
        if (!Status.Connected) return;
        _jobs.Enqueue(() => { job(); _ask = true; });
        _wake.Set();
    }

    void SetStatus(bool connected, string text, bool present)
    {
        var s = new SessionStatus(connected, text, present);
        if (s == Status) return;
        Status = s;
        StatusChanged?.Invoke(s);
    }

    void SetState(HeadsetState? now)
    {
        if (now == State) return;
        State = now;
        StateChanged?.Invoke();
    }

    void Loop()
    {
        while (!_quit)
        {
            if (_off)
            {
                SetStatus(false, SessionStatus.OffText, true);
                _wake.WaitOne();
                continue;
            }
            _again = false;
            IHeadsetLink? link = null;
            try
            {
                link = _finder.Open(out string problem);
                if (link == null) SetStatus(false, problem.Length > 0 ? problem : NotFound, problem.Length > 0);
                else Drive(link);
            }
            catch (Exception e)
            {
                Detail?.Invoke($"Headset connection failed: {e.Message}");
                SetStatus(false, $"Lost the headset: {e.Message}", Status.Present);
            }
            finally
            {
                link?.Dispose();
                _jobs.Clear();
                SetState(null);
            }
            if (!_quit && !_again && !_off) _wake.WaitOne(3000);
        }
    }

    void Drive(IHeadsetLink link)
    {
        (_link, _lost, _ask, _reports) = (link, false, false, 0);
        Forget();
        link.Report += OnReport;
        link.Lost += () => { _lost = true; _wake.Set(); };
        link.Start();
        if (FindPart() is not { } first)
        {
            if (!_lost) SetStatus(false, "The base station does not answer. Quit SteelSeries GG, or unplug the base station and plug it back in.", true);
            return;
        }
        Use(first);
        var asked = DateTime.UtcNow;
        while (!_quit && !_lost && !_off)
        {
            if (_again)
            {
                SetStatus(false, "Reconnecting", true);
                return;
            }
            if (Status.Connected)
            {
                while (_jobs.TryDequeue(out var job)) job();
                Give();
            }
            if (_ask || DateTime.UtcNow - asked > Between)
            {
                _ask = false;
                // A long gap means the PC slept, and the headset may have been off meanwhile.
                if (DateTime.UtcNow - asked > Between * 3) Forget();
                asked = DateTime.UtcNow;
                if (Ask() is { } state) Use(state);
                else if (!_lost) throw new IOException("The base station stopped answering.");
                continue;
            }
            _wake.WaitOne(1000);
        }
        if (_lost) SetStatus(false, "The base station was disconnected", false);
    }

    void Forget() => (_given, _now) = (new(), new());

    void Use(HeadsetState state)
    {
        SetState(state);
        // Switched off, the headset may forget what it was given.
        if (!state.On)
        {
            Forget();
            _jobs.Clear();
        }
        SetStatus(state.On, state.On ? _link.Name : Sleeping, true);
    }

    HeadsetState? FindPart()
    {
        for (_part = 0; _part < _link.Parts && !_lost; _part++)
        {
            try
            {
                if (Ask() is not { } state) continue;
                Detail?.Invoke($"Headset answers on part {_part + 1} of {_link.Parts}");
                return state;
            }
            catch (Exception e) when (e is IOException or TimeoutException) { Detail?.Invoke($"Headset part {_part + 1} takes no commands: {e.Message}"); }
        }
        return null;
    }

    HeadsetState? Ask()
    {
        while (_answers.TryTake(out _)) { }
        Send(NovaPro.AskStatus());
        return _answers.TryTake(out var r, 1000) ? NovaPro.ReadStatus(r) : null;
    }

    void Send(byte[] report) => _link.Write(_part, report);

    /// <summary>Sends the settings of the profile that changed. A setting that is gone from it stays as it was last.</summary>
    void Give()
    {
        var (now, had) = (_wanted, _given);
        if (ReferenceEquals(now, had)) return;
        _given = now;
        if (now.Equalizer is { } preset && (preset != had.Equalizer || preset == NovaPro.Custom && !BandsOf(now.Bands).SequenceEqual(BandsOf(had.Bands)))) SendEqualizer(preset, now.Bands);
        if (now.Sidetone is { } side && side != had.Sidetone) Send(NovaPro.Sidetone((_now.Sidetone = side).Value));
        if (now.Microphone is { } mic && mic != had.Microphone) Send(NovaPro.Microphone((_now.Microphone = mic).Value));
        if (now.AutoOff is { } off && off != had.AutoOff) Send(NovaPro.AutoOff(off));
        if (now.Light is { } light && light != had.Light) Send(NovaPro.Light(light));
    }

    static IReadOnlyList<int> BandsOf(List<int>? bands) => bands ?? [.. new int[NovaPro.BandCount]];

    void SendEqualizer(int preset, List<int>? bands)
    {
        _now.Equalizer = preset;
        Send(NovaPro.Preset(preset));
        if (preset == NovaPro.Custom) Send(NovaPro.Bands(BandsOf(bands)));
    }

    void OnReport(byte[] r)
    {
        lock (_kinds) Read(r); // each part has a reading thread of its own
    }

    void Read(byte[] r)
    {
        if (NovaPro.IsStatus(r))
        {
            if (_reports++ < 3) Detail?.Invoke($"Headset status: {Convert.ToHexString(r.AsSpan(0, 16))}");
            _answers.Add(r);
        }
        else if (NovaPro.IsChange(r))
        {
            if (_changes++ < 10) Detail?.Invoke($"Headset change: {Convert.ToHexString(r.AsSpan(0, Math.Min(8, r.Length)))}");
            _ask = true;
            _wake.Set();
        }
        // The volume wheel reports a lot, and each other kind is worth knowing once.
        else if (r.Length > 1 && _kinds.Add(r[0] << 8 | r[1])) Detail?.Invoke($"Headset report: {Convert.ToHexString(r.AsSpan(0, Math.Min(16, r.Length)))}");
    }

    int _changes;
    readonly HashSet<int> _kinds = [];

    public void Dispose()
    {
        _quit = true;
        _wake.Set();
        if (_thread.IsAlive) _thread.Join(3000);
    }
}
