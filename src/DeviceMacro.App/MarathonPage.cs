using Avalonia.Controls;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The tab of an M705.</summary>
public sealed class MarathonPage : PicturePage
{
    readonly AppModel _model;
    readonly MarathonSession _session;
    readonly TextBlock _hint = Ui.Hint("");

    public override ActionPanel Buttons { get; }
    public override MouseView View { get; }
    public BatteryView Battery { get; } = new();

    public override string Title => _model.TitleFor(_session.Device, Marathon.Name);
    public override DeviceIcon Icon { get; } = new MouseIcon(MarathonLook.Of(Marathon.OfOld));
    public override IReadOnlyList<SupportedModel> Models =>
        [new("Logitech M705 (M-R0009)", DeviceScan.Support(true), _session.IsOld), new("Logitech M705 (M-R0073)", DeviceScan.Support(false), !_session.IsOld)];
    public override IDeviceSession Session => _session;

    public MarathonPage(AppModel model, MarathonSession session)
    {
        (_model, _session) = (model, session);
        View = new(MarathonLook.Of(session.Controls)) { Describe = id => MacroText.Describe(model.Config, session.Device, id, Marathon.Find(id, session.Controls).Default) };
        Buttons = new ActionPanel(model, session.Device, id => Marathon.Find(id, session.Controls) is var c ? new(c.Id, c.Name, c.Default, c.Locked) : null!, "Left") { IsVisible = false };
        _hint.MaxWidth = 980;
        _hint.MinHeight = 24;
        _hint.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        var battery = new BatteryCorner(model, session.Device, Battery);
        var grid = new Grid { RowDefinitions = new("Auto,*"), ColumnDefinitions = new("*,Auto"), RowSpacing = 10, ColumnSpacing = 16, Children = { _hint, battery, View } };
        Grid.SetColumn(battery, 1);
        Grid.SetRow(View, 1);
        Grid.SetColumnSpan(View, 2);
        Battery.Follow(() => session.Battery, h => session.BatteryChanged += h);
        Fill(model, grid);
        session.StatusChanged += _ => Dispatcher.UIThread.Post(ShowVersion);
        session.ButtonPressed += JumpTo;
        ShowVersion();
    }

    void ShowVersion()
    {
        View.Show(MarathonLook.Of(_session.Controls));
        _hint.Text = _session.IsSilent ? "This version of the M705 gives programs only the thumb button. The other buttons stay as they are."
            : _session.IsOld ? "This version of the M705 gives programs only the thumb button and the sides of the wheel. The other buttons stay as they are."
            : "The left and right buttons can't be changed. This version has no thumb button.";
        Buttons.Reload();
    }
}
