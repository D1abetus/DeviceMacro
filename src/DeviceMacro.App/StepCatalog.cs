using Avalonia.Media;
using DeviceMacro.Core;
using MouseButton = DeviceMacro.Core.MouseButton;

namespace DeviceMacro.App;

/// <summary>A kind of step that can be added. Without settings it goes to the macro at once.</summary>
public sealed record StepChoice(string Name, Func<MacroStep> Make, bool HasSettings = true);

/// <summary>One picture on the left edge of the recorder, with its list of steps.</summary>
public sealed record StepGroup(string Name, string Color, string Picture, params StepChoice[] Choices)
{
    public IBrush Brush { get; } = new SolidColorBrush(Avalonia.Media.Color.Parse(Color)).ToImmutable();
    /// <summary>The background of the step's line.</summary>
    public IBrush Tint { get; } = new SolidColorBrush(Avalonia.Media.Color.Parse(Color), 0.13).ToImmutable();
    /// <summary>Drawn with lines on a canvas of 24 by 24.</summary>
    public Geometry Shape { get; } = Geometry.Parse(Picture);
}

/// <summary>Every step of a macro, by the groups on the left edge of the recorder.</summary>
public static class StepCatalog
{
    static StepChoice Plain(string name, StepKind kind) => new(name, () => new() { Kind = kind }, false);

    static readonly StepGroup
        Mouse = new("Mouse", "#4CAF6A", "M12,3 a6,6 0 0 1 6,6 v6 a6,6 0 0 1 -12,0 v-6 a6,6 0 0 1 6,-6 Z M12,3 v7 M6,10 h12",
            new("Left click", () => new() { Kind = StepKind.Click, Button = MouseButton.Left }),
            new("Right click", () => new() { Kind = StepKind.Click, Button = MouseButton.Right }),
            new("Other mouse button", () => new() { Kind = StepKind.Click, Button = MouseButton.Middle }),
            new("Left button: hold for a time", () => new() { Kind = StepKind.MouseDown, Button = MouseButton.Left, Ms = 500 }),
            new("Left button: press down", () => new() { Kind = StepKind.MouseDown, Button = MouseButton.Left }),
            new("Left button: release up", () => new() { Kind = StepKind.MouseUp, Button = MouseButton.Left }),
            new("Right button: hold for a time", () => new() { Kind = StepKind.MouseDown, Button = MouseButton.Right, Ms = 500 }),
            new("Right button: press down", () => new() { Kind = StepKind.MouseDown, Button = MouseButton.Right }),
            new("Right button: release up", () => new() { Kind = StepKind.MouseUp, Button = MouseButton.Right }),
            new("Move mouse", () => new() { Kind = StepKind.MouseMove, X = 0, Y = 0 }),
            new("Mouse wheel", () => new() { Kind = StepKind.Scroll, Y = 1 }),
            new("Mouse wheel sideways", () => new() { Kind = StepKind.Scroll, Y = 1, Sideways = true }),
            new("Change DPI", () => new() { Kind = StepKind.MouseDpi, Count = 800 })),
        Keyboard = new("Keyboard", "#3D9BE9", "M3,6 h18 v12 h-18 Z M6.5,10 h1 M10.5,10 h1 M14.5,10 h1 M17,10 h1 M8,14.5 h8",
            new("Press a key", () => new() { Kind = StepKind.KeyPress, Key = "KeyA" }),
            new("Press a key down", () => new() { Kind = StepKind.KeyDown, Key = "KeyA" }),
            new("Release a key", () => new() { Kind = StepKind.KeyUp, Key = "KeyA" }),
            new("Hold a key for a time", () => new() { Kind = StepKind.KeyDown, Key = "KeyA", Ms = 500 }),
            new("Shortcut", () => new() { Kind = StepKind.Shortcut, Shortcut = [] })),
        Wait = new("Wait", "#A9B2BD", "M7,3 h10 M7,21 h10 M8,3 v4 l4,5 l-4,5 v4 M16,3 v4 l-4,5 l4,5 v4",
            new("Wait", () => new() { Kind = StepKind.Wait, Ms = 1000 }),
            new("Wait for a window to appear", () => new() { Kind = StepKind.WaitWindow, Target = "", Title = "", TimeoutMs = 0 }),
            new("Wait for a window to disappear", () => new() { Kind = StepKind.WaitWindow, Target = "", Title = "", TimeoutMs = 0, Not = true }),
            new("Wait for your input", () => new() { Kind = StepKind.WaitInput, TimeoutMs = 0 }),
            new("Wait for a program to start", () => new() { Kind = StepKind.WaitProcess, Target = "", TimeoutMs = 0 }),
            new("Wait for a program to close", () => new() { Kind = StepKind.WaitProcess, Target = "", TimeoutMs = 0, Not = true })),
        Files = new("Files", "#E0A030", "M3,6 h6 l2,2.5 h10 v10.5 h-18 Z",
            new("Open a file or program", () => new() { Kind = StepKind.Launch, Target = "", Arguments = "" }),
            new("Copy a file", () => new() { Kind = StepKind.CopyFile, Target = "", To = "", Finish = true }),
            new("Move a file", () => new() { Kind = StepKind.MoveFile, Target = "", To = "", Finish = true }),
            new("Delete a file", () => new() { Kind = StepKind.DeleteFile, Target = "" }),
            new("IF file exists", () => new() { Kind = StepKind.IfFile, Target = "" })),
        Window = new("Windows", "#5BC0BE", "M3,5 h18 v14 h-18 Z M3,9 h18 M6,7 h.5",
            new("Activate a window", () => new() { Kind = StepKind.Focus, Target = "", Title = "" }),
            new("Close a window", () => new() { Kind = StepKind.CloseWindow, Target = "", Title = "" }),
            new("IF window exists", () => new() { Kind = StepKind.IfWindow, Target = "", Title = "" }),
            new("IF window is active", () => new() { Kind = StepKind.IfWindowActive, Target = "", Title = "" })),
        Clipboard = new("Clipboard", "#C08457", "M6,5 h12 v16 h-12 Z M9,3 h6 v4 h-6 Z M9,12 h6 M9,16 h6",
            new("Set the clipboard text", () => new() { Kind = StepKind.SetClipboard, Text = "" }),
            Plain("Paste", StepKind.PasteClipboard),
            Plain("Clear the clipboard", StepKind.ClearClipboard),
            new("IF clipboard equals", () => new() { Kind = StepKind.IfClipboard, Test = TextTest.Equals, Text = "" }),
            new("IF clipboard contains", () => new() { Kind = StepKind.IfClipboard, Test = TextTest.Contains, Text = "" }),
            new("IF clipboard is empty", () => new() { Kind = StepKind.IfClipboard, Test = TextTest.Empty })),
        Text = new("Text", "#7FB3FF", "M5,7 v-2 h14 v2 M12,5 v14 M9,19 h6",
            new("Type text", () => new() { Kind = StepKind.Text, Text = "", Ms = 0, Finish = true }),
            new("Type date or time", () => new() { Kind = StepKind.TypeDate, Format = "yyyy-MM-dd HH:mm" })),
        Color = new("Pixel color", "#E879B9", "M4,20 l1,-4 l8,-8 l3,3 l-8,8 Z M12,6.5 l5.5,5.5 M14.5,8 l3,-3.5 q2,-1.5 3,0 q1,1.5 -.5,2.5 l-3.5,3",
            new("Find a pixel color", () => new() { Kind = StepKind.FindPixel, Color = "#FF0000", Area = SearchArea.Screen, MoveThere = true, TimeoutMs = 5000 }),
            new("IF pixel has a color", () => new() { Kind = StepKind.IfPixel, Color = "#FF0000", X = 0, Y = 0 })),
        Image = new("Image", "#B48CF2", "M3,5 h18 v14 h-18 Z M3,16 l5,-5 l4,4 l3,-3 l6,5 M16,9 h.5",
            new("Find an image", () => new() { Kind = StepKind.FindImage, Tolerance = 0, Area = SearchArea.Screen, MoveThere = true, TimeoutMs = 5000 }),
            new("IF image is found", () => new() { Kind = StepKind.IfImage, Tolerance = 0, Area = SearchArea.Place })),
        Web = new("Web", "#4FB7E8", "M12,3 a9,9 0 1 0 .01,0 Z M3,12 h18 M12,3 q-7,9 0,18 M12,3 q7,9 0,18",
            new StepChoice("Open a web address", () => new() { Kind = StepKind.Url, Target = "" })),
        Sound = new("Sounds and media", "#8B7CF6", "M4,9.5 h3.5 l5,-4.5 v14 l-5,-4.5 h-3.5 Z M16,9 q2.5,3 0,6 M18.5,6.5 q5,5.5 0,11",
            new("Play a sound", () => new() { Kind = StepKind.Sound, Target = "", Volume = 100 }),
            Plain("Stop sounds", StepKind.StopSounds),
            new("Media button", () => new() { Kind = StepKind.Media, Media = MediaAction.PlayPause })),
        Pads = new("Launchpad", "#EC4899", "M4,4 h6 v6 h-6 Z M14,4 h6 v6 h-6 Z M4,14 h6 v6 h-6 Z M14,14 h6 v6 h-6 Z",
            new("Change pad color", () => new() { Kind = StepKind.PadColor, Color = "#EF4444", Effect = PadEffect.Steady }),
            new("Go to page", () => new() { Kind = StepKind.PadPage }),
            Plain("Stealth on or off", StepKind.PadStealth)),
        Deck = new("Stream Deck", "#3CCB7F", "M3,5 h18 v14 h-18 Z M6.5,9 h2 v1.5 h-2 Z M11,9 h2 v1.5 h-2 Z M15.5,9 h2 v1.5 h-2 Z M6.5,13.5 h2 v1.5 h-2 Z M11,13.5 h2 v1.5 h-2 Z M15.5,13.5 h2 v1.5 h-2 Z",
            new StepChoice("Go to page", () => new() { Kind = StepKind.DeckPage, Page = DeckPage.Next })),
        If = new("IF and ELSE", "#F08A4B", "M12,3 v5 M12,8 l-6,5 v7 M12,8 l6,5 v7 M3.5,17.5 l2.5,2.5 l2.5,-2.5 M15.5,17.5 l2.5,2.5 l2.5,-2.5",
            (StepChoice[])[.. new[] { Window, Files, Clipboard, Color, Image }.SelectMany(g => g.Choices).Where(c => c.Name.StartsWith("IF ")), Plain("ELSE", StepKind.Else), Plain("END IF", StepKind.EndIf)]),
        Repeat = new("Repeat", "#F05D5E", "M5,12 a7,7 0 0 1 12,-5 l2,2 M19,4.5 v4.5 h-4.5 M19,12 a7,7 0 0 1 -12,5 l-2,-2 M5,19.5 v-4.5 h4.5",
            new("REPEAT", () => new() { Kind = StepKind.Repeat, Count = 2 }),
            Plain("END REPEAT", StepKind.EndRepeat),
            Plain("Leave the REPEAT", StepKind.LeaveRepeat)),
        Other = new("Other", "#D0B354", "M12,3 a9,9 0 1 0 .01,0 Z M12,8 v.5 M12,11.5 v5.5",
            new("Run another macro", () => new() { Kind = StepKind.RunMacro }),
            Plain("Stop this macro", StepKind.StopMacro),
            new("Show a message", () => new() { Kind = StepKind.Message, Text = "" }),
            new("Comment", () => new() { Kind = StepKind.Comment, Text = "" }),
            new("Shut down, restart, sleep or lock", () => new() { Kind = StepKind.Power, Power = PowerAction.Lock }));

    public static readonly IReadOnlyList<StepGroup> Groups = [Mouse, Keyboard, Wait, Files, Window, Clipboard, Text, Color, Image, Web, Sound, Pads, Deck, If, Repeat, Other];

    static readonly Dictionary<StepKind, StepGroup> ByKind = new()
    {
        [StepKind.Click] = Mouse, [StepKind.MouseDown] = Mouse, [StepKind.MouseUp] = Mouse, [StepKind.MouseMove] = Mouse, [StepKind.MousePath] = Mouse, [StepKind.MouseDpi] = Mouse, [StepKind.Scroll] = Mouse,
        [StepKind.KeyPress] = Keyboard, [StepKind.KeyDown] = Keyboard, [StepKind.KeyUp] = Keyboard, [StepKind.Shortcut] = Keyboard,
        [StepKind.Wait] = Wait, [StepKind.WaitWindow] = Wait, [StepKind.WaitInput] = Wait, [StepKind.WaitProcess] = Wait,
        [StepKind.Launch] = Files, [StepKind.CopyFile] = Files, [StepKind.MoveFile] = Files, [StepKind.DeleteFile] = Files,
        [StepKind.Focus] = Window, [StepKind.CloseWindow] = Window, [StepKind.ClearClipboard] = Clipboard, [StepKind.SetClipboard] = Clipboard, [StepKind.PasteClipboard] = Clipboard,
        [StepKind.Text] = Text, [StepKind.TypeDate] = Text, [StepKind.FindPixel] = Color, [StepKind.FindImage] = Image, [StepKind.Url] = Web,
        [StepKind.Sound] = Sound, [StepKind.StopSounds] = Sound, [StepKind.Media] = Sound, [StepKind.PadColor] = Pads, [StepKind.PadPage] = Pads, [StepKind.PadStealth] = Pads, [StepKind.DeckPage] = Deck,
        [StepKind.Repeat] = Repeat, [StepKind.EndRepeat] = Repeat, [StepKind.LeaveRepeat] = Repeat
    };

    public static StepGroup GroupOf(MacroStep s) => ByKind.GetValueOrDefault(s.Kind) ?? (s.IsCondition || s.Kind is StepKind.Else or StepKind.EndIf ? If : Other);

    /// <summary>False for a step that has nothing to choose.</summary>
    public static bool HasSettings(MacroStep s) => s.Kind is not (StepKind.PasteClipboard or StepKind.ClearClipboard or StepKind.StopSounds or StepKind.PadStealth or StepKind.Else or StepKind.EndIf
        or StepKind.EndRepeat or StepKind.LeaveRepeat or StepKind.StopMacro or StepKind.MousePath);
}
