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
    readonly RecentList _recent;
    readonly HomeSection[] _sections;
    readonly StackPanel _middle;
    readonly Border _editBar;
    const double Side = 270;
    bool _editing;
    readonly ContentControl _settings = new() { IsVisible = false }, _sounds = new();
    Images.ImageKeysPanel? _imageKeys, _videoKeys;
    TabControl? _tabs;
    (List<string>? Inputs, List<string>? Outputs) _found;

    /// <summary>The one whose shortcuts are in the settings.</summary>
    public Images.ImagePart? ImageMacro { get; init; }
    public Videos.VideoPart? VideoMacro { get; init; }

    /// <summary>The person wants to see the start guide again.</summary>
    public event Action? GuideAsked;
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
        string now = string.Join("\n", _model.Devices.Where(d => d.Status.Present).Select(d => d.Device).Append(DeviceIds.MacroPad).Append(DeviceIds.Sound).Append(DeviceIds.Voice).Select(d => $"{d}: {_model.ProfileOf(d).Name}"));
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
        var corner = Ui.Row(Ui.Button("What's new", news.Toggle, "What the last updates brought"), check, Ui.Button("Customize", () => Customize(!_editing), "Move, hide and resize the cards of this page"),
            Ui.Button("Settings", OpenSettings, "Audio, shortcuts, the connections to OBS and Discord, the game controller, the battery warning, the theme, backups and the log"));
        _profiles = new ProfileChooser(model, () => null, everywhere: true);
        var top = new StackPanel { Spacing = 12, Margin = new(0, 0, 0, 14), Children = { new EndsPanel { Children = { name, corner, text } }, _profiles } };

        StatisticsCards statistics = new(model);
        _recent = new RecentList(model, r => RecentChosen?.Invoke(r));
        _sections =
        [
            new(model, HomeLayout.Devices, "Devices", _devices = new DeviceCards(model, pages, p => DeviceChosen?.Invoke(p))), new(model, HomeLayout.Apps, "Apps", _apps = new AppCards(model, n => PartChosen?.Invoke(n))),
            new(model, HomeLayout.Recent, "Recent", _recent), new(model, HomeLayout.Statistics, "Statistics", statistics, () => statistics.Has)
        ];
        statistics.HasChanged += ShowSections;
        foreach (var s in _sections) s.Changed += ShowSections;
        var original = new Button { Content = "Restore the original" };
        original.Click += (_, _) => Ui.Confirm(original, "Bring back the original home page? Your devices go back to the app's own order too, also in DeviceMacro.", "Restore the original", () =>
        {
            model.Config.Home = new();
            model.Config.DeviceOrder = [];
            model.Touch();
            ShowSections();
        });
        var hint = Ui.Hint("Drag the cards to where you want them. The small buttons move, hide and resize them.");
        hint.VerticalAlignment = VerticalAlignment.Center;
        var done = Ui.Row(original, Ui.Button("Done", () => Customize(false)));
        DockPanel.SetDock(done, Dock.Right);
        _editBar = new Border { Background = Ui.Banner, CornerRadius = new(10), Padding = new(16, 10), Child = new DockPanel { Children = { done, hint } }, IsVisible = false };
        // Empty space at its right for the card of the running macros, which stays in its place, and for the edge of the window.
        _middle = new StackPanel { Spacing = 20, Margin = new(0, 0, Side + 18 + 16, 20), Children = { news, _editBar } };
        _middle.Children.AddRange(_sections);
        // The bar is at the edge of the window, and only seen while the mouse is on the page.
        var scroll = new ScrollViewer { Content = _middle, Margin = new(0, 0, -16, -16) };
        // Its top is level with the cards of the devices, which are below their heading.
        var side = new RunningCard(model) { Width = Side, Margin = new(0, 29, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        var below = new Panel { Background = Brushes.Transparent, Children = { scroll, side } };
        Avalonia.Controls.Primitives.ScrollBar? bar = null;
        void ShowBar() => bar?.Opacity = below.IsPointerOver ? 1 : 0;
        scroll.TemplateApplied += (_, e) =>
        {
            bar = e.NameScope.Find<Avalonia.Controls.Primitives.ScrollBar>("PART_VerticalScrollBar");
            ShowBar();
        };
        below.PropertyChanged += (_, e) => { if (e.Property == IsPointerOverProperty) ShowBar(); };
        DockPanel.SetDock(top, Dock.Top);
        // The colors go to the edges of the window, past the empty space around every page.
        ClipToBounds = false;
        _front.Children.AddRange([new LiveBackground(model) { Margin = new(-16, -10, -16, -16) }, new DockPanel { Children = { top, below } }]);
        Content = new Panel { Children = { _front, _settings } };
        ShowSections();
        model.SoundsChanged += from => { if (from != this) Reload(); };
        foreach (var p in pages) Follow(p);
    }

    internal void Customize(bool on)
    {
        _editing = on;
        _editBar.IsVisible = on;
        _devices.Editing = _apps.Editing = on;
        ShowSections();
    }

    /// <summary>The parts of the page in the person's order.</summary>
    void ShowSections()
    {
        foreach (var s in _sections) s.Load(_editing);
        _devices.Load();
        _apps.Load();
        _recent.Load();
        var order = _model.Config.Home.SectionsNow.Select(id => _sections.First(s => s.Id == id)).ToList();
        if (_middle.Children.OfType<HomeSection>().SequenceEqual(order)) return;
        _middle.Children.RemoveAll(order);
        _middle.Children.AddRange(order);
    }

    // --- settings ----------------------------------------------------------------------

    /// <summary>The settings whose texts have the words.</summary>
    internal IReadOnlyList<SearchItem> FindSettings(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        if (_settings.Content == null) ShowSettings();
        return Search.Find(SettingsIndex.Of(_tabs!), text);
    }

    internal void OpenSettings()
    {
        if (_settings.IsVisible) return;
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
        var back = Ui.Row(Ui.Button("← Back", () =>
        {
            StopCapture();
            (_front.IsVisible, _settings.IsVisible) = (true, false);
        }), Ui.Heading("Settings"), new SettingSearchBox(FindSettings));
        back.Spacing = 14;
        var tabs = _tabs = new TabControl { Padding = new Thickness(0, 12, 0, 0), Items = { Tab("General", new GeneralSettings(_model, () => GuideAsked?.Invoke())), Tab("Audio", _sounds) } };
        // Its pages scroll by themselves, so that the list of them stays in sight.
        tabs.Items.Add(new TabItem { Header = "Shortcuts", FontSize = 18, Content = ShortcutPages() });
        tabs.Items.Add(Tab("Connections", new ConnectionPanel(_model)));
        tabs.Items.Add(Tab("Battery", new BatterySettings(_model)));
        tabs.Items.Add(Tab("Theme", new ThemeSettings(_model)));
        tabs.Items.Add(Tab("Backup", BackupCards()));
        tabs.Items.Add(Tab("Log", new LogPanel(_model)));
        if (_model.Startup is { } startup) tabs.Items.Add(Tab("Windows", StartupCard(startup)));
        DockPanel.SetDock(back, Dock.Top);
        return new DockPanel { Children = { back, tabs } };
    }

    /// <summary>Every shortcut of the app, on a page for each part. Those that work everywhere are on the first one.</summary>
    Control ShortcutPages()
    {
        static TabItem Sub(string name, Control body, bool scrolls = true)
        {
            var card = Ui.Card(body);
            (card.Width, card.HorizontalAlignment, card.VerticalAlignment) = (760, HorizontalAlignment.Left, VerticalAlignment.Top);
            return new() { Header = name, FontSize = 16, Content = scrolls ? new ScrollViewer { Content = card, FontSize = 14 } : new ContentControl { Content = card, FontSize = 14 } };
        }
        Control Of(string name, string about, HotKeys.Use[] uses) => Ui.Column([Ui.Heading(name), Ui.Hint(about), .. uses.Select(u => Ui.Field(Shortcuts.NameOf(u), new ShortcutRow(_model, u)))]);
        var general = Ui.Column(Ui.Heading("All parts of the app"), Ui.Field(Shortcuts.NameOf(HotKeys.Use.StopAll), new ShortcutRow(_model, HotKeys.Use.StopAll)));
        if (_model.Voice != null || _model.Sound != null) general.Children.Add(Ui.Heading("Start and stop listening"));
        if (_model.Voice != null) general.Children.Add(Ui.Field("VoiceMacro", new ListenShortcut(_model, true)));
        if (_model.Sound != null) general.Children.Add(Ui.Field("SoundMacro", new ListenShortcut(_model, false)));
        var pages = new TabControl
        {
            TabStripPlacement = Dock.Left, Padding = new Thickness(18, 0, 0, 0),
            Items =
            {
                Sub("General", general),
                Sub("Macro Recorder", Of("Macro Recorder", "These work while a macro is open in the Macro Recorder, also inside another program.", Shortcuts.OfRecorder)),
                Sub("ClipMacro", Of("ClipMacro", "These work while ClipMacro is open or records, also inside another program.", Shortcuts.OfClips))
            }
        };
        if (ImageMacro is { } images)
        {
            _imageKeys = new Images.ImageKeysPanel(_model, images.Commands);
            Long("ImageMacro", _imageKeys, new Images.ScreenKeys(_model));
        }
        if (VideoMacro is { } videos)
        {
            _videoKeys = new Images.ImageKeysPanel(_model, videos.Commands, "VideoMacro", Videos.VideoPart.Fixed);
            Long("VideoMacro", _videoKeys);
        }
        void Long(string name, Control keys, Control? first = null)
        {
            var title = first == null ? Ui.Column(Ui.Heading(name), Ui.Hint($"These work only in {name}.")) : Ui.Column(Ui.Heading(name), first, Ui.Hint($"The rest work only in {name}."));
            title.Margin = new Thickness(0, 0, 0, 10);
            DockPanel.SetDock(title, Dock.Top);
            // Its list is long, so only the list moves and the search stays in sight.
            pages.Items.Add(Sub(name, new DockPanel { Children = { title, keys } }, false));
        }
        return pages;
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
            new BackupPlanCard(_model),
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
        if (backup.Note.Device != null) _model.Say($"This file has only the buttons and settings of {backup.Note.DeviceName}. Bring it in on the page of that device, from the menu with three dots.");
        else if (backup.Note.MacrosOnly) _model.Say("This file has only macros. Bring them in with Import in the Macro Recorder.");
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
        ShowSections();
        if (_settings.IsVisible) ShowSettings();
    }

    public override void Refresh() => Reload();
    public override void OnKey(KeyEventArgs e, bool down)
    {
        _imageKeys?.OnKey(e, down);
        _videoKeys?.OnKey(e, down);
    }


    public override void StopCapture()
    {
        _imageKeys?.StopCapture();
        _videoKeys?.StopCapture();
    }
}
