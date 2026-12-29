using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

public enum MxSection { Macro, Sensitivity }

/// <summary>The tab of an MX Master.</summary>
public sealed class MxPage : DevicePage
{
    readonly MxSession _session;
    readonly SectionBar<MxSection> _sections;
    readonly MxSpeedPanel _speed;
    readonly Border _place = new();

    public MxSection Section { get; private set; }
    public ActionPanel Buttons { get; }
    public MouseView View { get; } = new(MxLook.Look);
    public BatteryView Battery { get; } = new();

    public override string Title => _session.Model.Name;
    public override DeviceIcon Icon { get; } = new MouseIcon(MxLook.Look);
    public override IDeviceSession Session => _session;

    public MxPage(AppModel model, MxSession session)
    {
        _session = session;
        View.Describe = id => MacroText.Describe(model.Config, DeviceIds.MxMaster4, id, MxMaster4.Find(id).Default);
        Buttons = new ActionPanel(model, DeviceIds.MxMaster4, MxLook.Look.Buttons) { IsVisible = false };
        _speed = new MxSpeedPanel(model, session);
        _sections = new(Show, ("Macro", MxSection.Macro), ("Sensitivity", MxSection.Sensitivity));
        var grid = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 10, Children = { _sections, new BatteryCorner(model, DeviceIds.MxMaster4, Battery), _place } };
        Grid.SetRow(_place, 1);
        Content = new Panel { Children = { grid, Buttons } };
        Battery.Show(session.Battery);
        session.BatteryChanged += () => Dispatcher.UIThread.Post(() => Battery.Show(session.Battery));
        View.SelectionChanged += () => Buttons.Pick(View.Selected);
        Buttons.ButtonChanged += View.Select;
        View.Clicked += (_, at) => Buttons.ShowMenu(View, at);
        Buttons.OpenChanged += () => (grid.IsVisible, Buttons.IsVisible) = (!Buttons.IsOpen, Buttons.IsOpen);
        model.Changed += View.InvalidateVisual;
        View.Show(MxLook.Of(session.Model));
        session.StatusChanged += _ => Dispatcher.UIThread.Post(() =>
        {
            View.Show(MxLook.Of(session.Model));
            _speed.Load();
        });
        session.ButtonPressed += id => Dispatcher.UIThread.Post(() =>
        {
            // Pressing a real button jumps to it.
            if (Section == MxSection.Macro && IsEffectivelyVisible && TopLevel.GetTopLevel(this) is Window { IsActive: true }) Buttons.Pick(id);
        });
        Show(MxSection.Macro);
    }

    public void Show(MxSection section)
    {
        Buttons.StopCapture();
        Section = section;
        _sections.Mark(section);
        _place.Child = section == MxSection.Sensitivity ? _speed : View;
    }

    public override void Reload()
    {
        Buttons.Reload();
        _speed.Load();
        View.InvalidateVisual();
    }

    public override void Refresh() => Buttons.Refresh();
    public override void OnKey(KeyEventArgs e, bool down)
    {
        if (Section == MxSection.Macro) Buttons.OnKey(e, down);
    }
    public override void StopCapture() => Buttons.StopCapture();
}

/// <summary>The speed of an MX Master. It has one, and no buttons that step through several.</summary>
public sealed class MxSpeedPanel : UserControl
{
    readonly AppModel _model;
    readonly MxSession _session;

    public MxSpeedPanel(AppModel model, MxSession session)
    {
        (_model, _session) = (model, session);
        Load();
    }

    public void Load()
    {
        int most = _session.MostDpi, now = Math.Min(_model.ProfileOf(DeviceIds.MxMaster4).MxDpi ?? _session.OwnDpi ?? MxMaster4.StandardDpi, most);
        var reset = Ui.Button("Use the mouse's own speed", () =>
        {
            _model.ProfileOf(DeviceIds.MxMaster4).MxDpi = null;
            _model.Touch();
            Load();
        });
        reset.IsEnabled = _model.ProfileOf(DeviceIds.MxMaster4).MxDpi != null;
        var bar = new Slider { Minimum = MxMaster4.LeastDpi, Maximum = most, Value = now, Width = 360, TickFrequency = MxMaster4.DpiStep, IsSnapToTickEnabled = true };
        var number = Ui.Number(now, MxMaster4.LeastDpi, most, MxMaster4.DpiStep, v =>
        {
            int dpi = MxMaster4.Speed(v);
            if (dpi == now) return;
            _model.ProfileOf(DeviceIds.MxMaster4).MxDpi = now = dpi;
            _model.Touch();
            bar.Value = dpi;
            reset.IsEnabled = true;
        });
        bar.ValueChanged += (_, e) => { if (bar.IsKeyboardFocusWithin || bar.IsPointerOver) number.Value = (int)e.NewValue; };
        Content = Ui.Card(Ui.Column(Ui.Heading("Speed"), Ui.Hint("How far the pointer goes when you move the mouse. Each profile can have its own."),
            Ui.Row(number, Ui.Hint("DPI"), bar), Ui.Row(reset)));
    }
}
