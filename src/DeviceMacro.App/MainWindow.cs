using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

public sealed class MainWindow : Window
{
    readonly AppModel _model;
    readonly KeyboardPage _keyboard;
    readonly MousePage? _mouse;
    readonly LaunchpadPage? _launchpad;
    readonly DevicePage[] _pages;
    static readonly IBrush ChosenTab = new SolidColorBrush(Color.Parse("#3D9BE9"));
    readonly (DevicePage Page, Button Tab)[] _tabs;
    readonly StackPanel _deviceTabs = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    readonly Control _nothing;
    readonly Border _main = new();
    readonly Button _reconnect;
    readonly CheckBox _iso;
    readonly List<(Part Part, Button Button, Ellipse On)> _parts = [];
    readonly Panel _left = new(), _corner = new();
    readonly StackPanel _deviceStatus;
    /// <summary>The parts of the app, from the left edge. Each has the whole window below the profile row.</summary>
    enum Part { Devices, Voice, Sound }
    Part _part;
    /// <summary>The device whose tab is open, or null when none is connected.</summary>
    DevicePage? _page;
    readonly ComboBox _profiles = new() { MinWidth = 180 };
    readonly Button _delete;
    readonly Ellipse _dot = new() { Width = 10, Height = 10 };
    // Selectable, so that the text of an error can be copied.
    readonly SelectableTextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 330, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly SelectableTextBlock _notice = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly Border _noticeBar;
    bool _loading;

    Update? _update;

    public event Action? RestartRequested;

    public KeyboardPage Keyboard => _keyboard;
    public MousePage? Mouse => _mouse;
    public LaunchpadPage? Launchpad => _launchpad;
    public VoicePage? Voice { get; }
    public SoundPage? Sound { get; }
    ListenPage? Listening => _part switch { Part.Voice => Voice, Part.Sound => Sound, _ => null };
    /// <summary>What is open now, a device or one of the other parts.</summary>
    Page? Shown => (Page?)Listening ?? _page;

    public MainWindow(AppModel model)
    {
        _model = model;
        Title = "DeviceMacro";
        Width = 1370;
        Height = 900;
        MinWidth = 1170;
        MinHeight = 640;

        _keyboard = new KeyboardPage(model);
        _mouse = model.Mouse is { } mouse ? new MousePage(model, mouse) : null;
        _launchpad = model.Launchpad is { } launchpad ? new LaunchpadPage(model, launchpad) : null;
        _pages = [.. new DevicePage?[] { _keyboard, _mouse, _launchpad }.OfType<DevicePage>()];
        _tabs = [.. _pages.Select(p => (p, DeviceTab(p)))];
        Voice = model.Voice is { } voice ? new VoicePage(model, voice) : null;
        Sound = model.Sound is { } sound ? new SoundPage(model, sound) : null;
        _nothing = Ui.Card(Ui.Column(Ui.Heading("No supported device is connected"),
            Ui.Hint("Connect a Corsair K95 RGB Platinum, a Logitech G502 X or a Novation Launchpad, and its tab appears here by itself. The Devices button shows what Windows sees.")));

        _delete = Ui.Button("Delete", _model.DeleteProfile);
        var rename = new Button { Content = "Rename" };
        rename.Click += (_, _) => Ui.AskName(rename, _model.Profile.Name, name => { _model.Profile.Name = name; _model.Touch(); Reload(); });
        _profiles.SelectionChanged += (_, _) => { if (!_loading) _model.Select(_profiles.SelectedIndex); };

        _iso = new CheckBox { Content = "Nordic layout", IsChecked = model.Config.IsNordic };
        _iso.IsCheckedChanged += (_, _) =>
        {
            _model.Config.IsoLayout = _iso.IsChecked == true;
            _model.Touch();
            ApplyLayout();
        };

        var header = new DockPanel { LastChildFill = false };
        var left = Ui.Row(new TextBlock { Text = "Profile" }, _profiles, Ui.Button("New", () => _model.AddProfile(false)),
            Ui.Button("Copy", () => _model.AddProfile(true)), rename, _delete);
        var right = Ui.Row(_iso, Ui.Button("Stop all macros", _model.StopMacros, "Stops running macros and lets go of their keys"));
        right.Spacing = 16;
        DockPanel.SetDock(right, Dock.Right);
        header.Children.Add(right);
        header.Children.Add(left);

        _noticeBar = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#4A3A12")), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 6), IsVisible = false,
            Child = new DockPanel()
        };
        var install = Ui.Button("Update now", () => _ = UpdateNow());
        install.IsVisible = false;
        install.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(install, Dock.Right);
        var close = Ui.Button("Dismiss", () => _noticeBar.IsVisible = false);
        DockPanel.SetDock(close, Dock.Right);
        ((DockPanel)_noticeBar.Child).Children.AddRange([close, install, _notice]);

        var check = Ui.Button("Check for updates", () => _ = _model.CheckForUpdate());
        var checkText = Ui.Hint("");
        void ShowUpdateState()
        {
            check.IsEnabled = _model.Updater != null && !_model.UpdateBusy;
            checkText.Text = _model.UpdateText;
        }
        ShowUpdateState();
        _model.UpdateStateChanged += ShowUpdateState;
        var devices = new Button { Content = "Devices" };
        ToolTip.SetTip(devices, "Checks which devices are connected to this computer");
        devices.Click += (_, _) => ShowDevices(devices);
        var about = Ui.Row(checkText, Ui.Hint($"Version {Updater.CurrentVersion}"), check, devices);
        about.Spacing = 16;
        _reconnect = Ui.Button("Reconnect", () => _page?.Reconnect(), "Sets the device up again");
        var status = _deviceStatus = Ui.Row(_dot, _status, _reconnect);
        // Both rows fit beside the device tabs, so they take no height of their own.
        about.HorizontalAlignment = status.HorizontalAlignment = HorizontalAlignment.Right;
        var corner = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { about, _corner } };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10), Children = { _left, corner } };
        header.Margin = _noticeBar.Margin = new Thickness(0, 0, 0, 10); // not row spacing: a hidden notice leaves no gap
        var root = new Grid { RowDefinitions = new("Auto,Auto,Auto,*"), Margin = new Thickness(16, 10, 16, 16) };
        Control[] rows = [top, header, _noticeBar, _main];
        for (int i = 0; i < rows.Length; i++)
        {
            Grid.SetRow(rows[i], i);
            root.Children.Add(rows[i]);
        }
        DockPanel.SetDock(corner, Dock.Right);
        top.Children.Move(1, 0);
        var parts = new StackPanel { Spacing = 6, Margin = new Thickness(10, 10, 10, 0) };
        AddPart(parts, Part.Devices, "DeviceMacro", new DevicesIcon(), null);
        if (model.Voice != null) AddPart(parts, Part.Voice, "VoiceMacro", new VoiceIcon(), model.Voice);
        if (model.Sound != null) AddPart(parts, Part.Sound, "SoundMacro", new SoundIcon(), model.Sound);
        var edge = new Border { Background = new SolidColorBrush(Color.Parse("#0C0D0F")), Width = 194, Child = parts };
        DockPanel.SetDock(edge, Dock.Left);
        Content = new DockPanel { Children = { edge, root } };

        _model.Reloaded += Reload;
        _model.NoticeChanged += text => { install.IsVisible = false; ShowNotice(text); };
        _model.UpdateFound += update =>
        {
            _update = update;
            install.IsVisible = true;
            ShowNotice($"Version {update.Version} is available. Updating restarts DeviceMacro.");
        };
        _model.Session.StatusChanged += _ => Dispatcher.UIThread.Post(ShowDeviceTabs);
        if (_model.Mouse != null) _model.Mouse.StatusChanged += _ => Dispatcher.UIThread.Post(ShowDeviceTabs);

        if (_model.Launchpad != null) _model.Launchpad.StatusChanged += _ => Dispatcher.UIThread.Post(ShowDeviceTabs);

        AddHandler(KeyDownEvent, (_, e) => Shown?.OnKey(e, true), RoutingStrategies.Tunnel, true);
        AddHandler(KeyUpEvent, (_, e) => Shown?.OnKey(e, false), RoutingStrategies.Tunnel, true);
        Deactivated += (_, _) => { Shown?.StopCapture(); Shown?.Refresh(); };
        OpenPart(Part.Devices);

        ShowDeviceTabs();
        ApplyLayout();
        Reload();
        if (_model.Notice is { } n) ShowNotice(n);
    }

    void ApplyLayout()
    {
        KeyLabels.IsNordic = _model.Config.IsNordic;
        foreach (var p in AllPages) p.Refresh();
    }

    IEnumerable<Page> AllPages => _pages.Concat(new Page?[] { Voice, Sound }.OfType<Page>());

    void AddPart(StackPanel edge, Part part, string name, PartIcon icon, Listener? listener)
    {
        var on = new Ellipse { Width = 9, Height = 9, Fill = new SolidColorBrush(Color.Parse("#3CCB7F")), IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(on, "Listening");
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(on, Dock.Right);
        var button = new Button
        {
            Height = 66, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
            Background = Ui.Panel, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 6),
            Content = new DockPanel { Children = { icon, on, new TextBlock { Text = name, FontSize = 15, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center } } }
        };
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        button.Click += (_, _) => OpenPart(part);
        if (listener != null) listener.StateChanged += () => Dispatcher.UIThread.Post(() => on.IsVisible = listener.State is ListenState.On or ListenState.Starting);
        _parts.Add((part, button, on));
        edge.Children.Add(button);
    }

    void OpenPart(Part part)
    {
        Shown?.StopCapture();
        _part = part;
        foreach (var (p, button, _) in _parts) button.BorderBrush = p == part ? ChosenTab : new SolidColorBrush(Color.Parse("#4A5058"));
        Fill(_left, Listening?.Head ?? _deviceTabs);
        Fill(_corner, Listening?.Options ?? _deviceStatus);
        // Macros are shared, so another part may have changed them.
        Shown?.Refresh();
        ShowPage();
    }

    static void Fill(Panel place, Control with)
    {
        if (place.Children is [var now] && now == with) return;
        place.Children.Clear();
        place.Children.Add(with);
    }

    void ShowPage()
    {
        _main.Child = Shown ?? _nothing;
        _reconnect.IsVisible = _page != null;
        _iso.IsVisible = _part == Part.Devices && _page == _keyboard;
    }

    Button DeviceTab(DevicePage p)
    {
        var tab = new Button { Content = p.Icon, Padding = new Thickness(8, 6), Background = Ui.Panel, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8) };
        tab.Click += (_, _) => { Open(p); ShowDeviceTabs(); };
        ToolTip.SetTip(tab, p.Title);
        Avalonia.Automation.AutomationProperties.SetName(tab, p.Title);
        return tab;
    }

    /// <summary>One tab for each connected device that is supported. They come and go with the devices.</summary>
    void ShowDeviceTabs()
    {
        var here = _pages.Where(p => p.Status.Present).ToList();
        if (_page == null || !here.Contains(_page)) Open(here.FirstOrDefault());
        _deviceTabs.Children.Clear();
        foreach (var (p, tab) in _tabs)
        {
            if (!here.Contains(p)) continue;
            tab.BorderBrush = p == _page ? ChosenTab : Brushes.Transparent;
            _deviceTabs.Children.Add(tab);
        }
        ShowStatus();
    }

    void Open(DevicePage? page)
    {
        if (page == _page) return;
        _page?.StopCapture();
        _page = page;
        // Macros are shared, so another device may have changed them.
        page?.Refresh();
        ShowPage();
    }

    void ShowStatus()
    {
        var s = _page?.Status ?? new(false, "Waiting for a device", false);
        _dot.Fill = new SolidColorBrush(Color.Parse(s.Connected ? "#3CCB7F" : "#E0A030"));
        ToolTip.SetTip(_status, s.Text);
        _status.Text = s.Connected ? $"Connected: {s.Text}" : s.Text;
    }

    /// <summary>Lists what is connected to the computer, and looks for supported devices again.</summary>
    async void ShowDevices(Button from)
    {
        var list = new StackPanel { Spacing = 6, Children = { Ui.Hint("Checking") } };
        var fly = new Flyout { Content = new ScrollViewer { Content = list, MaxHeight = 460, Width = 420 } };
        fly.ShowAt(from);
        foreach (var p in _pages) if (!p.Status.Connected) p.Reconnect();
        IReadOnlyList<ConnectedDevice> found;
        try { found = await Task.Run(DeviceScan.List); }
        catch (Exception e)
        {
            Log.Write($"Device check failed: {e}");
            list.Children[0] = new SelectableTextBlock { Text = $"The devices could not be read: {e.Message}", TextWrapping = TextWrapping.Wrap };
            return;
        }
        list.Children.Clear();
        list.Children.Add(Ui.Heading("Supported devices"));
        foreach (var p in _pages) list.Children.Add(DeviceRow(p.Title, p.Status.Connected ? "Connected" : p.Status.Present ? p.Status.Text : "Not connected", p.Status.Present));
        list.Children.Add(Ui.Heading("Everything Windows sees"));
        foreach (var d in found) list.Children.Add(DeviceRow($"{d.Name}  ({d.Code})", d.Supported ? "Supported" : "", d.Supported));
        if (found.Count == 0) list.Children.Add(Ui.Hint("No keyboards, mice or similar devices found."));
    }

    static Control DeviceRow(string name, string state, bool good)
    {
        var right = new TextBlock { Text = state, Foreground = good ? Brushes.LightGreen : Ui.Muted, MaxWidth = 200, TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(right, Dock.Right);
        return new DockPanel { Children = { right, new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis } } };
    }

    void ShowNotice(string text)
    {
        _notice.Text = text;
        _noticeBar.IsVisible = true;
    }

    async Task UpdateNow()
    {
        if (_update == null || !await _model.Install(_update)) return;
        try { RestartRequested?.Invoke(); }
        catch (System.ComponentModel.Win32Exception e) { _model.Say($"The update is in place, but could not start: {e.Message}. Quit and open DeviceMacro again."); }
    }

    void Reload()
    {
        _loading = true;
        _profiles.ItemsSource = _model.Config.Profiles.Select(p => p.Name).ToArray();
        _profiles.SelectedIndex = _model.Config.Active;
        _delete.IsEnabled = _model.Config.Profiles.Count > 1;
        _loading = false;
        foreach (var p in AllPages) p.Reload();
    }
}
