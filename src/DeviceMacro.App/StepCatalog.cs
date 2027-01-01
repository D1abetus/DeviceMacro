using Avalonia.Media;
using DeviceMacro.Core;
using MouseButton = DeviceMacro.Core.MouseButton;

namespace DeviceMacro.App;

/// <summary>A kind of step that can be added. Without settings it goes to the macro at once.</summary>
public sealed record StepChoice(string Name, Func<MacroStep> Make, bool HasSettings = true);

/// <summary>One picture on the left edge of the recorder, with its list of steps.</summary>
public sealed record StepGroup(string Name, string Color, string Picture, params StepChoice[] Choices)
{
    public IBrush Brush { get; } = Themes.Tone(Color);
    /// <summary>The background of the step's line.</summary>
    public IBrush Tint { get; } = new SolidColorBrush(Avalonia.Media.Color.Parse(Color), 0.13).ToImmutable();
    /// <summary>Drawn with lines on a canvas of 24 by 24.</summary>
    public Geometry Shape { get; } = Geometry.Parse(Picture);
}

/// <summary>Every step of a macro, by the groups on the left edge of the recorder. The menus stay short: ways of doing the same thing are chosen in the settings window.</summary>
public static class StepCatalog
{
    static StepChoice Plain(string name, StepKind kind) => new(name, () => new() { Kind = kind }, false);
    static StepChoice Power(string name, PowerAction action) => new(name, () => new() { Kind = StepKind.Power, Power = action }, false);

    // These are in the Wait menu and in the menu of what they wait for.
    static readonly StepChoice WaitPixel = new("Wait for pixel color", () => new() { Kind = StepKind.WaitPixel, Color = "#FF0000", X = 0, Y = 0, TimeoutMs = 0 });
    static readonly StepChoice WaitImage = new("Wait for an image", () => new() { Kind = StepKind.WaitImage, Tolerance = 0, Area = SearchArea.Screen, TimeoutMs = 0 });
    static readonly StepChoice WaitClipboard = new("Wait for a change on the clipboard", () => new() { Kind = StepKind.WaitClipboard, TimeoutMs = 0 });
    static readonly StepChoice WaitVoice = new("Wait for user voice command", () => new() { Kind = StepKind.WaitVoice, Texts = [], TimeoutMs = 0 });
    static readonly StepChoice WaitObject = new("Wait for an object", () => new() { Kind = StepKind.WaitObject, Texts = [], Area = SearchArea.Screen, TimeoutMs = 0 });
    static StepChoice Choose(string name, ChoiceOf what, string? format = null) => new(name, () => new() { Kind = StepKind.Choose, Choice = what, Text = "", Format = format, TimeoutMs = 0 });
    /// <summary>It is a wait, and it listens, so it is in both of those menus.</summary>
    static readonly StepChoice WaitSound = new("Wait for sound", () => new() { Kind = StepKind.WaitSound, Hear = new(), TimeoutMs = 0 });

    /// <summary>In the Device menu this is one of the choices in the window of the step.</summary>
    static readonly StepChoice IfProfile = new("IF device profile is active", () => new() { Kind = StepKind.IfProfile, Part = "" });

    // About the computer, and also in the menu of what they ask about.
    static readonly StepChoice IfBattery = new("IF battery level", () => new() { Kind = StepKind.IfBattery, Part = "", Test = TextTest.Less, Count = Core.Conditions.UsualLow });
    static readonly StepChoice IfCharging = new("IF battery is charging", () => new() { Kind = StepKind.IfCharging, Part = "" });
    static readonly StepChoice IfNetwork = new("IF network is connected", () => new() { Kind = StepKind.IfNetwork, Network = NetworkKind.Internet });

    static readonly StepGroup
        Mouse = new("Mouse", "#4CAF6A", "M12,3 a6,6 0 0 1 6,6 v6 a6,6 0 0 1 -12,0 v-6 a6,6 0 0 1 6,-6 Z M12,3 v7 M6,10 h12",
            new("Mouse click", () => new() { Kind = StepKind.Click, Button = MouseButton.Left }),
            new("Move mouse", () => new() { Kind = StepKind.MouseMove, X = 0, Y = 0 }),
            new("Mouse wheel", () => new() { Kind = StepKind.Scroll, Y = 1 }),
            new("Change DPI", () => new() { Kind = StepKind.MouseDpi, Count = 800 })),
        Keyboard = new("Keyboard", "#3D9BE9", "M3,6 h18 v12 h-18 Z M6.5,10 h1 M10.5,10 h1 M14.5,10 h1 M17,10 h1 M8,14.5 h8",
            new("Press key", () => new() { Kind = StepKind.KeyPress, Key = "KeyA" }),
            new("Shortcut", () => new() { Kind = StepKind.Shortcut, Shortcut = [] })),
        Controller = new("Game controller", "#5B8DEF", "M7,7 h10 a5,5 0 0 1 5,5 l-1,5 a2,2 0 0 1 -3.5,1 l-2.5,-3 h-6 l-2.5,3 a2,2 0 0 1 -3.5,-1 l-1,-5 a5,5 0 0 1 5,-5 Z M8,9 v4 M6,11 h4 M15.5,12 h.5 M17.5,10 h.5",
            new("Press a controller button", () => new() { Kind = StepKind.GamepadPress, Gamepad = GamepadButton.Cross }),
            new("Move a stick", () => new() { Kind = StepKind.GamepadStick, Stick = GamepadStick.Left, Way = StickWay.Up, Count = 100, Ms = 500 }),
            new("Steam Controller's mouse and keyboard", () => new() { Kind = StepKind.SteamMouse })),
        Wait = new("Wait", "#A9B2BD", "M7,3 h10 M7,21 h10 M8,3 v4 l4,5 l-4,5 v4 M16,3 v4 l-4,5 l4,5 v4",
            new("Wait", () => new() { Kind = StepKind.Wait, Ms = 1000 }),
            new("Wait for a window", () => new() { Kind = StepKind.WaitWindow, Target = "", Title = "", TimeoutMs = 0 }),
            WaitVoice,
            WaitSound,
            new("Wait for a program", () => new() { Kind = StepKind.WaitProcess, Target = "", TimeoutMs = 0 }),
            WaitPixel,
            WaitImage,
            WaitObject,
            new("Wait for a change on the screen", () => new() { Kind = StepKind.WaitScreen, Area = SearchArea.Region, Region = [0, 0, 400, 300], Tolerance = 0, TimeoutMs = 0 }),
            WaitClipboard,
            new("Wait for a file", () => new() { Kind = StepKind.WaitFile, Target = "", TimeoutMs = 0 }),
            new("Wait for a clock time", () => new() { Kind = StepKind.WaitTime, Text = "12:00" })),
        Input = new("User input", "#F2789F", "M9,4 a3.5,3.5 0 1 0 .01,0 Z M2.5,20 v-1.5 a5,5 0 0 1 5,-5 h3 a5,5 0 0 1 5,5 v1.5 M17,9 q2,2.5 0,5 M19.5,6.5 q4,5 0,10",
            new("Wait for user input", () => new() { Kind = StepKind.WaitInput, TimeoutMs = 0 }),
            WaitVoice,
            new("Ask for a text", () => new() { Kind = StepKind.Ask, Text = "", TimeoutMs = 0 }),
            Choose("Choose from a list", ChoiceOf.List),
            Choose("Choose a file or folder", ChoiceOf.File),
            Choose("Choose a date or time", ChoiceOf.Date, Choices.UsualDate),
            Choose("Choose a color", ChoiceOf.Color),
            new("Dictate a text", () => new() { Kind = StepKind.Dictate, Ms = VoiceCommands.UsualSilence, TimeoutMs = 0 }),
            // The empty name is so that no variable comes with it.
            new("Speak to file", () => new() { Kind = StepKind.Dictate, Ms = VoiceCommands.UsualSilence, TimeoutMs = 0, SaveTo = SaveTo.File, To = "", Append = true, CreateMissing = true, Variable = "" }),
            new("Ask Yes or No", () => new() { Kind = StepKind.IfAsk, Text = "", TimeoutMs = 0 }),
            new("Voice command Yes or No", () => new() { Kind = StepKind.IfVoice, Text = "", TimeoutMs = 0 })),
        Files = new("Files", "#E0A030", "M3,6 h6 l2,2.5 h10 v10.5 h-18 Z",
            new("Open a file or program", () => new() { Kind = StepKind.Launch, Target = "", Arguments = "" }),
            new("Copy, move or delete a file", () => new() { Kind = StepKind.CopyFile, Target = "", To = "", Finish = true }),
            new("IF file exists", () => new() { Kind = StepKind.IfFile, Target = "" })),
        Window = new("Windows", "#5BC0BE", "M3,5 h18 v14 h-18 Z M3,9 h18 M6,7 h.5",
            new("Activate or close a window", () => new() { Kind = StepKind.Focus, Target = "", Title = "" }),
            new("Move or resize a window", () => new() { Kind = StepKind.PlaceWindow, Target = "", Title = "", X = 0, Y = 0, Width = 1280, Height = 720 }),
            new("Minimize or maximize a window", () => new() { Kind = StepKind.ChangeWindow, Change = WindowChange.Minimize, Target = "", Title = "" }),
            new("Keep a window always on top", () => new() { Kind = StepKind.ChangeWindow, Change = WindowChange.OnTop, Target = "", Title = "" }),
            new("Make a window see-through", () => new() { Kind = StepKind.ChangeWindow, Change = WindowChange.SeeThrough, Count = IDesktop.UsualSeeThrough, Target = "", Title = "" }),
            new("IF window is open or active", () => new() { Kind = StepKind.IfWindow, Target = "", Title = "" })),
        Computer = new("Computer", "#94A3F0", "M3,4 h18 v12 h-18 Z M12,16 v4 M8,20 h8",
            Power("Shut down", PowerAction.ShutDown),
            Power("Restart", PowerAction.Restart),
            Power("Sleep", PowerAction.Sleep),
            Power("Lock", PowerAction.Lock),
            Power("Log out", PowerAction.LogOut),
            new("Wake another computer", () => new() { Kind = StepKind.WakeComputer, Target = "", Title = "" }),
            new("Virtual desktop", () => new() { Kind = StepKind.VirtualDesktop, Desktop = DesktopAction.Next }),
            new("Print a file", () => new() { Kind = StepKind.Print, Target = "" }),
            new("Print page", () => new() { Kind = StepKind.PrintWindow }),
            new("Run PowerShell command", () => new() { Kind = StepKind.PowerShell, Text = "" }),
            new("IF program is running", () => new() { Kind = StepKind.IfProgram, Target = "" }),
            IfBattery,
            IfCharging,
            IfNetwork,
            new("IF computer is idle", () => new() { Kind = StepKind.IfIdle, Ms = 300_000 })),
        Clipboard = new("Clipboard", "#C08457", "M6,5 h12 v16 h-12 Z M9,3 h6 v4 h-6 Z M9,12 h6 M9,16 h6",
            new("Set the clipboard text", () => new() { Kind = StepKind.SetClipboard, Text = "" }),
            Plain("Paste", StepKind.PasteClipboard),
            Plain("Clear the clipboard", StepKind.ClearClipboard),
            WaitClipboard,
            new("IF clipboard", () => new() { Kind = StepKind.IfClipboard, Test = TextTest.Equals, Text = "" })),
        Text = new("Text", "#7FB3FF", "M5,7 v-2 h14 v2 M12,5 v14 M9,19 h6",
            new("Type text", () => new() { Kind = StepKind.Text, Text = "", Ms = 0, Finish = true }),
            new("Type date or time", () => new() { Kind = StepKind.TypeDate, Format = "yyyy-MM-dd HH:mm" })),
        Color = new("Pixel color", "#E879B9", "M4,20 l1,-4 l8,-8 l3,3 l-8,8 Z M12,6.5 l5.5,5.5 M14.5,8 l3,-3.5 q2,-1.5 3,0 q1,1.5 -.5,2.5 l-3.5,3",
            new("Find a pixel color", () => new() { Kind = StepKind.FindPixel, Color = "#FF0000", Area = SearchArea.Screen, MoveThere = true, TimeoutMs = 5000 }),
            WaitPixel,
            new("IF pixel has a color", () => new() { Kind = StepKind.IfPixel, Color = "#FF0000", X = 0, Y = 0 })),
        Image = new("Image", "#B48CF2", "M3,5 h18 v14 h-18 Z M3,16 l5,-5 l4,4 l3,-3 l6,5 M16,9 h.5",
            new("Find an image", () => new() { Kind = StepKind.FindImage, Tolerance = 0, Area = SearchArea.Screen, MoveThere = true, TimeoutMs = 5000 }),
            WaitImage,
            new("IF image is found", () => new() { Kind = StepKind.IfImage, Tolerance = 0, Area = SearchArea.Place }),
            new("Find a text (OCR)", () => new() { Kind = StepKind.FindText, Texts = [], WholeWords = true, Area = SearchArea.Screen, MoveThere = true, TimeoutMs = 5000 }),
            new("IF text is found (OCR)", () => new() { Kind = StepKind.IfText, Texts = [], WholeWords = true, Area = SearchArea.Screen }),
            new("Scan text (OCR)", () => new() { Kind = StepKind.ReadText, Area = SearchArea.Drawn, TimeoutMs = 30_000, SaveTo = SaveTo.Clipboard, CleanText = true }),
            new("Find barcode / QR code", () => new() { Kind = StepKind.ScanCode, Area = SearchArea.Screen, SaveTo = SaveTo.Clipboard, TimeoutMs = 5000 }),
            new("IF barcode / QR code", () => new() { Kind = StepKind.IfCode, Area = SearchArea.Screen }),
            new("Scan barcode / QR code", () => new() { Kind = StepKind.ReadCode, Area = SearchArea.Drawn, TimeoutMs = 30_000, SaveTo = SaveTo.Clipboard }),
            new("Find an object", () => new() { Kind = StepKind.FindObject, Texts = [], Area = SearchArea.Screen, MoveThere = true, TimeoutMs = 5000 }),
            WaitObject,
            new("IF object recognition", () => new() { Kind = StepKind.IfObject, Texts = [], Area = SearchArea.Screen }),
            new("Object recognition", () => new() { Kind = StepKind.ScanObjects, Area = SearchArea.Drawn, TimeoutMs = 30_000, SaveTo = SaveTo.Clipboard, Tell = true }),
            new("Take a screenshot", () => new() { Kind = StepKind.Screenshot, Area = SearchArea.Screen, SaveAs = ShotFormat.Png, Naming = ShotName.DateTime, Text = Screenshots.FirstName, To = "" })),
        Web = new("Web", "#4FB7E8", "M12,3 a9,9 0 1 0 .01,0 Z M3,12 h18 M12,3 q-7,9 0,18 M12,3 q7,9 0,18",
            new("Open a web address", () => new() { Kind = StepKind.Url, Target = "" }),
            new("Ping server", () => new() { Kind = StepKind.IfPing, Target = "", TimeoutMs = ServerPing.UsualTime }),
            new("DNS check", () => new() { Kind = StepKind.IfDns, Target = "", TimeoutMs = ServerPing.UsualTime }),
            IfNetwork),
        Radios = new("Wi-Fi and Bluetooth", "#4F9DDE", "M2.5,10 a13,13 0 0 1 19,0 M6,13.5 a8.5,8.5 0 0 1 12,0 M9.3,16.8 a4,4 0 0 1 5.4,0 M12,20 h.5",
            new("Wi-Fi on or off", () => new() { Kind = StepKind.Wifi }),
            new("IF Wi-Fi is connected", () => new() { Kind = StepKind.IfWifi, Target = "" }),
            new("Connect to Wi-Fi", () => new() { Kind = StepKind.ConnectWifi, Target = "", TimeoutMs = NetworkSteps.UsualTime }),
            new("Bluetooth on or off", () => new() { Kind = StepKind.Bluetooth }),
            new("IF Bluetooth is connected", () => new() { Kind = StepKind.IfBluetooth, Target = "" }),
            new("Connect a Bluetooth device", () => new() { Kind = StepKind.ConnectBluetooth, Target = "", TimeoutMs = NetworkSteps.UsualTime })),
        Sound = new("Audio", "#8B7CF6", "M4,9.5 h3.5 l5,-4.5 v14 l-5,-4.5 h-3.5 Z M16,9 q2.5,3 0,6 M18.5,6.5 q5,5.5 0,11",
            new("Play a sound", () => new() { Kind = StepKind.Sound, Target = "", Volume = 100 }),
            Plain("Stop sounds", StepKind.StopSounds),
            WaitSound,
            new("Text to speech", () => new() { Kind = StepKind.Speak, Text = "", Finish = true }),
            new("Media button", () => new() { Kind = StepKind.Media, Media = MediaAction.PlayPause }),
            new("App volume", () => new() { Kind = StepKind.AppVolume, Target = "", Volume = 100 })),
        Clips = new("ClipMacro", "#3CCB7F", "M2,10 v4 M5,7 v10 M8,4 v16 M12,4 l7,11 M20,4 l-7,11 M14.5,17.5 a2,2 0 1 1 -4,0 a2,2 0 1 1 4,0 M21.5,17.5 a2,2 0 1 1 -4,0 a2,2 0 1 1 4,0",
            new("Record sound", () => new() { Kind = StepKind.Record, Turn = Turn.On }),
            new("Play the latest clip", () => new() { Kind = StepKind.PlayClip, Volume = 100 })),
        Device = new("Device", "#D98CF5", "M2,8 h11 v9 h-11 Z M4.5,11 h.5 M7.5,11 h.5 M10.5,11 h.5 M5,14 h5 M19,7 a3,3 0 0 1 3,3 v4 a3,3 0 0 1 -6,0 v-4 a3,3 0 0 1 3,-3 Z M19,7 v3",
            new("Device profile", () => new() { Kind = StepKind.ChangeProfile, Part = "" }),
            new("IF device is connected", () => new() { Kind = StepKind.IfDevice, Part = "" }),
            IfBattery,
            IfCharging),
        Pads = new("Launchpad", "#EC4899", "M4,4 h6 v6 h-6 Z M14,4 h6 v6 h-6 Z M4,14 h6 v6 h-6 Z M14,14 h6 v6 h-6 Z",
            new("Change pad color", () => new() { Kind = StepKind.PadColor, Color = "#EF4444", Effect = PadEffect.Steady }),
            new("Next page", () => new() { Kind = StepKind.PadPage, Page = PadPage.Next }),
            new("Previous page", () => new() { Kind = StepKind.PadPage, Page = PadPage.Previous }),
            new("Go to page", () => new() { Kind = StepKind.PadPage }),
            Plain("Stealth on or off", StepKind.PadStealth)),
        Deck = new("Stream Deck", "#3CCB7F", "M3,5 h18 v14 h-18 Z M6.5,9 h2 v1.5 h-2 Z M11,9 h2 v1.5 h-2 Z M15.5,9 h2 v1.5 h-2 Z M6.5,13.5 h2 v1.5 h-2 Z M11,13.5 h2 v1.5 h-2 Z M15.5,13.5 h2 v1.5 h-2 Z",
            new("Next page", () => new() { Kind = StepKind.DeckPage, Page = DeckPage.Next }),
            new("Previous page", () => new() { Kind = StepKind.DeckPage, Page = DeckPage.Previous }),
            new("Go to page", () => new() { Kind = StepKind.DeckPage }),
            Plain("Stealth on or off", StepKind.DeckStealth)),
        Headset = new("Headset", "#2DD4BF", "M4,14 v-2 a8,8 0 0 1 16,0 v2 M4,14 h3 v6 h-3 Z M17,14 h3 v6 h-3 Z",
            new StepChoice("Change a headset setting", () => new() { Kind = StepKind.Headset, Headset = HeadsetChange.Noise, Count = HeadsetSession.Next })),
        Obs = new("OBS", "#9AA7F0", "M12,3 a9,9 0 1 0 .01,0 Z M12,8 a4,4 0 1 0 .01,0 Z",
            [.. MacroText.ObsActions.Select(a => new StepChoice(a.Name, () => new() { Kind = StepKind.Obs, Obs = a.Value }, a.Value != ObsAction.SaveReplay))]),
        Discord = new("Discord", "#7C88F5", "M4,5 h16 v11 h-9 l-4,4 v-4 h-3 Z M9,10.5 h.5 M14.5,10.5 h.5",
            [.. MacroText.DiscordActions.Select(a => new StepChoice(a.Name, () => new() { Kind = StepKind.Discord, Discord = a.Value }, a.Value != DiscordAction.Leave))]),
        Variables = new("Variables", "#38BDF8", "M8,4 q-3,0 -3,3 v2.5 q0,2.5 -2,2.5 q2,0 2,2.5 v2.5 q0,3 3,3 M16,4 q3,0 3,3 v2.5 q0,2.5 2,2.5 q-2,0 -2,2.5 v2.5 q0,3 -3,3 M9.5,9 l5,6 M14.5,9 l-5,6",
            new("Create a variable", () => new() { Kind = StepKind.CreateVariable, Variable = "", Text = "" }),
            new("Set a variable", () => new() { Kind = StepKind.SetVariable, Variable = "", Text = "", CreateMissing = true }),
            new("IF variable", () => new() { Kind = StepKind.IfVariable, Variable = "", Test = TextTest.Equals, Text = "" }),
            new("Calculate", () => new() { Kind = StepKind.Calculate, Variable = "", Text = "", CreateMissing = true }),
            new("Save a variable to a file or the clipboard", () => new() { Kind = StepKind.SaveVariable, Variable = "", To = "", Append = true, CreateMissing = true }),
            new("Data list", () => new() { Kind = StepKind.DataList, Variable = "", Text = "" })),
        Other = new("Other", "#D0B354", "M12,3 a9,9 0 1 0 .01,0 Z M12,8 v.5 M12,11.5 v5.5",
            new("Run another macro", () => new() { Kind = StepKind.RunMacro }),
            Plain("Stop this macro", StepKind.StopMacro),
            new("Show a message", () => new() { Kind = StepKind.Message, Text = "" }),
            new("Show a Windows notification", () => new() { Kind = StepKind.Notify, Title = "", Text = "" }),
            new("Comment", () => new() { Kind = StepKind.Comment, Text = "" })),
        If = new("IF and ELSE", "#F08A4B", "M12,3 v5 M12,8 l-6,5 v7 M12,8 l6,5 v7 M3.5,17.5 l2.5,2.5 l2.5,-2.5 M15.5,17.5 l2.5,2.5 l2.5,-2.5",
            (StepChoice[])[.. Conditions, Plain("ELSE", StepKind.Else), Plain("END IF", StepKind.EndIf)]),
        Repeat = new("Repeat", "#F05D5E", "M5,12 a7,7 0 0 1 12,-5 l2,2 M19,4.5 v4.5 h-4.5 M19,12 a7,7 0 0 1 -12,5 l-2,-2 M5,19.5 v-4.5 h4.5",
            new("REPEAT", () => new() { Kind = StepKind.Repeat, Count = 2 }),
            new("REPEAT IF", () => new() { Kind = StepKind.Repeat, Count = 2, If = Conditions[0].Make() }),
            new("REPEAT UNTIL", () => new() { Kind = StepKind.Repeat, Count = 0, If = Conditions[0].Make(), Until = true }),
            new("REPEAT for each line", () => new() { Kind = StepKind.Repeat, Each = true, Target = "" }),
            Plain("END REPEAT", StepKind.EndRepeat),
            Plain("Leave the REPEAT", StepKind.LeaveRepeat)),
        Office = new("Office", "#E8743B", "M5,3 h9 l5,5 v13 h-14 Z M14,3 v5 h5 M8,12 h8 M8,15 h8 M8,18 h5",
            [.. OfficeCatalog.Apps.Select(a => new StepChoice(a.Name, () => new() { Kind = StepKind.Office, Target = a.Program, Text = "", Shortcut = [], ToFront = true }))]),
        Labels = new("Labels", "#A3C644", "M6,21 v-17 M6,4.5 h12 l-3.5,4 l3.5,4 h-12",
            new("Label", () => new() { Kind = StepKind.Label, Label = "" }),
            new("Go to label", () => new() { Kind = StepKind.GoToLabel, Label = "" }));

    public static readonly IReadOnlyList<StepGroup> Groups = [Mouse, Keyboard, Controller, Wait, Input, Files, Window, Computer, Office, Clipboard, Text, Color, Image, Web, Radios, Sound, Clips, Device, Pads, Deck, Headset, Obs, Discord, Variables, If, Repeat, Labels, Other];

    static readonly Dictionary<StepKind, StepGroup> ByKind = new()
    {
        [StepKind.Click] = Mouse, [StepKind.MouseDown] = Mouse, [StepKind.MouseUp] = Mouse, [StepKind.MouseMove] = Mouse, [StepKind.MousePath] = Mouse, [StepKind.MouseDpi] = Mouse, [StepKind.Scroll] = Mouse,
        [StepKind.KeyPress] = Keyboard, [StepKind.KeyDown] = Keyboard, [StepKind.KeyUp] = Keyboard, [StepKind.Shortcut] = Keyboard,
        [StepKind.GamepadPress] = Controller, [StepKind.GamepadDown] = Controller, [StepKind.GamepadUp] = Controller, [StepKind.GamepadStick] = Controller, [StepKind.SteamMouse] = Controller,
        [StepKind.Wait] = Wait, [StepKind.WaitWindow] = Wait, [StepKind.WaitInput] = Input, [StepKind.WaitVoice] = Input, [StepKind.Ask] = Input, [StepKind.Choose] = Input, [StepKind.Dictate] = Input, [StepKind.WaitProcess] = Wait,
        [StepKind.WaitScreen] = Wait, [StepKind.WaitClipboard] = Wait, [StepKind.WaitFile] = Wait, [StepKind.WaitTime] = Wait,
        [StepKind.Launch] = Files, [StepKind.CopyFile] = Files, [StepKind.MoveFile] = Files, [StepKind.DeleteFile] = Files,
        [StepKind.Focus] = Window, [StepKind.CloseWindow] = Window, [StepKind.PlaceWindow] = Window, [StepKind.ChangeWindow] = Window, [StepKind.Power] = Computer, [StepKind.Print] = Computer, [StepKind.PrintWindow] = Computer, [StepKind.PowerShell] = Computer, [StepKind.VirtualDesktop] = Computer, [StepKind.ClearClipboard] = Clipboard, [StepKind.SetClipboard] = Clipboard, [StepKind.PasteClipboard] = Clipboard,
        [StepKind.Text] = Text, [StepKind.TypeDate] = Text, [StepKind.FindPixel] = Color, [StepKind.WaitPixel] = Color, [StepKind.FindImage] = Image, [StepKind.WaitImage] = Image, [StepKind.FindText] = Image, [StepKind.ScanCode] = Image, [StepKind.ReadText] = Image, [StepKind.ReadCode] = Image, [StepKind.FindObject] = Image, [StepKind.WaitObject] = Image, [StepKind.ScanObjects] = Image, [StepKind.Screenshot] = Image, [StepKind.Url] = Web,
        [StepKind.Sound] = Sound, [StepKind.StopSounds] = Sound, [StepKind.Speak] = Sound, [StepKind.WaitSound] = Sound, [StepKind.Record] = Clips, [StepKind.PlayClip] = Clips, [StepKind.Media] = Sound, [StepKind.AppVolume] = Sound, [StepKind.ChangeProfile] = Device, [StepKind.PadColor] = Pads, [StepKind.PadPage] = Pads, [StepKind.PadStealth] = Pads, [StepKind.DeckPage] = Deck, [StepKind.DeckStealth] = Deck, [StepKind.Headset] = Headset, [StepKind.Obs] = Obs, [StepKind.Discord] = Discord,
        [StepKind.Repeat] = Repeat, [StepKind.EndRepeat] = Repeat, [StepKind.LeaveRepeat] = Repeat,
        [StepKind.Wifi] = Radios, [StepKind.ConnectWifi] = Radios, [StepKind.Bluetooth] = Radios, [StepKind.ConnectBluetooth] = Radios, [StepKind.WakeComputer] = Computer,
        [StepKind.Office] = Office,
        [StepKind.Label] = Labels, [StepKind.GoToLabel] = Labels,
        [StepKind.CreateVariable] = Variables, [StepKind.SetVariable] = Variables, [StepKind.Calculate] = Variables, [StepKind.SaveVariable] = Variables, [StepKind.DataList] = Variables
    };

    /// <summary>Every IF, in the order of the IF menu.</summary>
    public static IReadOnlyList<StepChoice> Conditions => field ??= [.. new[] { Window, Computer, Files, Clipboard, Color, Image, Web, Radios, Variables, Input, Device }.SelectMany(g => g.Choices).Where(c => c.Make().IsCondition).Distinct(), IfProfile];

    public static StepGroup GroupOf(MacroStep s) => ByKind.GetValueOrDefault(s.Kind) ?? (s.IsCondition || s.Kind is StepKind.Else or StepKind.EndIf ? If : Other);

    /// <summary>False for a step that has nothing to choose.</summary>
    public static bool HasSettings(MacroStep s) => s.Kind is not (StepKind.PasteClipboard or StepKind.ClearClipboard or StepKind.StopSounds or StepKind.PadStealth or StepKind.DeckStealth or StepKind.Else or StepKind.EndIf
        or StepKind.EndRepeat or StepKind.LeaveRepeat or StepKind.StopMacro or StepKind.MousePath) && s is not ({ Kind: StepKind.Obs, Obs: ObsAction.SaveReplay } or { Kind: StepKind.Discord, Discord: DiscordAction.Leave });
}
