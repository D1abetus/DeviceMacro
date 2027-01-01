using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using MouseButton = DeviceMacro.Core.MouseButton;

namespace DeviceMacro.Tests;

public class PausedTests
{
    const string Slot = "recorder:m";
    static readonly PlayOptions Once = new(1, 1, false, false, false, false, ["F10"]);
    static MacroStep Wait_(int ms) => new() { Kind = StepKind.Wait, Ms = ms };
    static MacroStep Key(string k, StepKind kind = StepKind.KeyPress) => new() { Kind = kind, Key = k };

    [Fact]
    public async Task A_paused_macro_goes_on_in_the_middle_of_a_wait_and_holds_its_keys_again()
    {
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        player.Press(Slot, new() { Id = "m", Steps = [Key("KeyW", StepKind.KeyDown), Wait_(700), Key("KeyE"), Key("KeyW", StepKind.KeyUp)] }, options: Once);
        await Wait.Until(() => input.Log.Contains("+KeyW"), "the start");
        await Task.Delay(100);
        player.Pause(Slot, true);
        Assert.True(player.IsPaused(Slot) && player.Running.Single().Paused);
        await Wait.Until(() => input.Log.SequenceEqual(["+KeyW", "-KeyW"]), "the key to come up");
        // Longer than all that was left.
        await Task.Delay(900);
        Assert.Equal(2, input.Log.Count);
        var left = System.Diagnostics.Stopwatch.StartNew();
        player.Pause(Slot, false);
        await Wait.Until(() => player.Running.Count == 0, "the end");
        Assert.InRange(left.ElapsedMilliseconds, 300, 5000);
        Assert.Equal(["+KeyW", "-KeyW", "+KeyW", "+KeyE", "-KeyE", "-KeyW"], input.Log);

        // Stopped during the pause: nothing is pressed any more.
        input.Log.Clear();
        player.Press(Slot, new() { Id = "m", Steps = [Key("KeyW", StepKind.KeyDown), Wait_(60_000)] }, options: Once);
        await Wait.Until(() => input.Log.Count == 1, "the start");
        player.Pause(Slot, true);
        await Wait.Until(() => input.Log.Count == 2, "the key to come up");
        player.StopSlot(Slot);
        await Wait.Until(() => player.Running.Count == 0, "the end");
        Assert.Equal(["+KeyW", "-KeyW"], input.Log);
    }

    [Fact]
    public async Task A_paused_macro_blocks_nothing_and_its_time_limits_stand_still()
    {
        var (input, watcher) = (new FakeInput(), new FakeWatcher());
        using var player = new MacroPlayer(input) { Watcher = watcher, Desktop = new FakeDesktop() };
        var blocks = Once with { BlockKeyboard = true, OtherKeys = ["F8"] };
        player.Press(Slot, new() { Id = "m", Steps = [new() { Kind = StepKind.WaitWindow, Target = "nothing", TimeoutMs = 600, GoOn = true }, Key("KeyE")] }, options: blocks);
        await Wait.Until(() => watcher.Count == 1, "the block");
        Assert.True(watcher.Key("KeyA", true));
        Assert.False(watcher.Key("F8", true) || watcher.Key("F10", true));
        player.Pause(Slot, true);
        Assert.False(watcher.Key("KeyB", true));
        // It never went down for other programs.
        Assert.True(watcher.Key("KeyA", false));
        await Task.Delay(1000);
        Assert.Empty(input.Log);
        player.Pause(Slot, false);
        Assert.True(watcher.Key("KeyC", true));
        await Wait.Until(() => input.Log.Contains("-KeyE"), "the time to run out");
    }

    [Fact]
    public async Task A_pause_takes_the_sheet_away_and_brings_it_back_with_the_time_that_was_left()
    {
        var limits = new List<int>();
        bool shown = false;
        var drawn = new TaskCompletionSource<Area?>();
        var desk = new FakeDesktop
        {
            Draws = async (ms, stop) =>
            {
                lock (limits) limits.Add(ms);
                shown = true;
                try { return await drawn.Task.WaitAsync(stop); }
                finally { shown = false; }
            }
        };
        var input = new FakeInput();
        using var player = new MacroPlayer(input) { Desktop = desk };
        string? failed = null;
        player.Failed += (_, why) => failed = why;
        player.Press(Slot, new() { Id = "m", Steps = [new() { Kind = StepKind.ReadText, Area = SearchArea.Drawn, TimeoutMs = 60_000, GoOn = true }, Key("KeyE")] }, options: Once);
        await Wait.Until(() => shown, "the sheet");
        await Task.Delay(100);
        player.Pause(Slot, true);
        await Wait.Until(() => !shown, "the sheet to go");
        await Task.Delay(200);
        Assert.Single(limits);
        Assert.Empty(input.Log);
        player.Pause(Slot, false);
        await Wait.Until(() => shown, "the sheet to come back");
        Assert.Equal(60_000, limits[0]);
        Assert.InRange(limits[1], 40_000, 59_950);
        // Giving up is not a pause, so it is not asked again.
        drawn.SetResult(null);
        await Wait.Until(() => player.Running.Count == 0, "the end");
        Assert.Null(failed);
        Assert.Equal(2, limits.Count);
        Assert.Equal(["+KeyE", "-KeyE"], input.Log);

        // Stop also works while the sheet is away for a pause.
        drawn = new();
        input.Log.Clear();
        player.Press(Slot, new() { Id = "m", Steps = [new() { Kind = StepKind.ReadText, Area = SearchArea.Drawn }, Key("KeyE")] }, options: Once);
        await Wait.Until(() => shown, "the sheet");
        player.Pause(Slot, true);
        await Wait.Until(() => !shown, "the sheet to go");
        player.StopSlot(Slot);
        await Wait.Until(() => player.Running.Count == 0, "the end");
        Assert.Empty(input.Log);
    }

    [Fact]
    public void A_recording_leaves_out_what_happens_during_a_pause()
    {
        SeenInput Key(string k, bool down, long t) => new(SeenKind.Key, k, default, down, 0, 0, 0, false, false, false, t);
        var r = new MacroRecorder(new(), ["F9"]);
        r.Add(Key("KeyA", true, 1000));
        r.Add(Key("KeyA", false, 1050));
        r.Add(Key("KeyW", true, 1100));
        r.Add(Key("ControlLeft", true, 1200)); // of the shortcut that pauses
        r.Pause(true, 1300);
        r.Add(Key("KeyX", true, 5000));
        r.Add(Key("KeyX", false, 5050));
        r.Pause(false, 9000);
        r.Add(Key("KeyW", false, 9010));
        r.Add(Key("KeyB", true, 9100));
        r.Add(Key("KeyB", false, 9150));
        Assert.Equal(["+KeyA", "50", "-KeyA", "50", "+KeyW", "-KeyW", "300", "+KeyB", "50", "-KeyB"],
            r.Finish().Select(s => s.Kind == StepKind.Wait ? $"{s.Ms}" : (s.Kind == StepKind.KeyDown ? "+" : "-") + s.Key));
    }

    [Fact]
    public void Blocking_always_has_a_tested_way_to_stop()
    {
        var c = Config.Fresh();
        var s = c.Recorder;
        s.BlockKeyboard = true;
        // Others may change.
        Assert.Equal("", Shortcuts.Set(c, HotKeys.Use.OnlyStop, ["F4"]));
        Assert.True(s.BlockKeyboard);
        // Unbound from somewhere else, the other one takes its place but is not tested.
        Shortcuts.Clashes(c, ["F10"], []).Single().Set([]);
        Assert.Equal((false, HotKeys.Use.OnlyStop), (s.BlockKeyboard, Shortcuts.BlockStop(s)));
        s.BlockKeyboard = true;
        Assert.True(Config.Parse(c.ToJson()).Recorder.BlockKeyboard);
        s.OnlyStopKeys = [];
        Assert.False(Config.Parse(c.ToJson()).Recorder.BlockKeyboard);
    }

    static void Press(Button b)
    {
        b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    static Button In(Window w, string text) => w.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && (b.Content as string == text || b is BigButton big && big.Text == text || b is BarButton bar && bar.Text == text));

    [AvaloniaFact]
    public async Task All_the_shortcuts_of_the_recorder()
    {
        File.Delete(Paths.Config);
        var settle = ScreenPick.Settle;
        ScreenPick.Settle = TimeSpan.FromMilliseconds(1);
        try
        {
            var (input, watcher) = (new FakeInput(), new FakeWatcher());
            using var model = UiTests.Model(input, new FakeDesktop(), watcher);
            PlayingBar? top = null;
            PlayingBar.Watch(model, b => { top = b; b.Closed += (_, _) => top = null; });
            var macro = new Macro { Id = "m", Name = "Collect wood", Steps = [Key("KeyQ"), Wait_(60_000)] };
            model.Config.Macros.Add(macro);
            var editor = new MacroEditor(model, macro);
            var w = new Window { Width = 1390, Height = 760, Content = editor };
            w.Show();
            Dispatcher.UIThread.RunJobs();
            var big = w.GetVisualDescendants().OfType<BigButton>().ToArray();
            string Buttons() => string.Join(", ", big.Select(b => $"{b.Text} {b.Shortcut}".Trim()));
            async Task Until(Func<bool> what, string text) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return what(); }, text);
            void Hit(HotKeys.Use use) { model.OnHotKey(use); Dispatcher.UIThread.RunJobs(); }
            var r = model.Recorder;
            var s = r.Settings;

            Assert.Equal("RECORD F9, PLAY F10, STOP F10", Buttons());
            Assert.All(Shortcuts.OfRecorder.Except([HotKeys.Use.Record, HotKeys.Use.Play, HotKeys.Use.Step]), u => Assert.Empty(Shortcuts.Keys(model.Config, u)));
            UiTests.Shot(w, "211-top-bar");
            (s.PlayPauseKeys, s.RecordPauseKeys, s.OnlyStopKeys) = (["F8"], ["F7"], ["F6"]);
            model.Touch();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("RECORD F9, PLAY F10, STOP F6", Buttons());

            // Play / Pause.
            s.Repeat = 30;
            Hit(HotKeys.Use.PlayPause);
            await Until(() => input.Log.Contains("-KeyQ"), "playing");
            Assert.Equal("RECORD F9, PAUSE F8, STOP F6", Buttons());
            // It is known to last, so the bar does not wait.
            await Until(() => top != null, "the bar at the top");
            // The round comes to it a moment later.
            await Until(() => top!.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Round 1/30"), "the round on the bar");
            UiTests.Shot(top!, "212-playing-bar");
            Hit(HotKeys.Use.PlayPause);
            Assert.Equal((true, "RECORD F9, RESUME F8, STOP F6"), (r.IsPaused("m"), Buttons()));
            await Until(() => top!.GetVisualDescendants().OfType<Button>().Any(b => b is BarButton { Text: "Resume (F8)" }), "Resume on the bar");
            UiTests.Shot(top!, "213-paused-bar");
            UiTests.Shot(w, "214-paused");
            Press(In(top!, "Resume (F8)"));
            await Until(() => !r.IsPaused("m"), "going on from the bar");
            // The others.
            Hit(HotKeys.Use.OnlyPlay);
            Assert.False(r.IsPaused("m"));
            Hit(HotKeys.Use.OnlyPause);
            Assert.True(r.IsPaused("m"));
            Hit(HotKeys.Use.OnlyPlay);
            await Until(() => !r.IsPaused("m"), "Play to go on");
            Hit(HotKeys.Use.OnlyStop);
            await Until(() => r.State == RecorderState.Idle && top == null, "the stop");
            Hit(HotKeys.Use.OnlyPlay);
            await Until(() => r.State == RecorderState.Playing, "Play");
            Hit(HotKeys.Use.Play);
            await Until(() => r.State == RecorderState.Idle, "the end");

            // Record / Pause. The bar has the same buttons.
            macro.Steps = [];
            Hit(HotKeys.Use.RecordPause);
            await Until(() => r.State == RecorderState.Recording && editor.Bar != null, "recording");
            UiTests.Shot(editor.Bar!, "215-recording-bar");
            watcher.Key("KeyH", true, Environment.TickCount64);
            watcher.Key("KeyH", false, Environment.TickCount64 + 5);
            Press(In(editor.Bar!, "Pause (F7)"));
            watcher.Key("KeyX", true, Environment.TickCount64);
            watcher.Key("KeyX", false, Environment.TickCount64);
            UiTests.Shot(editor.Bar!, "216-recording-paused");
            Assert.True(r.RecordingPaused);
            Hit(HotKeys.Use.RecordPause);
            Assert.False(r.RecordingPaused);
            Hit(HotKeys.Use.OnlyPause);
            Assert.True(r.RecordingPaused);
            Hit(HotKeys.Use.OnlyRecord);
            Assert.False(r.RecordingPaused);
            watcher.Key("KeyI", true, Environment.TickCount64);
            watcher.Key("KeyI", false, Environment.TickCount64);
            Press(In(editor.Bar!, "Stop (F6)"));
            await Until(() => r.State == RecorderState.Idle, "the end of recording");
            Assert.Equal(["KeyH", "KeyI"], macro.Steps.Select(x => x.Key).OfType<string>().Distinct());
            w.Close();
        }
        finally { ScreenPick.Settle = settle; File.Delete(Paths.Config); }
    }

    [AvaloniaFact]
    public void A_shortcut_in_use_can_be_swapped_or_taken()
    {
        File.Delete(Paths.Config);
        try
        {
            using var model = UiTests.Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
            var s = model.Config.Recorder;
            var w = new RecorderSettingsWindow(model);
            w.Show();
            var tabs = w.GetVisualDescendants().OfType<TabControl>().Single();
            tabs.SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs();
            var pickers = w.GetVisualDescendants().OfType<ShortcutPicker>().ToArray();
            Assert.Equal(10, pickers.Length);
            // The order of the settings: Record / Pause, Record / Stop, Play / Pause, Play / Stop and so on.
            ShortcutClashWindow? Choose(int picker, PhysicalKey key)
            {
                Press(pickers[picker].GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Set by pressing keys"));
                w.KeyPressQwerty(key, RawInputModifiers.None);
                Assert.Empty(w.OwnedWindows);
                w.KeyReleaseQwerty(key, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                return w.OwnedWindows.OfType<ShortcutClashWindow>().SingleOrDefault();
            }
            Assert.Null(Choose(0, PhysicalKey.F4));
            Assert.Equal(["F4"], s.RecordPauseKeys);

            Press(In(Choose(0, PhysicalKey.F9)!, "Cancel"));
            Assert.Equal(["F4", "F9"], [.. s.RecordPauseKeys, .. s.RecordKeys]);
            Assert.Contains(pickers[0].GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "F4");
            s.BlockKeyboard = true;
            Press(In(Choose(0, PhysicalKey.F9)!, "Swap"));
            Assert.Equal(["F9", "F4"], [.. s.RecordPauseKeys, .. s.RecordKeys]);
            Assert.True(s.BlockKeyboard);
            Assert.Contains(pickers[1].GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "F4");
            // Nothing to give in a swap. The key of a blocked macro can't move without a new test.
            var ask = Choose(2, PhysicalKey.F10)!;
            Assert.False(In(ask, "Swap").IsEnabled);
            UiTests.Shot(ask, "217-shortcut-in-use");
            Press(In(ask, "Unbind"));
            Assert.Equal(["F10"], s.PlayPauseKeys);
            Assert.Equal((0, false), (s.PlayKeys.Count, s.BlockKeyboard));
            UiTests.Shot(w, "218-shortcuts");
            w.Close();
        }
        finally { File.Delete(Paths.Config); }
    }
}
