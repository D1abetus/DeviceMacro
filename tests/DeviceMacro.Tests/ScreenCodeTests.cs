using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using ZXingCpp;

namespace DeviceMacro.Tests;

public class ScreenCodeTests
{
    /// <summary>Draws a code on the made screen and tells where it is, with its white edge.</summary>
    static Area Draw(FakeDesktop desk, int x, int y, BarcodeFormat format, string text, int turn = 0, bool inverted = false)
    {
        using var how = new CreatorOptions(format);
        using var code = new Barcode(text, how);
        using var options = new WriterOptions { Scale = 2, Rotate = turn, AddQuietZones = true };
        using var image = code.ToImage(options);
        byte[] light = image.ToArray();
        for (int i = 0; i < light.Length; i++)
        {
            byte v = inverted ? (byte)(255 - light[i]) : light[i];
            desk.Fill(new(x + i % image.Width, y + i / image.Width, 1, 1), new(v, v, v));
        }
        return new(x, y, image.Width, image.Height);
    }

    static async Task<(FakeInput Input, List<string> Failed)> Play(FakeDesktop desk, params MacroStep[] steps)
    {
        var (input, failed) = (new FakeInput(), new List<string>());
        using var player = new MacroPlayer(input) { Desktop = desk };
        player.Failed += (_, why) => failed.Add(why);
        var ended = new TaskCompletionSource();
        player.Ended += _ => ended.TrySetResult();
        player.Press("x", new Macro { Steps = [.. steps] });
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        return (input, failed);
    }

    static MacroStep Scan(Action<MacroStep>? change = null)
    {
        var s = new MacroStep { Kind = StepKind.ScanCode, TimeoutMs = 10 };
        change?.Invoke(s);
        return s;
    }

    [Fact]
    public void Codes_of_many_kinds_are_read_with_their_places()
    {
        foreach (var (format, text, kind) in new[]
        {
            (BarcodeFormat.QRCode, "https://example.com/a?b=1", "QR Code"), (BarcodeFormat.EAN13, "6414893400016", "EAN-13"), (BarcodeFormat.Code128, "ABC-123", "Code 128"),
            (BarcodeFormat.DataMatrix, "small", "Data Matrix"), (BarcodeFormat.PDF417, "ticket", "PDF417"), (BarcodeFormat.Aztec, "train", "Aztec")
        })
            foreach (var (turn, inverted) in new[] { (0, false), (90, false), (0, true) })
            {
                // Barcodes with stripes are read only when they are dark on light, like scanners do.
                if (inverted && format != BarcodeFormat.QRCode && format != BarcodeFormat.DataMatrix) continue;
                var desk = new FakeDesktop();
                var at = Draw(desk, 40, 20, format, text, turn, inverted);
                var all = CodeReader.Read(desk.Screen);
                Assert.True(all.Count == 1, $"{kind} {turn} {inverted} {at}: {string.Join(", ", all)}");
                var code = all[0];
                Assert.Equal(text, code.Text);
                Assert.StartsWith(kind, code.Kind);
                Assert.True(Math.Abs(code.Area.Middle.X - at.Middle.X) < 12 && Math.Abs(code.Area.Middle.Y - at.Middle.Y) < 12, $"{kind} {turn}: {code.Area} in {at}");
            }
        Assert.Empty(CodeReader.Read(new FakeDesktop().Screen));
    }

    [Fact]
    public async Task Macros_scan_codes_from_the_chosen_part_of_the_screen()
    {
        var desk = new FakeDesktop();
        var top = Draw(desk, 10, 10, BarcodeFormat.QRCode, "top");
        var bottom = Draw(desk, 220, 180, BarcodeFormat.QRCode, "bottom");
        async Task<string> Read(Action<MacroStep>? change = null)
        {
            desk.Clipboard = "";
            Assert.Empty((await Play(desk, Scan(change))).Failed);
            return desk.Clipboard;
        }
        Assert.Equal("top", await Read());
        Assert.Equal("bottom", await Read(s => s.Which = WhichPlace.Bottom));
        Assert.Equal("bottom", await Read(s => s.Area = SearchArea.Window));
        Assert.Equal("bottom", await Read(s => (s.Area, s.Region) = (SearchArea.Region, [200, 150, 200, 150])));

        var (input, _) = await Play(desk, Scan(s => (s.Which, s.MoveThere) = (WhichPlace.Bottom, true)));
        int[] to = [.. Assert.Single(input.Log)["move:".Length..].Split(',').Select(int.Parse)];
        Assert.True(Math.Abs(to[0] - bottom.Middle.X) < 5 && Math.Abs(to[1] - bottom.Middle.Y) < 5);

        // Nothing there: the clipboard stays as it is.
        desk.Clipboard = "old";
        Action<MacroStep> empty = s => (s.Area, s.Region) = (SearchArea.Region, [0, 200, 100, 100]);
        Assert.Equal("No barcode or QR code was found on the screen.", Assert.Single((await Play(desk, Scan(empty))).Failed));
        (input, var failed) = await Play(desk, Scan(empty + (s => s.GoOn = true)), new() { Kind = StepKind.Text, Text = "next" });
        Assert.Empty(failed);
        Assert.Equal(["text:next"], input.Log);
        Assert.Equal("old", desk.Clipboard);
    }

    [Fact]
    public async Task The_content_goes_to_a_variable_or_a_file()
    {
        var desk = new FakeDesktop { Clipboard = "old" };
        Draw(desk, 10, 10, BarcodeFormat.QRCode, "content");
        var (input, failed) = await Play(desk, Scan(s => (s.SaveTo, s.Variable) = (SaveTo.Variable, "code")), new() { Kind = StepKind.Text, Text = "got {code}" });
        Assert.Empty(failed);
        Assert.Equal(["text:got content"], input.Log);

        string file = Path.Combine(Directory.CreateTempSubdirectory().FullName, "new folder", "codes.txt");
        MacroStep ToFile(bool? create, bool? append = true) => Scan(s => (s.SaveTo, s.To, s.CreateMissing, s.Append) = (SaveTo.File, file, create, append));
        Assert.Single((await Play(desk, ToFile(null))).Failed);
        Assert.False(File.Exists(file));
        Assert.Empty((await Play(desk, ToFile(true), ToFile(null))).Failed);
        Assert.Equal(["content", "content"], File.ReadAllLines(file));
        Assert.Empty((await Play(desk, ToFile(null, null))).Failed);
        Assert.Equal("content", File.ReadAllText(file).Trim());
        Assert.Equal("old", desk.Clipboard);

        var unnamed = Scan(s => (s.SaveTo, s.Variable) = (SaveTo.Variable, ""));
        Assert.Contains("No variable is chosen on line 1", MacroBlocks.Problem([unnamed]));
        Assert.Null(MacroBlocks.Problem([Scan()]));
        Assert.Equal("Find a barcode or QR code and save it to codes.txt", MacroText.Describe(ToFile(true)));
    }

    [AvaloniaFact]
    public void The_settings_follow_where_the_content_goes()
    {
        using var model = UiTests.Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        model.Config.Macros.Add(new() { Id = "m", Name = "m", Steps = [new() { Kind = StepKind.CreateVariable, Variable = "order" }, new() { Kind = StepKind.CreateVariable, Variable = "ticket" }] });
        const string name = "Find barcode / QR code";
        var d = new StepDialog(model, UiTests.Choice(name).Make(), name);
        d.Show();
        void Choose(string what)
        {
            Dispatcher.UIThread.RunJobs();
            d.GetVisualDescendants().OfType<ComboBox>().First(c => c.Items.Contains(what)).SelectedItem = what;
            Dispatcher.UIThread.RunJobs();
        }
        UiTests.Shot(d, "200-scan");
        Choose("Variable");
        Assert.Equal((SaveTo.Variable, "order"), (d.Step.SaveTo, d.Step.Variable));
        Choose("ticket  (in m: Create the variable ticket)");
        Assert.Equal("ticket", d.Step.Variable);
        UiTests.Shot(d, "201-scan-variable");
        Choose("File");
        Assert.Equal((SaveTo.File, null, "", true), (d.Step.SaveTo, d.Step.Variable, d.Step.To, d.Step.CreateMissing));
        UiTests.Shot(d, "202-scan-file");
        Choose("Clipboard");
        Assert.Equal((SaveTo.Clipboard, null), (d.Step.SaveTo, d.Step.Variable));
        d.Close();
    }

    [Fact]
    public async Task Codes_are_read_from_the_area_that_the_person_draws()
    {
        MacroStep Read(Action<MacroStep>? change = null) => Scan((s => (s.Kind, s.Area, s.TimeoutMs) = (StepKind.ReadCode, SearchArea.Drawn, 700)) + change);
        var desk = new FakeDesktop();
        Draw(desk, 10, 10, BarcodeFormat.QRCode, "top");
        var stripes = Draw(desk, 60, 160, BarcodeFormat.Code128, "ABC-123");
        int limit = 0;
        // Drawn so close that the empty space on the sides of the stripes is left out.
        desk.Draws = (ms, _) => { limit = ms; return Task.FromResult<Area?>(new(stripes.X + 20, stripes.Y + 20, stripes.Width - 40, 40)); };
        Assert.Empty((await Play(desk, Read())).Failed);
        Assert.Equal((700, "ABC-123"), (limit, desk.Clipboard));
        Assert.Empty((await Play(desk, Read(s => (s.Area, s.TimeoutMs) = (SearchArea.Screen, null)))).Failed);
        Assert.Equal("top", desk.Clipboard);
        var (input, failed) = await Play(desk, Read(s => (s.SaveTo, s.Variable) = (SaveTo.Variable, "code_text")), new() { Kind = StepKind.Text, Text = "{code_text}" });
        Assert.Empty(failed);
        Assert.Equal(["text:ABC-123"], input.Log);

        // An area without a code, and nobody drawing: both follow the same choice.
        foreach (Area? drawn in new Area?[] { new(300, 200, 50, 50), null })
        {
            desk.Draws = (_, _) => Task.FromResult(drawn);
            Assert.Equal(drawn == null ? "No area was drawn on the screen." : "No barcode or QR code was found on the screen.", Assert.Single((await Play(desk, Read())).Failed));
            (input, failed) = await Play(desk, Read(s => s.Label = "end"), new() { Kind = StepKind.Text, Text = "skipped" }, new() { Kind = StepKind.Label, Label = "end" }, new() { Kind = StepKind.Text, Text = "end" });
            Assert.Empty(failed);
            Assert.Equal(["text:end"], input.Log);
        }
        Assert.Equal("top", desk.Clipboard);
        Assert.Contains("No variable is chosen on line 1", MacroBlocks.Problem([Read(s => s.SaveTo = SaveTo.Variable)]));
    }

    [Fact]
    public async Task An_IF_looks_for_a_code_and_what_it_says()
    {
        var desk = new FakeDesktop { Clipboard = "old" };
        Draw(desk, 10, 10, BarcodeFormat.QRCode, "Top ticket");
        var bottom = Draw(desk, 220, 180, BarcodeFormat.QRCode, "bottom");
        static MacroStep If(Action<MacroStep>? change = null) => Scan((s => (s.Kind, s.TimeoutMs) = (StepKind.IfCode, null)) + change);
        static MacroStep Say(string text) => new() { Kind = StepKind.Text, Text = text };
        async Task<string> Got(Action<MacroStep>? change = null)
        {
            var (input, failed) = await Play(desk, If(change), Say("yes"), new() { Kind = StepKind.Else }, Say("no"), new() { Kind = StepKind.EndIf });
            Assert.Empty(failed);
            return Assert.Single(input.Log);
        }
        Assert.Equal("text:yes", await Got());
        Assert.Equal("text:no", await Got(s => s.Not = true));
        Assert.Equal("text:no", await Got(s => (s.Area, s.Region) = (SearchArea.Region, [0, 200, 100, 100])));
        Assert.Equal("text:yes", await Got(s => (s.Test, s.Text) = (TextTest.Contains, "TICKET")));
        // Any of many codes is enough, not only the topmost one.
        Assert.Equal("text:yes", await Got(s => (s.Test, s.Text) = (TextTest.Equals, "bottom")));
        Assert.Equal("text:no", await Got(s => (s.Test, s.Text) = (TextTest.Equals, "bott")));

        var (input, failed) = await Play(desk, new() { Kind = StepKind.CreateVariable, Variable = "wanted", Text = "bottom" },
            If(s => (s.Test, s.Text, s.Variable, s.SpotVariable, s.MoveThere) = (TextTest.Equals, "{wanted}", "code_text", "code", true)), Say("{code_text}"), new() { Kind = StepKind.EndIf });
        Assert.Empty(failed);
        string[] log = [.. input.Log];
        Assert.Equal("text:bottom", log[^1]);
        int[] to = [.. log[0]["move:".Length..].Split(',').Select(int.Parse)];
        Assert.True(Math.Abs(to[0] - bottom.Middle.X) < 5 && Math.Abs(to[1] - bottom.Middle.Y) < 5);
        Assert.Equal("old", desk.Clipboard);
    }

    [AvaloniaFact]
    public void The_settings_of_the_IF()
    {
        using var model = UiTests.Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        const string name = "IF barcode / QR code is found";
        Assert.Contains(StepCatalog.Groups.Single(g => g.Name == "IF and ELSE").Choices, c => c.Name == name);
        var step = UiTests.Choice(name).Make();
        MacroVariables.GiveNames(step, []);
        var d = new StepDialog(model, step, name);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("IF a barcode or QR code is on the screen", MacroText.Describe(d.Step));
        d.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Save variable").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("IF a barcode or QR code is on the screen → code_x, code_y, code_text", MacroText.Describe(d.Step));
        d.GetVisualDescendants().OfType<ComboBox>().First(c => c.Items.Contains("A code that contains")).SelectedItem = "A code that contains";
        Dispatcher.UIThread.RunJobs();
        d.GetVisualDescendants().OfType<TextBox>().First(t => t.AcceptsReturn).Text = "ticket";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((TextTest.Contains, "ticket"), (d.Step.Test, d.Step.Text));
        Assert.Equal("IF a barcode or QR code that contains \"ticket\" is on the screen", MacroText.What(d.Step));
        UiTests.Shot(d, "222-if-code");
        d.Close();

        // A copy gets variables of its own, and the steps copied with it use them.
        MacroStep[] pasted = [d.Step.Copy(), new() { Kind = StepKind.Text, Text = "{code_text} {code_x}" }];
        MacroVariables.Renew(pasted, [d.Step]);
        Assert.Equal(("code_text2", "code2", "{code_text2} {code2_x}"), (pasted[0].Variable, pasted[0].SpotVariable, pasted[1].Text));
        // One that saves only the content does not begin to save the place.
        var content = new MacroStep { Kind = StepKind.IfCode, Variable = "code_text" };
        pasted = [content.Copy()];
        MacroVariables.Renew(pasted, [content]);
        Assert.Equal(("code_text2", null), (pasted[0].Variable, pasted[0].SpotVariable));
    }

    [AvaloniaFact]
    public void Scanning_begins_with_user_capture()
    {
        using var model = UiTests.Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        const string name = "Read barcode / QR code from an area";
        var d = new StepDialog(model, UiTests.Choice(name).Make(), name, ["Not found"]);
        d.Show();
        void Choose(string what)
        {
            Dispatcher.UIThread.RunJobs();
            d.GetVisualDescendants().OfType<ComboBox>().First(c => c.Items.Contains(what)).SelectedItem = what;
            Dispatcher.UIThread.RunJobs();
        }
        Assert.Equal((SearchArea.Drawn, SaveTo.Clipboard, 30_000), (d.Step.Area, d.Step.SaveTo, d.Step.TimeoutMs));
        Assert.Equal("Scan a barcode or QR code from the area you draw to the clipboard", MacroText.Describe(d.Step));
        UiTests.Shot(d, "220-scan-user-capture");
        Choose("The whole screen");
        Assert.Null(d.Step.TimeoutMs);
        Choose("go on with the next step");
        Assert.Contains("goes on if there is no code", MacroText.Details(d.Step));
        Choose("Variable");
        Assert.Equal((SaveTo.Variable, "code_text"), (d.Step.SaveTo, d.Step.Variable));
        UiTests.Shot(d, "221-scan-screen");
        d.Close();
    }
}
