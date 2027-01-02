using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Holds the settings, saves them, and passes changes to the devices. Used from the UI thread.</summary>
public sealed partial class AppModel : IRunningMacros, IDeviceControl, IDisposable
{
    readonly MacroPlayer _player;
    readonly DispatcherTimer _saveTimer, _frontTimer, _lockTimer;
    readonly TakenKeys _taken;
    readonly ProfileSwitch _switch = new();
    int _keepProfile;
    bool _dirty;

    public Config Config { get; }
    /// <summary>The profile that was last given to everything. Devices, SoundMacro and VoiceMacro can have another one, see <see cref="ProfileOf"/>.</summary>
    public Profile Profile => Config.Current;
    /// <summary>The profile that a device, SoundMacro or VoiceMacro uses now.</summary>
    /// <param name="part">One of <see cref="DeviceIds"/>.</param>
    public Profile ProfileOf(string part) => Config.CurrentOf(part);

    readonly Dictionary<ChangeWarning, DateTime> _accepted = [];
    public void Accept(ChangeWarning warning, DateTime? now = null) => _accepted[warning] = now ?? DateTime.UtcNow;
    /// <summary>Whether this warning was accepted so short a while ago that it need not be shown again.</summary>
    public bool Accepted(ChangeWarning warning, DateTime? now = null) => _accepted.TryGetValue(warning, out var at) && (now ?? DateTime.UtcNow) - at < ChangeWarning.Rest;
    /// <summary>What the window calls a device.</summary>
    public Func<string, string> TitleOf { get; set; } = id => id;

    /// <summary>What can have a profile of its own: the devices that have been here, SoundMacro and VoiceMacro.</summary>
    public IReadOnlyList<(string Part, string Name)> ProfileParts =>
        [.. Devices.Where(d => d.Status.Present || d.Off || Config.FoldersMade.Contains(d.Device) || InRules(d.Device)).Select(d => (d.Device, TitleOf(d.Device))),
            (DeviceIds.MacroPad, "MacroPad"), (DeviceIds.Sound, "SoundMacro"), (DeviceIds.Voice, "VoiceMacro")];

    /// <summary>The name of one of <see cref="ProfileParts"/>, also when the device is not here now.</summary>
    public string PartName(string part) => ProfileParts.FirstOrDefault(p => p.Part == part).Name ?? Config.KnownAs(part)?.Name ?? TitleOf(part);

    /// <summary>The profile of all connected devices, SoundMacro and VoiceMacro, or null while they have different ones.</summary>
    public Profile? CommonProfile => Devices.Where(d => d.Status.Present).Select(d => d.Device).Append(DeviceIds.MacroPad).Append(DeviceIds.Sound).Append(DeviceIds.Voice)
        .Select(ProfileOf).Distinct().ToList() is [var one] ? one : null;

    bool InRules(string part) => Config.OtherProgramsParts?.Contains(part) == true || Config.Profiles.Any(p => p.Programs.Any(r => r.Parts?.Contains(part) == true));
    public DeckPainter DeckPainter { get; } = new();
    public BatteryWarnings Batteries { get; }
    public VoiceListener? Voice { get; }
    public SoundListener? Sound { get; }
    /// <summary>The speech model that VoiceMacro and the captions of VideoMacro share. Null in tests that do not need it.</summary>
    public ISpeechLoader? Speech { get; }
    /// <summary>What OBS and Discord need for their connections.</summary>
    public ConnectionStore Connections { get; } = Secrets.Store(Paths.Connections);
    public Messages Messages { get; }

    /// <summary>Sends the message of a step right away.</summary>
    public async Task TestMessage(MacroStep s, CancellationToken stop)
    {
        var file = s.Attach == null ? null : await Task.Run(() => MacroFiles.ToSend(s, Desktop ?? throw new InvalidOperationException("The screen can't be read here."), Screenshots), stop);
        if (s.Kind == StepKind.Email) await Messages.ByMail(s.Arguments, s.Title ?? "", s.Text ?? "", file, stop);
        else await Messages.ToDiscord(s.Title, s.Text ?? "", file, stop);
    }
    public ObsLink Obs { get; }
    public DiscordLink Discord { get; }
    /// <summary>The game controller that macros press.</summary>
    public Gamepad Gamepad { get; }
    /// <summary>Records clips for the "Record sound" step.</summary>
    public ClipRecorder? Clips { get; }
    public Videos.ScreenRecorder? ScreenRecorder { get; }
    readonly HotKeys _keys;
    readonly WindowsLoad? _load = OperatingSystem.IsWindows() ? WindowsLoad.Shared : null;
    readonly IInputWatcher? _watcher;
    readonly IInputSender _input;
    /// <summary>The mouse and the keys that this program moves itself.</summary>
    internal IInputSender Input => _input;
    internal IInputWatcher? Watcher => _watcher;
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
    /// <summary>The names of the macros that run now, each once. What a button does without a macro is told with the button.</summary>
    public IReadOnlyList<string> RunningMacros => [.. Running.Select(r => r.Name.Length > 0 ? r.Name : RunTitle(r)).Distinct()];
    public IReadOnlyList<RunningMacro> Running => _player.Running;
    /// <summary>Stops one macro and its sounds.</summary>
    public void StopMacro(RunningMacro macro) => _player.Stop(macro);
    public IReadOnlyCollection<string>? StopKeys(RunningMacro r) => Recorder.StopKeys(r);
    public IReadOnlyCollection<string>? PauseKeys(RunningMacro r) => Recorder.PauseKeys(r);
    public bool Lasts(RunningMacro r) => Recorder.Lasts(r);
    public bool HasWindow(RunningMacro r) => Recorder.IsSlot(r.Slot) && Recorder.Debugs(r.Id);
    /// <summary>In the recorder, its window may have to go out of the way first.</summary>
    public void PauseMacro(RunningMacro r, bool on)
    {
        if (!Recorder.IsSlot(r.Slot)) _player.Pause(r, on);
        else if (on) Recorder.PausePlaying(r.Id);
        else Recorder.ContinuePlaying(r.Id);
    }
    /// <summary>What was copied in one window of ClipMacro can be pasted in all of them.</summary>
    public SoundData? CopiedSound { get; private set; }
    public event Action? SoundCopied;
    /// <summary>ClipMacro or ImageMacro saved a file. VideoMacro takes it to the video that it is a part of.</summary>
    public event Action<string>? FileSaved;
    public void TellSaved(string file) => FileSaved?.Invoke(file);
    public void CopySound(SoundData sound)
    {
        CopiedSound = sound;
        SoundCopied?.Invoke();
    }

    /// <summary>Takes the vocals out of songs. Null in tests that do not need it.</summary>
    public IVocalSplitter? Vocals { get; }
    /// <summary>Takes the background out of images in ImageMacro. Null in tests that do not need it.</summary>
    public IBackgroundRemover? Backgrounds { get; init; }
    public event Action<Update>? UpdateFound;
    public event Action? UpdateStateChanged;
    public bool UpdateBusy { get; private set; }
    public string UpdateText { get; private set; } = "";

    public AppModel(IKeyboardFinder finder, IInputSender input, Updater? updater = null, IMouseFinder? mouse = null,
        ILaunchpadFinder? launchpad = null, ISoundPlayer? sounds = null, IAudioFinder? audio = null, ISpeechLoader? speech = null,
        IDesktop? desktop = null, IInputWatcher? watcher = null, IMouseFinder? mx = null, IDeckFinder? deck = null, IHeadsetFinder? headset = null, IMouseFinder? logiKeys = null, IMouseFinder? powerplay = null, IMouseFinder? marathon = null, IBoxFinder? wheel = null, IBoxFinder? sideWinder = null, IKeyboardFinder? oldK95 = null, IBoxFinder? scimitar = null, IVocalSplitter? vocals = null, IRazerFinder? naga = null, IKeyMouseFinder? keyMouse = null, Func<GamepadLook, IGamepadLink>? gamepad = null, IBoxFinder? controller = null, INamelessButtons? nameless = null, IBoxFinder? bragi = null, IBoxFinder? blackWidow = null, IBoxFinder? via = null, IBoxFinder? stick = null, ISpeaker? speaker = null, IEventSource? events = null, IBoxFinder? panel = null, ISongs? songs = null, ClaudeLink? claude = null)
    {
        Vocals = vocals;
        Updater = updater;
        _input = input;
        _keys = new(watcher);
        bool first = !File.Exists(Paths.Config);
        Config = Config.Load(Paths.Config, out var problem);
        // Nothing is new to someone who has just begun.
        if (first) (Config.NewsSeen, Config.GuideDone) = (Updater.CurrentVersion.ToString(), false);
        Log.Use(Config.Log);
        Notice = problem;
        _player = new MacroPlayer(input) { Sounds = _sounds = sounds, Desktop = Desktop = desktop, Watcher = _watcher = watcher, Locked = events == null ? null : events.Locked, Screenshots = Screenshots, Speaker = Speaker = speaker };
        Connections.Problem += text => Post(() => Say(text));
        _player.Devices = this;
        _player.OpenWheel = () => Post(() => OpenWheel());
        (_player.Variables.KeyName, _player.Variables.ReadImage) = (KeyLabels.InMacro, ImageFile.Read);
        _kept = new(_player.Variables, Paths.Variables, Log.Write);
        Kept = new(Paths.Folder) { Log = Log.Write, Gone = m => { lock (_stepRecordings) _stepRecordings.UnionWith(new Config { Macros = [m] }.StepRecordings); } };
        // The person asked for these lines, so they come also when the log leaves out what macros do.
        _player.Log = text => Log.Write($"Macro: {text.ReplaceLineEndings(" ")}");
        _player.Obs = Obs = new ObsLink(Connections);
        var web = new HttpClient();
        _player.Discord = Discord = new DiscordLink(Connections, web);
        (_player.Messages, _player.Reveal) = (Messages = new(Connections, web), Secrets.Reveal);
        _player.Gamepad = Gamepad = new(gamepad ?? VigemGamepad.Open) { Look = Config.GamepadLook };
        MacroText.MacroName = id => Config.FindMacro(id)?.Name;
        MacroText.ProfileName = id => Config.FindProfile(id)?.Name;
        MacroText.PartName = PartName;
        Recorder = new(this, _player, _keys, watcher);
        ClipParts = new(SetHotKeys);
        _keys.Pressed += use => Post(() => OnHotKey(use));
        _keys.Released += use => Post(() => OnHotKeyUp(use));
        _keys.Taken += use => Post(() => Say($"The shortcut for {ShortcutName(use)} is already used by another program."));
        _keys.MacroPressed += id => Post(() => OnMacroKey(id));
        _keys.MacroTaken += id => Post(() => { if (Config.FindMacro(id) is { HotKey: { } k } m) Say($"The shortcut {MacroText.Keys(k.Keys)} of the macro \"{m.Name}\" is already used by another program."); });
        if (sounds is Sounds real) real.Problem += text => Post(() => Say(text));
        _player.Started += _ => MacrosRunningChanged?.Invoke();
        _player.Ended += _ => MacrosRunningChanged?.Invoke();
        _player.Played += (macro, saved) => Post(() => CountPlay(macro, saved));
        _countTimer.Tick += (_, _) =>
        {
            _countTimer.Stop();
            Save();
        };
        _player.SoundEnded += () => MacrosRunningChanged?.Invoke();
        _player.PauseChanged += () => MacrosRunningChanged?.Invoke();
        _player.LockActed += (name, what) => Post(() => Say($"{(name.Length > 0 ? $"\"{name}\"" : "The macro")} was {(what == LockAction.Pause ? "paused" : "stopped")}, because the computer was locked."));
        _player.Failed += (slot, why) => Post(() => Say($"{SlotName(slot)}: {why}"));
        var meter = audio == null ? null : new SoundMeter(audio);
        if (meter != null) meter.Problem += why => Log.Write($"The sound of the computer can't be followed: {why}");
        _feed = new(_load, meter);
        Claude = claude ?? new();
        _facts = new(_player.Variables, StateOf, songs, Claude.Fact);
        MakeDevices(_player, input, watcher, finder, oldK95, logiKeys, sideWinder, mouse, naga, keyMouse, scimitar, mx, marathon, nameless, powerplay, wheel, stick, controller, launchpad, deck, headset, bragi, blackWidow, via, panel);
        Batteries = new(this);
        FollowLive();
        if (desktop != null)
        {
            _player.ScreenRecorder = ScreenRecorder = new(audio, () => Config.ScreenRecording);
            ScreenRecorder.Started += take => Post(() => Say($"Recording {take.Place.Name}{(take.Note is { } note ? $". {note}" : "")}"));
            // VideoMacro tells it itself when it asked for the recording.
            ScreenRecorder.Saved += take => Post(() => { if (take.By == null) Say($"The recording of the screen was saved to {take.File}.{(take.Note is { } note ? $" {note}" : "")}"); });
            ScreenRecorder.Failed += (_, why) => Post(() => Say($"The recording of the screen failed. {why}"));
        }
        if (audio != null)
        {
            _player.Clips = Clips = new ClipRecorder(audio, () => _clipSetup);
            SetClips();
            Clips.Started += take => Post(() => Say(Clips.Takes.Count is > 1 and var n ? $"Recording {take.Name}, {n} recordings at the same time" : $"Recording {take.Name}"));
            Clips.PauseChanged += take => Post(() => Say(take.Paused ? $"The recording is paused: {take.Name}" : $"The recording goes on: {take.Name}"));
            Clips.Saved += (take, file, why) => Post(() => Say($"{(take.OnlyOpens ? take.End?.Minimized == true ? "The recording waits in a ClipMacro window on the taskbar. It is not saved yet." : "The recording opens in ClipMacro. It is not saved yet." : $"The clip was saved: {file}")}{(why == null ? "" : $" {why}")}"));
            Clips.LastSaved += file => Post(() => Say($"The last 30 seconds were saved: {file}"));
            Clips.Failed += (_, why) => Post(() => Say($"No clip was saved. {why}"));
            _player.Hearing = Hearing = new(audio, Paths.Recordings);
            _newMonitor = s => new SoundListener(audio, _player, Paths.Recordings, s);
        }
        lock (_stepRecordings) _stepRecordings.UnionWith(Config.StepRecordings);
        Kept.Clean(DateTime.UtcNow);
        if (audio != null && speech != null)
        {
            var shared = new SharedSpeech(speech);
            Speech = shared;
            _player.Voice = Commands = new(audio, shared);
            HeardLately words = new(), clips = new();
            _newVoice = n => new VoiceListener(audio, shared, _player, Config.VoiceSetup(n), words);
            _newTrial = s => new VoiceListener(audio, shared, _player, s);
            _newSound = n => new SoundListener(audio, _player, Paths.Recordings, Config.SoundSetup(n), clips);
            Voice = VoiceOf(1);
            Sound = SoundOf(1);
        }
        _taken = new(watcher, _player);
        _lockTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _lockTimer.Tick += (_, _) => SetKeyboards();
        SetHotKeys();
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _saveTimer.Tick += (_, _) => Save();
        _frontTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _frontTimer.Tick += (_, _) => FollowProgram();
        Events = events;
        if (events != null) _events = new(events, desktop);
        SetAbbreviations();
        _eventTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _eventTimer.Tick += (_, _) => _ = LookAtEvents();
    }

    /// <summary>Read by the recorder on its own thread, so replaced as a whole.</summary>
    volatile RecordingSetup _clipSetup = new(new(""), Paths.Clips);

    /// <summary>The variables of macros and their values now.</summary>
    public MacroVariables Variables => _player.Variables;
    /// <summary>The pages of ClipMacro that the shortcuts are for.</summary>
    internal ClipParts ClipParts { get; }
    public Screenshots Screenshots { get; } = new(Paths.Screenshots, PictureFile.Encode);
    public string ClipFolder => string.IsNullOrWhiteSpace(Config.ClipFolder) ? Paths.Clips : Config.ClipFolder;

    /// <summary>Plays a file for the person at this computer only.</summary>
    public Task Preview(string file, CancellationToken stop) => _sounds?.Preview(file, Config.ClipOutput, stop) ?? Task.CompletedTask;

    /// <summary>Hears the voice commands that macros wait for.</summary>
    public VoiceCommands? Commands { get; }
    /// <summary>The voices that read texts aloud.</summary>
    public ISpeaker? Speaker { get; }
    /// <summary>Says the text of a step, as a macro would.</summary>
    public Task SayText(MacroStep s, CancellationToken stop) => Talking.Say(Speaker, _sounds, s, null, stop);

    /// <summary>Hears the sounds that macros wait for, and records them.</summary>
    public SoundWaiter? Hearing { get; }
    readonly Func<SoundSetup, SoundListener>? _newMonitor;
    /// <summary>Shows how well the sounds of a step match what is heard. Null when sound can't be heard here.</summary>
    public SoundListener? MonitorOf(SoundSettings s) => _newMonitor?.Invoke(s.ToTest());

    /// <summary>The files of sounds that steps use or have used since the app started. Those that no step needs any more are removed at the end, because Cancel and Undo can still bring a step back.</summary>
    readonly HashSet<string> _stepRecordings = [];
    readonly VariableFile _kept;
    /// <summary>Older versions of macros, and the deleted ones.</summary>
    public MacroStore Kept { get; }

    /// <summary>Deletes macros so that they can be taken back from the recycle bin.</summary>
    public void DeleteMacros(IReadOnlyList<Macro> macros)
    {
        foreach (var m in macros)
        {
            if (m.AllSteps.Any()) Kept.Drop(m, DateTime.UtcNow);
            Config.DeleteMacro(m);
        }
        Touch();
    }

    /// <summary>Takes a macro back from the recycle bin. Its shortcut comes along if nothing else has the keys now.</summary>
    public Macro Restore(KeptMacro kept)
    {
        var m = kept.Macro.Copy();
        if (Config.FindMacro(m.Id) != null) m.Id = Macro.NewId();
        m.Name = Config.FreeMacroName(m.Name);
        if (Config.Folders.All(f => f.Id != m.Folder)) m.Folder = Config.General;
        if (m.HotKey is { } k && Shortcuts.Problem(Config, k.Keys, []).Length > 0) m.HotKey = null;
        Config.Macros.Add(m);
        Kept.Remove(kept, true);
        Touch();
        return m;
    }

    /// <summary>Saves a sound for a step, and returns the name of its file.</summary>
    public string SaveStepSound(float[] recording)
    {
        string file = (Hearing ?? throw new InvalidOperationException("Sounds can't be heard here.")).Save(recording);
        lock (_stepRecordings) _stepRecordings.Add(file);
        return file;
    }

    /// <summary>Plays a sound of a step on the output of that step.</summary>
    public void PlayRecording(SoundClip clip, string? output) => _sounds?.Play(Path.Combine(Paths.Recordings, clip.File), 100, only: output);

    void SetClips()
    {
        _clipSetup = new(Config.ClipSource, ClipFolder, Config.ClipMp3 ? SoundFiles.ToMp3 : null, Config.ClipTimed ? Config.ClipSeconds : null)
            { Channels = Config.ClipStereo ? 2 : 1, Rate = Config.ClipRate, Above = Config.ClipActivated ? Config.ClipLevel : null, Boost = Config.ClipBoost, Finish = SoundFiles.Finish };
        _lastSetup = _clipSetup with { Source = Config.LastSource };
        Clips?.Remember(Config.KeepLast ? () => _lastSetup : null);
    }

    /// <summary>The same for the last 30 seconds.</summary>
    volatile RecordingSetup _lastSetup = new(new(""), Paths.Clips);

    /// <summary>Saves what was heard just now among the clips, beside the window's thread.</summary>
    void SaveLast() => _ = Task.Run(() =>
    {
        try { Clips?.SaveLast(); }
        catch (Exception e)
        {
            Log.Write($"The last seconds were not saved: {e}");
            Post(() => Say($"No clip was saved. {e.Message}"));
        }
    });

    /// <summary>The speech model that VoiceMacro uses. Null when it can't be used here.</summary>
    public ISpeechLoader? Speech { get; }

    DeckSetup DeckSetup(string device) => Config.DeckSetup(id => MacroText.Describe(Config, device, id, ""), device);

    public bool MouseConnected => Devices.Any(d => d is MouseSession or MxSession && d.Status.Connected);

    /// <summary>For macros: changes the speed of the mouse whose button started the macro. From elsewhere, that of every supported mouse that is connected.</summary>
    void ChangeDpi(string from, int dpi)
    {
        var mice = Devices.Where(d => d is MouseSession or MxSession).ToList();
        if (mice.FirstOrDefault(m => m.Device == from) is { } own) mice = [own];
        else if (!MouseConnected) throw new InvalidOperationException("The mouse is not connected.");
        else mice.RemoveAll(m => !m.Status.Connected);
        foreach (var m in mice)
            if (m is MouseSession gaming) gaming.ChangeDpi(dpi);
            else
            {
                ((MxSession)m).ChangeDpi(dpi);
                TellSpeed(m.Device, dpi);
            }
    }

    /// <summary>A device that is seen for the first time gets a folder for its macros.</summary>
    void Found(string device, SessionStatus s)
    {
        if (s.Present) Post(() => { if (Config.MakeFolder(device)) Touch(); });
        if (DeviceIds.KindOf(device) == DeviceIds.K95) Post(SetRipple);
        if (DeviceIds.KindOf(device) is DeviceIds.SideWinder or DeviceIds.LogiKeys or DeviceIds.Bragi or DeviceIds.BlackWidow or DeviceIds.Via) Post(SetKeyboards);
    }

    Func<int, VoiceListener>? _newVoice;
    Func<int, SoundListener>? _newSound;
    readonly List<VoiceListener> _voices = [];
    readonly List<SoundListener> _soundListeners = [];
    /// <summary>The listeners of windows that are closed now.</summary>
    readonly HashSet<Listener> _resting = [];

    /// <summary>The listener of a window of VoiceMacro, counted from 1. Each has a microphone of its own, and the words are the same.</summary>
    public VoiceListener VoiceOf(int window) => ListenerOf(_voices, window, _newVoice!, "Voice");
    /// <summary>The same for SoundMacro and what it listens to.</summary>
    public SoundListener SoundOf(int window) => ListenerOf(_soundListeners, window, _newSound!, "Sound");

    static T ListenerOf<T>(List<T> all, int window, Func<int, T> make, string name) where T : Listener
    {
        while (all.Count < window)
        {
            int n = all.Count + 1;
            var made = make(n);
            made.Noted += (_, text) => Log.Write($"{name}{(n > 1 ? $" {n}" : "")}: {text}");
            all.Add(made);
        }
        return all[window - 1];
    }

    /// <summary>Tells whether the window of the listener is open. The shortcuts leave those of closed windows alone.</summary>
    internal void SetInUse(Listener listener, bool on)
    {
        if (on)
        {
            _resting.Remove(listener);
            return;
        }
        _resting.Add(listener);
        listener.Stop();
    }

    /// <summary>Tells whether the main window shows the page of this listener.</summary>
    internal Func<Listener, bool> InMainWindow { get; set; } = _ => true;

    /// <summary>
    /// Stops all windows of VoiceMacro or SoundMacro when any of them listens, and otherwise starts all of them.
    /// The main window starts only when it shows the part, or when the part has no other window.
    /// </summary>
    void ToggleListening(IReadOnlyList<Listener> listeners)
    {
        if (listeners.Any(l => !_resting.Contains(l) && l.State != ListenState.Off))
            foreach (var l in listeners.Where(l => !_resting.Contains(l))) l.Stop();
        else
            foreach (var l in ForShortcut(listeners)) l.Start();
    }

    /// <summary>Those that a shortcut starts.</summary>
    List<T> ForShortcut<T>(IReadOnlyList<T> listeners) where T : Listener
    {
        var all = listeners.Where(l => !_resting.Contains(l)).ToList();
        return [.. all.Where(l => l != listeners[0] || all.Count == 1 || InMainWindow(l))];
    }

    Func<VoiceSetup, VoiceListener>? _newTrial;
    int _trials;
    /// <summary>A listener for trying a word before it is saved. Null when sound can't be heard here.</summary>
    public VoiceListener? VoiceTrial(VoiceSetup setup) => _newTrial?.Invoke(setup);

    /// <summary>While a word is tried, the windows of VoiceMacro run nothing.</summary>
    public void TryWords(bool on)
    {
        _trials += on ? 1 : -1;
        SetVoices();
    }

    void SetVoices()
    {
        foreach (var (i, v) in _voices.Index()) v.SetUp(Config.VoiceSetup(i + 1) is var s && _trials > 0 ? s with { Test = true } : s);
    }

    string ShortcutName(HotKeys.Use use) => use switch
    {
        HotKeys.Use.Voice => $"VoiceMacro ({MacroText.Keys(Config.VoiceKeys)})", HotKeys.Use.Sound => $"SoundMacro ({MacroText.Keys(Config.SoundKeys)})", HotKeys.Use.Capture => "capturing (F2)",
        _ => $"{Shortcuts.FullName(use)} ({MacroText.Keys(Shortcuts.Keys(Config, use))})"
    };

    /// <summary>A shortcut asks for a capture of the screen.</summary>
    public event Action<HotKeys.Use>? ScreenAsked;

    internal void OnHotKey(HotKeys.Use use)
    {
        if (use == HotKeys.Use.Voice && Config.VoiceHold) ForShortcut(_voices).ForEach(v => v.Hold());
        else if (use == HotKeys.Use.Voice) ToggleListening(_voices);
        else if (use == HotKeys.Use.Sound) ToggleListening(_soundListeners);
        else if (Shortcuts.OfScreen.Contains(use)) ScreenAsked?.Invoke(use);
        else if (use == HotKeys.Use.ClipSaveLast) SaveLast();
        else if (use is HotKeys.Use.Wheel or HotKeys.Use.AutoClick) OnToolKey(use);
        else if (Shortcuts.OfClips.Contains(use)) ClipParts.OnHotKey(use);
        else Recorder.OnHotKey(use);
    }

    /// <summary>The key of a shortcut came up.</summary>
    internal void OnHotKeyUp(HotKeys.Use use)
    {
        // Also when holding was turned off meanwhile, so that no microphone stays open.
        if (use == HotKeys.Use.Voice) _voices.ForEach(v => v.Release());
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
        var steps = _player.Library.Values.Append(macro).SelectMany(m => m == macro || Runs(macro, m.Id) ? m.AllSteps : []).ToList();
        var kinds = steps.Select(s => s.Kind).ToHashSet();
        // A device that is asked about may be on its way too.
        var asked = steps.Select(s => s.If ?? s).Where(s => s.Kind == StepKind.IfDevice && !string.IsNullOrEmpty(s.Part)).Select(s => s.Part).ToHashSet();
        var charges = steps.Select(s => s.If ?? s).Where(s => s is { Kind: StepKind.IfBattery or StepKind.IfCharging, Part: not (DeviceIds.Computer or "") }).Select(s => s.Part).ToHashSet();
        bool Ready() => asked.All(IsConnected) && charges.All(c => BatteriesOf(c).Count > 0) && (!kinds.Contains(StepKind.MouseDpi) || MouseConnected)
            && (!kinds.Contains(StepKind.Headset) || Headset?.Status.Connected == true)
            && (!kinds.Contains(StepKind.StickMouse) || Devices.Any(d => d is ControllerSession && d.Status.Connected))
            && (!kinds.Contains(StepKind.KeyLight) || Devices.Any(d => d is KeyboardSession or BragiSession && d.Status.Connected))
            && (!kinds.Contains(StepKind.SteamMouse) || Devices.Any(d => d is ControllerSession && d.Status.Connected))
            && (!kinds.Overlaps([StepKind.PadColor, StepKind.PadPage, StepKind.PadStealth, StepKind.PadShow]) || Devices.Any(d => d is LaunchpadSession && d.Status.Connected))
            && (!kinds.Overlaps([StepKind.DeckPage, StepKind.DeckStealth]) || Devices.Any(d => d is DeckSession && d.Status.Connected));
        for (var since = System.Diagnostics.Stopwatch.StartNew(); !Ready() && since.Elapsed < StartWait;) await Task.Delay(50);
        if (_disposed) return;
        Log.Macro($"Playing \"{macro.Name}\", because Windows started");
        var copy = macro.Copy();
        copy.Repeat = RepeatMode.Once;
        _player.Press(MacroPlayer.Slot(StartSlot, macro.Id), copy);
    }

    /// <summary>Whether a macro starts another one, also through others.</summary>
    bool Runs(Macro macro, string id)
    {
        var seen = new HashSet<string>();
        bool Look(Macro m) => m.AllSteps.Any(s => s.Kind.PlaysMacro() && s.MacroId is { } next && seen.Add(next) && (next == id || Config.FindMacro(next) is { } other && Look(other)));
        return Look(macro);
    }

    /// <summary>Key presses are only watched while the ripple light needs them. They are not kept.</summary>
    void SetRipple()
    {
        IEnumerable<KeyboardSession> Rippling() => _kinds.First(k => k.Id == DeviceIds.K95).All.OfType<KeyboardSession>().Where(k => k.Status.Connected);
        bool on = _watcher != null && !_disposed && Rippling().Any(k => ProfileOf(k.Device).SettingsOf(k.Device).Lighting.FollowsKeys);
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
            else if (down.Add(key))
                foreach (var k in Rippling()) k.Ripple(key == "Backslash" && Config.IsIso ? "IsoHash" : key);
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
            foreach (var s in m.AllSteps)
                if (s.Kind.PlaysMacro() && s.MacroId is { } id && !lent.ContainsKey(id) && Config.FindMacro(id) is { } other) lent[id] = other.Copy();
        // A name from a variable can be that of any macro.
        if (Config.Macros.Append(also).OfType<Macro>().Any(m => m.AllSteps.Any(s => StepWords.Of(s, StepWords.Macro) != null)))
            foreach (var m in Config.Macros) lent.TryAdd(m.Id, m.Copy());
        _player.Library = lent;
    }

    /// <summary>The macro of the action has been deleted.</summary>
    public bool IsGone(ButtonAction a) => a.Kind == ActionKind.Macro && Config.FindMacro(a.MacroId) == null;

    /// <summary>Takes deleted macros off the buttons of one device.</summary>
    public void DropGone(Dictionary<string, ButtonAction> buttons)
    {
        foreach (var (id, a) in buttons.ToList())
            if (a.Without(IsGone) is { } left) buttons[id] = left;
            else buttons.Remove(id);
    }

    string SlotName(string slot)
    {
        slot = MacroPlayer.PlainSlot(slot);
        if (Recorder.IsSlot(slot)) return "Macro stopped";
        var parts = slot.Split(':', 2);
        if (parts is [ShortcutSlot or StartSlot or EventSlot or WheelSlot or MacroPlayer.BesideSlot, var id]) return $"The macro \"{Config.FindMacro(id)?.Name}\"";
        if (parts is [AbbreviationSlot, var typed]) return $"The abbreviation {typed}";
        if (parts is [ClickSlot, _]) return "Auto clicker";
        return parts.Length == 2 ? ButtonTitle(ProfileOf(parts[0]), parts[0], parts[1]) : slot;
    }

    /// <summary>What started a macro and what runs: the part of the app, the device, its button, sound or word, and the macro. Such as "DeviceMacro M705 thumb button: A" or "SoundMacro Sound fish1: fish".</summary>
    public string RunTitle(RunningMacro r) => $"{Starter(r.Slot)}: {(r.Name.Length > 0 ? r.Name : r.Steps.Count == 1 ? MacroText.Short(r.Steps[0]) : "macro without a name")}";

    string Starter(string slot)
    {
        slot = MacroPlayer.PlainSlot(slot);
        if (Recorder.IsSlot(slot)) return "Macro recorder";
        if (slot.Split(':', 2) is not [var from, var id]) return slot;
        // The profile may have changed since the start. Words and sounds have ids of their own, so they are found in any of them.
        return from switch
        {
            StartSlot => "Windows start",
            WheelSlot => "Wheel menu",
            AbbreviationSlot => "Abbreviation",
            ClickSlot => "Tools",
            MacroPlayer.BesideSlot => "Another macro",
            EventSlot => _eventTexts.TryGetValue(id, out string? what) ? $"Event {what}" : "Event",
            ShortcutSlot => Config.FindMacro(id)?.HotKey is { } hot ? $"Shortcut {MacroText.Keys(hot.Keys)}" : "Shortcut",
            DeviceIds.MacroPad => ButtonTitle(ProfileOf(from), from, id),
            DeviceIds.Voice => $"VoiceMacro Word {Config.Profiles.SelectMany(p => p.Voice.Words).FirstOrDefault(w => w.Id == id)?.Text}".TrimEnd(),
            DeviceIds.Sound => $"SoundMacro Sound {Config.Profiles.SelectMany(p => p.Sound.Clips).FirstOrDefault(c => c.Id == id)?.Name}".TrimEnd(),
            DeviceIds.K95 when !HasKin(from) && !KeyMap.IsKey(id) => $"DeviceMacro K95 {id}",
            DeviceIds.G502X when !HasKin(from) => $"DeviceMacro {NameOf(from) ?? Mouse?.Model.Name ?? "Mouse"} {MacroText.Lower(G502X.Find(id).Name)}",
            _ => $"DeviceMacro {ButtonTitle(ProfileOf(from), from, id)}"
        };
    }

    /// <summary>What a button is called in messages, with the name of the device when there are many of its kind.</summary>
    public string ButtonTitle(Profile profile, string device, string button)
    {
        string kind = DeviceIds.KindOf(device);
        var (what, name) = ButtonName(profile.SettingsOf(device), kind, button);
        if (HasKin(device)) return $"{NameOf(device)} {name}";
        return what.Length > 0 ? $"{what} {name}" : name;
    }

    /// <summary>What the kind of device is called, and its button.</summary>
    static (string Device, string Button) ButtonName(Profile profile, string kind, string button) => kind switch
    {
        DeviceIds.K95 or DeviceIds.OldK95 or DeviceIds.SideWinder or DeviceIds.LogiKeys or DeviceIds.Bragi or DeviceIds.BlackWidow or DeviceIds.Via when KeyMap.IsKey(button) =>
            (kind switch { DeviceIds.K95 => "K95", DeviceIds.OldK95 => "K95 RGB", DeviceIds.SideWinder => "SideWinder X4", DeviceIds.Bragi => "Corsair keyboard", DeviceIds.BlackWidow => "BlackWidow", DeviceIds.Via => "Keychron", _ => "G915" }, MacroText.Lower(OrdinaryKeys.Button(button).Name)),
        DeviceIds.G502X => ("mouse", G502X.Find(button).Name),
        DeviceIds.OldK95 => ("K95 RGB", button),
        DeviceIds.Scimitar => ("Scimitar", MacroText.Lower(DeviceMacro.Core.Scimitar.Controls.First(c => c.Id == button).Name)),
        DeviceIds.G27 => ("G27", MacroText.Lower(G27.Find(button).Name)),
        DeviceIds.Stick => ("Wheel or flight stick", MacroText.Lower(Sticks.NameOf(button))),
        DeviceIds.Panel => ("Keypad or dial", MacroText.Lower(Panels.NameOf(button))),
        DeviceIds.Controller => ("Game controller", Controllers.Find(button).Name),
        DeviceIds.SideWinder => ("SideWinder X4", MacroText.Lower(DeviceMacro.Core.SideWinder.Find(button).Name)),
        DeviceIds.Marathon => ("M705", MacroText.Lower(DeviceMacro.Core.Marathon.Find(button, DeviceMacro.Core.Marathon.OfOld).Name)),
        DeviceIds.Naga => ("Naga", MacroText.Lower(DeviceMacro.Core.Naga.Find(button).Name)),
        DeviceIds.KeyMouse => (KeyMouse.Models.First(m => m.Buttons.Any(b => b.Id == button)).Name, MacroText.Lower(KeyMouse.Find(button).Name)),
        DeviceIds.LogiKeys => ("G915", button),
        DeviceIds.Bragi => ("Corsair keyboard", DeviceMacro.Core.Bragi.Control(button).Name),
        DeviceIds.BlackWidow => ("BlackWidow", DeviceMacro.Core.BlackWidow.Find(button).Name),
        DeviceIds.Via => ("Keychron", DeviceMacro.Core.Via.Find(button).Name),
        DeviceIds.MxMaster4 => ("MX Master", MacroText.Lower(MxMaster4.Find(button).Name)),
        DeviceIds.Launchpad when PadPlace.Parse(button) is { } p =>
            ("Launchpad", $"{(profile.PadPages.Count > 1 ? $"{profile.PadPages.FirstOrDefault(x => x.Id == p.Page)?.Name} " : "")}{p.Name}"),
        DeviceIds.StreamDeck when DeckPlace.Parse(button) is { } p =>
            ("Stream Deck", $"{(profile.DeckPages.Count > 1 ? $"{profile.DeckPages.FirstOrDefault(x => x.Id == p.Page)?.Name} " : "")}{p.Name}"),
        DeviceIds.MacroPad when DeckPlace.Parse(button) is { } p =>
            ("MacroPad", profile.FloatingPads.Find(x => x.Id == p.Page) is { } pad ? pad.IsSingle ? pad.Name : $"{pad.Name} {MacroText.Lower(p.Name)}" : MacroText.Lower(p.Name)),
        DeviceIds.Voice => ("", $"the word \"{profile.Voice.Words.FirstOrDefault(w => w.Id == button)?.Text}\""),
        DeviceIds.Sound => ("", $"the sound \"{profile.Sound.Clips.FirstOrDefault(c => c.Id == button)?.Name}\""),
        _ => ("", button)
    };

    /// <summary>The keys are left to other programs until there is something to listen for.</summary>
    internal void SetHotKeys()
    {
        // While recording, a shortcut belongs to what is recorded.
        var macros = Recorder.Aside || Recorder.State == RecorderState.Recording ? [] : Config.Macros.Where(m => m.HotKey != null).ToDictionary(m => m.Id, m => m.HotKey!.Keys);
        _keys.SetMacros(macros, SetOwnKeys);
        SetKeyboards();
    }

    /// <summary>
    /// Decides which ordinary keys start what is set on them. None do while a window asks for keys, a macro is recorded, or a macro that blocks the keyboard or mouse plays:
    /// the shortcut that stops it must get through, also when its key has a macro of its own.
    /// A K95 also gives them back on the lock screen, because it keeps them from Windows itself. The other way never works there.
    /// </summary>
    internal void SetKeyboards()
    {
        if (_disposed) return;
        bool aside = Recorder.Aside || Recorder.State == RecorderState.Recording || Recorder.Blocks;
        _taken.Use(aside ? [] : Devices.Where(d => d is SideWinderSession or LogiKeysSession or BragiSession or BlackWidowSession or ViaSession && d.Status.Connected).Select(d => (d.Device, Config.SetupFor(d.Device).Buttons)));
        var corsair = Devices.OfType<KeyboardSession>().ToList();
        bool any = corsair.Any(k => ProfileOf(k.Device).ButtonsOf(k.Device).Keys.Any(KeyMap.IsKey));
        _lockTimer.IsEnabled = any && Desktop != null;
        bool locked = any && Desktop?.IsLocked() == true;
        foreach (var k in corsair) k.KeysAside = aside || locked;
    }

    void SetOwnKeys()
    {
        _keys.Set(HotKeys.Use.Voice, !Recorder.Aside && Voice != null && Config.VoiceKey && Config.Profiles.Any(p => p.Voice.Words.Count > 0) ? Config.VoiceKeys : null);
        _keys.Set(HotKeys.Use.Sound, !Recorder.Aside && Sound != null && Config.SoundKey && Config.Profiles.Any(p => p.Sound.Clips.Count > 0) ? Config.SoundKeys : null);
        // While a macro is recorded, a shortcut belongs to what is recorded.
        bool clips = !Recorder.Aside && Recorder.State != RecorderState.Recording && ClipParts.Any;
        foreach (var use in Shortcuts.OfClips) _keys.Set(use, use == HotKeys.Use.ClipSaveLast ? !Recorder.Aside && Recorder.State != RecorderState.Recording && Config.KeepLast ? Config.ClipKeys.SaveLast : null : clips ? Shortcuts.Keys(Config, use) : null);
        bool screen = !Recorder.Aside && Recorder.State != RecorderState.Recording && Desktop != null;
        foreach (var use in Shortcuts.OfScreen) _keys.Set(use, screen ? Shortcuts.Keys(Config, use) : null);
        Recorder.SetKeys();
        SetToolKeys();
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
        foreach (var pads in All<LaunchpadSession>()) pads.StartOver();
        foreach (var deck in All<DeckSession>()) deck.StartOver();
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
        var used = Config.Recordings.ToHashSet();
        files = [.. files.Where(f => f.Length > 0 && !used.Contains(f))];
        if (!files.Any()) return;
        // A macro that can still be taken back needs its sounds.
        used.UnionWith(new Config { Macros = [.. Kept.All()] }.StepRecordings);
        foreach (string f in files.Where(f => f.Length > 0 && !used.Contains(f)))
            try { File.Delete(Path.Combine(Paths.Recordings, f)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write($"Recording not removed: {e.Message}"); }
    }

    /// <param name="file">One of the recordings of a sound.</param>
    public void PlayRecording(string file)
    {
        try { _sounds?.Play(Path.Combine(Paths.Recordings, file), 100); }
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

    /// <summary>The profile key of a device changes only that device.</summary>
    void NextProfile(string device) => Select((Config.Profiles.IndexOf(ProfileOf(device)) + 1) % Config.Profiles.Count, device);

    static void Post(Action a) => Dispatcher.UIThread.Post(a);

    public void Start()
    {
        StartDevices();
        SetSounds();
        LendMacros();
        (Startup as WindowsStartup)?.Repair();
        WatchPrograms();
        WatchEvents();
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
            Config.UpdateChecked = DateTime.UtcNow;
            SaveSoon();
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
            await BackupBeforeUpdate();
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

    /// <summary>Buttons copied from a device, to be pasted on any device with a picture of its buttons.</summary>
    public sealed record ButtonCopy(string Kind, IReadOnlyList<(string Id, ButtonAction? Action)> Buttons);
    public ButtonCopy? CopiedButtons { get; set; }

    public void Say(string text)
    {
        Notice = text;
        Log.Write(text);
        NoticeChanged?.Invoke(text);
    }

    /// <summary>Opens a file or a folder with the program that Windows has for it.</summary>
    public void OpenInWindows(string path)
    {
        try { _input.Launch(path, ""); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException) { Say($"{path} could not be opened: {e.Message}"); }
    }

    /// <summary>The settings are in the same folder.</summary>
    public void OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(Paths.Folder);
            _input.Launch(Paths.Folder, "");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException) { Say($"The folder {Paths.Folder} could not be opened: {e.Message}"); }
    }

    internal void SaveSoon()
    {
        _dirty = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>Call after changing the name or the steps of a macro.</summary>
    public void Edited(Macro macro)
    {
        macro.Edited = DateTime.UtcNow;
        Touch();
    }

    /// <summary>Call after changing any setting.</summary>
    public void Touch()
    {
        SaveSoon();
        Config.SettleMacros();
        LendMacros();
        foreach (var d in Devices) SetUp(d);
        SetVoices();
        foreach (var (i, s) in _soundListeners.Index()) s.SetUp(Config.SoundSetup(i + 1));
        ShowLive();
        SetClips();
        SetHotKeys();
        SetRipple();
        WatchPrograms();
        WatchEvents();
        SetAbbreviations();
        Changed?.Invoke();
    }

    /// <summary>The list of what was opened last has changed.</summary>
    public event Action? RecentChanged;

    /// <summary>Puts a macro, a sound file or an image file first in the list of the home page.</summary>
    public void Remember(RecentKind kind, string id)
    {
        Config.Remember(kind, id);
        SaveSoon();
        RecentChanged?.Invoke();
    }

    public void Forget(RecentItem item)
    {
        Config.Forget(item.Kind, item.Id);
        SaveSoon();
        RecentChanged?.Invoke();
    }

    /// <summary>A disabled device is left alone, also after a restart, until it is enabled again.</summary>
    public void SetOff(IDeviceSession device, bool off)
    {
        Config.DevicesOff.Remove(device.Device);
        if (off) Config.DevicesOff.Add(device.Device);
        Touch();
        device.Off = off;
    }

    /// <summary>Chooses the profile of everything, or of one device, SoundMacro or VoiceMacro.</summary>
    /// <param name="part">Null is everything. See <see cref="Config.UseIn"/>.</param>
    public void Select(int index, string? part = null)
    {
        if (index < 0 || index >= Config.Profiles.Count) return;
        var profile = Config.Profiles[index];
        Change(() => part == null ? Config.Use(profile) : Config.UseIn(part, profile));
    }

    Task<bool> IDeviceControl.IsActive(string? part, string? profile, CancellationToken stop) =>
        Dispatcher.UIThread.InvokeAsync(() => IsActive(part, profile), DispatcherPriority.Normal, stop).GetTask();

    /// <summary>Like a change by hand, it stays until another program with a profile comes to the front.</summary>
    Task IDeviceControl.Change(string? part, string? profile, CancellationToken stop) => Dispatcher.UIThread.InvokeAsync(() =>
    {
        var wanted = Wanted(part, profile);
        if (!_disposed) Select(Config.Profiles.IndexOf(wanted), part);
    }, DispatcherPriority.Normal, stop).GetTask();

    Task<bool> IDeviceControl.IsConnected(string? device, CancellationToken stop) =>
        Dispatcher.UIThread.InvokeAsync(() => IsConnected(device), DispatcherPriority.Normal, stop).GetTask();

    /// <summary>As the home page shows it. A device that is disabled in the app is not connected.</summary>
    public bool IsConnected(string? device) => string.IsNullOrEmpty(device) ? throw new InvalidOperationException("No device is chosen.")
        : Devices.Any(d => d.Device == device && d.Status.Connected);

    Task<IReadOnlyList<BatteryLevel>> IDeviceControl.Batteries(string? device, CancellationToken stop) =>
        Dispatcher.UIThread.InvokeAsync<IReadOnlyList<BatteryLevel>>(() => [.. BatteriesOf(device).Select(b => b.Level)], DispatcherPriority.Normal, stop).GetTask();

    /// <summary>The devices that may have a battery.</summary>
    public IReadOnlyList<(string Part, string Name)> BatteryParts => [.. ProfileParts.Where(p => Batteries.CanTell(p.Part))];

    /// <summary>The charge of a device, or of every device for null. Those whose charge is not known now are left out.</summary>
    public IReadOnlyList<(string Name, BatteryLevel Level)> BatteriesOf(string? device) => device == "" ? throw new InvalidOperationException("No device is chosen.")
        : [.. Devices.Where(d => (device == null || d.Device == device) && d.Status.Connected).Select(d => (PartName(d.Device), Level: Batteries.LevelOf(d.Device)!)).Where(b => b.Level != null)];

    /// <summary>Whether a device, SoundMacro or VoiceMacro uses the profile now. For everything, whether all of them do.</summary>
    public bool IsActive(string? part, string? profile)
    {
        var wanted = Wanted(part, profile);
        return (part == null ? CommonProfile : ProfileOf(part)) == wanted;
    }

    Profile Wanted(string? part, string? profile) =>
        part == "" ? throw new InvalidOperationException("No device is chosen for the profile.")
        : Config.FindProfile(profile) ?? Config.Profiles.FirstOrDefault(p => string.Equals(p.Name.Trim(), profile, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(profile == null ? "No profile is chosen." : "The profile of this step has been deleted, or there is none by that name. Choose another one in its settings.");

    /// <summary>Changes which profiles are in use. Pages of a device start over only when its own profile is another one.</summary>
    /// <param name="change">Tells whether something changed.</param>
    bool Change(Func<bool> change)
    {
        var before = Devices.Where(d => d is LaunchpadSession or DeckSession).Select(d => (Device: d, Profile: ProfileOf(d.Device))).ToList();
        if (!change()) return false;
        Touch();
        foreach (var (device, _) in before.Where(b => b.Profile != ProfileOf(b.Device.Device)))
            if (device is LaunchpadSession pads) pads.StartOver();
            else ((DeckSession)device).StartOver();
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
    /// <param name="part">What starts to use the new profile. Null is everything.</param>
    public void AddProfile(Profile? like = null, string? part = null)
    {
        string name = FreeName(like == null ? "New profile" : $"{like.Name} copy");
        Config.Profiles.Add(like == null ? new Profile { Name = name } : like.Copy(name));
        Select(Config.Profiles.Count - 1, part);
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
        var recordings = profile.Sound.Clips.SelectMany(c => c.Files).ToList();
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
        if (ScreenRecorder is { Now: { } film } films) _ = films.End(film);
        foreach (var pads in All<LaunchpadSession>()) pads.ResetLooks();
        LightsBack();
    });

    /// <summary>The copies of what a keyboard's memory had are named by its profiles only, so each keyboard has a folder of its own.</summary>
    static string BackupsOf(KeyboardSession keyboard) => DeviceIds.NumberOf(keyboard.Device) is > 1 and var n ? $"{Paths.KeyboardBackups}-{n}" : Paths.KeyboardBackups;

    public bool MemoryBusy { get; private set; }
    public event Action? MemoryBusyChanged;

    /// <summary>Stores the current lights in one of the keyboard's own profiles. Only call this when the person asks for it.</summary>
    public Task SaveToKeyboard(KeyboardSession keyboard, int slot)
    {
        List<MemoryFile> layers;
        try { layers = StoredLights.Build(ProfileOf(keyboard.Device).SettingsOf(keyboard.Device).Lighting, Config.IsIso); }
        catch (KeyboardMemoryException e)
        {
            Say(e.Message);
            return Task.CompletedTask;
        }
        return UseMemory(keyboard, slot, m => m.SaveLights(slot, layers, BackupsOf(keyboard)),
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

    /// <summary>The copies of what a Launchpad's memory had. Each Launchpad has a folder of its own.</summary>
    public static string BackupsOf(LaunchpadSession pads) => DeviceIds.NumberOf(pads.Device) is > 1 and var n ? $"{Paths.LaunchpadBackups}-{n}" : Paths.LaunchpadBackups;

    public bool PadsBusy { get; private set; }

    /// <summary>Stores a page of pads in one of the Launchpad's own places, or puts back what was there. Only call this when the person asks for it.</summary>
    /// <param name="save">Null puts the old content back.</param>
    /// <returns>False when nothing was done because the old content could not be copied.</returns>
    public async Task<bool> UseLaunchpadMemory(LaunchpadSession pads, int slot, PadSave? save, bool withoutCopy = false)
    {
        if (PadsBusy) return true;
        PadsBusy = true;
        MemoryBusyChanged?.Invoke();
        bool copied = true;
        string place = pads.Model?.MemorySlots.ElementAtOrDefault(slot) ?? $"place {slot + 1}";
        var (seen, changing) = (false, false);
        try
        {
            string backups = BackupsOf(pads);
            await pads.UseMemory(m =>
            {
                try { seen = save == null ? m.Restore(slot, backups) : m.Save(slot, save.Message, backups, withoutCopy); }
                finally { changing = m.Changed; }
            });
            string what = save == null ? $"{place} on the Launchpad has its old content again." : $"{Count(save.Saved.Count, "pad")} saved to {place} on the Launchpad. They work while DeviceMacro is closed or the Launchpad is disabled here.";
            Say(seen ? what : $"{place} was sent to the Launchpad, but it did not confirm what it has now. Disable the Launchpad here, press {place} on it and try the pads.");
        }
        catch (PadMemoryException e) when (e.NoCopy) { copied = false; }
        catch (Exception e)
        {
            Log.Write($"Launchpad memory: {e.Message}");
            Say(changing ? $"Saving to the Launchpad may not have worked. {e.Message} Try the pads in {place}, and save again or put back the old one if they are wrong." : e is PadMemoryException ? e.Message : $"Nothing was changed on the Launchpad. {e.Message}");
        }
        PadsBusy = false;
        MemoryBusyChanged?.Invoke();
        return copied;
    }

    public Task RestoreKeyboard(KeyboardSession keyboard, int slot) =>
        UseMemory(keyboard, slot, m => m.RestoreLights(slot, BackupsOf(keyboard)), $"Keyboard profile {slot + 1} has its earlier lights again.");

    async Task UseMemory(KeyboardSession keyboard, int slot, Action<KeyboardMemory> work, string success)
    {
        if (MemoryBusy) return;
        MemoryBusy = true;
        MemoryBusyChanged?.Invoke();
        bool changing = false;
        try
        {
            await keyboard.UseMemory(m =>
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

    /// <summary>The finished DeviceMacro.exe that macros become programs with, or null when the app runs from source.</summary>
    internal string? Program { get; set; } = Updater.FinishedProgram;

    /// <summary>Why a macro can't be a program of its own, or null when it can.</summary>
    public string? CompileProblem(Macro macro)
    {
        if (Program == null) return "Only the finished DeviceMacro.exe can make macros into programs.";
        if (!macro.AllSteps.Any()) return $"\"{macro.Name}\" has no steps yet.";
        var unfit = MacroExe.Unfit(Config, macro).Select(MacroText.Short).Distinct().ToList();
        return unfit.Count == 0 ? null : $"\"{macro.Name}\" can't be made into an exe, because these steps work only inside DeviceMacro: {string.Join(", ", unfit)}.";
    }

    /// <summary>Makes a program that plays the macro, on this or another computer, also without DeviceMacro.</summary>
    public Task CompileMacro(string file, Macro macro) =>
        WriteBackup(MacroExe.Prepare(file, Program!, Config, macro, Paths.Folder, Updater.CurrentVersion), $"\"{macro.Name}\" was made into {file}");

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
        int found = backup.Config.Macros.Count, added, without = 0, before = Config.Macros.Count;
        try
        {
            // The sounds of the other parts and the pictures of keys are not needed.
            backup.Config.Profiles = [new()];
            await Task.Run(() => Backup.Unpack(backup, Paths.Folder));
            added = Backup.AddMacros(Config, backup.Config, keys =>
            {
                bool taken = Shortcuts.Problem(Config, keys, []).Length > 0;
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
            + (without > 0 ? $" {Count(without, "shortcut")} {(without == 1 ? "was" : "were")} left out, because the keys are in use here." : "")
            + (Config.Macros.Skip(before).Any(m => m.Events != null) ? " Events that start the new macros are turned off. Turn them on with the event button of the macro." : ""));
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
        // After a backup was brought in, the steps are those of the backup, which are not read here any more.
        if (Save() && !_replaced) DropRecordings(_stepRecordings);
        _disposed = true;
        _typing?.Dispose();
        Clicker?.Close();
        _frontTimer.Stop();
        _eventTimer.Stop();
        _lockTimer.Stop();
        _countTimer.Stop();
        _taken.Dispose();
        _ripple?.Dispose();
        _keys.Dispose();
        foreach (var v in _voices) v.Dispose();
        foreach (var s in _soundListeners) s.Dispose();
        _player.Dispose();
        _kept.Dispose();
        Commands?.Dispose();
        Clips?.Dispose();
        ScreenRecorder?.Dispose();
        Obs.Dispose();
        Discord.Dispose();
        Gamepad.Dispose();
        (_watcher as IDisposable)?.Dispose();
        foreach (var k in _kinds) k.Hub?.Dispose();
        foreach (var d in Devices) d.Dispose();
        _feed.Dispose();
        _facts.Dispose();
        Claude.Dispose();
        (_sounds as IDisposable)?.Dispose();
    }
}
