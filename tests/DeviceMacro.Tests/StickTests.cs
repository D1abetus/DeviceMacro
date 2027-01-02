using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using HidSharp.Reports;

namespace DeviceMacro.Tests;

/// <summary>A made-up joystick or gamepad: a hat, buttons and 16-bit axes, described and reported like the real ones do it.</summary>
public sealed class FakeStick(int buttons, uint[] axes, byte usage = 4, bool signed = false)
{
    int Bytes => (4 + buttons + 7) / 8;
    public ReportDescriptor About => BoxTests.Describe($"05 01 09 {usage:X2} A1 01  15 00 25 07 35 00 46 3B 01 65 14 09 39 75 04 95 01 81 42  65 00 25 01 45 01 05 09 19 01 29 {buttons:X2} 75 01 95 {buttons:X2} 81 02 "
        + (Bytes * 8 - 4 - buttons is > 0 and var pad ? $"75 {pad:X2} 95 01 81 03 " : "") + "05 01 " + (signed ? "16 00 80 26 FF 7F " : "27 FF FF 00 00 ") + "45 00 75 10 95 01 " + string.Concat(axes.Select(a => $"09 {a:X2} 81 02 ")) + "C0");

    /// <param name="at">Where an axis is, from 0 to 1. The others are at rest.</param>
    public byte[] Report(IEnumerable<int> down, int hat = 8, double rest = 0.5, params (uint Axis, double At)[] at)
    {
        var report = new byte[1 + Bytes + axes.Length * 2];
        report[1] = (byte)hat;
        foreach (int n in down) report[1 + (3 + n) / 8] |= (byte)(1 << (3 + n) % 8);
        for (int i = 0; i < axes.Length; i++)
        {
            int value = (int)Math.Round((at.Any(a => a.Axis == axes[i]) ? at.First(a => a.Axis == axes[i]).At : rest) * 65535) - (signed ? 32768 : 0);
            (report[1 + Bytes + i * 2], report[2 + Bytes + i * 2]) = ((byte)value, (byte)(value >> 8));
        }
        return report;
    }
}

public class StickTests
{
    const uint X = 0x30, Y = 0x31, Z = 0x32, Rx = 0x33, Ry = 0x34, Rz = 0x35, Slider = 0x36;
    static Macro Text(string t) => new() { Steps = [new() { Kind = StepKind.Text, Text = t }] };

    /// <summary>Every device of the list, every button, the arrows and the pedals, all the way to a macro.</summary>
    [Theory]
    [InlineData(0x046D, 0xC24F, "Logitech G29", 25, new[] { X, Z, Rz, Y }, "Throttle=Z Brake=Rz Clutch=Y")]
    [InlineData(0x046D, 0xC24F, "Logitech G29", 25, new[] { X, Y, Rz, Slider }, "Throttle=Y Brake=Rz Clutch=Slider")]
    [InlineData(0x046D, 0xC266, "Logitech G923", 25, new[] { X, Z, Rz, Y }, "Throttle=Z Brake=Rz Clutch=Y")]
    [InlineData(0x046D, 0xC262, "Logitech G920", 18, new[] { X, Y, Z, Rz }, "Throttle=Y Brake=Z Clutch=Rz")]
    [InlineData(0x044F, 0xB696, "Thrustmaster T248", 26, new[] { X, Y, Rz, Slider }, "Throttle=Rz Brake=Y Clutch=Slider")]
    [InlineData(0x044F, 0xB697, "Thrustmaster T98", 16, new[] { X, Y, Rz }, "")]
    [InlineData(0x044F, 0xB660, "Thrustmaster TH8S", 10, new[] { X }, "")]
    [InlineData(0x044F, 0xB108, "Thrustmaster T.Flight Hotas X", 12, new[] { X, Y, Z, Rz, Slider }, "")]
    [InlineData(0x044F, 0x0422, "Thrustmaster Sol-R stick", 44, new[] { X, Y, Z, Rz }, "")]
    [InlineData(0x346E, 0x0004, "Moza R5", 128, new[] { X, Z, Rz, Slider }, "Throttle=Z Brake=Rz Clutch=Slider")]
    [InlineData(0x346E, 0x0012, "Moza R9", 128, new[] { X, Z, Rz, Slider }, "Throttle=Z Brake=Rz Clutch=Slider", true)]
    [InlineData(0x046D, 0xC299, "Logitech G25", 19, new[] { X, Z, Rz, Y }, "Clutch=Y Throttle=Z Brake=Rz")]
    [InlineData(0x046D, 0xC29A, "Logitech Driving Force GT", 21, new[] { X, Y, Z }, "Throttle=Y Brake=Z")]
    [InlineData(0x046D, 0xC268, "Logitech G PRO or RS50", 32, new[] { X, Rx, Ry, Rz, Slider }, "Throttle=Rx Brake=Ry Clutch=Rz")]
    [InlineData(0x046D, 0xC26E, "Logitech G923 (Xbox)", 18, new[] { X, Y, Z, Rz }, "")]
    [InlineData(0x046D, 0xC215, "Logitech Extreme 3D PRO", 12, new[] { X, Y, Rz, Slider }, "")]
    [InlineData(0x044F, 0xB66E, "Thrustmaster T300RS", 16, new[] { X, Y, Rz, Slider }, "Brake=Y Throttle=Rz Clutch=Slider")]
    [InlineData(0x044F, 0x0404, "Thrustmaster Warthog throttle", 32, new[] { X, Y, Z, Rz, Slider }, "")]
    [InlineData(0x06A3, 0x0762, "Saitek X52 Pro", 39, new[] { X, Y, Z, Rx, Ry, Rz, Slider }, "")]
    [InlineData(0x0EB7, 0x0006, "Fanatec Podium DD1 or DD2", 108, new[] { X, Y, Z, Rz }, "")]
    [InlineData(0x36E6, 0x400F, "PXN VD6", 32, new[] { X, Z, Rz, Slider }, "Throttle=Z Brake=Rz Clutch=Slider")]
    [InlineData(0x10F5, 0x7077, "Turtle Beach VelocityOne Race", 32, new[] { X, Rx, Ry, Rz }, "Throttle=Rx Brake=Ry Clutch=Rz")]
    [InlineData(0x346E, 0x0014, "Moza R5", 128, new[] { X, Z, Rz, Slider }, "Throttle=Z Brake=Rz Clutch=Slider", true)]
    public async Task Every_button_and_pedal_runs_its_macro(int vendor, int product, string name, int buttons, uint[] axes, string pedals, bool signed = false)
    {
        var model = Sticks.Find(vendor, product)!;
        Assert.Equal(name, model.Name);
        var fake = new FakeStick(buttons, axes, signed: signed);
        var box = new FakeBox(Sticks.Code(vendor, product), new OnlyChanges(new BoxReader(fake.About).Read).Read);
        string[] arrows = ["PadUp", "PadRight", "PadDown", "PadLeft"], feet = [.. G27.Feet.Select(f => f.Id)];
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new StickSession(box, player, new(new(), Enumerable.Range(1, buttons).Select(n => $"B{n}").Concat(arrows).Concat(feet).ToDictionary(i => i, i => (Macro?)Text(i))));
        s.Start();
        await Wait.Until(() => s.Status.Connected, "device");
        Assert.Equal(name, s.Status.Text);

        double rest = pedals == "" ? 0.5 : model.RestsLow ? 0 : 1;
        var expected = new List<string>();
        async Task Try(string id, byte[] report)
        {
            box.Say(report);
            box.Say(fake.Report([], rest: rest));
            expected.Add("text:" + id);
            await Wait.Until(() => input.Log.Count >= expected.Count, id);
        }
        box.Say(fake.Report([], rest: rest));
        Assert.Equal(buttons, s.Count);
        for (int n = 1; n <= buttons; n++) await Try($"B{n}", fake.Report([n], rest: rest));
        for (int i = 0; i < 4; i++) await Try(arrows[i], fake.Report([], i * 2, rest));
        foreach (string[] pedal in pedals.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=')))
        {
            uint axis = pedal[1] switch { "Y" => Y, "Z" => Z, "Rx" => Rx, "Ry" => Ry, "Rz" => Rz, _ => Slider };
            box.Say(fake.Report([], rest: rest, at: (axis, model.RestsLow ? 0.3 : 0.7)));
            await Try(pedal[0], fake.Report([], rest: rest, at: (axis, model.RestsLow ? 0.9 : 0.1)));
        }
        // Turning the wheel does nothing.
        box.Say(fake.Report([], rest: rest, at: (X, 1)));
        await Task.Delay(30);
        Assert.Equal(expected, input.Log);
        Assert.Empty(box.Written);
    }

    [Fact]
    public void Devices_are_known_by_their_numbers_and_the_Sol_R_also_by_its_name()
    {
        Assert.Equal("Thrustmaster SOL-R Throttle", Sticks.Find(0x044F, 0x0999, "SOL-R Throttle")!.Name);
        Assert.Null(Sticks.Find(0x044F, 0x0999, "Something else"));
        Assert.Null(Sticks.Find(0x046D, 0x0999, "Sol-R"));
        // A Logitech wheel in its console mode, and the G27, which has a page of its own.
        foreach (int p in new[] { 0xC261, 0xC267, G27.Full }) Assert.Null(Sticks.Find(Sticks.Logitech, p));
        Assert.Equal("Button 13, 1st gear", Sticks.Find(0x046D, 0xC24F)!.NameOf("B13"));
        Assert.Equal("Button 19, reverse", Sticks.Find(0x046D, 0xC24F)!.NameOf("B19"));
        Assert.Equal("Button 12, reverse", Sticks.Find(0x046D, 0xC262)!.NameOf("B12"));
        Assert.Equal("Button 8, reverse", Sticks.Find(0x044F, 0xB660)!.NameOf("B8"));
        Assert.Equal("Button 40", Sticks.NameOf("B40"));
        Assert.All(Sticks.Models, m => Assert.Equal(m, Sticks.Of(m.Name)));
        // No device has two kinds of tabs.
        var all = Sticks.Products.ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.All(all, p => Assert.Null(Controllers.KindOf(p.Vendor, p.Product)));
        Assert.All(all, p => Assert.Null(Panels.Find(p.Vendor, p.Product)));
        Assert.All(all, p => Assert.True(DeviceScan.IsSupported(p.Vendor, p.Product) && !DeviceScan.IsTested(p.Vendor, p.Product)));
    }

    [Theory]
    [InlineData(0x046D, 0xC21D)] // F310, X
    [InlineData(0x046D, 0xC21F)] // F710, X
    [InlineData(0x046D, 0xC216)] // F310, D
    [InlineData(0x1532, 0x0A57)] // Wolverine V3 Pro
    [InlineData(0x10F5, 0x7073)] // Stealth Ultra
    [InlineData(0x2DC8, 0x310B)] // 8BitDo, X
    [InlineData(0x2DC8, 0x3019)] // 8BitDo 64
    [InlineData(0x046D, 0xC24F)] // G29
    public void The_list_of_devices_shows_them_as_supported(int vendor, int product)
    {
        Assert.True(DeviceScan.IsSupported(vendor, product));
        Assert.False(DeviceScan.IsTested(vendor, product));
    }

    [Fact]
    public void Shadows_of_Xbox_controllers_are_left_to_XInput()
    {
        Assert.True(HidUsage.IsXbox(@"\\?\hid#vid_2dc8&pid_6001&ig_00#8&1"));
        Assert.False(HidUsage.IsXbox(@"\\?\hid#vid_2dc8&pid_6001#8&1"));
    }

    const string Bitdo = "7L1 8R1 9L2 10R2 11Share 12Options 13Ps 14L3 15R3 ", Nintendo = "1Circle 2Cross 4Triangle 5Square ", Xbox = "1Cross 2Circle 4Square 5Triangle ", Four = "17L4 18R4 6L5 3R5";

    [Theory]
    [InlineData(0x2DC8, 0x6001, Bitdo + Nintendo + "3Ps")]
    [InlineData(0x2DC8, 0x6101, Bitdo + Nintendo + "3Ps")]
    [InlineData(0x2DC8, 0x6003, Bitdo + Nintendo + "6L4 3R4")]
    [InlineData(0x2DC8, 0x6006, Bitdo + Nintendo + "6L4 3R4")]
    [InlineData(0x2DC8, 0x6009, Bitdo + Nintendo + Four)]
    [InlineData(0x2DC8, 0x6011, Bitdo + Xbox + Four)]
    [InlineData(0x2DC8, 0x6012, Bitdo + Xbox + Four)]
    [InlineData(0x2DC8, 0x2067, Bitdo + Xbox + Four)]
    [InlineData(0x2DC8, 0x3019, Bitdo + Xbox)]
    [InlineData(0x046D, 0xC216, "1Square 2Cross 3Circle 4Triangle 5L1 6R1 7L2 8R2 9Share 10Options 11L3 12R3")]
    [InlineData(0x046D, 0xC219, "1Square 2Cross 3Circle 4Triangle 5L1 6R1 7L2 8R2 9Share 10Options 11L3 12R3")]
    public async Task Every_button_of_a_gamepad_runs_its_macro(int vendor, int product, string buttons)
    {
        var fake = new FakeStick(18, [X, Y, Z, Rz], 5);
        var map = PadMap.Find(vendor, product)!;
        Assert.Equal(map.Kind, Controllers.KindOf(vendor, product));
        var reader = new BoxReader(fake.About);
        IReadOnlySet<GamepadButton> Read(byte[] r) => map.Read(reader.Read(r))!;

        var box = new FakeController(map.Kind);
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new ControllerSession(box, player, new(new(), Enum.GetNames<GamepadButton>().ToDictionary(i => i, i => (Macro?)Text(i))));
        s.Start();
        await Wait.Until(() => s.Status.Connected, "controller");
        var expected = new List<string>();
        async Task Try(string name, byte[] report)
        {
            box.Hold([.. Read(report)]);
            box.Hold([.. Read(fake.Report([]))]);
            expected.Add("text:" + name);
            await Wait.Until(() => input.Log.Count >= expected.Count, name);
        }
        box.Hold([.. Read(fake.Report([]))]);
        foreach (string b in buttons.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string number = string.Concat(b.TakeWhile(char.IsDigit));
            // "14L3" and "3R5": the number ends where the name starts.
            await Try(b[number.Length..], fake.Report([int.Parse(number)]));
        }
        foreach (var (name, hat) in new[] { ("Up", 0), ("Right", 2), ("Down", 4), ("Left", 6) }) await Try(name, fake.Report([], hat));
        if (map.HasC)
            foreach (var (name, axis, at) in new[] { ("CLeft", Z, 0.0), ("CRight", Z, 1.0), ("CUp", Rz, 0.0), ("CDown", Rz, 1.0) }) await Try(name, fake.Report([], at: (axis, at)));
        else Assert.Empty(Read(fake.Report([], at: (Z, 1))));
        Assert.Equal(expected, input.Log);
        Assert.Equal([GamepadButton.Up, GamepadButton.Right], Read(fake.Report([], 1)).Order().OrderBy(b => b != GamepadButton.Up));
    }

    [Fact]
    public void A_report_without_buttons_changes_nothing() => Assert.Null(PadMap.Find(0x2DC8, 0x6012)!.Read([new(0x0001_0030, 5, 0, 255)]));

    [Fact]
    public void A_new_wheel_copies_settings_only_from_the_same_model()
    {
        var c = Config.Fresh();
        string first = c.Know(DeviceIds.Stick, "a", "Logitech G29").Id;
        c.Current.ButtonsOf(first)["B1"] = new() { Kind = ActionKind.Shortcut, Shortcut = ["KeyA"] };
        string stick = c.Know(DeviceIds.Stick, "b", "Thrustmaster T.Flight Hotas X").Id, same = c.Know(DeviceIds.Stick, "c", "Logitech G29").Id;
        Assert.Equal(3, new[] { first, stick, same }.Distinct().Count());
        Assert.Empty(c.Current.ButtonsOf(stick));
        Assert.Contains("B1", c.Current.ButtonsOf(same).Keys);
    }

    [AvaloniaFact]
    public async Task A_wheel_and_then_a_flight_stick_show_their_own_buttons()
    {
        File.Delete(Paths.Config);
        var wheel = new FakeStick(25, [X, Z, Rz, Y]);
        var box = new FakeBox(Sticks.Code(0x046D, 0xC24F), wheel.About);
        using var model = new AppModel(new FakeKeyboard { Present = false }, new FakeInput(), stick: box, gamepad: new FakeGamepad().Open);
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        UiTests.OpenPart(w, "DeviceMacro");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Stick?.Status.Connected == true && w.Stick?.IsAttachedToVisualTree() == true; }, "wheel");
        box.Say(wheel.Report([], rest: 1));
        Dispatcher.UIThread.RunJobs();
        var page = w.Stick!;
        string[] Bar() => [.. w.GetVisualDescendants().OfType<SectionBar<int>>().Single().GetVisualDescendants().OfType<Button>().Select(b => $"{b.Content}")];
        async Task Look(string shot, params string[][] parts)
        {
            for (int i = 0; i < parts.Length; i++)
            {
                page.Show(i);
                Dispatcher.UIThread.RunJobs();
                UiTests.ClickAll(w, page.View, page.Buttons, parts[i]);
                UiTests.Shot(w, $"{shot}-{i}");
            }
            await Task.Yield();
        }
        static string[] Numbers(int from, int to) => [.. Enumerable.Range(from, to - from + 1).Select(n => $"B{n}")];
        string[] arrows = ["PadUp", "PadLeft", "PadRight", "PadDown"];
        Assert.Equal(["1-16", "17-25", "D-pad and pedals"], Bar());
        await Look("120-g29", Numbers(1, 16), Numbers(17, 25), [.. arrows, "Clutch", "Brake", "Throttle"]);
        Assert.Equal("Button 1, cross", MacroText.Describe(model.Config, DeviceIds.Stick, "B1", StickLook.Of(Sticks.Models.First(), 0)[0].Look.Find("B1").Default));

        // Another device in the same place gets its own buttons.
        box.Product = Sticks.Code(0x044F, 0xB108);
        box.Leave();
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return !page.IsAttachedToVisualTree(); }, "away");
        model.Stick!.Reconnect();
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return page.IsAttachedToVisualTree() && model.Stick!.Model?.IsWheel == false; }, "stick");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["1-12", "D-pad"], Bar());
        await Look("121-hotas", Numbers(1, 12), arrows);
        Assert.Contains(page.Models, m => m is { Name: "Thrustmaster T.Flight Hotas X", Here: true });
        w.Close();
    }
}
