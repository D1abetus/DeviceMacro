using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>What fills the window below the profile row.</summary>
public abstract class Page : UserControl
{
    public abstract void Reload();
    /// <summary>Text on keys changed with the keyboard layout.</summary>
    public abstract void Refresh();
    public abstract void OnKey(KeyEventArgs e, bool down);
    public abstract void StopCapture();
}

/// <summary>Everything the window shows for one device, under its tab.</summary>
public abstract class DevicePage : Page
{
    public abstract string Title { get; }
    /// <summary>Shown in the list of devices: whether it has been tried on a real one.</summary>
    public virtual string Support => DeviceScan.Support(false);
    /// <summary>The rows of this page in the list of supported devices.</summary>
    public virtual IReadOnlyList<SupportedModel> Models => [new(Title, Support)];
    /// <summary>The picture on this device's tab.</summary>
    public abstract DeviceIcon Icon { get; }
    public abstract IDeviceSession Session { get; }
    public SessionStatus Status => Session.Status;
    /// <summary>The buttons that open the sections of this page. They are in the bar above it. Null when there is only one.</summary>
    public virtual Control? Sections => null;
    public event Action? SectionsChanged;
    protected void TellSections() => SectionsChanged?.Invoke();
    /// <summary>The color of the device's lights at a moment, which shines behind the page. Null when it has none or they are not known.</summary>
    public virtual Color? LightNow(double seconds) => null;
    /// <summary>Shows a button and chooses it, such as when the person comes from a macro that it plays.</summary>
    public virtual void GoTo(string id) { }
}

/// <summary>The picture of a device and the list of its buttons right under it. The list gets what the picture leaves, and always some.</summary>
sealed class PicturePanel : Panel
{
    const double Gap = 12, LeastList = 130;

    public PicturePanel(Control picture, Control list) => Children.AddRange([picture, list]);

    protected override Size MeasureOverride(Size space)
    {
        var (picture, list) = (Children[0], Children[1]);
        if (!list.IsVisible || double.IsInfinity(space.Height))
        {
            picture.Measure(space);
            list.Measure(default);
            return picture.DesiredSize;
        }
        list.Measure(new(space.Width, double.PositiveInfinity));
        double least = Math.Min(list.DesiredSize.Height, Math.Max(LeastList, space.Height * 0.3));
        picture.Measure(new(space.Width, Math.Max(0, space.Height - Gap - least)));
        list.Measure(new(space.Width, Math.Max(0, space.Height - Gap - picture.DesiredSize.Height)));
        return new(space.Width, Math.Min(space.Height, picture.DesiredSize.Height + Gap + list.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        var (picture, list) = (Children[0], Children[1]);
        double height = list.IsVisible ? Math.Min(picture.DesiredSize.Height, size.Height) : size.Height;
        picture.Arrange(new(0, 0, size.Width, height));
        if (list.IsVisible) list.Arrange(new(0, height + Gap, size.Width, Math.Min(list.DesiredSize.Height, Math.Max(0, size.Height - height - Gap))));
        return size;
    }
}

/// <summary>A device with a picture, whose buttons are clicked to choose what they do.</summary>
public abstract class PicturePage : DevicePage
{
    public abstract ActionPanel Buttons { get; }
    public abstract MouseView View { get; }
    /// <summary>False while some other settings of the device are open.</summary>
    protected virtual bool Picking => true;
    /// <summary>What a device of this kind is called in "Set on this mouse", and one of its buttons.</summary>
    protected virtual (string Device, string Button) Words => ("this mouse", "button");
    /// <summary>What the pictures show of the buttons as they are now.</summary>
    protected ButtonLife Life { get; private set; } = null!;
    ButtonEdit? _edit;
    SetList? _list;

    /// <summary>The name of a button, or null when the device now here does not have it.</summary>
    protected virtual ButtonLabel? LabelOf(string id) => ButtonLabel.In(View.Look.Buttons, id);

    /// <summary>Chooses a button from the list, also when it is in another picture of this device.</summary>
    protected virtual void Reveal(string id)
    {
        Buttons.Pick(id);
        View.Select(id);
    }

    /// <summary>Goes back from other settings of the device to the picture.</summary>
    protected virtual void OpenPicture() { }

    public override void GoTo(string id)
    {
        Buttons.Leave();
        if (!Picking) OpenPicture();
        if (LabelOf(id) != null) Reveal(id);
    }

    /// <summary>Call when <see cref="Picking"/> changes.</summary>
    protected void ShowList()
    {
        if (_list != null) _list.IsVisible = Picking;
        if (Content is Panel { Children: [var page, ..] }) Motion.Slide(page);
    }

    /// <summary>Joins the picture and the settings of its buttons, which take the place of everything else while they are open.</summary>
    /// <param name="keys">The picture of the ordinary keys, for a keyboard where they can be set.</param>
    protected void Fill(AppModel model, Control rest, OrdinaryKeys? keys = null)
    {
        _edit = new(model, Session.Device, Buttons);
        _edit.Add(View);
        if (keys != null) _edit.Add(keys.View);
        Life = keys?.Life ?? new(model, Session.Device);
        View.Life = Life;
        string Name(string id) => LabelOf(id)?.Name ?? id;
        bool Ready() => Picking && !Buttons.IsOpen && !Buttons.MenuShows;
        _ = new HoverCard(model, Life, View, Name, Ready);
        if (keys != null) _ = new HoverCard(model, Life, keys.View, Name, Ready);
        _list = new(model, Life, Words.Device, Words.Button, LabelOf, Reveal);
        var page = new PicturePanel(rest, _list);
        Content = new Panel { Children = { page, Buttons } };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        View.Light = () => model.Config.LightsInPictures ? LightNow(clock.Elapsed.TotalSeconds) : null;
        SightTimer.For(View, 100, () => { if (model.Config.LightsInPictures && View.IsEffectivelyVisible && LightNow(0) != LightNow(1.3)) View.InvalidateVisual(); });
        View.SelectionChanged += () => Buttons.Pick(View.Selected);
        Buttons.ButtonChanged += View.Select;
        View.Clicked += (_, at) => Buttons.ShowMenu(View, at);
        Buttons.OpenChanged += () => (page.IsVisible, Buttons.IsVisible) = (!Buttons.IsOpen, Buttons.IsOpen);
        model.Changed += View.InvalidateVisual;
    }

    /// <summary>Pressing a button of the real device chooses it here. Can be called from any thread.</summary>
    protected void JumpTo(string id) => Dispatcher.UIThread.Post(() =>
    {
        if (Picking && IsEffectivelyVisible && TopLevel.GetTopLevel(this) is Window { IsActive: true }) Buttons.Pick(id);
    });

    public override void Reload()
    {
        Buttons.Reload();
        View.InvalidateVisual();
    }

    public override void Refresh() => Buttons.Refresh();
    public override void OnKey(KeyEventArgs e, bool down)
    {
        if (!Picking) return;
        Buttons.OnKey(e, down);
        if (down) _edit?.OnKey(e);
    }
    public override void StopCapture()
    {
        _edit?.Close();
        Buttons.StopCapture();
    }
}

/// <summary>A small battery with its percentage. Hidden while the level is not known, so also for devices without a battery.</summary>
public sealed class BatteryView : StackPanel
{
    readonly Picture _picture = new();
    readonly TextBlock _text = new() { FontSize = 16, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };

    public BatteryView()
    {
        (Orientation, Spacing, IsVisible) = (Avalonia.Layout.Orientation.Horizontal, 8, false);
        (HorizontalAlignment, VerticalAlignment) = (Avalonia.Layout.HorizontalAlignment.Right, Avalonia.Layout.VerticalAlignment.Center);
        Background = Brushes.Transparent; // the tip shows between the two as well
        Children.AddRange([_picture, _text]);
    }

    public string? Text => IsVisible ? _text.Text : null;

    /// <param name="listen">Is given what to call, from any thread, when the level changes.</param>
    public void Follow(Func<BatteryLevel?> level, Action<Action> listen)
    {
        // Listens first, because the level can come while the page is being made.
        listen(() => Dispatcher.UIThread.Post(() => Show(level())));
        Show(level());
    }

    /// <param name="left">How long it lasts, when that is known.</param>
    public void Show(BatteryLevel? level, string? left = null)
    {
        IsVisible = level != null;
        if (level == null) return;
        _text.Text = $"{level.Percent}%";
        _picture.Level = level;
        _picture.InvalidateVisual();
        ToolTip.SetTip(this, $"Battery {level.Percent}%{(level.Charging ? ", on the charger" : left != null ? $", lasts {left}" : "")}");
    }

    sealed class Picture : Control
    {
        static readonly IPen Edge = new Pen(Ui.Outline, 2);
        static readonly IBrush Good = new SolidColorBrush(Color.Parse("#3CCB7F")), Low = new SolidColorBrush(Color.Parse("#F59E42")), Empty = new SolidColorBrush(Color.Parse("#EF5350"));
        static readonly Geometry Bolt = Geometry.Parse("M20,2 L12,11.5 L17,11.5 L14,20 L23,9.5 L18,9.5 Z");
        static readonly IPen BoltEdge = new Pen(new SolidColorBrush(Color.Parse("#16181B")), 2.5, lineJoin: PenLineJoin.Round);
        public BatteryLevel Level = new(0, false);

        public Picture() => (Width, Height) = (38, 22);

        public override void Render(DrawingContext dc)
        {
            dc.DrawRectangle(null, Edge, new Rect(1, 3, 32, 16), 4, 4);
            dc.DrawRectangle(Edge.Brush, null, new Rect(34.5, 8, 3, 6), 1.5, 1.5);
            var fill = Level.Charging || Level.Percent > 20 ? Good : Level.Percent > 10 ? Low : Empty;
            if (Level.Percent > 0) dc.DrawRectangle(fill, null, new Rect(4, 6, Math.Max(2, 26 * Level.Percent / 100.0), 10), 2, 2);
            if (!Level.Charging) return;
            dc.DrawGeometry(null, BoltEdge, Bolt);
            dc.DrawGeometry(Brushes.White, null, Bolt);
        }
    }
}

/// <summary>A row of buttons that open the sections of a device. The chosen one is lit. Many go on to a new row.</summary>
sealed class SectionBar<T> : WrapPanel where T : struct
{
    readonly List<(T Section, Button Button)> _all = [];

    public SectionBar(Action<T> pick, params (string Name, T Section)[] sections)
    {
        (ItemSpacing, LineSpacing) = (2, 2);
        foreach (var (name, section) in sections)
        {
            var b = NewButton(name, () => pick(section));
            _all.Add((section, b));
            Children.Add(b);
        }
    }

    public void Mark(T section)
    {
        foreach (var (s, b) in _all) b.Classes.Set("accent", s.Equals(section));
    }

    /// <summary>Flat, for a place that has a background of its own.</summary>
    internal static Button NewButton(string name, Action click)
    {
        var b = Ui.Button(name, click);
        (b.Background, b.Padding, b.CornerRadius) = (Brushes.Transparent, new(16, 6), new(6));
        return b;
    }
}

public enum KeyboardSection { Macro, Lights }

public sealed class KeyboardPage : DevicePage
{
    const double LeastKeyboard = 220;

    readonly AppModel _model;
    readonly KeyboardSession _session;
    readonly ButtonEdit _edit;
    readonly LightsPanel _lights;
    readonly ScrollViewer _lightsPlace;
    readonly SectionBar<KeyboardSection> _sections;
    readonly SetList _list;

    public KeyboardSection Section { get; private set; }
    public ActionPanel Buttons { get; }
    public KeyboardView View { get; } = new();

    public override string Title => _model.TitleFor(_session.Device, "K95 RGB Platinum");
    public override string Support => DeviceScan.Support(true);
    public override DeviceIcon Icon { get; } = new KeyboardIcon();
    public override IDeviceSession Session => _session;
    public override Control Sections => _sections;
    public override Color? LightNow(double seconds) => LightGlow.Of(_model.Config.LightingNow(_session.Device), seconds);

    public KeyboardPage(AppModel model, KeyboardSession session)
    {
        (_model, _session) = (model, session);
        View.Lighting = () => _model.Config.LightingNow(session.Device);
        (View.Feed, View.Paint, View.LightsToo) = (model.Feed, session.Paint, () => model.Config.LightsInPictures);
        View.Ripples = session.Ripples;
        var life = new ButtonLife(model, session.Device);
        View.Follow(model, life);
        _lights = new LightsPanel(model, session, View);
        _lightsPlace = new ScrollViewer { Content = _lights };
        Buttons = new ActionPanel(model, session.Device, id => KeyMap.IsKey(id) ? OrdinaryKeys.Button(id) : new(id, id, "Nothing"), "G1");
        _edit = new(model, session.Device, Buttons);
        _edit.Add(View);
        _sections = new(Show, ("Macro", KeyboardSection.Macro), ("Lights", KeyboardSection.Lights));
        _list = new(model, life, "this keyboard", "key", ButtonLabel.OfKey, id =>
        {
            Buttons.Pick(id);
            View.Select([id]);
        });
        _ = new HoverCard(model, life, View, id => ButtonLabel.OfKey(id).Name, () => View.OneKey && !Buttons.IsOpen && !Buttons.MenuShows);
        var grid = new Grid { RowDefinitions = new("Auto,*"), Children = { _lightsPlace, View } };
        var page = new PicturePanel(grid, _list);
        // Not row spacing, because hidden lights leave no gap.
        _lightsPlace.Margin = new Thickness(0, 0, 0, 10);
        View.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        Grid.SetRow(View, 1);
        // In a low window the settings scroll, so that the keyboard stays in sight.
        page.SizeChanged += (_, e) => _lightsPlace.MaxHeight = Math.Max(140, e.NewSize.Height - LeastKeyboard - 10);
        Buttons.IsVisible = false;
        Content = new Panel { Children = { page, Buttons } };

        View.SelectionChanged += () =>
        {
            if (Section == KeyboardSection.Lights) _lights.ShowSelection();
            else if (View.Selected.FirstOrDefault() is { } id) Buttons.Pick(id);
        };
        Buttons.ButtonChanged += Mark;
        Buttons.OpenChanged += () => (page.IsVisible, Buttons.IsVisible) = (!Buttons.IsOpen, Buttons.IsOpen);
        View.KeyClicked += (_, at) => Buttons.ShowMenu(View, at);
        session.GKeyPressed += life.Press;
        session.GKeyPressed += id => Dispatcher.UIThread.Post(() =>
        {
            // Pressing a real key while setting it up jumps to it.
            if (IsEffectivelyVisible && View.OneKey && TopLevel.GetTopLevel(this) is Window { IsActive: true }) Buttons.Pick(id);
        });
        Show(KeyboardSection.Macro);
    }

    public override void GoTo(string id)
    {
        Buttons.Leave();
        Show(KeyboardSection.Macro);
        Buttons.Pick(id);
        View.Select([id]);
    }

    public void Show(KeyboardSection section)
    {
        Buttons.StopCapture();
        Section = section;
        _sections.Mark(section);
        _lightsPlace.IsVisible = section == KeyboardSection.Lights;
        _list.IsVisible = View.OneKey = section == KeyboardSection.Macro;
        if (View.OneKey) Mark(Buttons.Button);
        else View.Select([]);
        View.InvalidateVisual();
        Motion.Slide(_lightsPlace.IsVisible ? _lightsPlace : View);
    }

    void Mark(string id)
    {
        if (View.OneKey && !View.Selected.Contains(id)) View.Select([id]);
    }

    public override void Reload()
    {
        _lights.Load();
        Buttons.Reload();
        View.InvalidateVisual();
    }

    public override void Refresh()
    {
        View.SetLayout(_model.Config.IsIso);
        Buttons.Refresh();
    }

    public override void OnKey(KeyEventArgs e, bool down)
    {
        if (Section == KeyboardSection.Macro)
        {
            Buttons.OnKey(e, down);
            if (down) _edit.OnKey(e);
        }
        // Ctrl+A selects every light, unless the person is in a text.
        else if (Section == KeyboardSection.Lights && down && !e.Handled && e.Key == Key.A && e.KeyModifiers == KeyModifiers.Control
            && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not (TextBox or SelectableTextBlock))
        {
            View.SelectWhere(_ => true);
            e.Handled = true;
        }
    }

    public override void StopCapture()
    {
        _edit.Close();
        Buttons.StopCapture();
    }
}

public enum MouseSection { Macro, Sensitivity, Lights }

public sealed class MousePage : PicturePage
{
    readonly AppModel _model;
    readonly MouseSession _session;
    readonly SectionBar<MouseSection> _sections;
    readonly MouseSpeedPanel _speed;
    readonly MouseLightsPanel _lights;
    readonly Border _place = new();

    public MouseSection Section { get; private set; }
    protected override bool Picking => Section == MouseSection.Macro;
    public override ActionPanel Buttons { get; }
    public override MouseView View { get; }
    public override Control Sections => _sections;
    public override Color? LightNow(double seconds) => LightGlow.Of(_model.Config.LightOf(_session.Device, _model.SettingsOf(_session.Device).Mouse?.Light), seconds);

    public override string Title => _model.NameOf(_session.Device) ?? _session.Model.Name;
    public override string Support => $"G502 X PLUS and G502 LIGHTSPEED: {DeviceScan.Support(true)}. Other models: {DeviceScan.Support(false)}";
    /// <summary>All mice are on one row while none is known.</summary>
    public override IReadOnlyList<SupportedModel> Models => _model.NameOf(_session.Device) is { } name ? [new(name, DeviceScan.Support(_session.Model == G502X.Plus || _session.Model == G502X.Lightspeed))] : base.Models;
    public override DeviceIcon Icon { get; }
    public override IDeviceSession Session => _session;

    public MousePage(AppModel model, MouseSession session)
    {
        (_model, _session) = (model, session);
        var look = G502XLook.Of(session.Model);
        (View, Icon) = (new(look), new MouseIcon(look));
        View.Describe = id => MacroText.Describe(model.Config, session.Device, id, G502X.Find(id, session.Model).Default);
        Buttons = new ActionPanel(model, session.Device, id => G502X.Find(id, session.Model) is var c ? new(c.Id, c.Name, c.Default, Warning: c.Id == G502X.Left ? ChangeWarning.LeftButton : null) : null!, G502X.Left);
        Buttons.IsVisible = false;
        _speed = new MouseSpeedPanel(model, session);
        _lights = new MouseLightsPanel(model, session);
        _sections = new(Show, ("Macro", MouseSection.Macro), ("Sensitivity", MouseSection.Sensitivity), ("Lights", MouseSection.Lights));
        Fill(model, _place);
        session.StatusChanged += _ => Dispatcher.UIThread.Post(() => { View.Show(G502XLook.Of(session.Model)); ((MouseIcon)Icon).Show(G502XLook.Of(session.Model)); Buttons.Reload(); _speed.Load(); _lights.Load(); });
        session.ButtonPressed += Life.Press;
        // The main ones are needed for using this window.
        session.ButtonPressed += id => { if (id is not (G502X.Left or "Right")) JumpTo(id); };
        Show(MouseSection.Macro);
    }

    protected override void OpenPicture() => Show(MouseSection.Macro);

    public void Show(MouseSection section)
    {
        Buttons.StopCapture();
        Section = section;
        _sections.Mark(section);
        _place.Child = section switch { MouseSection.Sensitivity => _speed, MouseSection.Lights => _lights, _ => View };
        ShowList();
    }

    public override void Reload()
    {
        base.Reload();
        _speed.Load();
        _lights.Load();
    }
}
