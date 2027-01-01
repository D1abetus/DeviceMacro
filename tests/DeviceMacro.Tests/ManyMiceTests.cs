using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>Several receivers and cables in one computer.</summary>
sealed class FakePorts(params FakeLogi[] all) : IMouseFinder
{
    public List<FakeLogi> All = [.. all];
    public int Opened;
    public bool CablePresent => All.Any(m => m.Plugged && !m.IsReceiver);
    public IReadOnlyList<IHidppLink> Open(out string problem)
    {
        problem = "";
        Opened++;
        return [.. All.Where(m => m.Plugged).OrderBy(m => m.IsReceiver)];
    }
    public IReadOnlyCollection<(int Product, string Plug)> Look() => [.. All.Where(m => m.Plugged).Select(m => (m.Product, m.Plug))];
}

public class ManyMiceTests
{
    const string Buttons = LogitechTests.G502;
    static FakeLogi With(FakeLogi m, string? unit)
    {
        m.Unit = unit;
        return m;
    }
    static FakeLogi Lightspeed(string? unit = "11111111", string plug = "a") => With(FakeLogi.Mouse("G502 LIGHTSPEED Wireless Gaming Mouse", 0x407F, Buttons, product: 0xC539, plug: plug), unit);
    static FakeLogi Plus(string? unit = "22222222", string plug = "b") => With(FakeLogi.Mouse("G502 X PLUS", 0x4099, Buttons, product: 0xC547, plug: plug), unit);
    static FakeLogi PlusCable(string? unit = "22222222", string plug = "c") => With(FakeLogi.Mouse("G502 X PLUS", 0, Buttons, receiver: false, product: G502X.PlusCable, plug: plug), unit);

    static void OldSettings()
    {
        var c = Config.Fresh();
        c.Macros.Add(new() { Id = "old", Name = "Old", Steps = [new() { Kind = StepKind.Text, Text = "old" }] });
        c.Macros.Add(new() { Id = "new", Name = "New", Steps = [new() { Kind = StepKind.Text, Text = "new" }] });
        c.Current.ButtonsOf(DeviceIds.G502X)["Back"] = new() { Kind = ActionKind.Macro, MacroId = "old" };
        c.Current.Mouse = new() { Dpi = [500, 1000], DpiStart = 500, DpiShift = 200 };
        c.Current.Programs.Add(new() { Program = "game", Parts = [DeviceIds.G502X] });
        Directory.CreateDirectory(Path.GetDirectoryName(Paths.Config)!);
        c.Save(Paths.Config);
    }

    static Task Here(AppModel model, int count) => Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Mice.Count(m => m.Status.Connected) == count; }, $"{count} mice", 15);
    static MouseSession Of(AppModel model, string name) => model.Mice.Single(m => model.NameOf(m.Device) == name);
    static void Press(FakeLogi m, int bit)
    {
        m.Buttons(1 << bit);
        m.Buttons(0);
    }

    [AvaloniaFact]
    public async Task Two_gaming_mice_work_at_once_and_each_keeps_the_old_settings_as_its_own()
    {
        OldSettings();
        var (light, plus, input) = (Lightspeed(), Plus(), new FakeInput());
        string lightId, plusId;
        using (var model = new AppModel(new FakeKeyboard { Present = false }, input, null, new FakePorts(light, plus)))
        {
            var w = new MainWindow(model);
            w.Show();
            model.Start();
            UiTests.OpenPart(w, "DeviceMacro");
            await Here(model, 2);
            Assert.Equal(["G502 LIGHTSPEED", "G502 X PLUS"], w.Mice.Select(m => m.Title));
            List<Button> tabs = [];
            // The window hears of the second mouse a moment after the model.
            await Wait.Until(() =>
            {
                Dispatcher.UIThread.RunJobs();
                tabs = [.. w.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && w.Mice.Any(m => m.Title == ToolTip.GetTip(b) as string))];
                return tabs.Count == 2;
            }, "the tabs of both mice");
            Assert.All(tabs, t => Assert.DoesNotContain(t.GetVisualDescendants().OfType<TextBlock>(), b => b.IsVisible && b.Text?.Contains("G502") == true)); // the name is only in the tooltip
            (lightId, plusId) = (Of(model, "G502 LIGHTSPEED").Device, Of(model, "G502 X PLUS").Device);
            Assert.NotEqual(lightId, plusId);

            // Both start with what the shared settings were.
            Press(light, 3);
            await Wait.Until(() => input.Log.Count(l => l == "text:old") == 1, "first");
            Press(plus, 3);
            await Wait.Until(() => input.Log.Count(l => l == "text:old") == 2, "second");
            foreach (string id in new[] { lightId, plusId }) Assert.Equal([500, 1000], model.Profile.SettingsOf(id).Mouse!.Dpi);
            Assert.Equal([lightId, plusId], model.Profile.Programs[0].Parts!);

            // From now on a change is for one of them only.
            model.Profile.ButtonsOf(plusId)["Back"] = new() { Kind = ActionKind.Macro, MacroId = "new" };
            model.Profile.SettingsOf(plusId).Mouse = new() { Dpi = [700], DpiStart = 700, DpiShift = 200 };
            model.Touch();
            await Wait.Until(() => plus.Calls.Contains("dpi 700"), "speed");
            Press(plus, 3);
            await Wait.Until(() => input.Log.Contains("text:new"), "own macro");
            Press(light, 3);
            await Wait.Until(() => input.Log.Count(l => l == "text:old") == 3, "still the old one");
            Assert.DoesNotContain("dpi 700", light.Calls);
            UiTests.Shot(w, "110-two-mice");

            // Losing one does nothing to the other.
            plus.Unplug();
            await Here(model, 1);
            Assert.True(Of(model, "G502 LIGHTSPEED").Status.Connected);
            w.Close();
        }

        // After a restart each finds its own settings, also when they are found in another order.
        plus.Plugged = true;
        using var again = new AppModel(new FakeKeyboard { Present = false }, input, null, new FakePorts(plus, light));
        again.Start();
        await Here(again, 2);
        Assert.Equal((lightId, plusId), (Of(again, "G502 LIGHTSPEED").Device, Of(again, "G502 X PLUS").Device));
        Assert.Equal(2, again.Config.Devices.Count);
        Press(plus, 3);
        await Wait.Until(() => input.Log.Count(l => l == "text:new") == 2, "own macro again");
    }

    [AvaloniaFact]
    public async Task Two_of_the_same_model_are_told_apart_also_in_each_others_plugs()
    {
        File.Delete(Paths.Config);
        var (one, two, input) = (Plus("AAAAAAAA", "x"), Plus("BBBBBBBB", "y"), new FakeInput());
        string first, second;
        using (var model = new AppModel(new FakeKeyboard { Present = false }, input, null, new FakePorts(one, two)))
        {
            model.Start();
            await Here(model, 2);
            Assert.Equal(["G502 X PLUS", "G502 X PLUS 2"], model.Config.Devices.Select(d => d.Name));
            (first, second) = (model.Config.Devices[0].Id, model.Config.Devices[1].Id);
            Assert.Equal(["AAAAAAAA", "BBBBBBBB"], model.Config.Devices.Select(d => d.Key));
            model.Profile.ButtonsOf(second)["Back"] = new() { Kind = ActionKind.Shortcut, Shortcut = ["KeyB"] };
            model.Touch();
        }
        var (swapped, other) = (Plus("AAAAAAAA", "y"), Plus("BBBBBBBB", "x"));
        using var again = new AppModel(new FakeKeyboard { Present = false }, input, null, new FakePorts(other, swapped));
        again.Start();
        await Here(again, 2);
        Assert.Equal(2, again.Config.Devices.Count);
        Assert.Contains("map 1,2,3,0,5,0,0,0,0,0,0", other.Calls);
        Assert.DoesNotContain("map 1,2,3,0,5,0,0,0,0,0,0", swapped.Calls);
    }

    [AvaloniaFact]
    public async Task Without_numbers_of_their_own_the_plug_tells_them_apart()
    {
        File.Delete(Paths.Config);
        for (int run = 0; run < 2; run++)
        {
            FakeLogi[] both = [Plus(null, "x"), Plus(null, "y")];
            if (run == 1) Array.Reverse(both);
            using var model = new AppModel(new FakeKeyboard { Present = false }, new FakeInput(), null, new FakePorts(both));
            model.Start();
            await Here(model, 2);
            Assert.Equal(["G502 X PLUS", "G502 X PLUS@y/1"], model.Config.Devices.Select(d => d.Key));
        }
    }

    [AvaloniaTheory, InlineData("22222222"), InlineData(null)]
    public async Task A_cable_takes_over_from_the_receiver_for_its_own_mouse_only(string? unit)
    {
        File.Delete(Paths.Config);
        var (light, plus, cable) = (Lightspeed(), Plus(unit), PlusCable(unit));
        cable.Plugged = false;
        using var model = new AppModel(new FakeKeyboard { Present = false }, new FakeInput(), null, new FakePorts(light, plus, cable));
        model.Start();
        await Here(model, 2);
        await Task.Delay(300);
        int before = light.Calls.Count;
        cable.Plugged = true;
        plus.Asleep = true;
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Of(model, "G502 X PLUS").Status.Text == "G502 X PLUS, cable"; }, "cable", 15);
        Assert.Equal(2, model.Mice.Count);
        plus.Asleep = false;
        cable.Unplug();
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Of(model, "G502 X PLUS").Status.Text == "G502 X PLUS, wireless"; }, "wireless", 15);
        Assert.Equal(before, light.Calls.Count); // the other mouse noticed nothing
    }

    [AvaloniaFact]
    public async Task A_sleeping_mouse_is_known_by_its_receiver_and_a_new_one_waits_until_it_wakes_up()
    {
        File.Delete(Paths.Config);
        var (light, plus) = (Lightspeed(), Plus());
        (plus.Serial, plus.Asleep) = (plus.Unit, true);
        var ports = new FakePorts(light, plus);
        using (var model = new AppModel(new FakeKeyboard { Present = false }, new FakeInput(), null, ports))
        {
            model.Start();
            await Here(model, 1);
            Assert.Single(model.Mice);
            plus.Asleep = false;
            await Here(model, 2);
            // Nothing is opened again and again when all are known.
            await Task.Delay(500);
            int opened = ports.Opened;
            await Task.Delay(4000);
            Assert.Equal(opened, ports.Opened);
        }
        plus.Asleep = true;
        using var again = new AppModel(new FakeKeyboard { Present = false }, new FakeInput(), null, new FakePorts(light, plus));
        again.Start();
        await Here(again, 1);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return again.Mice.Count == 2 && Of(again, "G502 X PLUS").Status.Text.Contains("asleep"); }, "asleep", 15);
    }

    [AvaloniaFact]
    public async Task A_speed_step_changes_only_the_mouse_that_started_it()
    {
        File.Delete(Paths.Config);
        var (light, plus) = (Lightspeed(), Plus());
        using var model = new AppModel(new FakeKeyboard { Present = false }, new FakeInput(), null, new FakePorts(light, plus));
        model.Start();
        await Here(model, 2);
        model.Profile.ButtonsOf(Of(model, "G502 X PLUS").Device)["Back"] = new() { Kind = ActionKind.Step, Step = new() { Kind = StepKind.MouseDpi, Count = 1234 } };
        model.Touch();
        await Wait.Until(() => plus.Calls.Any(c => c.StartsWith("map 1,2,3,0")), "set up");
        Press(plus, 3);
        await Wait.Until(() => plus.Calls.Contains("dpi 1234"), "speed");
        Assert.DoesNotContain("dpi 1234", light.Calls);
    }

    [AvaloniaFact]
    public async Task Each_mouse_has_its_own_profile()
    {
        File.Delete(Paths.Config);
        var (light, plus, input) = (Lightspeed(), Plus(), new FakeInput());
        using var model = new AppModel(new FakeKeyboard { Present = false }, input, null, new FakePorts(light, plus));
        model.Start();
        await Here(model, 2);
        string[] ids = [Of(model, "G502 LIGHTSPEED").Device, Of(model, "G502 X PLUS").Device];
        model.AddProfile(null, ids[1]);
        Assert.Equal(["Default", "New profile"], ids.Select(id => model.ProfileOf(id).Name));
        for (int i = 0; i < 2; i++) model.ProfileOf(ids[i]).ButtonsOf(ids[i])["Back"] = new() { Kind = ActionKind.Key, Key = i == 0 ? "KeyA" : "KeyB" };
        model.Touch();
        await Wait.Until(() => light.Calls.Any(c => c.StartsWith("map 1,2,3,0")) && plus.Calls.Any(c => c.StartsWith("map 1,2,3,0")), "set up");
        Press(light, 3);
        Press(plus, 3);
        await Wait.Until(() => input.Log.Count(l => l is "+KeyA" or "+KeyB") == 2, "own keys");
        model.Select(0, ids[1]);
        Assert.All(ids, id => Assert.Equal("Default", model.ProfileOf(id).Name));
        model.Select(1, DeviceIds.Sound);
        Assert.All(ids, id => Assert.Equal("Default", model.ProfileOf(id).Name));
        // The profile button of a mouse changes only that mouse. It works while any button is set.
        // Without a set button it goes back to its own memory. Two changes at once would leave it as it was, with nothing to send.
        await Wait.Until(() => plus.Calls.Contains("mode 1"), "its own memory");
        plus.Calls.Clear();
        model.Select(1);
        await Wait.Until(() => plus.Calls.Any(c => c.StartsWith("map 1,2,3,0")), "set up again");
        Press(plus, 8);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.ProfileOf(ids[1]).Name == "Default"; }, "profile button");
        Assert.Equal("New profile", model.ProfileOf(ids[0]).Name);
    }
}
