using System.Collections.Concurrent;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>Stands in for the driver, and writes down what games would see.</summary>
sealed class FakeGamepad
{
    public readonly ConcurrentQueue<string> Log = new();
    public string? Problem;
    public bool Broken;

    public IGamepadLink Open(GamepadLook look)
    {
        if (Problem != null) throw new InvalidOperationException(Problem);
        Log.Enqueue("plug " + look);
        return new Link(this);
    }

    sealed class Link(FakeGamepad pad) : IGamepadLink
    {
        public void Send(GamepadState s)
        {
            if (pad.Broken) throw new IOException("gone");
            string sticks = (s.Left == default ? "" : $" L{s.Left.X},{s.Left.Y}") + (s.Right == default ? "" : $" R{s.Right.X},{s.Right.Y}");
            string depths = string.Concat((s.Depths ?? new Dictionary<GamepadAxis, double>()).OrderBy(d => d.Key).Select(d => FormattableString.Invariant($" {d.Key}={d.Value:0.##}")));
            pad.Log.Enqueue($"[{string.Join("+", s.Down.Order())}{sticks}{depths}]");
        }
        public void Dispose() => pad.Log.Enqueue("unplug");
    }
}

/// <summary>A controller of the person.</summary>
sealed class FakeController(ControllerKind kind) : IBoxFinder
{
    Link? _link;
    public readonly ConcurrentQueue<string> Written = new();
    public IBoxLink? Open(out string problem)
    {
        problem = "";
        return _link = new((int)kind, Written);
    }
    public void Hold(params GamepadButton[] down) => _link!.Say(Controllers.Values(down.ToHashSet()));
    public void Move(PadMotion to) => _link!.Move(to);
    public void Lose() => _link!.Lose();

    sealed class Link(int product, ConcurrentQueue<string> written) : IMotionLink
    {
        public int Product => product;
        public event Action<IReadOnlyList<BoxValue>>? Report;
        public event Action<PadMotion>? Moved;
        public event Action? Lost;
        public void Start() { }
        public void Say(IReadOnlyList<BoxValue> v) => Report?.Invoke(v);
        public void Move(PadMotion to) => Moved?.Invoke(to);
        public void Lose() => Lost?.Invoke();
        public void Write(byte[] report) => written.Enqueue(Convert.ToHexString(report));
        public void Dispose() { }
    }
}

public class ControllerTests
{
    static MacroStep Press(GamepadButton b) => new() { Kind = StepKind.GamepadPress, Gamepad = b };

    static async Task<string[]> Play(FakeGamepad fake, Macro m, Action<string>? failed = null)
    {
        using var pad = new Gamepad(fake.Open) { SettleMs = 0 };
        using var player = new MacroPlayer(new FakeInput()) { Gamepad = pad };
        player.Failed += (_, why) => failed?.Invoke(why);
        player.Press("a", m);
        await Wait.Until(() => !player.IsRunning("a"), "the macro");
        return [.. fake.Log];
    }

    [Fact]
    public async Task Macros_press_the_buttons_and_move_the_sticks()
    {
        var log = await Play(new(), new() { Steps =
        [
            Press(GamepadButton.Circle), Press(GamepadButton.Circle),
            new() { Kind = StepKind.GamepadDown, Gamepad = GamepadButton.R2 }, Press(GamepadButton.Cross), new() { Kind = StepKind.GamepadUp, Gamepad = GamepadButton.R2 },
            new() { Kind = StepKind.GamepadDown, Gamepad = GamepadButton.L1, Ms = 20 },
            new() { Kind = StepKind.GamepadStick, Stick = GamepadStick.Left, Way = StickWay.Up, Count = 50 },
            new() { Kind = StepKind.GamepadStick, Stick = GamepadStick.Right, Way = StickWay.DownLeft, Count = 100, Ms = 20 },
            new() { Kind = StepKind.GamepadStick, Stick = GamepadStick.Left, Way = StickWay.Center }
        ] });
        Assert.Equal(["plug PlayStation", "[Circle]", "[]", "[Circle]", "[]", "[R2]", "[Cross+R2]", "[R2]", "[]", "[L1]", "[]", "[ L0,50]", "[ L0,50 R-71,-71]", "[ L0,50]", "[]"], log);
    }

    [Fact]
    public async Task What_a_macro_leaves_down_is_let_go_at_its_end()
    {
        var log = await Play(new(), new() { Steps = [new() { Kind = StepKind.GamepadDown, Gamepad = GamepadButton.R1 }, new() { Kind = StepKind.GamepadStick, Way = StickWay.Left }] });
        Assert.Equal(["plug PlayStation", "[R1]", "[R1 L-100,0]", "[R1]", "[]"], log);
    }

    [Fact]
    public async Task A_held_button_keeps_the_controller_button_down()
    {
        var fake = new FakeGamepad();
        using var pad = new Gamepad(fake.Open) { SettleMs = 0 };
        using var player = new MacroPlayer(new FakeInput()) { Gamepad = pad };
        player.Press("a", new() { Repeat = RepeatMode.Hold, Steps = [Press(GamepadButton.R2)] });
        await Wait.Until(() => fake.Log.Contains("[R2]"), "press");
        await Task.Delay(150);
        Assert.Equal("[R2]", fake.Log.Last());
        player.Release("a");
        await Wait.Until(() => fake.Log.Last() == "[]", "release");
    }

    [Fact]
    public async Task Problems_stop_the_macro_and_are_told()
    {
        string? why = null;
        await Play(new() { Problem = "no driver" }, new() { Steps = [Press(GamepadButton.Cross)] }, w => why = w);
        Assert.Equal("no driver", why);
        await Play(new() { Broken = true }, new() { Steps = [Press(GamepadButton.Cross)] }, w => why = w);
        Assert.Contains("gone", why);
    }

    [Fact]
    public async Task Another_kind_takes_the_controller_out_first_and_games_get_time_to_notice_it()
    {
        var fake = new FakeGamepad();
        using var pad = new Gamepad(fake.Open) { SettleMs = 200 };
        long start = Environment.TickCount64;
        await Task.WhenAll(pad.Connect(), pad.Connect());
        Assert.InRange(Environment.TickCount64 - start, 150, 5000);
        pad.Look = GamepadLook.Xbox;
        Assert.False(pad.Connected);
        await pad.Connect();
        Assert.Equal(["plug PlayStation", "unplug", "plug Xbox"], fake.Log);
    }

    [Theory]
    [InlineData(ControllerKind.PlayStation4, false, "01 80 80 80 80 28 02 01 00 00", "Cross+R1+Ps")]
    [InlineData(ControllerKind.PlayStation4, true, "11 C0 00 80 80 80 80 41 08 02 00", "Circle+R2+Up+Right+Touchpad")]
    [InlineData(ControllerKind.PlayStation5, false, "01 80 80 80 80 00 00 07 84 30 00 00", "Triangle+Down+Options+Share")]
    [InlineData(ControllerKind.PlayStation5, true, "01 80 80 80 80 17 C4 00 00 00", "Square+L2+L3+R3+Up+Left")]
    [InlineData(ControllerKind.PlayStation5, true, "31 10 80 80 80 80 00 00 07 28 01 00 00", "Cross+L1")]
    [InlineData(ControllerKind.PlayStation5, true, "31 10 80 80 80 80 00 00 07 08 00 00 00", "")]
    [InlineData(ControllerKind.SwitchPro, true, "3F 81 12 02 00 80 00 80", "Cross+R2+Right+Options+Ps")]
    [InlineData(ControllerKind.SwitchPro, false, "30 05 91 48 09 C2 00 08", "Circle+L1+R1+L2+L3+Up+Share")]
    [InlineData(ControllerKind.SwitchPro, false, "81 01 00 03", null)]
    [InlineData(ControllerKind.PlayStation4, false, "01 80", null)]
    [InlineData(ControllerKind.PlayStation5, false, "01 80 80 80 80 00 00 07 08 00 C0 00", "L4+R4")]
    // These shorter reports have a running number where the DualSense Edge has its back buttons.
    [InlineData(ControllerKind.PlayStation4, false, "01 80 80 80 80 08 00 FC 00 00", "")]
    [InlineData(ControllerKind.PlayStation4, true, "11 C0 00 80 80 80 80 08 00 FC 00", "")]
    [InlineData(ControllerKind.PlayStation5, true, "01 80 80 80 80 08 00 FC 00 00", "")]
    [InlineData(ControllerKind.PlayStation5, true, "31 10 80 80 80 80 00 00 07 08 00 C0 00", "L4+R4")]
    [InlineData(ControllerKind.Steam, false, "42 07 12 01 02 08 00 00 00 00", "Circle+L2+L4+R5+Quick")]
    [InlineData(ControllerKind.Steam, true, "45 07 00 60 41 00 00 00 00 00", "Up+Options+Ps+PadRight")]
    [InlineData(ControllerKind.Steam, false, "43 07 00 60 41 00 00 00 00 00", null)]
    [InlineData(ControllerKind.Steam2015, false, "01 00 01 3C 05 00 00 00 A0 81 41 00 00", "Cross+Circle+L3+Up+L4+R4")]
    [InlineData(ControllerKind.Steam2015, false, "01 00 04 0B 05 00 00 00 A0 81 41 00 00", null)]
    public void Reports_are_read(ControllerKind kind, bool bluetooth, string hex, string? expected) =>
        Assert.Equal(expected, Controllers.Read(kind, Convert.FromHexString(hex.Replace(" ", "")), bluetooth) is { } down ? string.Join("+", down.Order()) : null);

    [Fact]
    public void Xbox_triggers_do_not_shake_at_the_half_way()
    {
        var down = Controllers.ReadXbox(0x2400, 128, 0, new HashSet<GamepadButton>());
        Assert.Equal([GamepadButton.Circle, GamepadButton.L2, GamepadButton.Ps], down.Order());
        Assert.Contains(GamepadButton.L2, Controllers.ReadXbox(0, 110, 110, down));
        Assert.Empty(Controllers.ReadXbox(0, 90, 110, down));
    }

    [Fact]
    public async Task Buttons_of_a_controller_run_macros_but_not_the_one_that_was_held_first()
    {
        var box = new FakeController(ControllerKind.PlayStation5);
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new ControllerSession(box, player, new(new(), new[] { "Ps", "Circle" }.ToDictionary(i => i, i => (Macro?)new Macro { Steps = [new() { Kind = StepKind.Text, Text = i }] })));
        s.Start();
        await Wait.Until(() => s.Status.Connected, "controller");
        Assert.Equal("PlayStation 5 controller", s.Status.Text);
        box.Hold(GamepadButton.Ps);
        box.Hold();
        box.Hold(GamepadButton.Circle);
        await Wait.Until(() => input.Log.Count == 1, "circle");
        box.Hold();
        box.Hold(GamepadButton.Ps);
        await Wait.Until(() => input.Log.Count == 2, "ps");
        Assert.Equal(["text:Circle", "text:Ps"], input.Log);
    }

    [Fact]
    public void The_first_Steam_Controller_has_a_zero_in_front_on_Windows_and_receivers_say_goodbye()
    {
        byte[] report = [0, 1, 0, 1, 0x3C, 0, 0, 0, 0, 0x80, .. new byte[55]];
        Assert.Equal([GamepadButton.Cross], Controllers.Read(ControllerKind.Steam2015, report, false)!);
        Assert.False(Controllers.IsGoodbye(ControllerKind.Steam2015, report));
        Assert.True(Controllers.IsGoodbye(ControllerKind.Steam2015, [0, 1, 0, 3, 1, 1, .. new byte[59]]));
        Assert.True(Controllers.IsGoodbye(ControllerKind.Steam, [0x79, 1]));
        Assert.False(Controllers.IsGoodbye(ControllerKind.Steam, [0x79, 2]));
        Assert.False(Controllers.IsGoodbye(ControllerKind.PlayStation4, [0x79, 1]));
    }

    [Fact]
    public void A_receiver_tells_if_its_controller_is_on_also_when_it_lies_still()
    {
        byte[] Old(params byte[] start) => [0, .. start, .. new byte[64 - start.Length]];
        Assert.True(Controllers.IsHere(ControllerKind.Steam2015, Old(1, 0, 1, 0x3C)));
        Assert.True(Controllers.IsHere(ControllerKind.Steam2015, Old(1, 0, 4, 11)));
        Assert.True(Controllers.IsHere(ControllerKind.Steam2015, Old(1, 0, 3, 1, 2)));
        Assert.False(Controllers.IsHere(ControllerKind.Steam2015, Old(1, 0, 3, 1, 1)));
        Assert.True(Controllers.IsHere(ControllerKind.Steam, [0x43, 1]));
        Assert.False(Controllers.IsHere(ControllerKind.Steam, [0x79, 1]));
        Assert.Equal([0, 0xB4], Controllers.SteamAsk(ControllerKind.Steam2015));
        Assert.Equal(true, Controllers.SteamAnswer([0, 0xB4, 1, 2]));
        Assert.Equal(false, Controllers.SteamAnswer([0, 0xB4, 1, 1]));
        Assert.Null(Controllers.SteamAnswer([0, 0x83, 1, 2]));
    }

    [Fact]
    public async Task Steam_Controller_stops_being_a_mouse_only_when_asked_and_gets_it_back()
    {
        var box = new FakeController(ControllerKind.Steam);
        using var player = new MacroPlayer(new FakeInput());
        using var s = new ControllerSession(box, player, DeviceSetup.Empty);
        s.Start();
        await Wait.Until(() => s.Status.Connected, "controller");
        await Task.Delay(100);
        Assert.Empty(box.Written);
        s.Quiet = true;
        await Wait.Until(() => box.Written.Count == 1, "off");
        s.Quiet = false;
        await Wait.Until(() => box.Written.Count == 2, "on");
        s.Quiet = true;
        await Wait.Until(() => box.Written.Count == 3, "off again");
        s.Off = true;
        await Wait.Until(() => box.Written.Count == 4, "let go");
        Assert.Equal(["018703090000", "018703090100", "018703090000", "018703090100"], box.Written);
    }

    static readonly GamepadState Pedals = new(new HashSet<GamepadButton>(), default, default,
        new Dictionary<GamepadAxis, double> { [GamepadAxis.L2] = 0.2, [GamepadAxis.R2] = 0.8, [GamepadAxis.RightStickUp] = 0.5 });

    [Fact]
    public void Pedals_and_macros_move_the_same_controller()
    {
        Assert.Equal((0.2, 0.8, (0, 0), (0, 0.5)), (Pedals.LeftTrigger, Pedals.RightTrigger, Pedals.LeftStick, Pedals.RightStick));
        var both = Pedals with { Down = new HashSet<GamepadButton> { GamepadButton.L2 }, Right = new(-100, 80) };
        Assert.Equal((1, 0.8, (-1, 1)), (both.LeftTrigger, both.RightTrigger, both.RightStick));
    }

    [Fact]
    public async Task A_step_turns_the_mouse_of_the_Steam_Controller_on_and_off()
    {
        var box = new FakeController(ControllerKind.Steam);
        using var player = new MacroPlayer(new FakeInput());
        using var s = new ControllerSession(box, player, DeviceSetup.Empty);
        player.SteamMouse = s.TurnMouse;
        string? failed = null;
        int turned = 0;
        player.Failed += (_, why) => failed = why;
        s.QuietTurned += () => turned++;
        async Task Run(Turn? turn)
        {
            player.Press("a", new Macro { Steps = [new() { Kind = StepKind.SteamMouse, Turn = turn }] });
            await Wait.Until(() => !player.IsRunning("a"), "the macro");
        }
        await Run(null);
        Assert.Equal(("No Steam Controller is connected.", false), (failed, s.Quiet));
        s.Start();
        await Wait.Until(() => s.Status.Connected, "controller");
        foreach (var (turn, quiet) in new (Turn?, bool)[] { (null, true), (null, false), (Turn.Off, true), (Turn.Off, true), (Turn.On, false) })
        {
            await Run(turn);
            Assert.Equal(quiet, s.Quiet);
        }
        Assert.Equal(5, turned);
    }

    [Fact]
    public async Task Buttons_of_a_Steam_Controller_are_themselves_in_games_until_something_else_is_chosen()
    {
        var box = new FakeController(ControllerKind.Steam2015);
        var fake = new FakeGamepad();
        var input = new FakeInput();
        using var pad = new Gamepad(fake.Open) { SettleMs = 0 };
        using var player = new MacroPlayer(input) { Gamepad = pad };
        using var s = new ControllerSession(box, player, new(new(), new Dictionary<string, Macro?> { ["Square"] = new() { Steps = [new() { Kind = StepKind.Text, Text = "x" }] }, ["L1"] = null, ["R2"] = null }));
        s.Start();
        await Wait.Until(() => pad.Connected, "the game's controller");
        await Task.Delay(50);
        void Now(string expected) => Assert.Equal(expected, fake.Log.Last());
        box.Hold(GamepadButton.Ps);
        Now("[]"); // It switched the controller on.
        box.Hold();
        box.Hold(GamepadButton.Ps, GamepadButton.Circle);
        Now("[Circle+Ps]");
        box.Hold(GamepadButton.Square, GamepadButton.L1, GamepadButton.L4, GamepadButton.PadRight);
        Now("[R3]");
        await Wait.Until(() => input.Log.Count == 1, "the macro");
        box.Hold(GamepadButton.L2, GamepadButton.R2);
        Now("[L2]");
        box.Move(new(-0.5, 1, 0.25, 0, 0.75, 1));
        Now("[ L2=0.75 LeftStickUp=1 LeftStickLeft=0.5 RightStickRight=0.25]");
        // A macro does not let go of what the person holds.
        pad.Press(GamepadButton.L2, true);
        pad.Press(GamepadButton.L2, false);
        Now("[ L2=0.75 LeftStickUp=1 LeftStickLeft=0.5 RightStickRight=0.25]");
        s.SetUp(DeviceSetup.Empty);
        await Wait.Until(() => fake.Log.Last().Contains("R2=1"), "the new choice");
        box.Lose();
        await Wait.Until(() => fake.Log.Last() == "[]", "let go");
        Assert.True(pad.Connected);
        await Wait.Until(() => s.Status.Connected, "again");
        s.PassOn = false;
        await Wait.Until(() => fake.Log.Last() == "unplug", "off");
        box.Hold();
        box.Hold(GamepadButton.Circle);
        Assert.Equal("unplug", fake.Log.Last());
    }

    [Fact]
    public async Task Pedals_and_a_Steam_Controller_share_the_controller_of_the_games()
    {
        var box = new FakeController(ControllerKind.Steam2015);
        var fake = new FakeGamepad();
        using var pad = new Gamepad(fake.Open) { SettleMs = 0 };
        using var player = new MacroPlayer(new FakeInput()) { Gamepad = pad };
        using var s = new ControllerSession(box, player, DeviceSetup.Empty);
        s.Start();
        await Wait.Until(() => pad.Connected, "the game's controller");
        await Task.Delay(50);
        box.Hold();
        // What the G27 does when a pedal moves something.
        pad.Plug();
        pad.Hold(new Dictionary<GamepadAxis, double> { [GamepadAxis.R2] = 0.5 });
        box.Move(new(0, 0, 0, 0, 0, 0.25));
        Assert.Equal("[ R2=0.5]", fake.Log.Last());
        box.Move(new(0, 0, 0, 0, 0, 0.75));
        Assert.Equal("[ R2=0.75]", fake.Log.Last());
        box.Hold(GamepadButton.Circle);
        pad.Hold(new Dictionary<GamepadAxis, double>());
        Assert.Equal("[Circle R2=0.75]", fake.Log.Last());
        // The pedals keep it when the Steam Controller does not need it.
        s.PassOn = false;
        await Wait.Until(() => fake.Log.Last() == "[]", "let go");
        await Task.Delay(100);
        Assert.True(pad.Connected);
        Assert.Single(fake.Log, l => l.StartsWith("plug"));
    }

    [Fact]
    public async Task Only_a_Steam_Controller_is_shown_to_games_and_a_missing_driver_does_not_stop_macros()
    {
        var fake = new FakeGamepad();
        using var pad = new Gamepad(fake.Open) { SettleMs = 0 };
        using var player = new MacroPlayer(new FakeInput()) { Gamepad = pad };
        using (var other = new ControllerSession(new FakeController(ControllerKind.PlayStation4), player, DeviceSetup.Empty))
        {
            other.Start();
            await Wait.Until(() => other.Status.Connected, "controller");
            await Task.Delay(100);
            Assert.Empty(fake.Log);
        }
        fake.Problem = "No driver.";
        var box = new FakeController(ControllerKind.Steam);
        using var s = new ControllerSession(box, player, DeviceSetup.Empty);
        int changes = 0;
        s.PassChanged += () => changes++;
        s.Start();
        await Wait.Until(() => s.PassProblem == "No driver.", "the reason");
        box.Hold();
        box.Hold(GamepadButton.Circle);
        s.SetUp(DeviceSetup.Empty);
        await Task.Delay(100);
        Assert.Equal((1, true), (changes, s.Status.Connected));
        // The other kind is tried at once.
        fake.Problem = null;
        pad.Look = GamepadLook.Xbox;
        s.SetUp(DeviceSetup.Empty);
        await Wait.Until(() => s.PassProblem == null && fake.Log.Last() == "[Circle]", "seen");
        // The person takes it out, and it stays out. Another kind comes in its place.
        pad.Disconnect();
        s.SetUp(DeviceSetup.Empty);
        await Task.Delay(100);
        Assert.False(pad.Connected);
        pad.Look = GamepadLook.PlayStation;
        s.SetUp(DeviceSetup.Empty);
        await Wait.Until(() => pad.Connected, "the other kind");
    }

    [Fact]
    public void Sticks_pads_and_triggers_of_Steam_Controllers_are_read()
    {
        byte[] Old(int third, params byte[] sticks) => [0, 1, 0, 1, 0x3C, 0, 0, 0, 0, 0, 0, (byte)third, 128, 255, 0, 0, 0, .. sticks, .. new byte[40]];
        var stick = Controllers.ReadMotion(ControllerKind.Steam2015, Old(0, 0xFF, 0x7F, 0, 0x80, 0, 0x40, 0, 0), default);
        Assert.Equal((1, -1, 0), (stick.LeftX, stick.LeftY, stick.RightY));
        Assert.Equal((0.5, 0.5, 1), (Math.Round(stick.RightX, 2), Math.Round(stick.LeftPull, 2), stick.RightPull));
        // The same numbers are of the left pad while it is touched.
        Assert.Equal((0, 0), Controllers.ReadMotion(ControllerKind.Steam2015, Old(0x08, 0xFF, 0x7F, 0, 0x80, 0, 0, 0, 0), stick) is var a ? (a.LeftX, a.LeftY) : default);
        Assert.Equal((1, -1), Controllers.ReadMotion(ControllerKind.Steam2015, Old(0x88, 0, 0, 0, 0, 0, 0, 0, 0), stick) is var b ? (b.LeftX, b.LeftY) : default);
        Assert.Equal(stick, Controllers.ReadMotion(ControllerKind.Steam2015, [0, 1, 0, 4, 11, .. new byte[60]], stick));
        Assert.Equal(new(1, 0, 0, -1, 1, 0), Controllers.ReadMotion(ControllerKind.Steam, [0x45, 0, 0, 0, 0, 0, 0xFF, 0x7F, 0, 0, 0xFF, 0x7F, 0, 0, 0, 0, 0, 0x80, 0, 0], default));
    }

    /// <summary>Does nothing off Windows, or without the driver. The GitHub build runs it on Windows.</summary>
    [Fact]
    public async Task Windows_sees_the_controller_and_it_starts_no_macros()
    {
        if (!OperatingSystem.IsWindows()) return;
        bool wanted = Environment.GetEnvironmentVariable("GAMEPAD_DRIVER") == "1";
        foreach (var look in new[] { GamepadLook.Xbox, GamepadLook.PlayStation })
        {
            IGamepadLink link;
            try { link = VigemGamepad.Open(look); }
            catch (InvalidOperationException e) when (!wanted && e.Message.Contains("ViGEmBus driver")) { return; }
            using (link)
            {
                Assert.Null(new ControllerFinder().Open(out _));
                var state = new GamepadState(new HashSet<GamepadButton> { GamepadButton.Circle, GamepadButton.R2, GamepadButton.Left }, new(0, 100), default);
                if (look == GamepadLook.Xbox)
                {
                    link.Send(state);
                    var seen = new HashSet<GamepadButton>();
                    int slot = ControllerFinder.Slots().Single(), up = 0;
                    await Wait.Until(() => ControllerFinder.TryRead(slot, out var x) && (up = x.LeftY) >= 0 && state.Down.SetEquals(Controllers.ReadXbox(x.Buttons, x.LeftTrigger, x.RightTrigger, seen)), "the Xbox buttons");
                    Assert.Equal(short.MaxValue, up);
                    link.Send(Pedals);
                    await Wait.Until(() => ControllerFinder.TryRead(slot, out var x) && (x.LeftTrigger, x.RightTrigger) == (51, 204), "the depths of the triggers");
                }
                else
                {
                    var device = HidSharp.DeviceList.Local.GetHidDevices(Controllers.Sony).Single();
                    using var stream = device.Open();
                    stream.ReadTimeout = 3000;
                    byte[] report = [];
                    await Wait.Until(() => { link.Send(state); report = stream.Read(); return Controllers.Read(ControllerKind.PlayStation4, report, false)?.SetEquals(state.Down) == true; }, "the PlayStation buttons");
                    Assert.Equal((128, 0, 255), (report[1], report[2], report[9]));
                    // A stick that is half way up, and the triggers.
                    await Wait.Until(() => { link.Send(Pedals); report = stream.Read(); return (report[3], report[4], report[8], report[9]) == (128, 64, 51, 204); }, "the depths of the pedals");
                }
            }
            await Task.Delay(1000);
        }
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public async Task The_first_Steam_Controller_has_its_own_picture_also_while_it_is_off()
    {
        File.Delete(Paths.Config);
        var box = new FakeController(ControllerKind.Steam2015);
        using var model = new AppModel(new FakeKeyboard { Present = false }, new FakeInput(), controller: box);
        var w = new MainWindow(model) { Width = 1280, Height = 860 };
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Tabs(w, "Game controller") && model.Controller!.Status.Connected && model.Config.LastController != null; }, "controller");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(ControllerKind.Steam2015, model.Config.LastController);
        ClickAll(w, w.Controller!.View, w.Controller.Buttons, ControllerLook.Steam2015.Buttons.Select(b => b.Id));
        box.Hold();
        box.Hold(GamepadButton.Cross);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return w.Controller.View.Selected == "Cross"; }, "A");
        Shot(w, "115-steam-controller-2015");

        var tab = w.Controller;
        string Does(string id) => tab.View.Describe!(id);
        Assert.Equal(["B", "Y", "Arrow up", "Right stick pressed", "Nothing"], new[] { "Circle", "Triangle", "Up", "PadRight", "L4" }.Select(Does));
        var quiet = tab.GetVisualDescendants().OfType<CheckBox>().Single(c => (c.Content as string)!.StartsWith("Stop the Steam"));
        tab.Buttons.Pick("R4");
        Choose(tab.Buttons, "Steam Controller", "Mouse and keys on or off");
        Assert.Equal("Mouse and keys on or off", Does("R4"));
        foreach (bool on in new[] { true, false })
        {
            box.Hold(GamepadButton.R4);
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return quiet.IsChecked == on && model.Config.SteamQuiet == on; }, $"{on}");
            box.Hold();
        }
        Shot(w, "116-steam-controller-mouse-button");
        var step = new StepDialog(model, new() { Kind = StepKind.SteamMouse }, "Steam Controller's mouse and keyboard");
        step.Show();
        Shot(step, "117-steam-mouse-step");
        step.Close();
        w.Close();

        // A new start, before the controller is switched on.
        using var later = new AppModel(new FakeKeyboard { Present = false }, new FakeInput());
        later.Config.LastController = ControllerKind.Steam2015;
        using var player = new MacroPlayer(new FakeInput());
        using var session = new ControllerSession(box, player, DeviceSetup.Empty);
        var page = new ControllerPage(later, session);
        page.View.Select("PadRight");
        Assert.Equal("PadRight", page.Buttons.Button);
        later.Config.LastController = null;
        Assert.Equal("Cross", new ControllerPage(later, session).View.Selected);
    }

    /// <summary>What the person's own controller sent (2026-12-30), after the zero, the header and the counter.</summary>
    [Theory]
    [InlineData("000000 0000", "")]
    [InlineData("000010 0000", "")] // A finger on the right pad.
    [InlineData("000014 0000", "PadRight")]
    [InlineData("200000 0000", "Circle")]
    [InlineData("100000 0000", "Triangle")]
    [InlineData("400000 0000", "Square")]
    [InlineData("800000 0000", "Cross")]
    [InlineData("000042 0000", "L3")]
    [InlineData("001000 0000", "Share")]
    [InlineData("00020A 0000", "Right")]
    [InlineData("00010A 0000", "Up")]
    [InlineData("00080A 0000", "Down")]
    [InlineData("00040A 0000", "Left")]
    [InlineData("080000 0000", "L1")]
    [InlineData("040000 0000", "R1")]
    [InlineData("010000 00FF", "R2")]
    [InlineData("020000 FF00", "L2")]
    public void Reads_what_a_real_first_Steam_Controller_sent(string sent, string buttons) =>
        Assert.Equal(buttons, string.Join("+", Controllers.Read(ControllerKind.Steam2015, [.. Convert.FromHexString("000100013C2A050000" + sent.Replace(" ", "")), .. new byte[51]], false)!));

    [AvaloniaFact]
    public async Task Controller_steps_the_driver_and_the_persons_own_controller()
    {
        File.Delete(Paths.Config);
        var fake = new FakeGamepad();
        var box = new FakeController(ControllerKind.Steam);
        using var model = new AppModel(new FakeKeyboard { Present = false }, new FakeInput(), gamepad: fake.Open, controller: box);
        var w = new MainWindow(model) { Width = 1280, Height = 860 };
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Tabs(w, "Game controller") && model.Controller!.Status.Connected; }, "controller");
        ClickAll(w, w.Controller!.View, w.Controller.Buttons, ControllerLook.Look.Buttons.Select(b => b.Id));
        Shot(w, "110-game-controller");
        w.Controller.Show(1);
        Dispatcher.UIThread.RunJobs();
        ClickAll(w, w.Controller.View, w.Controller.Buttons, ControllerLook.Back.Buttons.Select(b => b.Id));
        Shot(w, "114-steam-controller-back");
        Assert.Equal(Controllers.Controls.Count, ControllerLook.Look.Buttons.Count + ControllerLook.Back.Buttons.Count);
        box.Hold();
        box.Hold(GamepadButton.Square);

        var press = new StepDialog(model, new() { Kind = StepKind.GamepadPress, Gamepad = GamepadButton.Circle }, "Press a controller button");
        press.Show();
        Shot(press, "111-controller-button");
        Click(press, "Hold");
        Assert.Equal((StepKind.GamepadDown, 500), (press.Step.Kind, press.Step.Ms));
        Assert.Equal("Hold Circle / B on the controller for 500 ms", MacroText.Describe(press.Step));
        press.Close();
        var stick = new StepDialog(model, new() { Kind = StepKind.GamepadStick, Way = StickWay.UpRight, Count = 60, Ms = 500 }, "Move a stick");
        stick.Show();
        Shot(stick, "112-controller-stick");
        Assert.Equal("Move the left stick up and right 60 % for 500 ms", MacroText.Describe(stick.Step));
        Click(stick, "Until another step moves it");
        Assert.Null(stick.Step.Ms);
        stick.Close();

        OpenPart(w, "Home");
        Click(w, "Settings");
        w.GetVisualDescendants().OfType<TabItem>().First(t => t.Header as string == "Connections").IsSelected = true;
        Dispatcher.UIThread.RunJobs();
        var kind = w.GetVisualDescendants().OfType<ComboBox>().Single(c => Avalonia.Automation.AutomationProperties.GetName(c) == "Kind of controller");
        kind.SelectedIndex = 1;
        Assert.Equal(GamepadLook.Xbox, model.Config.GamepadLook);
        var connect = w.GetVisualDescendants().OfType<Button>().Last(b => b.Content as string == "Connect");
        connect.BringIntoView();
        Press(connect);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "The controller is connected."); }, "connected");
        Shot(w, "113-controller-settings");
        // The Steam Controller brought in the first one.
        Assert.Equal(["plug PlayStation", "unplug", "plug Xbox"], fake.Log.Where(l => l[0] != '['));
        w.Close();
    }
}
