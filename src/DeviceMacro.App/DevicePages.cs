using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Everything the window shows for one device, under its tab.</summary>
public abstract class DevicePage : UserControl
{
    public abstract string Title { get; }
    /// <summary>The picture on this device's tab.</summary>
    public abstract DeviceIcon Icon { get; }
    public abstract SessionStatus Status { get; }
    public abstract void Reconnect();
    public abstract void Reload();
    /// <summary>Text on keys changed with the keyboard layout.</summary>
    public abstract void Refresh();
    public abstract void OnKey(KeyEventArgs e, bool down);
    public abstract void StopCapture();

    /// <summary>The picture above and the settings below, which get all the room while a macro is edited.</summary>
    protected static Grid Arrange(Control picture, Control settings)
    {
        var grid = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 10, Children = { picture, settings } };
        Grid.SetRow(settings, 1);
        return grid;
    }
}

public sealed class KeyboardPage : DevicePage
{
    static readonly DeviceButton[] GKeys = [.. Enumerable.Range(1, KeyMap.GKeyCount).Select(i => new DeviceButton($"G{i}", $"G{i}", "Nothing"))];

    readonly AppModel _model;
    readonly LightsPanel _lights;

    public TabControl Tabs { get; }
    public ActionPanel Buttons { get; }
    public KeyboardView View { get; } = new();

    public override string Title => "K95 RGB Platinum";
    public override DeviceIcon Icon { get; }
    public override SessionStatus Status => _model.Session.Status;
    public override void Reconnect() => _model.Session.Reconnect();

    public KeyboardPage(AppModel model)
    {
        _model = model;
        Icon = new KeyboardIcon(() => _model.Profile.Lighting, () => _model.Config.IsNordic);
        _model.Changed += Icon.InvalidateVisual;
        View.Lighting = () => _model.Profile.Lighting;
        View.DescribeGKey = i => MacroText.Describe(_model.Config, DeviceIds.K95, $"G{i + 1}", "Nothing set");
        _lights = new LightsPanel(model, View);
        Buttons = new ActionPanel(model, DeviceIds.K95, GKeys);
        Tabs = new TabControl { Padding = new Thickness(0, 10, 0, 0) };
        Tabs.Items.Add(new TabItem { Header = "Lights", FontSize = 18, Content = new ScrollViewer { Content = _lights, FontSize = 14 } });
        Tabs.Items.Add(new TabItem { Header = "Macro", FontSize = 18, Content = new ContentControl { Content = Buttons, FontSize = 14 } });
        Tabs.SelectionChanged += (_, e) => { if (e.Source == Tabs) ShowTab(); };
        Content = Arrange(View, Tabs);

        View.SelectionChanged += () =>
        {
            if (!View.GKeysOnly) _lights.ShowSelection();
            else if (View.Selected.FirstOrDefault() is { } id) Buttons.Pick(id);
        };
        Buttons.ButtonChanged += Mark;
        Buttons.EditorChanged += ShowPicture;
        _model.Changed += View.InvalidateVisual;
        _model.Session.GKeyPressed += id => Dispatcher.UIThread.Post(() =>
        {
            // Pressing a real G-key while setting it up jumps to it.
            if (IsEffectivelyVisible && View.GKeysOnly && TopLevel.GetTopLevel(this) is Window { IsActive: true }) Buttons.Pick(id);
        });
    }

    void ShowPicture() => View.IsVisible = !(View.GKeysOnly && Buttons.Editor != null);

    void ShowTab()
    {
        Buttons.StopCapture();
        View.GKeysOnly = Tabs.SelectedIndex == 1;
        if (View.GKeysOnly) Mark(Buttons.Button);
        else View.Select([]);
        ShowPicture();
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
        Icon.InvalidateVisual();
    }

    public override void Refresh()
    {
        View.SetLayout(_model.Config.IsNordic);
        Buttons.Refresh();
    }

    public override void OnKey(KeyEventArgs e, bool down)
    {
        if (View.GKeysOnly) Buttons.OnKey(e, down);
        // Ctrl+A selects every light, unless the person is in a text box.
        else if (down && !e.Handled && e.Key == Key.A && e.KeyModifiers == KeyModifiers.Control && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not TextBox)
        {
            View.SelectWhere(_ => true);
            e.Handled = true;
        }
    }

    public override void StopCapture() => Buttons.StopCapture();
}

public sealed class MousePage : DevicePage
{
    readonly MouseSession _session;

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
        Content = Arrange(View, Buttons);
        View.SelectionChanged += () => Buttons.Pick(View.Selected);
        Buttons.ButtonChanged += View.Select;
        Buttons.EditorChanged += () => View.IsVisible = Buttons.Editor == null;
        model.Changed += View.InvalidateVisual;
        session.ButtonPressed += id => Dispatcher.UIThread.Post(() =>
        {
            // Pressing a real button jumps to it, but the main ones are needed for using this window.
            if (id is G502X.Left or "Right" || !IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not Window { IsActive: true }) return;
            Buttons.Pick(id);
        });
    }

    public override void Reload()
    {
        Buttons.Reload();
        View.InvalidateVisual();
    }

    public override void Refresh() => Buttons.Refresh();
    public override void OnKey(KeyEventArgs e, bool down) => Buttons.OnKey(e, down);
    public override void StopCapture() => Buttons.StopCapture();
}
