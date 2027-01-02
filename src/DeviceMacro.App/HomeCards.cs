using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Columns of the same width, as many as fit. A big card takes two of them.</summary>
sealed class CardGrid(double narrowest) : Panel
{
    public const double Gap = 12;
    static readonly AttachedProperty<bool> BigProperty = AvaloniaProperty.RegisterAttached<CardGrid, Control, bool>("Big");
    public static void SetBig(Control c, bool big) => c.SetValue(BigProperty, big);

    (int Columns, double Width) Fit(double width)
    {
        if (double.IsInfinity(width)) return (Math.Max(1, Children.Sum(c => c.GetValue(BigProperty) ? 2 : 1)), narrowest);
        int n = Math.Max(1, (int)((width + Gap) / (narrowest + Gap)));
        return (n, Math.Max(0, (width - (n - 1) * Gap) / n));
    }

    /// <summary>The cards of each row, with the column where each begins and the columns that it takes.</summary>
    IEnumerable<List<(Control Card, int At, int Takes)>> Rows(int columns)
    {
        var row = new List<(Control, int, int)>();
        int at = 0;
        foreach (var c in Children)
        {
            int takes = c.GetValue(BigProperty) ? Math.Min(2, columns) : 1;
            if (at + takes > columns)
            {
                yield return row;
                (row, at) = ([], 0);
            }
            row.Add((c, at, takes));
            at += takes;
        }
        if (row.Count > 0) yield return row;
    }

    static double Across(double w, int takes) => takes * (w + Gap) - Gap;

    protected override Size MeasureOverride(Size space)
    {
        var (n, w) = Fit(space.Width);
        double height = 0;
        int most = 0;
        foreach (var row in Rows(n))
        {
            foreach (var (c, _, takes) in row) c.Measure(new(Across(w, takes), double.PositiveInfinity));
            height += row.Max(r => r.Card.DesiredSize.Height) + Gap;
            most = Math.Max(most, row[^1].At + row[^1].Takes);
        }
        return most == 0 ? default : new(Across(w, most), height - Gap);
    }

    protected override Size ArrangeOverride(Size size)
    {
        var (n, w) = Fit(size.Width);
        double y = 0;
        foreach (var row in Rows(n))
        {
            double h = row.Max(r => r.Card.DesiredSize.Height);
            foreach (var (c, at, takes) in row) c.Arrange(new(at * (w + Gap), y, Across(w, takes), h));
            y += h + Gap;
        }
        return size;
    }
}

/// <summary>A card that is a button. Its edge lights up under the mouse.</summary>
sealed class HomeCard : Button
{
    protected override Type StyleKeyOverride => typeof(Button);
    readonly Border _face;
    readonly IBrush _light;

    /// <param name="light">The color of the edge under the mouse.</param>
    /// <param name="tint">A color over the card, or null for a plain one.</param>
    public HomeCard(Control content, string name, IBrush light, Action click, IBrush? tint = null, Thickness? padding = null)
    {
        _light = light;
        (Padding, BorderThickness, CornerRadius) = (new(0), new(0), new(10));
        (HorizontalAlignment, HorizontalContentAlignment, VerticalContentAlignment) = (HorizontalAlignment.Stretch, HorizontalAlignment.Stretch, VerticalAlignment.Stretch);
        VerticalAlignment = VerticalAlignment.Stretch;
        foreach (string state in new[] { "", "PointerOver", "Pressed" }) Resources["ButtonBackground" + state] = Brushes.Transparent;
        _face = new Border
        {
            Background = Ui.Panel, CornerRadius = new(10), BorderThickness = new(1.5), BorderBrush = Ui.Line,
            Child = new Border { Background = tint, CornerRadius = new(8.5), Padding = padding ?? new(14, 12), Child = content }
        };
        _face.Transitions = Motion.Edge();
        Content = _face;
        AutomationProperties.SetName(this, name);
        Click += (_, _) => click();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_face != null && (e.Property == IsPointerOverProperty || e.Property == IsPressedProperty)) (_face.BorderBrush, _face.Opacity) = (IsPointerOver ? _light : Ui.Line, IsPressed ? 0.8 : 1);
    }
}

/// <summary>A card for each connected device, with its picture, battery and profile.</summary>
sealed class DeviceCards : UserControl
{
    static readonly IBrush On = new SolidColorBrush(Color.Parse("#3CCB7F")), Waiting = new SolidColorBrush(Color.Parse("#E0A030"));
    readonly AppModel _model;
    readonly List<DevicePage> _pages;
    readonly Action<DevicePage> _open;
    readonly CardSet _cards;
    (DevicePage Page, string Title, SessionStatus Status, BatteryLevel? Battery, string Profile)[]? _shown;
    string _look = "";
    public bool Editing { get; set { field = value; Load(); } }

    public DeviceCards(AppModel model, IEnumerable<DevicePage> pages, Action<DevicePage> open)
    {
        (_model, _pages, _open) = (model, [.. pages], open);
        Content = _cards = new(model, HomeLayout.Devices, 220);
        _cards.Changed += Load;
        _cards.Freed += Load;
        // The tabs in DeviceMacro have the same order.
        _cards.Moved += (device, before) =>
        {
            model.Config.MoveDevice(_pages.Select(p => p.Session.Device), [.. _shown!.Select(s => s.Page.Session.Device)], device, before);
            model.Touch();
        };
        foreach (var p in _pages) Follow(p);
        model.Batteries.Changed += Load;
        model.Changed += Load;
        Load();
    }

    void Follow(DevicePage p) => p.Session.StatusChanged += _ => Dispatcher.UIThread.Post(Load);

    /// <summary>One more device, after the one that is before it in the tabs.</summary>
    public void Add(DevicePage page, DevicePage after)
    {
        _pages.Insert(_pages.IndexOf(after) + 1, page);
        Follow(page);
        Load();
    }

    public void Load()
    {
        // A battery or a device that changes now would take the card from the mouse.
        if (_cards.Busy) return;
        (DevicePage, string, SessionStatus, BatteryLevel?, string)[] now =
            [.. _model.Config.InOrder(_pages, p => p.Session.Device).Where(p => p.Status.Present && !p.Session.Off).Select(p => (p, p.Title, p.Status, _model.Batteries.LevelOf(p.Session.Device), _model.ProfileOf(p.Session.Device).Name))];
        // A card that is the same stays, so that a click on it is not lost.
        string look = _cards.Look(Editing);
        if (_shown != null && look == _look && now.SequenceEqual(_shown)) return;
        (_shown, _look) = (now, look);
        if (now.Length == 0) _cards.Show([("", "No device", Ui.Card(Ui.Hint("No device is connected")))], false);
        else _cards.Show(now.Select(d => (d.Item1.Session.Device, d.Item2, (Control)Card(d.Item1, d.Item2, d.Item3, d.Item4, d.Item5))), Editing);
    }

    HomeCard Card(DevicePage page, string title, SessionStatus status, BatteryLevel? level, string profile)
    {
        var battery = new BatteryView { VerticalAlignment = VerticalAlignment.Top };
        battery.Show(level, _model.Batteries.LeftOf(page.Session.Device));
        // The buttons for customizing come to its place.
        if (Editing) battery.IsVisible = false;
        var picture = new Viewbox { Child = new IconCopy(page.Icon), StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Height = 54 };
        var dot = new Ellipse { Width = 9, Height = 9, Fill = status.Connected ? On : Waiting, VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var its = new TextBlock { Text = $"Profile: {profile}", Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(name, 1);
        var card = new HomeCard(new StackPanel
        {
            Spacing = 6,
            Children = { new Panel { Children = { picture, battery } }, new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 8, Margin = new(0, 4, 0, 0), Children = { dot, name } }, its }
        }, $"Open {title}", Ui.Accent, () => _open(page));
        ToolTip.SetTip(card, status.Connected ? $"{title}\nOpens its buttons and settings" : $"{title}\n{status.Text}");
        return card;
    }
}

/// <summary>A big colored card for each part of the app.</summary>
sealed class AppCards : UserControl
{
    sealed record App(string Name, Func<PartIcon> Icon, string Color, string Does, string? Part = null);

    static readonly App[] All =
    [
        new("Macro Recorder", () => new RecorderIcon(), "#F59E42", "Record and build macros"),
        new("MacroPad", () => new PadIcon(), "#F2C230", "Buttons on your screen", DeviceIds.MacroPad),
        new("SoundMacro", () => new SoundIcon(), "#8B7CF6", "Sounds start macros", DeviceIds.Sound),
        new("VoiceMacro", () => new VoiceIcon(), "#EF5350", "Words start macros", DeviceIds.Voice),
        new("ClipMacro", () => new ClipIcon(), "#3CCB7F", "Record and edit sounds"),
        new("ImageMacro", () => new ImageIcon(), "#2EC4D6", "Edit images, make QR codes"),
        new("VideoMacro", () => new VideoIcon(), "#F062A8", "Cut and join videos")
    ];

    readonly AppModel _model;
    readonly Action<string> _open;
    readonly CardSet _cards;
    readonly List<(string Part, TextBlock Text)> _profiles = [];
    string? _look;
    public bool Editing { get; set { field = value; Load(); } }

    static IEnumerable<App> Here(AppModel model) => All.Where(a => a.Part switch { DeviceIds.Sound => model.Sound != null, DeviceIds.Voice => model.Voice != null, _ => true });
    /// <summary>The parts of the app that are here, in their usual order.</summary>
    public static IReadOnlyList<string> Names(AppModel model) => [.. Here(model).Select(a => a.Name)];

    public AppCards(AppModel model, Action<string> open)
    {
        (_model, _open) = (model, open);
        Content = _cards = new(model, HomeLayout.Apps, 150);
        _cards.Changed += Load;
        _cards.Moved += (name, before) =>
        {
            model.Config.Home.AppOrder = HomeLayout.Moved(Ordered.Select(a => a.Name), name, before);
            model.SaveSoon();
            Load();
        };
        model.Changed += Load;
        Load();
    }

    IEnumerable<App> Ordered => _model.Config.Home.InOrder(_model.Config.Home.AppOrder, Here(_model), a => a.Name);

    public void Load()
    {
        string look = $"{_cards.Look(Editing)} {string.Join('|', _model.Config.Home.AppOrder)}";
        if (look != _look)
        {
            _look = look;
            _profiles.Clear();
            _cards.Show(Ordered.Select(a => (a.Name, a.Name, (Control)Card(a))), Editing);
        }
        foreach (var (part, text) in _profiles) text.Text = $"Profile: {_model.ProfileOf(part).Name}";
    }

    HomeCard Card(App app)
    {
        var c = Color.Parse(app.Color);
        var tint = new LinearGradientBrush
        {
            StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(1, 1, RelativeUnit.Relative),
            GradientStops = { new(Color.FromArgb(0x70, c.R, c.G, c.B), 0), new(Color.FromArgb(0x14, c.R, c.G, c.B), 1) }
        };
        var text = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new Viewbox { Child = app.Icon(), Height = 48, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 0, 0, 6) },
                new TextBlock { Text = app.Name, FontSize = 15, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = app.Does, TextWrapping = TextWrapping.Wrap, Opacity = 0.8 }
            }
        };
        if (app.Part != null)
        {
            var its = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.8 };
            _profiles.Add((app.Part, its));
            text.Children.Add(its);
        }
        return new HomeCard(text, $"Open {app.Name}", new SolidColorBrush(c), () => _open(app.Name), tint);
    }
}

/// <summary>The macros, sounds, images and videos that were opened or changed last. A click opens one for editing, and never plays it.</summary>
sealed class RecentList : UserControl
{
    const int Usual = 6, More = 12;
    int Most => _model.Config.Home.Big.Contains(HomeLayout.Recent) ? More : Usual;
    readonly AppModel _model;
    readonly Action<RecentItem> _open;
    readonly CardGrid _list = new(250);
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(30) };
    (RecentItem Item, string Name, string When, DateTime? Edited)[]? _shown;

    public RecentList(AppModel model, Action<RecentItem> open)
    {
        (_model, _open) = (model, open);
        Content = _list;
        _timer.Tick += (_, _) => Load();
        AttachedToVisualTree += (_, _) =>
        {
            model.Changed += Load;
            model.RecentChanged += Load;
            _timer.Start();
            Load();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            model.Changed -= Load;
            model.RecentChanged -= Load;
            _timer.Stop();
        };
    }

    public void Load()
    {
        var now = DateTime.UtcNow;
        (RecentItem, string, string, DateTime?)[] next = [.. _model.Config.Recent
            .Select(r => (r, Name: r.Kind == RecentKind.Macro ? _model.Config.FindMacro(r.Id)?.Name : FileName(r.Id)))
            .Where(r => !string.IsNullOrEmpty(r.Name)).Take(Most).Select(r => (r.r, r.Name!, Ago(r.r.At, now), r.r.Kind == RecentKind.Macro ? _model.Config.FindMacro(r.r.Id)?.Edited : null))];
        if (_shown != null && next.SequenceEqual(_shown)) return;
        _shown = next;
        _list.Children.Clear();
        foreach (var (item, name, when, _) in _shown) _list.Children.Add(Line(item, name, when));
        if (next.Length == 0) _list.Children.Add(Ui.Card(Ui.Hint("Macros, sounds, images and videos that you open come here.")));
    }

    /// <summary>Also for a path of another computer, which a backup can bring.</summary>
    static string FileName(string path) => path[(path.LastIndexOfAny(['/', '\\']) + 1)..];

    HomeCard Line(RecentItem item, string name, string when)
    {
        PartIcon icon = item.Kind switch { RecentKind.Macro => new RecorderIcon(), RecentKind.Sound => new ClipIcon(), RecentKind.Video => new VideoIcon(), _ => new ImageIcon() };
        var text = new StackPanel
        {
            Spacing = 2, VerticalAlignment = VerticalAlignment.Center,
            Children = { new TextBlock { Text = name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, new TextBlock { Text = $"{item.Kind} · {when}", Foreground = Ui.Muted, FontSize = 12 } }
        };
        Grid.SetColumn(text, 1);
        var card = new HomeCard(new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12, Children = { new RecentPicture(item, item.Kind == RecentKind.Macro ? _model.Config.FindMacro(item.Id) : null, icon), text } }, $"Edit {name}", Ui.Accent, () => _open(item), padding: new(10, 8));
        ToolTip.SetTip(card, item.Kind == RecentKind.Macro ? "Opens the macro for editing" : item.Id);
        return card;
    }

    internal static string Ago(DateTime at, DateTime now)
    {
        static string Of(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")} ago";
        var gone = now - at;
        if (gone < TimeSpan.FromMinutes(1)) return "just now";
        if (gone < TimeSpan.FromHours(1)) return Of((int)gone.TotalMinutes, "minute");
        if (gone < TimeSpan.FromDays(1)) return Of((int)gone.TotalHours, "hour");
        return gone < TimeSpan.FromDays(7) ? Of((int)gone.TotalDays, "day") : at.ToLocalTime().ToString("d");
    }
}

/// <summary>The macros that run now, with their times and a Stop button for each, and the big button that stops them all.</summary>
sealed class RunningCard : Border
{
    readonly AppModel _model;
    readonly StackPanel _list = new() { Spacing = 10 };
    readonly Dictionary<(string, string, string), (Control View, TextBlock Time)> _lines = [];
    readonly TextBlock _none = Ui.Hint("No macro is running");
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    bool _here;

    public RunningCard(AppModel model)
    {
        _model = model;
        (Background, CornerRadius, Padding, BorderBrush, BorderThickness) = (Ui.Panel, new(10), new(14, 12), Ui.Line, new(1.5));
        VerticalAlignment = VerticalAlignment.Top;
        var head = Ui.Heading("Running now");
        head.Margin = new(0, 0, 0, 10);
        // The list has room for two macros and scrolls after that, so that the big button is always in the same place.
        var list = new ScrollViewer { Height = 92, Content = new Panel { Children = { _none, _list } } };
        var add = ShortcutRow.ChangeButton(model, HotKeys.Use.StopAll);
        (add.Content, add.HorizontalAlignment, add.Margin) = ("Add a shortcut", HorizontalAlignment.Center, new(0, 6, 0, 0));
        ToolTip.SetTip(add, "Choose a shortcut that stops all macros");
        void ShowAdd() => add.IsVisible = Shortcuts.Keys(model.Config, HotKeys.Use.StopAll).Count == 0;
        ShowAdd();
        model.Changed += ShowAdd;
        Child = new StackPanel { Children = { head, list, new EmergencyButton(model) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 8, 0, 0) }, add } };
        _timer.Tick += (_, _) => Load();
        model.MacrosRunningChanged += () => Dispatcher.UIThread.Post(Load);
        AttachedToVisualTree += (_, _) => { _here = true; Load(); };
        DetachedFromVisualTree += (_, _) => { _here = false; _timer.Stop(); };
    }

    void Load()
    {
        if (!_here) return;
        var running = _model.Running.DistinctBy(Key).ToList();
        _timer.IsEnabled = running.Count > 0;
        _none.IsVisible = running.Count == 0;
        foreach (var key in _lines.Keys.Except(running.Select(Key)).ToList())
        {
            _list.Children.Remove(_lines[key].View);
            _lines.Remove(key);
        }
        foreach (var r in running)
        {
            if (!_lines.TryGetValue(Key(r), out var line)) _list.Children.Add((_lines[Key(r)] = line = NewLine(r)).View);
            string time = Time(Environment.TickCount64 - r.Since);
            line.Time.Text = r.Paused ? $"{time} · Paused" : r.Round > 1 ? $"{time} · Round {r.Round}{(r.Rounds > 0 ? $"/{r.Rounds}" : "")}" : time;
        }
    }

    static (string, string, string) Key(RunningMacro r) => (r.Slot, r.Id, r.Name);

    internal static string Time(long ms) => TimeSpan.FromMilliseconds(Math.Max(0, ms)) is var t && t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{t:m\\:ss}";

    (Control, TextBlock) NewLine(RunningMacro r)
    {
        string name = r.Name.Length > 0 ? r.Name : _model.RunTitle(r);
        var time = new TextBlock { Foreground = Ui.Muted, FontSize = 13 };
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, time } };
        ToolTip.SetTip(text, _model.RunTitle(r));
        var stop = Ui.Button("Stop", () => _model.StopMacro(r), "Stops this macro and its sounds");
        AutomationProperties.SetName(stop, $"Stop {name}");
        Grid.SetColumn(stop, 1);
        return (new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 10, Children = { text, stop } }, time);
    }
}

/// <summary>What the update brought. It stays until it is closed.</summary>
sealed class NewsCard : Border
{
    readonly AppModel _model;
    readonly StackPanel _lines = Ui.Column();

    public NewsCard(AppModel model)
    {
        _model = model;
        (Background, CornerRadius, Padding) = (Ui.Banner, new(10), new(16, 12));
        var close = Ui.Button("Close", Close);
        (close.VerticalAlignment, close.Margin) = (VerticalAlignment.Top, new(12, 0, 0, 0));
        AutomationProperties.SetName(close, "Close the news");
        DockPanel.SetDock(close, Dock.Right);
        Child = new DockPanel { Children = { close, _lines } };
        Show(News.Since(model.Config.NewsSeen, Updater.CurrentVersion));
    }

    /// <summary>The button beside the version brings them back.</summary>
    public void Toggle()
    {
        if (IsVisible) Close();
        else Show([.. News.All.Where(n => n.Version <= Updater.CurrentVersion).Take(3)]);
    }

    internal void Show(IReadOnlyList<News> news)
    {
        _lines.Children.Clear();
        foreach (var n in news)
        {
            _lines.Children.Add(Ui.Heading($"What's new in version {n.Version}"));
            foreach (string line in n.Lines)
            {
                var text = new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap };
                Grid.SetColumn(text, 1);
                _lines.Children.Add(new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 8, Children = { new TextBlock { Text = "•" }, text } });
            }
        }
        IsVisible = news.Count > 0;
    }

    void Close()
    {
        IsVisible = false;
        string now = Updater.CurrentVersion.ToString();
        if (_model.Config.NewsSeen == now) return;
        _model.Config.NewsSeen = now;
        _model.Touch();
    }
}

/// <summary>Colors of the theme that move slowly behind the home page. They rest while another window is in use, so they take nothing from games.</summary>
sealed class LiveBackground : Control
{
    /// <summary>A few pixels in a second, so this many pictures are enough.</summary>
    const int PerSecond = 15;
    readonly AppModel _model;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(1000 / PerSecond) };
    Theme? _theme;
    IBrush[] _glows = [];
    Window? _window;

    /// <summary>In seconds.</summary>
    internal double Moment { get; private set; }
    internal bool Moves => _timer.IsEnabled;

    public LiveBackground(AppModel model)
    {
        _model = model;
        (IsHitTestVisible, ClipToBounds) = (false, true);
        _timer.Tick += (_, _) =>
        {
            if (!IsEffectivelyVisible) return;
            Moment += 1.0 / PerSecond;
            InvalidateVisual();
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window != null)
        {
            _window.Activated += OnWindow;
            _window.Deactivated += OnWindow;
        }
        _model.Changed += Look;
        Look();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_window != null)
        {
            _window.Activated -= OnWindow;
            _window.Deactivated -= OnWindow;
        }
        _model.Changed -= Look;
        _window = null;
        _timer.Stop();
    }

    void OnWindow(object? sender, EventArgs e) => Look();

    void Look()
    {
        bool on = _model.Config is { PlainHome: false, NoMotion: false };
        if (on != IsVisible) IsVisible = on;
        _timer.IsEnabled = on && _window?.IsActive == true;
    }

    public override void Render(DrawingContext dc)
    {
        if (_theme != Themes.Now)
        {
            _theme = Themes.Now;
            var accent = Color.Parse(_theme.Accent).ToHsv();
            _glows = [.. new[] { 0, 45, -40 }.Select(turn => Glow(new HsvColor(1, (accent.H + turn + 360) % 360, accent.S, accent.V).ToRgb(), _theme.Light))];
        }
        var (w, h) = (Bounds.Width, Bounds.Height);
        double size = Math.Max(w, h);
        // Each goes around its own place, and their times differ, so that the picture does not repeat.
        void Draw(int i, double x, double y, double round, double big)
        {
            double a = Moment / round * 2 * Math.PI + i * 2;
            dc.DrawEllipse(_glows[i], null, new Point(w * (x + 0.12 * Math.Cos(a)), h * (y + 0.16 * Math.Sin(a * 0.8))), size * big, size * big);
        }
        Draw(0, 0.15, 0.1, 50, 0.42);
        Draw(1, 0.85, 0.35, 64, 0.38);
        Draw(2, 0.45, 0.95, 78, 0.4);
    }

    static RadialGradientBrush Glow(Color c, bool light) => new()
    {
        GradientStops = { new(Color.FromArgb((byte)(light ? 0x48 : 0x3A), c.R, c.G, c.B), 0), new(Color.FromArgb(0, c.R, c.G, c.B), 1) }
    };
}
