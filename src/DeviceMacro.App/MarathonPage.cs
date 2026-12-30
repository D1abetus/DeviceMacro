using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The tab of an M705.</summary>
public sealed class MarathonPage : DevicePage
{
    readonly MarathonSession _session;
    readonly TextBlock _hint = Ui.Hint("");

    public ActionPanel Buttons { get; }
    public MouseView View { get; }
    public BatteryView Battery { get; } = new();

    public override string Title => Marathon.Name;
    public override DeviceIcon Icon { get; } = new MouseIcon(MarathonLook.Of(Marathon.OfOld));
    public override IReadOnlyList<SupportedModel> Models =>
        [new("Logitech M705 (M-R0009)", DeviceScan.Support(true), _session.IsOld), new("Logitech M705 (M-R0073)", DeviceScan.Support(false), !_session.IsOld)];
    public override IDeviceSession Session => _session;

    public MarathonPage(AppModel model, MarathonSession session)
    {
        _session = session;
        View = new(MarathonLook.Of(session.Controls)) { Describe = id => MacroText.Describe(model.Config, DeviceIds.Marathon, id, Marathon.Find(id, session.Controls).Default) };
        Buttons = new ActionPanel(model, DeviceIds.Marathon, id => Marathon.Find(id, session.Controls) is var c ? new(c.Id, c.Name, c.Default, c.Locked) : null!, "Left") { IsVisible = false };
        _hint.MaxWidth = 980;
        _hint.MinHeight = 24;
        _hint.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        var battery = new BatteryCorner(model, DeviceIds.Marathon, Battery);
        var grid = new Grid { RowDefinitions = new("Auto,*"), ColumnDefinitions = new("*,Auto"), RowSpacing = 10, ColumnSpacing = 16, Children = { _hint, battery, View } };
        Grid.SetColumn(battery, 1);
        Grid.SetRow(View, 1);
        Grid.SetColumnSpan(View, 2);
        Content = new Panel { Children = { grid, Buttons } };
        Battery.Show(session.Battery);
        session.BatteryChanged += () => Dispatcher.UIThread.Post(() => Battery.Show(session.Battery));
        View.SelectionChanged += () => Buttons.Pick(View.Selected);
        Buttons.ButtonChanged += View.Select;
        View.Clicked += (_, at) => Buttons.ShowMenu(View, at);
        Buttons.OpenChanged += () => (grid.IsVisible, Buttons.IsVisible) = (!Buttons.IsOpen, Buttons.IsOpen);
        model.Changed += View.InvalidateVisual;
        session.StatusChanged += _ => Dispatcher.UIThread.Post(ShowVersion);
        session.ButtonPressed += id => Dispatcher.UIThread.Post(() =>
        {
            // Pressing a real button jumps to it.
            if (IsEffectivelyVisible && TopLevel.GetTopLevel(this) is Window { IsActive: true }) Buttons.Pick(id);
        });
        ShowVersion();
    }

    void ShowVersion()
    {
        View.Show(MarathonLook.Of(_session.Controls));
        _hint.Text = _session.IsSilent ? "This version of the M705 gives programs only the thumb button. Windows tells little about it: hold the mouse still while you press it, and it counts as let go after a second."
            : _session.IsOld ? "This version of the M705 gives programs only the thumb button and the sides of the wheel. The other buttons stay as they are."
            : "The left and right buttons can't be changed. This version has no thumb button.";
        Buttons.Reload();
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
