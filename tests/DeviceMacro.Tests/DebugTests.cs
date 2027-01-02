using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class DebugTests
{
    const string Slot = "recorder:m";
    static MacroStep Key(string k, StepKind kind = StepKind.KeyPress) => new() { Kind = kind, Key = k };
    static MacroStep Count() => new() { Kind = StepKind.Calculate, Variable = "n", Text = "{n} + 1" };
    static MacroStep Make(string name, string value) => new() { Kind = StepKind.CreateVariable, Variable = name, Text = value };

    static async Task Waits(MacroPlayer p, MacroDebugger d, int index, string macro = "m") =>
        await Wait.Until(() => p.IsPaused(Slot) && d.Now is { Doing: false, At: { } at } && at.Index == index && at.Macro == macro, $"the stop before {macro} {index}");

    [Fact]
    public async Task A_debugged_macro_does_one_step_at_a_time_through_loops_and_other_macros()
    {
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        player.Library = new Dictionary<string, Macro> { ["o"] = new() { Id = "o", Name = "Other", Steps = [Key("KeyO")] } };
        var d = new MacroDebugger();
        var steps = new List<MacroStep>
        {
            Make("n", "0"), new() { Kind = StepKind.Comment, Text = "x" }, new() { Kind = StepKind.Repeat, Count = 2 }, Count(), new() { Kind = StepKind.EndRepeat }, new() { Kind = StepKind.RunMacro, MacroId = "o" },
            new() { Kind = StepKind.IfVariable, Variable = "n", Text = "9" }, Key("KeyA"), new() { Kind = StepKind.Else }, Key("KeyB"), new() { Kind = StepKind.EndIf }, Key("KeyC")
        };
        player.Press(Slot, new() { Id = "m", Steps = steps }, options: new RecorderSettings { Repeat = 0, BlockKeyboard = true }.DebugOptions(d));
        await Waits(player, d, 0);
        Assert.Null(player.Variables.Get("n"));
        foreach (int next in new[] { 2, 3, 4, 3, 4, 5 })
        {
            player.Step(Slot);
            await Waits(player, d, next);
        }
        Assert.Equal("2", player.Variables.Get("n"));
        player.Step(Slot);
        await Waits(player, d, 0, "o");
        Assert.Empty(input.Log);
        player.Step(Slot);
        await Waits(player, d, 6);
        Assert.Equal(["+KeyO", "-KeyO"], input.Log);
        // The false IF goes to what is after ELSE.
        player.Step(Slot);
        await Waits(player, d, 9);
        player.Step(Slot);
        await Waits(player, d, 11);
        player.Step(Slot);
        // Once, whatever the settings say.
        await Wait.Until(() => d.Now.Ended && player.Running.Count == 0, "the end");
        Assert.Equal((false, null), (d.Now.Stopped, d.Now.Error));
        Assert.Equal(["+KeyO", "-KeyO", "+KeyB", "-KeyB", "+KeyC", "-KeyC"], input.Log);
    }

    [Fact]
    public async Task A_debugged_macro_goes_through_the_lines_and_until_a_condition_is_so()
    {
        using var player = new MacroPlayer(new FakeInput());
        var d = new MacroDebugger();
        var steps = new List<MacroStep>
        {
            Make("n", "0"), new() { Kind = StepKind.Repeat, Each = true, Variable = "line", Text = "a\nb" }, Count(), new() { Kind = StepKind.EndRepeat },
            new() { Kind = StepKind.Repeat, Until = true, If = new() { Kind = StepKind.IfVariable, Variable = "n", Text = "4" } }, Count(), new() { Kind = StepKind.EndRepeat }, Make("end", "1")
        };
        player.Press(Slot, new() { Id = "m", Steps = steps }, options: new RecorderSettings().DebugOptions(d));
        await Waits(player, d, 0);
        foreach (var (next, n, line) in new[] { (1, "0", null), (2, "0", "a"), (3, "1", "a"), (2, "1", "b"), (3, "2", "b"), (4, "2", "b"), (5, "2", "b"), (6, "3", "b"), (5, "3", "b"), (6, "4", "b"), (7, "4", "b") })
        {
            player.Step(Slot);
            await Waits(player, d, next);
            Assert.Equal((n, line), (player.Variables.Get("n"), player.Variables.Get("line")));
        }
        player.Step(Slot);
        await Wait.Until(() => d.Now.Ended, "the end");
        Assert.Null(d.Now.Error);
    }

    [Fact]
    public async Task Resume_plays_on_until_a_pause_and_from_there_one_step_at_a_time_again()
    {
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var d = new MacroDebugger();
        player.Press(Slot, new() { Id = "m", Steps = [Key("KeyW", StepKind.KeyDown), Key("KeyA"), new() { Kind = StepKind.Wait, Ms = 700 }, Key("KeyB"), Key("KeyC")] }, options: new RecorderSettings().DebugOptions(d));
        await Waits(player, d, 0);
        player.Step(Slot);
        await Waits(player, d, 1);
        // What it holds is up while it waits.
        await Wait.Until(() => input.Log.SequenceEqual(["+KeyW", "-KeyW"]), "the key to come up");
        player.Pause(Slot, false);
        await Wait.Until(() => d.Now is { Doing: true, At.Index: 2 }, "the wait");
        player.Pause(Slot, true);
        Assert.True(player.IsPaused(Slot) && d.Now.Doing);
        player.Step(Slot);
        await Waits(player, d, 3);
        Assert.DoesNotContain("+KeyB", input.Log);
        player.StopSlot(Slot);
        await Wait.Until(() => d.Now.Ended, "the stop");
        Assert.True(d.Now is { Stopped: true, Doing: false, At.Index: 3 });
        Assert.DoesNotContain("+KeyB", input.Log);
        Assert.Equal(input.Log.Count(l => l == "+KeyW"), input.Log.Count(l => l == "-KeyW"));
    }

    [Fact]
    public async Task A_sound_plays_on_between_the_steps_and_a_real_pause_makes_it_quiet()
    {
        var sounds = new Gates();
        using var player = new MacroPlayer(new FakeInput()) { Sounds = sounds };
        var d = new MacroDebugger();
        player.Press(Slot, new() { Id = "m", Steps = [new() { Kind = StepKind.Sound, Target = "a.wav" }, new() { Kind = StepKind.Wait, Ms = 60_000 }] }, options: new RecorderSettings().DebugOptions(d));
        await Waits(player, d, 0);
        player.Step(Slot);
        await Waits(player, d, 1);
        Assert.False(sounds.Gate!.On);
        player.Step(Slot);
        await Wait.Until(() => d.Now.Doing, "the wait");
        player.Pause(Slot, true);
        Assert.True(sounds.Gate.On);
        player.Step(Slot);
        Assert.False(sounds.Gate.On);
        player.StopSlot(Slot);
    }

    sealed class Gates : ISoundPlayer
    {
        public PauseGate? Gate;
        public Task Play(string file, int volume, CancellationToken stop = default, PauseGate? pause = null, string? only = null, SoundShape? shape = null)
        {
            Gate = pause;
            return Task.Delay(Timeout.Infinite, stop);
        }
        public void Stop() { }
    }

    [Fact]
    public void The_window_goes_to_a_corner_that_the_macro_does_not_use()
    {
        var area = new PixelRect(0, 0, 1920, 1040);
        var size = new PixelSize(500, 400);
        Assert.Equal(new(1412, 8), DebugWindow.Corner(area, size, []));
        Assert.Equal(new(1412, 632), DebugWindow.Corner(area, size, [(1500, 100)]));
        Assert.Equal(new(8, 8), DebugWindow.Corner(area, size, [(1500, 100), (1500, 900)]));
    }

    [AvaloniaFact]
    public async Task The_debug_window_shows_the_steps_and_the_variables()
    {
        File.Delete(Paths.Config);
        var settle = ScreenPick.Settle;
        ScreenPick.Settle = TimeSpan.FromMilliseconds(1);
        try
        {
            var input = new FakeInput();
            using var model = UiTests.Model(input, new FakeDesktop(), new FakeWatcher());
            PlayingBar? top = null;
            PlayingBar.Watch(model, b => top = b);
            var macro = new Macro
            {
                Id = "m", Name = "Count and type",
                Steps = [Make("name", "Steve"), Make("n", "1"), new() { Kind = StepKind.Repeat, Count = 3 }, Count(), new() { Kind = StepKind.Text, Text = "{name} {n}" }, new() { Kind = StepKind.EndRepeat },
                    new() { Kind = StepKind.SetVariable, Variable = "missing", Text = "x" }]
            };
            model.Config.Macros.Add(macro);
            var editor = new MacroEditor(model, macro);
            var w = new Window { Width = 1390, Height = 760, Content = editor };
            w.Show();
            Dispatcher.UIThread.RunJobs();
            async Task Until(Func<bool> what, string text) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return what(); }, text);
            void Press(Button b) { b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
            var debug = w.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Debug");
            Press(debug);
            await Until(() => editor.Debugging != null && model.Recorder.IsPaused("m"), "the window");
            var window = editor.Debugging!;
            string[] Texts() => [.. window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "")];
            BigButton Big(string text) => window.GetVisualDescendants().OfType<BigButton>().Single(b => b.Text == text);
            int Marked() => w.GetVisualDescendants().OfType<StepRow>().Where(r => r.Mark == RowMark.Next).Select(r => r.FindAncestorOfType<ListBoxItem>()!).Select(i => ((ListBox)i.Parent!).IndexFromContainer(i)).DefaultIfEmpty(-1).Single();
            await Until(() => Texts().Any(t => t.StartsWith("Next: 1.")), "the first step");
            Assert.Equal((false, "F11"), (debug.IsEnabled, Big("STEP").Shortcut));
            Assert.Equal(3, Texts().Count(t => t == "no value yet"));

            int seen = 0;
            async Task Step(int next)
            {
                if (seen++ % 2 == 0) Press(Big("STEP"));
                else model.OnHotKey(HotKeys.Use.Step);
                await Until(() => Texts().Any(t => t.StartsWith($"Next: {next}.")) && Marked() == next - 1 && Big("STEP").IsEnabled, $"step {next}");
            }
            await Step(2);
            await Step(3);
            await Step(4);
            await Step(5);
            Assert.Contains("2", Texts());
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "2" && t.Foreground == BigButton.Orange);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Steve" && t.Foreground != BigButton.Orange);
            UiTests.Shot(window, "220-debug");
            UiTests.Shot(w, "221-debug-editor");
            // The bar at the top would only repeat the buttons.
            Assert.Null(top);

            Press(Big("RESUME"));
            await Until(() => Texts().Any(t => t.StartsWith("Failed: 7.")), "the failure");
            Assert.Contains("There is no variable \"missing\" yet.", Texts());
            Assert.Contains("4", Texts());
            Assert.Equal(6, Marked());
            UiTests.Shot(window, "222-debug-failed");
            await Until(() => debug.IsEnabled, "the end");
            Press(Big("CLOSE"));
            Assert.Equal((null, -1), (editor.Debugging, Marked()));

            // Again, and closing the macro takes the window along.
            Press(debug);
            await Until(() => editor.Debugging != null, "the window again");
            Press(w.GetVisualDescendants().OfType<BigButton>().Single(b => b.Text == "STOP"));
            await Until(() => editor.Debugging!.Debugger.Now.Stopped, "the stop");
            w.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.Null(editor.Debugging);
        }
        finally { ScreenPick.Settle = settle; File.Delete(Paths.Config); }
    }
}
