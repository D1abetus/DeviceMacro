using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class MxTests
{
    static Macro Text(string t) => new() { Steps = [new() { Kind = StepKind.Text, Text = t }] };
    static DeviceSetup Setup(params (string Id, Macro? Macro)[] buttons) => new(new(), buttons.ToDictionary(b => b.Id, b => b.Macro));

    static async Task<MxSession> Connect(FakeMx mouse, MacroPlayer player, FakeInput input, DeviceSetup setup)
    {
        var s = new MxSession(mouse, player, input, setup);
        s.Start();
        await Wait.Until(() => s.Status.Connected, "mouse");
        return s;
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task Nothing_on_the_mouse_changes_until_something_is_set(bool receiver)
    {
        var mouse = new FakeMx(receiver);
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var s = await Connect(mouse, player, input, DeviceSetup.Empty);
        Assert.Equal(receiver ? "MX Master 4, receiver" : "MX Master 4, Bluetooth", s.Status.Text);
        Assert.Equal((45, 1000), (s.Battery!.Percent, s.OwnDpi));
        s.Dispose();
        Assert.Empty(mouse.Calls);
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task Set_buttons_run_macros_and_the_rest_stay_with_the_mouse(bool receiver)
    {
        var mouse = new FakeMx(receiver);
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var hold = Macro.Holding(new() { Kind = StepKind.KeyDown, Key = "KeyA" });
        var s = await Connect(mouse, player, input, Setup(("Haptic", Text("hi")), ("Gesture", hold), ("Back", null)));
        Assert.Equal([0x53, 0xC3, 0x1A0], mouse.Taken.Where(t => t.Value).Select(t => t.Key).Order());
        var pressed = new List<string>();
        s.ButtonPressed += pressed.Add;
        mouse.Hold(0xC3);
        await Wait.Until(() => input.Log.Count == 1, "key down");
        mouse.Hold(0xC3, 0x1A0); // a second button while the first is held
        await Wait.Until(() => input.Log.Count == 2, "macro");
        mouse.Hold(0x1A0);
        await Wait.Until(() => input.Log.Count == 3, "key up");
        mouse.Hold();
        mouse.Hold(0x53);
        mouse.Hold();
        await Task.Delay(100);
        Assert.Equal(["+KeyA", "text:hi", "-KeyA"], input.Log);
        Assert.Equal(["Gesture", "Haptic", "Back"], pressed);

        s.SetUp(Setup(("Back", null)));
        await Wait.Until(() => mouse.Taken.Count(t => t.Value) == 1, "given back");
        s.Dispose();
        Assert.DoesNotContain(true, mouse.Taken.Values);
        Assert.DoesNotContain(mouse.Calls, c => c.StartsWith("refused"));
    }

    [Fact]
    public async Task Wheels_come_to_the_app_only_when_set_and_the_other_direction_still_scrolls()
    {
        var mouse = new FakeMx { WheelMode = 2 };
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var s = await Connect(mouse, player, input, Setup((MxMaster4.WheelUp, Text("up")), (MxMaster4.ThumbForward, Text("forward"))));
        Assert.Equal((1, true), (mouse.WheelMode, mouse.ThumbTaken));
        mouse.Turn(1);
        await Wait.Until(() => input.Log.Count == 1, "wheel up");
        mouse.Turn(-2);
        mouse.TurnFine(-14);
        mouse.TurnFine(-1); // fifteen parts are one notch
        Assert.Equal(["text:up", "scroll:-120,0", "scroll:-120,0", "scroll:-120,0"], input.Log);
        input.Log.Clear();
        mouse.TurnThumb(-5);
        Assert.Empty(input.Log);
        mouse.TurnThumb(-7);
        Assert.Equal(["scroll:0,120", "scroll:0,120"], input.Log);
        mouse.TurnThumb(6);
        await Wait.Until(() => input.Log.Count == 3, "thumb wheel forward");
        Assert.Equal("text:forward", input.Log.Last());
        s.SetUp(Setup(("Back", null)));
        await Wait.Until(() => mouse is { WheelMode: 2, ThumbTaken: false }, "wheels handed back");
        s.Dispose();
    }

    [Fact]
    public async Task A_thumb_wheel_that_is_turned_around_keeps_its_direction_and_gets_it_back()
    {
        var mouse = new FakeMx { ThumbInvert = 1 };
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var s = await Connect(mouse, player, input, Setup((MxMaster4.ThumbForward, null)));
        Assert.Equal(0, mouse.ThumbInvert);
        mouse.TurnThumb(-6);
        Assert.Equal(["scroll:0,-120"], input.Log);
        s.Dispose();
        Assert.Equal((false, 1), (mouse.ThumbTaken, mouse.ThumbInvert));
    }

    [Fact]
    public async Task The_way_of_pressing_that_a_button_has_is_used()
    {
        var mouse = new FakeMx();
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var c = new Config();
        c.Macros.Add(new() { Id = "m", Name = "m", Steps = [new() { Kind = StepKind.KeyPress, Key = "KeyA" }] });
        var b = c.Current.ButtonsOf(DeviceIds.MxMaster4);
        b["Gesture"] = new() { Kind = ActionKind.Macro, MacroId = "m", Repeat = RepeatMode.Once };
        b["Haptic"] = new() { Kind = ActionKind.Macro, MacroId = "m", Repeat = RepeatMode.WhileHeld, RepeatDelayMs = 10 };
        using var s = await Connect(mouse, player, input, c.SetupFor(DeviceIds.MxMaster4));
        mouse.Hold(0xC3);
        await Task.Delay(300);
        mouse.Hold();
        Assert.Equal(["+KeyA", "-KeyA"], input.Log);
        mouse.Hold(0x1A0);
        await Wait.Until(() => input.Log.Count >= 6, "repeats");
        mouse.Hold();
    }

    [Fact]
    public async Task Speed_follows_the_profile_and_goes_back()
    {
        var mouse = new FakeMx();
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var c = new Config();
        c.Current.MxDpi = 2400;
        var s = await Connect(mouse, player, input, c.SetupFor(DeviceIds.MxMaster4));
        Assert.Equal((2400, 1000), (mouse.Dpi, s.OwnDpi));
        mouse.TurnOffAndOn();
        await Wait.Until(() => mouse.Dpi == 2400, "speed after power off");
        c.Current.MxDpi = null;
        s.SetUp(c.SetupFor(DeviceIds.MxMaster4));
        await Wait.Until(() => mouse.Dpi == 1000, "own speed");
        s.ChangeDpi(3210); // from a macro
        await Wait.Until(() => mouse.Dpi == 3200, "macro");
        s.Dispose();
        Assert.Equal(1000, mouse.Dpi);
        c.Current.MxDpi = 99999;
        Assert.Equal(MxMaster4.MostDpi, Config.Parse(c.ToJson()).Current.MxDpi);
    }

    [Fact]
    public async Task Setup_returns_after_power_off_sleep_and_a_forced_end()
    {
        var mouse = new FakeMx(true) { Asleep = true };
        mouse.Taken[0x56] = true; // left over from a time when the app was ended by force
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new MxSession(mouse, player, input, Setup(("Back", null)));
        s.Start();
        await Wait.Until(() => s.Status.Text.Contains("asleep"), "sleeping mouse");
        Assert.True(s.Status is { Present: true, Connected: false });
        mouse.Asleep = false;
        s.Reconnect();
        await Wait.Until(() => s.Status.Connected, "awake");
        Assert.False(mouse.Taken[0x56]);
        mouse.TurnOffAndOn();
        await Wait.Until(() => mouse.Taken.GetValueOrDefault(0x53), "set up again");
        mouse.Unplug();
        await Wait.Until(() => !s.Status.Connected, "unplugged");
        Assert.Null(s.Battery);
    }

    [Fact]
    public async Task A_paired_but_absent_Bluetooth_mouse_does_not_hide_the_receiver()
    {
        var mouse = new FakeMx(true) { Before = new FakeMx { Asleep = true } };
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = await Connect(mouse, player, input, DeviceSetup.Empty);
        Assert.Equal("MX Master 4, receiver", s.Status.Text);
    }

    [Theory, InlineData(1, "MX Keys S", 0), InlineData(2, "MX Anywhere 3", 1)]
    public async Task Other_devices_behind_the_receiver_are_left_alone(int kind, string name, int namesRead)
    {
        var mouse = new FakeMx(true) { Model = 0xB025, Kind = kind, Name = name };
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new MxSession(mouse, player, input, Setup(("Back", null)));
        s.Start();
        await Wait.Until(() => s.Status.Text.Contains("not found"), "search");
        s.Reconnect();
        await Task.Delay(200);
        Assert.False(s.Status.Present);
        Assert.Equal(namesRead, mouse.NamesRead); // asked once, not on every round
        Assert.Empty(mouse.Calls);
    }
}
