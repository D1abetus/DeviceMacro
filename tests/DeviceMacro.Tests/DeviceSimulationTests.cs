using Avalonia.Headless.XUnit;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>
/// Every button of the devices that nobody here has: it is pressed the way the device tells it, its macro holds a key of its own down, and lets it go with the button.
/// The numbers of the buttons are written here again, apart from the app's own lists. Sticks, wheels and the mice that type F13 to F24 by themselves have the same in their own tests.
/// </summary>
public sealed class DeviceSimulationTests : IDisposable
{
    readonly FakeInput _input = new();
    readonly FakeWatcher _keys = new();
    readonly MacroPlayer _player;
    readonly string _folder = Path.Combine(Path.GetTempPath(), $"simulation-{Guid.NewGuid():N}");

    public DeviceSimulationTests() => _player = new(_input);
    public void Dispose()
    {
        _player.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    /// <summary>After 36 they start again, which does no harm because one button is down at a time.</summary>
    static string KeyAt(int i) => (i %= 36) < 26 ? $"Key{(char)('A' + i)}" : $"Digit{i - 26}";

    /// <summary>Each button holds a key down: the first A, the second B and so on.</summary>
    static DeviceSetup Holds(IEnumerable<string> ids) => new(new(), ids.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => (Macro?)Macro.Holding(new() { Kind = StepKind.KeyDown, Key = KeyAt(x.i) })));

    static async Task<T> Up<T>(T session) where T : IDeviceSession
    {
        session.Start();
        await Wait.Until(() => session.Status.Connected, "device");
        return session;
    }

    async Task PressAll(IReadOnlyList<string> ids, Action<int> down, Action<int> up)
    {
        var expected = new List<string>();
        for (int i = 0; i < ids.Count; i++)
        {
            foreach (var (act, sign) in new[] { (down, "+"), (up, "-") })
            {
                act(i);
                expected.Add(sign + KeyAt(i));
                await Wait.Until(() => _input.Log.Count >= expected.Count, $"{ids[i]} {sign}");
            }
        }
        await Task.Delay(30);
        Assert.Equal(expected, _input.Log);
    }

    // --- Game controllers --------------------------------------------------------------

    /// <summary>The bits of each byte from the lowest, with a dot for one that is something else. The arrows of PlayStation and the simple Switch reports are a direction instead.</summary>
    static readonly string[] Ps = [". . . . Square Cross Circle Triangle", "L1 R1 L2 R2 Share Options L3 R3", "Ps Touchpad . . . . . ."], Edge = [Ps[0], Ps[1], "Ps Touchpad . . . . L4 R4"];

    public static TheoryData<string, int, int, string, int, string[], bool> Pads => new()
    {
        // The kind, the lengths of the reports, one with nothing down, the first byte with buttons, the buttons, and whether the first of them has the direction.
        { "PlayStation4", 64, 32, "01 80 80 80 80 08 00 FC 00 00", 5, Ps, true }, // the last byte also counts the reports
        { "PlayStation4", 547, 547, "01 80 80 80 80 08 00 FC 00 00", 5, Ps, true },
        { "PlayStation4", 547, 547, "11 C0 00 80 80 80 80 08 00 FC 00 00", 7, Ps, true },
        { "PlayStation5", 64, 48, "01 80 80 80 80 00 00 07 08 00 00 00", 8, Edge, true },
        { "PlayStation5", 78, 547, "01 80 80 80 80 08 00 FC 00 00", 5, Ps, true },
        { "PlayStation5", 78, 547, "31 10 80 80 80 80 00 00 07 08 00 00 00", 9, Edge, true },
        { "SwitchPro", 64, 64, "30 05 91 00 00 00 00 08 80", 3, ["Square Triangle Cross Circle . . R1 R2", "Share Options R3 L3 Ps Touchpad . .", "Down Up Right Left . . L1 L2"], false },
        { "SwitchPro", 362, 49, "3F 00 00 08 00 80 00 80", 1, ["Cross Circle Square Triangle L1 R1 L2 R2", "Share Options L3 R3 Ps Touchpad . ."], false },
        { "Steam2015", 65, 65, "00 01 00 01 3C 05 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00", 9, ["R2 L2 R1 L1 Triangle Circle Square Cross", "Up Right Left Down Share Ps Options L4", "R4 . PadRight . . . L3 ."], false },
        { "Steam", 54, 64, "42 07 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00", 2, ["Cross Circle Square Triangle Quick R3 Share R4", "R5 R1 Down Right Left Up Options L3", "Ps L4 L5 L1 . . PadRight R2", ". . PadLeft L2 . . . ."], false },
        { "Steam", 54, 64, "45 07 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00", 2, ["Cross Circle Square Triangle Quick R3 Share R4", "R5 R1 Down Right Left Up Options L3", "Ps L4 L5 L1 . . PadRight R2", ". . PadLeft L2 . . . ."], false }
    };

    [Theory, MemberData(nameof(Pads))]
    public async Task Every_button_of_a_controller(string kind, int input, int output, string nothing, int first, string[] bytes, bool direction)
    {
        byte[] start = Convert.FromHexString(nothing.Replace(" ", "")), rest = [.. start, .. new byte[input - start.Length]];
        var all = new List<(string Id, byte[] Report)>();
        for (int b = 0; b < bytes.Length; b++)
            foreach (var (name, bit) in bytes[b].Split(' ').Select((n, i) => (n, i)))
            {
                if (name == ".") continue;
                byte[] r = [.. rest];
                r[first + b] |= (byte)(1 << bit);
                all.Add((name, r));
            }
        if (direction || nothing.StartsWith("3F"))
            foreach (var (name, i) in new[] { "Up", "Right", "Down", "Left" }.Select((n, i) => (n, i)))
            {
                byte[] r = [.. rest];
                int at = direction ? first : 3;
                r[at] = (byte)(r[at] & 0xF0 | i * 2);
                all.Add((name, r));
            }
        string[] ids = [.. all.Select(a => a.Id)];
        Assert.Equal(ids.Length, ids.Distinct().Count());

        var stream = new FakeHidStream(new(input, output, 65));
        var link = new HidControllerLink(Enum.Parse<ControllerKind>(kind), stream);
        using var s = await Up(new ControllerSession(new LinkFinder(link), _player, Holds(ids), passOn: false));
        stream.Say(rest);
        await PressAll(ids, i => stream.Say(all[i].Report), _ => stream.Say(rest));
    }

    [Fact]
    public async Task Every_button_of_an_Xbox_controller()
    {
        string[] ids = [.. "Up Down Left Right Options Share L3 R3 L1 R1 Ps . Cross Circle Square Triangle".Split(' '), "L2", "R2"];
        IReadOnlySet<GamepadButton> before = new HashSet<GamepadButton>();
        var box = new FakeBox((int)ControllerKind.Xbox, r => Controllers.Values(before = Controllers.ReadXbox(r[0] | r[1] << 8, r[2], r[3], before)));
        int[] known = [.. Enumerable.Range(0, ids.Length).Where(i => ids[i] != ".")];
        string[] named = [.. known.Select(i => ids[i])];
        using var s = await Up(new ControllerSession(box, _player, Holds(named), passOn: false));
        box.Say(new byte[4]);
        await PressAll(named, i => box.Say(known[i] switch { 16 => [0, 0, 255, 0], 17 => [0, 0, 0, 255], var bit => [(byte)(1 << bit), (byte)(1 << bit >> 8), 0, 0] }), _ => box.Say(new byte[4]));
    }

    const string Bitdo = "7=L1 8=R1 9=L2 10=R2 11=Share 12=Options 13=Ps 14=L3 15=R3 ", ARight = "1=Circle 2=Cross 4=Triangle 5=Square ", ABelow = "1=Cross 2=Circle 4=Square 5=Triangle ";

    [Theory]
    [InlineData(0x2DC8, 0x6001, Bitdo + ARight)] // SN30 Pro
    [InlineData(0x2DC8, 0x6101, Bitdo + ARight)]
    [InlineData(0x2DC8, 0x6003, Bitdo + ARight + "6=L4 3=R4")] // Pro 2
    [InlineData(0x2DC8, 0x6006, Bitdo + ARight + "6=L4 3=R4")]
    [InlineData(0x2DC8, 0x6009, Bitdo + ARight + "17=L4 18=R4 6=L5 3=R5")] // Pro 3
    [InlineData(0x2DC8, 0x6011, Bitdo + ABelow + "17=L4 18=R4 6=L5 3=R5")] // Ultimate 2
    [InlineData(0x2DC8, 0x6012, Bitdo + ABelow + "17=L4 18=R4 6=L5 3=R5")]
    [InlineData(0x2DC8, 0x2067, Bitdo + ABelow + "17=L4 18=R4 6=L5 3=R5")] // Ultimate 3C+
    [InlineData(0x2DC8, 0x3019, Bitdo + ABelow, true)] // 64
    [InlineData(0x046D, 0xC216, "1=Square 2=Cross 3=Circle 4=Triangle 5=L1 6=R1 7=L2 8=R2 9=Share 10=Options 11=L3 12=R3")] // F310
    [InlineData(0x046D, 0xC219, "1=Square 2=Cross 3=Circle 4=Triangle 5=L1 6=R1 7=L2 8=R2 9=Share 10=Options 11=L3 12=R3")] // F710
    public async Task Every_button_of_a_pad_that_describes_itself(int vendor, int product, string numbers, bool hasC = false)
    {
        var map = PadMap.Find(vendor, product)!;
        var pad = new FakeStick(18, [0x30, 0x31, 0x32, 0x35], 5);
        byte[] rest = pad.Report([]);
        List<(string Id, byte[] Report)> all = [.. numbers.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => n.Split('=')).Select(n => (n[1], pad.Report([int.Parse(n[0])]))),
            .. new[] { "Up", "Right", "Down", "Left" }.Select((n, i) => (n, pad.Report([], i * 2)))];
        if (hasC) all.AddRange([("CLeft", pad.Report([], at: (0x32, 0))), ("CRight", pad.Report([], at: (0x32, 1))), ("CUp", pad.Report([], at: (0x35, 0))), ("CDown", pad.Report([], at: (0x35, 1)))]);
        string[] ids = [.. all.Select(a => a.Id)];
        var reader = new BoxReader(pad.About);
        var stream = new FakeHidStream(new(rest.Length, 0));
        using var s = await Up(new ControllerSession(new LinkFinder(new HidControllerLink(map.Kind, stream, read: r => map.Read(reader.Read(r)))), _player, Holds(ids), passOn: false));
        stream.Say(rest);
        await PressAll(ids, i => stream.Say(all[i].Report), _ => stream.Say(rest));
    }

    [Theory, InlineData(64, true), InlineData(362, false)]
    public void A_Switch_Pro_controller_is_asked_to_talk_only_on_the_cable(int input, bool asked)
    {
        var stream = new FakeHidStream(new(input, 64));
        new HidControllerLink(ControllerKind.SwitchPro, stream).Start();
        Assert.Equal(asked ? ["8002", "8004", "010000014040000140400330"] : [], stream.Written.Select(w => Convert.ToHexString(w).TrimEnd('0') is var hex && hex.EndsWith('3') ? hex + "0" : hex));
        Assert.All(stream.Written, w => Assert.Equal(64, w.Length));
        stream.Dispose();
    }

    // --- Keyboards ---------------------------------------------------------------------

    [Theory, InlineData(0x1B7C), InlineData(0x1BA4), InlineData(0x2B21)]
    public async Task Every_key_of_the_newer_Corsair_keyboards_through_the_real_link(int product)
    {
        BragiSession.LightsMs = 1;
        var keyboard = new FakeBragi(product);
        var model = keyboard.Model;
        int dial = product == 0x1B7C ? 137 : 129;
        List<(string Id, int Number)> all = [.. Enumerable.Range(0, 6).Select(i => ($"{(product == 0x2B21 ? "S" : "G")}{i + 1}", 131 + i))];
        if (product != 0x1BA4) all.Add(("DialPress", dial));
        if (product == 0x2B21) all.Add(("Deck", 138));
        string[] ids = [.. all.Select(a => a.Id)];
        Assert.Equal(model.Keys.Select(k => k.Control.Id).Order(), ids.Order());

        var commands = new FakeHid(65, model.Packet, product: product);
        var talk = new FakeHidStream(commands) { Answer = p => [0, .. keyboard.Ask(p)!] };
        var hear = new FakeHidStream(new(65, 0));
        var link = new HidAskLink(commands, model.Name, talk, [(hear, r => Bragi.Values(model, r.AsSpan(1)))]);
        void Say(params byte[] start)
        {
            byte[] r = [0, .. new byte[model.EventAt], .. start];
            hear.Say([.. r, .. new byte[65 - r.Length]]);
        }
        using var s = new BragiSession(new LinkFinder(link), _player, Holds(ids));
        await Up(s);
        await Wait.Until(() => keyboard.Table != null, "keys taken");
        Assert.All(all, a => Assert.True(keyboard.IsOurs(a.Number), a.Id));
        await PressAll(ids, i =>
        {
            var bits = new byte[21];
            (bits[0], bits[1 + all[i].Number / 8]) = (2, (byte)(1 << all[i].Number % 8));
            Say(bits);
        }, _ => Say(2));
    }

    [Fact]
    public async Task Every_key_of_the_BlackWidow()
    {
        string[] ids = ["M1", "M2", "M3", "M4", "M5", "Side1", "Side2", "Side3", "DialPress"];
        byte[] codes = [0x20, 0x21, 0x22, 0x23, 0x24, 0x63, 0x64, 0x65, 0x60];
        Assert.Equal(BlackWidow.Controls.Select(c => c.Id).Order(), ids.Order());
        var keyboard = new FakeBlackWidow();
        using var s = await Up(new BlackWidowSession(keyboard, _player, Holds(ids)));
        await Wait.Until(() => keyboard.Mode == 3, "driver mode");
        await PressAll(ids, i => keyboard.Say(4, codes[i]), _ => keyboard.Say(4));
    }

    [Theory, InlineData("G915 WIRELESS RGB MECHANICAL GAMING KEYBOARD", "G915"), InlineData("G913 WIRELESS RGB MECHANICAL GAMING KEYBOARD", "G913"), InlineData("G815 RGB MECHANICAL GAMING KEYBOARD", "G815")]
    public async Task Every_key_of_the_G915_and_its_relatives(string name, string model)
    {
        string[] ids = ["G1", "G2", "G3", "G4", "G5", "M1", "M2", "M3", "MR"];
        FakeLogi k = new(name, model == "G915" ? 0x407E : 0, receiver: model == "G915", product: model == "G815" ? 0xC33F : 0);
        k.With(0x0005, (_, _) => null).With(0x8010, (f, a) => f == 2 ? k.Do($"take {a[0]}") : null).With(0x8020, (_, _) => null).With(0x8030, (_, _) => null);
        using var s = await Up(new LogiKeysSession(k, _player, Holds(ids)));
        Assert.Equal(model, s.Model.Name);
        Assert.Equal(ids, s.Model.Keys);
        await Wait.Until(() => k.Calls.Contains("take 1"), "keys taken");
        static (int Feature, byte Bit) Place(int i) => i < 5 ? (0x8010, (byte)(1 << i)) : i < 8 ? (0x8020, (byte)(1 << i - 5)) : (0x8030, (byte)1);
        await PressAll(ids, i => k.Tell(Place(i).Feature, Place(i).Bit), i => k.Tell(Place(i).Feature, 0));
    }

    [Theory, InlineData("G915 X LIGHTSPEED"), InlineData("G915 X"), InlineData("G913 X LIGHTSPEED"), InlineData("G815 X")]
    public async Task Every_key_of_the_G915_X_and_its_relatives(string name)
    {
        string[] ids = [.. Enumerable.Range(1, 9).Select(i => $"G{i}")];
        var k = new FakeLogi(name, 0, receiver: false, product: 0xC359).With(0x0005, (_, _) => null);
        using var s = await Up(new LogiKeysSession(k, _player, Holds(ids), watcher: _keys));
        Assert.Equal(ids, s.Model.Keys);
        await Wait.Until(() => _keys.Count == 1, "listening");
        await PressAll(ids, i => Assert.True(_keys.Key($"F{13 + i}", true)), i => Assert.True(_keys.Key($"F{13 + i}", false)));
    }

    [Theory, InlineData(0), InlineData(6)]
    public async Task Every_place_of_a_VIA_keyboard_through_the_real_link(int first)
    {
        string[] ids = [.. Enumerable.Range(first + 1, 6).Select(i => $"Key{i}")], picked = ["Escape", "Tab", "KeyA", "KeyB", "KeyC", "Enter"];
        var keyboard = new FakeVia();
        var device = new FakeHid(33, 33);
        var link = new HidAskLink(device, keyboard.Name, new FakeHidStream(device) { Answer = q => [0, .. keyboard.Ask(q)!] }, []);
        using var s = await Up(new ViaSession(new LinkFinder(link), _player, _keys, Holds(ids), _folder));
        for (int i = 0; i < 6; i++)
        {
            s.Pick(first + i);
            Assert.True(_keys.Key(picked[i], true) && _keys.Key(picked[i], false));
            await Wait.Until(() => !s.Busy && s.Picking == null && s.Keys.ContainsKey(first + i), picked[i]);
        }
        await PressAll(ids, i => Assert.True(_keys.Key($"F{13 + first + i}", true)), i => Assert.True(_keys.Key($"F{13 + first + i}", false)));
    }

    [Fact]
    public async Task Every_key_of_the_old_K95()
    {
        string[] ids = [.. Enumerable.Range(1, 18).Select(i => $"G{i}"), "M1", "M2", "M3", "MR"];
        int[] numbers = [.. Enumerable.Range(120, 10), .. Enumerable.Range(136, 8), 133, 134, 135, 132];
        var k = new FakeKeyboard();
        using var s = await Up(new KeyboardSession(k, _player, Holds(ids), KeyboardModel.Old));
        await PressAll(ids, i => k.Hold(numbers[i]), _ => k.Hold());
    }

    // --- Mice --------------------------------------------------------------------------

    [Fact]
    public async Task Every_button_of_the_Scimitar()
    {
        string[] ids = [.. Enumerable.Range(1, 12).Select(i => $"Side{i}"), "DpiUp", "DpiDown"];
        int[] numbers = [.. Enumerable.Range(9, 12), 6, 7];
        var m = new FakeScimitar();
        using var s = await Up(new ScimitarSession(m, _player, Holds(ids)));
        await Wait.Until(() => m.Written.Any(p => p is [0, 7, 0x40, ..]), "buttons taken");
        static byte[] Held(int n)
        {
            var r = new byte[65];
            r[1] = 3;
            if (n > 0) r[2 + (n - 1) / 8] = (byte)(1 << (n - 1) % 8);
            return r;
        }
        await PressAll(ids, i => m.Say(Held(numbers[i])), _ => m.Say(Held(0)));
    }

    const string Main = "8001000180010002800100048001000880010010", Small = Main + "90050000", MainIds = "Left Right Middle Back Forward ";
    const string SmallIds = MainIds + "DpiCycle", G502Ids = MainIds + "DpiShift DpiDown DpiUp Profile TiltLeft TiltRight";

    [Theory]
    [InlineData("G502 X LIGHTSPEED", 0x409F, 0, LogitechTests.G502, G502Ids)]
    [InlineData("G502 X", 0, 0xC099, LogitechTests.G502, G502Ids)]
    [InlineData("G502 HERO Gaming Mouse", 0, 0xC08B, LogitechTests.G502, G502Ids)]
    [InlineData("Tunable RGB Gaming Mouse G502", 0, 0xC332, LogitechTests.G502, G502Ids)]
    [InlineData("Tunable FPS Gaming Mouse G502", 0, 0xC07D, LogitechTests.G502, G502Ids)]
    [InlineData("G900 Chaos Spectrum Gaming Mouse", 0x4053, 0, Main + "800100088001001090030000900400009001000090020000", MainIds + "RightBack RightForward DpiUp DpiDown TiltLeft TiltRight")]
    [InlineData("G Pro Wireless Gaming Mouse", 0x4079, 0, Small + "8000FFFF8000FFFF", SmallIds + " RightBack RightForward")]
    [InlineData("G305 Lightspeed Wireless Gaming Mouse", 0x4074, 0, Small, SmallIds)]
    [InlineData("G203 LIGHTSYNC Gaming Mouse", 0, 0xC09D, Small, SmallIds)]
    [InlineData("G403 HERO Gaming Mouse", 0, 0xC08F, Small, SmallIds)]
    [InlineData("G403 Prodigy Wireless Gaming Mouse", 0x405D, 0, Small, SmallIds)]
    [InlineData("Ultra Fast FPS Gaming Mouse G402", 0, 0xC07E, Main + "900700009003000090040000", MainIds + "DpiShift DpiUp DpiDown")]
    public async Task Every_button_of_a_Logitech_gaming_mouse(string name, int paired, int cable, string profile, string buttons)
    {
        string[] ids = buttons.Split(' ');
        var m = FakeLogi.Mouse(name, paired, profile, paired == 0 ? (byte)0xFF : (byte)1, paired != 0, cable);
        using var s = await Up(new MouseSession(m, _player, _input, Holds(ids)));
        Assert.Equal(s.Model.Controls.Where(c => c.BuiltIn != BuiltIn.Wheel).Select(c => c.Id).Order(), ids.Order());
        // All are silent for Windows.
        await Wait.Until(() => m.Calls.Contains("map " + string.Join(",", ids.Select(_ => 0))), "buttons taken");
        await PressAll(ids, i => m.Buttons(1 << i), _ => m.Buttons(0));
        Assert.DoesNotContain(m.Calls, c => c.StartsWith("refused"));
    }

    [Theory, InlineData("MX Master 4"), InlineData("MX Master 3S"), InlineData("MX Master 3"), InlineData("MX Master 2S"), InlineData("MX Master")]
    public async Task Every_button_of_an_MX_Master(string name)
    {
        List<(string Id, int Code)> all = [("Middle", 0x52), ("Back", 0x53), ("Forward", 0x56), ("Gesture", 0xC3), ("WheelMode", 0xC4)];
        if (name == "MX Master 4") all.Add(("Haptic", 0x1A0));
        string[] ids = [.. all.Select(a => a.Id)];
        var m = new FakeMx { Name = name };
        using var s = await Up(new MxSession(m, _player, _input, Holds(ids)));
        Assert.Contains(name, s.Status.Text);
        await Wait.Until(() => m.Taken.Count(t => t.Value) == ids.Length, "buttons taken");
        await PressAll(ids, i => m.Hold(all[i].Code), _ => m.Hold());
    }

    [Theory, InlineData(0), InlineData(0x53)]
    public async Task Every_button_of_the_newer_M705_also_when_it_refuses_one(int refused)
    {
        List<(string Id, byte Code)> all = [("Middle", 0x52), ("Back", 0x53), ("Forward", 0x56), ("TiltLeft", 0x5B), ("TiltRight", 0x5D)];
        all.RemoveAll(a => a.Code == refused);
        string[] ids = [.. all.Select(a => a.Id)];
        FakeLogi m = new("Marathon Mouse/Performance Plus M705", Marathon.New, place: 2);
        m.With(0x0005, (_, _) => null).With(0x1B04, (f, a) => f == 3 && a[1] != refused ? m.Do($"{a[1]:X2} {a[2]}") : null);
        using var s = await Up(new MarathonSession(m, _player, _input, Holds(refused == 0 ? ids : [.. ids, "Back"])));
        await Wait.Until(() => m.Calls.Count(c => c.EndsWith(" 3")) == ids.Length, "buttons taken");
        await PressAll(ids, i => m.Tell(0x1B04, 0, all[i].Code), _ => m.Tell(0x1B04));
        Assert.True(s.Status.Connected);
    }

    public static TheoryData<string> Razers => [.. KeyMouse.Models.Where(m => m.IsStored).Select(m => m.Name)];

    [Theory, MemberData(nameof(Razers))]
    public async Task Every_button_of_a_Razer_mouse(string name)
    {
        var m = KeyMouse.Models.First(x => x.Name == name);
        string[] ids = [.. m.Buttons.Select(b => b.Id)];
        foreach (int product in m.Products)
        {
            _input.Log.Clear();
            var mouse = new FakeKeyMouse(m, product);
            using var s = await Up(new KeyMouseSession(mouse, _player, _keys, Holds(ids), Path.Combine(_folder, $"{product:X4}")));
            await Wait.Until(() => s.NeedsStoring, "asks for storing");
            s.Store();
            await Wait.Until(() => !s.NeedsStoring && !s.IsBusy, "stored");
            await PressAll(ids, i => Assert.True(_keys.Key($"F{13 + i}", true)), i => Assert.True(_keys.Key($"F{13 + i}", false)));
        }
    }

    [Fact]
    public async Task Every_side_button_of_the_Naga_Epic_Chroma()
    {
        string[] ids = [.. Enumerable.Range(1, 12).Select(i => $"Side{i}")];
        Directory.CreateDirectory(_folder);
        using var s = await Up(new NagaSession(new FakeNaga(), _player, _keys, Holds(ids), Path.Combine(_folder, "naga.txt")));
        s.Take(true);
        await Wait.Until(() => s is { Buttons: NagaButtons.Taken, Busy: false }, "taken");
        await PressAll(ids, i => Assert.True(_keys.Key($"F{13 + i}", true)), i => Assert.True(_keys.Key($"F{13 + i}", false)));
    }

    // --- Stream Decks and Launchpads -----------------------------------------------------

    /// <summary>The product, its columns and rows, and how many dials, touch places above them and touch keys it has.</summary>
    [AvaloniaTheory]
    [InlineData(0x0080, 5, 3, 0, 0, 0)]
    [InlineData(0x0060, 5, 3, 0, 0, 0)]
    [InlineData(0x0063, 3, 2, 0, 0, 0)]
    [InlineData(0x009A, 4, 2, 0, 0, 2)]
    [InlineData(0x0084, 4, 2, 4, 4, 0)]
    [InlineData(0x00C6, 9, 4, 6, 6, 0)]
    [InlineData(0x00AA, 16, 2, 2, 0, 0)]
    [InlineData(0x0086, 3, 1, 0, 0, 0)]
    [InlineData(0x2B18, 3, 4, 2, 0, 0)]
    public async Task Every_key_dial_and_touch_place_of_a_Stream_Deck(int product, int columns, int rows, int dials, int strips, int touchKeys)
    {
        var deck = new FakeDeck(product);
        var all = new List<(string Id, Action Down, Action Up)>();
        for (int k = 0; k < columns * rows + touchKeys; k++)
        {
            int key = k;
            all.Add((k < columns * rows ? $"1/{k % columns},{k / columns}" : $"1/n{k - columns * rows + 1}", () => deck.Key(key, true), () => deck.Key(key, false)));
        }
        for (int i = 0; i < dials; i++)
        {
            int dial = i;
            all.Add(($"1/d{i + 1}", () => deck.Dial(dial, true), () => deck.Dial(dial, false)));
            all.Add(($"1/d{i + 1}-", () => deck.Turn(dial, -1), () => { }));
            all.Add(($"1/d{i + 1}+", () => deck.Turn(dial, 1), () => { }));
            if (i < strips) all.Add(($"1/t{i + 1}", () => deck.Touch(200 * dial + 100), () => { }));
        }
        string[] ids = [.. all.Select(a => a.Id)];
        var setup = new DeckSetup([new("1", "Main", new Dictionary<string, DeckFace>())], Holds(ids).Buttons, 70);
        using var s = await Up(new DeckSession(deck, new DeckPainter(), _player, setup));
        if (deck.Model.HasImages) await Wait.Until(() => deck.Images.Count == columns * rows, "images");
        await PressAll(ids, i => all[i].Down(), i => all[i].Up());
    }

    [Theory, InlineData("Launchpad X"), InlineData("Launchpad Pro MK3"), InlineData("Launchpad MK2"), InlineData("Launchpad Pro"), InlineData("Launchpad / Mini / S")]
    public async Task Every_pad_of_a_Launchpad(string name)
    {
        var pad = new FakeLaunchpad { Model = LaunchpadModel.All.First(m => m.Name == name) };
        bool rows16 = name.EndsWith("/ S"), topIs104 = rows16 || name == "Launchpad MK2";
        var all = new List<(string Id, byte Status, byte Number)>();
        foreach (var (x, y) in PadPlace.All)
            all.Add((new PadPlace("1", x, y).Id, (byte)(y == 0 || x == 8 && !topIs104 ? 0xB0 : 0x90), (byte)(y == 0 && topIs104 ? 104 + x : rows16 ? (y - 1) * 16 + x : (9 - y) * 10 + x + 1)));
        string[] ids = [.. all.Select(a => a.Id)];
        Assert.Equal(80, ids.Length);
        using var s = await Up(new LaunchpadSession(pad, _player, new([new() { Id = "1", Name = "Main" }], Holds(ids).Buttons)));
        await PressAll(ids, i => pad.Raw(all[i].Status, all[i].Number, 100), i => pad.Raw(all[i].Status, all[i].Number, 0));
    }
}
