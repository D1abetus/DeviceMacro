using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Something that a program of Office does by a shortcut. Keys are written as in Microsoft's lists, such as "Ctrl+Shift+S".</summary>
public sealed record OfficeAction(string Name, string Keys);

/// <param name="Program">The name of its process.</param>
public sealed record OfficeApp(string Name, string Program, string Hint, params (string Group, OfficeAction[] Actions)[] Groups);

/// <summary>
/// The shortcuts of Excel, Word, PowerPoint and Teams in Windows, from Microsoft's own lists at support.microsoft.com.
/// Shortcuts with signs that sit on other keys in other countries are left out, unless the number pad has the sign too.
/// </summary>
public static class OfficeCatalog
{
    static (string, OfficeAction[]) Group(string name, params (string Name, string Keys)[] actions) => (name, [.. actions.Select(a => new OfficeAction(a.Name, a.Keys))]);

    static readonly (string, OfficeAction[]) Editing = Group("Editing",
        ("Undo", "Ctrl+Z"), ("Redo", "Ctrl+Y"), ("Cut", "Ctrl+X"), ("Copy", "Ctrl+C"), ("Paste", "Ctrl+V"), ("Paste special", "Ctrl+Alt+V"), ("Select all", "Ctrl+A"), ("Find", "Ctrl+F"), ("Replace", "Ctrl+H"), ("Insert a link", "Ctrl+K"));

    static (string, OfficeAction[]) Files(string what) => Group("File",
        ($"New {what}", "Ctrl+N"), ("Open", "Ctrl+O"), ("Save", "Ctrl+S"), ("Save as", "F12"), ("Print", "Ctrl+P"), ($"Close the {what}", "Ctrl+W"));

    public static readonly IReadOnlyList<OfficeApp> Apps =
    [
        new("Excel", "EXCEL", "While a cell is being edited, Excel does not do most of these.",
            Files("workbook"), Editing,
            Group("Cells and data",
                ("Edit the cell", "F2"), ("New line in the cell", "Alt+Enter"), ("Paste values", "Ctrl+Shift+V"), ("Fill down", "Ctrl+D"), ("Fill right", "Ctrl+R"), ("Flash fill", "Ctrl+E"),
                ("Insert cells", "Ctrl+Num +"), ("Delete cells", "Ctrl+Num -"), ("Create a table", "Ctrl+T"), ("Filter on or off", "Ctrl+Shift+L"), ("Quick analysis", "Ctrl+Q"),
                ("Group rows or columns", "Alt+Shift+Right"), ("Ungroup rows or columns", "Alt+Shift+Left"), ("Hide rows", "Ctrl+9"), ("Hide columns", "Ctrl+0"),
                ("Refresh all data", "Ctrl+Alt+F5"), ("Add or edit a note", "Shift+F2"), ("Add a comment", "Ctrl+Shift+F2"), ("Check spelling", "F7")),
            Group("Formulas",
                ("AutoSum", "Alt+="), ("Insert a function", "Shift+F3"), ("Name manager", "Ctrl+F3"), ("Repeat, or change $ in a formula", "F4"), ("Calculate all workbooks", "F9"), ("Calculate this sheet", "Shift+F9"), ("Bigger or smaller formula bar", "Ctrl+Shift+U")),
            Group("Formatting",
                ("Format cells", "Ctrl+1"), ("Bold", "Ctrl+B"), ("Italic", "Ctrl+I"), ("Underline", "Ctrl+U"), ("Strikethrough", "Ctrl+5"), ("Number format", "Ctrl+Shift+1"), ("Percent format", "Ctrl+Shift+5")),
            Group("Moving and selecting",
                ("Go to", "Ctrl+G"), ("First cell", "Ctrl+Home"), ("Last used cell", "Ctrl+End"), ("Select the row", "Shift+Space"), ("Select the column", "Ctrl+Space"), ("Select the area around the cell", "Ctrl+Num *"),
                ("Next sheet", "Ctrl+Page Down"), ("Previous sheet", "Ctrl+Page Up"), ("New sheet", "Shift+F11"), ("Next workbook", "Ctrl+F6")),
            Group("Charts, macros and view",
                ("Chart on this sheet", "Alt+F1"), ("Chart on its own sheet", "F11"), ("Macros", "Alt+F8"), ("Visual Basic editor", "Alt+F11"), ("Show or hide the ribbon", "Ctrl+F1"))),

        new("Word", "WINWORD", "",
            Files("document"),
            Group("Editing",
                ("Undo", "Ctrl+Z"), ("Redo", "Ctrl+Y"), ("Cut", "Ctrl+X"), ("Copy", "Ctrl+C"), ("Paste", "Ctrl+V"), ("Paste only the text", "Ctrl+Shift+V"), ("Select all", "Ctrl+A"), ("Find", "Ctrl+F"), ("Replace", "Ctrl+H"), ("Go to", "Ctrl+G"),
                ("Back to the last edited place", "Shift+F5"), ("Move the paragraph up", "Alt+Shift+Up"), ("Move the paragraph down", "Alt+Shift+Down")),
            Group("Text",
                ("Bold", "Ctrl+B"), ("Italic", "Ctrl+I"), ("Underline", "Ctrl+U"), ("Double underline", "Ctrl+Shift+D"), ("All capitals", "Ctrl+Shift+A"), ("Small capitals", "Ctrl+Shift+K"), ("Change between capital and small letters", "Shift+F3"),
                ("Font settings", "Ctrl+D"), ("Copy formatting", "Ctrl+Alt+C"), ("Paste formatting", "Ctrl+Alt+V"), ("Clear the formatting of text", "Ctrl+Space")),
            Group("Paragraph",
                ("Align left", "Ctrl+L"), ("Center", "Ctrl+E"), ("Align right", "Ctrl+R"), ("Justify", "Ctrl+J"), ("Bigger indent", "Ctrl+M"), ("Smaller indent", "Ctrl+Shift+M"), ("Hanging indent", "Ctrl+T"),
                ("Single line spacing", "Ctrl+1"), ("Line spacing 1.5", "Ctrl+5"), ("Double line spacing", "Ctrl+2"), ("Bullet list", "Ctrl+Shift+L")),
            Group("Styles",
                ("Normal style", "Ctrl+Shift+N"), ("Heading 1", "Ctrl+Alt+1"), ("Heading 2", "Ctrl+Alt+2"), ("Heading 3", "Ctrl+Alt+3"), ("Choose a style", "Ctrl+Shift+S"), ("Styles window", "Ctrl+Alt+Shift+S")),
            Group("Insert",
                ("Page break", "Ctrl+Enter"), ("Line break", "Shift+Enter"), ("Column break", "Ctrl+Shift+Enter"), ("Link", "Ctrl+K"), ("Footnote", "Ctrl+Alt+F"), ("Endnote", "Ctrl+Alt+D"), ("Date", "Alt+Shift+D"), ("Time", "Alt+Shift+T"), ("Page number", "Alt+Shift+P"), ("Update fields", "F9")),
            Group("Review",
                ("Add a comment", "Ctrl+Alt+M"), ("Track changes on or off", "Ctrl+Shift+E"), ("Check spelling and grammar", "F7"), ("Thesaurus", "Shift+F7")),
            Group("View and macros",
                ("Print layout", "Ctrl+Alt+P"), ("Outline", "Ctrl+Alt+O"), ("Draft", "Ctrl+Alt+N"), ("Print preview", "Ctrl+Alt+I"), ("Split the window", "Ctrl+Alt+S"), ("Next window", "Ctrl+F6"), ("Show or hide the ribbon", "Ctrl+F1"), ("Macros", "Alt+F8"))),

        new("PowerPoint", "POWERPNT", "Those under \"While presenting\" work only when the slide show is open.",
            Files("presentation"), Editing,
            Group("Slides",
                ("New slide", "Ctrl+M"), ("Duplicate the slide", "Ctrl+Shift+D"), ("Move the slide up", "Ctrl+Up"), ("Move the slide down", "Ctrl+Down"), ("Move the slide to the beginning", "Ctrl+Shift+Up"), ("Move the slide to the end", "Ctrl+Shift+Down")),
            Group("Slide show",
                ("Start from the beginning", "F5"), ("Start from this slide", "Shift+F5"), ("Start in Presenter View", "Alt+F5")),
            Group("While presenting",
                ("Next slide or animation", "Page Down"), ("Previous slide or animation", "Page Up"), ("First slide", "Home"), ("Last slide", "End"), ("Black screen on or off", "B"), ("White screen on or off", "W"), ("All slides", "Ctrl+S"),
                ("Laser pointer", "Ctrl+L"), ("Pen", "Ctrl+P"), ("Arrow", "Ctrl+A"), ("Eraser", "Ctrl+E"), ("Erase all drawings", "E"), ("Show or hide drawings", "Ctrl+M"),
                ("Play or pause the video", "Alt+P"), ("Stop the video", "Alt+Q"), ("Mute the video", "Alt+U"), ("End the show", "Esc")),
            Group("Text",
                ("Bold", "Ctrl+B"), ("Italic", "Ctrl+I"), ("Underline", "Ctrl+U"), ("Font settings", "Ctrl+T"), ("Change between capital and small letters", "Shift+F3"), ("Clear the formatting of text", "Ctrl+Space"),
                ("Align left", "Ctrl+L"), ("Center", "Ctrl+E"), ("Align right", "Ctrl+R"), ("Justify", "Ctrl+J"), ("Raise the list level", "Alt+Shift+Left"), ("Lower the list level", "Alt+Shift+Right")),
            Group("Objects",
                ("Duplicate", "Ctrl+D"), ("Group", "Ctrl+G"), ("Ungroup", "Ctrl+Shift+G"), ("Group again", "Ctrl+Shift+J"), ("Copy formatting", "Ctrl+Shift+C"), ("Paste formatting", "Ctrl+Shift+V"), ("Selection pane", "Alt+F10")),
            Group("Review and view",
                ("Add a comment", "Ctrl+Alt+M"), ("Check spelling", "F7"), ("Guides on or off", "Alt+F9"), ("Grid on or off", "Shift+F9"), ("Fit the slide to the window", "Ctrl+Alt+O"), ("Slides or outline on the left", "Ctrl+Shift+Tab"), ("Show or hide the ribbon", "Ctrl+F1"))),

        new("Teams", "ms-teams", "The buttons of a call work in the window of the call, so have it as the topmost window of Teams.",
            Group("Calls and meetings",
                ("Microphone on or off", "Ctrl+Shift+M"), ("Camera on or off", "Ctrl+Shift+O"), ("Raise or lower your hand", "Ctrl+Shift+K"), ("Share the screen", "Ctrl+Shift+E"), ("Sound of the call on or off", "Ctrl+Shift+U"), ("Leave the call", "Ctrl+Shift+H"),
                ("Answer with video", "Ctrl+Shift+A"), ("Answer with sound only", "Ctrl+Shift+S"), ("Decline the call", "Ctrl+Shift+D"), ("Start an audio call", "Alt+Shift+A"), ("Start a video call", "Alt+Shift+V"),
                ("Let people in from the lobby", "Ctrl+Shift+Y"), ("Join the meeting that started", "Ctrl+Shift+J"), ("Full screen", "F11")),
            Group("Chat",
                ("New chat", "Ctrl+N"), ("New chat in its own window", "Ctrl+Shift+N"), ("Go to the message box", "Ctrl+R"), ("Bigger message box", "Ctrl+Shift+X"), ("Send from the bigger message box", "Ctrl+Enter"), ("Attach a file", "Alt+Shift+O"), ("Mark as important", "Ctrl+Shift+I"),
                ("Reply to the latest message", "Alt+Shift+R"), ("React to the latest message", "Ctrl+Alt+R"), ("Find in this chat", "Ctrl+F"), ("Go to the newest message", "Ctrl+J"), ("Show unread chats", "Ctrl+Alt+U"), ("Mark all as read", "Shift+Esc")),
            Group("Writing",
                ("Bold", "Ctrl+B"), ("Italic", "Ctrl+I"), ("Underline", "Ctrl+U"), ("Strikethrough", "Ctrl+Alt+X"), ("Insert a link", "Ctrl+K"), ("New line", "Shift+Enter"), ("Code in the text", "Ctrl+Shift+C"), ("Block of code", "Ctrl+Shift+B")),
            Group("Moving",
                ("Search", "Ctrl+E"), ("Go to a chat or channel", "Ctrl+G"), ("Filter", "Ctrl+Shift+F"), ("History", "Ctrl+H"), ("Back", "Alt+Left"), ("Forward", "Alt+Right"), ("Settings", "Ctrl+,"), ("Help", "F1"), ("Keep the window on top", "Ctrl+Shift+T"),
                ("1st app on the left", "Ctrl+1"), ("2nd app on the left", "Ctrl+2"), ("3rd app on the left", "Ctrl+3"), ("4th app on the left", "Ctrl+4"), ("5th app on the left", "Ctrl+5")),
            Group("Calendar",
                ("New meeting", "Alt+N"), ("Go to today", "Alt+Shift+Y"), ("Previous day or week", "Ctrl+Alt+Left"), ("Next day or week", "Ctrl+Alt+Right"), ("Day", "Alt+Shift+1"), ("Work week", "Alt+Shift+2"), ("Week", "Alt+Shift+3")))
    ];

    public static OfficeApp? Find(string? program) => Apps.FirstOrDefault(a => a.Program.Equals(program, StringComparison.OrdinalIgnoreCase));

    /// <summary>The ids of the keys, on the keyboard that is chosen in the settings: its letters can be in other places than on an American one.</summary>
    public static List<string> KeyIds(string keys) => [.. keys.Split('+', StringSplitOptions.TrimEntries).Aggregate(new List<string>(), (all, k) =>
    {
        // "Ctrl+Num +" has a plus that is a key.
        if (k.Length > 0) all.Add(k);
        else if (all[^1] == "Num") all[^1] = "Num +";
        return all;
    }).SelectMany(Ids)];

    static string[] Ids(string key) => key switch
    {
        "Ctrl" => ["ControlLeft"], "Shift" => ["ShiftLeft"], "Alt" => ["AltLeft"],
        // Where this sign is above the 0, Shift is a part of it.
        "=" => KeyLabels.Layout is Keyboards.Nordic or Keyboards.German or Keyboards.Spanish ? ["ShiftLeft", "Digit0"] : ["Equal"],
        [>= '0' and <= '9'] => [$"Digit{key}"],
        { Length: 1 } => [InputKeys.All.First(k => KeyLabels.InMacro(k.Id) == key).Id],
        _ => [InputKeys.All.First(k => k.Label == key).Id]
    };
}
