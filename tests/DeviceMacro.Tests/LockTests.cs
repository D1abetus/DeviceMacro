using System.Collections.Concurrent;
using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using MouseButton = DeviceMacro.Core.MouseButton;

namespace DeviceMacro.Tests;

/// <summary>What Play does when the computer is locked.</summary>
public class LockTests
{
    /// <summary>A computer that takes no input while it is locked, and tells of the lock a little later.</summary>
    sealed class Lockable : IInputSender
    {
        public readonly ConcurrentQueue<string> Log = new();
        public volatile bool Closed, Told;
        public int Refused;
        /// <summary>The input before which the computer is locked.</summary>
        public string? LockAt;
        void Do(string what)
        {
            if (what == LockAt)
            {
                LockAt = null;
                Closed = true;
                _ = Task.Delay(150).ContinueWith(_ => Told = true);
            }
            if (Closed)
            {
                Interlocked.Increment(ref Refused);
                throw new Win32Exception(5, "Windows blocked the input.");
            }
            Log.Enqueue(what);
        }
        public void Set(bool locked) => Closed = Told = locked;
        public void Key(InputKey key, bool down) => Do((down ? "+" : "-") + key.Id);
        public void Mouse(MouseButton button, bool down) => Do((down ? "+" : "-") + button);
        public void Text(string text) => Do(text);
        public void MoveMouse(int x, int y) => Do($"move {x}");
        public void Scroll(int vertical, int horizontal) => Do("scroll");
        public void Media(MediaAction action) => Do("media");
        public void Focus(string program, string title) => Do("focus");
        public Func<bool> Launch(string target, string arguments, bool admin = false) => () => true;
    }

    sealed class Playing : IDisposable
    {
        public readonly Lockable Input = new();
        public readonly MacroPlayer Player;
        public readonly ConcurrentQueue<string> Failed = new();
        public readonly ConcurrentQueue<LockAction> Acted = new();
        public Playing()
        {
            Player = new(Input) { Locked = () => Input.Told };
            Player.Failed += (_, why) => Failed.Enqueue(why);
            Player.LockActed += (_, what) => Acted.Enqueue(what);
        }
        public void Play(LockAction what, params MacroStep[] steps) =>
            Player.Press("a", new() { Id = "m", Name = "M", Steps = [.. steps] }, options: new RecorderSettings { OnLock = what }.Options(["F10"]));
        public Task Ended() => Wait.Until(() => !Player.IsRunning("a"), "the end");
        public Task Paused() => Wait.Until(() => Player.IsPaused("a"), "the pause");
        public void Dispose() => Player.Dispose();
    }

    static MacroStep Key(string k, StepKind kind) => new() { Kind = kind, Key = k };
    static MacroStep Pause(int ms) => new() { Kind = StepKind.Wait, Ms = ms };
    static MacroStep Text(string t, int ms = 0) => new() { Kind = StepKind.Text, Text = t, Ms = ms };

    [Fact]
    public async Task Locking_pauses_the_macro_until_it_is_told_to_go_on()
    {
        using var p = new Playing();
        p.Play(LockAction.Pause, Text("a"), Pause(600), Text("b"), Pause(600), Text("c"));
        await Wait.Until(() => p.Input.Log.Count == 1, "the start");
        p.Input.Set(true);
        await p.Paused();
        p.Input.Set(false);
        await Task.Delay(900);
        Assert.True(p.Player.IsPaused("a"));
        Assert.Equal(["a"], p.Input.Log);
        // The next lock pauses it again.
        p.Player.Pause("a", false);
        await Wait.Until(() => p.Input.Log.Count == 2, "going on");
        p.Input.Set(true);
        await p.Paused();
        p.Input.Set(false);
        p.Player.Pause("a", false);
        await p.Ended();
        Assert.Equal(["a", "b", "c"], p.Input.Log);
        Assert.Empty(p.Failed);
        Assert.Equal([LockAction.Pause, LockAction.Pause], p.Acted);
    }

    [Fact]
    public async Task Locking_stops_the_macro_and_its_keys_come_up_later()
    {
        using var p = new Playing();
        p.Play(LockAction.Stop, Key("KeyW", StepKind.KeyDown), Pause(60_000));
        await Wait.Until(() => p.Input.Log.Count == 1, "the key");
        p.Input.Set(true);
        await p.Ended();
        p.Input.Set(false);
        await Wait.Until(() => p.Input.Log.Count == 2, "the key to come up");
        Assert.Equal("-KeyW", p.Input.Log.Last());
        Assert.Empty(p.Failed);
        Assert.Equal([LockAction.Stop], p.Acted);
    }

    [Theory]
    [InlineData("b")]
    [InlineData("+KeyW")]
    [InlineData("-KeyW")]
    [InlineData("move 5")]
    public async Task Input_that_the_lock_refused_is_done_once_after_the_pause(string at)
    {
        using var p = new Playing();
        p.Input.LockAt = at;
        p.Play(LockAction.Pause, Text("abc", 1), Key("KeyW", StepKind.KeyPress), new() { Kind = StepKind.MouseMove, X = 5, Y = 5 }, Text("end"));
        await p.Paused();
        Assert.True(p.Input.Refused > 0);
        p.Input.Set(false);
        // A key that could not come up does so by itself.
        if (at == "-KeyW") await Wait.Until(() => p.Input.Log.Contains("-KeyW"), "the key to come up");
        p.Player.Pause("a", false);
        await p.Ended();
        Assert.Equal(["a", "b", "c", "+KeyW", "-KeyW", "move 5", "end"], p.Input.Log);
        Assert.Empty(p.Failed);
    }

    /// <summary>Two look at the lock: the watch, and the macro whose input was refused. Whichever sees it first, the macro goes on after the pause.</summary>
    [Fact]
    public async Task A_lock_that_only_one_of_the_two_sees_is_enough()
    {
        await Task.WhenAll(Enumerable.Range(0, 30).Select(async i =>
        {
            using var p = new Playing();
            int seen = 0;
            // Open again right after the first look that saw it.
            p.Player.Locked = () =>
            {
                if (!p.Input.Told || Interlocked.Exchange(ref seen, 1) == 1) return false;
                p.Input.Set(false);
                return true;
            };
            p.Input.LockAt = "b";
            p.Play(LockAction.Pause, Pause(i * 8), Text("a"), Text("b"), Text("c"));
            await p.Paused();
            p.Player.Pause("a", false);
            await p.Ended();
            Assert.Empty(p.Failed);
            Assert.Equal(["a", "b", "c"], p.Input.Log);
        }));
    }

    [Fact]
    public async Task Refused_input_stops_it_without_a_message()
    {
        using var p = new Playing();
        p.Input.LockAt = "b";
        p.Play(LockAction.Stop, Text("a"), Text("b"), Text("c"));
        await p.Ended();
        Assert.Equal(["a"], p.Input.Log);
        Assert.Empty(p.Failed);
        Assert.Equal([LockAction.Stop], p.Acted);
    }

    [Fact]
    public async Task Without_the_choice_nothing_changes_and_other_refusals_are_told()
    {
        using var p = new Playing();
        p.Play(LockAction.KeepPlaying, Pause(500));
        p.Input.Set(true);
        await p.Ended();
        Assert.Empty(p.Failed);
        Assert.Empty(p.Acted);
        // A window of an administrator refuses input too.
        p.Input.Told = false;
        p.Play(LockAction.Pause, Text("a"));
        await p.Ended();
        Assert.Single(p.Failed);
        Assert.Empty(p.Acted);
    }

    sealed class Events : IEventSource
    {
        public volatile bool IsLocked;
        public IReadOnlySet<string> Programs() => new HashSet<string>();
        public IReadOnlySet<string>? Plugged() => null;
        public IReadOnlyList<(string Model, string Name)> PluggedNames() => [];
        public bool? Locked() => IsLocked;
    }

    [Theory]
    [InlineData("KeepPlaying", LockAction.Stop)]
    [InlineData("Pause", LockAction.Pause)]
    [InlineData("Stop", LockAction.Stop)]
    public void Older_settings_get_the_new_default_unless_something_was_chosen(string before, LockAction now)
    {
        var c = Config.Parse("{\"Recorder\":{\"OnLock\":\"" + before + "\"}}");
        Assert.Equal(now, c.Recorder.OnLock);
        // What is chosen after that stays, also "Keep playing".
        c.Recorder.OnLock = LockAction.KeepPlaying;
        Assert.Equal(LockAction.KeepPlaying, Config.Parse(c.ToJson()).Recorder.OnLock);
    }

    [AvaloniaFact]
    public async Task The_choice_is_in_the_settings_and_only_for_Play()
    {
        File.Delete(Paths.Config);
        try
        {
            var source = new Events();
            using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: new FakeDesktop(), watcher: new FakeWatcher(), events: source);
            Assert.Equal(LockAction.Stop, model.Config.Recorder.OnLock);
            var settings = new RecorderSettingsWindow(model);
            settings.Show();
            Dispatcher.UIThread.RunJobs();
            var box = settings.GetVisualDescendants().OfType<ComboBox>().Single(c => AutomationProperties.GetName(c) == "When the computer is locked");
            Assert.Equal(2, box.SelectedIndex);
            box.SelectedIndex = 1;
            settings.Close();
            Assert.Equal(LockAction.Pause, Config.Parse(model.Config.ToJson()).Recorder.OnLock);

            // One that the lock itself starts plays on.
            var played = new Macro { Id = "p", Name = "Played", Steps = [Pause(60_000)] };
            var started = new Macro { Id = "s", Name = "Started", Folder = Config.General, Steps = [Pause(60_000)], Events = [new() { Kind = MacroEventKind.Lock }] };
            model.Config.Macros.Add(started);
            long now = Environment.TickCount64;
            await model.LookAtEvents(now);
            model.Recorder.StartPlaying(played);
            source.IsLocked = true;
            await model.LookAtEvents(now + 1000);
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Recorder.IsPaused("p") && model.Notice?.Contains("because the computer was locked") == true; }, "the pause");
            await Task.Delay(400);
            Assert.False(model.Running.Single(r => r.Id == "s").Paused);
        }
        finally { File.Delete(Paths.Config); }
    }
}
