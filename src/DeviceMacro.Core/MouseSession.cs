using System.Collections.Concurrent;

namespace DeviceMacro.Core;

public interface IMouseFinder
{
    /// <summary>Opens everything the mouse could be behind, its own cable first.</summary>
    IReadOnlyList<IHidppLink> Open(out string problem);
    /// <summary>True when the mouse is plugged in with its cable.</summary>
    bool CablePresent { get; }
    /// <summary>The products and plugs that are there now, without opening them. Null when it can't tell.</summary>
    IReadOnlyCollection<(int Product, string Plug)>? Look() => null;
}

/// <summary>
/// Keeps a G502, G900 or G PRO Wireless connected and turns its buttons into macros.
/// It changes only the mouse's working state, so turning the mouse off undoes everything. Its memory is written only by <see cref="Save"/>.
/// </summary>
public sealed class MouseSession : IDeviceSession, IDisposable
{
    const ushort Profiles = 0x8100, ButtonSpy = 0x8110, Dpi = 0x2201, Wheel = 0x2121, Rate = 0x8060, Lights = 0x8071, WirelessStatus = 0x1D4B, BatteryState = 0x1004, BatteryVolts = 0x1001, OldBattery = 0x1000;
    const byte OnBoard = 1, Host = 2;
    const string NotFound = "Mouse not found. Check its cable or receiver.";

    readonly IMouseFinder _finder;
    readonly MacroPlayer _player;
    readonly IInputSender _sender;
    readonly Thread _thread;
    readonly AutoResetEvent _wake = new(false);
    readonly ConcurrentQueue<Action> _jobs = new();
    readonly Timer _tilt;
    volatile DeviceSetup _setup;
    volatile bool _quit, _again, _lost, _changed, _reset, _off;

    public string Device { get; }
    public bool Off
    {
        get => _off;
        set { _off = value; _wake.Set(); }
    }

    // State of the connected mouse. Set up on the session's thread, read when reports arrive.
    HidppChannel _mouse = null!;
    byte _profiles, _spy, _dpi, _wheel, _wireless, _rate, _lights, _battery, _volts, _oldBattery;
    int _sector, _sectorSize, _ownRate;
    int _mostDpi = MouseSettings.MostDpi;
    int[] _ownSteps = [], _rates = [];
    int _ownShift;
    bool _byCable, _lightsTaken;
    /// <summary>The settings the mouse has now.</summary>
    MouseSettings? _given;
    /// <summary>For each group of lights, the place of each effect in its list.</summary>
    List<Dictionary<int, byte>> _lightGroups = [];
    /// <summary>The lights of the models that have the older kind.</summary>
    ColorLeds? _leds;
    volatile string[] _order = [];
    /// <summary>What each button does in the factory profile.</summary>
    (BuiltIn What, byte Native)[] _factory = [];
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
    /// <summary>The mouse that was seen last.</summary>
    public G502Model Model { get; private set; }
    /// <summary>Known while a mouse is connected.</summary>
    public MouseAbilities? Abilities { get; private set; }

    /// <summary>Null while it is not known.</summary>
    public BatteryLevel? Battery { get; private set; }
    public event Action? BatteryChanged;
    /// <summary>A button or a macro changed the speed. Comes from the mouse's own thread.</summary>
    public event Action<int>? SpeedChanged;

    /// <summary>Technical details for the log.</summary>
    public event Action<string>? Detail;

    public SessionStatus Status { get; private set; } = new(false, "Looking for the mouse", false);

    public MouseSession(IMouseFinder finder, MacroPlayer player, IInputSender sender, DeviceSetup setup, string device = DeviceIds.G502X, G502Model? model = null)
    {
        (Device, Model) = (device, model ?? G502X.Plus);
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

    /// <summary>The mouse may have come. One that is in use is not disturbed.</summary>
    public void LookNow() => _wake.Set();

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

    void SetBattery(BatteryLevel? now)
    {
        if (now == Battery) return;
        Battery = now;
        BatteryChanged?.Invoke();
    }

    /// <summary>Asked only at the start, because the mouse tells about every change and asking could keep it awake.</summary>
    void ReadBattery()
    {
        if (_battery == 0 && _volts == 0 && _oldBattery == 0) return;
        try { SetBattery(_battery != 0 ? BatteryLevel.Read(_mouse.Call(_battery, 1)) : _volts != 0 ? BatteryLevel.ReadVolts(_mouse.Call(_volts, 0)) : BatteryLevel.ReadOld(_mouse.Call(_oldBattery, 0))); }
        catch (HidppException e) when (!e.Unreachable) { Detail?.Invoke($"Battery not read: {e.Message}"); }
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
            if (_off)
            {
                SetStatus(false, SessionStatus.OffText, true);
                _wake.WaitOne();
                continue;
            }
            _again = false;
            IReadOnlyList<IHidppLink> links = [];
            try
            {
                links = _finder.Open(out string problem);
                var found = new SessionStatus(false, problem.Length > 0 ? problem : NotFound, problem.Length > 0);
                foreach (var link in links)
                {
                    if (_quit) break;
                    var s = Try(link, out bool worked);
                    if (s.Present) found = s;
                    // Another mouse can be awake while this one sleeps.
                    if (worked) break;
                }
                SetStatus(false, found.Text, found.Present);
            }
            catch (Exception e) { SetStatus(false, $"Lost the mouse: {e.Message}", Status.Present); }
            finally
            {
                foreach (var l in links) l.Dispose();
            }
            if (!_quit && !_again && !_off) _wake.WaitOne(3000);
        }
    }

    /// <summary>Uses the mouse behind this link for as long as it lasts, then says why it ended.</summary>
    SessionStatus Try(IHidppLink link, out bool worked)
    {
        worked = _lost = false;
        link.Lost += () => { _lost = true; _wake.Set(); };
        bool started = false;
        foreach (byte place in link.Place is { } only ? [only] : link.IsReceiver ? new byte[] { 1, 2 } : [HidppChannel.Cable])
        {
            var channel = new HidppChannel(link, place);
            link.Report += channel.OnReport;
            if (!started) link.Start();
            started = true;
            bool ours = !link.IsReceiver;
            if (ours && G502X.ByProduct(link.Product) is { } known) Model = known;
            try
            {
                if (link.IsReceiver && channel.PairedModel() is { } model)
                {
                    if (G502X.ByProduct(model) is not { } paired) continue;
                    Model = paired;
                    ours = true;
                }
                string name = channel.ReadName();
                if (!G502X.IsName(name)) continue;
                ours = true;
                Model = G502X.ByName(name);
                worked = true;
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
        _rate = mouse.FeatureIndex(Rate);
        _lights = mouse.FeatureIndex(Lights);
        _battery = mouse.FeatureIndex(BatteryState);
        _volts = _battery == 0 ? mouse.FeatureIndex(BatteryVolts) : (byte)0;
        _oldBattery = _battery == 0 && _volts == 0 ? mouse.FeatureIndex(OldBattery) : (byte)0;
        _leds = null;
        _mostDpi = MouseSettings.MostDpi;
        (_byCable, _lightsTaken, _given) = (!link.IsReceiver, false, null);
        if (_profiles == 0 || _spy == 0) throw new HidppException($"{name} does not let programs use its buttons.", false);
        ReadStored();
        ReadAbilities();
        if (_wheel != 0) _wheelMode = (byte)(mouse.Call(_wheel, 1)[0] & ~1);

        mouse.Event += OnEvent;
        mouse.LinkChanged += here => { if (here) _reset = true; else _again = true; _wake.Set(); };
        string text = $"{Model.Name}, {(link.IsReceiver ? "wireless" : "cable")}";
        try
        {
            _reset = false;
            _changed = false;
            Apply();
            ReadBattery();
            SetStatus(true, text, true);
            var seen = DateTime.UtcNow;
            while (!_quit && !_lost && !_off)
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
                    (_host, _diverted, _map, _given, _lightsTaken) = (false, false, null, null, false);
                    _leds?.Forget();
                    _changed = true;
                    ReadBattery();
                }
                if (_changed)
                {
                    _changed = false;
                    Apply();
                }
                while (_jobs.TryDequeue(out var job))
                    try { job(); }
                    catch (HidppException e) when (!e.Unreachable) { Detail?.Invoke($"Mouse speed not set: {e.Message}"); }
                while (_saves.TryDequeue(out var save)) RunSave(save);
                _wake.WaitOne(1000);
            }
            if ((_quit || _off) && !_lost) HandBack();
        }
        finally
        {
            while (_saves.TryDequeue(out var s)) s.Done.TrySetException(new HidppException("The mouse was disconnected.", true));
            mouse.Event -= OnEvent;
            LetGo();
            SetBattery(null);
        }
    }

    void LetGo()
    {
        _tilt.Change(Timeout.Infinite, Timeout.Infinite);
        _pressed = 0;
        _player.StopAll(Device);
    }

    /// <summary>Learns from the mouse's own memory what its buttons and speeds are. Reads only.</summary>
    void ReadStored()
    {
        byte[]? factory = null, active = null;
        int count = Model.ButtonCount;
        try
        {
            var about = _mouse.Call(_profiles, 0);
            count = Math.Clamp((int)about[5], 1, 16);
            int size = _sectorSize = about[7] << 8 | about[8];
            factory = ReadSector(0x0101, size);
            var now = _mouse.Call(_profiles, 4);
            int sector = _sector = now[0] << 8 | now[1];
            active = sector is 0 or 0xFFFF ? factory : ReadSector(sector, size);
        }
        catch (HidppException e) when (!e.Unreachable) { Detail?.Invoke($"Stored profile not read: {e.Message}"); }
        _order = G502X.Order(Model, factory, count);
        _factory = [.. Enumerable.Range(0, count).Select(i => G502X.Function(factory, i))];
        (_dpiSteps, _dpiShift) = (_ownSteps, _ownShift) = G502X.ReadDpi(active ?? factory);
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
        var wanted = _setup.Mouse;
        bool needHost = _ownButtonsStored || wanted != null || Model.Controls.Any(c => c.BuiltIn != BuiltIn.Wheel && buttons.ContainsKey(c.Id));
        if (needHost && !_host)
        {
            if (_dpi != 0 && _mouse.Call(_dpi, 2, 0) is var d && (d[1] << 8 | d[2]) is > 0 and var now) _dpiNow = now;
            _leftInHost = true;
            _mouse.Call(_profiles, 1, Host);
            if (_dpiNow > 0) SetDpi(_dpiNow);
        }
        else if (!needHost && _leftInHost)
        {
            LeaveLights();
            _mouse.Call(_profiles, 1, OnBoard);
            _leftInHost = false;
            _given = null;
        }
        if (needHost) Give(wanted);
        var map = new byte[16];
        for (int i = 0; needHost && i < _order.Length; i++)
            if (_order[i] is { Length: > 0 } id && !buttons.ContainsKey(id)) map[i] = Does(i, id).Native;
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

    /// <summary>What a button does when nothing is set on it, and the number of its click.</summary>
    (BuiltIn What, byte Native) Does(int number, string id) =>
        G502X.Find(id, Model) is { BuiltIn: not BuiltIn.AsStored } c ? (c.BuiltIn, c.Native) : number < _factory.Length ? _factory[number] : (BuiltIn.Click, (byte)0);

    void HandBack() => Guard(() =>
    {
        if (_diverted) _mouse.Call(_wheel, 2, _wheelMode);
        _mouse.Call(_spy, 2);
        LeaveLights();
        if (_host) _mouse.Call(_profiles, 1, OnBoard);
    });

    // --- speeds and lights -------------------------------------------------------------

    void ReadAbilities()
    {
        (_rates, _ownRate, _lightGroups) = ([], 0, []);
        int dpi = 0;
        try
        {
            if (_dpi != 0 && _mouse.Call(_dpi, 2, 0) is var d) dpi = d[1] << 8 | d[2];
            if (_dpi != 0) _mostDpi = Math.Min(_mouse.MostDpi(_dpi) ?? _mostDpi, MouseSettings.MostDpi);
            if (_rate != 0)
            {
                int bits = _mouse.Call(_rate, 0)[0];
                _rates = [.. Enumerable.Range(1, 8).Where(ms => (bits >> ms - 1 & 1) != 0)];
                _ownRate = _mouse.Call(_rate, 1)[0];
            }
            if (_lights != 0) ReadLights();
            else _leds = ColorLeds.Find(_mouse);
        }
        catch (HidppException e) when (!e.Unreachable) { Detail?.Invoke($"Mouse abilities not read: {e.Message}"); }
        Abilities = new(_ownSteps, _ownShift, dpi, _rates, _lightGroups.Count > 0 || _leds != null, !_byCable, _mostDpi);
        Detail?.Invoke($"Mouse {Model.Name}, DPI up to {_mostDpi}, rates {string.Join(",", _rates)}, now {_ownRate}; light effects {string.Join(" / ", _lightGroups.Select(g => string.Join(",", g.Keys)))}{_leds}; profile {_sector:X4}");
    }

    void ReadLights()
    {
        int groups = Math.Min(_mouse.Call(_lights, 0, 0xFF, 0xFF, 0)[2], (byte)8);
        for (byte g = 0; g < groups; g++)
        {
            int count = Math.Min(_mouse.Call(_lights, 0, g, 0xFF, 0)[4], (byte)32);
            var effects = new Dictionary<int, byte>();
            for (byte i = 0; i < count; i++)
            {
                var about = _mouse.Call(_lights, 0, g, i, 0);
                effects.TryAdd(about[2] << 8 | about[3], i);
            }
            _lightGroups.Add(effects);
        }
    }

    /// <summary>Gives the mouse its speeds and lights. Only works in host mode.</summary>
    void Give(MouseSettings? now)
    {
        var before = _given;
        // One part that the mouse refuses must not keep it from connecting.
        void Try(string what, Action give)
        {
            try { give(); }
            catch (HidppException e) when (!e.Unreachable) { Detail?.Invoke($"Mouse {what} not set: {e.Message}"); }
        }
        if (now?.Dpi is { } steps)
        {
            bool changed = before?.Dpi is not { } old || !old.SequenceEqual(steps) || before.DpiStart != now.DpiStart;
            (_dpiSteps, _dpiShift) = ([.. steps], now.DpiShift);
            if (changed) Try("speed", () => Step(now.DpiStart));
        }
        else (_dpiSteps, _dpiShift) = (_ownSteps, _ownShift);

        int Wanted(MouseSettings? s) => (_byCable ? s?.CableRate : s?.WirelessRate) ?? _ownRate;
        if (_rate != 0 && _rates.Contains(Wanted(now)) && (before == null && now != null || Wanted(before) != Wanted(now))) Try("report rate", () => _mouse.Call(_rate, 2, (byte)Wanted(now)));

        if (now?.Light is { } light && _lightGroups.Count > 0)
        {
            byte[] look = MouseProfile.Light(light);
            if (before?.Light is not { } last || !_lightsTaken || !MouseProfile.Light(last).SequenceEqual(look)) Try("lights", () =>
            {
                if (!_lightsTaken) _mouse.Call(_lights, 5, 1, 3, 5);
                _lightsTaken = true;
                for (byte g = 0; g < _lightGroups.Count; g++)
                    if (_lightGroups[g].TryGetValue(look[0], out byte place)) _mouse.Call(_lights, 1, [g, place, .. look[1..], 1]);
            });
        }
        else if (now?.Light is { } color && _leds is { } leds)
        {
            if (before?.Light is not { } last || !leds.Taken || !MouseProfile.Light(last).SequenceEqual(MouseProfile.Light(color))) Try("lights", () => leds.Give(color));
        }
        else LeaveLights();
        _given = now;
    }

    void LeaveLights()
    {
        _leds?.Leave();
        if (!_lightsTaken) return;
        _lightsTaken = false;
        _mouse.Call(_lights, 5, 1, 0, 0);
    }

    /// <summary>Changes the speed until something else changes it.</summary>
    public void ChangeDpi(int dpi)
    {
        if (!Status.Connected) throw new InvalidOperationException("The mouse is not connected.");
        dpi = Math.Clamp(dpi, MouseSettings.LeastDpi, MouseSettings.MostDpi);
        Later(() => StepAndTell(dpi));
    }

    sealed record Saving(MouseSettings Settings, string Backups, TaskCompletionSource Done);
    readonly ConcurrentQueue<Saving> _saves = new();

    /// <summary>
    /// Writes the speeds and lights into the profile that the mouse uses by itself. The old one is copied to the folder first,
    /// and put back when the new one can't be read back as written.
    /// </summary>
    public Task Save(MouseSettings settings, string backups)
    {
        if (!Status.Connected) return Task.FromException(new HidppException("Connect the mouse first.", true));
        if (!Model.IsX) return Task.FromException(new HidppException($"Saving to the memory of the {Model.Name} is not supported.", false));
        var s = new Saving(settings.Copy(), backups, new(TaskCreationOptions.RunContinuationsAsynchronously));
        _saves.Enqueue(s);
        _wake.Set();
        return s.Done.Task;
    }

    volatile bool _saving;

    void RunSave(Saving s)
    {
        _saving = true;
        try
        {
            // 0x0101 and up are the factory profiles, which can't be written.
            if (_sector is < 1 or > 0xFF) throw new HidppException("The mouse is using its factory profile, which can't be changed.", false);
            var old = ReadSector(_sector, _sectorSize);
            var wanted = MouseProfile.With(old, s.Settings, _byCable);
            if (!wanted.SequenceEqual(old))
            {
                Directory.CreateDirectory(s.Backups);
                File.WriteAllBytes(Path.Combine(s.Backups, $"mouse-profile-{_sector}-{DateTime.Now:yyyyMMdd-HHmmss}.bin"), old);
                try
                {
                    WriteSector(_sector, wanted);
                    if (!ReadSector(_sector, _sectorSize).SequenceEqual(wanted)) throw new HidppException("The mouse did not keep what was written.", false);
                }
                catch (HidppException e)
                {
                    Detail?.Invoke($"Mouse profile not written: {e.Message}");
                    try { WriteSector(_sector, old); }
                    catch (HidppException again) { throw new HidppException($"{e.Message} The old profile could not be put back either: {again.Message} A copy is in {s.Backups}", e.Unreachable); }
                    throw new HidppException($"{e.Message} The old profile was put back.", e.Unreachable);
                }
                (_ownSteps, _ownShift) = G502X.ReadDpi(wanted);
            }
            s.Done.TrySetResult();
        }
        catch (Exception e) { s.Done.TrySetException(e); }
        finally { _saving = false; }
    }

    void WriteSector(int sector, byte[] data)
    {
        _mouse.Call(_profiles, 6, (byte)(sector >> 8), (byte)sector, 0, 0, (byte)(data.Length >> 8), (byte)data.Length);
        for (int at = 0; at < data.Length; at += 16)
        {
            var part = new byte[16];
            data.AsSpan(at, Math.Min(16, data.Length - at)).CopyTo(part);
            _mouse.Call(_profiles, 7, part);
        }
        _mouse.Call(_profiles, 8);
    }

    void SetDpi(int dpi)
    {
        dpi = Math.Min(dpi, _mostDpi);
        if (_dpi != 0) _mouse.Call(_dpi, 3, 0, (byte)(dpi >> 8), (byte)dpi);
    }

    void OnEvent(byte feature, int number, byte[] data)
    {
        if (Interlocked.Increment(ref _reports) <= 5) Detail?.Invoke($"Mouse event {feature}/{number}: {Convert.ToHexString(data)}");
        if (feature == _spy && number == 0) OnButtons(data[0] << 8 | data[1]);
        else if (feature == _wheel && _wheel != 0 && number == 0) OnWheel(data[0], (short)(data[1] << 8 | data[2]));
        else if (feature == _battery && _battery != 0 && number == 0) SetBattery(BatteryLevel.Read(data));
        else if (feature == _volts && _volts != 0 && number == 0) SetBattery(BatteryLevel.ReadVolts(data));
        else if (feature == _oldBattery && _oldBattery != 0 && number == 0) SetBattery(BatteryLevel.ReadOld(data));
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
            string id = order[i], slot = MacroPlayer.Slot(Device, id);
            if (down) ButtonPressed?.Invoke(id);
            else _player.Release(slot);
            if (_setup.Buttons.TryGetValue(id, out var macro))
            {
                if (down && macro != null) _player.Press(slot, macro);
            }
            else if (_host) Default(Does(i, id).What, down);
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
            case BuiltIn.DpiUp when down: Later(() => StepAndTell(_dpiSteps.Where(d => d > _dpiNow).DefaultIfEmpty(_dpiNow).Min())); break;
            case BuiltIn.DpiDown when down: Later(() => StepAndTell(_dpiSteps.Where(d => d < _dpiNow).DefaultIfEmpty(_dpiNow).Max())); break;
            case BuiltIn.DpiCycle when down: Later(() => StepAndTell(_dpiSteps.Where(d => d > _dpiNow).DefaultIfEmpty(_dpiSteps.Min()).Min())); break;
            case BuiltIn.DpiShift: Later(() =>
            {
                SetDpi(down ? _dpiShift : _dpiNow);
                SpeedChanged?.Invoke(down ? _dpiShift : _dpiNow);
            }); break;
            case BuiltIn.NextProfile when down: ProfileButtonPressed?.Invoke(); break;
        }
    }

    void Step(int dpi) => SetDpi(_dpiNow = dpi);

    void StepAndTell(int dpi)
    {
        Step(dpi);
        SpeedChanged?.Invoke(dpi);
    }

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
            string id = up ? G502X.WheelUp : G502X.WheelDown, slot = MacroPlayer.Slot(Device, id);
            if (!_setup.Buttons.TryGetValue(id, out var macro)) Guard(() => _sender.Scroll(up ? 120 : -120, 0));
            else if (macro != null) _player.Press(slot, macro.ForNotch());
        }
    }

    public void Dispose()
    {
        _quit = true;
        _wake.Set();
        if (_thread.IsAlive) _thread.Join(_saving ? 30_000 : 3000); // never leave the mouse's memory half written
        _tilt.Dispose();
    }
}
