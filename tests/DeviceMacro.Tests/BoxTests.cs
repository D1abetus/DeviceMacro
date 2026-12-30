using DeviceMacro.App;
using DeviceMacro.Core;
using HidSharp.Reports;

namespace DeviceMacro.Tests;

public class BoxTests
{
    // What a G27 says of itself without Logitech's driver: hat, 22 buttons, steering, throttle, brake, clutch, shifter, reverse.
    public const string OwnWheel = "05 01 09 04 A1 01  15 00 25 07 35 00 46 3B 01 65 14 09 39 75 04 95 01 81 42  65 00 25 01 45 01 05 09 19 01 29 16 75 01 95 16 81 02 "
        + "26 FF 3F 46 FF 3F 75 0E 95 01 05 01 09 30 81 02  26 FF 00 46 FF 00 75 08 95 03 09 32 09 35 09 31 81 02  06 00 FF 09 01 95 02 81 02 "
        + "95 01 75 01 25 01 45 01 05 09 09 17 81 02  06 00 FF 09 01 95 07 81 02 C0";
    // With Logitech's driver: a wheel with a hat, 23 buttons and four axes, described the way joysticks do it.
    public const string Wheel = "05 01 09 04 A1 01  15 00 25 07 35 00 46 3B 01 65 14 09 39 75 04 95 01 81 42  65 00 25 01 45 01 05 09 19 01 29 17 75 01 95 17 81 02  75 05 95 01 81 03 "
        + "26 FF 00 46 FF 00 05 01 09 30 09 31 09 35 09 36 75 08 95 04 81 02 C0";
    // Report 8 with 30 single bits for the macro keys, and report 1 with the special key that is down.
    public const string Keys = "06 00 FF 09 01 A1 01  85 08 1A 01 FB 2A 1E FB 15 00 25 01 75 01 95 1E 81 02 75 02 95 01 81 03  85 01 1A 00 00 2A FF FF 15 00 27 FF FF 00 00 75 10 95 01 81 00 C0";

    public static ReportDescriptor Describe(string hex) => new(Convert.FromHexString(hex.Replace(" ", "")));

    [Fact]
    public void The_wheels_report_is_read_the_way_it_describes_itself()
    {
        var reader = new BoxReader(Describe(Wheel));
        // The hat up and to the right, the first and last button, the wheel in the middle, throttle down, brake up, clutch half way.
        uint bits = 1 | 1u << 4 | 1u << 26;
        byte[] report = [0, (byte)bits, (byte)(bits >> 8), (byte)(bits >> 16), (byte)(bits >> 24), 128, 0, 255, 120];
        var down = reader.Read(report).SelectMany(v => G27.Read(v, new(false, true), _ => false)).Where(b => b.Down).Select(b => b.Id).Order().ToList();
        Assert.Equal(new[] { "Clutch", "Left3", "PadRight", "PadUp", "Red1", "Throttle" }, down);
    }

    [Fact]
    public void Macro_keys_are_found_as_single_bits_and_special_keys_in_a_list()
    {
        var reader = new BoxReader(Describe(Keys));
        IEnumerable<string> Down(params byte[] report) => reader.Read(report).SelectMany(SideWinder.Read).Where(b => b.Down).Select(b => b.Id);
        Assert.Equal(["S1", "S6"], Down(8, 0b100001, 0, 0, 0));
        Assert.Empty(Down(8, 0, 0, 0, 0));
        Assert.Equal(["Record"], Down(1, 0x12, 0xFD));
        Assert.Equal(["Bank"], Down(1, 0x15, 0xFD));
        Assert.Empty(Down(1, 0, 0));
    }

    /// <summary>On Windows the reports arrive as long as the longest one, with zeros at the end.</summary>
    [Theory]
    [InlineData("0801000000", "S1")]
    [InlineData("0821000000000000", "S1,S6")]
    [InlineData("0800000000000000", "")]
    [InlineData("0100000000001100", "Record")]
    [InlineData("0100000000001400", "Bank")]
    [InlineData("0100000000001000", "")]
    [InlineData("01E9000000000000", "")]
    [InlineData("0700000000001100", "")]
    [InlineData("01", "")]
    public void SideWinder_reports_are_read_without_a_description(string report, string down) =>
        Assert.Equal(down, string.Join(",", SideWinder.ReadRaw(Convert.FromHexString(report)).SelectMany(SideWinder.Read).Where(b => b.Down).Select(b => b.Id)));

    [Fact]
    public async Task SideWinder_keys_run_macros_without_a_description()
    {
        var box = new FakeBox(SideWinder.X4, SideWinder.ReadRaw);
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new SideWinderSession(box, player, Setup("S1", "S6", "Record", "Bank"));
        s.Start();
        await Wait.Until(() => s.Status.Connected, "keyboard");
        foreach (string r in new[] { "0801000000000000", "0801000000000000", "0800000000000000", "0820000000000000", "0800000000000000", "0100000000001100", "0100000000000000", "0100000000001400", "0100000000000000" })
        {
            box.Say(Convert.FromHexString(r));
            await Task.Delay(40);
        }
        Assert.Equal(["text:S1", "text:S6", "text:Record", "text:Bank"], input.Log);
    }

    static byte[] Hands(uint bits, byte throttle = 255, byte brake = 255, byte clutch = 255) => [0, (byte)bits, (byte)(bits >> 8), (byte)(bits >> 16), (byte)(bits >> 24), 128, throttle, brake, clutch];
    const uint HatRest = 8;
    static uint Button(int number) => HatRest | 1u << (3 + number);

    static Macro Text(string t) => new() { Steps = [new() { Kind = StepKind.Text, Text = t }] };
    static DeviceSetup Setup(params string[] ids) => new(new(), ids.ToDictionary(i => i, i => (Macro?)Text(i)));

    [Fact]
    public async Task Wheel_buttons_gears_and_pedals_run_macros()
    {
        var box = new FakeBox(G27.Full, Describe(Wheel));
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new G27Session(box, player, Setup("Red1", "Gear2", "Gear3", "Brake", "PadLeft"));
        s.Start();
        await Wait.Until(() => s.Status.Connected, "wheel");
        async Task Next(string id)
        {
            int n = input.Log.Count + 1;
            await Wait.Until(() => input.Log.Count >= n || input.Log.LastOrDefault() == "text:" + id, id);
            Assert.Equal("text:" + id, input.Log.Last());
        }
        // Second gear is in and the brake has no power when the wheel is connected. The first press of a button counts all the same.
        box.Say(Hands(Button(14) | Button(1), brake: 0));
        await Next("Red1");
        box.Say(Hands(HatRest));
        box.Say(Hands(Button(15)));
        await Next("Gear3");
        box.Say(Hands(Button(14)));
        await Next("Gear2");
        box.Say(Hands(6)); // the hat to the left
        await Next("PadLeft");
        box.Say(Hands(HatRest, brake: 120));
        await Next("Brake");
        // Shaking around the half way does not press again, but a real new press does.
        box.Say(Hands(HatRest, brake: 135));
        box.Say(Hands(HatRest, brake: 120));
        await Task.Delay(100);
        Assert.Equal(5, input.Log.Count);
        box.Say(Hands(HatRest, brake: 200));
        box.Say(Hands(HatRest, brake: 20));
        await Wait.Until(() => input.Log.Count == 6, "second brake");
        Assert.Empty(box.Written);
    }

    [Fact]
    public async Task Wheel_is_switched_to_its_full_mode_only_when_asked()
    {
        var box = new FakeBox(G27.Simple, Describe(Wheel));
        using var player = new MacroPlayer(new FakeInput());
        using var s = new G27Session(box, player, DeviceSetup.Empty);
        s.Start();
        await Wait.Until(() => s.Status.Connected, "wheel");
        Assert.True(s.IsSimple);
        await Task.Delay(100);
        Assert.Empty(box.Written);
        s.Full = true;
        await Wait.Until(() => box.Written.Count == 2, "switch");
        Assert.Equal(["00F80A0000000000", "00F8090401000000"], box.Written);
        // The wheel leaves and comes back as a G27.
        box.Product = G27.Full;
        box.Leave();
        s.Reconnect();
        await Wait.Until(() => box.Written.Count == 3, "turning range");
        Assert.False(s.IsSimple);
        Assert.Equal("00F8818403000000", box.Written[2]);
    }

    /// <summary>A report of the wheel itself, 11 bytes after the number.</summary>
    static byte[] Own(uint buttons = 0, byte throttle = 255, byte brake = 255, byte clutch = 255, bool reverse = false)
    {
        ulong start = 8 | (ulong)buttons << 4 | 0x2000ul << 26;
        return [0, .. BitConverter.GetBytes(start)[..5], throttle, brake, clutch, 128, 128, (byte)(reverse ? 0x9D : 0x9C)];
    }

    [Fact]
    public async Task Clutch_and_buttons_are_found_without_Logitechs_driver()
    {
        var box = new FakeBox(G27.Full, Describe(OwnWheel));
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new G27Session(box, player, Setup("Clutch", "Throttle", "Brake", "Red1", "Black4", "Gear1", "Reverse"));
        var said = new List<string>();
        s.Detail += said.Add;
        s.Start();
        await Wait.Until(() => s.Status.Connected, "wheel");
        box.Say(Own());
        Assert.Equal(new WheelPosition(), s.Position with { Turn = 0 });
        Assert.Equal(0, s.Position.Turn, 3);
        box.Say(Own(clutch: 0));
        Assert.Equal((1, 0, 0), (s.Position.Clutch, s.Position.Brake, s.Position.Throttle));
        await Task.Delay(40);
        foreach (byte[] r in new[] { Own(throttle: 0), Own(brake: 0), Own(1u << 11), Own(1), Own(1u << 12), Own(reverse: true), Own() })
        {
            box.Say(r);
            await Task.Delay(40);
        }
        Assert.Equal(["text:Clutch", "text:Throttle", "text:Brake", "text:Red1", "text:Black4", "text:Gear1", "text:Reverse"], input.Log);
        Assert.Contains("31 = 255 of 0 to 255", said.Single(d => d.StartsWith("G27: axes")));
    }

    [Fact]
    public void Simple_mode_has_the_throttle_on_another_axis()
    {
        var layout = G27.LayoutOf([new(0x10030, 512, 0, 1023), new(0x10031, 0, 0, 255), new(0x10035, 255, 0, 255)]);
        Assert.Equal(new WheelPosition(0, 0, 0, 1), G27.Move(new(), new(0x10031, 0, 0, 255), layout));
    }

    static byte[] Turned(byte position, byte throttle = 255, byte brake = 255, byte clutch = 255) => [0, 8, 0, 0, 0, position, throttle, brake, clutch];

    [Fact]
    public async Task Pedal_starts_its_macro_at_the_chosen_point()
    {
        var box = new FakeBox(G27.Full, Describe(OwnWheel));
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var c = Config.Fresh();
        c.Current.PedalPoints = new() { Clutch = 20, Throttle = 80 };
        using var s = new G27Session(box, player, Setup("Clutch", "Throttle", "Brake") with { Pedals = c.SetupFor(DeviceIds.G27).Pedals });
        s.Start();
        await Wait.Until(() => s.Status.Connected, "wheel");
        static byte At(int percent) => (byte)Math.Round(255 - 2.55 * percent);
        async Task Say(int clutch, int throttle, params string[] typed)
        {
            box.Say(Own(clutch: At(clutch), throttle: At(throttle)));
            await Wait.Until(() => input.Log.Count >= typed.Length, $"{clutch}, {throttle}");
            await Task.Delay(50);
            Assert.Equal(typed.Select(t => "text:" + t), input.Log);
        }
        await Say(18, 78);
        await Say(22, 78, "Clutch");
        await Say(22, 82, "Clutch", "Throttle");
        // Still down a little above the point, and let go further up.
        await Say(15, 75, "Clutch", "Throttle");
        await Say(22, 82, "Clutch", "Throttle");
        await Say(5, 65, "Clutch", "Throttle");
        await Say(22, 65, "Clutch", "Throttle", "Clutch");
    }

    [Fact]
    public async Task Pedals_move_the_game_controller_as_deep_as_they_are()
    {
        var box = new FakeBox(G27.Full, Describe(OwnWheel));
        var pad = new FakeGamepad();
        using var gamepad = new Gamepad(pad.Open);
        using var player = new MacroPlayer(new FakeInput()) { Gamepad = gamepad };
        var c = Config.Fresh();
        void Give(string pedal, GamepadAxis axis) => c.Current.ButtonsOf(DeviceIds.G27)[pedal] = new() { Kind = ActionKind.Axis, Axis = axis };
        Give("Throttle", GamepadAxis.R2);
        Give("Brake", GamepadAxis.L2);
        using var s = new G27Session(box, player, c.SetupFor(DeviceIds.G27));
        s.Start();
        // Before a pedal is touched, so that a game finds it.
        await Wait.Until(() => pad.Log.Contains("plug PlayStation") && s.Status.Connected, "plugged");
        // A pedal without power looks like it is at the bottom.
        box.Say(Own(brake: 0));
        box.Say(Own(brake: 0, throttle: 204));
        Assert.Equal("[ R2=0.2]", pad.Log.Last());
        box.Say(Own(throttle: 102));
        Assert.Equal("[ L2=0 R2=0.6]", pad.Log.Last());
        box.Say(Own(throttle: 0, brake: 128, clutch: 0));
        Assert.Equal("[ L2=0.5 R2=1]", pad.Log.Last());
        // The clutch joins in at once, and the brake is let go when it is no longer for the game.
        c.Current.ButtonsOf(DeviceIds.G27).Remove("Brake");
        Give("Clutch", GamepadAxis.RightStickUp);
        s.SetUp(c.SetupFor(DeviceIds.G27));
        await Wait.Until(() => pad.Log.Last() == "[ R2=1 RightStickUp=1]", "changed");
        s.Off = true;
        await Wait.Until(() => pad.Log.Last() == "[]", "let go");
        Assert.Single(pad.Log, l => l.StartsWith("plug"));
    }

    [Fact]
    public async Task Missing_driver_is_told_once_and_the_macros_go_on()
    {
        var box = new FakeBox(G27.Full, Describe(OwnWheel));
        var pad = new FakeGamepad { Problem = "no driver" };
        var input = new FakeInput();
        using var gamepad = new Gamepad(pad.Open);
        using var player = new MacroPlayer(input) { Gamepad = gamepad };
        var told = new List<string>();
        player.Failed += (slot, why) => { lock (told) told.Add($"{slot} {why}"); };
        var setup = Setup("Brake") with { Axes = new Dictionary<string, GamepadAxis> { ["Throttle"] = GamepadAxis.R2 } };
        using var s = new G27Session(box, player, setup);
        s.Start();
        await Wait.Until(() => s.Status.Connected && told.Count > 0, "told");
        s.SetUp(setup with { });
        box.Say(Own());
        box.Say(Own(throttle: 0, brake: 0));
        await Wait.Until(() => input.Log.Count == 1, "macro");
        await Task.Delay(1200);
        Assert.Equal([MacroPlayer.Slot(DeviceIds.G27, "Throttle") + " no driver"], told);
        // The driver is there now, and Connect in the settings plugs the controller in with the pedal already down.
        pad.Problem = null;
        await gamepad.Connect();
        Assert.Equal("[ R2=1]", pad.Log.Last());
    }

    [Fact]
    public void Pedal_points_stay_off_the_ends_and_leave_the_forces_alone()
    {
        var c = Config.Fresh();
        Assert.Null(c.SetupFor(DeviceIds.G27).Pedals);
        c.Current.PedalPoints = new() { Clutch = -5, Brake = 100, Throttle = 60 };
        var read = Config.Parse(c.ToJson());
        Assert.Equal(new PedalPoints { Clutch = 5, Brake = 95, Throttle = 60 }, read.Current.PedalPoints);
        Assert.Null(read.SetupFor(DeviceIds.G27).Wheel);
        Assert.Null(read.SetupFor(DeviceIds.SideWinder).Pedals);
    }

    [Fact]
    public async Task Forces_are_set_only_when_asked_and_given_back()
    {
        var box = new FakeBox(G27.Full, Describe(Wheel));
        using var player = new MacroPlayer(new FakeInput());
        using var s = new G27Session(box, player, DeviceSetup.Empty);
        s.Start();
        await Wait.Until(() => s.Status.Connected, "wheel");
        await Task.Delay(100);
        Assert.Empty(box.Written);
        var c = Config.Fresh();
        c.Current.WheelTuning = new() { Range = 360, Stiffness = 40, Damping = 100, Centering = 50 };
        s.SetUp(c.SetupFor(DeviceIds.G27));
        await Wait.Until(() => box.Written.Count == 5, "forces");
        Assert.Equal(["00F5000000000000", "00F8816801000000", "00210B7F80440E80", "00410C0F000F00FF", "00810E6666660000"], box.Written);
        // Only what changes is sent.
        c.Current.WheelTuning.Damping = 0;
        s.SetUp(c.SetupFor(DeviceIds.G27));
        await Wait.Until(() => box.Written.Count == 6, "damping");
        Assert.Equal("0043000000000000", box.Written[5]);
        // Half of 40 and of 50.
        c.Current.WheelTuning.Overall = 50;
        s.SetUp(c.SetupFor(DeviceIds.G27));
        await Wait.Until(() => box.Written.Count == 8, "overall");
        Assert.Equal([Convert.ToHexString(WheelForce.Centering(25, 0)), Convert.ToHexString(WheelForce.Stiffness(20))], box.Written.Skip(6));
        s.Dispose();
        Assert.Equal(["0083000000000000", "0043000000000000", "0023000000000000", "0014000000000000", "00F8818403000000"], box.Written.Skip(8));
    }

    [Fact]
    public async Task Resistance_is_off_within_the_play()
    {
        var box = new FakeBox(G27.Full, Describe(Wheel));
        using var player = new MacroPlayer(new FakeInput());
        using var s = new G27Session(box, player, DeviceSetup.Empty with { Wheel = new() { Stiffness = 100, Centering = 0, Play = 90 } });
        s.Start();
        await Wait.Until(() => box.Written.Count == 5, "forces");
        Assert.Equal("00810EFFFFFF0000", box.Written[4]);
        box.Say(Turned(128));
        await Wait.Until(() => box.Written.Count == 6, "loose");
        Assert.Equal("0083000000000000", box.Written[5]);
        box.Say(Turned(0));
        await Wait.Until(() => box.Written.Count == 7, "stiff again");
        Assert.Equal("00810EFFFFFF0000", box.Written[6]);
    }

    [Fact]
    public async Task Position_follows_the_wheel_and_pedals()
    {
        var box = new FakeBox(G27.Full, Describe(Wheel));
        using var player = new MacroPlayer(new FakeInput());
        using var s = new G27Session(box, player, DeviceSetup.Empty);
        s.Start();
        await Wait.Until(() => s.Status.Connected, "wheel");
        box.Say(Turned(0, throttle: 0, brake: 204));
        Assert.Equal((-1, 0, 0.2, 1), (s.Position.Turn, s.Position.Clutch, Math.Round(s.Position.Brake, 3), s.Position.Throttle));
        box.Say(Turned(255, clutch: 0));
        Assert.Equal(new WheelPosition(1, 1, 0, 0), s.Position);
        Assert.Equal(900, s.Range);
    }

    [Fact]
    public void Play_moves_the_edges_of_the_spring()
    {
        // 90 of 900 degrees: a tenth of the way to each side.
        byte[] b = WheelForce.Centering(100, 0.1);
        int left = b[3] << 3 | b[6] >> 1 & 7, right = b[4] << 3 | b[6] >> 5;
        Assert.Equal((921, 1126, 0x77, 255), (left, right, b[5], b[7]));
    }

    [Fact]
    public async Task SideWinder_keys_run_macros_from_the_first_press()
    {
        var box = new FakeBox(SideWinder.X4, Describe(Keys));
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new SideWinderSession(box, player, Setup("S1", "S6", "Record", "Bank"));
        s.Start();
        await Wait.Until(() => s.Status.Connected, "keyboard");
        foreach (byte[] r in new byte[][] { [8, 1, 0, 0, 0], [8, 1, 0, 0, 0], [8, 0, 0, 0, 0], [8, 32, 0, 0, 0], [8, 0, 0, 0, 0], [1, 0x12, 0xFD], [1, 0, 0], [1, 0x12, 0xFD], [1, 0, 0], [1, 0x15, 0xFD], [1, 0, 0] })
        {
            box.Say(r);
            await Task.Delay(40);
        }
        Assert.Equal(["text:S1", "text:S6", "text:Record", "text:Record", "text:Bank"], input.Log);
    }

    [Theory, InlineData(0xC294, 0x1238, true), InlineData(0xC294, 0x1350, false), InlineData(0xC29B, 0x1238, false)]
    public void Other_old_wheels_are_not_taken_for_a_G27(int product, int version, bool simple) => Assert.Equal(simple, G27.IsSimple(product, version));
}

/// <summary>A device that only has buttons. Its reports go through the same reader as real ones.</summary>
public sealed class FakeBox(int product, Func<byte[], IReadOnlyList<BoxValue>> read) : IBoxFinder
{
    public FakeBox(int product, ReportDescriptor about) : this(product, new BoxReader(about).Read) { }

    Link? _link;
    public int Product { get; set; } = product;
    public List<string> Written { get; } = [];
    public IBoxLink? Open(out string problem)
    {
        problem = "";
        return _link = new Link(this, read);
    }
    public void Say(byte[] report) => _link!.Say(report);
    public void Leave() => _link!.Leave();

    sealed class Link(FakeBox box, Func<byte[], IReadOnlyList<BoxValue>> read) : IBoxLink
    {
        public int Product { get; } = box.Product;
        public event Action<IReadOnlyList<BoxValue>>? Report;
        public event Action? Lost;
        public void Start() { }
        public void Say(byte[] report) => Report?.Invoke(read(report));
        public void Leave() => Lost?.Invoke();
        public void Write(byte[] report) => box.Written.Add(Convert.ToHexString(report));
        public void Dispose() { }
    }
}
