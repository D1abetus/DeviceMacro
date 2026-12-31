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
        Assert.Equal(["Shut down", "Restart", "Sleep", "Lock", "Log out", "Print a file"], ComputerGroup.Choices.Select(c => c.Name));
        var steps = ComputerGroup.Choices.Select(c => c.Make()).ToArray();
        Assert.All(steps, s => Assert.Same(ComputerGroup, StepCatalog.GroupOf(s)));
        Assert.Equal(["Shut the computer down", "Restart the computer", "Put the computer to sleep", "Lock the computer", "Log out of Windows", "Print (none chosen)"], steps.Select(MacroText.Describe));

        string file = Path.Combine(Directory.CreateTempSubdirectory().FullName, "bill.pdf");
        File.WriteAllText(file, "");
        (steps[5].Target, steps[5].Printer) = (file, "HP LaserJet");
        var desk = new FakeDesktop();
        var (_, problems) = await PlayCommand(desk, [.. steps, new() { Kind = StepKind.Print, Target = $"\"{file}\"" }]);
        Assert.Empty(problems);
        Assert.Equal(["ShutDown", "Restart", "Sleep", "Lock", "LogOut", "print bill.pdf on HP LaserJet", "print bill.pdf on the default"], desk.Done);
        Assert.Equal("on HP LaserJet", MacroText.Details(steps[5]));
        Assert.False(new Macro { Steps = [steps[5]] }.CanRepeat);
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
        var step = ComputerGroup.Choices[^1].Make();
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
        (int Pages, SKBitmap First, SKSize Inches) Print(string file)
        {
            string to = At(Path.GetFileName(file) + ".out.pdf");
            WindowsPrinter.Print(file, printer, CancellationToken.None, to);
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

        File.WriteAllText(At("broken.pdf"), "not a PDF");
        Assert.Contains("could not be opened", Assert.Throws<InvalidOperationException>(() => WindowsPrinter.Print(At("broken.pdf"), printer, CancellationToken.None, At("x.pdf"))).Message);
        File.WriteAllText(At("a.unknownkind"), "x");
        Assert.Contains("No program", Assert.Throws<InvalidOperationException>(() => WindowsPrinter.Print(At("a.unknownkind"), printer, CancellationToken.None)).Message);
        Assert.Contains("was not found", Assert.Throws<InvalidOperationException>(() => WindowsPrinter.Print(At("text.txt"), "No such printer", CancellationToken.None)).Message);
    }
}
