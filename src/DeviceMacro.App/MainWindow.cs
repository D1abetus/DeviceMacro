using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.App.Images;
using DeviceMacro.App.Videos;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The left edge with the apps, and the one that is open.</summary>
public sealed class MainWindow : Window
{
    const double Wide = 212, Narrow = 72;
    static readonly IBrush Side = Themes.Brush(t => t.Edge);

    /// <summary>A line on the left edge. Home has no part, because it stays in this window.</summary>
    sealed class Entry
    {
        public required string Name { get; init; }
        public AppPart? Part { get; init; }
        public required Button Button { get; init; }
        public required Control Label { get; init; }
        public Button? PopOut { get; init; }
        /// <summary>Shows that some window of the part listens.</summary>
        public required Control On { get; init; }
        public List<Listener> Listeners { get; } = [];
        /// <summary>The windows of their own. The part of a closed one waits for the next.</summary>
        public List<Extra> More { get; } = [];
    }

    sealed class Extra(AppPart part)
    {
        public AppPart Part => part;
        public PartWindow? Window { get; set; }
    }

    readonly List<DevicesPart> _deviceParts = [];

    readonly AppModel _model;
    readonly HomePage _home;
    readonly List<Entry> _entries = [];
    readonly Border _main = new(), _edge = new() { Background = Side };
    readonly Button _shrink, _find;
    readonly SearchLayer _search;
    readonly StartGuide _guide;
    readonly NoticeBar _notice;
    Entry _open;
    Update? _update;

    public event Action? RestartRequested;

    /// <summary>One for each device, in the order of the tabs. The properties below are the first of their kind.</summary>
    readonly List<DevicePage> _pages;
    public IReadOnlyList<DevicePage> Pages => _pages;
    public KeyboardPage Keyboard => First<KeyboardPage>()!;
    public MousePage? Mouse => First<MousePage>();
    public MxPage? Mx => First<MxPage>();
    public MarathonPage? Marathon => First<MarathonPage>();
    public KeyMousePage? KeyMice => First<KeyMousePage>();
    public NagaPage? Naga => First<NagaPage>();
    public OldK95Page? OldK95 => First<OldK95Page>();
    public ScimitarPage? Scimitar => First<ScimitarPage>();
    public G27Page? Wheel => First<G27Page>();
    public StickPage? Stick => First<StickPage>();
    public PanelPage? Panel => First<PanelPage>();
    public SideWinderPage? SideWinder => First<SideWinderPage>();
    public BragiPage? Bragi => First<BragiPage>();
    public BlackWidowPage? BlackWidow => First<BlackWidowPage>();
    public ViaPage? Via => First<ViaPage>();
    public ControllerPage? Controller => First<ControllerPage>();
    public LogiKeysPage? LogiKeys => First<LogiKeysPage>();
    public PowerplayPage? Powerplay => First<PowerplayPage>();
    public HeadsetPage? Headset => First<HeadsetPage>();
    public LaunchpadPage? Launchpad => First<LaunchpadPage>();
    public StreamDeckPage? StreamDeck => First<StreamDeckPage>();
    public IReadOnlyList<MousePage> Mice => [.. _pages.OfType<MousePage>()];
    T? First<T>() where T : DevicePage => _pages.OfType<T>().FirstOrDefault();

    public VoicePage? Voice { get; }
    public SoundPage? Sound { get; }
    public RecorderPart Recorder { get; }
    public PadPart MacroPad { get; }
    public ClipPart ClipMacro { get; }
    public ImagePart ImageMacro { get; }
    public VideoPart VideoMacro { get; }
    Page Shown => (Page?)_open.Part ?? _home;

    public MainWindow(AppModel model)
    {
        _model = model;
        Themes.Use(ThemeMaker.Of(model.Config));
        TextZoom.Use(model.Config.TextSize);
        Motion.Use(model.Config.NoMotion);
        Title = "DeviceMacro";
        (Width, Height, MinWidth, MinHeight) = (1390, 900, 1090, 640);
        KeyLabels.Layout = model.Config.KeyboardNow;

        _pages = [.. model.Devices.Select(PageOf)];
        Voice = model.Voice != null ? new VoicePage(model) : null;
        Sound = model.Sound != null ? new SoundPage(model) : null;
        Recorder = new RecorderPart(model);
        MacroPad = new PadPart(model);
        ClipMacro = new ClipPart(model);
        ImageMacro = new ImagePart(model);
        VideoMacro = new VideoPart(model);
        model.TitleOf = id => _pages.FirstOrDefault(p => p.Session.Device == id)?.Title ?? id;
        _home = new HomePage(model, [.. _pages]) { ImageMacro = ImageMacro, VideoMacro = VideoMacro };
        _home.PartChosen += Open;
        _home.DeviceChosen += page =>
        {
            if (_deviceParts[0].Show(page)) Open("DeviceMacro");
        };
        _home.RecentChosen += item => _ = OpenRecent(item);

        _shrink = new Button { Width = 32, Height = 32, Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        _shrink.Click += (_, _) =>
        {
            model.Config.SmallEdge = !model.Config.SmallEdge;
            model.Touch();
            ShowEdge();
        };
        var list = new StackPanel { Spacing = 6, Margin = new Thickness(8, 10) };
        _find = new Button
        {
            Height = 32, Padding = new Thickness(8, 0), HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 0, 38, 0), Content = Ui.Row(new MacroEditor.Icon(MacroEditor.Glass, Ui.Muted, 18), new TextBlock { Text = "Search", Foreground = Ui.Muted })
        };
        AutomationProperties.SetName(_find, "Search everything");
        ToolTip.SetTip(_find, "Opens a macro, a device, a setting or a part of the app (Ctrl+K)");
        _find.Click += (_, _) => model.AskSearch();
        list.Children.Add(new Panel { Children = { _find, _shrink } });
        _open = Add(list, "Home", new AppLogo(36), null);
        Add(list, new DevicesPart(model, _deviceParts, _pages));
        model.DeviceAdded += session =>
        {
            var (page, last) = (PageOf(session), _pages.Last(p => DeviceIds.KindOf(p.Session.Device) == DeviceIds.KindOf(session.Device)));
            _pages.Insert(_pages.IndexOf(last) + 1, page);
            foreach (var devices in _deviceParts) devices.Add(page, last);
            _home.Add(page, last);
        };
        Add(list, Recorder);
        Add(list, MacroPad);
        model.Pads.Asked += place =>
        {
            Show();
            PartWindow.BringForward(this);
            Open("MacroPad");
            MacroPad.Choose(place);
        };
        if (Sound != null) Follow(Add(list, new ListenPart(model, Sound)), Sound.Listener);
        if (Voice != null) Follow(Add(list, new ListenPart(model, Voice)), Voice.Listener);
        Add(list, ClipMacro);
        ClipMacro.NewWindow += () => NewClipWindow();
        ClipMacro.TabTaken += tab => NewClipWindow(tab);
        ClipMacro.RecordBeside += () => ((ClipPart)NewClipWindow().Part).StartRecording();
        Add(list, ImageMacro);
        ImageMacro.NewWindow += with => NewImageWindow(with);
        ImageMacro.MovedOut += tab => ((ImagePart)NewImageWindow().Part).TakeTab(tab);
        Add(list, VideoMacro);
        Follow(VideoMacro);
        if (model.Clips is { } clips)
            clips.Saved += (take, file, why) =>
            {
                if (take is { By: null, End.After: ClipAfter.Open or ClipAfter.SaveAndOpen }) Dispatcher.UIThread.Post(() => ShowClip(file, why, take.End));
            };
        if (model.ScreenRecorder is { } films)
        {
            var ui = Dispatcher.UIThread;
            films.Ended += take => ui.Post(() => { if (take.By is VideoPart part && TopLevel.GetTopLevel(part) is Window w) PartWindow.BringForward(w); });
            films.Saved += take => { if (take.Opens) ui.Post(() => ShowFilm(take)); };
        }
        model.Screenshots.Open = (picture, file, minimized, tab) => Dispatcher.UIThread.Post(() => ShowShot(picture, file, minimized, tab));
        model.ScreenAsked += CaptureScreen;
        if (Sound != null) RecordFor(Sound, () => Open("SoundMacro"));
        _edge.Child = new ScrollViewer { Content = list };

        _notice = new NoticeBar(model, () => _ = UpdateNow());
        var root = new Grid { RowDefinitions = new("Auto,*"), Margin = new Thickness(16, 10, 16, 16), Children = { _notice, _main } };
        Grid.SetRow(_main, 1);
        DockPanel.SetDock(_edge, Dock.Left);
        (_search, _guide) = (new SearchLayer(Find), new StartGuide(model));
        _home.GuideAsked += ShowGuide;
        // ClipMacro needs the most room for its buttons.
        Content = new TextZoom(new Panel { Children = { new DockPanel { Children = { _edge, root } }, _search, _guide } }, new(1180, MinHeight));
        TextZoom.Grow(this);

        model.Reloaded += Reload;
        model.UpdateFound += update => _update = update;
        model.LayoutChanged += () =>
        {
            KeyLabels.Layout = model.Config.KeyboardNow;
            foreach (var p in Parts) p.Refresh();
        };
        model.InMainWindow = listener => _open.Part is ListenPart { Page: var page } && page.Listener == listener;
        PartWindow.Watch(this, () => _search.IsVisible || _guide.IsVisible ? null : Shown);
        PartWindow.WatchSearch(this, model);
        model.ButtonAsked += ShowButton;
        model.SearchAsked += () =>
        {
            if (!IsVisible) Show();
            PartWindow.BringForward(this);
            if (!_guide.IsVisible) _search.Open();
        };
        ShowEdge();
        Open(_open);
        Reload();
        if (model.Notice is { } n) _notice.Show(n, false);
    }

    DevicePage PageOf(IDeviceSession session) => session switch
    {
        KeyboardSession k when DeviceIds.KindOf(k.Device) == DeviceIds.OldK95 => new OldK95Page(_model, k),
        KeyboardSession k => new KeyboardPage(_model, k),
        LogiKeysSession keys => new LogiKeysPage(_model, keys),
        BragiSession corsair => new BragiPage(_model, corsair),
        BlackWidowSession razer => new BlackWidowPage(_model, razer),
        ViaSession via => new ViaPage(_model, via),
        SideWinderSession x4 => new SideWinderPage(_model, x4),
        MouseSession mouse => new MousePage(_model, mouse),
        NagaSession naga => new NagaPage(_model, naga),
        KeyMouseSession keys => new KeyMousePage(_model, keys),
        ScimitarSession scimitar => new ScimitarPage(_model, scimitar),
        MxSession mx => new MxPage(_model, mx),
        MarathonSession m705 => new MarathonPage(_model, m705),
        PowerplaySession mat => new PowerplayPage(_model, mat),
        G27Session wheel => new G27Page(_model, wheel),
        StickSession stick => new StickPage(_model, stick),
        PanelSession panel => new PanelPage(_model, panel),
        ControllerSession pad => new ControllerPage(_model, pad),
        LaunchpadSession launchpad => new LaunchpadPage(_model, launchpad),
        DeckSession deck => new StreamDeckPage(_model, deck),
        HeadsetSession headset => new HeadsetPage(_model, headset),
        _ => throw new NotSupportedException(session.GetType().Name)
    };

    IEnumerable<AppPart> Parts => _entries.SelectMany(e => e.More.Select(m => m.Part).Prepend(e.Part)).OfType<AppPart>();

    /// <param name="back">Goes back to the page when the sound is ready.</param>
    void RecordFor(SoundPage page, Action back) => page.RecordRequested += () =>
    {
        ClipMacro.Take(page.Order(back));
        Open("ClipMacro");
        // The main window can be behind the one where Record was pressed, or in the tray.
        if (TopLevel.GetTopLevel(ClipMacro) is not Window w) return;
        w.Show();
        PartWindow.BringForward(w);
    };

    static void Follow(Entry entry, Listener listener)
    {
        entry.Listeners.Add(listener);
        listener.StateChanged += () => Dispatcher.UIThread.Post(() => entry.On.IsVisible = entry.Listeners.Any(l => l.State is ListenState.On or ListenState.Starting));
    }

    Entry Add(StackPanel list, AppPart part) => Add(list, part.Title, part.NewIcon(), part);

    Entry Add(StackPanel list, string name, Control icon, AppPart? part)
    {
        var on = new Ellipse
        {
            Width = 11, Height = 11, Fill = new SolidColorBrush(Color.Parse("#3CCB7F")), Stroke = Ui.Panel, StrokeThickness = 1.5, IsVisible = false,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top
        };
        ToolTip.SetTip(on, "Listening");
        var picture = new Panel { Width = 44, Height = 40, Children = { icon, on } };
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        var label = new TextBlock { Text = name, FontSize = 14, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var button = new Button
        {
            Height = 62, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center,
            BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8), Padding = new Thickness(4),
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { picture, label } }
        };
        AutomationProperties.SetName(button, name);
        Button? out_ = null;
        if (part != null)
        {
            out_ = new Button
            {
                Content = new PopOutIcon(), Width = 26, Height = 26, Padding = new Thickness(0), Background = Brushes.Transparent, Margin = new Thickness(0, 0, 6, 0),
                HorizontalAlignment = HorizontalAlignment.Right, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(out_, $"{name} in its own window");
            ToolTip.SetTip(out_, "Open in its own window. Each press opens one more.");
        }
        var entry = new Entry { Name = name, Part = part, Button = button, Label = label, PopOut = out_, On = on };
        button.Click += (_, _) => Open(entry);
        var line = new Panel { Children = { button } };
        if (out_ != null)
        {
            out_.Click += (_, _) => PopOut(entry);
            line.Children.Add(out_);
            // The small edge has room only for the logos.
            var item = new MenuItem { Header = "Open in its own window" };
            item.Click += (_, _) => PopOut(entry);
            button.ContextFlyout = new MenuFlyout { Items = { item } };
        }
        _entries.Add(entry);
        list.Children.Add(line);
        return entry;
    }

    void ShowEdge()
    {
        bool small = _model.Config.SmallEdge;
        _edge.Width = small ? Narrow : Wide;
        _shrink.Content = small ? "»" : "«";
        _shrink.HorizontalAlignment = small ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        ToolTip.SetTip(_shrink, small ? "Show the names" : "Show only the logos");
        AutomationProperties.SetName(_shrink, small ? "Show the names" : "Show only the logos");
        _find.IsVisible = !small;
        foreach (var e in _entries)
        {
            e.Label.IsVisible = !small;
            if (e.PopOut != null) e.PopOut.IsVisible = !small;
            e.Button.BorderBrush = e == _open ? Ui.Accent : Ui.Edge;
            e.Button.Background = Ui.Panel;
            ToolTip.SetTip(e.Button, small ? e.Name : null);
        }
    }

    /// <summary>Opens an app by its name, for the rest of the app and for tests.</summary>
    public void Open(string name) => Open(_entries.First(e => e.Name == name));

    void Open(Entry entry)
    {
        Shown.StopCapture();
        _open = entry;
        ShowEdge();
        // Macros are shared, so another part may have changed them.
        if (_main.Child == Shown) return;
        Shown.Refresh();
        _main.Child = Shown;
        Motion.Fade(_main, 0.3f);
    }

    /// <summary>From a badge of a macro to the button that plays it.</summary>
    void ShowButton(string device, string button)
    {
        if (DeviceIds.KindOf(device) is DeviceIds.Voice or DeviceIds.Sound)
        {
            string part = DeviceIds.KindOf(device) == DeviceIds.Voice ? "VoiceMacro" : "SoundMacro";
            if (_entries.Any(e => e.Name == part)) Open(part);
            return;
        }
        if (_pages.FirstOrDefault(p => p.Session.Device == device) is not { Status.Present: true, Session.Off: false } page)
        {
            _model.Say($"{_model.NameOf(device) ?? "This device"} is not connected, so its buttons can't be shown now.");
            return;
        }
        if (_deviceParts[0].Show(page)) Open("DeviceMacro");
        page.GoTo(button);
        // Which profile is in use is never changed by only looking.
        if (_model.ProfileOf(device).ActionOf(device, button) == null)
            _model.Say($"This button has the macro in {string.Join(", ", _model.Config.Profiles.Where(p => p.ActionOf(device, button) != null).Select(p => $"the profile {p.Name}"))}. {page.Title} now uses {_model.ProfileOf(device).Name}, which can be changed above the picture.");
    }

    /// <summary>For a person who has just begun, and again from the settings.</summary>
    public void ShowGuide() => _guide.Open();

    /// <summary>Everything that can be opened with a name: the parts, the devices, the macros, the settings, and a few things to do.</summary>
    IReadOnlyList<SearchItem> Find(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        void Settings(Action then)
        {
            Open("Home");
            _home.OpenSettings();
            then();
        }
        List<SearchItem> all =
        [
            .. _entries.Select(e => new SearchItem(e.Name, "Part of the app", () => Open(e), e.Name switch
            {
                "Home" => "start front page", "DeviceMacro" => "devices buttons lights", "Macro Recorder" => "record macros steps edit", "MacroPad" => "floating buttons grid screen overlay", "SoundMacro" => "sounds listen clap", "VoiceMacro" => "speech words listen microphone",
                "ClipMacro" => "sound editor audio wave mp3 cut", "ImageMacro" => "picture photo editor draw qr", "VideoMacro" => "video movie editor cut", _ => ""
            })),
            .. _pages.Where(p => p.Status.Present || p.Session.Off).Select(p => new SearchItem(p.Title, p.Session.Off ? "Device, disabled" : "Device", () =>
            {
                if (_deviceParts[0].Show(p)) Open("DeviceMacro");
            }, "device buttons", 1)),
            .. _model.Config.Macros.Select(m => new SearchItem(m.Name, "Macro", () => _ = OpenRecent(new(RecentKind.Macro, m.Id, DateTime.UtcNow)), $"macro {_model.Config.Folders.FirstOrDefault(f => f.Id == m.Folder)?.Name}", 1)),
            new("Settings", "Home page", () => Settings(() => { }), "options preferences", 1),
            new("Stop all macros", "Do now", _model.StopMacros, "emergency end", 2),
            new("Check for updates", "Do now", () => { Open("Home"); _ = _model.CheckForUpdate(); }, "new version", 2)
        ];
        // The settings are opened first, and then the right place in them.
        all.AddRange(_home.FindSettings(text).Select(s => s with { Go = () => Settings(s.Go), About = s.About.StartsWith("Settings") ? s.About : $"Settings › {s.About}", Order = s.Order + 1 }));
        return Search.Find(all, text);
    }

    /// <summary>Opens what was open before. Something else that is open stays open, and then this gets a window of its own.</summary>
    async Task OpenRecent(RecentItem item)
    {
        if (item.Kind == RecentKind.Macro)
        {
            if (_model.Config.FindMacro(item.Id) is not { } m) return;
            if (Recorder.Editor?.Macro != m)
            {
                // An open macro is saved all the time, but closing it would stop it.
                var at = Recorder;
                if (_model.Recorder.EditorOf(m) == null && Recorder.Editor is { } other)
                {
                    if (_model.Recorder.Plays(other.Macro.Id) || _model.Recorder.RecordsFor(other)) at = (RecorderPart)PopOut("Macro Recorder").Part;
                    else other.Close();
                }
                at.Edit(m, false);
                if (at.Editor?.Macro != m || at != Recorder) return;
            }
            Open("Macro Recorder");
            return;
        }
        // A drive of the network can take long to answer.
        if (!await Task.Run(() => File.Exists(item.Id)))
        {
            _model.Forget(item);
            _model.Say($"The file is not there any more: {item.Id}");
            return;
        }
        if (item.Kind == RecentKind.Sound)
        {
            if (_clipWindows.FirstOrDefault(w => ((ClipPart)w.Part).ShowFile(item.Id)) is { } its) its.BringForward();
            else if (ClipMacro.ShowFile(item.Id)) Open("ClipMacro");
            else if (!ClipMacro.Free) await ((ClipPart)NewClipWindow().Part).OpenSound(item.Id);
            else
            {
                Open("ClipMacro");
                await ClipMacro.OpenTab(item.Id);
            }
        }
        else if (item.Kind == RecentKind.Video)
        {
            if (_videoWindows.FirstOrDefault(w => ((VideoPart)w.Part).HasFile(item.Id)) is { } its)
            {
                its.BringForward();
                ((VideoPart)its.Part).ShowFile(item.Id);
            }
            else if (!VideoMacro.Free) await ((VideoPart)NewVideoWindow().Part).OpenProject(item.Id);
            else
            {
                Open("VideoMacro");
                await VideoMacro.OpenProject(item.Id);
            }
        }
        else if (_imageWindows.FirstOrDefault(w => ((ImagePart)w.Part).HasFile(item.Id)) is { } its)
        {
            its.BringForward();
            ((ImagePart)its.Part).ShowFile(item.Id);
        }
        else if (!ImageMacro.Free) await ((ImagePart)NewImageWindow().Part).OpenImage(item.Id);
        else
        {
            Open("ImageMacro");
            await ImageMacro.OpenImage(item.Id);
        }
    }

    /// <summary>Opens one more window with a part. The main window keeps its own.</summary>
    public PartWindow PopOut(string name) => PopOut(_entries.First(e => e.Name == name));

    PartWindow PopOut(Entry entry)
    {
        if (entry.Part == ClipMacro) return NewClipWindow();
        if (entry.Part == ImageMacro) return NewImageWindow();
        if (entry.Part == VideoMacro) return NewVideoWindow();
        var last = entry.More.LastOrDefault(m => m.Window != null)?.Window ?? (Window)this;
        var extra = entry.More.FirstOrDefault(m => m.Window == null);
        if (extra == null)
        {
            entry.More.Add(extra = new(NewPart(entry, entry.More.Count + 2)));
            if (extra.Part is ListenPart { Page: var page })
            {
                Follow(entry, page.Listener);
                if (page is SoundPage sound) RecordFor(sound, () => extra.Window?.BringForward());
            }
            extra.Part.Reload();
        }
        var w = extra.Window = new PartWindow(_model, extra.Part, () => _ = UpdateNow()) { Icon = Icon, WindowStartupLocation = WindowStartupLocation.Manual, Position = Below(last) };
        w.Closed += (_, _) =>
        {
            extra.Window = null;
            extra.Part.Left();
        };
        extra.Part.Refresh();
        w.Show();
        // The device that shows here moves to the new window, and this one goes on to the next device.
        if (extra.Part is DevicesPart devices && _open == entry) devices.TakeFrom((DevicesPart)entry.Part!);
        extra.Part.Entered();
        return w;
    }

    /// <param name="number">Which window of the part it is for. The main window is 1.</param>
    AppPart NewPart(Entry entry, int number) => entry.Part switch
    {
        DevicesPart => new DevicesPart(_model, _deviceParts, _pages),
        RecorderPart => new RecorderPart(_model),
        PadPart => new PadPart(_model),
        ListenPart { Page: VoicePage } => new ListenPart(_model, new VoicePage(_model, number)),
        ListenPart { Page: SoundPage } => new ListenPart(_model, new SoundPage(_model, number)),
        _ => throw new NotSupportedException(entry.Name)
    };

    /// <summary>A little lower than the last window, so that both can be seen.</summary>
    static PixelPoint Below(Window last) => last.WindowState == WindowState.Minimized ? new(80, 80) : last.Position + new PixelPoint(40, 40);

    readonly List<PartWindow> _clipWindows = [];
    public event Action<PartWindow>? ClipWindowOpened;

    /// <summary>One more ClipMacro, with a sound of its own.</summary>
    /// <param name="minimized">It waits on the taskbar, and the program in front stays in front.</param>
    public PartWindow NewClipWindow(bool minimized = false) => NewClipWindow(null, minimized);

    /// <param name="tab">What shows in it, when it was a tab of another window.</param>
    PartWindow NewClipWindow(ClipPart.Tab? tab, bool minimized = false)
    {
        var part = new ClipPart(_model, false);
        var w = new PartWindow(_model, part, () => _ = UpdateNow()) { Icon = Icon };
        // Windows keeps a minimized window far outside the screen, so its place can't be followed.
        var last = new Window?[] { _clipWindows.LastOrDefault(c => c.WindowState != WindowState.Minimized), this }.FirstOrDefault(x => x is { WindowState: not WindowState.Minimized });
        w.WindowStartupLocation = last == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.Manual;
        if (last != null) w.Position = Below(last);
        if (minimized) (w.ShowActivated, w.WindowState) = (false, WindowState.Minimized);
        part.NameChanged += name => w.Title = name.Length == 0 ? part.Title : $"{name} - {part.Title}";
        part.NewWindow += () => NewClipWindow();
        part.TabTaken += taken => NewClipWindow(taken);
        if (tab != null) part.Take(tab);
        part.RecordBeside += () => ((ClipPart)NewClipWindow().Part).StartRecording();
        bool sure = false;
        w.Closing += (_, e) =>
        {
            if (sure || part.Saved || e.CloseReason != WindowCloseReason.WindowClosing) return;
            e.Cancel = true;
            part.IfSaved(part.View, () =>
            {
                sure = true;
                w.Close();
            });
        };
        w.Closed += (_, _) =>
        {
            _clipWindows.Remove(w);
            part.Leave();
        };
        _clipWindows.Add(w);
        w.Show();
        ClipWindowOpened?.Invoke(w);
        return w;
    }

    readonly List<PartWindow> _imageWindows = [];
    internal IReadOnlyList<PartWindow> ImageWindows => _imageWindows;

    /// <summary>One more ImageMacro, with an image of its own.</summary>
    /// <param name="with">What is open there at first.</param>
    /// <param name="minimized">It waits on the taskbar, and the program in front stays in front.</param>
    public PartWindow NewImageWindow((ImageDoc Doc, string Name, string? File)? with = null, bool minimized = false)
    {
        var part = new ImagePart(_model);
        var w = new PartWindow(_model, part, () => _ = UpdateNow()) { Icon = Icon, WindowStartupLocation = WindowStartupLocation.Manual, Position = Below(_imageWindows.LastOrDefault() ?? (Window)this) };
        if (minimized) (w.ShowActivated, w.WindowState) = (false, WindowState.Minimized);
        part.NameChanged += name => w.Title = name.Length == 0 ? part.Title : $"{name} - {part.Title}";
        part.NewWindow += more => NewImageWindow(more);
        part.MovedOut += tab => ((ImagePart)NewImageWindow().Part).TakeTab(tab);
        bool sure = false;
        w.Closing += (_, e) =>
        {
            if (sure || part.AllSaved || e.CloseReason != WindowCloseReason.WindowClosing) return;
            e.Cancel = true;
            part.IfAllSaved(() =>
            {
                sure = true;
                w.Close();
            });
        };
        w.Closed += (_, _) =>
        {
            _imageWindows.Remove(w);
            part.Leave();
        };
        _imageWindows.Add(w);
        w.Show();
        if (with is var (doc, title, file)) part.SetImage(doc, title, file);
        return w;
    }

    readonly List<PartWindow> _videoWindows = [];
    internal IReadOnlyList<PartWindow> VideoWindows => _videoWindows;

    void Follow(VideoPart part)
    {
        part.NewWindow += () => NewVideoWindow();
        part.FileAsked += item => _ = OpenRecent(item);
        part.MovedOut += tab => ((VideoPart)NewVideoWindow().Part).TakeTab(tab);
        part.PictureAsked += (picture, name) =>
        {
            if (!ImageMacro.CanTake) NewImageWindow((ImageDoc.Of(picture), name, null));
            else
            {
                Open("ImageMacro");
                PartWindow.BringForward(this);
                ImageMacro.AddTab(ImageDoc.Of(picture), name);
            }
        };
    }

    /// <summary>A recording of the screen comes to the VideoMacro that started it, or to one in a window of its own.</summary>
    void ShowFilm(ScreenTake take)
    {
        var part = take.By as VideoPart;
        if (part?.Free != true || TopLevel.GetTopLevel(part) == null)
        {
            // The main window is left alone, because the macro may be open there.
            var w = _videoWindows.LastOrDefault(w => ((VideoPart)w.Part).Free) ?? NewVideoWindow(take.Minimized);
            part = (VideoPart)w.Part;
            if (!take.Minimized) w.BringForward();
        }
        _ = part.OpenRecording(take.File, take.Note);
    }

    /// <summary>One more VideoMacro, with projects of its own.</summary>
    public PartWindow NewVideoWindow(bool minimized = false)
    {
        var part = new VideoPart(_model);
        var w = new PartWindow(_model, part, () => _ = UpdateNow()) { Icon = Icon, WindowStartupLocation = WindowStartupLocation.Manual, Position = Below(_videoWindows.LastOrDefault() ?? (Window)this) };
        if (minimized) (w.ShowActivated, w.WindowState) = (false, WindowState.Minimized);
        part.NameChanged += name => w.Title = name.Length == 0 ? part.Title : $"{name} - {part.Title}";
        Follow(part);
        bool sure = false;
        w.Closing += (_, e) =>
        {
            if (sure || part.AllSaved && !part.Busy || e.CloseReason != WindowCloseReason.WindowClosing) return;
            e.Cancel = true;
            // A video that is being made is stopped first with its own button.
            if (!part.Busy)
                part.IfAllSaved(() =>
                {
                    sure = true;
                    w.Close();
                });
        };
        w.Closed += (_, _) =>
        {
            _videoWindows.Remove(w);
            part.Leave();
        };
        _videoWindows.Add(w);
        w.Show();
        return w;
    }

    /// <summary>A screenshot of a macro comes to ImageMacro: a tab in the window that was opened last, or a window of its own.</summary>
    void ShowShot(Picture picture, string? file, bool minimized, bool tab)
    {
        // The main window is left alone, because the macro may be open there.
        var w = (tab ? _imageWindows.LastOrDefault(w => ((ImagePart)w.Part).CanTake) : null) ?? NewImageWindow(minimized: minimized);
        ((ImagePart)w.Part).TakeShot(picture, file);
        if (!minimized) w.BringForward();
    }

    bool _captures;

    /// <summary>A shortcut captures the screen while any program is in front. The picture comes to ImageMacro, and it is copied too, so that it can be pasted at once.</summary>
    async void CaptureScreen(HotKeys.Use use)
    {
        if (_captures) return;
        _captures = true;
        try
        {
            var after = _model.Config.ShotAfter;
            bool minimized = _model.Config.ShotMinimized;
            if (await ScreenPick.Anywhere(_model, use, after == ShotAfter.Save || minimized) is not var (picture, tells)) return;
            string? file = null;
            if (after != ShotAfter.Open)
                try { file = await Task.Run(() => ImagePlaces.SaveShot(_model.Config, picture)); }
                catch (Exception e)
                {
                    // It is opened then, so that the picture is not lost.
                    Log.Write($"The screenshot could not be saved: {e}");
                    (after, tells) = (ShotAfter.Open, $"It could not be saved: {e.Message} {tells}");
                }
            if (file != null) _model.Remember(RecentKind.Image, file);
            if (after == ShotAfter.Save)
            {
                _model.Say($"The screenshot was saved: {file}");
                if (Clipboard is { } board) await ImageMacro.PutImage(board, new(new MemoryStream(ImageFiles.Encode(ImagePart.FromScreen(picture), ".png"))));
                return;
            }
            var w = _imageWindows.LastOrDefault(w => ((ImagePart)w.Part).CanTake) ?? NewImageWindow(minimized: minimized);
            if (!minimized) w.BringForward();
            await ((ImagePart)w.Part).TakeAndCopy(picture, file, tells);
        }
        catch (Exception e)
        {
            Log.Write($"The screen could not be captured: {e}");
            _model.Say($"The screen could not be captured: {e.Message}");
        }
        finally { _captures = false; }
    }

    /// <summary>The recordings that are being opened. One that comes to a tab waits for them, because a window opens only one at a time.</summary>
    Task _opening = Task.CompletedTask;

    void ShowClip(string file, string? note, ClipEnd how)
    {
        var before = _opening;
        _opening = Task.WhenAll(before, Show());
        async Task Show()
        {
            if (how.Tab) await before;
            try { await OpenClip(file, note, how); }
            catch (Exception e) { Log.Write($"The recording {file} could not be opened: {e}"); }
        }
    }

    /// <summary>A recording that a macro made gets a ClipMacro window of its own, or a tab in the window that was opened last. What was open before stays open.</summary>
    async Task OpenClip(string file, string? note, ClipEnd how)
    {
        if (!File.Exists(file)) return;
        var open = how.Tab ? _clipWindows.LastOrDefault(w => ((ClipPart)w.Part).Free) : null;
        var w = open ?? NewClipWindow(how.Minimized);
        if (!how.Minimized) w.BringForward();
        var part = (ClipPart)w.Part;
        // A saved one is an ordinary file. It was cleaned before it was saved.
        if (how.After == ClipAfter.SaveAndOpen) await part.OpenTab(file, note);
        else if (open != null) await part.RecordingInTab(file, note, how.Fixes);
        else await part.OpenRecording(file, note, how.Fixes);
    }

    async Task UpdateNow()
    {
        if (_update == null || !await _model.Install(_update)) return;
        IfWorkSaved(() =>
        {
            try { RestartRequested?.Invoke(); }
            catch (System.ComponentModel.Win32Exception e) { _model.Say($"The update is in place, but could not start: {e.Message}. Quit and open DeviceMacro again."); }
        });
    }

    /// <summary>Before the program quits: asks about each image, video and sound that is not saved, in its own window, and then goes on.</summary>
    public void IfWorkSaved(Action then) => IfWorkSaved(then, [ImageMacro, .. _imageWindows.Select(w => w.Part), VideoMacro, .. _videoWindows.Select(w => w.Part), ClipMacro, .. _clipWindows.Select(w => w.Part)]);

    void IfWorkSaved(Action then, List<AppPart> left)
    {
        if (left.FirstOrDefault(p => p is ImagePart { AllSaved: false } or VideoPart { AllSaved: false } or VideoPart { Busy: true } or ClipPart { Saved: false }) is not { } part)
        {
            then();
            return;
        }
        if (_imageWindows.Concat(_videoWindows).Concat(_clipWindows).FirstOrDefault(w => w.Part == part) is { } its) its.BringForward();
        else
        {
            // It may be only an icon by the clock, or show another part.
            Show();
            PartWindow.BringForward(this);
            Open(part.Title);
        }
        void Next() => IfWorkSaved(then, [.. left.Where(p => p != part)]);
        Dispatcher.UIThread.Post(() =>
        {
            if (part is ImagePart images) images.IfAllSaved(Next);
            else if (part is VideoPart videos) videos.IfAllSaved(Next);
            else ((ClipPart)part).IfSavedToQuit(Next);
        }, DispatcherPriority.Background);
    }

    void Reload()
    {
        _home.Reload();
        foreach (var p in Parts) p.Reload();
    }
}

/// <summary>A window with an arrow out of it.</summary>
sealed class PopOutIcon : Control
{
    static readonly IPen Pen = new Pen(Ui.Muted, 1.6, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    public PopOutIcon() => (Width, Height) = (16, 16);
    public override void Render(DrawingContext dc) => dc.DrawGeometry(null, Pen, Geometry.Parse("M7,3 H2.5 V13.5 H13 V9 M9.5,2 H14 V6.5 M14,2 L7.5,8.5"));
}
