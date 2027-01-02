using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>Long press, double press, the second layer, mouse gestures, and the sticks as a mouse.</summary>
public class ButtonWaysTests
{
    static ButtonAction Key(string key) => new() { Kind = ActionKind.Key, Key = key };

    /// <summary>A button of the K95 with these ways. A is its plain press.</summary>
    static Macro Of(ButtonAction? plain, params (ButtonWay Way, ButtonAction Action)[] ways)
    {
        var c = new Config();
        ButtonAction? a = plain;
        foreach (var (way, action) in ways) a = ButtonAction.With(a, way, action);
        c.Current.ButtonsOf(DeviceIds.K95)["G1"] = a!;
        return Config.Parse(c.ToJson()).SetupFor(DeviceIds.K95).Buttons["G1"]!;
    }

    static (MacroPlayer, FakeInput, FakeDesktop) Player()
    {
        var (input, desk) = (new FakeInput(), new FakeDesktop());
        return (new MacroPlayer(input) { Desktop = desk }, input, desk);
    }

    static async Task Same(FakeInput input, params string[] log)
    {
        await Wait.Until(() => input.Log.Count >= log.Length, $"{string.Join(" ", log)}, now {string.Join(" ", input.Log)}");
        await Task.Delay(60);
        Assert.Equal(log, input.Log);
        input.Log.Clear();
    }

    [Fact]
    public async Task Short_long_and_double_press_do_different_things()
    {
        var (player, input, _) = Player();
        using var _1 = player;
        var m = Of(Key("KeyA"), (ButtonWay.Long, Key("KeyL")), (ButtonWay.Double, Key("KeyD")));
        player.Press("k:G1", m);
        player.Release("k:G1");
        Assert.Empty(input.Log); // waits for the second press
        await Same(input, "+KeyA", "-KeyA");
        player.Press("k:G1", m);
        player.Release("k:G1");
        player.Press("k:G1", m);
        await Same(input, "+KeyD");
        player.Release("k:G1");
        await Same(input, "-KeyD");
        player.Press("k:G1", m);
        await Same(input, "+KeyL");
        Assert.True(player.IsRunning("k:G1"));
        player.Release("k:G1");
        await Same(input, "-KeyL");
    }

    [Fact]
    public async Task Without_a_double_press_a_short_one_does_not_wait_for_it()
    {
        var (player, input, _) = Player();
        using var _1 = player;
        var m = Of(Key("KeyA"), (ButtonWay.Long, Key("KeyL")));
        player.Press("k:G1", m);
        player.Release("k:G1");
        await Wait.Until(() => input.Log.Count == 2, "the press", 1);
        var since = System.Diagnostics.Stopwatch.StartNew();
        player.Press("k:G1", m);
        player.Release("k:G1");
        await Wait.Until(() => input.Log.Count == 4, "the press");
        Assert.InRange(since.ElapsedMilliseconds, 0, WaysOfPress.DoubleMs);
        // Only the second layer does not make a press wait at all.
        input.Log.Clear();
        player.Press("k:G2", Of(Key("KeyA"), (ButtonWay.Second, Key("KeyB"))));
        await Same(input, "+KeyA");
        player.Release("k:G2");
        await Same(input, "-KeyA");
    }

    [Fact]
    public async Task A_held_layer_button_changes_what_others_do()
    {
        var (player, input, _) = Player();
        using var _1 = player;
        var layer = Of(new() { Kind = ActionKind.Layer });
        var m = Of(Key("KeyA"), (ButtonWay.Second, Key("KeyB")));
        var seen = new List<bool>();
        player.LayerChanged += seen.Add;
        player.Press("k:G6", layer);
        Assert.True(player.LayerOn);
        player.Press("k:G1", m);
        await Same(input, "+KeyB");
        // Letting the layer go first must not leave the key down.
        player.Release("k:G6");
        player.Release("k:G1");
        await Same(input, "-KeyB");
        player.Press("k:G1", m);
        player.Release("k:G1");
        await Same(input, "+KeyA", "-KeyA");
        Assert.Equal([true, false], seen);
        // A device that goes away lets its layer go.
        player.Press("k:G6", layer);
        player.StopAll("k");
        Assert.False(player.LayerOn);
    }

    [Theory]
    [InlineData(0, -100, "KeyU"), InlineData(0, 100, "KeyJ"), InlineData(-100, 10, "KeyH"), InlineData(100, 0, "KeyK")]
    public async Task A_held_button_and_a_move_of_the_mouse_make_a_gesture(int dx, int dy, string key)
    {
        var (player, input, desk) = Player();
        using var _1 = player;
        var m = Of(Key("KeyA"), (ButtonWay.Up, Key("KeyU")), (ButtonWay.Down, Key("KeyJ")), (ButtonWay.Left, Key("KeyH")), (ButtonWay.Right, Key("KeyK")));
        player.Press("m:Back", m);
        await Task.Delay(30);
        desk.Mouse = (10 + dx, 20 + dy);
        await Same(input, $"+{key}", $"-{key}");
        player.Release("m:Back");
        await Task.Delay(30);
        Assert.Empty(input.Log);
        // Without a move it is a plain press.
        player.Press("m:Back", m);
        player.Release("m:Back");
        await Same(input, "+KeyA", "-KeyA");
    }

    [Fact]
    public async Task A_button_with_only_a_long_press_keeps_its_own_work()
    {
        var c = new Config();
        c.Current.ButtonsOf(DeviceIds.G502X)["Back"] = ButtonAction.With(null, ButtonWay.Long, Key("KeyL"))!;
        var (player, input, _) = Player();
        using var _1 = player;
        player.Press("m:Back", c.SetupFor(DeviceIds.G502X).Buttons["Back"]!);
        player.Release("m:Back");
        await Same(input, "+Back", "-Back");
    }

    [Fact]
    public void Ways_are_kept_and_repaired()
    {
        var a = ButtonAction.With(Key("KeyA"), ButtonWay.Long, Key("KeyL"))!;
        Assert.Equal("KeyA", a.Key);
        Assert.Null(ButtonAction.With(ButtonAction.With(null, ButtonWay.Long, Key("KeyL")), ButtonWay.Long, null));
        // What shows something has no other ways.
        Assert.Null(ButtonAction.With(a, null, new() { Kind = ActionKind.Clock })!.Ways);
        var c = new Config();
        var m = new Macro { Id = "m", Name = "m" };
        c.Macros.Add(m);
        c.Current.ButtonsOf(DeviceIds.K95)["G1"] = ButtonAction.With(Key("KeyA"), ButtonWay.Double, new() { Kind = ActionKind.Macro, MacroId = "m" })!;
        Assert.True(c.Current.ButtonsOf(DeviceIds.K95)["G1"].Uses(m));
        c.DeleteMacro(m);
        Assert.Equal(("KeyA", null), (c.Current.ButtonsOf(DeviceIds.K95)["G1"].Key, c.Current.ButtonsOf(DeviceIds.K95)["G1"].Ways));
    }

    [Fact]
    public async Task One_stick_moves_the_mouse_and_the_other_scrolls()
    {
        var (player, input, _) = Player();
        using var _1 = player;
        using var mover = new StickMover(player);
        mover.Move(new(1, 0, 0, 0, 0, 0));
        await Task.Delay(60);
        Assert.Empty(input.Log); // off
        mover.Use(new() { On = true });
        await Wait.Until(() => input.Log.Any(l => l.StartsWith("move:")), "the pointer");
        Assert.DoesNotContain(input.Log, l => l.StartsWith("scroll"));
        mover.Move(new(0.1, 0.1, 0, 1, 0, 0)); // the left one is in the middle
        await Task.Delay(30);
        input.Log.Clear();
        await Wait.Until(() => input.Log.Any(l => l.StartsWith("scroll:")), "the wheel");
        Assert.DoesNotContain(input.Log, l => l.StartsWith("move"));
        Assert.All(input.Log, l => Assert.True(int.Parse(l[7..].Split(',')[0]) > 0));
        mover.Move(default);
        await Task.Delay(30);
        input.Log.Clear();
        await Task.Delay(40);
        Assert.Empty(input.Log);
        Assert.Equal((0, 0), StickMover.Curve(0.1, 0.1));
        Assert.Equal(1, StickMover.Curve(0, 1).Y, 3);
    }
}
