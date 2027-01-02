using Avalonia;
using Avalonia.Automation;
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
    protected Button? CancelButton { get; }
    /// <summary>The row of buttons at the bottom.</summary>
    protected StackPanel Ends { get; }
    static int _open;
    /// <summary>True while a window asks the person something.</summary>
    public static bool AnyOpen => _open > 0;

    protected Dialog(string title, bool cancel = true, string ok = "OK")
    {
        Title = title;
        (CanResize, ShowInTaskbar, SizeToContent, WindowStartupLocation) = (false, false, SizeToContent.WidthAndHeight, WindowStartupLocation.CenterOwner);
        OkButton = new Button { Content = ok, IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        OkButton.Classes.Add("accent");
        OkButton.Click += (_, _) => { if (Accept()) Close(true); };
        var ends = Ends = Ui.Row(OkButton);
        if (cancel)
        {
            var no = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
            no.Click += (_, _) => Close(false);
            ends.Children.Add(CancelButton = no);
        }
        ends.HorizontalAlignment = HorizontalAlignment.Right;
        ends.Margin = new Thickness(0, 18, 0, 0);
        DockPanel.SetDock(ends, Dock.Bottom);
        Content = new TextZoom(new DockPanel { Margin = new Thickness(20), Children = { ends, _body } });
        Motion.FadeIn(this);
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
        _open++;
        try { return await ShowDialog<bool?>(owner) == true; }
        finally { _open--; }
    }
}

/// <summary>The settings of DeviceMacro: what is printed on the keyboard.</summary>
public sealed class LayoutWindow : Dialog
{
    /// <param name="keyboard">The layout is only for the keyboard with a picture.</param>
    public LayoutWindow(AppModel model, bool keyboard = true) : base("DeviceMacro settings", false, "Close")
    {
        var box = Ui.Choice(KeyLabels.Layouts, model.Config.KeyboardNow, model.SetLayout);
        box.Width = 300;
        var hint = Ui.Hint("The keyboard picture and the names of keys in macros follow this. American keyboards have a flat Enter, and the others a tall one.");
        (hint.MaxWidth, hint.HorizontalAlignment) = (380, HorizontalAlignment.Left);
        var glow = new CheckBox { Content = "Glow behind the page in the color of the device's lights", IsChecked = !model.Config.PlainDevices };
        glow.IsCheckedChanged += (_, _) =>
        {
            model.Config.PlainDevices = glow.IsChecked != true;
            model.Touch();
        };
        CheckBox Check(string text, string tip, bool on, Action<bool> change)
        {
            var box = new CheckBox { Content = text, IsChecked = on };
            ToolTip.SetTip(box, tip);
            box.IsCheckedChanged += (_, _) =>
            {
                change(box.IsChecked == true);
                model.Touch();
            };
            return box;
        }
        var body = Ui.Column(ShortcutRow.StopAll(model), glow,
            Check("Show the lights faintly in the picture also in the Macro section", "The colors of the lights show around the keys and behind the mouse while you choose what the buttons do", model.Config.LightsInPictures, on => model.Config.LightsInPictures = on),
            Check("Tell at the edge of the screen when the profile or DPI changes", "A small bubble for a moment, while another program is in front. A game that has the whole screen for itself covers it.", !model.Config.NoChangeNotices, on => model.Config.NoChangeNotices = !on),
            Check("Tell when a new device is plugged in", "Says if DeviceMacro can use it", !model.Config.NoNewDeviceNotices, on => model.Config.NoNewDeviceNotices = !on));
        if (keyboard) body.Children.InsertRange(0, [Ui.Field("Keyboard layout", box), hint]);
        SetBody(body);
    }
}

/// <summary>What a person is told before a button is changed that the computer is hard to use without. Buttons with an equal one are asked about together.</summary>
public sealed record ChangeWarning(string Title, string Text)
{
    /// <summary>After a yes, the same warning stays away for this long.</summary>
    public static readonly TimeSpan Rest = TimeSpan.FromMinutes(10);

    public static readonly ChangeWarning LeftButton = new("The left button will stop clicking",
        "The left button will only do what you choose here. You can't click, select or drag anything with it, in DeviceMacro, Windows or other programs, until you change it back.\n\n"
        + "To change it back without a left click, right-click the left button in the mouse picture and press Delete. Another mouse or a touchpad works too.");
}

/// <summary>Asks before a button with a <see cref="ChangeWarning"/> is changed.</summary>
public sealed class ChangeWarningWindow : Dialog
{
    public ChangeWarningWindow(ChangeWarning warning) : base("Are you sure?", ok: "I know what I'm doing")
    {
        // Enter must not say yes to this.
        OkButton.IsDefault = false;
        TextBlock Line(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 440 };
        var title = Line($"⚠ Warning: {MacroText.Lower(warning.Title)}");
        (title.FontSize, title.FontWeight, title.Foreground) = (17, FontWeight.Bold, Ui.Warning);
        SetBody(Ui.Column(title, Line(warning.Text), Ui.Hint($"This is not asked again for {ChangeWarning.Rest.TotalMinutes:0} minutes after you accept it.")));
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

/// <summary>A question of a macro. It comes over other programs in the middle of the screen, and ends by itself when the macro stops or its time runs out.</summary>
public abstract class QuestionWindow(string ok) : Dialog("DeviceMacro", ok: ok)
{
    protected bool Accepted { get; private set; }

    /// <param name="tallest">How much room a long question may take.</param>
    /// <param name="body">What is below the question.</param>
    protected void Show(string question, double tallest, params Control[] body)
    {
        (Topmost, ShowInTaskbar, WindowStartupLocation) = (true, true, WindowStartupLocation.CenterScreen);
        var text = new SelectableTextBlock { Text = question, TextWrapping = TextWrapping.Wrap, MinWidth = 260, MaxWidth = 560, FontSize = 15 };
        // A long question must leave the buttons on the screen.
        SetBody(Ui.Column([new ScrollViewer { Content = text, MaxHeight = tallest, IsVisible = question.Length > 0 }, .. body]));
    }

    protected override bool Accept() => Accepted = true;

    /// <summary>The macro does not wait for the answer any more.</summary>
    protected virtual void GiveUp() => Close();

    protected async Task Wait(CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        var closed = new TaskCompletionSource();
        Closed += (_, _) => closed.TrySetResult();
        using var stops = stop.Register(() => Avalonia.Threading.Dispatcher.UIThread.Post(GiveUp));
        Show();
        Activate();
        // Another program is in front, and Windows would leave the keyboard to it.
        if (TryGetPlatformHandle() is { HandleDescriptor: "HWND", Handle: var own }) _ = Task.Run(() => Windows.GiveFront(own), CancellationToken.None);
        await closed.Task;
        // What was answered just before the time ran out counts.
        if (!Accepted) stop.ThrowIfCancellationRequested();
    }
}

/// <summary>What the steps "Ask for a text", "Ask Yes or No" and "Ask Yes or No by voice" show.</summary>
public sealed class AskWindow : QuestionWindow
{
    readonly TextBox? _answer;

    /// <param name="first">The answer that is in the field at first. Null asks for a Yes or a No.</param>
    /// <param name="listening">Done when the answer can be said too. Null when it can't.</param>
    AskWindow(string question, string? first, Task? listening = null) : base(first == null ? "Yes" : "OK")
    {
        if (first == null) CancelButton!.Content = "No";
        List<Control> body = [];
        if (first != null)
        {
            _answer = Ui.Input(first, "", _ => { });
            (_answer.Width, _answer.HorizontalAlignment) = (420, HorizontalAlignment.Left);
            Avalonia.Automation.AutomationProperties.SetName(_answer, "Answer");
            body.Add(_answer);
        }
        if (listening != null)
        {
            var hint = Ui.Hint("Getting ready to listen…");
            body.Add(hint);
            listening.ContinueWith(_ => Avalonia.Threading.Dispatcher.UIThread.Post(() => hint.Text = "🎤 Listening. Say your answer, or press a button."), TaskContinuationOptions.OnlyOnRanToCompletion);
        }
        Show(question, 480, [.. body]);
        Opened += (_, _) =>
        {
            if (_answer == null) OkButton.Focus();
            _answer?.Focus();
            _answer?.SelectAll();
        };
    }

    /// <summary>The text that the person wrote, or null when they gave up.</summary>
    public static async Task<string?> Text(string question, string first, CancellationToken stop)
    {
        var w = new AskWindow(question, first);
        await w.Wait(stop);
        return w.Accepted ? w._answer!.Text ?? "" : null;
    }

    public static async Task<bool> YesNo(string question, CancellationToken stop, Task? listening = null)
    {
        var w = new AskWindow(question, null, listening);
        await w.Wait(stop);
        return w.Accepted;
    }

    /// <summary>What the macro types next goes to the same program as before.</summary>
    public static async Task<T> ForMacro<T>(Func<Task<T>> question)
    {
        nint before = Windows.Front();
        try { return await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(question); }
        finally
        {
            await Task.Run(() => Windows.GiveFront(before), CancellationToken.None);
            // The question must be gone from the screen before the next step reads it.
            await Task.Delay(ScreenPick.Settle, CancellationToken.None);
        }
    }
}

/// <summary>The settings of the Macro Recorder. Changes are kept as they are made.</summary>
public sealed class RecorderSettingsWindow : Dialog
{
    readonly AppModel _model;
    readonly List<ShortcutPicker> _pickers = [];
    readonly TextBlock _note = Ui.Hint("");
    CheckBox _keyboard = new(), _mouse = new();
    readonly Dictionary<HotKeys.Use, ShortcutPicker> _uses = [];

    RecorderSettings S => _model.Config.Recorder;

    public RecorderSettingsWindow(AppModel model) : base("Macro Recorder settings", false, "Close")
    {
        _model = model;
        var tabs = new TabControl
        {
            Width = 560, Height = 610, Padding = new Thickness(0, 14, 0, 0),
            Items = { Tab("Playback", Playback()), Tab("Record", Recording()), Tab("Shortcuts", ShortcutPickers()), Tab("Look", Look()), Tab("Variables", Kept()) }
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

        _keyboard = Block("Block the keyboard while playing", false, S.BlockKeyboard, v => S.BlockKeyboard = v);
        _mouse = Block("Block the mouse while playing", true, S.BlockMouse, v => S.BlockMouse = v);
        var onLock = Ui.Choice<LockAction>([("Keep playing", LockAction.KeepPlaying), ("Pause the macro", LockAction.Pause), ("Stop the macro", LockAction.Stop)], S.OnLock, v => Change(() => S.OnLock = v));
        AutomationProperties.SetName(onLock, "When the computer is locked");
        ToolTip.SetTip(onLock, "A paused macro waits after unlocking until you press Resume.");
        return Ui.Column(
            Ui.Row(new TextBlock { Text = "Repeat" }, Ui.Number(S.Repeat, 0, 1_000_000, 1, v => Change(() => S.Repeat = v)), Ui.Hint("times (0 = until stopped)")),
            Ui.Field("Speed", Ui.Row(new TextBlock { Text = "−" }, speed, new TextBlock { Text = "+" }, reset, speedText)),
            _keyboard, _mouse, _note,
            Check("Pause while you move the mouse", S.PauseOnMouse, v => S.PauseOnMouse = v),
            Check("Put the mouse back where it was afterwards", S.RestoreMouse, v => S.RestoreMouse = v),
            Ui.Row(new TextBlock { Text = "When the computer is locked (Win + L)" }, onLock),
            Check("Keep the window in sight while playing", S.KeepWindow, v => S.KeepWindow = v),
            Ui.Hint("When off, the window is minimized while a macro that uses the mouse or looks at the screen plays. When on, such a macro clicks and sees through the window."),
            Check("Mouse Path Overlay: show the macro's mouse movements on the screen", S.ShowMousePath, v => S.ShowMousePath = v),
            Ui.Hint("These are for Play in the Macro Recorder. A device's button follows the choice made for it where its macro is chosen."));
    }

    Control Look()
    {
        var rows = Ui.Choice<RowSize>([("By the size of the macro", RowSize.Auto), ("Large", RowSize.Large), ("Medium", RowSize.Medium), ("Small", RowSize.Small)], S.Rows, v => Change(() => S.Rows = v));
        AutomationProperties.SetName(rows, "Size of the steps");
        return Ui.Column(
            Ui.Row(new TextBlock { Text = "Size of the steps in the list" }, rows),
            Ui.Hint("By the size of the macro: the lines get smaller by themselves when the steps do not fit in the window."),
            Check("Show only the pictures of the step menus", S.SmallMenus, v => S.SmallMenus = v));
    }

    /// <summary>The variables that are kept after the app closes.</summary>
    Control Kept()
    {
        var list = new StackPanel { Spacing = 6 };
        void Show()
        {
            list.Children.Clear();
            var all = _model.Variables.Remembered();
            if (all.Count == 0) list.Children.Add(new TextBlock { Text = "No variable is kept yet." });
            foreach (var (name, value) in all)
            {
                var forget = Ui.Button("Forget", () => { _model.Variables.Remember(name, false); Show(); }, "The value is not kept any more after DeviceMacro closes");
                AutomationProperties.SetName(forget, $"Forget {name}");
                var box = new TextBox { Text = value, AcceptsReturn = value.Contains('\n'), MaxHeight = 90 };
                AutomationProperties.SetName(box, name);
                box.TextChanged += (_, _) => { if (box.Text is { } t && t.Length <= MacroVariables.MostLetters) _model.Variables.Set(name, t); };
                var row = new Grid { ColumnDefinitions = new("150,*,Auto"), ColumnSpacing = 8 };
                row.Children.AddRange([new TextBlock { Text = name, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }, box, forget]);
                Grid.SetColumn(box, 1);
                Grid.SetColumn(forget, 2);
                list.Children.Add(row);
            }
        }
        Show();
        return Ui.Column(list, Ui.Hint("These variables keep their values when DeviceMacro closes. A macro asks for it in the step Create variable. They are saved as plain text on this computer."));
    }

    /// <summary>Blocking is only allowed after the shortcut that stops it has been seen to work.</summary>
    CheckBox Block(string text, bool mouse, bool now, Action<bool> set)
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
            if (!await new BlockWindow(_model, mouse).Open(c)) return;
            Change(() => set(true));
            foreach (var (use, p) in _uses) p.Show(Shortcuts.Keys(_model.Config, use));
            _note.Text = $"{MacroText.Keys(S.BlockStopKeys())} stops the macro.";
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
        var window = Check("Count the spots from the corner of the window in front", S.RecordInWindow, v => S.RecordInWindow = v);
        ToolTip.SetTip(window, "The macro then works also when the window has been moved. Recorded movements stay where they were on the screen.");
        var pictures = Check("Smart recording: take a small picture at each click", S.RecordPictures, v => S.RecordPictures = v);
        var smart = Ui.Hint("The macro then finds the button by its picture also when it has moved. The pictures are saved in the macro on this computer.");
        smart.Margin = new Thickness(28, 0, 0, 0);
        var more = Ui.Column(window, pictures, smart);
        more.Margin = new Thickness(0, 8, 0, 0);
        ways.Children.Add(more);
        ways.IsEnabled = S.RecordMouse;
        return Ui.Column(
            Check("Record the keyboard", S.RecordKeyboard, v => S.RecordKeyboard = v),
            Check("Record the mouse", S.RecordMouse, v => { S.RecordMouse = v; ways.IsEnabled = v; }), ways,
            Check("Record the pauses", S.RecordPauses, v => S.RecordPauses = v),
            Ui.Hint("A recording also holds everything you type, passwords too. It is saved as plain text on this computer."));
    }

    Control ShortcutPickers()
    {
        var note = Ui.Hint("");
        // Making room for one can change another, and what is blocked.
        void ShowAll()
        {
            foreach (var (use, p) in _uses) p.Show(Shortcuts.Keys(_model.Config, use));
            (_keyboard.IsChecked, _mouse.IsChecked) = (S.BlockKeyboard, S.BlockMouse);
        }
        Control Picker(HotKeys.Use use)
        {
            Action? room = null;
            var p = new ShortcutPicker(Shortcuts.Keys(_model.Config, use), keys =>
            {
                bool blocks = S.BlockKeyboard || S.BlockMouse;
                Change(() =>
                {
                    room?.Invoke();
                    Shortcuts.Set(_model.Config, use, keys);
                });
                note.Text = Shortcuts.Shape(keys);
                if (blocks && !S.BlockKeyboard && !S.BlockMouse) note.Text = _note.Text = "Blocking was turned off, because the shortcut that stops the macro changed.";
                ShowAll();
            }, async keys => (room = await Shortcuts.MakeRoom(_model.Config, this, keys, Shortcuts.Keys(_model.Config, use))) != null);
            ToolTip.SetTip(p, Shortcuts.About(use));
            _pickers.Add(p);
            _uses[use] = p;
            return Ui.Field(Shortcuts.NameOf(use), p);
        }
        return Ui.Column([note, .. Shortcuts.OfRecorder.Append(HotKeys.Use.StopAll).Select(Picker),
            Ui.Hint("These work while a macro is open here, also inside another program, and only for what was started in the Macro Recorder. Stop all macros works always and stops everything. The other program does not get the key then.")]);
    }

    protected override void OnKey(KeyEventArgs e, bool down)
    {
        foreach (var p in _pickers) p.OnKey(e, down);
    }
}
