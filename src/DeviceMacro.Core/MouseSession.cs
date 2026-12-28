using System.Collections.Concurrent;

namespace DeviceMacro.Core;

public interface IMouseFinder
{
    /// <summary>Opens everything the mouse could be behind, its own cable first.</summary>
    IReadOnlyList<IHidppLink> Open(out string problem);
    /// <summary>True when the mouse is plugged in with its cable.</summary>
    bool CablePresent { get; }
}

/// <summary>
/// Keeps a G502 X connected and turns its buttons into macros.
/// It changes only the mouse's working state, never its memory, so turning the mouse off undoes everything.
/// </summary>
public sealed class MouseSession : IDisposable
{
    const ushort Profiles = 0x8100, ButtonSpy = 0x8110, Dpi = 0x2201, Wheel = 0x2121, WirelessStatus = 0x1D4B;
    const byte OnBoard = 1, Host = 2;
    const string NotFound = "G502 X not found. Check its cable or receiver.";

    readonly IMouseFinder _finder;
    readonly MacroPlayer _player;
    readonly IInputSender _sender;
    readonly Thread _thread;
    readonly AutoResetEvent _wake = new(false);
    readonly ConcurrentQueue<Action> _jobs = new();
    readonly Timer _tilt;
    volatile DeviceSetup _setup;
    volatile bool _quit, _again, _lost, _changed, _reset;

    // State of the connected mouse. Set up on the session's thread, read when reports arrive.
    HidppChannel _mouse = null!;
    byte _profiles, _spy, _dpi, _wheel, _wireless;
    volatile string[] _order = [];
    volatile bool _host, _diverted;
    // What the mouse may still be set to after a lost connection, so that it can be undone later.
    bool _leftInHost, _leftDiverted;
    bool _ownButtonsStored;
    /// <summary>The button map the mouse has now, or null when it must be sent.</summary>
    byte[]? _map;
    byte _wheelMode;
    int[] _dpiSteps = [];
    int _dpiShift, _dpiNow, _pressed, _tiltBy, _notches, _reports;

    public event Action<SessionStatus>? StatusChanged;
    public event Action<string>? ButtonPressed;
    /// <summary>G9 was pressed without anything set on it.</summary>
    public event Action? ProfileButtonPressed;
    /// <summary>Technical details for the log.</summary>
    public event Action<string>? Detail;

    public SessionStatus Status { get; private set; } = new(false, "Looking for the mouse", false);

    public MouseSession(IMouseFinder finder, MacroPlayer player, IInputSender sender, DeviceSetup setup)
    {
        (_finder, _player, _sender, _setup) = (finder, player, sender, setup);
        _tilt = new Timer(_ => Guard(() => _sender.Scroll(0, _tiltBy)));
        _thread = new Thread(Loop) { IsBackground = true, Name = "Mouse" };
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

    void SetStatus(bool connected, string text, bool present)
    {
        var s = new SessionStatus(connected, text, present);
        if (s == Status) return;
        Status = s;
        StatusChanged?.Invoke(s);
    }

    void Guard(Action a)
    {
        try { a(); }
        catch (Exception e) { Detail?.Invoke($"Mouse action failed: {e.Message}"); }
    }

    void Loop()
    {
        while (!_quit)
        {
            _again = false;
            IReadOnlyList<IHidppLink> links = [];
            try
            {
                links = _finder.Open(out string problem);
                var found = new SessionStatus(false, problem.Length > 0 ? problem : NotFound, problem.Length > 0);
                foreach (var link in links)
                {
                    if (_quit) break;
                    var s = Try(link);
                    if (s.Present) { found = s; break; }
                }
                SetStatus(false, found.Text, found.Present);
            }
            catch (Exception e) { SetStatus(false, $"Lost the mouse: {e.Message}", Status.Present); }
            finally
            {
                foreach (var l in links) l.Dispose();
            }
            if (!_quit && !_again) _wake.WaitOne(3000);
        }
    }

    /// <summary>Uses the mouse behind this link for as long as it lasts, then says why it ended.</summary>
    SessionStatus Try(IHidppLink link)
    {
        _lost = false;
        link.Lost += () => { _lost = true; _wake.Set(); };
        bool started = false;
        foreach (byte place in link.IsReceiver ? new byte[] { 1, 2 } : [HidppChannel.Cable])
        {
            var channel = new HidppChannel(link, place);
            link.Report += channel.OnReport;
            if (!started) link.Start();
            started = true;
            bool ours = !link.IsReceiver;
            try
            {
                if (link.IsReceiver && channel.PairedModel() is { } model)
                {
                    if (!G502X.IsPaired(model)) continue;
                    ours = true;
                }
                string name = channel.ReadName();
                if (!G502X.IsName(name)) continue;
                ours = true;
                Drive(link, channel, name);
                return new(false, _lost ? "Mouse disconnected" : "Reconnecting", true);
            }
            catch (HidppException e) when (e.Unreachable)
            {
                if (ours) return new(false, link.IsReceiver ? "The mouse is asleep or off. Move it to wake it up." : e.Message, true);
            }
            catch (HidppException e)
            {
                Detail?.Invoke(e.Message);
                if (ours) return new(false, e.Message, true);
            }
            finally { link.Report -= channel.OnReport; }
        }
        return new(false, NotFound, false);
    }

    void Drive(IHidppLink link, HidppChannel mouse, string name)
    {
        _mouse = mouse;
        (_host, _diverted, _map, _pressed, _notches, _reports) = (false, false, null, 0, 0, 0);
        _jobs.Clear();
        _profiles = mouse.FeatureIndex(Profiles);
        _spy = mouse.FeatureIndex(ButtonSpy);
        _dpi = mouse.FeatureIndex(Dpi);
        _wheel = mouse.FeatureIndex(Wheel);
        _wireless = mouse.FeatureIndex(WirelessStatus);
        if (_profiles == 0 || _spy == 0) throw new HidppException($"{name} does not let programs use its buttons.", false);
        ReadStored();
        if (_wheel != 0) _wheelMode = (byte)(mouse.Call(_wheel, 1)[0] & ~1);

        mouse.Event += OnEvent;
        mouse.LinkChanged += here => { if (here) _reset = true; else _again = true; _wake.Set(); };
        string text = $"{name}, {(link.IsReceiver ? "wireless" : "cable")}";
        try
        {
            _reset = false;
            _changed = false;
            Apply();
            SetStatus(true, text, true);
            var seen = DateTime.UtcNow;
            while (!_quit && !_lost)
            {
                // A long gap means the PC slept, and the mouse may have forgotten its setup.
                if (DateTime.UtcNow - seen > TimeSpan.FromSeconds(10)) _reset = true;
                seen = DateTime.UtcNow;
                if (link.IsReceiver && _finder.CablePresent) _again = true;
                if (_again) return;
                if (_reset)
                {
                    _reset = false;
                    LetGo();
                    (_host, _diverted, _map) = (false, false, null);
                    _changed = true;
                }
                if (_changed)
                {
                    _changed = false;
                    Apply();
                }
                while (_jobs.TryDequeue(out var job)) job();
                _wake.WaitOne(1000);
            }
            if (_quit && !_lost) HandBack();
        }
        finally
        {
            mouse.Event -= OnEvent;
            LetGo();
        }
    }

    void LetGo()
    {
        _tilt.Change(Timeout.Infinite, Timeout.Infinite);
        _pressed = 0;
        _player.StopAll(DeviceIds.G502X);
    }

    /// <summary>Learns from the mouse's own memory what its buttons and speeds are. Reads only.</summary>
    void ReadStored()
    {
        byte[]? factory = null, active = null;
        int count = G502X.ButtonCount;
        try
        {
            var about = _mouse.Call(_profiles, 0);
            count = Math.Clamp((int)about[5], 1, 16);
            int size = about[7] << 8 | about[8];
            factory = ReadSector(0x0101, size);
            var now = _mouse.Call(_profiles, 4);
            int sector = now[0] << 8 | now[1];
            active = sector is 0 or 0xFFFF ? factory : ReadSector(sector, size);
        }
        catch (HidppException e) when (!e.Unreachable) { Detail?.Invoke($"Stored profile not read: {e.Message}"); }
        _order = G502X.Order(factory, count);
        (_dpiSteps, _dpiShift) = G502X.ReadDpi(active ?? factory);
        _ownButtonsStored = factory != null && active != null && G502X.ButtonsDiffer(active, factory, count);
        Detail?.Invoke($"Mouse buttons: {string.Join(",", _order)}; DPI {string.Join(",", _dpiSteps)}, shift {_dpiShift}; own buttons stored: {_ownButtonsStored}"
            + (factory == null ? "" : $"; factory {Convert.ToHexString(factory.AsSpan(32, count * 4))}"));
    }

    byte[] ReadSector(int sector, int size)
    {
        if (size is < 96 or > 4096) throw new HidppException($"Unexpected profile size {size}.", false);
        var data = new byte[size];
        for (int at = 0; at < size; at += 16)
        {
            // The mouse refuses to read past the end, so the last part overlaps the one before.
            int from = Math.Min(at, size - 16);
            _mouse.Call(_profiles, 5, (byte)(sector >> 8), (byte)sector, (byte)(from >> 8), (byte)from).CopyTo(data, from);
        }
        return data;
    }

    /// <summary>
    /// Sets the mouse up for the current buttons. With nothing changed the mouse keeps working by itself.
    /// Otherwise it goes to host mode, where changed buttons are silent to Windows and only report to this app.
    /// </summary>
    void Apply()
    {
        var buttons = _setup.Buttons;
        bool needHost = _ownButtonsStored || G502X.Controls.Any(c => c.BuiltIn != BuiltIn.Wheel && buttons.ContainsKey(c.Id));
        if (needHost && !_host)
        {
            if (_dpi != 0 && _mouse.Call(_dpi, 2, 0) is var d && (d[1] << 8 | d[2]) is > 0 and var now) _dpiNow = now;
            _leftInHost = true;
            _mouse.Call(_profiles, 1, Host);
            if (_dpiNow > 0) SetDpi(_dpiNow);
        }
        else if (!needHost && _leftInHost)
        {
            _mouse.Call(_profiles, 1, OnBoard);
            _leftInHost = false;
        }
        var map = new byte[16];
        for (int i = 0; needHost && i < _order.Length; i++)
            if (_order[i] is { Length: > 0 } id && !buttons.ContainsKey(id)) map[i] = G502X.Find(id).Native;
        // Most changes, such as a letter in a macro's name, need nothing from the mouse.
        if (_map == null || _host != needHost || !map.SequenceEqual(_map))
        {
            if (needHost) _mouse.Call(_spy, 4, map);
            _mouse.Call(_spy, 1);
            _map = map;
        }
        _host = needHost;

        bool divert = _wheel != 0 && (buttons.ContainsKey(G502X.WheelUp) || buttons.ContainsKey(G502X.WheelDown));
        if (divert ? !_diverted : _leftDiverted)
        {
            _leftDiverted = true;
            // Diverted, the wheel must count whole notches (bit 1 off).
            _mouse.Call(_wheel, 2, divert ? (byte)(_wheelMode & ~2 | 1) : _wheelMode);
            _diverted = _leftDiverted = divert;
        }
    }

    void HandBack() => Guard(() =>
    {
        if (_diverted) _mouse.Call(_wheel, 2, _wheelMode);
        _mouse.Call(_spy, 2);
        if (_host) _mouse.Call(_profiles, 1, OnBoard);
    });

    void SetDpi(int dpi)
    {
        if (_dpi != 0) _mouse.Call(_dpi, 3, 0, (byte)(dpi >> 8), (byte)dpi);
    }

    void OnEvent(byte feature, int number, byte[] data)
    {
        if (Interlocked.Increment(ref _reports) <= 5) Detail?.Invoke($"Mouse event {feature}/{number}: {Convert.ToHexString(data)}");
        if (feature == _spy && number == 0) OnButtons(data[0] << 8 | data[1]);
        else if (feature == _wheel && _wheel != 0 && number == 0) OnWheel(data[0], (short)(data[1] << 8 | data[2]));
        else if (feature == _wireless && _wireless != 0)
        {
            // The mouse was off and has forgotten its setup.
            _reset = true;
            _wake.Set();
        }
    }

    void OnButtons(int now)
    {
        int before = Interlocked.Exchange(ref _pressed, now);
        var order = _order;
        for (int i = 0; i < order.Length; i++)
        {
            bool down = (now >> i & 1) != 0;
            if (down == ((before >> i & 1) != 0) || order[i].Length == 0) continue;
            string id = order[i], slot = MacroPlayer.Slot(DeviceIds.G502X, id);
            if (down) ButtonPressed?.Invoke(id);
            else _player.Release(slot);
            if (_setup.Buttons.TryGetValue(id, out var macro))
            {
                if (down && macro != null) _player.Press(slot, macro);
            }
            else if (_host) Default(G502X.Find(id).BuiltIn, down);
        }
    }

    /// <summary>In host mode the mouse only clicks. Its other functions are done here.</summary>
    void Default(BuiltIn what, bool down)
    {
        switch (what)
        {
            case BuiltIn.TiltLeft or BuiltIn.TiltRight:
                _tiltBy = what == BuiltIn.TiltLeft ? -120 : 120;
                _tilt.Change(down ? 0 : Timeout.Infinite, down ? 120 : Timeout.Infinite);
                break;
            case BuiltIn.DpiUp when down: Later(() => Step(_dpiSteps.Where(d => d > _dpiNow).DefaultIfEmpty(_dpiNow).Min())); break;
            case BuiltIn.DpiDown when down: Later(() => Step(_dpiSteps.Where(d => d < _dpiNow).DefaultIfEmpty(_dpiNow).Max())); break;
            case BuiltIn.DpiShift: Later(() => SetDpi(down ? _dpiShift : _dpiNow)); break;
            case BuiltIn.NextProfile when down: ProfileButtonPressed?.Invoke(); break;
        }
    }

    void Step(int dpi) => SetDpi(_dpiNow = dpi);

    /// <summary>Reports arrive on the thread that also brings answers, so asking the mouse has to wait for the session's own thread.</summary>
    void Later(Action job)
    {
        _jobs.Enqueue(job);
        _wake.Set();
    }

    void OnWheel(byte flags, short delta)
    {
        if (!_diverted) return;
        _notches += (flags & 0x10) != 0 ? delta : delta * 8;
        for (; Math.Abs(_notches) >= 8; _notches -= 8 * Math.Sign(_notches))
        {
            bool up = _notches > 0;
            string id = up ? G502X.WheelUp : G502X.WheelDown, slot = MacroPlayer.Slot(DeviceIds.G502X, id);
            if (!_setup.Buttons.TryGetValue(id, out var macro)) Guard(() => _sender.Scroll(up ? 120 : -120, 0));
            else if (macro != null)
            {
                // A notch is over at once, so there is nothing to hold.
                if (macro.Repeat is RepeatMode.WhileHeld or RepeatMode.Hold)
                {
                    bool tap = macro.HoldsUntilRelease;
                    macro = macro.Copy();
                    macro.Repeat = RepeatMode.Once;
                    if (tap) macro.Steps[0].Ms = 30;
                }
                _player.Press(slot, macro);
            }
        }
    }

    public void Dispose()
    {
        _quit = true;
        _wake.Set();
        if (_thread.IsAlive) _thread.Join(3000);
        _tilt.Dispose();
    }
}
