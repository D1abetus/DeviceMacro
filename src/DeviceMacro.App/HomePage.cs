using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The first page: the logo, the profile, the version with its update check, what is going on now, and the settings of all parts.</summary>
public sealed class HomePage : Page
{
    readonly AppModel _model;
    readonly Panel _front = new();
    readonly StatusRow _status;
    readonly ProfileChooser _profiles;
    /// <summary>The connected devices, SoundMacro and VoiceMacro, each with its profile.</summary>
    readonly TextBlock _inUse = Ui.Hint("");
    readonly List<DevicePage> _pages;
    readonly ContentControl _settings = new() { IsVisible = false }, _sounds = new();
    (List<string>? Inputs, List<string>? Outputs) _found;

    public void Add(DevicePage page, DevicePage after)
    {
        _status.Add(page, after);
        _pages.Insert(_pages.IndexOf(after) + 1, page);
        Follow(page);
        ShowProfiles();
    }

    void Follow(DevicePage page) => page.Session.StatusChanged += _ => Dispatcher.UIThread.Post(ShowProfiles);

    /// <summary>Devices come and go, and their status often changes, so an open list of profiles is left alone when nothing here did.</summary>
    void ShowProfiles()
    {
        var lines = _model.Config.InOrder(_pages, p => p.Session.Device).Where(p => p.Status.Present).Select(p => (p.Title, p.Session.Device)).Append(("SoundMacro", DeviceIds.Sound)).Append(("VoiceMacro", DeviceIds.Voice));
        string now = string.Join("\n", lines.Select(l => $"{l.Item1}: {_model.ProfileOf(l.Item2).Name}"));
        if (now == _inUse.Text) return;
        _inUse.Text = now;
        _profiles.Reload();
    }

    public HomePage(AppModel model, params DevicePage[] pages)
    {
        (_model, _pages) = (model, [.. pages]);
        var check = Ui.Button("Check for updates", () => _ = model.CheckForUpdate());
        var text = Ui.Hint("");
        void Show()
        {
            check.IsEnabled = model.Updater != null && !model.UpdateBusy;
            text.Text = model.UpdateText;
        }
        Show();
        model.UpdateStateChanged += Show;
        var corner = Ui.Row(Ui.Hint($"Version {Updater.CurrentVersion}"), check, Ui.Button("Settings", OpenSettings, "Sounds, shortcuts, the connections to OBS and Discord, the game controller, the battery warning, the theme, backups and the log"));
        corner.Spacing = 16;
        _profiles = new ProfileChooser(model, () => null, small: true);
        text.VerticalAlignment = VerticalAlignment.Center;
        (_inUse.Margin, _inUse.MaxWidth, _inUse.HorizontalAlignment, _inUse.VerticalAlignment) = (new(0, 44, 0, 0), 420, HorizontalAlignment.Left, VerticalAlignment.Top);
        var top = new EndsPanel { VerticalAlignment = VerticalAlignment.Top, Children = { _profiles, corner, text } };
        var middle = new StackPanel
        {
            Spacing = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new AppLogo(300) { HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = "DeviceMacro", FontSize = 34, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center }
            }
        };
        Avalonia.Automation.AutomationProperties.SetAutomationId(middle, "HomeLogo");
        // Beside the logo, where it is found at once.
        var stop = new EmergencyButton(model.StopMacros) { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 80, 0) };
        _front.Children.AddRange([middle, top, _inUse, _status = new StatusRow(model, pages), stop]);
        Content = new Panel { Children = { _front, _settings } };
        model.SoundsChanged += from => { if (from != this) Reload(); };
        foreach (var p in pages) Follow(p);
        // The middle of the whole window, not of the space that the left edge and a notice leave.
        var move = new TranslateTransform();
        middle.RenderTransform = move;
        var level = new TranslateTransform();
        stop.RenderTransform = level;
        LayoutUpdated += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not { } window || this.TranslatePoint(new Point(Bounds.Width / 2, Bounds.Height / 2), window) is not { } now) return;
            (move.X, move.Y) = (window.Bounds.Width / 2 - now.X, window.Bounds.Height / 2 - now.Y);
            level.Y = move.Y;
        };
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
        var tabs = new TabControl { Padding = new Thickness(0, 12, 0, 0), Items = { Tab("Sounds", _sounds) } };
        var shortcuts = Ui.Column();
        if (_model.Voice != null || _model.Sound != null) shortcuts.Children.Add(Ui.Heading("Start and stop listening"));
        if (_model.Voice != null) shortcuts.Children.Add(Ui.Field("VoiceMacro", new ListenShortcut(_model, true)));
        if (_model.Sound != null) shortcuts.Children.Add(Ui.Field("SoundMacro", new ListenShortcut(_model, false)));
        shortcuts.Children.Add(Ui.Heading("Macro Recorder"));
        foreach (var use in Shortcuts.OfRecorder.Append(HotKeys.Use.StopAll)) shortcuts.Children.Add(Ui.Field(Shortcuts.NameOf(use), new ShortcutRow(_model, use)));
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
        if (_settings.IsVisible) ShowSettings();
    }

    public override void Refresh() => Reload();
    public override void OnKey(KeyEventArgs e, bool down) { }
    public override void StopCapture() { }
}
