using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class ObjectTests
{
    const int Side = ObjectFinder.Side;

    /// <summary>The answers of a network that sees these: a name, how sure it is, and the middle and size in its own picture.</summary>
    static float[] Answers(params (string Name, float Sure, double X, double Y, double Width, double Height)[] seen)
    {
        var all = new float[8400 * 85];
        foreach (var o in seen)
        {
            // In the grid whose cells are 16 wide.
            int x = (int)(o.X / 16), y = (int)(o.Y / 16), row = (80 * 80 + y * 40 + x) * 85;
            (all[row], all[row + 1], all[row + 2], all[row + 3], all[row + 4]) = ((float)(o.X / 16 - x), (float)(o.Y / 16 - y), (float)Math.Log(o.Width / 16), (float)Math.Log(o.Height / 16), 1);
            all[row + 5 + ScreenObjects.Names.ToList().IndexOf(o.Name)] = o.Sure;
        }
        return all;
    }

    [Fact]
    public void Answers_become_places_in_the_picture()
    {
        // 1000 x 500 is shrunk to 640 x 320.
        var found = ObjectFinder.Find(new(1000, 500, new byte[1000 * 500 * 4]), _ => Answers(
            ("horse", 0.9f, 320, 160, 64, 32), ("horse", 0.6f, 340, 160, 64, 32), ("cow", 0.5f, 320, 144, 64, 62), ("dog", 0.7f, 600, 300, 200, 200), ("cat", 0.05f, 100, 100, 50, 50)), default);
        Assert.Equal(["horse", "dog", "cow"], found.Select(o => o.Name));
        Assert.Equal(new Area(450, 225, 100, 50), found[0].Area);
        // What goes over the edge ends there.
        Assert.Equal((1000, 500), (found[1].Area.X + found[1].Area.Width, found[1].Area.Y + found[1].Area.Height));
        // The same thing under two names is one thing.
        Assert.Equal("horse", Assert.Single(ObjectFinder.Best([new("sheep", 0.4, new(0, 0, 100, 100)), new("horse", 0.8, new(2, 0, 100, 100))])).Name);
    }

    [Fact]
    public void Big_pictures_are_looked_at_in_pieces_too()
    {
        Assert.Single(ObjectFinder.Pieces(1280, 720));
        foreach (var (width, height) in new[] { (1920, 1080), (2560, 1440), (3840, 2160), (7680, 1440), (1300, 40) })
        {
            var pieces = ObjectFinder.Pieces(width, height);
            Assert.InRange(pieces.Count, 2, ObjectFinder.MostPieces + 1);
            Assert.All(pieces, p => Assert.Equal(p, p.Within(new(0, 0, width, height))));
            // Every pixel is in some piece.
            for (int x = 0; x < width; x += 13) Assert.Contains(pieces.Skip(1), p => p.X <= x && x < p.X + p.Width);
            for (int y = 0; y < height; y += 13) Assert.Contains(pieces.Skip(1), p => p.Y <= y && y < p.Y + p.Height);
        }
        // Each of the two pieces of 1920 x 1080 sees something at its left edge. In the right piece that is a cut one.
        int run = 0;
        var found = ObjectFinder.Find(new(1920, 1080, new byte[1920 * 1080 * 4]), _ => run++ == 0 ? Answers() : Answers(("horse", 0.9f, 32, 320, 64, 64)), default);
        Assert.Equal(3, run);
        Assert.Equal(0, Assert.Single(found).Area.X);
    }

    [Fact]
    public void The_picture_of_the_network_keeps_the_shape_and_colors()
    {
        var pixels = new byte[200 * 100 * 4];
        for (int i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 1], pixels[i + 2]) = (10, 20, (byte)(i / 4 % 200 < 100 ? 30 : 200));
        var (image, scale) = ObjectFinder.Shrink(new(200, 100, pixels), new(0, 0, 200, 100));
        Assert.Equal(3.2, scale, 6);
        float At(int color, int x, int y) => image[(color * Side + y) * Side + x];
        Assert.Equal((10, 20, 30, 200), (At(0, 5, 5), At(1, 639, 319), At(2, 300, 0), At(2, 340, 319)));
        Assert.Equal((114, 114), (At(0, 0, 320), At(2, 639, 639)));
        var (small, _) = ObjectFinder.Shrink(new(2000, 1000, [.. Enumerable.Range(0, 2000 * 1000).SelectMany(i => new byte[] { (byte)(i % 2 * 100), 0, 0, 0 })]), new(0, 0, 2000, 1000));
        Assert.InRange(small[100 * Side + 100], 40, 60);
    }

    [Fact]
    public void Every_object_is_in_one_group()
    {
        Assert.Equal(80, ScreenObjects.Names.Count);
        Assert.Equal(ScreenObjects.Names.Order(), ScreenObjects.Groups.SelectMany(g => g.Names).Order());
    }

    sealed class Web(byte[] file) : HttpMessageHandler
    {
        public int Asked;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            Asked++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file) });
        }
    }

    [Fact]
    public async Task The_network_is_downloaded_once_and_checked()
    {
        string folder = Path.Combine(Directory.CreateTempSubdirectory().FullName, "objects");
        byte[] file = [1, 2, 3];
        var web = new Web(file);
        using (var wrong = new ObjectFinder(new(web), folder)) await Assert.ThrowsAsync<InvalidDataException>(() => wrong.Prepare(_ => { }, default));
        Assert.Empty(Directory.GetFiles(folder));
        using var finder = new ObjectFinder(new(web), folder) { Sha256 = Convert.ToHexStringLower(SHA256.HashData(file)) };
        Assert.Throws<InvalidOperationException>(() => finder.Look(new(1, 1, new byte[4]), default));
        await Task.WhenAll(finder.Prepare(_ => { }, default), finder.Prepare(_ => { }, default));
        Assert.True(finder.Ready);
        Assert.Equal(2, web.Asked);
    }

    /// <summary>With the real network. Runs when OBJECTS is a folder that has yolox_m.onnx and horses.jpg, the picture of five horses from https://github.com/pjreddie/darknet.</summary>
    [AvaloniaFact]
    public void Five_horses_are_recognized()
    {
        if (Environment.GetEnvironmentVariable("OBJECTS") is not { Length: > 0 } folder) return;
        using var bitmap = new Avalonia.Media.Imaging.Bitmap(Path.Combine(folder, "horses.jpg"));
        Picture At(Avalonia.PixelSize size, int width, int height, int x, int y)
        {
            using var made = bitmap.CreateScaledBitmap(size);
            var pixels = new byte[width * height * 4];
            pixels.AsSpan().Fill(240);
            var pin = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
            try { made.CopyPixels(new(size), pin.AddrOfPinnedObject() + (y * width + x) * 4, pixels.Length - (y * width + x) * 4, width * 4); }
            finally { pin.Free(); }
            return new(width, height, pixels);
        }
        using var finder = new ObjectFinder(new(), folder);
        var report = new List<string>();
        string Look(string what, Picture p)
        {
            var time = Stopwatch.StartNew();
            var found = finder.Look(p, default);
            report.Add($"{what}: {time.ElapsedMilliseconds} ms, {string.Join(" / ", found.Where(o => o.Sure > 0.3).Select(o => $"{o.Name} {o.Sure:0.00} {o.Area}"))}");
            return ScreenObjects.Of(ScreenObjects.SureOf(found, new()), ObjectList.NamesAndNumbers);
        }
        string alone = Look("alone", At(bitmap.PixelSize, 773, 512, 0, 0)), again = Look("again", At(bitmap.PixelSize, 773, 512, 0, 0)), desktop = Look("on a desktop", At(new(500, 330), 1920, 1080, 1100, 500)), wide = Look("on a big desktop", At(new(500, 330), 2560, 1440, 1100, 500));
        File.WriteAllLines(Path.Combine(folder, "report.txt"), report);
        Assert.Equal(("horse: 5", "horse: 5"), (alone, again));
        // As a small picture on a big screen, the horse that is mostly behind another one can be missed.
        Assert.All([desktop, wide], found => Assert.Contains(found, new[] { "horse: 4", "horse: 5" }));
    }

    // --- macros ------------------------------------------------------------------------

    static async Task<(FakeDesktop Desk, List<string> Log, List<string> Failed)> Play(FakeDesktop desk, params MacroStep[] steps)
    {
        var (input, failed) = (new FakeInput(), new List<string>());
        // Five horses and a person. The screen is 400 x 300, and the window in front begins at 100, 50.
        Area[] horses = [new(10, 100, 20, 20), new(190, 140, 20, 20), new(300, 100, 20, 20), new(150, 10, 20, 20), new(120, 270, 20, 20)];
        desk.Objects.AddRange(horses.Select(a => new ScreenObject("horse", 0.9, a)));
        desk.Objects.AddRange([new("person", 0.6, new(200, 100, 10, 40)), new("cow", 0.2, new(0, 0, 10, 10))]);
        using var player = new MacroPlayer(input) { Desktop = desk };
        player.Failed += (_, why) => failed.Add(why);
        var ended = new TaskCompletionSource();
        player.Ended += _ => ended.TrySetResult();
        player.Press("x", new Macro { Steps = [.. steps] });
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        return (desk, [.. input.Log], failed);
    }

    static MacroStep With(MacroStep s, Action<MacroStep> change) { change(s); return s; }
    static MacroStep Say(string text) => new() { Kind = StepKind.Text, Text = text };
    static MacroStep Find(params string[] names) => new() { Kind = StepKind.FindObject, Texts = [.. names], MoveThere = true, TimeoutMs = 10 };

    [Fact]
    public async Task The_mouse_goes_to_the_chosen_one_of_many()
    {
        MacroStep To(WhichPlace which) => With(Find("horse"), s => s.Which = which);
        var (desk, log, failed) = await Play(new() { Mouse = (310, 100) }, To(WhichPlace.Center), To(WhichPlace.Top), To(WhichPlace.Bottom), To(WhichPlace.Left), To(WhichPlace.Right), To(WhichPlace.Mouse), To(WhichPlace.None),
            With(Find("person", "dog"), s => (s.SpotVariable, s.Variable) = ("object", "count")), Say("{count} at {object_x}, {object_y}"),
            With(Find("horse"), s => (s.Variable, s.Area) = ("count", SearchArea.Window)), Say("{count} in the window"),
            With(Find("horse"), s => (s.Variable, s.MoveThere) = ("count", null)), Say("{count}"),
            With(Find("cow"), s => (s.Variable, s.GoOn) = ("count", true)), Say("{count} cows"),
            With(Find("cow"), s => s.Sure = 20), With(Find(), s => s.Which = WhichPlace.Bottom), Find("cow", "dog"));
        Assert.Equal(["move:200,150", "move:160,20", "move:130,280", "move:20,110", "move:310,110", "move:310,110", "move:205,120", "text:1 at 205, 120", "move:200,150", "text:1 in the window", "text:5", "text:0 cows", "move:5,5", "move:130,280"], log);
        Assert.Equal("No cow or dog was found on the screen.", Assert.Single(failed));
        Assert.True(desk.Prepared > 0);
    }

    [Fact]
    public async Task The_area_and_a_chosen_spot_go_to_variables()
    {
        var place = Say("{object_x}, {object_y} | {object_left}, {object_top}, {object_width}, {object_height}");
        MacroStep Dog(Action<MacroStep> change) => With(With(Find("person", "dog"), s => (s.SpotVariable, s.SavesArea) = ("object", true)), change);
        // The dog is found alone. The horses are many: the mouse goes to the lowest one and the topmost is saved.
        var (_, log, failed) = await Play(new(),
            Dog(s => s.SavedSpot = SpotOn.TopLeft), place, Dog(s => s.SavedSpot = SpotOn.BottomRight), Say("{object_x}, {object_y}"),
            With(Find("horse"), s => (s.SpotVariable, s.Which, s.SavedWhich) = ("object", WhichPlace.Bottom, WhichPlace.Top)), Say("{object_x}, {object_y}"),
            With(Find("horse"), s => (s.SpotVariable, s.Which, s.SavedWhich) = ("object", WhichPlace.None, WhichPlace.Right)), Say("{object_x}, {object_y}"),
            With(Find("horse"), s => (s.SpotVariable, s.SavesSpot, s.SavesArea) = ("only", false, true)), Say("{only_x} {only_left}"));
        Assert.Empty(failed);
        var corner = await Play(new(), Dog(s => (s.MouseSpot, s.SavedSpot) = (SpotOn.TopLeft, SpotOn.Middle)), Say("{object_left},{object_top} {object_x},{object_y}"));
        Assert.Equal(corner.Item2[0].Replace("move:", "text:") + " 205,120", corner.Item2[1]);
        Assert.Equal(5, log.Count(l => l.StartsWith("text:")));
        var said = log.Where(l => l.StartsWith("text:")).ToList();
        var numbers = System.Text.RegularExpressions.Regex.Matches(said[0], @"\d+").Select(m => int.Parse(m.Value)).ToArray();
        Assert.Equal((numbers[2], numbers[3]), (numbers[0], numbers[1]));
        Assert.Equal((205, 120), (numbers[2] + numbers[4] / 2, numbers[3] + numbers[5] / 2));
        Assert.Equal($"text:{numbers[2] + numbers[4] - 1}, {numbers[3] + numbers[5] - 1}", said[1]);
        Assert.Equal(["text:160, 20", "text:310, 110"], said[2..4]);
        Assert.StartsWith("text:{only_x} 1", said[4]);
        Assert.Contains("move:130,280", log);

        // Pasted steps get new names for all of them.
        MacroStep mine = new() { Kind = StepKind.FindObject, SpotVariable = "object", SavesSpot = false, SavesArea = true };
        MacroStep[] pasted = [mine.Copy(), Say("{object_left} {object_height}")];
        MacroVariables.Renew(pasted, [mine]);
        Assert.Equal(("object2", "{object2_left} {object2_height}"), (pasted[0].SpotVariable, pasted[1].Text));
    }

    [Fact]
    public async Task An_IF_looks_for_objects()
    {
        MacroStep If(Action<MacroStep>? change = null) => With(new() { Kind = StepKind.IfObject, Texts = ["horse"] }, change ?? (_ => { }));
        MacroStep End() => new() { Kind = StepKind.EndIf };
        var (desk, log, failed) = await Play(new(),
            If(s => (s.MoveThere, s.Which, s.SpotVariable, s.Variable) = (true, WhichPlace.Bottom, "object", "count")), Say("{count}, one at {object_x}, {object_y}"), new() { Kind = StepKind.Else }, Say("wrong"), End(),
            If(s => (s.Texts, s.Variable) = (["cow"], "count")), Say("wrong"), new() { Kind = StepKind.Else }, Say("{count} cows"), End(),
            If(s => (s.Texts, s.Sure) = (["cow"], 20)), Say("a cow, perhaps"), End(),
            If(s => (s.Texts, s.Not) = (["dog"], true)), Say("no dog"), End(),
            If(s => (s.Texts, s.Area, s.Region) = ([], SearchArea.Region, [350, 200, 40, 40])), Say("wrong"), End());
        Assert.Empty(failed);
        Assert.Equal(["move:130,280", "text:5, one at 130, 280", "text:0 cows", "text:a cow, perhaps", "text:no dog"], log);
        Assert.True(desk.Prepared > 0);
        Assert.Equal("IF horse is on the screen", MacroText.Describe(If()));
        Assert.Equal("IF no object is on the screen", MacroText.Describe(If(s => (s.Texts, s.Not) = ([], true))));
    }

    [Fact]
    public async Task A_macro_waits_for_an_object()
    {
        MacroStep Until(string name, bool? not = null, int? limit = 3000) => new() { Kind = StepKind.WaitObject, Texts = [name], Not = not, TimeoutMs = limit };
        var desk = new FakeDesktop();
        // The dog comes and the horses go while the macro waits.
        var play = Play(desk, Say("start"), With(Until("dog"), s => (s.MoveThere, s.SpotVariable, s.Variable) = (true, "object", "count")), Say("{count} at {object_x}, {object_y}"), Until("horse", true), Say("gone"));
        await Task.Delay(200);
        Assert.False(play.IsCompleted);
        desk.Objects = [.. desk.Objects, new("dog", 0.9, new(40, 40, 20, 20))];
        await Task.Delay(300);
        Assert.False(play.IsCompleted);
        desk.Objects = [.. desk.Objects.Where(o => o.Name != "horse")];
        var (_, log, failed) = await play;
        Assert.Empty(failed);
        Assert.Equal(["text:start", "move:50,50", "text:1 at 50, 50", "text:gone"], log);

        (_, log, failed) = await Play(new(), With(Until("dog", limit: 10), s => s.GoOn = true), Say("next"), Until("horse", true, 10), Say("wrong"));
        Assert.Equal(["text:next"], log);
        Assert.Equal("The horse did not go away in time.", Assert.Single(failed));
        (_, _, failed) = await Play(new(), Until("dog", limit: 10));
        Assert.Equal("The dog did not appear in time.", Assert.Single(failed));
    }

    [Fact]
    public async Task What_is_in_an_area_is_told_and_saved()
    {
        MacroStep Scan(Action<MacroStep>? change = null) => With(new() { Kind = StepKind.ScanObjects }, change ?? (_ => { }));
        async Task<string> Clip(Action<MacroStep>? change = null)
        {
            var (desk, _, failed) = await Play(new() { Clipboard = "old", Draws = (_, _) => Task.FromResult<Area?>(new(180, 90, 100, 5000)) }, Scan(change));
            Assert.Empty(failed);
            return desk.Clipboard;
        }
        Assert.Equal("horse: 5, person: 1", await Clip());
        Assert.Equal("horse, person", await Clip(s => s.Objects = ObjectList.Names));
        Assert.Equal("6", await Clip(s => s.Objects = ObjectList.Number));
        Assert.Equal("horse: 1, person: 1", await Clip(s => s.Area = SearchArea.Drawn));
        Assert.Equal("horse: 5, cow: 1, person: 1", await Clip(s => s.Sure = 10));

        var (told, log, _) = await Play(new() { Clipboard = "old" }, Scan(s => (s.SaveTo, s.Variable, s.Tell) = (SaveTo.Variable, "objects", true)), Say("got {objects}"));
        Assert.Equal(["text:got horse: 5, person: 1"], log);
        Assert.Equal(["message horse: 5, person: 1"], told.Done);
        Assert.Equal("old", told.Clipboard);

        // Nothing there: what was saved before stays, but a number is 0.
        Action<MacroStep> empty = s => (s.Area, s.Region) = (SearchArea.Region, [350, 200, 40, 40]);
        var (desk, _, failed) = await Play(new() { Clipboard = "old" }, Scan(empty));
        Assert.Equal("No objects were recognized on the screen.", Assert.Single(failed));
        Assert.Equal("old", desk.Clipboard);
        Assert.Equal("0", await Clip(empty + (s => (s.Objects, s.GoOn) = (ObjectList.Number, true))));
        // Nobody drew.
        (_, _, failed) = await Play(new(), Scan(s => s.Area = SearchArea.Drawn));
        Assert.Equal("No area was drawn on the screen.", Assert.Single(failed));
        Assert.Contains("No variable is chosen on line 1", MacroBlocks.Problem([Scan(s => s.SaveTo = SaveTo.Variable)]));
    }

    [Fact]
    public async Task An_area_comes_from_the_variables_of_an_object()
    {
        var inside = With(Find(), s => (s.Area, s.Region, s.Variable, s.MoveThere) = (SearchArea.Region, [0, 0, 1, 1], "count", null));
        foreach (var (i, side) in new[] { "left", "top", "width", "height" }.Index()) StepNumbers.Set(inside, StepNumbers.Region[i], $"{{object_{side}}}");
        var (_, log, failed) = await Play(new(), With(Find("dog", "person"), s => (s.SpotVariable, s.SavesArea) = ("object", true)), inside, Say("{count}"));
        Assert.Empty(failed);
        Assert.Equal("text:1", log[^1]);
    }

    [AvaloniaFact]
    public void Every_step_that_finds_something_saves_it_the_same_way()
    {
        using var model = UiTests.Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        (string Name, string What, bool Many)[] all = [("Find a pixel color", "pixel", false), ("Find an image", "image", false), ("Wait for an image", "image", false), ("IF image is found", "image", false),
            ("Find a text (OCR)", "text", true), ("IF text is found (OCR)", "text", true), ("Find barcode / QR code", "code", false), ("IF barcode / QR code is found", "code", false), ("Find an object", "object", true)];
        foreach (var (name, what, many) in all)
        {
            var step = UiTests.Choice(name).Make();
            MacroVariables.GiveNames(step, []);
            Assert.Empty(MacroVariables.Place(step));
            var d = new StepDialog(model, step, name);
            d.Show();
            Dispatcher.UIThread.RunJobs();
            CheckBox? Box(string text) => d.GetVisualDescendants().OfType<CheckBox>().SingleOrDefault(b => b.Content as string == text);
            bool Says(string text) => d.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.EndsWith(text) == true && t.IsEffectivelyVisible);
            string area = $"{char.ToUpperInvariant(what[0])}{what[1..]} area";
            Box("Move the mouse")!.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.Null(Box(area));
            Button? Spot(string text) => d.GetVisualDescendants().OfType<Button>().SingleOrDefault(b => Avalonia.Automation.AutomationProperties.GetName(b) == $"Mouse: {text}");
            void Press(string text) => Spot(text)!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(what != "pixel", Spot("Random spot") != null);
            if (what != "pixel")
            {
                // As wide as the three arrows above it.
                Assert.Equal(Spot("The top right corner")!.Bounds.Right - Spot("The top left corner")!.Bounds.Left, Spot("Random spot")!.Bounds.Width);
                Press("Random spot");
                Assert.Equal((true, null), (d.Step.AnySpot, d.Step.MouseSpot));
                Press("The bottom right corner");
                Assert.Equal((null, SpotOn.BottomRight), (d.Step.AnySpot, d.Step.MouseSpot));
                Assert.Contains("to the bottom right corner", MacroText.Details(d.Step));
                Press("The middle");
                Assert.Equal((null, null), (d.Step.AnySpot, d.Step.MouseSpot));
            }
            Box("Save variable")!.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([$"{what}_x", $"{what}_y"], MacroVariables.Place(d.Step));
            Assert.Equal((many, many), (Says(", go to"), Says(", take the variables from")));
            Assert.Equal(what != "pixel", Box(area) != null);
            if (Box(area) is { } box)
            {
                box.IsChecked = true;
                Assert.Equal([$"{what}_x", $"{what}_y", $"{what}_left", $"{what}_top", $"{what}_width", $"{what}_height"], MacroVariables.Place(d.Step));
            }
            d.GetVisualDescendants().OfType<ScrollViewer>().MaxBy(v => v.Extent.Height)!.Offset = new(0, 460);
            Dispatcher.UIThread.RunJobs();
            if (name is "Find a text (OCR)" or "IF barcode / QR code is found" or "Find a pixel color" or "Find an image") UiTests.Shot(d, $"229-save-{what}");
            // Finding a code saves its content with a choice of its own.
            string? content = d.Step.Kind == StepKind.ScanCode ? d.Step.Variable = "mine" : null;
            Box("Save variable")!.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((null, content), (d.Step.SpotVariable, d.Step.Variable));
            d.Close();
        }
    }

    [AvaloniaFact]
    public void A_chosen_area_is_set_by_hand_or_from_variables()
    {
        using var model = UiTests.Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        MacroStep[] mine = [new() { Kind = StepKind.FindObject, SpotVariable = "object", SavesArea = true }, new() { Kind = StepKind.CreateVariable, Variable = "wide" }];
        foreach (string name in new[] { "Find a pixel color", "Find an image", "Wait for an image", "IF image is found", "Find a text (OCR)", "IF text is found (OCR)", "Read all text (OCR)", "Find barcode / QR code", "Find an object", "Wait for an object", "IF object is found", "Object recognition", "Wait for a change on the screen", "Take a screenshot" })
        {
            var step = UiTests.Choice(name).Make();
            (step.Area, step.Region) = (SearchArea.Region, [1, 2, 30, 40]);
            var d = new StepDialog(model, step, name, [], mine);
            d.Show();
            Dispatcher.UIThread.RunJobs();
            ComboBox? List(string label) => d.GetVisualDescendants().OfType<ComboBox>().FirstOrDefault(c => Avalonia.Automation.AutomationProperties.GetName(c) == label);
            void Press(string text)
            {
                d.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == text).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
            Assert.Null(List("Left"));
            Press("Variable");
            // The area of the object is offered at once, and each side can be changed.
            Assert.Equal(["{object_left}", "{object_top}", "{object_width}", "{object_height}"], StepNumbers.Region.Select(r => StepNumbers.Of(d.Step, r)));
            var width = List("Width")!;
            width.SelectedItem = width.Items.First(i => (i as string)!.StartsWith("wide"));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("{wide}", StepNumbers.Of(d.Step, StepNumbers.Region[2]));
            Assert.Contains("area {object_left}, {object_top}, {wide} x {object_height}", MacroText.Details(d.Step).Replace("\u2060", ""));
            if (name is "Find a text (OCR)" or "Take a screenshot") UiTests.Shot(d, name == "Take a screenshot" ? "228-area-screenshot" : "227-area-variables");
            Press("Manual");
            Assert.False(StepNumbers.Any(d.Step, StepNumbers.Region));
            Assert.Equal([1, 2, 30, 40], d.Step.Region!);
            Assert.Null(List("Left"));
            d.Close();
        }
    }

    [AvaloniaFact]
    public void The_settings_of_both_steps()
    {
        var desk = new FakeDesktop();
        using var model = UiTests.Model(new FakeInput(), desk, new FakeWatcher());
        StepDialog Open(string name, string group = "Screen")
        {
            var step = UiTests.Choice(name).Make();
            MacroVariables.GiveNames(step, []);
            Assert.Equal(group, StepCatalog.GroupOf(step).Name);
            var d = new StepDialog(model, step, name, ["Not found"]);
            d.Show();
            Dispatcher.UIThread.RunJobs();
            return d;
        }
        CheckBox Box(Window d, string text) => d.GetVisualDescendants().OfType<CheckBox>().First(b => b.Content as string == text);
        void Choose(Window d, string what)
        {
            var (list, item) = d.GetVisualDescendants().OfType<ComboBox>().SelectMany(c => c.Items.Select(i => (c, i))).First(x => x.i as string == what);
            list.SelectedItem = item;
            Dispatcher.UIThread.RunJobs();
        }

        var find = Open("Find an object");
        Assert.Equal("Find any object on the screen and move the mouse there", MacroText.Describe(find.Step));
        Box(find, "horse").IsChecked = true;
        Choose(find, "the one nearest to the center");
        Assert.DoesNotContain(find.GetVisualDescendants().OfType<CheckBox>(), b => b.Content as string is "X and Y" or "Save how many there are to a variable");
        Box(find, "Save variable").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Box(find, "Save how many there are to a variable").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["horse"], find.Step.Texts);
        Assert.Equal((WhichPlace.Center, "object_count"), (find.Step.Which, find.Step.Variable));
        Assert.Equal("Find horse on the screen and move the mouse there → object_x, object_y, object_count", MacroText.Describe(find.Step));
        UiTests.Shot(find, "220-find-object");
        Box(find, "Object area").IsChecked = true;
        find.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "The top left corner").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((true, SpotOn.TopLeft), (find.Step.SavesArea, find.Step.SavedSpot));
        Assert.Equal("Find horse on the screen and move the mouse there → object_x, object_y, object_left, object_top, object_width, object_height, object_count", MacroText.Describe(find.Step));
        Assert.Contains("X and Y from the top left corner", MacroText.Details(find.Step));
        find.GetVisualDescendants().OfType<ScrollViewer>().MaxBy(v => v.Extent.Height)!.Offset = new(0, 480);
        Dispatcher.UIThread.RunJobs();
        UiTests.Shot(find, "225-object-variables");
        find.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "The middle").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(SpotOn.Middle, find.Step.SavedSpot);
        UiTests.Shot(find, "225-object-variables");
        Box(find, "Move the mouse").IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(find.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "If there are many, go to");
        UiTests.Shot(find, "226-object-no-mouse");
        // Which one is saved is asked only when its place or area is.
        bool Asked() => find.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "If there are many, take the variables from").IsEffectivelyVisible;
        Assert.True(Asked());
        Box(find, "X and Y").IsChecked = false;
        Assert.True(Asked());
        Box(find, "Object area").IsChecked = false;
        Assert.False(Asked());
        Box(find, "Object area").IsChecked = true;
        Assert.True(Asked());
        Box(find, "Save variable").IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(find.Step.SpotVariable);
        var search = find.GetVisualDescendants().OfType<TextBox>().First(t => t.Watermark?.StartsWith("Search") == true);
        search.Text = "do";
        Dispatcher.UIThread.RunJobs();
        Assert.True(Box(find, "dog").IsVisible);
        Assert.False(Box(find, "horse").IsVisible);
        Assert.Null(find.Step.Variable);
        find.Close();
        // An older macro that saves only the number still does only that.
        var old = new StepDialog(model, new() { Kind = StepKind.FindObject, Texts = [], Variable = "count" }, "Find an object", []);
        old.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.True(Box(old, "Save variable").IsChecked == true && Box(old, "X and Y").IsChecked == false);
        Assert.Equal("Find any object on the screen → count", MacroText.Describe(old.Step));
        old.Close();

        var scan = Open("Object recognition");
        Assert.Equal("Recognize the objects in the area you draw, and save the names and numbers to the clipboard", MacroText.Describe(scan.Step));
        Assert.Contains("at most 30 s, then stops", MacroText.Details(scan.Step));
        Choose(scan, "Variable");
        Assert.Equal("objects", scan.Step.Variable);
        UiTests.Shot(scan, "221-object-recognition");
        Choose(scan, "Only how many there are, such as \"6\"");
        Assert.Equal(ObjectList.Number, scan.Step.Objects);
        scan.Close();
        var check = Open("IF object is found", "IF and ELSE");
        Assert.Contains(StepCatalog.Conditions, c => c.Name == "IF object is found");
        Box(check, "dog").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("IF dog is on the screen", MacroText.Describe(check.Step));
        Box(check, "Save variable").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Box(check, "Object area").IsChecked = true;
        Assert.Equal("IF dog is on the screen → object_x, object_y, object_left, object_top, object_width, object_height", MacroText.Describe(check.Step));
        UiTests.Shot(check, "222-if-object");
        check.Close();
        var wait = Open("Wait for an object");
        Assert.Contains(StepCatalog.Groups.Single(g => g.Name == "Wait").Choices, c => c.Name == "Wait for an object");
        Box(wait, "dog").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Wait until dog is on the screen", MacroText.Describe(wait.Step));
        Box(wait, "Save variable").IsChecked = true;
        Box(wait, "Move the mouse").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Wait until dog is on the screen and move the mouse there → object_x, object_y", MacroText.Describe(wait.Step));
        Assert.Contains("without a time limit", MacroText.Details(wait.Step));
        UiTests.Shot(wait, "223-wait-object");
        Choose(wait, "The object is gone");
        Assert.Equal("Wait until dog is gone from the screen", MacroText.Describe(wait.Step));
        UiTests.Shot(wait, "224-wait-object-gone");
        Choose(wait, "The object appears");
        Assert.Null(wait.Step.SpotVariable);
        wait.Close();
        // Kept in the settings file.
        Assert.Equal(ObjectList.Number, scan.Step.Copy().Objects);
    }
}
