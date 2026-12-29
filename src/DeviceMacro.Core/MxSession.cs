using System.Collections.Concurrent;

namespace DeviceMacro.Core;

/// <summary>
/// Keeps an MX Master connected, over Bluetooth or a receiver, and turns its buttons into macros.
/// It changes only the mouse's working state, so switching the mouse off undoes everything.
/// </summary>
public sealed class MxSession : IDeviceSession, IDisposable
{
    const ushort ButtonControl = 0x1B04, Dpi = 0x2201, Wheel = 0x2121, ThumbWheel = 0x2150, WirelessStatus = 0x1D4B, BatteryState = 0x1004, OldBattery = 0x1000;
    const int Divertable = 0x20;
    const string NotFound = "MX Master not found. Check its Bluetooth connection or receiver.", Asleep = "The mouse is asleep, off or used by another computer. Move it to wake it up.";

    /// <summary>One of the two wheels, which can turn for Windows or for this app.</summary>
    sealed class Turning(string plus, string minus, Action<int> scroll)
    {
        /// <summary>The buttons that stand for turning it in the positive and negative direction.</summary>
        public readonly string Plus = plus, Minus = minus;
        public readonly Action<int> Scroll = scroll;
        public byte Feature;
        /// <summary>How many counts make one notch.</summary>
        public int PerNotch = 1;
        /// <summary>Positive counts mean the minus button.</summary>
        public bool Reversed;
        /// <summary>The mouse scrolls the other way around by its own setting.</summary>
        public bool ScrollsReversed;
        public int Counts;
        public volatile bool Taken;
    }

    readonly IMouseFinder _finder;
    readonly MacroPlayer _player;
    readonly Thread _thread;
    readonly AutoResetEvent _wake = new(false);
    readonly ConcurrentQueue<Action> _jobs = new();
    readonly Turning _main, _thumb;
    /// <summary>Models behind a receiver that turned out to be other mice, so that they are asked only once.</summary>
    readonly HashSet<int> _others = [];
    volatile DeviceSetup _setup;
    volatile bool _quit, _again, _lost, _changed, _reset, _off;

    public string Device => DeviceIds.MxMaster4;
    public bool Off
    {
        get => _off;
        set { _off = value; _wake.Set(); }
    }

    // State of the connected mouse. Set up on the session's thread, read when reports arrive.
    HidppChannel _mouse = null!;
    byte _buttons, _dpi, _wireless, _battery, _oldBattery, _wheelMode, _thumbInvert;
    /// <summary>The buttons that this mouse lets programs take.</summary>
    HashSet<ushort> _codes = [];
    /// <summary>Which buttons report to this app instead of Windows. A button that is missing has not been looked at.</summary>
    readonly Dictionary<ushort, bool> _taken = [];
    HashSet<ushort> _down = [];
    /// <summary>The speed the mouse had before this app changed it.</summary>
    int? _ownDpi;
    int? _givenDpi;
    /// <summary>A macro has changed the speed.</summary>
    bool _macroDpi;
    int _reports;

    public event Action<SessionStatus>? StatusChanged;
    /// <summary>Only buttons with something set on them report to the app.</summary>
    public event Action<string>? ButtonPressed;
    public event Action? BatteryChanged;
    /// <summary>Technical details for the log.</summary>
    public event Action<string>? Detail;

    public SessionStatus Status { get; private set; } = new(false, "Looking for the mouse", false);
    /// <summary>Null while it is not known.</summary>
    public BatteryLevel? Battery { get; private set; }
    /// <summary>The mouse's own speed, or null while it is not known.</summary>
    public int? OwnDpi => _ownDpi;

    /// <summary>The mouse that was seen last.</summary>
    public MxModel Model { get; private set; } = MxMaster4.Four;
    /// <summary>The highest speed of the mouse.</summary>
    public int MostDpi { get; private set; } = MxMaster4.MostDpi;

    public MxSession(IMouseFinder finder, MacroPlayer player, IInputSender sender, DeviceSetup setup)
    {
        (_finder, _player, _setup) = (finder, player, setup);
        _main = new(MxMaster4.WheelUp, MxMaster4.WheelDown, by => sender.Scroll(by, 0));
        // Turning the thumb wheel forward scrolls to the left.
        _thumb = new(MxMaster4.ThumbForward, MxMaster4.ThumbBack, by => sender.Scroll(0, -by));
        _thread = new Thread(Loop) { IsBackground = true, Name = "MX Master" };
    }

    public void Start() => _thread.Start();

    public void Reconnect()
    {
        _again = true;
        _wake.Set();
    }

    public void SetUp(DeviceSetup setup)
    {
        _setup = setup;
        _changed = true;
        _wake.Set();
    }

    /// <summary>Changes the speed until something else changes it.</summary>
    public void ChangeDpi(int dpi)
    {
        if (!Status.Connected) throw new InvalidOperationException("The mouse is not connected.");
        _jobs.Enqueue(() =>
        {
            SetDpi(MxMaster4.Speed(dpi));
            _macroDpi = true;
        });
        _wake.Set();
    }

    void SetStatus(SessionStatus s)
    {
        if (s == Status) return;
        Status = s;
        StatusChanged?.Invoke(s);
    }

    void SetBattery(BatteryLevel? now)
    {
        if (now == Battery) return;
        Battery = now;
        BatteryChanged?.Invoke();
    }

    /// <summary>One part that the mouse refuses must not keep the others from working.</summary>
    void Try(string what, Action a)
    {
        try { a(); }
        catch (HidppException e) when (!e.Unreachable) { Detail?.Invoke($"MX Master: {what} failed: {e.Message}"); }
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
                links = _finder.Open(out string problem);
                var found = new SessionStatus(false, problem.Length > 0 ? problem : NotFound, problem.Length > 0);
                // Windows lists a paired Bluetooth mouse also while the mouse uses the receiver, so every way is tried.
                foreach (var link in links)
                {
                    if (_quit) break;
                    var s = Use(link, out bool worked);
                    if (s.Present) found = s;
                    if (worked) break;
                }
                SetStatus(found);
            }
            catch (Exception e) { SetStatus(new(false, $"Lost the mouse: {e.Message}", Status.Present)); }
            finally
            {
                foreach (var l in links) l.Dispose();
            }
            if (!_quit && !_again && !_off) _wake.WaitOne(3000);
        }
    }

    /// <summary>Uses the mouse behind this link for as long as it lasts, then says why it ended.</summary>
    SessionStatus Use(IHidppLink link, out bool worked)
    {
        worked = _lost = false;
        link.Lost += () => { _lost = true; _wake.Set(); };
        bool started = false;
        var result = new SessionStatus(false, NotFound, false);
        foreach (byte place in link.IsReceiver ? new byte[] { 1, 2, 3, 4, 5, 6 } : [HidppChannel.Cable])
        {
            if (_quit || _lost) break;
            var channel = new HidppChannel(link, place);
            link.Report += channel.OnReport;
            bool ours = !link.IsReceiver;
            if (ours && MxMaster4.ByProduct(link.Product) is { } known) Model = known;
            try
            {
                if (!started) link.Start();
                started = true;
                int? model = null;
                if (link.IsReceiver)
                {
                    var paired = channel.BoltModel();
                    if (paired is { Kind: not 2 }) continue;
                    // A Unifying receiver answers only to its own question.
                    model = paired?.Model ?? channel.PairedModel();
                    if (model is { } other && (_others.Contains(other) || other is Marathon.Old or Marathon.New)) continue;
                    if (model is { } m && MxMaster4.ByProduct(m) is { } seen) (ours, Model) = (true, seen);
                }
                string name = channel.ReadName();
                if (MxMaster4.ByName(name) is not { } mx)
                {
                    if (model is { } id) _others.Add(id);
                    continue;
                }
                ours = true;
                Model = mx;
                Drive(link, channel, mx.Name, ref worked);
                return new(false, _lost ? "Mouse disconnected" : "Reconnecting", true);
            }
            catch (Exception e) when (e is HidppException or IOException or TimeoutException)
            {
                // A Bluetooth mouse that is away can't be written to at all.
                bool away = e is not HidppException { Unreachable: false };
                if (!away) Detail?.Invoke(e.Message);
                if (ours) result = new(false, away ? Asleep : e.Message, true);
                if (worked) return result;
            }
            finally { link.Report -= channel.OnReport; }
        }
        return result;
    }

    void Drive(IHidppLink link, HidppChannel mouse, string name, ref bool worked)
    {
        _mouse = mouse;
        _jobs.Clear();
        Forget();
        _reports = 0;
        _buttons = mouse.FeatureIndex(ButtonControl);
        _dpi = mouse.FeatureIndex(Dpi);
        _main.Feature = mouse.FeatureIndex(Wheel);
        _thumb.Feature = mouse.FeatureIndex(ThumbWheel);
        _wireless = mouse.FeatureIndex(WirelessStatus);
        _battery = mouse.FeatureIndex(BatteryState);
        _oldBattery = _battery == 0 ? mouse.FeatureIndex(OldBattery) : (byte)0;
        if (_buttons == 0) throw new HidppException($"{name} does not let programs use its buttons.", false);
        ReadAbilities();

        mouse.Event += OnEvent;
        mouse.LinkChanged += here => { if (here) _reset = true; else _again = true; _wake.Set(); };
        try
        {
            _reset = _changed = false;
            Apply();
            ReadBattery();
            worked = true;
            SetStatus(new(true, $"{name}, {(link.IsReceiver ? "receiver" : "Bluetooth")}", true));
            var seen = DateTime.UtcNow;
            while (!_quit && !_lost && !_off)
            {
                // A long gap means the PC slept, and the mouse may have forgotten its setup.
                if (DateTime.UtcNow - seen > TimeSpan.FromSeconds(10)) _reset = true;
                seen = DateTime.UtcNow;
                if (_again) return;
                if (_reset)
                {
                    _reset = false;
                    LetGo();
                    Forget();
                    _changed = true;
                    ReadBattery();
                }
                if (_changed)
                {
                    _changed = false;
                    Apply();
                }
                while (_jobs.TryDequeue(out var job)) Try("speed", job);
                _wake.WaitOne(1000);
            }
            if ((_quit || _off) && !_lost) HandBack();
        }
        finally
        {
            mouse.Event -= OnEvent;
            LetGo();
            SetBattery(null);
        }
    }

    void LetGo()
    {
        _down = [];
        _player.StopAll(DeviceIds.MxMaster4);
    }

    /// <summary>After this the mouse is set up from the start.</summary>
    void Forget()
    {
        _taken.Clear();
        (_main.Taken, _thumb.Taken, _main.Counts, _thumb.Counts) = (false, false, 0, 0);
        _givenDpi = null;
    }

    void ReadAbilities()
    {
        var codes = new HashSet<ushort>();
        int count = Math.Min(_mouse.Call(_buttons, 0)[0], (byte)32);
        for (byte i = 0; i < count; i++)
        {
            var about = _mouse.Call(_buttons, 1, i);
            if ((about[4] & Divertable) != 0) codes.Add((ushort)(about[0] << 8 | about[1]));
        }
        _codes = codes;
        Try("reading the wheel", () =>
        {
            if (_main.Feature == 0) return;
            _main.PerNotch = Math.Max((int)_mouse.Call(_main.Feature, 0)[0], 1);
            // The lowest bit is this app's own, left over if it was ended by force.
            _wheelMode = (byte)(_mouse.Call(_main.Feature, 1)[0] & ~1);
        });
        Try("reading the thumb wheel", () =>
        {
            if (_thumb.Feature == 0) return;
            var about = _mouse.Call(_thumb.Feature, 0);
            int native = about[0] << 8 | about[1], own = about[2] << 8 | about[3];
            _thumb.PerNotch = native > 0 ? Math.Max(own / native, 1) : 1;
            _thumb.Reversed = (about[4] & 1) == 0;
            _thumbInvert = (byte)(_mouse.Call(_thumb.Feature, 1)[1] & 1);
            _thumb.ScrollsReversed = _thumbInvert != 0;
        });
        Try("reading the speed", () =>
        {
            if (_dpi == 0) return;
            var d = _mouse.Call(_dpi, 2, 0);
            int now = d[1] << 8 | d[2];
            // Only the first time: later it can be the speed that this app gave.
            _ownDpi ??= now > 0 ? now : d[3] << 8 | d[4];
            MostDpi = Math.Min(_mouse.MostDpi(_dpi) ?? MxMaster4.MostDpi, MxMaster4.MostDpi);
        });
        Detail?.Invoke($"{Model.Name} buttons {string.Join(",", codes.Select(c => $"{c:X4}"))}; wheel {_main.PerNotch}, mode {_wheelMode}; "
            + $"thumb wheel {_thumb.PerNotch}, reversed {_thumb.Reversed}, inverted {_thumbInvert}; DPI {_ownDpi}, up to {MostDpi}");
    }

    /// <summary>Asked only at the start, because the mouse tells about every change and asking could keep it awake.</summary>
    void ReadBattery()
    {
        if (_battery != 0) Try("reading the battery", () => SetBattery(BatteryLevel.Read(_mouse.Call(_battery, 1))));
        else if (_oldBattery != 0) Try("reading the battery", () => SetBattery(BatteryLevel.ReadOld(_mouse.Call(_oldBattery, 0))));
    }

    /// <summary>Takes the buttons and wheels that have something set, and leaves the others to the mouse. With nothing set, nothing is changed.</summary>
    void Apply()
    {
        var setup = _setup;
        foreach (var c in MxMaster4.Controls)
        {
            if (!_codes.Contains(c.Code)) continue;
            bool want = setup.Buttons.ContainsKey(c.Id);
            if (!_taken.TryGetValue(c.Code, out bool have))
            {
                if (setup.Buttons.Count == 0) continue;
                // It may still be taken from a time when this app was ended by force.
                have = (_mouse.Call(_buttons, 2, (byte)(c.Code >> 8), (byte)c.Code)[2] & 1) != 0;
            }
            if (want != have) Try(c.Name, () => Take(c.Code, want));
            _taken[c.Code] = want;
        }
        // Taken, the main wheel must count whole notches (bit 1 off).
        Turn(_main, setup, take => _mouse.Call(_main.Feature, 2, take ? (byte)(_wheelMode & ~2 | 1) : _wheelMode));
        // Taken, the thumb wheel counts in its own direction, so that forward is always forward.
        Turn(_thumb, setup, take => _mouse.Call(_thumb.Feature, 2, take ? (byte)1 : (byte)0, take ? (byte)0 : _thumbInvert));
        if (setup.Dpi != _givenDpi && (setup.Dpi ?? _ownDpi) is { } dpi) Try("speed", () => SetDpi(dpi));
        _givenDpi = setup.Dpi;
    }

    void Take(ushort code, bool take) => _mouse.Call(_buttons, 3, (byte)(code >> 8), (byte)code, take ? (byte)3 : (byte)2);

    void Turn(Turning w, DeviceSetup setup, Action<bool> set)
    {
        bool want = setup.Buttons.ContainsKey(w.Plus) || setup.Buttons.ContainsKey(w.Minus);
        if (w.Feature == 0 || want == w.Taken) return;
        // Set before the call, because the first counts can arrive before its answer.
        (w.Counts, w.Taken) = (0, want);
        Try("wheel", () => set(want));
    }

    void SetDpi(int dpi)
    {
        dpi = Math.Min(dpi, MostDpi);
        if (_dpi != 0) _mouse.Call(_dpi, 3, 0, (byte)(dpi >> 8), (byte)dpi);
    }

    void HandBack()
    {
        var setup = _setup;
        _setup = DeviceSetup.Empty;
        if (_macroDpi) _givenDpi = -1;
        try { Apply(); }
        catch (Exception e) when (e is HidppException or IOException or TimeoutException) { Detail?.Invoke($"MX Master not handed back: {e.Message}"); }
        // Needed again when the mouse was only disabled.
        if (_setup == DeviceSetup.Empty) _setup = setup;
    }

    void OnEvent(byte feature, int number, byte[] data)
    {
        if (Interlocked.Increment(ref _reports) <= 5) Detail?.Invoke($"MX Master event {feature}/{number}: {Convert.ToHexString(data)}");
        if (feature == 0 || number != 0) return;
        if (feature == _buttons) OnButtons(data);
        else if (feature == _main.Feature)
        {
            // The first byte says whether it counts parts of a notch or whole ones.
            OnTurn(_main, (short)(data[1] << 8 | data[2]), (data[0] & 0x10) != 0 ? _main.PerNotch : 1);
        }
        else if (feature == _thumb.Feature) OnTurn(_thumb, (short)(data[0] << 8 | data[1]), _thumb.PerNotch);
        else if (feature == _battery) SetBattery(BatteryLevel.Read(data));
        else if (feature == _oldBattery) SetBattery(BatteryLevel.ReadOld(data));
        else if (feature == _wireless)
        {
            // The mouse was off or with another computer, and has forgotten its setup.
            _reset = true;
            _wake.Set();
        }
    }

    /// <summary>The report lists up to four buttons that are down now.</summary>
    void OnButtons(byte[] data)
    {
        var now = new HashSet<ushort>();
        for (int i = 0; i < 8; i += 2)
            if ((ushort)(data[i] << 8 | data[i + 1]) is not 0 and var code) now.Add(code);
        var before = _down;
        _down = now;
        foreach (var c in MxMaster4.Controls)
        {
            bool down = now.Contains(c.Code);
            if (c.Code == 0 || down == before.Contains(c.Code)) continue;
            string slot = MacroPlayer.Slot(DeviceIds.MxMaster4, c.Id);
            if (!down)
            {
                _player.Release(slot);
                continue;
            }
            ButtonPressed?.Invoke(c.Id);
            if (_setup.Buttons.GetValueOrDefault(c.Id) is { } macro) _player.Press(slot, macro);
        }
    }

    void OnTurn(Turning w, int counts, int perNotch)
    {
        if (!w.Taken || counts == 0) return;
        if (w.Reversed) counts = -counts;
        // Turning back starts a new notch.
        if (Math.Sign(counts) != Math.Sign(w.Counts)) w.Counts = 0;
        w.Counts += counts;
        for (; Math.Abs(w.Counts) >= perNotch; w.Counts -= perNotch * Math.Sign(w.Counts))
        {
            bool plus = w.Counts > 0;
            string id = plus ? w.Plus : w.Minus;
            if (_setup.Buttons.TryGetValue(id, out var macro))
            {
                if (macro != null) _player.Press(MacroPlayer.Slot(DeviceIds.MxMaster4, id), macro.ForNotch());
            }
            else
            {
                // Only the other direction is set, so this one scrolls as before.
                try { w.Scroll(plus != w.ScrollsReversed ? 120 : -120); }
                catch (Exception e) { Detail?.Invoke($"Scrolling failed: {e.Message}"); }
            }
        }
    }

    public void Dispose()
    {
        _quit = true;
        _wake.Set();
        if (_thread.IsAlive) _thread.Join(3000);
    }
}
