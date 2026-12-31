using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>Devices of one kind in USB ports, each with its key. One can be moved to another port.</summary>
class FakePlugs<TLink>(string model) where TLink : class
{
    public readonly List<(string Key, Func<TLink?> Open)> Here = [];
    public IReadOnlyList<Unit>? Units() => [.. Here.Select(h => new Unit(h.Key, model))];
    public TLink? Open(out string problem)
    {
        problem = "";
        return null;
    }
    public TLink? Open(string key, out string problem)
    {
        problem = "";
        return Here.FirstOrDefault(h => h.Key == key).Open?.Invoke();
    }
}

sealed class FakeDecks() : FakePlugs<IDeckLink>("Stream Deck MK.2"), IDeckFinder
{
    public FakeDecks With(string key, FakeDeck d) { Here.Add((key, () => d.Open(out _))); return this; }
}
sealed class FakeLaunchpads() : FakePlugs<ILaunchpadLink>("Launchpad X"), ILaunchpadFinder
{
    public FakeLaunchpads With(string key, FakeLaunchpad d) { Here.Add((key, () => d.Open(out _))); return this; }
}
sealed class FakeControllers() : FakePlugs<IBoxLink>("Xbox controller"), IBoxFinder
{
    public FakeControllers With(string key, FakeController d) { Here.Add((key, () => d.Open(out _))); return this; }
}
sealed class FakeKeyboards() : FakePlugs<IKeyboardLink>("K95 RGB Platinum"), IKeyboardFinder
{
    public bool Present => Here.Count > 0;
    public FakeKeyboards With(string key, FakeKeyboard d) { Here.Add((key, () => d.Open(out _))); return this; }
}

public class ManyDevicesTests
{
    public ManyDevicesTests() => File.Delete(Paths.Config);

    static Task Until(Func<bool> done, string what) => Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return done(); }, what, 15);
    static ButtonAction Types(string key) => new() { Kind = ActionKind.Shortcut, Shortcut = [key] };
    static void Save(Action<Config> set)
    {
        var c = Config.Fresh();
        set(c);
        Directory.CreateDirectory(Path.GetDirectoryName(Paths.Config)!);
        c.Save(Paths.Config);
    }

    [AvaloniaFact]
    public async Task Two_Stream_Decks_have_their_own_keys_pages_brightness_and_timers()
    {
        Save(c =>
        {
            c.DeckBrightness = 40;
            c.Current.ButtonsOf(DeviceIds.StreamDeck)["1/0,0"] = Types("KeyA");
            c.Current.ButtonsOf(DeviceIds.StreamDeck)["1/1,0"] = new() { Kind = ActionKind.Counter, Tool = "count" };
            c.DeckTallies["count"] = new(5);
        });
        var (one, two, input) = (new FakeDeck(), new FakeDeck(), new FakeInput());
        using var model = new AppModel(new FakeKeyboard { Present = false }, input, deck: new FakeDecks().With("s1", one).With("s2", two));
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        UiTests.OpenPart(w, "DeviceMacro");
        var decks = () => model.Devices.OfType<DeckSession>().ToList();
        await Until(() => decks().Count(d => d.Status.Connected) == 2, "two decks");
        string second = decks()[1].Device;
        Assert.Equal(["Stream Deck MK.2", "Stream Deck MK.2 2"], w.Pages.OfType<StreamDeckPage>().Select(p => p.Title));

        // The second one starts with a copy.
        foreach (var d in new[] { one, two }) { d.Key(0, true); d.Key(0, false); }
        await Until(() => input.Log.Count(l => l == "-KeyA") == 2 && model.Running.Count == 0, "both type");
        Assert.Equal(40, model.Config.BrightnessOf(second));

        // Then each goes its own way.
        model.Config.SetBrightness(second, 80);
        model.SettingsOf(second).ButtonsOf(second.Split('#')[0])["1/0,0"] = Types("KeyB");
        model.SettingsOf(second).AddDeckPage("More");
        model.Touch();
        Assert.Equal((40, 80), (model.Config.BrightnessOf(DeviceIds.StreamDeck), model.Config.BrightnessOf(second)));
        Assert.Single(model.Profile.DeckPages);
        two.Key(0, true); two.Key(0, false);
        await Until(() => input.Log.Any(l => l.Contains("KeyB")), "own key");
        one.Key(1, true); one.Key(1, false);
        string other = model.SettingsOf(second).ButtonsOf(DeviceIds.StreamDeck)["1/1,0"].Tool!;
        Assert.NotEqual("count", other);
        await Until(() => model.Config.DeckTallies["count"].Value == 6, "counted");
        Assert.False(model.Config.DeckTallies.ContainsKey(other));
        await Until(() => decks()[0].FaceOf(DeckPlace.Parse("1/1,0")!.Value).Text.StartsWith("6") && decks()[1].FaceOf(DeckPlace.Parse("1/1,0")!.Value).Text.StartsWith("0"), "own counters");

        // A page that only the second one has opens there, whatever starts the macro.
        model.Test(new() { Steps = [new() { Kind = StepKind.DeckPage, Page = "2" }] });
        await Until(() => decks()[1].Page == "2", "page");
        Assert.Equal("1", decks()[0].Page);
        UiTests.Shot(w, "111-two-decks");
        w.Close();

        // All of it is there again after a restart.
        var c = Config.Parse(model.Config.ToJson());
        Assert.Equal("KeyB", c.Current.ActionOf(second, "1/0,0")!.Shortcut![0]);
        Assert.Equal(["s1", "s2"], c.Devices.Select(d => d.Key));
    }

    [AvaloniaFact]
    public async Task Two_Launchpads_have_their_own_pads()
    {
        Save(c => c.Current.ButtonsOf(DeviceIds.Launchpad)["1/0,1"] = Types("KeyA"));
        var (one, two, input) = (new FakeLaunchpad(), new FakeLaunchpad(), new FakeInput());
        using var model = new AppModel(new FakeKeyboard { Present = false }, input, launchpad: new FakeLaunchpads().With("s1", one).With("s2", two));
        model.Start();
        var pads = () => model.Devices.OfType<LaunchpadSession>().ToList();
        await Until(() => pads().Count(d => d.Status.Connected) == 2, "two launchpads");
        string second = pads()[1].Device;
        model.SettingsOf(second).ButtonsOf(DeviceIds.Launchpad)["1/0,1"] = Types("KeyB");
        model.SettingsOf(second).SetLook(PadPlace.Parse("1/0,1")!.Value, new() { Color = "#FF0000", Effect = PadEffect.Steady });
        model.Touch();
        await Until(() => two.Light(0, 1).R > 100 && one.Light(0, 1).R != two.Light(0, 1).R, "own color");
        two.Down(0, 1); two.Up(0, 1);
        await Until(() => input.Log.Any(l => l.Contains("KeyB")), "own pad");
        Assert.DoesNotContain(input.Log, l => l.Contains("KeyA"));
        one.Down(0, 1); one.Up(0, 1);
        await Until(() => input.Log.Any(l => l.Contains("KeyA")), "the first one's");
    }

    /// <summary>Pads pressed while it starts again would be lost.</summary>
    [Fact]
    public async Task A_device_that_is_connecting_is_not_started_again()
    {
        var pad = new FakeLaunchpad();
        LaunchpadSession? s = null;
        var finder = new Opening(() => { ((IDeviceSession)s!).LookNow(); return pad.Open(out _); });
        using (s = new(finder, new MacroPlayer(new FakeInput()), Config.Fresh().LaunchpadSetup()))
        {
            s.Start();
            await Wait.Until(() => s.Status.Connected, "launchpad");
            await Task.Delay(200);
            Assert.Equal(1, pad.Opens);
        }
    }

    sealed class Opening(Func<ILaunchpadLink?> open) : ILaunchpadFinder
    {
        public ILaunchpadLink? Open(out string problem)
        {
            problem = "";
            return open();
        }
    }

    [Fact]
    public async Task Looking_for_a_device_that_is_just_connecting_does_not_connect_it_again()
    {
        var pad = new FakeLaunchpad();
        using var player = new MacroPlayer(new FakeInput());
        using var session = new LaunchpadSession(pad, player, Config.Fresh().LaunchpadSetup());
        session.Start();
        await Wait.Until(() => !pad.Sent.IsEmpty, "started");
        ((IDeviceSession)session).LookNow();
        await Wait.Until(() => session.Status.Connected && pad.Lights.Count > 0, "lights");
        await Task.Delay(700);
        Assert.Equal((1, 0), (pad.Opens, pad.Disposals));
    }

    [AvaloniaFact]
    public async Task Two_controllers_and_two_keyboards_have_their_own_macros()
    {
        Save(c =>
        {
            c.Current.ButtonsOf(DeviceIds.Controller)["Cross"] = Types("KeyA");
            c.Current.Lighting.BaseColor = "#112233";
        });
        var (one, two, input) = (new FakeController(ControllerKind.Xbox), new FakeController(ControllerKind.Xbox), new FakeInput());
        using var model = new AppModel(new FakeKeyboards().With("k1", new()).With("k2", new()), input, controller: new FakeControllers().With("@xbox 0", one).With("@xbox 1", two));
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        await Until(() => model.Devices.Count(d => d.Status.Connected) == 4, "all");
        string pad = model.Devices.OfType<ControllerSession>().Last().Device, keys = model.Devices.OfType<KeyboardSession>().Last().Device;
        model.SettingsOf(pad).ButtonsOf(DeviceIds.Controller)["Cross"] = Types("KeyB");
        Assert.Equal("#112233", model.SettingsOf(keys).Lighting.BaseColor);
        model.SettingsOf(keys).Lighting.BaseColor = "#FFFFFF";
        model.Touch();
        Assert.Equal("#112233", model.Profile.Lighting.BaseColor);
        Assert.Equal("#FFFFFF", model.Config.SetupFor(keys).Lighting.BaseColor);
        foreach (var c in new[] { two, one })
        {
            c.Hold();
            c.Hold(GamepadButton.Cross);
            c.Hold();
        }
        await Until(() => input.Log.Any(l => l.Contains("KeyA")) && input.Log.Any(l => l.Contains("KeyB")), "each its own");
        w.Close();
    }

    [Fact]
    public async Task A_device_without_a_number_of_its_own_keeps_its_settings_in_another_port()
    {
        var plugs = new FakeControllers().With("@port1", new(ControllerKind.Xbox));
        using var hub = new UnitHub<IBoxLink>(plugs, "pad");
        var log = new System.Collections.Concurrent.ConcurrentQueue<string>();
        hub.Ready += id => log.Enqueue($"ready {id}");
        hub.Moved += (id, key) => log.Enqueue($"moved {id} {key}");
        hub.Found += (key, _) => log.Enqueue($"found {key}");
        hub.Bind("@port1", "pad", "Xbox controller");
        hub.Start();
        await Wait.Until(() => log.Contains("ready pad"), "known");
        plugs.Here[0] = ("@port2", plugs.Here[0].Open);
        hub.LookNow();
        await Wait.Until(() => log.Contains("moved pad @port2"), "moved");
        // One more at the same time is another one.
        plugs.With("@port1", new(ControllerKind.Xbox));
        hub.LookNow();
        await Wait.Until(() => log.Contains("found @port1"), "second");
        hub.Bind("@port1", "pad#2", "Xbox controller");
        await Wait.Until(() => log.Contains("ready pad#2"), "second is known");
        Assert.NotNull(hub.Open("pad#2", out _));
    }

    [Fact]
    public async Task A_device_with_a_number_of_its_own_is_never_taken_for_another()
    {
        var plugs = new FakeDecks().With("serial2", new());
        using var hub = new UnitHub<IDeckLink>(plugs, "deck");
        string found = "";
        hub.Found += (key, _) => found = key;
        hub.Bind("serial1", "deck", "Stream Deck MK.2");
        hub.Start();
        await Wait.Until(() => found == "serial2", "new");
        Assert.Null(hub.Open("deck", out _));
    }

    [Theory]
    [InlineData("a1b2c3d4-0000-5000-8000-000000000001", "a1b2c3d4-0000-5000-8000-000000000001")]
    [InlineData("a1b2c3d4-0000-1000-8000-000000000001", "@a1b2c3d4-0000-1000-8000-000000000001")]
    [InlineData("00000000-0000-0000-ffff-a0b1c2d3e4f5", "bt:a0b1c2d3e4f5")]
    public void Keys_tell_whether_they_belong_to_the_device_or_to_its_place(string container, string key) => Assert.Equal(key, Containers.KeyOf(new Guid(container)));

    [Fact]
    public void A_PlayStation_controller_is_the_same_on_its_cable_and_over_Bluetooth()
    {
        Assert.Equal("bt:a0b1c2d3e4f5", Containers.Address(Controllers.ReadAddress([9, 0xF5, 0xE4, 0xD3, 0xC2, 0xB1, 0xA0, 8])!));
        Assert.Null(Controllers.ReadAddress(new byte[20]));
        Assert.Equal(@"hid\vid_046d&pid_c547&mi_02&col01\8&1a2b3c&0&0000", Containers.InstanceOf(@"\\?\hid#vid_046d&pid_c547&mi_02&col01#8&1a2b3c&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}"));
    }

    [AvaloniaFact]
    public async Task Two_old_M705_and_two_MX_Masters_and_two_G915_work_at_once()
    {
        static FakeLogi M705(string serial, string plug) =>
            new FakeLogi("", Marathon.Old, product: 0xC52B) { Plug = plug, Serial = serial, NoExtraButtons = true }.Register(0x00, 0x10, 0, 0).Register(0x01, 0x02, 0, 0).Register(0x0D, 0x41, 0, 0);
        static FakeLogi Mx(string unit, string plug)
        {
            var m = new FakeLogi("MX Master 3S", 0, receiver: false, product: 0xB034) { Plug = plug, Unit = unit };
            return m.With(0x0005, (_, _) => null).With(0x0003, (_, _) => [1, .. Convert.FromHexString(unit)]).With(0x1B04, (f, _) => f == 0 ? [0] : null);
        }
        static FakeLogi G915(string unit, string plug)
        {
            var m = new FakeLogi("G915 KEYBOARD", 0x407C, product: 0xC541) { Plug = plug, Unit = unit };
            return m.With(0x0005, (_, _) => null).With(0x0003, (_, _) => [1, .. Convert.FromHexString(unit)]).With(0x8010, (f, _) => f == 0 ? [5] : []).With(0x8020, (_, _) => [3]);
        }
        using var model = new AppModel(new FakeKeyboard { Present = false }, new FakeInput(), marathon: new FakePorts(M705("AAAA0001", "a"), M705("AAAA0002", "b")),
            mx: new FakePorts(Mx("BBBB0001", "a"), Mx("BBBB0002", "b")), logiKeys: new FakePorts(G915("CCCC0001", "a"), G915("CCCC0002", "b")));
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        await Until(() => model.Devices.Count(d => d.Status.Connected) == 6, "all");
        Assert.Equal(["M705", "M705 2"], w.Pages.OfType<MarathonPage>().Select(p => p.Title));
        Assert.Equal(["AAAA0001", "AAAA0002", "BBBB0001", "BBBB0002", "CCCC0001", "CCCC0002"], model.Config.Devices.Select(d => d.Key).Order());
        var second = model.Devices.OfType<MxSession>().Last().Device;
        model.SettingsOf(second).MxDpi = 1600;
        Assert.Equal((null, 1600), (model.Config.SetupFor(DeviceIds.MxMaster4).Dpi, model.Config.SetupFor(second).Dpi));
        w.Close();
    }
}
