using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>The steps that wait for a change on the screen, on the clipboard or in a file, and for a clock time.</summary>
public class WaitChangeTests
{
    static MacroStep Say(string text) => new() { Kind = StepKind.Text, Text = text };
    static MacroStep Screen(Area a) => new() { Kind = StepKind.WaitScreen, Area = SearchArea.Region, Region = [a.X, a.Y, a.Width, a.Height], TimeoutMs = 5000 };
    static MacroStep Copied() => new() { Kind = StepKind.WaitClipboard, TimeoutMs = 5000 };
    static MacroStep ForFile(string path, FileEvent? what = null) => new() { Kind = StepKind.WaitFile, Target = path, Event = what, TimeoutMs = 5000 };

    sealed class Playing : IDisposable
    {
        public readonly FakeDesktop Desk = new();
        public readonly FakeInput Input = new();
        public readonly List<string> Failed = [];
        public readonly MacroPlayer Player;
        public Playing()
        {
            Player = new(Input) { Desktop = Desk };
            Player.Failed += (_, why) => Failed.Add(why);
        }

        public async Task Start(params MacroStep[] steps)
        {
            Player.Press("x", new Macro { Steps = [Say("start"), new() { Kind = StepKind.Comment }, .. steps, Say("end")] });
            await Wait.Until(() => Input.Log.Contains("text:start"), "the start");
            await StillWaits();
        }

        public async Task StillWaits()
        {
            await Task.Delay(250);
            Assert.DoesNotContain("text:end", Input.Log);
            Assert.True(Player.IsRunning("x"));
        }

        public async Task Ends()
        {
            await Wait.Until(() => !Player.IsRunning("x"), "the macro");
            Assert.Empty(Failed);
            Assert.Contains("text:end", Input.Log);
        }

        public void Dispose() => Player.Dispose();
    }

    [Fact]
    public async Task A_change_on_the_screen_is_waited_for()
    {
        using var p = new Playing();
        await p.Start(Screen(new(100, 100, 20, 10)));
        p.Desk.Fill(new(0, 0, 50, 50), new(9, 9, 9)); // elsewhere
        await p.StillWaits();
        p.Desk.Fill(new(110, 105, 1, 1), new(9, 9, 9));
        await p.Ends();
    }

    [Fact]
    public async Task Small_changes_and_own_windows_do_not_count()
    {
        using var p = new Playing();
        var s = Screen(new(100, 100, 20, 10));
        (s.Tolerance, s.Count) = (10, 50);
        await p.Start(s);
        p.Desk.Fill(new(100, 100, 20, 10), new(10, 10, 10));
        await p.StillWaits();
        p.Desk.Fill(new(100, 100, 9, 10), new(200, 0, 0));
        await p.StillWaits();
        p.Desk.Ours = new(109, 90, 50, 50);
        p.Desk.Fill(new(109, 100, 11, 10), new(200, 0, 0));
        await p.StillWaits();
        p.Desk.Ours = default;
        await p.Ends();
    }

    [Fact]
    public async Task What_the_step_before_does_counts()
    {
        foreach (var wait in new[] { Copied(), Screen(new(0, 0, 50, 50)) })
        {
            using var p = new Playing();
            p.Input.Did = what =>
            {
                if (what != "+KeyC") return;
                p.Desk.Copies++;
                p.Desk.Fill(new(5, 5, 5, 5), new(9, 9, 9));
            };
            p.Player.Press("x", new Macro { Steps = [new() { Kind = StepKind.Shortcut, Shortcut = ["ControlLeft", "KeyC"] }, wait, Say("end")] });
            await p.Ends();
        }
        // But not what the macro itself puts on the clipboard.
        using var own = new Playing();
        await own.Start(new() { Kind = StepKind.SetClipboard, Text = "a" }, Copied());
        own.Desk.SetClipboard("a"); // the same text again
        await own.Ends();
    }

    [Fact]
    public async Task What_happens_in_a_pause_does_not_count_except_for_files()
    {
        string file = Path.GetTempFileName();
        foreach (var wait in new[] { Copied(), Screen(new(0, 0, 50, 50)), ForFile(file) })
        {
            using var p = new Playing();
            await p.Start(wait);
            p.Player.Pause("x", true);
            await Task.Delay(150);
            p.Desk.Copies++;
            p.Desk.Fill(new(5, 5, 5, 5), new(9, 9, 9));
            File.AppendAllText(file, "more");
            await Task.Delay(50);
            p.Player.Pause("x", false);
            if (wait.Kind != StepKind.WaitFile)
            {
                await p.StillWaits();
                p.Desk.Copies++;
                p.Desk.Fill(new(5, 5, 5, 5), new(90, 9, 9));
            }
            await p.Ends();
        }
        File.Delete(file);
    }

    [Fact]
    public async Task Files_are_waited_for()
    {
        string folder = Directory.CreateTempSubdirectory("dm").FullName, file = Path.Combine(folder, "a.txt");
        using (var p = new Playing())
        {
            await p.Start(ForFile(file, FileEvent.Appears), Say("there"), ForFile(file), Say("changed"), ForFile(folder), Say("folder"), ForFile(file, FileEvent.Gone));
            async Task After(string text, Action change)
            {
                await Task.Delay(150);
                change();
                await Wait.Until(() => p.Input.Log.Contains("text:" + text), text);
            }
            await After("there", () => File.WriteAllText(file, "a"));
            await After("changed", () => File.AppendAllText(file, "b"));
            await After("folder", () => File.WriteAllText(Path.Combine(folder, "b.txt"), ""));
            await p.StillWaits();
            File.Delete(file);
            await p.Ends();
        }
        // One that is still being written. Only Windows tells about that.
        if (OperatingSystem.IsWindows()) using (var p = new Playing())
        {
            var s = ForFile(file, FileEvent.Appears);
            s.Finish = true;
            await p.Start(s);
            using (var writing = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.Read)) await p.StillWaits();
            await p.Ends();
        }
        Directory.Delete(folder, true);
    }

    [Fact]
    public async Task The_time_limit_works()
    {
        foreach (var (wait, why) in new[] { (Copied(), "copied"), (Screen(new(0, 0, 5, 5)), "changed"), (ForFile("/nowhere/a.txt", FileEvent.Appears), "did not appear in time") })
        {
            using var p = new Playing();
            wait.TimeoutMs = 10;
            p.Player.Press("x", new Macro { Steps = [wait, Say("never")] });
            await Wait.Until(() => !p.Player.IsRunning("x"), "the end");
            Assert.Contains(why, Assert.Single(p.Failed));
            Assert.Empty(p.Input.Log);
        }
    }

    [Theory]
    [InlineData("08:30", 8, 30, 0)]
    [InlineData(" 8.30.15 ", 8, 30, 15)]
    [InlineData("12:05 am", 0, 5, 0)]
    [InlineData("8:30 PM", 20, 30, 0)]
    public void Clock_times_are_read(string text, int h, int m, int s) => Assert.Equal(new TimeSpan(h, m, s), ClockTime.Read(text));

    [Theory]
    [InlineData("")]
    [InlineData("8")]
    [InlineData("24:00")]
    [InlineData("8:60")]
    [InlineData("13:00 PM")]
    [InlineData("108:30")]
    public void Others_are_not_clock_times(string text) => Assert.Null(ClockTime.Read(text));

    [Fact]
    public async Task A_clock_time_is_waited_for()
    {
        MacroStep At(string time, bool? atOnce = null) => new() { Kind = StepKind.WaitTime, Text = time, GoOn = atOnce };
        var now = new DateTime(2027, 1, 31, 12, 0, 0);
        Assert.Equal(new DateTime(2027, 1, 31, 12, 0, 1), ClockTime.Next(At("12:00:01"), now));
        Assert.Equal(new DateTime(2027, 2, 1, 12, 0, 0), ClockTime.Next(At("12:00"), now));
        Assert.Equal(now, ClockTime.Next(At("11:00", true), now));
        Assert.Throws<InvalidOperationException>(() => ClockTime.Next(At("soon"), now));

        using var p = new Playing();
        var soon = DateTime.Now.AddSeconds(3);
        await p.Start(new MacroStep() { Kind = StepKind.CreateVariable, Variable = "t", Text = soon.ToString("HH:mm:ss") }, At("{t}"));
        await p.Ends();
        Assert.InRange(DateTime.Now, soon.AddSeconds(-1), soon.AddSeconds(3));
    }

    [Fact]
    public void They_have_words()
    {
        var s = Screen(new(1, 2, 3, 4));
        s.Count = 20;
        Assert.Equal(("Wait until something changes in an area", "at least 20% of it, area 1, 2, 3 x 4, at most 5 s, then stops"), (MacroText.Describe(s), MacroText.Details(s)));
        Assert.Equal("Wait until something is copied to the clipboard", MacroText.Describe(Copied()));
        var f = ForFile("C:\\x\\a.txt", FileEvent.Appears);
        f.Finish = true;
        Assert.EndsWith("a.txt exists", MacroText.Describe(f));
        Assert.StartsWith("when nothing writes to it, ", MacroText.Details(f));
        MacroStep t = new() { Kind = StepKind.WaitTime, Text = "08:30", GoOn = true };
        Assert.Equal(("Wait until the time is 08:30", "goes on at once if it has passed today"), (MacroText.Describe(t), MacroText.Details(t)));
    }

    [AvaloniaFact]
    public async Task They_have_their_settings()
    {
        using var model = UiTests.Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        StepDialog Open(string name)
        {
            var d = new StepDialog(model, StepCatalog.Groups.Single(g => g.Name == "Wait").Choices.Single(c => c.Name == name).Make(), name, []);
            d.Show();
            Dispatcher.UIThread.RunJobs();
            return d;
        }
        static bool Says(Window d, string text)
        {
            Dispatcher.UIThread.RunJobs();
            return d.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains(text) == true);
        }

        var screen = Open("Wait for a change on the screen");
        UiTests.Shot(screen, "240-wait-screen");
        screen.Close();

        var file = Open("Wait for a file");
        file.GetVisualDescendants().OfType<ComboBox>().First().SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(FileEvent.Appears, file.Step.Event);
        file.GetVisualDescendants().OfType<CheckBox>().First().IsChecked = true;
        UiTests.Shot(file, "241-wait-file");
        file.GetVisualDescendants().OfType<ComboBox>().First().SelectedIndex = 2;
        Assert.Null(file.Step.Finish);
        file.Close();

        var time = Open("Wait for a clock time");
        Assert.True(Says(time, "Now it would wait until 12:00:00"));
        var box = time.GetVisualDescendants().OfType<TextBox>().First();
        box.Text = "noon";
        Assert.True(Says(time, "is not a clock time"));
        box.Text = "00:00";
        time.GetVisualDescendants().OfType<ComboBox>().First().SelectedIndex = 1;
        Assert.True(Says(time, "at once"));
        box.Text = "08:30";
        UiTests.Shot(time, "242-wait-time");
        Assert.Equal(("08:30", true), (time.Step.Text, time.Step.GoOn));
        time.Close();

        var clipboard = Open("Wait for a change on the clipboard");
        var desk = (FakeDesktop)model.Desktop!;
        clipboard.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Test for 10 s").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(100);
        desk.Copies++;
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Says(clipboard, "It happened after"); }, "the test");
        UiTests.Shot(clipboard, "243-wait-clipboard");
        clipboard.Close();
    }
}
