using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Three steps for a person who has just begun: the devices that were found, a first macro, and the shortcut that stops all macros.</summary>
sealed class StartGuide : Panel
{
    const int Steps = 3;
    readonly AppModel _model;
    readonly TextBlock _title = new() { FontSize = 20, FontWeight = FontWeight.SemiBold }, _count = Ui.Hint("");
    readonly ContentControl _body = new();
    readonly Button _back, _next;
    readonly Control _first;
    readonly Control[] _pages;
    Macro? _made;
    internal int Step { get; private set; }

    public StartGuide(AppModel model)
    {
        _model = model;
        _pages = [Devices(out Action showDevices), FirstMacro(out _first), StopAll()];
        void Later() => Dispatcher.UIThread.Post(() => { if (IsVisible) showDevices(); });
        foreach (var d in model.Devices) d.StatusChanged += _ => Later();
        model.DeviceAdded += d => { d.StatusChanged += _ => Later(); Later(); };
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && IsVisible) showDevices(); };

        _back = Ui.Button("Back", () => Go(Step - 1));
        _next = Ui.Button("Next", () => { if (Step == Steps - 1) Close(); else Go(Step + 1); });
        _next.Classes.Add("accent");
        foreach (var b in new[] { _back, _next }) (b.MinWidth, b.HorizontalContentAlignment) = (90, HorizontalAlignment.Center);
        var skip = Ui.Button("Skip the guide", Close, "You can open it again in Settings > General on the home page");
        DockPanel.SetDock(skip, Dock.Left);
        var right = Ui.Row(_back, _next);
        right.HorizontalAlignment = HorizontalAlignment.Right;
        var ends = new DockPanel { Margin = new(0, 18, 0, 0), Children = { skip, right } };
        var head = new StackPanel { Spacing = 2, Margin = new(0, 0, 0, 14), Children = { _count, _title } };
        DockPanel.SetDock(ends, Dock.Bottom);
        DockPanel.SetDock(head, Dock.Top);
        Children.AddRange(
        [
            new Border { Background = new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)) },
            new Border
            {
                Width = 620, MinHeight = 380, MaxHeight = 560, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Background = Ui.Panel, BorderBrush = Ui.Edge, BorderThickness = new(1), CornerRadius = new(12), Padding = new(24), BoxShadow = BoxShadows.Parse("0 12 40 0 #80000000"),
                Child = new DockPanel { Children = { ends, head, new ScrollViewer { Content = _body } } }
            }
        ]);
        IsVisible = false;
        Go(0);
    }

    public void Open()
    {
        if (IsVisible) return;
        Go(0);
        IsVisible = true;
        Motion.Fade(this);
    }

    void Close()
    {
        IsVisible = false;
        _model.Config.GuideDone = true;
        _model.SaveSoon();
    }

    void Go(int step)
    {
        Step = step;
        (_title.Text, _count.Text) = (step switch { 0 => "Your devices", 1 => "Your first macro", _ => "Stop everything with one shortcut" }, $"Step {step + 1} of {Steps}");
        _body.Content = _pages[step];
        (_back.IsVisible, _next.Content) = (step > 0, step == Steps - 1 ? "Done" : "Next");
        Motion.Fade(_body);
        if (step == 1) _first.Focus();
    }

    static TextBlock Text(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    Control Devices(out Action show)
    {
        var list = new StackPanel { Spacing = 8 };
        show = () =>
        {
            list.Children.Clear();
            foreach (var d in _model.Devices.Where(d => d.Status.Present))
            {
                bool on = d.Status.Connected;
                list.Children.Add(Ui.Row(new Ellipse { Width = 9, Height = 9, Fill = DeviceCard.Light(d.Status, d.Off) }, new TextBlock { Text = _model.PartName(d.Device), FontWeight = FontWeight.SemiBold }, Ui.Hint(on ? "Ready" : d.Status.Text)));
            }
            if (list.Children.Count == 0) list.Children.Add(Ui.Hint("No supported device was found yet. Connect one and it comes here by itself. Macros work without one too: a shortcut of the keyboard, a word or a sound can start them."));
        };
        return Ui.Column(Text("DeviceMacro puts macros on the buttons of your devices. Found now:"), new Border { Background = Ui.Well, CornerRadius = new(8), Padding = new(14), Child = list },
            Ui.Hint("Click a device on the home page to choose what its buttons do and how its lights look. The Devices button in DeviceMacro lists all supported devices."));
    }

    Control FirstMacro(out Control first)
    {
        var what = new TextBox { Text = "Hello from DeviceMacro!", Watermark = "For example your e-mail address", MaxLength = 500 };
        AutomationProperties.SetName(what, "What the macro types");
        var place = new TextBox { Watermark = "The macro types here", IsEnabled = false };
        AutomationProperties.SetName(place, "Place to try the macro");
        var state = Ui.Hint("");
        Button make = null!, test = null!;
        make = Ui.Button("Make the macro", () =>
        {
            if (string.IsNullOrWhiteSpace(what.Text)) return;
            if (_made == null || _model.Config.FindMacro(_made.Id) != _made)
                _model.Config.Macros.Add(_made = new Macro { Id = Macro.NewId(), Name = _model.Config.FreeMacroName("My first macro"), Folder = Config.General });
            _made.Steps = [new() { Kind = StepKind.Text, Text = what.Text }];
            _model.Edited(_made);
            state.Text = $"\"{_made.Name}\" is ready. It is in the Macro Recorder, where you can change it. To put it on a button, open your device, click the button and choose the macro.";
            (make.Content, place.IsEnabled, test.IsEnabled) = ("Save the change", true, true);
        });
        test = Ui.Button("Try it", async () =>
        {
            place.Text = "";
            place.Focus();
            // The click is over before the macro types.
            await Task.Delay(200);
            if (_made != null && place.IsFocused) _model.Test(_made);
        });
        test.IsEnabled = false;
        DockPanel.SetDock(test, Dock.Right);
        test.Margin = new(8, 0, 0, 0);
        first = what;
        return Ui.Column(Text("A macro is a list of things that DeviceMacro does for you. This one types a text:"), what, Ui.Row(make), new DockPanel { Children = { test, place } }, state,
            Ui.Hint("The Macro Recorder can also record what you do with the mouse and the keyboard, and play it again."));
    }

    Control StopAll() => Ui.Column(Text("If a macro does something that you did not want, this shortcut stops all of them at once. It works in every program and game."),
        Ui.Field("Stop all macros", new ShortcutRow(_model, HotKeys.Use.StopAll)),
        Ui.Hint("The red button on the home page does the same, and so does Stop all macros in the menu of DeviceMacro's icon by the clock. The shortcut is in Settings > Shortcuts."));
}
