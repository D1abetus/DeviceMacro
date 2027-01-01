using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class BatteryTests
{
    [Fact]
    public void Warns_once_at_the_level_and_once_at_half_of_it()
    {
        var w = new BatteryWatch();
        bool At(int percent, bool charging = false) => w.IsNews("mouse", new(percent, charging), 20);
        Assert.False(At(21));
        Assert.True(At(20));
        Assert.False(At(19));
        Assert.False(At(22)); // the level jumps a little
        Assert.False(At(20));
        Assert.False(w.IsNews("mouse", null, 20)); // asleep
        Assert.False(At(18));
        Assert.True(w.IsNews("headset", new(12, false), 20)); // each device by itself
        Assert.True(At(10));
        Assert.False(At(3));
        Assert.False(At(5, true));
        Assert.True(At(5)); // taken off the charger too early
        Assert.False(At(90));
        Assert.True(At(9)); // straight to the lower one, and only once
        Assert.False(At(8));
    }

    [Fact]
    public void Settings_are_kept_and_repaired()
    {
        var c = Config.Fresh();
        Assert.Equal((20, 0), (c.BatteryWarnAt, c.BatteryWarningsOff.Count));
        c.BatteryWarnAt = 30;
        c.BatteryWarningsOff.Add(DeviceIds.Headset);
        c = Config.Parse(c.ToJson());
        Assert.Equal(30, c.BatteryWarnAt);
        Assert.Equal([DeviceIds.Headset], c.BatteryWarningsOff);
        c = Config.Parse("""{"BatteryWarnAt":400,"BatteryWarningsOff":null}""");
        Assert.Equal((50, 0), (c.BatteryWarnAt, c.BatteryWarningsOff.Count));
    }

    [Fact]
    public async Task Old_M705_is_asked_again_while_it_is_used()
    {
        var m = new FakeLogi("", Marathon.Old, place: 4).Register(0x00, 0x10, 0, 0).Register(0x01, 0x02, 0, 0).Register(0x0D, 0x41, 0, 0);
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new MarathonSession(m, player, input, new DeviceSetup(new(), new Dictionary<string, Macro?> { ["Thumb"] = null }));
        s.Start();
        await Wait.Until(() => s.Status.Connected && m.Calls.Count == 4, "M705");
        m.Register(0x0D, 15, 0, 0);
        void Thumb()
        {
            m.Send(0x10, 4, 0x06, 0x20, 0, 0, 0);
            m.Send(0x10, 4, 0x06, 0, 0, 0, 0);
        }
        Thumb();
        await Task.Delay(100);
        Assert.Equal(65, s.Battery!.Percent); // read a moment ago
        long usual = HidppSession.BatteryEvery;
        HidppSession.BatteryEvery = -1;
        try
        {
            Thumb();
            await Wait.Until(() => s.Battery!.Percent == 15, "new charge");
        }
        finally { HidppSession.BatteryEvery = usual; }
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public async Task Home_shows_running_macros_devices_and_batteries()
    {
        File.Delete(Paths.Config);
        var (kb, mouse, headset, input) = (new FakeKeyboard(), new FakeMouse(), new FakeHeadset { Battery = 6 }, new FakeInput());
        using var model = new AppModel(kb, input, mouse: mouse, headset: headset);
        var w = new MainWindow(model);
        w.Show();
        var row = w.GetVisualDescendants().OfType<HomePage>().Single();
        string[] Texts()
        {
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
            return [.. row.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "")];
        }
        Assert.Contains("No macro is running", Texts());
        Assert.Contains("No device is connected", Texts());

        model.Start();
        mouse.Charge(64, 8, 0, 0);
        await Wait.Until(() => Texts() is var t && t.Contains("K95 RGB Platinum") && t.Contains("G502 X PLUS") && t.Contains("64%") && t.Contains("Arctis Nova Pro Wireless") && t.Contains("75%"), "devices and batteries");
        // The keyboard has a cable.
        Assert.Equal(2, row.GetVisualDescendants().OfType<BatteryView>().Count(b => b.IsVisible));
        mouse.Charge(41, 4, 0, 0);
        await Wait.Until(() => Texts().Contains("41%"), "new charge");

        model.Test(new Macro { Id = "a", Name = "Collect ore", Steps = [new() { Kind = StepKind.KeyDown, Key = "KeyA" }, new() { Kind = StepKind.MouseDown, Button = MouseButton.Left }, new() { Kind = StepKind.Wait, Ms = 60_000 }] });
        await Wait.Until(() => Texts() is var t && t.Contains("Collect ore") && t.Contains("0:01"), "running macro");
        Shot(w, "110-home-status");
        (w.Width, w.Height) = (1090, 640);
        Shot(w, "111-home-status-small");
        await Wait.Until(() => input.Log.Contains("+Left"), "held key and button");
        Assert.DoesNotContain("-KeyA", input.Log);
        Press(w.GetVisualDescendants().OfType<EmergencyButton>().Single());
        await Wait.Until(() => Texts().Contains("No macro is running"), "macro ended");
        Assert.Equal(["+KeyA", "+Left", "-Left", "-KeyA"], input.Log);

        kb.Unplug();
        await Wait.Until(() => !Texts().Contains("K95 RGB Platinum"), "keyboard gone");
        model.SetOff(model.Mouse!, true);
        await Wait.Until(() => !Texts().Contains("G502 X PLUS"), "mouse disabled");
        w.Close();
        File.Delete(Paths.Config);
    }

    [AvaloniaFact]
    public async Task Low_batteries_are_told_in_a_window_and_can_be_disabled_for_each_device()
    {
        var (mouse, headset) = (new FakeMouse(), new FakeHeadset { Battery = 6 });
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), mouse: mouse, headset: headset);
        BatteryWindow? shown = null;
        int windows = 0;
        BatteryWindow.Watch(model, w => { shown = w; windows++; w.Closed += (_, _) => shown = null; });
        model.Start();
        var w = new MainWindow(model);
        w.Show();
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Mouse!.Battery != null && model.Headset!.State?.Battery != null && model.Mouse.Status.Connected; }, "devices");
        Assert.Null(shown);

        mouse.Charge(18, 2, 0, 0);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("18%", model.Notice);
        Shot(shown!, "95-low-battery");
        headset.Battery = 1;
        model.Headset!.SetNoise(NoiseControl.Off); // asks for the state again
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return shown!.GetVisualDescendants().OfType<BatteryView>().Count() == 2; }, "second line");
        Shot(shown!, "96-two-low-batteries");
        Assert.Equal(1, windows);

        // The first line is the mouse.
        Click(shown!, "Disable warning");
        Assert.Equal([DeviceIds.G502X], model.Config.BatteryWarningsOff);
        Assert.Single(shown!.GetVisualDescendants().OfType<BatteryView>());
        Click(shown!, "Close");
        Assert.Null(shown);
        mouse.Charge(5, 1, 0, 0);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(shown);

        Press(w.GetVisualDescendants().OfType<Button>().Single(b => ToolTip.GetTip(b) as string == "G502 X PLUS"));
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
        Shot(w, "97-warning-disabled");
        More(w, "device", "Enable battery warning");
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(shown); // still low
        Assert.Empty(model.Config.BatteryWarningsOff);
        Click(shown!, "Close");
        More(w, "device", "Disable battery warning");
        Assert.Equal([DeviceIds.G502X], model.Config.BatteryWarningsOff);
        Press(w.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Arctis Nova Pro Wireless"));
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
        Shot(w, "98-headset-battery");
        More(w, "device", "Disable battery warning");
        Assert.Equal([DeviceIds.G502X, DeviceIds.Headset], model.Config.BatteryWarningsOff);

        OpenPart(w, "Home");
        Click(w, "Settings");
        var tabs = w.GetVisualDescendants().OfType<TabControl>().Single(c => c.Items.OfType<TabItem>().Any(i => i.Header as string == "Battery"));
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(i => i.Header as string == "Battery");
        Dispatcher.UIThread.RunJobs();
        Shot(w, "99-battery-settings");
        w.GetVisualDescendants().OfType<ComboBox>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Battery level").SelectedIndex = 0;
        Assert.Equal(10, model.Config.BatteryWarnAt);
        w.Close();
    }
}
