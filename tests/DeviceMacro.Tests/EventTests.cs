using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>Macros that start by themselves when something happens.</summary>
public class EventTests
{
    internal sealed class FakeEvents : IEventSource
    {
        public HashSet<string> Open = new(StringComparer.OrdinalIgnoreCase) { "explorer" }, Usb = [];
        public bool? IsLocked = false;
        public IReadOnlySet<string> Programs() => Open;
        public IReadOnlySet<string>? Plugged() => Usb;
        public IReadOnlyList<(string Model, string Name)> PluggedNames() => [.. Usb.Select(u => (u, "Memory stick"))];
        public bool? Locked() => IsLocked;
    }

    /// <summary>One macro with one event, looked at once a second.</summary>
    sealed class Watching(MacroEvent e, FakeEvents? source = null)
    {
        public readonly FakeEvents Source = source ?? new();
        public readonly Dictionary<string, bool?> Own = [];
        public readonly HashSet<string> Busy = [];
        public bool Aside;
        public long Now = Environment.TickCount64;
        EventWatch? _watch;
        /// <summary>How many times the macro starts in this many looks.</summary>
        public int Looks(int n = 1)
        {
            _watch ??= new(Source);
            int found = 0;
            for (; n > 0; n--, Now += 1000) found += _watch.Look([("m", e)], Own, Busy, Aside, Now).Count;
            return found;
        }
    }

    [Fact]
    public void A_program_starts_it_when_it_opens_or_closes()
    {
        var opens = new Watching(new() { Kind = MacroEventKind.ProgramOpens, Target = @"C:\Games\Game.exe" });
        var closes = new Watching(new() { Kind = MacroEventKind.ProgramCloses, Target = "game" }, opens.Source);
        // Open already.
        opens.Source.Open.Add("game");
        Assert.Equal((0, 0), (opens.Looks(3), closes.Looks(3)));
        opens.Source.Open.Remove("game");
        Assert.Equal((0, 1), (opens.Looks(3), closes.Looks(3)));
        opens.Source.Open.Add("GAME");
        Assert.Equal((1, 0), (opens.Looks(3), closes.Looks(3)));
    }

    [Fact]
    public void Unlocking_starts_it_but_not_what_is_unknown()
    {
        var w = new Watching(new() { Kind = MacroEventKind.Unlock });
        Assert.Equal(0, w.Looks(2));
        w.Source.IsLocked = true;
        Assert.Equal(0, w.Looks(2));
        w.Source.IsLocked = null;
        Assert.Equal(0, w.Looks(2));
        w.Source.IsLocked = false;
        w.Now += 3_600_000; // also after sleep
        Assert.Equal(1, w.Looks(3));
    }

    [Fact]
    public void A_device_must_stay_and_the_start_and_sleep_do_not_count()
    {
        var usb = new Watching(new() { Kind = MacroEventKind.DeviceConnects, Target = "usb:VID_1&PID_2" });
        Assert.Equal(0, usb.Looks(2));
        usb.Source.Usb.Add("VID_1&PID_2");
        Assert.Equal(0, usb.Looks());
        Assert.Equal(1, usb.Looks(3));
        usb.Source.Usb.Clear();
        usb.Looks();
        usb.Source.Usb.Add("VID_1&PID_2"); // only a flicker
        Assert.Equal(0, usb.Looks(3));
        usb.Source.Usb.Clear();
        usb.Looks(2);
        usb.Now += 60_000;
        usb.Looks(2);
        usb.Source.Usb.Add("VID_1&PID_2");
        Assert.Equal(0, usb.Looks(20));

        var own = new Watching(new() { Kind = MacroEventKind.DeviceConnects, Target = "app:g502x" });
        Assert.Equal(0, own.Looks(2));
        own.Own["g502x"] = true; // the app has just started
        Assert.Equal(0, own.Looks(20));
        own.Own["g502x"] = false;
        Assert.Equal(0, own.Looks(3));
        own.Own["g502x"] = true;
        Assert.Equal(1, own.Looks(3));
        own.Own["g502x"] = null; // disabled, and then enabled
        own.Looks(3);
        own.Own["g502x"] = false;
        own.Looks(2);
        own.Own["g502x"] = true;
        Assert.Equal(0, own.Looks(20));
    }

    [Fact]
    public void Files_start_it_when_they_change_appear_or_go()
    {
        string folder = Directory.CreateTempSubdirectory().FullName, file = Path.Combine(folder, "a.txt");
        Watching changes = new(new() { Kind = MacroEventKind.FileChanges, Target = file }), appears = new(new() { Kind = MacroEventKind.FileAppears, Target = $"\"{file}\"" }),
            gone = new(new() { Kind = MacroEventKind.FileGone, Target = file }), inside = new(new() { Kind = MacroEventKind.FileChanges, Target = folder });
        (int, int, int, int) All() => (changes.Looks(3), appears.Looks(3), gone.Looks(3), inside.Looks(3));
        Assert.Equal((0, 0, 0, 0), All());
        if (OperatingSystem.IsWindows())
            using (var writing = new StreamWriter(file))
            {
                writing.Write("a");
                Assert.Equal(0, appears.Looks(3));
            }
        else File.WriteAllText(file, "a");
        Assert.Equal((0, 1, 0, 1), All());
        File.WriteAllText(file, "more");
        Assert.Equal((1, 0, 0), (changes.Looks(3), appears.Looks(3), gone.Looks(3)));
        File.Delete(file);
        Assert.Equal((0, 0, 1, 1), All());
        Directory.Delete(folder, true);
    }

    [Fact]
    public void What_the_macro_does_itself_does_not_start_it_again()
    {
        var w = new Watching(new() { Kind = MacroEventKind.ProgramOpens, Target = "game" });
        w.Looks();
        w.Busy.Add("m");
        w.Source.Open.Add("game");
        Assert.Equal(0, w.Looks(2));
        w.Busy.Clear();
        Assert.Equal(0, w.Looks());
        w.Source.Open.Remove("game");
        Assert.Equal(0, w.Looks(5));
        w.Source.Open.Add("game");
        Assert.Equal(1, w.Looks(3));
        // Nor does anything while a macro is recorded.
        w.Source.Open.Remove("game");
        w.Looks();
        w.Aside = true;
        w.Source.Open.Add("game");
        Assert.Equal(0, w.Looks(2));
        w.Aside = false;
        Assert.Equal(0, w.Looks(2));
    }

    [Fact]
    public void Events_are_saved_and_are_off_in_imported_macros()
    {
        var c = Config.Fresh();
        var m = new Macro { Id = "m", Name = "One", Folder = Config.General, Steps = [new() { Kind = StepKind.Text, Text = "a" }], Events = [new() { Kind = MacroEventKind.FileGone, Target = @"C:\a.txt" }] };
        c.Macros.AddRange([m, new() { Id = "n", Name = "Two", Folder = Config.General }]);
        c = Config.Parse(c.ToJson());
        var e = Assert.Single(c.FindMacro("m")!.Events!);
        Assert.Equal((MacroEventKind.FileGone, @"C:\a.txt", true), (e.Kind, e.Target, e.On));
        Assert.Null(c.FindMacro("n")!.Events);
        Assert.Null(c.Duplicate(c.FindMacro("m")!).Events);

        var other = Config.Fresh();
        Assert.Equal(3, Backup.AddMacros(other, c));
        Assert.False(other.FindMacro("m")!.Events![0].On);
        Assert.Equal(0, Backup.AddMacros(other, c));
    }

    [AvaloniaFact]
    public async Task The_window_adds_events_and_they_play_the_macro()
    {
        File.Delete(Paths.Config);
        try
        {
            var source = new FakeEvents { Usb = ["VID_0781&PID_5581"] };
            var input = new FakeInput();
            using var model = new AppModel(new FakeKeyboard(), input, events: source);
            var m = new Macro { Id = "m", Name = "Hello", Folder = Config.General, Repeat = RepeatMode.Toggle, Steps = [new() { Kind = StepKind.Text, Text = "hello" }] };
            model.Config.Macros.AddRange([m, new() { Id = "n", Name = "Other", Folder = Config.General }]);
            var page = new MacroFolderPage(model, Config.General);
            var w = new Window { Width = 1100, Height = 500, Content = page };
            w.Show();
            Dispatcher.UIThread.RunJobs();
            Button Of(string name) => w.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Events for " + name);
            void Press(Button b)
            {
                b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
            string Text(string name) => Of(name).GetVisualDescendants().OfType<TextBlock>().Single().Text!;
            Assert.DoesNotContain(w.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "Events for Hello");
            Press(w.GetVisualDescendants().OfType<MacroCard>().Single(c => c.Macro == m));
            Press(w.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Events"));
            var d = w.OwnedWindows.OfType<MacroEventsWindow>().Single();
            Button In(string text) => d.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == text);
            Press(In("Program"));
            Assert.False(In("OK").IsEnabled);
            d.GetVisualDescendants().OfType<TextBox>().Single(t => t.Watermark == "Such as chrome").Text = "game.exe";
            Press(In("Device"));
            await Wait.Until(() =>
            {
                Dispatcher.UIThread.RunJobs();
                return d.GetVisualDescendants().OfType<ComboBox>().Any(b => AutomationProperties.GetName(b) == "Device" && b.Items.Contains("USB: Memory stick"));
            }, "the devices");
            var devices = d.GetVisualDescendants().OfType<ComboBox>().Single(b => AutomationProperties.GetName(b) == "Device");
            devices.SelectedItem = "USB: Memory stick";
            Press(In("File or folder"));
            d.GetVisualDescendants().OfType<TextBox>().Single(t => t.Watermark?.Contains("list.txt") == true).Text = @"C:\Downloads\list.txt";
            Dispatcher.UIThread.RunJobs();
            Press(In("Lock"));
            Assert.True(In("OK").IsEnabled);
            UiTests.Shot(d, "260-macro-events");
            Assert.Null(m.Events);
            Press(In("OK"));
            Assert.Equal(["game.exe", "usb:VID_0781&PID_5581", @"C:\Downloads\list.txt", ""], m.Events!.Select(e => e.Target));
            Assert.Equal("4 events", Text("Hello"));
            UiTests.Shot(w, "261-macro-event-buttons");

            long now = Environment.TickCount64;
            await model.LookAtEvents(now);
            Assert.Empty(input.Log);
            source.Open.Add("game");
            string? title = null;
            model.MacrosRunningChanged += () => title ??= model.Running.Select(model.RunTitle).FirstOrDefault();
            await model.LookAtEvents(now += 1000);
            await Wait.Until(() => input.Log.Contains("text:hello"), "the macro");
            await Task.Delay(100);
            Assert.Single(input.Log);
            if (title != null) Assert.Equal("Event game opens: Hello", title);

            // Turned off, it stays in the list.
            foreach (var e in m.Events!) e.On = false;
            model.Touch();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Events off", Text("Hello"));
            source.Open.Remove("game");
            await model.LookAtEvents(now += 5000);
            source.Open.Add("game");
            await model.LookAtEvents(now + 1000);
            await Task.Delay(50);
            Assert.Single(input.Log);
            w.Close();
        }
        finally { File.Delete(Paths.Config); }
    }

    [Fact]
    public void Only_whole_devices_have_a_model()
    {
        Assert.Equal("VID_046D&PID_C547", WindowsEvents.ModelOf(@"USB\VID_046D&PID_c547\123"));
        Assert.Null(WindowsEvents.ModelOf(@"USB\VID_046D&PID_C547&MI_01\6&1"));
        Assert.Null(WindowsEvents.ModelOf(@"USB\ROOT_HUB30\4&1"));
    }

    /// <summary>Does nothing off Windows. The GitHub build runs it on Windows.</summary>
    [Fact]
    public void Windows_tells_what_is_going_on()
    {
        if (!OperatingSystem.IsWindows()) return;
        var w = new WindowsEvents();
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        Assert.Contains(me.ProcessName, w.Programs());
        Assert.NotNull(w.Plugged());
        Assert.All(w.PluggedNames(), p => Assert.NotEmpty(p.Name));
        Assert.Equal(false, w.Locked());
    }
}
