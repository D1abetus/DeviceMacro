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
    readonly MxFeelPanel _feel;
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
        _feel = new MxFeelPanel(model, session);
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
            _feel.Load();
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
        _place.Child = section == MxSection.Sensitivity ? _feel : View;
    }

    public override void Reload()
    {
        Buttons.Reload();
        _feel.Load();
        View.InvalidateVisual();
    }

    public override void Refresh() => Buttons.Refresh();
    public override void OnKey(KeyEventArgs e, bool down)
    {
        if (Section == MxSection.Macro) Buttons.OnKey(e, down);
    }
    public override void StopCapture() => Buttons.StopCapture();
}

/// <summary>How an MX Master feels: its wheels, haptic panel and speed. Each profile can have its own.</summary>
public sealed class MxFeelPanel : UserControl
{
    readonly AppModel _model;
    readonly MxSession _session;
    readonly ScrollViewer _scroll = new();
    /// <summary>Tells the buttons that give the mouse's own settings back that something was changed.</summary>
    Action _changed = () => { };

    public MxFeelPanel(AppModel model, MxSession session)
    {
        (_model, _session) = (model, session);
        Content = _scroll;
        Load();
    }

    Profile Profile => _model.ProfileOf(DeviceIds.MxMaster4);

    public void Load()
    {
        _changed = () => { };
        var cards = new WrapPanel { ItemSpacing = 12, LineSpacing = 12 };
        if (_session.Own is { } own)
        {
            if (own.WheelInverted != null) cards.Children.Add(Wheel(own));
            if (own.ThumbInverted != null) cards.Children.Add(Thumb(own));
            if (own.Press != null) cards.Children.Add(Panel(own));
        }
        else cards.Children.Add(Card("Wheels", "The settings of the wheels come here when the mouse is connected."));
        cards.Children.Add(Speed());
        _scroll.Content = cards;
    }

    static Border Card(string title, string hint, params Control[] items)
    {
        var card = Ui.Card(Ui.Column([Ui.Heading(title), Ui.Hint(hint), .. items]));
        card.Width = 480;
        return card;
    }

    Control Wheel(MxTuning own)
    {
        var now = Profile.MxTuning ?? new();
        var items = new List<Control> { Direction(now.WheelInverted ?? own.WheelInverted == true, (t, v) => t.WheelInverted = v) };
        if (own.Force is { } force) items.Add(Percent("Force", "How firm the notches feel", now.Force ?? force, 1, (t, v) => t.Force = v));
        items.Add(Switch("Smooth scrolling", "Scrolls in small steps instead of whole notches. DeviceMacro does the scrolling then.", now.Smooth ?? own.Smooth == true, (t, v) => t.Smooth = v));
        if (own.SmartShift is { } shift) items.Add(Switch("SmartShift", "The wheel spins freely when you turn it fast", now.SmartShift ?? shift, (t, v) => t.SmartShift = v));
        items.Add(Reset("Use the mouse's own wheel", t => t is { WheelInverted: null, Force: null, Smooth: null, SmartShift: null },
            t => (t.WheelInverted, t.Force, t.Smooth, t.SmartShift) = (null, null, null, null)));
        return Card("Scroll wheel", "The big wheel on top.", [.. items]);
    }

    Control Thumb(MxTuning own)
    {
        var now = Profile.MxTuning ?? new();
        return Card("Thumb wheel", "At 50 it is as fast as by itself. At other speeds DeviceMacro does the scrolling.",
            Percent("Speed", null, now.ThumbSpeed ?? MxTuning.OwnSpeed, 1, (t, v) => t.ThumbSpeed = v),
            Direction(now.ThumbInverted ?? own.ThumbInverted == true, (t, v) => t.ThumbInverted = v),
            Reset("Use the mouse's own thumb wheel", t => t is { ThumbSpeed: null, ThumbInverted: null }, t => (t.ThumbSpeed, t.ThumbInverted) = (null, null)));
    }

    Control Panel(MxTuning own)
    {
        var now = Profile.MxTuning ?? new();
        return Card("Button press sensitivity", "How hard you press the haptic panel under your thumb: 0 is the lightest and 100 the firmest.",
            Percent("Press", null, now.Press ?? own.Press ?? 0, 0, (t, v) => t.Press = v),
            Reset("Use the mouse's own press", t => t.Press == null, t => t.Press = null));
    }

    Control Speed()
    {
        int most = _session.MostDpi, now = Math.Min(Profile.MxDpi ?? _session.OwnDpi ?? MxMaster4.StandardDpi, most);
        var reset = Ui.Button("Use the mouse's own speed", () =>
        {
            Profile.MxDpi = null;
            _model.Touch();
            Load();
        });
        reset.IsEnabled = Profile.MxDpi != null;
        return Card("Pointer speed", "How far the pointer goes when you move the mouse.",
            Slide(now, MxMaster4.LeastDpi, most, MxMaster4.DpiStep, "DPI", v =>
            {
                Profile.MxDpi = MxMaster4.Speed(v);
                _model.Touch();
                reset.IsEnabled = true;
            }), reset);
    }

    /// <summary>Changes one setting of the profile and sends it to the mouse.</summary>
    void Change(Action<MxTuning> change)
    {
        var t = Profile.MxTuning ??= new();
        change(t);
        if (t == new MxTuning()) Profile.MxTuning = null;
        _model.Touch();
        _changed();
    }

    Control Direction(bool inverted, Action<MxTuning, bool> set) =>
        Ui.Field("Scroll direction", Ui.Choice([("Standard", false), ("Inverted", true)], inverted, v => Change(t => set(t, v))));

    Control Switch(string text, string hint, bool on, Action<MxTuning, bool> set)
    {
        var box = new CheckBox { Content = text, IsChecked = on };
        ToolTip.SetTip(box, hint);
        box.IsCheckedChanged += (_, _) => { Change(t => set(t, box.IsChecked == true)); };
        return box;
    }

    Control Percent(string text, string? hint, int now, int least, Action<MxTuning, int> set)
    {
        var row = Slide(now, least, 100, 5, "%", v => Change(t => set(t, v)));
        if (hint != null) ToolTip.SetTip(row, hint);
        return Ui.Field(text, row);
    }

    Button Reset(string text, Func<MxTuning, bool> own, Action<MxTuning> clear)
    {
        var b = Ui.Button(text, () => { Change(clear); Load(); });
        void Look() => b.IsEnabled = Profile.MxTuning is { } t && !own(t);
        Look();
        _changed += Look;
        return b;
    }

    static StackPanel Slide(int now, int least, int most, int step, string unit, Action<int> changed)
    {
        var bar = new Slider { Minimum = least, Maximum = most, Value = now, Width = 230, TickFrequency = step };
        var number = Ui.Number(now, least, most, step, v =>
        {
            if (v == now) return;
            changed(now = v);
            bar.Value = v;
        });
        bar.ValueChanged += (_, e) =>
        {
            // Rounded here, because the slider would count its steps from the lowest value.
            if (bar.IsKeyboardFocusWithin || bar.IsPointerOver) number.Value = Math.Clamp((int)Math.Round(e.NewValue / step) * step, least, most);
        };
        return Ui.Row(number, Ui.Hint(unit), bar);
    }
}
