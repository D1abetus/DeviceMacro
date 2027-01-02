using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.Tests;

public partial class UiTests
{
    static StepGroup ComputerGroup => StepCatalog.Groups.Single(g => g.Name == "Computer");

    [AvaloniaFact]
    public async Task The_Computer_menu_has_every_step_and_macros_do_them()
    {
        Assert.Equal(["Shut down, sleep or lock", "Print", "Change virtual desktop", "Set wallpaper", "On-Screen Keyboard on or off", "Run PowerShell command", "CPU, GPU and RAM", "IF battery", "IF computer is idle", "Screen brightness", "Turn the screen off", "Dark mode on or off", "Keep the computer awake", "IF time or day", "Save the time zone"], ComputerGroup.Choices.Select(c => c.Name));
        var steps = new[] { "Shut down", "Restart", "Sleep", "Lock", "Log out", "Wake another computer", "Change virtual desktop", "Set wallpaper", "Print a file", "Print page", "Run PowerShell command" }.Select(n => Choice(n).Make()).ToArray();
        Assert.All(steps, s => Assert.Equal(s.Kind == StepKind.WakeComputer ? "Web and network" : "Computer", StepCatalog.GroupOf(s).Name));
        Assert.Equal(["Shut the computer down", "Restart the computer", "Put the computer to sleep", "Lock the computer", "Log out of Windows", "Wake the computer (none given)", "Go to the next virtual desktop", "Set the wallpaper (none chosen)", "Print (none chosen)", "Print the active window", "Run a PowerShell command (none given)"], steps.Select(MacroText.Describe));

        string file = Path.Combine(Directory.CreateTempSubdirectory().FullName, "bill.pdf");
        File.WriteAllText(file, "");
        (steps[8].Target, steps[8].Printer) = (file, "HP LaserJet");
        (steps[10].Text, steps[10].Finish) = ("Get-Date", true);
        steps[5].Target = "001A2B3C4D5E";
        string picture = Path.Combine(Path.GetDirectoryName(file)!, "sea.png");
        File.WriteAllText(picture, "");
        steps[7].Target = picture;
        var desk = new FakeDesktop();
        var (_, problems) = await PlayCommand(desk, [.. steps, new() { Kind = StepKind.Print, Target = $"\"{file}\"" }]);
        Assert.Empty(problems);
        Assert.Equal(["ShutDown", "Restart", "Sleep", "Lock", "LogOut", "wallpaper sea.png Fill on all", "print bill.pdf on HP LaserJet", "print 200x200 on the default", "powershell Get-Date", "print bill.pdf on the default"], desk.Done);
        Assert.Equal(["wake 001A2B3C4D5E"], desk.Net.Done);
        Assert.Equal("on HP LaserJet", MacroText.Details(steps[8]));
        Assert.False(new Macro { Steps = [steps[8]] }.CanRepeat);
    }

    [Theory]
    [InlineData(DesktopAction.Next, "+MetaLeft +ControlLeft +ArrowRight -ArrowRight -ControlLeft -MetaLeft")]
    [InlineData(DesktopAction.Previous, "+MetaLeft +ControlLeft +ArrowLeft -ArrowLeft -ControlLeft -MetaLeft")]
    [InlineData(DesktopAction.New, "+MetaLeft +ControlLeft +KeyD -KeyD -ControlLeft -MetaLeft")]
    [InlineData(DesktopAction.Close, "+MetaLeft +ControlLeft +F4 -F4 -ControlLeft -MetaLeft")]
    [InlineData(DesktopAction.TaskView, "+MetaLeft +Tab -Tab -MetaLeft")]
    public async Task Virtual_desktops_change_with_the_shortcuts_of_Windows(DesktopAction action, string keys)
    {
        var step = new MacroStep { Kind = StepKind.VirtualDesktop, Desktop = action };
        Assert.Equal((keys, 0), await PlayCommand(new FakeDesktop(), step) is var (typed, problems) ? (typed, problems.Count) : default);
        Assert.Equal(action is not (DesktopAction.New or DesktopAction.Close), new Macro { Steps = [step] }.CanRepeat);
    }

    [Theory]
    [InlineData(1, 3, 2, 0, "")]
    [InlineData(3, 1, 0, 2, "")]
    [InlineData(2, 2, 0, 0, "")]
    [InlineData(1, 5, 0, 0, "There is no virtual desktop 5. 4 are open.")]
    public async Task A_macro_goes_to_a_virtual_desktop_by_its_number(int from, int to, int right, int left, string problem)
    {
        var input = new FakeInput();
        int Pressed(string key) => input.Log.Count(k => k == "+" + key);
        var desk = new FakeDesktop { Desktops = () => (from + Pressed("ArrowRight") - Pressed("ArrowLeft"), 4) };
        using var player = new MacroPlayer(input) { Desktop = desk };
        var (ended, said) = (new TaskCompletionSource(), "");
        player.Failed += (_, e) => said = e;
        player.Ended += _ => ended.TrySetResult();
        player.Press("x", new Macro { Steps = [new() { Kind = StepKind.VirtualDesktop, Desktop = DesktopAction.GoTo, Count = to }] });
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal((right, left, problem), (Pressed("ArrowRight"), Pressed("ArrowLeft"), said));
    }

    [Fact]
    public void Virtual_desktops_are_counted_from_what_Windows_keeps()
    {
        byte[] a = Guid.NewGuid().ToByteArray(), b = Guid.NewGuid().ToByteArray();
        Assert.Equal((1, 1), WindowsDesktop.DesktopOf(null, null));
        Assert.Equal((1, 1), WindowsDesktop.DesktopOf(a, a));
        Assert.Equal((2, 2), WindowsDesktop.DesktopOf([.. a, .. b], b));
        Assert.Null(WindowsDesktop.DesktopOf([.. a, .. b], null));
        // Off Windows there are none to ask about.
        Assert.Equal(OperatingSystem.IsWindows(), new WindowsDesktop().VirtualDesktops() != null);
    }

    [AvaloniaFact]
    public void The_virtual_desktop_step_has_its_choices()
    {
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: new FakeDesktop());
        var d = new StepDialog(model, Choice("Change virtual desktop").Make(), "Change virtual desktop", []);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        ComboBox What() => d.GetVisualDescendants().OfType<ComboBox>().Single();
        Assert.Empty(d.GetVisualDescendants().OfType<NumericUpDown>());
        What().SelectedIndex = 2;
        Dispatcher.UIThread.RunJobs();
        d.GetVisualDescendants().OfType<NumericUpDown>().Single().Value = 3;
        Assert.Equal("Go to virtual desktop 3", MacroText.Describe(d.Step));
        Shot(d, "192-virtual-desktop");
        What().SelectedIndex = 3;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((DesktopAction.New, null), (d.Step.Desktop, d.Step.Count));
        d.Close();
    }

    [AvaloniaFact]
    public async Task The_On_Screen_Keyboard_goes_on_and_off()
    {
        var desk = new FakeDesktop();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: desk);
        var made = Choice("On-Screen Keyboard on or off").Make();
        Assert.Equal(("Computer", "Turn the On-Screen Keyboard on or off"), (StepCatalog.GroupOf(made).Name, MacroText.Describe(made)));
        Assert.Equal("On-Screen Keyboard on or off", StepSearch.Find("osk")[0].Choice.Name);
        var d = new StepDialog(model, made, "On-Screen Keyboard on or off", []);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        Click(d, "Try it now");
        Click(d, "On");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((Turn.On, "Turn the On-Screen Keyboard on"), (d.Step.Turn, MacroText.Describe(d.Step)));
        Shot(d, "310-on-screen-keyboard");
        Assert.Empty((await PlayCommand(desk, d.Step, new() { Kind = StepKind.ScreenKeyboard, Turn = Turn.Off })).Problems);
        Assert.Equal(["on-screen keyboard Toggle", "on-screen keyboard On", "on-screen keyboard Off"], desk.Done);
        d.Close();
    }

    /// <summary>Opens and closes the real one. Only on GitHub's Windows, so that it never appears on anyone's own screen.</summary>
    [Fact]
    public async Task Windows_opens_and_closes_the_On_Screen_Keyboard()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        var desk = new WindowsDesktop();
        Assert.False(WindowsScreenKeyboard.IsOpen);
        foreach (var (turn, open) in new[] { (Turn.On, true), (Turn.On, true), (Turn.Off, false), (Turn.Off, false), (Turn.Toggle, true), (Turn.Toggle, false) })
        {
            await desk.ScreenKeyboard(turn, default);
            Assert.Equal(open, WindowsScreenKeyboard.IsOpen);
        }
    }

    [Theory]
    [InlineData("", "No file to print")]
    [InlineData("/not/there.pdf", "was not found")]
    [InlineData("/", "was not found")]
    public async Task A_macro_stops_when_there_is_nothing_to_print(string file, string why)
    {
        var desk = new FakeDesktop();
        var (typed, problems) = await PlayCommand(desk, new MacroStep { Kind = StepKind.Print, Target = file }, new MacroStep { Kind = StepKind.Text, Text = "next" });
        Assert.Equal("", typed);
        Assert.Contains(why, Assert.Single(problems));
        Assert.Empty(desk.Done);
    }

    [AvaloniaFact]
    public void The_print_step_has_a_choice_of_printer()
    {
        var desk = new FakeDesktop();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: desk);
        var step = Choice("Print a file").Make();
        step.Printer = "Old printer";
        var d = new StepDialog(model, step, "Print a file", []);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        var printers = d.GetVisualDescendants().OfType<ComboBox>().Single();
        Assert.Equal(["The default printer of Windows", "HP LaserJet", "Microsoft Print to PDF", "Old printer (not found)"], printers.ItemsSource!.Cast<string>());
        Assert.Equal(3, printers.SelectedIndex);
        printers.SelectedIndex = 0;
        Assert.Null(d.Step.Printer);
        printers.SelectedIndex = 1;
        Assert.Equal("HP LaserJet", d.Step.Printer);
        Click(d, "Print now");
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(d.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "No file to print is chosen.");

        string file = Path.Combine(Directory.CreateTempSubdirectory().FullName, "bill.pdf");
        File.WriteAllText(file, "");
        d.GetVisualDescendants().OfType<TextBox>().First().Text = file;
        Dispatcher.UIThread.RunJobs();
        Click(d, "Print now");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["print bill.pdf on HP LaserJet"], desk.Done);
        Assert.Contains(d.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Sent to the printer.");
        Shot(d, "190-print");
        d.Close();
    }

    [AvaloniaFact]
    public async Task A_page_is_what_shows_in_the_active_window()
    {
        // Only the part that is on the screen.
        var desk = new FakeDesktop { Front = new Area(-50, 200, 200, 200) };
        var step = Choice("Print page").Make();
        Assert.False(new Macro { Steps = [step] }.CanRepeat);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: desk);
        var d = new StepDialog(model, step, "Print page", []);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        d.GetVisualDescendants().OfType<ComboBox>().Single().SelectedIndex = 1;
        Click(d, "Print now");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return d.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Sent to the printer."); }, "printing");
        Shot(d, "193-print-page");
        Assert.Equal(["print 150x100 on HP LaserJet"], desk.Done);
        d.Close();

        foreach (var front in new Area?[] { null, new Area(900, 900, 50, 50) })
        {
            desk = new FakeDesktop { Front = front };
            Assert.Single((await PlayCommand(desk, step)).Problems);
            Assert.Empty(desk.Done);
        }
    }

    [Fact]
    public void Pages_fit_the_paper()
    {
        Assert.Equal((0, 25, 100, 50), WindowsPrinter.Fit(200, 100, 100, 100));
        Assert.Equal((25, 25, 50, 50), WindowsPrinter.Fit(50, 50, 100, 100, 1));
        Assert.Equal((0, 0, 100, 100), WindowsPrinter.Fit(50, 50, 100, 100));
        Assert.Equal(6, WindowsPrinter.Break("hello world", 8));
        Assert.Equal(6, WindowsPrinter.Break("hello world", 5));
        Assert.Equal(4, WindowsPrinter.Break("abcdefgh", 4));
        Assert.Equal(6, WindowsPrinter.Break("    abcdefgh", 6));
        Assert.Equal(1, WindowsPrinter.Break("a😀b", 2));
        Assert.Equal(1, WindowsPrinter.Break("abc", 0));
        Assert.Equal(0, WindowsPrinter.Break("", 0));
        Assert.Equal("ä€", WindowsPrinter.ReadText(Encoding.UTF8.GetBytes("ä€")));
        Assert.Equal("ä€", WindowsPrinter.ReadText([0xE4, 0x80]));
        Assert.Equal("ä", WindowsPrinter.ReadText([0xFF, 0xFE, 0xE4, 0]));
    }

    /// <summary>Prints with Windows' own printer of PDF files and reads the pages back. Does nothing off Windows. The GitHub build runs it on Windows.</summary>
    [Fact]
    public void Windows_prints_text_pictures_and_PDF_files()
    {
        const string printer = "Microsoft Print to PDF";
        if (!OperatingSystem.IsWindows()) return;
        var printers = new WindowsDesktop().Printers();
        if (!printers.Contains(printer))
        {
            Assert.True(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true", "The printer is missing. There are: " + string.Join(", ", printers));
            return;
        }
        string folder = Directory.CreateTempSubdirectory("dm äö").FullName;
        string At(string name) => Path.Combine(folder, name);
        // Returns how many pages came out, and the first of them.
        (int Pages, SKBitmap First, SKSize Inches) Print(string file, Picture? window = null)
        {
            string to = At(Path.GetFileName(file) + ".out.pdf");
            if (window != null) WindowsPrinter.Print(window, "page", printer, CancellationToken.None, to);
            else WindowsPrinter.Print(file, printer, CancellationToken.None, to);
            // The printer writes the file after it has got all.
            for (int i = 0; ; i++)
                try
                {
                    using var pdf = new WindowsPdf(to, CancellationToken.None);
                    var (picture, inches) = pdf.Page(0, _ => 50, CancellationToken.None);
                    return (pdf.Pages, picture, inches);
                }
                catch (InvalidOperationException) when (i < 100) { Thread.Sleep(200); }
        }
        // The middle of the dark spots of a color, as a part of the page from its top left corner.
        static (double X, double Y) Middle(SKBitmap b, Func<SKColor, bool> wanted)
        {
            var spots = (from y in Enumerable.Range(0, b.Height) from x in Enumerable.Range(0, b.Width) where wanted(b.GetPixel(x, y)) select (x, y)).ToList();
            Assert.NotEmpty(spots);
            return (spots.Average(p => p.x) / b.Width, spots.Average(p => p.y) / b.Height);
        }
        static bool Red(SKColor c) => c.Red > 180 && c.Green < 80 && c.Blue < 80;
        static bool Blue(SKColor c) => c.Blue > 180 && c.Red < 80 && c.Green < 80;

        File.WriteAllLines(At("text.txt"), Enumerable.Range(1, 150).Select(n => $"Line {n} ä"));
        var text = Print(At("text.txt"));
        Assert.InRange(text.Pages, 2, 4);
        Assert.InRange(Middle(text.First, c => c.Red < 128).X, 0.03, 0.4);

        // The top half is red and the lower half blue, on a tall picture.
        using (var tall = new SKBitmap(200, 280))
        {
            tall.Erase(new SKColor(230, 20, 20));
            using (var c = new SKCanvas(tall)) c.DrawRect(0, 140, 200, 140, new SKPaint { Color = new SKColor(20, 20, 230) });
            using var data = tall.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(At("tall.png"), data.ToArray());
        }
        var picture = Print(At("tall.png"));
        Assert.Equal(1, picture.Pages);
        Assert.InRange(Middle(picture.First, Red).Y, 0.1, 0.45);
        Assert.InRange(Middle(picture.First, Blue).Y, 0.55, 0.9);

        // A PDF file comes out as it was: the same pages, the same way up.
        var again = Print(At("tall.png.out.pdf"));
        Assert.Equal((1, picture.Inches), (again.Pages, again.Inches));
        Assert.InRange(Middle(again.First, Red).Y, 0.1, 0.45);
        Assert.Equal(text.Pages, Print(At("text.txt.out.pdf")).Pages);

        // A wide picture is turned: what was on its left is at the top.
        using (var wide = new SKBitmap(280, 200))
        {
            wide.Erase(new SKColor(230, 20, 20));
            using (var c = new SKCanvas(wide)) c.DrawRect(140, 0, 140, 200, new SKPaint { Color = new SKColor(20, 20, 230) });
            using var data = wide.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(At("wide.png"), data.ToArray());
        }
        var turned = Print(At("wide.png"));
        Assert.InRange(Middle(turned.First, Red).Y, 0.1, 0.45);

        // A copy of the screen, red above and blue below, with nothing in the fourth byte.
        var pixels = new byte[200 * 280 * 4];
        for (int i = 0; i < 200 * 280; i++) pixels[i * 4 + (i < 200 * 140 ? 2 : 0)] = 230;
        var page = Print("window", new Picture(200, 280, pixels));
        Assert.Equal(1, page.Pages);
        Assert.InRange(Middle(page.First, Red).Y, 0.1, 0.45);
        Assert.InRange(Middle(page.First, Blue).Y, 0.55, 0.9);

        File.WriteAllText(At("broken.pdf"), "not a PDF");
        Assert.Contains("could not be opened", Assert.Throws<InvalidOperationException>(() => WindowsPrinter.Print(At("broken.pdf"), printer, CancellationToken.None, At("x.pdf"))).Message);
        File.WriteAllText(At("a.unknownkind"), "x");
        Assert.Contains("No program", Assert.Throws<InvalidOperationException>(() => WindowsPrinter.Print(At("a.unknownkind"), printer, CancellationToken.None)).Message);
        Assert.Contains("was not found", Assert.Throws<InvalidOperationException>(() => WindowsPrinter.Print(At("text.txt"), "No such printer", CancellationToken.None)).Message);
    }
}
