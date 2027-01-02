using Avalonia.Controls;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>How the Naga looks: from above, and its side with the twelve buttons.</summary>
public static class NagaLook
{
    public static readonly MouseLook Look = ScimitarLook.Look with
    {
        Buttons = [.. Naga.Controls.Select(c => new DeviceButton(c.Id, c.Name, c.Default))],
        Spots = [.. ScimitarLook.Look.Spots.Where(s => s.Id.StartsWith("Side"))]
    };
}

/// <summary>The tab of a Naga Epic Chroma.</summary>
public sealed class NagaPage : PicturePage
{
    readonly AppModel _model;
    readonly NagaSession _session;
    readonly SectionBar<MouseSection> _sections;
    readonly Border _place = new();
    readonly Grid _macro;
    readonly TextBlock _hint = Ui.Hint("");
    readonly Button _take;

    public MouseSection Section { get; private set; }
    protected override bool Picking => Section == MouseSection.Macro;
    public override ActionPanel Buttons { get; }
    public override MouseView View { get; } = new(NagaLook.Look);
    public override Control Sections => _sections;
    public override Avalonia.Media.Color? LightNow(double seconds) => LightGlow.Of(_model.Config.LightOf(Session.Device, Profile.NagaLight), seconds);

    public override string Title => Naga.Name;
    public override DeviceIcon Icon { get; } = new MouseIcon(NagaLook.Look);
    public override IDeviceSession Session => _session;

    public NagaPage(AppModel model, NagaSession session)
    {
        (_model, _session) = (model, session);
        View.Describe = id => MacroText.Describe(model.Config, DeviceIds.Naga, id, Naga.Find(id).Default);
        Buttons = new ActionPanel(model, DeviceIds.Naga, NagaLook.Look.Buttons) { IsVisible = false };
        _take = Ui.Button("", () =>
        {
            bool on = _session.Buttons != NagaButtons.Taken;
            Ui.Confirm(_take!, on ? "This stores the keys F13 to F24 on the twelve side buttons, in the mouse's own memory. What they have now is copied first, and you can put it back here. The side buttons type no numbers while DeviceMacro is not running. Quit Razer Synapse first."
                : "This puts back what the side buttons had before. They then type numbers or whatever was stored on them, and their macros here stop working.", on ? "Use the side buttons here" : "Give them back", () => _session.Take(on));
        });
        _hint.MaxWidth = 700;
        var info = Ui.Row(_take, _hint);
        _macro = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 10, Children = { info, View } };
        Grid.SetRow(View, 1);
        _sections = new(Show, ("Macro", MouseSection.Macro), ("Sensitivity", MouseSection.Sensitivity), ("Lights", MouseSection.Lights));
        Fill(model, _place);
        session.StatusChanged += _ => Dispatcher.UIThread.Post(() => { ShowButtons(); if (Section == MouseSection.Sensitivity) Show(Section); });
        session.Changed += () => Dispatcher.UIThread.Post(ShowButtons);
        session.ButtonPressed += Life.Press;
        session.ButtonPressed += JumpTo;
        Show(MouseSection.Macro);
        ShowButtons();
    }

    void ShowButtons()
    {
        var now = _session.Buttons;
        _take.IsVisible = now is NagaButtons.Ready or NagaButtons.Taken;
        _take.IsEnabled = !_session.Busy;
        _take.Content = _session.Busy ? "Writing to the mouse" : now == NagaButtons.Taken ? "Give the side buttons back" : "Use the side buttons here";
        _hint.Text = now switch
        {
            NagaButtons.Taken => "Click a side button to choose what it does. One with nothing set types its number as before.",
            NagaButtons.Ready => "The side buttons type numbers now, and macros on them don't start. Press the button to let DeviceMacro use them.",
            NagaButtons.Refused => "This mouse does not let programs change its side buttons, so they go on typing numbers and can't have macros. The speed and the lights can be changed.",
            _ => "The side buttons can be set when the mouse is connected."
        };
    }

    protected override void OpenPicture() => Show(MouseSection.Macro);

    public void Show(MouseSection section)
    {
        Buttons.StopCapture();
        Section = section;
        _sections.Mark(section);
        _place.Child = section switch { MouseSection.Sensitivity => Speed(), MouseSection.Lights => Lights(), _ => _macro };
        ShowList();
    }

    Profile Profile => _model.ProfileOf(DeviceIds.Naga);

    Control Speed()
    {
        int now = Profile.NagaDpi ?? _session.DpiNow ?? Naga.StandardDpi;
        var shown = new TextBlock { Text = $"{now} DPI", Width = 80 };
        var bar = new Slider { Minimum = Naga.LeastDpi, Maximum = Naga.MostDpi, Value = now, Width = 320, TickFrequency = Naga.DpiStep, IsSnapToTickEnabled = true };
        var reset = Ui.Button("Use the mouse's own speed", () =>
        {
            Profile.NagaDpi = null;
            _model.Touch();
            Show(MouseSection.Sensitivity);
        });
        reset.IsEnabled = Profile.NagaDpi != null;
        bar.ValueChanged += (_, e) =>
        {
            Profile.NagaDpi = Naga.Speed((int)e.NewValue);
            shown.Text = $"{Profile.NagaDpi} DPI";
            reset.IsEnabled = true;
            _model.Touch();
        };
        var card = Ui.Card(Ui.Column(Ui.Heading("Pointer speed"), Ui.Hint("How far the pointer goes when you move the mouse. The mouse stores it. The speed it had before is remembered, and the button puts it back."), Ui.Row(bar, shown), reset));
        (card.Width, card.HorizontalAlignment, card.VerticalAlignment) = (520, Avalonia.Layout.HorizontalAlignment.Left, Avalonia.Layout.VerticalAlignment.Top);
        return card;
    }

    Control Lights()
    {
        var all = LightEditor.Draw(Profile.NagaLight, "As the mouse has it", (light, redraw) =>
        {
            Profile.NagaLight = light;
            _model.Touch();
            if (redraw) Show(MouseSection.Lights);
        }, false);
        all.Children.Add(Ui.Hint("The wheel and the side buttons get the same light. The mouse stores it, so it stays also without DeviceMacro."));
        return Ui.Card(new ScrollViewer { Content = new SameLightsPanel(_model, DeviceIds.Naga, all) });
    }

    public override void Reload()
    {
        base.Reload();
        if (Section != MouseSection.Macro) Show(Section);
    }
}
