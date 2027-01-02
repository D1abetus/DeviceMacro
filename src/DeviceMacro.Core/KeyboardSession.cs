using System.Collections.Concurrent;

namespace DeviceMacro.Core;

/// <summary>An open connection to the keyboard. Reports arrive on background threads.</summary>
public interface IKeyboardLink : IDisposable
{
    string Name { get; }
    event Action<byte[]>? Report;
    event Action? Lost;
    void Start();
    void Write(byte[] packet);
}

public interface IKeyboardFinder : IUnitFinder<IKeyboardLink>
{
    /// <summary>True when the last <see cref="IUnitFinder{T}.Open"/> saw the keyboard, even if it could not be used.</summary>
    bool Present { get; }
}

/// <summary>Present means that the device is plugged in, even if it can't be used right now.</summary>
public sealed record SessionStatus(bool Connected, string Text, bool Present)
{
    public const string OffText = "Disabled. Other programs can use it.";
}

/// <summary>What every session of a device has.</summary>
public interface IDeviceSession : IDisposable
{
    void Start();
    /// <summary>Gives the device its buttons and settings. Those with a form of their own have another way.</summary>
    void SetUp(DeviceSetup setup) { }
    /// <summary>One of <see cref="DeviceIds"/>.</summary>
    string Device { get; }
    SessionStatus Status { get; }
    event Action<SessionStatus>? StatusChanged;
    /// <summary>Lets go of the device, gives it back its own settings and leaves it to other programs until this is false again.</summary>
    bool Off { get; set; }
    void Reconnect();
    /// <summary>The device may have come. Only ends the wait for it: one that is in use or just connecting is not disturbed.</summary>
    void LookNow();
}

/// <summary>Keeps the keyboard connected, plays its lights and turns G-key presses into macros.</summary>
public sealed class KeyboardSession : IDeviceSession, IDisposable
{
    static readonly int[] BrightnessSteps = [100, 66, 33, 0];

    readonly IKeyboardFinder _finder;
    readonly KeyboardModel _model;
    readonly MacroPlayer _player;
    readonly Thread _thread;
    readonly AutoResetEvent _wake = new(false);
    readonly HashSet<int> _held = [];
    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    volatile DeviceSetup _setup;
    volatile string? _firmware;
    int _reports;
    readonly ConcurrentQueue<(Action<KeyboardMemory> Run, TaskCompletionSource Done)> _jobs = new();
    readonly BlockingCollection<byte[]> _replies = [];
    volatile bool _working, _quit, _lost, _again, _keyModeChanged, _winLocked, _off, _aside;

    public string Device { get; }
    public bool Off
    {
        get => _off;
        set { _off = value; _wake.Set(); }
    }

    /// <summary>
    /// While this is true, the ordinary keys type as usual although something is set on them. G-keys go on working.
    /// For the lock screen of Windows, where a macro could not type the password, and for windows that ask for keys.
    /// </summary>
    public bool KeysAside
    {
        get => _aside;
        set
        {
            if (_aside == value) return;
            _aside = value;
            if (TakesKeys(_setup)) _keyModeChanged = true;
            _wake.Set();
        }
    }

    static bool TakesKeys(DeviceSetup setup) => setup.Buttons.Keys.Any(KeyMap.IsKey);
    /// <summary>Whether something is set on an ordinary key, so that the keyboard tells it to this app alone.</summary>
    bool IsTaken(string id) => KeyMap.IsKey(id) && !_aside && _setup.Buttons.ContainsKey(id);
    bool IsAppKey(int k) => _model.IsAppKey(k) || KeyMap.KeyAt(k) is { } id && IsTaken(id);

    /// <summary>The rings of the ripple effect, which the picture of the keyboard shows too.</summary>
    public Ripples Ripples { get; } = new();

    /// <summary>What macros have changed in the lights.</summary>
    public LightPaint Paint { get; } = new();
    /// <summary>What the music effect and the meters show.</summary>
    public ILightFeed? Feed { get; init; }

    /// <summary>A macro changes the lights.</summary>
    public void Light(LightStep what, IReadOnlyList<string>? keys, Rgb color, int ms, int times)
    {
        Paint.Do(what, keys, color, ms, times);
        _wake.Set();
    }

    /// <summary>A key went down. It sends out a ring when that effect is on.</summary>
    public void Ripple(string keyId)
    {
        var light = _setup.Lighting;
        if (!light.FollowsKeys || KeyMap.All.FirstOrDefault(k => k.Id == keyId) is not { } key) return;
        if (!Rgb.TryParse(light.RippleColor, out var color)) color = new(255, 255, 255);
        Ripples.Add(key.X + key.W / 2, key.Y + key.H / 2, color);
        _wake.Set();
    }

    public event Action<SessionStatus>? StatusChanged;
    public event Action? ProfileKeyPressed;
    /// <summary>The keyboard's own brightness key was pressed; carries the new brightness.</summary>
    public event Action<int>? BrightnessChanged;
    public event Action<bool>? WinLockChanged;
    public event Action<string>? GKeyPressed;

    public SessionStatus Status { get; private set; } = new(false, "Looking for the keyboard", false);

    public KeyboardSession(IKeyboardFinder finder, MacroPlayer player, DeviceSetup setup, KeyboardModel? model = null, string? device = null)
    {
        _model = model ?? KeyboardModel.Platinum;
        Device = device ?? _model.Device;
        _finder = finder;
        _player = player;
        _setup = setup;
        _thread = new Thread(Loop) { IsBackground = true, Name = "Keyboard" };
    }

    public void Start() => _thread.Start();

    public void LookNow() => _wake.Set();

    /// <summary>Closes the keyboard and sets it up again from the start.</summary>
    public void Reconnect()
    {
        _again = true;
        _wake.Set();
    }

    public void SetUp(DeviceSetup setup)
    {
        var old = _setup;
        _setup = setup;
        if (!old.Buttons.Keys.Where(KeyMap.IsKey).ToHashSet().SetEquals(setup.Buttons.Keys.Where(KeyMap.IsKey))) _keyModeChanged = true;
        _wake.Set();
    }

    /// <summary>Runs work on the keyboard's memory. The lights stand still meanwhile, because both use the same buffer.</summary>
    public Task UseMemory(Action<KeyboardMemory> work)
    {
        if (!Status.Connected) return Task.FromException(new KeyboardMemoryException("Connect the keyboard first."));
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _jobs.Enqueue((work, done));
        _wake.Set();
        return done.Task;
    }

    /// <summary>What the keyboard's memory holds, to help when a keyboard behaves differently.</summary>
    public event Action<string>? MemoryDetail;

    void RunJobs(IKeyboardLink link)
    {
        while (_jobs.TryDequeue(out var job))
        {
            _working = true;
            try
            {
                job.Run(new KeyboardMemory(link.Write, p => Ask(link, p), Thread.Sleep, text => MemoryDetail?.Invoke(text)));
                job.Done.SetResult();
            }
            catch (Exception e) { job.Done.SetException(e); }
            finally { _working = false; }
        }
    }

    byte[]? Ask(IKeyboardLink link, byte[] packet)
    {
        while (_replies.TryTake(out _)) { }
        link.Write(packet);
        return _replies.TryTake(out var reply, 5000) ? reply : null;
    }

    void SetStatus(bool connected, string text, bool present = true)
    {
        var s = new SessionStatus(connected, text, present);
        if (s == Status) return;
        Status = s;
        StatusChanged?.Invoke(s);
    }

    void Loop()
    {
        while (!_quit)
        {
            if (_off)
            {
                SetStatus(false, SessionStatus.OffText);
                _wake.WaitOne();
                continue;
            }
            IKeyboardLink? link = null;
            string reason;
            try { link = _finder.Open(out reason); }
            catch (Exception e) { reason = e.Message; }
            if (link == null)
            {
                SetStatus(false, reason, _finder.Present);
                _again = false;
                _wake.WaitOne(2000);
                continue;
            }
            try { Drive(link); }
            catch (Exception e) { SetStatus(false, $"Lost the keyboard: {e.Message}"); }
            finally
            {
                link.Dispose();
                while (_jobs.TryDequeue(out var job)) job.Done.SetException(new KeyboardMemoryException("The keyboard was disconnected. Nothing was changed."));
                _player.StopAll(Device);
                lock (_held) _held.Clear();
            }
            if (!_quit && !_again && !_off) _wake.WaitOne(1000);
        }
    }

    void Drive(IKeyboardLink link)
    {
        _lost = false;
        _again = false;
        _firmware = null;
        _reports = 0;
        _keyModeChanged = false;
        link.Report += r => OnReport(link, r);
        link.Lost += () => { _lost = true; _wake.Set(); };
        link.Start();

        link.Write(Protocol.AskFirmware());
        link.Write(Protocol.SpecialKeysSoftware());
        Thread.Sleep(30);
        SendKeyMode(link);
        ShowConnected(link);

        var leds = new Rgb[Protocol.LedCount];
        var last = new Rgb[Protocol.LedCount];
        bool first = true;
        var seen = DateTime.UtcNow;
        while (!_quit && !_lost && !_off)
        {
            // This loop runs at least once a second. A long gap means the PC slept, and the keyboard forgot its setup.
            if (DateTime.UtcNow - seen > TimeSpan.FromSeconds(10)) _again = true;
            if (_again)
            {
                SetStatus(false, "Reconnecting");
                return;
            }
            if (!_jobs.IsEmpty)
            {
                RunJobs(link);
                first = true;
            }
            seen = DateTime.UtcNow;
            if (_keyModeChanged)
            {
                _keyModeChanged = false;
                SendKeyMode(link);
                first = true;
            }
            var light = _setup.Lighting;
            LightRenderer.Render(light, _clock.Elapsed.TotalSeconds, leds, Ripples, Feed, Paint);
            if (first || !leds.AsSpan().SequenceEqual(last))
            {
                foreach (var p in _model.Colors(leds))
                {
                    link.Write(p);
                    if (_model.Pause > 0) Thread.Sleep(_model.Pause);
                }
                leds.CopyTo(last, 0);
                first = false;
            }
            _wake.WaitOne(LightRenderer.Changes(light, Ripples, Paint) ? _model.Frame : 1000);
        }

        if (_lost)
        {
            SetStatus(false, "Keyboard disconnected");
            return;
        }
        // Give the keyboard back to its own stored settings. It needs the command twice.
        foreach (var p in Protocol.HardwareKeyInput()) link.Write(p);
        link.Write(Protocol.LightingSoftware());
        for (int i = 0; i < 2; i++)
        {
            link.Write(Protocol.SpecialKeysHardware());
            Thread.Sleep(30);
        }
    }

    void SendKeyMode(IKeyboardLink link)
    {
        foreach (var p in Protocol.SoftwareKeyInput(_winLocked, IsAppKey)) link.Write(p);
        link.Write(Protocol.LightingSoftware());
        Thread.Sleep(30);
        // A key that is a plain one again does not tell this app when it is let go.
        int[] gone;
        lock (_held)
        {
            gone = [.. _held.Where(k => !IsAppKey(k))];
            _held.ExceptWith(gone);
        }
        foreach (int k in gone) Release(k);
    }

    void ShowConnected(IKeyboardLink link) =>
        SetStatus(true, _firmware is { } fw ? $"{link.Name}, firmware {fw}" : link.Name);

    /// <summary>The start of the first few reports, to help when a keyboard behaves differently. No typing passes here.</summary>
    public event Action<string>? ReportSeen;

    void Release(int key)
    {
        if (_model.Key(key) is { } id) _player.Release(MacroPlayer.Slot(Device, id));
    }

    void OnReport(IKeyboardLink link, byte[] report)
    {
        if (!TakesKeys(_setup) && Interlocked.Increment(ref _reports) <= 5) ReportSeen?.Invoke($"{report.Length} bytes: {Convert.ToHexString(report.AsSpan(0, Math.Min(24, report.Length)))}");
        if (_working && Protocol.IsReply(report)) _replies.Add(Protocol.Body(report).ToArray());
        if (Protocol.TryReadFirmware(report, out var fw))
        {
            _firmware = fw.Version;
            if (Status.Connected) ShowConnected(link);
            return;
        }
        var now = new HashSet<int>();
        if (!Protocol.TryReadKeys(report, now)) return;
        int[] pressed, released;
        lock (_held)
        {
            pressed = now.Where(k => !_held.Contains(k)).ToArray();
            released = _held.Where(k => !now.Contains(k)).ToArray();
            _held.Clear();
            _held.UnionWith(now);
        }
        foreach (int k in released) Release(k);
        foreach (int k in pressed) OnPressed(k);
    }

    void OnPressed(int key)
    {
        if (_winLocked && KeyMap.IsWindowsKey(key)) return;
        if (_model.Key(key) is { } id && (_model.Button(key) != null || IsTaken(id)))
        {
            Ripple(id);
            GKeyPressed?.Invoke(id);
            if (_setup.Buttons.GetValueOrDefault(id) is { } macro) _player.Press(MacroPlayer.Slot(Device, id), macro);
        }
        else if (key == KeyMap.ProfileKey) ProfileKeyPressed?.Invoke();
        else if (key == KeyMap.BrightnessKey)
        {
            int current = _setup.Lighting.Brightness;
            int next = BrightnessSteps.FirstOrDefault(b => b < current, 100);
            BrightnessChanged?.Invoke(next);
        }
        else if (key == KeyMap.WinLockKey)
        {
            _winLocked = !_winLocked;
            _keyModeChanged = true;
            WinLockChanged?.Invoke(_winLocked);
            _wake.Set();
        }
    }

    public void Dispose()
    {
        _quit = true;
        _wake.Set();
        if (_thread.IsAlive) _thread.Join(_working ? 60_000 : 3000); // never leave the keyboard's memory half written
    }
}
