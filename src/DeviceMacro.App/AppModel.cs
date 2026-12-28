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

    public AppModel(IKeyboardFinder finder, IInputSender input, Updater? updater = null, IMouseFinder? mouse = null)
    {
        Updater = updater;
        Config = Config.Load(Paths.Config, out var problem);
        Notice = problem;
        _player = new MacroPlayer(input);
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
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _saveTimer.Tick += (_, _) => Save();
    }

    static string SlotName(string slot)
    {
        var parts = slot.Split(':', 2);
        return parts[0] == DeviceIds.G502X ? G502X.Find(parts[1]).Name : parts[^1];
    }

    void NextProfile() => Select((Config.Active + 1) % Config.Profiles.Count);

    static void Post(Action a) => Dispatcher.UIThread.Post(a);

    public void Start()
    {
        Session.Start();
        Mouse?.Start();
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
        Changed?.Invoke();
    }

    public void Select(int index)
    {
        if (index == Config.Active || index < 0 || index >= Config.Profiles.Count) return;
        Config.Active = index;
        Touch();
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
        Config.Profiles.RemoveAt(Config.Active);
        Config.Active = Math.Min(Config.Active, Config.Profiles.Count - 1);
        Touch();
        Reloaded?.Invoke();
    }

    public void Test(Macro macro)
    {
        var copy = macro.Copy();
        // A test has no key release, so it always plays once.
        copy.Repeat = RepeatMode.Once;
        _player.Press("Try it", copy);
    }

    /// <summary>Stops every running macro and lets go of its keys.</summary>
    public void StopMacros() => Task.Run(() => _player.StopAll());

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
                : changing ? $"Saving did not finish. {e.Message} Keyboard profile {slot + 1} may stay dark until you save again. Its macros were not touched."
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
        _player.Dispose();
        Mouse?.Dispose();
        Session.Dispose();
    }
}
