using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>The IF steps about programs, batteries, the network and how long the computer has been idle.</summary>
public class StateTests
{
    static MacroStep Battery(TextTest test, int percent, string? part = null) => new() { Kind = StepKind.IfBattery, Part = part, Test = test, Count = percent };

    [Theory]
    [InlineData(TextTest.Less, 20, 19, true)]
    [InlineData(TextTest.Less, 20, 20, false)]
    [InlineData(TextTest.AtMost, 20, 20, true)]
    [InlineData(TextTest.More, 20, 20, false)]
    [InlineData(TextTest.More, 20, 21, true)]
    [InlineData(TextTest.AtLeast, 20, 20, true)]
    public void A_battery_is_compared(TextTest test, int wanted, int now, bool so) => Assert.Equal(so, Conditions.BatteryIs(Battery(test, wanted), [new(now, false)]));

    [Fact]
    public void One_battery_is_enough_and_an_unknown_one_is_not_so()
    {
        Assert.True(Conditions.BatteryIs(Battery(TextTest.Less, 20), [new(80, false), new(10, false)]));
        Assert.False(Conditions.BatteryIs(Battery(TextTest.Less, 20), []));
        var charging = new MacroStep { Kind = StepKind.IfCharging };
        Assert.True(Conditions.BatteryIs(charging, [new(80, false), new(10, true)]));
        Assert.False(Conditions.BatteryIs(charging, [new(80, false)]));
    }

    [Fact]
    public void What_the_app_sends_is_not_the_person()
    {
        var c = new IdleClock();
        Assert.Equal(4000, c.Idle(last: 1000, now: 5000));
        // A macro clicks at 5000, and Windows then tells that as the last input.
        c.Look(1000);
        c.Sent(5000);
        Assert.Equal(5000, c.Idle(5000, 6000));
        // The person moves the mouse, and a macro covers it at once.
        c.Look(7000);
        c.Sent(7010);
        Assert.Equal(1000, c.Idle(7010, 8000));
        Assert.Equal(100, c.Idle(8900, 9000));
    }

    static async Task<List<string>> Played(FakeDesktop desk, params MacroStep[] steps)
    {
        var input = new FakeInput();
        using var player = new MacroPlayer(input) { Desktop = desk };
        string? problem = null;
        var ended = new TaskCompletionSource();
        player.Failed += (_, why) => problem = why;
        player.Ended += _ => ended.TrySetResult();
        player.Press("t", new() { Id = "t", Steps = [.. steps.SelectMany((s, i) => new[] { s, new() { Kind = StepKind.Text, Text = $"{i}" }, new() { Kind = StepKind.EndIf } })] });
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        return problem == null ? [.. input.Log] : [.. input.Log, problem];
    }

    [Fact]
    public async Task Macros_look_at_the_computer()
    {
        var desk = new FakeDesktop { Battery = new(15, true), Idle = 60_000 };
        desk.Running.Add("chrome.exe");
        desk.Networks.Add(NetworkKind.Internet);
        Assert.Equal(["text:0", "text:2", "text:4", "text:5", "text:6", "text:8"], await Played(desk,
            new() { Kind = StepKind.IfProgram, Target = "chrome.exe" }, new() { Kind = StepKind.IfProgram, Target = "paint.exe" }, new() { Kind = StepKind.IfProgram, Target = "paint.exe", Not = true },
            new() { Kind = StepKind.IfNetwork, Network = NetworkKind.Cable }, new() { Kind = StepKind.IfNetwork },
            Battery(TextTest.Less, 20, DeviceIds.Computer), new() { Kind = StepKind.IfCharging, Part = DeviceIds.Computer },
            new() { Kind = StepKind.IfIdle, Ms = 60_001 }, new() { Kind = StepKind.IfIdle, Ms = 60_000 }));
        desk.Battery = null;
        Assert.Empty(await Played(desk, Battery(TextTest.Less, 20, DeviceIds.Computer)));
        Assert.Contains("No program is chosen", Assert.Single(await Played(desk, new MacroStep { Kind = StepKind.IfProgram, Target = "" })));
    }

    [Fact]
    public void Steps_are_told_in_words()
    {
        Assert.Equal("IF the program chrome.exe is not running", MacroText.Describe(new MacroStep { Kind = StepKind.IfProgram, Target = "C:\\Apps\\chrome.exe", Not = true }));
        Assert.Equal("IF the battery of any device is less than 20%", MacroText.Describe(Battery(TextTest.Less, 20)));
        Assert.Equal("IF the battery of the computer is charging", MacroText.Describe(new MacroStep { Kind = StepKind.IfCharging, Part = DeviceIds.Computer }));
        Assert.Equal("IF the internet is not connected", MacroText.Describe(new MacroStep { Kind = StepKind.IfNetwork, Not = true }));
        Assert.Equal("IF the computer has been idle for 5 min", MacroText.Describe(new MacroStep { Kind = StepKind.IfIdle, Ms = 300_000 }));
    }

    [Fact]
    public void Only_the_batteries_of_devices_need_DeviceMacro()
    {
        var unfit = MacroExe.Unfit(Config.Fresh(), new() { Steps = [Battery(TextTest.Less, 20), Battery(TextTest.Less, 20, DeviceIds.Computer), new() { Kind = StepKind.IfIdle }, new() { Kind = StepKind.Repeat, If = new() { Kind = StepKind.IfCharging, Part = DeviceIds.Headset } }] });
        Assert.Equal([StepKind.IfBattery, StepKind.Repeat], unfit.Select(s => s.Kind));
    }

    /// <summary>Does nothing off Windows. The GitHub build runs it on Windows.</summary>
    [Fact]
    public async Task Windows_tells_its_state()
    {
        if (!OperatingSystem.IsWindows()) return;
        var desk = new WindowsDesktop();
        Assert.True(desk.IsOnline(NetworkKind.Internet));
        Assert.True(desk.IsOnline(NetworkKind.Any));
        Assert.True(desk.IsOnline(NetworkKind.Cable));
        Assert.False(desk.IsOnline(NetworkKind.WiFi));
        Assert.True(desk.ComputerBattery() is null or { Percent: >= 0 and <= 100 });
        Assert.True(desk.IsRunning("explorer.exe") || desk.IsRunning("svchost"));
        // Another test may press keys at the same time, but through the same class, so it does not count either.
        long before = desk.IdleTime();
        await Task.Delay(300);
        new WindowsInput().MoveMouse(200, 200);
        await Task.Delay(300);
        Assert.InRange(desk.IdleTime(), before + 500, before + 5000);
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public async Task Macros_ask_about_the_batteries_of_devices()
    {
        File.Delete(Paths.Config);
        var input = new FakeInput();
        var desk = new FakeDesktop();
        var mouse = new FakeMouse();
        using var model = new AppModel(new FakeKeyboard(), input, mouse: mouse, desktop: desk);
        model.TitleOf = id => id == DeviceIds.G502X ? "G502 X PLUS" : id; // the main window does this
        model.Start();
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.BatteriesOf(null).Count > 0; }, "the battery");
        var (name, level) = Assert.Single(model.BatteriesOf(DeviceIds.G502X));
        MacroStep If(string? part, TextTest test, int count) => new() { Kind = StepKind.IfBattery, Part = part, Test = test, Count = count };
        await PlayToEnd(model, If(DeviceIds.G502X, TextTest.AtLeast, level.Percent), Types("mouse"), EndsIf, If(null, TextTest.AtMost, level.Percent), Types("any"), EndsIf,
            If(DeviceIds.Headset, TextTest.AtLeast, 0), Types("headset"), EndsIf, If(DeviceIds.Computer, TextTest.AtLeast, 0), Types("computer"), EndsIf);
        Assert.Equal(["text:mouse", "text:any"], input.Log);

        StepDialog.IdleTestTime = 10;
        var macro = new Macro { Id = "s", Name = "State" };
        model.Config.Macros.Add(macro);
        var w = new Window { Width = 1390, Height = 900, Content = new MacroEditor(model, macro) };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        void Tells(StepDialog d, string button, string text)
        {
            Click(d, button);
            for (int i = 0; i < 200 && !Seen(); i++) { Thread.Sleep(10); Dispatcher.UIThread.RunJobs(); }
            Assert.True(Seen(), text);
            bool Seen() => d.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains(text) == true);
        }
        desk.Running.Add("chrome.exe");
        desk.Networks.Add(NetworkKind.Internet);
        desk.Idle = 5000;
        AddStep(w, "Devices", "IF battery level", d =>
        {
            Assert.Equal(DeviceIds.G502X, d.Step.Part);
            Tells(d, "Test", $"{name}: {level.Percent}%");
            Shot(d, "270-battery-level");
        });
        AddStep(w, "Devices", "IF battery is charging", d => { Tells(d, "Test", "that is"); Shot(d, "271-charging"); });
        AddStep(w, "Programs and files", "IF program is running", d =>
        {
            d.Step.Target = "chrome.exe";
            Tells(d, "Test", "The program is running.");
            Shot(d, "272-program");
        });
        AddStep(w, "Web and network", "IF network is connected", d => { Tells(d, "Test", "It is connected."); Shot(d, "273-network"); });
        AddStep(w, "Computer", "IF computer is idle", d => { Tells(d, "Test for 5 s", "It works."); Shot(d, "274-idle"); });
        Assert.Equal([StepKind.IfBattery, StepKind.IfCharging, StepKind.IfProgram, StepKind.IfNetwork, StepKind.IfIdle], model.Config.FindMacro("s")!.Steps.Where(s => s.IsCondition).Select(s => s.Kind));
        Shot(w, "275-state-steps");
        w.Close();
        StepDialog.IdleTestTime = 5000;
        File.Delete(Paths.Config);
    }
}
