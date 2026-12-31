using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class LaunchpadTests
{
    static LaunchpadModel Model(string name) => LaunchpadModel.All.First(m => m.Name == name);

    [Theory]
    [InlineData("Launchpad X", "LPX MIDI|MIDIIN2 (LPX MIDI)", 1)]
    [InlineData("Launchpad Mini MK3", "Other|LPMiniMK3 MIDI|MIDIIN2 (LPMiniMK3 MIDI)", 2)]
    [InlineData("Launchpad Pro MK3", "LPProMK3 MIDI|MIDIIN2 (LPProMK3 MIDI)|MIDIIN3 (LPProMK3 MIDI)", 0)]
    [InlineData("Launchpad MK2", "Launchpad MK2", 0)]
    [InlineData("Launchpad / Mini / S", "Launchpad Mini", 0)]
    public void Pads_are_read_from_the_right_port(string model, string ports, int expected)
    {
        var names = ports.Split('|');
        Assert.Equal(model, names.Select(LaunchpadModel.Identify).OfType<LaunchpadModel>().First().Name);
        Assert.Equal(expected, Model(model).ChoosePort(names));
    }

    // Lights and pads use the same numbers, so what a model is told to light must read back as the same pad.
    [Fact]
    public void Every_pad_of_every_model_lights_where_it_is_pressed()
    {
        foreach (var m in LaunchpadModel.All)
            foreach (var (x, y) in PadPlace.All)
            {
                var light = m.Lights([(x, y, new(255, 255, 255))]).Single();
                byte number = light[0] != 0xF0 ? light[1] : light[m.Kind == LaunchpadModel.Family.Mk3 ? 8 : 7];
                bool control = m.Kind is LaunchpadModel.Family.Classic or LaunchpadModel.Family.Mk2 ? y == 0 : y == 0 || x == 8;
                Assert.Equal((x, y, true), m.Decode((byte)(control ? 0xB0 : 0x90), number, 127));
                Assert.Equal((x, y, false), m.Decode((byte)(control ? 0xB0 : 0x90), number, 0));
            }
    }

    [Fact]
    public void Messages_match_the_ones_of_Launchpad_Macro()
    {
        (int, int, Rgb)[] pad = [(2, 3, new(255, 128, 4))];
        Assert.Equal("F0002029020C0303" + "3F7F4002F7", Convert.ToHexString(Model("Launchpad X").Lights(pad).Single()));
        Assert.Equal("F000202902180B3F3F2001F7", Convert.ToHexString(Model("Launchpad MK2").Lights(pad).Single()));
        Assert.Equal("90222F", Convert.ToHexString(Model("Launchpad / Mini / S").Lights(pad).Single()));
        Assert.Equal("F0002029020D0E01F7", Convert.ToHexString(Model("Launchpad Mini MK3").Enter()));
        Assert.Equal("F0002029020D0E00F7", Convert.ToHexString(Model("Launchpad Mini MK3").Leave()));
        Assert.Equal("F000202902102100F7", Convert.ToHexString(Model("Launchpad Pro").Enter()));
        Assert.Equal(80, PadPlace.All.Count);
        var all = Model("Launchpad X").Lights([.. PadPlace.All.Select(p => (p.X, p.Y, Rgb.Black))]).ToList();
        Assert.Equal(2, all.Count);
    }

    sealed class Rig : IDisposable
    {
        public readonly Config Config = new();
        public readonly FakeLaunchpad Pad = new();
        public readonly FakeInput Input = new();
        public readonly FakeSounds Sounds = new();
        public readonly MacroPlayer Player;
        public readonly LaunchpadSession Session;
        public readonly List<string> Failures = [];

        public Rig()
        {
            Player = new(Input) { Sounds = Sounds };
            Player.Failed += (_, why) => { lock (Failures) Failures.Add(why); };
            Session = new(Pad, Player, Config.LaunchpadSetup());
            Player.Pads = [Session];
        }

        public void Set(string id, PadLook? look, RepeatMode mode, params MacroStep[] steps)
        {
            var m = new Macro { Id = Macro.NewId(), Name = id, Repeat = mode, Steps = [.. steps] };
            Config.Macros.Add(m);
            Config.Current.ButtonsOf(DeviceIds.Launchpad)[id] = new() { Kind = ActionKind.Macro, MacroId = m.Id };
            Config.Current.SetLook(PadPlace.Parse(id)!.Value, look);
            Session.SetUp(Config.LaunchpadSetup());
        }

        public async Task Connect()
        {
            Session.Start();
            await Wait.Until(() => Session.Status.Connected && Pad.Lights.Count == 80, "connection");
        }

        public void Tap(int x, int y)
        {
            Pad.Down(x, y);
            Pad.Up(x, y);
        }

        public void Dispose()
        {
            Player.Dispose();
            Session.Dispose();
        }
    }

    static MacroStep Text(string t) => new() { Kind = StepKind.Text, Text = t };
    static readonly PadLook Red = new() { Color = "#FF0000", Effect = PadEffect.Steady };

    [Fact]
    public async Task Pads_play_light_up_and_go_dark_at_the_end()
    {
        var r = new Rig();
        r.Set("1/0,1", Red, RepeatMode.Once, Text("hi"), new MacroStep { Kind = StepKind.Wait, Ms = 60_000 }, Text("never"));
        await r.Connect();
        Assert.Equal("F0002029020C0E01F7", Convert.ToHexString(r.Pad.Sent.First()));
        Assert.Equal((127, 0, 0), r.Pad.Light(0, 1));
        r.Tap(0, 1);
        await Wait.Until(() => r.Input.Log.Contains("text:hi") && r.Pad.Light(0, 1) == (127, 127, 127), "white while running");
        r.Tap(0, 1); // stops it
        await Wait.Until(() => r.Pad.Light(0, 1) == (127, 0, 0), "own color again");
        r.Session.ToggleStealth();
        await Wait.Until(() => r.Pad.Light(0, 1) == (0, 0, 0), "stealth");
        r.Session.ToggleStealth();
        await Wait.Until(() => r.Pad.Light(0, 1) == (127, 0, 0), "light");
        r.Config.PadBrightness = 40;
        r.Session.SetUp(r.Config.LaunchpadSetup());
        await Wait.Until(() => r.Pad.Light(0, 1) == (51, 0, 0), "dimmed");
        Assert.Equal(new Rgb(255, 0, 0), r.Session.ColorOf(new("1", 0, 1))); // the picture keeps its color
        r.Dispose();
        Assert.Equal((0, 0, 0), r.Pad.Light(0, 1));
        Assert.Equal("F0002029020C0E00F7", Convert.ToHexString(r.Pad.Sent.Last()));
        Assert.DoesNotContain("text:never", r.Input.Log);
    }

    [Theory]
    [InlineData(PadEffect.Ripple, false, "up down left right corner")]
    [InlineData(PadEffect.RippleOff, true, "up down left right corner")]
    [InlineData(PadEffect.Lines, false, "up down left right")]
    [InlineData(PadEffect.LinesOff, true, "up down left right")]
    [InlineData(PadEffect.LinesUpDownOff, true, "up down")]
    [InlineData(PadEffect.LinesSidesOff, true, "left right")]
    public async Task A_press_sends_light_over_the_other_pads(PadEffect effect, bool dark, string reaches)
    {
        using var r = new Rig();
        r.Set("1/4,4", Red with { Effect = effect }, RepeatMode.Once, new MacroStep { Kind = StepKind.Wait, Ms = 60_000 });
        await r.Connect();
        Assert.Equal((dark ? 0 : 127, 0, 0), r.Pad.Light(4, 4));
        var lit = new HashSet<(int, int)>();
        r.Tap(4, 4);
        long end = Environment.TickCount64 + 1300;
        while (Environment.TickCount64 < end)
        {
            foreach (var (x, y) in PadPlace.All)
            {
                var c = r.Session.ColorOf(new("1", x, y));
                if (c == Rgb.Black) continue;
                lit.Add((x, y));
                if ((x, y) != (4, 4)) Assert.Equal((0, 0), (c.G, c.B)); // the chosen color
            }
            await Task.Delay(5);
        }
        Assert.Contains((4, 4), lit);
        var ends = new[] { ("up", (4, 0)), ("down", (4, 8)), ("left", (0, 4)), ("right", (8, 4)), ("corner", (6, 6)) };
        Assert.Equal(reaches, string.Join(' ', ends.Where(e => lit.Contains(e.Item2)).Select(e => e.Item1)));
        // The macro still runs: a pad that is always dark does not turn white either.
        await Wait.Until(() => r.Pad.Light(4, 4) == (dark ? (0, 0, 0) : (127, 127, 127)) && r.Pad.Light(4, 8) == (0, 0, 0), "rest");
    }

    [Fact]
    public async Task A_tap_repeats_nothing_and_holding_does()
    {
        using var r = new Rig();
        r.Set("1/0,1", null, RepeatMode.WhileHeld, new MacroStep { Kind = StepKind.Media, Media = MediaAction.VolumeUp });
        r.Set("1/8,3", null, RepeatMode.Hold, new MacroStep { Kind = StepKind.Shortcut, Shortcut = ["ControlLeft", "KeyA"] });
        await r.Connect();
        r.Pad.Down(0, 1);
        await Task.Delay(150);
        r.Pad.Up(0, 1);
        await Task.Delay(400);
        Assert.Single(r.Input.Log);
        r.Pad.Down(0, 1);
        await Wait.Until(() => r.Input.Log.Count > 4, "repeats");
        r.Pad.Up(0, 1);
        await Task.Delay(100);
        r.Input.Log.Clear();
        r.Pad.Down(8, 3);
        await Task.Delay(150);
        Assert.Equal(["+ControlLeft", "+KeyA"], r.Input.Log);
        r.Pad.Up(8, 3);
        await Wait.Until(() => r.Input.Log.Count == 4, "release");
        r.Input.Log.Clear();
        r.Tap(8, 3); // even the quickest tap presses the keys, and lets them go
        await Wait.Until(() => r.Input.Log.Count == 4, "tap");
        Assert.Equal(["+ControlLeft", "+KeyA", "-KeyA", "-ControlLeft"], r.Input.Log);
    }

    [Fact]
    public async Task Holding_a_macro_that_opens_a_program_still_lets_go()
    {
        using var r = new Rig();
        r.Set("1/0,1", null, RepeatMode.Hold, new MacroStep { Kind = StepKind.Launch, Target = "a.txt" }, new MacroStep { Kind = StepKind.KeyPress, Key = "KeyA" });
        await r.Connect();
        r.Tap(0, 1);
        await Wait.Until(() => r.Input.Log.Contains("-KeyA"), "release");
        Assert.Equal(["open:a.txt", "+KeyA", "-KeyA"], r.Input.Log);
    }

    [Fact]
    public async Task Macros_change_pages_colors_and_sounds()
    {
        using var r = new Rig();
        var second = r.Config.Current.AddPadPage("Second");
        Assert.Equal("2", second.Id);
        r.Set("1/0,1", Red, RepeatMode.Hold, new MacroStep { Kind = StepKind.KeyPress, Key = "KeyA" }, new MacroStep { Kind = StepKind.PadPage, Page = "2" });
        r.Set("2/0,1", null, RepeatMode.Once, Text("second"));
        r.Set("1/1,1", Red, RepeatMode.Once, new MacroStep { Kind = StepKind.PadColor, Color = "#0000FF", Effect = PadEffect.Steady });
        r.Set("1/2,1", null, RepeatMode.Once, new MacroStep { Kind = StepKind.Sound, Target = "a.wav", Volume = 40 }, new MacroStep { Kind = StepKind.StopSounds }, new MacroStep { Kind = StepKind.Scroll, Y = -2 });
        r.Set("1/3,1", null, RepeatMode.Once, new MacroStep { Kind = StepKind.PadPage, Page = "9" });
        await r.Connect();

        r.Tap(1, 1);
        await Wait.Until(() => r.Pad.Light(1, 1) == (0, 0, 127), "blue");
        r.Tap(1, 1);
        await Wait.Until(() => r.Pad.Light(1, 1) == (127, 0, 0), "red on the second press");
        r.Tap(1, 1);
        await Wait.Until(() => r.Pad.Light(1, 1) == (0, 0, 127), "blue again");
        r.Config.Current.SetLook(new("1", 1, 1), Red with { Color = "#00FF00" });
        r.Session.SetUp(r.Config.LaunchpadSetup());
        await Wait.Until(() => r.Pad.Light(1, 1) == (0, 127, 0), "editing ends the change");

        r.Tap(2, 1);
        await Wait.Until(() => r.Input.Log.Contains("scroll:-240,0"), "sound macro");
        Assert.Equal(["a.wav 40", "stop"], r.Sounds.Log);
        r.Tap(3, 1);
        await Wait.Until(() => { lock (r.Failures) return r.Failures.Count == 1; }, "missing page");

        r.Pad.Down(0, 1);
        await Wait.Until(() => r.Session.Page == "2" && r.Pad.Light(0, 1) == (0, 0, 0), "page 2");
        Assert.DoesNotContain("-KeyA", r.Input.Log);
        r.Pad.Up(0, 1); // ends the macro of page 1, although page 2 is open
        await Wait.Until(() => r.Input.Log.Contains("-KeyA"), "release");
        Assert.DoesNotContain("text:second", r.Input.Log);
        r.Session.GoToPage(PadPage.Next);
        Assert.Equal("1", r.Session.Page); // round to the first one
        r.Session.GoToPage(PadPage.Previous);
        Assert.Equal("2", r.Session.Page);
        r.Config.Current.DeletePadPage(second);
        r.Session.SetUp(r.Config.LaunchpadSetup());
        Assert.Equal("1", r.Session.Page);
        Assert.DoesNotContain("2/0,1", r.Config.Current.Buttons[DeviceIds.Launchpad].Keys);
    }

    [Fact]
    public async Task Unplugging_lets_go_of_keys_and_plugging_in_connects_again()
    {
        using var r = new Rig();
        r.Set("1/0,1", Red, RepeatMode.Hold, new MacroStep { Kind = StepKind.KeyPress, Key = "KeyA" });
        await r.Connect();
        r.Pad.Down(0, 1);
        await Wait.Until(() => r.Input.Log.Contains("+KeyA"), "press");
        r.Pad.Present = false;
        await Wait.Until(() => !r.Session.Status.Present && r.Input.Log.Contains("-KeyA"), "unplugged");
        Assert.Equal(r.Pad.Opens, r.Pad.Disposals);
        r.Pad.Problem = "Another program is using it";
        r.Pad.Present = true;
        r.Session.Reconnect();
        await Wait.Until(() => r.Session.Status is { Connected: false, Present: true }, "problem shown");
        r.Pad.Problem = "";
        r.Session.Reconnect();
        await Wait.Until(() => r.Session.Status.Connected, "connected again");
    }

    const string Old = """
    {"version": 2, "profile": 1, "profiles": [
      {"name": "Stream", "pages": [{"name": "Main", "pads": {
        "0,1": {"label": "Greet", "color": "#ef4444", "effect": "pulse", "mode": "once", "steps": [{"type": "text", "value": "hi"}, {"type": "delay", "value": 0.5}, {"type": "hotkey", "value": "enter"}]}}}]},
      {"name": "Games", "pages": [
        {"name": "Main", "pads": {
          "0,1": {"label": "Greet", "color": "#22c55e", "effect": "steady", "mode": "once", "steps": [{"type": "text", "value": "hi"}, {"type": "delay", "value": 0.5}, {"type": "hotkey", "value": "enter"}]},
          "1,1": {"label": "Copy", "color": "#0ea5e9", "effect": "steady", "mode": "once", "steps": [{"type": "hotkey", "value": "ctrl+c"}]},
          "2,1": {"label": "", "color": "#0ea5e9", "effect": "off", "mode": "hold", "steps": [{"type": "hotkey", "value": "ctrl"}, {"type": "hotkey", "value": "shift+ö"}]},
          "3,1": {"label": "Louder", "color": "#0ea5e9", "effect": "steady", "mode": "repeat", "steps": [{"type": "hotkey", "value": "volume_up"}]},
          "4,1": {"label": "Mute", "color": "#0ea5e9", "effect": "steady", "mode": "once", "steps": [{"type": "hotkey", "value": "mute"}]},
          "5,1": {"label": "Light only", "color": "#0ea5e9", "effect": "rainbow", "mode": "once", "steps": []},
          "8,8": {"label": "All", "color": "#0ea5e9", "effect": "steady", "mode": "toggle", "steps": [
            {"type": "open", "value": "https://x.fi"}, {"type": "open", "value": "C:\\a.exe"}, {"type": "window", "value": "discord.exe", "title": "Chat"},
            {"type": "sound", "value": "C:\\a.mp3", "volume": 30}, {"type": "stop_sounds"}, {"type": "mouse", "value": "double"}, {"type": "mouse", "value": "scroll_down"},
            {"type": "color", "value": "#ef4444", "effect": "blink"}, {"type": "color", "value": "normal", "effect": "steady"}, {"type": "stealth"}, {"type": "page", "value": 1},
            {"type": "hotkey", "value": "ctrl+€"}, {"type": "hotkey", "value": "ctrl++"}, {"type": "hotkey", "value": ""}]}}},
        {"name": "Extra", "pads": {}}]}]}
    """;

    static string? KeyFor(string sign) => sign switch { "ö" => "Semicolon", "+" => "Minus", _ => null };

    [Fact]
    public void Pads_of_Launchpad_Macro_are_brought_in()
    {
        var c = new Config();
        c.Current.ButtonsOf(DeviceIds.K95)["G1"] = new() { Kind = ActionKind.Disabled };
        var result = LaunchpadImport.Into(c, Old, KeyFor);
        Assert.Equal((2, 8), (result.Profiles, result.Pads));
        Assert.Contains("€", Assert.Single(result.Skipped));

        // The open profile lands in the current one, the other in a new one that keeps the G-keys.
        Assert.Equal(["Default", "Stream"], c.Profiles.Select(p => p.Name));
        Assert.Equal(0, c.Active);
        Assert.All(c.Profiles, p => Assert.Equal(ActionKind.Disabled, p.Buttons[DeviceIds.K95]["G1"].Kind));
        var p = c.Current;
        Assert.Equal([("1", "Main"), ("2", "Extra")], p.PadPages.Select(x => (x.Id, x.Name)));
        var b = p.Buttons[DeviceIds.Launchpad];
        Assert.Equal(["ControlLeft", "KeyC"], b["1/1,1"].Shortcut!);
        Assert.Equal((ActionKind.Media, MediaAction.Mute), (b["1/4,1"].Kind, b["1/4,1"].Media));
        Assert.False(b.ContainsKey("1/5,1"));
        Assert.Equal(new PadLook { Label = "Light only", Color = "#0EA5E9", Effect = PadEffect.Rainbow }, p.LookOf(new("1", 5, 1)));
        // The same macro on two pads is one macro.
        Assert.Equal(b["1/0,1"].MacroId, c.Profiles[1].Buttons[DeviceIds.Launchpad]["1/0,1"].MacroId);
        var greet = c.FindMacro(b["1/0,1"].MacroId)!;
        Assert.Equal(("Greet", 500), (greet.Name, greet.Steps[1].Ms));
        var hold = c.FindMacro(b["1/2,1"].MacroId)!;
        Assert.Equal(("Pad 3, row 1", RepeatMode.Hold), (hold.Name, hold.Repeat));
        Assert.Equal(["ShiftLeft", "Semicolon"], hold.Steps[1].Shortcut!);
        Assert.Equal(RepeatMode.WhileHeld, c.FindMacro(b["1/3,1"].MacroId)!.Repeat);
        var all = c.FindMacro(b["1/8,8"].MacroId)!;
        Assert.Equal([StepKind.Url, StepKind.Launch, StepKind.Focus, StepKind.Sound, StepKind.StopSounds, StepKind.Click, StepKind.Click, StepKind.Scroll,
            StepKind.PadColor, StepKind.PadColor, StepKind.PadStealth, StepKind.PadPage, StepKind.Shortcut], all.Steps.Select(s => s.Kind));
        Assert.Equal((30, -1, "2", null), (all.Steps[3].Volume, all.Steps[7].Y, all.Steps[11].Page, all.Steps[9].Color));
        Assert.Equal(["ControlLeft", "Minus"], all.Steps[^1].Shortcut!);

        // Everything survives saving, and a second import replaces nothing.
        var again = Config.Parse(c.ToJson());
        Assert.Equal(again.ToJson(), Config.Parse(again.ToJson()).ToJson());
        int macros = again.Macros.Count;
        LaunchpadImport.Into(again, Old, KeyFor);
        Assert.Equal(["Default", "Stream", "Stream 2", "Games"], again.Profiles.Select(x => x.Name));
        Assert.Equal((3, macros), (again.Profiles.IndexOf(again.CurrentOf(DeviceIds.Launchpad)), again.Macros.Count));
        Assert.Equal(p.SavePads(), again.Profiles[0].SavePads());
    }

    [Fact]
    public void Exported_pads_come_back_the_same_on_another_computer()
    {
        var c = new Config();
        LaunchpadImport.Into(c, Old, KeyFor);
        c.Macros.Add(new() { Id = "other", Name = "Not on a pad" });
        c.Profiles.Add(new() { Name = "No pads" });
        c.Profiles[0].Buttons[DeviceIds.Launchpad]["1/0,1"].Repeat = RepeatMode.Toggle; // chosen for the pad, not for its macro
        string file = LaunchpadImport.Export(c);
        Assert.DoesNotContain("Not on a pad", file);

        var other = new Config();
        other.Macros.Add(new() { Id = "mine", Name = "Greet", Steps = [Text("something else")] });
        var result = LaunchpadImport.Into(other, file, _ => null);
        Assert.Equal((2, 8), (result.Profiles, result.Pads));
        Assert.Equal(["Default", "Stream"], other.Profiles.Select(p => p.Name));
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(c.Profiles[i].PadPages.Select(p => (p.Id, p.Name)), other.Profiles[i].PadPages.Select(p => (p.Id, p.Name)));
            var (a, b) = (c.Profiles[i].Buttons[DeviceIds.Launchpad], other.Profiles[i].Buttons[DeviceIds.Launchpad]);
            Assert.Equal(a.Keys.Order(), b.Keys.Order());
            foreach (string id in a.Keys)
            {
                Assert.Equal((a[id].Kind, a[id].Repeat), (b[id].Kind, b[id].Repeat));
                Assert.Equal(c.FindMacro(a[id].MacroId)?.Steps.Select(s => s.Kind), other.FindMacro(b[id].MacroId)?.Steps.Select(s => s.Kind));
                Assert.Equal(c.Profiles[i].LookOf(PadPlace.Parse(id)!.Value), other.Profiles[i].LookOf(PadPlace.Parse(id)!.Value));
            }
        }
        // A macro of the same name stays as it was.
        Assert.Equal("something else", other.FindMacro("mine")!.Steps[0].Text);
        Assert.Equal("Greet 2", other.FindMacro(other.Current.Buttons[DeviceIds.Launchpad]["1/0,1"].MacroId)!.Name);
    }

    [Theory]
    [InlineData("""{"LaunchpadPads": 1}""")]
    [InlineData("""{"LaunchpadPads": 2, "Profiles": [{"Name": "A", "Pads": {}}]}""")]
    [InlineData("nonsense")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"pages": [{"pads": {"8,0": {}}}]}""")]
    [InlineData("""{"pages": [{"pads": {"1,1": {"steps": [{"type": "delay", "value": "x"}]}}}]}""")]
    public void A_wrong_file_changes_nothing(string json)
    {
        var c = new Config();
        string before = c.ToJson();
        Assert.Throws<InvalidDataException>(() => LaunchpadImport.Into(c, json, KeyFor));
        Assert.Equal(before, c.ToJson());
    }

    [Fact]
    public void Brightness_is_kept_and_never_puts_the_lights_out()
    {
        Assert.Equal(100, Config.Parse("{}").PadBrightness);
        Assert.Equal(Config.LeastPadBrightness, Config.Parse("""{"PadBrightness":0}""").PadBrightness);
        Assert.Equal(35, Config.Parse(new Config { PadBrightness = 35 }.ToJson()).PadBrightness);
        foreach (var model in LaunchpadModel.All)
        {
            Assert.Equal(new Rgb(255, 128, 0), model.Dim(new(255, 128, 0), 100));
            byte[] Sent(Rgb c) => model.Lights([(3, 3, c)]).Single();
            Assert.NotEqual(Sent(Rgb.Black), Sent(model.Dim(new(255, 0, 0), Config.LeastPadBrightness)));
        }
    }

    [Fact]
    public void Settings_from_before_the_Launchpad_get_one_empty_page()
    {
        var c = Config.Parse("""{"Profiles": [{"Name": "A"}, {"Name": "B", "PadPages": [{"Id": "3", "Name": "X", "Pads": {"8,0": {}, "1,1": {"Color": "red"}}}]}]}""");
        Assert.Equal("Main", c.Profiles[0].PadPages.Single().Name);
        Assert.Equal(PadLook.FirstColor, c.Profiles[1].PadPages.Single().Pads.Single().Value.Color);
        Assert.Equal("4", c.Profiles[1].AddPadPage("Y").Id);
    }

    [Fact]
    public void Swapping_moves_actions_and_looks()
    {
        var p = new Profile();
        var (a, b) = (new PadPlace("1", 0, 1), new PadPlace("1", 5, 5));
        p.SetLook(a, Red);
        p.ButtonsOf(DeviceIds.Launchpad)[a.Id] = new() { Kind = ActionKind.Disabled };
        p.SwapPads(a, b);
        Assert.Equal((null, Red), (p.LookOf(a), p.LookOf(b)));
        Assert.Equal([b.Id], p.Buttons[DeviceIds.Launchpad].Keys);
        p.SwapPads(a, a);
        p.SwapPads(b, b);
        Assert.Equal(Red, p.LookOf(b));
        Assert.Equal([b.Id], p.Buttons[DeviceIds.Launchpad].Keys);
    }
}
