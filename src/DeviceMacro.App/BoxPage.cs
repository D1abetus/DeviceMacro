using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The tab of a device that only has buttons, in one picture or in several that are chosen from the top.</summary>
public abstract class BoxPage : DevicePage
{
    readonly IDeviceSession _session;
    (string Name, MouseLook Look)[] _parts;
    readonly SectionBar<int>? _bar;
    readonly Control? _extra;
    readonly Border _place = new();

    public ActionPanel Buttons { get; }
    public MouseView View { get; }
    /// <summary>The line under the parts.</summary>
    protected StackPanel Info { get; } = new() { Spacing = 8, Margin = new Avalonia.Thickness(0, 0, 0, 10) };
    /// <summary>What stays under the picture and the settings.</summary>
    protected Border Below { get; } = new();
    public override IDeviceSession Session => _session;
    protected AppModel Model { get; }
    readonly string _usual;
    public override string Title => Model.TitleFor(_session.Device, _usual);

    protected BoxPage(AppModel model, IDeviceSession session, string title, params (string Name, MouseLook Look)[] parts) : this(model, session, title, null, parts) { }

    /// <param name="title">What it is called while it is the only one of its kind.</param>
    /// <param name="extra">One more choice at the top, for settings instead of a picture.</param>
    protected BoxPage(AppModel model, IDeviceSession session, string title, (string Name, Control Content)? extra, params (string Name, MouseLook Look)[] parts)
    {
        _extra = extra?.Content;
        string device = session.Device;
        (Model, _usual) = (model, title);
        (_session, _parts) = (session, parts);
        View = new(parts[0].Look) { Describe = id => MacroText.Describe(model.Config, device, id, Find(id).Default) };
        Buttons = new ActionPanel(model, device, Find, parts[0].Look.Buttons[0].Id) { IsVisible = false, HasDepth = id => DeviceIds.KindOf(device) == DeviceIds.G27 && G27.IsPedal(id) };
        var top = new StackPanel { Spacing = 10 };
        if (parts.Length > 1)
        {
            _bar = new(Show, [.. parts.Select((p, i) => (p.Name, i)), .. extra is { } e ? [(e.Name, parts.Length)] : Array.Empty<(string, int)>()]);
            top.Children.Add(_bar);
            _bar.Mark(0);
        }
        top.Children.Add(Info);
        var grid = new Grid { RowDefinitions = new("Auto,*,Auto"), Children = { top, _place, Below } };
        _place.Child = View;
        Grid.SetRow(_place, 1);
        Grid.SetRow(Below, 2);
        Content = new Panel { Children = { grid, Buttons } };
        View.SelectionChanged += () => Buttons.Pick(View.Selected);
        Buttons.ButtonChanged += View.Select;
        View.Clicked += (_, at) => Buttons.ShowMenu(View, at);
        Buttons.OpenChanged += () => (grid.IsVisible, Buttons.IsVisible) = (!Buttons.IsOpen, Buttons.IsOpen);
        model.Changed += View.InvalidateVisual;
        if (session is BoxSession box) box.ButtonPressed += Jump;
        if (session is KeyboardSession keys) keys.GKeyPressed += Jump;
        void Jump(string id) => Dispatcher.UIThread.Post(() =>
        {
            // Pressing a real button jumps to it, also on another picture.
            if (!IsEffectivelyVisible || Buttons.IsOpen || _place.Child != View || TopLevel.GetTopLevel(this) is not Window { IsActive: true }) return;
            int part = Array.FindIndex(_parts, p => p.Look.Buttons.Any(b => b.Id == id));
            if (part < 0) return;
            Show(part);
            Buttons.Pick(id);
        });
    }

    DeviceButton Find(string id) => _parts.SelectMany(p => p.Look.Buttons).First(b => b.Id == id);

    /// <summary>For a device whose models look different. With one picture there is nothing to choose at the top.</summary>
    protected void Change(params (string Name, MouseLook Look)[] parts)
    {
        if (parts.SequenceEqual(_parts)) return;
        // Both old and new are there while the open button changes.
        var old = _parts;
        _parts = [.. parts, .. old];
        Show(0);
        Buttons.Pick(View.Selected, true);
        _parts = parts;
        if (_bar != null) _bar.IsVisible = parts.Length > 1;
        Buttons.Reload();
    }

    public void Show(int part)
    {
        Buttons.StopCapture();
        _bar?.Mark(part);
        bool picture = part < _parts.Length;
        Info.IsVisible = picture;
        _place.Child = picture ? View : _extra;
        if (picture) View.Show(_parts[part].Look);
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

/// <summary>The tab of a G27 with its pedals and shifter.</summary>
public sealed class G27Page : BoxPage
{
    readonly WheelForcePanel _force;
    readonly WheelMeters _meters;

    public override string Support => DeviceScan.Support(true);
    public override DeviceIcon Icon { get; } = new WheelIcon();

    public G27Page(AppModel model, G27Session session) : this(model, session, new WheelForcePanel(model, session)) { }

    G27Page(AppModel model, G27Session session, WheelForcePanel force) : base(model, session, "G27", ("Force", force), ("Wheel", G27Look.Wheel), ("Shifter", G27Look.Shifter), ("Pedals", G27Look.Pedals))
    {
        _force = force;
        model.Changed += () => _meters?.InvalidateVisual();
        Below.Child = _meters = new WheelMeters(model, session);
        var hint = Ui.Hint("Press a button on the wheel or the shifter to find it here. By default each button and pedal is itself in games. Games go on seeing it also when it has a macro. Drag the red knob beside a pedal's bar to choose how deep the pedal has to be before its macro starts. A pedal can also move a trigger or stick of a game controller, for games that do not know the wheel.");
        Info.Children.AddRange([hint, WheelForcePanel.FullMode(model, session, "")]);
    }

    public override void Reload()
    {
        base.Reload();
        _force.Load();
        _meters.InvalidateVisual();
    }
}

/// <summary>The tab of a SideWinder X4.</summary>
public sealed class SideWinderPage : BoxPage
{
    public override string Support => DeviceScan.Support(true);
    public override DeviceIcon Icon { get; } = new KeyboardIcon("#E5484D");

    public SideWinderPage(AppModel model, SideWinderSession session) : base(model, session, "SideWinder X4", ("Keys", SideWinderLook.Look)) =>
        Info.Children.Add(Ui.Hint("Click a key to choose what it does. The bank key can be set like the others. Profiles are switched in DeviceMacro."));
}

/// <summary>The tab of the older K95 RGB. Its lights follow the same settings as the ones of the K95 Platinum, without colors for single keys.</summary>
public sealed class OldK95Page : BoxPage
{
    static readonly (string, LightEffect)[] Effects =
        [("Static", LightEffect.Static), ("Breathing", LightEffect.Breathing), ("Rainbow wave", LightEffect.Wave), ("Color cycle", LightEffect.Cycle), ("Lights off", LightEffect.Off)];
    readonly AppModel _model;

    public override DeviceIcon Icon { get; } = new KeyboardIcon("#E9C23D");

    public OldK95Page(AppModel model, KeyboardSession session) : base(model, session, "K95 RGB", ("Keys", OldK95Look.Look))
    {
        _model = model;
        Load();
    }

    Lighting Light => _model.SettingsOf(Session.Device).Lighting;

    void Load()
    {
        void Change(Action change)
        {
            change();
            _model.Touch();
        }
        var bright = new Slider { Minimum = 0, Maximum = 100, Width = 180, Value = Light.Brightness };
        bright.ValueChanged += (_, _) => Change(() => Light.Brightness = (int)bright.Value);
        var row = Ui.Row(
            Ui.Field("Lights", Ui.Choice(Effects, Light.Effect == LightEffect.Ripple ? LightEffect.Static : Light.Effect, v => Change(() => Light.Effect = v))),
            Ui.Field("Color", Ui.PickColor(Light.BaseColor, v => Change(() => Light.BaseColor = v))),
            Ui.Field("Brightness", bright));
        row.Spacing = 20;
        Info.Children.Clear();
        Info.Children.AddRange([Ui.Hint("Click a key to choose what it does. This keyboard shows 512 colors, so some shades change a little."), row]);
    }

    public override void Reload()
    {
        base.Reload();
        Load();
    }
}

/// <summary>The tab of a Scimitar.</summary>
public sealed class ScimitarPage : BoxPage
{
    public override DeviceIcon Icon { get; } = new MouseIcon(ScimitarLook.Look);

    public ScimitarPage(AppModel model, ScimitarSession session) : base(model, session, "Scimitar", ("Mouse", ScimitarLook.Look)) =>
        Info.Children.Add(Ui.Hint("Click a button to choose what it does. A button with nothing set works as before. The lights stay as they are stored in the mouse."));
}
