using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class CoreTests
{
    [Fact]
    public void Color_packets_match_the_known_layout()
    {
        var leds = new Rgb[Protocol.LedCount];
        leds[0] = new(1, 2, 3);
        leds[60] = new(4, 5, 6);
        leds[0xA2] = new(7, 8, 9); // a light bar segment, in the third packet
        var p = Protocol.Colors(leds);
        Assert.Equal(12, p.Count);
        Assert.All(p, x => Assert.Equal(64, x.Length));
        for (int c = 0; c < 3; c++)
        {
            Assert.Equal(new byte[] { 0x7F, 1, 60, 0, (byte)(1 + c) }, p[c * 4][..5]);
            Assert.Equal(new byte[] { 0x7F, 2, 60, 0, (byte)(4 + c) }, p[c * 4 + 1][..5]);
            Assert.Equal(new byte[] { 0x7F, 3, 48, 0 }, p[c * 4 + 2][..4]);
            Assert.Equal(7 + c, p[c * 4 + 2][4 + 0xA2 - 120]);
            Assert.Equal(new byte[] { 7, 0x28, (byte)(c + 1), 3, (byte)(c == 2 ? 2 : 1) }, p[c * 4 + 3][..5]);
        }
    }

    static Dictionary<int, byte> Modes(List<byte[]> packets)
    {
        var d = new Dictionary<int, byte>();
        foreach (var p in packets)
        {
            Assert.Equal(7, p[0]);
            Assert.Equal(0x40, p[1]);
            for (int i = 0; i < p[2]; i++) d.Add(p[4 + i * 2], p[5 + i * 2]);
        }
        return d;
    }

    [Fact]
    public void Typing_keys_stay_with_Windows_and_only_G_keys_come_to_the_app()
    {
        var m = Modes(Protocol.SoftwareKeyInput(false));
        Assert.Equal(152, m.Count);
        int[] ours = [70, 71, 96, 120, 121, 122, 123, 124, 125];
        foreach (var (k, mode) in m) Assert.Equal(ours.Contains(k) ? 0x40 : 0x80, mode);
        var locked = Modes(Protocol.SoftwareKeyInput(true));
        Assert.Equal([61, 68], locked.Where(x => m[x.Key] != x.Value).Select(x => x.Key));
    }

    [Theory, InlineData(true), InlineData(false)]
    public void Key_reports_read_with_and_without_the_windows_prefix(bool prefixed)
    {
        var r = new byte[prefixed ? 65 : 64];
        int o = prefixed ? 1 : 0;
        r[o] = 3;
        r[o + 1 + 15] = 0b0010_0001; // keys 120 and 125
        var held = new HashSet<int>();
        Assert.True(Protocol.TryReadKeys(r, held));
        Assert.Equal([120, 125], held.Order());
        Assert.False(Protocol.TryReadKeys(new byte[65], held));
    }

    [Fact]
    public void Firmware_reply_gives_version_and_layout()
    {
        var r = new byte[65];
        r[1] = 0x0E; r[2] = 1; r[9] = 0x24; r[10] = 0x03; r[24] = 1;
        Assert.True(Protocol.TryReadFirmware(r, out var f));
        Assert.Equal(new FirmwareInfo("3.24", true), f);
    }

    [Theory, InlineData(true), InlineData(false)]
    public void Keyboard_drawing_has_no_overlaps_or_repeats(bool iso)
    {
        var keys = KeyMap.ForLayout(iso);
        Assert.Equal(keys.Count, keys.Select(k => k.Id).Distinct().Count());
        Assert.Equal(keys.Count, keys.Select(k => k.Led).Distinct().Count());
        Assert.Equal(19, keys.Count(k => k.IsLightBar));
        Assert.Equal(6, keys.Count(k => k.GNumber > 0));
        foreach (var k in keys)
        {
            Assert.InRange(k.Led, 0, Protocol.LedCount - 1);
            Assert.True(k.X >= 0 && k.X + k.W <= KeyMap.Width + .01 && k.Y + k.H <= KeyMap.Height + .01, k.Id);
        }
        for (int i = 0; i < keys.Count; i++)
            for (int j = i + 1; j < keys.Count; j++)
            {
                var (a, b) = (keys[i], keys[j]);
                bool apart = a.X + a.W <= b.X + .01 || b.X + b.W <= a.X + .01 || a.Y + a.H <= b.Y + .01 || b.Y + b.H <= a.Y + .01;
                // The two halves of a tall ISO Enter share a corner area on purpose.
                Assert.True(apart, $"{a.Id} overlaps {b.Id}");
            }
    }

    [Fact]
    public void Lighting_uses_own_colors_base_color_and_brightness()
    {
        var l = new Lighting { BaseColor = "#0000FF", Brightness = 50, Keys = { ["G1"] = "#FF0000" } };
        var leds = new Rgb[Protocol.LedCount];
        LightRenderer.Render(l, 0, leds);
        Assert.Equal(new Rgb(128, 0, 0), leds[0x0A]);
        Assert.Equal(new Rgb(0, 0, 128), leds[0x16]);
        l.Effect = LightEffect.Off;
        LightRenderer.Render(l, 0, leds);
        Assert.All(leds, c => Assert.Equal(Rgb.Black, c));
    }

    [Fact]
    public void Settings_survive_a_round_trip_and_a_damaged_file_is_kept()
    {
        string dir = Directory.CreateTempSubdirectory().FullName, path = Path.Combine(dir, "s", "settings.json");
        var c = Config.Fresh();
        c.Macros.Add(new() { Id = "a", Name = "Pause", Steps = [new() { Kind = StepKind.Wait, Ms = 5 }] });
        c.Current.ButtonsOf(DeviceIds.G502X)["Back"] = new() { Kind = ActionKind.Macro, MacroId = "a" };
        c.Current.Lighting.Keys["KeyA"] = "#123456";
        c.SettleMacros();
        c.Save(path);
        var back = Config.Load(path, out var problem);
        Assert.Null(problem);
        Assert.Equal(c.ToJson(), back.ToJson());

        File.WriteAllText(path, "{ broken");
        Assert.Single(Config.Load(path, out problem).Profiles);
        Assert.NotNull(problem);
        Assert.Equal("{ broken", File.ReadAllText(Directory.GetFiles(Path.GetDirectoryName(path)!, "*unreadable*").Single()));
        Assert.Empty(Config.Parse("""{"Profiles":[{"GKeys":[null],"Buttons":{"k95":null}}],"Active":9,"Macros":[null]}""").Macros);
    }

    [Fact]
    public void Macros_saved_by_version_0_2_become_steps()
    {
        static string Old(string kind) => $$"""{"Kind":"{{kind}}","Name":"n","Text":"hello","Shortcut":["ControlLeft","KeyC"],"Steps":[{"Kind":"Wait","Key":null,"Text":null,"Ms":7,"Button":"Left"}],"Target":"a.exe","Arguments":"-x","Media":"Next","Repeat":"Toggle","RepeatDelayMs":70}""";
        var c = Config.Parse($$"""{"Profiles":[{"Name":"P","GKeys":[{{string.Join(",", new[] { "Text", "Shortcut", "Sequence", "Launch", "Media", "None" }.Select(Old))}}]}],"IsoLayout":null}""");
        Macro On(string key) => c.FindMacro(c.Current.Buttons[DeviceIds.K95][key].MacroId)!;
        Assert.Equal("hello", On("G1").Steps.Single().Text);
        Assert.Equal(["ControlLeft", "KeyC"], On("G2").Steps.Single().Shortcut!);
        Assert.Equal(7, On("G3").Steps.Single().Ms);
        Assert.Equal(("a.exe", "-x"), (On("G4").Steps.Single().Target, On("G4").Steps.Single().Arguments));
        Assert.Equal(MediaAction.Next, On("G5").Steps.Single().Media);
        Assert.False(c.Current.Buttons[DeviceIds.K95].ContainsKey("G6"));
        Assert.Equal((RepeatMode.Toggle, 70, "n"), (On("G1").Repeat, On("G1").RepeatDelayMs, On("G1").Name));
        Assert.Equal(["n", "n 2", "n 3", "n 4", "n 5"], c.Macros.Select(m => m.Name));
        Assert.Equal(c.ToJson(), Config.Parse(c.ToJson()).ToJson());
        Assert.True(Config.Parse("""{"Profiles":[],"IsoLayout":null}""").IsIso);
    }

    [Fact]
    public void G_key_macros_of_version_0_6_move_to_the_shared_list_and_the_old_file_is_kept()
    {
        const string macro = """{"Name":"","Steps":[{"Kind":"KeyPress","Key":"KeyA"}],"Repeat":"Once","RepeatDelayMs":50}""";
        const string none = """{"Name":"","Steps":[],"Repeat":"Once","RepeatDelayMs":50}""";
        string old = $$"""{"Profiles":[{"Name":"One","GKeys":[{{none}},{{macro}}]},{"Name":"One copy","GKeys":[{{none}},{{macro}}]}],"Active":1}""";
        string path = Path.Combine(Directory.CreateTempSubdirectory().FullName, "settings.json");
        File.WriteAllText(path, old);
        var c = Config.Load(path, out _);
        var m = Assert.Single(c.Macros); // the copied profile shares it
        Assert.Equal("G2 macro", m.Name);
        Assert.All(c.Profiles, p => Assert.Equal(m.Id, Assert.Single(p.Buttons[DeviceIds.K95]).Value.MacroId));
        Assert.Equal(old, File.ReadAllText(path + ".before-0.12"));
        c.Save(path);
        Assert.DoesNotContain("GKeys", File.ReadAllText(path));
        Assert.Equal(c.ToJson(), Config.Load(path, out _).ToJson());

        c.DeleteMacro(m);
        Assert.All(c.Profiles, p => Assert.Empty(p.Buttons[DeviceIds.K95]));
    }

    [Fact]
    public async Task Text_can_be_typed_slowly_and_web_addresses_are_completed()
    {
        var input = new FakeInput();
        using var p = new MacroPlayer(input);
        p.Press("0", new() { Steps = [new() { Kind = StepKind.Text, Text = "hé😀", Ms = 5 }, new() { Kind = StepKind.Url, Target = "example.com" }] });
        await Wait.Until(() => input.Log.Count == 4, "text and address");
        Assert.Equal(["text:h", "text:é", "text:😀", "open:https://example.com"], input.Log);
        Assert.Equal("http://a.b", MacroPlayer.WebAddress(" http://a.b "));
    }

    [Fact]
    public async Task Shortcut_presses_in_order_and_releases_in_reverse()
    {
        var input = new FakeInput();
        using var p = new MacroPlayer(input);
        p.Press("0", new() { Steps = [new() { Kind = StepKind.Shortcut, Shortcut = ["ControlLeft", "ShiftLeft", "Escape"] }] });
        await Wait.Until(() => input.Log.Count == 6, "shortcut");
        Assert.Equal(["+ControlLeft", "+ShiftLeft", "+Escape", "-Escape", "-ShiftLeft", "-ControlLeft"], input.Log);
    }

    [Fact]
    public async Task Held_macro_repeats_until_release_and_leaves_no_key_down()
    {
        var input = new FakeInput();
        using var p = new MacroPlayer(input);
        p.Press("0", new()
        {
            Repeat = RepeatMode.WhileHeld, RepeatDelayMs = 10,
            Steps = [new() { Kind = StepKind.KeyDown, Key = "KeyW" }, new() { Kind = StepKind.Wait, Ms = 20 }]
        });
        await Wait.Until(() => input.Log.Count(x => x == "+KeyW") >= 3, "repeats");
        p.Release("0");
        await Task.Delay(100);
        int n = input.Log.Count;
        await Task.Delay(100);
        Assert.Equal(n, input.Log.Count);
        Assert.Equal(input.Log.Count(x => x == "+KeyW"), input.Log.Count(x => x == "-KeyW"));
    }

    [Fact]
    public async Task Toggle_stops_on_second_press_and_failures_are_reported()
    {
        var input = new FakeInput();
        using var p = new MacroPlayer(input);
        var m = new Macro { Steps = [new() { Kind = StepKind.Text, Text = "x" }], Repeat = RepeatMode.Toggle, RepeatDelayMs = 10 };
        p.Press("0", m);
        await Wait.Until(() => input.Log.Count >= 3, "toggle on");
        p.Release("0");
        int n = input.Log.Count;
        await Wait.Until(() => input.Log.Count > n + 2, "still running after release");
        p.Press("0", m);
        await Task.Delay(50);
        n = input.Log.Count;
        await Task.Delay(80);
        Assert.Equal(n, input.Log.Count);

        string? failed = null;
        p.Failed += (slot, why) => failed = $"{slot}:{why}";
        p.Press("3", new() { Repeat = RepeatMode.Toggle, Steps = [new() { Kind = StepKind.Launch, Target = "nope.exe" }] });
        await Wait.Until(() => failed != null, "failure");
        Assert.Equal("3:not found: nope.exe", failed);
    }

    [Fact]
    public async Task Holds_last_their_time_or_until_let_go_and_stop_releases_everything()
    {
        var input = new FakeInput();
        using var p = new MacroPlayer(input);
        p.Press("0", new()
        {
            Steps =
            [
                new() { Kind = StepKind.MouseMove, X = 10, Y = -5 },
                new() { Kind = StepKind.Click, Button = MouseButton.Right },
                new() { Kind = StepKind.MouseDown, Ms = 40 },
                new() { Kind = StepKind.KeyDown, Key = "KeyW", Ms = 40 },
                new() { Kind = StepKind.MouseDown }, new() { Kind = StepKind.KeyDown, Key = "KeyD" },
                new() { Kind = StepKind.MouseUp }, new() { Kind = StepKind.MouseDown, Button = MouseButton.Middle },
                new() { Kind = StepKind.Wait, Ms = 60000 }
            ]
        });
        await Wait.Until(() => input.Log.Count == 11, "steps up to the long wait");
        p.StopAll();
        Assert.Equal(["move:10,-5", "+Right", "-Right", "+Left", "-Left", "+KeyW", "-KeyW", "+Left", "+KeyD", "-Left", "+Middle", "-Middle", "-KeyD"], input.Log);
    }

    [Fact]
    public async Task Reconnect_sets_the_keyboard_up_again()
    {
        var kb = new FakeKeyboard();
        using var player = new MacroPlayer(new FakeInput());
        using var session = new KeyboardSession(kb, player, DeviceSetup.Empty);
        session.Start();
        await Wait.Until(() => session.Status.Connected, "connect");
        session.Reconnect();
        await Wait.Until(() => kb.Opens == 2 && session.Status.Connected, "second setup");
        await Task.Delay(100);
        Assert.Equal(2, kb.Opens);
    }

    [Fact]
    public void The_command_channel_is_found_whatever_order_Windows_lists_it_in()
    {
        // As listed by a real K95 Platinum: usage page and output length.
        (int, int)[] channels = [(0x000C, 0), (0x0001, 2), (0xFFC2, 0), (0x0001, 0), (0xFFC0, 0), (0xFFC2, 65)];
        Assert.Equal((0xFFC2, 65), channels.Single(c => App.HidKeyboardFinder.IsControl(c.Item1, c.Item2)));
    }

    [Fact]
    public async Task Session_sets_up_plays_macros_recovers_and_hands_back()
    {
        var kb = new FakeKeyboard();
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var macro = new Macro { Steps = [new() { Kind = StepKind.Focus, Target = "game" }, new() { Kind = StepKind.Text, Text = "hi" }] };
        var session = new KeyboardSession(kb, player, new(new(), new Dictionary<string, Macro?> { ["G6"] = macro, ["G5"] = null }));
        bool? locked = null;
        int? brightness = null;
        session.WinLockChanged += x => locked = x;
        session.BrightnessChanged += x => brightness = x;
        session.Start();
        await Wait.Until(() => kb.Written.Count(x => x[1] == 0x28) == 3, "first lights");
        var sent = kb.Written.ToArray();
        Assert.Equal(new byte[] { 0x0E, 1 }, sent[0][..2]);
        Assert.Equal(new byte[] { 7, 4, 2 }, sent[1][..3]);
        Assert.All(sent[2..8], x => Assert.Equal(0x40, x[1]));
        Assert.Equal(new byte[] { 7, 5, 2, 0, 3 }, sent[8][..5]);

        kb.Hold(125);
        kb.Hold(125, 71); // still held, so G6 must not fire twice
        kb.Hold();
        await Wait.Until(() => input.Log.Count > 0, "macro");
        await Task.Delay(50);
        Assert.Equal(["focus:game", "text:hi"], input.Log);
        Assert.Equal(66, brightness);
        kb.Hold(96);
        Assert.True(locked);

        kb.Unplug();
        await Wait.Until(() => !session.Status.Connected, "unplugged");
        kb.Present = true;
        await Wait.Until(() => session.Status.Connected && kb.Opens == 2, "plugged back in");
        session.Dispose();
        Assert.Equal(new byte[] { 7, 4, 1 }, kb.Written.Last()[..3]);
        Assert.True(kb.Disposed);
    }

    [Fact]
    public void Each_button_plays_the_same_macro_its_own_way()
    {
        var c = Config.Fresh();
        c.Macros.Add(new() { Id = "m", Name = "m", Repeat = RepeatMode.WhileHeld, RepeatDelayMs = 70, Steps = [new() { Kind = StepKind.KeyPress, Key = "KeyA" }] });
        var b = c.Current.ButtonsOf(DeviceIds.K95);
        b["G1"] = new() { Kind = ActionKind.Macro, MacroId = "m" }; // from an older version
        b["G2"] = new() { Kind = ActionKind.Macro, MacroId = "m", Repeat = RepeatMode.Toggle, RepeatDelayMs = 20 };
        var setup = Config.Parse(c.ToJson()).SetupFor(DeviceIds.K95).Buttons;
        Assert.Equal((RepeatMode.WhileHeld, 70), (setup["G1"]!.Repeat, setup["G1"]!.RepeatDelayMs));
        Assert.Equal((RepeatMode.Toggle, 20), (setup["G2"]!.Repeat, setup["G2"]!.RepeatDelayMs));
        Assert.Equal(RepeatMode.WhileHeld, c.Macros[0].Repeat);
    }

    /// <summary>Gives every setting a value, so that one added later is looked at too.</summary>
    static T Filled<T>() where T : new()
    {
        var made = new T();
        foreach (var p in Settings(typeof(T)))
        {
            var type = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
            p.SetValue(made, type == typeof(string) ? p.Name : type == typeof(int) ? 7 : type == typeof(double) ? 0.7 : type == typeof(bool) ? true : type == typeof(DateTime) ? new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                : type.IsEnum ? Enum.GetValues(type).GetValue(1) : type == typeof(List<string>) ? new List<string> { "KeyA" } : type == typeof(List<SoundFix>) ? new List<SoundFix> { SoundFix.Hum } : type == typeof(List<DayOfWeek>) ? new List<DayOfWeek> { DayOfWeek.Monday } : type == typeof(List<int>) ? new List<int> { 1, 2, 3, 4 }
                : type == typeof(List<MacroStep>) ? new List<MacroStep> { Filled<MacroStep>() } : type == typeof(MacroHotKey) ? Filled<MacroHotKey>() : type == typeof(List<MacroEvent>) ? new List<MacroEvent> { Filled<MacroEvent>() } : type == typeof(List<MacroBranch>) ? new List<MacroBranch> { Filled<MacroBranch>() }
                : type == typeof(Dictionary<string, string>) ? new Dictionary<string, string> { ["X"] = "{a}" }
                : type == typeof(SoundSettings) ? Filled<SoundSettings>() : type == typeof(List<SoundClip>) ? new List<SoundClip> { Filled<SoundClip>() }
                : type == typeof(MacroStep) ? new MacroStep { Kind = StepKind.IfFile } : throw new NotSupportedException($"{p.Name} is new: copy it in Copy(), and fill it here"));
        }
        return made;
    }

    static IEnumerable<System.Reflection.PropertyInfo> Settings(Type type) =>
        type.GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).Where(p => p.CanWrite && p.Name is not (nameof(Macro.HoldsUntilRelease) or nameof(Macro.Ways)));

    static void SharesNothing(object a, object b)
    {
        Assert.NotSame(a, b);
        foreach (var p in Settings(a.GetType()).Where(p => p.PropertyType != typeof(string) && p.PropertyType.IsClass)) Assert.NotSame(p.GetValue(a), p.GetValue(b));
    }

    [Fact]
    public void A_copied_macro_has_everything_and_shares_nothing()
    {
        var m = Filled<Macro>();
        var copy = m.Copy();
        static string Text(Macro x) => System.Text.Json.JsonSerializer.Serialize(x, ConfigJson.Default.Macro);
        Assert.Equal(Text(m), Text(copy));
        SharesNothing(m, copy);
        SharesNothing(m.Steps[0], copy.Steps[0]);
        SharesNothing(m.HotKey!, copy.HotKey!);
        SharesNothing(m.Branches![0], copy.Branches![0]);
        SharesNothing(m.Branches[0].Steps[0], copy.Branches[0].Steps[0]);
        SharesNothing(m.Steps[0].Hear!, copy.Steps[0].Hear!);
        Assert.NotSame(m.Steps[0].Hear!.Clips[0], copy.Steps[0].Hear!.Clips[0]);

        var empty = new Macro().Copy();
        Assert.Equal(Text(new()), Text(empty));
        var hold = Macro.Holding(new() { Kind = StepKind.KeyDown, Key = "KeyA" });
        Assert.False(hold.Copy().HoldsUntilRelease);
        var tap = hold.ForNotch();
        Assert.Equal((RepeatMode.Once, 30, false), (tap.Repeat, tap.Steps[0].Ms, tap.HoldsUntilRelease));
        Assert.Equal((RepeatMode.WhileHeld, (int?)null, true), (hold.Repeat, hold.Steps[0].Ms, hold.HoldsUntilRelease));
    }
}
