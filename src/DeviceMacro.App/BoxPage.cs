using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The tab of a device that only has buttons, in one picture or in several that are chosen from the top.</summary>
public abstract class BoxPage : DevicePage
{
    readonly BoxSession _session;
    readonly (string Name, MouseLook Look)[] _parts;
    readonly SectionBar<int>? _bar;

    public ActionPanel Buttons { get; }
    public MouseView View { get; }
    /// <summary>The line under the parts.</summary>
    protected StackPanel Info { get; } = new() { Spacing = 8, Margin = new Avalonia.Thickness(0, 0, 0, 10) };
    public override IDeviceSession Session => _session;

    protected BoxPage(AppModel model, BoxSession session, string device, params (string Name, MouseLook Look)[] parts)
    {
        (_session, _parts) = (session, parts);
        var all = parts.SelectMany(p => p.Look.Buttons).ToList();
        View = new(parts[0].Look) { Describe = id => MacroText.Describe(model.Config, device, id, "Nothing") };
        Buttons = new ActionPanel(model, device, all) { IsVisible = false };
        var top = new StackPanel { Spacing = 10 };
        if (parts.Length > 1)
        {
            _bar = new(Show, [.. parts.Select((p, i) => (p.Name, i))]);
            top.Children.Add(_bar);
            _bar.Mark(0);
        }
        top.Children.Add(Info);
        var grid = new Grid { RowDefinitions = new("Auto,*"), Children = { top, View } };
        Grid.SetRow(View, 1);
        Content = new Panel { Children = { grid, Buttons } };
        View.SelectionChanged += () => Buttons.Pick(View.Selected);
        Buttons.ButtonChanged += View.Select;
        View.Clicked += (_, at) => Buttons.ShowMenu(View, at);
        Buttons.OpenChanged += () => (grid.IsVisible, Buttons.IsVisible) = (!Buttons.IsOpen, Buttons.IsOpen);
        model.Changed += View.InvalidateVisual;
        session.ButtonPressed += id => Dispatcher.UIThread.Post(() =>
        {
            // Pressing a real button jumps to it, also on another picture.
            if (!IsEffectivelyVisible || Buttons.IsOpen || TopLevel.GetTopLevel(this) is not Window { IsActive: true }) return;
            int part = Array.FindIndex(_parts, p => p.Look.Buttons.Any(b => b.Id == id));
            if (part < 0) return;
            Show(part);
            Buttons.Pick(id);
        });
    }

    public void Show(int part)
    {
        Buttons.StopCapture();
        _bar?.Mark(part);
        View.Show(_parts[part].Look);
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
    public override string Title => "G27";
    public override DeviceIcon Icon { get; } = new WheelIcon();

    public G27Page(AppModel model, G27Session session) : base(model, session, DeviceIds.G27, ("Wheel", G27Look.Wheel), ("Shifter", G27Look.Shifter), ("Pedals", G27Look.Pedals))
    {
        var hint = Ui.Hint("Press a button on the wheel or the shifter to find it here. Games go on seeing the buttons too. A pedal counts as pressed past half way.");
        var simple = new StackPanel { Spacing = 6, Children = { Ui.Button("Turn on the shifter and clutch", () =>
        {
            model.Config.WheelFull = session.Full = true;
            model.Touch();
        }), Ui.Hint("The wheel is in the simple mode it starts in without Logitech's software. The app remembers this choice. A running game may have to be restarted.") } };
        Info.Children.AddRange([hint, simple]);
        void Update() => simple.IsVisible = session.Status.Connected && session.IsSimple && !session.Full;
        session.StatusChanged += _ => Dispatcher.UIThread.Post(Update);
        model.Changed += Update;
        Update();
    }
}

/// <summary>The tab of a SideWinder X4.</summary>
public sealed class SideWinderPage : BoxPage
{
    public override string Title => "SideWinder X4";
    public override DeviceIcon Icon { get; } = new KeyboardIcon("#E5484D");

    public SideWinderPage(AppModel model, SideWinderSession session) : base(model, session, DeviceIds.SideWinder, ("Keys", SideWinderLook.Look)) =>
        Info.Children.Add(Ui.Hint("Click a key to choose what it does. The bank key can be set like the others. Profiles are switched in DeviceMacro."));
}
