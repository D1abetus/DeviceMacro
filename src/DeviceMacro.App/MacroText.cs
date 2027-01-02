using DeviceMacro.Core;
using MouseButton = DeviceMacro.Core.MouseButton;

namespace DeviceMacro.App;

/// <summary>Says in words what steps, macros and buttons do.</summary>
public static class MacroText
{
    public static readonly (string Name, MediaAction Value)[] MediaActions =
    [
        ("Play or pause", MediaAction.PlayPause), ("Next track", MediaAction.Next), ("Previous track", MediaAction.Previous),
        ("Stop", MediaAction.Stop), ("Mute", MediaAction.Mute), ("Volume up", MediaAction.VolumeUp), ("Volume down", MediaAction.VolumeDown)
    ];

    public static readonly (string Name, PadEffect Value)[] PadEffects =
        [("Off", PadEffect.Off), ("Static", PadEffect.Steady), ("Pulse", PadEffect.Pulse), ("Blink", PadEffect.Blink), ("Rainbow", PadEffect.Rainbow), ("Ripple", PadEffect.Ripple), ("Ripple Off", PadEffect.RippleOff),
            ("Lines in all directions", PadEffect.Lines), ("Lines in all directions Off", PadEffect.LinesOff),
            ("Lines up and down", PadEffect.LinesUpDown), ("Lines up and down Off", PadEffect.LinesUpDownOff),
            ("Lines to the sides", PadEffect.LinesSides), ("Lines to the sides Off", PadEffect.LinesSidesOff)];

    /// <summary>Pages of the open profile by id, set by the Launchpad's page. Steps name the page they go to.</summary>
    public static Func<string?, string?> PageName { get; set; } = _ => null;

    /// <summary>The same for the Stream Deck.</summary>
    public static Func<string?, string?> DeckPageName { get; set; } = _ => null;

    public static readonly (string Name, ClockStyle Value)[] Clocks = [("Time", ClockStyle.Time), ("Time with seconds", ClockStyle.Seconds), ("Time and date", ClockStyle.Date)];

    /// <summary>A page of the Stream Deck that a step or a button opens.</summary>
    public static string DeckPageText(string? page) => page switch
    {
        null or DeckPage.Next => "Next page", DeckPage.Previous => "Previous page", DeckPage.Indicator => "Page indicator", _ => DeckPageName(page) is { } name ? name.StartsWith("Page ") ? name : $"Page {name}" : "Page (not in this profile)"
    };

    public static readonly (string Name, string[] Keys)[] Shortcuts =
    [
        ("Copy", ["ControlLeft", "KeyC"]), ("Paste", ["ControlLeft", "KeyV"]), ("Cut", ["ControlLeft", "KeyX"]),
        ("Undo", ["ControlLeft", "KeyZ"]), ("Redo", ["ControlLeft", "KeyY"]), ("Select all", ["ControlLeft", "KeyA"]),
        ("Save", ["ControlLeft", "KeyS"]), ("Find", ["ControlLeft", "KeyF"]), ("New tab", ["ControlLeft", "KeyT"]),
        ("Close tab", ["ControlLeft", "KeyW"]), ("Reopen closed tab", ["ControlLeft", "ShiftLeft", "KeyT"]),
        ("Switch window", ["AltLeft", "Tab"]), ("Close window", ["AltLeft", "F4"]), ("Show desktop", ["MetaLeft", "KeyD"]),
        ("Screenshot of an area", ["MetaLeft", "ShiftLeft", "KeyS"]), ("Task Manager", ["ControlLeft", "ShiftLeft", "Escape"])
    ];

    /// <summary>The key menu's groups. Å, Ä and Ö count as letters on a Nordic keyboard.</summary>
    public static IEnumerable<(string Name, IReadOnlyList<string> Keys)> SpecialKeys()
    {
        string[] Where(Func<InputKey, bool> which) => [.. InputKeys.All.Where(which).Select(k => k.Id)];
        bool Function(string id) => id[0] == 'F' && id.Length > 1 && char.IsDigit(id[1]);
        string[] moves = ["ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight", "Home", "End", "PageUp", "PageDown", "Insert", "Delete"];
        string[] editing = ["Enter", "Space", "Tab", "Backspace", "Escape", "CapsLock", "ContextMenu", "PrintScreen", "ScrollLock", "Pause", "NumLock"];
        var modifiers = Where(k => InputKeys.IsModifier(k.Id));
        var functions = Where(k => Function(k.Id));
        var pad = Where(k => k.Id.StartsWith("NumPad"));
        HashSet<string> taken = [.. moves, .. editing, .. modifiers, .. functions, .. pad, .. Letters(), .. Numbers()];
        yield return ("Ctrl, Shift, Alt and Win", modifiers);
        yield return ("Enter, Space, Esc and others", editing);
        yield return ("Arrows and moving", moves);
        yield return ("F keys", functions);
        yield return ("Number pad", pad);
        yield return ("Signs", Where(k => !taken.Contains(k.Id)));
    }

    public static IReadOnlyList<string> Letters() =>
        [.. "ABCDEFGHIJKLMNOPQRSTUVWXYZ".Select(c => $"Key{c}"), .. KeyLabels.Layout switch
        {
            Keyboards.Nordic or Keyboards.German => new[] { "BracketLeft", "Quote", "Semicolon" }, Keyboards.Spanish => ["Semicolon"], _ => []
        }];

    public static IReadOnlyList<string> Numbers() => [.. "1234567890".Select(c => $"Digit{c}")];

    static string EventDays(MacroEvent e) => e.Days == null ? "" : $" on {string.Join(", ", WeekdayNames.Where(w => e.Days.Contains(w.Value)).Select(w => w.Name))}";

    /// <summary>What starts a macro, such as "chrome opens".</summary>
    public static string Event(MacroEvent e) => e.Kind switch
    {
        MacroEventKind.ProgramOpens => $"{ProgramRule.NameOf(e.Target)} opens",
        MacroEventKind.ProgramCloses => $"{ProgramRule.NameOf(e.Target)} closes",
        MacroEventKind.DeviceConnects => $"{e.Name ?? e.Target} connects",
        MacroEventKind.DeviceLeaves => $"{e.Name ?? e.Target} disconnects",
        MacroEventKind.FileChanges => $"{e.FileName} changes",
        MacroEventKind.FileAppears => $"{e.FileName} appears",
        MacroEventKind.FileGone => $"{e.FileName} is gone",
        MacroEventKind.Unlock => "the computer is unlocked",
        MacroEventKind.Clock => $"it is {e.Number / 60:00}:{e.Number % 60:00}{EventDays(e)}",
        MacroEventKind.Every => $"{AppModel.Count(e.Number ?? 1, "minute")} passed{EventDays(e)}",
        MacroEventKind.Clipboard => "the clipboard changes",
        MacroEventKind.LowBattery => $"the battery is at {e.Number}% or less",
        MacroEventKind.WifiConnects => $"Wi-Fi {e.Target} connects".Replace("  ", " "),
        MacroEventKind.WifiLeaves => $"Wi-Fi {e.Target} disconnects".Replace("  ", " "),
        MacroEventKind.Idle => $"nobody has used the computer for {AppModel.Count(e.Number ?? 1, "minute")}",
        MacroEventKind.WakesUp => "the computer wakes up",
        _ => "the computer is locked"
    };

    public static string Keys(IReadOnlyCollection<string>? ids) => ids is { Count: > 0 } ? string.Join(" + ", ids.Select(KeyLabels.InMacro)) : "No keys yet";

    public static string Describe(Macro m) => !m.AllSteps.Any() ? "No steps yet"
        : string.Join(", ", m.AllSteps.Take(4).Select(s => Lower(Describe(s)))) + (m.AllSteps.Count() is > 4 and var all ? $" and {all - 4} more" : "");

    public static string Lower(string s) => s.Length > 1 && char.IsLower(s[1]) ? char.ToLowerInvariant(s[0]) + s[1..] : s;

    static string Name(MouseButton? b) => (b ?? MouseButton.Left).ToString().ToLowerInvariant();

    /// <summary>Names of the shared macros by id, set by the model. "Run macro" steps name the one they run.</summary>
    public static Func<string?, string?> MacroName { get; set; } = _ => null;

    /// <summary>Names of the profiles by id, and of what can have a profile of its own, set by the model.</summary>
    public static Func<string?, string?> ProfileName { get; set; } = _ => null;
    public static Func<string, string> PartName { get; set; } = part => part;

    static string ProfileOf(MacroStep s) => Word(s, StepWords.Profile, V(ProfileName(s.Profile) is { } name ? $"\"{name}\"" : s.Profile == null ? "(none chosen)" : "(deleted)"));
    /// <summary>What is chosen in a step, or the variable that takes its place.</summary>
    static string Word(MacroStep s, string what, string chosen) => StepWords.Of(s, what) is { } text ? V(text.Trim() is { Length: > 0 } t ? t : "(no variable chosen)") : chosen;
    static string KeyOf(MacroStep s) => Word(s, StepWords.Key, KeyLabels.InMacro(s.Key));
    static string MacroOf(MacroStep s) => Word(s, StepWords.Macro, V(MacroName(s.MacroId) ?? "(none chosen)"));
    static string PartOf(MacroStep s) => V(s.Part is { Length: > 0 } part ? PartName(part) : "(none chosen)");

    /// <summary>The name in the settings window, and the one in the line of the step.</summary>
    public static readonly (NetworkKind Value, string Choice, string Name)[] Networks =
        [(NetworkKind.Internet, "The internet", "the internet"), (NetworkKind.Any, "Any network", "any network"), (NetworkKind.WiFi, "Wi-Fi", "Wi-Fi"), (NetworkKind.Cable, "Network cable", "a network cable")];

    static string BatteryOf(MacroStep s) => s.Part switch { null => "the battery of any device", DeviceIds.Computer => "the battery of the computer", _ => $"the battery of {PartOf(s)}" };

    static string FileName(string? path) => V(string.IsNullOrWhiteSpace(path) ? "(none chosen)" : path[(path.TrimEnd('\\', '/').LastIndexOfAny(['\\', '/']) + 1)..]);
    static string Window(MacroStep s) => V(string.IsNullOrEmpty(s.Target) ? string.IsNullOrEmpty(s.Title) ? "(none chosen)" : s.Title : s.Target);
    static string Short(string? text) => V((text ?? "").ReplaceLineEndings(" ") is var t && t.Length > 80 ? t[..80] + "…" : t);
    static string With(MacroStep s, string what) => V(s.Modifiers is { Count: > 0 } m ? $"{Keys(m)} + {what}" : what);
    /// <summary>Clicks can go to a spot first.</summary>
    static string At(MacroStep s) => s.X == null ? "" : $" at {Spot(s)}";

    /// <summary>A number of a step, or the calculation that takes its place.</summary>
    static string Number(MacroStep s, string name, int? number) => V(StepNumbers.Of(s, name) is { } calculation ? calculation.Trim() : $"{number ?? 0}");

    static string Spot(MacroStep s) => V($"{Number(s, StepNumbers.X, s.X)}, {Number(s, StepNumbers.Y, s.Y)}");

    static string Time(MacroStep s, string name, int? ms) => V(StepNumbers.Of(s, name) is { } calculation ? $"{calculation.Trim()} ms" : Time(ms ?? 0));

    static string Rounds(MacroStep s) => V($"{Number(s, StepNumbers.Count, s.Count)} {(s.Count == 1 && !StepNumbers.Any(s, StepNumbers.Count) ? "time" : "times")}");

    static readonly (string So, string Not)[] Tests = [("is", "is not"), ("contains", "does not contain"), ("is empty", "is not empty"), ("is more than", "is not more than"), ("is less than", "is not less than"), ("is at least", "is not at least"), ("is at most", "is not at most")];

    /// <summary>A time in the biggest units that fit, such as "1 min 30 s".</summary>
    public static string Time(int ms)
    {
        if (ms < 1000) return $"{ms} ms";
        var parts = new List<string>();
        void Part(int unit, string name)
        {
            if (ms >= unit) parts.Add($"{ms / unit} {name}");
            ms %= unit;
        }
        Part(3_600_000, "h");
        Part(60_000, "min");
        Part(1000, "s");
        Part(1, "ms");
        return string.Join(" ", parts);
    }

    /// <summary>What a button does without a macro, in as few words as possible.</summary>
    public static string Short(MacroStep s) => s.Kind switch
    {
        StepKind.KeyDown => KeyOf(s),
        StepKind.MouseDown => Click(s.Button),
        StepKind.Shortcut => Shortcuts.FirstOrDefault(k => k.Keys.SequenceEqual(s.Shortcut ?? [])).Name ?? Keys(s.Shortcut),
        StepKind.DeckPage => DeckPageText(s.Page),
        _ => Describe(s)
    };

    public static string Describe(MacroStep s) => What(s) + Into(s);

    // Around the values of a step, such as a key or a time, while its parts are asked for.
    const char Begin = '\u0001', End = '\u0002';
    [ThreadStatic] static bool _parts;
    static string V(string value) => _parts && value.Length > 0 ? $"{Begin}{value}{End}" : value;

    /// <summary>The same text in parts, so that its values can be shown in boxes. They have no quotation marks there.</summary>
    public static List<(string Text, bool Value)> Parts(MacroStep s)
    {
        string text;
        _parts = true;
        try { text = Describe(s); }
        finally { _parts = false; }
        var parts = new List<(string Text, bool Value)>();
        var now = new System.Text.StringBuilder();
        int depth = 0;
        void Cut(bool value)
        {
            if (now.Length > 0) parts.Add((now.ToString(), value));
            now.Clear();
        }
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == Begin && depth++ == 0)
            {
                // What belongs around the value is not needed with a box.
                int last = i;
                for (int open = 1; open > 0;) open += text[++last] switch { Begin => 1, End => -1, _ => 0 };
                if (now.Length > 0 && last + 1 < text.Length && (now[^1], text[last + 1]) is (('"', '"') or ('(', ')')))
                {
                    now.Length--;
                    text = text.Remove(last + 1, 1);
                }
                Cut(false);
            }
            else if (c == End && --depth == 0)
            {
                if (i + 1 < text.Length && text[i + 1] == '%') { now.Append('%'); i++; }
                if (now.Length > 2 && now[0] == '"' && now[^1] == '"') now.Remove(now.Length - 1, 1).Remove(0, 1);
                Cut(true);
            }
            else if (c is not (Begin or End)) now.Append(c);
        }
        Cut(false);
        return parts;
    }

    /// <summary>The variables that a step fills by itself, so that of many alike it is seen which one has which.</summary>
    static string Into(MacroStep s)
    {
        var names = MacroVariables.Place(s);
        if (MacroVariables.Clean(s.FoundVariable) is { Length: > 0 } found) names.Add(found);
        if (s.Kind.SavesMore() && s.Kind != StepKind.ChangeText || s.Kind is StepKind.FindText or StepKind.IfText or StepKind.FindObject or StepKind.IfObject or StepKind.WaitObject or StepKind.ReadSignal or StepKind.WaitSignal or StepKind.IfSignal or StepKind.ScanWifi or StepKind.IfNearWifi or StepKind.ScanBluetooth or StepKind.IfDns or StepKind.IfCode or StepKind.Ask or StepKind.Choose or StepKind.WaitVoice or StepKind.Dictate or StepKind.WaitSound or StepKind.ReadZone
            or StepKind.IfBattery or StepKind.IfCharging or StepKind.IfWindow or StepKind.IfWindowActive or StepKind.WaitWindow or StepKind.IfLoad or StepKind.IfPing or StepKind.IfIdle or StepKind.Screenshot or StepKind.Record or StepKind.RecordScreen or StepKind.PowerShell or StepKind.WaitInput)
            names.AddRange(MacroVariables.Own(s));
        return names.Count > 0 ? $" → {string.Join(", ", names.Select(V))}" : "";
    }

    static string Limits(MacroStep s) => (s.Least, s.Most) switch
    {
        (null, null) => "0 to 100%",
        (_, null) => $"at least {Number(s, StepNumbers.Least, s.Least)}%",
        (null, _) => $"at most {Number(s, StepNumbers.Most, s.Most)}%",
        _ => $"{Number(s, StepNumbers.Least, s.Least)} to {Number(s, StepNumbers.Most, s.Most)}%"
    };

    /// <summary>What a step does, without the variables that come with it.</summary>
    public static string What(MacroStep s) => s.Kind switch
    {
        StepKind.KeyPress => $"Press {With(s, KeyOf(s))}",
        StepKind.KeyDown => s.Ms > 0 ? $"Hold {With(s, KeyOf(s))} for {Time(s, StepNumbers.Ms, s.Ms)}" : $"Press {With(s, KeyOf(s))} down",
        StepKind.KeyUp => $"Let {With(s, KeyOf(s))} up",
        StepKind.Shortcut => $"Shortcut {V(Keys(s.Shortcut))}",
        StepKind.Office => $"{OfficeCatalog.Find(s.Target)?.Name ?? s.Target}: {(string.IsNullOrWhiteSpace(s.Text) ? "(nothing chosen)" : s.Text)}",
        StepKind.GamepadPress => $"Press {GamepadName(s.Gamepad)} on the controller",
        StepKind.GamepadDown => s.Ms > 0 ? $"Hold {GamepadName(s.Gamepad)} on the controller for {Time(s, StepNumbers.Ms, s.Ms)}" : $"Press {GamepadName(s.Gamepad)} down on the controller",
        StepKind.GamepadUp => $"Let {GamepadName(s.Gamepad)} up on the controller",
        StepKind.GamepadStick => $"{((s.Way ?? StickWay.Up) == StickWay.Center ? "Let" : "Move")} the {(s.Stick ?? GamepadStick.Left).ToString().ToLowerInvariant()} stick {StickText(s)}",
        StepKind.Text => $"Type \"{Short(s.Text)}\"",
        StepKind.TypeDate => $"Type the date or time, such as {DateTime.Now.ToString(string.IsNullOrEmpty(s.Format) ? "yyyy-MM-dd HH:mm" : s.Format, System.Globalization.CultureInfo.InvariantCulture)}",
        StepKind.Wait => $"Wait {Time(s, StepNumbers.Ms, s.Ms)}" + (s.RandomMs > 0 ? s.RandomMinMs > 0 || StepNumbers.Any(s, StepNumbers.RandomMinMs) ? $" and {Time(s, StepNumbers.RandomMinMs, s.RandomMinMs)} to {Time(s, StepNumbers.RandomMs, Math.Max(s.RandomMinMs ?? 0, s.RandomMs.Value))} more" : $" and up to {Time(s, StepNumbers.RandomMs, s.RandomMs)} more" : ""),
        StepKind.WaitWindow => $"Wait until the window {Window(s)} {(s.Not == true ? "is gone" : "appears")}",
        StepKind.WaitProcess => $"Wait until the program {FileName(s.Target)} {(s.Not == true ? "has closed" : "is running")}",
        StepKind.WaitInput => s.Key != null ? $"Wait until you press {KeyOf(s)}" : s.Button != null ? $"Wait until you press the {Name(s.Button)} mouse button" : "Wait until you press any key or mouse button",
        StepKind.WaitVoice => $"Wait until you say {(s.Texts is { Count: > 0 } words ? string.Join(" or ", words.Take(4).Select(w => V($"\"{w}\""))) + (words.Count > 4 ? $" or {words.Count - 4} others" : "") : "a word (none given)")}",
        StepKind.Dictate => s.SaveTo == SaveTo.File ? $"Write what you say to {SavedTo(s)}" : s.SaveTo == SaveTo.Typed ? "Type what you say" : "Write down what you say",
        StepKind.WaitSound => s.Hear is { Clips: { Count: > 0 } clips } ? $"Wait until the sound {string.Join(" or ", clips.Take(4).Select(c => V($"\"{c.Name}\"")))}{(clips.Count > 4 ? $" or {clips.Count - 4} others" : "")} is heard" : "Wait for a sound (none given)",
        StepKind.WaitScreen => $"Wait until something changes in {ReadFrom(s)}",
        StepKind.WaitClipboard => "Wait until something is copied to the clipboard",
        StepKind.WaitFile => $"Wait until the file {FileName(s.Target)} {s.Event switch { FileEvent.Appears => "exists", FileEvent.Gone => "is gone", _ => "changes" }}",
        StepKind.WaitTime => $"Wait until the time is {(string.IsNullOrWhiteSpace(s.Text) ? "(none given)" : V(s.Text.Trim()))}{(DaysText(s) is { Length: > 0 } days ? $" on {days}" : "")}",
        StepKind.Click => $"{(s.Count == 2 ? "Double click" : "Click")} the {Name(s.Button)} mouse button{At(s)}",
        StepKind.MouseDown => (s.Ms > 0 ? $"Hold the {Name(s.Button)} mouse button for {Time(s, StepNumbers.Ms, s.Ms)}" : $"Press the {Name(s.Button)} mouse button down") + At(s),
        StepKind.MouseUp => $"Let the {Name(s.Button)} mouse button up{At(s)}",
        StepKind.MouseMove => $"Move the mouse to {Spot(s)}",
        StepKind.MousePath => "Move the mouse as recorded",
        StepKind.MouseDpi => $"Change the mouse speed to {Number(s, StepNumbers.Count, s.Count ?? 800)} DPI",
        StepKind.Launch => string.IsNullOrWhiteSpace(s.Target) ? "Open a file (none chosen)" : $"Open {V(s.Target)}",
        StepKind.PowerShell => string.IsNullOrWhiteSpace(s.Text) ? "Run a PowerShell command (none given)" : $"Run PowerShell: {Short(s.Text.Trim())}",
        StepKind.Url => string.IsNullOrWhiteSpace(s.Target) ? "Open a web address (none set)" : $"Open {V(s.Target)}",
        StepKind.CopyFile => $"Copy {FileName(s.Target)} to {(string.IsNullOrWhiteSpace(s.To) ? "(nowhere yet)" : V(s.To))}",
        StepKind.MoveFile => $"Move {FileName(s.Target)} to {(string.IsNullOrWhiteSpace(s.To) ? "(nowhere yet)" : V(s.To))}",
        StepKind.DeleteFile => $"Delete {FileName(s.Target)} to the Recycle Bin",
        StepKind.Focus => $"Activate the window {Window(s)}",
        StepKind.PlaceWindow => (s.X != null, s.Width != null) switch
        {
            (true, true) => $"Move the window {Front(s)} to {Spot(s)} and resize it to {Number(s, StepNumbers.Width, s.Width)} x {Number(s, StepNumbers.Height, s.Height)}",
            (true, false) => $"Move the window {Front(s)} to {Spot(s)}",
            (false, true) => $"Resize the window {Front(s)} to {Number(s, StepNumbers.Width, s.Width)} x {Number(s, StepNumbers.Height, s.Height)}",
            _ => $"Leave the window {Front(s)} where it is"
        },
        StepKind.ChangeWindow => (s.Change ?? WindowChange.Minimize, s.Turn) switch
        {
            (WindowChange.OnTop, Turn.On) => $"Keep the window {Front(s)} always on top",
            (WindowChange.OnTop, Turn.Off) => $"Stop keeping the window {Front(s)} always on top",
            (WindowChange.OnTop, _) => $"Turn always on top on or off for the window {Front(s)}",
            (WindowChange.SeeThrough, Turn.Off) => $"Make the window {Front(s)} solid again",
            (WindowChange.SeeThrough, var turn) => $"Make the window {Front(s)} {Number(s, StepNumbers.Count, s.Count ?? IDesktop.UsualSeeThrough)}% see-through{(turn == Turn.On ? "" : " or solid again")}",
            (var change, _) => $"{change} the window {Front(s)}"
        },
        StepKind.CloseWindow => $"Close the window {Window(s)}",
        StepKind.ClearClipboard => "Clear the clipboard",
        StepKind.SetClipboard => $"Put \"{Short(s.Text)}\" on the clipboard",
        StepKind.PasteClipboard => "Paste from the clipboard",
        StepKind.WaitPixel => $"Wait until the pixel at {Spot(s)} {(s.Not == true ? "is not" : "is")} {Word(s, StepWords.Color, V(s.Color ?? "(no color chosen)"))}{Then(s)}",
        StepKind.FindPixel => $"Find the color {Word(s, StepWords.Color, V(s.Color ?? "(none chosen)"))}{Then(s)}",
        StepKind.WaitImage => $"Wait until {Image(s)} {(s.Not == true ? "is gone from" : "is on")} the screen{(s.Not == true ? "" : Then(s))}",
        StepKind.FindImage => $"Find {Image(s)} on the screen{Then(s)}",
        StepKind.Screenshot when s.Shot == ShotAfter.Open => $"Take a screenshot of {ReadFrom(s)}",
        StepKind.Screenshot => $"Take a screenshot of {ReadFrom(s)} as {V(ShotFormats.First(f => f.Value == (s.SaveAs ?? ShotFormat.Png)).Name)}",
        StepKind.IfWindow => $"IF the window {Window(s)} {(s.Not == true ? "is not" : "is")} open",
        StepKind.IfWindowActive => $"IF the window {Window(s)} {(s.Not == true ? "is not" : "is")} in front",
        StepKind.ChangeProfile => s.Part == null ? $"Change all to the profile {ProfileOf(s)}" : $"Change the profile of {PartOf(s)} to {ProfileOf(s)}",
        StepKind.IfProfile => $"IF the profile {ProfileOf(s)} {(s.Not == true ? "is not" : "is")} active {(s.Part == null ? "on everything" : $"on {PartOf(s)}")}",
        StepKind.IfDevice => $"IF {PartOf(s)} {(s.Not == true ? "is not" : "is")} connected",
        StepKind.IfProgram => $"IF the program {FileName(s.Target)} {(s.Not == true ? "is not" : "is")} running",
        StepKind.IfBattery => $"IF {BatteryOf(s)} {(Tests[(int)(s.Test ?? TextTest.Less)] is var (so, not) && s.Not == true ? not : so)} {Number(s, StepNumbers.Count, s.Count ?? Conditions.UsualLow)}%",
        StepKind.SaveLoad => $"Save the {(s.Load ?? Load.Cpu).What()} to {VariableName(s)}",
        StepKind.IfLoad => $"IF the {(s.Load ?? Load.Cpu).What()} {(Tests[(int)(s.Test ?? TextTest.More)] is var (so, not) && s.Not == true ? not : so)} {Number(s, StepNumbers.Count, s.Count ?? Conditions.UsualHigh)}{(s.Load == Load.GpuTemperature ? " °C" : "%")}",
        StepKind.IfCharging => $"IF {BatteryOf(s)} {(s.Not == true ? "is not" : "is")} charging",
        StepKind.IfNetwork => $"IF {Networks.First(n => n.Value == (s.Network ?? NetworkKind.Internet)).Name} {(s.Not == true ? "is not" : "is")} connected",
        StepKind.IfTime => $"IF {IfTimeText(s)}",
        StepKind.ReadZone => s.Format is "offset" or "min" ? "Save how far the time zone is from UTC" : "Save the time zone",
        StepKind.IfIdle => $"IF the computer {(s.Not == true ? "has not" : "has")} been idle for {Time(s, StepNumbers.Ms, s.Ms)}",
        StepKind.IfFile => $"IF the file {FileName(s.Target)} {(s.Not == true ? "does not exist" : "exists")}",
        StepKind.IfClipboard => $"IF the clipboard {(s.Test, s.Not == true) switch { (TextTest.Empty, false) => "is empty", (TextTest.Empty, true) => "is not empty", (TextTest.Contains, false) => $"contains \"{Short(s.Text)}\"", (TextTest.Contains, true) => $"does not contain \"{Short(s.Text)}\"", (_, false) => $"is \"{Short(s.Text)}\"", _ => $"is not \"{Short(s.Text)}\"" }}",
        StepKind.IfPing => $"IF the server {(string.IsNullOrWhiteSpace(s.Target) ? "(none given)" : s.Target.Trim())} {(s.Not == true ? "does not answer" : "answers")}",
        StepKind.IfDns => $"IF DNS {(s.Not == true ? "gives no IP address" : "gives an IP address")} for {(string.IsNullOrWhiteSpace(s.Target) ? "(no name given)" : s.Target.Trim())}",
        StepKind.IfWifi => $"IF Wi-Fi {(s.Not == true ? "is not" : "is")} connected{(string.IsNullOrWhiteSpace(s.Target) ? "" : $" to {V(s.Target.Trim())}")}",
        StepKind.IfBluetooth => string.IsNullOrWhiteSpace(s.Target) ? $"IF {(s.Not == true ? "no" : "a")} Bluetooth device is connected" : $"IF the Bluetooth device {V(s.Target.Trim())} {(s.Not == true ? "is not" : "is")} connected",
        StepKind.Wifi or StepKind.Bluetooth => $"Turn {(s.Kind == StepKind.Wifi ? "Wi-Fi" : "Bluetooth")} {s.Turn switch { Turn.On => "on", Turn.Off => "off", _ => "on or off" }}",
        StepKind.ScreenKeyboard => $"Turn the On-Screen Keyboard {s.Turn switch { Turn.On => "on", Turn.Off => "off", _ => "on or off" }}",
        StepKind.ConnectWifi => $"Connect to the Wi-Fi network {(string.IsNullOrWhiteSpace(s.Target) ? "(none chosen)" : s.Target.Trim())}",
        StepKind.ConnectBluetooth => $"Connect the Bluetooth device {(string.IsNullOrWhiteSpace(s.Target) ? "(none chosen)" : s.Target.Trim())}",
        StepKind.ScanWifi => $"Scan for {(s.KnownOnly == true ? "saved " : "")}Wi-Fi networks{(s.Security is { } safe ? $" with {NetworkSteps.Securities.First(x => x.Value == safe).Name} security" : "")}",
        StepKind.ScanBluetooth => $"Scan for {(s.KnownOnly == true ? "paired " : "")}Bluetooth devices",
        StepKind.IfNearWifi => $"IF {(string.IsNullOrWhiteSpace(s.Target) ? "a saved Wi-Fi network" : $"the Wi-Fi network {V(s.Target.Trim())}")} {(s.Not == true ? "is not" : "is")} found",
        StepKind.IfNearBluetooth => $"IF {(string.IsNullOrWhiteSpace(s.Target) ? "a paired Bluetooth device" : $"the Bluetooth device {V(s.Target.Trim())}")} {(s.Not == true ? "is not" : "is")} found",
        StepKind.ReadSignal => "Read the signal strength of Wi-Fi",
        StepKind.WaitSignal => $"Wait until the signal of Wi-Fi {(s.Not == true ? "is not" : "is")} {Limits(s)}",
        StepKind.IfSignal => $"IF the signal of Wi-Fi {(s.Not == true ? "is not" : "is")} {Limits(s)}",
        StepKind.WakeComputer => $"Wake the computer {(!string.IsNullOrWhiteSpace(s.Title) ? s.Title.Trim() : string.IsNullOrWhiteSpace(s.Target) ? "(none given)" : s.Target.Trim())}",
        StepKind.IfAsk => $"IF the answer to {Question(s)} is {(s.Not == true ? "No" : "Yes")}",
        StepKind.IfVoice => $"IF the spoken answer to {Question(s)} is {(s.Not == true ? "No" : "Yes")}",
        StepKind.IfVariable => $"IF {VariableName(s)} {(Tests[(int)(s.Test ?? TextTest.Equals)] is var (so, not) && s.Not == true ? not : so)}{(s.Test == TextTest.Empty ? "" : s.Test is null or TextTest.Equals or TextTest.Contains ? $" \"{Short(s.Text)}\"" : $" {Short(s.Text)}")}",
        StepKind.IfPixel => $"IF the pixel at {Spot(s)} {(s.Not == true ? "is not" : "is")} {Word(s, StepWords.Color, V(s.Color ?? "(no color chosen)"))}{Then(s)}",
        StepKind.FindText => $"Find {Texts(s)} on the screen{Then(s)}",
        StepKind.ScanCode => $"Find a barcode or QR code and save it to {SavedTo(s)}{Then(s)}",
        StepKind.ReadText => $"Read the text of {ReadFrom(s)} to {SavedTo(s)}",
        StepKind.ReadCode => $"Scan a barcode or QR code from {ReadFrom(s)} to {SavedTo(s)}",
        StepKind.FindObject => $"Find {Objects(s)} on the screen{Then(s)}",
        StepKind.ScanObjects => $"Recognize the objects in {ReadFrom(s)}, and save {ObjectLists.First(o => o.Value == (s.Objects ?? ObjectList.NamesAndNumbers)).Name} to {SavedTo(s)}",
        StepKind.IfCode => $"IF a barcode or QR code{s.Test switch { null => "", TextTest.Contains => $" that contains \"{Short(s.Text)}\"", _ => $" that says \"{Short(s.Text)}\"" }} {(s.Not == true ? "is not" : "is")} on the screen{Then(s)}",
        StepKind.WaitObject => $"Wait until {(s is { Not: true, Texts: null or { Count: 0 } } ? "every object" : Objects(s))} {(s.Not == true ? "is gone from" : "is on")} the screen{(s.Not == true ? "" : Then(s))}",
        StepKind.IfObject => $"IF {(s is { Not: true, Texts: null or { Count: 0 } } ? "no object is" : $"{Objects(s)} {(s.Not == true ? "is not" : "is")}")} on the screen{Then(s)}",
        StepKind.IfText => $"IF {Texts(s)} {(s.Not == true ? "is not" : "is")} on the screen{Then(s)}",
        StepKind.IfImage => $"IF {Image(s)} {(s.Not == true ? "is not" : "is")} on the screen{Then(s)}",
        StepKind.Else => "ELSE",
        StepKind.EndIf => "END IF",
        StepKind.Repeat when s.Each == true => $"REPEAT for each line of {ListName(s)} to {VariableName(s)}",
        StepKind.Repeat when s is { If: { } wanted, Until: true } => $"REPEAT {(s.Count > 0 || StepNumbers.Any(s, StepNumbers.Count) ? $"up to {Rounds(s)} " : "")}UNTIL{Describe(wanted)[2..]}",
        StepKind.Repeat when s.If != null => $"REPEAT {(s.Count > 0 || StepNumbers.Any(s, StepNumbers.Count) ? $"{(s.IfOnce == true ? "" : "up to ")}{Rounds(s)} " : "")}{Describe(s.If)}",
        StepKind.Repeat => s.Count > 0 || StepNumbers.Any(s, StepNumbers.Count) ? $"REPEAT {Rounds(s)}" : "REPEAT until stopped",
        StepKind.EndRepeat => "END REPEAT",
        StepKind.LeaveRepeat => "Stop repeating (leave the REPEAT)",
        StepKind.Label => string.IsNullOrWhiteSpace(s.Label) ? "Label (no name)" : $"Label {LabelName(s)}",
        StepKind.GoToLabel => $"Go to label {LabelName(s)}",
        StepKind.StopMacro => "Stop this macro",
        StepKind.RunMacro => $"Run the macro {MacroOf(s)}",
        StepKind.StartMacro => $"Start the macro {MacroOf(s)} beside this one",
        StepKind.StopOtherMacro => $"Stop the macro {MacroOf(s)}",
        StepKind.Fork => $"Start branch {BranchName(s)}",
        StepKind.WaitBranch => $"Wait until {BranchName(s)} has ended",
        StepKind.StopBranch => s.Branch == null ? "Stop this branch" : $"Stop {BranchName(s)}",
        StepKind.CatchFailure => "Catch the next failure",
        StepKind.WriteLog => string.IsNullOrWhiteSpace(s.Text) ? "Write to the log (nothing yet)" : $"Write \"{Short(s.Text)}\" to the log",
        StepKind.CreateVariable => $"Create the variable {VariableName(s)}{(string.IsNullOrEmpty(s.Text) ? "" : $" = \"{Short(s.Text)}\"")}",
        StepKind.SetVariable => $"Set {VariableName(s)} to {(s.FromClipboard == true ? "what is on the clipboard" : $"\"{Short(s.Text)}\"")}",
        StepKind.Calculate => $"Calculate {VariableName(s)} = {(string.IsNullOrWhiteSpace(s.Text) ? "(nothing yet)" : Short(s.Text.Trim()))}",
        StepKind.SaveVariable => s.To == null ? $"Put {VariableName(s)} on the clipboard" : $"Save {VariableName(s)} to {(string.IsNullOrWhiteSpace(s.To) ? "a file (none chosen)" : FileName(s.To))}",
        StepKind.DataList => $"Next line of {ListName(s)} to {VariableName(s)}",
        StepKind.Ask => $"Ask {Question(s)}",
        StepKind.Choose => $"Choose {s.Choice switch { ChoiceOf.File => "a file", ChoiceOf.Folder => "a folder", ChoiceOf.Color => "a color", ChoiceOf.Duration => "a duration", ChoiceOf.Date => DateOrTime(s), _ => "from a list" }}: {Question(s)}",
        StepKind.WheelMenu => "Open the wheel menu",
        StepKind.ChangeText => $"{ChangeOf(s)} to {VariableName(s)}",
        StepKind.ReadFile => $"Read the file {FileName(s.Target)}",
        StepKind.ListFolder => $"List the files of {FileName(s.Target)}{(string.IsNullOrWhiteSpace(s.Arguments) ? "" : $" that are {V(s.Arguments.Trim())}")}",
        StepKind.MakeFolder => $"Make the folder {FileName(s.Target)}",
        StepKind.Zip => $"Zip {FileName(s.Target)}{(string.IsNullOrWhiteSpace(s.To) ? "" : $" to {V(s.To)}")}",
        StepKind.Unzip => $"Unzip {FileName(s.Target)}{(string.IsNullOrWhiteSpace(s.To) ? "" : $" to {V(s.To)}")}",
        StepKind.ReadExcel => $"Read {CellsOf(s)} of {FileName(s.Target)}",
        StepKind.WriteExcel => $"Write \"{Short(s.Text)}\" to {CellsOf(s)} of {FileName(s.Target)}",
        StepKind.MouseDrag => $"Drag with the {Name(s.Button)} mouse button from {Spot(s)} to {V($"{Number(s, StepNumbers.ToX, s.ToX)}, {Number(s, StepNumbers.ToY, s.ToY)}")}",
        StepKind.TypeSecret => $"Type the hidden text {V(string.IsNullOrWhiteSpace(s.Title) ? "(no name)" : s.Title.Trim())}",
        StepKind.SystemVolume => s.Volume is { } loud ? $"Set the volume of the computer to {Number(s, StepNumbers.Volume, loud)}%" : s.Turn switch { Turn.On => "Unmute the computer", Turn.Off => "Mute the computer", _ => "Mute or unmute the computer" },
        StepKind.MuteMicrophone => s.Turn switch { Turn.On => "Unmute the microphone", Turn.Off => "Mute the microphone", _ => "Mute or unmute the microphone" },
        StepKind.SoundDevice => $"Use the {(s.Playing == false ? "microphone" : "speakers")} {V(string.IsNullOrWhiteSpace(s.Target) ? "(none chosen)" : s.Target.Trim())}",
        StepKind.Brightness => $"Set the brightness of the screen to {Number(s, StepNumbers.Volume, s.Volume ?? 100)}%",
        StepKind.ScreenOff => "Turn the screen off",
        StepKind.DarkMode => s.Turn switch { Turn.On => "Change Windows to dark mode", Turn.Off => "Change Windows to light mode", _ => "Change between dark and light mode" },
        StepKind.KeepAwake => s.Turn switch { Turn.On => "Keep the computer awake", Turn.Off => "Let the computer sleep again", _ => "Keep the computer awake, or let it sleep again" },
        StepKind.DiscordMessage => $"Send {(string.IsNullOrWhiteSpace(s.Text) ? "a message" : $"\"{Short(s.Text)}\"")} to the Discord channel {V(string.IsNullOrWhiteSpace(s.Title) ? "(none chosen)" : s.Title)}",
        StepKind.Email => $"{(s.InMailProgram == true ? "Open" : "Send")} an e-mail to {V(string.IsNullOrWhiteSpace(s.Arguments) ? "(no address)" : s.Arguments.Trim())}",
        StepKind.MakeCode => $"{(s.Tell == true ? "Show" : "Save")} a QR code of \"{Short(s.Arguments)}\"",
        StepKind.CameraPicture => $"Take a picture with {(string.IsNullOrWhiteSpace(s.Device) ? "the camera" : V(s.Device.Trim()))}",
        StepKind.Notify => $"Show the notification \"{Short(string.Join(": ", new[] { s.Title, s.Text }.Where(t => !string.IsNullOrWhiteSpace(t))))}\"",
        StepKind.Speak => string.IsNullOrWhiteSpace(s.Text) ? "Say a text (none given)" : $"Say \"{Short(s.Text)}\"",
        StepKind.Message => $"Show the message \"{Short(s.Text)}\"",
        StepKind.Comment => string.IsNullOrWhiteSpace(s.Text) ? "Comment" : Short(s.Text),
        StepKind.Group => string.IsNullOrWhiteSpace(s.Text) ? "Group" : Short(s.Text.Trim()).Trim(Begin, End),
        StepKind.EndGroup => string.IsNullOrWhiteSpace(s.Text) ? "End of the group" : $"End of {Short(s.Text.Trim()).Trim(Begin, End)}",
        StepKind.VirtualDesktop => (s.Desktop ?? DesktopAction.Next) switch
        {
            DesktopAction.GoTo => $"Go to virtual desktop {Number(s, StepNumbers.Count, s.Count ?? 1)}",
            var d => DesktopActions.First(a => a.Value == d).Name
        },
        StepKind.Wallpaper => $"Set the wallpaper {FileName(s.Target)}",
        StepKind.PrintWindow => "Print the active window",
        StepKind.Print => $"Print {FileName(s.Target)}",
        StepKind.Power => s.Power switch { PowerAction.ShutDown => "Shut the computer down", PowerAction.Restart => "Restart the computer", PowerAction.Sleep => "Put the computer to sleep", PowerAction.LogOut => "Log out of Windows", _ => "Lock the computer" },
        StepKind.Scroll => s.Sideways == true ? $"Turn the mouse wheel {(s.Notches < 0 ? "left" : "right")}{Notches(s)}{At(s)}" : $"Turn the mouse wheel {(s.Notches < 0 ? "down" : "up")}{Notches(s)}{At(s)}",
        StepKind.Sound => string.IsNullOrWhiteSpace(s.Target) ? "Play a sound (none chosen)" : $"Play {FileName(s.Target)}{(s.Loops == true ? " over and over" : "")}",
        StepKind.AppVolume => s.Volume is { } volume ? $"Set the volume of {AppName(s)} to {V($"{volume}%")}" : LinkText(s),
        StepKind.StopSounds => "Stop sounds",
        StepKind.Record => LinkText(s) + " sound",
        StepKind.RecordScreen when s.Turn == Turn.On && s.Pauses != true => $"Record {(s.Area is null or SearchArea.Screen && s.Count is 0 or > 0 ? V(s.Count == 0 ? "all screens" : $"screen {s.Count}") : ReadFrom(s))}",
        StepKind.RecordScreen => LinkText(s),
        StepKind.PlayClip or StepKind.SaveLast => LinkText(s),
        StepKind.StickMouse => LinkText(s),
        StepKind.KeyLight => KeyLight(s),
        StepKind.PadShow => LinkText(s),
        StepKind.SteamMouse => $"Steam Controller: {Lower(LinkText(s))}",
        StepKind.PadColor => s.Color == null ? "Give the pad its own color back" : $"Change the pad's color to {Look(s.Color, s.Effect ?? PadEffect.Steady)}",
        StepKind.PadPage when s.Page is PadPage.Next or PadPage.Previous => $"Launchpad: {(s.Page == PadPage.Next ? "next" : "previous")} page",
        StepKind.PadPage => $"Go to Launchpad page {PageName(s.Page) ?? "(not in this profile)"}",
        StepKind.DeckStealth => "Stream Deck stealth on or off",
        StepKind.DeckPage => $"Stream Deck: {Lower(DeckPageText(s.Page))}",
        StepKind.Headset => HeadsetStep(s),
        StepKind.Obs => $"OBS: {Lower(LinkText(s))}",
        StepKind.Discord => $"Discord: {Lower(LinkText(s))}",
        StepKind.PadStealth => "Launchpad stealth on or off",
        _ => Media(s.Media)
    };

    /// <summary>With the names that Windows has for them in its settings.</summary>
    public static readonly (string Name, WallpaperFit Value)[] WallpaperFits = [("Fill", WallpaperFit.Fill), ("Fit", WallpaperFit.Fit), ("Stretch", WallpaperFit.Stretch), ("Tile", WallpaperFit.Tile), ("Center", WallpaperFit.Center), ("Span", WallpaperFit.Span)];

    public static readonly (string Name, DesktopAction Value)[] DesktopActions = [("Go to the next virtual desktop", DesktopAction.Next), ("Go to the previous virtual desktop", DesktopAction.Previous),
        ("Go to a virtual desktop by number", DesktopAction.GoTo), ("Make a new virtual desktop", DesktopAction.New), ("Close this virtual desktop", DesktopAction.Close), ("Open Task View", DesktopAction.TaskView)];

    public static readonly (string Name, SoundFormat Value)[] SoundFormats = [("WAV", SoundFormat.Wav), ("MP3", SoundFormat.Mp3), ("M4A", SoundFormat.M4a), ("FLAC", SoundFormat.Flac)];

    public static readonly (string Name, SoundFix Value)[] SoundFixNames =
        [("Normalize", SoundFix.Normalize), ("Remove hum", SoundFix.Hum), ("Remove breaths", SoundFix.Breaths), ("Remove silence", SoundFix.Silence), ("Remove clicks and crackles", SoundFix.Clicks)];

    public static readonly (string Name, ShotFormat Value)[] ShotFormats = [("PNG", ShotFormat.Png), ("JPG", ShotFormat.Jpg), ("WebP", ShotFormat.WebP), ("BMP", ShotFormat.Bmp)];

    public static readonly (string Name, ShotName Value)[] ShotNames =
        [("Date and time", ShotName.DateTime), ("Only time", ShotName.Time), ("Number: 1, 2, 3", ShotName.Number), ("Alphabet: A, B, C", ShotName.Letters), ("Random letters and numbers", ShotName.Random)];

    public static readonly (string Name, HeadsetChange Value)[] HeadsetChanges =
        [("Noise control", HeadsetChange.Noise), ("Equalizer", HeadsetChange.Equalizer), ("Your own voice in the headset", HeadsetChange.Sidetone), ("Microphone volume", HeadsetChange.Microphone)];

    public static readonly (string Name, int Value)[] NoiseModes = [("Off", (int)NoiseControl.Off), ("Transparency", (int)NoiseControl.Transparency), ("Noise cancelling", (int)NoiseControl.Cancelling)];
    public static readonly (string Name, int Value)[] SidetoneLevels = [("Off", 0), ("Low", 1), ("Medium", 2), ("High", 3)];

    /// <summary>The values that a headset setting can have.</summary>
    public static (string Name, int Value)[] HeadsetValues(HeadsetChange what) => what switch
    {
        HeadsetChange.Noise => NoiseModes,
        HeadsetChange.Equalizer => [.. NovaPro.Presets.Select((p, i) => (p, i))],
        HeadsetChange.Sidetone => SidetoneLevels,
        _ => [.. Enumerable.Range(1, 10).Select(i => ($"{i}", i))]
    };

    static string HeadsetStep(MacroStep s)
    {
        var what = s.Headset ?? HeadsetChange.Noise;
        string name = $"Headset: {Lower(HeadsetChanges.First(c => c.Value == what).Name)}";
        return HeadsetValues(what).FirstOrDefault(v => v.Value == s.Count).Name is { } value ? $"{name} to {Lower(value)}" : $"{name} to the next one";
    }

    /// <summary>What a step does in OBS, and what turning it on and off is called. Null when there is nothing to turn.</summary>
    public static readonly (string Name, ObsAction Value, string? On, string? Off)[] ObsActions =
    [
        ("Switch the scene", ObsAction.Scene, null, null), ("Mute a sound", ObsAction.Sound, "Sound on", "Muted"), ("Show or hide a source", ObsAction.Source, "Show", "Hide"),
        ("Stream", ObsAction.Stream, "Start", "Stop"), ("Recording", ObsAction.Record, "Start", "Stop"), ("Pause the recording", ObsAction.Pause, "Pause", "Go on"),
        ("Replay buffer", ObsAction.Replay, "Start", "Stop"), ("Save the replay", ObsAction.SaveReplay, null, null), ("Virtual camera", ObsAction.Camera, "Start", "Stop")
    ];

    public static readonly (string Name, DiscordAction Value, string? On, string? Off)[] DiscordActions =
    [
        ("Microphone", DiscordAction.Microphone, "Microphone on", "Muted"), ("Deafen", DiscordAction.Deafen, "Deafened", "Hear others"),
        ("Push to talk", DiscordAction.PushToTalk, "Push to talk", "Voice activity"), ("Leave the call", DiscordAction.Leave, null, null)
    ];

    /// <summary>What an OBS, Discord, recording, speech to text, app volume or Steam Controller step does, short enough for a key of the Stream Deck.</summary>
    public static string LinkText(MacroStep s)
    {
        string name = V(string.IsNullOrWhiteSpace(s.Target) ? "(none chosen)" : s.Target);
        string By(string on, string off, string toggle) => s.Turn switch { Turn.On => on, Turn.Off => off, _ => toggle };
        if (s.Kind == StepKind.AppVolume) return s.Volume is { } volume ? $"{AppName(s)} volume {volume}%" : By($"Unmute {AppName(s)}", $"Mute {AppName(s)}", $"Mute or unmute {AppName(s)}");
        if (s.Kind == StepKind.StickMouse) return By("Sticks move the mouse", "Sticks do not move the mouse", "Sticks move the mouse, on or off");
        if (s.Kind == StepKind.Sound) return string.IsNullOrWhiteSpace(s.Target) ? "Play a sound" : Path.GetFileNameWithoutExtension(s.Target.Trim().Trim('"'));
        if (s.Kind == StepKind.PadShow)
        {
            string show = ShowName(s.Page) ?? "(none chosen)";
            return s.Turn == Turn.Off ? $"Stop the light show {show}" : $"Light show {show}{(s.Count == 0 ? "" : s.Count is > 1 and var n ? $", {n} times" : "")}";
        }
        if (s.Kind == StepKind.Dictate) return "Speech to text";
        if (s.Kind == StepKind.PlayClip) return "Play the latest clip";
        if (s.Kind == StepKind.SaveLast) return "Save the last 30 seconds";
        if (s is { Kind: StepKind.Record, Pauses: true }) return s.Turn == Turn.On ? "Pause recording" : "Start / pause recording";
        if (s is { Kind: StepKind.RecordScreen, Pauses: true }) return s.Turn == Turn.On ? "Pause the screen recording" : "Start / pause recording the screen";
        if (s.Kind == StepKind.RecordScreen) return By("Start recording the screen", "Stop recording the screen", "Start / stop recording the screen");
        if (s.Kind == StepKind.Record) return By("Start recording", "Stop recording", "Start / stop recording");
        if (s.Kind == StepKind.SteamMouse)
            return By("Mouse and keys on", "Mouse and keys off", "Mouse and keys on or off");
        if (s.Kind == StepKind.Discord)
            return s.Discord switch
            {
                DiscordAction.Leave => "Leave the call",
                DiscordAction.Deafen => By("Deafen", "Undeafen", "Deafen on or off"),
                DiscordAction.PushToTalk => By("Push to talk", "Voice activity", "Push to talk on or off"),
                _ => By("Unmute the microphone", "Mute the microphone", "Mute or unmute")
            };
        return s.Obs switch
        {
            ObsAction.Sound => By($"Unmute {name}", $"Mute {name}", $"Mute or unmute {name}"),
            ObsAction.Source => By($"Show {name}", $"Hide {name}", $"Show or hide {name}"),
            ObsAction.Stream => By("Start the stream", "Stop the stream", "Stream on or off"),
            ObsAction.Record => By("Start recording", "Stop recording", "Recording on or off"),
            ObsAction.Pause => By("Pause the recording", "Go on recording", "Pause or go on recording"),
            ObsAction.Replay => By("Start the replay buffer", "Stop the replay buffer", "Replay buffer on or off"),
            ObsAction.SaveReplay => "Save the replay",
            ObsAction.Camera => By("Start the virtual camera", "Stop the virtual camera", "Virtual camera on or off"),
            _ => $"Scene {name}"
        };
    }

    public static readonly (string Name, StickWay Value)[] StickWays =
    [
        ("Up", StickWay.Up), ("Up and right", StickWay.UpRight), ("Right", StickWay.Right), ("Down and right", StickWay.DownRight), ("Down", StickWay.Down),
        ("Down and left", StickWay.DownLeft), ("Left", StickWay.Left), ("Up and left", StickWay.UpLeft), ("Back to the middle", StickWay.Center)
    ];

    /// <summary>What a pedal can move on the game controller. The first two are where games have the throttle and the brake.</summary>
    public static readonly (string Name, GamepadAxis Value)[] Axes =
    [
        ("R2 / RT, the usual throttle", GamepadAxis.R2), ("L2 / LT, the usual brake", GamepadAxis.L2),
        .. new[] { GamepadAxis.RightStickUp, GamepadAxis.RightStickDown, GamepadAxis.RightStickLeft, GamepadAxis.RightStickRight, GamepadAxis.LeftStickUp, GamepadAxis.LeftStickDown, GamepadAxis.LeftStickLeft, GamepadAxis.LeftStickRight }.Select(a => (AxisName(a), a))
    ];

    public static string AxisName(GamepadAxis? axis) => axis switch
    {
        GamepadAxis.L2 => "L2 / LT",
        null or GamepadAxis.R2 => "R2 / RT",
        { } a => a.ToString().Replace("Stick", " stick ") is var t ? t[0] + t[1..].ToLowerInvariant() : ""
    };

    static string GamepadName(GamepadButton? b) => V(Controllers.NameOf(b ?? GamepadButton.Cross) is var name && name.StartsWith("Arrow") ? Lower(name) : name);

    static string StickText(MacroStep s)
    {
        var way = s.Way ?? StickWay.Up;
        if (way == StickWay.Center) return "go back to the middle";
        return Lower(StickWays.First(w => w.Value == way).Name) + (s.Count < 100 || StepNumbers.Any(s, StepNumbers.Count) ? $" {Number(s, StepNumbers.Count, s.Count)} %" : "") + (s.Ms > 0 ? $" for {Time(s, StepNumbers.Ms, s.Ms)}" : "");
    }

    static string ReadFrom(MacroStep s) => V(s.Area switch { SearchArea.Window => "the active window", SearchArea.Region => "an area", SearchArea.Drawn => "the area you draw", _ => "the whole screen" });
    static string Objects(MacroStep s) => s.Texts is { Count: > 0 } all ? string.Join(" or ", all.Take(4).Select(V)) + (all.Count > 4 ? $" or {all.Count - 4} others" : "") : "any object";
    public static readonly (string Name, SpotOn Value)[] Spots = [("the middle", SpotOn.Middle), ("the top left corner", SpotOn.TopLeft), ("the middle of the top", SpotOn.Top), ("the top right corner", SpotOn.TopRight),
        ("the middle of the left side", SpotOn.Left), ("the middle of the right side", SpotOn.Right), ("the bottom left corner", SpotOn.BottomLeft), ("the middle of the bottom", SpotOn.Bottom),
        ("the bottom right corner", SpotOn.BottomRight)];

    public static readonly (string Name, ObjectList Value)[] ObjectLists = [("the names and numbers", ObjectList.NamesAndNumbers), ("the names", ObjectList.Names), ("the number of all", ObjectList.Number)];

    /// <summary>The days of a clock time in words, or nothing when it is for every day.</summary>
    static string DaysText(MacroStep s) => s.On switch
    {
        null => "",
        DaysOf.Weekdays => s.Weekdays is { Count: > 0 } days ? string.Join(", ", WeekdayNames.Where(w => days.Contains(w.Value)).Select(w => w.Name)) : "(no weekday chosen)",
        DaysOf.MonthDay => $"day {s.Title?.Trim()} of the month",
        _ => string.IsNullOrWhiteSpace(s.Title) ? "(no date given)" : s.Title.Trim()
    };

    public static readonly (string Name, DayOfWeek Value)[] WeekdayNames =
        [("Mon", DayOfWeek.Monday), ("Tue", DayOfWeek.Tuesday), ("Wed", DayOfWeek.Wednesday), ("Thu", DayOfWeek.Thursday), ("Fri", DayOfWeek.Friday), ("Sat", DayOfWeek.Saturday), ("Sun", DayOfWeek.Sunday)];

    static string IfTimeText(MacroStep s)
    {
        string days = DaysText(s), not = s.Not == true ? "is not" : "is";
        bool start = !string.IsNullOrWhiteSpace(s.Text), end = !string.IsNullOrWhiteSpace(s.To);
        if (!start && !end && days.Length > 0) return $"the day {not} {days}";
        return $"the time {not} {(start ? s.Text!.Trim() : "00:00")} to {(end ? s.To!.Trim() : "24:00")}{(days.Length > 0 ? $" on {days}" : "")}";
    }

    static string DateOrTime(MacroStep s) => Choices.FormatOf(s) is var f && !Choices.HasDate(f) ? "a time" : Choices.HasTime(f) ? "a date and time" : "a date";
    static string Question(MacroStep s) => V(string.IsNullOrWhiteSpace(s.Text) ? "(no question given)" : $"\"{Short(s.Text)}\"");
    static string SavedTo(MacroStep s) => s.SaveTo switch { SaveTo.Variable => VariableName(s), SaveTo.File => string.IsNullOrWhiteSpace(s.To) ? "a file (none chosen)" : FileName(s.To), _ => "the clipboard" };
    static string AppName(MacroStep s) => V(ProgramRule.NameOf(s.Target ?? "") is { Length: > 0 } name ? name : "(no app chosen)");
    static string Front(MacroStep s) => string.IsNullOrWhiteSpace(s.Target) && string.IsNullOrWhiteSpace(s.Title) ? "in front" : Window(s);
    static string Notches(MacroStep s) => StepNumbers.Any(s, StepNumbers.Count) || Math.Abs(s.Notches) != 1 ? $" {Number(s, StepNumbers.Count, Math.Abs(s.Notches))} notches" : "";
    static string Then(MacroStep s) => s.MoveThere == true ? " and move the mouse there" : "";
    static string Image(MacroStep s) => StepWords.Of(s, StepWords.Image) is { } file ? $"the image {FileName(file)}" : s.Image?.Split(':')[0].TrimEnd('a') is { Length: > 0 } size ? $"the image ({V(s.Frame is [_, _, var w, var h] ? $"{w}x{h}" : size)})" : "an image (none chosen)";

    /// <summary>What the macro does when the step did not work out.</summary>
    static string Otherwise(MacroStep s) => (s.LateBranch != null ? $"starts {BranchName(s.LateBranch)} and " : "") + (s.Label != null ? $"goes to label {LabelName(s)}" : s.GoOn == true ? "goes on" : s.LateBranch != null ? "stops this branch" : "stops");

    /// <summary>The step does something else than stop the macro when it did not work out.</summary>
    static bool HasOtherwise(MacroStep s) => s.GoOn == true || s.Label != null || s.LateBranch != null;

    static string VariableName(MacroStep s) => V(MacroVariables.Clean(s.Variable) is { Length: > 0 } name ? name : "(no variable chosen)");

    static string BranchName(MacroStep s) => BranchName(s.Branch);
    static string BranchName(string? name) => V(string.IsNullOrWhiteSpace(name) ? "a branch (none chosen)" : $"\"{name.Trim()}\"");

    static string LabelName(MacroStep s) => V(string.IsNullOrWhiteSpace(s.Label) ? "(none chosen)" : $"\"{s.Label.Trim()}\"");

    /// <summary>What can be done to a text: as it is chosen, and as a part of the step's line.</summary>
    public static readonly (string Choice, TextChange Value)[] TextChanges = [("Replace a part", TextChange.Replace), ("Find a part", TextChange.Find), ("Split into parts", TextChange.Split), ("Take letters by their place", TextChange.Part),
        ("CAPITAL LETTERS", TextChange.Upper), ("small letters", TextChange.Lower), ("Take extra spaces off both ends", TextChange.Trim), ("Count the letters", TextChange.Length)];

    static string ChangeOf(MacroStep s)
    {
        string text = V(string.IsNullOrWhiteSpace(s.Text) ? "(no text)" : Plain(s.Text)), part = V($"\"{Plain(s.Arguments ?? "")}\"");
        return s.Edit switch
        {
            TextChange.Find => $"Find {part} in {text} and save it",
            TextChange.Split => s.X == null ? $"Split {text} into lines" : $"Take part {Number(s, StepNumbers.X, s.X)} of {text}",
            TextChange.Part => $"Take letters of {text} from {Number(s, StepNumbers.X, s.X)} on",
            TextChange.Upper => $"Change {text} to capital letters and save it",
            TextChange.Lower => $"Change {text} to small letters and save it",
            TextChange.Trim => $"Take extra spaces off {text} and save it",
            TextChange.Length => $"Count the letters of {text}",
            _ => $"Replace {part} with {V($"\"{Plain(s.To ?? "")}\"")} in {text} and save it"
        };
        static string Plain(string t) => t.ReplaceLineEndings(" ") is var line && line.Length > 40 ? line[..40] + "…" : line;
    }

    static string CellsOf(MacroStep s) => s.Cells switch
    {
        ExcelPart.Row => $"the row {V(string.IsNullOrWhiteSpace(s.Arguments) ? "(none given)" : s.Arguments.Trim())}",
        ExcelPart.LastRow => "the number of the last row",
        ExcelPart.NewRow => "a new row",
        _ => $"the cell {V(string.IsNullOrWhiteSpace(s.Arguments) ? "(none given)" : s.Arguments.Trim())}"
    };

    /// <summary>Where the lines of a data list are.</summary>
    static string ListName(MacroStep s) => s.Target == null ? "the list" : string.IsNullOrWhiteSpace(s.Target) ? "a file (none chosen)" : FileName(s.Target);

    static string Texts(MacroStep s) => s.Texts is { Count: > 0 } all ? $"the text {string.Join(" or ", all.Select(t => V($"\"{t}\"")))}" : "a text (none given)";

    public static readonly (string Name, WhichPlace Value)[] Places =
    [
        ("the first from the top", WhichPlace.Top), ("the first from the bottom", WhichPlace.Bottom), ("the first from the left", WhichPlace.Left), ("the first from the right", WhichPlace.Right),
        ("the one nearest to the center", WhichPlace.Center), ("the one nearest to the mouse", WhichPlace.Mouse), ("a random one", WhichPlace.Any), ("none: do not move", WhichPlace.None)
    ];

    /// <summary>The settings that <see cref="Describe(MacroStep)"/> leaves out.</summary>
    public static string Details(MacroStep s)
    {
        if (s.If != null) return string.Join(", ", new[] { s.IfOnce == true ? "checked only the first time" : "", Details(s.If) }.Where(t => t.Length > 0));
        var all = new List<string>();
        void Add(bool when, string text) { if (when) all.Add(text); }
        Add(s is { Kind: StepKind.Obs, Obs: ObsAction.Source } && !string.IsNullOrWhiteSpace(s.Title), $"in the scene {s.Title}");
        Add(s.InWindow == true, "in the window in front");
        Add(s.Remember == true, "kept after DeviceMacro closes");
        Add(s.Image != null && s.Kind is StepKind.Click or StepKind.MouseDown, "finds the button by its picture");
        Add(s.RandomPixels > 0 || StepNumbers.Any(s, StepNumbers.RandomPixels), $"± {Number(s, StepNumbers.RandomPixels, s.RandomPixels)} px");
        bool stays = s.MoveThere != true && s.Kind is StepKind.FindPixel or StepKind.WaitPixel or StepKind.IfPixel or StepKind.FindImage or StepKind.WaitImage or StepKind.IfImage or StepKind.FindText or StepKind.IfText or StepKind.ScanCode or StepKind.IfCode or StepKind.FindObject or StepKind.WaitObject or StepKind.IfObject;
        Add(s.Wander != null && !stays, $"wandering {s.Wander}%");
        Add(s.Kind == StepKind.Text && s.Ms > 0 || s.Kind == StepKind.Text && StepNumbers.Any(s, StepNumbers.Ms), $"{Number(s, StepNumbers.Ms, s.Ms)} ms per letter");
        Add(s.Kind is StepKind.Focus or StepKind.CloseWindow or StepKind.PlaceWindow or StepKind.ChangeWindow or StepKind.WaitWindow or StepKind.IfWindow or StepKind.IfWindowActive && !string.IsNullOrEmpty(s.Target) && !string.IsNullOrEmpty(s.Title), $"title contains \"{s.Title}\"");
        Add(!string.IsNullOrWhiteSpace(s.Arguments), s.Kind == StepKind.Ask ? $"suggests \"{Short(s.Arguments)}\"" : s.Kind == StepKind.Choose ? $"opens in {Short(s.Arguments)}" : s.Arguments ?? "");
        if (s.Kind == StepKind.Choose)
        {
            if (s.Choice is null or ChoiceOf.List) all.Add(s.Texts is { Count: > 0 } lines ? Short(string.Join(" / ", lines)) : "the list is empty");
            Add(s is { Choice: ChoiceOf.File, Texts.Count: > 0 }, $"only {string.Join(", ", s.Texts ?? [])}");
            Add(s.Choice == ChoiceOf.Duration, $"{Time(s, StepNumbers.Ms, s.Ms ?? Choices.UsualDurationMs)} at first, in {Choices.Durations.FirstOrDefault(d => d.Format == s.Format, Choices.Durations[0]).Name}");
            Add(s.Choice == ChoiceOf.Date, $"as {Choices.FormatOf(s)}");
        }
        Add(s.Kind == StepKind.CatchFailure, $"goes to label {LabelName(s)}{(string.IsNullOrWhiteSpace(s.Variable) ? "" : $", why to {VariableName(s)}")}");
        Add(s.Silent == true, "without a sound");
        Add(s.AsAdmin == true, "as administrator");
        Add(s.Finish == true && s.Kind != StepKind.Text, s.Kind == StepKind.Launch ? "waits until open" : s.Kind == StepKind.WaitFile ? "when nothing writes to it" : "waits until done");
        Add(s.Kind == StepKind.Text && s.Finish == false && s.Ms > 0, "does not wait");
        Add(s.Tolerance > 0 || StepNumbers.Any(s, StepNumbers.Tolerance), $"threshold level {Number(s, StepNumbers.Tolerance, s.Tolerance)}");
        Add(s.Threshold != null, $"threshold level {VoiceListener.Score(s.Threshold ?? 0)}");
        Add(s.Sentences == false, "not in sentences");
        Add(s.FindsSizes, $"in any size, {Number(s, StepNumbers.Alike, s.Alike ?? SizeSearch.UsualAlike)} % alike");
        Add(s.Kind == StepKind.WaitScreen && (s.Count > 0 || StepNumbers.Any(s, StepNumbers.Count)), $"at least {Number(s, StepNumbers.Count, s.Count)}% of it");
        Add(s is { Kind: StepKind.WaitTime, GoOn: true }, s.On == DaysOf.Date ? "goes on at once if it has passed" : "goes on at once if it has passed today");
        Add(s.Kind is StepKind.WaitTime or StepKind.IfTime && !string.IsNullOrWhiteSpace(s.Target), $"in the time zone {s.Target}");
        Add(s.Area == SearchArea.Window && s.Kind != StepKind.WaitScreen, "in the window in front");
        Add(s.Area == SearchArea.Region && s.Region is { Count: 4 }, s.Region is [var x, var y, var w, var h] ? $"area {Number(s, StepNumbers.Region[0], x)}, {Number(s, StepNumbers.Region[1], y)}, {Number(s, StepNumbers.Region[2], w)} x {Number(s, StepNumbers.Region[3], h)}" : "");
        Add(s.Area == SearchArea.Place, $"at {Spot(s)}");
        if (s.Kind == StepKind.Record)
        {
            Add(s.Device != null, $"{(s.Playing == true ? "computer sound" : "microphone")}: {(s.Device is { Length: > 0 } device ? device : "Windows default")}");
            Add(s is { Turn: Turn.Off, Device: null } or { Turn: Turn.On, Pauses: true, Device: null }, "every recording");
            if (s.RecordsFor) all.Add($"ends after {Time(s, StepNumbers.Ms, s.Ms)}");
            if (s.EndsRecording && s.After is ClipAfter.Open or ClipAfter.SaveAndOpen) all.Add($"opens ClipMacro{(s.OpenIn == OpenIn.Tab ? " in a tab" : "")}{(s.OpensMinimized == true ? " minimized" : "")}");
            if (s.EndsRecording && s.After is ClipAfter.Save or ClipAfter.SaveAndOpen)
            {
                all.Add($"saves as {SoundFormats.First(f => f.Value == (s.SoundAs ?? SoundFormat.Wav)).Name}{(string.IsNullOrWhiteSpace(s.To) ? "" : $" to {s.To.Trim()}")}");
            }
            if (s.EndsRecording && s.After != null) all.AddRange(SoundFixNames.Where(f => s.Fixes?.Contains(f.Value) == true).Select(f => Lower(f.Name)));
        }
        Add(s.Kind == StepKind.RecordScreen && s.EndsRecording && s.Shot == ShotAfter.SaveAndOpen, $"opens VideoMacro{(s.OpensMinimized == true ? " minimized" : "")}");
        Add(s.Kind == StepKind.RecordScreen && s.Turn != Turn.Off && !string.IsNullOrWhiteSpace(s.To), $"saves to {s.To?.Trim()}");
        Add(s is { Kind: StepKind.Screenshot, Shot: ShotAfter.Open or ShotAfter.SaveAndOpen }, $"opens ImageMacro{(s.OpenIn == OpenIn.Window ? " in a new window" : "")}{(s.OpensMinimized == true ? " minimized" : "")}");
        Add(s.AnySpot == true && !stays, "random spot");
        Add(s is { MoveThere: true, AnySpot: not true, MouseSpot: not (null or SpotOn.Middle) }, $"to {Spots.First(p => p.Value == (s.MouseSpot ?? SpotOn.Middle)).Name}");
        Add(s is { MoveThere: true, Which: not (null or WhichPlace.Top) }, $"of many {Places.First(p => p.Value == (s.Which ?? WhichPlace.Top)).Name}");
        Add(s.SavedSpot is not (null or SpotOn.Middle) && MacroVariables.Spot(s) != null, $"X and Y from {Spots.First(p => p.Value == (s.SavedSpot ?? SpotOn.Middle)).Name}");
        Add(s.SavedWhich != null && s.SavedWhich != (s.Which ?? WhichPlace.Top) && MacroVariables.Place(s).Count > 0, $"variables from {Places.First(p => p.Value == (s.SavedWhich ?? WhichPlace.Top)).Name}");
        Add(s is { Kind: StepKind.IfVoice, Aloud: true }, "asked aloud");
        Add(s.Kind == StepKind.Dictate, $"ends after {Time(s, StepNumbers.Ms, s.Ms ?? VoiceCommands.UsualSilence)} of silence");
        Add(s is { Kind: StepKind.Dictate, PlainWords: true }, "small letters without punctuation");
        Add(s.Kind is StepKind.WaitVoice or StepKind.Dictate or StepKind.IfVoice && !string.IsNullOrEmpty(s.Device), $"microphone: {s.Device}");
        if (s.Hear is { } hear) Add(true, hear.OneWindow ? $"from {(string.IsNullOrEmpty(hear.Program) ? "a window (none chosen)" : hear.Program)}"
            : $"{(hear.Microphone ? "microphone" : "computer sound")}{(hear.Device.Length > 0 ? $": {hear.Device}" : "")}");
        bool speaks = s.Kind == StepKind.Speak || s is { Kind: StepKind.IfVoice, Aloud: true };
        Add(speaks && s.Voice != null, s.Voice ?? "");
        Add(speaks && s.Output != null, $"on {(s.Output is { Length: > 0 } output ? output : "the output of Windows")}");
        Add(s.Kind is StepKind.IfAsk or StepKind.IfVoice && (s.TimeoutMs > 0 || StepNumbers.Any(s, StepNumbers.TimeoutMs)), $"at most {Time(s, StepNumbers.TimeoutMs, s.TimeoutMs)}, then {(s.Label != null || s.GoOn == false ? Otherwise(s) : s.LateBranch != null ? $"starts {BranchName(s.LateBranch)} and No" : "No")}");
        bool waits = s.Kind is StepKind.Ask or StepKind.Choose or StepKind.WaitVoice or StepKind.Dictate or StepKind.WaitSound or StepKind.WaitWindow or StepKind.WaitProcess or StepKind.WaitInput or StepKind.WaitPixel or StepKind.WaitImage or StepKind.WaitObject or StepKind.WaitScreen or StepKind.WaitClipboard or StepKind.WaitFile or StepKind.FindPixel or StepKind.FindImage or StepKind.FindText or StepKind.ScanCode or StepKind.FindObject || s is { Kind: StepKind.ReadText or StepKind.ReadCode or StepKind.ScanObjects or StepKind.Screenshot or StepKind.RecordScreen, Area: SearchArea.Drawn };
        Add(waits, s.TimeoutMs > 0 || StepNumbers.Any(s, StepNumbers.TimeoutMs) ? $"at most {Time(s, StepNumbers.TimeoutMs, s.TimeoutMs)}, then {Otherwise(s)}" : "without a time limit");
        Add(s.Kind is StepKind.ReadText or StepKind.ReadCode && s.Area != SearchArea.Drawn && HasOtherwise(s), $"{Otherwise(s)} if there is no {(s.Kind == StepKind.ReadCode ? "code" : "text")}");
        Add(s.Kind == StepKind.ScanObjects && s.Area != SearchArea.Drawn && HasOtherwise(s), $"{Otherwise(s)} if there are no objects");
        Add(s is { Kind: StepKind.ReadText, CleanText: true }, "clean text");
        Add(s is { Kind: StepKind.ScanObjects, Tell: true }, "shows it too");
        Add(s.Kind is StepKind.FindObject or StepKind.IfObject or StepKind.WaitObject or StepKind.ScanObjects && ((s.Sure ?? ScreenObjects.UsualSure) != ScreenObjects.UsualSure || StepNumbers.Any(s, StepNumbers.Sure)), $"at least {Number(s, StepNumbers.Sure, s.Sure)}% sure");
        Add(s.Kind == StepKind.AppVolume && HasOtherwise(s), $"{Otherwise(s)} if the app is not open");
        Add(s is { Kind: StepKind.PowerShell, Finish: true } && HasOtherwise(s), $"{Otherwise(s)} if the command fails");
        Add(s is { Kind: StepKind.CreateVariable, Keep: true }, "keeps the value it has");
        Add(s is { Kind: StepKind.SaveVariable, To: not null } or { Kind: StepKind.ScanCode or StepKind.ReadText or StepKind.ReadCode or StepKind.ScanObjects or StepKind.Dictate, SaveTo: SaveTo.File }, s.Append == true ? "adds to the end" : "replaces what is in the file");
        Add(s.Attach is Attachment.Screen or Attachment.Window, $"with a picture of the {(s.Attach == Attachment.Screen ? "screen" : "active window")}");
        Add(s.Attach == Attachment.File, $"with the file {FileName(s.Target)}");
        Add(s.Kind is StepKind.ReadExcel or StepKind.WriteExcel || MacroVariables.IsExcelRows(s) ? !string.IsNullOrWhiteSpace(s.Title) : false, $"on the sheet {s.Title?.Trim()}");
        Add(s.SkipFirst == true && MacroVariables.IsExcelRows(s), "without the titles");
        Add(s.Pattern == true && s.Edit is null or TextChange.Replace or TextChange.Find, "with a pattern");
        Add(s is { Kind: StepKind.ChangeText, Edit: TextChange.Find, AllMatches: true }, "all of them");
        Add(s is { Kind: StepKind.ListFolder, AllMatches: true }, "also in the folders inside");
        Add(s.Kind == StepKind.MouseDrag, $"in {Time(s, StepNumbers.Ms, s.Ms ?? 500)}");
        Add(s.Kind == StepKind.DataList, s.StartOver == true ? "then starts again" : $"then {Otherwise(s)}");
        Add(s is { Kind: StepKind.DataList, Keep: true }, "goes on from the next line when played again");
        Add(s.Kind is not (StepKind.AppVolume or StepKind.SystemVolume or StepKind.Brightness) && s.Volume is { } v && (v != 100 || StepNumbers.Any(s, StepNumbers.Volume)), $"volume {Number(s, StepNumbers.Volume, s.Volume)}%");
        Add(s.Kind is StepKind.Print or StepKind.PrintWindow, $"on {Word(s, StepWords.Printer, s.Printer ?? "the default printer")}");
        Add(s.Kind == StepKind.Wallpaper, WallpaperFits.First(f => f.Value == (s.Fit ?? WallpaperFit.Fill)).Name.ToLowerInvariant());
        Add(s.Kind == StepKind.Wallpaper && s.Count != null, $"screen {Number(s, StepNumbers.Count, s.Count)}");
        Add(s.Kind == StepKind.Office, Keys(s.Shortcut));
        Add(s.Kind == StepKind.Office && s.ToFront != true, "to the window in front");
        Add(s.Kind == StepKind.MousePath, $"{Time(MouseTrail.Parse(s.Trail).Sum(p => p.Ms))}");
        return string.Join(", ", all);
    }

    static string Look(string color, PadEffect effect) =>
        effect is PadEffect.Off or PadEffect.Rainbow ? PadEffects.First(e => e.Value == effect).Name.ToLowerInvariant() : $"{color}, {PadEffects.First(e => e.Value == effect).Name.ToLowerInvariant()}";

    public static string Click(MouseButton? b) => b is MouseButton.Forward or MouseButton.Back ? $"{b}" : $"{b ?? MouseButton.Left} click";

    public static string Media(MediaAction? a) => MediaActions.First(x => x.Value == (a ?? MediaAction.PlayPause)).Name;

    public static readonly (string Name, MidiKind Value)[] MidiKinds =
        [("Note", MidiKind.Note), ("Control change (CC)", MidiKind.Control), ("Program change", MidiKind.Program), ("Fader", MidiKind.Fader)];

    public static string MidiText(PadMidi m) => m.Kind switch
    {
        MidiKind.Note => $"Note {PadMidi.NoteName(m.Number)}",
        MidiKind.Control => $"CC {m.Number}",
        MidiKind.Program => $"Program {m.Number}",
        _ => $"Fader CC {m.Number}"
    };

    /// <summary>The short text for a button on the device picture.</summary>
    public static string Describe(Config config, string device, string button, string standard)
    {
        if (config.CurrentOf(device).ActionOf(device, button) is not { } a) return standard;
        // A button can have something for a long press only, for example.
        return a is { Kind: ActionKind.Default, Ways: { } ways } && standard.Length == 0 ? string.Join(", ", ways.Select(w => $"{Way(w.Key)}: {Describe(config, w.Value, "")}")) : Describe(config, a, standard);
    }

    public static string ClaudeText(ClaudeKey k) => k switch { ClaudeKey.Week => "Claude Code: used this week", ClaudeKey.Allow => "Claude Code: allow", ClaudeKey.Deny => "Claude Code: deny", _ => "Claude Code: used of 5 hours" };

    /// <summary>Set by the app, as the names of pages.</summary>
    public static Func<string, string?> FindShowName { get; set; } = _ => null;
    static string? ShowName(string? id) => id == null ? null : FindShowName(id);

    static string KeyLight(MacroStep s)
    {
        string keys = s.Texts is { Count: > 0 } k ? k.Count > 4 ? $"{k.Count} keys" : string.Join(", ", k.Select(x => KeyLabels.InMacro(x))) : "the whole keyboard";
        return s.Light switch
        {
            LightStep.Flash => $"Flash the whole keyboard {s.Color} {(s.Count ?? 3) switch { 1 => "once", var n => $"{n} times" }}",
            LightStep.Back => $"Give {keys} the usual lights back",
            _ => $"Light {keys} {s.Color}{(s.Ms is > 0 and var ms ? $" for {Time(s, StepNumbers.Ms, ms)}" : "")}"
        };
    }

    /// <summary>A way to use a button besides a plain press.</summary>
    public static string Way(ButtonWay w) => w switch
    {
        ButtonWay.Long => "Long press",
        ButtonWay.Double => "Double press",
        ButtonWay.Second => "In the second layer",
        _ => $"Hold and move {w.ToString().ToLowerInvariant()}"
    };

    public static string Describe(Config config, ButtonAction a, string standard)
    {
        return a.Kind switch
        {
            ActionKind.Disabled => "Disabled",
            ActionKind.Media => Media(a.Media),
            ActionKind.Key => $"Key {KeyLabels.InMacro(a.Key)}",
            ActionKind.Click => Click(a.Button),
            ActionKind.Shortcut => Shortcuts.FirstOrDefault(s => s.Keys.SequenceEqual(a.Shortcut ?? [])).Name ?? Keys(a.Shortcut),
            ActionKind.Page => DeckPageText(a.Page),
            ActionKind.Step when a.Step is { } step => LinkText(step),
            ActionKind.Axis => $"Controller: {Lower(AxisName(a.Axis))}",
            ActionKind.Midi when a.Midi is { } midi => MidiText(midi),
            ActionKind.Stealth => "Stealth",
            ActionKind.Layer => "Second layer",
            ActionKind.Load => $"{(a.Load ?? Load.Cpu).Name()} {(a.Load == Load.GpuTemperature ? "temperature" : "load")}",
            ActionKind.Variable => $"Value of {a.Variable}",
            ActionKind.Song => "Playing song",
            ActionKind.ClaudeUse or ActionKind.ClaudeAnswer => ClaudeText(a.Claude ?? (a.Kind == ActionKind.ClaudeUse ? ClaudeKey.FiveHours : ClaudeKey.Allow)),
            ActionKind.Counter => "Counter",
            ActionKind.Stopwatch => "Stopwatch",
            ActionKind.Timer => $"Timer: {DeckTool.Length(a.Seconds ?? DeckTool.FirstSeconds)}",
            ActionKind.Clock => $"Clock: {Lower(Clocks.First(c => c.Value == (a.Clock ?? ClockStyle.Time)).Name)}",
            ActionKind.Macro when config.FindMacro(a.MacroId) is { } m => m.Name,
            _ => standard
        };
    }
}
