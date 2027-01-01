using System.Collections.Concurrent;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>A base station with two parts, of which only the second answers.</summary>
sealed class FakeHeadset : IHeadsetFinder, IHeadsetLink
{
    readonly ConcurrentQueue<string> _sent = new();
    public volatile bool Plugged = true, On = true, Silent;
    public volatile int Opened;
    public byte Noise, Transparency = 5, Battery = 8, Spare = 4;

    /// <summary>The commands without the questions, as hex without the zeros at the end.</summary>
    public string[] Sent => [.. _sent];
    public string Name => "Arctis Nova Pro Wireless";
    public int Parts => 2;
    public event Action<byte[]>? Report;
    public event Action? Lost;

    public IHeadsetLink? Open(out string problem)
    {
        problem = "";
        if (!Plugged) return null;
        Opened++;
        return this;
    }

    public void Start() { }

    public void Write(int part, byte[] r)
    {
        Assert.Equal((64, 6), (r.Length, r[0]));
        if (part == 0) return;
        if (r[1] == 0xB0)
        {
            if (Silent) return;
            var a = new byte[64];
            (a[0], a[1], a[6], a[7], a[8], a[10], a[15]) = (6, 0xB0, Battery, Spare, Transparency, Noise, (byte)(On ? 8 : 1));
            Report?.Invoke(a);
            return;
        }
        _sent.Enqueue(Convert.ToHexString(r.AsSpan(1, r[1] == 0x33 ? 11 : 2)));
        if (r[1] == 0xBD) Noise = r[2];
        if (r[1] == 0xB9) Transparency = r[2];
    }

    public void Tell(byte what, byte value) => Report?.Invoke([7, what, value, 0]);
    public void Unplug() { Plugged = false; Lost?.Invoke(); }
    public void Dispose() { Report = null; Lost = null; Opened--; }
}

public class HeadsetTests
{
    static async Task<HeadsetSession> Connect(FakeHeadset h, HeadsetSettings? s = null)
    {
        var session = new HeadsetSession(h, s);
        session.Start();
        await Wait.Until(() => session.Status.Connected, "headset");
        return session;
    }

    [Fact]
    public async Task It_finds_the_part_that_answers_and_changes_nothing_by_itself()
    {
        var h = new FakeHeadset();
        using var s = await Connect(h);
        Assert.Equal(new HeadsetState(true, new(100, false), new(50, false), NoiseControl.Off, 5), s.State);
        await Task.Delay(100);
        Assert.Empty(h.Sent);
    }

    [Fact]
    public async Task Only_changed_settings_are_sent_and_a_macro_keeps_its_change()
    {
        var h = new FakeHeadset();
        using var s = await Connect(h, new() { Equalizer = 1, Sidetone = 2 });
        await Wait.Until(() => h.Sent.Length == 2, "settings");
        Assert.Equal(["2E01", "3902"], h.Sent);
        s.Change(HeadsetChange.Equalizer, HeadsetSession.Next);
        await Wait.Until(() => h.Sent.Length == 3, "macro");
        s.SetUp(new() { Equalizer = 1, Sidetone = 2, Microphone = 7 });
        await Wait.Until(() => h.Sent.Length == 4, "microphone");
        s.SetUp(new() { Equalizer = NovaPro.Custom, Bands = [-20, 20, 0, 0, 0, 0, 0, 0, 0, 1] });
        await Wait.Until(() => h.Sent.Length == 6, "bands");
        Assert.Equal(["2E02", "3707", "2E04", "3300281414141414141415"], h.Sent[2..]);
    }

    [Fact]
    public async Task Noise_control_steps_on_and_the_headsets_own_button_is_noticed()
    {
        var h = new FakeHeadset();
        using var s = await Connect(h);
        foreach (var wanted in new[] { NoiseControl.Transparency, NoiseControl.Cancelling, NoiseControl.Off })
        {
            s.Change(HeadsetChange.Noise, HeadsetSession.Next);
            await Wait.Until(() => s.State?.Noise == wanted, $"{wanted}");
        }
        h.Noise = 2;
        h.Tell(0xBD, 2);
        await Wait.Until(() => s.State?.Noise == NoiseControl.Cancelling, "button");
    }

    [Fact]
    public async Task Switched_off_it_waits_and_gets_its_settings_again()
    {
        var h = new FakeHeadset();
        using var s = await Connect(h, new() { Light = 3 });
        await Wait.Until(() => h.Sent.Length == 1, "light");
        h.On = false;
        h.Tell(0xB5, 0);
        await Wait.Until(() => !s.Status.Connected, "off");
        Assert.True(s.Status.Present);
        Assert.Throws<InvalidOperationException>(() => s.Change(HeadsetChange.Noise, 1));
        h.On = true;
        h.Tell(0xB5, 0);
        await Wait.Until(() => h.Sent.Length == 2, "light again");
        h.Unplug();
        await Wait.Until(() => !s.Status.Present, "unplugged");
        await Wait.Until(() => s.State == null, "state cleared"); // a moment after the status
    }

    [Fact]
    public async Task A_silent_base_station_is_explained()
    {
        using var s = new HeadsetSession(new FakeHeadset { Silent = true }, null);
        s.Start();
        await Wait.Until(() => s.Status.Text.Contains("does not answer"), "explanation");
    }

    /// <summary>Disabling gives each device back and closes it, and enabling takes it into use with the same buttons.</summary>
    [Fact]
    public async Task Every_device_can_be_disabled_and_enabled()
    {
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var setup = new DeviceSetup(new(), new Dictionary<string, Macro?> { ["Back"] = null });
        var headset = new FakeHeadset();
        var mx = new FakeMx();
        using var a = new HeadsetSession(headset, null);
        using var b = new MxSession(mx, player, input, setup);
        using var c = new KeyboardSession(new FakeKeyboard(), player, DeviceSetup.Empty);
        using var d = new LaunchpadSession(new FakeLaunchpad(), player, Config.Fresh().LaunchpadSetup());
        using var e = new MouseSession(new FakeMouse(), player, input, setup);
        using var f = new DeckSession(new FakeDeck(), new DeckPainter(), player, Config.Fresh().DeckSetup(id => id));
        f.Start(); a.Start(); b.Start(); c.Start(); d.Start(); e.Start();
        IDeviceSession[] all = [a, b, c, d, e, f];
        for (int round = 0; round < 2; round++)
        {
            foreach (var s in all) await Wait.Until(() => s.Status.Connected, s.Device);
            await Wait.Until(() => mx.Taken.Any(t => t.Value), "button taken");
            foreach (var s in all) s.Off = true;
            foreach (var s in all) await Wait.Until(() => s.Status == new SessionStatus(false, SessionStatus.OffText, true), $"{s.Device} off");
            Assert.DoesNotContain(true, mx.Taken.Values);
            Assert.Equal(0, headset.Opened);
            foreach (var s in all) s.Off = false;
        }
    }

    [Fact]
    public void Broken_settings_are_repaired()
    {
        var c = Config.Parse("""{"DevicesOff":null,"Profiles":[{"Headset":{"Equalizer":9,"Bands":[1,2],"Microphone":0,"Light":50}}]}""");
        var h = c.Current.Headset!;
        Assert.Equal((4, null, 1, 10), (h.Equalizer, h.Bands, h.Microphone, h.Light));
        Assert.Empty(c.DevicesOff);
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public async Task Headset_has_a_page_and_every_tab_can_be_disabled()
    {
        var h = new FakeHeadset { Battery = 6, Noise = 2 };
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), headset: h);
        model.Start();
        var w = new MainWindow(model);
        w.Show();
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Headset!.Status.Connected && model.Session.Status.Connected; }, "devices");
        Button? Tab() => w.GetVisualDescendants().OfType<Button>().SingleOrDefault(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Arctis Nova Pro Wireless");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); return Tab() != null; }, "tab");
        Press(Tab()!);
        var page = w.Headset!;
        Assert.True(page.IsEffectivelyVisible);
        Assert.Equal(("75%", "50%"), (page.Battery.Text, page.Spare.Text));
        Click(w, "Transparency");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Headset!.State?.Noise == NoiseControl.Transparency; }, "noise control");
        var preset = page.GetVisualDescendants().OfType<ComboBox>().First();
        preset.SelectedIndex = NovaPro.Custom + 1;
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
        var bars = page.GetVisualDescendants().OfType<Slider>().Where(s => s.Orientation == Avalonia.Layout.Orientation.Vertical).ToList();
        Assert.Equal(NovaPro.BandCount, bars.Count);
        (bars[0].Value, bars[1].Value) = (8, 5);
        Assert.Equal([8, 5, 0, 0, 0, 0, 0, 0, 0, 0], model.Profile.Headset!.Bands!);
        await Wait.Until(() => h.Sent.LastOrDefault() == "331C1914141414141414" + "14", "bands");
        Shot(w, "80-headset");

        More(w, "device", "Disable");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return h.Opened == 0; }, "let go");
        Assert.Equal(["novapro"], model.Config.DevicesOff);
        Assert.True(page.IsEffectivelyVisible);
        Shot(w, "81-disabled");
        Assert.True(model.Session.Status.Connected);
        More(w, "device", "Enable");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Headset!.Status.Connected; }, "back");
        Assert.Empty(model.Config.DevicesOff);
        w.Close();
    }

    [AvaloniaFact]
    public void Headset_step_has_words_and_settings()
    {
        using var model = new AppModel(new FakeKeyboard(), new FakeInput());
        var step = new MacroStep { Kind = StepKind.Headset, Headset = HeadsetChange.Noise, Count = 2 };
        Assert.Equal("Headset: noise control to noise cancelling", MacroText.Describe(step));
        var d = new StepDialog(model, step, "Change a headset setting");
        d.Show();
        d.GetVisualDescendants().OfType<ComboBox>().First().SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Shot(d, "82-headset-step");
        Assert.Equal((HeadsetChange.Equalizer, HeadsetSession.Next), (d.Step.Headset, d.Step.Count));
        Assert.Equal("Headset: equalizer to the next one", MacroText.Describe(d.Step));
        d.Close();
    }
}
