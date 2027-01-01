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
            Assert.Equal((3, "Click Wait"), (macro.Steps.Count, string.Join(' ', macro.Branches![0].Steps.Select(s => s.Kind))));
            Assert.False(macro.StartsByFork(macro.Branches[0]));
            Shot(w, "400-branches");

            // A click in the first list takes the steps there again, and only one list has something selected.
            Press(Panes()[0].List, new Point(200, 20));
            Assert.Equal([0], Panes()[0].Selected);
            Assert.Empty(Panes()[1].Selected);
            AddStep(w, "Macro", "Fork (start a branch)", d =>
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
            Assert.Equal((3, 1, 2), (macro.Steps.Count, macro.Branches!.Count, Panes().Length));
            Key(Avalonia.Input.Key.Y, KeyModifiers.Control);
            Assert.Equal((4, 2, 3), (macro.Steps.Count, macro.Branches!.Count, Panes().Length));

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

            // Without its branch the Fork step is told to be wrong, and undo brings the branch back.
            Press(w.GetVisualDescendants().OfType<Button>().Last(b => AutomationProperties.GetName(b) == "Remove this branch"));
            Assert.Equal(2, Panes().Length);
            Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.StartsWith("Main: Line 2 needs the branch \"Presses\"") == true);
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
