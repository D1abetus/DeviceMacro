using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.App.Images;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.Tests;

public class HomeTests
{
    [Fact]
    public void Recent_things_are_kept_once_and_the_newest_is_first()
    {
        var c = Config.Fresh();
        c.Remember(RecentKind.Macro, "a");
        c.Remember(RecentKind.Sound, @"C:\Horn.wav");
        c.Remember(RecentKind.Macro, "a");
        c.Remember(RecentKind.Sound, @"c:\horn.wav");
        Assert.Equal([@"c:\horn.wav", "a"], c.Recent.Select(r => r.Id));
        for (int i = 0; i < 50; i++) c.Remember(RecentKind.Image, $"{i}.png");
        Assert.Equal((22, "49.png"), (c.Recent.Count, c.Recent[0].Id)); // 20 of each kind
        Assert.Equal(c.Recent, Config.Parse(c.ToJson()).Recent);
        Assert.Empty(Config.Parse("""{"Recent":[null,{"Kind":"Macro","Id":""}]}""").Recent);
        Assert.Empty(Config.Parse("""{"Recent":null}""").Recent);
    }

    [Theory]
    [InlineData(20, "just now")]
    [InlineData(61, "1 minute ago")]
    [InlineData(7300, "2 hours ago")]
    [InlineData(90_000, "1 day ago")]
    public void Time_since_is_told_in_words(int seconds, string text)
    {
        var now = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(text, RecentList.Ago(now.AddSeconds(-seconds), now));
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(65_900, "1:05")]
    [InlineData(3_725_000, "1:02:05")]
    public void Running_time_is_told_as_a_clock(long ms, string text) => Assert.Equal(text, RunningCard.Time(ms));

    [Fact]
    public void News_are_told_once_for_each_version()
    {
        Version At(int minor) => new(0, minor, 0);
        Assert.Equal([At(46)], News.Since(null, At(46)).Select(n => n.Version)); // from a version that had no news
        Assert.Equal([At(46), At(45)], News.Since("0.44.0", At(46)).Select(n => n.Version));
        Assert.Empty(News.Since("0.46.0", At(46)));
        Assert.Equal([At(44)], News.Since("0.43.0", At(44)).Select(n => n.Version)); // what is not here yet is not told
        Assert.Equal(News.All.OrderByDescending(n => n.Version), News.All);
    }

    /// <summary>When this fails, the version was raised without telling what is new. Add its lines to News.cs.</summary>
    [Fact]
    public void This_version_has_news() => Assert.Contains(News.All, n => n.Version == Updater.CurrentVersion);
}

public partial class UiTests
{
    static HomeCard CardOf(Window w, string name)
    {
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
        return w.GetVisualDescendants().OfType<HomeCard>().Single(c => AutomationProperties.GetName(c) == name);
    }

    [AvaloniaFact]
    public async Task Home_cards_open_devices_and_parts_and_what_was_open_last()
    {
        File.Delete(Paths.Config);
        string folder = Directory.CreateTempSubdirectory().FullName;
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), mouse: new FakeMouse(), headset: new FakeHeadset { Battery = 6 }, launchpad: new FakeLaunchpad(), sounds: new FakeSounds(), audio: new FakeAudio(), speech: new FakeSpeech(), desktop: new FakeDesktop(), watcher: new FakeWatcher());
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Session.Status.Connected && model.Mouse!.Status.Connected && model.Launchpad!.Status.Connected; }, "connect");
        Shot(w, "190-home-first");
        var lit = CardOf(w, "Open ClipMacro");
        IBrush? Edge() => ((Border)lit.Content!).BorderBrush;
        Assert.Equal(Ui.Line, Edge());
        w.MouseMove(lit.TranslatePoint(new Point(40, 40), w)!.Value);
        Assert.Equal(Color.Parse("#3CCB7F"), ((ISolidColorBrush)Edge()!).Color);
        Shot(w, "197-home-hover");
        bool On(Control c) => c.IsAttachedToVisualTree();
        void Home() => OpenPart(w, "Home");

        Press(CardOf(w, "Open G502 X PLUS"));
        Assert.True(On(w.Mouse!));
        Home();
        // A device that is open in a window of its own stays there, and the home page here.
        OpenPart(w, "DeviceMacro");
        var other = w.PopOut("DeviceMacro");
        Home();
        Assert.Equal(other, TopLevel.GetTopLevel(w.Mouse!));
        Press(CardOf(w, "Open G502 X PLUS"));
        Assert.Equal(other, TopLevel.GetTopLevel(w.Mouse!));
        Press(CardOf(w, "Open K95 RGB Platinum"));
        Assert.Equal(w, TopLevel.GetTopLevel(w.Keyboard));
        other.Close();
        foreach (var (name, part) in new (string, Control)[] { ("Macro Recorder", w.Recorder), ("MacroPad", w.MacroPad), ("SoundMacro", w.Sound!), ("VoiceMacro", w.Voice!), ("ClipMacro", w.ClipMacro), ("ImageMacro", w.ImageMacro), ("VideoMacro", w.VideoMacro) })
        {
            Home();
            Press(CardOf(w, $"Open {name}"));
            Assert.True(On(part), name);
        }

        string sound = Path.Combine(folder, "Horn.wav"), image = Path.Combine(folder, "Logo.png");
        SoundFiles.Save(new([new float[48000]], 48000), sound);
        using (var picture = new SKBitmap(20, 20)) File.WriteAllBytes(image, ImageFiles.Encode(picture, ".png"));
        Macro first = new() { Id = "a", Name = "Collect ore", Steps = [new() { Kind = StepKind.Wait, Ms = 60_000 }] }, second = new() { Id = "b", Name = "Open chest" };
        model.Config.Macros.AddRange([first, second]);
        model.Touch();
        w.Recorder.Edit(first, false);
        w.Recorder.Editor!.Close();
        w.Recorder.Edit(second, false);
        await w.ClipMacro.OpenSound(sound);
        await w.ImageMacro.OpenImage(image);
        Home();
        string[] Recent() => [.. w.GetVisualDescendants().OfType<HomeCard>().Select(c => AutomationProperties.GetName(c)!).Where(n => n.StartsWith("Edit "))];
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
        Assert.Equal(["Edit Logo.png", "Edit Horn.wav", "Edit Open chest", "Edit Collect ore"], Recent());

        Press(CardOf(w, "Edit Collect ore"));
        Assert.Equal((first, true), (w.Recorder.Editor!.Macro, On(w.Recorder)));
        Assert.Empty(model.Running); // opened, not played
        Home();
        Assert.Equal("Edit Collect ore", Recent()[0]);
        // The open macro plays, so the other one gets a window of its own.
        model.Recorder.StartPlaying(first);
        await Wait.Until(() => model.Running.Count == 1, "playing");
        Press(CardOf(w, "Edit Open chest"));
        Assert.Equal(first, w.Recorder.Editor.Macro);
        Assert.Single(model.Running);
        var window = TopLevel.GetTopLevel(model.Recorder.EditorOf(second)!) as Window;
        Assert.NotEqual(w, window);
        window!.Close();
        model.StopMacros();

        Press(CardOf(w, "Edit Horn.wav"));
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return On(w.ClipMacro); }, "the sound that is open already");
        Home();
        File.Delete(image);
        Press(CardOf(w, "Edit Logo.png"));
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Notice?.Contains("not there any more") == true; }, "missing file");
        Assert.DoesNotContain("Edit Logo.png", Recent());
        model.Config.DeleteMacro(second);
        model.Touch();
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
        Assert.Equal(["Edit Collect ore", "Edit Horn.wav"], Recent().Order());
        w.Close();
        File.Delete(Paths.Config);
        Directory.Delete(folder, true);
    }

    [AvaloniaFact]
    public async Task Home_stops_one_macro_tells_the_news_and_its_colors_rest()
    {
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), mouse: new FakeMouse(), headset: new FakeHeadset { Battery = 6 }, launchpad: new FakeLaunchpad(), sounds: new FakeSounds(), audio: new FakeAudio(), speech: new FakeSpeech());
        Assert.Equal(Updater.CurrentVersion.ToString(), model.Config.NewsSeen); // a new user has no news
        model.Config.NewsSeen = null;
        foreach (var (id, name) in new[] { ("c", "Morning routine"), ("b", "Open chest"), ("a", "Collect ore") })
        {
            model.Config.Macros.Add(new() { Id = id, Name = name });
            model.Config.Remember(RecentKind.Macro, id, DateTime.UtcNow.AddMinutes(-40 * (id[0] - 'a' + 1)));
        }
        model.Config.Remember(RecentKind.Sound, @"C:\Music\Horn.wav", DateTime.UtcNow.AddMinutes(-9));
        model.Config.Remember(RecentKind.Image, @"C:\Pictures\Logo.png", DateTime.UtcNow);
        var w = new MainWindow(model);
        w.Show();
        w.Activate();
        model.Start();
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Session.Status.Connected && model.Mouse!.Status.Connected && model.Launchpad!.Status.Connected && model.Headset!.Status.Connected; }, "connect");

        var news = w.GetVisualDescendants().OfType<NewsCard>().Single();
        Assert.True(news.IsVisible);
        Shot(w, "191-home-news");
        Press(news.GetVisualDescendants().OfType<Button>().Single());
        Assert.Equal((false, Updater.CurrentVersion.ToString()), (news.IsVisible, model.Config.NewsSeen));
        Click(w, "What's new");
        Assert.True(news.IsVisible);
        Click(w, "What's new");
        Assert.False(news.IsVisible);

        // One shortcut for stopping everything, which every part shows and can change.
        Button Key() => w.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Change the shortcut: Stop all macros");
        Assert.Equal("Add a shortcut", Key().Content);
        Press(Key());
        var ask = w.OwnedWindows.OfType<ShortcutWindow>().Single();
        Click(ask, "Set by pressing keys");
        ask.KeyPressQwerty(Avalonia.Input.PhysicalKey.F12, Avalonia.Input.RawInputModifiers.None);
        ask.KeyReleaseQwerty(Avalonia.Input.PhysicalKey.F12, Avalonia.Input.RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        ask.Close();
        Assert.Equal(["F12"], model.Config.Recorder.StopAllKeys);
        var big = w.GetVisualDescendants().OfType<EmergencyButton>().Single();
        string[] Caps()
        {
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
            return [.. big.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text!)];
        }
        Assert.Equal(["F12", "Stop all macros"], Caps());
        Assert.DoesNotContain(w.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && b.Content as string == "Add a shortcut");
        // A right-click on the button changes the shortcut and stops nothing. A click on the shortcut stops, as everywhere on the button.
        var cap = big.GetVisualDescendants().OfType<TextBlock>().First();
        var at = cap.TranslatePoint(new(4, 4), w)!.Value;
        model.Test(new Macro { Id = "a", Name = "Collect ore", Steps = [new() { Kind = StepKind.Wait, Ms = 60_000 }] });
        await Wait.Until(() => model.Running.Count == 1, "running before the clicks");
        w.MouseDown(at, Avalonia.Input.MouseButton.Right);
        w.MouseUp(at, Avalonia.Input.MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        w.OwnedWindows.OfType<ShortcutWindow>().Single().Close();
        Assert.Single(model.Running);
        w.MouseDown(at, Avalonia.Input.MouseButton.Left);
        w.MouseUp(at, Avalonia.Input.MouseButton.Left);
        await Wait.Until(() => model.Running.Count == 0, "stopped with a click on the shortcut");
        w.MouseMove(new(700, 880));
        foreach (var keys in new List<string>[] { ["ControlLeft", "F12"], ["ControlLeft", "ShiftLeft", "AltLeft", "F12"], ["ControlLeft", "ShiftLeft", "AltLeft", "MetaLeft", "NumPadEnter"], ["F12"] })
        {
            model.Config.Recorder.StopAllKeys = keys;
            model.Touch();
            Assert.Equal([.. keys.Select(KeyLabels.InMacro), "Stop all macros"], Caps());
            var hexagon = big.GetVisualDescendants().OfType<Viewbox>().Single();
            Assert.InRange(hexagon.Bounds.Width, 1, 128);
            Shot(w, $"200-stop-keys-{keys.Count}");
        }
        string[] Told(Window window)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            return [.. window.GetVisualDescendants().OfType<ShortcutRow>().First().GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "")];
        }
        foreach (string part in new[] { "DeviceMacro", "SoundMacro", "VoiceMacro", "ClipMacro" })
        {
            OpenPart(w, part);
            if (part != "ClipMacro") Assert.Contains(w.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && b.Content as string == "Stop all macros (F12)");
            Click(w, part is "SoundMacro" or "VoiceMacro" ? "Shortcut" : "Settings");
            var settings = w.OwnedWindows.Single();
            if (part == "ClipMacro") settings.GetVisualDescendants().OfType<TabControl>().Single().SelectedIndex = 2;
            Assert.Contains("F12", Told(settings));
            Shot(settings, $"198-stop-all-{part}");
            settings.Close();
        }
        OpenPart(w, "Home");

        Macro Long(string id, string name) => new() { Id = id, Name = name, Steps = [new() { Kind = StepKind.Wait, Ms = 60_000 }] };
        model.Test(Long("a", "Collect ore"));
        await Wait.Until(() => model.Running.Count == 1, "running");
        var card = w.GetVisualDescendants().OfType<RunningCard>().Single();
        Button[] Stops()
        {
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
            return [.. card.GetVisualDescendants().OfType<Button>().Where(b => b.Content as string == "Stop")];
        }
        Assert.Equal("Stop Collect ore", AutomationProperties.GetName(Assert.Single(Stops())));
        foreach (var t in Themes.All)
        {
            Themes.Use(t);
            Shot(w, $"192-home-{t.Id}");
        }
        Themes.Use(Themes.All[0]);
        (w.Width, w.Height) = (1090, 640);
        Shot(w, "193-home-small");
        (w.Width, w.Height) = (1900, 1000);
        Shot(w, "194-home-wide");
        (w.Width, w.Height) = (1390, 900);
        Press(Stops()[0]);
        await Wait.Until(() => Stops().Length == 0, "stopped");

        var colors = w.GetVisualDescendants().OfType<LiveBackground>().Single();
        double before = colors.Moment;
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return colors.Moment > before; }, "moving");
        OpenPart(w, "ClipMacro");
        Assert.False(colors.Moves);
        OpenPart(w, "Home");
        Assert.True(colors.Moves);
        Click(w, "Settings");
        var tabs = w.GetVisualDescendants().OfType<TabControl>().Single(c => c.Items.OfType<TabItem>().Any(i => i.Header as string == "Theme"));
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(i => i.Header as string == "Theme");
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
        w.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Moving colors behind the home page").IsChecked = false;
        Shot(w, "195-home-settings");
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(i => i.Header as string == "Shortcuts");
        Assert.Contains("F12", Told(w)); // the first one
        Shot(w, "199-home-shortcuts");
        Assert.Equal((true, false, false), (model.Config.PlainHome, colors.Moves, colors.IsVisible));
        Click(w, "← Back");
        Shot(w, "196-home-plain");
        w.Close();
        File.Delete(Paths.Config);
    }
}
