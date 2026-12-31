using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using DeviceMacro.Core;
using static DeviceMacro.App.MouseLook;

namespace DeviceMacro.App;

/// <summary>How the G915, G913 and G815 look: G-keys down the left side and M-keys above them.</summary>
public static class LogiKeysLook
{
    static readonly Point FirstG = new(316, 196), FirstM = new(368, 146);
    const double GStep = 42, MStep = 42;

    static IEnumerable<MouseShape> Keys()
    {
        yield return new(R(286, 118, 800, 290, 14), Shell, Edge);
        for (int i = 0; i < LogiKeys.GKeys.Length; i++) yield return new(R(FirstG.X - 16, FirstG.Y - 16 + i * GStep, 32, 32, 5), Small, Edge);
        for (int i = 0; i < LogiKeys.MKeys.Length + 1; i++) yield return new(R(FirstM.X - 16 + i * MStep, FirstM.Y - 9, 32, 18, 4), Small, Edge);
        // The volume roller, then the ordinary keys, which are only for show.
        yield return new(R(980, 134, 84, 24, 8), Wheel, Edge);
        for (int row = 0; row < 5; row++)
            for (int i = 0; i < 20; i++)
            {
                double x = 352 + i * 36, y = 180 + row * GStep;
                if (row == 4 && i is > 3 and < 9) continue;
                yield return new(R(x, y, 31, 32, 4), Cap, null);
            }
        yield return new(R(352 + 4 * 36, 180 + 4 * GStep, 5 * 36 - 5, 32, 4), Cap, null);
    }

    static IEnumerable<MouseSpot> Spots()
    {
        for (int i = 0; i < LogiKeys.GKeys.Length; i++) yield return new(LogiKeys.GKeys[i], new(FirstG.X, FirstG.Y + i * GStep), LabelSide.Left, 150 + i * 58, 40);
        string[] top = [.. LogiKeys.MKeys, LogiKeys.Record];
        for (int i = 0; i < top.Length; i++) yield return new(top[i], new(FirstM.X + i * MStep, FirstM.Y), LabelSide.Top, 60, 290 + i * 200);
    }

    public static readonly MouseLook Look = new([.. LogiKeys.All.Select(id => new DeviceButton(id, id == LogiKeys.Record ? "MR key" : $"{id} key", "Nothing"))], [.. Spots()], [.. Keys()], [], [], new Rect(286, 118, 800, 290));
}

/// <summary>The tab of a G915, G913 or G815.</summary>
public sealed class LogiKeysPage : DevicePage
{
    readonly AppModel _model;
    readonly LogiKeysSession _session;

    public ActionPanel Buttons { get; }
    public MouseView View { get; } = new(LogiKeysLook.Look);
    public BatteryView Battery { get; } = new();

    public override string Title => _model.TitleFor(_session.Device, _session.Model.Name);
    public override DeviceIcon Icon { get; } = new KeyboardIcon("#3D9BE9");
    public override IDeviceSession Session => _session;

    public LogiKeysPage(AppModel model, LogiKeysSession session)
    {
        (_model, _session) = (model, session);
        View.Describe = id => (id[0] == 'M' ? $"{id}: " : "") + MacroText.Describe(model.Config, session.Device, id, "Nothing");
        Buttons = new ActionPanel(model, session.Device, LogiKeysLook.Look.Buttons) { IsVisible = false };
        var hint = Ui.Hint("Click a G-key or M-key to choose what it does. When one of them is set here, the others stop doing what is stored in the keyboard.");
        hint.MaxWidth = 900;
        hint.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        hint.MinHeight = 24;
        var battery = new BatteryCorner(model, session.Device, Battery);
        var grid = new Grid { RowDefinitions = new("Auto,*"), ColumnDefinitions = new("*,Auto"), RowSpacing = 10, ColumnSpacing = 16, Children = { hint, battery, View } };
        Grid.SetColumn(battery, 1);
        Grid.SetRow(View, 1);
        Grid.SetColumnSpan(View, 2);
        Content = new Panel { Children = { grid, Buttons } };
        session.BatteryChanged += () => Dispatcher.UIThread.Post(() => Battery.Show(session.Battery));
        Battery.Show(session.Battery);
        View.SelectionChanged += () => Buttons.Pick(View.Selected);
        Buttons.ButtonChanged += View.Select;
        View.Clicked += (_, at) => Buttons.ShowMenu(View, at);
        Buttons.OpenChanged += () => (grid.IsVisible, Buttons.IsVisible) = (!Buttons.IsOpen, Buttons.IsOpen);
        model.Changed += View.InvalidateVisual;
        session.ButtonPressed += id => Dispatcher.UIThread.Post(() =>
        {
            // Pressing a real key jumps to it.
            if (IsEffectivelyVisible && TopLevel.GetTopLevel(this) is Window { IsActive: true }) Buttons.Pick(id);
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
