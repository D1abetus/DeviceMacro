using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using MouseButton = Avalonia.Input.MouseButton;

namespace DeviceMacro.Tests;

public class BlockTests
{
    static MacroStep Say(string text) => new() { Kind = StepKind.Text, Text = text };
    static MacroStep Only(StepKind kind) => new() { Kind = kind };
    static MacroStep If(string file = "a") => new() { Kind = StepKind.IfFile, Target = file };
    static MacroStep Loop(int count = 2) => new() { Kind = StepKind.Repeat, Count = count };
    static MacroStep Else => Only(StepKind.Else);
    static MacroStep EndIf => Only(StepKind.EndIf);
    static MacroStep EndLoop => Only(StepKind.EndRepeat);
    static MacroStep Label(string name) => new() { Kind = StepKind.Label, Label = name };
    static MacroStep GoTo(string name) => new() { Kind = StepKind.GoToLabel, Label = name };

    static string Lines(params MacroStep[] steps) => string.Join(" ", new MacroMap(steps).Lines.Select(l => $"{l.From}{l.Port}{(l.Back ? "^" : ">")}{l.To}").Order(StringComparer.Ordinal));
    static string Names(IEnumerable<MacroStep> steps) => string.Join(" ", steps.Select(s => s.Kind == StepKind.Text ? s.Text : s.Kind is StepKind.Label or StepKind.GoToLabel ? $"{s.Kind}:{s.Label}" : $"{s.Kind}"));

    [Fact]
    public void Lines_go_the_way_the_macro_plays()
    {
        Assert.Equal("", Lines());
        Assert.Equal("-1Next>0 0Next>1", Lines(Say("a"), Say("b")));
        // Both sides of an IF come together after it, and an empty side goes there at once.
        Assert.Equal("-1Next>0 0No>3 0Yes>1 1Next>5 3Next>5", Lines(If(), Say("y"), Else, Say("n"), EndIf, Say("z")));
        Assert.Equal("-1Next>0 0No>3 0Yes>1 1Next>3", Lines(If(), Say("y"), EndIf, Say("z")));
        Assert.Equal("-1Next>0", Lines(If(), EndIf));
        // The last step inside a REPEAT goes back to it, also from the sides of an IF.
        Assert.Equal("-1Next>0 0Done>3 0Round>1 1Next^0", Lines(Loop(), Say("a"), EndLoop, Say("z")));
        Assert.Equal("-1Next>0 0Round>1 1No^0 1Yes>2 2Next^0", Lines(Loop(), If(), Say("a"), EndIf, EndLoop));
        Assert.Equal("-1Next>0 0Done>5 0Round>1 1No^0 1Yes>2 2Jump>5", Lines(Loop(), If(), Only(StepKind.LeaveRepeat), EndIf, EndLoop, Say("z")));
        Assert.Equal("-1Next>0 0Round>1 1Done^0 1Round^1", Lines(Loop(), Loop(), EndLoop, EndLoop));
        // Nothing comes after the end, or after a step that goes to a label.
        Assert.Equal("-1Next>0 0Next>1 1Jump>0", Lines(Label("x"), GoTo("X "), Say("z")));
        Assert.Equal("-1Next>0", Lines(Only(StepKind.StopMacro), Say("z")));
        Assert.Equal("-1Next>0", Lines(GoTo("nowhere")));
        Assert.Equal("-1Next>0 0Fail>2 0Next>1 1Next>2", Lines(new() { Kind = StepKind.WaitWindow, Label = "x" }, Say("a"), Label("x")));
        // What is not whole yet can still be seen and deleted.
        Assert.Equal("-1Next>0 0Next>1 1Next>2", Lines(EndIf, If(), Say("a")));
    }

    static MacroStep[] Big() =>
        [Say("a"), If(), Loop(), If(), Say("b"), EndIf, Loop(), Say("c"), EndLoop, EndLoop, Else, If(), Say("d"), Else, Say("e"), Say("f"), EndIf, EndIf, Loop(), Say("g"), If(), Only(StepKind.LeaveRepeat), EndIf, EndLoop, Say("h")];

    [Fact]
    public void Boxes_and_lines_do_not_lie_on_each_other()
    {
        var map = new MacroMap(Big());
        var boxes = map.Boxes.ToList();
        foreach (var a in boxes)
        {
            Assert.True(a.X >= 40 && a.Y >= 40 && a.X % MacroMap.Grid == 0 && a.Y % MacroMap.Grid == 0);
            Assert.DoesNotContain(boxes, b => b.Step != a.Step && Math.Abs(a.X - b.X) < MacroMap.Width + 20 && Math.Abs(a.Y - b.Y) < MacroMap.Height + 20);
            foreach (var l in map.Lines)
                for (int i = 1; i < l.Points.Count; i++)
                {
                    var (p, q) = (l.Points[i - 1], l.Points[i]);
                    Assert.True(p.X == q.X || p.Y == q.Y);
                    Assert.False(Math.Max(p.X, q.X) > a.X && Math.Min(p.X, q.X) < a.X + MacroMap.Width && Math.Max(p.Y, q.Y) > a.Y && Math.Min(p.Y, q.Y) < a.Y + MacroMap.Height, $"{l.From} {l.Port} goes over {a.Step}");
                }
        }
    }

    [Fact]
    public void A_moved_box_stays_and_the_others_make_room()
    {
        MacroStep[] steps = [Say("a"), Say("b"), Say("c")];
        var before = new MacroMap(steps);
        var c = before.Find(2)!.Value;
        // Far away: the others do not move.
        steps[1].BlockAt = [800, 300];
        var map = new MacroMap(steps);
        Assert.Equal((new BlockBox(1, 800, 300, true), c, before.Find(0)), (map.Find(1), map.Find(2)!.Value, map.Find(0)));
        // On the place of the next one: that goes under it.
        steps[1].BlockAt = [c.X + 20, c.Y];
        Assert.Equal((c.X, c.Y + MacroMap.Pitch), (new MacroMap(steps).Find(2)!.Value.X, new MacroMap(steps).Find(2)!.Value.Y));
        // A line up to the next box goes between the two, and not over either of them.
        steps[1].BlockAt = [c.X + 400, c.Y - 60];
        Assert.Contains((c.X + 360, c.Y - MacroMap.Grid * 3 / 2), new MacroMap(steps).Lines.Single(l => l.From == 1).Points);
        steps[1].BlockAt = [c.X + 20, c.Y];
        // It is kept in the settings, and something strange there does no harm.
        var kept = Config.Parse(new Config { Macros = [new() { Id = "m", Steps = [.. steps], StartBlockAt = [20, 40] }] }.ToJson()).Macros.Single(m => m.Id == "m").Copy();
        Assert.Equal([c.X + 20, c.Y, 20, 40], kept.Steps[1].BlockAt!.Concat(kept.StartBlockAt!));
        steps[1].BlockAt = [5];
        Assert.False(new MacroMap(steps).Find(1)!.Value.Moved);
        steps[1].BlockAt = [int.MinValue, int.MaxValue];
        Assert.True(new MacroMap(steps).Find(1)!.Value is { X: -1_000_000, Y: 1_000_000 });
    }

    static string Connect(MacroStep[] steps, int from, BlockPort port, int to)
    {
        var next = new MacroMap(steps).Connect(from, port, to, out string? problem);
        if (next != null) Assert.Null(MacroBlocks.Problem(next));
        return next != null ? Names(next) : problem != null ? "problem" : "same";
    }

    [Fact]
    public void A_drawn_line_changes_the_order()
    {
        MacroStep[] plain = [Say("a"), Say("b"), Say("c")];
        Assert.Equal("a c b", Connect(plain, 0, BlockPort.Next, 2));
        Assert.Equal("c a b", Connect(plain, MacroMap.Start, BlockPort.Next, 2));
        Assert.Equal("same", Connect(plain, 0, BlockPort.Next, 1));
        // Back to an earlier box goes round with a label.
        Assert.Equal("a Label:Label 1 b c GoToLabel:Label 1", Connect(plain, 2, BlockPort.Next, 1));
        Assert.Equal("Label:Label 1 a b c GoToLabel:Label 1", Connect(plain, 2, BlockPort.Next, MacroMap.Start));
        Assert.Equal("Label:x a GoToLabel:x", Connect([Label("x"), Say("a")], 1, BlockPort.Next, 1 - 1));
        // To the sides of an IF. The NO side is made when it is needed, and whole blocks move.
        MacroStep[] split = [If(), Say("y"), EndIf, Loop(), Say("r"), EndLoop, Say("z")];
        Assert.Equal("IfFile y Else z EndIf Repeat r EndRepeat", Connect(split, 0, BlockPort.No, 6));
        Assert.Equal("IfFile Repeat r EndRepeat y EndIf z", Connect(split, 0, BlockPort.Yes, 3));
        Assert.Equal("IfFile z y EndIf Repeat r EndRepeat", Connect(split, 0, BlockPort.Yes, 6));
        Assert.Equal("IfFile Else y EndIf Repeat r EndRepeat z", Connect(split, 0, BlockPort.No, 1));
        Assert.Equal("IfFile y EndIf Repeat EndRepeat r z", Connect(split, 3, BlockPort.Done, 4));
        Assert.Equal("IfFile y Else z n EndIf", Connect([If(), Say("y"), Else, Say("n"), EndIf, Say("z")], 0, BlockPort.No, 5));
        // Steps that go to a label get another one.
        Assert.Equal("GoToLabel:Label 1 a Label:Label 1 b Label:x", Connect([GoTo("x"), Say("a"), Say("b"), Label("x")], 0, BlockPort.Jump, 2));
        Assert.Equal("problem", Connect([Loop(), Only(StepKind.LeaveRepeat), EndLoop, Say("a"), Say("b")], 1, BlockPort.Jump, 4));
    }

    [AvaloniaFact]
    public async Task Block_mode_in_the_editor()
    {
        File.Delete(Paths.Config);
        try
        {
            using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: new FakeDesktop(), watcher: new FakeWatcher());
            var macro = new Macro { Id = "m", Name = "Blocks", Steps = [.. Big()] };
            model.Config.Macros.Add(macro);
            var editor = new MacroEditor(model, macro);
            var w = new Window { Width = 1390, Height = 900, Content = editor };
            w.Show();
            Dispatcher.UIThread.RunJobs();
            var button = w.GetVisualDescendants().OfType<ToggleButton>().Single(b => AutomationProperties.GetName(b) == "Block mode");
            var view = w.GetVisualDescendants().OfType<BlockView>().Single();
            Control board = view;
            Point Place(double x, double y) => board.TranslatePoint(view.PlaceOf(x, y), w)!.Value;
            Point Middle(int step) => view.Map.Find(step) is { } b ? Place(b.X + 60, b.Y + 50) : throw new InvalidOperationException($"no box {step}");
            Point Port(int step, BlockPort port) => MacroMap.PortAt(view.Map.Find(step)!.Value, port) is var (x, y) ? Place(x, y) : default;
            void Drag(Point from, Point to)
            {
                w.MouseDown(from, MouseButton.Left);
                w.MouseMove(from + (to - from) / 2);
                w.MouseMove(to);
                w.MouseUp(to, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }
            void Press(Point at, RawInputModifiers keys = RawInputModifiers.None)
            {
                w.MouseDown(at, MouseButton.Left, keys);
                w.MouseUp(at, MouseButton.Left, keys);
                Dispatcher.UIThread.RunJobs();
            }
            void Key(Key key, KeyModifiers with = KeyModifiers.None)
            {
                editor.OnKey(new KeyEventArgs { Key = key, KeyModifiers = with }, true);
                Dispatcher.UIThread.RunJobs();
            }

            // The button is the second one on the top row, after Back, and the list is what opens at first.
            Assert.False(view.IsVisible);
            Assert.Same(button, ((Panel)button.Parent!).Children[1]);
            button.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(view.IsVisible && model.Config.Recorder.Blocks);
            board = view.GetVisualDescendants().OfType<Control>().Single(c => AutomationProperties.GetName(c) == "Blocks");
            UiTests.Shot(w, "300-blocks");
            // The boxes are in the middle, so there is room on every side.
            Assert.True(Math.Abs(Place((view.Map.Edges.Left + view.Map.Edges.Right) / 2.0, 0).X - board.TranslatePoint(new(board.Bounds.Width / 2, 0), w)!.Value.X) < 2);
            view.ZoomBy(0.5);
            Dispatcher.UIThread.RunJobs();
            UiTests.Shot(w, "301-blocks-small");
            view.ZoomBy(0.6);
            Themes.Use(Themes.Find("light"));
            UiTests.Shot(w, "304-blocks-light");
            Themes.Use(Themes.Find(null));
            view.ZoomBy(1 / 0.3);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, view.Zoom);

            // An ordinary macro.
            macro.Steps = [new() { Kind = StepKind.Launch, Target = "notepad.exe" }, new() { Kind = StepKind.IfWindow, Target = "notepad", Title = "Notes" }, new() { Kind = StepKind.Repeat, Count = 3 }, new() { Kind = StepKind.Shortcut, Shortcut = ["ControlLeft", "KeyV"] },
                new() { Kind = StepKind.Wait, Ms = 500 }, EndLoop, Else, new() { Kind = StepKind.Message, Text = "Notepad did not open" }, Only(StepKind.StopMacro), EndIf, new() { Kind = StepKind.Shortcut, Shortcut = ["ControlLeft", "KeyS"] }];
            model.Touch();
            view.ZoomBy(0.6);
            view.ScrollTo(MacroMap.Start);
            UiTests.Shot(w, "307-blocks-notepad");
            view.ZoomBy(1 / 0.6);

            // A box that is dragged stays there, also when the macro is opened again, and undo takes it back.
            macro.Steps = [Say("a"), Say("b"), If(), Say("y"), EndIf, Say("z")];
            model.Touch();
            Dispatcher.UIThread.RunJobs();
            view.ScrollTo(MacroMap.Start);
            Dispatcher.UIThread.RunJobs();
            var old = view.Map.Find(1)!.Value;
            Drag(Middle(1), Middle(1) + new Vector(403, 58));
            Assert.Equal([old.X + 400, old.Y + 60], macro.Steps[1].BlockAt!);
            Assert.Equal([1], view.Selected);
            UiTests.Shot(w, "302-blocks-moved");
            w.Content = null;
            editor = new MacroEditor(model, macro);
            w.Content = editor;
            Dispatcher.UIThread.RunJobs();
            view = w.GetVisualDescendants().OfType<BlockView>().Single();
            board = view.GetVisualDescendants().OfType<Control>().Single(c => AutomationProperties.GetName(c) == "Blocks");
            Assert.True(view.IsVisible);
            Assert.Equal(new BlockBox(1, old.X + 400, old.Y + 60, true), view.Map.Find(1));
            Drag(Middle(MacroMap.Start), Middle(MacroMap.Start) + new Vector(200, 0));
            Assert.Equal([old.X + 200, 40], macro.StartBlockAt!);
            Key(Avalonia.Input.Key.Z, KeyModifiers.Control);
            Assert.Null(macro.StartBlockAt);
            Assert.NotNull(macro.Steps[1].BlockAt);

            // The area has no edges: the view goes as far as one likes, and a box over the corner where the places begin.
            void Pan(Vector by)
            {
                var from = new Point(800, 480);
                w.MouseDown(from, MouseButton.Right);
                w.MouseMove(from + by / 2);
                w.MouseMove(from + by);
                w.MouseUp(from + by, MouseButton.Right);
                Dispatcher.UIThread.RunJobs();
            }
            var corner = Place(0, 0);
            for (int i = 0; i < 20; i++) Pan(new(400, 250));
            Assert.Equal(corner + new Vector(8000, 5000), Place(0, 0));
            UiTests.Shot(w, "311-blocks-far-away");
            for (int i = 0; i < 20; i++) Pan(new(-400, -250));
            Assert.Equal(corner, Place(0, 0));
            Pan(new(500, 300));
            var first = view.Map.Find(0)!.Value;
            Drag(Middle(0), Middle(0) - new Vector(400, 300));
            Assert.Equal([first.X - 400, first.Y - 300], macro.Steps[0].BlockAt!);
            Assert.True(first.Y - 300 < 0);
            UiTests.Shot(w, "312-blocks-below-zero");
            // Home shows all of them, and the same button is above the boxes.
            w.KeyPress(Avalonia.Input.Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
            Dispatcher.UIThread.RunJobs();
            var sight = new Rect(board.TranslatePoint(default, w)!.Value, board.Bounds.Size);
            Assert.All(view.Map.Boxes, b => Assert.True(sight.Contains(Place(b.X, b.Y)) && sight.Contains(Place(b.X + MacroMap.Width, b.Y + MacroMap.Height))));
            UiTests.Shot(w, "313-blocks-show-all");
            Key(Avalonia.Input.Key.Z, KeyModifiers.Control);
            Assert.Null(macro.Steps[0].BlockAt);
            view.ZoomBy(1 / view.Zoom);
            // New steps after a moved box are under it. Everything can be put back in order.
            Press(Middle(1));
            editor.AddRecorded([Say("new")]);
            Assert.Equal([old.X + 400, old.Y + 60 + MacroMap.Pitch], macro.Steps[2].BlockAt!);
            Key(Avalonia.Input.Key.Z, KeyModifiers.Control);
            w.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Arrange").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.All(macro.Steps, s => Assert.Null(s.BlockAt));
            Assert.Equal(old, view.Map.Find(1));

            // Lines drawn from a dot.
            Drag(Port(0, BlockPort.Next), Middle(2));
            Assert.Equal("a IfFile y EndIf b z", Names(macro.Steps));
            Key(Avalonia.Input.Key.Z, KeyModifiers.Control);
            Assert.Equal("a b IfFile y EndIf z", Names(macro.Steps));

            // A click on a dot has the menu of steps. This one makes the NO side.
            Press(Port(2, BlockPort.No));
            var popup = w.GetVisualDescendants().OfType<MenuItem>().Concat(TopLevel.GetTopLevel(w)!.GetVisualDescendants().OfType<MenuItem>()).ToList();
            UiTests.Shot(w, "303-blocks-menu");
            var flow = popup.First(i => i.Header as string == "Macro");
            flow.Items.OfType<MenuItem>().First(i => i.Header as string == "Stop this macro").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return macro.Steps.Count > 6; }, "the new step");
            Assert.Equal("a b IfFile y Else StopMacro EndIf z", Names(macro.Steps));
            Assert.Equal([5], view.Selected);
            Press(new Point(900, 500));

            // The right button moves the view, and without moving it opens a menu. The wheel zooms around the mouse.
            void Right(Point from, Point to)
            {
                w.MouseDown(from, MouseButton.Right);
                w.MouseMove(from + (to - from) / 2);
                w.MouseMove(to);
                w.MouseUp(to, MouseButton.Right);
                Dispatcher.UIThread.RunJobs();
            }
            List<MenuItem> Menu() => [.. w.GetVisualDescendants().OfType<MenuItem>().Where(i => i.FindAncestorOfType<MenuFlyoutPresenter>() != null)];
            view.ScrollTo(0);
            Dispatcher.UIThread.RunJobs();
            var before = Middle(0);
            foreach (var by in new Vector[] { new(150, 90), new(-100, -50) })
            {
                Right(before, before + by);
                Assert.Equal(before + by, Middle(0));
                Assert.Empty(Menu());
                Right(before + by, before);
            }
            Assert.Equal(before, Middle(0));
            w.MouseWheel(before, new Vector(0, 2));
            Dispatcher.UIThread.RunJobs();
            Assert.True(view.Zoom > 1.2 && Point.Distance(before, Middle(0)) < 2, $"{view.Zoom} {Middle(0)}");
            w.MouseWheel(before, new Vector(0, -2));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, view.Zoom);
            Right(Middle(0), Middle(0));
            Assert.Equal([0], view.Selected);
            Assert.Equal("Add a step after this", Menu()[0].Header);
            Assert.Contains(Menu(), i => i.Header as string == "Delete");
            UiTests.Shot(w, "308-blocks-box-menu");
            Key(Avalonia.Input.Key.Escape);
            w.KeyPress(Avalonia.Input.Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(Menu());
            view.Select([]);
            Right(new(1000, 500), new(1000, 500));
            UiTests.Shot(w, "309-blocks-empty-menu");
            Menu().First(i => i.Header as string == "Macro").Items.OfType<MenuItem>().First(i => i.Header as string == "Stop this macro").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return macro.Steps.Count > 8; }, "the new step");
            Assert.Equal("a b IfFile y Else StopMacro EndIf z StopMacro", Names(macro.Steps));
            Assert.True(Point.Distance(Middle(8), new(960, 490)) < 15, $"{Middle(8)}");
            w.KeyPress(Avalonia.Input.Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Key(Avalonia.Input.Key.Z, KeyModifiers.Control);
            Press(new Point(900, 500));

            // An IF is copied and deleted with both of its sides.
            view.ScrollTo(2);
            Dispatcher.UIThread.RunJobs();
            Press(Middle(2));
            Assert.Equal([2], view.Selected);
            UiTests.Shot(w, "306-blocks-if");
            Key(Avalonia.Input.Key.C, KeyModifiers.Control);
            Key(Avalonia.Input.Key.Delete);
            Assert.Equal("a b z", Names(macro.Steps));
            Key(Avalonia.Input.Key.V, KeyModifiers.Control);
            Assert.Equal("a b z IfFile y Else StopMacro EndIf", Names(macro.Steps));
            Key(Avalonia.Input.Key.Z, KeyModifiers.Control);
            Key(Avalonia.Input.Key.Z, KeyModifiers.Control);

            // Debug marks the box that comes next. An END REPEAT has none of its own.
            macro.Steps = [Say("a"), Say("b"), Loop(), Say("c"), EndLoop];
            model.Touch();
            view.Mark(4);
            UiTests.Shot(w, "305-blocks-debug");
            view.Mark(null);
            view.ScrollTo(0);
            Dispatcher.UIThread.RunJobs();

            // A recording of thousands of steps.
            var many = Enumerable.Range(0, 4000).Select(i => Say($"{i}")).ToArray();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            _ = new MacroMap(many);
            Assert.True(clock.ElapsedMilliseconds < 1000, $"{clock.ElapsedMilliseconds} ms");

            // A box drawn with the mouse selects, and the list has the same ones selected.
            Drag(Place(20, old.Y - 20), Place(old.X + 100, old.Y + 40));
            Assert.Equal([1], view.Selected);
            Press(Middle(0), RawInputModifiers.Control);
            Assert.Equal([0, 1], view.Selected);
            w.GetVisualDescendants().OfType<ToggleButton>().Single(b => AutomationProperties.GetName(b) == "Block mode").IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([0, 1], w.GetVisualDescendants().OfType<ListBox>().First().Selection.SelectedIndexes);
            w.Close();
        }
        finally { File.Delete(Paths.Config); }
    }

    /// <summary>A new kind of step that ends the macro or jumps needs its lines in <see cref="MacroMap"/>, and one with steps inside it needs both of its sides.</summary>
    [AvaloniaFact]
    public void Every_step_of_the_menus_has_a_box()
    {
        var steps = StepCatalog.Groups.SelectMany(g => g.Choices).SelectMany(c => c.Ways.Select(x => x.Choice).Prepend(c)).Select(c => c.Make()).DistinctBy(s => s.Kind).ToList();
        foreach (var s in steps.Where(s => s.Kind is not (StepKind.Else or StepKind.EndIf or StepKind.EndRepeat)))
        {
            MacroStep[] inside = s.IsCondition ? [s, Say("y"), Else, Say("n"), EndIf, Say("z")] : s.Kind == StepKind.Repeat ? [s, Say("y"), EndLoop, Say("z")] : [s, Say("z")];
            string expected = s.IsCondition ? "-1Next>0 0No>3 0Yes>1 1Next>5 3Next>5" : s.Kind == StepKind.Repeat ? "-1Next>0 0Done>3 0Round>1 1Next^0"
                : s.Kind is StepKind.StopMacro or StepKind.StopBranch or StepKind.GoToLabel ? "-1Next>0" : "-1Next>0 0Next>1";
            string lines = Lines(inside);
            // Leaving a REPEAT outside of one goes on as usual.
            Assert.True(expected == lines, $"{s.Kind}: {lines}");
        }
        // All of them are drawn, in the list's order.
        var view = new BlockView();
        var w = new Window { Width = 1000, Height = 800, Content = view };
        w.Show();
        foreach (var s in steps)
        {
            view.Show([s], null);
            Dispatcher.UIThread.RunJobs();
            using var frame = w.CaptureRenderedFrame();
        }
        w.Close();
    }
}
