using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Holds the settings, saves them, and passes changes to the devices. Used from the UI thread.</summary>
public sealed class AppModel : IDisposable
{
    readonly MacroPlayer _player;
    readonly DispatcherTimer _saveTimer, _frontTimer;
    readonly ProfileSwitch _switch = new();
    int _keepProfile;
    bool _dirty;

    public Config Config { get; }
    /// <summary>The profile on the home page. A program can give some devices another one, see <see cref="ProfileOf"/>.</summary>
    public Profile Profile => Config.Current;
    /// <summary>The profile that a device, SoundMacro or VoiceMacro uses now.</summary>
    /// <param name="part">One of <see cref="DeviceIds"/>.</param>
    public Profile ProfileOf(string part) => Config.CurrentOf(part);
    /// <summary>What the window calls a device.</summary>
    public Func<string, string> TitleOf { get; set; } = id => id;

    /// <summary>What can have a profile of its own: the devices that have been here, SoundMacro and VoiceMacro.</summary>
    public IReadOnlyList<(string Part, string Name)> ProfileParts =>
        [.. Devices.Where(d => d.Status.Present || d.Off || Config.FoldersMade.Contains(d.Device) || InRules(d.Device)).Select(d => (d.Device, TitleOf(d.Device))),
            (DeviceIds.Sound, "SoundMacro"), (DeviceIds.Voice, "VoiceMacro")];

    bool InRules(string part) => Config.OtherProgramsParts?.Contains(part) == true || Config.Profiles.Any(p => p.Programs.Any(r => r.Parts?.Contains(part) == true));
    public KeyboardSession Session { get; }
    /// <summary>The first gaming mouse. Its session is there also while no mouse is.</summary>
    public MouseSession? Mouse { get; }
    /// <summary>All gaming mice, each with settings of its own. The list is replaced when one comes, because macros read it on threads of their own.</summary>
    public IReadOnlyList<MouseSession> Mice { get; private set; } = [];
    readonly HidppHub? _mouseHub;
    readonly Action<MouseSession>? _listenToMouse;
    /// <summary>One more device of a kind that is here already.</summary>
    public event Action<IDeviceSession>? DeviceAdded;
    public MxSession? Mx { get; }
    public MarathonSession? Marathon { get; }
    public NagaSession? Naga { get; }
    public KeyboardSession? OldK95 { get; }
    public ScimitarSession? Scimitar { get; }
    public G27Session? Wheel { get; }
    public SideWinderSession? SideWinder { get; }
    /// <summary>The person's own game controller, whose buttons start macros.</summary>
    public ControllerSession? Controller { get; }
    public LogiKeysSession? LogiKeys { get; }
    public PowerplaySession? Powerplay { get; }
    public LaunchpadSession? Launchpad { get; }
    public DeckSession? StreamDeck { get; }
    public DeckPainter DeckPainter { get; } = new();
    public HeadsetSession? Headset { get; }
    public BatteryWarnings Batteries { get; }
    /// <summary>The sessions of all devices.</summary>
    public IEnumerable<IDeviceSession> Devices => ((IDeviceSession?[])[Session, OldK95, LogiKeys, SideWinder, .. Mice, Naga, Scimitar, Mx, Marathon, Powerplay, Wheel, Controller, Launchpad, StreamDeck, Headset]).OfType<IDeviceSession>();
    public VoiceListener? Voice { get; }
    public SoundListener? Sound { get; }
    /// <summary>What OBS and Discord need for their connections.</summary>
    public ConnectionStore Connections { get; } = Secrets.Store(Paths.Connections);
    public ObsLink Obs { get; }
    public DiscordLink Discord { get; }
    /// <summary>The game controller that macros press.</summary>
    public Gamepad Gamepad { get; }
    /// <summary>Records clips for the "Record sound" step.</summary>
    public ClipRecorder? Clips { get; }
    readonly HotKeys _keys = new();
    readonly WindowsLoad? _load = OperatingSystem.IsWindows() ? new() : null;
    readonly IInputWatcher? _watcher;
    readonly IInputSender _input;
    IDisposable? _ripple;
    public IDesktop? Desktop { get; }
    /// <summary>Null where the app cannot open with Windows.</summary>
    public IStartup? Startup { get; set; } = OperatingSystem.IsWindows() && Environment.ProcessPath is { } program ? new WindowsStartup(program) : null;
    public Recorder Recorder { get; }
    readonly ISoundPlayer? _sounds;
    public Updater? Updater { get; }
    public string? Notice { get; private set; }

    /// <summary>The settings changed from outside the control being edited, so views must reload.</summary>
    public event Action? Reloaded;
    /// <summary>Another keyboard layout was chosen.</summary>
    public event Action? LayoutChanged;
    /// <summary>Any setting changed.</summary>
    public event Action? Changed;
    public event Action<string>? NoticeChanged;
    /// <summary>A macro started or ended. Raised on any thread.</summary>
    public event Action? MacrosRunningChanged;
    /// <summary>The names of the macros that run now, whatever started them.</summary>
    /// <summary>The names of the macros that run now, each once. What a button does without a macro is told with the button.</summary>
    public IReadOnlyList<string> RunningMacros => [.. Running.Select(r => r.Name.Length > 0 ? r.Name : RunTitle(r)).Distinct()];
    public IReadOnlyList<RunningMacro> Running => _player.Running;
    /// <summary>Stops one macro and its sounds.</summary>
    public void StopMacro(RunningMacro macro) => _player.Stop(macro);
    /// <summary>What was copied in one window of ClipMacro can be pasted in all of them.</summary>
    public SoundData? CopiedSound { get; private set; }
    public event Action? SoundCopied;
    public void CopySound(SoundData sound)
    {
        CopiedSound = sound;
        SoundCopied?.Invoke();
    }

    /// <summary>Takes the vocals out of songs. Null in tests that do not need it.</summary>
    public IVocalSplitter? Vocals { get; }
    public event Action<Update>? UpdateFound;
    public event Action? UpdateStateChanged;
    public bool UpdateBusy { get; private set; }
    public string UpdateText { get; private set; } = "";

    public AppModel(IKeyboardFinder finder, IInputSender input, Updater? updater = null, IMouseFinder? mouse = null,
        ILaunchpadFinder? launchpad = null, ISoundPlayer? sounds = null, IAudioFinder? audio = null, ISpeechLoader? speech = null,
        IDesktop? desktop = null, IInputWatcher? watcher = null, IMouseFinder? mx = null, IDeckFinder? deck = null, IHeadsetFinder? headset = null, IMouseFinder? logiKeys = null, IMouseFinder? powerplay = null, IMouseFinder? marathon = null, IBoxFinder? wheel = null, IBoxFinder? sideWinder = null, IKeyboardFinder? oldK95 = null, IBoxFinder? scimitar = null, IVocalSplitter? vocals = null, IRazerFinder? naga = null, Func<GamepadLook, IGamepadLink>? gamepad = null, IBoxFinder? controller = null, INamelessButtons? nameless = null)
    {
        Vocals = vocals;
        Updater = updater;
        _input = input;
        Config = Config.Load(Paths.Config, out var problem);
        Notice = problem;
        _player = new MacroPlayer(input) { Sounds = _sounds = sounds, Desktop = Desktop = desktop, Watcher = _watcher = watcher };
        Connections.Problem += text => Post(() => Say(text));
        _player.Obs = Obs = new ObsLink(Connections);
        _player.Discord = Discord = new DiscordLink(Connections, new HttpClient());
        _player.Gamepad = Gamepad = new(gamepad ?? VigemGamepad.Open) { Look = Config.GamepadLook };
        MacroText.MacroName = id => Config.FindMacro(id)?.Name;
        Recorder = new(this, _player, _keys, watcher);
        _keys.Pressed += use => Post(() => OnHotKey(use));
        _keys.Taken += use => Post(() => Say($"The shortcut for {ShortcutName(use)} is already used by another program."));
        _keys.MacroPressed += id => Post(() => OnMacroKey(id));
        _keys.MacroTaken += id => Post(() => { if (Config.FindMacro(id) is { HotKey: { } k } m) Say($"The shortcut {MacroText.Keys(k.Keys)} of the macro \"{m.Name}\" is already used by another program."); });
        if (sounds is Sounds real) real.Problem += text => Post(() => Say(text));
        _player.Started += _ => MacrosRunningChanged?.Invoke();
        _player.Ended += _ => MacrosRunningChanged?.Invoke();
        _player.SoundEnded += () => MacrosRunningChanged?.Invoke();
        _player.Failed += (slot, why) => Post(() => Say($"{SlotName(slot)}: {why}"));
        Session = new KeyboardSession(finder, _player, Config.SetupFor(DeviceIds.K95));
        Hear(Session);
        void Hear(KeyboardSession k)
        {
            k.ProfileKeyPressed += () => Post(NextProfile);
            k.BrightnessChanged += b => Post(() => { ProfileOf(k.Device).Lighting.Brightness = b; Touch(); Reloaded?.Invoke(); });
            k.WinLockChanged += on => Post(() => Say(on ? "Windows key is off" : "Windows key is on"));
            k.StatusChanged += s => { Log.Write($"Status: {s.Text}"); Found(k.Device, s); };
            k.ReportSeen += text => Log.Write($"Report, {text}");
        }
        Session.MemoryDetail += text => Log.Write($"Memory: {text}");
        if (mouse != null)
        {
            _mouseHub = new HidppHub(mouse, G502X.Family);
            _mouseHub.Detail += Log.Write;
            _mouseHub.Found += (key, model) => Post(() => OnMouse(key, model));
            _mouseHub.Ready += id => Post(() => OnMouse(id));
            bool warned = false;
            _listenToMouse = ListenTo;
            Mouse = AddMouse(DeviceIds.G502X);
            // A disabled one shows its tab also before it is found.
            foreach (var d in Config.Devices.Where(d => DeviceIds.KindOf(d.Id) == DeviceIds.G502X))
            {
                if (d.Id != DeviceIds.G502X && Config.DevicesOff.Contains(d.Id)) AddMouse(d.Id);
                _mouseHub.Bind(d.Key, d.Id, d.Model);
            }
            void ListenTo(MouseSession m)
            {
                m.ProfileButtonPressed += () => Post(NextProfile);
                m.Detail += Log.Write;
                m.StatusChanged += s => Found(m.Device, s);
                m.StatusChanged += s =>
                {
                    Log.Write($"Mouse {m.Device}: {s.Text}");
                    if (!s.Connected || warned || !OtherSoftware.GHubRunning()) return;
                    warned = true;
                    Post(() => Say("Logitech G HUB is running and will fight over the mouse buttons. Quit it from the tray."));
                };
            }
        }
        if (mx != null)
        {
            Mx = new MxSession(mx, _player, input, Config.SetupFor(DeviceIds.MxMaster4));
            Mx.Detail += Log.Write;
            Mx.StatusChanged += s => Found(DeviceIds.MxMaster4, s);
            bool warned = false;
            Mx.StatusChanged += s =>
            {
                Log.Write($"MX Master: {s.Text}");
                if (!s.Connected || warned || !OtherSoftware.OptionsRunning()) return;
                warned = true;
                Post(() => Say("Logi Options+ is running and will fight over the buttons of the MX Master. Quit it."));
            };
        }
        if (logiKeys != null)
        {
            LogiKeys = new LogiKeysSession(logiKeys, _player, Config.SetupFor(DeviceIds.LogiKeys));
            LogiKeys.Detail += Log.Write;
            LogiKeys.StatusChanged += s => Found(DeviceIds.LogiKeys, s);
            bool warned = false;
            LogiKeys.StatusChanged += s =>
            {
                Log.Write($"G-keys: {s.Text}");
                if (!s.Connected || warned || !OtherSoftware.GHubRunning()) return;
                warned = true;
                Post(() => Say("Logitech G HUB is running and will fight over the G-keys. Quit it from the tray."));
            };
        }
        if (marathon != null)
        {
            Marathon = new MarathonSession(marathon, _player, input, Config.SetupFor(DeviceIds.Marathon), nameless);
            Marathon.Detail += Log.Write;
            Marathon.StatusChanged += s => Found(DeviceIds.Marathon, s);
            bool warned = false;
            Marathon.StatusChanged += s =>
            {
                Log.Write($"M705: {s.Text}");
                if (!s.Connected || warned || !OtherSoftware.OptionsRunning()) return;
                warned = true;
                Post(() => Say("Logi Options is running and will fight over the buttons of the M705. Quit it."));
            };
        }
        if (naga != null)
        {
            Naga = new NagaSession(naga, _player, watcher, Config.SetupFor(DeviceIds.Naga), Paths.NagaBackup);
            Naga.Detail += Log.Write;
            Naga.Problem += text => Post(() => Say(text));
            Naga.StatusChanged += s => Found(DeviceIds.Naga, s);
            bool warned = false;
            Naga.StatusChanged += s =>
            {
                Log.Write($"Naga: {s.Text}");
                if (!s.Connected || warned || !OtherSoftware.SynapseRunning()) return;
                warned = true;
                Post(() => Say("Razer Synapse is running and will fight over the side buttons and lights of the Naga. Quit it from its icon by the clock."));
            };
        }
        if (oldK95 != null)
        {
            OldK95 = new KeyboardSession(oldK95, _player, Config.SetupFor(DeviceIds.OldK95), KeyboardModel.Old);
            Hear(OldK95);
        }
        if (scimitar != null)
        {
            Scimitar = new ScimitarSession(scimitar, _player, Config.SetupFor(DeviceIds.Scimitar));
            Listen(Scimitar);
        }
        if (wheel != null)
        {
            Wheel = new G27Session(wheel, _player, Config.SetupFor(DeviceIds.G27), Config.WheelFull);
            Listen(Wheel);
        }
        if (sideWinder != null)
        {
            SideWinder = new SideWinderSession(sideWinder, _player, Config.SetupFor(DeviceIds.SideWinder));
            Listen(SideWinder);
        }
        if (controller != null)
        {
            Controller = new ControllerSession(controller, _player, Config.SetupFor(DeviceIds.Controller), Config.SteamQuiet, Config.SteamInGames);
            Listen(Controller);
            _player.SteamMouse = Controller.TurnMouse;
            Controller.QuietTurned += () => Post(() =>
            {
                Config.SteamQuiet = Controller.Quiet;
                SaveSoon();
            });
        }
        void Listen(BoxSession s)
        {
            s.Detail += Log.Write;
            s.StatusChanged += now => { Log.Write($"{s.Device}: {now.Text}"); Found(s.Device, now); };
        }
        if (powerplay != null)
        {
            Powerplay = new PowerplaySession(powerplay, ProfileOf(DeviceIds.Powerplay).MatLight);
            Powerplay.Detail += Log.Write;
            Powerplay.StatusChanged += s => Log.Write($"Powerplay: {s.Text}");
            // The mouse is there at once instead of at the next look.
            Powerplay.Paired += () => _mouseHub?.LookNow();
        }
        if (Mouse != null || Mx != null) _player.ChangeDpi = ChangeDpi;
        if (launchpad != null)
        {
            Launchpad = new LaunchpadSession(launchpad, _player, Config.LaunchpadSetup());
            _player.Pads = Launchpad;
            Launchpad.Detail += Log.Write;
            Launchpad.StatusChanged += s => Found(DeviceIds.Launchpad, s);
            Launchpad.StatusChanged += s =>
            {
                Log.Write($"Launchpad: {s.Text}");
                if (s.Connected && OtherSoftware.LaunchpadMacroRunning())
                    Post(() => Say("Launchpad Macro is running too, so pads would do things twice. Quit it from its icon by the clock."));
            };
        }
        if (deck != null)
        {
            _player.Deck = StreamDeck = new DeckSession(deck, DeckPainter, _player, DeckSetup()) { Meter = _load };
            StreamDeck.Detail += Log.Write;
            StreamDeck.Tallied += (id, tally) => Post(() =>
            {
                Config.DeckTallies[id] = tally;
                SaveSoon();
            });
            StreamDeck.TimeIsUp += () =>
            {
                Alert.Play();
                Post(() => Say("The timer on the Stream Deck has finished."));
            };
            StreamDeck.StatusChanged += s => Found(DeviceIds.StreamDeck, s);
            StreamDeck.StatusChanged += s =>
            {
                Log.Write($"Stream Deck: {s.Text}");
                if (s.Connected && OtherSoftware.StreamDeckRunning())
                    Post(() => Say("Elgato's Stream Deck app is running and will fight over the keys. Quit it from its icon by the clock."));
            };
        }
        if (headset != null)
        {
            Headset = new HeadsetSession(headset, ProfileOf(DeviceIds.Headset).Headset);
            _player.Headset = Headset;
            Headset.Detail += Log.Write;
            bool warned = false;
            Headset.StatusChanged += s =>
            {
                Log.Write($"Headset: {s.Text}");
                if (!s.Connected || warned || !OtherSoftware.SteelSeriesRunning()) return;
                warned = true;
                Post(() => Say("SteelSeries GG is running and will change the headset's settings too. Quit it from its icon by the clock, or disable the headset here."));
            };
        }
        Batteries = new(this);
        foreach (var d in Devices) d.Off = Config.DevicesOff.Contains(d.Device);
        if (audio != null)
        {
            _player.Clips = Clips = new ClipRecorder(audio, () => _clipSetup);
            SetClips();
            Clips.Started += name => Post(() => Say($"Recording {name}"));
            Clips.Saved += (file, why) => Post(() => Say($"The clip was saved: {file}{(why == null ? "" : $" {why}")}"));
            Clips.Failed += why => Post(() => Say($"No clip was saved. {why}"));
        }
        if (audio != null && speech != null)
        {
            Voice = new VoiceListener(audio, speech, _player, Config.VoiceSetup());
            Sound = new SoundListener(audio, _player, Paths.Recordings, Config.SoundSetup());
            Voice.Noted += (_, text) => Log.Write($"Voice: {text}");
            Sound.Noted += (_, text) => Log.Write($"Sound: {text}");
        }
        SetHotKeys();
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _saveTimer.Tick += (_, _) => Save();
        _frontTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _frontTimer.Tick += (_, _) => FollowProgram();
    }

    /// <summary>Read by the recorder on its own thread, so replaced as a whole.</summary>
    volatile RecordingSetup _clipSetup = new(new(""), Paths.Clips);

    public string ClipFolder => string.IsNullOrWhiteSpace(Config.ClipFolder) ? Paths.Clips : Config.ClipFolder;

    /// <summary>Plays a file for the person at this computer only.</summary>
    public Task Preview(string file, CancellationToken stop) => _sounds?.Preview(file, Config.ClipOutput, stop) ?? Task.CompletedTask;

    void SetClips() => _clipSetup = new(Config.ClipSource, ClipFolder, Config.ClipMp3 ? SoundFiles.ToMp3 : null, Config.ClipTimed ? Config.ClipSeconds : null)
        { Channels = Config.ClipStereo ? 2 : 1, Rate = Config.ClipRate, Above = Config.ClipActivated ? Config.ClipLevel : null };

    DeckSetup DeckSetup() => Config.DeckSetup(id => MacroText.Describe(Config, DeviceIds.StreamDeck, id, ""));

    public bool MouseConnected => Mice.Any(m => m.Status.Connected) || Mx?.Status.Connected == true;

    /// <summary>For macros: changes the speed of the mouse whose button started the macro. From elsewhere, that of every supported mouse that is connected.</summary>
    void ChangeDpi(string from, int dpi)
    {
        if (Mice.FirstOrDefault(m => m.Device == from) is { } own)
        {
            own.ChangeDpi(dpi);
            return;
        }
        if (from == DeviceIds.MxMaster4 && Mx != null)
        {
            Mx.ChangeDpi(dpi);
            return;
        }
        if (!MouseConnected) throw new InvalidOperationException("The mouse is not connected.");
        foreach (var m in Mice) if (m.Status.Connected) m.ChangeDpi(dpi);
        if (Mx?.Status.Connected == true) Mx.ChangeDpi(dpi);
    }

    /// <summary>What a device of a kind that can have many is called, or null while it is not known.</summary>
    public string? NameOf(string device) => Config.KnownAs(device)?.Name;

    MouseSession AddMouse(string id)
    {
        var known = Config.KnownAs(id);
        var s = new MouseSession(_mouseHub!.For(id), _player, _input, Config.SetupFor(id), id, G502X.Models.FirstOrDefault(m => m.Name == known?.Model)) { Off = Config.DevicesOff.Contains(id) };
        _listenToMouse!(s);
        Mice = [.. Mice, s];
        return s;
    }

    /// <summary>A mouse with this id is here. It gets a session when it is seen for the first time since the start.</summary>
    void OnMouse(string id)
    {
        if (_disposed) return;
        if (Mice.FirstOrDefault(m => m.Device == id) is { } found)
        {
            found.LookNow();
            return;
        }
        var s = AddMouse(id);
        DeviceAdded?.Invoke(s);
        s.Start();
    }

    /// <summary>A mouse was identified that has not been here before.</summary>
    void OnMouse(string key, string model)
    {
        if (_disposed) return;
        int before = Config.Devices.Count;
        var known = Config.Know(DeviceIds.G502X, key, model);
        if (Config.Devices.Count > before)
        {
            Log.Write($"{known.Name} is new: {known.Id}");
            Touch();
            Reloaded?.Invoke();
        }
        _mouseHub!.Bind(key, known.Id, model);
    }

    /// <summary>A device that is seen for the first time gets a folder for its macros.</summary>
    void Found(string device, SessionStatus s)
    {
        if (s.Present) Post(() => { if (Config.MakeFolder(device)) Touch(); });
        if (device == DeviceIds.K95) Post(SetRipple);
    }

    string ShortcutName(HotKeys.Use use) => use switch
    {
        HotKeys.Use.Voice => $"VoiceMacro ({MacroText.Keys(Config.VoiceKeys)})", HotKeys.Use.Sound => $"SoundMacro ({MacroText.Keys(Config.SoundKeys)})", HotKeys.Use.Capture => "capturing (F2)",
        HotKeys.Use.Record => $"recording ({MacroText.Keys(Config.Recorder.RecordKeys)})", HotKeys.Use.Play => $"playing ({MacroText.Keys(Config.Recorder.PlayKeys)})",
        _ => $"stopping all macros ({MacroText.Keys(Config.Recorder.StopAllKeys)})"
    };

    internal void OnHotKey(HotKeys.Use use)
    {
        if (use == HotKeys.Use.Voice) Voice?.Toggle();
        else if (use == HotKeys.Use.Sound) Sound?.Toggle();
        else Recorder.OnHotKey(use);
    }

    const string ShortcutSlot = "shortcut";
    readonly HashSet<string> _waiting = [];

    /// <summary>The shortcut of a macro was pressed.</summary>
    internal async void OnMacroKey(string id)
    {
        if (Recorder.Aside || Config.FindMacro(id) is not { HotKey: { } hot }) return;
        string slot = MacroPlayer.Slot(ShortcutSlot, id);
        if (hot.Keys.Any(InputKeys.IsModifier) && !_player.IsRunning(slot))
        {
            // Ctrl and the like are still down from the shortcut, and would change what the macro types.
            if (!_waiting.Add(id)) return;
            for (int i = 0; i < 500 && HotKeys.ModifiersDown(); i++) await Task.Delay(10);
            _waiting.Remove(id);
            if (HotKeys.ModifiersDown() || _disposed) return;
        }
        if (Config.FindMacro(id) is not { HotKey: { } now } macro) return;
        var copy = macro.Copy();
        (copy.Repeat, copy.RepeatDelayMs) = (now.Repeats ? RepeatMode.Toggle : RepeatMode.Once, now.RepeatDelayMs);
        _player.Press(slot, copy);
    }

    const string StartSlot = "start";
    /// <summary>How long the start macro waits for the devices that its steps use.</summary>
    internal TimeSpan StartWait { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>Plays the macro that was chosen for the start of Windows, once.</summary>
    public async Task PlayStartMacro()
    {
        if (Config.FindMacro(Config.StartMacro) is not { } macro) return;
        // Right after the start the devices are still being connected, and a step that needs one would stop the macro.
        var kinds = _player.Library.Values.Append(macro).SelectMany(m => m == macro || Runs(macro, m.Id) ? m.Steps : []).Select(s => s.Kind).ToHashSet();
        bool Ready() => (!kinds.Contains(StepKind.MouseDpi) || MouseConnected)
            && (!kinds.Contains(StepKind.Headset) || Headset?.Status.Connected == true)
            && (!kinds.Contains(StepKind.SteamMouse) || Controller?.Status.Connected == true)
            && (!kinds.Overlaps([StepKind.PadColor, StepKind.PadPage, StepKind.PadStealth]) || Launchpad?.Status.Connected == true)
            && (!kinds.Overlaps([StepKind.DeckPage, StepKind.DeckStealth]) || StreamDeck?.Status.Connected == true);
        for (var since = System.Diagnostics.Stopwatch.StartNew(); !Ready() && since.Elapsed < StartWait;) await Task.Delay(50);
        if (_disposed) return;
        Log.Write($"Playing \"{macro.Name}\", because Windows started");
        var copy = macro.Copy();
        copy.Repeat = RepeatMode.Once;
        _player.Press(MacroPlayer.Slot(StartSlot, macro.Id), copy);
    }

    /// <summary>Whether a macro starts another one, also through others.</summary>
    bool Runs(Macro macro, string id)
    {
        var seen = new HashSet<string>();
        bool Look(Macro m) => m.Steps.Any(s => s.Kind == StepKind.RunMacro && s.MacroId is { } next && seen.Add(next) && (next == id || Config.FindMacro(next) is { } other && Look(other)));
        return Look(macro);
    }

    /// <summary>Key presses are only watched while the ripple light needs them. They are not kept.</summary>
    void SetRipple()
    {
        bool on = _watcher != null && !_disposed && ProfileOf(DeviceIds.K95).Lighting.Effect == LightEffect.Ripple && Session.Status.Connected;
        if (on == (_ripple != null)) return;
        if (!on)
        {
            _ripple!.Dispose();
            _ripple = null;
            return;
        }
        var down = new HashSet<string>();
        _ripple = _watcher!.Watch(true, false, e =>
        {
            if (e.Key is not { } key) return false;
            if (!e.Down) down.Remove(key);
            else if (down.Add(key)) Session.Ripple(key == "Backslash" && Config.IsIso ? "IsoHash" : key);
            return false;
        });
    }

    bool _disposed;

    /// <summary>Gives the player copies of the macros that "Run macro" steps can reach.</summary>
    public void LendMacros(Macro? also = null)
    {
        var lent = new Dictionary<string, Macro>();
        var look = new Queue<Macro>(Config.Macros.Append(also).OfType<Macro>());
        while (look.TryDequeue(out var m))
            foreach (var s in m.Steps)
                if (s.Kind == StepKind.RunMacro && s.MacroId is { } id && !lent.ContainsKey(id) && Config.FindMacro(id) is { } other) lent[id] = other.Copy();
        _player.Library = lent;
    }

    string SlotName(string slot)
    {
        if (slot == Recorder.Slot) return "Macro stopped";
        var parts = slot.Split(':', 2);
        if (parts is [ShortcutSlot or StartSlot, var id]) return $"The macro \"{Config.FindMacro(id)?.Name}\"";
        return parts.Length == 2 ? ButtonTitle(ProfileOf(parts[0]), parts[0], parts[1]) : slot;
    }

    /// <summary>What started a macro and what runs: the part of the app, the device, its button, sound or word, and the macro. Such as "DeviceMacro M705 thumb button: A" or "SoundMacro Sound fish1: fish".</summary>
    public string RunTitle(RunningMacro r) => $"{Starter(r.Slot)}: {(r.Name.Length > 0 ? r.Name : r.Steps.Count == 1 ? MacroText.Short(r.Steps[0]) : "macro without a name")}";

    string Starter(string slot)
    {
        if (slot == Recorder.Slot) return "Macro recorder";
        if (slot.Split(':', 2) is not [var from, var id]) return slot;
        // The profile may have changed since the start. Words and sounds have ids of their own, so they are found in any of them.
        return from switch
        {
            StartSlot => "Windows start",
            ShortcutSlot => Config.FindMacro(id)?.HotKey is { } hot ? $"Shortcut {MacroText.Keys(hot.Keys)}" : "Shortcut",
            DeviceIds.Voice => $"VoiceMacro Word {Config.Profiles.SelectMany(p => p.Voice.Words).FirstOrDefault(w => w.Id == id)?.Text}".TrimEnd(),
            DeviceIds.Sound => $"SoundMacro Sound {Config.Profiles.SelectMany(p => p.Sound.Clips).FirstOrDefault(c => c.Id == id)?.Name}".TrimEnd(),
            DeviceIds.K95 => $"DeviceMacro K95 {id}",
            _ when DeviceIds.KindOf(from) == DeviceIds.G502X => $"DeviceMacro {NameOf(from) ?? Mouse?.Model.Name ?? "Mouse"} {MacroText.Lower(G502X.Find(id).Name)}",
            _ => $"DeviceMacro {ButtonName(ProfileOf(from), from, id)}"
        };
    }

    /// <summary>What a button is called in messages, with the name of the device when there are many of its kind.</summary>
    public string ButtonTitle(Profile profile, string device, string button)
    {
        string kind = DeviceIds.KindOf(device);
        return kind == DeviceIds.G502X && Config.Devices.Count(d => DeviceIds.KindOf(d.Id) == kind) > 1 ? $"{NameOf(device)} {G502X.Find(button).Name}" : ButtonName(profile, kind, button);
    }

    static string ButtonName(Profile profile, string device, string button) => device switch
    {
        DeviceIds.G502X => $"mouse {G502X.Find(button).Name}",
        DeviceIds.OldK95 => $"K95 RGB {button}",
        DeviceIds.Scimitar => $"Scimitar {MacroText.Lower(DeviceMacro.Core.Scimitar.Controls.First(c => c.Id == button).Name)}",
        DeviceIds.G27 => $"G27 {MacroText.Lower(G27.Find(button).Name)}",
        DeviceIds.Controller => $"Game controller {Controllers.Find(button).Name}",
        DeviceIds.SideWinder => $"SideWinder X4 {MacroText.Lower(DeviceMacro.Core.SideWinder.Find(button).Name)}",
        DeviceIds.Marathon => $"M705 {MacroText.Lower(DeviceMacro.Core.Marathon.Find(button, DeviceMacro.Core.Marathon.OfOld).Name)}",
        DeviceIds.Naga => $"Naga {MacroText.Lower(DeviceMacro.Core.Naga.Find(button).Name)}",
        DeviceIds.LogiKeys => $"G915 {button}",
        DeviceIds.MxMaster4 => $"MX Master {MacroText.Lower(MxMaster4.Find(button).Name)}",
        DeviceIds.Launchpad when PadPlace.Parse(button) is { } p =>
            $"Launchpad {(profile.PadPages.Count > 1 ? $"{profile.PadPages.FirstOrDefault(x => x.Id == p.Page)?.Name} " : "")}{p.Name}",
        DeviceIds.StreamDeck when DeckPlace.Parse(button) is { } p =>
            $"Stream Deck {(profile.DeckPages.Count > 1 ? $"{profile.DeckPages.FirstOrDefault(x => x.Id == p.Page)?.Name} " : "")}{p.Name}",
        DeviceIds.Voice => $"the word \"{profile.Voice.Words.FirstOrDefault(w => w.Id == button)?.Text}\"",
        DeviceIds.Sound => $"the sound \"{profile.Sound.Clips.FirstOrDefault(c => c.Id == button)?.Name}\"",
        _ => button
    };

    /// <summary>The keys are left to other programs until there is something to listen for.</summary>
    internal void SetHotKeys()
    {
        // While recording, a shortcut belongs to what is recorded.
        var macros = Recorder.Aside || Recorder.State == RecorderState.Recording ? [] : Config.Macros.Where(m => m.HotKey != null).ToDictionary(m => m.Id, m => m.HotKey!.Keys);
        _keys.SetMacros(macros, SetOwnKeys);
    }

    void SetOwnKeys()
    {
        _keys.Set(HotKeys.Use.Voice, !Recorder.Aside && Voice != null && Config.VoiceKey && Config.Profiles.Any(p => p.Voice.Words.Count > 0) ? Config.VoiceKeys : null);
        _keys.Set(HotKeys.Use.Sound, !Recorder.Aside && Sound != null && Config.SoundKey && Config.Profiles.Any(p => p.Sound.Clips.Count > 0) ? Config.SoundKeys : null);
        Recorder.SetKeys();
    }

    /// <summary>Uses the sound devices in the settings.</summary>
    void SetSounds()
    {
        if (_sounds is Sounds s) s.Use(Config.SoundInput, Config.SoundOutput, Config.SecondSoundOutput);
    }

    public void ChooseSounds(string? input, string output, string? second, object? from = null)
    {
        (Config.SoundInput, Config.SoundOutput, Config.SecondSoundOutput) = (input, output, second);
        SetSounds();
        SoundsChosen(from);
    }

    /// <summary>The same sound settings are in several places, and those other than the one that changed them show the new choice.</summary>
    public event Action<object?>? SoundsChanged;

    public void SoundsChosen(object? from)
    {
        Touch();
        SoundsChanged?.Invoke(from);
    }

    /// <summary>The file with the pads of the separate Launchpad Macro app, or null when there is none.</summary>
    public static string? OldPads => Path.Combine(Paths.OldLaunchpad, "layout.json") is var f && File.Exists(f) ? f : null;

    public void ExportPads(string file)
    {
        try
        {
            File.WriteAllText(file, LaunchpadImport.Export(Config));
            Say($"The pads of {Config.Profiles.Count(p => p.HasPads)} profiles and their macros were saved to {file}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say($"The pads could not be saved: {e.Message}"); }
    }

    /// <summary>Brings in pads from an exported file, or from Launchpad Macro's own folder.</summary>
    public void ImportPads(string file)
    {
        ImportResult result;
        try { result = LaunchpadImport.Into(Config, File.ReadAllText(file), KeysBySign().GetValueOrDefault); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Say($"The pads could not be brought in, and nothing was changed. {e.Message}");
            return;
        }
        if (file == OldPads) ImportSoundOutputs();
        foreach (string s in result.Skipped) Log.Write($"Not brought in: {s}");
        Touch();
        Launchpad?.StartOver();
        StreamDeck?.StartOver();
        Reloaded?.Invoke();
        Say(Summary(result, "pads", "steps"));
    }

    /// <summary>The key that each sign is printed on.</summary>
    static Dictionary<string, string> KeysBySign()
    {
        var signs = new Dictionary<string, string>();
        foreach (var k in InputKeys.All.Where(k => !k.Extended && !k.Id.StartsWith("NumPad")))
            if (KeyLabels.InMacro(k.Id) is { Length: 1 } sign) signs.TryAdd(sign.ToLowerInvariant(), k.Id);
        return signs;
    }

    static string Summary(ImportResult r, string what, string parts) =>
        $"{r.Pads} {what} in {r.Profiles} {(r.Profiles == 1 ? "profile" : "profiles")} were brought in."
        + (r.Skipped.Count == 0 ? "" : $" {r.Skipped.Count} {parts} could not be brought in, the first being: {r.Skipped[0]}. All are in the log.");

    /// <summary>Brings in the words of the separate VoiceMacro app.</summary>
    public void ImportVoice(string file) => Import(() => TriggerImport.Voice(Config, File.ReadAllText(file), WindowsInput.KeyByCode), "words");

    /// <summary>Brings in the sounds of the separate SoundMacro app, from its settings file or its program file.</summary>
    public void ImportSounds(string file)
    {
        string folder = Path.GetDirectoryName(file)!;
        if (!file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) folder = Path.Combine(folder, "data");
        Import(() => TriggerImport.Sound(Config, File.ReadAllText(Path.Combine(folder, "settings.json")), KeysBySign().GetValueOrDefault, name =>
        {
            string from = Path.Combine(folder, "sounds", name);
            if (name.Length == 0 || !File.Exists(from)) return null;
            Directory.CreateDirectory(Paths.Recordings);
            string to = $"{Macro.NewId()}.wav";
            File.Copy(from, Path.Combine(Paths.Recordings, to));
            return to;
        }), "sounds");
    }

    void Import(Func<ImportResult> import, string what)
    {
        ImportResult result;
        try { result = import(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Say($"The {what} could not be brought in, and nothing was changed. {e.Message}");
            return;
        }
        foreach (string s in result.Skipped) Log.Write($"Not brought in: {s}");
        Touch();
        Reloaded?.Invoke();
        Say(Summary(result, what, "things"));
    }

    /// <summary>Removes recordings that no sound uses any more. Copied profiles share them.</summary>
    public void DropRecordings(IEnumerable<string> files)
    {
        var used = Config.Profiles.SelectMany(p => p.Sound.Clips).Select(c => c.File).ToHashSet();
        foreach (string f in files.Where(f => f.Length > 0 && !used.Contains(f)))
            try { File.Delete(Path.Combine(Paths.Recordings, f)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write($"Recording not removed: {e.Message}"); }
    }

    public void PlayRecording(SoundClip clip)
    {
        try { _sounds?.Play(Path.Combine(Paths.Recordings, clip.File), 100); }
        catch (Exception e) { Say($"The recording can't be played: {e.Message}"); }
    }

    void ImportSoundOutputs()
    {
        try
        {
            using var old = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(Paths.OldLaunchpad, "settings.json")));
            if (Config.SoundOutput.Length > 0 || Config.SecondSoundOutput != null) return;
            string? Name(string key) => old.RootElement.TryGetProperty(key, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;
            (Config.SoundOutput, Config.SecondSoundOutput) = (Name("sound_device") ?? "", Name("second_device"));
            SetSounds();
        }
        // The file is only there when the outputs were changed, and the standard one is fine otherwise.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException) { }
    }

    /// <summary>Call after changing which programs bring a profile into use.</summary>
    public void ProgramsChanged()
    {
        _switch.StartOver();
        Touch();
    }

    /// <summary>The program in front is only looked at while some profile has a program.</summary>
    void WatchPrograms() => _frontTimer.IsEnabled = Desktop != null && !_disposed && Config.SwitchProfiles && Config.HasPrograms;

    /// <summary>Changes the profile when the program in front has one.</summary>
    internal void FollowProgram()
    {
        // A window that is open, or a recording, belongs to the profile it was started in.
        if (_keepProfile > 0 || Dialog.AnyOpen || Recorder.State == RecorderState.Recording) return;
        if (_switch.Look(Config, Desktop!.ProgramInFront()) is not { } change || !Change(() => Config.Use(change))) return;
        var used = change.Parts.Select(p => $"{p.Key}: {p.Value.Name}");
        Log.Write($"Profile changed by the program in front: {string.Join(", ", change.Everything is { } all ? used.Prepend(all.Name) : used)}");
    }

    /// <summary>Programs don't change the profile until the result is disposed.</summary>
    public IDisposable KeepProfile()
    {
        _keepProfile++;
        return new Recorder.Ending(() => _keepProfile--);
    }

    void NextProfile() => Select((Config.Active + 1) % Config.Profiles.Count);

    static void Post(Action a) => Dispatcher.UIThread.Post(a);

    public void Start()
    {
        Session.Start();
        foreach (var m in Mice) m.Start();
        _mouseHub?.Start();
        Mx?.Start();
        Marathon?.Start();
        Naga?.Start();
        OldK95?.Start();
        Scimitar?.Start();
        Wheel?.Start();
        SideWinder?.Start();
        Controller?.Start();
        LogiKeys?.Start();
        Powerplay?.Start();
        Launchpad?.Start();
        StreamDeck?.Start();
        Headset?.Start();
        SetSounds();
        LendMacros();
        (Startup as WindowsStartup)?.Repair();
        WatchPrograms();
        if (Notice == null && !Session.Off && OtherSoftware.ICueRunning()) Say("iCUE is running and will fight over the lights. Close it.");
        if (Updater != null) _ = CleanUpLater(Updater);
    }

    /// <summary>Running for a while proves that this version works, so the previous one can go.</summary>
    static async Task CleanUpLater(Updater updater)
    {
        await Task.Delay(TimeSpan.FromSeconds(20));
        updater.CleanUp();
    }

    /// <summary>Looks for a newer version and offers it. Nothing is downloaded until the person agrees.</summary>
    public async Task CheckForUpdate()
    {
        if (Updater == null || UpdateBusy) return;
        ShowUpdate("Checking for updates", true);
        try
        {
            var update = await Task.Run(() => Updater.CheckAsync());
            ShowUpdate(update == null ? "You have the newest version" : $"Version {update.Version} is available", false);
            if (update != null) UpdateFound?.Invoke(update);
        }
        catch (Exception e)
        {
            Log.Write($"Update check failed: {e.Message}");
            ShowUpdate("Could not check for updates", false);
        }
    }

    /// <summary>Installs the version and returns true when it is ready to start.</summary>
    public async Task<bool> Install(Update update)
    {
        if (Updater == null || UpdateBusy) return false;
        ShowUpdate($"Downloading version {update.Version}", true);
        try
        {
            await Task.Run(() => Updater.InstallAsync(update));
            Log.Write($"Version {update.Version} is in place");
            return true;
        }
        catch (Exception e)
        {
            ShowUpdate("The update failed", false);
            Say(e is UnauthorizedAccessException
                ? "DeviceMacro can't write to its own folder. Move it to a folder of yours, such as Documents, and update again."
                : $"The update failed: {e.Message}");
            return false;
        }
    }

    void ShowUpdate(string text, bool busy)
    {
        UpdateBusy = busy;
        UpdateText = text;
        UpdateStateChanged?.Invoke();
    }

    public void Say(string text)
    {
        Notice = text;
        Log.Write(text);
        NoticeChanged?.Invoke(text);
    }

    void SaveSoon()
    {
        _dirty = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>Call after changing any setting.</summary>
    public void Touch()
    {
        SaveSoon();
        Config.SettleMacros();
        LendMacros();
        Session.SetUp(Config.SetupFor(DeviceIds.K95));
        foreach (var m in Mice) m.SetUp(Config.SetupFor(m.Device));
        Mx?.SetUp(Config.SetupFor(DeviceIds.MxMaster4));
        Marathon?.SetUp(Config.SetupFor(DeviceIds.Marathon));
        Naga?.SetUp(Config.SetupFor(DeviceIds.Naga));
        OldK95?.SetUp(Config.SetupFor(DeviceIds.OldK95));
        Scimitar?.SetUp(Config.SetupFor(DeviceIds.Scimitar));
        Wheel?.SetUp(Config.SetupFor(DeviceIds.G27));
        SideWinder?.SetUp(Config.SetupFor(DeviceIds.SideWinder));
        Controller?.SetUp(Config.SetupFor(DeviceIds.Controller));
        LogiKeys?.SetUp(Config.SetupFor(DeviceIds.LogiKeys));
        Powerplay?.SetLight(ProfileOf(DeviceIds.Powerplay).MatLight);
        Launchpad?.SetUp(Config.LaunchpadSetup());
        StreamDeck?.SetUp(DeckSetup());
        Headset?.SetUp(ProfileOf(DeviceIds.Headset).Headset);
        Voice?.SetUp(Config.VoiceSetup());
        Sound?.SetUp(Config.SoundSetup());
        SetClips();
        SetHotKeys();
        SetRipple();
        WatchPrograms();
        Changed?.Invoke();
    }

    /// <summary>A disabled device is left alone, also after a restart, until it is enabled again.</summary>
    public void SetOff(IDeviceSession device, bool off)
    {
        Config.DevicesOff.Remove(device.Device);
        if (off) Config.DevicesOff.Add(device.Device);
        Touch();
        device.Off = off;
    }

    /// <summary>Chooses the profile of everything.</summary>
    public void Select(int index)
    {
        if (index >= 0 && index < Config.Profiles.Count) Change(() => Config.Use(Config.Profiles[index]));
    }

    /// <summary>Changes which profiles are in use. Pages of a device start over only when its own profile is another one.</summary>
    /// <param name="change">Tells whether something changed.</param>
    bool Change(Func<bool> change)
    {
        var (pads, deck) = (ProfileOf(DeviceIds.Launchpad), ProfileOf(DeviceIds.StreamDeck));
        if (!change()) return false;
        Touch();
        if (pads != ProfileOf(DeviceIds.Launchpad)) Launchpad?.StartOver();
        if (deck != ProfileOf(DeviceIds.StreamDeck)) StreamDeck?.StartOver();
        Reloaded?.Invoke();
        return true;
    }

    public void RenameProfile(string name) => RenameProfile(Profile, name);

    public void RenameProfile(Profile profile, string name)
    {
        profile.Name = name;
        Touch();
        Reloaded?.Invoke();
    }

    public void SetLayout(Keyboards layout)
    {
        Config.Keyboard = layout;
        Touch();
        LayoutChanged?.Invoke();
    }

    /// <param name="like">The profile to copy, or null for an empty one.</param>
    public void AddProfile(Profile? like = null)
    {
        string name = FreeName(like == null ? "New profile" : $"{like.Name} copy");
        Config.Profiles.Add(like == null ? new Profile { Name = name } : like.Copy(name));
        Select(Config.Profiles.Count - 1);
    }

    string FreeName(string wanted)
    {
        string name = wanted;
        for (int i = 2; Config.Profiles.Any(p => p.Name == name); i++) name = $"{wanted} {i}";
        return name;
    }

    public void DeleteProfile(Profile profile)
    {
        if (Config.Profiles.Count < 2) return;
        var recordings = profile.Sound.Clips.Select(c => c.File).ToList();
        Change(() =>
        {
            Config.Remove(profile);
            DropRecordings(recordings);
            return true;
        });
    }

    /// <summary>For the test button of an "Open" step.</summary>
    public void OpenForTest(string target, string arguments, bool admin) => _input.Launch(target, arguments, admin);

    public void Test(Macro macro)
    {
        LendMacros(macro);
        var copy = macro.Copy();
        // A test has no key release, so it always plays once.
        copy.Repeat = RepeatMode.Once;
        _player.Press("Try it", copy);
    }

    /// <summary>Stops every running macro, sound and recording, lets go of keys and gives pads their own colors back.</summary>
    public void StopMacros() => Task.Run(() =>
    {
        _player.StopAll();
        _sounds?.Stop();
        _ = Clips?.Do(Turn.Off);
        Launchpad?.ResetLooks();
    });

    public bool MemoryBusy { get; private set; }
    public event Action? MemoryBusyChanged;

    /// <summary>Stores the current lights in one of the keyboard's own profiles. Only call this when the person asks for it.</summary>
    public Task SaveToKeyboard(int slot)
    {
        List<MemoryFile> layers;
        try { layers = StoredLights.Build(ProfileOf(DeviceIds.K95).Lighting, Config.IsIso); }
        catch (KeyboardMemoryException e)
        {
            Say(e.Message);
            return Task.CompletedTask;
        }
        return UseMemory(slot, m => m.SaveLights(slot, layers, Paths.KeyboardBackups),
            $"The lights are saved in keyboard profile {slot + 1}. They show when DeviceMacro is closed. If you see other lights then, press the keyboard's profile key.");
    }

    public bool MouseBusy { get; private set; }

    /// <summary>Stores the speeds and lights of this profile in the mouse itself. Only call this when the person asks for it.</summary>
    public async Task SaveToMouse(MouseSession mouse)
    {
        if (MouseBusy || ProfileOf(mouse.Device).SettingsOf(mouse.Device).Mouse is not { IsEmpty: false } settings) return;
        MouseBusy = true;
        MemoryBusyChanged?.Invoke();
        try
        {
            await mouse.Save(settings, Paths.MouseBackups);
            Say("The settings are saved in the mouse. It uses them also without DeviceMacro.");
        }
        catch (Exception e) { Say($"Saving to the mouse failed. {e.Message}"); }
        MouseBusy = false;
        MemoryBusyChanged?.Invoke();
    }

    public Task RestoreKeyboard(int slot) =>
        UseMemory(slot, m => m.RestoreLights(slot, Paths.KeyboardBackups), $"Keyboard profile {slot + 1} has its earlier lights again.");

    async Task UseMemory(int slot, Action<KeyboardMemory> work, string success)
    {
        if (MemoryBusy) return;
        MemoryBusy = true;
        MemoryBusyChanged?.Invoke();
        bool changing = false;
        try
        {
            await Session.UseMemory(m =>
            {
                try { work(m); }
                finally { changing = m.Changing; }
            });
            Say(success);
        }
        catch (Exception e)
        {
            Say(e is KeyboardMemoryException ? e.Message
                : changing ? $"Saving did not finish. {e.Message} Keyboard profile {slot + 1} may be empty until you save again. The copy on this PC is safe."
                : $"Nothing was changed on the keyboard. {e.Message}");
        }
        MemoryBusy = false;
        MemoryBusyChanged?.Invoke();
    }

    // --- backups -----------------------------------------------------------------------

    bool _replaced;
    /// <summary>The settings on the disk were replaced, and the app must start again to use them.</summary>
    public event Action? RestartNeeded;
    public const string RestoredArgument = "--restored";

    public Task SaveBackup(string file) => WriteBackup(Backup.Prepare(file, Config, Paths.Folder, Updater.CurrentVersion), $"The backup was saved to {file}");

    public Task ExportMacros(string file, IReadOnlyList<Macro> macros) =>
        WriteBackup(Backup.Prepare(file, Config, macros, Paths.Folder, Updater.CurrentVersion), $"{Count(macros.Count, "macro")} {(macros.Count == 1 ? "was" : "were")} saved to {file}");

    public static string Count(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";

    async Task WriteBackup(Action write, string success)
    {
        try
        {
            await Task.Run(write);
            Say(success);
        }
        catch (Exception e) when (IsFileProblem(e)) { Say($"The file could not be saved: {e.Message}"); }
    }

    static bool IsFileProblem(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or ArgumentException;

    /// <summary>Reads a backup without changing anything. Null when it can't be used, and the person is told why.</summary>
    public async Task<BackupContent?> OpenBackup(string file)
    {
        try { return await Task.Run(() => Backup.Read(file, Updater.CurrentVersion)); }
        catch (Exception e) when (IsFileProblem(e))
        {
            Say($"The file can't be used, and nothing was changed. {e.Message}");
            return null;
        }
    }

    /// <summary>Puts a backup in the place of all settings. What was there is kept in a backup of its own first.</summary>
    public async Task Restore(BackupContent backup)
    {
        if (_replaced) return;
        try
        {
            Directory.CreateDirectory(Paths.Backups);
            var keep = Backup.Prepare(Path.Combine(Paths.Backups, $"before-restore-{DateTime.Now:yyyyMMdd-HHmmss}.zip"), Config, Paths.Folder, Updater.CurrentVersion);
            await Task.Run(() =>
            {
                keep();
                Backup.Unpack(backup, Paths.Folder);
            });
            // From here on the old settings must not be saved over the new ones.
            _replaced = true;
            backup.Config.Save(Paths.Config);
        }
        catch (Exception e) when (IsFileProblem(e))
        {
            _replaced = false;
            Say($"The backup was not restored, and your settings are as they were. {e.Message}");
            return;
        }
        Log.Write($"Restored {backup.File}");
        RestartNeeded?.Invoke();
    }

    /// <summary>After the restart, tells that the backup is in use.</summary>
    public void SayRestored()
    {
        string? kept = Directory.Exists(Paths.Backups) ? Directory.GetFiles(Paths.Backups, "before-restore-*.zip").Max(StringComparer.Ordinal) : null;
        Say("The backup is now in use." + (kept == null ? "" : $" What you had before is kept in {kept}, and can be restored the same way."));
    }

    /// <summary>Adds the macros of a file to those that are here, and changes nothing else.</summary>
    public async Task ImportMacros(string file)
    {
        if (await OpenBackup(file) is not { } backup) return;
        int found = backup.Config.Macros.Count, added, without = 0;
        try
        {
            // The sounds of the other parts and the pictures of keys are not needed.
            backup.Config.Profiles = [new()];
            await Task.Run(() => Backup.Unpack(backup, Paths.Folder));
            added = Backup.AddMacros(Config, backup.Config, keys =>
            {
                bool taken = ListenShortcut.Problem(Config, keys, []).Length > 0;
                if (taken) without++;
                return taken;
            });
        }
        catch (Exception e) when (IsFileProblem(e))
        {
            Say($"The macros could not be brought in. {e.Message}");
            return;
        }
        Touch();
        Reloaded?.Invoke();
        Say(found == 0 ? "The file has no macros." : $"{Count(added, "macro")} {(added == 1 ? "was" : "were")} brought in."
            + (added < found ? $" {found - added} {(found - added == 1 ? "was" : "were")} here already." : "")
            + (without > 0 ? $" {Count(without, "shortcut")} {(without == 1 ? "was" : "were")} left out, because the keys are in use here." : ""));
    }

    /// <summary>Writes the settings and macros now instead of in a moment. False when it did not work, which the person has then been told.</summary>
    public bool Save()
    {
        _saveTimer.Stop();
        if (!_dirty || _replaced) return true;
        try
        {
            Config.Save(Paths.Config);
            _dirty = false;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Say($"Could not save settings: {e.Message}");
            return false;
        }
    }

    public void Dispose()
    {
        Save();
        _disposed = true;
        _frontTimer.Stop();
        _ripple?.Dispose();
        _keys.Dispose();
        Voice?.Dispose();
        Sound?.Dispose();
        _player.Dispose();
        Clips?.Dispose();
        Obs.Dispose();
        Discord.Dispose();
        Gamepad.Dispose();
        (_watcher as IDisposable)?.Dispose();
        _mouseHub?.Dispose();
        foreach (var m in Mice) m.Dispose();
        Mx?.Dispose();
        Marathon?.Dispose();
        Naga?.Dispose();
        OldK95?.Dispose();
        Scimitar?.Dispose();
        Wheel?.Dispose();
        SideWinder?.Dispose();
        Controller?.Dispose();
        LogiKeys?.Dispose();
        Powerplay?.Dispose();
        Launchpad?.Dispose();
        StreamDeck?.Dispose();
        _load?.Dispose();
        Headset?.Dispose();
        (_sounds as IDisposable)?.Dispose();
        Session.Dispose();
    }
}
