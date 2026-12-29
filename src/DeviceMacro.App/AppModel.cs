using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Holds the settings, saves them, and passes changes to the devices. Used from the UI thread.</summary>
public sealed class AppModel : IDisposable
{
    readonly MacroPlayer _player;
    readonly DispatcherTimer _saveTimer;
    bool _dirty;

    public Config Config { get; }
    public Profile Profile => Config.Current;
    public KeyboardSession Session { get; }
    public MouseSession? Mouse { get; }
    public LaunchpadSession? Launchpad { get; }
    public VoiceListener? Voice { get; }
    public SoundListener? Sound { get; }
    readonly HotKeys _keys = new();
    readonly ISoundPlayer? _sounds;
    public Updater? Updater { get; }
    public string? Notice { get; private set; }

    /// <summary>The settings changed from outside the control being edited, so views must reload.</summary>
    public event Action? Reloaded;
    /// <summary>Any setting changed.</summary>
    public event Action? Changed;
    public event Action<string>? NoticeChanged;
    public event Action<Update>? UpdateFound;
    public event Action? UpdateStateChanged;
    public bool UpdateBusy { get; private set; }
    public string UpdateText { get; private set; } = "";

    public AppModel(IKeyboardFinder finder, IInputSender input, Updater? updater = null, IMouseFinder? mouse = null,
        ILaunchpadFinder? launchpad = null, ISoundPlayer? sounds = null, IAudioFinder? audio = null, ISpeechLoader? speech = null)
    {
        Updater = updater;
        Config = Config.Load(Paths.Config, out var problem);
        Notice = problem;
        _player = new MacroPlayer(input) { Sounds = _sounds = sounds };
        if (sounds is Sounds real) real.Problem += text => Post(() => Say(text));
        _player.Failed += (slot, why) => Post(() => Say($"{SlotName(slot)}: {why}"));
        Session = new KeyboardSession(finder, _player, Config.SetupFor(DeviceIds.K95));
        Session.ProfileKeyPressed += () => Post(NextProfile);
        Session.BrightnessChanged += b => Post(() => { Profile.Lighting.Brightness = b; Touch(); Reloaded?.Invoke(); });
        Session.WinLockChanged += on => Post(() => Say(on ? "Windows key is off" : "Windows key is on"));
        Session.StatusChanged += s => Log.Write($"Status: {s.Text}");
        Session.ReportSeen += text => Log.Write($"Report, {text}");
        Session.MemoryDetail += text => Log.Write($"Memory: {text}");
        if (mouse != null)
        {
            Mouse = new MouseSession(mouse, _player, input, Config.SetupFor(DeviceIds.G502X));
            Mouse.ProfileButtonPressed += () => Post(NextProfile);
            Mouse.Detail += Log.Write;
            bool warned = false;
            Mouse.StatusChanged += s =>
            {
                Log.Write($"Mouse: {s.Text}");
                if (!s.Connected || warned || !OtherSoftware.GHubRunning()) return;
                warned = true;
                Post(() => Say("Logitech G HUB is running and will fight over the mouse buttons. Quit it from the tray."));
            };
        }
        if (launchpad != null)
        {
            Launchpad = new LaunchpadSession(launchpad, _player, Config.LaunchpadSetup());
            _player.Pads = Launchpad;
            Launchpad.Detail += Log.Write;
            Launchpad.StatusChanged += s =>
            {
                Log.Write($"Launchpad: {s.Text}");
                if (s.Connected && OtherSoftware.LaunchpadMacroRunning())
                    Post(() => Say("Launchpad Macro is running too, so pads would do things twice. Quit it from its icon by the clock."));
            };
        }
        if (audio != null && speech != null)
        {
            Voice = new VoiceListener(audio, speech, _player, Config.VoiceSetup());
            Sound = new SoundListener(audio, _player, Paths.Recordings, Config.SoundSetup());
            Voice.Noted += (_, text) => Log.Write($"Voice: {text}");
            Sound.Noted += (_, text) => Log.Write($"Sound: {text}");
            _keys.Pressed += key => (key == HotKeys.F7 ? (Listener)Voice : Sound).Toggle();
            _keys.Taken += key => Post(() => Say($"F{key - HotKeys.F7 + 7} is already used by another program, so it can't start and stop listening."));
            SetHotKeys();
        }
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _saveTimer.Tick += (_, _) => Save();
    }

    string SlotName(string slot)
    {
        var parts = slot.Split(':', 2);
        return parts.Length == 2 ? ButtonName(Profile, parts[0], parts[1]) : slot;
    }

    /// <summary>What a button is called in messages.</summary>
    public static string ButtonName(Profile profile, string device, string button) => device switch
    {
        DeviceIds.G502X => $"mouse {G502X.Find(button).Name}",
        DeviceIds.Launchpad when PadPlace.Parse(button) is { } p =>
            $"Launchpad {(profile.PadPages.Count > 1 ? $"{profile.PadPages.FirstOrDefault(x => x.Id == p.Page)?.Name} " : "")}{p.Name}",
        DeviceIds.Voice => $"the word \"{profile.Voice.Words.FirstOrDefault(w => w.Id == button)?.Text}\"",
        DeviceIds.Sound => $"the sound \"{profile.Sound.Clips.FirstOrDefault(c => c.Id == button)?.Name}\"",
        _ => button
    };

    /// <summary>The keys are left to other programs until there is something to listen for.</summary>
    void SetHotKeys()
    {
        _keys.Set(HotKeys.F7, Config.VoiceKey && Config.Profiles.Any(p => p.Voice.Words.Count > 0));
        _keys.Set(HotKeys.F8, Config.SoundKey && Config.Profiles.Any(p => p.Sound.Clips.Count > 0));
    }

    /// <summary>Uses the sound devices in the settings.</summary>
    void SetSounds()
    {
        if (_sounds is Sounds s) s.Use(Config.SoundInput, Config.SoundOutput, Config.SecondSoundOutput);
    }

    public void ChooseSounds(string? input, string output, string? second)
    {
        (Config.SoundInput, Config.SoundOutput, Config.SecondSoundOutput) = (input, output, second);
        SetSounds();
        Touch();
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

    void NextProfile() => Select((Config.Active + 1) % Config.Profiles.Count);

    static void Post(Action a) => Dispatcher.UIThread.Post(a);

    public void Start()
    {
        Session.Start();
        Mouse?.Start();
        Launchpad?.Start();
        SetSounds();
        OldStartup.Remove();
        if (Notice == null && OtherSoftware.ICueRunning()) Say("iCUE is running and will fight over the lights. Close it.");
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

    /// <summary>Call after changing any setting.</summary>
    public void Touch()
    {
        _dirty = true;
        _saveTimer.Stop();
        _saveTimer.Start();
        Session.SetUp(Config.SetupFor(DeviceIds.K95));
        Mouse?.SetUp(Config.SetupFor(DeviceIds.G502X));
        Launchpad?.SetUp(Config.LaunchpadSetup());
        Voice?.SetUp(Config.VoiceSetup());
        Sound?.SetUp(Config.SoundSetup());
        SetHotKeys();
        Changed?.Invoke();
    }

    public void Select(int index)
    {
        if (index == Config.Active || index < 0 || index >= Config.Profiles.Count) return;
        Config.Active = index;
        Touch();
        Launchpad?.StartOver();
        Reloaded?.Invoke();
    }

    public void AddProfile(bool copy)
    {
        string name = FreeName(copy ? $"{Profile.Name} copy" : "New profile");
        Config.Profiles.Add(copy ? Profile.Copy(name) : new Profile { Name = name });
        Select(Config.Profiles.Count - 1);
    }

    string FreeName(string wanted)
    {
        string name = wanted;
        for (int i = 2; Config.Profiles.Any(p => p.Name == name); i++) name = $"{wanted} {i}";
        return name;
    }

    public void DeleteProfile()
    {
        if (Config.Profiles.Count < 2) return;
        var recordings = Profile.Sound.Clips.Select(c => c.File).ToList();
        Config.Profiles.RemoveAt(Config.Active);
        DropRecordings(recordings);
        Config.Active = Math.Min(Config.Active, Config.Profiles.Count - 1);
        Touch();
        Launchpad?.StartOver();
        Reloaded?.Invoke();
    }

    public void Test(Macro macro)
    {
        var copy = macro.Copy();
        // A test has no key release, so it always plays once.
        copy.Repeat = RepeatMode.Once;
        _player.Press("Try it", copy);
    }

    /// <summary>Stops every running macro and sound, lets go of keys and gives pads their own colors back.</summary>
    public void StopMacros() => Task.Run(() =>
    {
        _player.StopAll();
        _sounds?.Stop();
        Launchpad?.ResetLooks();
    });

    public bool MemoryBusy { get; private set; }
    public event Action? MemoryBusyChanged;

    /// <summary>Stores the current lights in one of the keyboard's own profiles. Only call this when the person asks for it.</summary>
    public Task SaveToKeyboard(int slot)
    {
        List<MemoryFile> layers;
        try { layers = StoredLights.Build(Profile.Lighting, Config.IsNordic); }
        catch (KeyboardMemoryException e)
        {
            Say(e.Message);
            return Task.CompletedTask;
        }
        return UseMemory(slot, m => m.SaveLights(slot, layers, Paths.KeyboardBackups),
            $"The lights are saved in keyboard profile {slot + 1}. They show when DeviceMacro is closed. If you see other lights then, press the keyboard's profile key.");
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

    void Save()
    {
        _saveTimer.Stop();
        if (!_dirty) return;
        try
        {
            Config.Save(Paths.Config);
            _dirty = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Say($"Could not save settings: {e.Message}");
        }
    }

    public void Dispose()
    {
        Save();
        _keys.Dispose();
        Voice?.Dispose();
        Sound?.Dispose();
        _player.Dispose();
        Mouse?.Dispose();
        Launchpad?.Dispose();
        (_sounds as IDisposable)?.Dispose();
        Session.Dispose();
    }
}
