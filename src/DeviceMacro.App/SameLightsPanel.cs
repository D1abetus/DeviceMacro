using Avalonia.Controls;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The lights of one device, or in their place the ones that all devices have together.</summary>
sealed class SameLightsPanel : StackPanel
{
    static readonly (string, LightEffect)[] Effects =
    [
        ("One color", LightEffect.Static), ("Breathing", LightEffect.Breathing), ("Rainbow wave", LightEffect.Wave), ("Color cycle", LightEffect.Cycle), ("Ripple", LightEffect.Ripple),
        ("Gradient of two colors", LightEffect.Gradient), ("Music", LightEffect.Music), ("Lights off", LightEffect.Off)
    ];

    readonly AppModel _model;
    readonly string _device;
    readonly Control _own;
    readonly CheckBox _on = new() { Content = "Same lights on all devices" };
    readonly Border _place = new();
    bool _loading;

    /// <param name="own">What is there while the device has lights of its own.</param>
    public SameLightsPanel(AppModel model, string device, Control own)
    {
        (_model, _device, _own, Spacing) = (model, device, own, 12);
        ToolTip.SetTip(_on, "The keyboard, the mouse, the mat and the lit pads of the Launchpad get the same color or effect");
        _on.IsCheckedChanged += (_, _) =>
        {
            if (_loading) return;
            (Profile.SameLights ??= new()).On = _on.IsChecked == true;
            model.TellLights();
        };
        Children.AddRange([_on, _place, own]);
        // Pages are drawn again and again, and one that is gone must not stay listening.
        AttachedToVisualTree += (_, _) =>
        {
            model.LightsChanged += Show;
            model.Reloaded += Show;
            Show();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            model.LightsChanged -= Show;
            model.Reloaded -= Show;
        };
        Show();
    }

    Profile Profile => _model.ProfileOf(_device);

    void Show()
    {
        bool on = Profile.SameLights is { On: true };
        _loading = true;
        _on.IsChecked = on;
        _loading = false;
        (_own.IsVisible, _place.IsVisible) = (!on, on);
        _place.Child = on ? Editor(Profile.SameLights!) : null;
    }

    Control Editor(SameLights l)
    {
        void Change(Action change)
        {
            change();
            _model.Touch();
        }
        var second = Ui.Field("Second color", Ui.PickColor(l.SecondColor, v => Change(() => l.SecondColor = v)));
        var first = Ui.Field("Color", Ui.PickColor(l.Color, v => Change(() => l.Color = v)));
        var time = Ui.Field("Time for one round, seconds", Ui.Slide((int)Math.Round(l.Seconds), 1, 20, 1, "s", v => Change(() => l.Seconds = v)));
        var about = Ui.Hint("");
        about.MaxWidth = 620;
        about.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        void ShowParts()
        {
            first.IsVisible = l.Effect is LightEffect.Static or LightEffect.Breathing or LightEffect.Ripple or LightEffect.Gradient or LightEffect.Music;
            second.IsVisible = l.Effect is LightEffect.Ripple or LightEffect.Gradient or LightEffect.Music;
            time.IsVisible = l.Effect is LightEffect.Breathing or LightEffect.Wave or LightEffect.Cycle;
            about.Text = (l.Effect is LightEffect.Ripple or LightEffect.Gradient or LightEffect.Music ? "Devices that can't show this have the first color. " : "")
                + "Each device keeps its own lights in the settings, and they come back when this is turned off. Pads of the Launchpad that do nothing stay dark. A mouse or mat that is left as it is gets these lights too.";
        }
        var effect = Ui.Choice(Effects, l.Effect, v =>
        {
            Change(() => l.Effect = v);
            ShowParts();
        });
        ShowParts();
        var colors = Ui.Row(first, second);
        colors.Spacing = 20;
        var all = Ui.Column(Ui.Field("Effect", effect), colors, Ui.Field("Brightness", Ui.Slide(l.Brightness, 0, 100, 1, "%", v => Change(() => l.Brightness = v))), time, about);
        return Ui.Card(all);
    }
}

public sealed partial class AppModel
{
    /// <summary>The common lights of all devices were turned on or off, or the lights were changed from elsewhere.</summary>
    public event Action? LightsChanged;

    public void TellLights()
    {
        Touch();
        LightsChanged?.Invoke();
    }
}
