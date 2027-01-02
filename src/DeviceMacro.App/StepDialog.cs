using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DeviceMacro.Core;
using MouseButton = DeviceMacro.Core.MouseButton;

namespace DeviceMacro.App;

/// <param name="Names">All branches of the macro that a step is in, the first list too.</param>
/// <param name="Here">The one that the step is in.</param>
/// <param name="Free">A name for a new one.</param>
public sealed record MacroBranches(IReadOnlyList<string> Names, string Here, string Free);

/// <summary>The settings window of one step. It works on a copy, which counts only after OK.</summary>
public sealed partial class StepDialog : Dialog
{
    readonly AppModel _model;
    readonly List<Action> _onCapture = [];
    ShortcutPicker? _shortcut;
    Action<string>? _keyWanted;
    readonly TextBlock _result = Ui.Hint("");
    /// <summary>Ends a download when the window closes. The next use begins it again.</summary>
    readonly CancellationTokenSource _closed = new();

    /// <summary>The step with its new settings.</summary>
    public MacroStep Step { get; private set; }

    /// <summary>The labels of the macro that the step is in.</summary>
    readonly IReadOnlyList<string> _labels;
    readonly MacroBranches _branches;
    /// <summary>The variables of all macros, those of this macro first.</summary>
    readonly IReadOnlyList<VariableSource> _variables;
    /// <summary>The steps of all macros, those of this macro first.</summary>
    readonly IReadOnlyList<MacroStep> _steps;
    /// <summary>False when a button does the step without a macro.</summary>
    readonly bool _inMacro;
    /// <summary>The step is not in the macro yet, so it can still become an IF, which brings its END IF along.</summary>
    readonly bool _isNew;

    public StepDialog(AppModel model, MacroStep step, string title, IReadOnlyList<string>? labels = null, IEnumerable<MacroStep>? steps = null, bool isNew = false, MacroBranches? branches = null) : base(title)
    {
        (_model, _labels, _inMacro, _isNew) = (model, labels ?? [], labels != null, isNew);
        _branches = branches ?? new([], Macro.MainBranch, "Branch 1");
        _steps = [.. steps ?? [], .. model.Config.Macros.SelectMany(m => m.AllSteps)];
        _variables = VariableSource.All(steps ?? [], model.Config.Macros);
        Step = step.Copy();
        var aside = model.Recorder.StepAside();
        IDisposable? capture = null;
        void Captured() { foreach (var a in _onCapture.ToArray()) a(); }
        model.Recorder.CapturePressed += Captured;
        Opened += (_, _) =>
        {
            // The title, the buttons and the edges take the rest.
            if (Screens.ScreenFromWindow(this) is { } screen) _scroll.MaxHeight = Math.Max(300, screen.WorkingArea.Height / screen.Scaling - 200);
        };
        Opened += (_, _) => { if (_onCapture.Count > 0) capture = model.Recorder.UseCaptureKey(); };
        Closed += (_, _) =>
        {
            model.Recorder.CapturePressed -= Captured;
            capture?.Dispose();
            aside.Dispose();
            _command?.Cancel();
            _closed.Cancel();
        };
        Draw();
    }

    void Draw()
    {
        _onCapture.Clear();
        _shortcut = null;
        // The same text goes to the new settings, and the old ones still hold it.
        (_result.Parent as Panel)?.Children.Remove(_result);
        var body = Ui.Column(Step.IsCondition ? [TrueOrFalse(Step, Step.Kind switch
        {
            StepKind.IfPing => "IF True plays the steps inside when the server answers, IF False when it does not. Put ELSE between them to have steps for both.",
            StepKind.IfDns => "IF True plays the steps inside when DNS gives an IP address for the name, IF False when it does not. Put ELSE between them to have steps for both.",
            StepKind.IfAsk or StepKind.IfVoice => "IF True plays the steps inside when the answer is Yes, IF False when it is No. Put ELSE between them to have steps for both.",
            _ => null
        }), .. Parts(Step)] : Parts(Step));
        if (WayPicker() is { } picker) body.Children.Insert(0, picker);
        body.Spacing = 14;
        body.MinWidth = 420;
        // Room for the bar, which is in the margin of the window.
        body.Margin = new Thickness(0, 0, 16, 0);
        // Trying the step is always in sight, with what it told.
        Control? test = body.Children.LastOrDefault() is { Tag: TestRow } last ? last : null;
        if (test != null) body.Children.Remove(test);
        _scroll.Content = body;
        var all = new DockPanel();
        if (test != null)
        {
            DockPanel.SetDock(test, Dock.Bottom);
            test.Margin = new Thickness(0, 14, 0, 0);
            all.Children.Add(test);
        }
        // The old one still holds it.
        (_scroll.Parent as Panel)?.Children.Remove(_scroll);
        all.Children.Add(_scroll);
        SetBody(all);
    }

    /// <summary>Long settings are scrolled when the screen is too low for them. The same one is kept, so that a change does not go back to the top.</summary>
    readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Margin = new Thickness(0, 0, -16, 0), MaxHeight = 900 };

    /// <summary>Called again from the settings of another step kind, such as press or hold.</summary>
    void Redraw(Action change)
    {
        change();
        Draw();
    }

    Control[] Parts(MacroStep s) => s.Kind switch
    {
        StepKind.KeyPress or StepKind.KeyDown or StepKind.KeyUp => [KeyChoice(s), How(s, "Press", StepKind.KeyPress, StepKind.KeyDown, StepKind.KeyUp), Modifiers(s)],
        StepKind.GamepadPress or StepKind.GamepadDown or StepKind.GamepadUp =>
        [
            Field("Button", Ui.Choice(Controllers.Names.Select(n => (n.Name, n.Button)), s.Gamepad ?? GamepadButton.Cross, v => s.Gamepad = v)),
            How(s, "Press", StepKind.GamepadPress, StepKind.GamepadDown, StepKind.GamepadUp), ControllerHint()
        ],
        StepKind.GamepadStick => StickParts(s),
        StepKind.Shortcut => [Ui.Hint("Press the keys of the shortcut together, or add them one by one."), _shortcut = new ShortcutPicker(s.Shortcut, v => s.Shortcut = v)],
        StepKind.Office when OfficeCatalog.Find(s.Target) is { } app => Office(s, app),
        StepKind.Click or StepKind.MouseDown or StepKind.MouseUp =>
        [
            Frame("Click",
            [
                Field("Button", Pick<MouseButton>([.. Enum.GetValues<MouseButton>().Select(b => (b.ToString(), b))], s.Button ?? MouseButton.Left, v => s.Button = v)),
                How(s, "Click", StepKind.Click, StepKind.MouseDown, StepKind.MouseUp),
                .. s.Kind == StepKind.Click ? [Check("Double click, for example to open a program", s.Count == 2, v => s.Count = v == true ? 2 : null)] : Array.Empty<Control>(),
                Modifiers(s)
            ]),
            Frame("Place", MoveFirst(s)), .. ClickPicture(s)
        ],
        StepKind.MouseMove => [Frame("Place", Spot(s)), Frame("Movement", Wander(s))],
        StepKind.MouseDpi => [Ui.Row(Num(s, StepNumbers.Count, s.Count ?? 800, MouseSettings.LeastDpi, MouseSettings.MostDpi, 50, v => s.Count = v), Ui.Hint("DPI")),
            Hint(_model.MouseConnected ? "The speed lasts until something else changes it." : "No supported mouse is connected now. The macro stops at this step when there is none.")],
        StepKind.Scroll => Wheel(s),
        StepKind.Wait => [Time(s, s.Ms ?? 0, v => s.Ms = v), RandomWait(s)],
        StepKind.WaitWindow => [Frame("What to wait for", [Field("Wait until", Ui.Choice<bool>([("The window appears", false), ("The window is gone", true)], s.Not == true, v => Redraw(() => (s.Not, s.Variable) = (v ? true : null, v ? null : s.Variable)))), .. Window(s)]),
            // What has gone has nothing to save.
            .. s.Not == true ? Array.Empty<Control>() : [Frame("When the window appears", SavesWindow(s))], Limit(s, "If it does not happen")],
        StepKind.WaitProcess => [Frame("What to wait for", Appears(s, "The program is running", "The program has closed"), Program(s)), Limit(s, "If it does not happen")],
        StepKind.WaitInput => [Frame("What to wait for", InputChoice(s)), .. s.Key == null && s.Button == null ? [Frame("When something is pressed", Saves(s, null, ("", "what was pressed, such as F5, A or Left mouse button")))] : Array.Empty<Control>(), Limit(s, "If it does not happen")],
        StepKind.WaitScreen => [Frame("Wait for a change in", [.. AreaChoice(s, false, "Wait for a change in"), Hint("Choose a small area, because clocks and animations are changes as well. The windows of DeviceMacro don't count.")]),
            Frame("How big a change", ColorThreshold(s),
                Ui.Row(new TextBlock { Text = "At least" }, Num(s, StepNumbers.Count, s.Count ?? 0, 0, 100, 1, v => s.Count = v > 0 ? v : null), Ui.Hint("% of it must change (0 = any change is enough)")),
                Hint("The screen is compared with how it is when the macro comes to this step. If the step before this one clicks or presses keys, what that changes counts too.")),
            Limit(s, "If it does not happen"), Test("Test for 10 s", WatchNow)],
        StepKind.WaitClipboard => [Hint("The macro goes on when something is copied after it comes to this step. It can be anything, also the same text again. If the step before this one presses keys or clicks, such as Ctrl + C, what that copies counts too."),
            Limit(s, "If it does not happen"), Test("Test for 10 s", WatchNow)],
        StepKind.WaitFile => WaitFileParts(s),
        StepKind.WaitTime => WaitTimeParts(s),
        StepKind.Launch => [Frame("What to open", Field("Program or file", Path(s.Target, v => s.Target = v, "Choose what to open")), Field("Parameters (optional)", Fillable(Box(s.Arguments, "", v => s.Arguments = v)))),
            Frame("How it is opened", Check("Run as administrator", s.AsAdmin, v => s.AsAdmin = v), Check("Wait until it is open", s.Finish, v => s.Finish = v)), Test("Test", OpenNow)],
        StepKind.PowerShell => PowerShell(s),
        StepKind.Url => [Field("Web address", Fillable(Box(s.Target, "Such as youtube.com", v => s.Target = v)))],
        StepKind.IfPing => [Field("Server", Fillable(Box(s.Target, "Such as google.com or 192.168.1.1", v => s.Target = v))),
            AnswerTime(s), Frame("When the server answers", Saves(s, "It stays as it was when the server does not answer.", ("", "how long the answer took, in milliseconds"))),
            Hint("Some servers never answer a ping, although they work. Try yours with Test."), Test("Test", () => AskNow("Pinging…", async (d, stop) => await d.ServerAnswers(Now(s).Copy(), stop) is { } ms ? $"The server answers in {ms} ms." : "The server does not answer."))],
        StepKind.IfDns => [Frame("What to ask", Field("Name", Fillable(Box(s.Target, "Such as google.com", v => s.Target = v))), AnswerTime(s),
                Hint("The DNS server of your network is asked every time, not the memory of Windows.")),
            Frame("When there is an address", SavedTo(s, "Save the IP address to a variable", "dns_ip")),
            Test("Test", () => AskNow("Asking…", async (d, stop) => await d.AddressFromDns(Now(s).Copy(), stop) is { } ip ? $"DNS gave {ip}." : "DNS gave no IP address."))],
        StepKind.Wifi or StepKind.Bluetooth or StepKind.IfWifi or StepKind.IfBluetooth or StepKind.ConnectWifi or StepKind.ConnectBluetooth => WirelessParts(s),
        StepKind.ReadSignal or StepKind.WaitSignal or StepKind.IfSignal => SignalParts(s),
        StepKind.ScanWifi or StepKind.ScanBluetooth or StepKind.IfNearWifi or StepKind.IfNearBluetooth => NearbyParts(s),
        StepKind.WakeComputer => WakeParts(s),
        StepKind.CopyFile or StepKind.MoveFile => [FileWork(s), Field("File", Path(s.Target, v => s.Target = v, "Choose a file")), Field("To this folder or file name", Path(s.To, v => s.To = v, "Choose a folder", true)),
            Check("Wait until it is done", s.Finish, v => s.Finish = v), Hint("A file with the same name there is replaced.")],
        StepKind.DeleteFile => [FileWork(s), Field("File", Path(s.Target, v => s.Target = v, "Choose a file")), Hint("It goes to the Recycle Bin.")],
        StepKind.IfFile => [Field("File or folder", Path(s.Target, v => s.Target = v, "Choose a file")), Test("Test", () => Say(MacroFiles.Exists(Now(s).Target), "It exists.", "It does not exist."))],
        StepKind.Focus or StepKind.CloseWindow => [Kinds(s, ("Activate", StepKind.Focus), ("Close", StepKind.CloseWindow)), .. Window(s)],
        StepKind.PlaceWindow => [Frame("Window", Window(s)), Frame("Place and size", PlaceAndSize(s)), Test("Test", () => PlaceNow(s))],
        StepKind.ChangeWindow => ChangeWindow(s),
        StepKind.IfWindow => [WindowIs(s), .. Window(s), Frame("When the window is open", SavesWindow(s)), Test("Test", () => Ask(d => Now(s) is var now && d.IsWindowOpen(now.Target ?? "", now.Title ?? ""), "The window is open.", "No such window is open."))],
        StepKind.IfWindowActive => [WindowIs(s), .. Window(s), Frame("When the window is active", SavesWindow(s))],
        StepKind.ChangeProfile or StepKind.IfProfile => ProfileParts(s),
        StepKind.IfDevice => DeviceParts(s),
        StepKind.IfProgram => [Program(s), Hint("A program counts also when it has no window, such as one that runs in the background."),
            Test("Test", () => AskNow("Looking…", (d, stop) => Task.Run(() => d.ProgramRuns(Now(s)) ? "The program is running." : "The program is not running.", stop)))],
        StepKind.IfBattery or StepKind.IfCharging => BatteryParts(s),
        StepKind.SaveLoad or StepKind.IfLoad => LoadParts(s),
        StepKind.IfNetwork => [Field("Connection", Ui.Choice(MacroText.Networks.Where(n => !_inMacro || n.Value != NetworkKind.WiFi || s.Network == NetworkKind.WiFi).Select(n => (n.Choice, n.Value)), s.Network ?? NetworkKind.Internet, v => Redraw(() => s.Network = v))),
            Hint(s.Network is null or NetworkKind.Internet ? "This is what Windows tells on the taskbar, and it can be a moment late. The choice Ping server tests the connection itself."
                : "A network counts also when the internet does not work in it."),
            Test("Test", () => AskNow("Looking…", (d, stop) => Task.Run(() => d.IsOnline(s.Network ?? NetworkKind.Internet) ? "It is connected." : "It is not connected.", stop)))],
        StepKind.IfTime => IfTimeParts(s),
        StepKind.ReadZone => ReadZoneParts(s),
        StepKind.IfIdle => [Field("The keyboard and mouse have not been used for at least", Time(s, s.Ms ?? 0, v => s.Ms = v)),
            Saves(s, "It is saved every time, whether the IF is so or not.", ("", "how many seconds the keyboard and mouse have not been used")),
            Hint("What macros press and move does not count. Game controllers, and device buttons that only start macros, don't count as use."), Test("Test for 5 s", IdleNow)],
        StepKind.SetClipboard => [Field("Text", Fillable(Lines(s.Text, v => s.Text = v)))],
        StepKind.IfClipboard =>
        [
            Ui.Choice<TextTest>([("The clipboard equals", TextTest.Equals), ("The clipboard contains", TextTest.Contains), ("The clipboard is empty", TextTest.Empty)], s.Test ?? TextTest.Equals, v => Redraw(() => s.Test = v)),
            .. s.Test == TextTest.Empty ? Array.Empty<Control>() : [Fillable(Lines(s.Text, v => s.Text = v))],
            Test("Test", () => Ask(d => d.ClipboardMatches(Now(s)), "Yes, that is so now.", "No, that is not so now."))
        ],
        StepKind.Text => [Field("Text", Fillable(Lines(s.Text, v => s.Text = v))), Ui.Row(new TextBlock { Text = "Speed" }, Num(s, StepNumbers.Ms, s.Ms ?? 0, 0, 5000, 10, v => s.Ms = v), Ui.Hint("ms per letter (0 = fastest)")),
            // Up to version 0.11 there was no choice, and typing was always finished first.
            Check("Wait until all is typed", s.Finish ?? true, v => s.Finish = v == true), Hint("The text is saved as plain text, so don't put passwords here. Type a hidden text is for them.")],
        StepKind.TypeDate => [DateFormat(s)],
        StepKind.FindPixel => [Frame("Color", ColorChoice(s, false), ColorThreshold(s)), Frame("Where to search", AreaChoice(s, false)),
            Found(s, "pixel"), Limit(s, "If it is not found"), Test("Test", FindNow)],
        StepKind.WaitPixel => [Frame("What to wait for", Appears(s, "The pixel has the color", "The pixel has another color"), ColorChoice(s, true), ColorThreshold(s)), Frame("Place of the pixel", Coordinates(s)),
            ToPixel(s), Limit(s, "If it does not happen"),
            Test("Test", () => Behind(d => d.PixelMatches(Now(s)), "The pixel has the color.", "The pixel has another color."))],
        StepKind.IfPixel => [Frame("Color", ColorChoice(s, true), ColorThreshold(s)), Frame("Place of the pixel", Coordinates(s)), ToPixel(s),
            Test("Test", () => Behind(d => d.PixelMatches(Now(s)), "The pixel has the color.", "The pixel has another color."))],
        StepKind.WaitImage => WaitImageParts(s),
        StepKind.FindImage => [Frame("Image", [ImageChoice(s), ColorThreshold(s), .. Sizes(s)]), Frame("Where to search", AreaChoice(s, false)), Found(s, "image"), Limit(s, "If it is not found"), Test("Test", FindNow)],
        StepKind.Screenshot => ScreenshotParts(s),
        StepKind.IfImage => [Frame("Image", [ImageChoice(s), ColorThreshold(s), .. Sizes(s)]), Frame("Where to search", AreaChoice(s, true)), Found(s, "image"), Test("Test", FindNow)],
        StepKind.FindText => [Frame("Texts to look for", TextChoice(s)), Frame("Where to search", AreaChoice(s, false)), ToText(s), Limit(s, "If it is not found"), Test("Test", FindTextNow)],
        StepKind.ScanCode => ScanParts(s),
        StepKind.ReadText => ReadParts(s),
        StepKind.ReadCode => [.. AreaToRead(s, "Read the code of", "code"), Frame("Save", SaveChoice(s, "Save the content to", "code_text")), Test("Test", ReadCodeNow)],
        StepKind.FindObject => FindObjectParts(s),
        StepKind.ScanObjects => ScanObjectParts(s),
        StepKind.IfCode => IfCodeParts(s),
        StepKind.IfObject => FindObjectParts(s),
        StepKind.WaitObject => WaitObjectParts(s),
        StepKind.IfText => [Frame("Texts to look for", TextChoice(s)), Frame("Where to search", AreaChoice(s, false)), ToText(s), Test("Test", FindTextNow)],
        StepKind.Repeat when s.Each == true => EachLineParts(s),
        StepKind.Repeat when s.If != null => RepeatIf(s, s.If),
        StepKind.Repeat => [Ui.Row(new TextBlock { Text = "Repeat" }, Num(s, StepNumbers.Count, s.Count ?? 0, 0, 1_000_000, 1, v => s.Count = v), Ui.Hint("times (0 = until stopped)")), Hint("Everything between REPEAT and END REPEAT is repeated.")],
        StepKind.Label => [Field("Name of the label", Box(s.Label, "", v => s.Label = v)), Hint("A place in the macro that \"Go to label\" jumps to. It does nothing by itself.")],
        StepKind.GoToLabel => [Field("Go to", LabelChoice(s)), Hint("The macro goes on from the label, which can be above or below this step.")],
        StepKind.RunMacro => [MacroChoice(s), Hint("The next step waits until that macro has ended.")],
        StepKind.StartMacro => [MacroChoice(s), Hint("This macro goes on at once, and the other one plays once at the same time. It goes on also when this macro ends or is stopped. If it still plays from the last time, it is not started again.")],
        StepKind.StopOtherMacro => [MacroChoice(s), Hint("It is stopped whatever started it. Nothing happens when it does not play.")],
        StepKind.Fork => ForkParts(s),
        StepKind.WaitBranch => [Frame("What to wait for", BranchChoice(s, "Wait for the end of"), Hint("A branch that has not been started counts as ended.")), Limit(s, "If it does not happen")],
        StepKind.StopBranch => [BranchChoice(s, "Stop"), Hint("Its keys are let go, and the other branches go on. The step Stop this macro ends all of them.")],
        StepKind.CatchFailure => [Frame("When a later step fails", Field("Go to", LabelChoice(s)), SavedTo(s, "Save why it failed to a variable", "failure")),
            Hint("Without this, a step that fails stops the macro. This is for the steps after it in the same branch, and for one failure. To catch the next one too, let the macro come to this step again.")],
        StepKind.WriteLog => [Field("Text", Fillable(Lines(s.Text, v => s.Text = v))), Hint("The line gets the time in front. The log is in the settings of the home page, on the Log tab.")],
        StepKind.CreateVariable => [Field("Name of the variable", Box(s.Variable, "Such as count", v => s.Variable = MacroVariables.Clean(v), 220)), Field("Value at the start (optional)", Fillable(Lines(s.Text, v => s.Text = v))),
            Check("Keep the value also after DeviceMacro closes, such as a counter", s.Remember, v => Redraw(() => s.Remember = v)),
            .. s.Remember == true ? new Control[] { Hint("The value at the start is used only the first time. The kept values are in Settings > Variables.") } : [Check("Keep the value if the variable already exists", s.Keep, v => s.Keep = v)],
            Hint("In the texts of other steps, write the name in braces, such as {count}, and the macro puts the value there. All macros share the variables.")],
        StepKind.SetVariable => [VariableChoice(s), Field("New value", Pick<bool>([("Text", false), ("What is on the clipboard", true)], s.FromClipboard == true, v => Redraw(() => s.FromClipboard = v ? true : null))),
            .. s.FromClipboard == true ? Array.Empty<Control>() : [Fillable(Lines(s.Text, v => s.Text = v))], CreateVariableToo(s)],
        StepKind.IfVariable =>
        [
            VariableChoice(s, mayBeNew: false),
            Ui.Choice<TextTest>([("equals", TextTest.Equals), ("contains", TextTest.Contains), ("is empty or does not exist", TextTest.Empty), ("is more than", TextTest.More), ("is less than", TextTest.Less), ("is at least", TextTest.AtLeast), ("is at most", TextTest.AtMost)], s.Test ?? TextTest.Equals, v => Redraw(() => s.Test = v)),
            .. s.Test switch
            {
                TextTest.Empty => Array.Empty<Control>(),
                null or TextTest.Equals or TextTest.Contains => [Fillable(Lines(s.Text, v => s.Text = v))],
                _ => [Field("Number", Fillable(Box(s.Text, "Such as 10", v => s.Text = v, 220)))]
            },
            Test("Test", () => Say(_model.Variables.Matches(Now(s)), "Yes, that is so now.", "No, that is not so now."))
        ],
        StepKind.Calculate => CalculateParts(s),
        StepKind.SaveVariable => [VariableChoice(s, mayBeNew: false),
            Frame("Save", [Field("Save to", Pick<bool>([("File", false), ("Clipboard", true)], s.To == null, v => Redraw(() => s.To = v ? null : s.To ?? ""))),
            .. s.To == null ? Array.Empty<Control>() : FileSettings(s)])],
        StepKind.DataList => DataListParts(s),
        StepKind.Message => [Field("Message", Fillable(Lines(s.Text, v => s.Text = v))), Hint("The macro goes on when the message is closed.")],
        StepKind.Ask =>
        [
            Frame("Question", Fillable(Lines(s.Text, v => s.Text = v)), Field("Answer that is in the field at first (optional)", Fillable(Box(s.Arguments, "", v => s.Arguments = v)))),
            Frame("Answer", VariableChoice(s, "Save the answer to the variable"),
                Hint("The macro waits until you write an answer and press OK. In the steps after it, write the name of the variable in braces, such as {answer}, or choose it with Insert a variable. IF variable compares it.")),
            Limit(s, "If you don't answer", "When you press Cancel or the time runs out", Hint("Then the variable stays as it was.")),
            Test("Test", () => AskNow("Asking…", async (d, stop) => Now(s) is var now && await d.AskText(now.Text ?? "", now.Arguments ?? "", stop) is { } answer ? $"The answer was \"{answer}\"." : "No answer was given."))
        ],
        StepKind.Choose => ChooseParts(s),
        StepKind.WheelMenu => [Hint("A circle of eight macros opens at the mouse. A click plays one, and Esc closes it. The macro goes on at once."), Ui.Button("Choose its macros", () => _ = new WheelSettingsWindow(_model).Open(this))],
        StepKind.Notify =>
        [
            Field("Title (optional)", Fillable(Box(s.Title, "", v => s.Title = v))), Field("Text", Fillable(Lines(s.Text, v => s.Text = v))),
            Check("Without a sound", s.Silent, v => s.Silent = v),
            Hint("The macro goes on at once. The notification comes to the corner of the screen and then waits in the notification center of Windows. Windows leaves out the end of a long text, and while Do not disturb is on, the notification goes straight to the notification center."),
            Test("Test", () => AskNow("Showing…", (d, _) => Task.FromResult(Now(s) is var now && d.Notify(now.Title ?? "", now.Text ?? "", now.Silent == true) is { } why ? why : "Windows has the notification. If you don't see it, look in the notification center.")))
        ],
        StepKind.IfAsk =>
        [
            Field("Question", Fillable(Lines(s.Text, v => s.Text = v))), Hint("The question has the buttons Yes and No. Closing it is the same as No."),
            Limit(s, "If you don't answer"),
            Test("Test", () => AskNow("Asking…", async (d, stop) => await d.AskYesNo(Now(s).Text ?? "", stop) ? "The answer was Yes." : "The answer was No."))
        ],
        StepKind.WaitVoice => WaitVoiceParts(s),
        StepKind.Dictate => DictateParts(s),
        StepKind.IfVoice => IfVoiceParts(s),
        StepKind.WaitSound => [Frame("What to wait for", new SoundStepPanel(_model, s)), Frame("When a sound is heard", SavedTo(s, "Save its name to a variable", "sound", "Gets the name that the heard sound has in the list. IF variable can compare it, to do different things for different sounds.")), Limit(s, "If it does not happen")],
        StepKind.Speak =>
        [
            Field("Text", Fillable(Lines(s.Text, v => s.Text = v))), Frame("Voice", VoiceAndOutput(s)),
            Check("Wait until all is said", s.Finish, v => s.Finish = v),
            Test("Test", () => AskNow("Speaking…", async (_, stop) => { await _model.SayText(Now(s), stop); return ""; }))
        ],
        StepKind.Group => [Field("Name of the group", Box(s.Text, "Such as Log in", v => s.Text = v)), Field("Color", new ColorDots(s.Color ?? FolderLooks.Colors[0].Hex, v => s.Color = v)),
            Hint("A group only keeps steps together. The arrow on its line closes it, and then all its steps move, are copied and are turned off as one.")],
        StepKind.Comment => [Field("Comment", Lines(s.Text, v => s.Text = v)), Hint("A note for yourself. It does nothing when the macro plays.")],
        StepKind.Power => [.. _inMacro ? Array.Empty<Control>() : [Ui.Choice<PowerAction>([("Lock the computer", PowerAction.Lock), ("Sleep", PowerAction.Sleep), ("Restart", PowerAction.Restart), ("Shut down", PowerAction.ShutDown), ("Log out", PowerAction.LogOut)], s.Power ?? PowerAction.Lock, v => s.Power = v)],
            Hint("Shutting down and restarting begin after 10 seconds, the others at once.")],
        StepKind.Print =>
        [
            Field("File", Path(s.Target, v => s.Target = v, "Choose what to print")), PrinterChoice(s),
            Hint("PDF files, pictures and text files are printed by DeviceMacro. Other files, such as Word documents, are printed by their own program, if it can do it."),
            Test("Print now", () => PrintNow((d, stop) => d.Print(MacroFiles.ToPrint(Now(Step).Target), Now(Step).Printer, stop)))
        ],
        StepKind.PrintWindow =>
        [
            PrinterChoice(s),
            Hint("Prints what shows in the active window on one page, like a picture of it. What must be scrolled to is left out. For a whole web page or document, use the program's own printing, such as with a Ctrl + P shortcut."),
            Test("Print now", () => PrintNow(async (d, stop) => await d.Print(await ScreenPick.Behind(this, () => Task.Run(d.LookAtFront)), "DeviceMacro page", Now(Step).Printer, stop)))
        ],
        StepKind.VirtualDesktop => VirtualDesktop(s),
        StepKind.Wallpaper => Wallpaper(s),
        StepKind.ScreenKeyboard => [TurnTo(s, ("On", "Off")),
            Hint("This is the On-Screen Keyboard of Windows, the same that Win + Ctrl + O opens and closes."),
            Test("Try it now", () => AskNow("Changing…", async (d, stop) => { await d.ScreenKeyboard(s.Turn ?? Turn.Toggle, stop); return "Done."; }))],
        StepKind.KeyLight => KeyLight(s),
        StepKind.PadShow => LightShow(s),
        StepKind.StickMouse => [TurnTo(s, ("On", "Off")), Hint("One stick of a game controller moves the mouse pointer and the other scrolls. Which one does what, and how fast, is chosen on the page of the controller.")],
        StepKind.Sound => [Field("Sound file", Path(s.Target, v => s.Target = v, "Choose a sound", types: new FilePickerFileType("Sounds") { Patterns = ["*.wav", "*.mp3", "*.flac", "*.ogg", "*.m4a", "*.wma"] })),
            Ui.Row(new TextBlock { Text = "Volume" }, Num(s, StepNumbers.Volume, s.Volume ?? 100, 0, 100, 5, v => s.Volume = v), Ui.Hint("%")),
            Frame("How it plays", Check("Start over without a pause until it is stopped", s.Loops, v => s.Loops = v), Hint("The same button stops it. So do Stop sounds and Stop macros."),
                Fade("Come to full volume in", s.FadeInMs, v => s.FadeInMs = v), Fade("Go quiet when it is stopped in", s.FadeOutMs, v => s.FadeOutMs = v)),
            Frame("Group", Box(s.Group, "No group", v => s.Group = v.Trim().Length > 0 ? v.Trim() : null, 220), Hint("A sound that starts stops the others of the same group, so that only one of them is heard. Write the same name in each of them, such as Music."))],
        StepKind.Record => RecordParts(s),
        StepKind.RecordScreen => RecordScreenParts(s),
        StepKind.SteamMouse => [TurnTo(s, ("On", "Off")),
            Hint("Without Steam, a Steam Controller moves the pointer, clicks and types. Off stops that while DeviceMacro uses the controller, and its buttons still start macros.")],
        StepKind.SaveLast => [Hint("Saves what was heard just now as a clip, in the folder of ClipMacro's clips. The last 30 seconds are kept in the memory only while that is turned on in ClipMacro: Settings > Audio.")],
        StepKind.PlayClip => [Ui.Row(new TextBlock { Text = "Volume" }, Num(s, StepNumbers.Volume, s.Volume ?? 100, 0, 100, 5, v => s.Volume = v), Ui.Hint("%")),
            Hint("Plays the newest clip that a button or a macro has recorded and saved.")],
        StepKind.AppVolume => AppVolume(s),
        StepKind.PadColor => PadColor(s),
        StepKind.Headset => [Field("Setting", Ui.Choice(MacroText.HeadsetChanges, s.Headset ??= HeadsetChange.Noise, v => Redraw(() => (s.Headset, s.Count) = (v, HeadsetSession.Next)))),
            Field("Change it to", Ui.Choice([("The next one", HeadsetSession.Next), .. MacroText.HeadsetValues(s.Headset.Value)], s.Count ??= HeadsetSession.Next, v => s.Count = v)),
            Hint("The next one goes through all of them in turn, one for each press. The macro stops at this step when the headset is not connected.")],
        StepKind.Obs => ObsParts(s),
        StepKind.Discord when s.Discord == DiscordAction.Leave => [Hint("Leaves the voice call.")],
        StepKind.StopSounds => [Hint("Stops the sounds that macros play.")],
        StepKind.ClearClipboard => [Hint("Empties the clipboard.")],
        StepKind.PadStealth => [Hint("Turns the lights of the Launchpad off while its pads keep working, or turns them on again.")],
        StepKind.DeckStealth => [Hint("Turns the displays of the Stream Deck off while its keys keep working, or turns them on again.")],
        StepKind.Discord => [TurnTo(s, MacroText.DiscordActions.First(a => a.Value == (s.Discord ?? DiscordAction.Microphone)) is var (_, _, on, off) ? (on, off) : default), Hint("Discord must be connected in Settings > Connections on the home page.")],
        StepKind.PadPage => [Field("Page of the Launchpad in this profile", Ui.Choice([("Next page", PadPage.Next), ("Previous page", PadPage.Previous),
            .. _model.PadPages.Select(p => (p.Name, (string?)p.Id))], s.Page ??= _model.PadPages.First().Id, v => s.Page = v))],
        StepKind.DeckPage => [Field("Page of the Stream Deck in this profile", Ui.Choice([("Next page", DeckPage.Next), ("Previous page", DeckPage.Previous),
            .. _model.DeckPages.Select(p => (p.Name, (string?)p.Id))], s.Page ??= _model.DeckPages.First().Id, v => s.Page = v))],
        _ when MoreParts(s) is { } more => more,
        _ => [Ui.Choice(MacroText.MediaActions, s.Media ?? MediaAction.PlayPause, v => s.Media = v)]
    };

    // --- small parts -------------------------------------------------------------------

    static Control Field(string label, Control input) => Ui.Field(label, input);
    static Control Frame(string title, params Control[] parts) => Ui.Frame(title, parts);

    /// <summary>A choice whose own settings show only when it is on, a little to the right under it.</summary>
    static Control Unfold(CheckBox on, params Control[] inside)
    {
        var more = Ui.Column(inside);
        (more.Margin, more.IsVisible) = (new Thickness(28, 0, 0, 0), on.IsChecked == true);
        on.IsCheckedChanged += (_, _) => more.IsVisible = on.IsChecked == true;
        return Ui.Column(on, more);
    }

    /// <summary>A variable that the step does not need. The name shows when it is on, and it is empty when it is not.</summary>
    Control SavedTo(MacroStep s, string text, string usual, string? hint = null)
    {
        var name = Box(s.Variable, $"Such as {usual}", v => s.Variable = MacroVariables.Clean(v), 220);
        Avalonia.Automation.AutomationProperties.SetName(name, "Name of the variable");
        var on = new CheckBox { Content = text, IsChecked = MacroVariables.Clean(s.Variable).Length > 0 };
        string before = MacroVariables.Clean(s.Variable);
        on.IsCheckedChanged += (_, _) =>
        {
            string last = MacroVariables.Clean(s.Variable);
            if (last.Length > 0) before = last;
            name.Text = s.Variable = on.IsChecked != true ? "" : before.Length > 0 ? before : MacroVariables.Free(usual, MacroVariables.Of(_steps));
        };
        var about = Hint(hint ?? $"In the steps after this one, write the name in braces, such as {{{usual}}}, or choose it with Insert a variable. IF variable can compare it.");
        about.Margin = new Thickness(28, 0, 0, 0);
        void Show() => name.IsVisible = about.IsVisible = on.IsChecked == true;
        on.IsCheckedChanged += (_, _) => Show();
        Show();
        return Ui.Column(Ui.Row(on, name), about);
    }

    /// <summary>What the step can save to variables, off until it is chosen. The names come from one, and each tells what it gets.</summary>
    Control Saves(MacroStep s, string? hint, params (string End, string What)[] parts)
    {
        bool on = MacroVariables.Clean(s.Variable).Length > 0;
        var check = Check("Save variable", on, v => Redraw(() =>
        {
            s.Variable = null;
            if (v == true) MacroVariables.GiveNames(s, _steps, true);
        }));
        if (!on) return check;
        var names = Hint("");
        void Show() => names.Text = MacroVariables.Clean(s.Variable) is { Length: > 0 } name ? string.Join("\n", parts.Select(p => $"{{{name}{p.End}}}: {p.What}")) : "Write a name for the variable.";
        var box = Box(s.Variable, "", v => { s.Variable = MacroVariables.Clean(v); Show(); }, 220);
        Avalonia.Automation.AutomationProperties.SetName(box, "Name of the variable");
        Show();
        return Ui.Column(check, Inside("Save variable", [Field("Name", box), names, .. hint == null ? Array.Empty<Control>() : [Hint(hint)]]));
    }

    Control SavesWindow(MacroStep s) => Saves(s, "The place of a minimized window is not known, and then it stays as it was.",
        ("_title", "the title of the window"), ("_left", "its left edge"), ("_top", "its top edge"), ("_width", "its width"), ("_height", "its height"));

    static TextBlock Hint(string text)
    {
        var h = Ui.Hint(text);
        (h.MaxWidth, h.HorizontalAlignment) = (460, HorizontalAlignment.Left);
        return h;
    }

    static TextBox Box(string? now, string watermark, Action<string> set, double width = 420)
    {
        var t = Ui.Input(now ?? "", watermark, set);
        (t.Width, t.HorizontalAlignment) = (width, HorizontalAlignment.Left);
        return t;
    }

    static TextBox Lines(string? now, Action<string> set)
    {
        var t = Box(now, "", set, 460);
        (t.AcceptsReturn, t.TextWrapping, t.MinHeight, t.MaxHeight, t.VerticalContentAlignment) = (true, TextWrapping.Wrap, 90, 260, VerticalAlignment.Top);
        return t;
    }

    static CheckBox Check(string text, bool? now, Action<bool?> set)
    {
        var c = new CheckBox { Content = text, IsChecked = now == true };
        c.IsCheckedChanged += (_, _) => set(c.IsChecked == true ? true : null);
        return c;
    }

    /// <summary>Whether the steps inside the IF are played when it is so, or when it is not. The first choice of every IF.</summary>
    static Control TrueOrFalse(MacroStep s, string? hint = null) => Ui.Column(Pick<bool>([("IF True", false), ("IF False", true)], s.Not == true, v => s.Not = v ? true : null),
        Hint(hint ?? "IF True plays the steps inside when this is so, IF False when it is not."));

    /// <summary>The conditions of a REPEAT IF that were set before another one was chosen, so that going back brings the settings back.</summary>
    readonly Dictionary<StepKind, MacroStep> _conditions = [];

    /// <summary>The rounds, then the menu of the IFs, and below it the settings of the chosen one.</summary>
    Control[] RepeatIf(MacroStep s, MacroStep condition)
    {
        // Open and active are one choice of the menu.
        static StepKind Menu(StepKind k) => k == StepKind.IfWindowActive ? StepKind.IfWindow : k;
        var menu = Ui.Choice(StepCatalog.Conditions.Select(c => (c.Name, c.Make().Kind)), Menu(condition.Kind), v => Redraw(() =>
        {
            _conditions[Menu(s.If!.Kind)] = s.If;
            _spotVariables = _areaVariables = null;
            s.If = _conditions.GetValueOrDefault(v) ?? StepCatalog.Conditions.First(c => c.Make().Kind == v).Make();
            MacroVariables.GiveNames(s.If, _steps);
            _result.Text = "";
        }));
        if (s.Until == true) return
        [
            Frame("Repeating", Field("Repeat until", menu),
                Ui.Row(new TextBlock { Text = "At most" }, Num(s, StepNumbers.Count, s.Count ?? 0, 0, 1_000_000, 1, v => s.Count = v), Ui.Hint("times (0 = no limit)"))),
            TrueOrFalse(condition, "IF True repeats until this is so, IF False until it is not. It is checked at END REPEAT after every round, so the steps inside are always played at least once."),
            .. Parts(condition)
        ];
        return
        [
            Frame("Repeating", Ui.Row(new TextBlock { Text = "Repeat" }, Num(s, StepNumbers.Count, s.Count ?? 0, 0, 1_000_000, 1, v => s.Count = v), Ui.Hint(s.IfOnce == true ? "times (0 = until stopped)" : "times at most (0 = no limit)")),
            Field(s.IfOnce == true ? "Only if" : "Only as long as", menu),
            Field("Check the IF", Pick<bool>([("On every repeat", false), ("Only the first time", true)], s.IfOnce == true, v => Redraw(() => s.IfOnce = v ? true : null)))),
            TrueOrFalse(condition, s.IfOnce == true ? "IF True repeats all the times when this is so at the start, IF False when it is not. Otherwise the steps inside are not played."
                : "IF True repeats as long as this is so, IF False as long as it is not. After that the macro goes on from END REPEAT."),
            .. Parts(condition)
        ];
    }

    static Control Appears(MacroStep s, string yes, string no) => Field("Wait until", Ui.Choice<bool>([(yes, false), (no, true)], s.Not == true, v => s.Not = v ? true : null));

    async Task Browse(TextBox into, string title, bool folder, FilePickerFileType? type)
    {
        string? path = null;
        if (folder)
        {
            if (await StorageProvider.OpenFolderPickerAsync(new() { Title = title }) is [var f, ..]) path = f.TryGetLocalPath();
        }
        else if (await StorageProvider.OpenFilePickerAsync(new() { Title = title, FileTypeFilter = type == null ? null : [type] }) is [var f, ..]) path = f.TryGetLocalPath();
        if (path != null) into.Text = path;
    }

    Control Path(string? now, Action<string> set, string title, bool folder = false, FilePickerFileType? types = null, string watermark = "")
    {
        var box = Box(now, watermark, set, 380);
        return Fillable(box, Ui.Button("Browse", () => _ = Browse(box, title, folder, types)));
    }

    /// <summary>One time, as milliseconds and also as hours, minutes, seconds and the rest.</summary>
    Control Time(MacroStep s, int now, Action<int> set, int most = 86_400_000)
    {
        bool busy = false;
        NumberBox total = null!;
        var parts = new NumericUpDown[4];
        int[] units = [3_600_000, 60_000, 1000, 1];
        void Show(int ms)
        {
            busy = true;
            for (int i = 0; i < 4; i++)
            {
                parts[i].Value = ms / units[i];
                ms %= units[i];
            }
            busy = false;
        }
        total = Num(s, StepNumbers.Ms, now, 0, most, 100, v =>
        {
            set(v);
            if (!busy) Show(v);
        });
        var grid = new StackPanel { Spacing = 6 };
        string[] names = ["hours", "minutes", "seconds", "milliseconds"];
        for (int i = 0; i < 4; i++)
        {
            parts[i] = Ui.Number(0, 0, i switch { 0 => 24, 3 => 999, _ => 59 }, 1, _ =>
            {
                if (busy) return;
                busy = true;
                total.Value = Math.Min(most, parts.Select((p, j) => (int)(p.Value ?? 0) * units[j]).Sum());
                busy = false;
            });
            grid.Children.Add(Ui.Row(parts[i], Ui.Hint(names[i])));
        }
        Show(now);
        var below = new Border { Padding = new Thickness(108, 0, 0, 0), Child = grid, IsVisible = !total.Calculates };
        total.ModeChanged += () => below.IsVisible = !total.Calculates;
        return Ui.Column(Ui.Row(new TextBlock { Text = "Milliseconds", Width = 100 }, total), below);
    }

    Control RandomWait(MacroStep s)
    {
        var fields = Ui.Row(Ui.Hint("from"), Num(s, StepNumbers.RandomMinMs, s.RandomMinMs ?? 0, 0, 86_400_000, 100, v => s.RandomMinMs = v > 0 ? v : null),
            Ui.Hint("to"), Num(s, StepNumbers.RandomMs, s.RandomMs ?? 0, 0, 86_400_000, 100, v => s.RandomMs = v > 0 ? v : null), Ui.Hint("ms"));
        fields.IsVisible = s.RandomMs > 0;
        var on = new CheckBox { Content = "Add a random time", IsChecked = s.RandomMs > 0 };
        on.IsCheckedChanged += (_, _) =>
        {
            fields.IsVisible = on.IsChecked == true;
            if (on.IsChecked != true) (s.RandomMinMs, s.RandomMs) = (null, null);
            else ((NumberBox)fields.Children[3]).Value = s.RandomMs = 500;
        };
        return Ui.Column(on, fields);
    }

    /// <summary>How long to try, and what happens after that. What happens shows only when there is a limit.</summary>
    /// <param name="title">What went wrong then, such as "If it is not found".</param>
    /// <param name="always">When the same can happen without a limit too, such as by pressing Cancel: when it does.</param>
    Control Limit(MacroStep s, string title, string? always = null, params Control[] more)
    {
        var then = Ui.Column([Otherwise(s, always ?? "When the time runs out", TimeBranch), .. more]);
        return Frame(title, [TimeLimit(s, always == null ? then : null), .. always == null ? Array.Empty<Control>() : [then]]);
    }

    /// <summary>What the limit is at first when one is put on.</summary>
    const int UsualLimit = 10_000;

    /// <param name="then">What shows only when there is a limit.</param>
    Control TimeLimit(MacroStep s, Control? then = null)
    {
        bool Limited() => s.TimeoutMs > 0 || StepNumbers.Any(s, StepNumbers.TimeoutMs);
        int before = s.TimeoutMs is > 0 and var now ? now : UsualLimit;
        var box = Num(s, StepNumbers.TimeoutMs, s.TimeoutMs ?? 0, 0, 86_400_000, 1000, v => s.TimeoutMs = v);
        var unit = Ui.Hint("ms");
        var on = new CheckBox { Content = "Time limit", IsChecked = Limited() };
        void Show() => box.IsVisible = unit.IsVisible = on.IsChecked == true;
        // What does not show must not ask for a label, or keep a branch from starting with the macro.
        (string? Label, string? Branch) kept = default;
        void Drop()
        {
            if (then == null) return;
            kept = (s.Label, s.LateBranch);
            (s.Label, s.LateBranch) = (null, null);
        }
        if (!Limited()) Drop();
        on.IsCheckedChanged += (_, _) =>
        {
            if (on.IsChecked != true) Drop();
            else if (then != null) (s.Label, s.LateBranch) = kept;
            if (s.TimeoutMs is > 0 and var last) before = last;
            box.Value = s.TimeoutMs = on.IsChecked == true ? before : 0;
            if (then != null) then.IsVisible = on.IsChecked == true;
            Show();
        };
        Show();
        if (then == null) return Ui.Row(on, box, unit);
        then.IsVisible = Limited();
        return Ui.Column(Ui.Row(on, box, unit), then);
    }

    /// <summary>What the macro does when the step did not work out: it stops, goes on or goes to a label.</summary>
    /// <param name="branch">The name of a new branch that is started then.</param>
    Control Otherwise(MacroStep s, string when, string? branch = null)
    {
        var where = new ContentControl();
        void ShowLabels() => where.Content = s.Label != null ? LabelChoice(s) : null;
        // A question with Yes and No goes on with a No, and that is the usual way.
        bool question = s.Kind is StepKind.IfAsk or StepKind.IfVoice;
        // With a branch of its own only this list ends.
        string stop = s.LateBranch != null ? $"stop {_branches.Here}" : "stop the macro";
        (string, AfterTime)[] ways = question ? [("the answer is No", AfterTime.GoOn), (stop, AfterTime.Stop)] : [(stop, AfterTime.Stop), ("go on with the next step", AfterTime.GoOn)];
        var then = Ui.Choice([.. ways, ("go to label", AfterTime.Label)],
            s.Label != null ? AfterTime.Label : (question ? s.GoOn != false : s.GoOn == true) ? AfterTime.GoOn : AfterTime.Stop, v =>
            {
                s.GoOn = question ? v == AfterTime.Stop ? false : null : v == AfterTime.GoOn ? true : null;
                s.Label = v == AfterTime.Label ? "" : null;
                ShowLabels();
            });
        ShowLabels();
        var row = Ui.Row(new TextBlock { Text = when }, then, where);
        return _inMacro ? Ui.Column(row, LateBranch(s, branch)) : row;
    }

    /// <summary>What a new branch for a time that ran out is called at first.</summary>
    const string TimeBranch = "Time out";

    /// <summary>The branch that is started when the step did not work out, beside what this list does then. The editor makes it when its name is a new one.</summary>
    Control LateBranch(MacroStep s, string? usual)
    {
        List<string> others = [.. _branches.Names.Where(n => !MacroBlocks.SameLabel(n, _branches.Here) && !MacroBlocks.SameLabel(n, Macro.MainBranch))];
        string made = usual == null || _branches.Names.Any(n => MacroBlocks.SameLabel(n, usual)) ? _branches.Free : usual;
        // The branch that was made for this before is offered first. Any other one can be meant to start with the macro.
        string first = others.FirstOrDefault(n => usual != null && MacroBlocks.SameLabel(n, usual)) ?? made;
        var on = new CheckBox { Content = "Start a branch then", IsChecked = s.LateBranch != null };
        on.IsCheckedChanged += (_, _) => Redraw(() =>
        {
            s.LateBranch = on.IsChecked == true ? first : null;
        });
        if (s.LateBranch == null) return on;
        string? old = others.FirstOrDefault(n => MacroBlocks.SameLabel(n, s.LateBranch));
        var choice = Ui.Choice<string?>([.. others.Select(n => (n, (string?)n)), ("New branch", null)], old, v => Redraw(() => s.LateBranch = v ?? made));
        Avalonia.Automation.AutomationProperties.SetName(choice, "Branch to start");
        var row = Ui.Row(on, choice);
        if (old == null) row.Children.Add(Box(s.LateBranch, made, v => s.LateBranch = v.Trim().Length > 0 ? v.Trim() : made, 180));
        return Ui.Column(row, Hint($"The branch is a list of its own beside this one, and it no longer starts with the macro. With \"stop {_branches.Here}\" only this list ends, and the branch goes on."));
    }

    enum AfterTime { Stop, GoOn, Label }

    /// <summary>The labels of this macro. The first one is chosen until the person picks another.</summary>
    Control LabelChoice(MacroStep s)
    {
        if (string.IsNullOrWhiteSpace(s.Label))
        {
            if (_labels.Count == 0) return Hint("This macro has no labels yet. Add one from Macro > Label, and choose it here after that.");
            s.Label = _labels[0];
        }
        string now = _labels.FirstOrDefault(l => MacroBlocks.SameLabel(l, s.Label)) ?? s.Label.Trim();
        var all = _labels.Select(l => (l, l));
        // One that has been deleted stays in sight.
        if (!_labels.Contains(now)) all = all.Prepend(($"{now} (not in this macro)", now));
        var choice = Ui.Choice(all, now, v => s.Label = v);
        Avalonia.Automation.AutomationProperties.SetName(choice, "Label");
        return choice;
    }

    /// <summary>A choice that can come from a variable too. Buttons have no steps before them that could make one.</summary>
    /// <param name="like">The start of the name that fits best, when the variable is chosen for the first time.</param>
    /// <param name="hint">What the variable must have in it.</param>
    Control ByVariable(MacroStep s, string what, string like, string hint, Func<Control> byHand)
    {
        string? now = StepWords.Of(s, what);
        if (!_inMacro && now == null) return byHand();
        var way = Pick<bool>([("Manual", false), ("Variable", true)], now != null, v => Redraw(() =>
            StepWords.Set(s, what, !v ? null : (_variables.FirstOrDefault(x => x.Name.StartsWith(like, StringComparison.OrdinalIgnoreCase)) ?? (_variables.Count > 0 ? _variables[0] : null)) is { } first ? $"{{{first.Name}}}" : "")));
        if (now == null) return Ui.Column(way, byHand());
        if (_variables.Count == 0 && now.Length == 0) return Ui.Column(way, Hint("There are no variables yet. Add a step that makes one, such as Variables > Create or set a variable, and choose it here after that."));
        List<(string, string)> all = [.. _variables.Select(v => (v.ToString(), $"{{{v.Name}}}"))];
        // A variable whose step has been deleted stays in sight.
        if (all.Select(a => a.Item2).FirstOrDefault(a => string.Equals(a, now, StringComparison.OrdinalIgnoreCase)) is { } known) now = known;
        else all.Add((now.Length > 0 ? now : "(none chosen)", now));
        var list = Ui.Choice(all, now, v => StepWords.Set(s, what, v));
        list.MaxWidth = 440;
        Avalonia.Automation.AutomationProperties.SetName(list, "Variable");
        return Ui.Column(way, list, Hint(hint));
    }

    Control MacroChoice(MacroStep s) => Field("Macro", ByVariable(s, StepWords.Macro, "macro", "It must have the name of the macro, as it is in the folders.", () => Ui.Choice(_model.Config.Macros.OrderBy(m => m.Name).Select(m => (m.Name, (string?)m.Id)), s.MacroId, v => s.MacroId = v)));

    // --- branches ----------------------------------------------------------------------

    /// <summary>The editor makes the branch when its name is a new one.</summary>
    Control[] ForkParts(MacroStep s)
    {
        List<string> others = [.. _branches.Names.Where(n => !MacroBlocks.SameLabel(n, _branches.Here) && !MacroBlocks.SameLabel(n, Macro.MainBranch))];
        if (string.IsNullOrWhiteSpace(s.Branch)) s.Branch = others.FirstOrDefault() ?? _branches.Free;
        string? old = others.FirstOrDefault(n => MacroBlocks.SameLabel(n, s.Branch));
        var choice = Ui.Choice<string?>([.. others.Select(n => (n, (string?)n)), ("New branch", null)], old, v => Redraw(() => s.Branch = v ?? _branches.Free));
        Avalonia.Automation.AutomationProperties.SetName(choice, "Branch");
        return
        [
            Field("Start the branch", choice), .. old == null ? [Field("Name of the new branch", Box(s.Branch, _branches.Free, v => s.Branch = v.Trim().Length > 0 ? v.Trim() : _branches.Free, 220))] : Array.Empty<Control>(),
            Hint("The steps of the branch play at the same time as the steps after this one. The branch is a list of its own beside this one. If it still goes on from the last time, it is not started again.")
        ];
    }

    Control BranchChoice(MacroStep s, string what)
    {
        List<(string, string?)> all = [.. _branches.Names.Where(n => !MacroBlocks.SameLabel(n, _branches.Here)).Select(n => (n, (string?)n))];
        if (s.Kind == StepKind.StopBranch) all.Insert(0, ("This branch", null));
        else if (all.Count == 0) return Hint("This macro has no other branches yet. Add one with Add branch above the steps or with the step Start branch, and choose it here after that.");
        else if (string.IsNullOrWhiteSpace(s.Branch)) s.Branch = all[0].Item2;
        string? now = all.FirstOrDefault(b => b.Item2 != null && MacroBlocks.SameLabel(b.Item2, s.Branch)).Item2 ?? s.Branch;
        if (now != null && all.All(b => b.Item2 != now)) all.Add(($"{now} (not in this macro)", now));
        var choice = Ui.Choice<string?>(all, now, v => s.Branch = v);
        Avalonia.Automation.AutomationProperties.SetName(choice, "Branch");
        return Field(what, choice);
    }

    // --- keys and mouse ----------------------------------------------------------------

    Control KeyChoice(MacroStep s)
    {
        (string Name, IReadOnlyList<string> Keys)[] groups = [("Letters", MacroText.Letters()), ("Numbers", MacroText.Numbers()), .. MacroText.SpecialKeys()];
        int group = Math.Max(0, Array.FindIndex(groups, g => g.Keys.Contains(s.Key)));
        var keys = Ui.Choice(groups[group].Keys.Select(k => (KeyLabels.InMacro(k), k)), s.Key ?? "", v => s.Key = v);
        var kind = Ui.Choice(groups.Select((g, i) => (g.Name, i)), group, v => Redraw(() => s.Key = groups[v].Keys[0]));
        var capture = new Button { Content = "Capture" };
        ToolTip.SetTip(capture, "Then press the key");
        capture.Click += (_, _) =>
        {
            capture.Content = "Press the key now";
            _keyWanted = k => Redraw(() => s.Key = k);
        };
        return Field("Key", ByVariable(s, StepWords.Key, "pressed", "It must have the name of a key, such as F5, A or Enter. Wait for a key or mouse button saves what was pressed like that.", () => Ui.Row(kind, keys, capture)));
    }

    protected override void OnKey(KeyEventArgs e, bool down)
    {
        _shortcut?.OnKey(e, down);
        if (_keyWanted != null)
        {
            e.Handled = true;
            string id = MacroEditor.KeyId(e.PhysicalKey);
            if (!down || InputKeys.Find(id) == null) return;
            var wanted = _keyWanted;
            _keyWanted = null;
            wanted(id);
            return;
        }
        // While another window is in front, the key comes through Windows instead.
        if (down && e.Key == Key.F2 && !e.Handled && _onCapture.Count > 0 && !OperatingSystem.IsWindows())
        {
            foreach (var a in _onCapture.ToArray()) a();
            e.Handled = true;
        }
    }

    static Control Modifiers(MacroStep s)
    {
        var row = Ui.Row(Ui.Hint("Together with"));
        foreach (var (name, key) in new[] { ("Ctrl", "ControlLeft"), ("Alt", "AltLeft"), ("Shift", "ShiftLeft"), ("Win", "MetaLeft") })
        {
            var c = new CheckBox { Content = name, IsChecked = s.Modifiers?.Contains(key) == true, MinWidth = 60 };
            c.IsCheckedChanged += (_, _) =>
            {
                List<string> now = [.. (s.Modifiers ?? []).Where(k => k != key), .. c.IsChecked == true ? new[] { key } : []];
                s.Modifiers = now.Count > 0 ? now : null;
            };
            row.Children.Add(c);
        }
        return row;
    }

    enum Way { Press, Down, Up, Hold }

    /// <summary>All choices side by side, with the chosen one lit.</summary>
    static Control Pick<T>((string Name, T Value)[] all, T now, Action<T> set)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (name, value) in all)
        {
            var b = new Button { Content = name, MinWidth = 76, HorizontalContentAlignment = HorizontalAlignment.Center };
            b.Classes.Set("accent", Equals(value, now));
            b.Click += (_, _) =>
            {
                foreach (var c in row.Children) c.Classes.Set("accent", c == b);
                set(value);
            };
            row.Children.Add(b);
        }
        return row;
    }

    Control[] Office(MacroStep s, OfficeApp app)
    {
        var keys = new ContentControl();
        void ShowKeys()
        {
            keys.Content = _shortcut = new ShortcutPicker(s.Shortcut, v => { s.Shortcut = v; OkButton.IsEnabled = v.Count > 0; });
            OkButton.IsEnabled = s.Shortcut is { Count: > 0 };
        }
        ShowKeys();
        return
        [
            new OfficePage(app, s, ShowKeys, () => { if (OkButton.IsEnabled) Close(true); }), Field("Keys", keys),
            Check($"Bring {app.Name} to the front first", s.ToFront, v => s.ToFront = v),
            Hint($"{(app.Hint.Length > 0 ? app.Hint + " " : "")}The keys are those of the English {app.Name}. If yours uses other keys for this, change them here.")
        ];
    }

    Control Kinds(MacroStep s, params (string, StepKind)[] all) => Pick(all, s.Kind, k => { if (k != s.Kind) Redraw(() => s.Kind = k); });

    Control WindowIs(MacroStep s) => Field("The window is", Kinds(s, ("Open", StepKind.IfWindow), ("Active, in front", StepKind.IfWindowActive)));

    /// <summary>The ways that were set before another one was chosen, so that going back brings the settings back.</summary>
    readonly Dictionary<StepWay, MacroStep> _ways = [];

    /// <summary>What a step of many ways does, at the top of its window. The settings below it are those of the chosen way.</summary>
    WrapPanel? WayPicker()
    {
        if (!_inMacro || StepCatalog.WaysFor(Step, _isNew) is not { Count: > 0 } ways) return null;
        var join = StepCatalog.JoinedOf(Step)!;
        var now = join.WayOf(Step)!;
        var row = new WrapPanel { MaxWidth = 480, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var way in ways)
        {
            var b = new Button { Content = way.Label, MinWidth = 76, Margin = new Thickness(0, 0, 6, 6), HorizontalContentAlignment = HorizontalAlignment.Center };
            b.Classes.Set("accent", way == now);
            b.Click += (_, _) =>
            {
                if (way == now) return;
                _ways[now] = Step;
                _command?.Cancel();
                (_command, _keyWanted, _result.Text) = (null, null, "");
                if (!_ways.TryGetValue(way, out var next))
                {
                    next = way.Choice.Make();
                    join.Carry?.Invoke(Step.Copy(), next);
                    MacroVariables.GiveNames(next, _steps);
                }
                Redraw(() => Step = next);
            };
            row.Children.Add(b);
        }
        return row;
    }

    Control[] DeviceParts(MacroStep s)
    {
        var devices = _model.ProfileParts.Where(p => p.Part is not (DeviceIds.MacroPad or DeviceIds.Sound or DeviceIds.Voice)).ToList();
        if (s.Part == "" && devices.Count > 0) s.Part = devices[0].Part;
        if (s.Part is { Length: > 0 } own && !devices.Exists(p => p.Part == own)) devices.Add((own, _model.PartName(own)));
        if (devices.Count == 0) return [Hint("No device has been connected yet. Connect one that DeviceMacro supports first.")];
        return [Field("Device", Ui.Choice(devices.Select(p => (p.Name, (string?)p.Part)), s.Part, v => s.Part = v)),
            Hint("The list has the devices that have been connected to DeviceMacro. A wireless device that is off or asleep, or one that is disabled in DeviceMacro, may count as not connected."),
            Test("Test", () => Say(_model.IsConnected(s.Part), "The device is connected.", "The device is not connected."))];
    }

    Control[] BatteryParts(MacroStep s)
    {
        var parts = _model.BatteryParts.ToList();
        // First one that has told its charge, because that is surely wireless.
        if (s.Part == "") s.Part = (parts.Find(p => _model.Batteries.LevelOf(p.Part) != null) is { Part: { } known } ? known : null) ?? (parts.Count > 0 ? parts[0].Part : DeviceIds.Computer);
        if (s.Part is { } own and not DeviceIds.Computer && !parts.Exists(p => p.Part == own)) parts.Add((own, _model.PartName(own)));
        var battery = Field("Battery of", Ui.Choice([.. parts.Select(p => (p.Name, (string?)p.Part)), ("Any device", null), ("The computer", DeviceIds.Computer)], s.Part, v => s.Part = v));
        Control[] level = s.Kind == StepKind.IfCharging ? [] : [Field("The charge", Ui.Row(
            Ui.Choice<TextTest>([("is less than", TextTest.Less), ("is at most", TextTest.AtMost), ("is more than", TextTest.More), ("is at least", TextTest.AtLeast)], s.Test ?? TextTest.Less, v => s.Test = v),
            Num(s, StepNumbers.Count, s.Count ?? Conditions.UsualLow, 0, 100, 5, v => s.Count = v), Ui.Hint("%")))];
        return [battery, .. level,
            Hint(s.Kind == StepKind.IfCharging ? "A full battery counts as charging while it is on the charger." : "Some devices tell their charge only in big steps, such as the Arctis Nova Pro Wireless in steps of 12.5%."),
            Hint("Any device means that one of the connected devices is enough. When the charge is not known, such as when the device is off, this counts as not so."),
            Saves(s, "They are saved every time the charge is known, whether the IF is so or not. With any device, they are of the one that makes the IF so, or else of the first one.", ("_percent", "the charge, such as 45"), ("_charging", "yes or no, whether it is on the charger")),
            Test("Test", () => AskNow("Looking…", (d, _) =>
            {
                var now = Now(s);
                IReadOnlyList<(string Name, BatteryLevel Level)> all = now.Part == DeviceIds.Computer ? d.ComputerBattery() is { } mine ? [("The computer", mine)] : [] : _model.BatteriesOf(now.Part);
                if (all.Count == 0) return Task.FromResult(now.Part == DeviceIds.Computer ? "This computer has no battery." : "The charge is not known now.");
                string told = string.Join(", ", all.Select(b => $"{b.Name}: {b.Level.Percent}%{(b.Level.Charging ? ", on the charger" : "")}"));
                return Task.FromResult($"{told}. {(Conditions.BatteryIs(now, all.Select(b => b.Level)) ? "Yes, that is so now." : "No, that is not so now.")}");
            }))];
    }

    Control[] LoadParts(MacroStep s)
    {
        var what = s.Load ?? Load.Cpu;
        bool warm = what == Load.GpuTemperature;
        var choice = Field("What is measured", Ui.Choice(Enum.GetValues<Load>().Select(l => (l.Title(), l)), what, v => Redraw(() =>
        {
            s.Load = v;
            // A name that came by itself follows what it is for, and one that the person gave stays.
            if (MacroVariables.Clean(s.Variable).TrimEnd([.. "0123456789"]) != what.Variable()) return;
            s.Variable = null;
            MacroVariables.GiveNames(s, _steps, true);
        })));
        Control[] rest = s.Kind == StepKind.SaveLoad
            ? [VariableChoice(s, "Save it to the variable"), Hint($"Only the number is saved, such as 45. In the steps after this one, write the name of the variable in braces, such as {{{what.Variable()}}}, or choose it with Insert a variable.")]
            : [Field(warm ? "The temperature" : "The usage", Ui.Row(
                Ui.Choice<TextTest>([("is more than", TextTest.More), ("is at least", TextTest.AtLeast), ("is less than", TextTest.Less), ("is at most", TextTest.AtMost)], s.Test ?? TextTest.More, v => s.Test = v),
                Num(s, StepNumbers.Count, s.Count ?? Conditions.UsualHigh, 0, warm ? 150 : 100, 5, v => s.Count = v), Ui.Hint(warm ? "°C" : "%"))),
                Saves(s, "It is saved every time it is measured, whether the IF is so or not.", ("", $"the {what.What()}, only the number, such as 45"))];
        string unknown = s.Kind == StepKind.SaveLoad ? "the macro stops at this step" : "this counts as not so";
        return [choice, .. rest,
            Hint(warm ? $"The temperature comes from Windows, as in the Task Manager. With many graphics cards it is that of the warmest one. Some cards don't tell it, and then {unknown}."
                : "The numbers are those of the Task Manager, from the last second. The first time takes about a second, because that is how long the measuring lasts."),
            Test("Test", () => AskNow("Measuring…", async (d, stop) =>
            {
                var now = Now(s).Copy();
                if (await d.Load(what, stop) is not { } value) return $"Windows does not tell the {what.What()} of this computer.";
                string told = $"The {what.What()} is {value}{(warm ? " °C" : "%")} now.";
                return now.Kind == StepKind.SaveLoad ? told : $"{told} {(Conditions.LoadIs(now, value) ? "Yes, that is so now." : "No, that is not so now.")}";
            }))];
    }

    /// <summary>Some mice and controllers move by themselves, and then the computer is never idle.</summary>
    void IdleNow() => AskNow("Don't touch the keyboard or mouse for 5 seconds…", async (d, stop) =>
    {
        await Task.Delay(IdleTestTime, stop);
        return d.IdleTime() >= IdleTestTime * 8 / 10 ? "It works. Nothing was pressed or moved." : "Something was pressed or moved. If it was not you, a device does it by itself.";
    });

    internal static int IdleTestTime { get; set; } = 5000;

    Control[] ProfileParts(MacroStep s)
    {
        bool looks = s.Kind == StepKind.IfProfile;
        var parts = _model.ProfileParts.ToList();
        if (s.Part == "") s.Part = parts[0].Part;
        // A device of another time keeps its place in the list.
        if (s.Part is { } own && !parts.Exists(p => p.Part == own)) parts.Add((own, _model.PartName(own)));
        s.Profile ??= Config.IdOf(_model.Config.Profiles[0]);
        var profile = Field("Profile", ByVariable(s, StepWords.Profile, "profile", "It must have the name of the profile.", () => Ui.Choice(_model.Config.Profiles.Select(p => (p.Name, (string?)Config.IdOf(p))), s.Profile, v => s.Profile = v)));
        if (!looks && s.Part == null) return [profile, Hint("Every device, SoundMacro and VoiceMacro gets this profile, like when you choose it on the home page.")];
        var device = Field("Device", Ui.Choice([.. looks ? [("Everything", null)] : Array.Empty<(string, string?)>(), .. parts.Select(p => (p.Name, (string?)p.Part))], s.Part, v => s.Part = v));
        if (!looks) return [device, profile, Hint("The others keep their profile. It stays until you, a macro or an automatic profile changes it.")];
        return [device, profile, Hint("Everything means that all connected devices, SoundMacro and VoiceMacro have this profile."), Test("Test", () =>
        {
            try { Say(_model.IsActive(s.Part, Now(s).Profile), "The profile is active.", "Another profile is active."); }
            catch (InvalidOperationException e) { _result.Text = e.Message; }
        })];
    }

    Control FileWork(MacroStep s) => Pick([("Copy", StepKind.CopyFile), ("Move", StepKind.MoveFile), ("Delete", StepKind.DeleteFile)], s.Kind, k =>
    {
        if (k != s.Kind) Redraw(() => (s.Kind, s.To, s.Finish) = k == StepKind.DeleteFile ? (k, null, null) : (k, s.To ?? "", s.Kind == StepKind.DeleteFile ? true : s.Finish));
    });

    Control How(MacroStep s, string once, StepKind press, StepKind down, StepKind up)
    {
        var now = s.Kind == press ? Way.Press : s.Kind == up ? Way.Up : s.Ms > 0 ? Way.Hold : Way.Down;
        var row = Ui.Row(Pick<Way>([(once, Way.Press), ("Press down", Way.Down), ("Release up", Way.Up), ("Hold", Way.Hold)], now, v => Redraw(() =>
        {
            s.Kind = v == Way.Press ? press : v == Way.Up ? up : down;
            s.Ms = v == Way.Hold ? 500 : null;
            s.Count = null;
        })));
        if (now == Way.Hold) row.Children.AddRange([Num(s, StepNumbers.Ms, s.Ms ?? 500, 1, 86_400_000, 50, v => s.Ms = v), Ui.Hint("ms")]);
        foreach (var c in row.Children) c.VerticalAlignment = VerticalAlignment.Center;
        return Field("How", row);
    }

    static TextBlock ControllerHint() => Hint("The macro presses a controller that games on this computer see. It needs a driver, which is set up in Settings > Connections on the home page.");

    Control[] StickParts(MacroStep s)
    {
        var stick = Field("Stick", Pick<GamepadStick>([("Left", GamepadStick.Left), ("Right", GamepadStick.Right)], s.Stick ?? GamepadStick.Left, v => s.Stick = v));
        var way = Field("Direction", Ui.Choice(MacroText.StickWays, s.Way ?? StickWay.Up, v => Redraw(() =>
        {
            s.Way = v;
            if (v == StickWay.Center) (s.Count, s.Ms) = (null, null);
        })));
        if (s.Way == StickWay.Center) return [stick, way, ControllerHint()];
        var time = Ui.Row(Pick<bool>([("For a time", true), ("Until another step moves it", false)], s.Ms > 0, v => Redraw(() => s.Ms = v ? 500 : null)));
        if (s.Ms > 0) time.Children.AddRange([Num(s, StepNumbers.Ms, s.Ms.Value, 1, 86_400_000, 50, v => s.Ms = v), Ui.Hint("ms")]);
        foreach (var c in time.Children) c.VerticalAlignment = VerticalAlignment.Center;
        return [stick, way, Ui.Row(new TextBlock { Text = "How far" }, Num(s, StepNumbers.Count, s.Count ?? 100, 1, 100, 5, v => s.Count = v), Ui.Hint("%")), Field("How long", time), ControllerHint()];
    }

    Control[] Wheel(MacroStep s)
    {
        // An older step has its notches in Y, which is now only for the spot.
        s.Count ??= Math.Clamp(s.Notches, -100, 100);
        if (s.X == null) s.Y = null;
        return
        [
            Frame("Scrolling", Field("Direction", Pick<(bool Sideways, bool Positive)>([("Up", (false, true)), ("Down", (false, false)), ("Left", (true, false)), ("Right", (true, true))], (s.Sideways == true, !(s.Count < 0)),
                v => (s.Sideways, s.Count) = (v.Sideways ? true : null, Math.Abs(s.Count ?? 1) * (v.Positive ? 1 : -1)))),
            Ui.Row(Num(s, StepNumbers.Count, Math.Abs(s.Count.Value), 1, 100, 1, v => s.Count = s.Count < 0 ? -v : v), Ui.Hint("notches"))), Frame("Place", MoveFirst(s))
        ];
    }

    Control MoveFirst(MacroStep s)
    {
        var on = new CheckBox { Content = "Move the mouse to a spot first", IsChecked = s.X != null };
        on.IsCheckedChanged += (_, _) => Redraw(() =>
        {
            if (on.IsChecked == true) (s.X, s.Y) = (0, 0);
            else (s.X, s.Y, s.InWindow, s.RandomPixels, s.Wander) = (null, null, null, null, null);
        });
        return s.X == null ? on : Ui.Column(on, Inside("Move the mouse", Spot(s), Wander(s)));
    }

    Control Spot(MacroStep s) => Ui.Column(Coordinates(s),
        Ui.Row(new TextBlock { Text = "Randomize by" }, Num(s, StepNumbers.RandomPixels, s.RandomPixels ?? 0, 0, 1000, 1, v => s.RandomPixels = v > 0 ? v : null), Ui.Hint("px in every direction")));

    Control Coordinates(MacroStep s)
    {
        bool variables = _spotVariables ?? OnlyVariables(s, StepNumbers.X, StepNumbers.Y);
        var way = Pick<bool>([("Manual", false), ("Variable", true)], variables, v => Redraw(() =>
        {
            _spotVariables = v;
            Plain(s, StepNumbers.X, StepNumbers.Y);
            if (v && TogetherInVariables("_x", "_y") is [.., var last]) TakeSpot(s, last);
        }));
        var from = Ui.Row(new TextBlock { Text = "Counted from" }, Ui.Choice<bool>([("the corner of the screen", false), ("the corner of the active window", true)], s.InWindow == true, v => s.InWindow = v ? true : null));
        if (variables)
        {
            (s.X, s.Y) = (s.X ?? 0, s.Y ?? 0);
            return Ui.Column([way, .. FromVariables(s, ["_x", "_y"], "such as Find an object with Save variable", v => TakeSpot(s, v), ("X", StepNumbers.X, s.X.Value), ("Y", StepNumbers.Y, s.Y.Value)),
                from, Hint("X and Y are read from the variables when the macro comes to this step.")]);
        }
        var x = Num(s, StepNumbers.X, s.X ?? 0, -100_000, 100_000, 1, v => s.X = v);
        var y = Num(s, StepNumbers.Y, s.Y ?? 0, -100_000, 100_000, 1, v => s.Y = v);
        void Capture()
        {
            if (_model.Desktop?.MousePosition() is not var (px, py)) return;
            var corner = s.InWindow == true ? Windows.AreaAt(px, py) ?? _model.Desktop.FrontWindow() ?? default : default;
            (x.Value, y.Value) = (px - corner.X, py - corner.Y);
        }
        _onCapture.Add(Capture);
        var read = new Button { Content = "Capture position in 3 s" };
        ToolTip.SetTip(read, "Move the mouse to the right spot and leave it there until the countdown ends");
        read.Click += async (_, _) =>
        {
            read.IsEnabled = false;
            for (int i = 3; i > 0; i--)
            {
                read.Content = $"Capturing in {i}";
                await Task.Delay(1000);
            }
            Capture();
            read.Content = "Capture position in 3 s";
            read.IsEnabled = true;
        };
        return Ui.Column(way, Ui.Row(new TextBlock { Text = "X" }, x, new TextBlock { Text = "Y" }, y),
            Ui.Row(read, Ui.Hint("or press F2 when the mouse is in the right spot")),
            from);
    }

    /// <summary>The same as <see cref="_areaVariables"/> for X and Y, and for the place and size of a window.</summary>
    bool? _spotVariables;

    /// <summary>Whether the numbers come from variables as they are. A calculation is written beside the number.</summary>
    static bool OnlyVariables(MacroStep s, params string[] numbers) => numbers.Select(n => StepNumbers.Of(s, n)).OfType<string>().ToList() is { Count: > 0 } used && used.All(MacroVariables.IsOneVariable);

    /// <summary>What was found was measured from the corner of the screen.</summary>
    static void TakeSpot(MacroStep s, string name)
    {
        StepNumbers.Set(s, StepNumbers.X, $"{{{name}_x}}");
        StepNumbers.Set(s, StepNumbers.Y, $"{{{name}_y}}");
        s.InWindow = null;
    }

    /// <summary>Whether the mouse goes to the pixel, and how.</summary>
    static Control ToPixel(MacroStep s)
    {
        var inside = Inside("Move the mouse", Wander(s));
        inside.IsVisible = s.MoveThere == true;
        return Frame("Mouse", Check("Move the mouse to the pixel", s.MoveThere, v => inside.IsVisible = (s.MoveThere = v) == true), inside);
    }

    static Control Wander(MacroStep s)
    {
        var amount = new Slider { Minimum = 0, Maximum = 100, Value = s.Wander ?? 30, Width = 180, IsVisible = s.Wander != null };
        amount.ValueChanged += (_, _) => { if (s.Wander != null) s.Wander = (int)amount.Value; };
        var on = new CheckBox { Content = "Random way of the mouse instead of a jump", IsChecked = s.Wander != null };
        on.IsCheckedChanged += (_, _) =>
        {
            amount.IsVisible = on.IsChecked == true;
            s.Wander = on.IsChecked == true ? (int)amount.Value : null;
        };
        return Ui.Row(on, amount);
    }

    Control InputChoice(MacroStep s)
    {
        int now = s.Key != null ? 1 : s.Button != null ? 2 : 0;
        var what = Ui.Choice([("Any key or mouse button", 0), ("One key", 1), ("One mouse button", 2)], now, v => Redraw(() =>
        {
            (s.Key, s.Button) = (v == 1 ? "Space" : null, v == 2 ? MouseButton.Left : null);
            // Only then is there something to tell.
            if (v != 0) s.Variable = null;
            if (v != 1) StepWords.Set(s, StepWords.Key, null);
        }));
        var all = Ui.Column(Field("Wait until you press", what));
        if (now == 1) all.Children.Add(KeyChoice(s));
        if (now == 2) all.Children.Add(Ui.Choice<MouseButton>([.. Enum.GetValues<MouseButton>().Select(b => (b.ToString(), b))], s.Button!.Value, v => s.Button = v));
        return all;
    }

    // --- OBS and Discord ---------------------------------------------------------------

    static Control TurnTo(MacroStep s, (string? On, string? Off) names) =>
        Field("Change it to", Pick<Turn>([("The other way", Turn.Toggle), (names.On!, Turn.On), (names.Off!, Turn.Off)], s.Turn ?? Turn.Toggle, v => s.Turn = v == Turn.Toggle ? null : v));

    /// <summary>A name in OBS. It can be written, or chosen from a list when OBS is open.</summary>
    Control ObsName(string label, string? now, Action<string> set, Func<Task<List<string>>> find)
    {
        var box = Box(now, "", set, 300);
        Avalonia.Automation.AutomationProperties.SetName(box, label);
        var choose = new Button { Content = "Choose" };
        choose.Click += async (_, _) =>
        {
            choose.IsEnabled = false;
            _result.Text = "";
            try
            {
                var names = await Task.Run(find);
                var menu = new MenuFlyout();
                foreach (string n in names)
                {
                    var item = new MenuItem { Header = new TextBlock { Text = n } };
                    item.Click += (_, _) => box.Text = n;
                    menu.Items.Add(item);
                }
                if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "OBS has none", IsEnabled = false });
                choose.IsEnabled = true;
                menu.ShowAt(choose);
            }
            catch (Exception e) { _result.Text = e.Message; }
            choose.IsEnabled = true;
        };
        return Field(label, Fillable(box, choose));
    }

    Control[] ObsParts(MacroStep s)
    {
        var (_, action, on, off) = MacroText.ObsActions.First(a => a.Value == (s.Obs ?? ObsAction.Scene));
        (_result.Text, _result.MaxWidth) = ("OBS must be connected in Settings > Connections on the home page.", 460);
        Control[] what = action switch
        {
            ObsAction.Scene => [ObsName("Scene", s.Target, v => s.Target = v, () => _model.Obs.Scenes())],
            ObsAction.Sound => [ObsName("Sound", s.Target, v => s.Target = v, () => _model.Obs.SoundInputs())],
            ObsAction.Source => [ObsName("Scene (empty is the one that is open)", s.Title, v => s.Title = v, () => _model.Obs.Scenes()),
                ObsName("Source", s.Target, v => s.Target = v, () => _model.Obs.Sources(s.Title ?? ""))],
            _ => []
        };
        // Starting and pausing are both about the recording, and the replay buffer is also what is saved.
        (string, ObsAction)[] both = action switch
        {
            ObsAction.Record or ObsAction.Pause => [("Start or stop", ObsAction.Record), ("Pause or go on", ObsAction.Pause)],
            ObsAction.Replay or ObsAction.SaveReplay => [("Start or stop", ObsAction.Replay), ("Save the replay", ObsAction.SaveReplay)],
            _ => []
        };
        if (_inMacro && both.Length > 0) what = [Pick(both, action, v => Redraw(() => (s.Obs, s.Turn) = (v, null)))];
        return [.. what, .. on == null ? Array.Empty<Control>() : [TurnTo(s, (on, off))], _result];
    }

    // --- speech ------------------------------------------------------------------------

    /// <summary>The voices of the computer, once Windows has told them.</summary>
    IReadOnlyList<SpeakerVoice>? _voices;

    /// <summary>A choice that is filled in when Windows has told what there is. Only it is drawn again, so that the focus stays in what is being written.</summary>
    static ContentControl Later(bool known, Func<Task> find, Func<Control> make)
    {
        var place = new ContentControl { Content = make() };
        async void Load()
        {
            await find();
            place.Content = make();
        }
        if (!known) Load();
        return place;
    }

    async Task FindVoices()
    {
        try { _voices = await Task.Run(() => _model.Speaker?.Voices() ?? []); }
        catch (Exception e)
        {
            _voices = [];
            Log.Write($"The voices could not be read: {e.Message}");
        }
    }

    Control MicrophoneChoice(MacroStep s) => Field("Microphone", Later(_sounds != null, FindSounds, () => AudioSettings.StepMicrophone(_sounds?.Inputs ?? [], s.Device, v => s.Device = v)));

    Control[] VoiceAndOutput(MacroStep s) =>
    [
        Field("Voice", Later(_voices != null, FindVoices, () =>
        {
            List<(string, string?)> all = [("Windows default", null), .. (_voices ?? []).Select(v => ($"{v.Name} ({v.Language})", (string?)v.Name))];
            // One that is not on this computer stays chosen.
            if (!all.Any(v => v.Item2 == s.Voice)) all.Add((_voices == null ? s.Voice! : $"{s.Voice} (not in Windows)", s.Voice));
            var box = Ui.Choice(all, s.Voice, v => s.Voice = v);
            Avalonia.Automation.AutomationProperties.SetName(box, "Voice");
            return box;
        })),
        Field("Play on", Later(_sounds != null, FindSounds, () => AudioSettings.StepOutput(_sounds?.Outputs ?? [], s.Output, v => s.Output = v))),
        Hint("The voices are those of Windows, and each reads its own language. Add more in the settings of Windows, in Time & language > Speech.")
    ];

    /// <summary>The language that VoiceMacro listens to is offered first.</summary>
    Control SpokenLanguage(MacroStep s, Action? after = null) => Field("Language that you speak",
        Ui.Choice<VoiceLanguage>([("English", VoiceLanguage.English), ("Finnish", VoiceLanguage.Finnish)], s.Language ??= _model.Config.CurrentOf(DeviceIds.Voice).Voice.Language, v => { s.Language = v; after?.Invoke(); }));

    /// <summary>How exactly the words must match, and whether they count in a sentence, as in VoiceMacro.</summary>
    static Control[] VoiceThreshold(MacroStep s)
    {
        double now = s.Threshold ?? VoiceCommands.UsualThreshold;
        var value = new TextBlock { Text = VoiceListener.Score(now), Width = 34 };
        var slider = new Slider { Minimum = VoiceCommands.LeastThreshold, Maximum = 1, Value = now, Width = 260, SmallChange = 0.01, LargeChange = 0.05 };
        Avalonia.Automation.AutomationProperties.SetName(slider, "Threshold Level");
        slider.ValueChanged += (_, e) =>
        {
            double v = Math.Round(e.NewValue, 2);
            s.Threshold = v == VoiceCommands.UsualThreshold ? null : v;
            value.Text = VoiceListener.Score(v);
        };
        return [Ui.Row(new TextBlock { Text = "Threshold Level" }, slider, value), Hint("Higher needs a more exact match. Lower reacts more easily, also to other words."),
            Check("Also react when a word is part of a longer sentence", s.Sentences != false, v => s.Sentences = v == true ? null : false)];
    }

    Control[] ChooseParts(MacroStep s)
    {
        Control question = Fillable(Lines(s.Text, v => s.Text = v));
        Control[] own = s.Choice switch
        {
            ChoiceOf.File or ChoiceOf.Folder =>
            [
                Field("What is chosen", Pick<ChoiceOf>([("A file", ChoiceOf.File), ("A folder", ChoiceOf.Folder)], s.Choice.Value, v => Redraw(() => s.Choice = v))),
                .. s.Choice == ChoiceOf.File ? [Field("Only files of these types (optional)", Box(string.Join(", ", s.Texts ?? []), "Such as png, jpg", v => s.Texts = Choices.Types(v) is { Count: > 0 } types ? types : null))] : Array.Empty<Control>(),
                Field("Folder that is open at first (optional)", Path(s.Arguments, v => s.Arguments = v, "Choose a folder", true))
            ],
            ChoiceOf.Date => [Field("What is chosen, and how it is saved", DateFormat(s, "Today it would be"))],
            ChoiceOf.Duration =>
            [
                Field("Duration that is there at first", Time(s, s.Ms ?? Choices.UsualDurationMs, v => s.Ms = v)),
                Field("Save it as", Ui.Choice(Choices.Durations.Select(d => ($"{d.Name}, such as {Choices.Duration(new(0, 1, 30), d.Format)}", d.Format)), s.Format ?? Choices.Durations[0].Format, v => s.Format = v)),
                Hint("Wait takes milliseconds: press { } beside its number and choose the variable.")
            ],
            ChoiceOf.Color => [Field("Color that is there at first", ColorChoice(s, false)), Hint("The color is saved as #RRGGBB, such as #FF0000 for red.")],
            _ =>
            [
                Field("List", new TextList(s.Texts, v => s.Texts = v)),
                Hint("A line can have a variable in braces, such as {text}. If the variable has many lines, each of them comes to the list.")
            ]
        };
        string name = MacroVariables.Clean(s.Variable) is { Length: > 0 } given ? given : "choice";
        return
        [
            Frame("Question", [question, .. own]),
            Frame("Answer", VariableChoice(s, "Save the choice to the variable"),
                Hint($"The macro waits until you choose and press OK. In the steps after it, write the name of the variable in braces, such as {{{name}}}, or choose it with Insert a variable. IF variable compares it.")),
            Limit(s, "If you don't answer", "When you press Cancel or the time runs out", Hint("Then the variable stays as it was.")),
            Test("Test", () => AskNow("Asking…", async (d, stop) =>
            {
                var now = Now(s);
                if (now.Choice is null or ChoiceOf.List && Choices.Lines(now).Count == 0) return "The list has nothing to choose from.";
                return await d.Choose(now, stop) is { } chosen ? $"You chose \"{chosen}\"." : "Nothing was chosen.";
            }))
        ];
    }

    static TextBlock SpeechHint() => Hint("Your speech is recognized on this computer and is not sent anywhere. The microphone is open only while this step listens. The first use downloads the speech model from GitHub (490 MB), unless VoiceMacro has it already, and Test does that too.");

    Control[] WaitVoiceParts(MacroStep s) =>
    [
        Frame("What to wait for", SpokenLanguage(s), Field("Words to wait for", new TextList(s.Texts, v => s.Texts = v)),
            Hint("One of them is enough, and each can also be a short phrase. Forms that mean the same go together with a comma, for example: jump, jumping")),
        Frame("Listening", [MicrophoneChoice(s), .. VoiceThreshold(s), SpeechHint()]),
        Frame("When a word is heard", SavedTo(s, "Save it to a variable", "command", "IF variable can compare it, to do different things for different words.")),
        Limit(s, "If it does not happen"), Test("Test for 10 s", HearNow)
    ];

    static Control[] DictatedVariable(MacroStep s) =>
    [
        Field("Save the text to the variable", Box(s.Variable, "Not saved", v => s.Variable = MacroVariables.Clean(v), 220)),
        Hint($"The variable comes by itself with this step. In the steps after it, write its name in braces, such as {{{(MacroVariables.Clean(s.Variable) is { Length: > 0 } name ? name : "dictation")}}}, or choose it with Insert a variable. For example, Type text can write what you said.")
    ];

    Control[] DictateParts(MacroStep s) =>
    [
        Frame("Listening", SpokenLanguage(s), MicrophoneChoice(s),
            Ui.Row(new TextBlock { Text = "End when you have been silent for" }, Num(s, StepNumbers.Ms, s.Ms ?? VoiceCommands.UsualSilence, VoiceCommands.LeastSilence, VoiceCommands.MostSilence, 500, v => s.Ms = v), Ui.Hint("ms")),
            Hint($"The bar at the top of the screen says Speak now when the microphone is open. {(_inMacro ? "If a button or a shortcut started the macro, pressing it again ends the speech at once." : "Press the button again to end at once, without waiting for the silence.")}"),
            SpeechHint()),
        Frame("Text",
        [
            .. s.SaveTo == SaveTo.Typed ? [Hint("What you say is typed where the cursor is, in the program in front."), Check("Add a space after the text, so that the next one does not join it", s.SpaceAfter, v => s.SpaceAfter = v)]
                : s.SaveTo == SaveTo.File ? FileSettings(s) : DictatedVariable(s),
            Check("Small letters without punctuation", s.PlainWords, v => s.PlainWords = v),
            .. s.SaveTo is SaveTo.Typed or SaveTo.File && _inMacro ? [SavedTo(s, "Save the text to a variable too", "dictation")] : Array.Empty<Control>()
        ]),
        _inMacro ? Limit(s, "If nothing is said", null, SpeakingLimit()) : Frame("If nothing is said", TimeLimit(s, SpeakingLimit())),
        .. s.SaveTo is SaveTo.File or SaveTo.Typed ? [Hint($"Test shows here what it heard, and does not {(s.SaveTo == SaveTo.File ? "write to the file" : "type it")}.")] : Array.Empty<Control>(), Test("Test", DictateNow)
    ];

    static TextBlock SpeakingLimit() => Hint("The time limit is for beginning to speak. It does not cut off what you say.");

    void DictateNow() => Listen(async (voice, progress, stop) =>
        await voice.Dictate(Now(Step).Copy(), stop, progress: progress) is { } text ? $"You said: {text}" : "Nothing was said in time.");

    Control[] IfVoiceParts(MacroStep s)
    {
        var counts = Hint("");
        void ShowWords()
        {
            var words = Talking.YesAndNo(s.Language ?? VoiceLanguage.English);
            counts.Text = $"Yes: {words[0]}. No: {words[1]}.";
        }
        Control language = SpokenLanguage(s, ShowWords);
        ShowWords();
        return
        [
            Frame("Question",
            [
            Field("Ask with", Pick<bool>([("Message box", false), ("Text to speech", true)], s.Aloud == true, v => Redraw(() => s.Aloud = v ? true : null))),
            Field("Question", Fillable(Lines(s.Text, v => s.Text = v))),
            .. s.Aloud == true ? VoiceAndOutput(s) : [Hint("The window has the buttons Yes and No too. Closing it is the same as No.")]
            ]),
            Frame("Answer", [MicrophoneChoice(s), language, counts, .. VoiceThreshold(s), SpeechHint()]), Limit(s, "If you don't answer"),
            Test("Test", () => AskSpoken(s))
        ];
    }

    /// <summary>Shows how the download of the speech model goes, if there is one.</summary>
    Action<string, double> ShowLoading(CancellationTokenSource mine) => (text, part) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (_command == mine && !_spoken) _result.Text = part > 0 ? $"{text}: {part * 100:0} %" : $"{text}…"; });

    /// <summary>The test listens or has ended, so what is still on its way about the loading is not shown any more.</summary>
    bool _spoken;

    /// <summary>Tries a step that listens. It needs no Windows functions of its own, apart from those that the question uses.</summary>
    async void Listen(Func<VoiceCommands, Action<string, double>, CancellationToken, Task<string>> test)
    {
        if (_model.Commands is not { } voice) return;
        _command?.Cancel();
        var mine = _command = new();
        (_spoken, _result.Text) = (false, "Getting ready to listen…");
        string said;
        try { said = await test(voice, ShowLoading(mine), mine.Token); }
        catch (OperationCanceledException) { return; }
        catch (Exception e) { said = e.Message; }
        if (_command == mine) (_spoken, _result.Text) = (true, said);
    }

    /// <summary>Now the microphone hears.</summary>
    Task ShowListening() => Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => (_spoken, _result.Text) = (true, "Listening…")).GetTask();

    void HearNow() => Listen(async (voice, progress, stop) =>
    {
        var s = Now(Step).Copy();
        s.TimeoutMs = WatchTime;
        string? other = null;
        int heard = await voice.Listen(s, s.Texts ?? [], stop, ShowListening, progress: progress, other: (text, i, score) => other = $"\"{text}\". The nearest was \"{s.Texts![i]}\" with {VoiceListener.Score(score)}");
        return heard >= 0 ? $"Heard \"{s.Texts![heard]}\"." : other != null ? $"None of the words was heard. This was: {other}." : "Nothing was heard in 10 seconds.";
    });

    void AskSpoken(MacroStep step) => Listen(async (voice, progress, stop) =>
    {
        if (_model.Desktop is not { } d) return "";
        var s = Now(step).Copy();
        return await Talking.Ask(s, voice, d, async until => { await _model.SayText(s, until); await ShowListening(); }, null, progress, stop) switch
        {
            true => "The answer was Yes.",
            false => "The answer was No.",
            _ => "No answer came in time."
        };
    });

    // --- the volume of a program -------------------------------------------------------

    /// <summary>What the slider goes back to when the mute is taken off.</summary>
    int _volume = 100;

    Control[] AppVolume(MacroStep s)
    {
        if (s.Volume is { } now) _volume = Math.Clamp(now, 0, 100);
        bool mutes = s.Volume == null;
        var program = Box(s.Target, "Such as spotify", v => s.Target = v, 240);
        var choose = new Button { Content = "Choose an app" };
        choose.Click += async (_, _) =>
        {
            choose.IsEnabled = false;
            _result.Text = "";
            IReadOnlyList<string> heard = [];
            List<string> open = [];
            try
            {
                heard = await Task.Run(() => _model.Desktop?.SoundPrograms() ?? []);
                open = [.. Windows.List().Select(w => w.Program).Except(heard, StringComparer.OrdinalIgnoreCase).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
            }
            catch (Exception e) { _result.Text = e.Message; }
            choose.IsEnabled = true;
            var menu = new MenuFlyout();
            void Add(string title, IReadOnlyList<string> names)
            {
                if (names.Count > 0) menu.Items.Add(new MenuItem { Header = title, IsEnabled = false });
                foreach (string n in names)
                {
                    // A plain text block, because a menu header would swallow underscores.
                    var item = new MenuItem { Header = new TextBlock { Text = n } };
                    item.Click += (_, _) => program.Text = n;
                    menu.Items.Add(item);
                }
            }
            Add("Have sound now", heard);
            Add("Other open apps", open);
            if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "No open apps found", IsEnabled = false });
            menu.ShowAt(choose);
        };
        var percent = new TextBlock { Text = $"{_volume}%", Width = 48, VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = _volume, Width = 260, IsEnabled = !mutes, SmallChange = 1, LargeChange = 10, TickFrequency = 1, IsSnapToTickEnabled = true };
        Avalonia.Automation.AutomationProperties.SetName(slider, "Volume");
        slider.ValueChanged += (_, _) =>
        {
            s.Volume = _volume = (int)Math.Round(slider.Value);
            percent.Text = $"{_volume}%";
        };
        var mute = Ui.Button("Mute", () => Redraw(() => (s.Volume, s.Turn, _result.Text) = (mutes ? _volume : null, null, "")), mutes ? "Set the volume instead" : "Mute the app instead of setting its volume");
        mute.Classes.Set("accent", mutes);
        return
        [
            Field("App", Fillable(program, choose)), Hint("An app that has not played anything yet counts as not open."), Field("Volume", Ui.Row(slider, percent, mute)),
            .. mutes ? [Field("What Mute does", Pick<Turn>([("Mute or unmute", Turn.Toggle), ("Mute", Turn.Off), ("Unmute", Turn.On)], s.Turn ?? Turn.Toggle, v => s.Turn = v == Turn.Toggle ? null : v))] : Array.Empty<Control>(),
            Hint("This is the app's own volume in the volume mixer of Windows."),
            .. _inMacro ? [Frame("If the app is not open", Otherwise(s, "Then"))] : Array.Empty<Control>(),
            Test("Test", () =>
            {
                if (_model.Desktop is { } d) Say(d.ChangeSound(Now(s).Target ?? "", Now(s).Volume, s.Turn ?? Turn.Toggle), "Done.", "The app is not open, or it has not played anything yet.");
            })
        ];
    }

    // --- numbers -----------------------------------------------------------------------

    /// <summary>A number that a variable or a calculation can take the place of.</summary>
    NumberBox Num(MacroStep s, string name, int now, int min, int max, int step, Action<int> set) =>
        new(now, min, max, step, set, StepNumbers.Of(s, name), c => StepNumbers.Set(s, name, c), _variables);

    static void Plain(MacroStep s, params string[] numbers)
    {
        foreach (string n in numbers) StepNumbers.Set(s, n, null);
    }

    void SetSpot(MacroStep s, int x, int y)
    {
        _spotVariables = null;
        (s.X, s.Y) = (x, y);
        Plain(s, StepNumbers.X, StepNumbers.Y);
    }

    /// <summary>The step with the values that its variables have now, for a test.</summary>
    MacroStep Now(MacroStep s) => _model.Variables.Fill(s);

    // --- variables ---------------------------------------------------------------------

    /// <summary>The variables that the macros have in a list, with a field for the name of a new one beside it.</summary>
    /// <param name="mayBeNew">False when the step only reads the variable.</param>
    Control VariableChoice(MacroStep s, string label = "Variable", bool mayBeNew = true)
    {
        string now = MacroVariables.Clean(s.Variable);
        if (_variables.Count == 0 && !mayBeNew && now.Length == 0) return Field(label, Hint("There are no variables yet. Add one from Variables > Create or set a variable, and choose it here after that."));
        // The first one is chosen until the person picks another.
        if (now.Length == 0 && _variables.Count > 0) s.Variable = now = _variables[0].Name;
        string? known = _variables.FirstOrDefault(v => string.Equals(v.Name, now, StringComparison.OrdinalIgnoreCase))?.Name;
        var name = Box(known == null ? now : "", "Name of the new variable", v => s.Variable = MacroVariables.Clean(v), 220);
        Avalonia.Automation.AutomationProperties.SetName(name, "Name of the new variable");
        if (_variables.Count == 0) return Field(label, name);
        IEnumerable<(string, string?)> all = _variables.Select(v => (v.ToString(), (string?)v.Name));
        if (mayBeNew) all = all.Append(("New variable…", null));
        // One whose step has been deleted stays in sight.
        else if (known == null) all = all.Prepend(($"{now} (not in any macro)", now));
        name.IsVisible = mayBeNew && known == null;
        var list = Ui.Choice(all, known ?? (mayBeNew ? null : now), v =>
        {
            name.IsVisible = v == null;
            s.Variable = v ?? MacroVariables.Clean(name.Text);
        });
        Avalonia.Automation.AutomationProperties.SetName(list, label);
        return Field(label, Ui.Row(list, name));
    }

    static Control CreateVariableToo(MacroStep s) => Check("Create the variable if it does not exist", s.CreateMissing, v => s.CreateMissing = v);

    /// <summary>A text that can have variables in it, with a button that puts one where the cursor is.</summary>
    Control Fillable(TextBox box, Control? beside = null)
    {
        if (_variables.Count == 0) return beside == null ? box : Ui.Row(box, beside);
        var insert = new Button { Content = "Insert a variable" };
        ToolTip.SetTip(insert, "The macro puts the value of the variable in the place of its name");
        insert.Click += (_, _) =>
        {
            var menu = new MenuFlyout();
            foreach (var v in _variables)
            {
                var item = v.Line();
                item.Click += (_, _) =>
                {
                    string text = box.Text ?? "";
                    int from = Math.Min(Math.Min(box.SelectionStart, box.SelectionEnd), text.Length), to = Math.Min(Math.Max(box.SelectionStart, box.SelectionEnd), text.Length);
                    box.Text = $"{text[..from]}{{{v.Name}}}{text[to..]}";
                    box.SelectionStart = box.SelectionEnd = box.CaretIndex = from + v.Name.Length + 2;
                    box.Focus();
                };
                menu.Items.Add(item);
            }
            menu.ShowAt(insert);
        };
        return Ui.Column(beside == null ? box : Ui.Row(box, beside), insert);
    }

    /// <summary>The file that a text is saved to, and how.</summary>
    static readonly FilePickerFileType[] FileTypes =
        [new("Text file") { Patterns = ["*.txt"] }, new("Word file") { Patterns = ["*.docx"] }, new("Excel file") { Patterns = ["*.xlsx"] }, new("All files") { Patterns = ["*.*"] }];

    Control[] FileSettings(MacroStep s)
    {
        var file = Box(s.To, "Such as C:\\Lists\\codes.txt", v => s.To = v, 380);
        var browse = Ui.Button("Browse", async () =>
        {
            // Asking about replacing would be misleading: the macro does what is chosen below.
            if (await StorageProvider.SaveFilePickerAsync(new() { Title = "Choose a file", DefaultExtension = "txt", ShowOverwritePrompt = false, FileTypeChoices = FileTypes }) is { } f && f.TryGetLocalPath() is { } path) file.Text = path;
        });
        return
        [
            Field("File", Fillable(file, browse)), Hint("The end of the name tells what it is: .docx is a Word file, .xlsx an Excel file, and others, such as .txt, are text files. In Word each line is a paragraph, and in Excel a new row in the first column of the first sheet."),
            Field("If the file has something in it", Pick<bool>([("Add to the end, on a new line", true), ("Replace it", false)], s.Append == true, v => s.Append = v ? true : null)),
            Check("Create the file if it does not exist", s.CreateMissing, v => s.CreateMissing = v)
        ];
    }

    Control[] CalculateParts(MacroStep s) =>
    [
        VariableChoice(s, "Save the answer to"), Field("Calculation", Fillable(Box(s.Text, "Such as {count} + 1", v => s.Text = v))),
        Hint("+  -  *  /  ^ (power)  ! (factorial)  and brackets.\nabs, sqrt, round, floor, ceil, trunc, frac, ln, sin, cos, tan and ctg, such as round(7 / 2). Angles are in radians.\npi and e. rnd is a random number from 0 to 1, and rnd(6) a random whole number from 1 to 6."),
        CreateVariableToo(s), Test("Test", () => _result.Text = $"= {new Calculator(_model.Variables.Get).Work(s.Text)}")
    ];

    enum AfterList { Stop, StartOver, GoOn, Label }

    /// <summary>The lines that the person writes, or the file that they are in.</summary>
    Control[] ListLines(MacroStep s)
    {
        // Only one of the two is kept in the step. The other one stays here while the window is open.
        bool excel = _excelRows ??= MacroVariables.IsExcelRows(s);
        if (excel && s.Target != null) return
        [
            WhereLines(s, 2), Path(s.Target, v => s.Target = v, "Choose an Excel file", types: ExcelFiles), Sheet(s),
            Check("The first row has titles, and is left out", s.SkipFirst, v => s.SkipFirst = v)
        ];
        Control source = s.Target == null ? Lines(s.Text, v => s.Text = v)
            : Path(s.Target, v => s.Target = v, "Choose a text file", types: new FilePickerFileType("Text files") { Patterns = ["*.txt", "*.csv"] });
        if (source is TextBox lines) lines.TextWrapping = TextWrapping.NoWrap;
        return
        [
            WhereLines(s, s.Target == null ? 0 : 1),
            source
        ];
    }

    /// <summary>The lines come from the rows of an Excel file, also before one is chosen.</summary>
    bool? _excelRows;

    /// <summary>0 is here, 1 a text file and 2 an Excel file.</summary>
    Control WhereLines(MacroStep s, int now)
    {
        List<(string, int)> places = [("Write them here", 0), ("From a text file", 1)];
        if (s.Each == true) places.Add(("From an Excel file", 2));
        return Pick<int>([.. places], now, v => Redraw(() =>
        {
            if (v == now) return;
            if (now == 0) _listText = s.Text;
            else if (now == 1) _listFile = s.Target;
            _excelRows = v == 2;
            (s.Target, s.Text, s.Title, s.SkipFirst) = (v switch { 0 => null, 1 => _listFile ?? "", _ => "" }, v == 0 ? _listText ?? "" : null, null, v == 2 ? true : null);
        }));
    }

    Control[] EachLineParts(MacroStep s) =>
    [
        Frame("Lines", ListLines(s)), VariableChoice(s, "Put the line in"),
        Hint("Everything between REPEAT and END REPEAT is played once for each line, from the first to the last. In the steps inside, write the name of the variable in braces, or choose it with Insert a variable."),
        .. _excelRows == true ? [Hint($"The cells of the row are in {{{Shown(s)}_A}}, {{{Shown(s)}_B}} and so on, by the letters of their columns, and the number of the row in {{{Shown(s)}_row}}. The variable itself has the whole row, with tabs between the cells. Dates come like 2027-01-31.")] : Array.Empty<Control>(),
        Hint("To go through a list that is in a variable, write only its name in braces here, such as {wifi_networks}."),
        Hint("The file is read when the repeating begins. Empty lines at its end do not count, and without any lines the steps inside are not played.")
    ];

    Control[] DataListParts(MacroStep s)
    {
        var where = new ContentControl();
        void ShowLabels() => where.Content = s.Label != null ? LabelChoice(s) : null;
        ShowLabels();
        var after = Ui.Choice([("stop the macro", AfterList.Stop), ("start again from the first line", AfterList.StartOver), ("go on with the next step", AfterList.GoOn), ("go to label", AfterList.Label)],
            s.StartOver == true ? AfterList.StartOver : s.Label != null ? AfterList.Label : s.GoOn == true ? AfterList.GoOn : AfterList.Stop, v =>
            {
                (s.StartOver, s.GoOn, s.Label) = (v == AfterList.StartOver ? true : null, v == AfterList.GoOn ? true : null, v == AfterList.Label ? "" : null);
                ShowLabels();
            });
        return
        [
            Frame("Lines", ListLines(s)), VariableChoice(s, "Put the line in"),
            Hint("Every time the macro comes to this step, the variable gets the next line. Put the step inside a REPEAT to go through the list."),
            Frame("After the last line", Ui.Row(new TextBlock { Text = "Then" }, after, where)),
            Frame("When the macro is played again", Check("Go on from the next line", s.Keep, v => s.Keep = v),
                Hint("Otherwise it begins from the first line every time. DeviceMacro remembers the line until it closes."))
        ];
    }

    string? _listFile, _listText;

    // --- PowerShell --------------------------------------------------------------------

    /// <summary>Ends the command or question that the Test button started.</summary>
    CancellationTokenSource? _command;

    Control[] PowerShell(MacroStep s) =>
    [
        Field("Command", Lines(s.Text, v => s.Text = v)), Hint("The command runs without a window and can have many lines. It is saved as plain text, so don't put passwords here."),
        Frame("How it is run",
        [
            Check("Run as administrator", s.AsAdmin, v => Redraw(() => (s.AsAdmin, s.Variable) = (v, v == true ? null : s.Variable))),
            .. s.AsAdmin == true ? [Hint("Windows asks for permission every time. Stopping the macro does not end a command that runs as administrator, and what it writes can't be saved to a variable.")] : Array.Empty<Control>(),
            Check("Wait until it is done", s.Finish, v => Redraw(() =>
            {
                s.Finish = v;
                // Without waiting, nobody knows yet whether it fails.
                if (v != true) (s.GoOn, s.Label, s.LateBranch) = (null, null, null);
            }))
        ]),
        .. s.AsAdmin != true && _inMacro ? [Frame("Output of the command", Saves(s, s.Finish == true ? null : "The macro does not wait, so the variable gets it only when the command is done. Choose Wait until it is done if the next steps use it.", ("", "what the command writes")))] : Array.Empty<Control>(),
        .. s.Finish == true && _inMacro ? [Frame("If the command fails", Otherwise(s, "Then"))] : Array.Empty<Control>(),
        Test("Test", CommandNow)
    ];

    Control AnswerTime(MacroStep s) =>
        Ui.Row(new TextBlock { Text = "Wait for the answer" }, Num(s, StepNumbers.TimeoutMs, s.TimeoutMs ?? ServerPing.UsualTime, 500, 60_000, 500, v => s.TimeoutMs = v), Ui.Hint("ms at most"));

    /// <summary>For questions whose answer comes from the network.</summary>
    async void AskNow(string wait, Func<IDesktop, CancellationToken, Task<string>> question)
    {
        if (_model.Desktop is not { } d) return;
        _command?.Cancel();
        var mine = _command = new();
        _result.Text = wait;
        string said;
        try { said = await question(d, mine.Token); }
        catch (OperationCanceledException) { return; }
        catch (Exception e) { said = e.Message; }
        if (_command == mine) _result.Text = said;
    }

    async void CommandNow()
    {
        if (_model.Desktop is not { } d) return;
        _command?.Cancel();
        var mine = _command = new();
        _result.Text = "Running…";
        string said;
        try { said = await d.PowerShell(Step.Text ?? "", Step.AsAdmin == true, mine.Token) ?? "Done."; }
        catch (OperationCanceledException) { return; }
        catch (Exception e) { said = e.Message; }
        if (_command == mine) _result.Text = said;
    }

    Control[] VirtualDesktop(MacroStep s)
    {
        var action = s.Desktop ?? DesktopAction.Next;
        return
        [
            Field("What to do", Ui.Choice(MacroText.DesktopActions, action, v => Redraw(() => (s.Desktop, s.Count) = (v, v == DesktopAction.GoTo ? s.Count ?? 1 : null)))),
            .. action == DesktopAction.GoTo ? [Ui.Row(new TextBlock { Text = "Desktop" }, Num(s, StepNumbers.Count, s.Count ?? 1, 1, 50, 1, v => s.Count = v))] : Array.Empty<Control>(),
            Hint(action switch
            {
                DesktopAction.GoTo => "Desktops are counted from the left in Task View. The macro stops at this step when there are not that many.",
                DesktopAction.New => "Windows makes it last in the row and goes there.",
                DesktopAction.Close => "The windows on it move to the desktop beside it. The last desktop does not close.",
                DesktopAction.TaskView => "Shows all windows and desktops, like Win + Tab.",
                _ => "Nothing happens when there are no more desktops in that direction."
            }),
            Hint("Add a short Wait after this step if the next one uses a window there.")
        ];
    }

    // --- Wi-Fi, Bluetooth and other computers ------------------------------------------

    Control[] WirelessParts(MacroStep s)
    {
        bool wifi = NetworkSteps.Of(s) == Wireless.Wifi;
        string what = wifi ? "Wi-Fi" : "Bluetooth";
        switch (s.Kind)
        {
            case StepKind.Wifi or StepKind.Bluetooth:
                return [TurnTo(s, ("On", "Off")),
                    Hint(wifi ? "This is the same as the Wi-Fi button of Windows. Turning it off cuts the internet from a computer that has no cable." : "This is the same as the Bluetooth button of Windows. Turning it off also cuts a Bluetooth mouse, keyboard and headphones."),
                    Hint("The macro stops at this step if the computer has none, or if Windows does not allow it. That is set in the settings of Windows, in Privacy & security > Radios.")];
            case StepKind.IfWifi or StepKind.IfBluetooth:
                return [NetworkName(s, wifi, wifi ? "Any network" : "Any device"),
                    Hint(wifi ? "Leave the name empty if any Wi-Fi network will do." : "Leave the name empty if any Bluetooth device will do."),
                    Test("Test", () => AskNow("Asking…", async (d, stop) => await d.Network.IsConnected(NetworkSteps.Of(s), Now(s).Target ?? "", stop) ? "Yes, it is connected now." : "No, it is not connected now."))];
            default:
                return [NetworkName(s, wifi, ""),
                    Hint(wifi ? "Windows must have saved the network, so connect to it once in Windows first. The macro does not need the password." : "The device must be paired with this computer. Headphones, speakers and other sound devices are connected by the macro. Windows does not let programs connect others, such as mice and controllers, so turn them on and the macro waits for them."),
                    Hint($"It is tried again until the time runs out. {what} must be on. If it can be off, put {what} on or off before this step."), Limit(s, "If it does not connect"),
                    Test("Test", () => AskNow("Connecting…", async (d, stop) =>
                    {
                        var now = Now(s);
                        return await d.Network.Connect(NetworkSteps.Of(now), NetworkSteps.NameToConnect(now), stop) ?? "It is connected.";
                    }))];
        }
    }

    /// <summary>The name of a saved network or a paired device. It can be written, or chosen from a list.</summary>
    Control NetworkName(MacroStep s, bool wifi, string watermark)
    {
        string label = wifi ? "Network" : "Device";
        var box = Box(s.Target, watermark, v => s.Target = v, 240);
        Avalonia.Automation.AutomationProperties.SetName(box, label);
        var choose = new Button { Content = "Choose" };
        choose.Click += async (_, _) =>
        {
            if (_model.Desktop is not { } d) return;
            choose.IsEnabled = false;
            _result.Text = "";
            try
            {
                var names = await d.Network.Known(NetworkSteps.Of(s), _closed.Token);
                var menu = new MenuFlyout();
                foreach (string n in names)
                {
                    // A plain text block, because a menu header would swallow underscores.
                    var item = new MenuItem { Header = new TextBlock { Text = n } };
                    item.Click += (_, _) => box.Text = n;
                    menu.Items.Add(item);
                }
                if (names.Count == 0) menu.Items.Add(new MenuItem { Header = wifi ? "Windows has saved no networks" : "No devices are paired", IsEnabled = false });
                choose.IsEnabled = true;
                menu.ShowAt(choose);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { _result.Text = e.Message; }
            choose.IsEnabled = true;
        };
        return Field(label, Fillable(box, choose));
    }

    Control[] NearbyParts(MacroStep s)
    {
        bool wifi = NetworkSteps.Of(s) == Wireless.Wifi;
        var wait = Hint(wifi ? "A scan takes up to 4 seconds. Hidden networks are left out." : "A scan takes about half a minute. Devices are found when they are connected, or on and set to be found. Paired phones, headphones and other ordinary Bluetooth devices answer also without that. Paired mice and other low energy devices are found only when they are connected.");
        Control[] last = wifi ? [Check("Use the last scan of Windows and do not wait for a new one", s.LastScan, v => s.LastScan = v)] : [];
        Control[] location = wifi ? [Hint("Windows counts looking for networks as using your location, so it can ask for permission. DeviceMacro does not save or send your location."),
            Ui.Button("Open the location settings of Windows", async () =>
            {
                try { if (!await Launcher.LaunchUriAsync(new("ms-settings:privacy-location"))) _result.Text = "The settings did not open."; }
                catch (Exception e) { _result.Text = e.Message; }
            })] : [];
        Control Named(string label, string empty) => Field(label, Box(s.Variable, empty, v => s.Variable = MacroVariables.Clean(v), 220));
        if (s.IsCondition)
            return [NetworkName(s, wifi, wifi ? "Any saved network" : "Any paired device"),
                Hint(wifi ? "The network does not need to be connected. Leave the name empty if any network that Windows has saved will do." : "The device does not need to be connected. Leave the name empty if any paired device will do."),
                wifi ? Frame("Scan", [.. last, wait, .. location]) : wait,
                .. wifi ? [Frame("When it is found", SavedTo(s, "Save the signal strength to a variable", "network_signal"))] : Array.Empty<Control>(),
                Test("Test", () => AskNow("Scanning…", async (d, stop) => await d.Network.Find(Now(s), stop) is { } found ? $"{found.Name} was found{(wifi ? $", signal {found.Signal}%" : "")}." : "It was not found."))];
        return [Frame("What is saved", [Named("Save the list to the variable", wifi ? "Such as wifi_networks" : "Such as bluetooth_devices"),
            Field("Each line has", Ui.Choice<bool>([("The name", false), (wifi ? "Name, signal, security, saved and address" : "Name, paired and address", true)], s.Details == true, v => s.Details = v ? true : null)),
            .. wifi ? [Field("Security", Ui.Choice<WifiSecurity?>([("Any", null), .. NetworkSteps.Securities.Select(x => (x.Name, (WifiSecurity?)x.Value))], s.Security, v => s.Security = v))] : Array.Empty<Control>(),
            Check(wifi ? "Only networks that Windows has saved" : "Only paired devices", s.KnownOnly, v => s.KnownOnly = v),
            Hint($"{(wifi ? "The strongest network is first. " : "")}The list has one line for each. To go through it, write only the variable in braces as the lines of REPEAT for each line. There are tabs between the parts of a line.")]), wifi ? Frame("Scan", [.. last, wait, .. location]) : wait,
            Test("Test", () => AskNow("Scanning…", async (d, stop) => await d.Network.Scan(Now(s), stop) is { Length: > 0 } list ? list : wifi ? "No networks were found. Check that Wi-Fi is on." : "No devices were found. Check that Bluetooth is on."))];
    }

    enum SignalIs { AtLeast, AtMost, Between }

    Control[] SignalParts(MacroStep s)
    {
        var variable = s.Kind == StepKind.ReadSignal ? Field("Save the percent to the variable", Box(s.Variable, "Such as wifi_signal", v => s.Variable = MacroVariables.Clean(v), 220))
            : SavedTo(s, "Save the percent to a variable", "wifi_signal");
        var about = Hint("100% is the strongest signal. It is 0% when Wi-Fi is off or not connected.");
        var test = Test("Test", () => AskNow("Asking…", async (d, stop) => $"The signal is {await Task.Run(d.Network.WifiSignal, stop)}% now."));
        if (s.Kind == StepKind.ReadSignal) return [variable, about, Hint("In the steps after it, write the name in braces, such as {wifi_signal}, or choose it with Insert a variable."), test];

        var now = s.Most == null ? SignalIs.AtLeast : s.Least == null ? SignalIs.AtMost : SignalIs.Between;
        var which = Ui.Choice<SignalIs>([("at least", SignalIs.AtLeast), ("at most", SignalIs.AtMost), ("between", SignalIs.Between)], now, v => Redraw(() =>
        {
            int one = s.Least ?? s.Most ?? 50;
            (s.Least, s.Most) = v switch { SignalIs.AtLeast => ((int?)one, (int?)null), SignalIs.AtMost => (null, one), _ => (one, 100) };
            if (s.Least == null) StepNumbers.Set(s, StepNumbers.Least, null);
            if (s.Most == null) StepNumbers.Set(s, StepNumbers.Most, null);
        }));
        List<Control> row = [new TextBlock { Text = "The signal is" }, which];
        if (s.Least is { } least) row.Add(Num(s, StepNumbers.Least, least, 0, 100, 5, v => s.Least = v));
        if (now == SignalIs.Between) row.Add(new TextBlock { Text = "and" });
        if (s.Most is { } most) row.Add(Num(s, StepNumbers.Most, most, 0, 100, 5, v => s.Most = v));
        row.Add(Ui.Hint("%"));
        return s.Kind == StepKind.WaitSignal ? [Frame("What to wait for", Appears(s, "This is so", "This is not so"), Ui.Row([.. row]), about), variable, Limit(s, "If it does not happen"), test] : [Ui.Row([.. row]), about, variable, test];
    }

    Control[] WakeParts(MacroStep s)
    {
        var mac = Box(s.Target, "Such as 00-1A-2B-3C-4D-5E", v => s.Target = v, 240);
        return
        [
            Field("Name or IP address of the computer", Fillable(Box(s.Title, "Such as OFFICE-PC or 192.168.1.20", v => s.Title = v, 300), Ui.Button("Find the MAC address", () => AskNow("Asking…", async (d, stop) =>
            {
                string host = ServerPing.HostOf(Now(s).Title);
                if (host.Length == 0) return "Write the name or IP address of the computer first.";
                if (await d.Network.FindMac(host, stop) is not { } found) return "The computer does not answer. To find its address, it must be on and in the same network.";
                mac.Text = WakeOnLan.Text(found);
                return "Found.";
            })))),
            Field("MAC address", Fillable(mac)),
            Hint("The computer is woken by its MAC address. Find it while the computer is on. The name is only for finding the address and for the line of this step."),
            Hint("Both computers must be in the same network, and the other one best with a cable. Wake-on-LAN must be on in its BIOS and in the settings of its network card in Windows."),
            Hint("The message goes only to your own network, and nobody answers it. To wait until the computer is on, add REPEAT UNTIL with IF server answers (ping)."),
            Test("Wake it now", () => AskNow("Sending…", async (d, stop) => { await d.Network.Wake(NetworkSteps.MacToWake(Now(s)), stop); return "The message was sent."; }))
        ];
    }

    Control[] Wallpaper(MacroStep s)
    {
        var fit = s.Fit ?? WallpaperFit.Fill;
        return
        [
            Frame("Picture", Path(s.Target, v => s.Target = v, "Choose a picture", types: new FilePickerFileType("Pictures") { Patterns = WindowsWallpaper.Types }),
            Field("How it is placed", Ui.Choice(MacroText.WallpaperFits, fit, v => Redraw(() =>
            {
                s.Fit = v;
                // One picture goes over all screens.
                if (v == WallpaperFit.Span) OnAllScreens(s);
            }))),
            Hint(fit switch
            {
                WallpaperFit.Fit => "The whole picture shows, and there can be empty edges.",
                WallpaperFit.Stretch => "The whole picture shows and fills the screen, but its shape can change.",
                WallpaperFit.Tile => "The picture is repeated in its own size.",
                WallpaperFit.Center => "The picture is in the middle in its own size.",
                WallpaperFit.Span => "One picture goes over all screens.",
                _ => "The picture fills the screen and keeps its shape. What does not fit is cut off."
            })),
            .. fit == WallpaperFit.Span ? Array.Empty<Control>() : [Frame("Screen",
            [
                Ui.Choice<bool>([("All screens", false), ("One screen", true)], s.Count != null, v => Redraw(() =>
                {
                    if (v) s.Count ??= 1;
                    else OnAllScreens(s);
                })),
                .. s.Count != null ? [Ui.Row(new TextBlock { Text = "Screen number" }, Num(s, StepNumbers.Count, s.Count ?? 1, 1, 50, 1, v => s.Count = v)),
                    Hint("Screens are counted from the left. Windows places the pictures of all screens in the same way.")] : Array.Empty<Control>()
            ])],
            Hint("The wallpaper stays until something changes it. Keep the picture where it is."),
            Test("Set it now", () => AskNow("Setting…", async (d, stop) =>
            {
                var now = Now(s);
                await d.Wallpaper(MacroFiles.ToShow(now.Target), now.Fit ?? WallpaperFit.Fill, now.Count, stop);
                return "Done.";
            }))
        ];
    }

    static void OnAllScreens(MacroStep s)
    {
        s.Count = null;
        StepNumbers.Set(s, StepNumbers.Count, null);
    }

    Control PrinterChoice(MacroStep s)
    {
        IReadOnlyList<string> printers = [];
        try { printers = _model.Desktop?.Printers() ?? []; }
        catch (Exception e) { _result.Text = e.Message; }
        List<(string, string?)> choices = [("The default printer of Windows", null), .. printers.Select(p => (p, (string?)p))];
        // A printer that is not there now stays chosen.
        if (s.Printer is { } chosen && !printers.Contains(chosen)) choices.Add(($"{chosen} (not found)", chosen));
        return Field("Printer", ByVariable(s, StepWords.Printer, "printer", "It must have the name of the printer, as it is in Windows.", () => Ui.Choice(choices, s.Printer, v => s.Printer = v)));
    }

    async void PrintNow(Func<IDesktop, CancellationToken, Task> print)
    {
        if (_model.Desktop is not { } d) return;
        _command?.Cancel();
        var mine = _command = new();
        _result.Text = "Printing…";
        string said = "Sent to the printer.";
        try { await print(d, mine.Token); }
        catch (OperationCanceledException) { return; }
        catch (Exception e) { said = e.Message; }
        if (_command == mine) _result.Text = said;
    }

    // --- windows and programs ----------------------------------------------------------

    internal static Button PickWindow(Action<OpenWindow> pick)
    {
        var b = new Button { Content = "Choose an open window" };
        b.Click += (_, _) =>
        {
            var menu = new MenuFlyout();
            foreach (var w in Windows.List())
            {
                string title = w.Title.Length > 70 ? w.Title[..70] + "…" : w.Title;
                // A plain text block, because a menu header would swallow underscores.
                var item = new MenuItem { Header = new TextBlock { Text = $"{w.Program}: {title}" } };
                item.Click += (_, _) => pick(w);
                menu.Items.Add(item);
            }
            if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "No open windows found", IsEnabled = false });
            menu.ShowAt(b);
        };
        return b;
    }

    Control[] Window(MacroStep s)
    {
        var program = Box(s.Target, "Such as chrome", v => s.Target = v);
        var title = Box(s.Title, "", v => s.Title = v);
        return [PickWindow(w => (program.Text, title.Text) = (w.Program, "")), Field("Program", Fillable(program)), Field("Title contains (optional)", Fillable(title))];
    }

    Control[] PlaceAndSize(MacroStep s)
    {
        static Control Pair(string first, NumberBox a, string second, NumberBox b)
        {
            a.Narrow(130);
            b.Narrow(130);
            var row = Ui.Row(Field(first, a), Field(second, b));
            row.Margin = new Thickness(28, 0, 0, 0);
            return row;
        }
        CheckBox Part(string text, bool on, Action<bool> set)
        {
            var c = new CheckBox { Content = text, IsChecked = on };
            c.IsCheckedChanged += (_, _) => Redraw(() => set(c.IsChecked == true));
            return c;
        }
        string[] all4 = [StepNumbers.X, StepNumbers.Y, StepNumbers.Width, StepNumbers.Height];
        bool variables = _spotVariables ?? OnlyVariables(s, all4);
        void TakeWindow(string name)
        {
            (s.X, s.Y, s.Width, s.Height) = (s.X ?? 0, s.Y ?? 0, s.Width ?? 1280, s.Height ?? 720);
            foreach (var (number, end) in all4.Zip(_sides)) StepNumbers.Set(s, number, $"{{{name}{end}}}");
        }
        var way = Pick<bool>([("Manual", false), ("Variable", true)], variables, v => Redraw(() =>
        {
            _spotVariables = v;
            Plain(s, all4);
            if (!v) return;
            if (TogetherInVariables(_sides) is [.., var last]) TakeWindow(last);
            else if (s.X == null && s.Width == null) s.X = s.Y = 0;
        }));
        if (variables)
        {
            List<(string, string, int)> used = [.. s.X is { } left ? new[] { ("Left", StepNumbers.X, left), ("Top", StepNumbers.Y, s.Y ??= 0) } : [], .. s.Width is { } wide ? new[] { ("Width", StepNumbers.Width, wide), ("Height", StepNumbers.Height, s.Height ??= 720) } : []];
            return [way, Part("Move it", s.X != null, on => SetMove(on)), Part("Change its size", s.Width != null, on => SetSize(on)),
                .. used.Count == 4 ? FromVariables(s, _sides, "such as IF window is open with Save variable", TakeWindow, [.. used]) : used.Count == 0 ? [] : FromVariables(s, s.X != null ? ["_left", "_top"] : ["_width", "_height"], "such as IF window is open with Save variable",
                    name => { foreach (var (u, end) in used.Zip(s.X != null ? _sides[..2] : _sides[2..])) StepNumbers.Set(s, u.Item2, $"{{{name}{end}}}"); }, [.. used]),
                Hint("The place is read from the variables when the macro comes to this step.")];
        }
        void SetMove(bool on)
        {
            s.X = s.Y = on ? 0 : null;
            if (!on) Plain(s, StepNumbers.X, StepNumbers.Y);
        }
        void SetSize(bool on)
        {
            (s.Width, s.Height) = (on ? 1280 : null, on ? 720 : null);
            if (!on) Plain(s, StepNumbers.Width, StepNumbers.Height);
        }
        var parts = new List<Control> { way, Part("Move it", s.X != null, SetMove) };
        if (s.X != null) parts.Add(Pair("Left", Num(s, StepNumbers.X, s.X.Value, -100_000, 100_000, 10, v => s.X = v), "Top", Num(s, StepNumbers.Y, s.Y ??= 0, -100_000, 100_000, 10, v => s.Y = v)));
        parts.Add(Part("Change its size", s.Width != null, SetSize));
        if (s.Width != null) parts.Add(Pair("Width", Num(s, StepNumbers.Width, s.Width.Value, 50, 100_000, 10, v => s.Width = v), "Height", Num(s, StepNumbers.Height, s.Height ??= 720, 50, 100_000, 10, v => s.Height = v)));
        void Take(Area a) => Redraw(() =>
        {
            // Only what is in use, or both when nothing is yet.
            bool all = s.X == null && s.Width == null;
            if (all || s.X != null) SetSpot(s, a.X, a.Y);
            if (all || s.Width != null)
            {
                (s.Width, s.Height) = (a.Width, a.Height);
                Plain(s, StepNumbers.Width, StepNumbers.Height);
            }
        });
        void Capture()
        {
            // With no window chosen yet, it is the one that was put in its place just now.
            if (string.IsNullOrWhiteSpace(s.Target) && string.IsNullOrWhiteSpace(s.Title) && Windows.Chosen("", "") is { } front) s.Target = front.Program;
            if (Now(s) is var now && _model.Desktop?.WindowArea(now.Target ?? "", now.Title ?? "") is { } a)
            {
                Take(a);
                _result.Text = $"Captured: {a.X}, {a.Y}, {a.Width} x {a.Height}.";
            }
            else _result.Text = "No such window is open, or it is minimized.";
        }
        _onCapture.Add(Capture);
        var capture = Ui.Button("Capture", Capture, "Remembers where the window is now and how big it is");
        capture.Classes.Add("accent");
        parts.Insert(1, Ui.Column(Hint("Put the window where you want it and press Capture, or F2. The macro then takes it there every time. With no program and title, the macro moves the window that is in front."), Ui.Row(capture,
            Ui.Button("Draw the area", async () => { if (await ScreenPick.Area(this, _model) is var (a, _)) Take(a); }, "Drag over the place on the screen where the window should be"))));
        return [.. parts];
    }

    Control[] ChangeWindow(MacroStep s)
    {
        var change = s.Change ?? WindowChange.Minimize;
        Control[] what = change switch
        {
            WindowChange.OnTop => [TurnTo(s, ("Always on top", "Not on top any more"))],
            WindowChange.SeeThrough =>
            [
                Field("Change it to", Pick<Turn>([("The other way", Turn.Toggle), ("See-through", Turn.On), ("Solid again", Turn.Off)], s.Turn ?? Turn.Toggle, v => Redraw(() => s.Turn = v == Turn.Toggle ? null : v))),
                .. s.Turn == Turn.Off ? Array.Empty<Control>() :
                    [Ui.Row(new TextBlock { Text = "See-through" }, Num(s, StepNumbers.Count, s.Count ?? IDesktop.UsualSeeThrough, 1, IDesktop.MostSeeThrough, 5, v => s.Count = v), Ui.Hint("% (more = shows more of what is behind)"))]
            ],
            _ => [Pick<WindowChange>([("Minimize", WindowChange.Minimize), ("Maximize", WindowChange.Maximize), ("Restore", WindowChange.Restore)], change, v => s.Change = v),
                Hint("Restore brings a minimized window back, and a maximized one to its usual size.")]
        };
        return
        [
            Frame("What to do", [.. what,
                .. change is WindowChange.OnTop or WindowChange.SeeThrough ? [Hint("It stays so until a macro changes it back or the window is closed, also when DeviceMacro closes.")] : Array.Empty<Control>()]),
            Frame("Window", [.. Window(s), Hint("With no program and title, it is the window that is in front.")]),
            Test("Test", () =>
            {
                var now = Now(s);
                _model.Desktop?.ChangeWindow(now.Target ?? "", now.Title ?? "", now.Change ?? WindowChange.Minimize, now.Turn ?? Turn.Toggle, now.Count ?? IDesktop.UsualSeeThrough);
                _result.Text = "Done.";
            })
        ];
    }

    void PlaceNow(MacroStep s)
    {
        s = Now(s);
        _model.Desktop?.PlaceWindow(s.Target ?? "", s.Title ?? "", s.X, s.Y, s.Width, s.Height);
        _result.Text = "Done.";
    }

    Control Program(MacroStep s)
    {
        var program = Box(s.Target, "Such as chrome.exe", v => s.Target = v, 240);
        return Field("Program", Fillable(program, PickWindow(w => program.Text = w.Program)));
    }

    // --- text --------------------------------------------------------------------------

    static readonly string[] Dates = ["", "yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy", "MM/dd/yyyy", "d MMMM yyyy", "MMMM d, yyyy", "dddd"];
    static readonly string[] Times = ["", "HH:mm", "HH:mm:ss", "HH.mm", "h:mm tt", "h:mm:ss tt"];

    static Control DateFormat(MacroStep s, string shows = "Types this now")
    {
        string now = s.Format ?? "";
        string time = Times.Where(t => t.Length > 0 && now.EndsWith(t)).MaxBy(t => t.Length) ?? "";
        string date = Dates.FirstOrDefault(d => d == now[..^time.Length].TrimEnd()) ?? "";
        var shown = new TextBlock { FontSize = 18, FontWeight = FontWeight.SemiBold };
        void Show()
        {
            s.Format = $"{date} {time}".Trim();
            shown.Text = s.Format.Length == 0 ? "Choose the date, the time or both" : Now(s.Format);
        }
        static string Now(string f) => DateTime.Now.ToString(f, System.Globalization.CultureInfo.InvariantCulture);
        Control Part(string name, string[] formats, string chosen, Action<string> set)
        {
            var list = Ui.Choice(formats.Skip(1).Select(f => (f.EndsWith("tt") ? $"{Now(f)} (12 h)" : f.StartsWith('H') ? $"{Now(f)} (24 h)" : Now(f), f)), chosen.Length > 0 ? chosen : formats[1], v => { set(v); Show(); });
            list.IsEnabled = chosen.Length > 0;
            list.Width = 220;
            var on = new CheckBox { Content = name, IsChecked = chosen.Length > 0, Width = 80 };
            on.IsCheckedChanged += (_, _) =>
            {
                list.IsEnabled = on.IsChecked == true;
                set(on.IsChecked == true ? formats[1 + Math.Max(0, list.SelectedIndex)] : "");
                Show();
            };
            return Ui.Row(on, list);
        }
        Show();
        return Ui.Column(Part("Date", Dates, date, v => date = v), Part("Time", Times, time, v => time = v), Field(shows, shown));
    }

    // --- colors and images -------------------------------------------------------------

    Control ColorChoice(MacroStep s, bool withSpot)
    {
        var patch = new Border { Width = 70, Height = 32, CornerRadius = new CornerRadius(4), BorderBrush = Ui.Muted, BorderThickness = new Thickness(1) };
        void Show() => patch.Background = Rgb.TryParse(s.Color, out var c) ? new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)) : null;
        var code = Box(s.Color, "#RRGGBB", v => { s.Color = v.Trim(); Show(); }, 110);
        Show();
        var pick = Ui.Button("Pick a color", async () =>
        {
            if (await ScreenPick.Color(this, _model) is not var (x, y, color)) return;
            Redraw(() =>
            {
                s.Color = color.ToHex();
                // The spot comes along where it matters. It is a place on the screen.
                if (!withSpot) return;
                SetSpot(s, x, y);
                s.InWindow = null;
            });
        }, "Shows the color and the coordinates under the mouse until you press F2");
        Avalonia.Automation.AutomationProperties.SetName(code, "Color");
        return ByVariable(s, StepWords.Color, "color", "It must have a color like #FF0000. Choose a color saves one like that.", () => Ui.Row(code, patch, pick));
    }

    Control ColorThreshold(MacroStep s) =>
        Ui.Row(new TextBlock { Text = "Threshold Level" }, Num(s, StepNumbers.Tolerance, s.Tolerance ?? 0, 0, 255, 1, v => s.Tolerance = v), Ui.Hint("0 is identical. Bigger allows colors that differ more."));

    /// <summary>Whether the image may be smaller or bigger on the screen than in the step.</summary>
    Control[] Sizes(MacroStep s)
    {
        if (s.Area == SearchArea.Place) return [Hint("The image must be the same size as on the screen. To find other sizes too, search in more than the coordinate.")];
        var any = new CheckBox { Content = "Find it in other sizes too", IsChecked = s.AnySize == true };
        any.IsCheckedChanged += (_, _) => Redraw(() => s.AnySize = any.IsChecked == true ? true : null);
        if (s.AnySize != true) return [any, Hint("Without this the image must be the same size as on the screen. Turn it on if the image changes its size, or if Windows or the program is used with another scaling or zoom.")];
        return
        [
            any,
            Ui.Row(new TextBlock { Text = "At least" }, Num(s, StepNumbers.Alike, s.Alike ?? SizeSearch.UsualAlike, SizeSearch.LeastAlike, 99, 1, v => s.Alike = v == SizeSearch.UsualAlike ? null : v), Ui.Hint("% alike. Smaller finds more, but also more that is wrong.")),
            Hint($"Finds sizes from {SizeSearch.Smallest * 100:0} % to {SizeSearch.Largest * 100:0} %. Looking takes longer than for one size, so choose a small area if you can. Test tells how alike the image is.")
        ];
    }

    Control[] AreaChoice(MacroStep s, bool withPlace, string label = "Search in", bool drawn = false)
    {
        var now = s.Area ?? SearchArea.Screen;
        (string, SearchArea)[] all = [("The whole screen", SearchArea.Screen), ("The active window", SearchArea.Window), ("A chosen area", SearchArea.Region), .. withPlace ? [("Only the coordinate", SearchArea.Place)] : Array.Empty<(string, SearchArea)>()];
        if (drawn) all = [.. all, ("User capture", SearchArea.Drawn)];
        var list = Ui.Choice<SearchArea>(all, now, v => Redraw(() =>
        {
            s.Area = v;
            if (v == SearchArea.Region) s.Region ??= [0, 0, 400, 300];
            // Only drawing takes time. Without a limit a macro would wait for somebody who has left.
            if (drawn) s.TimeoutMs = v == SearchArea.Drawn ? s.TimeoutMs ?? 30_000 : null;
            // The other areas of a screenshot have nothing to give up, and a label left behind would be looked for.
            if (s.Kind is StepKind.Screenshot or StepKind.RecordScreen && v != SearchArea.Drawn) (s.GoOn, s.Label, s.LateBranch) = (null, null, null);
        }));
        list.HorizontalAlignment = HorizontalAlignment.Left;
        Avalonia.Automation.AutomationProperties.SetName(list, label);
        if (now == SearchArea.Place) return [list, Coordinates(s)];
        if (now == SearchArea.Drawn) return [list, Hint("When the macro comes to this step, the screen goes darker and you drag over the area with the left mouse button held down. Esc or a right click gives up.")];
        if (now != SearchArea.Region) return [list];
        var r = s.Region ??= [0, 0, 400, 300];
        bool variables = _areaVariables ?? StepNumbers.Any(s, StepNumbers.Region);
        var way = Pick<bool>([("Manual", false), ("Variable", true)], variables, v => Redraw(() =>
        {
            _areaVariables = v;
            Plain(s, StepNumbers.Region);
            if (v && TogetherInVariables(_sides) is [.., var last]) TakeArea(s, last);
        }));
        if (variables) return [list, way, .. FromVariables(s, _sides, "such as Find an object with Save variable and its area", v => TakeArea(s, v),
            [.. new[] { "Left", "Top", "Width", "Height" }.Index().Select(n => (n.Item, StepNumbers.Region[n.Index], r[n.Index]))]), Hint("The area is read from the variables when the macro comes to this step.")];
        var row = Ui.Row();
        foreach (var (i, name) in new[] { "Left", "Top", "Width", "Height" }.Index())
        {
            var n = Num(s, StepNumbers.Region[i], r[i], i < 2 ? -100_000 : 1, 100_000, 10, v => r[i] = v);
            n.Narrow(118);
            row.Children.Add(Field(name, n));
        }
        var capture = Ui.Button("Capture", async () => { if (await ScreenPick.Area(this, _model) is var (a, _)) Redraw(() =>
        {
            s.Region = [a.X, a.Y, a.Width, a.Height];
            Plain(s, StepNumbers.Region);
        }); }, "Drag over the area on the screen");
        return [list, way, row, capture];
    }

    /// <summary>The person chose that the area comes from variables, or that it does not. Null is as the step has it.</summary>
    bool? _areaVariables;

    static readonly string[] _sides = ["_left", "_top", "_width", "_height"];

    /// <summary>The names in front of variables that belong together, such as "object" for {object_left} and the other three of an area.</summary>
    List<string> TogetherInVariables(params string[] ends) =>
        [.. _variables.Where(v => v.Name.EndsWith(ends[0], StringComparison.OrdinalIgnoreCase)).Select(v => v.Name[..^ends[0].Length]).Where(n => ends.All(e => _variables.Any(v => string.Equals(v.Name, n + e, StringComparison.OrdinalIgnoreCase))))];

    static void TakeArea(MacroStep s, string name)
    {
        for (int i = 0; i < 4; i++) StepNumbers.Set(s, StepNumbers.Region[i], $"{{{name}{_sides[i]}}}");
    }

    /// <summary>A variable for each number. One without a variable keeps its number.</summary>
    /// <param name="ends">The ends of the names that can be taken together, in the order of the numbers.</param>
    /// <param name="such">A step that makes such variables.</param>
    Control[] FromVariables(MacroStep s, string[] ends, string such, Action<string> take, params (string Name, string Number, int Now)[] numbers)
    {
        if (_variables.Count == 0 && !StepNumbers.Any(s, [.. numbers.Select(n => n.Number)]))
            return [Hint($"There are no variables yet. Add a step {such}, or Variables > Create or set a variable, and choose them here after that.")];
        List<Control> all = [];
        if (TogetherInVariables(ends) is { Count: > 0 } together)
        {
            string? now = together.Find(a => numbers.Zip(ends).All(e => string.Equals(StepNumbers.Of(s, e.First.Number), $"{{{a}{e.Second}}}", StringComparison.OrdinalIgnoreCase)));
            all.Add(Field(ends.Length == 2 ? "Take both from" : "Take all from", Ui.Choice([.. now == null ? new[] { ("Chosen one by one", (string?)null) } : [],
                .. together.Select(a => ($"{a}{string.Join(", ", ends[..^1])} and {ends[^1]}", (string?)a))], now, v => { if (v != null) Redraw(() => take(v)); })));
        }
        var row = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 12, RowSpacing = 8, RowDefinitions = new("Auto,Auto"), HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (i, (name, number, value)) in numbers.Index())
        {
            string? now = StepNumbers.Of(s, number);
            List<(string, string?)> choices = [($"{value} (a number)", null), .. _variables.Select(v => (v.ToString(), (string?)$"{{{v.Name}}}"))];
            // A calculation, or a variable whose step has been deleted, stays in sight.
            if (now != null)
            {
                string? known = choices.Select(c => c.Item2).FirstOrDefault(c => string.Equals(c, now, StringComparison.OrdinalIgnoreCase));
                if (known == null) choices.Add((now, now));
                else now = known;
            }
            var list = Ui.Choice(choices, now, v => Redraw(() => StepNumbers.Set(s, number, v)));
            list.Width = 230;
            Avalonia.Automation.AutomationProperties.SetName(list, name);
            var field = Field(name, list);
            (field[Grid.RowProperty], field[Grid.ColumnProperty]) = (i / 2, i % 2);
            row.Children.Add(field);
        }
        all.Add(row);
        return [.. all];
    }

    /// <summary>The picture that smart recording took of the button.</summary>
    Control[] ClickPicture(MacroStep s)
    {
        if (s.Image == null || s.Kind == StepKind.MouseUp || Picture.Parse(s.Image) is not { } picture) return [];
        var gone = Ui.Button("Remove the picture", () => Redraw(() => (s.Image, s.Aim, s.Tolerance, s.TimeoutMs, s.GoOn) = (null, null, null, null, null)), "The click then always goes to its spot");
        return
        [
            Frame("Find the button by its picture",
                Ui.Row(StepPicture.Shown(ScreenPick.ToBitmap(picture), 200, 100), gone),
                Hint("The macro looks at the spot first, and then all over the screen."),
                ColorThreshold(s),
                Ui.Row(new TextBlock { Text = "Look for it for" }, Ui.Number((s.TimeoutMs ?? 0) / 1000, 1, 3600, 1, v => s.TimeoutMs = v * 1000), Ui.Hint("seconds")),
                Field("If it is not found", Ui.Choice<bool>([("Click the recorded spot", true), ("Stop the macro", false)], s.GoOn == true, v => s.GoOn = v ? true : null)))
        ];
    }

    Control ImageChoice(MacroStep s)
    {
        string? path = StepWords.Of(s, StepWords.Image);
        if (!_inMacro && path == null) return ImageByHand(s);
        var way = Pick<bool>([("Manual", false), ("Variable", true)], path != null, v => Redraw(() => StepWords.Set(s, StepWords.Image, v ? _variables.Any(x => x.Name == "screenshot_file") ? "{screenshot_file}" : "" : null)));
        if (path == null) return Ui.Column(way, ImageByHand(s));
        return Ui.Column(way, Field("Image file", Path(path, v => StepWords.Set(s, StepWords.Image, v), "Choose an image", types: new("Images") { Patterns = DeckPainter.Types }, watermark: "Such as {screenshot_file}")),
            Hint($"The file is read every time the macro comes to this step, and all of the image is looked for. It can be at most {Picture.MostSide} pixels wide and high."));
    }

    Control ImageByHand(MacroStep s)
    {
        var picture = Picture.Parse(s.Image);
        Control preview;
        if (picture == null) preview = new Border
        {
            Width = 280, Height = 190, Background = Ui.Line, CornerRadius = new CornerRadius(4),
            Child = new TextBlock { Text = "No image yet", Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        else
        {
            var view = new FrameView(picture, picture.FrameOf(s.Frame));
            var size = new TextBlock { Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center };
            var whole = Ui.Button("Whole image", () => view.Set(view.Whole), "Puts the frame around all of the image");
            void Show()
            {
                size.Text = $"Looks for {view.Frame.Width} x {view.Frame.Height} pixels";
                whole.IsEnabled = view.Frame != view.Whole;
            }
            view.Changed += f =>
            {
                s.Frame = f == view.Whole ? null : [f.X, f.Y, f.Width, f.Height];
                Show();
            };
            Show();
            preview = Ui.Column(view, Ui.Row(whole, size));
        }
        var capture = Ui.Button("Capture", async () =>
        {
            if (await ScreenPick.Area(this, _model) is not var (a, p)) return;
            if (Math.Max(p.Width, p.Height) > Picture.MostSide)
            {
                _result.Text = $"That area is too big. The image can be at most {Picture.MostSide} pixels wide and high.";
                return;
            }
            Redraw(() =>
            {
                (s.Image, s.Frame) = (p.ToText(), null);
                if (s.Kind is not (StepKind.IfImage or StepKind.WaitImage)) return;
                SetSpot(s, a.X, a.Y);
                s.InWindow = null;
            });
        });
        var file = Ui.Button("Choose a file", async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "Choose an image", FileTypeFilter = [new("Images") { Patterns = DeckPainter.Types }] });
            if (files is [var f, ..]) UseImage(f.TryGetLocalPath() ?? f.Name);
        }, "PNG, JPG, BMP, GIF, WebP or ICO");
        var hint = Hint("Press Capture, then hold the left mouse button and drag over the area on the screen, or choose an image file. Small images are found fastest. Only the part inside the red frame is looked for: drag its edges, or drag it to move it.");
        hint.MaxWidth = 240;
        return Ui.Row(preview, Ui.Column(Ui.Row(capture, file), hint));
    }

    /// <summary>Takes a copy of the image in the file into the step.</summary>
    public void UseImage(string path)
    {
        try
        {
            var picture = ImageFile.Read(path);
            Redraw(() =>
            {
                // The image of a REPEAT IF belongs to its condition.
                var s = Step.If ?? Step;
                (s.Image, s.Frame) = (picture.ToText(), null);
                StepWords.Set(s, StepWords.Image, null);
                // A file does not tell where the image is, as a capture does.
                if (s is { Area: SearchArea.Place, X: null, Y: null }) s.Area = SearchArea.Screen;
            });
            _result.Text = System.IO.Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" ? "JPG changes the colors a little. If the image is not found, make Threshold Level bigger." : "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { _result.Text = e.Message; }
    }

    static Control[] TextChoice(MacroStep s) =>
    [
        new TextList(s.Texts, v => s.Texts = v),
        Hint("One of them is enough. If many are on the screen, the one that is highest in this list counts. Move a text with the arrows or by dragging. Capital letters make no difference."),
        Check("Whole words only, so that \"OK\" is not found in \"Book\"", s.WholeWords, v => s.WholeWords = v)
    ];

    Control ToText(MacroStep s) => Found(s, "text", "If the text is in many places", NumberVariable(s, "text_count"), FoundVariable(s, "text"));

    static Control OneOfMany(MacroStep s, string label) => Ui.Row(new TextBlock { Text = label }, Ui.Choice(MacroText.Places, s.Which ?? WhichPlace.Top, v => s.Which = v == WhichPlace.Top ? null : v));

    Control[] ScanParts(MacroStep s) =>
    [
        Frame("Where to search", [.. AreaChoice(s, false), OneCode(s)]), Found(s, "code"), Frame("Save", SaveChoice(s)), Limit(s, "If it is not found"), Test("Test", ScanNow)
    ];

    static Control OneCode(MacroStep s) =>
        Ui.Row(new TextBlock { Text = "If there are many codes, take" }, Ui.Choice(MacroText.Places.Where(p => p.Value != WhichPlace.None), s.Which ?? WhichPlace.Top, v => s.Which = v == WhichPlace.Top ? null : v));

    Control[] IfCodeParts(MacroStep s) =>
    [
        Frame("What to look for",
        [
        Field("Look for", Ui.Choice<TextTest?>([("Any barcode or QR code", null), ("A code that says exactly", TextTest.Equals), ("A code that contains", TextTest.Contains)], s.Test, v => Redraw(() => s.Test = v))),
        .. s.Test == null ? Array.Empty<Control>() : [Fillable(Lines(s.Text, v => s.Text = v))],
        ]),
        Frame("Where to search", [.. AreaChoice(s, false), OneCode(s)]), Found(s, "code", null, SavedTo(s, "Save the content to a variable", "code_text")),
        Test("Test", ScanNow)
    ];

    /// <summary>The part of the screen that a step reads, or "User capture" with its time limit, and what happens when nothing was read.</summary>
    /// <param name="what">What is read, such as "text".</param>
    Control[] AreaToRead(MacroStep s, string label, string what, params Control[] more) =>
    [
        Frame(label, [.. AreaChoice(s, false, label, true), .. more]),
        s.Area == SearchArea.Drawn ? Limit(s, $"If there is no {what}", "When nothing is found, you give up or the time runs out") : Frame($"If there is no {what}", Otherwise(s, "Then"))
    ];

    /// <summary>The area for a test, which the person draws if the step asks for it. Null when they gave up.</summary>
    static async Task<Area?> AreaNow(IDesktop d, MacroStep s) => (s.Area == SearchArea.Drawn ? await d.DrawArea(0, default) : d.AreaOf(s))?.Within(d.Screens());

    Control[] ReadParts(MacroStep s) =>
    [
        .. AreaToRead(s, "Read the text of", "text"),
        Frame("Save", [.. SaveChoice(s, "Save the text to", "ocr_text"), Check("Clean text", s.CleanText, v => s.CleanText = v),
            Hint("Takes out extra spaces and stray marks such as | and \u2022, and joins sentences and words that were cut at the end of a line.")]),
        Test("Test", ReadNow)
    ];

    Control[] FindObjectParts(MacroStep s) =>
    [
        .. ObjectsToFind(s), Found(s, "object", "If there are many", NumberVariable(s, "object_count"), FoundVariable(s, "object")),
        .. s.IsCondition ? Array.Empty<Control>() : [s.Kind == StepKind.WaitObject ? Limit(s, "If it does not happen") : Limit(s, "If it is not found")], .. FirstTime(), Test("Test", FindObjectsNow)
    ];

    /// <summary>What the mouse does and what is saved, each with the choice of its own about which one of many it is.</summary>
    /// <param name="what">What was found. A pixel has no area and only one spot.</param>
    /// <param name="many">The question about which one of many is taken, or null when only one is ever found.</param>
    /// <param name="more">What else goes to a variable, in <see cref="MacroStep.Variable"/>.</param>
    /// <param name="name">The same for <see cref="MacroStep.FoundVariable"/>.</param>
    Control Found(MacroStep s, string what, string? many = null, Control? more = null, Control? name = null)
    {
        var move = Check("Move the mouse", s.MoveThere, v => Redraw(() => s.MoveThere = v));
        List<Control> all = [move];
        if (s.MoveThere == true)
            all.Add(Inside("Move the mouse",
                [.. what == "pixel" ? Array.Empty<Control>() : [new SpotPicker(what, s.AnySpot == true ? null : s.MouseSpot ?? SpotOn.Middle, v => (s.AnySpot, s.MouseSpot) = (v == null ? true : null, v is null or SpotOn.Middle ? null : v), true)],
                .. many == null ? Array.Empty<Control>() : [OneOfMany(s, $"{many}, go to")], Wander(s)]));
        bool saves = s.SpotVariable != null || more != null && MacroVariables.Clean(s.Variable).Length > 0 || s.FoundVariable != null;
        all.Add(Check("Save variable", saves, v => Redraw(() =>
        {
            (s.SpotVariable, s.SavesSpot, s.FoundVariable) = (null, null, null);
            if (more != null) s.Variable = null;
            if (v != true) return;
            MacroVariables.GiveNames(s, _steps, true);
            s.SavedSpot ??= SpotOn.Middle;
        })));
        if (saves)
        {
            // Older macros can have only the number, or the content of a code.
            if (s.SpotVariable == null)
            {
                MacroVariables.GiveNames(s, _steps, true);
                (s.SavesSpot, s.SavesArea) = (false, null);
            }
            all.Add(Inside("Save variable", [.. SavedPlace(s, what, many), .. more == null ? Array.Empty<Control>() : [more], .. name == null ? Array.Empty<Control>() : [name]]));
        }
        return Frame($"When the {what} is found", [.. all]);
    }

    /// <summary>A frame for the settings of a choice, a little to the right under it.</summary>
    static Control Inside(string title, params Control[] parts)
    {
        var frame = Frame(title, parts);
        frame.Margin = new Thickness(28, 0, 0, 0);
        return frame;
    }

    Control[] SavedPlace(MacroStep s, string what, string? many)
    {
        bool moves = s.MoveThere == true;
        // Older macros can save the random spot that the mouse goes to. It stays so until another one is chosen.
        if (!moves || s.AnySpot != true) s.SavedSpot ??= SpotOn.Middle;
        TextBlock spot = Hint(""), area = Hint("");
        void Show()
        {
            string name = MacroVariables.Clean(s.SpotVariable);
            spot.Text = name.Length == 0 ? "Write a name for the variables." : $"{{{name}_x}}, {{{name}_y}}";
            area.Text = name.Length == 0 ? "" : $"{{{name}_left}}, {{{name}_top}}, {{{name}_width}}, {{{name}_height}}";
        }
        var box = Box(s.SpotVariable, $"Such as {what}", v => { s.SpotVariable = MacroVariables.Clean(v); Show(); }, 160);
        Avalonia.Automation.AutomationProperties.SetName(box, "Name of the variables");
        Show();
        // The mouse may stay when there are many, but something is always saved.
        if (many != null) s.SavedWhich ??= s.Which is null or WhichPlace.None ? WhichPlace.Top : s.Which;
        var which = Ui.Row(new TextBlock { Text = $"{many}, take the variables from" }, Ui.Choice(MacroText.Places.Where(p => p.Value != WhichPlace.None), s.SavedWhich ?? WhichPlace.Top, v => s.SavedWhich = v));
        void Needed() => which.IsVisible = many != null && (s.SavesSpot != false || s.SavesArea == true);
        Needed();
        if (what == "pixel") return [Field("Name", box), spot];
        return
        [
            Field("Name", box),
            Unfold(Check("X and Y", s.SavesSpot != false, v => { s.SavesSpot = v == true ? null : false; Needed(); }), spot,
                new SpotPicker(what, s.SavedSpot, v => s.SavedSpot = v)),
            Unfold(Check($"{char.ToUpperInvariant(what[0])}{what[1..]} area", s.SavesArea, v => { s.SavesArea = v; Needed(); }), area, Hint("The left and top edges, the width and the height in pixels.")),
            which
        ];
    }

    Control[] ObjectsToFind(MacroStep s, string? hint = null) =>
    [
        Frame("Objects to look for", [new ObjectPicker(s.Texts, v => s.Texts = v), .. hint == null ? Array.Empty<Control>() : [Hint(hint)], Sureness(s)]),
        Frame("Where to search", AreaChoice(s, false))
    ];

    Control[] WaitObjectParts(MacroStep s)
    {
        var until = Field("Wait until", Ui.Choice<bool>([("The object appears", false), ("The object is gone", true)], s.Not == true, v => Redraw(() =>
        {
            // What has gone has no place and no number.
            (s.Not, s.MoveThere, s.SpotVariable, s.Variable) = (v ? true : null, null, null, null);
        })));
        if (s.Not != true) return [until, .. FindObjectParts(s)];
        return [until, .. ObjectsToFind(s, "If you tick many, the macro goes on when none of them is there."), Limit(s, "If it does not happen"), .. FirstTime(), Test("Test", FindObjectsNow)];
    }

    Control[] ScanObjectParts(MacroStep s) =>
    [
        .. AreaToRead(s, "Recognize the objects in", "object", Sureness(s)),
        Frame("Save",
        [
        Field("What to save", Ui.Choice<ObjectList>([("Names and numbers, such as \"horse: 5, person: 1\"", ObjectList.NamesAndNumbers), ("Only the names, such as \"horse, person\"", ObjectList.Names), ("Only how many there are, such as \"6\"", ObjectList.Number)],
            s.Objects ?? ObjectList.NamesAndNumbers, v => s.Objects = v == ObjectList.NamesAndNumbers ? null : v)),
        .. SaveChoice(s, "Save it to", "objects")
        ]),
        Check("Show what was recognized in a window too", s.Tell, v => s.Tell = v), Hint("The macro goes on when you close the window."),
        .. FirstTime(), Test("Test", ScanObjectsNow)
    ];

    Control Sureness(MacroStep s) =>
        Ui.Row(new TextBlock { Text = "At least" }, Num(s, StepNumbers.Sure, s.Sure ?? ScreenObjects.UsualSure, ScreenObjects.LeastSure, 95, 5, v => s.Sure = v == ScreenObjects.UsualSure ? null : v), Ui.Hint("% sure. Smaller finds more, but also more that is wrong."));

    /// <summary>The variable that gets how many objects were found.</summary>
    Control NumberVariable(MacroStep s, string usual) => OwnVariable("Save how many there are to a variable", "Name of the variable for the number", usual, s.Variable, v => s.Variable = v);

    /// <summary>The variable that gets which of the texts or objects in the list was found.</summary>
    Control FoundVariable(MacroStep s, string what) => OwnVariable($"Save which {what} was found to a variable", $"Name of the variable for the found {what}", $"found_{what}", s.FoundVariable, v => s.FoundVariable = v);

    Control OwnVariable(string text, string label, string usual, string? now, Action<string?> set)
    {
        var on = new CheckBox { Content = text, IsChecked = now != null };
        var name = Box(now, $"Such as {usual}", v => { if (on.IsChecked == true) set(MacroVariables.Clean(v)); }, 160);
        Avalonia.Automation.AutomationProperties.SetName(name, label);
        name.IsVisible = now != null;
        on.IsCheckedChanged += (_, _) =>
        {
            string? wish = on.IsChecked == true ? MacroVariables.Free(usual, MacroVariables.Of(_steps)) : null;
            set(wish);
            name.Text = wish ?? "";
            name.IsVisible = on.IsChecked == true;
        };
        return Ui.Row(on, name);
    }

    static Control[] FirstTime() => [Hint($"Objects are recognized on this computer, and nothing on the screen is sent anywhere. The first use downloads the network for it from GitHub ({ObjectFinder.Megabytes} MB), and Test does that too.")];

    /// <summary>Where what was read goes. The variables come beside the choice, and the settings of a file below it.</summary>
    /// <param name="own">The name of the new variable that is offered first, so that the step does not write over that of another. Null offers the first one there is.</param>
    Control[] SaveChoice(MacroStep s, string label = "Save the content to", string? own = null)
    {
        var now = s.SaveTo ?? SaveTo.Clipboard;
        var to = Field(label, Ui.Choice<SaveTo>([("Clipboard", SaveTo.Clipboard), ("Variable", SaveTo.Variable), ("File", SaveTo.File)], now, v => Redraw(() =>
        {
            // A name that is left behind would stay in the lists of variables.
            (s.SaveTo, s.Variable) = (v, v == SaveTo.Variable ? s.Variable ?? "" : null);
            if (v == SaveTo.Variable && own != null && MacroVariables.Clean(s.Variable).Length == 0) s.Variable = MacroVariables.Free(own, MacroVariables.Of(_steps));
            if (v == SaveTo.File && s.To == null) (s.To, s.Append, s.CreateMissing) = ("", true, true);
        })));
        return now switch
        {
            SaveTo.Variable => [Ui.Row(to, VariableChoice(s))],
            SaveTo.File => [to, .. FileSettings(s)],
            _ => [to]
        };
    }

    Control[] ScreenshotParts(MacroStep s)
    {
        var format = s.SaveAs ?? ShotFormat.Png;
        List<Control> all = [Frame("Take a picture of", AreaChoice(s, false, "Take a picture of", true)),
            .. s.Area == SearchArea.Drawn ? [Limit(s, "If nothing is drawn", "When you give up or the time runs out", Hint("Then no picture is saved."))] : Array.Empty<Control>()],
            file = [Field("Save in this folder", Path(s.To, v => s.To = v, "Choose a folder", true, watermark: _model.Screenshots.Home)),
            Field("File type", Pick(MacroText.ShotFormats, format, v => Redraw(() => s.SaveAs = v)))];
        if (Screenshots.HasQuality(format)) file.Add(Ui.Row(new TextBlock { Text = "Quality" }, Num(s, StepNumbers.Count, s.Count ?? Screenshots.Quality, 1, 100, 5, v => s.Count = v), Ui.Hint("% (smaller makes a smaller file)")));
        file.Add(Field("File name", Fillable(Box(s.Text, "", v => s.Text = v, 300))));
        file.Add(Field("Add to file name", Ui.Choice(MacroText.ShotNames, s.Naming ?? ShotName.DateTime, v => s.Naming = v)));
        file.Add(Hint("A file that is there already is never replaced."));
        if (_inMacro) file.Add(Saves(s, "Other steps can use it, such as Copy, move or delete a file.", ("", "the folder and name of the saved picture")));
        var after = s.Shot ?? ShotAfter.Save;
        List<Control> then = [Field("What to do", Pick<ShotAfter>([("Save file", ShotAfter.Save), ("Open ImageMacro", ShotAfter.Open), ("Save file and open ImageMacro", ShotAfter.SaveAndOpen)], after,
            v => Redraw(() => (s.Shot, s.Variable) = (v == ShotAfter.Save ? null : v, v == ShotAfter.Open ? null : s.Variable))))];
        if (after != ShotAfter.Save) then.AddRange(OpenParts(s, "ImageMacro", OpenIn.Tab));
        if (after == ShotAfter.Open) then.Add(Hint("The picture is not saved until you save it in ImageMacro."));
        all.Add(Frame("After the picture", [.. then]));
        if (after != ShotAfter.Open) all.Add(Frame("File", [.. file]));
        all.Add(Test("Test", ShootNow));
        return [.. all];
    }

    /// <summary>How ClipMacro or ImageMacro opens what the step made.</summary>
    Control[] OpenParts(MacroStep s, string part, OpenIn usual) =>
    [
        Ui.Column(Field("Open in", Pick<OpenIn>([("New window", OpenIn.Window), ("Tab", OpenIn.Tab)], s.OpenIn ?? usual, v => Redraw(() => s.OpenIn = v))),
            Hint((s.OpenIn ?? usual) == OpenIn.Tab ? $"A tab comes to the {part} window that was opened last. When only the main window is open, a new window opens." : "Each one gets a window of its own.")),
        Ui.Column(Check("Open as minimized", s.OpensMinimized, v => s.OpensMinimized = v), Hint("The window waits on the taskbar and does not come in front of a game."))
    ];

    enum Recording { StartStop, StartPause, Start, Pause, Stop }

    /// <summary>The inputs and outputs of the computer, once Windows has told them.</summary>
    (List<string> Inputs, List<string> Outputs)? _sounds;

    async Task FindSounds()
    {
        try { _sounds = await AudioSettings.Find(); }
        catch (Exception e)
        {
            _sounds = ([], []);
            Log.Write($"The sound devices could not be read: {e.Message}");
        }
    }

    /// <summary>How long a recording is at first when it ends by itself.</summary>
    const int UsualRecording = 60_000;

    Control[] RecordParts(MacroStep s)
    {
        var now = s.Pauses == true ? s.Turn == Turn.On ? Recording.Pause : Recording.StartPause : s.Turn switch { Turn.On => Recording.Start, Turn.Off => Recording.Stop, _ => Recording.StartStop };
        // Only filled in again, because drawing the whole window anew would take the focus from what is being written.
        var place = new ContentControl();
        void ShowDevices() => place.Content = AudioSettings.Recorded(_sounds?.Inputs ?? [], _sounds?.Outputs ?? [], s.Device, s.Playing == true,
            now is Recording.Stop or Recording.Pause ? "Every recording that is running" : "Same as in ClipMacro's audio settings", (device, playing) => (s.Device, s.Playing) = (device, playing ? true : null));
        ShowDevices();
        if (_sounds == null) _ = Load();
        async Task Load()
        {
            await FindSounds();
            ShowDevices();
        }
        List<(string, Recording)> ways = [("Start", Recording.Start), ("Pause", Recording.Pause), ("Stop", Recording.Stop)];
        // These two are for the buttons of the devices. A step from version 0.38 or older can have them, and keeps its own until another is chosen.
        if (now == Recording.StartStop) ways.Insert(0, ("Start / Stop", now));
        if (now == Recording.StartPause) ways.Insert(0, ("Start / Pause", now));
        // A button has got its way from the menu already.
        List<Control> all = !_inMacro ? [] :
        [
            Field("What to do", Pick<Recording>([.. ways], now, v => Redraw(() =>
            {
                (s.Turn, s.Pauses) = (v switch { Recording.Start or Recording.Pause => Turn.On, Recording.Stop => Turn.Off, _ => null }, v is Recording.Pause or Recording.StartPause ? true : null);
                // The file is there only after the end.
                if (!s.EndsRecording) s.Variable = null;
                if (v != Recording.Start) Untimed();
            })))
        ];
        all.AddRange(
        [
            Hint(!_inMacro ? now switch
            {
                Recording.StartStop => "The first press starts the recording, and the next one stops it.",
                Recording.StartPause => "The first press starts the recording, the next one pauses it, and the one after that goes on with the same recording. A button with Stop recording ends it.",
                Recording.Start => "Starts the recording, or goes on with a paused one. A button with Stop recording ends it.",
                Recording.Pause => "Pauses the recording. A button with Start recording goes on with the same recording, and one with Stop recording ends it.",
                _ => "Ends the recording, also a paused one."
            } : now switch
            {
                Recording.StartStop => "The first time starts the recording, and the next time stops it.",
                Recording.StartPause => "The first time starts the recording, the next one pauses it, and the one after that goes on with the same recording. A Stop step ends it.",
                Recording.Start when s.RecordsFor => "Starts the recording, or goes on with a paused one. The macro goes on while the recording runs, and no Stop step is needed.",
                Recording.Start => "Starts the recording, or goes on with a paused one. The macro goes on while the recording runs. If the macro has a Stop step, the recording also ends when the macro ends or is stopped. Without one it goes on until you stop it.",
                Recording.Pause => "Pauses the recording. A Start step goes on with the same recording, and a Stop step ends it.",
                _ => "Ends the recording, also a paused one."
            }),
            Field(now switch { Recording.Stop => "Stop the recording of", Recording.Pause => "Pause the recording of", _ => "Record from" }, place)
        ]);
        void Untimed()
        {
            s.Ms = null;
            Plain(s, StepNumbers.Ms);
        }
        if (now == Recording.Start)
        {
            var timed = Check("Stop by itself after a time", s.RecordsFor, v => Redraw(() =>
            {
                if (v == true) s.Ms = UsualRecording;
                else
                {
                    Untimed();
                    s.After = null;
                }
                s.Variable = null;
            }));
            all.Add(!s.RecordsFor ? timed : Frame("How long", timed, Time(s, s.Ms ?? UsualRecording, v => s.Ms = Math.Max(1, v), (int)ClipRecorder.Longest.TotalMilliseconds),
                Hint($"The recording lasts this long{(_inMacro ? ", also when the macro ends or is stopped before that" : "")}. Pauses of the recording do not count. At most one hour. A {(_inMacro ? "Stop step" : "button with Stop recording")} can still end it sooner.")));
        }
        if (now is not (Recording.Stop or Recording.Pause)) all.Add(Hint($"Many devices can be recorded at the same time, each with a {(_inMacro ? "step" : "button")} of its own."));
        if (s.EndsRecording)
        {
            // A step from an older version is shown as what it is closest to.
            var after = s.After ??= ClipAfter.Open;
            List<Control> end = [];
            end.Add(Field("What to do", Pick<ClipAfter>([("Save file", ClipAfter.Save), ("Open ClipMacro", ClipAfter.Open), ("Save file and open ClipMacro", ClipAfter.SaveAndOpen)], after, v => Redraw(() => (s.After, s.Variable) = (v, v == ClipAfter.Open ? null : s.Variable)))));
            var fixes = Ui.Column([.. MacroText.SoundFixNames.Select(f => Check(f.Name, s.Fixes?.Contains(f.Value), v =>
            {
                List<SoundFix> chosen = [.. (s.Fixes ?? []).Where(x => x != f.Value), .. v == true ? new[] { f.Value } : []];
                s.Fixes = chosen.Count > 0 ? chosen : null;
            }))]);
            fixes.Spacing = 2;
            if (after != ClipAfter.Save) end.AddRange(OpenParts(s, "ClipMacro", OpenIn.Window));
            if (after == ClipAfter.Open)
                end.AddRange([Field("Do these when it opens", fixes), Hint("The recording is not saved until you save it in ClipMacro, and Undo brings it back as it was before these. You can start another recording while the earlier ones stay open.")]);
            else
                end.AddRange([Field("Save in this folder", Path(s.To, v => s.To = v, "Choose a folder", true, watermark: _model.ClipFolder)),
                    Field("File type", Pick(MacroText.SoundFormats, s.SoundAs ?? SoundFormat.Wav, v => s.SoundAs = v)), Field("Before saving", fixes),
                    Hint("The file is named by the date and time, and a file that is there already is never replaced."),
                    .. _inMacro && now != Recording.Start ? [Saves(s, "Other steps can use it, such as Copy, move or delete a file.", ("", "the folder and name of the saved recording"))] : Array.Empty<Control>()]);
            all.Add(Frame("When it stops", [.. end]));
        }
        if (now is not (Recording.Stop or Recording.Pause)) all.Add(Hint("Mono or stereo, the quality, the length and sound activation come from the audio settings of ClipMacro."));
        return [.. all];
    }

    Control[] RecordScreenParts(MacroStep s)
    {
        var now = s.Pauses == true ? s.Turn == Turn.On ? Recording.Pause : Recording.StartPause : s.Turn switch { Turn.On => Recording.Start, Turn.Off => Recording.Stop, _ => Recording.StartStop };
        List<(string, Recording)> ways = [("Start / Stop", Recording.StartStop), ("Start", Recording.Start), ("Pause", Recording.Pause), ("Start / Pause", Recording.StartPause), ("Stop", Recording.Stop)];
        List<Control> all = [Field("What to do", Pick<Recording>([.. ways], now, v => Redraw(() =>
        {
            (s.Turn, s.Pauses) = (v switch { Recording.Start or Recording.Pause => Turn.On, Recording.Stop => Turn.Off, _ => null }, v is Recording.Pause or Recording.StartPause ? true : null);
            if (!s.EndsRecording) (s.Shot, s.OpensMinimized, s.Variable) = (null, null, null);
            if (!Starts(v)) (s.Area, s.Region, s.Count, s.TimeoutMs, s.GoOn, s.Label, s.LateBranch, s.To) = (null, null, null, null, null, null, null, null);
            else s.Area ??= SearchArea.Screen;
        }))), Hint(now switch
        {
            Recording.StartStop => "The first time starts the recording, and the next time stops it.",
            Recording.StartPause => "The first time starts the recording, the next one pauses it, and the one after that goes on with the same recording.",
            Recording.Start => "Starts the recording, or goes on with a paused one. Something else must stop it: a Stop step, a button or the small bar in the corner of the screen.",
            Recording.Pause => "Pauses the recording. Start goes on with the same recording.",
            _ => "Ends the recording, also a paused one, and goes on when the video is ready."
        })];
        static bool Starts(Recording r) => r is Recording.StartStop or Recording.StartPause or Recording.Start;
        if (Starts(now))
        {
            List<Control> what = [.. AreaChoice(s, false, "Record", true)];
            int screens = _model.ScreenRecorder?.Eyes.Screens().Count ?? 1;
            if (s.Area is null or SearchArea.Screen && (screens > 1 || s.Count != null))
                what.Add(Field("Which screen", Ui.Choice<int?>([("The one with the mouse", null), .. Enumerable.Range(1, Math.Max(screens, s.Count ?? 1)).Select(i => ($"Screen {i} from the left", (int?)i)), ("All screens", 0)], s.Count, v => s.Count = v)));
            if (s.Area == SearchArea.Window) what.Add(Hint("The recording follows the window when it moves. What is on top of it shows too."));
            all.Add(Frame("Record", [.. what]));
            if (s.Area == SearchArea.Drawn) all.Add(Limit(s, "If nothing is drawn", "When you give up or the time runs out", Hint("Then nothing is recorded.")));
            all.Add(Field("Save in this folder", Path(s.To, v => s.To = v, "Choose a folder", true, watermark: _model.Config.ScreenRecording.Folder ?? Paths.Videos)));
        }
        if (s.EndsRecording)
        {
            List<Control> end = [Check("Open it in VideoMacro", s.Shot == ShotAfter.SaveAndOpen, v => Redraw(() => (s.Shot, s.OpensMinimized) = (v == true ? ShotAfter.SaveAndOpen : null, null)))];
            if (s.Shot == ShotAfter.SaveAndOpen) end.Add(Ui.Column(Check("Open as minimized", s.OpensMinimized, v => s.OpensMinimized = v), Hint("The window waits on the taskbar and does not come in front of a game.")));
            if (_inMacro) end.Add(Saves(s, "Other steps can use it, such as Copy, move or delete a file.", ("", "the folder and name of the saved video")));
            all.Add(Frame("When it stops", [.. end]));
        }
        if (Starts(now)) all.Add(Hint("The sound, the quality and the mouse come from VideoMacro: Add > Record the screen."));
        return [.. all];
    }

    Control[] WaitImageParts(MacroStep s)
    {
        var until = Field("Wait until", Ui.Choice<bool>([("The image appears", false), ("The image is gone", true)], s.Not == true, v => Redraw(() =>
        {
            // What has gone has no place.
            (s.Not, s.MoveThere, s.SpotVariable) = (v ? true : null, null, null);
        })));
        return [until, Frame("Image", [ImageChoice(s), ColorThreshold(s), .. Sizes(s)]), Frame("Where to search", AreaChoice(s, true)), .. s.Not == true ? Array.Empty<Control>() : [Found(s, "image")], Limit(s, "If it does not happen"), Test("Test", FindNow)];
    }

    Control[] WaitFileParts(MacroStep s)
    {
        var what = s.Event ?? FileEvent.Changes;
        var until = Field("Wait until", Ui.Choice<FileEvent>([("The file changes", FileEvent.Changes), ("The file exists", FileEvent.Appears), ("The file is gone", FileEvent.Gone)], what, v => Redraw(() =>
        {
            s.Event = v == FileEvent.Changes ? null : v;
            if (v == FileEvent.Gone) s.Finish = null;
        })));
        return
        [
            Frame("What to wait for",
            [
            until, Field("File or folder", Path(s.Target, v => s.Target = v, "Choose a file")),
            .. what == FileEvent.Gone ? Array.Empty<Control>() : [Check("Wait also until no program writes to it", s.Finish, v => s.Finish = v)],
            .. what == FileEvent.Changes ? [Hint("It changes when it is saved, made or deleted after the macro comes to this step. A folder changes when a file right in it does. If the step before this one clicks, presses keys or starts a program, what that changes counts too.")] : Array.Empty<Control>()
            ]),
            Limit(s, "If it does not happen"), Test("Test for 10 s", WatchNow)
        ];
    }

    Control[] WaitTimeParts(MacroStep s)
    {
        var when = Hint("");
        void Show()
        {
            try
            {
                var (now, step) = (DateTime.Now, Now(s));
                var end = ClockTime.Next(step, now);
                string day = end.Date == now.Date ? "today" : end.Date == now.Date.AddDays(1) ? "tomorrow" : end.ToString("'on' dddd, yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                when.Text = end == now ? $"That time has passed{(step.On == DaysOf.Date ? "" : " today")}, so now the macro would go on at once."
                    : $"Now it would wait until {end.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)} {day}{(string.IsNullOrEmpty(step.Target) ? "" : " by the clock of this computer")}, which is {MacroTime.Text(Math.Ceiling((end - now).TotalSeconds) * 1000)} from now.";
            }
            catch (InvalidOperationException e) { when.Text = e.Message; }
        }
        var time = Box(s.Text, "Such as 08:30 or 08:30:15", v => { s.Text = v; Show(); }, 220);
        Show();
        bool date = s.On == DaysOf.Date;
        return
        [
            Frame("When", [Field("Clock time", Fillable(time)), .. DayChoice(s, Show), ZoneChoice(s, Show), when]),
            Frame(date ? "If the time has passed" : "If the time has passed today", Ui.Choice<bool>([(date ? "stop the macro, or wait for the next year if the date has no year" : s.On == null ? "wait until tomorrow" : "wait until the next such day", false), ("go on at once", true)], s.GoOn == true, v => { s.GoOn = v ? true : null; Show(); }))
        ];
    }

    Control[] IfTimeParts(MacroStep s) =>
    [
        Frame("Time of day", Ui.Row(Field("From", Box(s.Text, "00:00", v => s.Text = v, 150)), Field("To", Box(s.To, "24:00", v => s.To = v, 150))),
        Hint("Write the times like 08:30, or a variable in braces, such as {time}. Without times the whole day counts. From 22:00 to 06:00 goes over midnight, and the night belongs to the day when it began. At the end time the IF is not true any more.")),
        Frame("Days", [.. DayChoice(s, () => { }), ZoneChoice(s, () => { })]),
        Test("Test", () =>
        {
            try { Say(ClockTime.IsNow(Now(s), DateTime.Now), "Yes, that is so now.", "No, that is not so now."); }
            catch (InvalidOperationException e) { _result.Text = e.Message; }
        })
    ];

    /// <summary>The days that a clock time is for.</summary>
    Control[] DayChoice(MacroStep s, Action changed)
    {
        var kind = Field("Days", Ui.Choice<DaysOf?>([("Every day", null), ("Weekdays that you choose", DaysOf.Weekdays), ("A day of the month", DaysOf.MonthDay), ("A date", DaysOf.Date)], s.On, v => Redraw(() =>
        {
            s.On = v;
            s.Weekdays = v == DaysOf.Weekdays ? [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday] : null;
            s.Title = v switch { DaysOf.MonthDay => "1", DaysOf.Date => DateTime.Now.ToString(Choices.UsualDate, System.Globalization.CultureInfo.InvariantCulture), _ => null };
        })));
        TextBox Day(string watermark) => Box(s.Title, watermark, v => { s.Title = v; changed(); }, 220);
        return s.On switch
        {
            DaysOf.Weekdays => [kind, Ui.Row([.. MacroText.WeekdayNames.Select(w => (Control)Check(w.Name, s.Weekdays?.Contains(w.Value), v =>
            {
                s.Weekdays = [.. MacroText.WeekdayNames.Select(d => d.Value).Where(d => d == w.Value ? v == true : s.Weekdays?.Contains(d) == true)];
                changed();
            }))])],
            DaysOf.MonthDay => [kind, Field("Day of the month", Fillable(Day("Such as 15"))), Hint("31 is the last day of every month.")],
            DaysOf.Date => [kind, Field("Date", Fillable(Day("Such as 2027-01-31"))), Hint("Write it like 2027-01-31 or 31.1.2027. Without a year, such as 24.12., it is every year.")],
            _ => [kind]
        };
    }

    static Control ZoneChoice(MacroStep s, Action changed)
    {
        List<(string, string?)> zones = [("The time zone of this computer", null), .. TimeZoneInfo.GetSystemTimeZones().Select(z => (z.DisplayName, (string?)z.Id))];
        if (!string.IsNullOrEmpty(s.Target) && zones.All(z => z.Item2 != s.Target)) zones.Add((s.Target, s.Target));
        var list = Ui.Choice(zones, string.IsNullOrEmpty(s.Target) ? null : s.Target, v => { s.Target = v; changed(); });
        list.MaxWidth = 460;
        return Field("Time zone", list);
    }

    Control[] ReadZoneParts(MacroStep s) =>
    [
        Field("What is saved", Ui.Choice(ClockTime.ZoneValues.Select(z => ($"{char.ToUpperInvariant(z.Name[0])}{z.Name[1..]}, now {ClockTime.Zone(z.Value)}", z.Value)), s.Format ?? ClockTime.ZoneValues[0].Value, v => s.Format = v)),
        VariableChoice(s, "Save it to the variable"),
        Hint("This is the time zone that is set in Windows. The difference from UTC has summer time in it.")
    ];

    static Control Fade(string text, int? now, Action<int?> set) =>
        Ui.Row(new TextBlock { Text = text, Width = 230 }, Ui.Number(now ?? 0, 0, SoundShape.MostFade, 250, v => set(v > 0 ? v : null)), Ui.Hint("milliseconds"));

    Control[] KeyLight(MacroStep s)
    {
        var what = s.Light ??= LightStep.Color;
        List<Control> all = [Pick<LightStep>([("Change the color", LightStep.Color), ("Flash the whole keyboard", LightStep.Flash), ("Give the usual lights back", LightStep.Back)], what, v => Redraw(() => s.Light = v))];
        if (what != LightStep.Flash) all.Add(Frame("Keys", KeysToLight(s)));
        if (what != LightStep.Back) all.Add(Field("Color", Ui.PickColor(s.Color ??= "#FF0000", v => s.Color = v)));
        if (what == LightStep.Flash) all.Add(Ui.Row(new TextBlock { Text = "Times" }, Ui.Number(s.Count ?? 3, 1, LightPaint.MostFlashes, 1, v => s.Count = v)));
        if (what == LightStep.Color)
        {
            var back = new CheckBox { Content = "Give the usual lights back after a time", IsChecked = s.Ms > 0 };
            var time = Time(s, s.Ms is > 0 and var ms ? ms : 1000, v => { if (back.IsChecked == true) s.Ms = v; });
            back.IsCheckedChanged += (_, _) => s.Ms = back.IsChecked == true ? 1000 : null;
            all.Add(Unfold(back, time));
        }
        all.Add(Hint("Works on the K95 RGB Platinum and the K95 RGB. On other Corsair keyboards all keys have the same color, so only the whole keyboard can change. The macro goes on at once, and the lights that you have chosen stay in the settings."));
        all.Add(Test("Try it now", () =>
        {
            _model.ChangeKeyLights(Now(Step));
            _result.Text = "Done.";
        }));
        return [.. all];
    }

    /// <summary>The whole keyboard, or keys that are clicked in a picture.</summary>
    Control KeysToLight(MacroStep s)
    {
        bool some = s.Texts is { Count: > 0 };
        var picture = new KeyboardView { Width = 640, Height = 225, IsVisible = some };
        picture.SetLayout(_model.Config.IsIso);
        var light = new Lighting { BaseColor = "#30363D" };
        picture.Lighting = () =>
        {
            light.Keys = picture.Selected.ToDictionary(k => k, _ => s.Light == LightStep.Back ? "#FFFFFF" : s.Color ?? "#FF0000");
            return light;
        };
        if (some) picture.Select(s.Texts!);
        var count = Hint("");
        void Show()
        {
            count.IsVisible = picture.IsVisible;
            count.Text = picture.Selected.Count == 0 ? "Click the keys, or drag over them. With Ctrl more are added. With none chosen the whole keyboard changes." : $"{AppModel.Count(picture.Selected.Count, "key")} chosen";
        }
        picture.SelectionChanged += () =>
        {
            s.Texts = picture.IsVisible && picture.Selected.Count > 0 ? [.. picture.Selected] : null;
            Show();
        };
        Show();
        return Ui.Column(Pick<bool>([("Whole keyboard", false), ("Chosen keys", true)], some, v =>
        {
            picture.IsVisible = v;
            s.Texts = v && picture.Selected.Count > 0 ? [.. picture.Selected] : null;
            Show();
        }), picture, count);
    }

    Control[] LightShow(MacroStep s)
    {
        var shows = _model.Config.PadShows;
        if (shows.Count == 0) return [Hint("There is no light show yet. Draw one on the Launchpad's page with Light shows, and choose it here.")];
        if (_model.Config.FindShow(s.Page) == null) s.Page = shows[0].Id;
        bool stops = s.Turn == Turn.Off, forever = s.Count == 0;
        List<Control> all = [Field("Light show", Ui.Choice(shows.Select(x => (x.Name, (string?)x.Id)), s.Page, v => s.Page = v)),
            Pick<Turn?>([("Play, or stop if it plays", null), ("Play", Turn.On), ("Stop", Turn.Off)], s.Turn, v => Redraw(() => s.Turn = v))];
        if (!stops)
        {
            all.Add(Pick<bool>([("So many times", false), ("Until it is stopped", true)], forever, v => Redraw(() => (s.Count, s.Finish) = v ? (0, null) : (1, s.Finish))));
            if (!forever)
            {
                all.Add(Ui.Row(new TextBlock { Text = "Times" }, Ui.Number(s.Count ?? 1, 1, 1000, 1, v => s.Count = v)));
                if (_inMacro) all.Add(Check("Wait until it is over", s.Finish, v => s.Finish = v));
            }
        }
        return [.. all];
    }

    Control[] PadColor(MacroStep s)
    {
        PadEffect? now = s.Color == null ? null : s.Effect ?? PadEffect.Steady;
        List<Control> all = [Ui.Choice<PadEffect?>([("Back to its own look", null), .. MacroText.PadEffects.Select(e => (e.Name, (PadEffect?)e.Value))], now,
            v => Redraw(() => (s.Color, s.Effect) = v == null ? (null, null) : (s.Color ?? "#EF4444", v)))];
        if (now is not (null or PadEffect.Off or PadEffect.Rainbow)) all.Add(Ui.PickColor(s.Color!, v => s.Color = v));
        if (now != null) all.Add(Hint("If the pad looks like this already, it changes back."));
        return [.. all];
    }

    // --- testing -----------------------------------------------------------------------

    const string TestRow = "test";

    Control Test(string name, Action run)
    {
        var row = Ui.Row(Ui.Button(name, () =>
        {
            try { run(); }
            catch (Exception e) { _result.Text = e.Message; }
        }), Result());
        row.Tag = TestRow;
        return row;
    }

    Control Result()
    {
        // The same line is used again when the window is drawn anew.
        (_result.Parent as Panel)?.Children.Remove(_result);
        _result.MaxWidth = 380;
        return _result;
    }

    void Say(bool yes, string so, string not) => _result.Text = yes ? so : not;

    void OpenNow()
    {
        var s = Now(Step);
        _model.OpenForTest(s.Target ?? "", s.Arguments ?? "", s.AsAdmin == true);
        _result.Text = "Opened.";
    }

    void Ask(Func<IDesktop, bool> question, string yes, string no)
    {
        if (_model.Desktop is { } d) Say(question(d), yes, no);
    }

    /// <summary>For questions about the screen, which this window must not cover.</summary>
    async void Behind(Func<IDesktop, bool> question, string yes, string no)
    {
        if (_model.Desktop is not { } d) return;
        try { Say(await ScreenPick.Behind(this, () => Task.Run(() => question(d))), yes, no); }
        catch (Exception e) { _result.Text = e.Message; }
    }

    /// <summary>Waits for the change for a moment, as the macro would.</summary>
    void WatchNow() => AskNow("Waiting for 10 seconds…", async (d, stop) =>
    {
        var s = Now(Step).Copy();
        async Task<string> Look()
        {
            var watch = new ChangeWatch(d, s);
            long start = Environment.TickCount64;
            while (Environment.TickCount64 - start < WatchTime)
            {
                if (watch.Happened()) return $"It happened after {((Environment.TickCount64 - start) / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} seconds.";
                await Task.Delay(100, stop);
            }
            return "It did not happen in 10 seconds.";
        }
        return s.Kind == StepKind.WaitScreen ? await ScreenPick.Behind(this, () => Task.Run(Look, stop)) : await Task.Run(Look, stop);
    });

    const int WatchTime = 10_000;

    async void FindTextNow()
    {
        if (_model.Desktop is not { } d) return;
        try
        {
            var s = Now(Step.If ?? Step).Copy();
            _result.Text = await ScreenPick.Behind(this, () => Task.Run(() =>
            {
                if (d.FindText(s) is { } found)
                {
                    var place = ScreenText.Choose(found.Places, s.Which ?? WhichPlace.Top, d.AreaOf(s), d.MousePosition()) ?? found.Places[0];
                    return $"Found \"{found.Text}\" {(found.Places.Count > 1 ? $"in {found.Places.Count} places, such as" : "at")} {place.Middle.X}, {place.Middle.Y}.";
                }
                // Tells whether the text was misread or is somewhere else.
                string read = string.Join(" / ", d.ReadText(d.AreaOf(s)).Select(l => string.Join(" ", l.Select(w => w.Text))));
                return read.Length == 0 ? "Not found. No text could be read there." : $"Not found. This was read there: {(read.Length > 300 ? read[..300] + "..." : read)}";
            }));
        }
        catch (Exception e) { _result.Text = e.Message; }
    }

    async void ScanNow()
    {
        if (_model.Desktop is not { } d) return;
        try
        {
            var s = Now(Step.If ?? Step).Copy();
            static string Says(ScreenCode c) => c.Text.Length > 300 ? c.Text[..300] + "..." : c.Text;
            _result.Text = await ScreenPick.Behind(this, () => Task.Run(() =>
            {
                if (d.FindCode(s) is { } c) return $"Found {c.Kind} at {c.Area.Middle.X}, {c.Area.Middle.Y}: {Says(c)}";
                // Tells whether there is a code that says something else.
                if (s.Test == null) return "No barcode or QR code was found.";
                s.Test = null;
                return d.FindCode(s) is { } other ? $"Not found. This code is there: {Says(other)}" : "No barcode or QR code was found.";
            }));
        }
        catch (Exception e) { _result.Text = e.Message; }
    }

    async void ReadCodeNow()
    {
        if (_model.Desktop is not { } d) return;
        try
        {
            var s = Now(Step);
            _result.Text = await ScreenPick.Behind(this, async () =>
            {
                if (await AreaNow(d, s) is not { } area) return "No area was drawn.";
                return await Task.Run(() => d.CodeToRead(s, area)) is { } c ? $"Found {c.Kind}: {(c.Text.Length > 300 ? c.Text[..300] + "..." : c.Text)}" : "No barcode or QR code was found.";
            });
        }
        catch (Exception e) { _result.Text = e.Message; }
    }

    async void ReadNow()
    {
        if (_model.Desktop is not { } d) return;
        try
        {
            var s = Now(Step);
            _result.Text = await ScreenPick.Behind(this, async () =>
            {
                if (await AreaNow(d, s) is not { } area) return "No area was drawn.";
                string text = area.IsEmpty ? "" : await Task.Run(() => ScreenText.Of(d.ReadText(area), s.CleanText == true));
                return text.Length == 0 ? "There is no text that could be read." : $"This was read:\n{(text.Length > 300 ? text[..300] + "..." : text)}";
            });
        }
        catch (Exception e) { _result.Text = e.Message; }
    }

    /// <summary>Shows how the download goes, if there is one.</summary>
    Task PrepareObjects(IDesktop d)
    {
        int shown = -1;
        return d.PrepareObjects(part =>
        {
            int percent = (int)(part * 100);
            if (Interlocked.Exchange(ref shown, percent) != percent) Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (shown == percent) _result.Text = $"Downloading the network, only this once: {percent} %"; });
        }, _closed.Token);
    }

    /// <summary>Runs a test of recognizing, with the window out of the way after the download.</summary>
    async void Recognize(Func<IDesktop, MacroStep, Task<string>> test)
    {
        if (_model.Desktop is not { } d) return;
        try
        {
            await PrepareObjects(d);
            var s = Now(Step.If ?? Step).Copy();
            _result.Text = await ScreenPick.Behind(this, () => test(d, s));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { _result.Text = e.Message; }
    }

    void FindObjectsNow() => Recognize((d, s) => Task.Run(() =>
    {
        var area = d.AreaOf(s);
        var all = area.IsEmpty ? [] : d.FindObjects(area);
        List<Area> places = [.. ScreenObjects.Wanted(all, s).Select(o => o.Area)];
        if (places.Count > 0)
        {
            var which = s.MoveThere == true ? s.Which : s.SavedWhich ?? s.Which;
            var place = ScreenText.Choose(places, which ?? WhichPlace.Top, area, d.MousePosition()) ?? places[0];
            return $"Found {places.Count}{(places.Count > 1 ? $". {(which == WhichPlace.None ? "One of them" : "The chosen one")} is" : "")} at {place.Middle.X}, {place.Middle.Y}. Its area: left {place.X}, top {place.Y}, width {place.Width}, height {place.Height}.";
        }
        // Tells whether it was taken for something else.
        return all.Count == 0 ? "Not found. Nothing was recognized there." : $"Not found. This was recognized there: {Surest(all)}";
    }));

    void ScanObjectsNow() => Recognize(async (d, s) =>
    {
        if (await AreaNow(d, s) is not { } area) return "No area was drawn.";
        var all = area.IsEmpty ? [] : await Task.Run(() => d.FindObjects(area));
        List<ScreenObject> sure = [.. ScreenObjects.SureOf(all, s)];
        return sure.Count > 0 ? $"This was recognized: {ScreenObjects.Of(sure, ObjectList.NamesAndNumbers)}" : all.Count == 0 ? "Nothing was recognized." : $"Nothing was recognized surely enough. The nearest: {Surest(all)}";
    });

    static string Surest(IEnumerable<ScreenObject> all) => string.Join(", ", all.OrderByDescending(o => o.Sure).Take(6).Select(o => $"{o.Name} ({o.Sure * 100:0} %)"));

    async void ShootNow()
    {
        if (_model.Desktop is not { } d) return;
        try
        {
            var s = Now(Step).Copy();
            _result.Text = await ScreenPick.Behind(this, async () =>
            {
                Area? drawn = null;
                if (s.Area == SearchArea.Drawn && (drawn = await AreaNow(d, s)) == null) return "No area was drawn.";
                string? file = await Task.Run(() => _model.Screenshots.Take(d, s, drawn));
                return $"{(file != null ? $"Saved {file}" : "")}{(s.Shot == ShotAfter.SaveAndOpen ? ", and " : "")}{(s.Shot is null or ShotAfter.Save ? "" : file != null ? "it opens in ImageMacro" : "The picture opens in ImageMacro")}";
            });
        }
        catch (Exception e) { _result.Text = e.Message; }
    }

    async void FindNow()
    {
        if (_model.Desktop is not { } d) return;
        try
        {
            var s = Now(Step.If ?? Step).Copy();
            if (s.Color != null)
            {
                _result.Text = await ScreenPick.Behind(this, () => Task.Run(() => d.FindPixel(s))) is var (x, y) ? $"Found at {x}, {y}." : "Not found.";
                return;
            }
            var (found, nearest) = await ScreenPick.Behind(this, () => Task.Run(() => d.LookForImage(s)));
            static string How(Likeness l) => $"{Math.Floor(l.Alike * 100):0} % alike and {l.Size * 100:0} % of its size";
            _result.Text = found is { } f ? $"Found at {f.Area.X}, {f.Area.Y}{(s.FindsSizes ? $", {How(f)}" : "")}."
                : nearest is { } n ? $"Not found. The nearest is at {n.Area.X}, {n.Area.Y}, {How(n)}."
                : s.FindsSizes && Picture.Parse(s.Image) is { } p && !SizeSearch.HasShape(p.Cut(p.FrameOf(s.Frame))) ? "Not found. The image is all one color, so it can only be found in its own size." : "Not found.";
        }
        catch (Exception e) { _result.Text = e.Message; }
    }
}
