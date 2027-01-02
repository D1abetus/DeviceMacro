using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class PanelTests
{
    static Macro Text(string t) => new() { Steps = [new() { Kind = StepKind.Text, Text = t }] };
    public static TheoryData<string> Names => [.. Panels.Models.Select(m => m.Name)];

    static byte[] Rest(PanelModel m)
    {
        var r = new byte[Math.Max(m.Length, 33)];
        r[0] = m.Report;
        if (m.StickAt > 0) (r[m.StickAt], r[m.StickAt + 1]) = (128, 128);
        return r;
    }

    static byte[] With(PanelModel m, params (int At, int Value)[] bytes)
    {
        var r = Rest(m);
        foreach (var (at, value) in bytes) r[at] = (byte)value;
        return r;
    }

    /// <summary>The pedal tells its buttons by its own description, and the others are read by the places of their bits.</summary>
    static FakeBox Box(PanelModel m) => m.Way == PanelWay.Described
        ? new(Sticks.Code(m.Vendor, m.Products[0]), BoxTests.Describe("05 01 09 04 A1 01 05 09 19 01 29 03 15 00 25 01 75 01 95 03 81 02 75 05 95 01 81 03 75 08 95 01 81 03 C0"))
        : new(Sticks.Code(m.Vendor, m.Products[0]), new PanelReader(m).Read);

    [Fact]
    public void Each_product_button_and_bit_is_told_only_once()
    {
        var products = Panels.Models.SelectMany(m => m.Products.Select(p => (m.Vendor, p))).ToList();
        Assert.Equal(products.Count, products.Distinct().Count());
        Assert.All(products, p => Assert.True(DeviceScan.IsSupported(p.Vendor, p.p) && !DeviceScan.IsTested(p.Vendor, p.p)));
        Assert.All(Panels.Models, m =>
        {
            Assert.Equal(m.Keys.Count, m.Keys.Select(k => k.Id).Distinct().Count());
            Assert.Equal(m.Keys.Count, m.Keys.Select(k => (k.Byte, k.Mask)).Distinct().Count());
            Assert.All(m.Keys, k => Assert.True(k.Byte > 0 && k.Byte < m.Length && System.Numerics.BitOperations.IsPow2(k.Mask)));
            // No key shares its byte with something that turns.
            Assert.DoesNotContain(m.Keys, k => k.Byte == m.Jog || k.Byte == m.Spin || k.Byte == m.Ring || m.StickAt > 0 && (k.Byte == m.StickAt || k.Byte == m.StickAt + 1));
            Assert.Same(m, Panels.Of(m.Name));
        });
    }

    [Theory, InlineData("Logitech G15", 18), InlineData("Logitech G510", 18), InlineData("Logitech G710+", 6), InlineData("Logitech G13", 22), InlineData("X-keys XK-24", 24), InlineData("X-keys XK-60", 80),
        InlineData("X-keys XK-68 Joystick", 68), InlineData("X-keys XK-68 Jog and Shuttle", 68), InlineData("X-keys XKE-124 T-bar", 124), InlineData("Contour ShuttlePRO v2", 15), InlineData("Contour ShuttleXpress", 5)]
    public void Models_have_as_many_keys_as_they_should(string name, int count) =>
        Assert.Equal(count, Panels.Of(name)!.Keys.Count(k => k.Id.StartsWith("Button") || k.Id[0] == 'G'));

    [Theory, MemberData(nameof(Names))]
    public async Task Everything_on_it_runs_its_macro(string name)
    {
        var m = Panels.Of(name)!;
        var box = Box(m);
        string[] all = [.. m.Keys.Select(k => k.Id), .. m.Turns.Select(t => t.Id)];
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new PanelSession(box, player, new(new(), all.ToDictionary(i => i, i => (Macro?)Text(i))));
        s.Start();
        await Wait.Until(() => s.Status.Connected, "device");
        Assert.Equal(name, s.Status.Text);
        box.Say(Rest(m));
        var expected = new List<string>();
        async Task Try(string id, byte[] report, byte[]? after = null)
        {
            box.Say(report);
            box.Say(after ?? Rest(m));
            expected.Add("text:" + id);
            await Wait.Until(() => input.Log.Count >= expected.Count, id);
        }
        foreach (var k in m.Keys) await Try(k.Id, With(m, (k.Byte, k.Mask)));
        if (m.Spin > 0)
        {
            await Try("WheelRight", With(m, (m.Spin, 1)));
            await Try("WheelLeft", With(m, (m.Spin, 0xFF)));
        }
        if (m.Jog > 0)
        {
            // It counts on from 255 to 0.
            box.Say(With(m, (m.Jog, 0)));
            await Try("WheelLeft", With(m, (m.Jog, 255)), With(m, (m.Jog, 255)));
            await Try("WheelRight", With(m, (m.Jog, 0)));
        }
        if (m.Ring > 0)
        {
            await Try("RingRight", With(m, (m.Ring, 3)));
            await Try("RingLeft", With(m, (m.Ring, 0x100 - 7)));
        }
        if (m.StickAt > 0)
        {
            box.Say(With(m, (m.StickAt, 170), (m.StickAt + 1, 90)));
            await Try("StickLeft", With(m, (m.StickAt, 0)));
            await Try("StickRight", With(m, (m.StickAt, 255)));
            await Try("StickUp", With(m, (m.StickAt + 1, 0)));
            await Try("StickDown", With(m, (m.StickAt + 1, 255)));
        }
        await Task.Delay(30);
        Assert.Equal(expected, input.Log);
        // Only the keyboards get a command, and the link of this test takes no settings.
        Assert.Equal(m.Start is { Feature: false } start ? [Convert.ToHexString(start.Report)] : [], box.Written);
    }

    [Fact]
    public void Other_reports_are_left_alone()
    {
        var xk = new PanelReader(Panels.Of("X-keys XK-24")!);
        byte[] answer = new byte[33];
        answer[2] = 214;
        answer[3] = 1;
        Assert.Empty(xk.Read(answer));
        Assert.Empty(new PanelReader(Panels.Of("Logitech G510")!).Read([2, 1, 0, 0, 0]));
        Assert.Empty(new PanelReader(Panels.Of("Logitech G15")!).Read([2, 1, 0]));
        Assert.False(HidPanelFinder.IsWanted(Panels.Of("X-keys XK-24")!, 0x0001_0006));
        Assert.False(HidPanelFinder.IsWanted(Panels.Of("X-keys XK-24")!, 0x0001_0004));
        Assert.True(HidPanelFinder.IsWanted(Panels.Of("X-keys XK-24")!, 0x000C_0001));
    }

    [Fact]
    public void The_commands_are_the_ones_of_the_Linux_kernel()
    {
        string Of(string name) => Panels.Of(name)!.Start is { } s ? $"{s.Feature} {Convert.ToHexString(s.Report)}" : "";
        Assert.Equal("False 02" + new string('0', 36), Of("Logitech G11"));
        Assert.Equal("False 02" + new string('0', 12), Of("Logitech G15 (second version)"));
        Assert.Equal("True 01" + new string('0', 36), Of("Logitech G510"));
        Assert.Equal("True 09" + new string('0', 24), Of("Logitech G710+"));
        Assert.All(Panels.Models.Where(m => !m.IsKeyboard), m => Assert.Null(m.Start));
    }

    [AvaloniaTheory, InlineData("Logitech G13", "130-g13"), InlineData("Logitech G15", "131-g15"), InlineData("Logitech G710+", "132-g710"), InlineData("Contour ShuttlePRO v2", "133-shuttlepro"), InlineData("Griffin PowerMate", "134-powermate"),
        InlineData("X-keys XK-24", "135-xk24"), InlineData("X-keys XKE-124 T-bar", "136-xke124"), InlineData("X-keys XK-12 Jog and Shuttle", "137-xk12"), InlineData("X-keys XK-3 foot pedal", "138-pedal"), InlineData("X-keys XK-4", "139-xk4")]
    public async Task Every_button_is_on_its_page(string name, string shot)
    {
        File.Delete(Paths.Config);
        var m = Panels.Of(name)!;
        var box = Box(m);
        using var model = new AppModel(new FakeKeyboard { Present = false }, new FakeInput(), panel: box);
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        UiTests.OpenPart(w, "DeviceMacro");
        var parts = PanelLook.Of(m);
        // The page hears of the model a moment after the status tells that it is connected.
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Panel?.Status.Connected == true && w.Panel?.IsAttachedToVisualTree() == true && w.Panel.View.Look == parts[0].Look; }, "device");
        var page = w.Panel!;
        var seen = new List<string>();
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts.Length > 1) page.Show(i);
            Dispatcher.UIThread.RunJobs();
            string[] ids = [.. parts[i].Look.Buttons.Select(b => b.Id)];
            UiTests.ClickAll(w, page.View, page.Buttons, ids);
            UiTests.Shot(w, $"{shot}-{i}");
            seen.AddRange(ids);
        }
        Assert.Equal(m.Keys.Select(k => k.Id).Concat(m.Turns.Select(t => t.Id)).Order(), seen.Order());
        Assert.Contains(page.Models, x => x.Name == name && x.Here && x.Support == "Supported, not tested");
        w.Close();
    }

    [Fact]
    public void Every_picture_has_every_button_once() => Assert.All(Panels.Models, m =>
        Assert.Equal(m.Keys.Select(k => k.Id).Concat(m.Turns.Select(t => t.Id)).Order(), PanelLook.Of(m).SelectMany(p => p.Look.Spots.Select(s => s.Id)).Order()));
}
