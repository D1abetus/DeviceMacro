using Avalonia.Controls;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>How a G27 feels to turn. Each profile can have its own.</summary>
public sealed class WheelForcePanel : UserControl
{
    readonly AppModel _model;
    readonly G27Session _session;
    readonly StackPanel _content = new() { Spacing = 12, Margin = new(0, 10, 0, 0) };
    readonly Control _fullMode;

    public WheelForcePanel(AppModel model, G27Session session)
    {
        (_model, _session) = (model, session);
        _fullMode = FullMode(model, session, "These settings work when the shifter and clutch are on. ");
        Content = new ScrollViewer { Content = _content };
        Load();
    }

    Profile Profile => _model.SettingsOf(_session.Device);

    public void Load()
    {
        var now = Profile.WheelTuning ?? new();
        var reset = Ui.Button("Use the wheel's own settings", () =>
        {
            Profile.WheelTuning = null;
            _model.Touch();
            Load();
        });
        reset.IsEnabled = Profile.WheelTuning != null;

        Control Slide(string name, string hint, int value, int least, int most, int step, string unit, Action<WheelTuning, int> set) =>
            Ui.Column(Ui.Field(name, Ui.Slide(value, least, most, step, unit, v =>
            {
                set(Profile.WheelTuning ??= new(), v);
                _model.Touch();
                reset.IsEnabled = true;
            })), Ui.Hint(hint));

        _content.Children.Clear();
        _content.Children.AddRange([
            _fullMode,
            Ui.Hint("The wheel keeps its own settings until you change something here. Then all of these are used. The forces are the same in every game, and DeviceMacro has to be running."),
            new WrapPanel { ItemSpacing = 12, LineSpacing = 12, Children =
            {
                Card("Strength",
                    Slide("Overall strength", "Makes all of the forces here weaker together.", now.Overall, 0, 100, 5, "%", (t, v) => t.Overall = v),
                    Slide("Stiffness", "How heavy the wheel is to turn.", now.Stiffness, 0, 100, 5, "%", (t, v) => t.Stiffness = v),
                    Slide("Damping strength", "Slows down fast turns. The faster you turn, the more it resists.", now.Damping, 0, 100, 5, "%", (t, v) => t.Damping = v)),
                Card("Middle and range",
                    Slide("Centering strength", "How hard the wheel turns back to the middle.", now.Centering, 0, 100, 5, "%", (t, v) => t.Centering = v),
                    Slide("Play", "How far the wheel turns loosely in the middle before the forces start, both sides together.", now.Play, 0, WheelTuning.MostPlay, 2, "\u00b0", (t, v) => t.Play = v),
                    Slide("Degrees of rotation", "How far the wheel turns from end to end.", now.Range, WheelTuning.LeastRange, WheelTuning.MostRange, 10, "\u00b0", (t, v) => t.Range = v))
            } },
            reset]);
    }

    static Border Card(string title, params Control[] items)
    {
        var card = Ui.Card(Ui.Column([Ui.Heading(title), .. items]));
        card.Width = 480;
        return card;
    }

    /// <summary>The button that is shown while the wheel is in its simple mode.</summary>
    public static Control FullMode(AppModel model, G27Session session, string why)
    {
        var simple = new StackPanel { Spacing = 6, Children = { Ui.Button("Turn on the shifter and clutch", () =>
        {
            model.Config.WheelFull = session.Full = true;
            model.Touch();
        }), Ui.Hint(why + "The wheel is in the simple mode it starts in without Logitech's software. The app remembers this choice. A running game may have to be restarted.") } };
        void Update() => simple.IsVisible = session.Status.Connected && session.IsSimple && !session.Full;
        session.StatusChanged += _ => Dispatcher.UIThread.Post(Update);
        model.Changed += Update;
        Update();
        return simple;
    }
}
