using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using SkiaSharp;
using MouseButton = DeviceMacro.Core.MouseButton;

namespace DeviceMacro.Tests;

public class RecorderTests
{
    static async Task<(FakeInput Input, FakeDesktop Desk, List<string> Failed)> Play(IEnumerable<MacroStep> steps, Action<FakeDesktop>? before = null, PlayOptions? options = null, params Macro[] library)
    {
        var (input, desk, failed) = (new FakeInput(), new FakeDesktop(), new List<string>());
        before?.Invoke(desk);
        using var player = new MacroPlayer(input) { Desktop = desk, Watcher = new FakeWatcher(), Library = library.ToDictionary(m => m.Id) };
        player.Failed += (_, why) => failed.Add(why);
        var ended = new TaskCompletionSource();
        player.Ended += _ => ended.TrySetResult();
        player.Press("x", new Macro { Steps = [.. steps] }, options: options);
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        return (input, desk, failed);
    }

    static MacroStep Say(string text) => new() { Kind = StepKind.Text, Text = text };
    static MacroStep Only(StepKind kind) => new() { Kind = kind };

    [Fact]
    public async Task Double_click_clicks_twice_in_one_spot()
    {
        var (input, _, failed) = await Play([new() { Kind = StepKind.Click, Button = MouseButton.Left, Count = 2, X = 5, Y = 6, Modifiers = ["ShiftLeft"] }]);
        Assert.Empty(failed);
        Assert.Equal(["move:5,6", "+ShiftLeft", "+Left", "-Left", "+Left", "-Left", "-ShiftLeft"], input.Log);
    }

    [Fact]
    public async Task The_way_of_the_mouse_is_written_down()
    {
        var path = new MousePath();
        MacroStep click = new() { Kind = StepKind.Click, Button = MouseButton.Left, X = 100, Y = 50 };
        var (input, _, failed) = await Play([new() { Kind = StepKind.RunMacro, MacroId = "m" }, click], d => d.Mouse = (100, 50), new(2, 1, false, false, false, true, [], path),
            new Macro { Id = "m", Steps = [new() { Kind = StepKind.MousePath, Trail = MouseTrail.ToText([new(200, 80, 0), new(201, 80, 0), new(260, 90, 0)]) }] });
        Assert.Empty(failed);
        // Only the last of the two rounds, without a step too short to see and without bringing the mouse back at the end.
        Assert.Equal([new(100, 50), new(200, 80), new(260, 90), new(100, 50), new(100, 50, true)], path.Points);
        Assert.Equal("move:100,50", input.Log.Last());

        for (int i = 0; i < MousePath.Most * 2; i++) path.Add(new(i * 5, 0));
        Assert.InRange(path.Points.Length, MousePath.Most / 2, MousePath.Most);
        Assert.Equal((MousePath.Most * 2 - 1) * 5, path.Points[^1].X);
    }

    [Fact]
    public void The_way_ahead_is_known_before_playing()
    {
        MacroStep Move(int x) => new() { Kind = StepKind.MouseMove, X = x, Y = 0 };
        MacroStep click = new() { Kind = StepKind.Click, Button = MouseButton.Left };
        MacroStep If() => new() { Kind = StepKind.IfWindow, Target = "a" };
        string Ahead(params MacroStep[] steps)
        {
            var library = new Dictionary<string, Macro> { ["self"] = new() { Id = "self" }, ["m"] = new() { Id = "m", Steps = [Move(70)] } };
            library["self"].Steps = [Move(80), new() { Kind = StepKind.RunMacro, MacroId = "self" }];
            var lines = PathPlan.Of(new() { Steps = [.. steps] }, library, new FakeDesktop { Mouse = (0, 0) }, (0, 0));
            return string.Join(" | ", lines.Lines.Select(l => string.Join(" ", l.Select(p => p.X + (p.Click ? "!" : "")))));
        }
        Assert.Equal("", Ahead(Say("a")));
        // A REPEAT UNTIL looks after the steps inside, a REPEAT IF before them.
        MacroStep Looks(bool until) => new() { Kind = StepKind.Repeat, Until = until ? true : null, If = new() { Kind = StepKind.IfPixel, X = 50, Y = 0, MoveThere = true } };
        Assert.Equal(("0 10 50 90", "0 50 10 90"), (Ahead(Looks(true), Move(10), Only(StepKind.EndRepeat), Move(90)), Ahead(Looks(false), Move(10), Only(StepKind.EndRepeat), Move(90))));
        Assert.Equal("0 10 10! 20", Ahead(Move(10), click, new() { Kind = StepKind.Wait, Ms = 60_000 }, Move(20)));
        // A loop once, and other macros too, also one that runs itself.
        Assert.Equal("0 10 70 80 90", Ahead(new() { Kind = StepKind.Repeat, Count = 0 }, Move(10), new() { Kind = StepKind.RunMacro, MacroId = "m" }, Only(StepKind.EndRepeat), new() { Kind = StepKind.RunMacro, MacroId = "self" }, Move(90)));
        // Both sides of an IF begin at the same place.
        Assert.Equal("0 10 20 | 10 30 | 20 40", Ahead(Move(10), If(), Move(20), Only(StepKind.Else), Move(30), Only(StepKind.EndIf), Move(40)));
        // What is after a side that ends the macro is reached from the other one.
        Assert.Equal("0 10 20 | 10 40", Ahead(Move(10), If(), Move(20), Only(StepKind.StopMacro), Move(99), If(), Move(99), Only(StepKind.EndIf), Only(StepKind.EndIf), Move(40)));
        Assert.Equal("0 10 | 40", Ahead(Move(10), new() { Kind = StepKind.GoToLabel, Label = "a" }, Move(99), new() { Kind = StepKind.Label, Label = "a" }, Move(40)));
        // Found places are not known, and neither are those in a window that opens first.
        Assert.Equal("0 10 | 40", Ahead(Move(10), new() { Kind = StepKind.FindImage, MoveThere = true }, click, Move(40)));
        Assert.Equal("0 10 | 40", Ahead(Move(10), new() { Kind = StepKind.ScanCode, MoveThere = true }, click, Move(40)));
        foreach (var kind in new[] { StepKind.Office, StepKind.VirtualDesktop, StepKind.Print })
            Assert.Equal("0 105 | 40", Ahead(new() { Kind = StepKind.MouseMove, X = 5, Y = 0, InWindow = true }, Only(kind), new() { Kind = StepKind.MouseMove, X = 5, Y = 0, InWindow = true }, Move(40)));
        Assert.Equal("0 105 | 40", Ahead(new() { Kind = StepKind.MouseMove, X = 5, Y = 0, InWindow = true }, new() { Kind = StepKind.Launch, Target = "a" }, new() { Kind = StepKind.MouseMove, X = 5, Y = 0, InWindow = true }, Move(40)));

        var far = PathPlan.Of(new() { Steps = [new() { Kind = StepKind.MousePath, Trail = MouseTrail.ToText(Enumerable.Range(1, 35_000).Select(i => new TrailPoint(i * 5, 0, 8))) }] }, new Dictionary<string, Macro>(), null, null);
        Assert.InRange(Assert.Single(far.Lines).Length, 1000, MousePath.Most + 1);
        Assert.Equal(175_000, far.Lines[0][^1].X);
    }

    [Theory]
    [InlineData(0, 0, 60, 0), InlineData(0, 0, 100, 0), InlineData(0, 80, 0, 0), InlineData(40, 90, 70, 0), InlineData(40, 90, 70, 1)]
    public void Random_movements_stay_in_their_area(int before, int random, int wander, int down)
    {
        // What the steps say and what really comes out of them.
        (int X, int Y) from = (300, 400), to = down == 1 ? (500, 1200) : (1100, 250);
        var ahead = PathPlan.Of(new() { Steps = [new() { Kind = StepKind.MouseMove, X = from.X, Y = from.Y, RandomPixels = before }, new() { Kind = StepKind.Click, X = to.X, Y = to.Y, RandomPixels = random, Wander = wander == 0 ? null : wander }] }, new Dictionary<string, Macro>(), null, null);
        using var area = new SKPath { FillType = SKPathFillType.Winding };
        foreach (var a in ahead.Areas) area.AddPoly([.. a.Select(p => new SKPoint(p.X, p.Y))]);
        // Rounded pixels, and a way that is a little longer than the straight one.
        using var edge = new SKPaint { Style = SKPaintStyle.StrokeAndFill, StrokeWidth = 8 };
        using var wide = edge.GetFillPath(area);
        var chance = new Random(1);
        int Off(int r) => chance.Next(-r, r + 1);
        for (int i = 0; i < 400; i++)
        {
            var (a, b) = ((from.X + Off(before), from.Y + Off(before)), (to.X + Off(random), to.Y + Off(random)));
            foreach (var p in MouseTrail.Between(a, b, wander, chance)) Assert.True(wide.Contains(p.X, p.Y), $"{p} is outside");
        }
        Assert.False(wide.Contains(from.X - 200, from.Y));
    }

    [Fact]
    public void More_random_is_a_larger_area()
    {
        double Size(int random, int? wander)
        {
            var areas = PathPlan.Of(new() { Steps = [new() { Kind = StepKind.MouseMove, X = 0, Y = 0 }, new() { Kind = StepKind.MouseMove, X = 600, Y = 300, RandomPixels = random, Wander = wander }] }, new Dictionary<string, Macro>(), null, null).Areas;
            // All of them turn the same way, or filling them as one would leave holes.
            double[] sizes = [.. areas.Select(a => a.Select((p, i) => (double)p.X * a[(i + 1) % a.Length].Y - (double)a[(i + 1) % a.Length].X * p.Y).Sum() / 2)];
            Assert.All(sizes, s => Assert.True(s >= 0));
            return sizes.Sum();
        }
        Assert.Equal(0, Size(0, null));
        Assert.True(Size(10, null) < Size(50, null));
        Assert.True(Size(0, 10) > 0 && Size(0, 10) < Size(0, 50) && Size(0, 50) < Size(20, 50));
    }

    [AvaloniaFact]
    public async Task All_movements_are_shown_without_playing()
    {
        File.Delete(Paths.Config);
        var open = new List<MousePathOverlay>();
        try
        {
            var input = new FakeInput();
            using var model = new AppModel(new FakeKeyboard(), input, desktop: new FakeDesktop(), watcher: new FakeWatcher());
            MacroEditor.PreviewShown = o => { open.Add(o); o.Closed += (_, _) => open.Remove(o); };
            var macro = new Macro { Id = "m", Name = "Route", Steps = [
                new() { Kind = StepKind.Click, Button = MouseButton.Left, X = 300, Y = 200 }, new() { Kind = StepKind.MouseMove, X = 700, Y = 600 }, new() { Kind = StepKind.Click, Button = MouseButton.Left, X = 1300, Y = 300 }, new() { Kind = StepKind.Wait, Ms = 60_000 }] };
            model.Config.Macros.Add(macro);
            var w = new Window { Width = 1390, Height = 760, Content = new MacroEditor(model, macro) };
            w.Show();
            Dispatcher.UIThread.RunJobs();
            var button = w.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().Single(b => AutomationProperties.GetName(b) == "Mouse Path Overlay All");
            int[] Drawn() => [.. Assert.Single(open).DrawnAhead.Lines.SelectMany(l => l).Select(p => p.X)];
            Assert.Empty(open);
            button.IsChecked = true;
            Assert.Equal([300, 700, 1300], Drawn());
            Assert.Empty(open[0].Drawn);
            UiTests.Shot(w, "163-mouse-path-all-button");
            UiTests.Shot(open[0], "164-mouse-path-all");

            // It follows the macro, and makes room for playing.
            macro.Steps = [.. macro.Steps.Skip(1)];
            model.Touch();
            Assert.Equal([700, 1300], Drawn());
            Assert.Empty(input.Log);
            model.Recorder.StartPlaying(macro);
            Assert.Empty(open);
            model.Recorder.StopPlaying();
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return open.Count == 1; }, "the movements to come back");
            // Random ones are an area.
            Assert.Empty(open[0].DrawnAhead.Areas);
            macro.Steps = [new() { Kind = StepKind.Click, Button = MouseButton.Left, X = 300, Y = 200 }, new() { Kind = StepKind.MouseMove, X = 700, Y = 600, RandomPixels = 60 }, new() { Kind = StepKind.Click, Button = MouseButton.Left, X = 1300, Y = 300, Wander = 40 },
                new() { Kind = StepKind.Click, Button = MouseButton.Left, X = 1500, Y = 900, Wander = 90, RandomPixels = 100 }];
            model.Touch();
            Assert.NotEmpty(open[0].DrawnAhead.Areas);
            UiTests.Shot(open[0], "165-mouse-path-random");
            button.IsChecked = false;
            Assert.Empty(open);

            // Nothing stays on the screen after the macro is closed.
            button.IsChecked = true;
            Assert.Single(open);
            w.Content = null;
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(open);
            w.Close();
        }
        finally { MacroEditor.PreviewShown = null; File.Delete(Paths.Config); }
    }

    [AvaloniaFact]
    public async Task Mouse_path_is_shown_only_when_chosen()
    {
        File.Delete(Paths.Config);
        try
        {
            using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: new FakeDesktop { Mouse = (900, 500) }, watcher: new FakeWatcher());
            var open = new List<MousePathOverlay>();
            int shown = 0;
            MousePathOverlay.Linger = 300;
            MousePathOverlay.Watch(model, o => { shown++; open.Add(o); o.Closed += (_, _) => open.Remove(o); });
            var macro = new Macro { Id = "m", Name = "M", Steps = [
                new() { Kind = StepKind.MouseMove, X = 300, Y = 200 }, new() { Kind = StepKind.MouseMove, X = 500, Y = 600 }, new() { Kind = StepKind.Click, Button = MouseButton.Left, X = 900, Y = 500 }, new() { Kind = StepKind.Wait, Ms = 60_000 },
                new() { Kind = StepKind.MouseMove, X = 1300, Y = 250 }, new() { Kind = StepKind.Click, Button = MouseButton.Left, X = 1500, Y = 700 }] };
            async Task Until(Func<bool> what, string text) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return what(); }, text);

            Assert.False(model.Config.Recorder.ShowMousePath);
            model.Recorder.StartPlaying(macro);
            Assert.Null(model.Recorder.Path);
            model.Recorder.StopPlaying();
            await Until(() => model.Recorder.State == RecorderState.Idle, "the end");
            Assert.Equal(0, shown);

            var settings = new RecorderSettingsWindow(model);
            settings.Show();
            Dispatcher.UIThread.RunJobs();
            var box = settings.GetVisualDescendants().OfType<CheckBox>().Single(c => (c.Content as string)?.StartsWith("Mouse Path Overlay") == true);
            Assert.False(box.IsChecked);
            box.IsChecked = true;
            UiTests.Shot(settings, "160-mouse-path-setting");
            settings.Close();
            Assert.True(model.Config.Recorder.ShowMousePath);

            model.Recorder.StartPlaying(macro);
            await Until(() => open.Count == 1 && open[0].Drawn.Length > 0 && open[0].Drawn[^1].Click, "the path");
            Assert.Equal([900, 300, 500, 900, 1300, 1500], Assert.Single(open[0].DrawnAhead.Lines).Select(p => p.X));
            Assert.NotEqual("HWND", open[0].TryGetPlatformHandle()!.HandleDescriptor);
            UiTests.Shot(open[0], "162-mouse-path-ahead");
            model.Recorder.StopPlaying();
            await Until(() => model.Recorder.State == RecorderState.Idle, "the end");
            Assert.Single(open);
            await Until(() => open.Count == 0, "the path to go");
            Assert.Equal(1, shown);
        }
        finally { MousePathOverlay.Linger = 2000; File.Delete(Paths.Config); }
    }

    [Fact]
    public async Task Conditions_loops_and_other_macros()
    {
        MacroStep If(string program, bool not = false) => new() { Kind = StepKind.IfWindow, Target = program, Not = not ? true : null };
        var (input, _, failed) = await Play([
            If("here"), Say("a"), Only(StepKind.Else), Say("b"), Only(StepKind.EndIf),
            If("gone"), Say("c"), If("here"), Say("d"), Only(StepKind.EndIf), Only(StepKind.Else), Say("e"), Only(StepKind.EndIf),
            If("gone", true), Say("f"), Only(StepKind.EndIf),
            new() { Kind = StepKind.Repeat, Count = 3 }, Say("r"), Only(StepKind.EndRepeat),
            new() { Kind = StepKind.Repeat, Count = 0 }, Say("once"), If("here"), Only(StepKind.LeaveRepeat), Only(StepKind.EndIf), Only(StepKind.EndRepeat),
            new() { Kind = StepKind.RunMacro, MacroId = "m" }, Only(StepKind.StopMacro), Say("never")], d => d.Open.Add("here"), null, new Macro { Id = "m", Steps = [Say("other")] });
        Assert.Empty(failed);
        Assert.Equal(["a", "e", "f", "r", "r", "r", "once", "other"], input.Log.Select(l => l[5..]));
    }

    [Fact]
    public async Task Repeat_if_checks_before_every_round()
    {
        MacroStep Rounds(int count, string program, bool not = false) => new() { Kind = StepKind.Repeat, Count = count, If = new() { Kind = StepKind.IfWindow, Target = program, Not = not ? true : null } };
        var end = Only(StepKind.EndRepeat);
        // At most so many rounds, none when it is not so, and nested ones start afresh.
        var (input, _, failed) = await Play([
            Rounds(2, "here"), Say("a"), end, Rounds(2, "gone"), Say("never"), end, Rounds(0, "gone"), Say("never"), end, Rounds(1, "gone", true), Say("b"), end,
            Rounds(2, "here"), Say("o"), Rounds(2, "here"), Say("i"), end, end, Say("end")], d => d.Open.Add("here"));
        Assert.Empty(failed);
        Assert.Equal(["a", "a", "b", "o", "i", "i", "o", "i", "i", "end"], input.Log.Select(l => l[5..]));

        // Ends when it is not so any more, with and without a limit.
        foreach (var (count, once) in new[] { (0, false), (5, false), (3, true) })
        {
            string file = Path.GetTempFileName();
            try
            {
                MacroStep there = new() { Kind = StepKind.Repeat, Count = count, IfOnce = once ? true : null, If = new() { Kind = StepKind.IfFile, Target = file } };
                (input, _, failed) = await Play([there, Say("x"), new() { Kind = StepKind.IfFile, Target = file }, new() { Kind = StepKind.MoveFile, Target = file, To = file + ".moved", Finish = true }, Only(StepKind.EndIf), end, Say("end")]);
                Assert.Empty(failed);
                // Checked only the first time, all the rounds are played.
                Assert.Equal(once ? ["x", "x", "x", "end"] : ["x", "end"], input.Log.Select(l => l[5..]));
            }
            finally { File.Delete(file + ".moved"); File.Delete(file); }
        }
    }

    [Fact]
    public void Repeat_if_is_told_saved_and_copied()
    {
        MacroStep s = new() { Kind = StepKind.Repeat, Count = 5, If = new() { Kind = StepKind.IfFile, Target = "a.txt", Not = true } };
        Assert.Equal("REPEAT up to 5 times IF the file a.txt does not exist", MacroText.Describe(s));
        string path = Path.GetTempFileName();
        new Config { Macros = [new() { Id = "m", Name = "m", Steps = [s] }] }.Save(path);
        var read = Config.Load(path, out _).Macros.Single(m => m.Id == "m").Steps.Single();
        File.Delete(path);
        s.Copy().If!.Target = "b.txt";
        Assert.Equal(("a.txt", MacroText.Describe(s)), (s.If.Target, MacroText.Describe(read)));
        s.IfOnce = true;
        Assert.Equal(("REPEAT 5 times IF the file a.txt does not exist", "checked only the first time"), (MacroText.Describe(s), MacroText.Details(s)));
        (s.Count, s.IfOnce) = (0, null);
        Assert.Equal("REPEAT IF the file a.txt does not exist", MacroText.Describe(s));
    }

    [Fact]
    public async Task Repeat_until_checks_after_every_round()
    {
        MacroStep Until(int count, string program, bool not = false) => new() { Kind = StepKind.Repeat, Until = true, Count = count, If = new() { Kind = StepKind.IfWindow, Target = program, Not = not ? true : null } };
        var end = Only(StepKind.EndRepeat);
        // Once at least, at most so many rounds, and nested ones start afresh.
        var (input, _, failed) = await Play([
            Until(0, "here"), Say("a"), end, Until(3, "gone"), Say("b"), end, Until(0, "gone", true), Say("c"), end,
            new() { Kind = StepKind.Repeat, Count = 2 }, Until(2, "gone"), Say("i"), end, end, Until(0, "gone"), Say("d"), Only(StepKind.LeaveRepeat), end, Say("end")], d => d.Open.Add("here"));
        Assert.Empty(failed);
        Assert.Equal(["a", "b", "b", "b", "c", "i", "i", "i", "i", "d", "end"], input.Log.Select(l => l[5..]));

        // It becomes so while it goes round.
        (input, _, failed) = await Play([
            new() { Kind = StepKind.CreateVariable, Variable = "n", Text = "0" }, new() { Kind = StepKind.Repeat, Until = true, Count = 0, If = new() { Kind = StepKind.IfVariable, Variable = "n", Test = TextTest.AtLeast, Text = "3" } },
            new() { Kind = StepKind.Calculate, Variable = "n", Text = "{n} + 1" }, Say("{n}"), end, Say("end")]);
        Assert.Empty(failed);
        Assert.Equal(["1", "2", "3", "end"], input.Log.Select(l => l[5..]));

        var s = Until(5, "a.exe");
        Assert.Equal("REPEAT up to 5 times UNTIL the window a.exe is open", MacroText.Describe(s));
        s.Count = 0;
        Assert.Equal(("REPEAT UNTIL the window a.exe is open", ""), (MacroText.Describe(s), MacroText.Details(s)));
    }

    [Fact]
    public async Task An_image_is_waited_for()
    {
        var (red, spot) = (new Rgb(200, 30, 30), new Area(150, 80, 20, 10));
        var there = new FakeDesktop();
        there.Fill(spot, red);
        string image = there.Look(spot).ToText();
        MacroStep Wanted(bool not = false) => new() { Kind = StepKind.WaitImage, Image = image, TimeoutMs = 5000, Not = not ? true : null, SpotVariable = not ? null : "image" };
        var desk = new FakeDesktop();
        var input = new FakeInput();
        var failed = new List<string>();
        using var player = new MacroPlayer(input) { Desktop = desk };
        player.Failed += (_, why) => failed.Add(why);
        var first = Wanted();
        first.MoveThere = true;
        player.Press("x", new Macro { Steps = [Say("start"), first, Say("{image_x}"), Wanted(true), Say("gone")] });
        await Wait.Until(() => input.Log.Contains("text:start"), "the start");
        await Task.Delay(150);
        Assert.Equal(["text:start"], input.Log);
        desk.Fill(spot, red);
        await Wait.Until(() => input.Log.Contains("text:160"), "the image");
        await Task.Delay(150);
        Assert.DoesNotContain("text:gone", input.Log);
        desk.Fill(spot, new(0, 0, 250));
        await Wait.Until(() => !player.IsRunning("x"), "the macro");
        Assert.Empty(failed);
        Assert.Equal(["text:start", "move:160,85", "text:160", "text:gone"], input.Log);

        // Where nothing can be looked at, the image has not gone.
        var never = Wanted(true);
        (never.TimeoutMs, never.Area, never.Region) = (10, SearchArea.Region, [9000, 0, 50, 50]);
        var (log, _, problems) = await Play([never, Say("never")]);
        Assert.Empty(log.Log);
        Assert.Equal(["The image did not go away in time."], problems);
        Assert.Equal($"Wait until {MacroText.Describe(new MacroStep { Kind = StepKind.IfImage, Image = image })[3..^17]} is gone from the screen", MacroText.Describe(new MacroStep { Kind = StepKind.WaitImage, Image = image, Not = true }));
    }

    static MacroStep Label(string name) => new() { Kind = StepKind.Label, Label = name };
    static MacroStep GoTo(string name) => new() { Kind = StepKind.GoToLabel, Label = name };

    [Fact]
    public async Task Labels_are_gone_to_up_down_and_out_of_loops()
    {
        MacroStep If(string program) => new() { Kind = StepKind.IfWindow, Target = program };
        MacroStep Twice() => new() { Kind = StepKind.Repeat, Count = 2 };
        // Down over a step, and into a loop, which then plays all its rounds.
        var (input, _, failed) = await Play([GoTo(" IN "), Say("never"), Twice(), Say("skipped"), Label("in"), Say("a"), Only(StepKind.EndRepeat), Say("b")]);
        Assert.Empty(failed);
        Assert.Equal(["a", "skipped", "a", "b"], input.Log.Select(l => l[5..]));

        // Out of the inner loop only: the outer one keeps its count.
        (input, _, failed) = await Play([Twice(), Say("o"), new() { Kind = StepKind.Repeat }, Say("i"), If("here"), GoTo("next"), Only(StepKind.EndIf), Only(StepKind.EndRepeat), Label("next"), Only(StepKind.EndRepeat), Say("end")], d => d.Open.Add("here"));
        Assert.Empty(failed);
        Assert.Equal(["o", "i", "o", "i", "end"], input.Log.Select(l => l[5..]));

        (input, _, failed) = await Play([Say("a"), GoTo("gone"), Say("never")]);
        Assert.Contains("\"gone\" is not in this macro", Assert.Single(failed));
        Assert.Single(input.Log);
    }

    [Fact]
    public async Task Every_step_with_a_time_limit_can_go_to_a_label()
    {
        MacroStep[] limited =
        [
            new() { Kind = StepKind.WaitWindow, Target = "gone" }, new() { Kind = StepKind.WaitProcess, Target = "gone" }, new() { Kind = StepKind.WaitInput },
            new() { Kind = StepKind.FindPixel, Color = "#123456" }, new() { Kind = StepKind.FindImage, Image = new FakeDesktop().Look(new(0, 0, 4, 4)).ToText(), Area = SearchArea.Region, Region = [0, 0, 2, 2] },
            new() { Kind = StepKind.FindText, Texts = ["gone"] }, new() { Kind = StepKind.WaitPixel, Color = "#123456", X = 5, Y = 5 }, new() { Kind = StepKind.ScanCode }
        ];
        foreach (var s in limited)
        {
            (s.TimeoutMs, s.Label) = (10, "late");
            var (input, _, failed) = await Play([s, Say("never"), Label("late"), Say("late")]);
            Assert.Empty(failed);
            Assert.Equal(["late"], input.Log.Select(l => l[5..]));
            Assert.Contains("then goes to label \"late\"", MacroText.Details(s));
        }
        // Found in time, so the next step follows.
        var (found, _, _) = await Play([new() { Kind = StepKind.WaitWindow, Target = "here", TimeoutMs = 1000, Label = "late" }, Say("next"), Label("late")], d => d.Open.Add("here"));
        Assert.Equal(["next"], found.Log.Select(l => l[5..]));
    }

    [Fact]
    public void Labels_are_checked_and_can_be_renamed()
    {
        Assert.Null(MacroBlocks.Problem([Label("a"), GoTo("A")]));
        Assert.Contains("Line 1 goes to the label \"a\"", MacroBlocks.Problem([GoTo("a")]));
        Assert.Contains("none is chosen", MacroBlocks.Problem([GoTo("")]));
        Assert.Contains("lines 1 and 2", MacroBlocks.Problem([Label("a"), Label("a")]));
        MacroStep[] steps = [Label("a"), GoTo("a"), new() { Kind = StepKind.WaitWindow, Label = "a" }, GoTo("b"), Label("b")];
        Assert.Equal(["c", "c", "c", "b", "b"], MacroBlocks.Replace(steps, steps[0], Label("c")).Select(s => s.Label));
        Assert.Equal("a", steps[1].Label); // undo keeps the old steps
    }

    [Fact]
    public void Blocks_are_found_and_indented()
    {
        MacroStep[] steps = [new() { Kind = StepKind.Repeat }, new() { Kind = StepKind.IfFile }, Say("x"), Only(StepKind.Else), Say("y"), Only(StepKind.EndIf), Only(StepKind.EndRepeat), Say("z")];
        Assert.Equal([0, 1, 2, 1, 2, 1, 0, 0], MacroBlocks.Depths(steps));
        Assert.Null(MacroBlocks.Problem(steps));
        Assert.Contains("ELSE on line 4", MacroBlocks.Problem(steps.Where(s => s.Kind != StepKind.EndIf).ToList()));
        Assert.Contains("Line 1", MacroBlocks.Problem([Only(StepKind.EndIf)]));
    }

    [Fact]
    public async Task Colors_and_images_are_found_on_the_screen()
    {
        void Draw(FakeDesktop d) { d.Fill(new(150, 80, 20, 10), new(200, 30, 30)); d.Fill(new(155, 82, 4, 4), new(0, 0, 250)); }
        var sample = new FakeDesktop();
        Draw(sample);
        string image = sample.Look(new(150, 80, 20, 10)).ToText();
        var (input, _, failed) = await Play([
            new() { Kind = StepKind.FindPixel, Color = "#C81E1E", MoveThere = true },
            new() { Kind = StepKind.FindImage, Image = image, MoveThere = true, Area = SearchArea.Window },
            new() { Kind = StepKind.IfPixel, Color = "#0000FF", X = 156, Y = 83, Tolerance = 10 }, Say("near"), Only(StepKind.EndIf),
            new() { Kind = StepKind.IfPixel, Color = "#0000FF", X = 156, Y = 83 }, Say("exact"), Only(StepKind.EndIf),
            new() { Kind = StepKind.IfImage, Image = image, Area = SearchArea.Place, X = 150, Y = 80 }, Say("there"), Only(StepKind.EndIf),
            new() { Kind = StepKind.IfImage, Image = image, Area = SearchArea.Place, X = 151, Y = 80 }, Say("moved"), Only(StepKind.EndIf),
            new() { Kind = StepKind.FindImage, Image = image, Area = SearchArea.Region, Region = [0, 0, 100, 100], TimeoutMs = 10, GoOn = true },
            new() { Kind = StepKind.FindPixel, Color = "#123456", TimeoutMs = 10 }, Say("never")], Draw);
        Assert.Equal(["move:150,80", "move:160,85", "text:near", "text:there"], input.Log);
        Assert.Contains("#123456", Assert.Single(failed));
    }

    [Fact]
    public async Task A_pixel_color_is_waited_for()
    {
        var (red, spot) = (new Rgb(200, 30, 30), new Area(150, 80, 20, 10));
        MacroStep Wanted(bool not = false, int x = 156) => new() { Kind = StepKind.WaitPixel, Color = "#C81E1E", X = x, Y = 83, TimeoutMs = 5000, Not = not ? true : null };
        var desk = new FakeDesktop();
        var input = new FakeInput();
        var failed = new List<string>();
        using var player = new MacroPlayer(input) { Desktop = desk };
        player.Failed += (_, why) => failed.Add(why);
        var first = Wanted();
        first.MoveThere = true;
        player.Press("x", new Macro { Steps = [Say("start"), first, Say("red"), Wanted(not: true), Say("changed")] });
        await Wait.Until(() => input.Log.Contains("text:start"), "the start");
        await Task.Delay(150);
        Assert.DoesNotContain("text:red", input.Log);
        desk.Fill(spot, red);
        await Wait.Until(() => input.Log.Contains("text:red"), "the color");
        await Task.Delay(150);
        Assert.DoesNotContain("text:changed", input.Log);
        desk.Fill(spot, new(0, 0, 250));
        await Wait.Until(() => !player.IsRunning("x"), "the macro");
        Assert.Empty(failed);
        Assert.Equal(["text:start", "move:156,83", "text:red", "text:changed"], input.Log);

        // A place that is not on the screen has no color, so it has not changed either.
        foreach (var never in new[] { Wanted(), Wanted(not: true, x: 9000) })
        {
            never.TimeoutMs = 10;
            var (log, _, why) = await Play([never, Say("never")]);
            Assert.Empty(log.Log);
            Assert.Contains("#C81E1E in time", Assert.Single(why));
        }
        Assert.Equal("Wait until the pixel at 156, 83 is not #C81E1E", MacroText.Describe(Wanted(not: true)));
    }

    [Fact]
    public async Task Screenshots_are_saved()
    {
        string home = Directory.CreateTempSubdirectory().FullName, sub = Path.Combine(home, "sub");
        var shots = new Screenshots(home, PictureFile.Encode);
        var desk = new FakeDesktop();
        desk.Fill(new(100, 50, 200, 200), new(200, 30, 10));
        desk.Open.Add("");
        string Take(ShotName name, ShotFormat format = ShotFormat.Png, SearchArea area = SearchArea.Screen, string text = "", string to = "", List<int>? region = null) =>
            Path.GetRelativePath(home, shots.Take(desk, new() { Kind = StepKind.Screenshot, Naming = name, SaveAs = format, Area = area, Text = text, To = to, Region = region })!);

        // Names. No picture is replaced, also not one of another type.
        Assert.Equal(["1.png", "2.jpg", "3.png"], new[] { Take(ShotName.Number), Take(ShotName.Number, ShotFormat.Jpg), Take(ShotName.Number) });
        File.WriteAllText(Path.Combine(home, "20261231.jpg"), "");
        File.WriteAllText(Path.Combine(home, "Z.jpeg"), "");
        Assert.Equal(["4.png", "AA.png", "AB.png"], new[] { Take(ShotName.Number), Take(ShotName.Letters), Take(ShotName.Letters) });
        Assert.Matches("^[a-z0-9]{10}[.]png$", Take(ShotName.Random));
        Assert.Equal(["Screenshot_1.png", "Screenshot_2.png", "Screenshot_A.png", "Other_1.png"], new[] { Take(ShotName.Number, text: "Screenshot"), Take(ShotName.Number, text: "Screenshot"), Take(ShotName.Letters, text: "Screenshot"), Take(ShotName.Number, text: "Other") });
        Assert.Matches(@"^a_b_\d{4}-\d\d-\d\d_\d\d-\d\d-\d\d[.]png$", Take(ShotName.DateTime, text: " a:b "));
        Assert.Matches(@"^\d{4}-\d\d-\d\d_\d\d-\d\d-\d\d[.]png$", Take(ShotName.DateTime));
        var times = Enumerable.Range(0, 5).Select(_ => Take(ShotName.Time)).ToList();
        Assert.Equal(5, times.Distinct().Count());
        Assert.All(times, n => Assert.Matches(@"^\d\d-\d\d-\d\d(_[(]\d[)])?[.]png$", n));

        // What is in the pictures, in every type.
        foreach (var format in Enum.GetValues<ShotFormat>())
        {
            using var window = SkiaSharp.SKBitmap.Decode(Path.Combine(home, Take(ShotName.Number, format, SearchArea.Window, to: "sub")));
            Assert.Equal((200, 200), (window.Width, window.Height));
            var c = window.GetPixel(100, 100);
            Assert.True(Picture.Near(new(c.Red, c.Green, c.Blue), new(200, 30, 10), 6) && c.Alpha == 255, $"{format}: {c}");
        }
        Assert.Equal(4, Directory.GetFiles(sub).Length);
        using var region = SkiaSharp.SKBitmap.Decode(Path.Combine(home, Take(ShotName.Number, area: SearchArea.Region, region: [390, 10, 40, 30])));
        Assert.Equal((10, 30), (region.Width, region.Height)); // the rest is off the screen
        Assert.Contains("not on the screen", Assert.Throws<InvalidOperationException>(() => Take(ShotName.Number, area: SearchArea.Region, region: [900, 10, 40, 30])).Message);

        // As a step of a macro.
        var failed = new List<string>();
        using var player = new MacroPlayer(new FakeInput()) { Desktop = desk, Screenshots = shots };
        player.Failed += (_, why) => failed.Add(why);
        player.Press("x", new Macro { Steps = [new() { Kind = StepKind.Screenshot, To = Path.Combine(home, "macro") }] });
        await Wait.Until(() => !player.IsRunning("x"), "the macro");
        Assert.Empty(failed);
        Assert.Single(Directory.GetFiles(Path.Combine(home, "macro"), "*.png"));
    }

    [Fact]
    public async Task The_person_draws_the_area_of_a_screenshot()
    {
        async Task<(int Limit, List<(int, int)> Sizes, List<string> Log, List<string> Failed)> Play(Area? drawn, Action<MacroStep>? change = null, bool held = false)
        {
            string home = Directory.CreateTempSubdirectory().FullName;
            var (limit, input, failed) = (0, new FakeInput(), new List<string>());
            var step = new MacroStep { Kind = StepKind.Screenshot, Area = SearchArea.Drawn, TimeoutMs = 700 };
            change?.Invoke(step);
            using var player = new MacroPlayer(input) { Screenshots = new(home, PictureFile.Encode), Desktop = new FakeDesktop { Draws = (ms, _) => { limit = ms; return Task.FromResult(drawn); } } };
            player.Failed += (_, why) => failed.Add(why);
            var ended = new TaskCompletionSource();
            player.Ended += _ => ended.TrySetResult();
            player.Press("x", new Macro { Steps = [step, new() { Kind = StepKind.Text, Text = "next" }, new() { Kind = StepKind.Label, Label = "end" }, new() { Kind = StepKind.Text, Text = "end" }] });
            await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
            List<(int, int)> sizes = [.. Directory.GetFiles(home).Select(f => { using var b = SkiaSharp.SKBitmap.Decode(f); return (b.Width, b.Height); })];
            return (limit, sizes, [.. input.Log], failed);
        }
        // What goes over the edge of the screen is left out.
        var (limit, sizes, log, failed) = await Play(new(390, 10, 40, 30));
        Assert.Empty(failed);
        Assert.Equal((700, (10, 30)), (limit, Assert.Single(sizes)));
        Assert.Equal(["text:next", "text:end"], log);
        // Nobody drew, so there is no picture.
        (_, sizes, log, failed) = await Play(null);
        Assert.Equal("No area was drawn on the screen.", Assert.Single(failed));
        Assert.Empty(sizes);
        Assert.Empty(log);
        (_, sizes, log, failed) = await Play(null, s => s.GoOn = true);
        Assert.Empty(failed);
        Assert.Empty(sizes);
        Assert.Equal(["text:next", "text:end"], log);
        (_, _, log, failed) = await Play(null, s => s.Label = "end");
        Assert.Empty(failed);
        Assert.Equal(["text:end"], log);
    }

    [AvaloniaFact]
    public async Task User_capture_of_a_screenshot_has_a_time_limit()
    {
        string home = Directory.CreateTempSubdirectory().FullName;
        var step = new MacroStep { Kind = StepKind.Screenshot, Area = SearchArea.Drawn, TimeoutMs = 30_000, Label = "end", To = home, SaveAs = ShotFormat.Png, Text = "Screenshot" };
        Assert.Equal("Take a screenshot of the area you draw as PNG", MacroText.Describe(step));
        Assert.Contains("at most 30 s", MacroText.Details(step));
        var settle = ScreenPick.Settle;
        ScreenPick.Settle = TimeSpan.Zero;
        try
        {
            Area? drawn = null;
            var desk = new FakeDesktop { Draws = (_, _) => Task.FromResult(drawn) };
            using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: desk);
            var d = new StepDialog(model, step, "Take a screenshot");
            d.Show();
            Dispatcher.UIThread.RunJobs();
            UiTests.Shot(d, "280-screenshot-user-capture");
            bool Says(string start) { Dispatcher.UIThread.RunJobs(); return d.GetVisualDescendants().OfType<TextBlock>().Any(b => b.Text?.StartsWith(start) == true); }
            UiTests.Click(d, "Test");
            await Wait.Until(() => Says("No area was drawn."), "giving up");
            Assert.Empty(Directory.GetFiles(home));
            drawn = new(10, 10, 60, 40);
            UiTests.Click(d, "Test");
            await Wait.Until(() => Says("Saved "), "a screenshot");
            Assert.Single(Directory.GetFiles(home));
            // Another area has no limit and nothing to give up.
            var area = d.GetVisualDescendants().OfType<ComboBox>().First();
            area.SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((SearchArea.Screen, null, null), (d.Step.Area, d.Step.TimeoutMs, d.Step.Label));
            d.Close();
        }
        finally { ScreenPick.Settle = settle; }
    }

    [Fact]
    public void See_through_pixels_match_anything()
    {
        var desk = new FakeDesktop();
        desk.Fill(new(50, 40, 4, 4), new(200, 30, 30));
        desk.Fill(new(51, 41, 2, 2), new(9, 99, 199));
        var pixels = desk.Look(new(50, 40, 4, 4)).Pixels;
        for (int i = 0; i < pixels.Length; i += 4) pixels[i + 3] = 255;
        // The first corner and the middle, with colors that are not on the screen.
        foreach (int i in new[] { 0, 5, 6, 9, 10 }) pixels.AsSpan(i * 4, 4).Clear();
        var image = Picture.Parse(new Picture(4, 4, pixels, true).ToText())!;
        Assert.True(image.HasHoles);
        Assert.Equal((50, 40), desk.Look(desk.Screens()).Find(image));
        Assert.Null(desk.Look(desk.Screens()).Find(new Picture(4, 4, pixels)));
    }

    [Fact]
    public async Task Files_clipboard_and_windows()
    {
        string folder = Directory.CreateTempSubdirectory().FullName, a = Path.Combine(folder, "a.txt"), b = Path.Combine(folder, "sub", "b.txt");
        File.WriteAllText(a, "x");
        var (input, desk, failed) = await Play([
            new() { Kind = StepKind.CopyFile, Target = a, To = b, Finish = true }, new() { Kind = StepKind.IfFile, Target = b }, Say("copied"), Only(StepKind.EndIf),
            new() { Kind = StepKind.DeleteFile, Target = a }, new() { Kind = StepKind.SetClipboard, Text = "Hello there" },
            new() { Kind = StepKind.IfClipboard, Test = TextTest.Contains, Text = "hello" }, Say("has"), Only(StepKind.EndIf),
            Only(StepKind.ClearClipboard), new() { Kind = StepKind.IfClipboard, Test = TextTest.Empty }, Say("empty"), Only(StepKind.EndIf),
            new() { Kind = StepKind.PlaceWindow, Target = "notepad", X = -5, Y = 7 }, new() { Kind = StepKind.PlaceWindow, Width = 800, Height = 600 },
            new() { Kind = StepKind.CloseWindow, Target = "notepad" }, new() { Kind = StepKind.WaitProcess, Target = "gone", Not = true }, new() { Kind = StepKind.Message, Text = "hi" },
            new() { Kind = StepKind.KeyPress, Key = "KeyA", Modifiers = ["ControlLeft"] }, new() { Kind = StepKind.MouseMove, X = 5, Y = 6, InWindow = true }]);
        Assert.Empty(failed);
        Assert.Equal(["text:copied", "text:has", "text:empty", "+ControlLeft", "+KeyA", "-KeyA", "-ControlLeft", "move:105,56"], input.Log);
        Assert.Equal(["recycle " + a, "place notepad -5,7 x", "place  , 800x600", "close notepad", "message hi"], desk.Done);
        Assert.True(File.Exists(b));
    }

    [Fact]
    public async Task Playing_blocks_input_repeats_and_puts_the_mouse_back()
    {
        var (input, watcher) = (new FakeInput(), new FakeWatcher());
        using var player = new MacroPlayer(input) { Desktop = new FakeDesktop(), Watcher = watcher };
        var ended = new TaskCompletionSource();
        player.Ended += _ => ended.TrySetResult();
        player.Press("x", new Macro { Steps = [new() { Kind = StepKind.MouseMove, X = 1, Y = 1 }, new() { Kind = StepKind.Wait, Ms = 400 }] }, options: new(2, 0.5, true, true, false, true, ["F10"]));
        await Wait.Until(() => watcher.Count == 1, "blocking");
        Assert.True(watcher.Key("KeyA", true));
        Assert.False(watcher.Key("F10", true));
        Assert.True(watcher.Button(MouseButton.Left, true, 0, 0));
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, watcher.Count);
        Assert.Equal(["move:1,1", "move:1,1", "move:10,20"], input.Log);
    }

    [Fact]
    public void Recording_makes_steps()
    {
        SeenInput Key(string k, bool down, long t) => new(SeenKind.Key, k, default, down, 0, 0, 0, false, false, false, t);
        SeenInput Click(bool down, int x, long t) => new(SeenKind.Button, null, MouseButton.Left, down, x, 5, 0, false, false, false, t);
        SeenInput Wheel(int n, long t) => new(SeenKind.Wheel, null, default, false, 0, 0, n * 120, false, false, false, t);
        SeenInput Move(int x, long t) => new(SeenKind.Move, null, default, false, x, 5, 0, false, false, false, t);
        var r = new MacroRecorder(new(), ["F9"]);
        foreach (var e in new[] { Key("KeyA", true, 0), Key("KeyA", true, 30), Key("KeyA", false, 100), Move(3, 150), Click(true, 7, 300), Click(false, 7, 350), Wheel(-1, 500), Wheel(-1, 550), Key("ControlLeft", true, 700), Key("F9", true, 710) }) r.Add(e);
        var steps = r.Finish();
        Assert.Equal([StepKind.KeyDown, StepKind.Wait, StepKind.KeyUp, StepKind.Wait, StepKind.Click, StepKind.Wait, StepKind.Scroll], steps.Select(s => s.Kind));
        Assert.Equal((100, 200, 7, -2), (steps[1].Ms, steps[3].Ms, steps[4].X, steps[6].Y));

        r = new MacroRecorder(new() { Mouse = MouseRecording.Movement, RecordKeyboard = false }, []);
        foreach (var e in new[] { Key("KeyA", true, 0), Move(1, 0), Move(5, 20), Move(9, 40), Click(true, 9, 60), Click(false, 40, 90) }) r.Add(e);
        steps = r.Finish();
        Assert.Equal(StepKind.MousePath, steps[0].Kind);
        Assert.Equal([5, 9], MouseTrail.Parse(steps[0].Trail).Select(p => p.X).TakeLast(2));
        Assert.Equal([StepKind.MouseDown, StepKind.MouseUp], steps.Where(s => s.Kind is StepKind.MouseDown or StepKind.MouseUp).Select(s => s.Kind));
    }

    [Fact]
    public void A_wandering_way_ends_at_its_goal()
    {
        var way = MouseTrail.Between((0, 0), (500, 300), 60, new Random(1)).ToList();
        Assert.True(way.Count > 5);
        Assert.Equal((500, 300), (way[^1].X, way[^1].Y));
    }

    [Fact]
    public void Macros_live_in_folders()
    {
        var c = Config.Parse("""
            {"Macros":[{"Id":"a","Name":"a","Steps":[]},{"Id":"b","Name":"b","Steps":[]}],
             "Profiles":[{"Name":"p","Buttons":{"g502x":{}}}]}
            """);
        Assert.All(c.Macros, m => Assert.Equal(Config.General, m.Folder));
        Assert.Equal(["General", "VoiceMacro", "SoundMacro"], c.Folders.Select(f => f.Name));
        Assert.Equal(DeviceIds.K95, c.FolderFor(DeviceIds.K95));
        var mine = c.AddFolder("general");
        Assert.Equal("general 2", mine.Name);
        c.Macros[0].Folder = mine.Id;
        c.DeleteFolder(mine);
        Assert.Equal(Config.General, c.Macros[0].Folder);
        // A deleted device folder stays away.
        c.DeleteFolder(c.Folders.Single(f => f.Id == DeviceIds.K95));
        Assert.Equal(Config.General, Config.Parse(c.ToJson()).FolderFor(DeviceIds.K95));
    }

    [Fact]
    public void A_pressed_key_sends_out_a_ring()
    {
        var light = new Lighting { Effect = LightEffect.Ripple, BaseColor = "#000000", RippleColor = "#FFFFFF", RippleSeconds = 1 };
        var (leds, rings) = (new Rgb[Protocol.LedCount], new Ripples());
        LightRenderer.Render(light, 0, leds, rings);
        Assert.All(leds, l => Assert.Equal(Rgb.Black, l));
        var a = KeyMap.All.First(k => k.Id == "KeyA");
        rings.Add(a.X + a.W / 2, a.Y + a.H / 2, new(255, 255, 255));
        LightRenderer.Render(light, 0, leds, rings);
        Assert.True(leds[a.Led].R > 100);
        Assert.Equal(Rgb.Black, leds[KeyMap.All.First(k => k.Id == "NumPad9").Led]);
    }

    [Fact]
    public async Task Mouse_gets_speeds_rate_and_lights_and_keeps_them_when_asked()
    {
        var mouse = new FakeMouse { Full = true, Forgetful = true };
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        MouseSettings settings = new() { Dpi = [500, 1000], DpiStart = 1000, DpiShift = 500, WirelessRate = 2, Light = new() { Effect = MouseLightEffect.Static, Color = "#FF0000" } };
        using var s = new MouseSession(mouse, player, input, new DeviceSetup(new Lighting(), new Dictionary<string, Macro?>(), Mouse: settings));
        s.Start();
        await Wait.Until(() => s.Status.Connected, "connect");
        await Wait.Until(() => mouse.Dpi == 1000 && mouse.RateNow == 2 && mouse.Calls.Any(c => c.StartsWith("light 0,1,255,0,0")), "settings");
        Assert.True(s.Abilities!.Lights);
        Assert.Equal([1, 2, 4, 8], s.Abilities.Rates);
        string folder = Directory.CreateTempSubdirectory().FullName;
        // The first try goes wrong, and the old profile comes back.
        var wrong = await Assert.ThrowsAsync<HidppException>(() => s.Save(settings, folder));
        Assert.Contains("put back", wrong.Message);
        Assert.Equal(FakeMouse.Factory, mouse.Stored);
        await s.Save(settings, folder);
        Assert.True(MouseProfile.IsWhole(mouse.Stored));
        Assert.Equal((2, 500, 1000), (mouse.Stored[0], mouse.Stored[3] | mouse.Stored[4] << 8, mouse.Stored[5] | mouse.Stored[6] << 8));
        Assert.Equal(FakeMouse.Factory[32..208], mouse.Stored[32..208]); // the buttons are untouched
        Assert.Equal(FakeMouse.Factory, File.ReadAllBytes(Directory.GetFiles(folder)[0]));
    }
}

public partial class UiTests
{
    internal static AppModel Model(FakeInput input, FakeDesktop desk, FakeWatcher watcher, FakeMouse? mouse = null) =>
        new(new FakeKeyboard(), input, null, mouse, null, new FakeSounds(), new FakeAudio(), new FakeSpeech(), desk, watcher);

    static Button Named(Window w, string name) => w.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == name);
    static Button WithText(Window w, string text) => w.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text));

    [AvaloniaFact]
    public void An_image_to_find_can_come_from_a_file()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        string Make(string name, int w, int h, SKEncodedImageFormat format, Action<SKBitmap>? draw = null)
        {
            using var b = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Unpremul));
            b.Erase(new SKColor(200, 30, 30));
            draw?.Invoke(b);
            using var data = b.Encode(format, 90);
            string path = Path.Combine(folder, name);
            File.WriteAllBytes(path, data.ToArray());
            return path;
        }
        var desk = new FakeDesktop();
        desk.Fill(new(150, 80, 20, 10), new(200, 30, 30));
        using var model = Model(new FakeInput(), desk, new FakeWatcher());
        string plain = Make("kännykkä.png", 20, 10, SKEncodedImageFormat.Png);

        foreach (string name in new[] { "Find an image", "IF image is found" })
        {
            var d = new StepDialog(model, Choice(name).Make(), name);
            d.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(d.GetVisualDescendants().OfType<Button>(), b => b.Content as string == "Choose a file");
            d.Step.Frame = [1, 1, 5, 5];
            d.UseImage(plain);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(SearchArea.Screen, d.Step.Area);
            Assert.Equal(new Area(150, 80, 20, 10), desk.FindImage(d.Step));
            Shot(d, name == "Find an image" ? "45-image-file" : "45-if-image-file");

            Assert.Null(d.Step.Frame);

            // What can't be used leaves the image as it was, and says why.
            string kept = d.Step.Image!, broken = Path.Combine(folder, "broken.png");
            File.WriteAllText(broken, "not an image");
            foreach (var (path, why) in new[] { (broken, "can't be read"), (Path.Combine(folder, "gone.png"), "gone.png"), (Make("big.png", 601, 5, SKEncodedImageFormat.Png), "at most 600"),
                (Make("empty.png", 5, 5, SKEncodedImageFormat.Png, b => b.Erase(SKColors.Transparent)), "see-through") })
            {
                d.UseImage(path);
                Dispatcher.UIThread.RunJobs();
                Assert.Contains(d.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains(why) == true);
                Assert.Equal(kept, d.Step.Image);
            }
            d.UseImage(Make("photo.jpg", 20, 10, SKEncodedImageFormat.Jpeg));
            d.Step.Tolerance = 5;
            Assert.Equal(new Area(150, 80, 20, 10), desk.FindImage(d.Step));
            d.Close();
        }

        // A coordinate that is chosen already stays.
            // In a REPEAT IF the image goes to the condition inside.
            var round = new StepDialog(model, new() { Kind = StepKind.Repeat, Count = 2, If = new() { Kind = StepKind.IfImage, Area = SearchArea.Place } }, "REPEAT IF", []);
            round.UseImage(Make("round.png", 20, 10, SKEncodedImageFormat.Png));
            Assert.Equal((null, SearchArea.Screen), (round.Step.Image, round.Step.If!.Area));
            Assert.NotNull(round.Step.If.Image);
        var place = new StepDialog(model, new() { Kind = StepKind.IfImage, Area = SearchArea.Place, X = 150, Y = 80 }, "IF");
        place.UseImage(Make("hole.png", 20, 10, SKEncodedImageFormat.Png, b => { b.SetPixel(3, 3, SKColors.Transparent); b.SetPixel(4, 3, new SKColor(0, 255, 0, 128)); }));
        Assert.Equal(SearchArea.Place, place.Step.Area);
        Assert.Equal(new Area(150, 80, 20, 10), desk.FindImage(place.Step));
        Directory.Delete(folder, true);
    }

    [AvaloniaFact]
    public void The_frame_limits_the_image_to_find()
    {
        // A logo with a text below it, and on the screen now only the logo.
        var before = new FakeDesktop();
        before.Fill(new(110, 60, 40, 30), new(90, 120, 240));
        before.Fill(new(120, 70, 10, 10), new(255, 255, 255));
        before.Fill(new(112, 96, 36, 6), new(200, 200, 200));
        var desk = new FakeDesktop();
        desk.Fill(new(210, 160, 40, 30), new(90, 120, 240));
        desk.Fill(new(220, 170, 10, 10), new(255, 255, 255));
        using var model = Model(new FakeInput(), desk, new FakeWatcher());
        var d = new StepDialog(model, new() { Kind = StepKind.IfImage, Area = SearchArea.Screen, Image = before.Look(new(100, 50, 60, 60)).ToText() }, "IF image is found");
        d.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Null(desk.FindImage(d.Step));
        var view = d.GetVisualDescendants().OfType<FrameView>().Single();
        void Drag(Point from, Point to)
        {
            Point At(Point p) => view.TranslatePoint(p, d)!.Value;
            d.MouseDown(At(from), Avalonia.Input.MouseButton.Left);
            d.MouseMove(At(from + (to - from) / 2), RawInputModifiers.LeftMouseButton);
            d.MouseMove(At(to), RawInputModifiers.LeftMouseButton);
            d.MouseUp(At(to), Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        Point Spot(int x, int y) => view.Shown(new(x, y, 0, 0)).TopLeft;

        // The corners.
        Drag(Spot(60, 60), Spot(50, 40));
        Assert.Equal([0, 0, 50, 40], d.Step.Frame);
        Drag(Spot(0, 0), Spot(10, 10));
        Assert.Equal([10, 10, 40, 30], d.Step.Frame);
        Assert.Equal(new Area(210, 160, 40, 30), desk.FindImage(d.Step));
        Assert.Contains("(40x30)", MacroText.Describe(d.Step));
        Shot(d, "46-image-frame");
        // The coordinate is still that of the whole image.
        var place = d.Step.Copy();
        (place.Area, place.X, place.Y) = (SearchArea.Place, 200, 150);
        Assert.Equal(new Area(210, 160, 40, 30), desk.FindImage(place));

        // Moving stops at the edges of the image, and one edge can go alone.
        Drag(Spot(30, 25), Spot(60, 27));
        Assert.Equal([20, 12, 40, 30], d.Step.Frame);
        Drag(Spot(20, 27), Spot(25, 40));
        Assert.Equal([25, 12, 35, 30], d.Step.Frame);
        // Outside the frame a new one is drawn, and a click alone does nothing.
        Drag(Spot(5, 55), Spot(5, 55));
        Assert.Equal([25, 12, 35, 30], d.Step.Frame);
        Drag(Spot(15, 58), Spot(3, 50));
        Assert.Equal([3, 50, 12, 8], d.Step.Frame);

        Click(d, "Whole image");
        Assert.Null(d.Step.Frame);
        d.Close();
    }

    [AvaloniaFact]
    public async Task How_a_macro_plays_is_chosen_for_the_button()
    {
        File.Delete(Paths.Config);
        using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        foreach (string n in new[] { "One", "Two" }) model.Config.Macros.Add(new() { Id = n, Name = n, Folder = model.Config.FolderFor(DeviceIds.K95), Steps = [new() { Kind = StepKind.KeyPress, Key = "KeyQ" }] });
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Session.Status.Connected && TopLevel.GetTopLevel(w.Keyboard) == w && w.Keyboard.IsEffectivelyVisible; }, "keyboard");
        w.Keyboard.Show(KeyboardSection.Macro);
        w.Keyboard.Buttons.OpenMacros();
        ComboBox How()
        {
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout(); // the page is new after each change, and its parts exist only after this
            var found = w.Keyboard.Buttons.GetVisualDescendants().OfType<ComboBox>().FirstOrDefault(c => AutomationProperties.GetName(c) == "How it plays");
            Assert.True(found != null, $"No choice on the page: open {w.Keyboard.Buttons.IsOpen}, visible {w.Keyboard.Buttons.IsEffectivelyVisible}, "
                + string.Join(" | ", w.Keyboard.Buttons.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text)));
            return found;
        }
        ButtonAction G1() => model.Profile.Buttons[DeviceIds.K95]["G1"];
        // The keyboard has just connected, and what the window hears of it can still draw the page again.
        await Wait.Until(() =>
        {
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
            return w.Keyboard.Buttons.GetVisualDescendants().OfType<ComboBox>().Any(c => AutomationProperties.GetName(c) == "How it plays");
        }, "the choice of how it plays");
        Assert.False(How().IsEnabled); // no macro yet
        Press(WithText(w, "One"));
        Assert.Equal((true, 0), (How().IsEnabled, How().SelectedIndex));
        How().SelectedIndex = 1;
        Assert.Equal(RepeatMode.WhileHeld, G1().Repeat);
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
        var pause = w.Keyboard.Buttons.GetVisualDescendants().OfType<NumericUpDown>().Single();
        pause.Value = 120;
        Assert.Equal((RepeatMode.WhileHeld, 120), (G1().Repeat, G1().RepeatDelayMs));
        Shot(w, "58-how-it-plays");
        Press(WithText(w, "Two")); // another macro is played the same way
        Assert.Equal(("Two", RepeatMode.WhileHeld, 120), (G1().MacroId, G1().Repeat, G1().RepeatDelayMs));
        Assert.All(model.Config.Macros, m => Assert.Equal(RepeatMode.Once, m.Repeat));
        w.Keyboard.Buttons.EditMacro();
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
        Assert.DoesNotContain(w.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "On a button");
        Shot(w, "59-editor-without-it");
    }

    [AvaloniaFact]
    public void Right_click_on_a_macro_opens_its_menu()
    {
        File.Delete(Paths.Config);
        using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        foreach (string n in new[] { "One", "Two", "Three" }) model.Config.Macros.Add(new() { Id = n, Name = n, Folder = Config.General, Steps = [new() { Kind = StepKind.KeyPress, Key = "KeyQ" }] });
        var one = model.Config.Macros[0];
        one.HotKey = new() { Keys = ["ControlLeft", "KeyJ"] };
        var games = model.Config.AddFolder("Games");
        model.Touch();
        var w = new MainWindow(model);
        w.Show();
        OpenPart(w, "Macro Recorder");
        void Draw() { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }
        bool On(string name) => w.GetVisualDescendants().OfType<CheckBox>().Single(c => c.IsEffectivelyVisible && AutomationProperties.GetName(c) == "Check " + name).IsChecked == true;
        Button Tool(string text) => w.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content as string == text);
        List<MenuItem> Lines() => [.. w.GetVisualDescendants().OfType<MenuItem>().Where(i => i.IsEffectivelyVisible)];
        MenuItem Line(string text) => Lines().Single(i => (i.Header as TextBlock)?.Text == text || i.Header as string == text);
        void Right(string name)
        {
            Draw();
            var at = WithText(w, name).TranslatePoint(new Point(200, 20), w)!.Value;
            w.MouseDown(at, Avalonia.Input.MouseButton.Right);
            w.MouseUp(at, Avalonia.Input.MouseButton.Right);
            Draw();
        }
        void Pick(string text)
        {
            var at = Line(text).TranslatePoint(new Point(20, 12), w)!.Value;
            w.MouseMove(at);
            w.MouseDown(at, Avalonia.Input.MouseButton.Left);
            w.MouseUp(at, Avalonia.Input.MouseButton.Left);
            Draw();
        }
        string[] Names() => [.. model.Config.Macros.Select(m => m.Name)];

        Assert.DoesNotContain(w.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && b.Content as string == "Open");
        Assert.DoesNotContain(w.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && b.Content as string == "Duplicate"); // nothing is chosen
        Right("One");
        Assert.Equal(["Edit", "Rename", "Duplicate", "Shortcut", "Delete", "Move to", "Add to favourites", "Select all", "Export", "Compile macro to exe"], Lines().Select(i => i.Header as string));
        Assert.All(Lines(), i => Assert.True(i.IsEnabled));
        Shot(w, "43-compile-macro");
        Pick("Move to");
        Assert.DoesNotContain(Lines(), i => (i.Header as TextBlock)?.Text == "General"); // it is there already
        Shot(w, "42-macro-menu");
        Pick("Games");
        Assert.Equal((games.Id, Config.General), (one.Folder, model.Config.Macros[1].Folder));
        Assert.Empty(Lines());
        one.Folder = Config.General;
        model.Touch();

        // The name can be written at once.
        Right("One");
        Pick("Rename");
        Assert.IsType<TextBox>(w.FocusManager!.GetFocusedElement());
        w.KeyTextInput("First");
        w.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Assert.Equal("First", one.Name);

        // The copy is its own macro, without the shortcut.
        Right("First");
        Pick("Duplicate");
        var copy = model.Config.Macros[^1];
        Assert.Equal(("First copy", Config.General, null), (copy.Name, copy.Folder, copy.HotKey));
        Assert.NotEqual(one.Id, copy.Id);
        Assert.NotSame(one.Steps[0], copy.Steps[0]);
        Assert.NotNull(one.HotKey);
        Press(Tool("Duplicate")); // the copy is marked
        Assert.Equal(["First", "Two", "Three", "First copy", "First copy copy"], Names());

        Right("Two");
        Pick("Select all");
        Assert.All(Names(), n => Assert.True(On(n)));
        // On a checked macro the menu is for all of them, on another for that one alone.
        Right("Two");
        Assert.Equal((false, false, true, false), (Line("Edit").IsEnabled, Line("Rename").IsEnabled, Line("Delete").IsEnabled, Line("Compile macro to exe").IsEnabled));
        w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        w.GetVisualDescendants().OfType<CheckBox>().Single(c => c.IsEffectivelyVisible && AutomationProperties.GetName(c) == "Check Two").IsChecked = false;
        Right("Two");
        Assert.All(Names(), n => Assert.False(On(n)));
        Pick("Delete");
        Click(w, "Delete macro");
        Assert.Equal(["First", "Three", "First copy", "First copy copy"], Names());

        Right("Three");
        Pick("Edit");
        Assert.Contains(w.GetVisualDescendants().OfType<MacroEditor>(), e => e.IsEffectivelyVisible);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Macro_Recorder_has_folders_records_and_plays()
    {
        File.Delete(Paths.Config);
        ScreenPick.Settle = TimeSpan.FromMilliseconds(1);
        var (input, desk, watcher) = (new FakeInput(), new FakeDesktop(), new FakeWatcher());
        using var model = Model(input, desk, watcher);
        foreach (string n in new[] { "One", "Two", "Three" }) model.Config.Macros.Add(new() { Id = n, Name = n, Steps = [new() { Kind = StepKind.KeyPress, Key = "KeyQ" }] });
        model.Touch();
        var w = new MainWindow(model);
        w.Show();
        OpenPart(w, "Macro Recorder");
        Shot(w, "40-folders");
        Assert.DoesNotContain(w.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && (b.Content as string ?? AutomationProperties.GetName(b)) is "Settings" or "Stop all macros");

        bool On(string name) => w.GetVisualDescendants().OfType<CheckBox>().Single(c => c.IsEffectivelyVisible && AutomationProperties.GetName(c) == "Check " + name).IsChecked == true;
        Point At(string name) => WithText(w, name).TranslatePoint(new Point(-4, 20), w)!.Value;
        void Paint(Point from, Point to, string? shot = null)
        {
            w.MouseDown(from, Avalonia.Input.MouseButton.Left);
            w.MouseMove(from + new Point(9, 0), RawInputModifiers.LeftMouseButton);
            w.MouseMove(to, RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();
            if (shot != null) Shot(w, shot);
            w.MouseUp(to, Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        Paint(At("Three") + new Point(60, 200), At("Two") + new Point(20, 0));
        Assert.Equal((false, true, true), (On("One"), On("Two"), On("Three")));
        Paint(At("One"), At("Two") + new Point(100, 0), "57-paint-macros");
        Assert.Equal((true, true, false), (On("One"), On("Two"), On("Three")));
        Assert.Null(Asked<StepDialog>(w));
        Shot(w, "41-checked");
        Click(w, "Delete");
        Click(w, "Delete macros");
        Assert.Equal(["Three"], model.Config.Macros.Select(m => m.Name));

        Click(w, "Create");
        var macro = model.Config.Macros[^1];
        Assert.Equal(Config.General, macro.Folder);
        Press(WithText(w, "RECORD"));
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Recorder.State == RecorderState.Recording; }, "recording");
        Assert.Equal(WindowState.Minimized, w.WindowState);
        watcher.Key("KeyH", true, 100);
        watcher.Key("KeyH", false, 160);
        watcher.Button(MouseButton.Right, true, 50, 60, 400);
        watcher.Button(MouseButton.Right, false, 50, 60, 450);
        model.OnHotKey(HotKeys.Use.Record);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(WindowState.Normal, w.WindowState);
        Assert.Equal([StepKind.KeyDown, StepKind.Wait, StepKind.KeyUp, StepKind.Wait, StepKind.Click], macro.Steps.Select(s => s.Kind));
        Assert.Equal(0, watcher.Count);

        w.GetVisualDescendants().OfType<ListBox>().Single().SelectAll();
        AddStep(w, "IF and ELSE", "IF pixel has a color", d =>
        {
            Shot(d, "43-if-pixel");
            Click(d, "IF False");
            Assert.Equal((true, true), (d.Step.Not, MacroText.Describe(d.Step).Contains("is not")));
            Shot(d, "43-if-false");
            Click(d, "IF True");
            Assert.Null(d.Step.Not);
        });
        foreach (var c in StepCatalog.Groups.Single(g => g.Name == "IF and ELSE").Choices.Select(c => c.Make()).Where(s => s.IsCondition))
        {
            c.Not = true; // as saved by "The other way round" of earlier versions
            var d = new StepDialog(model, c, "IF");
            d.Show();
            Dispatcher.UIThread.RunJobs();
            var buttons = d.GetVisualDescendants().OfType<Button>().Where(b => b.Content is "IF True" or "IF False").ToArray();
            Assert.Equal([false, true], buttons.Select(b => b.Classes.Contains("accent")));
            d.Close();
        }
        AddStep(w, "Keyboard and text", "Type date or time", d => Shot(d, "44-date"));
        Assert.Equal([StepKind.IfPixel, StepKind.TypeDate, StepKind.EndIf], macro.Steps.TakeLast(3).Select(s => s.Kind)); // inside the IF
        AddStep(w, "Screen", "Find an image", d => { d.Step.Image = desk.Look(new(0, 0, 30, 20)).ToText(); Shot(d, "45-image"); });
        string shots = Directory.CreateTempSubdirectory().FullName;
        AddStep(w, "Screen", "Take a screenshot", d =>
        {
            Assert.Equal("Take a screenshot of the whole screen as PNG", MacroText.Describe(d.Step));
            Shot(d, "150-screenshot");
            d.Step.To = shots;
            Click(d, "JPG");
            Assert.Equal(ShotFormat.Jpg, d.Step.SaveAs);
            d.Step.Area = SearchArea.Region;
            d.Step.Region = [10, 10, 40, 30];
            Click(d, "WebP");
            Shot(d, "151-screenshot-area");
        });
        AddStep(w, "Repeat", "REPEAT");
        AddStep(w, "Screen", "Find a text (OCR)", d =>
        {
            var list = d.GetVisualDescendants().OfType<TextList>().Single();
            void Now(params string[] texts)
            {
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(texts, d.Step.Texts!);
            }
            void Write(string text, PhysicalKey? end)
            {
                Dispatcher.UIThread.RunJobs();
                var box = list.GetVisualDescendants().OfType<TextBox>().Single();
                Assert.True(box.IsFocused);
                box.Text = text;
                Dispatcher.UIThread.RunJobs();
                if (end is { } key) d.KeyPressQwerty(key, RawInputModifiers.None);
            }
            Point Row(int i) => ((Control)list.GetVisualDescendants().OfType<ScrollViewer>().First().Content!).TranslatePoint(new(100, 32 * i + 16), d)!.Value;
            void Drag(int from, int to)
            {
                d.MouseDown(Row(from), Avalonia.Input.MouseButton.Left);
                d.MouseMove(Row(to), RawInputModifiers.LeftMouseButton);
                d.MouseUp(Row(to), Avalonia.Input.MouseButton.Left);
            }
            foreach (string text in new[] { "up", " fish ", "stop" })
            {
                Click(d, "Add");
                Write(text, PhysicalKey.Enter);
            }
            Now("up", "fish", "stop");
            // An empty one goes away, and Escape takes a change back without closing the window.
            Click(d, "Add");
            Write("", PhysicalKey.Enter);
            Click(d, "Edit");
            Write("wrong", PhysicalKey.Escape);
            Now("up", "fish", "stop");
            Click(d, "↑");
            Now("up", "stop", "fish");
            Drag(0, 2);
            Now("stop", "fish", "up");
            Drag(2, 0);
            Now("up", "stop", "fish");
            Click(d, "↓");
            Now("stop", "up", "fish");
            Click(d, "Delete");
            Now("stop", "fish");
            d.MouseDown(Row(1), Avalonia.Input.MouseButton.Left);
            d.MouseUp(Row(1), Avalonia.Input.MouseButton.Left);
            Click(d, "Edit");
            // What is being written counts already.
            Write("big fish", null);
            Now("stop", "big fish");
            Click(d, "Add");
            Write("up", PhysicalKey.Enter);
            Now("stop", "big fish", "up");
            Shot(d, "45-text");
        });
        AddStep(w, "Macro", "Go to label", d =>
        {
            Assert.Equal("", d.Step.Label);
            Assert.Contains(d.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.StartsWith("This macro has no labels yet") == true);
        });
        AddStep(w, "Macro", "Label", d => { Assert.Equal("Label 1", d.Step.Label); Shot(d, "47-label"); });
        AddStep(w, "Macro", "Label", d => d.Step.Label = "Not found");
        AddStep(w, "Macro", "Go to label", d => { Assert.Equal("Label 1", d.Step.Label); Shot(d, "48-go-to-label"); });
        AddStep(w, "Wait", "Wait for a window", d =>
        {
            // What happens when the time runs out shows only when there is a limit.
            d.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Time limit").IsChecked = true;
            var then = d.GetVisualDescendants().OfType<ComboBox>().Last();
            then.SelectedItem = "go to label";
            Dispatcher.UIThread.RunJobs();
            var labels = d.GetVisualDescendants().OfType<ComboBox>().Last();
            Assert.Equal(["Label 1", "Not found"], labels.Items.Cast<string>());
            labels.SelectedItem = "Not found";
            Assert.Equal((null, "Not found"), (d.Step.GoOn, d.Step.Label));
            Shot(d, "49-time-runs-out");
            then.SelectedItem = "go on with the next step";
            Assert.Equal((true, null), (d.Step.GoOn, d.Step.Label));
            then.SelectedItem = "go to label";
            Dispatcher.UIThread.RunJobs();
            d.GetVisualDescendants().OfType<ComboBox>().Last().SelectedItem = "Not found";
        });
        Shot(w, "50-labels");
        AddStep(w, "Repeat", "REPEAT IF", d =>
        {
            ComboBox Menu() => d.GetVisualDescendants().OfType<ComboBox>().First();
            void Choose(string name) { Menu().SelectedItem = name; Dispatcher.UIThread.RunJobs(); }
            Assert.Equal((StepKind.IfWindow, 2), (d.Step.If!.Kind, d.Step.Count));
            foreach (var c in StepCatalog.Conditions)
            {
                Choose(c.Name);
                Assert.Equal((c.Make().Kind, c.Name), (d.Step.If!.Kind, Menu().SelectedItem));
                Assert.Single(d.GetVisualDescendants().OfType<Button>(), b => b.Content is "IF False");
            }
            Choose("IF window is open or active");
            Click(d, "Active, in front");
            Assert.Equal((StepKind.IfWindowActive, "IF window is open or active"), (d.Step.If!.Kind, Menu().SelectedItem));
            Shot(d, "51-repeat-if-window");
            Choose("IF pixel has a color");
            d.Step.If!.X = 77;
            Shot(d, "52-repeat-if-pixel");
            Choose("IF file or folder exists");
            Choose("IF pixel has a color");
            Assert.Equal(77, d.Step.If!.X); // the settings are still there
            Click(d, "IF False");
            Assert.Equal((null, true), (d.Step.Not, d.Step.If!.Not));
            Click(d, "Only the first time");
            Assert.Equal((true, true), (d.Step.IfOnce, d.Step.If!.Not));
            Shot(d, "52-repeat-if-first-time");
            Click(d, "On every repeat");
            Assert.Null(d.Step.IfOnce);
            d.Step.Count = 10;
        });
        Assert.Contains(macro.Steps.Index(), s => s.Item is { Kind: StepKind.Repeat, If.Kind: StepKind.IfPixel } && macro.Steps[s.Index + 1].Kind == StepKind.EndRepeat);
        Shot(w, "53-repeat-if");
        AddStep(w, "Repeat", "REPEAT UNTIL", d =>
        {
            d.GetVisualDescendants().OfType<ComboBox>().First().SelectedItem = "IF image is found";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((true, StepKind.IfImage, 0), (d.Step.Until, d.Step.If!.Kind, d.Step.Count));
            d.GetVisualDescendants().OfType<ComboBox>().First().SelectedItem = "IF window is open or active";
            Dispatcher.UIThread.RunJobs();
            d.Step.If!.Target = "notepad.exe";
            Shot(d, "200-repeat-until");
        });
        AddStep(w, "Repeat", "REPEAT for each line", d =>
        {
            Assert.Equal((true, "", "line"), (d.Step.Each, d.Step.Target, d.Step.Variable));
            Click(d, "Write them here");
            Assert.Equal((null, ""), (d.Step.Target, d.Step.Text));
            Click(d, "From a text file");
            d.GetVisualDescendants().OfType<TextBox>().First().Text = @"C:\Lists\names.txt";
            Shot(d, "201-each-line");
        });
        Assert.Contains(macro.Steps.Index(), s => s.Item is { Each: true, Variable: "line", Target: @"C:\Lists\names.txt" } && macro.Steps[s.Index + 1].Kind == StepKind.EndRepeat);
        AddStep(w, "Screen", "Wait for an image", d =>
        {
            Assert.Null(d.Step.SpotVariable);
            d.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Save variable").IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(d.Step.SpotVariable);
            d.GetVisualDescendants().OfType<ComboBox>().First().SelectedItem = "The image is gone";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((true, null), (d.Step.Not, d.Step.SpotVariable));
            d.GetVisualDescendants().OfType<ComboBox>().First().SelectedItem = "The image appears";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((null, null), (d.Step.Not, d.Step.SpotVariable));
            Shot(d, "202-wait-image");
        });
        Shot(w, "203-new-repeats");
        AddStep(w, "Mouse", "Move mouse", d => Shot(d, "46-move"));
        AddStep(w, "Mouse", "Mouse click", d =>
        {
            var twice = d.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content is string t && t.StartsWith("Double click"));
            twice.IsChecked = true;
            Assert.Equal(2, d.Step.Count);
            Assert.StartsWith("Double click the left", MacroText.Describe(d.Step));
            Shot(d, "55-double-click");
            Click(d, "Hold");
            Click(d, "Right");
            Assert.Null(d.Step.Count);
            Assert.Equal((StepKind.MouseDown, 500, MouseButton.Right), (d.Step.Kind, d.Step.Ms, d.Step.Button));
            Shot(d, "53-mouse-click");
            Click(d, "Release up");
            Assert.Equal((StepKind.MouseUp, null, MouseButton.Right), (d.Step.Kind, d.Step.Ms, d.Step.Button));
        });
        AddStep(w, "Programs and files", "Copy, move or delete a file", d =>
        {
            Click(d, "Delete");
            Assert.Equal((StepKind.DeleteFile, null), (d.Step.Kind, d.Step.To));
            Click(d, "Move");
            Assert.Equal((StepKind.MoveFile, "", true), (d.Step.Kind, d.Step.To, d.Step.Finish));
        });
        var mouseMenu = w.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b) == "Mouse");
        mouseMenu.Flyout!.ShowAt(mouseMenu);
        Shot(w, "54-mouse-menu");
        mouseMenu.Flyout.Hide();
        AddStep(w, "Programs and files", "Move or resize a window", d =>
        {
            Assert.Equal("Move the window in front to 0, 0 and resize it to 1280 x 720", MacroText.Describe(d.Step));
            d.Step.Target = "notepad";
            Click(d, "Capture");
            Assert.Equal((0, 1280), (d.Step.X, d.Step.Width));
            desk.Open.Add("notepad");
            model.OnHotKey(HotKeys.Use.Capture);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((100, 50, 200, 200), (d.Step.X, d.Step.Y, d.Step.Width, d.Step.Height));
            Shot(d, "64-place-window");
            d.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Change its size").IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            Click(d, "Test");
            Assert.Equal("place notepad 100,50 x", desk.Done[^1]);
            Assert.StartsWith("Move the window", MacroText.Describe(d.Step));
        });
        AddStep(w, "Screen", "Find a pixel color", d => Shot(d, "47-pixel"));
        AddStep(w, "Screen", "Wait for pixel color", d =>
        {
            Shot(d, "47-wait-pixel");
            Assert.Equal("Wait until the pixel at 0, 0 is #FF0000", MacroText.Describe(d.Step));
            Assert.Equal("without a time limit", MacroText.Details(d.Step));
        });
        AddStep(w, "Keyboard and text", "Press key", d => Shot(d, "48-key"));
        AddStep(w, "Programs and files", "Open a file or program", d => Shot(d, "49-open"));
        // Without settings to choose, the step goes to the macro at once.
        AddStep(w, "Computer", "Log out");
        Assert.Contains(macro.Steps, s => s is { Kind: StepKind.Power, Power: PowerAction.LogOut });
        AddStep(w, "Computer", "Print a file", d => d.Step.Printer = "HP LaserJet");
        Assert.Contains(macro.Steps, s => s is { Kind: StepKind.Print, Printer: "HP LaserJet" });
        var computer = w.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Computer");
        computer.Flyout!.ShowAt(computer);
        Shot(w, "191-computer-menu");
        computer.Flyout.Hide();
        Shot(w, "42-editor");

        var open = new StepDialog(model, new() { Kind = StepKind.Screenshot, Area = SearchArea.Screen }, "Take a screenshot");
        open.Show();
        Shot(open, "62-screenshot-save");
        Assert.DoesNotContain(open.GetVisualDescendants().OfType<CheckBox>(), c => c.Content as string == "Open as minimized");
        Click(open, "Save file and open ImageMacro");
        Dispatcher.UIThread.RunJobs();
        open.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Open as minimized").IsChecked = true;
        Shot(open, "63-screenshot-both");
        Click(open, "Open ImageMacro");
        Dispatcher.UIThread.RunJobs();
        Shot(open, "64-screenshot-open");
        Assert.Equal((ShotAfter.Open, true), (open.Step.Shot, open.Step.OpensMinimized));
        Assert.DoesNotContain(open.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "File name");
        Click(open, "New window");
        Assert.Equal("opens ImageMacro in a new window minimized", MacroText.Details(open.Step));
        Click(open, "Tab");
        Assert.Equal(("Take a screenshot of the whole screen", "opens ImageMacro minimized"), (MacroText.Describe(open.Step), MacroText.Details(open.Step)));
        open.Close();
        var shoot = new StepDialog(model, macro.Steps.Single(s => s.Kind == StepKind.Screenshot), "Take a screenshot");
        shoot.Show();
        Dispatcher.UIThread.RunJobs();
        Click(shoot, "Test");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return shoot.GetVisualDescendants().OfType<TextBlock>().Any(b => b.Text?.StartsWith("Saved ") == true); }, "a screenshot");
        Assert.EndsWith(".webp", Assert.Single(Directory.GetFiles(shots, "Screenshot_*")));
        shoot.Close();

        // Every kind of step has a settings window that opens.
        foreach (var c in StepCatalog.Groups.SelectMany(g => g.Choices)) if (c.HasSettings) { var d = new StepDialog(model, c.Make(), c.Name); d.Show(); Dispatcher.UIThread.RunJobs(); d.Close(); }

        macro.Steps = [new() { Kind = StepKind.KeyPress, Key = "KeyZ" }];
        model.Touch();
        model.OnHotKey(HotKeys.Use.Play);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return input.Log.Contains("-KeyZ") && model.Recorder.State == RecorderState.Idle; }, "playing");

        Press(Named(w, "Settings"));
        var settings = Asked<RecorderSettingsWindow>(w)!;
        Shot(settings, "50-playback");
        var block = settings.GetVisualDescendants().OfType<CheckBox>().First(c => c.Content as string == "Block the keyboard while playing");
        Press(block);
        Assert.False(model.Config.Recorder.BlockKeyboard);
        BlockWindow AskBlock()
        {
            block.IsChecked = true;
            block.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            return Asked<BlockWindow>(settings)!;
        }
        void PressIn(Avalonia.Controls.Window d, Avalonia.Input.PhysicalKey key)
        {
            Click(d, "Set by pressing keys");
            d.KeyPressQwerty(key, Avalonia.Input.RawInputModifiers.None);
            d.KeyReleaseQwerty(key, Avalonia.Input.RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }
        Button In(Avalonia.Controls.Window d, string text) => d.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == text);
        async Task Tested(Avalonia.Controls.Window d)
        {
            Click(d, "Test the shortcut");
            Assert.False(In(d, "Block the keyboard").IsEnabled);
            model.OnHotKey(HotKeys.Use.Play);
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return In(d, "Block the keyboard").IsEnabled; }, "tested shortcut");
        }

        // Cancel changes nothing, not even the shortcut that was chosen and tested.
        var ask = AskBlock();
        Assert.False(In(ask, "Block the keyboard").IsEnabled);
        Shot(ask, "53-block-keyboard");
        PressIn(ask, Avalonia.Input.PhysicalKey.F4);
        await Tested(ask);
        Click(ask, "Cancel");
        Dispatcher.UIThread.RunJobs();
        Assert.False(model.Config.Recorder.BlockKeyboard || block.IsChecked == true);
        Assert.Equal(["F10"], model.Config.Recorder.PlayKeys);

        // A shortcut that is missing or in use can't be tested, and a new one needs a new test, also when a test is going on.
        ask = AskBlock();
        Click(ask, "Clear");
        Assert.False(In(ask, "Test the shortcut").IsEnabled);
        PressIn(ask, Avalonia.Input.PhysicalKey.F7);
        Click(ask.OwnedWindows.OfType<ShortcutClashWindow>().Single(), "Cancel");
        Assert.False(In(ask, "Test the shortcut").IsEnabled);
        PressIn(ask, Avalonia.Input.PhysicalKey.F4);
        await Tested(ask);
        PressIn(ask, Avalonia.Input.PhysicalKey.F5);
        Assert.False(In(ask, "Block the keyboard").IsEnabled);
        Click(ask, "Test the shortcut");
        PressIn(ask, Avalonia.Input.PhysicalKey.F6);
        Assert.True(In(ask, "Test the shortcut").IsEnabled);
        Assert.False(In(ask, "Block the keyboard").IsEnabled);
        await Tested(ask);
        Shot(ask, "54-block-tested");
        Click(ask, "Block the keyboard");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Config.Recorder.BlockKeyboard; }, "blocking");
        Assert.True(block.IsChecked);
        Assert.Equal(["F6"], model.Config.Recorder.PlayKeys);
        var tabs = settings.GetVisualDescendants().OfType<TabControl>().Single();
        tabs.SelectedIndex = 1;
        Shot(settings, "51-record");
        tabs.SelectedIndex = 2;
        Shot(settings, "52-shortcuts");
        Assert.Contains(settings.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "F6");
        Click(settings, "Close");
        File.Delete(Paths.Config);
        Click(w, "Save");
        Assert.Contains(macro.Id, File.ReadAllText(Paths.Config));
        Assert.Contains(w.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && b.Content as string == "Saved ✓");
        Shot(w, "63-save");
        Click(w, "← Back");

        // A new macro without steps goes away with Back, unless it was saved.
        int before = model.Config.Macros.Count;
        Click(w, "Create");
        Click(w, "← Back");
        Assert.Equal(before, model.Config.Macros.Count);
        Click(w, "Create");
        Click(w, "Save");
        Click(w, "← Back");
        Assert.Equal(before + 1, model.Config.Macros.Count);
        w.Close();
        File.Delete(Paths.Config);
    }

    [AvaloniaFact]
    public void Blocks_and_recorded_movements_open_and_close()
    {
        File.Delete(Paths.Config);
        using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        static MacroStep Key(string k) => new() { Kind = StepKind.KeyPress, Key = k };
        static MacroStep Only(StepKind kind) => new() { Kind = kind };
        MacroStep check = new() { Kind = StepKind.IfFile, Target = "a.txt" }, path = new() { Kind = StepKind.MousePath, Trail = "500,300,0 5,2,15 8,3,16 9,-4,15" }, repeat = new() { Kind = StepKind.Repeat, Count = 3 };
        MacroStep[] all = [Key("KeyA"), check, Key("KeyB"), repeat, path, Only(StepKind.EndRepeat), Only(StepKind.Else), Key("KeyC"), Only(StepKind.EndIf), Key("KeyD")];
        var macro = new Macro { Id = "m", Name = "Blocks", Steps = [.. all] };
        model.Config.Macros.Add(macro);
        model.Touch();
        var editor = new MacroEditor(model, macro);
        var w = new Window { Width = 1100, Height = 760, Content = editor };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        var list = w.GetVisualDescendants().OfType<ListBox>().Single();
        Button? Arrow(string name) => w.GetVisualDescendants().OfType<Button>().SingleOrDefault(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == name);
        void Hit(string name)
        {
            w.UpdateLayout();
            var b = Arrow(name)!;
            var at = b.TranslatePoint(new(b.Bounds.Width / 2, b.Bounds.Height / 2), w)!.Value;
            w.MouseDown(at, Avalonia.Input.MouseButton.Left);
            w.MouseUp(at, Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
        }
        Point Row(int i, double part = 0.5)
        {
            var row = list.ContainerFromIndex(i)!;
            return row.TranslatePoint(new(400, row.Bounds.Height * part), w)!.Value;
        }
        void Pick(int i)
        {
            w.MouseDown(Row(i), Avalonia.Input.MouseButton.Left);
            w.MouseUp(Row(i), Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        void Drag(int from, Point to)
        {
            Pick(from);
            w.MouseDown(Row(from), Avalonia.Input.MouseButton.Left);
            w.MouseMove(to, RawInputModifiers.LeftMouseButton);
            w.MouseUp(to, Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
        }
        bool Says(string text) => w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text?.Contains(text) == true);

        // Blocks are open and movements closed until the person says otherwise.
        Assert.Equal(10, list.ItemCount);
        Assert.Null(Arrow("Collapse step 1"));
        Shot(w, "160-fold-open");
        Hit("Expand step 5");
        Assert.Equal(14, list.ItemCount);
        Assert.True(Says("Move the mouse to 500, 300") && Says("Move the mouse to 522, 301") && Says("after 16 ms"));
        Shot(w, "161-fold-movements");

        // A movement's points are not steps: they can't be selected, and nothing lands between them.
        Pick(6);
        Assert.Empty(list.Selection.SelectedIndexes);
        Drag(0, Row(6));
        Assert.Equal([check, all[2], repeat, path, all[0], all[5]], macro.Steps.Take(6));
        editor.OnKey(new() { Key = Avalonia.Input.Key.Z, KeyModifiers = KeyModifiers.Control }, true);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(all, macro.Steps);
        Hit("Collapse step 5");
        Assert.Equal(10, list.ItemCount);

        // Closing lets go of what was selected inside, so that Delete does not take the whole block.
        Pick(2);
        Hit("Collapse step 4");
        Assert.Equal([2], list.Selection.SelectedIndexes);
        Hit("Collapse step 2");
        Assert.Empty(list.Selection.SelectedIndexes);
        Assert.Equal(3, list.ItemCount);
        Assert.True(Says("7 steps hidden"));
        Shot(w, "162-fold-closed");

        // It stays closed when saved, and it moves, is copied and is deleted as a whole.
        Assert.Equal([true, true], Config.Parse(model.Config.ToJson()).Macros.Single(m => m.Id == "m").Steps.Where(s => s.Folded != null).Select(s => s.Folded!.Value));
        Drag(1, Row(0, 0.1));
        Assert.Equal([.. all[1..9], all[0], all[9]], macro.Steps);
        Assert.Equal([0], list.Selection.SelectedIndexes);
        void Ctrl(Key key, KeyModifiers with = KeyModifiers.Control) { editor.OnKey(new() { Key = key, KeyModifiers = with }, true); Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }
        Ctrl(Avalonia.Input.Key.C);
        Ctrl(Avalonia.Input.Key.V);
        Assert.Equal((18, 4), (macro.Steps.Count, list.ItemCount));
        Assert.Equal(StepKind.IfFile, macro.Steps[8].Kind);
        Ctrl(Avalonia.Input.Key.Delete, KeyModifiers.None);
        Assert.Equal([.. all[1..9], all[0], all[9]], macro.Steps);

        // Without its end a block can't be closed, so nothing is hidden by mistake.
        Hit("Expand step 1");
        macro.Steps = [check, all[2]];
        model.Touch();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, list.ItemCount);
        Assert.Null(Arrow("Collapse step 1"));
        w.Close();
        File.Delete(Paths.Config);
    }

    [AvaloniaFact]
    public async Task A_macro_gets_its_own_shortcut()
    {
        File.Delete(Paths.Config);
        var down = HotKeys.ModifiersDown;
        try
        {
            var input = new FakeInput();
            using var model = Model(input, new FakeDesktop(), new FakeWatcher());
            Macro one = new() { Id = "one", Name = "One", Steps = [new() { Kind = StepKind.KeyPress, Key = "KeyQ" }] }, two = new() { Id = "two", Name = "Two", Steps = [new() { Kind = StepKind.Url, Target = "example.com" }] };
            model.Config.Macros.AddRange([one, two]);
            model.Touch();
            var w = new MainWindow(model);
            w.Show();
            OpenPart(w, "Macro Recorder");
            Button Of(string name) => w.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Shortcut for " + name);
            void Hit(Window d, PhysicalKey key, RawInputModifiers with = RawInputModifiers.None)
            {
                Click(d, "Set by pressing keys");
                if (with != default) d.KeyPressQwerty(PhysicalKey.ControlLeft, RawInputModifiers.None);
                d.KeyPressQwerty(key, with);
                d.KeyReleaseQwerty(key, with);
                if (with != default) d.KeyReleaseQwerty(PhysicalKey.ControlLeft, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }
            bool Ok(Window d) => d.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "OK").IsEnabled;
            bool Says(Window d, string text) => d.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains(text) == true);

            // None by default.
            Assert.Null(one.HotKey);
            Assert.DoesNotContain("HotKey", model.Config.ToJson());

            Press(WithText(w, "One"));
            Click(w, "Shortcut");
            var d = Asked<MacroShortcutWindow>(w)!;
            Hit(d, PhysicalKey.F9);
            var clash = d.OwnedWindows.OfType<ShortcutClashWindow>().Single();
            Assert.True(Says(clash, "F9 is already used for: Record / Stop in the Macro Recorder"));
            Click(clash, "Cancel");
            Assert.True(Says(d, "No keys"));
            Hit(d, PhysicalKey.M);
            Assert.True(Ok(d) && Says(d, "can't be used for typing"));
            Hit(d, PhysicalKey.M, RawInputModifiers.Control);
            Assert.False(Says(d, "can't be used for typing"));
            Shot(d, "62-macro-shortcut");
            Click(d, "OK");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["ControlLeft", "KeyM"], Config.Parse(model.Config.ToJson()).Macros.Single(m => m.Id == "one").HotKey!.Keys);
            Assert.Equal(MacroText.Keys(["ControlLeft", "KeyM"]), Of("One").GetVisualDescendants().OfType<TextBlock>().Single().Text);
            Shot(w, "61-macro-shortcuts");

            // The same keys can't be for two macros, and Cancel changes nothing.
            Press(WithText(w, "Two"));
            Click(w, "Shortcut");
            d = Asked<MacroShortcutWindow>(w)!;
            Hit(d, PhysicalKey.M, RawInputModifiers.Control);
            clash = d.OwnedWindows.OfType<ShortcutClashWindow>().Single();
            Assert.True(Says(clash, "the macro \"One\""));
            Click(clash, "Unbind");
            Click(d, "Cancel");
            Dispatcher.UIThread.RunJobs();
            Assert.Null(two.HotKey);
            Assert.NotNull(one.HotKey);

            // It plays when Ctrl is up again, so that Q stays Q.
            bool held = true;
            HotKeys.ModifiersDown = () => held;
            model.OnMacroKey("one");
            await Task.Delay(60);
            Assert.Empty(input.Log);
            held = false;
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return input.Log.Contains("-KeyQ"); }, "the macro");

            // Start and stop with the same keys.
            one.HotKey = new() { Keys = ["F6"], Repeats = true, RepeatDelayMs = 10 };
            model.Touch();
            await Task.Delay(50);
            input.Log.Clear();
            model.OnMacroKey("one");
            await Wait.Until(() => input.Log.Count(x => x == "-KeyQ") > 2, "repeating");
            model.OnMacroKey("one");
            await Task.Delay(150);
            int count = input.Log.Count;
            await Task.Delay(150);
            Assert.Equal(count, input.Log.Count);

            Press(Of("One"));
            d = Asked<MacroShortcutWindow>(w)!;
            // Not while a window asks for keys.
            model.OnMacroKey("one");
            Click(d, "Clear");
            Click(d, "OK");
            Dispatcher.UIThread.RunJobs();
            Assert.Null(one.HotKey);
            Assert.Equal(count, input.Log.Count);
            w.Close();
        }
        finally { HotKeys.ModifiersDown = down; File.Delete(Paths.Config); }
    }

    [AvaloniaFact]
    public async Task Stop_stays_while_the_macros_sound_plays()
    {
        File.Delete(Paths.Config);
        try
        {
            var sounds = new FakeSounds { Long = true };
            using var model = new AppModel(new FakeKeyboard(), new FakeInput(), sounds: sounds, desktop: new FakeDesktop(), watcher: new FakeWatcher());
            PlayingBar.Wait = 500;
            PlayingBar? bar = null;
            int bars = 0;
            PlayingBar.Watch(model, b => { bar = b; bars++; b.Closed += (_, _) => bar = null; });
            var macro = new Macro { Id = "horn", Name = "Horn", Steps = [new() { Kind = StepKind.Sound, Target = "horn.wav", Volume = 50 }] };
            model.Config.Macros.Add(macro);
            var w = new Window { Width = 1100, Height = 700 };
            var editor = new MacroEditor(model, macro);
            w.Content = editor;
            w.Show();
            Dispatcher.UIThread.RunJobs();
            MacroEditor.DoubleClick = 0;
            var play = WithText(w, "PLAY");
            var stop = WithText(w, "STOP");
            bool Says(string text) => ((BigButton)play).Text == text;
            async Task Until(Func<bool> what, string text) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return what(); }, text);
            int Stopped() => sounds.Log.Count(l => l == "one stopped");

            // The macro itself ends at once. Its sound goes on, and Stop ends it.
            Press(play);
            await Until(() => sounds.Log.Contains("horn.wav 50") && model.Recorder.State == RecorderState.Idle, "the macro to end");
            Assert.True(Says("PAUSE"));
            Assert.Equal(["Horn"], model.RunningMacros);
            await Until(() => bar != null, "the bar");
            Assert.Contains(bar!.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Sound");
            Press(play);
            await Until(() => Says("RESUME") && sounds.Log.Contains("paused"), "a pause of the sound");
            Press(play);
            await Until(() => Says("PAUSE") && sounds.Log.Contains("goes on"), "the sound to go on");
            Press(stop);
            await Until(() => Says("PLAY") && bar == null, "Play");
            Assert.False(stop.IsEnabled);
            Assert.Equal(1, Stopped());

            // From the shortcut of Play.
            model.Recorder.OnHotKey(HotKeys.Use.Play);
            await Until(() => Says("PAUSE") && model.Recorder.State == RecorderState.Idle, "Stop");
            model.Recorder.OnHotKey(HotKeys.Use.Play);
            await Until(() => Says("PLAY"), "Play");
            Assert.Equal(2, Stopped());

            // From the bar.
            Press(play);
            await Until(() => bar != null, "the bar");
            Press(Named(bar!, "Stop Macro recorder: Horn"));
            await Until(() => Says("PLAY") && bar == null, "Play");
            Assert.Equal(3, Stopped());

            // The sound ends by itself, before the bar has come up.
            int before = bars;
            PlayingBar.Wait = 600_000;
            Press(play);
            await Until(() => Says("PAUSE") && model.Recorder.State == RecorderState.Idle, "Stop");
            sounds.End();
            await Until(() => Says("PLAY"), "Play");
            Assert.Equal((3, before), (Stopped(), bars));
            Assert.Empty(model.RunningMacros);
            w.Close();
        }
        finally { (MacroEditor.DoubleClick, PlayingBar.Wait) = (300, PlayingBar.UsualWait); File.Delete(Paths.Config); }
    }

    [AvaloniaFact]
    public async Task Short_macros_do_not_bring_up_the_bar()
    {
        File.Delete(Paths.Config);
        try
        {
            using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
            int bars = 0;
            PlayingBar.Watch(model, _ => bars++);
            model.Config.Macros.Add(new() { Id = "short", Name = "Short", HotKey = new() { Keys = ["F6"] }, Steps = [new() { Kind = StepKind.Wait, Ms = 1000 }] });
            model.Config.Macros.Add(new() { Id = "long", Name = "Long", HotKey = new() { Keys = ["F7"] }, Steps = [new() { Kind = StepKind.Wait, Ms = 60_000 }] });
            async Task Until(Func<bool> what, string text) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return what(); }, text);

            // One after another, longer in all than the bar waits.
            for (int i = 0; i < 4; i++)
            {
                model.OnMacroKey("short");
                Assert.NotEmpty(model.Running);
                await Until(() => model.Running.Count == 0, "the short macro to end");
            }
            Assert.Equal(0, bars);

            model.OnMacroKey("long");
            await Until(() => bars == 1, "the bar");
        }
        finally { File.Delete(Paths.Config); }
    }

    [AvaloniaFact]
    public async Task A_bar_at_the_top_counts_the_rounds_and_stops_the_macro()
    {
        File.Delete(Paths.Config);
        try
        {
            using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
            PlayingBar.Wait = 0;
            PlayingBar? bar = null;
            PlayingBar.Watch(model, b => { bar = b; b.Closed += (_, _) => bar = null; });
            List<MacroStep> steps = [new() { Kind = StepKind.KeyPress, Key = "KeyQ" }, new() { Kind = StepKind.Wait, Ms = 150 }];
            model.Config.Macros.Add(new() { Id = "a", Name = "Collect wood", Repeat = RepeatMode.Toggle, HotKey = new() { Keys = ["F6"], Repeats = true }, Steps = steps });
            model.Config.Macros.Add(new() { Id = "b", Name = "Horn", HotKey = new() { Keys = ["F7"] }, Steps = [new() { Kind = StepKind.Wait, Ms = 60_000 }] });
            bool Has(string text) => bar != null && bar.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsVisible && t.Text == text);
            async Task Until(Func<bool> what, string text) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return what(); }, text);

            model.OnMacroKey("a");
            await Until(() => Has("Round 3"), "the third round");
            Assert.False(bar!.ShowActivated);
            model.OnMacroKey("b");
            await Until(() => Has("Shortcut F7: Horn"), "the other macro");
            bar!.UpdateLayout();
            Shot(bar!, "61-playing-bar");
            Press(Named(bar!, "Stop Shortcut F7: Horn"));
            await Until(() => !Has("Shortcut F7: Horn"), "the other macro to end");
            Assert.True(Has("Shortcut F6: Collect wood"));
            Press(Named(bar!, "Stop Shortcut F6: Collect wood"));
            await Until(() => bar == null, "the bar to go");
            Assert.Empty(model.Running);

            // Play in the recorder, with a number of rounds.
            model.Recorder.Settings.Repeat = 3;
            model.Recorder.StartPlaying(new() { Id = "c", Name = "Three times", Steps = steps });
            await Until(() => Has("Round 2/3"), "the second round");
            Assert.True(Has("Macro recorder: Three times"));
            Assert.True(Has("Stop (F10)"));
            Shot(bar!, "62-playing-bar-rounds");
            await Until(() => bar == null, "the end");
        }
        finally { PlayingBar.Wait = PlayingBar.UsualWait; File.Delete(Paths.Config); }
    }

    [AvaloniaFact]
    public async Task The_bar_and_the_log_tell_what_started_a_macro()
    {
        File.Delete(Paths.Config);
        try
        {
            using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
            var p = model.Config.Profiles[0];
            p.Voice.Words.Add(new() { Id = "w", Text = "up" });
            p.Sound.Clips.Add(new() { Id = "s", Name = "fish1" });
            RunningMacro Of(string slot, string name, params MacroStep[] steps) => new(name, name, 0, 0, false, 0, [], slot, steps);
            string Told(string device, string button, string name, params MacroStep[] steps) => model.RunTitle(Of(MacroPlayer.Slot(device, button), name, steps));
            Assert.Equal("SoundMacro Sound fish1: fish", Told(DeviceIds.Sound, "s", "fish"));
            Assert.Equal("VoiceMacro Word up: Bruh", Told(DeviceIds.Voice, "w", "Bruh"));
            Assert.Equal("DeviceMacro M705 thumb button: A", Told(DeviceIds.Marathon, Marathon.Thumb, "", new MacroStep { Kind = StepKind.KeyDown, Key = "KeyA" }));
            Assert.Equal("DeviceMacro M705 thumb button: Left click", Told(DeviceIds.Marathon, Marathon.Thumb, "", new MacroStep { Kind = StepKind.MouseDown, Button = DeviceMacro.Core.MouseButton.Left }));
            Assert.Equal("DeviceMacro K95 G2: Horn", Told(DeviceIds.K95, "G2", "Horn"));
            Assert.Equal("DeviceMacro G27 clutch: Copy", Told(DeviceIds.G27, "Clutch", "", new MacroStep { Kind = StepKind.Shortcut, Shortcut = ["ControlLeft", "KeyC"] }));
            // Whatever is gone from the settings still has a line.
            Assert.Equal("VoiceMacro Word: Bruh", Told(DeviceIds.Voice, "gone", "Bruh"));
            Assert.Equal("Try it: Bruh", model.RunTitle(Of("Try it", "Bruh")));

            // Two starters of one macro have their own lines, and Stop ends only its own.
            PlayingBar.Wait = 0;
            PlayingBar? bar = null;
            PlayingBar.Watch(model, b => { bar = b; b.Closed += (_, _) => bar = null; });
            var macro = new Macro { Id = "long", Name = "Bruh", HotKey = new() { Keys = ["F7"] }, Steps = [new() { Kind = StepKind.Wait, Ms = 60_000 }] };
            model.Config.Macros.Add(macro);
            bool Has(string text) => bar != null && bar.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsVisible && t.Text == text);
            async Task Until(Func<bool> what, string text) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return what(); }, text);
            model.OnMacroKey("long");
            model.Test(macro);
            await Until(() => Has("Shortcut F7: Bruh") && Has("Try it: Bruh"), "both");
            Assert.Equal(["Bruh"], model.RunningMacros);
            Press(Named(bar!, "Stop Try it: Bruh"));
            await Until(() => !Has("Try it: Bruh"), "one to end");
            Assert.True(Has("Shortcut F7: Bruh"));
            Press(Named(bar!, "Stop Shortcut F7: Bruh"));
            await Until(() => bar == null, "the end");

            // Through the player, as the devices and listeners do it.
            var player = (MacroPlayer)typeof(AppModel).GetField("_player", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(model)!;
            player.Press(MacroPlayer.Slot(DeviceIds.Marathon, Marathon.Thumb), Macro.Holding(new() { Kind = StepKind.KeyDown, Key = "KeyA" }));
            player.Press(MacroPlayer.Slot(DeviceIds.Sound, "s"), new() { Id = "fish", Name = "fish", Steps = macro.Steps });
            player.Press(MacroPlayer.Slot(DeviceIds.Voice, "w"), macro);
            model.Recorder.StartPlaying(macro);
            string[] all = ["DeviceMacro M705 thumb button: A", "SoundMacro Sound fish1: fish", "VoiceMacro Word up: Bruh", "Macro recorder: Bruh"];
            await Until(() => all.All(Has), "all four");
            bar!.UpdateLayout();
            Shot(bar!, "63-playing-bar-starters");
            player.StopAll();
            await Until(() => bar == null, "the end of all");
            string log = File.ReadAllText(Paths.LogFile);
            Assert.Contains("Running: Shortcut F7: Bruh", log);
            Assert.Contains("Ended: Try it: Bruh", log);
        }
        finally { PlayingBar.Wait = PlayingBar.UsualWait; File.Delete(Paths.Config); }
    }

    [Fact]
    public void The_bar_stays_away_from_the_spots_of_the_macro()
    {
        var (area, size) = (new PixelRect(0, 0, 1920, 1040), new PixelSize(400, 50));
        Assert.Equal(new PixelPoint(760, 8), PlayingBar.Spot(area, size, [(960, 500)]));
        Assert.Equal(new PixelPoint(1512, 8), PlayingBar.Spot(area, size, [(960, 30)]));
        Assert.Equal(new PixelPoint(8, 8), PlayingBar.Spot(area, size, [(960, 30), (1900, 20)]));
    }

    [AvaloniaFact]
    public async Task Play_turns_into_Pause_while_the_macro_runs()
    {
        File.Delete(Paths.Config);
        try
        {
            var (input, desk) = (new FakeInput(), new FakeDesktop());
            using var model = Model(input, desk, new FakeWatcher());
            var macro = new Macro { Id = "long", Name = "Long", Repeat = RepeatMode.Toggle, HotKey = new() { Keys = ["F6"], Repeats = true }, Steps = [new() { Kind = StepKind.KeyPress, Key = "KeyQ" }, new() { Kind = StepKind.Wait, Ms = 60_000 }] };
            model.Config.Macros.Add(macro);
            var w = new Window { Width = 1100, Height = 700 };
            var editor = new MacroEditor(model, macro);
            w.Content = editor;
            w.Show();
            Dispatcher.UIThread.RunJobs();
            var play = WithText(w, "PLAY");
            var stop = WithText(w, "STOP");
            bool Says(string text) => ((BigButton)play).Text == text;
            async Task Until(string text) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Says(text); }, text);

            // Pressed: the same button is Pause, and the window stays in sight. The keys go elsewhere.
            MacroEditor.DoubleClick = 600_000;
            Press(play);
            await Until("PAUSE");
            Assert.Equal((WindowState.Normal, true, null), (w.WindowState, w.Topmost, editor.Bar));
            Assert.Contains("leave front", desk.Done);
            Shot(w, "60-play-is-pause");
            Press(play); // the second half of a double click
            MacroEditor.DoubleClick = 0;
            await Wait.Until(() => input.Log.Contains("-KeyQ"), "the key");
            Assert.True(Says("PAUSE"));
            Press(stop);
            await Until("PLAY");
            Assert.False(w.Topmost);

            // Something else started the same macro, so these buttons are not for it.
            model.OnMacroKey("long");
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Running.Count == 1; }, "its own shortcut");
            Assert.True(Says("PLAY") && !stop.IsEnabled);
            model.Recorder.OnHotKey(HotKeys.Use.OnlyStop);
            await Task.Delay(100);
            Assert.Single(model.Running);
            model.OnMacroKey("long");
            await Wait.Until(() => model.Running.Count == 0, "stopped");

            // The keyboard could not be given away, so the window goes, as it does for a macro that clicks.
            desk.Leaves = false;
            Press(play);
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Recorder.State == RecorderState.Playing; }, "playing");
            Assert.Equal((WindowState.Minimized, false, null), (w.WindowState, w.Topmost, editor.Bar));
            model.Recorder.StopPlaying();
            await Until("PLAY");

            // Closed in the middle.
            desk.Leaves = true;
            Press(play);
            await Until("PAUSE");
            w.Content = null;
            Assert.False(w.Topmost);
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Recorder.State == RecorderState.Idle; }, "stopped");
            w.Close();
        }
        finally { MacroEditor.DoubleClick = 300; File.Delete(Paths.Config); }
    }

    [AvaloniaFact]
    public async Task Only_the_bar_at_the_top_has_Pause_and_Stop_while_the_window_is_away()
    {
        File.Delete(Paths.Config);
        var settle = ScreenPick.Settle;
        ScreenPick.Settle = TimeSpan.FromMilliseconds(1);
        MacroEditor.DoubleClick = 0;
        try
        {
            using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
            PlayingBar? top = null;
            PlayingBar.Watch(model, b => { top = b; b.Closed += (_, _) => top = null; });
            var macro = new Macro { Id = "long", Name = "Long", Steps = [new() { Kind = StepKind.Wait, Ms = 60_000 }, new() { Kind = StepKind.MouseMove, X = 1, Y = 1 }] };
            var w = new Window { Width = 1100, Height = 700 };
            var editor = new MacroEditor(model, macro);
            w.Content = editor;
            w.Show();
            Dispatcher.UIThread.RunJobs();
            async Task Until(Func<bool> done, string what) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return done(); }, what);
            BarButton Button(int i) => top!.GetVisualDescendants().OfType<BarButton>().Single(b => b.Text.StartsWith(i == 0 ? "Stop" : i == 1 ? "Pause" : "Resume"));

            Press(WithText(w, "PLAY"));
            await Until(() => top != null, "the bar at the top");
            Assert.Equal((WindowState.Minimized, null), (w.WindowState, editor.Bar));
            Shot(top!, "60-top-bar");
            Press(Button(1));
            await Until(() => model.Recorder.IsPaused("long") && top!.GetVisualDescendants().OfType<BarButton>().Any(b => b.Text.StartsWith("Resume")), "a pause");
            Shot(top!, "61-top-bar-paused");
            // Opened by hand meanwhile, the window goes out of the way again.
            w.WindowState = WindowState.Normal;
            Press(Button(2));
            await Until(() => !model.Recorder.IsPaused("long"), "going on");
            Assert.Equal(WindowState.Minimized, w.WindowState);
            Press(Button(0));
            await Until(() => model.Recorder.State == RecorderState.Idle && top == null && w.WindowState == WindowState.Normal, "the window to come back");
            w.Close();
        }
        finally { (ScreenPick.Settle, MacroEditor.DoubleClick) = (settle, 300); File.Delete(Paths.Config); }
    }

    [AvaloniaFact]
    public async Task The_window_stays_in_sight_when_the_settings_say_so()
    {
        File.Delete(Paths.Config);
        var settle = ScreenPick.Settle;
        ScreenPick.Settle = TimeSpan.FromMilliseconds(1);
        MacroEditor.DoubleClick = 0;
        try
        {
            var desk = new FakeDesktop();
            using var model = Model(new FakeInput(), desk, new FakeWatcher());
            Assert.False(model.Config.Recorder.KeepWindow);
            var macro = new Macro { Id = "long", Name = "Long", Steps = [new() { Kind = StepKind.Click }, new() { Kind = StepKind.Wait, Ms = 60_000 }] };
            var w = new Window { Width = 1100, Height = 700 };
            var editor = new MacroEditor(model, macro);
            w.Content = editor;
            w.Show();
            w.Activate();
            Dispatcher.UIThread.RunJobs();
            async Task Playing() => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Recorder.State == RecorderState.Playing; }, "playing");
            async Task Back()
            {
                await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Recorder.State == RecorderState.Idle && editor.Bar == null; }, "the end");
                Assert.Equal((WindowState.Normal, false, false), (w.WindowState, w.Topmost, editor.Through));
            }

            model.Config.Recorder.KeepWindow = true;
            Press(WithText(w, "PLAY"));
            await Playing();
            Assert.Equal((WindowState.Normal, true, true, null), (w.WindowState, w.Topmost, editor.Through, editor.Bar));
            model.PauseMacro(Assert.Single(model.Running), true);
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return !editor.Through; }, "a pause");
            model.PauseMacro(Assert.Single(model.Running), false);
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return editor.Through && !model.Recorder.IsPaused("long"); }, "going on");
            model.StopMacro(Assert.Single(model.Running));
            await Back();

            // The shortcut does the same.
            editor.Play();
            await Playing();
            Assert.Equal((WindowState.Normal, true), (w.WindowState, editor.Through));
            model.Recorder.StopPlaying();
            await Back();

            // From another program it does not come on top of that.
            w.Content = null;
            var behind = new Window { Width = 1100, Height = 700, ShowActivated = false };
            behind.Content = editor = new MacroEditor(model, macro);
            behind.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.False(behind.IsActive);
            editor.Play();
            await Playing();
            Assert.Equal((WindowState.Normal, false, true, null), (behind.WindowState, behind.Topmost, editor.Through, editor.Bar));
            model.Recorder.StopPlaying();
            await Back();
            behind.Content = null;
            behind.Close();
            w.Content = editor = new MacroEditor(model, macro);
            Dispatcher.UIThread.RunJobs();

            // Closed in the middle.
            Press(WithText(w, "PLAY"));
            await Playing();
            w.Content = null;
            await Back();

            // Off, as before.
            model.Config.Recorder.KeepWindow = false;
            w.Content = editor = new MacroEditor(model, macro);
            Dispatcher.UIThread.RunJobs();
            Press(WithText(w, "PLAY"));
            await Playing();
            Assert.Equal((WindowState.Minimized, false), (w.WindowState, editor.Through));
            model.Recorder.StopPlaying();
            await Back();
            w.Close();
        }
        finally { (ScreenPick.Settle, MacroEditor.DoubleClick) = (settle, 300); File.Delete(Paths.Config); }
    }

    [AvaloniaFact]
    public async Task Apps_open_in_their_own_windows_and_stay_in_the_main_one()
    {
        File.Delete(Paths.Config);
        var mouse = new FakeMouse { Full = true };
        using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher(), mouse);
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        Button? KeyboardTab() => w.GetVisualDescendants().OfType<Button>().SingleOrDefault(b => ToolTip.GetTip(b) as string == w.Keyboard.Title);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Session.Status.Connected && model.Mouse!.Status.Connected && KeyboardTab() != null; }, "connect");
        Press(KeyboardTab()!); // the tab of the device that connects first is open, and that can be the mouse
        await Wait.Until(() => Showing(w), "keyboard page");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Config.Folders.Any(f => f.Name == "Mouse"); }, "folder"); // a moment after the connection
        Assert.Equal(["General", "VoiceMacro", "SoundMacro", "Keyboard", "Mouse"], model.Config.Folders.Select(f => f.Name).Order().OrderBy(n => Array.IndexOf(["General", "VoiceMacro", "SoundMacro", "Keyboard", "Mouse"], n)));

        var own = w.PopOut("DeviceMacro");
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(w.Keyboard, own.GetVisualDescendants());
        Assert.DoesNotContain(w.Keyboard, w.GetVisualDescendants());
        // The main window goes on to the next device, and its left edge looks the same as before.
        Assert.Contains(w.Mouse!, w.GetVisualDescendants());
        var edge = Named(w, "DeviceMacro");
        Assert.Equal((null, Ui.Panel, 1.0), (ToolTip.GetTip(edge), edge.Background, ((Control)edge.Content!).Opacity));
        Shot(w, "60-main-window");
        Shot(own, "61-own-window");

        // The mouse is free for the other window when the main one shows something else.
        OpenPart(w, "Home");
        Press(own.GetVisualDescendants().OfType<Button>().Single(b => ToolTip.GetTip(b) as string == "G502 X PLUS"));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("77%", Charge(own, "G502 X PLUS"));
        mouse.Charge(15, 2, 0, 0);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("15%", Charge(own, "G502 X PLUS"));
        Shot(own, "66-battery-low");
        mouse.Charge(80, 4, 1, 1);
        Click(own, "Sensitivity");
        Shot(own, "62-sensitivity");
        Click(own, "Add a speed");
        Assert.Equal(4, model.Profile.Mouse!.Dpi!.Count);
        Click(own, "Lights");
        own.GetVisualDescendants().OfType<ComboBox>().First(c => c.ItemsSource is string[] { Length: 5 }).SelectedIndex = 2;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(MouseLightEffect.Breathing, model.Profile.Mouse.Light!.Effect);
        Shot(own, "63-mouse-lights");
        own.Close();
        Dispatcher.UIThread.RunJobs();
        Press(Named(w, "DeviceMacro"));
        Dispatcher.UIThread.RunJobs();
        Press(w.GetVisualDescendants().OfType<Button>().Single(b => ToolTip.GetTip(b) as string == "G502 X PLUS"));
        Assert.Contains(w.Mouse!, w.GetVisualDescendants());

        Press(Named(w, "Show only the logos"));
        Assert.True(model.Config.SmallEdge);
        Shot(w, "64-small-edge");
        // Only the keyboard has a layout there.
        bool HasLayout()
        {
            Click(w, "Settings");
            var settings = Asked<LayoutWindow>(w)!;
            Dispatcher.UIThread.RunJobs();
            bool has = settings.GetVisualDescendants().OfType<ComboBox>().Any();
            Click(settings, "Close");
            return has;
        }
        Assert.False(HasLayout());
        Press(w.GetVisualDescendants().OfType<Button>().Single(b => ToolTip.GetTip(b) as string == "K95 RGB Platinum"));
        Assert.True(HasLayout());
        Click(w, "Settings");
        Shot(Asked<LayoutWindow>(w)!, "65-layout");
        Click(Asked<LayoutWindow>(w)!, "Close");
        model.SetLayout(Keyboards.German);
        Assert.Equal("Z", KeyLabels.InMacro("KeyY"));
        model.SetLayout(Keyboards.Nordic);
        w.Close();
        File.Delete(Paths.Config);
    }
}
