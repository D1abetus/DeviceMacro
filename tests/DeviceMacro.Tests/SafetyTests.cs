using System.Collections.Concurrent;
using DeviceMacro.App;
using DeviceMacro.Core;
using MouseButton = DeviceMacro.Core.MouseButton;

namespace DeviceMacro.Tests;

/// <summary>What must hold also when Windows, the disk or a macro does not do as expected.</summary>
public sealed class SafetyTests : IDisposable
{
    readonly int _usual = StuckInput.TryEvery;
    public SafetyTests() => StuckInput.TryEvery = 20;
    public void Dispose() => StuckInput.TryEvery = _usual;

    /// <summary>A computer that can be locked. Then no program can press or let go of anything.</summary>
    sealed class Lockable : IInputSender
    {
        public readonly ConcurrentQueue<string> Log = new();
        public volatile bool Locked;
        /// <summary>Called before a text is typed.</summary>
        public Action<string>? Typing;
        void Do(string what)
        {
            if (Locked) throw new InvalidOperationException("Windows blocked the input.");
            Log.Enqueue(what);
        }
        public void Key(InputKey key, bool down) => Do((down ? "+" : "-") + key.Id);
        public void Mouse(MouseButton button, bool down) => Do((down ? "+" : "-") + button);
        public void Text(string text)
        {
            Typing?.Invoke(text);
            Do("text:" + text);
        }
        public void MoveMouse(int x, int y) => Do("move");
        public void Scroll(int vertical, int horizontal) => Do("scroll");
        public void Media(MediaAction action) => Do("media");
        public void Focus(string program, string title) => Do("focus");
        public Func<bool> Launch(string target, string arguments, bool admin = false) => throw new InvalidOperationException("not found");
    }

    static MacroStep Key(string k, StepKind kind) => new() { Kind = kind, Key = k };
    static MacroStep Pause(int ms) => new() { Kind = StepKind.Wait, Ms = ms };
    static Macro Of(params MacroStep[] steps) => new() { Id = "m", Name = "M", Steps = [.. steps] };

    [Fact]
    public async Task A_macro_ends_also_when_Windows_is_locked_and_its_keys_come_up_afterwards()
    {
        var input = new Lockable();
        using var player = new MacroPlayer(input);
        var failed = new ConcurrentQueue<string>();
        int ended = 0;
        player.Failed += (_, why) => failed.Enqueue(why);
        player.Ended += _ => Interlocked.Increment(ref ended);
        player.Press("a", Of(Key("ShiftLeft", StepKind.KeyDown), Key("KeyW", StepKind.KeyDown), new() { Kind = StepKind.MouseDown, Button = MouseButton.Left }, Pause(60_000)));
        await Wait.Until(() => input.Log.Count == 3, "the keys");
        input.Locked = true;
        player.StopAll();
        await Wait.Until(() => ended == 1, "the end");
        Assert.False(player.IsRunning("a"));
        Assert.Single(failed);
        Assert.Equal(3, input.Log.Count);

        input.Locked = false;
        await Wait.Until(() => input.Log.Count == 6, "the keys to come up");
        Assert.Equal(["-KeyW", "-Left", "-ShiftLeft"], input.Log.Skip(3).Order(StringComparer.Ordinal));
        await Task.Delay(100);
        Assert.Equal(6, input.Log.Count);
    }

    [Fact]
    public async Task A_key_that_another_macro_holds_by_then_stays_down()
    {
        var input = new Lockable();
        using var player = new MacroPlayer(input);
        StuckInput.TryEvery = 300;
        player.Press("a", Of(Key("KeyW", StepKind.KeyDown), Pause(60_000)));
        await Wait.Until(() => input.Log.Count == 1, "the key");
        input.Locked = true;
        player.StopAll();
        input.Locked = false;
        player.Press("b", Of(Key("KeyW", StepKind.KeyDown), Pause(60_000)));
        await Wait.Until(() => input.Log.Count == 2, "the key again");
        await Task.Delay(700);
        Assert.Equal(["+KeyW", "+KeyW"], input.Log);
        player.StopAll();
        Assert.Equal("-KeyW", input.Log.Last());
    }

    [Fact]
    public async Task A_macro_can_be_paused_while_Windows_is_locked()
    {
        var input = new Lockable();
        using var player = new MacroPlayer(input);
        player.Press("a", Of(Key("KeyW", StepKind.KeyDown), Pause(200), Key("KeyW", StepKind.KeyUp)));
        await Wait.Until(() => input.Log.Count == 1, "the key");
        input.Locked = true;
        player.Pause("a", true);
        await Task.Delay(100);
        Assert.True(player.IsPaused("a"));
        input.Locked = false;
        await Wait.Until(() => input.Log.Count == 2, "the key to come up");
        player.Pause("a", false);
        await Wait.Until(() => !player.IsRunning("a"), "the end");
        Assert.Equal(["+KeyW", "-KeyW", "+KeyW", "-KeyW"], input.Log);
    }

    [Fact]
    public async Task A_long_text_is_typed_whole_and_can_be_stopped_and_paused()
    {
        var input = new Lockable();
        using var player = new MacroPlayer(input);
        // The emoji are in two halves, and one of them is at the end of a piece.
        string text = new string('a', MacroRunner.TextPiece - 1) + string.Concat(Enumerable.Repeat("😀b\r\n", 200));
        string Typed() => string.Concat(input.Log.Select(l => l["text:".Length..]));
        var macro = Of(new MacroStep { Kind = StepKind.Text, Text = text });
        player.Press("a", macro);
        await Wait.Until(() => !player.IsRunning("a"), "the end");
        Assert.Equal(text.ReplaceLineEndings("\n"), Typed());
        Assert.All(input.Log, l => Assert.False(char.IsLowSurrogate(l["text:".Length]) || char.IsHighSurrogate(l[^1])));

        input.Log.Clear();
        input.Typing = _ => player.Stop("a");
        player.Press("a", macro);
        await Wait.Until(() => !player.IsRunning("a"), "the stop");
        Assert.Single(input.Log);

        input.Log.Clear();
        input.Typing = _ => player.Pause("a", true);
        player.Press("a", macro);
        await Wait.Until(() => input.Log.Count == 1, "the first piece");
        await Task.Delay(100);
        Assert.Single(input.Log);
        input.Typing = null;
        player.Pause("a", false);
        await Wait.Until(() => !player.IsRunning("a"), "the end");
        Assert.Equal(text.ReplaceLineEndings("\n"), Typed());
    }

    [Fact]
    public async Task Typing_beside_the_steps_ends_with_a_macro_that_fails()
    {
        var input = new Lockable();
        using var player = new MacroPlayer(input);
        player.Press("a", Of(new() { Kind = StepKind.Text, Text = new string('a', 200), Ms = 20, Finish = false }, Pause(100), new() { Kind = StepKind.Launch, Target = "missing.exe" }));
        await Wait.Until(() => !player.IsRunning("a"), "the failure");
        await Task.Delay(50);
        int typed = input.Log.Count;
        await Task.Delay(200);
        Assert.Equal(typed, input.Log.Count);
    }

    [Fact]
    public async Task Typing_beside_the_steps_can_be_stopped_after_a_Stop_macro_step()
    {
        var input = new Lockable();
        using var player = new MacroPlayer(input);
        player.Press("a", Of(new() { Kind = StepKind.Text, Text = new string('a', 500), Ms = 20, Finish = false }, new() { Kind = StepKind.StopMacro }));
        await Wait.Until(() => input.Log.Count > 3, "some letters");
        Assert.True(player.IsRunning("a"));
        player.StopAll();
        int typed = input.Log.Count;
        await Task.Delay(200);
        Assert.Equal(typed, input.Log.Count);
    }

    [Fact]
    public void Damaged_settings_are_replaced_by_those_of_the_last_good_start()
    {
        string path = Path.Combine(Directory.CreateTempSubdirectory().FullName, "settings.json");
        var c = Config.Fresh();
        c.Macros.Add(new() { Id = "a", Name = "Mine", Steps = [Pause(5)] });
        c.Save(path);
        Assert.False(File.Exists(path + ".tmp"));
        string saved = Config.Load(path, out _).ToJson();

        // What a blue screen leaves of a file that was just written.
        File.WriteAllBytes(path, new byte[5000]);
        var back = Config.Load(path, out var problem);
        Assert.Equal(saved, back.ToJson());
        Assert.Contains("damaged", problem);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!, "*unreadable*"));

        // Without a good copy it is a fresh start, as before.
        File.WriteAllText(path, "{ broken");
        File.WriteAllText(Config.GoodCopy(path), "{ broken too");
        Assert.Empty(Config.Load(path, out problem).Macros);
        Assert.Contains("fresh start", problem);
    }

    [Fact]
    public void Too_loud_a_sound_keeps_its_top_when_its_speed_changes()
    {
        var loud = new SoundData([[.. Enumerable.Range(0, 4800).Select(i => 1.8f * MathF.Sin(i * 0.05f))]], 48000);
        Assert.InRange(SoundEdit.Peak(SoundFiles.Slower(loud, 2), 1000, 8000), 1.7f, 1.9f);
    }
}
