using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class ScreenTextTests
{
    /// <summary>A line of words, each letter 10 wide and 12 high.</summary>
    static ScreenWord[] Line(int x, int y, string text)
    {
        var words = new List<ScreenWord>();
        foreach (string w in text.Split(' '))
        {
            words.Add(new(w, new(x, y, w.Length * 10, 12)));
            x += w.Length * 10 + 10;
        }
        return [.. words];
    }

    static FoundText? Find(string line, string text, bool whole = true) => ScreenText.Find([Line(0, 0, line)], [text], whole);

    [Fact]
    public void Texts_are_found_among_the_read_words()
    {
        Assert.Equal(new Area(40, 0, 70, 12), Assert.Single(Find("The Save As button", "save as")!.Places));
        // Joined and split by the reader.
        Assert.NotNull(Find("SaveAs", "Save as"));
        Assert.NotNull(Find("Set tings", "settings"));
        // Dots and other marks around a word don't make it longer.
        Assert.NotNull(Find("File: (OK)", "ok"));
        Assert.Null(Find("Book tokens", "ok"));
        Assert.Equal([new(20, 0, 20, 12), new(60, 0, 20, 12)], Find("Book tokens", "ok", false)!.Places);
        // A reader without the letter gives it without the dots.
        Assert.NotNull(Find("Hyvaksy", "hyväksy"));
        Assert.NotNull(Find("0K Cancel", "ok"));
        Assert.NotNull(Find("Leve1 lO", "level 10"));
        Assert.Null(Find("I am", "1"));
        Assert.Null(Find("Save", "  "));
        Assert.Equal(2, Find("no no nono", "no")!.Places.Count);
        // The order of the list decides, not the place.
        Assert.Equal("Second", ScreenText.Find([Line(0, 0, "First"), Line(0, 50, "Second")], ["Missing", " Second ", "First"], true)!.Text);
    }

    [Fact]
    public void One_of_many_places_is_chosen()
    {
        Area a = new(200, 11, 20, 12), b = new(50, 10, 20, 12), c = new(120, 100, 20, 12), d = new(300, 200, 20, 12), e = new(20, 202, 20, 12);
        // The mouse is near a and the middle is near c.
        Area? Choose(WhichPlace w) => ScreenText.Choose([a, b, c, d, e], w, new(0, 0, 260, 220), (210, 30));
        // a and b are on the same row, though a is a pixel lower.
        Assert.Equal([b, e, e, d, c, a, null], new[] { WhichPlace.Top, WhichPlace.Bottom, WhichPlace.Left, WhichPlace.Right, WhichPlace.Center, WhichPlace.Mouse, WhichPlace.None }.Select(Choose));
        Assert.NotNull(Choose(WhichPlace.Any));
        Assert.Equal(a, ScreenText.Choose([a], WhichPlace.None, default, null));
    }

    static async Task<(List<string> Log, List<string> Failed)> Play(params MacroStep[] steps)
    {
        var (input, desk, failed) = (new FakeInput(), new FakeDesktop(), new List<string>());
        desk.Lines.AddRange([Line(10, 10, "Play Quit"), Line(110, 60, "Quit Play")]);
        using var player = new MacroPlayer(input) { Desktop = desk };
        player.Failed += (_, why) => failed.Add(why);
        var ended = new TaskCompletionSource();
        player.Ended += _ => ended.TrySetResult();
        player.Press("x", new Macro { Steps = [.. steps] });
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        return ([.. input.Log], failed);
    }

    static MacroStep Look(params string[] texts) => new() { Kind = StepKind.FindText, Texts = [.. texts], WholeWords = true, MoveThere = true, TimeoutMs = 10 };
    static MacroStep With(MacroStep s, Action<MacroStep> change) { change(s); return s; }
    static MacroStep Say(string text) => new() { Kind = StepKind.Text, Text = text };

    [Fact]
    public async Task The_place_the_area_and_the_number_of_a_text_go_to_variables()
    {
        var (log, failed) = await Play(
            With(Look("play"), s => (s.SpotVariable, s.SavesArea, s.SavedSpot, s.SavedWhich, s.Variable) = ("text", true, SpotOn.TopLeft, WhichPlace.Bottom, "n")),
            Say("{text_x} {text_y} {n}"), new() { Kind = StepKind.MouseMove, X = 0, Y = 0, Numbers = new() { ["X"] = "{text_x} - {text_left}", ["Y"] = "{text_y} - {text_top}" } },
            new() { Kind = StepKind.IfText, Texts = ["Gone"], Variable = "n" }, new() { Kind = StepKind.EndIf }, Say("{n}"));
        Assert.Empty(failed);
        Assert.Equal("move:30,16", log[0]);
        Assert.Matches(@"^text:1\d\d \d\d 2$", log[1]);
        Assert.Equal(["move:0,0", "text:0"], log[2..]);
    }

    [Fact]
    public async Task Macros_find_texts_and_move_the_mouse()
    {
        var (log, failed) = await Play(
            Look("nothing", "quit", "play"),
            With(Look("play"), s => s.Which = WhichPlace.Bottom),
            With(Look("play"), s => s.Which = WhichPlace.None),
            With(Look("play"), s => s.Area = SearchArea.Window),
            With(Look("play"), s => (s.Area, s.Region) = (SearchArea.Region, [100, 50, 200, 100])),
            With(Look("play"), s => s.MoveThere = null),
            With(Look("nothing"), s => s.GoOn = true),
            new() { Kind = StepKind.IfText, Texts = ["Quit"] }, Say("there"), new() { Kind = StepKind.Else }, Say("wrong"), new() { Kind = StepKind.EndIf },
            new() { Kind = StepKind.IfText, Texts = ["Gone"], Not = true }, Say("gone"), new() { Kind = StepKind.EndIf },
            Look("Gone", "Away"), Say("never"));
        Assert.Equal(["move:80,16", "move:180,66", "move:180,66", "move:180,66", "text:there", "text:gone"], log);
        Assert.Equal("The text \"Gone\" or \"Away\" was not found on the screen.", Assert.Single(failed));
        Assert.Equal("No text to look for is given.", Assert.Single((await Play(new MacroStep { Kind = StepKind.FindText })).Failed));
    }

    [Fact]
    public void Steps_tell_what_they_look_for()
    {
        var s = With(Look("Accept", "Join"), s => s.Which = WhichPlace.Bottom);
        Assert.Equal("Find the text \"Accept\" or \"Join\" on the screen and move the mouse there", MacroText.Describe(s));
        Assert.Contains("the first from the bottom", MacroText.Details(s));
        var copy = s.Copy();
        copy.Texts!.Add("x");
        Assert.Equal(2, s.Texts!.Count);
    }

    /// <summary>Does nothing off Windows. The GitHub build runs it on Windows.</summary>
    [AvaloniaFact]
    public void Windows_reads_small_text_and_tells_its_place()
    {
        if (!OperatingSystem.IsWindows()) return;
        (string Text, int X, int Y, int Size, IBrush Color)[] all =
        [
            ("Save as", 40, 30, 12, Brushes.White), ("Settings", 300, 31, 13, Brushes.LightGray), ("Cancel", 420, 200, 14, Brushes.White),
            ("Accept", 60, 330, 20, Brushes.Gold), ("Ready check", 250, 330, 28, Brushes.White)
        ];
        var canvas = new Canvas { Width = 640, Height = 400, Background = new SolidColorBrush(Color.Parse("#22262C")) };
        foreach (var (text, x, y, size, color) in all)
        {
            var t = new TextBlock { Text = text, FontSize = size, Foreground = color };
            Canvas.SetLeft(t, x);
            Canvas.SetTop(t, y);
            canvas.Children.Add(t);
        }
        var window = new Window { Width = 640, Height = 400, Content = canvas };
        window.Show();
        using var drawn = new RenderTargetBitmap(new PixelSize(640, 400));
        drawn.Render(canvas);
        var pixels = new byte[640 * 400 * 4];
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { drawn.CopyPixels(new PixelRect(0, 0, 640, 400), pin.AddrOfPinnedObject(), pixels.Length, 640 * 4); }
        finally { pin.Free(); }
        var lines = WindowsText.Read(new(640, 400, pixels), default);
        string read = string.Join(" / ", lines.Select(l => string.Join(" ", l)));
        foreach (var (i, (text, x, y, size, _)) in all.Index())
        {
            var block = canvas.Children[i].Bounds;
            Assert.True(ScreenText.Find(lines, [text], true) is { Places: [var p] } && Math.Abs(p.Middle.X - block.Center.X) < 6 && Math.Abs(p.Middle.Y - block.Center.Y) < 6, $"{text} at {block} in: {read}");
        }
        window.Close();
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => WindowsText.Read(new(640, 400, pixels), stopped.Token));
    }

    [Fact]
    public void Own_windows_are_hidden_from_the_reader()
    {
        // The area starts at 100, 50. A window of another program is on top of ours, and one is behind it.
        Area area = new(100, 50, 6, 4);
        var pixels = Enumerable.Repeat((byte)9, 6 * 4 * 4).ToArray();
        DeviceMacro.App.Windows.HideOurs(area, pixels, [(false, new(100, 50, 2, 2)), (true, new(101, 50, 3, 3)), (false, new(100, 50, 6, 4))]);
        Assert.Equal(["99..99", "99..99", "9...99", "999999"], Enumerable.Range(0, 4).Select(y => string.Concat(Enumerable.Range(0, 6).Select(x => pixels[(y * 6 + x) * 4] == 9 ? '9' : '.'))));
        DeviceMacro.App.Windows.HideOurs(area, pixels, []);
    }

    static string Of(bool clean, params string[] lines) => ScreenText.Of([.. lines.Select(l => (ScreenWord[])[new(l, default)])], clean).ReplaceLineEndings("\n");

    [Fact]
    public void The_text_is_saved_as_it_was_read_or_cleaned()
    {
        Assert.Equal("Total  :\n| 12,50 €", Of(false, "Total  :", " ", "| 12,50 €").Replace("\n ", "\n"));
        Assert.Equal("Total:\n12,50 €", Of(true, " Total  :", " ", "| 12,50  € |"));
        Assert.Equal("Hello (all of you), world!", Of(true, "• Hello  ( all of you ) , world !"));
        // Sentences and words that the edge of a page cut.
        Assert.Equal("This sentence goes on here. It ends.", Of(true, "This sentence goes", "on here. It ends."));
        Assert.Equal("An example of it\nNext", Of(true, "An exam-", "ple of it", "Next"));
        Assert.Equal("Wait - then go", Of(true, "Wait -", "then go"));
        // Lists and what has ended stay on lines of their own.
        Assert.Equal("Open\nSave as\nExit", Of(true, "Open", "Save as", "Exit"));
        Assert.Equal("It ends.\nsmall", Of(true, "It ends.", "small"));
        // What means something stays: addresses, minus signs, paths and prices.
        const string kept = "C:\\my_files\\a|b.txt a-b -5 % ~/home https://a.fi/?x=1 .NET #3 *";
        Assert.Equal(kept, Of(true, kept));
        Assert.Equal("", Of(true, "| •", "__"));
    }

    static async Task<(FakeDesktop Desk, List<string> Log, List<string> Failed)> Read(FakeDesktop desk, params MacroStep[] steps)
    {
        var (input, failed) = (new FakeInput(), new List<string>());
        desk.Lines.AddRange([Line(10, 10, "Play | Quit"), Line(110, 60, "big city")]);
        using var player = new MacroPlayer(input) { Desktop = desk };
        player.Failed += (_, why) => failed.Add(why);
        var ended = new TaskCompletionSource();
        player.Ended += _ => ended.TrySetResult();
        player.Press("x", new Macro { Steps = [.. steps] });
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        return (desk, [.. input.Log], failed);
    }

    [Fact]
    public async Task Macros_read_all_the_text_and_save_it()
    {
        MacroStep Ocr(Action<MacroStep>? change = null) => With(new() { Kind = StepKind.ReadText }, change ?? (_ => { }));
        async Task<string> Clip(Action<MacroStep>? change = null)
        {
            var (desk, _, failed) = await Read(new(), Ocr(change));
            Assert.Empty(failed);
            return desk.Clipboard.ReplaceLineEndings("\n");
        }
        Assert.Equal("Play | Quit\nbig city", await Clip());
        Assert.Equal("Play Quit big city", await Clip(s => s.CleanText = true));
        Assert.Equal("big city", await Clip(s => s.Area = SearchArea.Window));
        Assert.Equal("big city", await Clip(s => (s.Area, s.Region) = (SearchArea.Region, [100, 50, 200, 100])));

        var (variable, log, _) = await Read(new() { Clipboard = "old" }, Ocr(s => (s.Area, s.SaveTo, s.Variable) = (SearchArea.Window, SaveTo.Variable, "ocr_text")), Say("got {ocr_text}"));
        Assert.Equal(["text:got big city"], log);
        Assert.Equal("old", variable.Clipboard);
        string file = Path.Combine(Directory.CreateTempSubdirectory().FullName, "new", "read.txt");
        var toFile = Ocr(s => (s.Area, s.SaveTo, s.To, s.Append, s.CreateMissing) = (SearchArea.Window, SaveTo.File, file, true, true));
        await Read(new(), toFile, toFile);
        Assert.Equal(["big city", "big city"], File.ReadAllLines(file));

        // Nothing there: what was saved before stays.
        Action<MacroStep> empty = s => (s.Area, s.Region) = (SearchArea.Region, [0, 200, 100, 100]);
        var (desk, _, failed) = await Read(new() { Clipboard = "old" }, Ocr(empty));
        Assert.Equal("No text was found on the screen.", Assert.Single(failed));
        Assert.Equal("old", desk.Clipboard);
        (_, log, failed) = await Read(new(), Ocr(empty + (s => s.GoOn = true)), Say("next"));
        Assert.Empty(failed);
        Assert.Equal(["text:next"], log);
        Assert.Contains("No variable is chosen on line 1", MacroBlocks.Problem([Ocr(s => s.SaveTo = SaveTo.Variable)]));
    }

    [Fact]
    public async Task The_person_draws_the_area_while_the_macro_waits()
    {
        MacroStep Ocr(Action<MacroStep>? change = null) => With(new() { Kind = StepKind.ReadText, Area = SearchArea.Drawn, TimeoutMs = 700 }, change ?? (_ => { }));
        int limit = 0;
        var (desk, _, failed) = await Read(new() { Draws = (ms, _) => { limit = ms; return Task.FromResult<Area?>(new(100, 50, 5000, 100)); } }, Ocr());
        Assert.Empty(failed);
        Assert.Equal((700, "big city"), (limit, desk.Clipboard));
        // Nobody drew.
        (_, _, failed) = await Read(new(), Ocr());
        Assert.Equal("No area was drawn on the screen.", Assert.Single(failed));
        (_, var log, failed) = await Read(new(), Ocr(s => s.GoOn = true), Say("next"));
        Assert.Empty(failed);
        Assert.Equal(["text:next"], log);
        (_, log, failed) = await Read(new(), Ocr(s => s.Label = "end"), Say("skipped"), new() { Kind = StepKind.Label, Label = "end" }, Say("end"));
        Assert.Empty(failed);
        Assert.Equal(["text:end"], log);
    }

    [Fact]
    public async Task The_person_can_draw_while_the_macro_blocks_the_mouse()
    {
        var watcher = new FakeWatcher();
        using var player = new MacroPlayer(new FakeInput());
        var drawing = new TaskCompletionSource();
        var drawn = new TaskCompletionSource<Area?>();
        player.Desktop = new FakeDesktop { Draws = (_, _) => { drawing.TrySetResult(); return drawn.Task; } };
        player.Watcher = watcher;
        var ended = new TaskCompletionSource();
        player.Ended += _ => ended.TrySetResult();
        player.Press("x", new Macro { Steps = [new() { Kind = StepKind.ReadText, Area = SearchArea.Drawn, GoOn = true }, new() { Kind = StepKind.Wait, Ms = 300 }] },
            options: new(1, 1, true, true, false, false, ["F10"]));
        await drawing.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(watcher.Send(Down()));
        drawn.SetResult(null);
        await Task.Delay(100);
        Assert.True(watcher.Send(Down()));
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));

        static SeenInput Down() => new(SeenKind.Button, null, Core.MouseButton.Left, true, 5, 5, 0, false, false, false, 0);
    }

    [AvaloniaFact]
    public async Task An_area_is_drawn_on_the_dark_sheet()
    {
        var settle = ScreenPick.Settle;
        ScreenPick.Settle = TimeSpan.Zero;
        try
        {
            var desk = new FakeDesktop();
            async Task<AreaCover> Sheet()
            {
                for (int i = 0; i < 100 && AreaCover.Shown.Count == 0; i++) await Task.Delay(10);
                Dispatcher.UIThread.RunJobs();
                return AreaCover.Shown[0];
            }
            void Drag(Window w, (int X, int Y) from, (int X, int Y) to)
            {
                desk.Mouse = from;
                w.MouseDown(new(from.X, from.Y), Avalonia.Input.MouseButton.Left);
                desk.Mouse = to;
                w.MouseMove(new(to.X, to.Y));
                if (to.X == 60) UiTests.Shot(w, "210-user-capture");
                w.MouseUp(new(to.X, to.Y), Avalonia.Input.MouseButton.Left);
            }
            var area = AreaCover.Draw(desk, 20_000, default);
            var sheet = await Sheet();
            // A click is not an area.
            Drag(sheet, (30, 40), (31, 40));
            Assert.False(area.IsCompleted);
            Drag(sheet, (300, 200), (60, 80));
            Assert.Equal(new Area(60, 80, 240, 120), await area);
            Assert.Empty(AreaCover.Shown);

            area = AreaCover.Draw(desk, 0, default);
            (await Sheet()).KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None);
            Assert.Null(await area);
            Assert.Null(await AreaCover.Draw(desk, 150, default));

            // What was begun in time can be finished.
            area = AreaCover.Draw(desk, 300, default);
            sheet = await Sheet();
            desk.Mouse = (10, 10);
            sheet.MouseDown(new(10, 10), Avalonia.Input.MouseButton.Left);
            await Task.Delay(500);
            Assert.False(area.IsCompleted);
            desk.Mouse = (50, 50);
            sheet.MouseUp(new(50, 50), Avalonia.Input.MouseButton.Left);
            Assert.Equal(new Area(10, 10, 40, 40), await area);

            using var stop = new CancellationTokenSource(100);
            Assert.Null(await AreaCover.Draw(desk, 0, stop.Token));
        }
        finally { ScreenPick.Settle = settle; }
    }

    [AvaloniaFact]
    public void The_settings_of_reading_follow_the_choices()
    {
        using var model = UiTests.Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        model.Config.Macros.Add(new() { Id = "m", Name = "m", Steps = [new() { Kind = StepKind.CreateVariable, Variable = "order" }, new() { Kind = StepKind.ReadText, SaveTo = SaveTo.Variable, Variable = "ocr_text" }] });
        var d = new StepDialog(model, UiTests.Choice("Read all text (OCR)").Make(), "Read all text (OCR)", ["Not found"]);
        d.Show();
        void Choose(string what)
        {
            Dispatcher.UIThread.RunJobs();
            // Variables tell after their name where they come from.
            var (list, item) = d.GetVisualDescendants().OfType<ComboBox>().SelectMany(c => c.Items.Select(i => (c, i))).First(x => x.i as string is { } i && (i == what || i.StartsWith(what + "  (")));
            list.SelectedItem = item;
            Dispatcher.UIThread.RunJobs();
        }
        Assert.Equal((SearchArea.Drawn, SaveTo.Clipboard, true, 30_000), (d.Step.Area, d.Step.SaveTo, d.Step.CleanText, d.Step.TimeoutMs));
        Assert.Equal("Read the text of the area you draw to the clipboard", MacroText.Describe(d.Step));
        UiTests.Shot(d, "211-ocr");
        Choose("The whole screen");
        Assert.Null(d.Step.TimeoutMs);
        UiTests.Shot(d, "214-ocr-screen");
        Choose("User capture");
        Assert.Equal((SearchArea.Drawn, 30_000), (d.Step.Area, d.Step.TimeoutMs));
        Choose("go to label");
        Assert.Equal("Not found", d.Step.Label);
        // A variable of its own, not that of another step.
        Choose("Variable");
        Assert.Equal((SaveTo.Variable, "ocr_text2"), (d.Step.SaveTo, d.Step.Variable));
        Assert.Equal("Read the text of the area you draw to ocr_text2", MacroText.Describe(d.Step));
        UiTests.Shot(d, "212-ocr-user-capture");
        Choose("order");
        Assert.Equal("order", d.Step.Variable);
        Choose("File");
        Assert.Equal((SaveTo.File, null, "", true), (d.Step.SaveTo, d.Step.Variable, d.Step.To, d.Step.CreateMissing));
        UiTests.Shot(d, "213-ocr-file");
        Choose("The active window");
        Assert.Null(d.Step.TimeoutMs);
        d.Close();
    }
}
