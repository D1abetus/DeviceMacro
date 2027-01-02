using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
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
        // A left one that is too wide can go on to more rows.
        double most = Math.Max(0, space.Width - Gap - Children[1].DesiredSize.Width);
        if (Children[0].DesiredSize.Width > most) Children[0].Measure(new(most, double.PositiveInfinity));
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
    readonly Button? _delete;
    bool _loading;

    readonly Func<string?> _part;
    Profile Shown => _part() is { } p ? _model.ProfileOf(p) : _model.CommonProfile ?? _model.Profile;

    /// <param name="part">Whose profile shows and changes. Null is everything.</param>
    /// <param name="small">Leaves out what changes the profile itself.</param>
    /// <param name="menu">Everything but the list is in a menu behind one button.</param>
    public ProfileChooser(AppModel model, Func<string?> part, bool small = false, bool menu = false)
    {
        (_model, _part) = (model, part);
        (Orientation, Spacing) = (Orientation.Horizontal, 8);
        const string autoTip = "Choose which programs and games bring which profile into use";
        void Delete(Control from)
        {
            var profile = Shown;
            Ui.Confirm(from, $"Delete \"{profile.Name}\"? Its buttons, lights, words and sounds go from every device, SoundMacro and VoiceMacro. Macros stay in the macro list.", "Delete", () => model.DeleteProfile(profile));
        }
        void Rename(Control from)
        {
            var profile = Shown;
            Ui.AskName(from, profile.Name, name => model.RenameProfile(profile, name));
        }
        void Auto(Control from) => _ = new ProgramsWindow(model, Shown).Open(from);
        void New() => model.AddProfile(null, part());
        void Copy() => model.AddProfile(Shown, part());
        ToolTip.SetTip(_profiles, part() switch
        {
            null when small => "Changes the profile on all devices, in SoundMacro and in VoiceMacro at once",
            DeviceIds.Sound => "Changes the profile in SoundMacro only. The home page changes it everywhere.",
            DeviceIds.Voice => "Changes the profile in VoiceMacro only. The home page changes it everywhere.",
            _ => "Changes the profile of this device only. The home page changes it everywhere."
        });
        _profiles.SelectionChanged += (_, _) => { if (!_loading && _profiles.SelectedIndex >= 0) model.Select(_profiles.SelectedIndex, part()); };
        Avalonia.Automation.AutomationProperties.SetName(_profiles, "Profile");
        if (menu)
        {
            _profiles.SelectionBoxItemTemplate = new FuncDataTemplate<string>((name, _) => new TextBlock
            {
                MaxWidth = 220, TextTrimming = TextTrimming.CharacterEllipsis,
                Inlines = [new Run("Profile: ") { Foreground = Ui.Muted }, new Run(name) { FontWeight = FontWeight.SemiBold }]
            });
            Button more = null!;
            more = Ui.More("More about the profile", () =>
            [
                ("New", New, true, "Makes an empty profile and takes it into use on this device"), ("Copy", Copy, true, "Makes a new profile that is like this one"),
                ("Rename", () => Rename(more), true, null), ("Delete", () => Delete(more), model.Config.Profiles.Count > 1, null),
                null, ("Automatic", () => Auto(more), true, autoTip)
            ]);
            Children.AddRange([_profiles, more]);
        }
        else
        {
            Children.AddRange([new TextBlock { Text = "Profile" }, _profiles, Ui.Button("New", New)]);
            if (!small)
            {
                var rename = new Button { Content = "Rename" };
                rename.Click += (_, _) => Rename(rename);
                _delete = new Button { Content = "Delete" };
                _delete.Click += (_, _) => Delete(_delete);
                Children.AddRange([Ui.Button("Copy", Copy), rename, _delete]);
            }
            var auto = new Button { Content = "Automatic" };
            auto.Click += (_, _) => Auto(auto);
            ToolTip.SetTip(auto, autoTip);
            Children.Add(auto);
        }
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
        _delete?.IsEnabled = _model.Config.Profiles.Count > 1;
        _loading = false;
    }
}

/// <summary>The row with the profile on SoundMacro and VoiceMacro.</summary>
sealed class ProfileBar : DockPanel
{
    readonly ProfileChooser _profiles;

    /// <param name="part">Whose profile shows.</param>
    public ProfileBar(AppModel model, Func<string?> part)
    {
        LastChildFill = false;
        var stop = StopAll(model);
        SetDock(stop, Dock.Right);
        Children.AddRange([stop, _profiles = new ProfileChooser(model, part)]);
    }

    /// <summary>The button that stops every macro, with its shortcut in view.</summary>
    public static Button StopAll(AppModel model)
    {
        var stop = Ui.Button("", model.StopMacros, "Stops running macros and lets go of their keys");
        void Show() => stop.Content = Shortcuts.With("Stop all macros", Shortcuts.Keys(model.Config, HotKeys.Use.StopAll));
        Show();
        stop.AttachedToVisualTree += (_, _) => { model.Changed += Show; Show(); };
        stop.DetachedFromVisualTree += (_, _) => model.Changed -= Show;
        return stop;
    }

    public void Reload() => _profiles.Reload();
}

/// <summary>The tab of a device: its picture, a light that tells whether it is connected, and its battery. The name is in the tip.</summary>
sealed class DeviceCard : Button
{
    public const double Tall = 80;
    protected override Type StyleKeyOverride => typeof(Button);
    static readonly IBrush On = Of("#3CCB7F"), Waiting = Of("#E0A030"), Resting = Of("#7A828C");
    static readonly IBrush Low = Themes.Tone("#F59E42"), Empty = Themes.Tone("#EF5350");
    static IBrush Of(string color) => new SolidColorBrush(Color.Parse(color)).ToImmutable();
    internal static IBrush Light(SessionStatus s, bool off) => off ? Resting : s.Connected ? On : Waiting;

    readonly IconCopy _icon;
    readonly Ellipse _dot = new() { Width = 9, Height = 9, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new(1, 2, 0, 0) };
    readonly TextBlock _battery = new() { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
    public DevicePage Page { get; }
    internal string? Battery => _battery.IsVisible ? _battery.Text : null;

    public DeviceCard(DevicePage page)
    {
        Page = page;
        _icon = new(page.Icon);
        (Height, Width, Padding, Background, BorderThickness, CornerRadius) = (Tall, 136, new(8, 6), Ui.Panel, new(2), new(10));
        (HorizontalContentAlignment, VerticalContentAlignment) = (HorizontalAlignment.Stretch, VerticalAlignment.Stretch);
        // Beside the picture there is room for the texts of the corners.
        Content = new Panel { Children = { new Viewbox { Child = _icon, StretchDirection = StretchDirection.DownOnly, Margin = new(18, 2) }, _dot, _battery } };
    }

    /// <param name="open">Its page is open in this window.</param>
    /// <param name="away">Its page is open in another window.</param>
    public void Show(bool open, bool away, BatteryLevel? battery)
    {
        bool off = Page.Session.Off;
        BorderBrush = open ? Ui.Accent : Ui.Line;
        // Another model of the same family can come in its place.
        ToolTip.SetTip(this, away ? $"{Page.Title} is open in another window. A click brings it to the front." : Page.Title);
        Avalonia.Automation.AutomationProperties.SetName(this, Page.Title);
        _icon.Show();
        _icon.Opacity = off ? 0.4 : 1;
        _dot.Fill = Light(Page.Status, off);
        _battery.IsVisible = battery != null && !off;
        if (battery == null) return;
        _battery.Text = $"{battery.Percent}%";
        _battery.Foreground = battery.Charging || battery.Percent > 20 ? Ui.Muted : battery.Percent > 10 ? Low : Empty;
    }
}

/// <summary>
/// DeviceMacro: a tab for each connected device. There can be many windows, and each has another device open:
/// the page of a device is in one of them at a time, so two never show the same settings in different ways.
/// </summary>
public sealed class DevicesPart : AppPart
{
    readonly List<DevicePage> _pages;
    readonly List<DeviceCard> _tabs;
    /// <summary>This one and those in the other windows. The first is the one of the main window.</summary>
    readonly List<DevicesPart> _all;
    /// <summary>The extra window is closed.</summary>
    bool _resting;
    // Goes on to a new row when there are more devices than fit in one.
    readonly WrapPanel _deviceTabs = new() { ItemSpacing = 10, LineSpacing = 8, MinHeight = DeviceCard.Tall };
    readonly TabDrag _drag;
    readonly AppModel _model;
    readonly Border _main = new();
    readonly Control _nothing, _elsewhere = Ui.Card(Ui.Column(Ui.Heading("Every connected device is open in another window"), Ui.Hint("Press a tab to bring the window of that device to the front.")));
    readonly ProfileChooser _profiles;
    /// <summary>The sections of the open page and the settings, in one row.</summary>
    readonly Border _pill;
    readonly ContentControl _sections = new();
    readonly LightGlow _glow;
    readonly Ellipse _dot = new() { Width = 10, Height = 10 };
    /// <summary>The charge of the open device and how long it lasts.</summary>
    readonly Button _battery;
    // Selectable, so that the text of an error can be copied.
    readonly SelectableTextBlock _status = new() { MaxWidth = 300, MaxLines = 2, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis };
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
        _tabs = [.. _pages.Select(NewCard)];
        var devices = new Button { Content = "Devices" };
        ToolTip.SetTip(devices, DevicesTip);
        devices.Click += (_, _) => ShowDevices(devices);
        _nothing = Ui.Card(Ui.Column(Ui.Heading("No supported device is connected"),
            Ui.Hint("Connect a Corsair K95 RGB, K100, K55 PRO, Vanguard Air 99, Galleon 100 SD or Scimitar, a Logitech G203, G305, G402, G403, G502, G703, G900, G903, G PRO Wireless, M705, MX Master, G11, G13, G15, G510, G710+, G915, G27 or Powerplay mat, a Razer Naga, Basilisk, Cobra, DeathAdder, Orochi, Viper or BlackWidow V4 Pro, a SteelSeries Aerox 5 or Rival 5, an ASUS ROG Spatha X, a Keychron or Lemokey keyboard with VIA, a Microsoft SideWinder X4, a Novation Launchpad, an Elgato Stream Deck, a game controller, an Ajazz AKP153, an X-keys keypad, a Contour Shuttle, a Griffin PowerMate, a foot pedal, a steering wheel or flight stick from Logitech, Thrustmaster, Moza, Fanatec, Saitek and others, or a SteelSeries Arctis Nova Pro Wireless, and its tab appears here by itself. The Devices button shows what Windows sees."), devices));
        Button more = null!;
        more = Ui.More("More about the device", () =>
        {
            List<(string, Action, bool, string?)?> items = [];
            if (_page is { } p)
            {
                bool off = p.Session.Off;
                string id = p.Session.Device;
                if (!off) items.Add(("Reconnect", p.Session.Reconnect, true, "Sets the device up again"));
                items.Add((off ? "Enable" : "Disable", () => { model.SetOff(p.Session, !off); ShowDeviceTabs(); }, true, off ? "DeviceMacro takes the device into use again" : "DeviceMacro lets go of this device, so that another program can use it"));
                items.Add(null);
                items.Add(("Export buttons and settings", () => _ = DeviceSharing.Export(more, model, p), true, "Saves what this device has in the profile in use, with its macros, sounds and pictures, to one file that you can give to somebody else"));
                items.Add(("Import buttons and settings", () => _ = DeviceSharing.Import(more, model, p), true, "Brings in a file that was made with Export from a device of the same kind"));
                if (model.Batteries.LevelOf(id) != null)
                {
                    items.Add(null);
                    bool quiet = model.Batteries.IsOff(id);
                    items.Add((quiet ? "Enable battery warning" : "Disable battery warning", () => model.Batteries.SetOff(id, !quiet), true,
                        quiet ? "You are not told when this battery is low" : $"You are told when this battery is at {model.Batteries.WarnAt}%. The level is in Settings on the home page."));
                }
                items.Add(null);
            }
            items.Add(("Devices", () => ShowDevices(more), true, DevicesTip));
            return items;
        });
        var status = Ui.Row(_dot, _status);
        var settings = SectionBar<int>.NewButton("Settings", () => { });
        ToolTip.SetTip(settings, "The shortcut of Stop all macros, the color behind the page, and the layout of your keyboard");
        settings.Click += (_, _) => _ = new LayoutWindow(model, _page is KeyboardPage).Open(settings);
        settings.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(settings, Dock.Right);
        _pill = new Border
        {
            Background = Ui.Panel, BorderBrush = Ui.Line, BorderThickness = new(1), CornerRadius = new(9), Padding = new(3), Margin = new(12, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
            Child = new DockPanel { Children = { settings, _sections } }
        };
        _profiles = new ProfileChooser(model, () => _page?.Session.Device, menu: true) { VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 3, 0, 0) };
        _battery = new() { Padding = new(10, 5), Background = Brushes.Transparent, IsVisible = false };
        ToolTip.SetTip(_battery, "How long the battery lasts, and its charge during the last days");
        _battery.Click += (_, _) => { if (_page is { } p) BatteryChart.Open(_battery, model, p.Session.Device, p.Title); };
        var middle = Ui.Row(status, _battery, ProfileBar.StopAll(model));
        middle.Spacing = 14;
        var bar = new EndsPanel { Children = { new DockPanel { Children = { _profiles, _pill } }, more, middle } };
        _drag = new TabDrag(_deviceTabs);
        _drag.Dropped += (tab, before) =>
        {
            string Id(Control c) => ((DeviceCard)c).Page.Session.Device;
            model.Config.MoveDevice(_pages.Select(p => p.Session.Device), [.. _deviceTabs.Children.Select(Id)], Id(tab), before == null ? null : Id(before));
            model.Touch();
            foreach (var part in _all) part.ShowDeviceTabs();
        };
        var rows = new Grid { RowDefinitions = new("Auto,Auto,*"), RowSpacing = 12, Children = { _drag, bar, _main } };
        Grid.SetRow(bar, 1);
        Grid.SetRow(_main, 2);
        // The color goes to the edges of the window, past the empty space around every page.
        ClipToBounds = false;
        Content = new Panel { ClipToBounds = false, Children = { (_glow = new LightGlow(model) { Margin = new(-16, -10, -16, -16) }), rows } };
        model.Batteries.Changed += MarkTabs;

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

    const string DevicesTip = "Checks which devices are connected to this computer";

    void Follow(DevicePage p)
    {
        p.Session.StatusChanged += _ => Dispatcher.UIThread.Post(ShowDeviceTabs);
        p.SectionsChanged += () => { if (p == _page) _sections.Content = p.Sections; };
    }

    /// <summary>One more device, after the one that is before it in the tabs.</summary>
    public void Add(DevicePage page, DevicePage after)
    {
        _pages.Insert(_pages.IndexOf(after) + 1, page);
        _tabs.Add(NewCard(page));
        Follow(page);
        ShowDeviceTabs();
    }

    DeviceCard NewCard(DevicePage p)
    {
        var card = new DeviceCard(p);
        card.Click += (_, _) => Choose(p);
        return card;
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
        var tabs = here.Select(p => _tabs.First(t => t.Page == p)).ToList();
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
        ShowBattery();
        foreach (var t in _tabs) t.Show(t.Page == _page, HolderOf(t.Page) is { InSight: true }, _model.Batteries.LevelOf(t.Page.Session.Device));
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
        // They can be in one window at a time, like the page.
        _sections.Content = page?.Sections;
        _glow.Follow(page == null ? null : page.LightNow);
        // Macros are shared, so another device may have changed them.
        page?.Refresh();
        _profiles.Reload();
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
        bool other = _main.Child != (_page ?? _nothing);
        _main.Child = _page ?? _nothing;
        if (other) Motion.Slide(_main);
        // There is nothing to choose for while no device is connected.
        _profiles.IsVisible = _pill.IsVisible = _page != null;
    }

    void ShowBattery()
    {
        var level = _page is { } p ? _model.Batteries.LevelOf(p.Session.Device) : null;
        _battery.IsVisible = level != null;
        if (level == null) return;
        string? left = _model.Batteries.LeftOf(_page!.Session.Device);
        _battery.Content = $"{level.Percent}%{(level.Charging ? ", charging" : left != null ? $", lasts {left}" : "")}";
    }

    void ShowStatus()
    {
        ShowBattery();
        var s = _page?.Status ?? new(false, _main.Child == _elsewhere ? "Open in another window" : "Waiting for a device", false);
        bool off = _page?.Session.Off == true;
        // A device takes a moment to be let go of, and it says so only then.
        if (off) s = new(false, SessionStatus.OffText, true);
        _dot.Fill = DeviceCard.Light(s, off);
        ToolTip.SetTip(_status, s.Text);
        // What comes after the name tells more, such as "G27, simple mode".
        _status.Text = s.Connected ? s.Text.Split(", ", 2) is [var name, var how] ? $"{name} connected, {how}" : $"{s.Text} connected" : s.Text;
    }

    /// <summary>Lists what is connected to the computer, and looks for supported devices again.</summary>
    async void ShowDevices(Button from)
    {
        var list = new StackPanel { Spacing = 6, Children = { Ui.Hint("Checking") } };
        var fly = new Flyout { Content = new ScrollViewer { Content = list, MaxHeight = 460, Width = 420 } };
        fly.ShowAt(from);
        foreach (var p in _pages) if (!p.Status.Connected && !p.Session.Off) p.Session.Reconnect();
        IReadOnlyList<ConnectedDevice> found;
        try { found = await Task.Run(() => _model.DeviceCheck?.List() ?? DeviceScan.List()); }
        catch (Exception e)
        {
            Log.Write($"Device check failed: {e}");
            list.Children[0] = new SelectableTextBlock { Text = $"The devices could not be read: {e.Message}", TextWrapping = TextWrapping.Wrap };
            return;
        }
        list.Children.Clear();
        // First what is connected, the supported ones on top.
        list.Children.Add(Ui.Heading("Everything Windows sees"));
        foreach (var d in found)
        {
            var row = DeviceRow($"{d.Name}  ({d.Code})", d.Supported ? DeviceScan.Support(d.Tested) : "", d.Supported);
            // Other Logitech devices can be asked, and a receiver tells what is behind it.
            if (!d.Supported && d.IsLogitech && _model.DeviceCheck is { } check)
            {
                var ask = Ui.Button("Check", () =>
                {
                    fly.Hide();
                    _ = NewDeviceWindow.Check(_model, check, null, d);
                }, "Asks the device what it has. Nothing is changed in it.");
                DockPanel.SetDock(ask, Dock.Right);
                row = new DockPanel { Children = { ask, row } };
            }
            list.Children.Add(row);
        }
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
        _profiles.Reload();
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
        Content = new TextZoom(_root, new(MinWidth, MinHeight));
        TextZoom.Grow(this);
        Motion.FadeIn(this);
        Watch(this, () => part);
        WatchSearch(this, model);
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

    /// <summary>Ctrl+K opens the search of everything, unless the page or a field has a use of its own for it.</summary>
    internal static void WatchSearch(Window w, AppModel model) => w.KeyDown += (_, e) =>
    {
        if (e.Handled || e.Key != Key.K || e.KeyModifiers is not (KeyModifiers.Control or KeyModifiers.Meta)) return;
        e.Handled = true;
        model.AskSearch();
    };

    public void BringForward() => BringForward(this);

    internal static void BringForward(Window w)
    {
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }
}
