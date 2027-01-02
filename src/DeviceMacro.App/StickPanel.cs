using Avalonia.Controls;
using Avalonia.Layout;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The sticks of a game controller as a mouse. Each profile has settings of its own.</summary>
sealed class StickPanel : ContentControl
{
    readonly AppModel _model;
    readonly string _device;

    public StickPanel(AppModel model, string device)
    {
        (_model, _device) = (model, device);
        VerticalAlignment = VerticalAlignment.Top;
        // A button or a macro can turn it too.
        AttachedToVisualTree += (_, _) => { model.Reloaded += Show; Show(); };
        DetachedFromVisualTree += (_, _) => model.Reloaded -= Show;
    }

    void Show()
    {
        var now = _model.SettingsOf(_device).StickMouse ?? new();
        void Set(Action<StickMouse> change)
        {
            change(_model.SettingsOf(_device).StickMouse ??= new());
            _model.Touch();
        }
        var on = new CheckBox { Content = "Move the mouse with the sticks", IsChecked = now.On };
        var more = Ui.Column(
            Ui.Field("The pointer moves with", Ui.Choice([("The left stick", false), ("The right stick", true)], now.RightMoves, v => Set(s => s.RightMoves = v))),
            Ui.Field("Speed of the pointer", Ui.Slide(now.Speed, 1, 100, 1, "%", v => Set(s => s.Speed = v))),
            Ui.Field("Speed of scrolling, with the other stick", Ui.Slide(now.Scroll, 1, 100, 1, "%", v => Set(s => s.Scroll = v))),
            Ui.Hint("For clicking, choose Left click and Right click for two buttons of the controller. Games that use the controller see the sticks too, so turn this off before playing."));
        more.IsVisible = now.On;
        on.IsCheckedChanged += (_, _) =>
        {
            Set(s => s.On = on.IsChecked == true);
            more.IsVisible = on.IsChecked == true;
        };
        var all = Ui.Column(Ui.Heading("Sticks as a mouse"), on, more, Ui.Hint("A button or a macro can turn this on and off: click a button, and choose Sticks as a mouse."));
        (all.MaxWidth, all.HorizontalAlignment, all.Spacing) = (620, HorizontalAlignment.Left, 14);
        Content = Ui.Card(all);
    }
}
