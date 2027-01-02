using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The devices: a session for each of them, also when there are many of one kind.</summary>
public sealed partial class AppModel
{
    /// <summary>One kind of device, such as Stream Decks.</summary>
    /// <param name="hub">Tells the devices apart, or null when only one of the kind can be used at a time.</param>
    /// <param name="make">Makes a session from an id and what is known of the device.</param>
    sealed class DeviceKind(string id, IDeviceHub? hub, Func<string, KnownDevice?, IDeviceSession> make)
    {
        public string Id => id;
        public IDeviceHub? Hub => hub;
        public Func<string, KnownDevice?, IDeviceSession> Make => make;
        /// <summary>Replaced as a whole when one comes, because macros read it on threads of their own.</summary>
        public volatile IReadOnlyList<IDeviceSession> All = [];
    }

    /// <summary>In the order of their tabs.</summary>
    readonly List<DeviceKind> _kinds = [];
    bool _started;

    /// <summary>One more device of a kind that is here already.</summary>
    public event Action<IDeviceSession>? DeviceAdded;

    /// <summary>The sessions of all devices. The first of each kind has one also while it is not connected.</summary>
    public IEnumerable<IDeviceSession> Devices => _kinds.SelectMany(k => k.All);
    IReadOnlyList<T> All<T>() => [.. Devices.OfType<T>()];
    T? First<T>(string kind) where T : class => _kinds.FirstOrDefault(k => k.Id == kind)?.All[0] as T;

    public KeyboardSession Session => First<KeyboardSession>(DeviceIds.K95)!;
    public KeyboardSession? OldK95 => First<KeyboardSession>(DeviceIds.OldK95);
    public LogiKeysSession? LogiKeys => First<LogiKeysSession>(DeviceIds.LogiKeys);
    public BragiSession? Bragi => First<BragiSession>(DeviceIds.Bragi);
    public BlackWidowSession? BlackWidow => First<BlackWidowSession>(DeviceIds.BlackWidow);
    public ViaSession? Via => First<ViaSession>(DeviceIds.Via);
    public SideWinderSession? SideWinder => First<SideWinderSession>(DeviceIds.SideWinder);
    /// <summary>The first gaming mouse. Its session is there also while no mouse is.</summary>
    public MouseSession? Mouse => First<MouseSession>(DeviceIds.G502X);
    public IReadOnlyList<MouseSession> Mice => All<MouseSession>();
    public NagaSession? Naga => First<NagaSession>(DeviceIds.Naga);
    /// <summary>A mouse of another maker whose buttons send keys.</summary>
    public KeyMouseSession? KeyMice => First<KeyMouseSession>(DeviceIds.KeyMouse);
    public ScimitarSession? Scimitar => First<ScimitarSession>(DeviceIds.Scimitar);
    public MxSession? Mx => First<MxSession>(DeviceIds.MxMaster4);
    public MarathonSession? Marathon => First<MarathonSession>(DeviceIds.Marathon);
    public PowerplaySession? Powerplay => First<PowerplaySession>(DeviceIds.Powerplay);
    public G27Session? Wheel => First<G27Session>(DeviceIds.G27);
    /// <summary>The first wheel, shifter or flight stick other than a G27.</summary>
    public StickSession? Stick => First<StickSession>(DeviceIds.Stick);
    /// <summary>The first keypad, dial, pedal or older gaming keyboard.</summary>
    public PanelSession? Panel => First<PanelSession>(DeviceIds.Panel);
    /// <summary>The person's own game controller, whose buttons start macros.</summary>
    public ControllerSession? Controller => First<ControllerSession>(DeviceIds.Controller);
    public LaunchpadSession? Launchpad => First<LaunchpadSession>(DeviceIds.Launchpad);
    public DeckSession? StreamDeck => First<DeckSession>(DeviceIds.StreamDeck);
    public HeadsetSession? Headset => First<HeadsetSession>(DeviceIds.Headset);

    /// <summary>What a device of a kind that can have many is called, or null while it is not known.</summary>
    public string? NameOf(string device) => Config.KnownAs(device)?.Name;

    /// <summary>There are many of its kind, so each needs a name of its own.</summary>
    bool HasKin(string device) => Config.Devices.Count(d => DeviceIds.KindOf(d.Id) == DeviceIds.KindOf(device)) > 1;

    /// <summary>What the window calls a device.</summary>
    /// <param name="usual">What it is called while it is the only one of its kind.</param>
    public string TitleFor(string device, string usual) => HasKin(device) ? NameOf(device) ?? usual : usual;

    /// <summary>The settings of a device in the profile that it uses now.</summary>
    public Profile SettingsOf(string device) => ProfileOf(device).SettingsOf(device);

    /// <summary>The pages of all Launchpads or Stream Decks that are in use now. Pages with the same id can have different names.</summary>
    IEnumerable<(string Name, string Id)> Pages(string kind, Func<Profile, IEnumerable<(string Name, string Id)>> pages) =>
        Devices.Where(d => DeviceIds.KindOf(d.Device) == kind).Select(d => d.Device).DefaultIfEmpty(kind).SelectMany(d => pages(SettingsOf(d)))
            .GroupBy(p => p.Id).Select(g => (string.Join(" / ", g.Select(p => p.Name).Distinct()), g.Key));

    public IEnumerable<(string Name, string Id)> PadPages => Pages(DeviceIds.Launchpad, s => s.PadPages.Select(p => (p.Name, p.Id)));
    public IEnumerable<(string Name, string Id)> DeckPages => Pages(DeviceIds.StreamDeck, s => s.DeckPages.Select(p => (p.Name, p.Id)));

    void AddKind(string id, IDeviceHub? hub, Func<string, KnownDevice?, IDeviceSession> make)
    {
        var kind = new DeviceKind(id, hub, make);
        _kinds.Add(kind);
        AddDevice(kind, id);
        if (hub == null) return;
        hub.Detail += Log.Device;
        hub.Found += (key, model) => Post(() => OnDevice(kind, key, model));
        hub.Ready += device => Post(() => OnDevice(kind, device));
        hub.Moved += (device, key) => Post(() =>
        {
            if (Config.KnownAs(device) is not { } known) return;
            known.Key = key;
            SaveSoon();
        });
        foreach (var d in Config.Devices.Where(d => DeviceIds.KindOf(d.Id) == id))
        {
            // A disabled one shows its tab also before it is found.
            if (d.Id != id && Config.DevicesOff.Contains(d.Id)) AddDevice(kind, d.Id);
            hub.Bind(d.Key, d.Id, d.Model);
        }
    }

    IDeviceSession AddDevice(DeviceKind kind, string id)
    {
        var s = kind.Make(id, Config.KnownAs(id));
        s.Off = Config.DevicesOff.Contains(id);
        s.StatusChanged += now => Found(id, now);
        kind.All = [.. kind.All, s];
        return s;
    }

    /// <summary>A device with this id is here. It gets a session when it is seen for the first time since the start.</summary>
    void OnDevice(DeviceKind kind, string id)
    {
        if (_disposed) return;
        if (kind.All.FirstOrDefault(d => d.Device == id) is { } found)
        {
            found.LookNow();
            return;
        }
        var s = AddDevice(kind, id);
        SetPages();
        DeviceAdded?.Invoke(s);
        if (_started) s.Start();
    }

    /// <summary>A device was identified that has not been here before.</summary>
    void OnDevice(DeviceKind kind, string key, string model)
    {
        if (_disposed) return;
        int before = Config.Devices.Count;
        var known = Config.Know(kind.Id, key, model);
        if (Config.Devices.Count > before)
        {
            Log.Write($"{known.Name} is new: {known.Id}");
            Touch();
            Reloaded?.Invoke();
        }
        kind.Hub!.Bind(key, known.Id, model);
    }

    void StartDevices()
    {
        _started = true;
        foreach (var d in Devices) d.Start();
        foreach (var k in _kinds) k.Hub?.Start();
    }

    void SetUp(IDeviceSession session)
    {
        string id = session.Device;
        switch (session)
        {
            case LaunchpadSession pads: pads.SetUp(Config.LaunchpadSetup(id)); break;
            case DeckSession deck: deck.SetUp(DeckSetup(id)); break;
            case HeadsetSession headset: headset.SetUp(ProfileOf(id).Headset); break;
            case PowerplaySession mat: mat.SetLight(Config.MatLightNow); break;
            default: session.SetUp(Config.SetupFor(id)); break;
        }
    }

    /// <summary>For macro steps that open pages or change lights.</summary>
    void SetPages() => (_player.Pads, _player.Decks) = (All<LaunchpadSession>(), All<DeckSession>());

    readonly HashSet<string> _rivals = [];

    /// <summary>Tells about another program that wants the same device.</summary>
    /// <param name="always">Each time the device connects, and not only once.</param>
    void Warn(IDeviceSession session, Func<bool> running, string text, bool always = false) => session.StatusChanged += s =>
    {
        if (!s.Connected || !running()) return;
        lock (_rivals) if (!_rivals.Add(text) && !always) return;
        Post(() => Say(text));
    };

    /// <summary>The mouse or keyboard whose buttons come as this key from F13 to F24, or null.</summary>
    string? HiddenKeyUser(string key) => Naga is { Buttons: NagaButtons.Taken } ? "Naga"
        : KeyMice is { } mouse && mouse.Sends(key) ? mouse.Model.Name
        : All<LogiKeysSession>().FirstOrDefault(k => k.Status.Connected && k.Model.TypesOwn && DeviceMacro.Core.LogiKeys.KeyOf(key) != null)?.Model.Name;

    /// <summary>The keyboard that starts a macro with this key from F13 to F24, or null.</summary>
    string? KeyboardWith(string key) => All<ViaSession>().FirstOrDefault(k => k.Status.Connected && k.Keys.ContainsKey(DeviceMacro.Core.Naga.ButtonOf(key)))?.Name
        ?? All<LogiKeysSession>().FirstOrDefault(k => k.Status.Connected && k.Model.TypesOwn && DeviceMacro.Core.LogiKeys.KeyOf(key) is { } g && Config.SetupFor(k.Device).Buttons.ContainsKey(g))?.Model.Name;

    void MakeDevices(MacroPlayer player, IInputSender input, IInputWatcher? watcher, IKeyboardFinder keyboard, IKeyboardFinder? oldK95, IMouseFinder? logiKeys, IBoxFinder? sideWinder, IMouseFinder? mouse, IRazerFinder? naga, IKeyMouseFinder? keyMouse,
        IBoxFinder? scimitar, IMouseFinder? mx, IMouseFinder? marathon, INamelessButtons? nameless, IMouseFinder? powerplay, IBoxFinder? wheel, IBoxFinder? stick, IBoxFinder? controller, ILaunchpadFinder? launchpad, IDeckFinder? deck, IHeadsetFinder? headset, IBoxFinder? bragi, IBoxFinder? blackWidow, IBoxFinder? via, IBoxFinder? panel)
    {
        void AddKeyboard(IKeyboardFinder finder, KeyboardModel model)
        {
            var hub = finder.Hub(model.Device);
            AddKind(model.Device, hub, (id, _) =>
            {
                var k = new KeyboardSession(finder.For(hub, id), player, Config.SetupFor(id), model, id) { Feed = _feed };
                k.ProfileKeyPressed += () => Post(() => NextProfile(id));
                k.BrightnessChanged += b => Post(() => { ProfileOf(id).SettingsOf(id).Lighting.Brightness = b; Touch(); Reloaded?.Invoke(); });
                k.WinLockChanged += on => Post(() => Say(on ? "Windows key is off" : "Windows key is on"));
                k.StatusChanged += s => Log.Write($"Status of {id}: {s.Text}");
                k.ReportSeen += text => Log.Device($"Report, {text}");
                k.MemoryDetail += text => Log.Device($"Memory: {text}");
                return k;
            });
        }
        void AddBox(string kind, IBoxFinder? finder, Func<IBoxFinder, string, BoxSession> make)
        {
            if (finder == null) return;
            var hub = finder.Hub(kind);
            AddKind(kind, hub, (id, _) =>
            {
                var s = make(finder.For(hub, id), id);
                s.Detail += Log.Device;
                s.StatusChanged += now => Log.Write($"{id}: {now.Text}");
                return s;
            });
        }

        AddKeyboard(keyboard, KeyboardModel.Platinum);
        if (oldK95 != null) AddKeyboard(oldK95, KeyboardModel.Old);
        if (logiKeys != null)
        {
            var hub = new HidppHub(logiKeys, DeviceMacro.Core.LogiKeys.Family);
            AddKind(DeviceIds.LogiKeys, hub, (id, _) =>
            {
                var s = new LogiKeysSession(hub.For(id), player, Config.SetupFor(id), id, watcher);
                s.Detail += Log.Device;
                s.StatusChanged += now => Log.Write($"G-keys {id}: {now.Text}");
                Warn(s, OtherSoftware.GHubRunning, "Logitech G HUB is running and will fight over the G-keys. Quit it from the tray.");
                return s;
            });
        }
        AddBox(DeviceIds.Bragi, bragi, (f, id) =>
        {
            var s = new BragiSession(f, player, Config.SetupFor(id), id, DeviceMacro.Core.Bragi.ByName(Config.KnownAs(id)?.Model)) { Feed = _feed };
            Warn(s, OtherSoftware.ICueRunning, "iCUE is running and will fight over the keys and lights of the Corsair keyboard. Close it.");
            return s;
        });
        AddBox(DeviceIds.BlackWidow, blackWidow, (f, id) =>
        {
            var s = new BlackWidowSession(f, player, Config.SetupFor(id), id);
            Warn(s, OtherSoftware.SynapseRunning, "Razer Synapse is running and will fight over the macro keys of the BlackWidow. Quit it from its icon by the clock.");
            return s;
        });
        if (via != null)
            // Its picked keys come as keys that don't tell which keyboard they are from. So only one is used.
            AddKind(DeviceIds.Via, null, (id, _) =>
            {
                var s = new ViaSession(via, player, watcher, Config.SetupFor(id), Paths.ViaBackups, id) { UsedBy = HiddenKeyUser };
                s.Detail += Log.Device;
                s.Problem += text => Post(() => Say(text));
                s.StatusChanged += now => Log.Write($"{id}: {now.Text}");
                return s;
            });
        AddBox(DeviceIds.SideWinder, sideWinder, (f, id) => new SideWinderSession(f, player, Config.SetupFor(id), id));
        if (mouse != null)
        {
            var hub = new HidppHub(mouse, G502X.Family);
            AddKind(DeviceIds.G502X, hub, (id, known) =>
            {
                var m = new MouseSession(hub.For(id), player, input, Config.SetupFor(id), id, G502X.Models.FirstOrDefault(m => m.Name == known?.Model));
                m.ProfileButtonPressed += () => Post(() => NextProfile(id));
                m.SpeedChanged += dpi => TellSpeed(id, dpi);
                m.Detail += Log.Device;
                m.StatusChanged += s => Log.Write($"Mouse {id}: {s.Text}");
                Warn(m, OtherSoftware.GHubRunning, "Logitech G HUB is running and will fight over the mouse buttons. Quit it from the tray.");
                return m;
            });
        }
        if (naga != null)
            // Its side buttons come as keys of a keyboard, which don't tell which mouse they are from. So only one is used.
            AddKind(DeviceIds.Naga, null, (id, _) =>
            {
                var s = new NagaSession(naga, player, watcher, Config.SetupFor(id), Paths.NagaBackup);
                s.Detail += Log.Device;
                s.Problem += text => Post(() => Say(text));
                s.StatusChanged += now => Log.Write($"Naga: {now.Text}");
                Warn(s, OtherSoftware.SynapseRunning, "Razer Synapse is running and will fight over the side buttons and lights of the Naga. Quit it from its icon by the clock.");
                return s;
            });
        if (keyMouse != null)
            // The same keys for all of them, so only one is used here too.
            AddKind(DeviceIds.KeyMouse, null, (id, _) =>
            {
                var s = new KeyMouseSession(keyMouse, player, watcher, Config.SetupFor(id), Paths.MouseBackups) { UsedBy = KeyboardWith };
                s.Detail += Log.Device;
                s.Problem += text => Post(() => Say(text));
                s.StatusChanged += now => Log.Write($"Key mouse: {now.Text}");
                Warn(s, () => s.Model.Way == KeyMouseWay.Razer && OtherSoftware.SynapseRunning(), "Razer Synapse is running and will fight over the buttons of the mouse. Quit it from its icon by the clock.");
                Warn(s, () => s.Model.Way == KeyMouseWay.SteelSeries && OtherSoftware.SteelSeriesRunning(), "SteelSeries GG is running and will fight over the buttons of the mouse. Quit it from its icon by the clock.");
                Warn(s, () => s.Model.Way == KeyMouseWay.Asus && OtherSoftware.ArmouryRunning(), "Armoury Crate is running and can fight over the buttons of the mouse.");
                return s;
            });
        AddBox(DeviceIds.Scimitar, scimitar, (f, id) => new ScimitarSession(f, player, Config.SetupFor(id), id));
        if (mx != null)
        {
            var hub = new HidppHub(mx, MxMaster4.Family);
            AddKind(DeviceIds.MxMaster4, hub, (id, known) =>
            {
                var s = new MxSession(hub.For(id), player, input, Config.SetupFor(id), id, MxMaster4.Models.FirstOrDefault(m => m.Name == known?.Model));
                s.Detail += Log.Device;
                s.StatusChanged += now => Log.Write($"MX Master {id}: {now.Text}");
                Warn(s, OtherSoftware.OptionsRunning, "Logi Options+ is running and will fight over the buttons of the MX Master. Quit it.");
                return s;
            });
        }
        if (marathon != null)
        {
            var hub = new HidppHub(marathon, DeviceMacro.Core.Marathon.Family);
            AddKind(DeviceIds.Marathon, hub, (id, _) =>
            {
                var s = new MarathonSession(hub.For(id), player, input, Config.SetupFor(id), nameless, id);
                s.Detail += Log.Device;
                s.StatusChanged += now => Log.Write($"M705 {id}: {now.Text}");
                Warn(s, OtherSoftware.OptionsRunning, "Logi Options is running and will fight over the buttons of the M705. Quit it.");
                return s;
            });
        }
        if (powerplay != null)
            AddKind(DeviceIds.Powerplay, null, (id, _) =>
            {
                var s = new PowerplaySession(powerplay, Config.MatLightNow);
                s.Detail += Log.Device;
                s.StatusChanged += now => Log.Write($"Powerplay: {now.Text}");
                // The mouse is there at once instead of at the next look.
                s.Paired += () => _kinds.FirstOrDefault(k => k.Id == DeviceIds.G502X)?.Hub?.LookNow();
                return s;
            });
        AddBox(DeviceIds.G27, wheel, (f, id) => new G27Session(f, player, Config.SetupFor(id), Config.WheelFull, id));
        AddBox(DeviceIds.Stick, stick, (f, id) => new StickSession(f, player, Config.SetupFor(id), id));
        AddBox(DeviceIds.Panel, panel, (f, id) => new PanelSession(f, player, Config.SetupFor(id), id));
        AddBox(DeviceIds.Controller, controller, (f, id) =>
        {
            var s = new ControllerSession(f, player, Config.SetupFor(id), Config.SteamQuiet, Config.SteamInGames, id);
            s.QuietTurned += () => Post(() =>
            {
                Config.SteamQuiet = s.Quiet;
                SaveSoon();
            });
            return s;
        });
        if (launchpad != null)
        {
            var hub = launchpad.Hub(DeviceIds.Launchpad);
            AddKind(DeviceIds.Launchpad, hub, (id, _) =>
            {
                var s = new LaunchpadSession(launchpad.For(hub, id), player, Config.LaunchpadSetup(id), id) { Feed = _feed };
                s.Detail += Log.Device;
                s.StatusChanged += now => Log.Write($"Launchpad {id}: {now.Text}");
                Warn(s, OtherSoftware.LaunchpadMacroRunning, "Launchpad Macro is running too, so pads would do things twice. Quit it from its icon by the clock.", true);
                return s;
            });
        }
        if (deck != null)
        {
            var hub = deck.Hub(DeviceIds.StreamDeck);
            AddKind(DeviceIds.StreamDeck, hub, (id, known) =>
            {
                var s = new DeckSession(deck.For(hub, id), DeckPainter, player, DeckSetup(id), id, DeckModel.All.FirstOrDefault(m => m.Name == known?.Model)) { Meter = _load, Facts = _facts, CrossedIcon = DeckIcons.Crossed };
                s.ClaudeAnswered += allow => Claude.Answer(allow);
                s.Detail += Log.Device;
                s.Tallied += (tool, tally) => Post(() =>
                {
                    Config.DeckTallies[tool] = tally;
                    _feed.UseTimers(Config.DeckTallies.Values);
                    SaveSoon();
                });
                s.TimeIsUp += () =>
                {
                    Alert.Play();
                    Post(() => Say($"The timer on the {TitleFor(id, "Stream Deck")} has finished."));
                };
                s.StatusChanged += now => Log.Write($"Stream Deck {id}: {now.Text}");
                Warn(s, OtherSoftware.StreamDeckRunning, "Elgato's Stream Deck app is running and will fight over the keys. Quit it from its icon by the clock.", true);
                return s;
            });
        }
        if (headset != null)
            AddKind(DeviceIds.Headset, null, (id, _) =>
            {
                var s = new HeadsetSession(headset, ProfileOf(id).Headset);
                player.Headset = s;
                s.Detail += Log.Device;
                s.StatusChanged += now => Log.Write($"Headset: {now.Text}");
                Warn(s, OtherSoftware.SteelSeriesRunning, "SteelSeries GG is running and will change the headset's settings too. Quit it from its icon by the clock, or disable the headset here.");
                return s;
            });
        if (mouse != null || mx != null) player.ChangeDpi = ChangeDpi;
        if (controller != null) player.SteamMouse = turn =>
        {
            // The first one says what is wrong when none is there.
            var pads = All<ControllerSession>();
            var steam = pads.Where(c => c.Status.Connected && c.IsSteam).ToList();
            foreach (var c in steam.Count > 0 ? steam : pads.Take(1)) c.TurnMouse(turn);
        };
        SetPages();
        MacroText.PageName = id => PadPages.FirstOrDefault(p => p.Id == id).Name;
        MacroText.FindShowName = id => Config.FindShow(id)?.Name;
        MacroText.DeckPageName = id => DeckPages.FirstOrDefault(p => p.Id == id).Name;
    }
}
