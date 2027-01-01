using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The first page: the devices, the parts of the app, what was open last and what runs now, each on cards, and the settings of all parts.</summary>
public sealed class HomePage : Page
{
    readonly AppModel _model;
    readonly Panel _front = new();
    readonly DeviceCards _devices;
    readonly AppCards _apps;
    readonly ProfileChooser _profiles;
    readonly ContentControl _settings = new() { IsVisible = false }, _sounds = new();
    (List<string>? Inputs, List<string>? Outputs) _found;

    /// <summary>A card was clicked.</summary>
    public event Action<string>? PartChosen;
    public event Action<DevicePage>? DeviceChosen;
    public event Action<RecentItem>? RecentChosen;

    public void Add(DevicePage page, DevicePage after)
    {
        _devices.Add(page, after);
        Follow(page);
    }

    void Follow(DevicePage page) => page.Session.StatusChanged += _ => Dispatcher.UIThread.Post(ShowProfiles);

    string _parts = "";

    /// <summary>Devices come and go, and their status often changes, so an open list of profiles is left alone when nothing here did.</summary>
    void ShowProfiles()
    {
        string now = string.Join("\n", _model.Devices.Where(d => d.Status.Present).Select(d => d.Device).Append(DeviceIds.Sound).Append(DeviceIds.Voice).Select(d => $"{d}: {_model.ProfileOf(d).Name}"));
        if (now == _parts) return;
        _parts = now;
        _profiles.Reload();
    }

    public HomePage(AppModel model, params DevicePage[] pages)
    {
        _model = model;
        var news = new NewsCard(model);
        var check = Ui.Button("Check for updates", () => _ = model.CheckForUpdate());
        var text = Ui.Hint("");
        void Show()
        {
            check.IsEnabled = model.Updater != null && !model.UpdateBusy;
            text.Text = model.UpdateText;
        }
        Show();
        model.UpdateStateChanged += Show;
        text.VerticalAlignment = VerticalAlignment.Center;

        var name = Ui.Row(new AppLogo(56), new StackPanel
        {
            Children = { new TextBlock { Text = "DeviceMacro", FontSize = 26, FontWeight = FontWeight.SemiBold }, Ui.Hint($"Version {Updater.CurrentVersion}") }
        });
        name.Spacing = 14;
        var corner = Ui.Row(Ui.Button("What's new", news.Toggle, "What the last updates brought"), check,
            Ui.Button("Settings", OpenSettings, "Audio, shortcuts, the connections to OBS and Discord, the game controller, the battery warning, the theme, backups and the log"));
        _profiles = new ProfileChooser(model, () => null, small: true);
        var top = new StackPanel { Spacing = 12, Margin = new(0, 0, 0, 14), Children = { new EndsPanel { Children = { name, corner, text } }, _profiles } };

        static StackPanel Part(string title, Control body) => new() { Spacing = 10, Children = { Ui.Heading(title), body } };
        var middle = new ScrollViewer
        {
            Content = new StackPanel
            {
                Spacing = 20, Margin = new(0, 0, 18, 4),
                Children =
                {
                    news, Part("Devices", _devices = new DeviceCards(model, pages, p => DeviceChosen?.Invoke(p))), Part("Apps", _apps = new AppCards(model, n => PartChosen?.Invoke(n))),
                    Part("Recent", new RecentList(model, r => RecentChosen?.Invoke(r)))
                }
            }
        };
        // The button that stops everything is always in the same place, whatever runs.
        var stop = new EmergencyButton(model.StopMacros) { HorizontalAlignment = HorizontalAlignment.Center };
        var keys = ShortcutRow.ChangeButton(model, HotKeys.Use.StopAll);
        keys.HorizontalAlignment = HorizontalAlignment.Center;
        void ShowKeys()
        {
            var now = Shortcuts.Keys(model.Config, HotKeys.Use.StopAll);
            keys.Content = now.Count > 0 ? MacroText.Keys(now) : "Add a shortcut";
            ToolTip.SetTip(keys, now.Count > 0 ? "The shortcut that stops all macros. A click changes it." : "Choose a shortcut that stops all macros");
        }
        ShowKeys();
        model.Changed += ShowKeys;
        var running = new RunningCard(model);
        Grid.SetRow(running, 1);
        var side = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 16, Width = 270, Children = { new StackPanel { Spacing = 6, Children = { stop, keys } }, running } };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(side, Dock.Right);
        // The colors go to the edges of the window, past the empty space around every page.
        ClipToBounds = false;
        _front.Children.AddRange([new LiveBackground(model) { Margin = new(-16, -10, -16, -16) }, new DockPanel { Children = { top, side, middle } }]);
        Content = new Panel { Children = { _front, _settings } };
        model.SoundsChanged += from => { if (from != this) Reload(); };
        foreach (var p in pages) Follow(p);
    }

    // --- settings ----------------------------------------------------------------------

    void OpenSettings()
    {
        (_front.IsVisible, _settings.IsVisible) = (false, true);
        ShowSettings();
        _ = FindDevices();
    }

    async Task FindDevices()
    {
        try
        {
            _found = await AudioSettings.Find();
            Reload();
        }
        catch (Exception e)
        {
            Log.Write($"Sound devices not read: {e}");
            _model.Say($"The sound devices could not be read: {e.Message}");
        }
    }

    /// <summary>The frame stays, so that the same tab is open after a change.</summary>
    Control SettingsFrame()
    {
        TabItem Tab(string name, Control body) => new() { Header = name, FontSize = 18, Content = new ScrollViewer { Content = body, FontSize = 14 } };
        var back = Ui.Row(Ui.Button("← Back", () => (_front.IsVisible, _settings.IsVisible) = (true, false)), Ui.Heading("Settings"));
        var tabs = new TabControl { Padding = new Thickness(0, 12, 0, 0), Items = { Tab("Audio", _sounds) } };
        var shortcuts = Ui.Column(Ui.Heading("All parts of the app"), Ui.Field(Shortcuts.NameOf(HotKeys.Use.StopAll), new ShortcutRow(_model, HotKeys.Use.StopAll)));
        if (_model.Voice != null || _model.Sound != null) shortcuts.Children.Add(Ui.Heading("Start and stop listening"));
        if (_model.Voice != null) shortcuts.Children.Add(Ui.Field("VoiceMacro", new ListenShortcut(_model, true)));
        if (_model.Sound != null) shortcuts.Children.Add(Ui.Field("SoundMacro", new ListenShortcut(_model, false)));
        shortcuts.Children.Add(Ui.Heading("Macro Recorder"));
        foreach (var use in Shortcuts.OfRecorder) shortcuts.Children.Add(Ui.Field(Shortcuts.NameOf(use), new ShortcutRow(_model, use)));
        shortcuts.Children.Add(Ui.Heading("ClipMacro"));
        foreach (var use in Shortcuts.OfClips) shortcuts.Children.Add(Ui.Field(Shortcuts.NameOf(use), new ShortcutRow(_model, use)));
        var card = Ui.Card(shortcuts);
        (card.Width, card.HorizontalAlignment, card.VerticalAlignment) = (760, HorizontalAlignment.Left, VerticalAlignment.Top);
        tabs.Items.Add(Tab("Shortcuts", card));
        tabs.Items.Add(Tab("Connections", new ConnectionPanel(_model)));
        tabs.Items.Add(Tab("Battery", new BatterySettings(_model)));
        tabs.Items.Add(Tab("Theme", new ThemeSettings(_model)));
        tabs.Items.Add(Tab("Backup", BackupCards()));
        tabs.Items.Add(Tab("Log", new LogPanel(_model)));
        if (_model.Startup is { } startup) tabs.Items.Add(Tab("Windows", StartupCard(startup)));
        DockPanel.SetDock(back, Dock.Top);
        return new DockPanel { Children = { back, tabs } };
    }

    Control StartupCard(IStartup startup)
    {
        var open = new CheckBox { Content = "Open DeviceMacro when Windows starts" };
        var macros = new ContentControl();
        List<(string, string?)> shown = [];
        void ShowMacros()
        {
            macros.IsEnabled = open.IsChecked == true;
            List<(string, string?)> now = [("No macro", null), .. _model.Config.Macros.OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).Select(m => (m.Name, (string?)m.Id))];
            string? chosen = _model.Config.FindMacro(_model.Config.StartMacro)?.Id;
            if (now.SequenceEqual(shown) && (macros.Content as ComboBox)?.SelectedIndex == now.FindIndex(m => m.Item2 == chosen)) return;
            shown = now;
            var box = Ui.Choice(now, chosen, id =>
            {
                _model.Config.StartMacro = id;
                _model.Touch();
            });
            Avalonia.Automation.AutomationProperties.SetName(box, "Macro when Windows starts");
            macros.Content = box;
        }
        _model.Changed += ShowMacros;
        void Show()
        {
            try { open.IsChecked = startup.On; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Log.Write($"Startup entry not read: {e.Message}"); }
            ShowMacros();
        }
        open.IsCheckedChanged += (_, _) =>
        {
            bool on = open.IsChecked == true;
            try { if (on != startup.On) startup.Set(on); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                _model.Say($"Windows did not let this be changed: {e.Message}");
                Dispatcher.UIThread.Post(Show);
            }
            ShowMacros();
        };
        // It can be changed in the Task Manager too.
        open.AttachedToVisualTree += (_, _) => Show();
        Show();
        var card = Ui.Card(Ui.Column(Ui.Heading("Start with Windows"), open, Ui.Hint("Its window opens after you sign in to Windows, and your macros and lights are in use right away."),
            Ui.Field("Play this macro right away", macros), Ui.Hint("It plays once each time Windows opens DeviceMacro, and not when you open it yourself or after an update. Windows opens programs in the first moments after you sign in. A macro that uses a device waits up to 15 seconds for it to connect.")));
        (card.Width, card.HorizontalAlignment, card.VerticalAlignment) = (760, HorizontalAlignment.Left, VerticalAlignment.Top);
        return card;
    }

    Control BackupCards()
    {
        var save = new Button { Content = "Save a backup" };
        save.Classes.Add("accent");
        save.Click += async (_, _) =>
        {
            if (await BackupFiles.Save(this, "Save a backup", $"DeviceMacro-backup-{DateTime.Now:yyyy-MM-dd}") is not { } file) return;
            save.IsEnabled = false;
            await _model.SaveBackup(file);
            save.IsEnabled = true;
        };
        var restore = new Button { Content = "Restore a backup" };
        restore.Click += async (_, _) => { if (await BackupFiles.Open(this, "Restore a backup") is { } file) await AskToRestore(file); };
        var cards = Ui.Column(
            Ui.Card(Ui.Column(Ui.Heading("Save"),
                Ui.Hint("Puts everything in one file: macros, profiles, buttons, lights, pads, words, sounds, pictures and settings. The sound files that macros play go with it. Lights and settings stored in a device's own memory, the speech model of VoiceMacro, and the connections to OBS and Discord do not."),
                Ui.Hint("The file also has every text that your macros type, passwords too, as plain text. To give a friend only some macros, use Export in the Macro Recorder."),
                Ui.Row(save))),
            Ui.Card(Ui.Column(Ui.Heading("Restore"),
                Ui.Hint("Replaces everything here with what is in the file, on this or another computer. What you have now is kept in a backup of its own first. DeviceMacro then starts again."),
                Ui.Hint("Only restore files you trust, because macros can open programs and type."),
                Ui.Row(restore))));
        (cards.Spacing, cards.Width, cards.HorizontalAlignment, cards.VerticalAlignment) = (14, 760, HorizontalAlignment.Left, VerticalAlignment.Top);
        return cards;
    }

    internal async Task AskToRestore(string file)
    {
        if (await _model.OpenBackup(file) is not { } backup) return;
        if (backup.Note.MacrosOnly) _model.Say("This file has only macros. Bring them in with Import in the Macro Recorder.");
        else if (await new RestoreWindow(backup).Open(this)) await _model.Restore(backup);
    }

    const string FirstWindow = "This is what the main window uses, and what every new window starts with. A choice made in a new window is only for that window.";

    void ShowSettings()
    {
        _settings.Content ??= SettingsFrame();
        var (inputs, outputs) = _found;
        var cards = Ui.Column(Ui.Card(Ui.Column([Ui.Heading("Macros and Launchpad"), .. AudioSettings.Playing(_model, inputs, outputs, this)])));
        if (_model.Clips != null)
            cards.Children.Add(Ui.Card(Ui.Column([Ui.Heading("ClipMacro"), .. AudioSettings.Clips(_model, inputs ?? [], outputs ?? [], this, ShowSettings)])));
        if (_model.Voice != null)
            cards.Children.Add(Ui.Card(Ui.Column(Ui.Heading("VoiceMacro"), AudioSettings.Form(("Microphone", AudioSettings.Microphone(_model, inputs ?? [], this), null)), Ui.Hint(FirstWindow))));
        if (_model.Sound != null)
        {
            var (lines, hint) = AudioSettings.Source(_model, inputs ?? [], outputs ?? [], this, ShowSettings, null);
            cards.Children.Add(Ui.Card(Ui.Column(Ui.Heading($"SoundMacro in the profile \"{_model.ProfileOf(DeviceIds.Sound).Name}\""), AudioSettings.Form(lines), Ui.Hint(hint), Ui.Hint(FirstWindow))));
        }
        cards.Children.Add(Ui.Row(Ui.Button("Refresh", () => _ = FindDevices(), "Reads the sound devices again")));
        (cards.Spacing, cards.Width, cards.HorizontalAlignment) = (14, 760, HorizontalAlignment.Left);
        _sounds.Content = cards;
    }

    public override void Reload()
    {
        _profiles.Reload();
        ShowProfiles();
        _devices.Load();
        _apps.Load();
        if (_settings.IsVisible) ShowSettings();
    }

    public override void Refresh() => Reload();
    public override void OnKey(KeyEventArgs e, bool down) { }
    public override void StopCapture() { }
}
