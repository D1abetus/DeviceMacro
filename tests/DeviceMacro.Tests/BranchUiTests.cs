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

namespace DeviceMacro.Tests;

/// <summary>The lists of steps side by side in the macro editor.</summary>
public partial class UiTests
{
    [AvaloniaFact]
    public void A_step_with_a_time_limit_makes_a_branch_for_when_the_time_runs_out()
    {
        File.Delete(Paths.Config);
        using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        var macro = new Macro { Id = "m", Name = "Late", Steps = [new() { Kind = StepKind.Wait, Ms = 10 }] };
        model.Config.Macros.Add(macro);
        var w = new Window { Width = 1390, Height = 760, Content = new MacroEditor(model, macro) };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            static CheckBox Tick(Window d) => d.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Start a branch then");
            static string[] Stops(Window d) => [.. d.GetVisualDescendants().OfType<ComboBox>().Where(c => c.IsEffectivelyVisible).SelectMany(c => c.ItemsSource!.OfType<string>()).Where(t => t.StartsWith("stop "))];
            for (int i = 0; i < 2; i++)
                AddStep(w, "Wait", "Wait for a window", d =>
                {
                    Assert.Empty(Stops(d));
                    d.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Time limit").IsChecked = true;
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(["stop the macro"], Stops(d));
                    Tick(d).IsChecked = true;
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(("Time out", 10_000, "stop Main"), (d.Step.LateBranch, d.Step.TimeoutMs, Assert.Single(Stops(d))));
                    Shot(d, $"405-time-out-{i}");
                });
            // The second step uses the branch that the first one made.
            Assert.Equal("Time out", Assert.Single(macro.Branches!).Name);
            Assert.True(macro.StartsByFork(macro.Branches![0]));
            Assert.Equal(3, macro.Steps.Count);
            Shot(w, "406-time-out-list");

            var box = w.GetVisualDescendants().OfType<StepsPane>().Last().GetVisualDescendants().OfType<TextBox>().Single();
            box.Focus();
            box.Text = "Too late";
            w.GetVisualDescendants().OfType<StepsPane>().First().TakeFocus();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([null, "Too late", "Too late"], macro.Steps.Select(s => s.LateBranch));

            // A question has it too, and without the tick nothing is started. A button has no branches.
            var ask = new StepDialog(model, new() { Kind = StepKind.IfAsk, LateBranch = "Too late", GoOn = false }, "Ask", [], macro.Steps, branches: new(["Main", "Too late"], "Main", "Branch 1"));
            ask.Show();
            Shot(ask, "407-time-out-question");
            Tick(ask).IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((null, false), (ask.Step.LateBranch, ask.Step.GoOn));
            ask.Close();
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void Steps_are_dragged_from_one_list_to_another()
    {
        File.Delete(Paths.Config);
        using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        static MacroStep Say(string text) => new() { Kind = StepKind.Text, Text = text };
        var macro = new Macro
        {
            Id = "m", Name = "Drag", Steps = [new() { Kind = StepKind.Fork, Branch = "Side" }, Say("a"), new() { Kind = StepKind.Repeat, Count = 2 }, Say("b"), new() { Kind = StepKind.EndRepeat }, Say("c")],
            Branches = [new() { Id = "s", Name = "Side", FromStep = true, Steps = [Say("x"), Say("y")] }, new() { Id = "e", Name = "Empty", FromStep = true }]
        };
        model.Config.Macros.Add(macro);
        var editor = new MacroEditor(model, macro);
        var w = new Window { Width = 1500, Height = 800, Content = editor };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            StepsPane[] Panes() => [.. w.GetVisualDescendants().OfType<StepsPane>()];
            string Steps(int list) => string.Join(' ', macro.Lists.ElementAt(list).Steps.Select(s => s.Text ?? s.Kind.ToString()));
            Point Row(int list, int row, double part = 0.5)
            {
                var c = Panes()[list].List.ContainerFromIndex(row)!;
                return c.TranslatePoint(new Point(150, c.Bounds.Height * part), w)!.Value;
            }
            void Drag(Point from, Point to, string? shot = null)
            {
                w.MouseDown(from, Avalonia.Input.MouseButton.Left);
                w.MouseMove(from + (to - from) / 2);
                w.MouseMove(to);
                Dispatcher.UIThread.RunJobs();
                if (shot != null) Shot(w, shot);
                w.MouseUp(to, Avalonia.Input.MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }
            void Undo()
            {
                editor.OnKey(new KeyEventArgs { Key = Key.Z, KeyModifiers = KeyModifiers.Control }, true);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.Contains(Panes()[2].GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "no step starts this");

            // Between two steps of a branch, and one undo brings it back.
            Panes()[0].Select([1]);
            Drag(Row(0, 1), Row(1, 1, 0.2), "408-drag-to-a-branch");
            Assert.Equal(("Fork Repeat b EndRepeat c", "x a y"), (Steps(0), Steps(1)));
            Assert.Equal([1], Panes()[1].Selected);
            Undo();
            Assert.Equal(("Fork a Repeat b EndRepeat c", "x y"), (Steps(0), Steps(1)));

            // A REPEAT goes with its steps, also to an empty list. Its end does not go alone.
            Panes()[0].Select([2]);
            Drag(Row(0, 2), Panes()[2].List.TranslatePoint(new Point(100, 300), w)!.Value);
            Assert.Equal(("Fork a c", "Repeat b EndRepeat"), (Steps(0), Steps(2)));
            Panes()[2].Select([2]);
            Drag(Row(2, 2), Row(0, 1));
            Assert.Equal(("Fork a c", "Repeat b EndRepeat"), (Steps(0), Steps(2)));
            // From a branch to the first list.
            Panes()[1].Select([0, 1]);
            Drag(Row(1, 0), Row(0, 2, 0.9));
            Assert.Equal(("Fork a c x y", ""), (Steps(0), Steps(1)));
            // Over another list and back again is a move inside its own list.
            Panes()[0].Select([1]);
            w.MouseDown(Row(0, 1), Avalonia.Input.MouseButton.Left);
            w.MouseMove(Panes()[1].List.TranslatePoint(new Point(100, 100), w)!.Value);
            w.MouseMove(Row(0, 4, 0.9));
            w.MouseUp(Row(0, 4, 0.9), Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(("Fork c x y a", ""), (Steps(0), Steps(1)));

            // Boxes in Block mode: on a box they come after it, and on the empty area last, where they were let go.
            w.GetVisualDescendants().OfType<ToggleButton>().Single(b => AutomationProperties.GetName(b) == "Block mode").IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Point Box(int list, int step)
            {
                var (view, b) = (Panes()[list].Blocks, Panes()[list].Blocks.Map.Find(step)!.Value);
                return view.TranslatePoint(view.PlaceOf(b.X + 40, b.Y + 50), w)!.Value;
            }
            Panes()[0].Blocks.ScrollTo(1);
            Panes()[2].Blocks.ScrollTo(0);
            Drag(Box(0, 1), Box(2, 0));
            Assert.Equal(("Fork x y a", "Repeat c b EndRepeat"), (Steps(0), Steps(2)));
            Panes()[0].Blocks.ScrollTo(0);
            Panes()[2].Blocks.ScrollTo(0);
            var free = Panes()[1].Blocks.TranslatePoint(new Point(200, 480), w)!.Value;
            Drag(Box(2, 0), free, "409-drag-boxes");
            Assert.Equal(("Repeat c b EndRepeat", ""), (Steps(1), Steps(2)));
            Assert.InRange(Point.Distance(Box(1, 0), free), 0, 15);
            Undo();
            Assert.Equal(("", "Repeat c b EndRepeat"), (Steps(1), Steps(2)));
            Assert.All(macro.AllSteps, s => Assert.Null(s.BlockAt));
        }
        finally
        {
            w.Close();
            File.Delete(Paths.Config);
        }
    }

    [AvaloniaFact]
    public void Branches_are_lists_side_by_side()
    {
        File.Delete(Paths.Config);
        using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        var macro = new Macro { Id = "m", Name = "Both", Steps = [new() { Kind = StepKind.KeyDown, Key = "KeyW", Ms = 5000 }, new() { Kind = StepKind.Wait, Ms = 1000 }, new() { Kind = StepKind.Text, Text = "done", Finish = true }] };
        model.Config.Macros.Add(macro);
        var editor = new MacroEditor(model, macro);
        var w = new Window { Width = 1390, Height = 760, Content = editor };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            StepsPane[] Panes() => [.. w.GetVisualDescendants().OfType<StepsPane>()];
            T Named<T>(string name) where T : Control => w.GetVisualDescendants().OfType<T>().Single(b => AutomationProperties.GetName(b) == name);
            void Press(Control c, Point? at = null)
            {
                var p = c.TranslatePoint(at ?? new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), w)!.Value;
                w.MouseDown(p, Avalonia.Input.MouseButton.Left);
                w.MouseUp(p, Avalonia.Input.MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }
            void Key(Key key, KeyModifiers with = KeyModifiers.None)
            {
                editor.OnKey(new KeyEventArgs { Key = key, KeyModifiers = with }, true);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.Single(Panes());

            // The new list is the one that steps come to.
            Press(Named<Button>("Add branch"));
            Assert.Equal(["Main", "Branch 1"], Panes().Select(p => p.BranchName));
            AddStep(w, "Mouse", "Mouse click");
            AddStep(w, "Wait", "Wait");
            // Main got the line that starts it, and the top of the list tells where.
            Assert.Equal((StepKind.Fork, "Branch 1"), (macro.Steps[3].Kind, macro.Steps[3].Branch));
            Assert.Contains(Panes()[1].GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "starts on line 4 of Main");
            Assert.Equal((4, "Click Wait"), (macro.Steps.Count, string.Join(' ', macro.Branches![0].Steps.Select(s => s.Kind))));
            Assert.True(macro.StartsByFork(macro.Branches[0]));
            Shot(w, "400-branches");

            // Without its line the branch does not play, and the top of it says so.
            Panes()[0].Select([3]);
            Press(Panes()[0].List, new Point(200, 152));
            Key(Avalonia.Input.Key.Delete);
            Assert.DoesNotContain(macro.Steps, s => s.Kind == StepKind.Fork);
            Assert.Empty(macro.Reached());
            Assert.Contains(Panes()[1].GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "no step starts this");
            Key(Avalonia.Input.Key.Z, KeyModifiers.Control);
            Assert.Single(macro.Reached());

            // A click in the first list takes the steps there again, and only one list has something selected.
            Press(Panes()[0].List, new Point(200, 20));
            Assert.Equal([0], Panes()[0].Selected);
            Assert.Empty(Panes()[1].Selected);
            AddStep(w, "Macro", "Start branch", d =>
            {
                Assert.Equal("Branch 1", d.Step.Branch);
                Shot(d, "401-fork");
                d.Step.Branch = "Clicks";
            });
            Assert.Equal(["Branch 1", "Clicks"], macro.Branches!.Select(b => b.Name));
            Assert.True(macro.StartsByFork(macro.Branches[1]) && macro.Steps[1].Kind == StepKind.Fork);
            Assert.Equal(3, Panes().Length);
            Shot(w, "402-fork-list");

            // One undo takes the step and its branch.
            Key(Avalonia.Input.Key.Z, KeyModifiers.Control);
            Assert.Equal((4, 1, 2), (macro.Steps.Count, macro.Branches!.Count, Panes().Length));
            Key(Avalonia.Input.Key.Y, KeyModifiers.Control);
            Assert.Equal((5, 2, 3), (macro.Steps.Count, macro.Branches!.Count, Panes().Length));

            // The Fork step follows the branch to its new name. A name that is taken is not.
            var box = Panes()[2].GetVisualDescendants().OfType<TextBox>().Single();
            box.Focus();
            box.Text = "Branch 1";
            Panes()[0].TakeFocus();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(("Clicks", "Clicks"), (macro.Branches![1].Name, box.Text));
            box.Focus();
            box.Text = "Presses";
            Panes()[0].TakeFocus();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(("Presses", "Presses"), (macro.Branches![1].Name, macro.Steps[1].Branch));

            // Steps go from one list to another with cut and paste.
            Press(Panes()[1].List, new Point(200, 20));
            Key(Avalonia.Input.Key.X, KeyModifiers.Control);
            Press(Panes()[2].List, new Point(100, 200));
            Key(Avalonia.Input.Key.V, KeyModifiers.Control);
            Assert.Equal(("Wait", "Click"), (string.Join(' ', macro.Branches![0].Steps.Select(s => s.Kind)), string.Join(' ', macro.Branches[1].Steps.Select(s => s.Kind))));

            // The line between two lists moves.
            var between = w.GetVisualDescendants().OfType<GridSplitter>().First();
            double wide = Panes()[0].Bounds.Width;
            var from = between.TranslatePoint(new Point(4, 100), w)!.Value;
            w.MouseDown(from, Avalonia.Input.MouseButton.Left);
            w.MouseMove(from + new Vector(20, 0));
            w.MouseMove(from + new Vector(60, 0));
            w.MouseUp(from + new Vector(60, 0), Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.InRange(Panes()[0].Bounds.Width, wide + 30, wide + 70);

            Named<ToggleButton>("Block mode").IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.All(Panes(), p => Assert.True(p.Blocks.IsVisible));
            Shot(w, "403-fork-blocks");
            Named<ToggleButton>("Block mode").IsChecked = false;

            // The line that starts a branch goes with it, and undo brings both back.
            Press(w.GetVisualDescendants().OfType<Button>().Last(b => AutomationProperties.GetName(b) == "Remove this branch"));
            Assert.Equal(2, Panes().Length);
            Assert.DoesNotContain(macro.Steps, s => s.Branch == "Presses");
            Assert.Null(MacroBlocks.Problem(macro));
            Key(Avalonia.Input.Key.Z, KeyModifiers.Control);
            Assert.Equal((3, StepKind.Click), (Panes().Length, macro.Branches![1].Steps[0].Kind));

            foreach (string name in new[] { "Wait for a branch to end", "Stop a branch", "Catch failures", "Start another macro beside this one", "Stop another macro", "Write to the log" })
            {
                var d = new StepDialog(model, Choice(name).Make(), name, ["help"], macro.Steps, isNew: true, new(["Main", "Presses"], "Main", "Branch 2"));
                d.Show();
                Shot(d, "404-" + name.Replace(' ', '-').ToLowerInvariant());
                if (name == "Wait for a branch to end") Assert.Equal("Presses", d.Step.Branch);
                d.Close();
            }
        }
        finally
        {
            w.Close();
            File.Delete(Paths.Config);
        }
    }
}
