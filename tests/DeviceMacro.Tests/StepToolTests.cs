using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using static DeviceMacro.Tests.UiTests;

namespace DeviceMacro.Tests;

/// <summary>Steps that are off, groups, stops for Debug, playing a part, find and replace, and the check.</summary>
public class StepToolTests
{
    static MacroStep Key(string k, bool off = false) => new() { Kind = StepKind.KeyPress, Key = k, Off = off ? true : null };
    static MacroStep Kind(StepKind k) => new() { Kind = k };
    static MacroStep Group(string name, bool off = false) => new() { Kind = StepKind.Group, Text = name, Color = "#3CCB7F", Off = off ? true : null };
    static MacroStep Var(string name, string value) => new() { Kind = StepKind.CreateVariable, Variable = name, Text = value };

    static async Task<List<string>> Played(Macro m)
    {
        var input = new FakeInput();
        string? error = null;
        using var player = new MacroPlayer(input);
        player.Failed += (_, why) => error = why;
        player.Press("x", m);
        await Wait.Until(() => player.Running.Count == 0, "the end");
        Assert.Null(error);
        return [.. input.Log.Where(l => l[0] == '+').Select(l => l[4..])];
    }

    [Fact]
    public async Task Steps_that_are_off_are_not_played()
    {
        List<MacroStep> steps = [Key("KeyA"), Key("KeyB", true), new() { Kind = StepKind.Repeat, Count = 3, Off = true }, Key("KeyC"), Kind(StepKind.EndRepeat), Group("Log in", true), Key("KeyD"), Kind(StepKind.EndGroup), Key("KeyE")];
        var m = new Macro { Id = "m", Steps = steps };
        Assert.Equal(["A", "E"], await Played(m));
        Assert.Equal([false, true, true, true, true, true, true, true, false], MacroBlocks.Off(steps));
        // The others keep their lines, and nothing that is off can be wrong.
        Assert.Equal(steps.Count, m.AsPlayed().Steps.Count);
        Assert.Same(steps[8], m.AsPlayed().Steps[8]);
        m.Steps = [Key("KeyA"), new() { Kind = StepKind.GoToLabel, Label = "none", Off = true }];
        Assert.Null(MacroBlocks.Problem(m));
        Assert.Equal("0ms", $"{MacroTime.Of(new() { Steps = [new() { Kind = StepKind.Wait, Ms = 5000, Off = true }] }, _ => null)}");
        var plain = new Macro { Steps = [Key("KeyA")] };
        Assert.Same(plain, plain.AsPlayed());
    }

    [Fact]
    public async Task A_group_only_keeps_steps_together()
    {
        List<MacroStep> steps = [Group("One"), new() { Kind = StepKind.IfVariable, Variable = "x", Test = TextTest.Empty }, Key("KeyA"), Kind(StepKind.Else), Key("KeyB"), Kind(StepKind.EndIf), Kind(StepKind.EndGroup), Key("KeyC")];
        Assert.Null(MacroBlocks.Problem(steps));
        Assert.Equal([0, 1, 2, 1, 2, 1, 0, 0], MacroBlocks.Depths(steps));
        Assert.Equal(6, MacroBlocks.EndOf(steps, MacroBlocks.Partners(steps), 0));
        Assert.Contains("C", await Played(new() { Id = "m", Steps = steps }));
        // A selection that would cut a block takes all of it.
        Assert.Equal((1, 5), MacroBlocks.Whole(steps, 2, 4));
        Assert.Equal((2, 2), MacroBlocks.Whole(steps, 2, 2));
        Assert.Equal((0, 7), MacroBlocks.Whole(steps, 5, 7));
        Assert.Contains("has no end", MacroBlocks.Problem([Group("x"), Key("KeyA")]));
        // A new name goes to its end too.
        var now = MacroBlocks.Replace(steps, steps[0], new() { Kind = StepKind.Group, Text = "Two", Color = "#EF5350" });
        Assert.Equal(("Two", "#EF5350"), (now[6].Text, now[6].Color));
    }

    [Fact]
    public async Task A_macro_can_begin_from_the_middle()
    {
        List<MacroStep> steps = [Key("KeyA"), new() { Kind = StepKind.Repeat, Count = 2 }, Key("KeyB"), new() { Kind = StepKind.IfVariable, Variable = "x", Text = "never" }, Key("KeyC"), Kind(StepKind.Else), Key("KeyD"), Kind(StepKind.EndIf), Kind(StepKind.EndRepeat), Key("KeyE")];
        Assert.Equal(["C", "B", "D", "E"], await Played(new() { Id = "m", Steps = steps, StartAt = 4 }));
        Assert.Equal(["E"], await Played(new() { Id = "m", Steps = steps, StartAt = 9 }));
    }

    [Fact]
    public async Task Debug_goes_on_to_the_marked_step()
    {
        using var player = new MacroPlayer(new FakeInput());
        var d = new MacroDebugger { Stops = new HashSet<int> { 2 } };
        player.Press("s", new() { Id = "m", Steps = [Key("KeyA"), Key("KeyB"), Key("KeyC"), Key("KeyD")] }, options: new RecorderSettings().DebugOptions(d));
        async Task Waits(int i) => await Wait.Until(() => player.IsPaused("s") && d.Now is { Doing: false, At: { } at } && at.Index == i, $"the stop at {i}");
        await Waits(0);
        player.Pause("s", false);
        await Waits(2);
        // From there one step at a time again.
        player.Step("s");
        await Waits(3);
        player.Pause("s", false);
        await Wait.Until(() => d.Now.Ended, "the end");
    }

    [Fact]
    public void The_check_lists_everything()
    {
        var m = new Macro
        {
            Steps =
            [
                Kind(StepKind.FindImage), new() { Kind = StepKind.Sound, Target = "gone.wav" }, new() { Kind = StepKind.Sound, Target = "{file}" }, new() { Kind = StepKind.RunMacro, MacroId = "x" },
                new() { Kind = StepKind.Repeat }, Key("KeyA"), Kind(StepKind.EndRepeat), new() { Kind = StepKind.GoToLabel, Label = "a" }, new() { Kind = StepKind.Repeat, Count = 2 }, Kind(StepKind.EndRepeat),
                new() { Kind = StepKind.Url, Target = "", Off = true }, new() { Kind = StepKind.Repeat }, Kind(StepKind.LeaveRepeat), Kind(StepKind.EndRepeat)
            ]
        };
        var all = MacroCheck.Of(m, _ => null, _ => false);
        Assert.Equal([0, 1, 3, 7, 4, 8], all.Select(p => p.Line));
        Assert.Equal("No image is chosen on line 1.", all[0].Text);
        Assert.Equal([false, false, false, false, true, true], all.Select(p => p.Note));
        Assert.Contains("never ends", all[4].Text);
        // Without looking at the files.
        Assert.DoesNotContain(MacroCheck.Of(m, _ => null), p => p.Line == 1);
        m.Steps = [new() { Kind = StepKind.Label, Label = "a" }, Key("KeyA"), new() { Kind = StepKind.GoToLabel, Label = "a" }];
        Assert.Contains("for ever", MacroCheck.Of(m, _ => null).Single().Text);
        // Files of an opened program count only with a folder.
        m.Steps = [new() { Kind = StepKind.Launch, Target = "notepad" }, new() { Kind = StepKind.Launch, Target = "C:\\x\\y.exe" }];
        Assert.Equal([1], MacroCheck.Of(m, _ => null, _ => false).Select(p => p.Line));
    }

    [Fact]
    public void Everything_alike_is_changed_at_once()
    {
        var repeat = new MacroStep { Kind = StepKind.Repeat, If = new() { Kind = StepKind.IfText, Texts = ["Old name", "x"] } };
        Assert.Equal(["New name", "x"], StepReplace.Text(repeat, "old", "New")!.If!.Texts);
        Assert.Equal(["Old name", "x"], repeat.If.Texts);
        Assert.Null(StepReplace.Text(repeat, "old", "New", true));
        Assert.Null(StepReplace.Text(Key("KeyA"), "a", "b"));
        var calc = new MacroStep { Kind = StepKind.Click, Numbers = new() { ["X"] = "{count} + 1" }, Words = new() { ["Key"] = "{count}" } };
        Assert.Equal(("{n} + 1", "{n}"), (StepReplace.Text(calc, "count", "n")!.Numbers!["X"], StepReplace.Text(calc, "count", "n")!.Words!["Key"]));
        Assert.Equal(["ControlLeft", "KeyZ"], StepReplace.Key(new() { Shortcut = ["ControlLeft", "KeyA"] }, "KeyA", "KeyZ")!.Shortcut);
        Assert.Null(StepReplace.Color(new() { Color = "#00FF00" }, "#ff0000", "#0000FF"));
        Assert.Equal("#0000FF", StepReplace.Color(new() { Color = "#FF0000" }, "#ff0000", "#0000FF")!.Color);
        Assert.Equal(("b", null), (StepReplace.Image(new() { Image = "a", Frame = [1, 2, 3, 4] }, "a", "b")!.Image, StepReplace.Image(new() { Image = "a", Frame = [1, 2, 3, 4] }, "a", "b")!.Frame));
    }

    static string Image()
    {
        var pixels = new byte[60 * 30 * 4];
        for (int i = 0; i < 60 * 30; i++) (pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2]) = ((byte)(i % 60 * 4), (byte)(i / 60 * 8), 200);
        return new Picture(60, 30, pixels).ToText();
    }

    internal static (Window Window, AppModel Model, MacroEditor Editor, StepsPane Pane) Open(Macro macro, bool blocks = false)
    {
        File.Delete(Paths.Config);
        var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        model.Config.Recorder.Blocks = blocks;
        model.Config.Macros.Add(macro);
        var editor = new MacroEditor(model, macro);
        var w = new Window { Width = 1390, Height = 800, Content = editor };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        return (w, model, editor, w.GetVisualDescendants().OfType<StepsPane>().First());
    }

    static List<MacroStep> Many() =>
    [
        new() { Kind = StepKind.Launch, Target = "game.exe" }, Group("Collect the ore"), new() { Kind = StepKind.IfImage, Image = Image() }, new() { Kind = StepKind.Click, X = 812, Y = 440 }, Kind(StepKind.EndIf),
        new() { Kind = StepKind.Wait, Ms = 1500 }, new() { Kind = StepKind.EndGroup, Text = "Collect the ore", Color = "#3CCB7F" }, new() { Kind = StepKind.WaitPixel, X = 5, Y = 6, Color = "#FF8800" },
        new() { Kind = StepKind.FindImage }, Key("KeyA"), Key("KeyB")
    ];

    [AvaloniaFact]
    public void Steps_are_turned_off_and_grouped_in_the_editor()
    {
        var (w, model, editor, pane) = Open(new() { Id = "m", Name = "Collect ore", Steps = Many() });
        using var _ = model;
        try
        {
            void Do(Key k) { editor.OnKey(new() { RoutedEvent = InputElement.KeyDownEvent, Key = k, KeyModifiers = KeyModifiers.Control }, true); Dispatcher.UIThread.RunJobs(); }
            pane.Select([7]);
            Do(Avalonia.Input.Key.B);
            Assert.True(editor.Macro.Steps[7].Breakpoint);
            // From the end of the IF to its beginning.
            pane.Select([4]);
            Do(Avalonia.Input.Key.D);
            Assert.True(editor.Macro.Steps[2].Off);
            Assert.Null(editor.Macro.Steps[3].Off);
            Shot(w, "m600-step-tools");
            Do(Avalonia.Input.Key.D);
            Assert.DoesNotContain(editor.Macro.Steps, s => s.Off == true);
            // A step of a block that is off comes back with the block.
            pane.Select([2]);
            Do(Avalonia.Input.Key.D);
            pane.Select([3]);
            Do(Avalonia.Input.Key.D);
            Assert.DoesNotContain(editor.Macro.Steps, s => s.Off == true);
            Do(Avalonia.Input.Key.Z);
            Assert.True(editor.Macro.Steps[2].Off);

            pane.Select([9, 10]);
            Do(Avalonia.Input.Key.G);
            var d = (StepDialog)w.OwnedWindows.Last();
            Shot(d, "m601-group-window");
            d.GetVisualDescendants().OfType<TextBox>().First().Text = "Keys";
            Dispatcher.UIThread.RunJobs();
            Press(d.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "OK"));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([StepKind.Group, StepKind.KeyPress, StepKind.KeyPress, StepKind.EndGroup], editor.Macro.Steps.Skip(9).Select(s => s.Kind));
            Assert.Equal("Keys", editor.Macro.Steps[^1].Text);
            Assert.NotEqual("#3CCB7F", editor.Macro.Steps[^1].Color);
            pane.Fold(editor.Macro.Steps[1], true);
            Dispatcher.UIThread.RunJobs();
            Shot(w, "m602-closed-group");

            var menu = (MenuFlyout)pane.List.ContextFlyout!;
            menu.ShowAt(pane.List);
            Dispatcher.UIThread.RunJobs();
            var items = menu.Items.OfType<MenuItem>().Select(i => i.Header as string).ToList();
            Assert.Contains("Play from here", items);
            Assert.Contains("Take the group away, keep its steps", items);
            menu.Hide();
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void The_check_and_replace_windows_open()
    {
        var (w, model, editor, pane) = Open(new() { Id = "m", Name = "Collect ore", Steps = Many() });
        using var _ = model;
        try
        {
            var check = w.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "1 problem");
            Press(check);
            Dispatcher.UIThread.RunJobs();
            for (int i = 0; i < 100 && w.OwnedWindows.Count == 0; i++) { Thread.Sleep(10); Dispatcher.UIThread.RunJobs(); }
            var list = w.OwnedWindows.OfType<ProblemsWindow>().Single();
            Shot(list, "m603-check");
            Press(list.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "No image is chosen on line 9."));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([8], pane.Selected);

            editor.OnKey(new() { RoutedEvent = InputElement.KeyDownEvent, Key = Avalonia.Input.Key.H, KeyModifiers = KeyModifiers.Control }, true);
            Dispatcher.UIThread.RunJobs();
            var d = w.OwnedWindows.OfType<ReplaceWindow>().Single();
            TextBox Box(string name) => d.GetVisualDescendants().OfType<TextBox>().Single(b => AutomationProperties.GetName(b) == name);
            Box("Find").Text = "ore";
            Box("Replace with").Text = "gold";
            Dispatcher.UIThread.RunJobs();
            Shot(d, "m604-replace");
            var what = d.GetVisualDescendants().OfType<ComboBox>().First();
            what.SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs();
            Shot(d, "m605-replace-image");
            what = d.GetVisualDescendants().OfType<ComboBox>().First();
            what.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            d.GetVisualDescendants().OfType<ComboBox>().Last().SelectedIndex = InputKeys.All.Index().First(k => k.Item.Id == "KeyZ").Index;
            Dispatcher.UIThread.RunJobs();
            Press(d.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Replace all"));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("KeyZ", editor.Macro.Steps[9].Key);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void Block_mode_has_groups_and_a_small_map()
    {
        var steps = Many();
        steps.InsertRange(7, Enumerable.Range(0, 12).Select(i => Key("KeyC")));
        steps[9].Off = true;
        steps[7].Breakpoint = true;
        var (w, model, editor, pane) = Open(new() { Id = "m", Name = "Collect ore", Steps = steps }, true);
        using var _ = model;
        try
        {
            w.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
            var b = pane.Blocks;
            Assert.True(b.Overview.IsVisible);
            Shot(w, "m606-blocks-groups");
            Assert.Null(b.Map.Find(6));
            Assert.Equal((1, 6), b.Map.Groups.Single());
            // A click goes there.
            var last = b.Map.Find(steps.Count - 1)!.Value;
            var at = b.Overview.PlaceOf(new(last.X + 100, last.Y + 60));
            var onWindow = b.Overview.TranslatePoint(at, w)!.Value;
            w.MouseDown(onWindow, Avalonia.Input.MouseButton.Left);
            w.MouseUp(onWindow, Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            var now = b.PlaceOf(last.X + 100, last.Y + 60);
            Assert.InRange(now.X, b.Bounds.Width / 2 - 3, b.Bounds.Width / 2 + 3);
            Assert.InRange(now.Y, b.Bounds.Height / 2 - 3, b.Bounds.Height / 2 + 3);
            // A closed group is one box, and what is added after it is not inside.
            pane.Fold(steps[1], true);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(b.Map.Find(2));
            Assert.Equal(1, b.Map.Shown(3));
            Assert.Equal(7, MacroMap.Insert(steps, 1, BlockPort.Next, [Kind(StepKind.Comment)]).FindIndex(s => s.Kind == StepKind.Comment));
            editor.AddRecorded([Kind(StepKind.PasteClipboard)]);
            Assert.Equal(7, editor.Macro.Steps.FindIndex(s => s.Kind == StepKind.PasteClipboard));
            b.ShowAll();
            Shot(w, "m607-blocks-closed");
        }
        finally { w.Close(); }
    }
}
