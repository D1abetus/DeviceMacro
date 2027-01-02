using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using static DeviceMacro.Tests.DeviceWishTests;
using static DeviceMacro.Tests.UiTests;
using Button = Avalonia.Controls.Button;

namespace DeviceMacro.Tests;

/// <summary>How long a battery lasts, a device's buttons in a file, and the way from a macro to its button.</summary>
public sealed class DeviceShareTests
{
    static readonly DateTime Start = new(2027, 1, 1, 8, 0, 0, DateTimeKind.Utc);
    static readonly Version Now = new(1, 0);

    [Fact]
    public void Battery_estimate_follows_the_use_of_the_last_days()
    {
        string file = Path.Combine(Directory.CreateTempSubdirectory("battery").FullName, "batteries.json");
        var h = new BatteryHistory(file);
        TimeSpan? Left(int percent, double hours, bool charging = false) => h.Left("g502x", new(percent, charging), Start.AddHours(hours));
        void At(double hours, int percent, bool charging = false) => h.Add("g502x", new(percent, charging), Start.AddHours(hours));
        At(0, 80);
        Assert.Null(Left(80, 1));
        At(5, 75);
        At(10, 70);
        // 1% an hour.
        Assert.Equal(70, Left(70, 10)!.Value.TotalHours, 3);
        // An idle night makes the battery last longer.
        Assert.Equal(140, Left(70, 20)!.Value.TotalHours, 3);
        // Charging counts for nothing, and neither does a full battery after a pause.
        At(20, 69, true);
        At(21, 90, true);
        Assert.Null(Left(90, 21, true));
        At(22, 90);
        At(32, 80);
        At(40, 100);
        Assert.Equal((10 + 1 + 10) / 30.0, 100 / Left(100, 40)!.Value.TotalHours, 3);
        // A level that goes back and forth is not written again and again.
        int points = h.Of("g502x").Count;
        Assert.False(h.Add("g502x", new(99, false), Start.AddHours(40.01)));
        Assert.Equal(points, h.Of("g502x").Count);
        Assert.Equal(h.Of("g502x"), new BatteryHistory(file).Of("g502x"));
        File.WriteAllText(file, "{broken");
        Assert.Empty(new BatteryHistory(file).Of("g502x"));
        // After two weeks the old ones are gone.
        h.Add("g502x", new(50, false), Start.AddDays(40));
        Assert.Single(h.Of("g502x"));
    }

    [Theory]
    [InlineData(0.5, "less than an hour")]
    [InlineData(1, "about 1 hour")]
    [InlineData(30, "about 30 hours")]
    [InlineData(80, "about 3 days")]
    [InlineData(24 * 90, "about 3 months")]
    public void Battery_time_is_told_in_words(double hours, string text) => Assert.Equal(text, BatteryWarnings.About(TimeSpan.FromHours(hours)));

    static (Config, string Home) Full()
    {
        string home = Directory.CreateTempSubdirectory("device-file").FullName;
        Directory.CreateDirectory(Path.Combine(home, Backup.Images));
        File.WriteAllText(Path.Combine(home, Backup.Images, "a.png"), "picture");
        string sound = Path.Combine(home, "boom.wav");
        File.WriteAllText(sound, "sound");
        var c = Config.Fresh();
        var show = c.AddShow();
        show.Frames[0]["1,1"] = "#FF0000";
        c.Macros.Add(new() { Id = "inner", Name = "Inner", Steps = [new() { Kind = StepKind.Sound, Target = sound }] });
        c.Macros.Add(new() { Id = "outer", Name = "Outer", HotKey = new() { Keys = ["F9"] }, Steps = [new() { Kind = StepKind.RunMacro, MacroId = "inner" }] });
        c.Macros.Add(new() { Id = "other", Name = "Other" });
        var p = c.Profiles[0];
        p.Name = "Games";
        p.ButtonsOf(DeviceIds.K95)["G1"] = new() { Kind = ActionKind.Macro, MacroId = "other" };
        p.ButtonsOf(DeviceIds.StreamDeck)["1/0,0"] = new() { Kind = ActionKind.Macro, MacroId = "outer", Ways = new() { [ButtonWay.Long] = new() { Kind = ActionKind.Step, Step = new() { Kind = StepKind.PadShow, Page = show.Id } } } };
        p.ButtonsOf(DeviceIds.StreamDeck)["1/1,0"] = new() { Kind = ActionKind.Step, Step = new() { Kind = StepKind.Sound, Target = sound } };
        p.ButtonsOf(DeviceIds.StreamDeck)["1/2,0"] = new() { Kind = ActionKind.Counter, Tool = "mine" };
        p.SetDeckLook(new("1", "0,0"), new() { Image = "a.png" });
        return (c, home);
    }

    [Fact]
    public void One_device_goes_to_another_computer_with_all_that_it_uses()
    {
        var (c, home) = Full();
        string file = Path.Combine(home, "deck.zip"), there = Directory.CreateTempSubdirectory("friend").FullName;
        DeviceFile.Prepare(file, c, c.Profiles[0], DeviceIds.StreamDeck, "Stream Deck", home, Now)();
        File.Delete(Path.Combine(home, "boom.wav"));
        var b = Backup.Read(file, Now);
        Assert.Equal((DeviceIds.StreamDeck, "Stream Deck", 2), (b.Note.Device, b.Note.DeviceName, b.Note.Format));
        Assert.Equal(["Outer", "Inner"], b.Config.Macros.Select(m => m.Name));
        Assert.Equal([DeviceIds.StreamDeck], b.Config.Profiles[0].Buttons.Keys);

        // The friend has changed a macro and a show that came from the same place, and both stay.
        var mine = Config.Fresh();
        mine.Macros.Add(new() { Id = "outer", Name = "Outer", Steps = [new() { Kind = StepKind.Text, Text = "mine" }] });
        mine.PadShows.Add(new() { Id = c.PadShows[0].Id, Name = "Mine" });
        mine.Profiles[0].ButtonsOf(DeviceIds.K95)["G1"] = new() { Kind = ActionKind.Disabled };
        // It is for the second Stream Deck.
        Backup.Unpack(b, there);
        Assert.Equal(2, DeviceFile.Into(mine, mine.Profiles[0], "streamdeck#2", b.Config));
        Assert.Empty(mine.Profiles[0].Buttons.GetValueOrDefault(DeviceIds.StreamDeck) ?? []);
        Assert.Equal(ActionKind.Disabled, mine.Profiles[0].ActionOf(DeviceIds.K95, "G1")!.Kind);
        var key = mine.Profiles[0].ActionOf("streamdeck#2", "1/0,0")!;
        var played = mine.FindMacro(key.MacroId)!;
        Assert.NotEqual("outer", played.Id);
        Assert.Equal("Inner", mine.FindMacro(Assert.Single(played.Steps).MacroId)!.Name);
        string show = key.Ways![ButtonWay.Long].Step!.Page!;
        Assert.Equal(("#FF0000", 2), (mine.FindShow(show)!.Frames[0]["1,1"], mine.PadShows.Count));
        // Files are in the friend's own folder.
        Assert.True(File.Exists(Path.Combine(there, Backup.Images, "a.png")));
        Assert.Equal("a.png", mine.Profiles[0].SettingsOf("streamdeck#2").DeckLookOf(new("1", "0,0"))!.Image);
        foreach (string? target in new[] { mine.Profiles[0].ActionOf("streamdeck#2", "1/1,0")!.Step!.Target, mine.Macros.Single(m => m.Name == "Inner").Steps[0].Target })
            Assert.True(target!.StartsWith(there) && File.Exists(target), target);
        Assert.NotEqual("mine", mine.Profiles[0].ActionOf("streamdeck#2", "1/2,0")!.Tool);
        // The one who gave it still has everything as it was.
        Assert.Equal("mine", c.Profiles[0].ActionOf(DeviceIds.StreamDeck, "1/2,0")!.Tool);

        // The same file again adds only what was changed here.
        var again = Backup.Read(file, Now);
        Backup.Unpack(again, there);
        Assert.Equal(1, DeviceFile.Into(mine, mine.Profiles[0], "streamdeck#2", again.Config));
    }

    [AvaloniaFact]
    public async Task Device_is_exported_and_imported_from_its_page_and_a_badge_leads_to_the_button()
    {
        // Days of use behind the mouse, and one charging.
        File.Delete(Paths.Batteries);
        var h = new BatteryHistory(Paths.Batteries);
        var now = DateTime.UtcNow;
        foreach (var (days, percent, charging) in new (double, int, bool)[] { (6, 62, false), (5.4, 50, false), (4.6, 38, false), (4.5, 38, true), (4.4, 100, false), (3.5, 91, false), (2.6, 80, false), (1.4, 72, false), (0.5, 66, false) })
            h.Add(DeviceIds.G502X, new(percent, charging), now.AddDays(-days));
        var (model, w) = await Window(() => new(new FakeKeyboard(), new FakeInput(), mouse: new FakeMouse()), "G502 X PLUS", set: c =>
        {
            c.Macros.Add(new() { Id = "one", Name = "Hello", Folder = Config.General, Steps = [new() { Kind = StepKind.Text, Text = "hi" }] });
            c.Profiles[0].ButtonsOf(DeviceIds.K95)["G2"] = new() { Kind = ActionKind.Macro, MacroId = "one" };
            c.Profiles[0].ButtonsOf(DeviceIds.G502X)["DpiDown"] = new() { Kind = ActionKind.Macro, MacroId = "one" };
            c.Profiles.Add(new() { Name = "Work" });
            c.Profiles[1].ButtonsOf(DeviceIds.K95)["G5"] = new() { Kind = ActionKind.Macro, MacroId = "one" };
        });
        try
        {
            string file = Path.Combine(Directory.CreateTempSubdirectory("share").FullName, "mouse.zip");
            await model.ExportDevice(file, DeviceIds.G502X, "G502 X PLUS");
            model.SettingsOf(DeviceIds.G502X).ButtonsOf(DeviceIds.G502X).Clear();
            var opening = DeviceSharing.Import(w, model, w.Mouse!, file);
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return w.OwnedWindows.Count > 0; }, "window");
            var ask = w.OwnedWindows[0];
            Shot(ask, "wish-import");
            Click(ask, "Import");
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return opening.IsCompleted; }, "import");
            Assert.Equal("Default 2", model.Profile.Name);
            Assert.Equal("one", model.Profile.ActionOf(DeviceIds.G502X, "DpiDown")!.MacroId);
            Assert.Equal("one", model.Profile.ActionOf(DeviceIds.K95, "G2")!.MacroId);
            Assert.Equal(1, model.Config.Macros.Count(m => m.Name.StartsWith("Hello")));
            // A keyboard can't use it.
            await DeviceSharing.Import(w, model, w.Keyboard, file);
            Assert.Contains("is for G502 X PLUS", model.Notice);

            w.Mouse!.Show(MouseSection.Lights);
            w.Open("Macro Recorder");
            Dispatcher.UIThread.RunJobs();
            Shot(w, "wish-badges");
            Button Badge(string name) => w.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b) is { } n && n.Contains(name) && n.EndsWith("of Hello"));
            Press(Badge("G7"));
            Dispatcher.UIThread.RunJobs();
            Assert.True(w.Mouse!.View.IsEffectivelyVisible);
            Assert.Equal("DpiDown", w.Mouse.Buttons.Button);
            w.Open("Macro Recorder");
            Dispatcher.UIThread.RunJobs();
            Press(Badge("G5"));
            Dispatcher.UIThread.RunJobs();
            Assert.True(w.Keyboard.View.IsEffectivelyVisible);
            Assert.Equal("G5", w.Keyboard.Buttons.Button);
            Assert.Contains("the profile Work", model.Notice);
            Assert.Equal("Default 2", model.Profile.Name);

            // The battery of the mouse, with days of use behind it.
            await OpenTab(w, "G502 X PLUS");
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Batteries.LeftOf(DeviceIds.G502X) != null; }, "estimate");
            Shot(w, "wish-battery-bar");
            Press(w.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Content is string t && t.Contains("%, lasts")));
            Dispatcher.UIThread.RunJobs();
            Shot(w, "wish-battery");
            Assert.True(Sees(w, "Battery of G502 X PLUS"));
        }
        finally { End(model, w); }
    }
}
