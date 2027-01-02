using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The tab of the Powerplay mat: which mouse it has, pairing another one, and its light.</summary>
public sealed class PowerplayPage : DevicePage
{
    readonly PowerplaySession _session;
    readonly TextBlock _mouse = Ui.Heading(""), _result = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    readonly Button _pair;
    readonly AppModel _model;
    readonly Border _light = new();
    bool _loading;

    public override string Title => "Powerplay";
    public override DeviceIcon Icon { get; } = new PowerplayIcon();
    public override IDeviceSession Session => _session;
    public override Avalonia.Media.Color? LightNow(double seconds) => LightGlow.Of(_model.Config.MatLightNow, seconds);

    public PowerplayPage(AppModel model, PowerplaySession session)
    {
        (_model, _session) = (model, session);
        _pair = new Button { Content = "Pair a mouse" };
        _pair.Classes.Add("accent");
        _pair.Click += (_, _) =>
        {
            if (session.IsPairing) session.Cancel();
            else Ui.Confirm(_pair, (session.Model is { } m ? $"The mat has room for one mouse, so the new one probably replaces {Powerplay.NameOf(m)}. " : "")
                + "The mouse you pair stops using its own USB receiver until you pair it back there. Quit G HUB first.", "Start pairing", session.Pair);
        };
        var pairing = Ui.Column(_mouse,
            Ui.Hint("The mat has a receiver inside, so a mouse paired with it needs no USB receiver of its own. The mouse has its own tab for its buttons."),
            Ui.Row(_pair), _result);
        var all = Ui.Column(pairing, _light);
        all.Spacing = 28;
        Content = Ui.Card(new ScrollViewer { Content = all });
        DrawLight();
        session.Changed += () => Dispatcher.UIThread.Post(Show);
        session.StatusChanged += _ => Dispatcher.UIThread.Post(Show);
        Show();
    }

    void DrawLight()
    {
        _loading = true;
        Control inside = _session.HasLight == false ? Ui.Hint("This mat does not let programs change its light.")
            : LightEditor.Draw(_model.ProfileOf(DeviceIds.Powerplay).MatLight, "As the mat has it", (light, redraw) =>
            {
                if (_loading) return;
                _model.ProfileOf(DeviceIds.Powerplay).MatLight = light;
                _model.Touch();
                if (redraw) DrawLight();
            });
        _light.Child = Ui.Column(Ui.Heading("Light"), _session.HasLight == false ? inside : new SameLightsPanel(_model, DeviceIds.Powerplay, inside));
        _drawn = _session.HasLight;
        _loading = false;
    }

    bool? _drawn;

    void Show()
    {
        if (_drawn != _session.HasLight) DrawLight();
        _mouse.Text = _session.Model is { } m ? $"Paired mouse: {Powerplay.NameOf(m)}" : "No mouse is paired with the mat";
        _pair.IsEnabled = _session.Status.Connected;
        _pair.Content = _session.IsPairing ? "Stop pairing" : "Pair a mouse";
        _result.Text = _session.IsPairing ? $"Pairing is open for {PowerplaySession.Seconds} seconds. Switch the mouse off and on from the switch under it, close to the mat." : _session.Result ?? "";
    }

    public override void Reload()
    {
        DrawLight();
        Show();
    }
    public override void Refresh() { }
    public override void OnKey(KeyEventArgs e, bool down) { }
    public override void StopCapture() { }
}
