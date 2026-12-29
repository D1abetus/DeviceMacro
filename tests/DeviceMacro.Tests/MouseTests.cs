using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class MouseTests
{
    static Macro Text(string t) => new() { Steps = [new() { Kind = StepKind.Text, Text = t }] };
    static DeviceSetup Setup(params (string Id, Macro? Macro)[] buttons) => new(new(), buttons.ToDictionary(b => b.Id, b => b.Macro));

    static async Task<MouseSession> Connect(FakeMouse mouse, MacroPlayer player, FakeInput input, DeviceSetup setup)
    {
        var s = new MouseSession(mouse, player, input, setup);
        s.Start();
        await Wait.Until(() => s.Status.Connected, "mouse");
        return s;
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task Nothing_on_the_mouse_changes_until_a_button_is_set(bool receiver)
    {
        var mouse = new FakeMouse(receiver);
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var s = await Connect(mouse, player, input, DeviceSetup.Empty);
        Assert.Equal(receiver ? "G502 X PLUS, wireless" : "G502 X PLUS, cable", s.Status.Text);
        string? pressed = null;
        s.ButtonPressed += id => pressed = id;
        mouse.Hold(6);
        mouse.Hold();
        Assert.Equal("DpiDown", pressed);
        s.Dispose();
        Assert.Equal(["spy True", "spy False"], mouse.Calls);
        Assert.Empty(input.Log);
    }

    [Fact]
    public async Task Set_buttons_are_silent_to_Windows_and_the_rest_keep_their_function()
    {
        var mouse = new FakeMouse();
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var s = await Connect(mouse, player, input, Setup(("DpiUp", Text("hi")), ("Back", null)));
        Assert.Equal(2, mouse.Mode);
        Assert.Equal(new byte[] { 1, 2, 3, 0, 5, 0, 0, 0, 0, 0, 0 }, mouse.Map);
        Assert.Equal(1600, mouse.Dpi);

        mouse.Hold(0, 7); // a macro button while the left button is down
        mouse.Hold(0);
        mouse.Hold(0, 3);
        mouse.Hold();
        await Wait.Until(() => input.Log.Count == 1, "macro");
        Assert.Equal(["text:hi"], input.Log);

        mouse.Hold(5);
        await Wait.Until(() => mouse.Dpi == 400, "DPI shift held");
        mouse.Hold();
        await Wait.Until(() => mouse.Dpi == 1600, "DPI shift let go");
        mouse.Hold(6);
        mouse.Hold();
        await Wait.Until(() => mouse.Dpi == 400, "DPI down");
        bool next = false;
        s.ProfileButtonPressed += () => next = true;
        mouse.Hold(8);
        Assert.True(next);
        mouse.Hold(9);
        await Wait.Until(() => input.Log.Contains("scroll:0,-120"), "tilt");
        mouse.Hold();

        s.SetUp(DeviceSetup.Empty);
        await Wait.Until(() => mouse.Mode == 1, "back to its own memory");
        s.Dispose();
        Assert.False(mouse.Spying);
        Assert.DoesNotContain(mouse.Calls, c => c.StartsWith("refused"));
    }

    [Fact]
    public async Task Held_macro_stops_when_the_button_is_let_go()
    {
        var mouse = new FakeMouse();
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var hold = new Macro { Repeat = RepeatMode.WhileHeld, RepeatDelayMs = 10, Steps = [new() { Kind = StepKind.KeyPress, Key = "KeyA" }] };
        using var s = await Connect(mouse, player, input, Setup(("DpiShift", hold)));
        mouse.Hold(5);
        await Wait.Until(() => input.Log.Count >= 4, "repeats");
        mouse.Hold();
        await Wait.Until(() => !player.IsRunning(MacroPlayer.Slot(DeviceIds.G502X, "DpiShift")), "end");
        int n = input.Log.Count;
        await Task.Delay(100);
        Assert.Equal(n, input.Log.Count);
    }

    [Fact]
    public async Task A_key_or_click_is_down_as_long_as_the_button_even_for_a_quick_tap()
    {
        var mouse = new FakeMouse();
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var c = new Config();
        var b = c.Current.ButtonsOf(DeviceIds.G502X);
        b["DpiUp"] = new() { Kind = ActionKind.Key, Key = "AltLeft" };
        b["Profile"] = new() { Kind = ActionKind.Click, Button = MouseButton.Right };
        b[G502X.WheelUp] = new() { Kind = ActionKind.Key, Key = "KeyA" };
        using var s = await Connect(mouse, player, input, c.SetupFor(DeviceIds.G502X));
        mouse.Hold(7);
        await Task.Delay(150);
        Assert.Equal(["+AltLeft"], input.Log);
        mouse.Hold();
        await Wait.Until(() => input.Log.Count == 2, "key up");
        mouse.Hold(8);
        mouse.Hold();
        await Wait.Until(() => input.Log.Count == 4, "quick click");
        mouse.Turn(1);
        await Wait.Until(() => input.Log.Count == 6, "notch");
        Assert.Equal(["+AltLeft", "-AltLeft", "+Right", "-Right", "+KeyA", "-KeyA"], input.Log);
    }

    [Fact]
    public async Task Wheel_comes_to_the_app_only_when_it_is_set()
    {
        var mouse = new FakeMouse();
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = await Connect(mouse, player, input, Setup((G502X.WheelUp, Text("up"))));
        Assert.Equal((1, 1), (mouse.WheelMode, mouse.Mode));
        mouse.Turn(1);
        mouse.Turn(-2);
        await Wait.Until(() => input.Log.Count == 3, "wheel");
        Assert.Equal(["scroll:-120,0", "scroll:-120,0", "text:up"], input.Log.Order());
        s.SetUp(DeviceSetup.Empty);
        await Wait.Until(() => mouse.WheelMode == 0, "wheel handed back");
    }

    [Fact]
    public async Task Setup_returns_after_power_off_sleep_and_unplugging()
    {
        var mouse = new FakeMouse { Asleep = true };
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new MouseSession(mouse, player, input, Setup(("Back", null)));
        s.Start();
        await Wait.Until(() => s.Status.Text.Contains("asleep"), "sleeping mouse");
        Assert.True(s.Status is { Present: true, Connected: false }); // the receiver knows it, so its tab shows
        mouse.Asleep = false;
        s.Reconnect();
        await Wait.Until(() => s.Status.Connected && mouse.Mode == 2, "awake");
        mouse.TurnOffAndOn();
        await Wait.Until(() => mouse.Mode == 2 && mouse.Spying && mouse.Map.Length > 0, "set up again");
        mouse.Unplug();
        await Wait.Until(() => !s.Status.Connected, "unplugged");
        s.Reconnect();
        await Wait.Until(() => !s.Status.Present, "gone");
    }

    [Fact]
    public async Task Another_mouse_behind_the_receiver_is_left_alone()
    {
        var mouse = new FakeMouse { Model = 0x4093 };
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new MouseSession(mouse, player, input, Setup(("Back", null)));
        s.Start();
        await Wait.Until(() => s.Status.Text.Contains("not found"), "search");
        Assert.False(s.Status.Present);
        Assert.Empty(mouse.Calls);
    }

    [Fact]
    public async Task Buttons_stored_on_the_mouse_give_way_to_the_defaults()
    {
        var mouse = new FakeMouse { Stored = FakeMouse.WithButton(3, "80020004") }; // Back types a letter
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = await Connect(mouse, player, input, DeviceSetup.Empty);
        Assert.Equal((2, 4), (mouse.Mode, mouse.Map[3]));
    }

    [Fact]
    public void Button_numbers_come_from_the_factory_profile_or_the_expected_order()
    {
        var expected = G502X.Controls.Take(G502X.ButtonCount).Select(c => c.Id).ToArray();
        Assert.Equal(expected, G502X.Order(null));
        Assert.Equal(expected, G502X.Order(FakeMouse.Factory));
        var swapped = FakeMouse.WithButton(6, "90030000");
        Convert.FromHexString("90040000").CopyTo(swapped, 32 + 7 * 4);
        Assert.Equal(["DpiUp", "DpiDown"], G502X.Order(swapped)[6..8]);
        Assert.Equal(expected, G502X.Order(FakeMouse.WithButton(8, "FFFFFFFF")));
        Assert.Equal(expected.Order(), G502X.Order(new byte[255]).Order());
    }

    [Fact]
    public void Parts_of_one_plug_are_kept_together()
    {
        string Path(string mi, string id) => $@"\\?\hid#vid_046d&pid_c547&{mi}#{id}#{{4d1e55b2-f16f-11cf-88cb-001111000030}}";
        Assert.Equal(HidMouseFinder.Plug(Path("mi_02&col01", "8&2f8a1c3a&0&0000")), HidMouseFinder.Plug(Path("mi_02&col02", "8&2f8a1c3a&0&0001")));
        Assert.NotEqual(HidMouseFinder.Plug(Path("mi_02&col01", "8&2f8a1c3a&0&0000")), HidMouseFinder.Plug(Path("mi_02&col01", "8&99999999&0&0000")));
    }

    [Fact]
    public async Task Battery_follows_the_mouse()
    {
        Assert.Null(BatteryLevel.Read([0, 4, 0])); // only a rough level
        Assert.Equal(new BatteryLevel(0, false), BatteryLevel.Read([0, 1, 0]));
        var (mouse, input) = (new FakeMouse(), new FakeInput());
        using var player = new MacroPlayer(input);
        using var s = await Connect(mouse, player, input, DeviceSetup.Empty);
        Assert.Equal(new BatteryLevel(77, false), s.Battery);
        mouse.Charge(78, 4, 1, 1);
        Assert.Equal(new BatteryLevel(78, true), s.Battery);
        mouse.Unplug();
        await Wait.Until(() => s.Battery == null, "battery gone");
    }
}
