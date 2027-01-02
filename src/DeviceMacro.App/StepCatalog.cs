using Avalonia.Media;
using DeviceMacro.Core;
using MouseButton = DeviceMacro.Core.MouseButton;

namespace DeviceMacro.App;

/// <summary>A kind of step that can be added. Without settings it goes to the macro at once.</summary>
public sealed record StepChoice(string Name, Func<MacroStep> Make, bool HasSettings = true)
{
    /// <summary>What can be chosen at the top of the step's window. Empty when the step does only one thing.</summary>
    public IReadOnlyList<StepWay> Ways { get; init; } = [];
    /// <summary>Keeps what was already given, such as the image or the window, when another way is chosen.</summary>
    public Action<MacroStep, MacroStep>? Carry { get; init; }

    /// <summary>The way that a step of a macro is, or null when it is some other step.</summary>
    public StepWay? WayOf(MacroStep s) => Ways.FirstOrDefault(w => w.Is(s));
}

/// <summary>One way of a step that can do many things. Without a label it is a part of another way, and only the search shows it on its own.</summary>
public sealed record StepWay(string? Label, StepChoice Choice, Func<MacroStep, bool> Is);

/// <summary>A part of a menu that opens beside it. Without a name, its steps are in the menu itself.</summary>
public sealed record StepMenu(string Name, params StepChoice[] Choices);

/// <summary>One picture on the left edge of the recorder, with its steps.</summary>
public sealed record StepGroup(string Name, string Color, string Picture, params StepMenu[] Menus)
{
    public IReadOnlyList<StepChoice> Choices { get; } = [.. Menus.SelectMany(m => m.Choices)];
    public IBrush Brush { get; } = Themes.Tone(Color);
    /// <summary>The background of the step's line.</summary>
    public IBrush Tint { get; } = new SolidColorBrush(Avalonia.Media.Color.Parse(Color), 0.13).ToImmutable();
    /// <summary>Drawn with lines on a canvas of 24 by 24.</summary>
    public Geometry Shape { get; } = Geometry.Parse(Picture);
}

/// <summary>Every step of a macro, by the groups on the left edge of the recorder. The menus stay short: ways of doing the same thing are chosen at the top of the step's window.
/// A new step goes to the menu of what it is about. If it waits for something or is an IF, it goes to the Wait menu or the IF menu too.</summary>
public static class StepCatalog
{
    static StepChoice Plain(string name, StepKind kind) => new(name, () => new() { Kind = kind }, false);
    static StepChoice Power(string name, PowerAction action) => new(name, () => new() { Kind = StepKind.Power, Power = action }, false);
    static StepChoice Choose(string name, ChoiceOf what, string? format = null) => new(name, () => new() { Kind = StepKind.Choose, Choice = what, Text = "", Format = format, TimeoutMs = 0 });
    static StepChoice Obs(string name, ObsAction action) => new(name, () => new() { Kind = StepKind.Obs, Obs = action }, action != ObsAction.SaveReplay);
    static StepChoice Discord(string name, DiscordAction action) => new(name, () => new() { Kind = StepKind.Discord, Discord = action }, action != DiscordAction.Leave);
    static StepMenu Here(params StepChoice[] choices) => new("", choices);

    /// <summary>Types what the person says. Also on the buttons of devices.</summary>
    public static MacroStep SpeechToText() => new() { Kind = StepKind.Dictate, Ms = VoiceCommands.UsualSilence, TimeoutMs = 10_000, GoOn = true, SaveTo = SaveTo.Typed, SpaceAfter = true, Variable = "" };

    /// <summary>A way whose steps are known by their kind.</summary>
    static StepWay Way(string label, StepChoice c) => Way(label, c, c.Make().Kind);
    static StepWay Way(string label, StepChoice c, params StepKind[] kinds) => new(label, c, s => kinds.Contains(s.Kind));

    /// <summary>One step of the menu that can do many things. The first way is there at first.</summary>
    static StepChoice Join(string name, Action<MacroStep, MacroStep>? carry, params StepWay[] ways) => new(name, ways[0].Choice.Make) { Ways = ways, Carry = carry };

    // --- what stays when another way is chosen ------------------------------------------

    static void Looks(MacroStep from, MacroStep to)
    {
        if (from.Image != null) (to.Image, to.Frame, to.AnySize, to.Alike, to.X, to.Y) = (from.Image, from.Frame, from.AnySize, from.Alike, from.X, from.Y);
        if (from.Color != null) to.Color = from.Color;
        // An IF and a wait look at one pixel, and finding looks for any of them.
        if (from.Kind is StepKind.WaitPixel or StepKind.IfPixel && to.Kind is StepKind.WaitPixel or StepKind.IfPixel) (to.X, to.Y) = (from.X, from.Y);
        if (from.Texts is { Count: > 0 }) (to.Texts, to.WholeWords) = (from.Texts, from.WholeWords);
        foreach (string n in new[] { StepNumbers.Tolerance, StepNumbers.Sure, StepNumbers.Alike }) StepNumbers.Set(to, n, StepNumbers.Of(from, n));
        foreach (string w in new[] { StepWords.Color, StepWords.Image }) StepWords.Set(to, w, StepWords.Of(from, w));
        if (from.Tolerance != null) to.Tolerance = from.Tolerance;
        if (from.Sure != null) to.Sure = from.Sure;
        if (Finds(from) && Finds(to))
        {
            to.FoundVariable = from.FoundVariable;
            (to.SpotVariable, to.SavesSpot, to.SavesArea, to.SavedSpot, to.SavedWhich) = (from.SpotVariable, from.SavesSpot, from.SavesArea, from.SavedSpot, from.SavedWhich);
            // Finding a code saves its content another way than an IF.
            if (to.Kind is not (StepKind.ScanCode or StepKind.IfCode)) to.Variable = from.Variable;
        }
        if (from.Area is SearchArea.Window or SearchArea.Region && to.Area != null) 
        {
            (to.Area, to.Region) = (from.Area, from.Region);
            foreach (string side in StepNumbers.Region) StepNumbers.Set(to, side, StepNumbers.Of(from, side));
        }
    }
    /// <summary>The step can save the place of what it finds.</summary>
    static bool Finds(MacroStep s) => s.Kind is StepKind.FindPixel or StepKind.FindImage or StepKind.WaitImage or StepKind.IfImage or StepKind.FindText or StepKind.IfText or StepKind.ScanCode or StepKind.IfCode
        or StepKind.FindObject or StepKind.WaitObject or StepKind.IfObject;

    static void Same(MacroStep from, MacroStep to) => (to.Target, to.Title) = (from.Target, from.Title);
    static void Words(MacroStep from, MacroStep to) => to.Text = from.Text;
    static void Name(MacroStep from, MacroStep to) => (to.Variable, to.Text) = (from.Variable, from.Text);
    static void Battery(MacroStep from, MacroStep to) => (to.Part, to.Variable) = (from.Part, from.Variable);
    static void Speech(MacroStep from, MacroStep to) => (to.Language, to.Device, to.Ms, to.PlainWords) = (from.Language, from.Device, from.Ms, from.PlainWords);
    static void Signal(MacroStep from, MacroStep to)
    {
        if (to.Kind != StepKind.ReadSignal && from.Kind != StepKind.ReadSignal) (to.Least, to.Most) = (from.Least, from.Most);
    }
    static void ProfileOf(MacroStep from, MacroStep to)
    {
        to.Profile = from.Profile;
        if (from.Part != null && to.Part != null) to.Part = from.Part;
    }

    // --- steps that are in many menus, or that are ways of one step ---------------------

    static readonly StepChoice
        WaitPixel = new("Wait for pixel color", () => new() { Kind = StepKind.WaitPixel, Color = "#FF0000", X = 0, Y = 0, TimeoutMs = 0 }),
        IfPixel = new("IF pixel has a color", () => new() { Kind = StepKind.IfPixel, Color = "#FF0000", X = 0, Y = 0 }),
        WaitImage = new("Wait for an image", () => new() { Kind = StepKind.WaitImage, Tolerance = 0, Area = SearchArea.Screen, TimeoutMs = 0 }),
        IfImage = new("IF image is found", () => new() { Kind = StepKind.IfImage, Tolerance = 0, Area = SearchArea.Place }),
        IfText = new("IF text is found (OCR)", () => new() { Kind = StepKind.IfText, Texts = [], WholeWords = true, Area = SearchArea.Screen }),
        IfCode = new("IF barcode / QR code is found", () => new() { Kind = StepKind.IfCode, Area = SearchArea.Screen }),
        WaitObject = new("Wait for an object", () => new() { Kind = StepKind.WaitObject, Texts = [], Area = SearchArea.Screen, TimeoutMs = 0 }),
        IfObject = new("IF object is found", () => new() { Kind = StepKind.IfObject, Texts = [], Area = SearchArea.Screen }),
        WaitScreen = new("Wait for a change on the screen", () => new() { Kind = StepKind.WaitScreen, Area = SearchArea.Region, Region = [0, 0, 400, 300], Tolerance = 0, TimeoutMs = 0 }),
        WaitClipboard = new("Wait for a change on the clipboard", () => new() { Kind = StepKind.WaitClipboard, TimeoutMs = 0 }),
        IfClipboard = new("IF clipboard text", () => new() { Kind = StepKind.IfClipboard, Test = TextTest.Equals, Text = "" }),
        WaitBranch = new("Wait for a branch to end", () => new() { Kind = StepKind.WaitBranch, Branch = "", TimeoutMs = 0 }),
        WaitFile = new("Wait for a file or folder", () => new() { Kind = StepKind.WaitFile, Target = "", TimeoutMs = 0 }),
        IfFile = new("IF file or folder exists", () => new() { Kind = StepKind.IfFile, Target = "" }),
        WaitInput = new("Wait for a key or mouse button", () => new() { Kind = StepKind.WaitInput, TimeoutMs = 0 }),
        WaitVoice = new("Wait for a voice command", () => new() { Kind = StepKind.WaitVoice, Texts = [], TimeoutMs = 0 }),
        WaitSound = new("Wait for sound", () => new() { Kind = StepKind.WaitSound, Hear = new(), TimeoutMs = 0 }),
        IfAsk = new("Ask Yes or No", () => new() { Kind = StepKind.IfAsk, Text = "", TimeoutMs = 0 }),
        IfVoice = new("Ask Yes or No by voice", () => new() { Kind = StepKind.IfVoice, Text = "", TimeoutMs = 0 }),
        IfIdle = new("IF computer is idle", () => new() { Kind = StepKind.IfIdle, Ms = 300_000 }),
        IfTime = new("IF time or day", () => new() { Kind = StepKind.IfTime, Text = "08:00", To = "16:00" }),
        IfBluetooth = new("IF Bluetooth is connected", () => new() { Kind = StepKind.IfBluetooth, Target = "" }),
        WaitSignal = new("Wait for Wi-Fi signal strength", () => new() { Kind = StepKind.WaitSignal, Least = 50, TimeoutMs = 0 }),
        IfSignal = new("IF Wi-Fi signal strength", () => new() { Kind = StepKind.IfSignal, Least = 50 }),
        IfNearWifi = new("IF Wi-Fi network is found", () => new() { Kind = StepKind.IfNearWifi, Target = "" }),
        IfNearBluetooth = new("IF Bluetooth device is found", () => new() { Kind = StepKind.IfNearBluetooth, Target = "" }),
        IfVariable = new("IF variable", () => new() { Kind = StepKind.IfVariable, Variable = "", Test = TextTest.Equals, Text = "" }),
        IfDevice = new("IF device is connected", () => new() { Kind = StepKind.IfDevice, Part = "" }),
        IfProfile = new("IF device profile is active", () => new() { Kind = StepKind.IfProfile, Part = "" }),
        WaitWindow = Join("Wait for a window or program", (from, to) => to.Target = from.Target,
            Way("Window", new("Wait for a window", () => new() { Kind = StepKind.WaitWindow, Target = "", Title = "", TimeoutMs = 0 })),
            Way("Program", new("Wait for a program", () => new() { Kind = StepKind.WaitProcess, Target = "", TimeoutMs = 0 }))),
        IfWindow = Join("IF window or program is open", (from, to) => to.Target = from.Target,
            Way("Window", new("IF window is open or active", () => new() { Kind = StepKind.IfWindow, Target = "", Title = "" }), StepKind.IfWindow, StepKind.IfWindowActive),
            Way("Program", new("IF program is running", () => new() { Kind = StepKind.IfProgram, Target = "" }))),
        IfBattery = Join("IF battery", Battery,
            Way("Battery level", new("IF battery level", () => new() { Kind = StepKind.IfBattery, Part = "", Test = TextTest.Less, Count = Core.Conditions.UsualLow })),
            Way("Battery is charging", new("IF battery is charging", () => new() { Kind = StepKind.IfCharging, Part = "" }))),
        IfLoad = new("IF CPU, GPU or RAM", () => new() { Kind = StepKind.IfLoad, Load = Load.Cpu, Test = TextTest.More, Count = Core.Conditions.UsualHigh }),
        IfNetwork = Join("IF network or server works", null,
            Way("Internet or network", new("IF network is connected", () => new() { Kind = StepKind.IfNetwork, Network = NetworkKind.Internet })),
            Way("Wi-Fi", new("IF Wi-Fi is connected", () => new() { Kind = StepKind.IfWifi, Target = "" })),
            Way("Ping server", new("IF server answers (ping)", () => new() { Kind = StepKind.IfPing, Target = "", TimeoutMs = ServerPing.UsualTime })),
            Way("DNS check", new("IF DNS gives an address", () => new() { Kind = StepKind.IfDns, Target = "", TimeoutMs = ServerPing.UsualTime })));

    static readonly StepChoice AskUser = Join("Ask the user", Words,
        Way("Text", new("Ask for a text", () => new() { Kind = StepKind.Ask, Text = "", TimeoutMs = 0 })),
        Way("Yes or No", IfAsk), Way("Yes or No by voice", IfVoice),
        Chosen("List", Choose("Choose from a list", ChoiceOf.List), ChoiceOf.List),
        Chosen("File or folder", Choose("Choose a file or folder", ChoiceOf.File), ChoiceOf.File, ChoiceOf.Folder),
        Chosen("Date or time", Choose("Choose a date or time", ChoiceOf.Date, Choices.UsualDate), ChoiceOf.Date),
        Chosen("Duration", new("Choose a duration", () => new() { Kind = StepKind.Choose, Choice = ChoiceOf.Duration, Text = "", Ms = Choices.UsualDurationMs, Format = Choices.Durations[0].Format, TimeoutMs = 0 }), ChoiceOf.Duration),
        Chosen("Color", Choose("Choose a color", ChoiceOf.Color), ChoiceOf.Color));
    static StepWay Chosen(string label, StepChoice c, params ChoiceOf[] what) => new(label, c, s => s.Kind == StepKind.Choose && what.Contains(s.Choice ?? ChoiceOf.List));

    static readonly StepGroup
        Mouse = new("Mouse", "#4CAF6A", "M12,3 a6,6 0 0 1 6,6 v6 a6,6 0 0 1 -12,0 v-6 a6,6 0 0 1 6,-6 Z M12,3 v7 M6,10 h12", Here(
            new("Mouse click", () => new() { Kind = StepKind.Click, Button = MouseButton.Left }),
            new("Move mouse", () => new() { Kind = StepKind.MouseMove, X = 0, Y = 0 }),
            new("Drag with the mouse", () => new() { Kind = StepKind.MouseDrag, Button = MouseButton.Left, X = 0, Y = 0, ToX = 0, ToY = 0, Ms = 500 }),
            new("Mouse wheel", () => new() { Kind = StepKind.Scroll, Y = 1 }),
            new("Change mouse speed (DPI)", () => new() { Kind = StepKind.MouseDpi, Count = 800 }))),
        Keyboard = new("Keyboard and text", "#3D9BE9", "M3,6 h18 v12 h-18 Z M6.5,10 h1 M10.5,10 h1 M14.5,10 h1 M17,10 h1 M8,14.5 h8", Here(
            new("Press key", () => new() { Kind = StepKind.KeyPress, Key = "KeyA" }),
            new("Press a shortcut", () => new() { Kind = StepKind.Shortcut, Shortcut = [] }),
            new("Type text", () => new() { Kind = StepKind.Text, Text = "", Ms = 0, Finish = true }),
            new("Type a hidden text", () => new() { Kind = StepKind.TypeSecret, Ms = 0 }),
            new("Type date or time", () => new() { Kind = StepKind.TypeDate, Format = "yyyy-MM-dd HH:mm" })),
            new StepMenu("Clipboard",
                Join("Set or clear the clipboard", null,
                    Way("Set text", new("Set the clipboard text", () => new() { Kind = StepKind.SetClipboard, Text = "" })),
                    Way("Clear", Plain("Clear the clipboard", StepKind.ClearClipboard))),
                Plain("Paste from the clipboard", StepKind.PasteClipboard), WaitClipboard, IfClipboard)),
        Screen = new("Screen", "#B48CF2", "M3,5 h18 v14 h-18 Z M3,16 l5,-5 l4,4 l3,-3 l6,5 M16,9 h.5", Here(
            Join("Find pixel color", Looks,
                Way("Find", new("Find a pixel color", () => new() { Kind = StepKind.FindPixel, Color = "#FF0000", Area = SearchArea.Screen, MoveThere = true, TimeoutMs = 5000 })),
                Way("Wait", WaitPixel), Way("IF", IfPixel)),
            Join("Find image", Looks,
                Way("Find", new("Find an image", () => new() { Kind = StepKind.FindImage, Tolerance = 0, Area = SearchArea.Screen, MoveThere = true, TimeoutMs = 5000 })),
                Way("Wait", WaitImage), Way("IF", IfImage)),
            Join("Find or read text (OCR)", Looks,
                Way("Find", new("Find a text (OCR)", () => new() { Kind = StepKind.FindText, Texts = [], WholeWords = true, Area = SearchArea.Screen, MoveThere = true, TimeoutMs = 5000 })),
                Way("IF", IfText),
                Way("Read all text", new("Read all text (OCR)", () => new() { Kind = StepKind.ReadText, Area = SearchArea.Drawn, TimeoutMs = 30_000, SaveTo = SaveTo.Clipboard, CleanText = true }))),
            Join("Find or read barcode / QR code", Looks,
                Way("Find", new("Find barcode / QR code", () => new() { Kind = StepKind.ScanCode, Area = SearchArea.Screen, SaveTo = SaveTo.Clipboard, TimeoutMs = 5000 })),
                Way("IF", IfCode),
                Way("Read from an area", new("Read barcode / QR code from an area", () => new() { Kind = StepKind.ReadCode, Area = SearchArea.Drawn, TimeoutMs = 30_000, SaveTo = SaveTo.Clipboard }))),
            Join("Find or recognize objects", Looks,
                Way("Find", new("Find an object", () => new() { Kind = StepKind.FindObject, Texts = [], Area = SearchArea.Screen, MoveThere = true, TimeoutMs = 5000 })),
                Way("Wait", WaitObject), Way("IF", IfObject),
                Way("Tell what is there", new("Object recognition", () => new() { Kind = StepKind.ScanObjects, Area = SearchArea.Drawn, TimeoutMs = 30_000, SaveTo = SaveTo.Clipboard, Tell = true }))),
            WaitScreen,
            new("Take a screenshot", () => new() { Kind = StepKind.Screenshot, Area = SearchArea.Screen, SaveAs = ShotFormat.Png, Naming = ShotName.DateTime, Text = Screenshots.FirstName, To = "" }),
            new("Record the screen", () => new() { Kind = StepKind.RecordScreen, Turn = Turn.On, Area = SearchArea.Screen }),
            new("Make a QR code", () => new() { Kind = StepKind.MakeCode, Arguments = "", SaveAs = ShotFormat.Png, Naming = ShotName.DateTime, Text = "QR", To = "" }),
            new("Take a picture with the camera", () => new() { Kind = StepKind.CameraPicture, SaveAs = ShotFormat.Jpg, Naming = ShotName.DateTime, Text = "Camera", To = "" }))),
        Programs = new("Programs and files", "#5BC0BE", "M3,5 h18 v14 h-18 Z M3,9 h18 M6,7 h.5", Here(
            new StepChoice("Open a file or program", () => new() { Kind = StepKind.Launch, Target = "", Arguments = "" })),
            new StepMenu("Windows",
                Join("Change a window", Same,
                    Way("Activate or close", new("Activate or close a window", () => new() { Kind = StepKind.Focus, Target = "", Title = "" }), StepKind.Focus, StepKind.CloseWindow),
                    Way("Move or resize", new("Move or resize a window", () => new() { Kind = StepKind.PlaceWindow, Target = "", Title = "", X = 0, Y = 0, Width = 1280, Height = 720 })),
                    new("Minimize or maximize", new("Minimize or maximize a window", () => new() { Kind = StepKind.ChangeWindow, Change = WindowChange.Minimize, Target = "", Title = "" }),
                        s => s.Kind == StepKind.ChangeWindow && s.Change is not (WindowChange.OnTop or WindowChange.SeeThrough)),
                    new("Always on top", new("Keep a window always on top", () => new() { Kind = StepKind.ChangeWindow, Change = WindowChange.OnTop, Target = "", Title = "" }),
                        s => s is { Kind: StepKind.ChangeWindow, Change: WindowChange.OnTop }),
                    new("See-through", new("Make a window see-through", () => new() { Kind = StepKind.ChangeWindow, Change = WindowChange.SeeThrough, Count = IDesktop.UsualSeeThrough, Target = "", Title = "" }),
                        s => s is { Kind: StepKind.ChangeWindow, Change: WindowChange.SeeThrough })),
                WaitWindow, IfWindow),
            new StepMenu("Files",
                new("Copy, move or delete a file", () => new() { Kind = StepKind.CopyFile, Target = "", To = "", Finish = true }),
                new("Read a file to a variable", () => new() { Kind = StepKind.ReadFile, Target = "" }),
                new("List the files of a folder", () => new() { Kind = StepKind.ListFolder, Target = "" }),
                new("Make a folder", () => new() { Kind = StepKind.MakeFolder, Target = "" }),
                Join("Zip or unzip", null,
                    Way("Zip", new("Zip a file or folder", () => new() { Kind = StepKind.Zip, Target = "", To = "", Finish = true })),
                    Way("Unzip", new("Unzip a file", () => new() { Kind = StepKind.Unzip, Target = "", To = "", Append = true, Finish = true }))),
                Join("Read or write Excel", (from, to) => (to.Target, to.Title) = (from.Target, from.Title),
                    Way("Read", new("Read from Excel", () => new() { Kind = StepKind.ReadExcel, Target = "", Cells = ExcelPart.Cell, Arguments = "" })),
                    Way("Write", new("Write to Excel", () => new() { Kind = StepKind.WriteExcel, Target = "", Cells = ExcelPart.Cell, Arguments = "", Text = "", CreateMissing = true }))),
                WaitFile, IfFile)),
        Computer = new("Computer", "#94A3F0", "M3,4 h18 v12 h-18 Z M12,16 v4 M8,20 h8", Here(
            Join("Shut down, sleep or lock", null, [.. new[] { Power("Shut down", PowerAction.ShutDown), Power("Restart", PowerAction.Restart), Power("Sleep", PowerAction.Sleep), Power("Lock", PowerAction.Lock), Power("Log out", PowerAction.LogOut) }
                .Select(c => new StepWay(c.Name, c, s => s.Kind == StepKind.Power && s.Power == c.Make().Power))]),
            Join("Print", (from, to) => to.Printer = from.Printer,
                Way("Print file", new("Print a file", () => new() { Kind = StepKind.Print, Target = "" })),
                Way("Print page", new("Print page", () => new() { Kind = StepKind.PrintWindow }))),
            new("Change virtual desktop", () => new() { Kind = StepKind.VirtualDesktop, Desktop = DesktopAction.Next }),
            new("Set wallpaper", () => new() { Kind = StepKind.Wallpaper, Target = "", Fit = WallpaperFit.Fill }),
            new("On-Screen Keyboard on or off", () => new() { Kind = StepKind.ScreenKeyboard }),
            new("Run PowerShell command", () => new() { Kind = StepKind.PowerShell, Text = "" }),
            Join("CPU, GPU and RAM", (from, to) => to.Load = from.Load,
                Way("Save to a variable", new("Save CPU, GPU or RAM to a variable", () => new() { Kind = StepKind.SaveLoad, Load = Load.Cpu })),
                Way("IF", IfLoad)),
            IfBattery, IfIdle),
            new StepMenu("Display and sleep",
                new("Screen brightness", () => new() { Kind = StepKind.Brightness, Volume = 50 }),
                Plain("Turn the screen off", StepKind.ScreenOff),
                new("Dark mode on or off", () => new() { Kind = StepKind.DarkMode }),
                new("Keep the computer awake", () => new() { Kind = StepKind.KeepAwake, Turn = Turn.On })),
            new StepMenu("Date and time", IfTime, new("Save the time zone", () => new() { Kind = StepKind.ReadZone, Format = ClockTime.ZoneValues[0].Value }))),
        Web = new("Web and network", "#4FB7E8", "M12,3 a9,9 0 1 0 .01,0 Z M3,12 h18 M12,3 q-7,9 0,18 M12,3 q7,9 0,18", Here(
            new("Open a web address", () => new() { Kind = StepKind.Url, Target = "" }),
            IfNetwork,
            Join("Wi-Fi", null,
                Way("On or off", new("Wi-Fi on or off", () => new() { Kind = StepKind.Wifi })),
                Way("Connect", new("Connect to Wi-Fi", () => new() { Kind = StepKind.ConnectWifi, Target = "", TimeoutMs = NetworkSteps.UsualTime }))),
            Join("Wi-Fi signal strength", Signal,
                Way("Save to a variable", new("Save the Wi-Fi signal strength", () => new() { Kind = StepKind.ReadSignal })),
                Way("Wait", WaitSignal), Way("IF", IfSignal)),
            Join("Bluetooth", (from, to) => to.Target ??= from.Target,
                Way("On or off", new("Bluetooth on or off", () => new() { Kind = StepKind.Bluetooth })),
                Way("Connect a device", new("Connect a Bluetooth device", () => new() { Kind = StepKind.ConnectBluetooth, Target = "", TimeoutMs = NetworkSteps.UsualTime })),
                Way("IF connected", IfBluetooth)),
            Join("Find Wi-Fi networks", (from, to) => to.LastScan = from.LastScan,
                Way("Save a list", new("Scan for Wi-Fi networks", () => new() { Kind = StepKind.ScanWifi })),
                Way("IF found", IfNearWifi)),
            Join("Find Bluetooth devices", null,
                Way("Save a list", new("Scan for Bluetooth devices", () => new() { Kind = StepKind.ScanBluetooth })),
                Way("IF found", IfNearBluetooth)),
            new("Send an e-mail", () => new() { Kind = StepKind.Email, Arguments = "", Title = "", Text = "" }),
            new("Wake another computer", () => new() { Kind = StepKind.WakeComputer, Target = "", Title = "" }))),
        Sound = new("Audio", "#8B7CF6", "M4,9.5 h3.5 l5,-4.5 v14 l-5,-4.5 h-3.5 Z M16,9 q2.5,3 0,6 M18.5,6.5 q5,5.5 0,11", Here(
            Join("Play or stop sounds", null,
                Way("Play a sound file", new("Play a sound", () => new() { Kind = StepKind.Sound, Target = "", Volume = 100 })),
                Way("Play the latest clip", new("Play the latest clip", () => new() { Kind = StepKind.PlayClip, Volume = 100 })),
                Way("Stop sounds", Plain("Stop sounds", StepKind.StopSounds))),
            new("Record sound", () => new() { Kind = StepKind.Record, Turn = Turn.On }),
            new("Save the last 30 seconds", () => new() { Kind = StepKind.SaveLast }),
            WaitSound,
            new("Text to speech", () => new() { Kind = StepKind.Speak, Text = "", Finish = true }),
            new("Media and volume keys", () => new() { Kind = StepKind.Media, Media = MediaAction.PlayPause }),
            new("Change app volume", () => new() { Kind = StepKind.AppVolume, Target = "", Volume = 100 }),
            new("Change the computer's volume", () => new() { Kind = StepKind.SystemVolume, Volume = 50 }),
            new("Mute the computer's microphone", () => new() { Kind = StepKind.MuteMicrophone }),
            new("Change the sound device", () => new() { Kind = StepKind.SoundDevice, Target = "" }))),
        Input = new("User input and messages", "#F2789F", "M9,4 a3.5,3.5 0 1 0 .01,0 Z M2.5,20 v-1.5 a5,5 0 0 1 5,-5 h3 a5,5 0 0 1 5,5 v1.5 M17,9 q2,2.5 0,5 M19.5,6.5 q4,5 0,10", Here(
            AskUser,
            Join("Speech to text", Speech,
                new("Type it", new("Type what you say", SpeechToText), s => s is { Kind: StepKind.Dictate, SaveTo: SaveTo.Typed }),
                new("Save to a variable", new("Save what you say to a variable", () => new() { Kind = StepKind.Dictate, Ms = VoiceCommands.UsualSilence, TimeoutMs = 0 }), s => s.Kind == StepKind.Dictate && s.SaveTo is not (SaveTo.File or SaveTo.Typed)),
                // The empty name is so that no variable comes with it.
                new("Save to a file", new("Save what you say to a file", () => new() { Kind = StepKind.Dictate, Ms = VoiceCommands.UsualSilence, TimeoutMs = 0, SaveTo = SaveTo.File, To = "", Append = true, CreateMissing = true, Variable = "" }),
                    s => s is { Kind: StepKind.Dictate, SaveTo: SaveTo.File })),
            WaitInput, WaitVoice,
            Join("Show a message", Words,
                Way("Window (the macro waits)", new("Show a message", () => new() { Kind = StepKind.Message, Text = "" })),
                Way("Windows notification (the macro goes on)", new("Show a Windows notification", () => new() { Kind = StepKind.Notify, Title = "", Text = "" }))),
            new("Open the wheel menu", () => new() { Kind = StepKind.WheelMenu }))),
        Devices = new("Devices", "#D98CF5", "M2,8 h11 v9 h-11 Z M4.5,11 h.5 M7.5,11 h.5 M10.5,11 h.5 M5,14 h5 M19,7 a3,3 0 0 1 3,3 v4 a3,3 0 0 1 -6,0 v-4 a3,3 0 0 1 3,-3 Z M19,7 v3", Here(
            Join("Device profile", ProfileOf,
                Way("Is profile active", IfProfile),
                new("Change profile", new("Change device profile", () => new() { Kind = StepKind.ChangeProfile, Part = "" }), s => s is { Kind: StepKind.ChangeProfile, Part: not null }),
                new("Change all to profile", new("Change all to profile", () => new() { Kind = StepKind.ChangeProfile }), s => s is { Kind: StepKind.ChangeProfile, Part: null })) with { Make = () => new() { Kind = StepKind.ChangeProfile, Part = "" } },
            IfDevice, IfBattery,
            new("Change the lights of the keyboard", () => new() { Kind = StepKind.KeyLight, Light = LightStep.Color, Color = "#FF0000" }),
            new("Change a headset setting", () => new() { Kind = StepKind.Headset, Headset = HeadsetChange.Noise, Count = HeadsetSession.Next })),
            new StepMenu("Launchpad and Stream Deck",
                Join("Change page", null,
                    Way("Launchpad", new("Change Launchpad page", () => new() { Kind = StepKind.PadPage, Page = PadPage.Next })),
                    Way("Stream Deck", new("Change Stream Deck page", () => new() { Kind = StepKind.DeckPage, Page = DeckPage.Next }))),
                Join("Lights and displays off (Stealth)", null,
                    Way("Launchpad", Plain("Launchpad stealth on or off", StepKind.PadStealth)),
                    Way("Stream Deck", Plain("Stream Deck stealth on or off", StepKind.DeckStealth))),
                new("Change Launchpad pad color", () => new() { Kind = StepKind.PadColor, Color = "#EF4444", Effect = PadEffect.Steady }),
                new("Play a light show on the Launchpad", () => new() { Kind = StepKind.PadShow, Count = 1 })),
            new StepMenu("Game controller",
                new("Press a controller button", () => new() { Kind = StepKind.GamepadPress, Gamepad = GamepadButton.Cross }),
                new("Move a controller stick", () => new() { Kind = StepKind.GamepadStick, Stick = GamepadStick.Left, Way = StickWay.Up, Count = 100, Ms = 500 }),
                new("Sticks move the mouse, on or off", () => new() { Kind = StepKind.StickMouse }),
                new("Steam Controller mouse mode on or off", () => new() { Kind = StepKind.SteamMouse }))),
        Apps = new("Apps", "#A3C644", "M4,4 h6 v6 h-6 Z M14,4 h6 v6 h-6 Z M4,14 h6 v6 h-6 Z M14,14 h6 v6 h-6 Z",
            new StepMenu("Office", [.. OfficeCatalog.Apps.Select(a => new StepChoice($"{a.Name} command", () => new() { Kind = StepKind.Office, Target = a.Program, Text = "", Shortcut = [], ToFront = true }))]),
            new StepMenu("OBS",
                Obs("Switch the scene", ObsAction.Scene), Obs("Mute or unmute a sound", ObsAction.Sound), Obs("Show or hide a source", ObsAction.Source),
                Join("Stream, record or replay", null,
                    new("Stream", Obs("Start or stop the stream", ObsAction.Stream), s => s is { Kind: StepKind.Obs, Obs: ObsAction.Stream }),
                    new("Recording", Obs("Start or stop the OBS recording", ObsAction.Record), s => s is { Kind: StepKind.Obs, Obs: ObsAction.Record or ObsAction.Pause }),
                    new(null, Obs("Pause the OBS recording", ObsAction.Pause), _ => false),
                    new("Replay buffer", Obs("Start or stop the replay buffer", ObsAction.Replay), s => s is { Kind: StepKind.Obs, Obs: ObsAction.Replay or ObsAction.SaveReplay }),
                    new(null, Obs("Save the replay", ObsAction.SaveReplay), _ => false),
                    new("Virtual camera", Obs("Start or stop the virtual camera", ObsAction.Camera), s => s is { Kind: StepKind.Obs, Obs: ObsAction.Camera }))),
            new StepMenu("Discord",
                new("Send a message to a Discord channel", () => new() { Kind = StepKind.DiscordMessage, Text = "" }),
                Discord("Mute or unmute the microphone", DiscordAction.Microphone), Discord("Deafen (stop hearing others)", DiscordAction.Deafen),
                Discord("Change push to talk / voice activity", DiscordAction.PushToTalk), Discord("Leave the call", DiscordAction.Leave))),
        Wait = new("Wait", "#A9B2BD", "M7,3 h10 M7,21 h10 M8,3 v4 l4,5 l-4,5 v4 M16,3 v4 l-4,5 l4,5 v4", Here(
            Join("Wait for a time", null,
                Way("Duration", new("Wait", () => new() { Kind = StepKind.Wait, Ms = 1000 })),
                Way("Clock time", new("Wait for a clock time", () => new() { Kind = StepKind.WaitTime, Text = "12:00" }))),
            WaitInput, WaitVoice, WaitSound, WaitWindow, WaitFile, WaitClipboard, WaitSignal, WaitBranch),
            new StepMenu("Screen", WaitPixel, WaitImage, WaitObject, WaitScreen)),
        Variables = new("Variables", "#38BDF8", "M8,4 q-3,0 -3,3 v2.5 q0,2.5 -2,2.5 q2,0 2,2.5 v2.5 q0,3 3,3 M16,4 q3,0 3,3 v2.5 q0,2.5 2,2.5 q-2,0 -2,2.5 v2.5 q0,3 -3,3 M9.5,9 l5,6 M14.5,9 l-5,6", Here(
            Join("Create or set a variable", Name,
                Way("Set", new("Set a variable", () => new() { Kind = StepKind.SetVariable, Variable = "", Text = "", CreateMissing = true })),
                Way("Create", new("Create a variable", () => new() { Kind = StepKind.CreateVariable, Variable = "", Text = "" }))),
            new("Calculate", () => new() { Kind = StepKind.Calculate, Variable = "", Text = "", CreateMissing = true }),
            new("Change a text", () => new() { Kind = StepKind.ChangeText, Edit = TextChange.Replace, Text = "", Arguments = "", To = "" }),
            new("Next line of a list", () => new() { Kind = StepKind.DataList, Variable = "", Text = "" }),
            new("Save a variable", () => new() { Kind = StepKind.SaveVariable, Variable = "", To = "", Append = true, CreateMissing = true }),
            IfVariable)),
        If = new("IF and ELSE", "#F08A4B", "M12,3 v5 M12,8 l-6,5 v7 M12,8 l6,5 v7 M3.5,17.5 l2.5,2.5 l2.5,-2.5 M15.5,17.5 l2.5,2.5 l2.5,-2.5", Here(
            Plain("ELSE", StepKind.Else), Plain("END IF", StepKind.EndIf), IfVariable, new("IF user answers", IfAsk.Make)),
            new StepMenu("Screen", IfPixel, IfImage, IfText, IfCode, IfObject),
            new StepMenu("Programs and files", IfWindow, IfFile, IfClipboard),
            new StepMenu("Computer and devices", IfTime, IfLoad, IfBattery, IfIdle, IfDevice, IfProfile),
            new StepMenu("Network and Bluetooth", IfNetwork, IfNearWifi, IfSignal, IfBluetooth, IfNearBluetooth)),
        Repeat = new("Repeat", "#F05D5E", "M5,12 a7,7 0 0 1 12,-5 l2,2 M19,4.5 v4.5 h-4.5 M19,12 a7,7 0 0 1 -12,5 l-2,-2 M5,19.5 v-4.5 h4.5", Here(
            Join("REPEAT", null,
                new("Times", new("REPEAT", () => new() { Kind = StepKind.Repeat, Count = 2 }), s => s is { Kind: StepKind.Repeat, If: null, Each: not true }),
                new("IF", new("REPEAT IF", () => new() { Kind = StepKind.Repeat, Count = 2, If = Conditions[0].Make() }), s => s is { Kind: StepKind.Repeat, If: not null, Until: not true }),
                new("UNTIL", new("REPEAT UNTIL", () => new() { Kind = StepKind.Repeat, Count = 0, If = Conditions[0].Make(), Until = true }), s => s is { Kind: StepKind.Repeat, If: not null, Until: true }),
                new("For each line", new("REPEAT for each line", () => new() { Kind = StepKind.Repeat, Each = true, Target = "" }), s => s is { Kind: StepKind.Repeat, Each: true })),
            Plain("Stop repeating (leave the REPEAT)", StepKind.LeaveRepeat), Plain("END REPEAT", StepKind.EndRepeat))),
        Flow = new("Macro", "#E8743B", "M6,21 v-17 M6,4.5 h12 l-3.5,4 l3.5,4 h-12", Here(
            new("Label", () => new() { Kind = StepKind.Label, Label = "" }),
            new("Go to label", () => new() { Kind = StepKind.GoToLabel, Label = "" }),
            new("Catch failures", () => new() { Kind = StepKind.CatchFailure, Label = "", Variable = "" }),
            Join("Run another macro", (from, to) => { to.MacroId = from.MacroId; StepWords.Set(to, StepWords.Macro, StepWords.Of(from, StepWords.Macro)); },
                Way("Wait for its end", new("Run another macro and wait", () => new() { Kind = StepKind.RunMacro })),
                Way("Beside this one", new("Start another macro beside this one", () => new() { Kind = StepKind.StartMacro }))),
            new("Stop another macro", () => new() { Kind = StepKind.StopOtherMacro }),
            Plain("Stop this macro", StepKind.StopMacro),
            new("Write to the log", () => new() { Kind = StepKind.WriteLog, Text = "" }),
            new("Group of steps", () => new() { Kind = StepKind.Group, Text = "", Color = FolderLooks.Colors[0].Hex }),
            new("Comment", () => new() { Kind = StepKind.Comment, Text = "" })),
            new StepMenu("Branches",
                new("Start branch", () => new() { Kind = StepKind.Fork, Branch = "" }),
                WaitBranch,
                new("Stop a branch", () => new() { Kind = StepKind.StopBranch })));

    /// <summary>A step that is in many menus belongs to the first of these, and has its color. Wait comes after the menus of what is waited for.</summary>
    internal static readonly IReadOnlyList<StepGroup> Subjects = [Mouse, Keyboard, Screen, Programs, Computer, Web, Sound, Input, Devices, Apps, Wait, Variables, If, Repeat, Flow];

    /// <summary>The menus in the order of the screen.</summary>
    public static readonly IReadOnlyList<StepGroup> Groups = [Mouse, Keyboard, Wait, .. Subjects.Where(g => g != Mouse && g != Keyboard && g != Wait)];

    /// <summary>Recorded movements and the second half of a press are made by the recorder or in the settings window, so no menu has them.</summary>
    static readonly Dictionary<StepKind, StepGroup> ByKind = new()
    {
        [StepKind.MouseDown] = Mouse, [StepKind.MouseUp] = Mouse, [StepKind.MousePath] = Mouse, [StepKind.KeyDown] = Keyboard, [StepKind.KeyUp] = Keyboard,
        [StepKind.GamepadDown] = Devices, [StepKind.GamepadUp] = Devices, [StepKind.MoveFile] = Programs, [StepKind.DeleteFile] = Programs, [StepKind.CloseWindow] = Programs, [StepKind.EndIf] = If, [StepKind.Else] = If
    };

    static StepCatalog()
    {
        foreach (var g in Subjects)
            foreach (var c in g.Choices.SelectMany(c => c.Ways.Count > 0 ? c.Ways.Select(w => w.Choice) : [c]))
                if (c.Make().Kind is var kind && !ByKind.ContainsKey(kind)) ByKind[kind] = g;
    }

    /// <summary>Every IF on its own, in the order of the IF menu. A REPEAT shows them in a list.</summary>
    public static IReadOnlyList<StepChoice> Conditions => field ??= [IfWindow.Ways[0].Choice, IfWindow.Ways[1].Choice, IfFile, IfClipboard, IfPixel, IfImage, IfText, IfCode, IfObject, IfVariable, IfAsk, IfVoice,
        .. IfBattery.Ways.Select(w => w.Choice), IfLoad, IfTime, IfIdle, IfDevice, IfProfile, .. IfNetwork.Ways.Select(w => w.Choice), IfNearWifi, IfSignal, IfBluetooth, IfNearBluetooth];

    /// <summary>The joined steps of all menus.</summary>
    static IReadOnlyList<StepChoice> Joined => field ??= [.. Groups.SelectMany(g => g.Choices).Where(c => c.Ways.Count > 0).Distinct()];

    /// <summary>The step of the menus that this one is a way of, or null when it does only one thing.</summary>
    public static StepChoice? JoinedOf(MacroStep s) => Joined.FirstOrDefault(c => c.WayOf(s) != null);

    /// <summary>The ways that a step can be changed to. An IF that is in a macro stays one, because the steps up to its END IF belong to it.</summary>
    public static IReadOnlyList<StepWay> WaysFor(MacroStep s, bool isNew) =>
        JoinedOf(s) is { } join && join.Ways.Where(w => w.Label != null && (isNew || w.Choice.Make().IsCondition == s.IsCondition)).ToList() is { Count: > 1 } ways ? ways : [];

    static readonly Dictionary<string, StepGroup> OfSteps = [];

    /// <summary>A group of steps has the color that the person gave it.</summary>
    static StepGroup Colored(string? color)
    {
        color = Rgb.TryParse(color, out var c) ? c.ToHex() : FolderLooks.Colors[0].Hex;
        if (!OfSteps.TryGetValue(color, out var g)) OfSteps[color] = g = new("Group", color, "M3,6.5 q0,-1.5 1.5,-1.5 h4.5 l2,2.5 h8.5 q1.5,0 1.5,1.5 v8.5 q0,1.5 -1.5,1.5 h-15 q-1.5,0 -1.5,-1.5 Z");
        return g;
    }

    public static StepGroup GroupOf(MacroStep s) => s.Kind is StepKind.Group or StepKind.EndGroup ? Colored(s.Color) : s.IsCondition ? If : ByKind.GetValueOrDefault(s.Kind) ?? Flow;

    /// <summary>False for a step that has nothing to choose.</summary>
    public static bool HasSettings(MacroStep s) => WaysFor(s, false).Count > 0 || s.Kind is not (StepKind.PasteClipboard or StepKind.Else or StepKind.EndIf or StepKind.EndRepeat or StepKind.EndGroup or StepKind.LeaveRepeat or StepKind.StopMacro or StepKind.MousePath)
        && s is not { Kind: StepKind.Discord, Discord: DiscordAction.Leave };
}
