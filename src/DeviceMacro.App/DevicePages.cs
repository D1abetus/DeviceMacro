using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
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
    /// <summary>The picture on this device's tab.</summary>
    public abstract DeviceIcon Icon { get; }
    public abstract SessionStatus Status { get; }
    public abstract void Reconnect();
}

/// <summary>A row of buttons that open the sections of a device. The chosen one is lit.</summary>
sealed class SectionBar<T> : StackPanel where T : struct
{
    readonly List<(T Section, Button Button)> _all = [];

    public SectionBar(Action<T> pick, params (string Name, T Section)[] sections)
    {
        (Orientation, Spacing) = (Avalonia.Layout.Orientation.Horizontal, 8);
        foreach (var (name, section) in sections)
        {
            var b = new Button { Content = name, FontSize = 16, MinWidth = 96, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center };
            b.Click += (_, _) => pick(section);
            _all.Add((section, b));
            Children.Add(b);
        }
    }

    public void Mark(T section)
    {
        foreach (var (s, b) in _all) b.Classes.Set("accent", s.Equals(section));
    }
}

public enum KeyboardSection { None, Lights, Macro }

public sealed class KeyboardPage : DevicePage
{
    static readonly DeviceButton[] GKeys = [.. Enumerable.Range(1, KeyMap.GKeyCount).Select(i => new DeviceButton($"G{i}", $"G{i}", "Nothing"))];
    const double LeastKeyboard = 220;

    readonly AppModel _model;
    readonly LightsPanel _lights;
    readonly ScrollViewer _lightsPlace;
    readonly SectionBar<KeyboardSection> _sections;
    readonly TextBlock _hint = Ui.Hint("Click a G-key on the keyboard to choose what it does.");

    /// <summary>The settings stay hidden until one of the two buttons is pressed.</summary>
    public KeyboardSection Section { get; private set; }
    public ActionPanel Buttons { get; }
    public KeyboardView View { get; } = new();

    public override string Title => "K95 RGB Platinum";
    public override DeviceIcon Icon { get; } = new KeyboardIcon();
    public override SessionStatus Status => _model.Session.Status;
    public override void Reconnect() => _model.Session.Reconnect();

    public KeyboardPage(AppModel model)
    {
        _model = model;
        View.Lighting = () => _model.Profile.Lighting;
        View.Ripples = model.Session.Ripples;
        View.DescribeGKey = i => MacroText.Describe(_model.Config, DeviceIds.K95, $"G{i + 1}", "Nothing set");
        _lights = new LightsPanel(model, View);
        _lightsPlace = new ScrollViewer { Content = _lights };
        Buttons = new ActionPanel(model, DeviceIds.K95, GKeys);
        // The button of the open section closes it again.
        _sections = new(s => Show(s == Section ? KeyboardSection.None : s), ("Lights", KeyboardSection.Lights), ("Macro", KeyboardSection.Macro));
        var top = Ui.Row(_sections, _hint);
        top.Spacing = 16;
        var grid = new Grid { RowDefinitions = new("Auto,Auto,*"), Children = { top, _lightsPlace, View } };
        // Not row spacing, because hidden lights leave no gap.
        _lightsPlace.Margin = View.Margin = new Thickness(0, 10, 0, 0);
        View.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        Grid.SetRow(_lightsPlace, 1);
        Grid.SetRow(View, 2);
        // In a low window the settings scroll, so that the keyboard stays in sight.
        grid.SizeChanged += (_, e) => _lightsPlace.MaxHeight = Math.Max(140, e.NewSize.Height - LeastKeyboard - 60);
        Buttons.IsVisible = false;
        Content = new Panel { Children = { grid, Buttons } };

        View.SelectionChanged += () =>
        {
            if (Section == KeyboardSection.Lights) _lights.ShowSelection();
            else if (View.Selected.FirstOrDefault() is { } id) Buttons.Pick(id);
        };
        Buttons.ButtonChanged += Mark;
        Buttons.OpenChanged += () => (grid.IsVisible, Buttons.IsVisible) = (!Buttons.IsOpen, Buttons.IsOpen);
        View.GKeyClicked += (_, at) => Buttons.ShowMenu(View, at);
        _model.Changed += View.InvalidateVisual;
        _model.Session.GKeyPressed += id => Dispatcher.UIThread.Post(() =>
        {
            // Pressing a real G-key while setting it up jumps to it.
            if (IsEffectivelyVisible && View.GKeysOnly && TopLevel.GetTopLevel(this) is Window { IsActive: true }) Buttons.Pick(id);
        });
        Show(KeyboardSection.None);
    }

    public void Show(KeyboardSection section)
    {
        Buttons.StopCapture();
        Section = section;
        _sections.Mark(section);
        _lightsPlace.IsVisible = section == KeyboardSection.Lights;
        _hint.IsVisible = View.GKeysOnly = section == KeyboardSection.Macro;
        View.Locked = section == KeyboardSection.None;
        if (View.GKeysOnly) Mark(Buttons.Button);
        else View.Select([]);
    }

    void Mark(string id)
    {
        if (View.GKeysOnly && !View.Selected.Contains(id)) View.Select([id]);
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
        if (Section == KeyboardSection.Macro) Buttons.OnKey(e, down);
        // Ctrl+A selects every light, unless the person is in a text.
        else if (Section == KeyboardSection.Lights && down && !e.Handled && e.Key == Key.A && e.KeyModifiers == KeyModifiers.Control
            && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not (TextBox or SelectableTextBlock))
        {
            View.SelectWhere(_ => true);
            e.Handled = true;
        }
    }

    public override void StopCapture() => Buttons.StopCapture();
}

public enum MouseSection { Macro, Sensitivity, Lights }

public sealed class MousePage : DevicePage
{
    readonly MouseSession _session;
    readonly SectionBar<MouseSection> _sections;
    readonly MouseSpeedPanel _speed;
    readonly MouseLightsPanel _lights;
    readonly Border _place = new();

    public MouseSection Section { get; private set; }
    public ActionPanel Buttons { get; }
    public MouseView View { get; } = new();

    public override string Title { get; }
    public override DeviceIcon Icon { get; } = new MouseIcon();
    public override SessionStatus Status => _session.Status;
    public override void Reconnect() => _session.Reconnect();

    public MousePage(AppModel model, MouseSession session)
    {
        _session = session;
        Title = "G502 X PLUS";
        View.Describe = id => MacroText.Describe(model.Config, DeviceIds.G502X, id, G502X.Find(id).Default);
        Buttons = new ActionPanel(model, DeviceIds.G502X, [.. G502X.Controls.Select(c => new DeviceButton(c.Id, c.Name, c.Default, c.Id == G502X.Left))]);
        Buttons.IsVisible = false;
        _speed = new MouseSpeedPanel(model, session);
        _lights = new MouseLightsPanel(model, session);
        _sections = new(Show, ("Macro", MouseSection.Macro), ("Sensitivity", MouseSection.Sensitivity), ("Lights", MouseSection.Lights));
        var grid = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 10, Children = { _sections, _place } };
        Grid.SetRow(_place, 1);
        Content = new Panel { Children = { grid, Buttons } };
        View.SelectionChanged += () => Buttons.Pick(View.Selected);
        Buttons.ButtonChanged += View.Select;
        View.Clicked += (_, at) => Buttons.ShowMenu(View, at);
        Buttons.OpenChanged += () => (grid.IsVisible, Buttons.IsVisible) = (!Buttons.IsOpen, Buttons.IsOpen);
        model.Changed += View.InvalidateVisual;
        session.StatusChanged += _ => Dispatcher.UIThread.Post(() => { _speed.Load(); _lights.Load(); });
        session.ButtonPressed += id => Dispatcher.UIThread.Post(() =>
        {
            // Pressing a real button jumps to it, but the main ones are needed for using this window.
            if (id is G502X.Left or "Right" || Section != MouseSection.Macro || !IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not Window { IsActive: true }) return;
            Buttons.Pick(id);
        });
        Show(MouseSection.Macro);
    }

    public void Show(MouseSection section)
    {
        Buttons.StopCapture();
        Section = section;
        _sections.Mark(section);
        _place.Child = section switch { MouseSection.Sensitivity => _speed, MouseSection.Lights => _lights, _ => View };
    }

    public override void Reload()
    {
        Buttons.Reload();
        _speed.Load();
        _lights.Load();
        View.InvalidateVisual();
    }

    public override void Refresh() => Buttons.Refresh();
    public override void OnKey(KeyEventArgs e, bool down)
    {
        if (Section == MouseSection.Macro) Buttons.OnKey(e, down);
    }
    public override void StopCapture() => Buttons.StopCapture();
}
