using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>A small window over the one it was opened from, with OK and Cancel.</summary>
public abstract class Dialog : Window
{
    readonly ContentControl _body = new();
    protected Button OkButton { get; }

    protected Dialog(string title, bool cancel = true, string ok = "OK")
    {
        Title = title;
        (CanResize, ShowInTaskbar, SizeToContent, WindowStartupLocation) = (false, false, SizeToContent.WidthAndHeight, WindowStartupLocation.CenterOwner);
        OkButton = new Button { Content = ok, IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        OkButton.Classes.Add("accent");
        OkButton.Click += (_, _) => { if (Accept()) Close(true); };
        var ends = Ui.Row(OkButton);
        if (cancel)
        {
            var no = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
            no.Click += (_, _) => Close(false);
            ends.Children.Add(no);
        }
        ends.HorizontalAlignment = HorizontalAlignment.Right;
        ends.Margin = new Thickness(0, 18, 0, 0);
        DockPanel.SetDock(ends, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(20), Children = { ends, _body } };
        AddHandler(KeyDownEvent, (_, e) => OnKey(e, true), RoutingStrategies.Tunnel, true);
        AddHandler(KeyUpEvent, (_, e) => OnKey(e, false), RoutingStrategies.Tunnel, true);
    }

    protected void SetBody(Control body) => _body.Content = body;
    /// <summary>False keeps the window open.</summary>
    protected virtual bool Accept() => true;
    /// <summary>Called before any control sees the key.</summary>
    protected virtual void OnKey(KeyEventArgs e, bool down) { }

    /// <summary>True when the person chose OK.</summary>
    public async Task<bool> Open(Control from)
    {
        if (TopLevel.GetTopLevel(from) is not Window owner) return false;
        Icon = owner.Icon;
        return await ShowDialog<bool?>(owner) == true;
    }
}

/// <summary>The settings of DeviceMacro: what is printed on the keyboard.</summary>
public sealed class LayoutWindow : Dialog
{
    public LayoutWindow(AppModel model) : base("DeviceMacro settings", false, "Close")
    {
        var box = Ui.Choice(KeyLabels.Layouts, model.Config.KeyboardNow, model.SetLayout);
        box.Width = 300;
        var hint = Ui.Hint("The keyboard picture and the names of keys in macros follow this. American keyboards have a flat Enter, and the others a tall one.");
        hint.MaxWidth = 380;
        SetBody(Ui.Column(Ui.Field("Keyboard layout", box), hint));
    }
}

/// <summary>What a "Show message" step shows. It waits for OK.</summary>
public sealed class MessageWindow : Dialog
{
    MessageWindow(string text) : base("DeviceMacro", false)
    {
        (Topmost, ShowInTaskbar, WindowStartupLocation) = (true, true, WindowStartupLocation.CenterScreen);
        SetBody(new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MinWidth = 260, MaxWidth = 560, FontSize = 15 });
    }

    public static async Task Show(string text, CancellationToken stop)
    {
        var w = new MessageWindow(text);
        var closed = new TaskCompletionSource();
        w.Closed += (_, _) => closed.TrySetResult();
        using var _ = stop.Register(() => Avalonia.Threading.Dispatcher.UIThread.Post(w.Close));
        w.Show();
        w.Activate();
        await closed.Task;
        stop.ThrowIfCancellationRequested();
    }
}

/// <summary>The settings of the Macro Recorder. Changes are kept as they are made.</summary>
public sealed class RecorderSettingsWindow : Dialog
{
    readonly AppModel _model;
    readonly List<ShortcutPicker> _pickers = [];
    TextBlock _note = Ui.Hint("");
    CheckBox _keyboard = new(), _mouse = new();
    bool _testing;

    RecorderSettings S => _model.Config.Recorder;

    public RecorderSettingsWindow(AppModel model) : base("Macro Recorder settings", false, "Close")
    {
        _model = model;
        var tabs = new TabControl
        {
            Width = 560, Height = 430, Padding = new Thickness(0, 14, 0, 0),
            Items = { Tab("Playback", Playback()), Tab("Record", Recording()), Tab("Shortcuts", Shortcuts()) }
        };
        tabs.SelectionChanged += (_, _) => { foreach (var p in _pickers) p.Stop(); };
        SetBody(tabs);
        // A shortcut that is chosen here must not run what it is for.
        var aside = model.Recorder.StepAside();
        Closed += (_, _) =>
        {
            foreach (var p in _pickers) p.Stop();
            aside.Dispose();
        };
    }

    static TabItem Tab(string name, Control body) => new() { Header = name, FontSize = 16, Content = new ScrollViewer { Content = body, FontSize = 14 } };

    void Change(Action change)
    {
        change();
        _model.Touch();
    }

    CheckBox Check(string text, bool now, Action<bool> set)
    {
        var c = new CheckBox { Content = text, IsChecked = now };
        c.IsCheckedChanged += (_, _) => Change(() => set(c.IsChecked == true));
        return c;
    }

    Control Playback()
    {
        var speedText = new TextBlock { Width = 150 };
        void ShowSpeed() => speedText.Text = S.Speed == 0 ? "0 (as recorded)" : $"{(S.Speed > 0 ? "+" : "−")}{Math.Abs(S.Speed)} ({(S.Speed > 0 ? 1 / RecorderSettings.PauseFactor(S.Speed) : RecorderSettings.PauseFactor(S.Speed)):0.#} x {(S.Speed > 0 ? "faster" : "slower")})";
        var speed = new Slider { Minimum = -10, Maximum = 10, Value = S.Speed, Width = 260, TickFrequency = 1, IsSnapToTickEnabled = true };
        speed.ValueChanged += (_, _) => { if ((int)Math.Round(speed.Value) is var v && v != S.Speed) { Change(() => S.Speed = v); ShowSpeed(); } };
        ShowSpeed();
        var reset = Ui.Button("0", () => speed.Value = 0, "Back to the recorded speed");

        _keyboard = Block("Block the keyboard while playing", S.BlockKeyboard, v => S.BlockKeyboard = v);
        _mouse = Block("Block the mouse while playing", S.BlockMouse, v => S.BlockMouse = v);
        return Ui.Column(
            Ui.Row(new TextBlock { Text = "Repeat" }, Ui.Number(S.Repeat, 0, 1_000_000, 1, v => Change(() => S.Repeat = v)), Ui.Hint("times (0 = until stopped)")),
            Ui.Field("Speed", Ui.Row(new TextBlock { Text = "−" }, speed, new TextBlock { Text = "+" }, reset, speedText)),
            _keyboard, _mouse, _note,
            Check("Pause while you move the mouse", S.PauseOnMouse, v => S.PauseOnMouse = v),
            Check("Put the mouse back where it was afterwards", S.RestoreMouse, v => S.RestoreMouse = v),
            Ui.Hint("These are for Play in the Macro Recorder. A device's button follows the choice made for it where its macro is chosen."));
    }

    /// <summary>Blocking is only allowed after the shortcut that stops it has been seen to work.</summary>
    CheckBox Block(string text, bool now, Action<bool> set)
    {
        var c = new CheckBox { Content = text, IsChecked = now };
        c.Click += async (_, _) =>
        {
            if (c.IsChecked != true)
            {
                Change(() => set(false));
                return;
            }
            c.IsChecked = false;
            if (_testing) return;
            string keys = MacroText.Keys(S.PlayKeys);
            if (S.PlayKeys.Count == 0)
            {
                _note.Text = "Set the shortcut for Play and stop first, on the Shortcuts tab. Without it nothing could stop the macro.";
                return;
            }
            _testing = true;
            _note.Text = $"Press {keys} now, to test that it stops a macro. You have 10 seconds.";
            _note.Foreground = Brushes.Orange;
            bool works = await _model.Recorder.TestStopKey(TimeSpan.FromSeconds(10));
            _testing = false;
            _note.Foreground = Ui.Muted;
            _note.Text = works ? $"{keys} works. It is the only thing that stops a macro while the keyboard or mouse is blocked."
                : $"{keys} did not come through, so nothing is blocked. Another program may be using it. Choose another shortcut and try again.";
            if (!works) return;
            Change(() => set(true));
            c.IsChecked = true;
        };
        return c;
    }

    Control Recording()
    {
        var ways = new StackPanel { Spacing = 6, Margin = new Thickness(28, 0, 0, 0) };
        var wanderText = new TextBlock { Text = $"{S.Wander}%", Width = 50 };
        var wander = new Slider { Minimum = 0, Maximum = 100, Value = S.Wander, Width = 220 };
        wander.ValueChanged += (_, _) => { Change(() => S.Wander = (int)wander.Value); wanderText.Text = $"{S.Wander}%"; };
        var amount = Ui.Row(Ui.Hint("How much the way wanders"), wander, wanderText);
        amount.Margin = new Thickness(28, 0, 0, 0);
        void Way(string text, MouseRecording value)
        {
            var r = new RadioButton { Content = text, GroupName = "mouse", IsChecked = S.Mouse == value };
            r.IsCheckedChanged += (_, _) => { if (r.IsChecked == true) { Change(() => S.Mouse = value); amount.IsVisible = value == MouseRecording.Paths; } };
            ways.Children.Add(r);
        }
        Way("Clicks only: the mouse jumps from click to click", MouseRecording.Clicks);
        Way("Every movement", MouseRecording.Movement);
        Way("Clicks, with a random way of the mouse between them", MouseRecording.Paths);
        ways.Children.Add(amount);
        amount.IsVisible = S.Mouse == MouseRecording.Paths;
        ways.IsEnabled = S.RecordMouse;
        return Ui.Column(
            Check("Record the keyboard", S.RecordKeyboard, v => S.RecordKeyboard = v),
            Check("Record the mouse", S.RecordMouse, v => { S.RecordMouse = v; ways.IsEnabled = v; }), ways,
            Check("Record the pauses", S.RecordPauses, v => S.RecordPauses = v),
            Ui.Hint("A recording also holds everything you type, passwords too. It is saved as plain text on this computer."));
    }

    Control Shortcuts()
    {
        var problem = Ui.Hint("");
        Control Picker(string label, List<string> now, Action<List<string>> set)
        {
            var p = new ShortcutPicker(now, keys =>
            {
                List<string>[] others = [.. new[] { S.RecordKeys, S.PlayKeys, S.StopAllKeys }.Where(k => k != now)];
                problem.Text = keys.Count == 0 ? "" : HotKeys.Parse(keys) == null ? "A shortcut needs one key, and Ctrl, Shift, Alt or Win can be with it."
                    : others.Any(o => o.SequenceEqual(keys)) ? "Another action has this shortcut already."
                    : keys.All(k => k is "F7" or "F8") ? "VoiceMacro uses F7 and SoundMacro F8." : "";
                Change(() => set(now = keys));
            });
            _pickers.Add(p);
            return Ui.Field(label, p);
        }
        return Ui.Column(
            Picker("Record, and stop recording", S.RecordKeys, k => S.RecordKeys = k),
            Picker("Play, and stop playing", S.PlayKeys, k =>
            {
                S.PlayKeys = k;
                if (!S.BlockKeyboard && !S.BlockMouse) return;
                // The new one has not been tested.
                S.BlockKeyboard = S.BlockMouse = false;
                (_keyboard.IsChecked, _mouse.IsChecked) = (false, false);
                _note.Text = "Blocking was turned off, because the shortcut changed.";
            }),
            Picker("Stop all macros", S.StopAllKeys, k => S.StopAllKeys = k),
            problem,
            Ui.Hint("Record and Play work while a macro is open here, also inside another program. Stop all macros works always. The other program does not get the key then."));
    }

    protected override void OnKey(KeyEventArgs e, bool down)
    {
        foreach (var p in _pickers) p.OnKey(e, down);
    }
}
