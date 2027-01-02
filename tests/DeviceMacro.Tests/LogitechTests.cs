using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>The Logitech devices that came in version 0.17.0.</summary>
public class LogitechTests
{
    static Macro Text(string t) => new() { Steps = [new() { Kind = StepKind.Text, Text = t }] };
    static DeviceSetup Setup(params (string Id, Macro? Macro)[] buttons) => new(new(), buttons.ToDictionary(b => b.Id, b => b.Macro));
    static DeviceSetup Lit(MouseLight light) => new(new(), new Dictionary<string, Macro?>(), new() { Light = light });
    static FakeLogi Keyboard()
    {
        FakeLogi k = new("G915 WIRELESS RGB MECHANICAL GAMING KEYBOARD", 0x407E);
        return k.With(0x0005, (_, _) => null).With(0x8010, (f, a) => f == 2 ? k.Do($"take {a[0]}") : null).With(0x8020, (_, _) => null).With(0x8030, (_, _) => null).With(0x1001, (_, _) => [0x0F, 0xA0, 0]);
    }

    static async Task<T> Up<T>(T s, Action start) where T : IDeviceSession
    {
        start();
        await Wait.Until(() => s.Status.Connected, "device");
        return s;
    }

    [Fact]
    public async Task G915_gives_its_keys_only_while_something_is_set()
    {
        var k = Keyboard();
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new LogiKeysSession(k, player, DeviceSetup.Empty);
        await Up(s, s.Start);
        Assert.Equal("G915, wireless", s.Status.Text);
        Assert.Equal(80, s.Battery!.Percent);
        Assert.Empty(k.Calls);

        s.SetUp(Setup(("G2", Text("hi")), ("M3", Text("mode"))));
        await Wait.Until(() => k.Calls.Contains("take 1"), "keys taken");
        k.Tell(0x8010, 0b10);
        k.Tell(0x8010, 0b10);
        k.Tell(0x8010, 0);
        await Wait.Until(() => input.Log.Count == 1, "G2");
        k.Tell(0x8020, 0b100);
        await Wait.Until(() => input.Log.Count == 2, "M3");
        Assert.Equal(["text:hi", "text:mode"], input.Log);

        s.SetUp(DeviceSetup.Empty);
        await Wait.Until(() => k.Calls.Contains("take 0"), "keys given back");
    }

    [Theory, InlineData("G915 TKL LIGHTSPEED"), InlineData("G502 X PLUS"), InlineData("G915 X LIGHTSPEED TKL")]
    public void Keyboards_without_known_G_keys_are_left_alone(string name) => Assert.Null(LogiKeys.ByName(name));

    [Fact]
    public async Task Old_M705_gives_its_three_extra_buttons_and_gets_its_settings_back()
    {
        var m = new FakeLogi("", Marathon.Old, place: 4).Register(0x00, 0x10, 0, 0).Register(0x01, 0x02, 0, 0).Register(0x0D, 0x41, 0, 0);
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var s = new MarathonSession(m, player, input, DeviceSetup.Empty);
        await Up(s, s.Start);
        Assert.True(s.IsOld);
        Assert.Equal(65, s.Battery!.Percent);
        // It is tried whether the mouse can report its buttons, and put back.
        Assert.Equal(["register 00 180000", "register 00 100000"], m.Calls);
        Assert.False(s.IsSilent);
        m.Calls.Clear();

        s.SetUp(Setup(("Thumb", Text("thumb"))));
        await Wait.Until(() => m.Calls.Count == 2, "buttons taken");
        Assert.Equal(["register 00 180000", "register 01 000000"], m.Calls);
        m.Send(0x10, 4, 0x06, 0x20, 0, 0, 0);
        m.Send(0x10, 4, 0x06, 0, 0, 0, 0);
        await Wait.Until(() => input.Log.Contains("text:thumb"), "thumb button");
        // The sides of the wheel come along, so they scroll from here.
        m.Send(0x10, 4, 0x06, 0x40, 0, 0, 0);
        await Wait.Until(() => input.Log.Contains("scroll:0,-120"), "wheel left");
        m.Send(0x10, 4, 0x06, 0, 0, 0, 0);

        s.Dispose();
        Assert.Equal(["register 00 100000", "register 01 020000"], m.Calls.Skip(2));
    }

    [Fact]
    public async Task Old_M705_that_reports_nothing_gives_its_thumb_button_through_Windows()
    {
        // As an earlier version of the app left it: the sides of the wheel look like the thumb button.
        var m = new FakeLogi("", Marathon.Old, place: 1, product: 0xC52B) { NoExtraButtons = true }.Register(0x00, 0x10, 0, 0).Register(0x01, 0, 0, 0).Register(0x0D, 0x41, 0, 0);
        var input = new FakeInput();
        var windows = new FakeNameless();
        using var player = new MacroPlayer(input);
        int longest = MarathonSession.LongestPress, press = MarathonSession.PressMs, deaf = MarathonSession.DeafMs;
        (MarathonSession.LongestPress, MarathonSession.DeafMs) = (1500, 0);
        try
        {
            using var s = new MarathonSession(m, player, input, DeviceSetup.Empty, windows);
            await Up(s, s.Start);
            Assert.True(s.IsSilent);
            Assert.Equal(["Thumb"], s.Controls.Where(c => !c.Locked).Select(c => c.Id));
            Assert.Equal(["register 00 180000", "register 01 020000"], m.Calls);
            Assert.False(windows.Watched);

            s.SetUp(Setup(("Thumb", Macro.Holding(new() { Kind = StepKind.KeyDown, Key = "KeyA" }))));
            await Wait.Until(() => windows.Watched, "listening");
            Assert.Equal(0xC52B, windows.Product);
            async Task Presses(int count)
            {
                await Wait.Until(() => input.Log.Count >= count * 2, $"press {count}");
                await Task.Delay(60);
                Assert.Equal(Enumerable.Repeat(new[] { "+KeyA", "-KeyA" }, count).SelectMany(x => x), input.Log);
            }
            windows.Send();
            await Presses(1); // let go by itself, although the release has not come
            windows.Send();
            await Presses(1); // that was the release
            // A movement hid this release, so the next press is taken for it, and the release after that makes the press.
            windows.Send();
            await Presses(2);
            windows.Send();
            await Presses(2);
            windows.Send();
            await Presses(3);
            // Much later it can't be a release any more.
            await Task.Delay(MarathonSession.LongestPress);
            windows.Send();
            await Presses(4);

            // Nothing stays down when the button gets something else to do, and then nobody listens.
            await Task.Delay(MarathonSession.LongestPress);
            MarathonSession.PressMs = 60000;
            windows.Send();
            await Wait.Until(() => input.Log.Count == 9, "down");
            s.SetUp(DeviceSetup.Empty);
            await Wait.Until(() => !windows.Watched && input.Log.Count == 10, "given back");
            Assert.Equal(2, m.Calls.Count);
        }
        finally { (MarathonSession.LongestPress, MarathonSession.PressMs, MarathonSession.DeafMs) = (longest, press, deaf); }
    }

    [Theory]
    [InlineData(@"\\?\HID#VID_046D&PID_C52B&MI_01&Col01#8&1a2b3c&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}", true)]
    [InlineData(@"\\?\HID#VID_046D&PID_C53A&MI_01&Col01#8&1a2b3c&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}", false)]
    [InlineData("", false)]
    public void Empty_events_are_taken_only_from_the_receiver_of_the_M705(string name, bool ours) => Assert.Equal(ours, DeviceMacro.App.NamelessButtons.IsFrom(name, 0xC52B));

    [Fact]
    public async Task New_M705_gives_the_buttons_that_have_something_set()
    {
        FakeLogi m = new("Marathon Mouse/Performance Plus M705", Marathon.New, place: 2);
        m.With(0x0005, (_, _) => null).With(0x1B04, (f, a) => f == 3 ? m.Do($"{a[1]:X2} {a[2]}") : null).With(0x1000, (_, _) => [50, 20, 0]);
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var s = new MarathonSession(m, player, input, Setup(("Middle", Text("mid"))));
        await Up(s, s.Start);
        Assert.False(s.IsOld);
        Assert.Equal(50, s.Battery!.Percent);
        m.Tell(0x1B04, 0, 0x52);
        await Wait.Until(() => input.Log.Contains("text:mid"), "middle button");
        s.Dispose();
        Assert.Equal(["52 3", "52 2"], m.Calls);
    }

    // The right side is a second pair of back and forward on this one, and the two DPI buttons are the other way around.
    const string G900 = "80010001800100028001000480010008800100108001000880010010900300009004000090010000" + "90020000";

    [Fact]
    public async Task G900_has_its_own_buttons()
    {
        var m = FakeLogi.Mouse("G900 Chaos Spectrum Gaming Mouse", 0x4053, G900);
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new MouseSession(m, player, input, Setup(("RightForward", Text("right"))));
        await Up(s, s.Start);
        Assert.Equal("G900, wireless", s.Status.Text);
        // The one with a macro is silent, and the other one on the right keeps what the mouse has stored.
        Assert.Contains("map 1,2,3,4,5,4,0,0,0,0,0", m.Calls);
        m.Buttons(1 << 6);
        m.Buttons(0);
        await Wait.Until(() => input.Log.Contains("text:right"), "right side");
        m.Buttons(1 << 7);
        m.Buttons(0);
        await Wait.Until(() => m.Calls.Last() == "dpi 800", "DPI up");
        Assert.DoesNotContain(m.Calls, c => c.StartsWith("refused"));
    }

    [Fact]
    public async Task G_Pro_Wireless_steps_through_the_speeds_with_the_button_under_it()
    {
        var m = FakeLogi.Mouse("G Pro Wireless Gaming Mouse", 0x4079, "8001000180010002800100048001000880010010900500008000FFFF8000FFFF");
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new MouseSession(m, player, input, Setup(("Back", null)));
        await Up(s, s.Start);
        Assert.Equal("G PRO Wireless, wireless", s.Status.Text);
        Assert.Contains("map 1,2,3,0,5,0,0,0", m.Calls);
        foreach (string speed in new[] { "dpi 800", "dpi 400" })
        {
            m.Buttons(1 << 5);
            m.Buttons(0);
            await Wait.Until(() => m.Calls.Last() == speed, speed);
        }
    }

    // Left, right, middle, back, forward, and then what the DPI buttons do.
    const string Five = "8001000180010002800100048001000880010010";

    [Theory, InlineData("G305 Lightspeed Wireless Gaming Mouse", 0x4074, true, "G305"), InlineData("G403 Prodigy Wireless Gaming Mouse", 0x405D, true, "G403 Wireless"),
        InlineData("G203 LIGHTSYNC Gaming Mouse", 0xC09D, false, "G203"), InlineData("G403 HERO Gaming Mouse", 0xC08F, false, "G403")]
    public async Task Small_gaming_mice_run_macros_and_keep_their_dpi_button(string name, int id, bool wireless, string model)
    {
        var m = wireless ? FakeLogi.Mouse(name, id, Five + "90050000") : FakeLogi.Mouse(name, 0, Five + "90050000", 0xFF, false, id);
        Assert.Equal(model, G502X.ByProduct(id)!.Name);
        Assert.Equal(!wireless, G502X.IsCable(id));
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new MouseSession(m, player, input, Setup(("Forward", Text("go"))));
        await Up(s, s.Start);
        Assert.Equal($"{model}, {(wireless ? "wireless" : "cable")}", s.Status.Text);
        Assert.Contains("map 1,2,3,4,0,0", m.Calls);
        m.Buttons(1 << 4);
        m.Buttons(0);
        await Wait.Until(() => input.Log.Contains("text:go"), "macro");
        m.Buttons(1 << 5);
        m.Buttons(0);
        await Wait.Until(() => m.Calls.Last() == "dpi 800", "next DPI");
        s.SetUp(Setup(("DpiCycle", Text("dpi"))));
        m.Buttons(1 << 5);
        m.Buttons(0);
        await Wait.Until(() => input.Log.Contains("text:dpi"), "macro on the DPI button");
        Assert.DoesNotContain(m.Calls, c => c.StartsWith("refused"));
    }

    [Fact]
    public async Task G402_has_a_shift_button_and_two_for_the_speed()
    {
        // The two are the other way around here, and the factory profile tells it.
        var m = FakeLogi.Mouse("Ultra Fast FPS Gaming Mouse G402", 0, Five + "900700009003000090040000", 0xFF, false, 0xC07E);
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new MouseSession(m, player, input, Setup(("DpiUp", Text("up"))));
        await Up(s, s.Start);
        Assert.Equal("G402, cable", s.Status.Text);
        m.Buttons(1 << 6);
        m.Buttons(0);
        await Wait.Until(() => input.Log.Contains("text:up"), "DPI up");
        s.SetUp(Setup(("Back", null)));
        m.Buttons(1 << 6);
        m.Buttons(0);
        await Wait.Until(() => m.Calls.Last() == "dpi 800", "one step up");
        m.Buttons(1 << 5);
        await Wait.Until(() => m.Calls.Last() == "dpi 400", "slow while held");
        m.Buttons(0);
        await Wait.Until(() => m.Calls.Last() == "dpi 800", "back to its speed");
    }

    internal const string G502 = "8001000180010002800100048001000880010010900700009004000090030000900A00009001000090020000";

    [Fact]
    public async Task G502_Lightspeed_gets_its_lights_and_gives_them_back()
    {
        var m = FakeLogi.Mouse("G502 LIGHTSPEED Wireless Gaming Mouse", 0x407F, G502).WithLights();
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var s = new MouseSession(m, player, input, DeviceSetup.Empty);
        await Up(s, s.Start);
        Assert.Equal("G502 LIGHTSPEED, wireless", s.Status.Text);
        Assert.True(s.Abilities!.Lights);
        Assert.Equal(12000, s.Abilities.MostDpi);
        Assert.DoesNotContain(m.Calls, c => c.StartsWith("light"));

        s.SetUp(Lit(new() { Color = "#FF0000" }));
        await Wait.Until(() => m.Calls.Contains("light 0000FF0000" + "0000000000000000"), "static red");
        s.SetUp(Lit(new() { Effect = MouseLightEffect.Cycle, Seconds = 5, Brightness = 50 }));
        await Wait.Until(() => m.Calls.Contains("light 00010000000000" + "138832000000"), "cycle");
        s.SetUp(DeviceSetup.Empty);
        await Wait.Until(() => m.Calls.Contains("control 0"), "given back");
        Assert.Contains("light 0001" + new string('0', 22), m.Calls);
        s.Dispose();
    }

    [Fact]
    public async Task An_awake_mouse_is_used_while_another_one_sleeps()
    {
        var asleep = FakeLogi.Mouse("G502 X PLUS", 0x4099, G502);
        asleep.Asleep = true;
        var awake = FakeLogi.Mouse("G502 LIGHTSPEED Wireless Gaming Mouse", 0x407F, G502);
        awake.Before = asleep;
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new MouseSession(awake, player, input, DeviceSetup.Empty);
        await Up(s, s.Start);
        Assert.Equal("G502 LIGHTSPEED", s.Model.Name);
    }

    [Fact]
    public async Task Powerplay_light_is_set_and_given_back()
    {
        // The chip in the mat has the light, and here no mouse is paired.
        var mat = new FakeLogi("Candy companion chip", 0, place: 7).WithLights(false);
        using var s = new PowerplaySession(mat, new() { Color = "#00FF00" });
        await Up(s, s.Start);
        await Wait.Until(() => mat.Calls.Count == 2, "green");
        Assert.Equal(["control 1", "light 000000FF00" + new string('0', 16)], mat.Calls);
        Assert.True(s.HasLight);
        s.SetLight(new() { Color = "#00FF00" });
        s.SetLight(new() { Effect = MouseLightEffect.Off });
        await Wait.Until(() => mat.Calls.Count == 3, "dark");
        Assert.Equal("light " + new string('0', 26), mat.Calls.Last());
        s.SetLight(null);
        await Wait.Until(() => mat.Calls.Last() == "control 0", "given back");
    }

    [Theory, InlineData(0, "G502 LIGHTSPEED is now paired with the mat."), InlineData(1, "No mouse was found in time. Switch it off and on while pairing is open, and keep it near the mat."),
        InlineData(3, "The mat already has a mouse and does not replace it. Nothing was changed.")]
    public async Task Powerplay_pairs_a_mouse_only_when_asked(byte error, string result)
    {
        var mat = new FakeLogi("", 0x4099);
        byte[] flags = [0, 0, 0];
        var asked = new List<string>();
        mat.OnReceiver = q =>
        {
            asked.Add(Convert.ToHexString(q));
            if (q[3] == 0)
            {
                if (q[2] == 0x80) flags = q[4..7];
                mat.Send([0x10, 0xFF, q[2], 0, .. q[2] == 0x81 ? flags : [0, 0, 0]]);
                return;
            }
            // The word that pairing is open comes before the answer.
            mat.Send(0x10, 0xFF, 0x4A, 1, 0, 0, 0);
            mat.Send(0x10, 0xFF, 0x80, 0xB2, 0, 0, 0);
            if (error == 0)
            {
                mat.Model = 0x407F;
                mat.Send(0x10, 1, 0x41, 0x0C, 0x02, 0x7F, 0x40);
            }
            mat.Send(0x10, 0xFF, 0x4A, 0, error, 0, 0);
        };
        using var s = new PowerplaySession(mat);
        await Up(s, s.Start);
        Assert.Equal(0x4099, s.Model);
        Assert.Empty(asked);
        bool paired = false;
        s.Paired += () => paired = true;
        s.Pair();
        await Wait.Until(() => s.Result != null, "result");
        Assert.Equal(result, s.Result);
        await Wait.Until(() => paired == (error == 0) && asked.Count == 4, "end");
        Assert.Equal(["10FF8100000000", "10FF8000000100", "10FF80B201001E", "10FF8000000000"], asked);
        Assert.False(s.IsPairing);
    }

    [Theory, InlineData("MX Master 3S", 0xB034, true), InlineData("Wireless Mouse MX Master 3", 0xB023, true), InlineData("MX Master 2S", 0xB019, false), InlineData("Wireless Mouse MX Master", 0xB012, false)]
    public void Older_MX_Masters_are_known(string name, int product, bool thumbWheel)
    {
        var m = MxMaster4.ByName(name)!;
        Assert.Same(m, MxMaster4.ByProduct(product));
        Assert.Equal(thumbWheel, m.Has(MxMaster4.Find(MxMaster4.ThumbBack)));
        Assert.False(m.Has(MxMaster4.Find("Haptic")));
    }

    [Theory, InlineData("G502 HERO Gaming Mouse", "G502 HERO"), InlineData("G502 LIGHTSPEED Wireless Gaming Mouse", "G502 LIGHTSPEED"), InlineData("Tunable RGB Gaming Mouse G502", "G502 Proteus Spectrum"),
        InlineData("Gaming Mouse G502", "G502 Proteus Core"), InlineData("G502 X LIGHTSPEED", "G502 X LIGHTSPEED"), InlineData("G900 Chaos Spectrum Gaming Mouse", "G900"), InlineData("G Pro Wireless Gaming Mouse", "G PRO Wireless"),
        InlineData("G903 LIGHTSPEED Wireless Gaming Mouse w/ HERO", "G903 HERO"), InlineData("G903 Wired/Wireless Gaming Mouse", "G903"), InlineData("G703 LIGHTSPEED Wireless Gaming Mouse w/ HERO", "G703 HERO"), InlineData("G703 Wired/Wireless Gaming Mouse", "G703"), InlineData("G305 Lightspeed Wireless Gaming Mouse", "G305"), InlineData("G203 LIGHTSYNC Gaming Mouse", "G203"), InlineData("G102 Prodigy Gaming Mouse", "G203"), InlineData("G403 HERO Gaming Mouse", "G403"),
        InlineData("G403 Prodigy Wireless Gaming Mouse", "G403 Wireless"), InlineData("Ultra Fast FPS Gaming Mouse G402", "G402")]
    public void Gaming_mice_are_told_apart_by_name(string name, string model)
    {
        Assert.True(G502X.IsName(name));
        Assert.Equal(model, G502X.ByName(name).Name);
    }

    [Theory, InlineData("PRO X Wireless"), InlineData("G603 LIGHTSPEED Wireless Gaming Mouse"), InlineData("G Pro Gaming Mouse")]
    public void Other_mice_are_left_alone(string name) => Assert.False(G502X.IsName(name));
}
