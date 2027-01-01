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

/// <summary>One of the apps on the left edge. It works the same in the main window and in a window of its own.</summary>
public abstract class AppPart : Page
{
    public abstract string Title { get; }
    /// <summary>A new picture each time, because one can only be in one place.</summary>
    public abstract PartIcon NewIcon();
    /// <summary>What the keyboard goes to.</summary>
    protected abstract Page? Open { get; }

    /// <summary>What a window of its own is called.</summary>
    public virtual string WindowTitle => Title;
    public event Action? WindowTitleChanged;
    protected void TellTitle() => WindowTitleChanged?.Invoke();

    /// <summary>A window of its own opens for this part. The part of a closed one is kept for the next.</summary>
    public virtual void Entered() { }
    /// <summary>The window of its own was closed.</summary>
    public virtual void Left() { }

    public override void OnKey(KeyEventArgs e, bool down) => Open?.OnKey(e, down);
    public override void StopCapture() => Open?.StopCapture();

    protected static Grid Frame(Control left, Control right, Control bar, Control main)
    {
        right.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(right, Dock.Right);
        var g = new Grid { RowDefinitions = new("Auto,Auto,*"), RowSpacing = 10, Children = { new DockPanel { Children = { right, left } }, bar, main } };
        Grid.SetRow(bar, 1);
        Grid.SetRow(main, 2);
        return g;
    }
}

/// <summary>
/// A row with its first child on the left and its second on the right. The third goes to the space between them,
/// or below them when it does not fit there.
/// </summary>
class EndsPanel : Panel
{
    const double Gap = 16, LineGap = 8;
    bool _below;

    protected override Size MeasureOverride(Size space)
    {
        foreach (var c in Children) c.Measure(Size.Infinity);
        double ends = Children[0].DesiredSize.Width + Gap + Children[1].DesiredSize.Width;
        double height = Math.Max(Children[0].DesiredSize.Height, Children[1].DesiredSize.Height);
        _below = false;
        if (Children.Count < 3) return new(Math.Min(ends, space.Width), height);
        var middle = Children[2];
        _below = ends + Gap + middle.DesiredSize.Width > space.Width;
        if (!_below) return new(ends + Gap + middle.DesiredSize.Width, Math.Max(height, middle.DesiredSize.Height));
        middle.Measure(new(space.Width, double.PositiveInfinity));
        return new(Math.Min(Math.Max(ends, middle.DesiredSize.Width), space.Width), height + LineGap + middle.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        var (left, right) = (Children[0].DesiredSize, Children[1].DesiredSize);
        double line = Math.Max(left.Height, right.Height);
        if (Children.Count > 2)
        {
            var middle = Children[2].DesiredSize;
            if (!_below) line = size.Height;
            Children[2].Arrange(_below
                ? new(Math.Max(0, size.Width - middle.Width), line + LineGap, Math.Min(middle.Width, size.Width), middle.Height)
                : new(size.Width - right.Width - Gap - middle.Width, 0, middle.Width, line));
        }
        Children[0].Arrange(new(0, 0, left.Width, line));
        Children[1].Arrange(new(size.Width - right.Width, 0, right.Width, line));
        return size;
    }
}

/// <summary>Chooses the profile of one device, SoundMacro or VoiceMacro, or of everything on the home page. All of them have the same list of profiles.</summary>
sealed class ProfileChooser : StackPanel
{
    readonly AppModel _model;
    readonly ComboBox _profiles = new() { MinWidth = 180 };
    readonly Button _delete;
    bool _loading;

    readonly Func<string?> _part;
    Profile Shown => _part() is { } p ? _model.ProfileOf(p) : _model.CommonProfile ?? _model.Profile;

    /// <param name="part">Whose profile shows and changes. Null is everything.</param>
    /// <param name="small">Leaves out what changes the profile itself.</param>
    public ProfileChooser(AppModel model, Func<string?> part, bool small = false)
    {
        (_model, _part) = (model, part);
        (Orientation, Spacing) = (Orientation.Horizontal, 8);
        _delete = new Button { Content = "Delete" };
        _delete.Click += (_, _) =>
        {
            var profile = Shown;
            Ui.Confirm(_delete, $"Delete \"{profile.Name}\"? Its buttons, lights, words and sounds go from every device, SoundMacro and VoiceMacro. Macros stay in the macro list.", "Delete", () => model.DeleteProfile(profile));
        };
        var rename = new Button { Content = "Rename" };
        rename.Click += (_, _) =>
        {
            var profile = Shown;
            Ui.AskName(rename, profile.Name, name => model.RenameProfile(profile, name));
        };
        var auto = new Button { Content = "Automatic" };
        ToolTip.SetTip(auto, "Choose which programs and games bring which profile into use");
        auto.Click += (_, _) => _ = new ProgramsWindow(model, Shown).Open(auto);
        ToolTip.SetTip(_profiles, part() switch
        {
            null when small => "Changes the profile on all devices, in SoundMacro and in VoiceMacro at once",
            DeviceIds.Sound => "Changes the profile in SoundMacro only. The home page changes it everywhere.",
            DeviceIds.Voice => "Changes the profile in VoiceMacro only. The home page changes it everywhere.",
            _ => "Changes the profile of this device only. The home page changes it everywhere."
        });
        _profiles.SelectionChanged += (_, _) => { if (!_loading && _profiles.SelectedIndex >= 0) model.Select(_profiles.SelectedIndex, part()); };
        var add = Ui.Button("New", () => model.AddProfile(null, part()));
        Children.AddRange([new TextBlock { Text = "Profile" }, _profiles, add]);
        if (!small) Children.AddRange([Ui.Button("Copy", () => model.AddProfile(Shown, part())), rename, _delete]);
        Children.Add(auto);
        foreach (var c in Children) c.VerticalAlignment = VerticalAlignment.Center;
    }

    public void Reload()
    {
        _loading = true;
        _profiles.ItemsSource = _model.Config.Profiles.Select(p => p.Name).ToArray();
        // Without a choice, so that picking any profile gives it to all.
        bool several = _part() == null && _model.CommonProfile == null;
        _profiles.PlaceholderText = "Several profiles";
        _profiles.SelectedIndex = several ? -1 : _model.Config.Profiles.IndexOf(Shown);
        _delete.IsEnabled = _model.Config.Profiles.Count > 1;
        _loading = false;
    }
}

/// <summary>The row with the profile on the devices, SoundMacro and VoiceMacro.</summary>
sealed class ProfileBar : DockPanel
{
    readonly ProfileChooser _profiles;

    /// <param name="part">Whose profile shows.</param>
    public ProfileBar(AppModel model, Func<string?> part, params Control[] right)
    {
        LastChildFill = false;
        var stop = Ui.Button("", model.StopMacros, "Stops running macros and lets go of their keys");
        void Show() => stop.Content = Shortcuts.With("Stop all macros", Shortcuts.Keys(model.Config, HotKeys.Use.StopAll));
        Show();
        stop.AttachedToVisualTree += (_, _) => { model.Changed += Show; Show(); };
        stop.DetachedFromVisualTree += (_, _) => model.Changed -= Show;
        var end = Ui.Row([.. right, stop]);
        SetDock(end, Dock.Right);
        Children.AddRange([end, _profiles = new ProfileChooser(model, part)]);
    }

    public void Reload() => _profiles.Reload();

    /// <summary>There is nothing to choose a profile for while no device is connected.</summary>
    public bool CanChoose { set => _profiles.IsVisible = value; }
}

/// <summary>
/// DeviceMacro: a tab for each connected device. There can be many windows, and each has another device open:
/// the page of a device is in one of them at a time, so two never show the same settings in different ways.
/// </summary>
public sealed class DevicesPart : AppPart
{
    readonly List<DevicePage> _pages;
    readonly List<(DevicePage Page, Button Tab, IconCopy Icon)> _tabs;
    /// <summary>This one and those in the other windows. The first is the one of the main window.</summary>
    readonly List<DevicesPart> _all;
    /// <summary>The extra window is closed.</summary>
    bool _resting;
    // Goes on to a new row when there are more devices than fit in one.
    readonly WrapPanel _deviceTabs = new() { ItemSpacing = 6, LineSpacing = 6, MinHeight = 80 };
    readonly TabDrag _drag;
    readonly AppModel _model;
    readonly Border _main = new();
    readonly Control _nothing, _elsewhere = Ui.Card(Ui.Column(Ui.Heading("Every connected device is open in another window"), Ui.Hint("Press a tab to bring the window of that device to the front.")));
    readonly Button _reconnect, _off, _keyboard = new() { Content = "Settings" };
    readonly ProfileBar _bar;
    readonly Ellipse _dot = new() { Width = 10, Height = 10 };
    // Selectable, so that the text of an error can be copied.
    readonly SelectableTextBlock _status = new() { MaxWidth = 300, MaxLines = 2, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis };
    /// <summary>The device whose tab is open, or null when none is connected.</summary>
    DevicePage? _page;
    /// <summary>The device whose tab closed because the device went away, and when.</summary>
    (DevicePage Page, long At)? _gone;

    public override string Title => "DeviceMacro";
    public override PartIcon NewIcon() => new DevicesIcon();
    protected override Page? Open => _page;

    public override string WindowTitle => _page is { } p ? $"{p.Title} - {Title}" : Title;

    /// <param name="all">The parts of all windows, which this one joins.</param>
    public DevicesPart(AppModel model, List<DevicesPart> all, IEnumerable<DevicePage> pages)
    {
        (_model, _all, _pages) = (model, all, [.. pages]);
        _resting = all.Count > 0;
        all.Add(this);
        _tabs = [.. _pages.Select(DeviceTab)];
        _nothing = Ui.Card(Ui.Column(Ui.Heading("No supported device is connected"),
            Ui.Hint("Connect a Corsair K95 RGB, K100, K55 PRO, Vanguard Air 99, Galleon 100 SD or Scimitar, a Logitech G203, G305, G402, G403, G502, G900, G PRO Wireless, M705, MX Master, G915, G27 or Powerplay mat, a Razer Naga, Basilisk, Cobra, DeathAdder, Viper or BlackWidow V4 Pro, a SteelSeries Aerox 5 or Rival 5, an ASUS ROG Spatha X, a Keychron or Lemokey keyboard with VIA, a Microsoft SideWinder X4, a Novation Launchpad, an Elgato Stream Deck, a game controller, a steering wheel or flight stick from Logitech, Thrustmaster or Moza, or a SteelSeries Arctis Nova Pro Wireless, and its tab appears here by itself. The Devices button shows what Windows sees.")));
        var devices = new Button { Content = "Devices" };
        ToolTip.SetTip(devices, "Checks which devices are connected to this computer");
        devices.Click += (_, _) => ShowDevices(devices);
        _reconnect = Ui.Button("Reconnect", () => _page?.Session.Reconnect(), "Sets the device up again");
        _off = Ui.Button("", () =>
        {
            if (_page is not { } p) return;
            model.SetOff(p.Session, !p.Session.Off);
            ShowDeviceTabs();
        });
        var buttons = Ui.Row(_off, _reconnect, devices);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        // Room for two lines, for what is wrong when a device does not connect.
        (_dot.Margin, _dot.VerticalAlignment) = (new(0, 4, 8, 0), VerticalAlignment.Top);
        var status = new Grid { ColumnDefinitions = new("Auto,Auto"), HorizontalAlignment = HorizontalAlignment.Right, Children = { _dot, _status } };
        Grid.SetColumn(_status, 1);
        var right = new StackPanel { Spacing = 8, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, Children = { buttons, status } };
        ToolTip.SetTip(_keyboard, "The shortcut of Stop all macros, and the layout of your keyboard");
        _keyboard.Click += (_, _) => _ = new LayoutWindow(model, _page is KeyboardPage).Open(_keyboard);
        _bar = new ProfileBar(model, () => _page?.Session.Device, _keyboard);
        _drag = new TabDrag(_deviceTabs);
        _drag.Dropped += (tab, before) =>
        {
            string Id(Control c) => _tabs.First(t => t.Tab == c).Page.Session.Device;
            model.Config.MoveDevice(_pages.Select(p => p.Session.Device), [.. _deviceTabs.Children.Select(Id)], Id(tab), before == null ? null : Id(before));
            model.Touch();
            foreach (var part in _all) part.ShowDeviceTabs();
        };
        Content = Frame(_drag, right, _bar, _main);

        foreach (var p in _pages) Follow(p);
        // Another window may have taken the device while this one was out of sight.
        AttachedToVisualTree += (_, _) =>
        {
            ShowDeviceTabs();
            MarkOthers();
        };
        DetachedFromVisualTree += (_, _) => Dispatcher.UIThread.Post(MarkOthers);
        ShowDeviceTabs();
        ShowPage();
    }

    /// <summary>Opens the device that the other one shows, which goes on to one that is free.</summary>
    public void TakeFrom(DevicesPart other)
    {
        if (other._page is not { } page) return;
        OpenPage(page);
        other.ShowDeviceTabs();
    }

    public override void Entered()
    {
        _resting = false;
        ShowDeviceTabs();
    }

    public override void Left()
    {
        _resting = true;
        _gone = null;
        OpenPage(null);
        // The device is free for a window that had none.
        foreach (var part in _all) part.ShowDeviceTabs();
    }

    bool InSight => TopLevel.GetTopLevel(this) is Window { IsVisible: true };
    DevicesPart? HolderOf(DevicePage page) => _all.FirstOrDefault(p => p != this && p._page == page);
    bool CanTake(DevicePage page) => HolderOf(page) is not { } other || InSight && !other.InSight;

    /// <summary>Opens a device from the home page. True when it came into this window, and not to the front in another one.</summary>
    public bool Show(DevicePage page)
    {
        bool here = HolderOf(page) is not { InSight: true };
        Choose(page);
        return here;
    }

    /// <summary>Opens the device here, or brings the window that has it open to the front.</summary>
    void Choose(DevicePage page)
    {
        _gone = null;
        if (HolderOf(page) is { InSight: true } other) PartWindow.BringForward((Window)TopLevel.GetTopLevel(other)!);
        else OpenPage(page);
        ShowDeviceTabs();
    }

    void Follow(DevicePage p) => p.Session.StatusChanged += _ => Dispatcher.UIThread.Post(ShowDeviceTabs);

    /// <summary>One more device, after the one that is before it in the tabs.</summary>
    public void Add(DevicePage page, DevicePage after)
    {
        _pages.Insert(_pages.IndexOf(after) + 1, page);
        _tabs.Add(DeviceTab(page));
        Follow(page);
        ShowDeviceTabs();
    }

    (DevicePage, Button, IconCopy) DeviceTab(DevicePage p)
    {
        var icon = new IconCopy(p.Icon);
        var tab = new Button { Height = 80, VerticalContentAlignment = VerticalAlignment.Stretch, Content = new Viewbox { Child = icon, StretchDirection = StretchDirection.DownOnly }, Padding = new Thickness(8, 6), Background = Ui.Panel, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8) };
        tab.Click += (_, _) => Choose(p);
        ToolTip.SetTip(tab, p.Title);
        Avalonia.Automation.AutomationProperties.SetName(tab, p.Title);
        return (p, tab, icon);
    }

    /// <summary>One tab for each connected device that is supported. They come and go with the devices.</summary>
    void ShowDeviceTabs()
    {
        if (_resting) return;
        var here = _model.Config.InOrder(_pages, p => p.Session.Device).Where(p => p.Status.Present || p.Session.Off).ToList();
        // Some devices leave for a moment by themselves, like a G27 when its shifter is turned on.
        if (_gone is { } gone && here.Contains(gone.Page))
        {
            if (Environment.TickCount64 - gone.At < 15_000 && HolderOf(gone.Page) == null) OpenPage(gone.Page);
            _gone = null;
        }
        if (_page == null || !here.Contains(_page))
        {
            if (_page != null) _gone ??= (_page, Environment.TickCount64);
            OpenPage(here.FirstOrDefault(p => HolderOf(p) == null) ?? here.FirstOrDefault(CanTake));
        }
        if (_page == null) _main.Child = here.Count > 0 ? _elsewhere : _nothing;
        MarkTabs();
        var tabs = here.Select(p => _tabs.First(t => t.Page == p).Tab).ToList();
        // Taking a tab away and putting it back would end a click or a drag that is going on.
        if (!_deviceTabs.Children.SequenceEqual(tabs))
        {
            _drag.Cancel();
            _deviceTabs.Children.Clear();
            _deviceTabs.Children.AddRange(tabs);
        }
        ShowStatus();
        TellTitle();
    }

    void MarkTabs()
    {
        foreach (var (p, tab, icon) in _tabs)
        {
            bool away = HolderOf(p) is { InSight: true };
            tab.BorderBrush = p == _page ? Ui.Accent : Brushes.Transparent;
            // Another model of the same family can come in its place.
            ToolTip.SetTip(tab, away ? $"{p.Title} is open in another window. A click brings it to the front." : p.Title);
            Avalonia.Automation.AutomationProperties.SetName(tab, p.Title);
            icon.Show();
            icon.Opacity = p.Session.Off ? 0.4 : 1;
        }
    }

    void OpenPage(DevicePage? page)
    {
        if (page == _page) return;
        _page?.StopCapture();
        if (page != null && HolderOf(page) is { } other)
        {
            other.OpenPage(null);
            // Avalonia fails when a control that waits for its layout in one window has moved to another.
            other.UpdateLayout();
        }
        _page = page;
        // Macros are shared, so another device may have changed them.
        page?.Refresh();
        _bar.Reload();
        ShowPage();
        TellTitle();
        MarkOthers();
    }

    void MarkOthers()
    {
        foreach (var part in _all) if (part != this) part.MarkTabs();
    }

    void ShowPage()
    {
        _main.Child = _page ?? _nothing;
        _bar.CanChoose = _page != null;
        _keyboard.IsVisible = _page != null;
    }

    void ShowStatus()
    {
        var s = _page?.Status ?? new(false, _main.Child == _elsewhere ? "Open in another window" : "Waiting for a device", false);
        bool off = _page?.Session.Off == true;
        // A device takes a moment to be let go of, and it says so only then.
        if (off) s = new(false, SessionStatus.OffText, true);
        _off.IsVisible = _page != null;
        _reconnect.IsVisible = _page != null && !off;
        _off.Content = off ? "Enable" : "Disable";
        ToolTip.SetTip(_off, off ? "DeviceMacro takes the device into use again" : "DeviceMacro lets go of this device, so that another program can use it");
        _dot.Fill = new SolidColorBrush(Color.Parse(off ? "#7A828C" : s.Connected ? "#3CCB7F" : "#E0A030"));
        ToolTip.SetTip(_status, s.Text);
        _status.Text = s.Connected ? $"Connected: {s.Text}" : s.Text;
    }

    /// <summary>Lists what is connected to the computer, and looks for supported devices again.</summary>
    async void ShowDevices(Button from)
    {
        var list = new StackPanel { Spacing = 6, Children = { Ui.Hint("Checking") } };
        var fly = new Flyout { Content = new ScrollViewer { Content = list, MaxHeight = 460, Width = 420 } };
        fly.ShowAt(from);
        foreach (var p in _pages) if (!p.Status.Connected && !p.Session.Off) p.Session.Reconnect();
        IReadOnlyList<ConnectedDevice> found;
        try { found = await Task.Run(DeviceScan.List); }
        catch (Exception e)
        {
            Log.Write($"Device check failed: {e}");
            list.Children[0] = new SelectableTextBlock { Text = $"The devices could not be read: {e.Message}", TextWrapping = TextWrapping.Wrap };
            return;
        }
        list.Children.Clear();
        // First what is connected, the supported ones on top.
        list.Children.Add(Ui.Heading("Everything Windows sees"));
        foreach (var d in found) list.Children.Add(DeviceRow($"{d.Name}  ({d.Code})", d.Supported ? DeviceScan.Support(d.Tested) : "", d.Supported));
        if (found.Count == 0) list.Children.Add(Ui.Hint("No keyboards, mice or similar devices found."));
        list.Children.Add(Ui.Heading("Supported devices"));
        foreach (var p in _pages.OrderByDescending(p => p.Status.Present))
            foreach (var m in p.Models)
                list.Children.Add(DeviceRow(m.Name, p.Session.Off ? "Disabled" : !m.Here ? "Not connected" : p.Status.Connected ? "Connected" : p.Status.Present ? p.Status.Text : "Not connected", m.Here && p.Status.Present && !p.Session.Off, m.Support));
    }

    static Control DeviceRow(string name, string state, bool good, string? support = null)
    {
        var right = new TextBlock { Text = state, Foreground = good ? Ui.Good : Ui.Muted, MaxWidth = 200, TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(right, Dock.Right);
        var left = new StackPanel { Children = { new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis } } };
        if (support != null)
        {
            var hint = Ui.Hint(support);
            hint.FontSize = 12;
            left.Children.Add(hint);
        }
        return new DockPanel { Children = { right, left } };
    }

    public override void Reload()
    {
        _bar.Reload();
        // The pages are the same in every window.
        if (_all[0] != this) return;
        foreach (var p in _pages) p.Reload();
    }

    public override void Refresh()
    {
        if (_all[0] != this) _page?.Refresh();
        else foreach (var p in _pages) p.Refresh();
    }
}

/// <summary>VoiceMacro or SoundMacro.</summary>
public sealed class ListenPart : AppPart
{
    readonly AppModel _model;
    readonly ListenPage _page;
    readonly ProfileBar _bar;

    public override string Title { get; }
    public ListenPage Page => _page;
    public override PartIcon NewIcon() => _page is VoicePage ? new VoiceIcon() : new SoundIcon();
    protected override Page Open => _page;

    public ListenPart(AppModel model, ListenPage page)
    {
        (_model, _page) = (model, page);
        Title = page is VoicePage ? "VoiceMacro" : "SoundMacro";
        Content = Frame(page.Head, page.Options, _bar = new ProfileBar(model, () => page.Part), page);
    }

    public override string WindowTitle => _page.Number > 1 ? $"{Title} {_page.Number}" : Title;
    public override void Entered()
    {
        _model.Config.StartFromHome(_page.Part, _page.Number);
        _model.SetInUse(_page.Listener, true);
        _model.SoundsChosen(null);
    }
    /// <summary>Nobody could see what a closed window listens to, so it stops.</summary>
    public override void Left() => _model.SetInUse(_page.Listener, false);

    public override void Reload()
    {
        _bar.Reload();
        _page.Reload();
    }

    public override void Refresh() => _page.Refresh();
}

/// <summary>Tells what happened, above the page.</summary>
sealed class NoticeBar : Border
{
    readonly SelectableTextBlock _text = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly Button _install;

    public NoticeBar(AppModel model, Action install)
    {
        Background = Ui.Notice;
        (CornerRadius, Padding, Margin, IsVisible) = (new(6), new(12, 6), new(0, 0, 0, 10), false);
        _install = Ui.Button("Update now", install);
        _install.IsVisible = false;
        _install.Margin = new Thickness(0, 0, 8, 0);
        var close = Ui.Button("Dismiss", () => IsVisible = false);
        DockPanel.SetDock(_install, Dock.Right);
        DockPanel.SetDock(close, Dock.Right);
        Child = new DockPanel { Children = { close, _install, _text } };
        model.NoticeChanged += OnNotice;
        model.UpdateFound += OnUpdate;
        _forget = () =>
        {
            model.NoticeChanged -= OnNotice;
            model.UpdateFound -= OnUpdate;
        };
    }

    readonly Action _forget;
    public void Forget() => _forget();

    void OnNotice(string text) => Show(text, false);
    void OnUpdate(Update update) => Show($"Version {update.Version} is available. Updating restarts DeviceMacro.", true);

    public void Show(string text, bool install)
    {
        (_text.Text, _install.IsVisible, IsVisible) = (text, install, true);
    }
}

/// <summary>A part of the app in a window of its own.</summary>
public sealed class PartWindow : Window
{
    readonly NoticeBar _notice;
    readonly Grid _root;
    public AppPart Part { get; }

    public PartWindow(AppModel model, AppPart part, Action install)
    {
        Part = part;
        ShowTitle();
        part.WindowTitleChanged += ShowTitle;
        (Width, Height, MinWidth, MinHeight) = (1180, 860, 980, 600);
        _notice = new NoticeBar(model, install);
        _root = new Grid { RowDefinitions = new("Auto,*"), Margin = new Thickness(16, 10, 16, 16), Children = { _notice, part } };
        Grid.SetRow(part, 1);
        Content = _root;
        Watch(this, () => part);
    }

    void ShowTitle() => Title = Part.WindowTitle;

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        Part.WindowTitleChanged -= ShowTitle;
        Part.StopCapture();
        _notice.Forget();
        _root.Children.Remove(Part);
    }

    /// <summary>Brings the keys of a window to the page in it, before any control sees them.</summary>
    internal static void Watch(Window w, Func<Page?> page)
    {
        w.AddHandler(KeyDownEvent, (_, e) => page()?.OnKey(e, true), RoutingStrategies.Tunnel, true);
        w.AddHandler(KeyUpEvent, (_, e) => page()?.OnKey(e, false), RoutingStrategies.Tunnel, true);
        w.Deactivated += (_, _) => page()?.StopCapture();
    }

    public void BringForward() => BringForward(this);

    internal static void BringForward(Window w)
    {
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }
}
