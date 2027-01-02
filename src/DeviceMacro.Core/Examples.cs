namespace DeviceMacro.Core;

/// <summary>A ready macro to begin from.</summary>
/// <param name="About">What it does.</param>
/// <param name="Change">What is good to change in it before playing.</param>
public sealed record Example(string Name, string About, string Change, Func<List<MacroStep>> Steps)
{
    /// <summary>Nothing in an example deletes, sends or types anywhere that the person has not chosen.</summary>
    public static IReadOnlyList<Example> All { get; } =
    [
        new("Autoclick", "Clicks again and again where the mouse is, until you stop it.", "How long it waits between the clicks.", () =>
        [
            Note("Put the mouse in the right place and press Play (F10). F10 stops it too."),
            new() { Kind = StepKind.Wait, Ms = 3000 },
            new() { Kind = StepKind.Repeat, Count = 0 },
            new() { Kind = StepKind.Click, Button = MouseButton.Left },
            new() { Kind = StepKind.Wait, Ms = 100 },
            new() { Kind = StepKind.EndRepeat }
        ]),
        new("Find an image and click it", "Looks for a picture, such as a button, on the screen and clicks it wherever it is.", "The image: open the line Find an image and choose it from the screen.", () =>
        [
            Note("Open the next line and choose the picture that is looked for."),
            new() { Kind = StepKind.FindImage, Area = SearchArea.Screen, MoveThere = true, TimeoutMs = 5000 },
            new() { Kind = StepKind.Click, Button = MouseButton.Left }
        ]),
        new("Open the programs of the morning", "Opens the programs and web pages that you always open first.", "The programs and the web address. Add lines for as many as you need.", () =>
        [
            Note("Change these to your own programs. To play this when Windows starts, right-click the macro in its folder."),
            new() { Kind = StepKind.Launch, Target = "explorer.exe", Arguments = "" },
            new() { Kind = StepKind.Wait, Ms = 1000 },
            new() { Kind = StepKind.Launch, Target = "notepad.exe", Arguments = "" },
            new() { Kind = StepKind.Wait, Ms = 1000 },
            new() { Kind = StepKind.Url, Target = "https://www.google.com" }
        ]),
        new("Read text from the screen", "You draw a box on the screen, and the text in it goes to the clipboard, also from pictures and videos.", "Nothing, it works as it is.", () =>
        [
            Note("Draw a box around the text. Then paste it anywhere with Ctrl+V."),
            new() { Kind = StepKind.ReadText, Area = SearchArea.Drawn, TimeoutMs = 30_000, SaveTo = SaveTo.Clipboard, CleanText = true },
            new() { Kind = StepKind.Notify, Title = "The text is on the clipboard", Text = "Paste it with Ctrl+V." }
        ]),
        new("Type a ready text", "Types a text that you write often, such as a greeting or an address.", "The text, and a shortcut for the macro.", () =>
        [
            Note("Write your own text on the next line, and give the macro a shortcut."),
            new() { Kind = StepKind.Text, Text = "Hello,\n\nthank you for your message.\n\nBest regards" }
        ]),
        new("Ask and search the web", "Asks what you are looking for and opens the results in your browser.", "The web address, if you use another search.", () =>
        [
            new() { Kind = StepKind.Ask, Text = "What are you looking for?", Variable = "answer", TimeoutMs = 0 },
            new() { Kind = StepKind.Url, Target = "https://www.google.com/search?q={answer}" }
        ]),
        new("Fill in a form from Excel", "Types every row of an Excel file to a form, one after another.", "The Excel file, and the keys that go to the next field and the next form.", () =>
        [
            Note("Choose the Excel file on the REPEAT line. Press Play, and click the first field of the form in five seconds."),
            new() { Kind = StepKind.Wait, Ms = 5000 },
            new() { Kind = StepKind.Repeat, Each = true, Target = "", SkipFirst = true, Variable = "row" },
            new() { Kind = StepKind.Text, Text = "{row_A}" },
            new() { Kind = StepKind.KeyPress, Key = "Tab" },
            new() { Kind = StepKind.Text, Text = "{row_B}" },
            new() { Kind = StepKind.KeyPress, Key = "Tab" },
            new() { Kind = StepKind.Wait, Ms = 300 },
            new() { Kind = StepKind.EndRepeat }
        ]),
        new("Take a screenshot every minute", "Saves a picture of the screen once a minute, ten times.", "How many times, how often, and the folder.", () =>
        [
            new() { Kind = StepKind.Repeat, Count = 10 },
            new() { Kind = StepKind.Screenshot, Area = SearchArea.Screen, SaveAs = ShotFormat.Png, Naming = ShotName.DateTime, Text = Screenshots.FirstName, To = "" },
            new() { Kind = StepKind.Wait, Ms = 60_000 },
            new() { Kind = StepKind.EndRepeat }
        ]),
        new("Remind me to take a break", "Shows a notification every 45 minutes, until you stop it.", "The time and the text.", () =>
        [
            new() { Kind = StepKind.Repeat, Count = 0 },
            new() { Kind = StepKind.Wait, Ms = 45 * 60_000 },
            new() { Kind = StepKind.Notify, Title = "Time for a break", Text = "Stand up and look out of the window for a moment." },
            new() { Kind = StepKind.EndRepeat }
        ])
    ];

    static MacroStep Note(string text) => new() { Kind = StepKind.Comment, Text = text };
}
