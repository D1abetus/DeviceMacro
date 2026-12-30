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

/// <summary>Chooses the profile of one part of the app, or of everything on the home page. All of them have the same list of profiles.</summary>
sealed class ProfileChooser : StackPanel
{
    readonly AppModel _model;
    readonly ComboBox _profiles = new() { MinWidth = 180 };
    readonly Button _delete;
    bool _loading;

    readonly Func<string?> _part;
    /// <summary>The profile that shows. A program can give a device another one than the other devices have.</summary>
    Profile Shown => _part() is { } p ? _model.ProfileOf(p) : _model.Profile;

    /// <param name="part">Whose profile shows and changes, where a device changes all devices. Null is everything.</param>
    /// <param name="small">Leaves out what changes the profile itself.</param>
    public ProfileChooser(AppModel model, Func<string?> part, bool small = false)
    {
        (_model, _part) = (model, part);
        (Orientation, Spacing) = (Orientation.Horizontal, 8);
        _delete = new Button { Content = "Delete" };
        _delete.Click += (_, _) =>
        {
            var profile = Shown;
            Ui.Confirm(_delete, $"Delete \"{profile.Name}\"? Its buttons, lights, words and sounds go from DeviceMacro, SoundMacro and VoiceMacro. Macros stay in the macro list.", "Delete", () => model.DeleteProfile(profile));
        };
        var rename = new Button { Content = "Rename" };
        rename.Click += (_, _) =>
        {
            var profile = Shown;
            Ui.AskName(rename, profile.Name, name => model.RenameProfile(profile, name));
        };
        var auto = new Button { Content = "Automatic" };
        ToolTip.SetTip(auto, "Choose which programs and games bring which profile into use");
        auto.Click += (_, _) => _ = new ProgramsWindow(model).Open(auto);
        ToolTip.SetTip(_profiles, part() switch
        {
            null => "Changes the profile in DeviceMacro, SoundMacro and VoiceMacro at once",
            DeviceIds.Sound => "Changes the profile in SoundMacro only. The home page changes it everywhere.",
            DeviceIds.Voice => "Changes the profile in VoiceMacro only. The home page changes it everywhere.",
            _ => "Changes the profile on all devices. SoundMacro and VoiceMacro keep theirs. The home page changes it everywhere."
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
        bool several = _part() == null && _model.Config.ActiveIn.Count > 0;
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
        var end = Ui.Row([.. right, Ui.Button("Stop all macros", model.StopMacros, "Stops running macros and lets go of their keys")]);
        SetDock(end, Dock.Right);
        Children.AddRange([end, _profiles = new ProfileChooser(model, part)]);
    }

    public void Reload() => _profiles.Reload();
}

/// <summary>DeviceMacro: a tab for each connected device.</summary>
public sealed class DevicesPart : AppPart
{
    readonly List<DevicePage> _pages;
    readonly List<(DevicePage Page, Button Tab)> _tabs;
    /// <summary>The names on the tabs, shown while two devices would look the same.</summary>
    readonly Dictionary<DevicePage, TextBlock> _names = [];
    // Goes on to a new row when there are more devices than fit in one.
    readonly WrapPanel _deviceTabs = new() { ItemSpacing = 6, LineSpacing = 6, MinHeight = 80 };
    readonly TabDrag _drag;
    readonly AppModel _model;
    readonly Border _main = new();
    readonly Control _nothing;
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

    public DevicesPart(AppModel model, params DevicePage[] pages)
    {
        (_model, _pages) = (model, [.. pages]);
        _tabs = [.. pages.Select(p => (p, DeviceTab(p)))];
        _nothing = Ui.Card(Ui.Column(Ui.Heading("No supported device is connected"),
            Ui.Hint("Connect a Corsair K95 RGB or Scimitar, a Logitech G502, G900, G PRO Wireless, M705, MX Master, G915, G27 or Powerplay mat, a Razer Naga Epic Chroma, a Microsoft SideWinder X4, a Novation Launchpad, an Elgato Stream Deck, a game controller, or a SteelSeries Arctis Nova Pro Wireless, and its tab appears here by itself. The Devices button shows what Windows sees.")));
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
        ToolTip.SetTip(_keyboard, "The layout of your keyboard");
        _keyboard.Click += (_, _) => _ = new LayoutWindow(model).Open(_keyboard);
        _bar = new ProfileBar(model, () => _page?.Session.Device ?? DeviceIds.Devices, _keyboard);
        _drag = new TabDrag(_deviceTabs);
        _drag.Dropped += (tab, before) =>
        {
            string Id(Control c) => _tabs.First(t => t.Tab == c).Page.Session.Device;
            model.Config.MoveDevice(_pages.Select(p => p.Session.Device), [.. _deviceTabs.Children.Select(Id)], Id(tab), before == null ? null : Id(before));
            model.Touch();
            ShowDeviceTabs();
        };
        Content = Frame(_drag, right, _bar, _main);

        foreach (var p in pages) Follow(p);
        ShowDeviceTabs();
        ShowPage();
    }

    void Follow(DevicePage p) => p.Session.StatusChanged += _ => Dispatcher.UIThread.Post(ShowDeviceTabs);

    /// <summary>One more device, after the one that is before it in the tabs.</summary>
    public void Add(DevicePage page, DevicePage after)
    {
        _pages.Insert(_pages.IndexOf(after) + 1, page);
        _tabs.Add((page, DeviceTab(page)));
        Follow(page);
        ShowDeviceTabs();
    }

    Button DeviceTab(DevicePage p)
    {
        var name = _names[p] = new TextBlock { FontSize = 11, MaxWidth = 160, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, IsVisible = false };
        DockPanel.SetDock(name, Dock.Bottom);
        // The picture makes room for the name.
        var content = new DockPanel { Children = { name, new Viewbox { Child = p.Icon, StretchDirection = StretchDirection.DownOnly } } };
        var tab = new Button { Height = 80, VerticalContentAlignment = VerticalAlignment.Stretch, Content = content, Padding = new Thickness(8, 6), Background = Ui.Panel, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8) };
        tab.Click += (_, _) => { _gone = null; OpenPage(p); ShowDeviceTabs(); };
        ToolTip.SetTip(tab, p.Title);
        Avalonia.Automation.AutomationProperties.SetName(tab, p.Title);
        return tab;
    }

    /// <summary>One tab for each connected device that is supported. They come and go with the devices.</summary>
    void ShowDeviceTabs()
    {
        var here = _model.Config.InOrder(_pages, p => p.Session.Device).Where(p => p.Status.Present || p.Session.Off).ToList();
        // Some devices leave for a moment by themselves, like a G27 when its shifter is turned on.
        if (_gone is { } gone && here.Contains(gone.Page))
        {
            if (Environment.TickCount64 - gone.At < 15_000) OpenPage(gone.Page);
            _gone = null;
        }
        if (_page == null || !here.Contains(_page))
        {
            if (_page != null) _gone ??= (_page, Environment.TickCount64);
            OpenPage(here.FirstOrDefault());
        }
        foreach (var (p, tab) in _tabs)
        {
            tab.BorderBrush = p == _page ? Ui.Accent : Brushes.Transparent;
            // Another model of the same family can come in its place.
            ToolTip.SetTip(tab, p.Title);
            Avalonia.Automation.AutomationProperties.SetName(tab, p.Title);
            p.Icon.Opacity = p.Session.Off ? 0.4 : 1;
            _names[p].Text = p.Title;
            _names[p].IsVisible = here.Count(o => DeviceIds.KindOf(o.Session.Device) == DeviceIds.KindOf(p.Session.Device)) > 1;
        }
        var tabs = here.Select(p => _tabs.First(t => t.Page == p).Tab).ToList();
        // Taking a tab away and putting it back would end a click or a drag that is going on.
        if (!_deviceTabs.Children.SequenceEqual(tabs))
        {
            _drag.Cancel();
            _deviceTabs.Children.Clear();
            _deviceTabs.Children.AddRange(tabs);
        }
        ShowStatus();
    }

    void OpenPage(DevicePage? page)
    {
        if (page == _page) return;
        _page?.StopCapture();
        _page = page;
        // Macros are shared, so another device may have changed them.
        page?.Refresh();
        _bar.Reload();
        ShowPage();
    }

    void ShowPage()
    {
        _main.Child = _page ?? _nothing;
        _keyboard.IsVisible = _page is KeyboardPage;
    }

    void ShowStatus()
    {
        var s = _page?.Status ?? new(false, "Waiting for a device", false);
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
        var right = new TextBlock { Text = state, Foreground = good ? Brushes.LightGreen : Ui.Muted, MaxWidth = 200, TextWrapping = TextWrapping.Wrap };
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
        foreach (var p in _pages) p.Reload();
    }

    public override void Refresh()
    {
        foreach (var p in _pages) p.Refresh();
    }
}

/// <summary>VoiceMacro or SoundMacro.</summary>
public sealed class ListenPart : AppPart
{
    readonly ListenPage _page;
    readonly ProfileBar _bar;

    public override string Title { get; }
    public override PartIcon NewIcon() => _page is VoicePage ? new VoiceIcon() : new SoundIcon();
    protected override Page Open => _page;

    public ListenPart(AppModel model, ListenPage page)
    {
        _page = page;
        Title = page is VoicePage ? "VoiceMacro" : "SoundMacro";
        Content = Frame(page.Head, page.Options, _bar = new ProfileBar(model, () => page.Part), page);
    }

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
        Background = new SolidColorBrush(Color.Parse("#4A3A12"));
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

/// <summary>A part of the app in a window of its own. Closing it gives the part back to the main window.</summary>
public sealed class PartWindow : Window
{
    readonly NoticeBar _notice;
    readonly Grid _root;
    public AppPart Part { get; }

    public PartWindow(AppModel model, AppPart part, Action install)
    {
        Part = part;
        Title = part.Title;
        (Width, Height, MinWidth, MinHeight) = (1180, 860, 980, 600);
        _notice = new NoticeBar(model, install);
        _root = new Grid { RowDefinitions = new("Auto,*"), Margin = new Thickness(16, 10, 16, 16), Children = { _notice, part } };
        Grid.SetRow(part, 1);
        Content = _root;
        Watch(this, () => part);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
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

    public void BringForward()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }
}
