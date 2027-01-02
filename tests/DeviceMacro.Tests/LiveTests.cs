using System.Text.Json.Nodes;
using DeviceMacro.App;
using DeviceMacro.Core;
using NAudio.Wave;

namespace DeviceMacro.Tests;

/// <summary>Lights and keys that show something by themselves, sounds that loop and fade, light shows, and Claude Code.</summary>
public class LiveTests
{
    sealed class Feed : ILightFeed
    {
        public IReadOnlyList<double> Bands { get; set; } = [];
        public double? Level;
        public double? Meter(KeyMeter what) => Level;
        public bool BatteryLow { get; set; }
    }

    static Rgb[] Render(Lighting l, double seconds = 0, ILightFeed? feed = null, LightPaint? paint = null)
    {
        var leds = new Rgb[Protocol.LedCount];
        LightRenderer.Render(l, seconds, leds, feed: feed, paint: paint);
        return leds;
    }
    static Rgb At(Rgb[] leds, string key) => leds[KeyMap.All.First(k => k.Id == key).Led];

    [Fact]
    public void New_effects_move_and_stay_in_their_colors()
    {
        foreach (var effect in new[] { LightEffect.Rain, LightEffect.Fire, LightEffect.Stars })
        {
            var l = new Lighting { Effect = effect, BaseColor = "#000000", SecondColor = "#00FF00", Seconds = 4 };
            Assert.True(LightRenderer.IsMoving(l));
            Assert.NotEqual(Render(l, 1), Render(l, 1.4));
            Assert.Contains(Render(l, 1), c => c != Rgb.Black);
            if (effect != LightEffect.Fire) Assert.All(Render(l, 1), c => Assert.Equal((0, 0), (c.R, c.B)));
        }
        var g = Render(new() { Effect = LightEffect.Gradient, BaseColor = "#FF0000", SecondColor = "#0000FF" });
        Assert.True(At(g, "Escape").R > 200 && At(g, "NumPadEnter").B > 200);
    }

    [Fact]
    public void Music_shows_low_sounds_on_the_left()
    {
        var l = new Lighting { Effect = LightEffect.Music, BaseColor = "#00FF00", SecondColor = "#FF0000" };
        var feed = new Feed { Bands = [.. Enumerable.Range(0, 16).Select(i => i < 8 ? 1.0 : 0)] };
        var leds = Render(l, feed: feed);
        Assert.True(At(leds, "KeyQ").G + At(leds, "KeyQ").R > 150);
        Assert.True(At(leds, "NumPad7").G < 30);
    }

    [Fact]
    public async Task The_sound_meter_tells_low_and_high_sounds_apart_and_rests_when_nobody_asks()
    {
        var audio = new FakeAudio();
        using var meter = new SoundMeter(audio);
        Assert.Empty(audio.Opened);
        audio.Play(Enumerable.Range(0, 48000).Select(i => 0.5f * MathF.Sin(i * 2 * MathF.PI * 100 / 48000)));
        IReadOnlyList<double> bands = [];
        await Wait.Until(() => (bands = meter.Bands).Count > 0 && bands.Take(5).Max() > 0.9, "low sound");
        Assert.True(bands.Skip(10).Max() < 0.5, string.Join(" ", bands.Select(b => $"{b:0.0}")));
        Assert.Single(audio.Opened);
    }

    [Fact]
    public void F_keys_show_a_meter_and_a_key_blinks_for_a_battery()
    {
        var l = new Lighting { BaseColor = "#0000FF", Meter = KeyMeter.Volume, MeterColor = "#00FF00", BatteryKey = "Pause" };
        var leds = Render(l, feed: new Feed { Level = 0.5 });
        Assert.Equal(new(0, 255, 0), At(leds, "F1"));
        Assert.Equal(new(0, 255, 0), At(leds, "F6"));
        Assert.Equal(Rgb.Black, At(leds, "F7"));
        Assert.Equal(new(0, 0, 255), At(leds, "KeyA"));
        Assert.Equal(new(0, 0, 255), At(leds, "Pause"));
        var low = At(Render(l, feed: new Feed { BatteryLow = true }), "Pause");
        Assert.True(low == new Rgb(255, 0, 0) || low == Rgb.Black);
        // Nothing is known, so the keys keep their colors.
        Assert.Equal(new(0, 0, 255), At(Render(l, feed: new Feed()), "F1"));
    }

    [Fact]
    public async Task A_macro_paints_keys_flashes_and_gives_the_lights_back()
    {
        var paint = new LightPaint();
        var l = new Lighting { BaseColor = "#0000FF" };
        paint.Do(LightStep.Color, ["KeyA"], new(255, 0, 0), 0, 0);
        var leds = Render(l, paint: paint);
        Assert.Equal((new Rgb(255, 0, 0), new Rgb(0, 0, 255)), (At(leds, "KeyA"), At(leds, "KeyB")));
        paint.Do(LightStep.Color, null, new(0, 255, 0), 60, 0);
        Assert.Equal(new(0, 255, 0), At(Render(l, paint: paint), "KeyA"));
        Assert.True(paint.Moves);
        await Task.Delay(90);
        Assert.Equal(new(0, 0, 255), At(Render(l, paint: paint), "KeyA"));
        Assert.False(paint.Any);
        paint.Do(LightStep.Flash, null, new(255, 255, 255), 0, 1);
        Assert.Equal(new(255, 255, 255), At(Render(l, paint: paint), "KeyB"));
        await Task.Delay(LightPaint.FlashMs * 2 + 40);
        Assert.Equal(new(0, 0, 255), At(Render(l, paint: paint), "KeyB"));
        Assert.False(paint.Any);
    }

    [Fact]
    public async Task The_step_reaches_a_real_keyboard()
    {
        var c = new Config();
        c.Current.Lighting.BaseColor = "#0000FF";
        var keyboard = new FakeKeyboard();
        using var player = new MacroPlayer(new FakeInput());
        using var s = new KeyboardSession(keyboard, player, c.SetupFor(DeviceIds.K95));
        player.KeyLights = step => s.Light(step.Light ?? LightStep.Color, step.Texts, Rgb.TryParse(step.Color, out var x) ? x : default, step.Ms ?? 0, step.Count ?? 3);
        s.Start();
        await Wait.Until(() => s.Status.Connected, "keyboard");
        await Task.Delay(150);
        int before = keyboard.Written.Count;
        player.Press("a", new Macro { Steps = [new() { Kind = StepKind.KeyLight, Light = LightStep.Color, Color = "#FF0000" }] });
        await Wait.Until(() => keyboard.Written.Count > before, "the new color");
    }

    [Fact]
    public void One_color_goes_to_all_devices_and_comes_off_again()
    {
        var c = new Config();
        c.Current.Lighting.BaseColor = "#111111";
        c.Current.Lighting.Keys["KeyA"] = "#222222";
        c.Current.PadPages[0].Pads["0,1"] = new() { Color = "#333333", Effect = PadEffect.Steady };
        c.Current.SameLights = new() { On = true, Color = "#FF8800" };
        c = Config.Parse(c.ToJson());
        var k = c.SetupFor(DeviceIds.K95).Lighting;
        Assert.Equal(("#FF8800", 0), (k.BaseColor, k.Keys.Count));
        Assert.Equal("#FF8800", c.SetupFor(DeviceIds.G502X).Mouse!.Light!.Color);
        Assert.Equal("#FF8800", c.MatLightNow!.Color);
        Assert.Equal("#FF8800", c.LaunchpadSetup(DeviceIds.Launchpad).Pages[0].Pads["0,1"].Color);
        c.Current.SameLights!.On = false;
        k = c.SetupFor(DeviceIds.K95).Lighting;
        Assert.Equal(("#111111", "#222222"), (k.BaseColor, k.Keys["KeyA"]));
        Assert.Equal("#333333", c.LaunchpadSetup(DeviceIds.Launchpad).Pages[0].Pads["0,1"].Color);
    }

    // --- sounds ------------------------------------------------------------------------

    sealed class Ones(int samples) : ISampleProvider
    {
        public int At;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(1000, 1);
        public int Read(Span<float> buffer)
        {
            int n = Math.Min(buffer.Length, samples - At);
            for (int i = 0; i < n; i++) buffer[i] = At + i == 0 ? 0.5f : 1;
            At += n;
            return n;
        }
    }

    [Fact]
    public void A_sound_loops_without_a_gap_and_fades()
    {
        var from = new Ones(100);
        var sound = new ShapedSound(from, () => from.At = 0, new(true));
        var all = new float[250];
        Assert.Equal(250, sound.Read(all));
        Assert.Equal([0, 100, 200], Enumerable.Range(0, 250).Where(i => all[i] == 0.5f));
        Assert.DoesNotContain(0, all);

        from = new(1000);
        sound = new(from, () => from.At = 0, new(false, 100, 100));
        all = new float[300];
        Assert.Equal(300, sound.Read(all));
        Assert.Equal((0, 0.25f, 1), (all[0], all[50], all[150]));
        sound.GoQuiet();
        Assert.Equal(100, sound.Read(all));
        Assert.Equal((1, 0.25f), (all[0], all[50]));
        Assert.Equal(0, sound.Read(all));
        // An empty file does not go round for ever.
        from = new(0);
        Assert.Equal(0, new ShapedSound(from, () => from.At = 0, new(true)).Read(all));
    }

    [Fact]
    public async Task Sounds_of_a_group_stop_each_other_and_a_loop_is_stopped_by_its_button()
    {
        var sounds = new FakeSounds { Long = true };
        using var player = new MacroPlayer(new FakeInput()) { Sounds = sounds };
        Macro Of(string file, string? group, bool loop = false) => new() { Steps = [new() { Kind = StepKind.Sound, Target = file, Volume = 40, Group = group, Loops = loop ? true : null }] };
        player.Press("a", Of("a.wav", "Music"));
        await Wait.Until(() => sounds.Log.Count == 1, "a");
        player.Press("b", Of("b.wav", "music"));
        await Wait.Until(() => sounds.Log.Count == 3, "b");
        Assert.Equal(["a.wav 40", "b.wav 40", "one stopped"], sounds.Log.Order());
        player.Press("c", Of("c.wav", null, true));
        await Wait.Until(() => sounds.Log.Contains("c.wav 40"), "c");
        int before = sounds.Log.Count;
        await Wait.Until(() => !player.IsRunning("c"), "the macro to end");
        player.Press("c", Of("c.wav", null, true));
        await Wait.Until(() => sounds.Log.Count == before + 1, "c to stop");
        Assert.Equal("one stopped", sounds.Log.Last());
    }

    // --- light shows -------------------------------------------------------------------

    [Fact]
    public async Task A_light_show_is_played_over_the_pads_and_ends()
    {
        var c = new Config();
        var show = c.AddShow();
        show.FrameMs = 80;
        show.Frames = [new() { ["0,1"] = "#FF0000" }, new() { ["1,1"] = "#00FF00" }];
        c = Config.Parse(c.ToJson());
        using var player = new MacroPlayer(new FakeInput());
        using var s = new LaunchpadSession(new FakeLaunchpad(), player, c.LaunchpadSetup(DeviceIds.Launchpad));
        player.Pads = [s];
        player.FindShow = c.FindShow;
        player.Press("a", new Macro { Steps = [new() { Kind = StepKind.PadShow, Page = show.Id, Count = 2, Finish = true }] });
        PadPlace P(string key) => PadPlace.Parse("1/" + key)!.Value;
        await Wait.Until(() => s.ColorOf(P("0,1")) == new Rgb(255, 0, 0), "the first image");
        await Wait.Until(() => s.ColorOf(P("1,1")) == new Rgb(0, 255, 0) && s.ColorOf(P("0,1")) == Rgb.Black, "the second image");
        Assert.True(player.IsRunning("a"));
        await Wait.Until(() => !player.IsRunning("a"), "the end");
        Assert.False(s.ShowRuns(show.Id));
        Assert.Equal((0, 1, 0, null), (show.FrameAt(10, 2), show.FrameAt(90, 2), show.FrameAt(170, 2), show.FrameAt(330, 2)));
    }

    // --- keys that follow something ----------------------------------------------------

    sealed class Songs : ISongs
    {
        public Song? Playing;
        public Song? Now(CancellationToken stop) => Playing;
    }

    [Fact]
    public async Task Keys_follow_variables_songs_and_states()
    {
        var c = new Config();
        var b = c.Current.ButtonsOf(DeviceIds.StreamDeck);
        b["1/0,0"] = new() { Kind = ActionKind.Variable, Variable = "{score}" };
        b["1/1,0"] = new() { Kind = ActionKind.Song };
        b["1/2,0"] = new() { Kind = ActionKind.Step, Step = new() { Kind = StepKind.Discord, Discord = DiscordAction.Microphone } };
        c.Current.DeckPages[0].Keys["2,0"] = new() { Label = "Mic", Icon = "microphone", OnColor = "#FF0000" };
        c.Current.DeckPages[0].Keys["3,0"] = new() { Label = "Score {score}" };
        c = Config.Parse(c.ToJson());
        using var player = new MacroPlayer(new FakeInput());
        bool? muted = false;
        var songs = new Songs();
        using var facts = new DeckFacts(player.Variables, (_, _) => Task.FromResult(muted), songs);
        using var s = new DeckSession(new FakeDeck(), new DeckPainter(), player, c.DeckSetup(id => id)) { Facts = facts, CrossedIcon = i => i + "-off" };
        DeckFace F(string key) => s.FaceOf(new("1", key));
        Assert.Equal("–\nscore", F("0,0").Text);
        player.Variables.Set("score", "7");
        Assert.Equal(("7\nscore", "Score 7"), (F("0,0").Text, F("3,0").Text));
        Assert.Equal("No music", F("1,0").Text);
        songs.Playing = new("Sandstorm", "Darude", true, [1, 2, 3]);
        await Wait.Until(() => F("1,0").Text == "Sandstorm", "the song");
        Assert.Equal([1, 2, 3], LivePictures.Find(F("1,0").Image!)!);
        Assert.Equal(("microphone", false), (F("2,0").Icon, F("2,0").Lit));
        muted = true;
        await Wait.Until(() => F("2,0").Lit, "muted");
        Assert.Equal(("microphone-off", "#FF0000"), (F("2,0").Icon, F("2,0").Color));
    }

    // --- Claude Code -------------------------------------------------------------------

    const string Status = """{"model":{"display_name":"Opus"},"rate_limits":{"five_hour":{"used_percentage":42.4,"resets_at":4102444800},"seven_day":{"used_percentage":85,"resets_at":4102444800}}}""";
    const string Permission = """{"hook_event_name":"PermissionRequest","tool_name":"Bash","cwd":"C:\\work\\site","tool_input":{"command":"npm test"}}""";

    static string Ask(string pipe, string what, string message)
    {
        var answer = new MemoryStream();
        ClaudeHook.Run(what, new MemoryStream(System.Text.Encoding.UTF8.GetBytes(message)), answer, pipe);
        return System.Text.Encoding.UTF8.GetString(answer.ToArray());
    }

    [Fact]
    public async Task Claude_Code_tells_its_use_and_is_answered_by_a_key()
    {
        string pipe = "devicemacro-test-" + Guid.NewGuid().ToString("N")[..8];
        using var link = new ClaudeLink(pipe);
        // The app is not open: the status line is there anyway, and a question is left to Claude Code.
        Assert.Equal("Opus | 5 h 42% | week 85%", Ask(pipe, ClaudeHook.Status, Status));
        Assert.Equal("", Ask(pipe, ClaudeHook.Ask, Permission));
        link.Start();
        await Wait.Until(() => { Ask(pipe, ClaudeHook.Status, Status); return link.Limits != null; }, "the limits");
        Assert.Equal(("42%\n5 h", false), (link.Fact(ClaudeKey.FiveHours).Text, link.Fact(ClaudeKey.FiveHours).On));
        Assert.Equal(("85%\nweek", true), (link.Fact(ClaudeKey.Week).Text, link.Fact(ClaudeKey.Week).On));
        foreach (bool allow in new[] { true, false })
        {
            var asked = Task.Run(() => Ask(pipe, ClaudeHook.Ask, Permission));
            await Wait.Until(() => link.Question != null, "the question");
            Assert.Equal(("Bash: npm test", "site"), (link.Question!.What, link.Question.Folder));
            Assert.False(link.Answer(allow)); // a key that was pressed for something else
            await Wait.Until(() => link.Answer(allow), "the answer");
            Assert.Equal(allow ? "allow" : "deny", (string?)JsonNode.Parse(await asked)!["hookSpecificOutput"]!["decision"]!["behavior"]);
            Assert.Null(link.Question);
        }
        // Without a key for it, and for questions that are not yes or no, Claude Code asks by itself at once.
        Assert.Equal("", Ask(pipe, ClaudeHook.Ask, Permission.Replace("Bash", "AskUserQuestion")));
        link.HasKeys = () => false;
        Assert.Equal("", Ask(pipe, ClaudeHook.Ask, Permission));
    }

    [Fact]
    public void Claude_Code_settings_keep_everything_else()
    {
        string folder = Directory.CreateTempSubdirectory("claude").FullName, file = Path.Combine(folder, "settings.json");
        const string own = """{"model":"opus","hooks":{"PermissionRequest":[{"matcher":"Bash","hooks":[{"type":"command","command":"mine"}]}],"Stop":[]}}""";
        File.WriteAllText(file, own);
        var s = new ClaudeSettings(file, @"C:\Apps\DeviceMacro.exe");
        Assert.False(s.IsConnected);
        Assert.True(s.Connect());
        Assert.True(s.Connect()); // twice does not make two
        Assert.True(s.IsConnected);
        var now = JsonNode.Parse(File.ReadAllText(file))!;
        Assert.Equal(("opus", 2, "\"C:/Apps/DeviceMacro.exe\" --claude-status"), ((string?)now["model"], now["hooks"]!["PermissionRequest"]!.AsArray().Count, (string?)now["statusLine"]!["command"]));
        s.Disconnect();
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(own), JsonNode.Parse(File.ReadAllText(file))));
        Assert.Equal(own, File.ReadAllText(file + ".before-devicemacro"));
        // A status line of one's own stays.
        File.WriteAllText(file, """{"statusLine":{"type":"command","command":"mine"}}""");
        Assert.False(s.Connect());
        Assert.Equal("mine", (string?)JsonNode.Parse(File.ReadAllText(file))!["statusLine"]!["command"]);
        File.WriteAllText(file, "{ broken");
        Assert.Throws<InvalidOperationException>(() => s.Connect());
        Assert.Equal("{ broken", File.ReadAllText(file));
        Directory.Delete(folder, true);
    }

    [Fact]
    public void Icons_are_found_by_what_they_mean()
    {
        Assert.True(DeckIcons.All.Count > 3000);
        Assert.Contains("microphone-off", DeckIcons.Search("microphone").Select(i => i.Name));
        Assert.Equal("microphone", DeckIcons.Search("microphone")[0].Name);
        Assert.Equal("microphone-off", DeckIcons.Crossed("microphone"));
        Assert.Null(DeckIcons.Crossed("nothing at all"));
    }
}
