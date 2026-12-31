namespace DeviceMacro.Core;

/// <summary>
/// What the sessions of simple Logitech devices share: finding the device on its cable or behind a receiver, keeping it connected,
/// its battery, and turning its buttons into macros. The derived class knows the models and the commands.
/// </summary>
/// <param name="noun">What the device is called in messages.</param>
/// <param name="places">How many devices the receiver can have.</param>
public abstract class HidppSession(IMouseFinder finder, MacroPlayer player, DeviceSetup setup, string device, string noun, string notFound, int places) : IDeviceSession, IDisposable
{
    const ushort WirelessStatus = 0x1D4B, BatteryState = 0x1004, BatteryVolts = 0x1001, OldBattery = 0x1000;

    readonly AutoResetEvent _wake = new(false);
    /// <summary>Models behind a receiver that are other devices, so that they are never asked for their name again.</summary>
    readonly HashSet<int> _others = [];
    readonly HashSet<string> _down = [];
    Thread? _thread;
    volatile DeviceSetup _setup = setup;
    volatile bool _quit, _again, _lost, _changed, _reset, _off;
    byte _wireless, _battery, _volts, _oldBattery;
    /// <summary>For how many milliseconds a charge that was read is good enough.</summary>
    internal static long BatteryEvery { get; set; } = 30 * 60 * 1000;
    long _batteryRead;
    volatile bool _askBattery;
    int _reports;

    public string Device => device;
    public bool Off
    {
        get => _off;
        set { _off = value; _wake.Set(); }
    }

    public event Action<SessionStatus>? StatusChanged;
    /// <summary>Only for buttons that report to the app, which they do when something is set on them.</summary>
    public event Action<string>? ButtonPressed;
    public event Action? BatteryChanged;
    /// <summary>Technical details for the log.</summary>
    public event Action<string>? Detail;

    public SessionStatus Status { get; private set; } = new(false, $"Looking for the {noun}", false);
    /// <summary>Null while it is not known.</summary>
    public BatteryLevel? Battery { get; private set; }

    protected DeviceSetup Setup => _setup;
    protected abstract string ModelName { get; }
    protected abstract string WakeUp { get; }
    /// <summary>Whether this id belongs to one of the models, or null when only the name can tell. Remembers the model.</summary>
    protected abstract bool? Knows(int product);
    protected abstract bool Knows(string name);
    /// <summary>False for a device from before HID++ 2.0, which has no features and can't tell its name.</summary>
    protected virtual bool HasFeatures => true;
    /// <summary>Finds what the device has.</summary>
    protected abstract void Learn(HidppChannel device);
    /// <summary>Makes the device what the setup asks for. An empty setup hands everything back.</summary>
    protected abstract void Apply(HidppChannel device, DeviceSetup setup);
    /// <summary>The device has forgotten its setup.</summary>
    protected abstract void Forget();
    /// <summary>The device is gone or let go.</summary>
    protected virtual void Released() { }
    protected abstract void OnEvent(byte feature, int number, byte[] data);
    protected virtual BatteryLevel? AskBattery(HidppChannel device) =>
        _battery != 0 ? BatteryLevel.Read(device.Call(_battery, 1)) : _volts != 0 ? BatteryLevel.ReadVolts(device.Call(_volts, 0)) : _oldBattery != 0 ? BatteryLevel.ReadOld(device.Call(_oldBattery, 0)) : null;

    protected void Say(string detail) => Detail?.Invoke(detail);

    public void Start()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = $"Logitech {noun}" };
        _thread.Start();
    }

    public void LookNow() => _wake.Set();

    public void Reconnect()
    {
        _again = true;
        _wake.Set();
    }

    public void SetUp(DeviceSetup now)
    {
        _setup = now;
        _changed = true;
        _wake.Set();
    }

    void SetStatus(SessionStatus s)
    {
        if (s == Status) return;
        Status = s;
        StatusChanged?.Invoke(s);
    }

    protected void SetBattery(BatteryLevel? now)
    {
        if (now == Battery) return;
        Battery = now;
        BatteryChanged?.Invoke();
    }

    void Loop()
    {
        while (!_quit)
        {
            if (_off)
            {
                SetStatus(new(false, SessionStatus.OffText, true));
                _wake.WaitOne();
                continue;
            }
            _again = false;
            IReadOnlyList<IHidppLink> links = [];
            try
            {
                links = finder.Open(out string problem);
                var found = new SessionStatus(false, problem.Length > 0 ? problem : notFound, problem.Length > 0);
                foreach (var link in links)
                {
                    if (_quit) break;
                    var s = Use(link);
                    if (s.Present) { found = s; break; }
                }
                SetStatus(found);
            }
            catch (Exception e) { SetStatus(new(false, $"Lost the {noun}: {e.Message}", Status.Present)); }
            finally
            {
                foreach (var l in links) l.Dispose();
            }
            if (!_quit && !_again && !_off) _wake.WaitOne(3000);
        }
    }

    /// <summary>Uses the device behind this link for as long as it lasts, then says why it ended.</summary>
    SessionStatus Use(IHidppLink link)
    {
        _lost = false;
        link.Lost += () => { _lost = true; _wake.Set(); };
        bool started = false;
        foreach (int place in link.Place is { } only ? [only] : link.IsReceiver ? Enumerable.Range(1, places) : [HidppChannel.Cable])
        {
            var channel = new HidppChannel(link, (byte)place);
            link.Report += channel.OnReport;
            if (!started) link.Start();
            started = true;
            bool ours = !link.IsReceiver;
            if (ours) Knows(link.Product);
            try
            {
                int? model = link.IsReceiver ? channel.PairedModel() : null;
                // An empty place in a receiver that has room for many.
                if (link.IsReceiver && model == null && places > 2) continue;
                if (model is { } id)
                {
                    if (_others.Contains(id) || Knows(id) is false) continue;
                    ours = Knows(id) is true;
                }
                if (HasFeatures && !Knows(channel.ReadName()))
                {
                    if (model is { } other) _others.Add(other);
                    continue;
                }
                ours = true;
                Drive(link, channel);
                return new(false, _lost ? $"The {noun} was disconnected" : "Reconnecting", true);
            }
            catch (HidppException e) when (e.Unreachable)
            {
                if (ours) return new(false, link.IsReceiver ? $"The {noun} is asleep or off. {WakeUp}" : $"The {noun} did not answer.", true);
            }
            catch (HidppException e)
            {
                Say(e.Message);
                if (ours) return new(false, e.Message, true);
            }
            finally { link.Report -= channel.OnReport; }
        }
        return new(false, notFound, false);
    }

    void Drive(IHidppLink link, HidppChannel channel)
    {
        Forget();
        _down.Clear();
        _reports = 0;
        (_wireless, _battery, _volts, _oldBattery) = (0, 0, 0, 0);
        if (HasFeatures)
        {
            _wireless = channel.FeatureIndex(WirelessStatus);
            _battery = channel.FeatureIndex(BatteryState);
            if (_battery == 0) _volts = channel.FeatureIndex(BatteryVolts);
            if (_battery == 0 && _volts == 0) _oldBattery = channel.FeatureIndex(OldBattery);
        }
        Learn(channel);

        channel.Event += Hear;
        channel.LinkChanged += here => { if (here) _reset = true; else _again = true; _wake.Set(); };
        try
        {
            _reset = _changed = false;
            Apply(channel, _setup);
            ReadBattery(channel);
            SetStatus(new(true, $"{ModelName}, {(link.IsReceiver ? "wireless" : "cable")}", true));
            var seen = DateTime.UtcNow;
            while (!_quit && !_lost && !_off)
            {
                // A long gap means the PC slept, and the device may have forgotten its setup.
                if (DateTime.UtcNow - seen > TimeSpan.FromSeconds(10)) _reset = true;
                seen = DateTime.UtcNow;
                if (link.IsReceiver && finder.CablePresent) _again = true;
                if (_again) return;
                if (_reset)
                {
                    _reset = false;
                    LetGo();
                    Forget();
                    _changed = true;
                    ReadBattery(channel);
                }
                if (_askBattery)
                {
                    _askBattery = false;
                    ReadBattery(channel);
                }
                if (_changed)
                {
                    _changed = false;
                    Apply(channel, _setup);
                }
                _wake.WaitOne(1000);
            }
            if ((_quit || _off) && !_lost) Apply(channel, DeviceSetup.Empty);
        }
        catch (HidppException e) when (_quit || _off) { Say($"The {noun} was not handed back: {e.Message}"); }
        finally
        {
            channel.Event -= Hear;
            LetGo();
            Released();
            SetBattery(null);
        }
    }

    void ReadBattery(HidppChannel channel)
    {
        _batteryRead = Environment.TickCount64;
        try { if (AskBattery(channel) is { } level) SetBattery(level); }
        catch (HidppException e) when (!e.Unreachable) { Say($"Battery not read: {e.Message}"); }
    }

    void Hear(byte feature, int number, byte[] data)
    {
        if (Interlocked.Increment(ref _reports) <= 5) Say($"{ModelName} event {feature}/{number}: {Convert.ToHexString(data)}");
        if (feature != 0 && feature == _wireless)
        {
            // The device was off and has forgotten its setup.
            _reset = true;
            _wake.Set();
        }
        else if (feature != 0 && number == 0 && feature == _battery) SetBattery(BatteryLevel.Read(data));
        else if (feature != 0 && number == 0 && feature == _volts) SetBattery(BatteryLevel.ReadVolts(data));
        else if (feature != 0 && number == 0 && feature == _oldBattery) SetBattery(BatteryLevel.ReadOld(data));
        else OnEvent(feature, number, data);
    }

    protected void LetGo()
    {
        lock (_down) _down.Clear();
        player.StopAll(device);
    }

    /// <summary>A report tells which buttons of one group are down now, the first in the lowest bit.</summary>
    protected void Hold(IReadOnlyList<string> group, int bits)
    {
        for (int i = 0; i < group.Count; i++) Hold(group[i], (bits >> i & 1) != 0);
    }

    protected void Hold(string id, bool down)
    {
        lock (_down)
            if (id.Length == 0 || (down ? !_down.Add(id) : !_down.Remove(id))) return;
        // Not every device tells about its battery by itself, and one that is in use is awake to answer.
        if (Environment.TickCount64 - _batteryRead > BatteryEvery)
        {
            _askBattery = true;
            _wake.Set();
        }
        string slot = MacroPlayer.Slot(device, id);
        if (down) ButtonPressed?.Invoke(id);
        else player.Release(slot);
        if (_setup.Buttons.TryGetValue(id, out var macro))
        {
            if (down && macro != null) player.Press(slot, macro);
        }
        else Default(id, down);
    }

    /// <summary>What a button does here when nothing is set on it but the device has given it to this app.</summary>
    protected virtual void Default(string id, bool down) { }

    public virtual void Dispose()
    {
        _quit = true;
        _wake.Set();
        if (_thread is { IsAlive: true }) _thread.Join(3000);
        GC.SuppressFinalize(this);
    }
}
