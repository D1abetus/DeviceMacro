using Avalonia.Controls;
using Avalonia.Platform.Storage;
using DeviceMacro.Core;
using MouseButton = DeviceMacro.Core.MouseButton;

namespace DeviceMacro.App;

/// <summary>The settings of the steps for texts, files, Excel, the computer's own settings and messages.</summary>
public sealed partial class StepDialog
{
    static readonly FilePickerFileType ExcelFiles = new("Excel files") { Patterns = ["*.xlsx"] };

    /// <summary>A whole number in a field of its own, beside its name.</summary>
    Control Amount(MacroStep s, string label, string number, int now, int least, int most, string after, Action<int> set)
    {
        var box = Num(s, number, now, least, most, 1, set);
        Avalonia.Automation.AutomationProperties.SetName(box, label);
        return Ui.Row(new TextBlock { Text = label, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, box, Ui.Hint(after));
    }

    Control[]? MoreParts(MacroStep s) => s.Kind switch
    {
        StepKind.ChangeText => ChangeTextParts(s),
        StepKind.ReadFile =>
        [
            Field("File", Path(s.Target, v => s.Target = v, "Choose a file")), VariableChoice(s, "Put the text in"),
            Hint("Text files, such as .txt, .csv and .json. To go through its lines one at a time, use REPEAT for each line."),
            Test("Test", () => AskNow("Reading…", (_, _) => Task.Run(() => MacroFiles.ReadText(Now(Step).Target) is var text ? $"{AppModel.Count(text.Length, "letter")}: {(text.Length > 200 ? text[..200] + "…" : text)}" : "")))
        ],
        StepKind.ListFolder =>
        [
            Field("Folder", Path(s.Target, v => s.Target = v, "Choose a folder", true)),
            Field("Only these files (optional)", Fillable(Box(s.Arguments, "Such as *.png;*.jpg", v => s.Arguments = v, 240))),
            Frame("What is listed", Check("The whole path, and not only the name", s.Details, v => s.Details = v), Check("Files in the folders inside it too", s.AllMatches, v => s.AllMatches = v)),
            VariableChoice(s, "Put the list in"), Hint("Each file is on a line of its own, in the order of the alphabet. To do something with each, use REPEAT for each line and write only the name of this variable in braces there."),
            Test("Test", () => AskNow("Looking…", (_, _) => Task.Run(() => MacroFiles.ListFolder(Now(Step)) is { Length: > 0 } list ? $"{AppModel.Count(list.Split('\n').Length, "file")}:\n{string.Join("\n", list.Split('\n').Take(8))}" : "There are no such files.")))
        ],
        StepKind.MakeFolder => [Field("Folder", Path(s.Target, v => s.Target = v, "Choose the folder that the new one goes in", true, watermark: "Such as C:\\Pictures\\Game")), Hint("Choose a folder with Browse and write the name of the new one after it. The folders on the way are made too. A folder that exists stays as it is.")],
        StepKind.Zip =>
        [
            Field("File or folder to zip", Path(s.Target, v => s.Target = v, "Choose a folder", true)), Hint("Browse chooses a folder. The path of one file can be written too."),
            Field("Zip file (optional)", Path(s.To, v => s.To = v, "Choose the folder of the zip file", true, watermark: "Beside it, with the same name")),
            Check("Wait until it is done", s.Finish, v => s.Finish = v), Hint("A zip file with the same name there is replaced.")
        ],
        StepKind.Unzip =>
        [
            Field("Zip file", Path(s.Target, v => s.Target = v, "Choose a zip file", types: new FilePickerFileType("Zip files") { Patterns = ["*.zip"] })),
            Field("To this folder (optional)", Path(s.To, v => s.To = v, "Choose a folder", true, watermark: "Beside it, in a folder with its name")),
            Field("If a file is there already", Pick<bool>([("Stop", true), ("Replace it", false)], s.Append == true, v => s.Append = v ? true : null)),
            Check("Wait until it is done", s.Finish, v => s.Finish = v)
        ],
        StepKind.ReadExcel => ReadExcelParts(s),
        StepKind.WriteExcel => WriteExcelParts(s),
        StepKind.MouseDrag => DragParts(s),
        StepKind.TypeSecret => SecretParts(s),
        StepKind.SystemVolume => SystemVolumeParts(s),
        StepKind.MuteMicrophone => [Field("Change it to", Pick<Turn>([("Mute or unmute", Turn.Toggle), ("Mute", Turn.Off), ("Unmute", Turn.On)], s.Turn ?? Turn.Toggle, v => s.Turn = v == Turn.Toggle ? null : v)),
            Hint("The microphone that Windows uses is muted for every program, also for calls and for VoiceMacro."),
            Test("Try it now", () => AskNow("Changing…", (d, _) => Task.Run(() => { d.SetMicrophone(s.Turn ?? Turn.Toggle); return "Done."; })))],
        StepKind.SoundDevice => SoundDeviceParts(s),
        StepKind.Brightness => [Amount(s, "Brightness", StepNumbers.Volume, s.Volume ?? 100, 0, 100, "%", v => s.Volume = v),
            Hint("The own screen of a laptop, and screens that take orders from the computer (DDC/CI). Not every screen does, and in some it is turned on in the screen's own menu. Every screen gets the same brightness."),
            Test("Try it now", () => AskNow("Changing…", async (d, stop) => { await d.SetBrightness(Now(Step).Volume ?? 100, stop); return "Done."; }))],
        StepKind.ScreenOff => [Hint("The screens go dark at once, and the computer stays on. Moving the mouse or pressing a key wakes them, and so does a macro that does so.")],
        StepKind.DarkMode => [TurnTo(s, ("Dark", "Light")), Hint("The look of Windows and of the programs that follow it."),
            Test("Try it now", () => AskNow("Changing…", (d, _) => Task.Run(() => { d.SetDarkMode(s.Turn ?? Turn.Toggle); return "Done."; })))],
        StepKind.KeepAwake => [TurnTo(s, ("Keep it awake", "Let it sleep again")), Hint("The computer and its screen do not go to sleep by themselves. It lasts until another step lets it sleep again, or DeviceMacro closes. You can still put it to sleep yourself.")],
        StepKind.DiscordMessage => DiscordParts(s),
        StepKind.Email => MailParts(s),
        StepKind.MakeCode => CodeParts(s),
        StepKind.CameraPicture => CameraParts(s),
        _ => null
    };

    Control[] ChangeTextParts(MacroStep s)
    {
        var edit = s.Edit ??= TextChange.Replace;
        var what = Ui.Choice(MacroText.TextChanges.Select(t => (t.Choice, t.Value)), edit, v => Redraw(() =>
        {
            // Its first number means something else in each.
            if (v is TextChange.Split or TextChange.Part != edit is TextChange.Split or TextChange.Part || v != edit) (s.X, s.Count) = (v == TextChange.Part ? 1 : null, null);
            StepNumbers.Set(s, StepNumbers.X, null);
            StepNumbers.Set(s, StepNumbers.Count, null);
            s.Edit = v;
        }));
        Control Pattern() => Ui.Column(Check("It is a pattern (regex)", s.Pattern, v => Redraw(() => s.Pattern = v)),
            Hint(s.Pattern == true ? "Such as \\d+ for a number. What is in round brackets is the part that is taken, such as Total: (\\d+)." : ""));
        Control Case() => Check("Capital and small letters are different", s.MatchCase, v => s.MatchCase = v);
        Control[] how = edit switch
        {
            TextChange.Replace => [Field("Look for", Fillable(Box(s.Arguments, "", v => s.Arguments = v, 300))), Field("Put this in its place (empty removes it)", Fillable(Box(s.To, "", v => s.To = v, 300))), Case(), Pattern()],
            TextChange.Find => [Field("Look for", Fillable(Box(s.Arguments, "", v => s.Arguments = v, 300))), Case(), Pattern(),
                Check("Take all of them, each on its own line", s.AllMatches, v => s.AllMatches = v), Hint("When nothing is found, the variable gets an empty text. IF variable can check that.")],
            TextChange.Split =>
            [
                Field("What is between the parts", Fillable(Box(s.Arguments, "A new line", v => s.Arguments = v, 160))), Hint("Such as , or ; and \\t is a tab."),
                Field("Take", Pick<bool>([("One part", false), ("All, each on its own line", true)], s.X == null, v => Redraw(() => s.X = v ? null : 1))),
                .. s.X is { } at ? [Amount(s, "Part", StepNumbers.X, at, -10_000, 10_000, "(1 is the first one, and -1 the last)", v => s.X = v)] : Array.Empty<Control>()
            ],
            TextChange.Part => [Amount(s, "From letter", StepNumbers.X, s.X ??= 1, -1_000_000, 1_000_000, "(1 is the first one, and -3 begins from the third from the end)", v => s.X = v), Amount(s, "Letters", StepNumbers.Count, s.Count ??= 0, 0, 1_000_000, "(0 = to the end)", v => s.Count = v)],
            _ => []
        };
        return
        [
            Frame("Text", Fillable(Lines(s.Text, v => s.Text = v)), Hint("Usually a variable, such as {answer}.")),
            Frame("What is done to it", [what, .. how]), VariableChoice(s, "Put the new text in"),
            Test("Test", () => AskNow("…", (_, _) => Task.Run(() => TextWork.Do(Now(Step)) is { Length: > 0 } text ? $"It gives: {(text.Length > 300 ? text[..300] + "…" : text)}" : "It gives an empty text.")))
        ];
    }

    Control Sheet(MacroStep s) => Field("Sheet (empty is the first one)", Fillable(Box(s.Title, "Such as Sheet1", v => s.Title = v, 220)));

    Control[] ReadExcelParts(MacroStep s)
    {
        var cells = s.Cells ?? ExcelPart.Cell;
        return
        [
            Frame("Excel file", Path(s.Target, v => s.Target = v, "Choose an Excel file", types: ExcelFiles), Sheet(s)),
            Frame("What is read",
            [
                Pick<ExcelPart>([("One cell", ExcelPart.Cell), ("A whole row", ExcelPart.Row), ("Number of the last row", ExcelPart.LastRow)], cells, v => Redraw(() => (s.Cells, s.Arguments) = (v, v == cells ? s.Arguments : ""))),
                .. cells switch
                {
                    ExcelPart.Cell => [Field("Cell", Fillable(Box(s.Arguments, "Such as B2", v => s.Arguments = v, 160)))],
                    ExcelPart.Row => [Field("Row", Fillable(Box(s.Arguments, "Such as 2", v => s.Arguments = v, 160)))],
                    _ => Array.Empty<Control>()
                }
            ]),
            VariableChoice(s, "Put it in"),
            .. cells == ExcelPart.Row ? [Hint($"The cells get variables of their own too, by the letters of their columns: {{{Shown(s)}_A}}, {{{Shown(s)}_B}} and so on.")] : Array.Empty<Control>(),
            Hint("Excel is not needed, and the file can be open in it. What has not been saved in Excel yet is not seen. Dates come like 2027-01-31."),
            Test("Test", () => AskNow("Reading…", (_, _) => Task.Run(() => MacroFiles.ReadExcel(Now(Step)) is { } got && got.Any(c => c.Length > 0) ? $"It has: {string.Join(" | ", got)}" : "It is empty.")))
        ];
    }

    static string Shown(MacroStep s) => MacroVariables.Clean(s.Variable) is { Length: > 0 } name ? name : "name";

    Control[] WriteExcelParts(MacroStep s)
    {
        var cells = s.Cells ?? ExcelPart.Cell;
        bool row = cells != ExcelPart.Cell;
        return
        [
            Frame("Excel file", Path(s.Target, v => s.Target = v, "Choose an Excel file", types: ExcelFiles), Sheet(s), Check("Create the file if it does not exist", s.CreateMissing, v => s.CreateMissing = v)),
            Frame("Where it is written",
            [
                Pick<ExcelPart>([("One cell", ExcelPart.Cell), ("A row", ExcelPart.Row), ("A new row at the end", ExcelPart.NewRow)], cells, v => Redraw(() => (s.Cells, s.Arguments) = (v, v == cells ? s.Arguments : ""))),
                .. cells == ExcelPart.NewRow ? [] : new Control[] { Field(row ? "Row" : "Cell", Fillable(Box(s.Arguments, row ? "Such as 2" : "Such as B2 or C{row_row}", v => s.Arguments = v, 200))) }
            ]),
            Frame("What is written", Fillable(Lines(s.Text, v => s.Text = v)), Hint(row ? "Each line goes to a cell of its own, from column A on. An empty line empties its cell." : "An empty text empties the cell."), Hint("A number goes in as a number, such as 12.5, and anything else as a text.")),
            Hint("The file must be closed in Excel. Colors, other cells and formulas stay, and Excel works the formulas out again when it opens the file.")
        ];
    }

    Control[] DragParts(MacroStep s)
    {
        (s.X, s.Y, s.ToX, s.ToY) = (s.X ?? 0, s.Y ?? 0, s.ToX ?? 0, s.ToY ?? 0);
        NumberBox x = Num(s, StepNumbers.ToX, s.ToX.Value, -100_000, 100_000, 1, v => s.ToX = v), y = Num(s, StepNumbers.ToY, s.ToY.Value, -100_000, 100_000, 1, v => s.ToY = v);
        Avalonia.Automation.AutomationProperties.SetName(x, "X where it ends");
        Avalonia.Automation.AutomationProperties.SetName(y, "Y where it ends");
        var read = new Button { Content = "Capture position in 3 s" };
        ToolTip.SetTip(read, "Move the mouse to the spot where the drag ends and leave it there until the countdown ends");
        read.Click += async (_, _) =>
        {
            read.IsEnabled = false;
            for (int i = 3; i > 0; i--)
            {
                read.Content = $"Capturing in {i}";
                await Task.Delay(1000);
            }
            if (_model.Desktop?.MousePosition() is var (px, py))
            {
                var corner = s.InWindow == true ? Windows.AreaAt(px, py) ?? _model.Desktop.FrontWindow() ?? default : default;
                (x.Value, y.Value) = (px - corner.X, py - corner.Y);
            }
            (read.Content, read.IsEnabled) = ("Capture position in 3 s", true);
        };
        return
        [
            Field("Mouse button", Pick<MouseButton>([("Left", MouseButton.Left), ("Right", MouseButton.Right), ("Middle", MouseButton.Middle)], s.Button ?? MouseButton.Left, v => s.Button = v)),
            Frame("Press here", Coordinates(s)),
            Frame("Let go here", Ui.Row(new TextBlock { Text = "X" }, x, new TextBlock { Text = "Y" }, y), read, Hint("Counted from the same corner as the first spot.")),
            Amount(s, "The way takes", StepNumbers.Ms, s.Ms ?? 500, 50, 60_000, "ms", v => s.Ms = v),
            Hint("Some programs need a slower drag to notice it.")
        ];
    }

    Control[] SecretParts(MacroStep s)
    {
        var state = Hint(s.Secret == null ? "" : "A text is hidden here. Write a new one to replace it.");
        var text = Box("", s.Secret == null ? "" : "••••••••", v =>
        {
            if (v.Length == 0) return;
            s.Secret = Secrets.Hide(v);
            state.Text = "Only your Windows user on this computer can open it.";
        }, 320);
        text.PasswordChar = '•';
        Avalonia.Automation.AutomationProperties.SetName(text, "Hidden text");
        return
        [
            Field("Name, which shows in the macro", Box(s.Title, "Such as Work computer", v => s.Title = v, 320)),
            Frame("Hidden text", text, state),
            Amount(s, "Speed", StepNumbers.Ms, s.Ms ?? 0, 0, 5000, "ms per letter (0 = fastest)", v => s.Ms = v),
            Hint("It is kept encrypted, and never shows here, in the log or in a variable. Backups, exported macros and compiled programs leave it out, so there it must be written again."),
            Hint("The text is typed to the window in front, whatever that is. Activate the right window first, and remember that anyone who uses your computer can play the macro.")
        ];
    }

    Control[] SystemVolumeParts(MacroStep s)
    {
        bool mutes = s.Volume == null;
        return
        [
            Field("What to do", Pick<bool>([("Set the volume", false), ("Mute or unmute", true)], mutes, v => Redraw(() =>
            {
                StepNumbers.Set(s, StepNumbers.Volume, null);
                (s.Volume, s.Turn) = (v ? null : 50, null);
            }))),
            mutes ? Field("Change it to", Pick<Turn>([("The other way", Turn.Toggle), ("Mute", Turn.Off), ("Unmute", Turn.On)], s.Turn ?? Turn.Toggle, v => s.Turn = v == Turn.Toggle ? null : v))
                : Amount(s, "Volume", StepNumbers.Volume, s.Volume ?? 50, 0, 100, "%", v => s.Volume = v),
            Hint("This is the volume of the whole computer, the same as in the corner of the screen."),
            .. _inMacro ? [Saves(s, "With it, another step can put the volume back.", ("", "the volume before this step, 0 to 100"))] : Array.Empty<Control>(),
            Test("Try it now", () => AskNow("Changing…", (d, _) => Task.Run(() => { d.SetSystemVolume(Now(Step).Volume, s.Turn ?? Turn.Toggle); return "Done."; })))
        ];
    }

    Control[] SoundDeviceParts(MacroStep s)
    {
        bool playing = s.Playing != false;
        var name = Box(s.Target, playing ? "Such as Headphones" : "Such as Microphone", v => s.Target = v, 300);
        Avalonia.Automation.AutomationProperties.SetName(name, "Device");
        var choose = new Button { Content = "Choose" };
        choose.Click += async (_, _) =>
        {
            choose.IsEnabled = false;
            await FindSounds();
            choose.IsEnabled = true;
            var menu = new MenuFlyout();
            foreach (string n in (playing ? _sounds?.Outputs : _sounds?.Inputs) ?? [])
            {
                var item = new MenuItem { Header = new TextBlock { Text = n } };
                item.Click += (_, _) => name.Text = n;
                menu.Items.Add(item);
            }
            if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "No devices found", IsEnabled = false });
            menu.ShowAt(choose);
        };
        return
        [
            Field("What to change", Pick<bool>([("Speakers or headphones", true), ("Microphone", false)], playing, v => Redraw(() => (s.Playing, s.Target) = (v ? null : false, v == playing ? s.Target : "")))),
            Field("Device", Fillable(name, choose)), Hint("A part of the name is enough."),
            Hint("Programs that have a device of their own in their settings stay on it. Microsoft gives no official way for programs to do this, so an update of Windows could end it."),
            Test("Try it now", () => AskNow("Changing…", (d, _) => Task.Run(() => { d.UseSoundDevice(Now(Step).Target ?? "", s.Playing != false); return "Done."; })))
        ];
    }

    Control[] AttachParts(MacroStep s, bool mail)
    {
        var now = s.Attach ?? Attachment.None;
        return
        [
            Pick<Attachment>([("Nothing", Attachment.None), ("Picture of the screen", Attachment.Screen), ("Picture of the active window", Attachment.Window), ("File", Attachment.File)], now,
                v => Redraw(() => (s.Attach, s.Target) = (v == Attachment.None ? null : v, v == Attachment.File ? s.Target ?? "" : null))),
            .. now == Attachment.File ? [Path(s.Target, v => s.Target = v, "Choose a file"), Hint($"At most {(mail ? 20 : 10)} MB.")]
                : now == Attachment.None ? Array.Empty<Control>() : [Hint("Everything that shows there goes along, also what you might not want to send.")]
        ];
    }

    Control[] DiscordParts(MacroStep s)
    {
        var channels = _model.Connections.Get().Channels;
        if (string.IsNullOrEmpty(s.Title) && channels.Count > 0) s.Title = channels[0].Name;
        var choices = channels.Select(c => (c.Name, c.Name)).ToList();
        if (!string.IsNullOrEmpty(s.Title) && channels.All(c => !c.Name.Equals(s.Title, StringComparison.OrdinalIgnoreCase))) choices.Add(($"{s.Title} (not on this computer)", s.Title));
        var add = Ui.Button("Add a channel", async () =>
        {
            var w = new ChannelWindow(_model);
            if (await w.Open(this)) Redraw(() => s.Title = w.Called);
        });
        var remove = Ui.Button("Remove", () => Redraw(() =>
        {
            string gone = s.Title ?? "";
            _model.Connections.Change(c => c.Channels.RemoveAll(x => x.Name.Equals(gone, StringComparison.OrdinalIgnoreCase)));
            s.Title = null;
        }), "Forgets the address of this channel on this computer");
        return
        [
            Frame("Channel", choices.Count > 0 ? Ui.Row(Ui.Choice(choices, s.Title!, v => s.Title = v), add, remove) : add,
                Hint("The message goes over the internet to Discord, to a channel whose webhook address you give. Nothing is sent before a macro comes to this step.")),
            Frame("Message", Fillable(Lines(s.Text, v => s.Text = v)), Hint("At most 2000 letters.")), Frame("Send along", AttachParts(s, false)),
            Test("Send now", () => AskNow("Sending…", async (d, stop) => { await _model.TestMessage(Now(Step), stop); return "Discord has the message."; }))
        ];
    }

    Control[] MailParts(MacroStep s)
    {
        bool program = s.InMailProgram == true;
        var account = _model.Connections.Get().Mail;
        return
        [
            Frame("How it is sent",
            [
                Pick<bool>([("By itself, from my account", false), ("I press Send in my e-mail program", true)], program, v => Redraw(() => (s.InMailProgram, s.Attach, s.Target) = (v ? true : null, v ? null : s.Attach, v ? null : s.Target))),
                .. program ? [Hint("The message opens ready in the e-mail program that Windows uses. Nothing is sent before you press Send there.")]
                    : new Control[]
                    {
                        Ui.Row(Ui.Button(account.Address.Length > 0 ? "Change the account" : "Set the account", async () => { if (await new MailWindow(_model).Open(this)) Redraw(() => { }); }), Ui.Hint(account.Address.Length > 0 ? account.Address : "No account yet")),
                        Hint("The message goes over the internet to the server of your own e-mail service, and nowhere else.")
                    }
            ]),
            Frame("Message", Field("To", Fillable(Box(s.Arguments, "Many addresses have a comma between them", v => s.Arguments = v))), Field("Subject", Fillable(Box(s.Title, "", v => s.Title = v))), Field("Text", Fillable(Lines(s.Text, v => s.Text = v)))),
            .. program ? Array.Empty<Control>() : [Frame("Send along", AttachParts(s, true))],
            .. program ? Array.Empty<Control>() : [Test("Send now", () => AskNow("Sending…", async (d, stop) => { await _model.TestMessage(Now(Step), stop); return "The e-mail server has the message."; }))]
        ];
    }

    /// <summary>The folder, type and name of a picture that the step saves.</summary>
    List<Control> PictureFileParts(MacroStep s, string what, string variable)
    {
        var format = s.SaveAs ?? ShotFormat.Png;
        List<Control> file = [Field("Save in this folder", Path(s.To, v => s.To = v, "Choose a folder", true, watermark: _model.Screenshots.Home)),
            Field("File type", Pick(MacroText.ShotFormats, format, v => Redraw(() => s.SaveAs = v)))];
        if (Screenshots.HasQuality(format)) file.Add(Ui.Row(new TextBlock { Text = "Quality" }, Num(s, StepNumbers.Count, s.Count ?? Screenshots.Quality, 1, 100, 5, v => s.Count = v), Ui.Hint("% (smaller makes a smaller file)")));
        file.Add(Field("File name", Fillable(Box(s.Text, "", v => s.Text = v, 300))));
        file.Add(Field("Add to file name", Ui.Choice(MacroText.ShotNames, s.Naming ?? ShotName.DateTime, v => s.Naming = v)));
        file.Add(Hint("A file that is there already is never replaced."));
        if (_inMacro) file.Add(Saves(s, "Other steps can use it, such as Copy, move or delete a file.", ("", $"the folder and name of the saved {what}")));
        return file;
    }

    Control[] CodeParts(MacroStep s) =>
    [
        Frame("What the code has in it", Fillable(Lines(s.Arguments, v => s.Arguments = v)), Hint("A web address, or any text. It can have variables, such as what is on the clipboard.")),
        Field("What to do with the code", Pick<bool>([("Save it as a picture", false), ("Show it on the screen", true)], s.Tell == true, v => Redraw(() => (s.Tell, s.Variable) = (v ? true : null, v ? null : s.Variable)))),
        .. s.Tell == true ? [Hint("The macro goes on when the code is closed.")] : new Control[] { Frame("File", [.. PictureFileParts(s, "picture", "code_file")]) },
        Hint("The code is made on this computer. ImageMacro has a tool for codes with colors and a logo."),
        Test("Show the code", () => AskNow("", async (d, stop) => { await d.ShowPicture(QrCode.Draw(Now(Step).Arguments ?? ""), "QR code", stop); return ""; }))
    ];

    Control[] CameraParts(MacroStep s)
    {
        var name = Box(s.Device, "The first one", v => s.Device = v, 300);
        Avalonia.Automation.AutomationProperties.SetName(name, "Camera");
        var choose = new Button { Content = "Choose" };
        choose.Click += async (_, _) =>
        {
            choose.IsEnabled = false;
            _result.Text = "";
            IReadOnlyList<string> all = [];
            try { all = await Task.Run(() => _model.Desktop?.Cameras() ?? []); }
            catch (Exception e) { _result.Text = e.Message; }
            choose.IsEnabled = true;
            var menu = new MenuFlyout();
            foreach (string n in all)
            {
                var item = new MenuItem { Header = new TextBlock { Text = n } };
                item.Click += (_, _) => name.Text = n;
                menu.Items.Add(item);
            }
            if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "No cameras found", IsEnabled = false });
            menu.ShowAt(choose);
        };
        return
        [
            Field("Camera", Ui.Row(name, choose)), Hint("The light of the camera comes on for about a second. The picture stays on this computer."),
            Frame("File", [.. PictureFileParts(s, "picture", "photo_file")]),
            Test("Test", () => AskNow("Taking a picture…", async (d, stop) =>
            {
                var picture = await Task.Run(() => d.TakePhoto(s.Device, stop), stop);
                await d.ShowPicture(picture, "Picture from the camera", stop);
                return $"The picture is {picture.Width} × {picture.Height}. The test did not save it.";
            }))
        ];
    }
}
