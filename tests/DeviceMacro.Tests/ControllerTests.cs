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
            pad.Log.Enqueue($"[{string.Join("+", s.Down.Order())}{sticks}]");
        }
        public void Dispose() => pad.Log.Enqueue("unplug");
    }
}

/// <summary>A controller of the person.</summary>
sealed class FakeController(ControllerKind kind) : IBoxFinder
{
    Link? _link;
    public IBoxLink? Open(out string problem)
    {
        problem = "";
        return _link = new((int)kind);
    }
    public void Hold(params GamepadButton[] down) => _link!.Say(Controllers.Values(down.ToHashSet()));

    sealed class Link(int product) : IBoxLink
    {
        public int Product => product;
        public event Action<IReadOnlyList<BoxValue>>? Report;
        public event Action? Lost { add { } remove { } }
        public void Start() { }
        public void Say(IReadOnlyList<BoxValue> v) => Report?.Invoke(v);
        public void Write(byte[] report) { }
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

    /// <summary>Does nothing off Windows, or without the driver. The GitHub build runs it on Windows.</summary>
    [Fact]
    public async Task Windows_sees_the_controller_and_it_starts_no_macros()
    {
        if (!OperatingSystem.IsWindows()) return;
        bool wanted = Environment.GetEnvironmentVariable("GAMEPAD_DRIVER") == "1";
        foreach (var look in Enum.GetValues<GamepadLook>())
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
                }
                else
                {
                    var device = HidSharp.DeviceList.Local.GetHidDevices(Controllers.Sony).Single();
                    using var stream = device.Open();
                    stream.ReadTimeout = 3000;
                    byte[] report = [];
                    await Wait.Until(() => { link.Send(state); report = stream.Read(); return Controllers.Read(ControllerKind.PlayStation4, report, false)?.SetEquals(state.Down) == true; }, "the PlayStation buttons");
                    Assert.Equal((128, 0, 255), (report[1], report[2], report[9]));
                }
            }
            await Task.Delay(1000);
        }
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public async Task Controller_steps_the_driver_and_the_persons_own_controller()
    {
        File.Delete(Paths.Config);
        var fake = new FakeGamepad();
        var box = new FakeController(ControllerKind.Xbox);
        using var model = new AppModel(new FakeKeyboard { Present = false }, new FakeInput(), gamepad: fake.Open, controller: box);
        var w = new MainWindow(model) { Width = 1280, Height = 860 };
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Tabs(w, "Game controller") && model.Controller!.Status.Connected; }, "controller");
        ClickAll(w, w.Controller!.View, w.Controller.Buttons, Controllers.Controls.Select(c => c.Id));
        Shot(w, "110-game-controller");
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
        Assert.Equal(["plug Xbox"], fake.Log);
        w.Close();
    }
}
