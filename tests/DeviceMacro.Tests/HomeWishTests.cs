using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.App.Images;
using DeviceMacro.Core;
using MouseButton = Avalonia.Input.MouseButton;
using SkiaSharp;

namespace DeviceMacro.Tests;

/// <summary>The choices of the home page and its settings, without a window.</summary>
public class HomeSettingsTests
{
    static readonly DateTime Now = new(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Broken_settings_are_repaired()
    {
        var c = Config.Parse("""{"Home":{"Sections":null,"Hidden":[null,"apps","apps"]},"OwnThemes":[null,{"Id":"a","Accent":"nope"},{"Id":"b","Name":null}],"TextSize":900,"AutoBackup":{"EveryDays":-4,"Folder":" "},"Statistics":{"Macros":{"a":null}}}""");
        Assert.Equal(["apps"], c.Home.Hidden);
        Assert.Equal(("b", ""), (c.OwnThemes.Single().Id, c.OwnThemes[0].Name));
        Assert.Equal((Config.MostText, 0, null), (c.TextSize, c.AutoBackup.EveryDays, c.AutoBackup.Folder));
        Assert.Empty(c.Statistics.Macros);
        c = Config.Parse("""{"Home":null,"OwnThemes":null,"AutoBackup":null,"Statistics":null}""");
        Assert.Equal((100, 7, 30, true), (c.TextSize, c.AutoBackup.EveryDays, c.AutoBackup.KeepDays, c.AutoBackup.BeforeUpdate));
        // Somebody who had the app already is not taught to use it.
        Assert.Null(c.GuideDone);
    }

    [Fact]
    public void Updates_are_looked_for_as_often_as_chosen()
    {
        var c = Config.Fresh();
        Assert.True(c.WantsUpdateCheck(Now));
        c.UpdateCheck = UpdateCheck.Button;
        Assert.False(c.WantsUpdateCheck(Now));
        c.UpdateCheck = UpdateCheck.Weekly;
        Assert.True(c.WantsUpdateCheck(Now));
        c.UpdateChecked = Now.AddDays(-6);
        Assert.False(c.WantsUpdateCheck(Now));
        Assert.True(c.WantsUpdateCheck(Now.AddDays(1)));
        c.UpdateChecked = Now.AddYears(3); // the clock was wrong then
        Assert.True(c.WantsUpdateCheck(Now));
        Assert.Equal(UpdateCheck.Weekly, Config.Parse(c.ToJson()).UpdateCheck);
    }

    [Fact]
    public void Old_automatic_backups_go_and_nothing_else_does()
    {
        var plan = new BackupPlan();
        Assert.True(plan.IsDue(Now));
        plan.Last = Now.AddDays(-6);
        Assert.False(plan.IsDue(Now));
        Assert.True(plan.IsDue(Now.AddDays(1)));
        plan.EveryDays = 0;
        Assert.False(plan.IsDue(Now.AddYears(1)));

        string[] weekly = [.. Enumerable.Range(0, 10).Select(i => Path.Combine("f", BackupPlan.NameFor(Now.AddDays(-7 * i), i == 9 ? "-before-update" : "")))];
        string[] others = [Path.Combine("f", "holiday.zip"), Path.Combine("f", "DeviceMacro-auto-mine.zip"), Path.Combine("f", "DeviceMacro-backup-2020-01-01.zip"), Path.Combine("f", "before-restore-20200101-000000.zip")];
        Assert.All(others, f => Assert.Null(BackupPlan.MadeAt(f)));
        Assert.Equal(weekly[5..], plan.TooOld(others.Concat(weekly), Now)); // 35 days and older
        // The newest five stay whatever their age.
        Assert.Equal(weekly[5..], plan.TooOld(weekly, Now.AddYears(2)));
        plan.KeepDays = 0;
        Assert.Empty(plan.TooOld(weekly, Now.AddYears(2)));
    }

    [Fact]
    public void Home_cards_keep_the_order_and_new_ones_come_last()
    {
        var home = new HomeLayout { Sections = [HomeLayout.Recent, "gone"] };
        Assert.Equal([HomeLayout.Recent, HomeLayout.Devices, HomeLayout.Apps, HomeLayout.Statistics], home.SectionsNow);
        Assert.Equal(["b", "c", "a"], HomeLayout.Moved(["a", "b", "c"], "a", null));
        Assert.Equal(["c", "a", "b"], HomeLayout.Moved(["a", "b", "c"], "c", "a"));
    }

    [Fact]
    public async Task Played_macros_are_counted_with_the_time_that_they_save()
    {
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var played = new List<(string, double)>();
        player.Played += (id, saved) => { lock (played) played.Add((id, saved)); };
        var type = new Macro { Id = "a", Name = "Type", Steps = [new() { Kind = StepKind.Repeat, Count = 2 }, new() { Kind = StepKind.Text, Text = new string('x', 50) }, new() { Kind = StepKind.EndRepeat }, new() { Kind = StepKind.Wait, Ms = 100 }] };
        player.Press("x", type);
        await Wait.Until(() => { lock (played) return played.Count == 1; }, "played");
        Assert.Equal("a", played[0].Item1);
        Assert.InRange(played[0].Item2, 10_000, 19_950); // twice 50 letters, less the wait, which the clock of Windows can count some 16 ms too short
        // A macro that clicks for ever does not fill the numbers.
        var click = new Macro { Id = "b", Name = "Clicks", Steps = [new() { Kind = StepKind.Repeat, Count = 150 }, new() { Kind = StepKind.Text, Text = "x" }, new() { Kind = StepKind.EndRepeat }] };
        player.Press("x", click);
        await Wait.Until(() => { lock (played) return played.Count == 2; }, "played again");
        Assert.InRange(played[1].Item2, 1, 100 * 200);

        var s = new PlayStatistics();
        s.Add("a", 90_000, Now);
        s.Add("a", 60_000, Now.AddDays(1));
        s.Add("b", 0, Now);
        Assert.Equal((3, 150_000, Now, 2), (s.Times, s.SavedMs, s.Since!.Value, s.Macros["a"].Times));
        s.Off = true;
        s.Add("a", 1, Now);
        Assert.Equal(3, s.Times);
    }

    [Theory]
    [InlineData(5_000, "5 s")]
    [InlineData(600_000, "10 min")]
    [InlineData(11_520_000, "3 h 12 min")]
    [InlineData(720_000_000, "200 h")]
    public void Saved_time_is_told_shortly(double ms, string text) => Assert.Equal(text, StatisticsText.Time(ms));

    [Fact]
    public void Names_are_taken_out_of_a_fault_report()
    {
        string text = AppModel.WithoutNames(@"C:\Users\Matti\AppData\log.txt by matti on GAMEPC, mattila stays", "Matti", "GamePC", @"C:\Users\Matti");
        Assert.Equal(@"<home>\AppData\log.txt by <user> on <computer>, mattila stays", text);
        Assert.Equal("a b", AppModel.WithoutNames("a b", "a", "b", ""));
    }

    /// <summary>Whatever two colors a person chooses, every text can be read.</summary>
    [Fact]
    public void Own_themes_can_always_be_read()
    {
        byte[] steps = [0, 60, 128, 190, 255];
        Color[] colors = [.. from r in steps from g in steps from b in steps select Color.FromRgb(r, g, b)];
        static double Between(string a, string b) => ThemeMaker.Between(Color.Parse(a), Color.Parse(b));
        foreach (var back in colors)
            foreach (var accent in colors)
            {
                var t = ThemeMaker.Make("own", "Own", accent.ToString(), back.ToString());
                string about = $"{accent} on {back}: {t}";
                foreach (string under in new[] { t.Back, t.Panel, t.Well, t.Line }) Assert.True(Between(t.Muted, under) >= 4.5, about);
                string ink = t.Light ? "#000000" : "#FFFFFF";
                foreach (string under in new[] { t.Chosen, t.Banner, t.Popup! }) Assert.True(Between(ink, under) >= 4.5, about);
                Assert.True(Between("#FFFFFF", t.Accent) >= 2.9, about);
                Assert.True(Between(t.Back, t.Accent) >= 2, about);
            }
    }

    [Fact]
    public void Own_theme_goes_through_a_file()
    {
        var t = new OwnTheme { Id = "own-1", Name = "Sunset", Accent = "#FF8800", Back = "#201018" };
        var read = OwnTheme.FromFile(t.ToFile());
        Assert.Equal((t.Name, t.Accent, t.Back), (read.Name, read.Accent, read.Back));
        Assert.NotEqual(t.Id, read.Id);
        foreach (string bad in new[] { "", "{}", "[1]", """{"Name":"x","Accent":"#FFFFFF"}""", """{"DeviceMacroTheme":1,"Accent":"red and blue"}""" }) Assert.Throws<InvalidDataException>(() => OwnTheme.FromFile(bad));
    }
}

public partial class UiTests
{
    static AppModel HomeModel(FakeInput? input = null, FakeMouse? mouse = null)
    {
        File.Delete(Paths.Config);
        return new AppModel(new FakeKeyboard(), input ?? new FakeInput(), mouse: mouse ?? new FakeMouse(), headset: new FakeHeadset { Battery = 6 }, launchpad: new FakeLaunchpad(), sounds: new FakeSounds(), audio: new FakeAudio(), speech: new FakeSpeech(), desktop: new FakeDesktop(), watcher: new FakeWatcher());
    }

    static async Task<MainWindow> HomeWindow(AppModel model, int width = 1390, int height = 900)
    {
        var w = new MainWindow(model) { Width = width, Height = height };
        w.Show();
        model.Start();
        // The cards of all of them, with the battery: one that comes later makes the cards again in the middle of a test.
        await Wait.Until(() =>
        {
            Jobs(w);
            return new[] { "K95", "G502", "Launchpad", "Arctis" }.All(d => HomeNames(w, "Open ").Any(n => n.Contains(d)))
                && model.Batteries.LevelOf(model.Headset!.Device) != null;
        }, "connect");
        Jobs(w);
        return w;
    }

    static void Jobs(Window w)
    {
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    static Button ByName(Window w, string name) => w.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == name);
    static string[] HomeNames(Window w, string starts) => [.. w.GetVisualDescendants().OfType<HomeCard>().Where(c => c.IsEffectivelyVisible).Select(c => AutomationProperties.GetName(c)!).Where(n => n.StartsWith(starts))];

    [AvaloniaFact]
    public async Task Home_page_is_customized_and_restored()
    {
        using var model = HomeModel();
        var w = await HomeWindow(model);
        string[] before = HomeNames(w, "Open ");
        Click(w, "Customize");
        Jobs(w);
        Shot(w, "500-home-customize");
        // A click does not open anything now.
        var sound = CardOf(w, "Open SoundMacro");
        var at = sound.TranslatePoint(new(30, 30), w)!.Value;
        w.MouseDown(at, MouseButton.Left);
        w.MouseUp(at, MouseButton.Left);
        Assert.True(sound.IsEffectivelyVisible);
        // Dragged before the Macro Recorder.
        var first = CardOf(w, "Open Macro Recorder").TranslatePoint(new(10, 40), w)!.Value;
        w.MouseDown(at, MouseButton.Left);
        w.MouseMove(at + new Point(-20, 0), RawInputModifiers.LeftMouseButton);
        w.MouseMove(first, RawInputModifiers.LeftMouseButton);
        w.MouseUp(first, MouseButton.Left);
        Jobs(w);
        Assert.Equal("SoundMacro", model.Config.Home.AppOrder[0]);
        Press(ByName(w, "Hide ClipMacro"));
        Press(ByName(w, "Make VideoMacro bigger"));
        Press(ByName(w, "Move Recent up"));
        Press(ByName(w, "Hide Devices"));
        Jobs(w);
        // The mouse finds only what has been drawn.
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        // The order of the devices is the one of the tabs.
        var mouse = CardOf(w, "Open G502 X PLUS").TranslatePoint(new(30, 60), w)!.Value;
        var far = CardOf(w, before[0]).TranslatePoint(new(8, 60), w)!.Value;
        w.MouseDown(mouse, MouseButton.Left);
        w.MouseMove(mouse + new Point(-15, 0), RawInputModifiers.LeftMouseButton);
        // Something about a device changes in the middle of it, and the card stays with the mouse.
        model.RenameProfile("Renamed");
        Jobs(w);
        w.MouseMove(far, RawInputModifiers.LeftMouseButton);
        w.MouseUp(far, MouseButton.Left);
        Jobs(w);
        Assert.Contains(CardOf(w, "Open G502 X PLUS").GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Profile: Renamed");
        Assert.Equal(model.Mouse!.Device, model.Config.DeviceOrder[0]);
        Click(w, "Done");
        Jobs(w);
        Shot(w, "501-home-customized");
        Assert.Equal(["Open SoundMacro", "Open Macro Recorder", "Open VoiceMacro", "Open ImageMacro", "Open VideoMacro"], HomeNames(w, "Open "));
        Assert.True(CardOf(w, "Open VideoMacro").Bounds.Width > 1.9 * CardOf(w, "Open SoundMacro").Bounds.Width);
        // The button that stops all macros is always there.
        Assert.Contains(w.GetVisualDescendants().OfType<EmergencyButton>(), b => b.IsEffectivelyVisible);
        // All is kept in the settings.
        var kept = Config.Parse(model.Config.ToJson()).Home;
        Assert.Equal((model.Config.Home.Hidden.Count, 2), (kept.Hidden.Count, kept.Hidden.Count));

        Click(w, "Customize");
        Click(w, "Restore the original");
        Jobs(w);
        Press(w.GetVisualDescendants().OfType<Button>().Last(b => b.Content as string == "Restore the original"));
        Click(w, "Done");
        Jobs(w);
        Assert.Equal(before, HomeNames(w, "Open "));
        Assert.False(model.Config.Home.IsOwn);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Home_scroll_bar_is_at_the_edge_and_only_under_the_mouse()
    {
        using var model = HomeModel();
        var w = await HomeWindow(model, 1090, 640);
        var bar = w.GetVisualDescendants().OfType<ScrollBar>().Where(b => b.IsEffectivelyVisible && b.Orientation == Avalonia.Layout.Orientation.Vertical).MaxBy(b => b.Bounds.Height)!;
        Assert.InRange(bar.TranslatePoint(new(bar.Bounds.Width, 0), w)!.Value.X, 1089, 1091);
        Assert.Equal(0, bar.Opacity);
        w.MouseMove(CardOf(w, "Open G502 X PLUS").TranslatePoint(new(20, 20), w)!.Value);
        Jobs(w);
        Assert.Equal(1, bar.Opacity);
        // It can be used there, although it is outside the space of the page.
        w.MouseMove(new(1086, 400));
        Jobs(w);
        Assert.True(bar.IsPointerOver);
        Shot(w, "502-home-small");
        w.MouseMove(new(20, 600));
        Jobs(w);
        Assert.Equal(0, bar.Opacity);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Recent_cards_have_pictures_of_what_they_open()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        string image = Path.Combine(folder, "Sky.png"), sound = Path.Combine(folder, "Horn.wav"), broken = Path.Combine(folder, "Broken.png");
        using (var b = new SKBitmap(900, 500))
        {
            using (var c = new SKCanvas(b)) { c.Clear(SKColors.SteelBlue); c.DrawCircle(600, 200, 120, new() { Color = SKColors.Gold }); }
            File.WriteAllBytes(image, ImageFiles.Encode(b, ".png"));
        }
        File.WriteAllText(broken, "no image");
        SoundFiles.Save(new([[.. Enumerable.Range(0, 96000).Select(i => (float)(Math.Sin(i * 0.05) * Math.Abs(Math.Sin(i * 0.0001))))]], 48000), sound);
        using var model = HomeModel();
        model.Config.Macros.Add(new() { Id = "a", Name = "Collect ore", Steps = [new() { Kind = StepKind.Wait, Ms = 10 }, new() { Kind = StepKind.Text, Text = "x" }, new() { Kind = StepKind.Click, Button = Core.MouseButton.Left }] });
        foreach (var (kind, id) in new[] { (RecentKind.Image, broken), (RecentKind.Image, image), (RecentKind.Sound, sound), (RecentKind.Macro, "a") }) model.Config.Remember(kind, id);
        var w = await HomeWindow(model);
        List<RecentPicture> Pictures() => [.. w.GetVisualDescendants().OfType<RecentPicture>()];
        await Wait.Until(() => { Jobs(w); return Pictures() is { Count: 4 } p && p[2].Child is Image && p[1].Child is not Viewbox; }, "pictures");
        Assert.Equal(3, Pictures()[0].GetVisualDescendants().OfType<MacroEditor.Icon>().Count());
        Assert.IsType<Viewbox>(Pictures()[3].Child); // the logo of the app, when there is nothing to show
        var made = (Bitmap)(await RecentPicture.Of(model.Config.Recent.Single(r => r.Id == image)))!;
        Assert.InRange(made.PixelSize.Width, 100, 200);
        var bars = RecentPicture.Peaks(sound)!;
        Assert.True(bars.Max() == 1 && bars.Min() < 0.5);
        Shot(w, "503-home-recent");
        w.Close();
    }

    [AvaloniaFact]
    public async Task Statistics_come_to_the_home_page()
    {
        using var model = HomeModel();
        var ore = new Macro { Id = "a", Name = "Collect ore", Steps = [new() { Kind = StepKind.Text, Text = new string('x', 600) }] };
        model.Config.Macros.Add(ore);
        var w = await HomeWindow(model);
        bool Has(string text) => w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == text);
        Assert.False(Has("Time saved"));
        model.Test(ore);
        await Wait.Until(() => { Jobs(w); return Has("Time saved"); }, "statistics");
        Assert.True(Has("1 time") && Has("Collect ore"));
        model.Config.Statistics.Macros["a"].Times = 1234;
        (model.Config.Statistics.Times, model.Config.Statistics.SavedMs) = (1290, 40_000_000);
        model.ChangeStatistics(_ => { });
        await Wait.Until(() => { Jobs(w); return Has("About 11 h 6 min"); }, "new numbers");
        Shot(w, "504-home-statistics");
        model.ChangeStatistics(s => s.Off = true);
        await Wait.Until(() => { Jobs(w); return !Has("Time saved"); }, "turned off");
        w.Close();
    }

    [AvaloniaFact]
    public async Task Everything_is_found_with_one_search()
    {
        using var model = HomeModel();
        Macro ore = new() { Id = "a", Name = "Collect ore" };
        model.Config.Macros.Add(ore);
        var w = await HomeWindow(model);
        void Ask(string text)
        {
            w.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.None, null);
            Jobs(w);
            w.KeyTextInput(text);
            Jobs(w);
        }
        ListBox List() => w.GetVisualDescendants().OfType<SearchLayer>().Single().GetVisualDescendants().OfType<ListBox>().Single();
        string[] Titles() => [.. List().Items.OfType<SearchItem>().Select(i => i.Title)];
        void Enter() { w.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null); Jobs(w); }

        Ask("ore");
        Assert.Equal("Collect ore", Titles()[0]);
        Enter();
        Assert.Equal(ore, w.Recorder.Editor!.Macro);
        Ask("g502");
        Assert.Equal("G502 X PLUS", Titles()[0]);
        Enter();
        Assert.True(w.Mouse!.IsAttachedToVisualTree());
        Ask("imagem");
        Enter();
        Assert.True(w.ImageMacro.IsAttachedToVisualTree());
        Ask("battery");
        Shot(w, "505-search");
        Assert.Contains("Battery", Titles());
        w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Jobs(w);
        Assert.False(w.GetVisualDescendants().OfType<SearchLayer>().Single().IsVisible);
        Ask("keep two weeks zebra");
        Assert.Empty(Titles());
        w.GetVisualDescendants().OfType<SearchLayer>().Single().Close();
        // A setting opens with its tab, lit up.
        Ask("before an update");
        Assert.Equal("Also right before an update", Titles()[0]);
        Enter();
        Jobs(w);
        var box = w.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Also right before an update");
        Assert.True(box.IsEffectivelyVisible);
        Assert.NotNull(SettingsIndex.Lit);
        await Wait.Until(() => { Jobs(w); return SettingsIndex.Lit?.Opacity == 1; }, "the light");
        Assert.True(SettingsIndex.Lit!.Bounds.Width > box.Bounds.Width);
        Assert.False(Avalonia.Controls.Primitives.AdornerLayer.GetIsClipEnabled(SettingsIndex.Lit));
        Shot(w, "506-setting-lit");
        w.Close();
    }

    [AvaloniaFact]
    public async Task Settings_have_a_search()
    {
        using var model = HomeModel();
        var w = await HomeWindow(model);
        Click(w, "Settings");
        Jobs(w);
        Shot(w, "507-settings-general");
        var text = w.GetVisualDescendants().OfType<TextBox>().Single(t => AutomationProperties.GetName(t) == "Search the settings");
        text.Focus();
        w.KeyTextInput("charge");
        Jobs(w);
        Shot(w, "508-settings-search");
        w.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Jobs(w);
        Assert.Contains(w.GetVisualDescendants().OfType<TabItem>(), t => t is { Header: "Battery", IsSelected: true });
        Assert.Equal("", text.Text);
        // The shortcuts of the editors are found one by one, in tabs inside a tab.
        var found = w.GetVisualDescendants().OfType<HomePage>().Single().FindSettings("brush");
        Assert.Contains(found, i => i.Title == "Brush" && i.About.StartsWith("Shortcuts › ImageMacro"));
        found.First(i => i.Title == "Brush").Go();
        Jobs(w);
        Assert.Contains(w.GetVisualDescendants().OfType<TabItem>(), t => t is { Header: "ImageMacro", IsSelected: true });
        w.Close();
    }

    [AvaloniaFact]
    public async Task Own_theme_is_made_changed_and_shared()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        using var model = HomeModel();
        try
        {
            var w = await HomeWindow(model);
            Click(w, "Settings");
            w.GetVisualDescendants().OfType<TabItem>().Single(t => t.Header as string == "Theme").IsSelected = true;
            Jobs(w);
            Click(w, "Make your own");
            Jobs(w);
            var own = model.Config.OwnThemes.Single();
            Assert.Equal((own.Id, own.Id), (model.Config.Theme, Themes.Now.Id));
            var pick = w.GetVisualDescendants().OfType<Avalonia.Controls.ColorPicker>().Single(p => AutomationProperties.GetName(p) == "Background");
            pick.Color = Color.Parse("#FFF4E0");
            await Wait.Until(() => { Jobs(w); return Themes.Now.Light; }, "a light theme");
            w.GetVisualDescendants().OfType<Avalonia.Controls.ColorPicker>().Single(p => AutomationProperties.GetName(p) == "Main color").Color = Color.Parse("#FFCC00");
            await Wait.Until(() => { Jobs(w); return Color.Parse(Themes.Now.Accent) is { R: > 150, B: < 20 }; }, "a new color");
            Shot(w, "509-own-theme");
            OpenPart(w, "Home");
            string file = Path.Combine(folder, "a.devicemacro-theme");
            File.WriteAllText(file, new OwnTheme { Name = "Night", Accent = "#AA3366", Back = "#101020" }.ToFile());
            var settings = w.GetVisualDescendants().OfType<ThemeSettings>().Single();
            await settings.Open(file);
            Assert.Equal("Night", Themes.Now.Name);
            File.WriteAllText(file, "{}");
            await settings.Open(file);
            Assert.Equal(2, model.Config.OwnThemes.Count);
            Assert.Equal("Night", ThemeMaker.Of(Config.Parse(model.Config.ToJson())).Name);

            // The colors of Windows.
            FollowWindows.Instead = () => (true, Color.Parse("#D13438"));
            w.GetVisualDescendants().OfType<RadioButton>().Single(r => r.Content as string == FollowWindows.Name).IsChecked = true;
            Assert.Equal(("windows", true), (Themes.Now.Id, Themes.Now.Light));
            FollowWindows.Instead = () => (false, Color.Parse("#D13438"));
            FollowWindows.Changed(model.Config);
            Assert.Equal((false, "#D13438"), (Themes.Now.Light, Themes.Now.Accent));
            w.Close();
        }
        finally
        {
            FollowWindows.Instead = null;
            Themes.Use(Themes.All[0]);
        }
    }

    [AvaloniaFact]
    public async Task Texts_grow_in_every_window()
    {
        using var model = HomeModel();
        try
        {
            var w = await HomeWindow(model, 1800, 1000);
            var label = w.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Devices" && t.IsEffectivelyVisible);
            double Height() { Jobs(w); return label.TranslatePoint(new(0, label.Bounds.Height), w)!.Value.Y - label.TranslatePoint(default, w)!.Value.Y; }
            double usual = Height();
            TextZoom.Use(150);
            Assert.Equal(1.5, Height() / usual, 2);
            Shot(w, "510-text-150");
            // Clicks go where they are seen.
            var at = CardOf(w, "Open ClipMacro").TranslatePoint(new(30, 30), w)!.Value;
            w.MouseDown(at, MouseButton.Left);
            w.MouseUp(at, MouseButton.Left);
            Jobs(w);
            Assert.True(w.ClipMacro.IsAttachedToVisualTree());
            Shot(w, "511-clip-150");
            // Lists that open grow too.
            OpenPart(w, "Home");
            Jobs(w);
            var profiles = w.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible);
            profiles.IsDropDownOpen = true;
            Jobs(w);
            Shot(w, "512-list-150");
            var line = w.GetVisualDescendants().OfType<ComboBoxItem>().First();
            Assert.Equal(1.5, (line.TranslatePoint(new(0, 20), w)!.Value.Y - line.TranslatePoint(default, w)!.Value.Y) / 20, 2);
            profiles.IsDropDownOpen = false;
            var check = w.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Content as string == "Customize");
            var menu = new MenuFlyout { Items = { new MenuItem { Header = "One" } } };
            menu.ShowAt(check);
            Jobs(w);
            var item = w.GetVisualDescendants().OfType<MenuItem>().First();
            Assert.Equal(1.5, (item.TranslatePoint(new(0, 20), w)!.Value.Y - item.TranslatePoint(default, w)!.Value.Y) / 20, 2);
            menu.Hide();
            // A window that is too small gets the biggest size that fits.
            (w.Width, w.Height) = (1090, 640);
            Assert.Equal(1, Height() / usual, 2);
            TextZoom.Use(90);
            Assert.Equal(0.9, Height() / usual, 2);
            w.Close();
        }
        finally { TextZoom.Use(100); }
    }

    [AvaloniaFact]
    public async Task Guide_makes_a_first_macro()
    {
        var input = new FakeInput();
        using var model = HomeModel(input);
        Assert.False(model.Config.GuideDone);
        var w = await HomeWindow(model);
        var guide = w.GetVisualDescendants().OfType<StartGuide>().Single();
        Assert.False(guide.IsVisible); // only the real program opens it by itself
        w.ShowGuide();
        Jobs(w);
        Shot(w, "513-guide-1");
        Assert.Contains(guide.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "G502 X PLUS");
        Click(w, "Next");
        Jobs(w);
        Click(w, "Make the macro");
        var made = Assert.Single(model.Config.Macros);
        Assert.Equal(("My first macro", "Hello from DeviceMacro!"), (made.Name, made.Steps.Single().Text));
        Click(w, "Save the change");
        Assert.Single(model.Config.Macros);
        Jobs(w);
        Shot(w, "514-guide-2");
        Click(w, "Try it");
        await Wait.Until(() => { Jobs(w); return model.Config.Statistics.Times == 1; }, "the macro plays");
        Click(w, "Next");
        Jobs(w);
        Shot(w, "515-guide-3");
        Click(w, "Done");
        Assert.True(model.Config.GuideDone);
        Assert.False(guide.IsVisible);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Tray_menu_follows_the_app()
    {
        using var model = HomeModel();
        var w = await HomeWindow(model);
        var opened = new List<string?>();
        bool quit = false;
        var tray = new TrayMenu(model, opened.Add, () => quit = true);
        List<NativeMenuItem> Items() => [.. tray.Menu.Items.OfType<NativeMenuItem>()];
        NativeMenuItem Item(string starts) => Items().Single(i => i.Header!.StartsWith(starts));
        void Push(NativeMenuItem i) { ((INativeMenuItemExporterEventsImplBridge)i).RaiseClicked(); Jobs(w); }
        foreach (string part in new[] { "Macro Recorder", "SoundMacro", "VoiceMacro", "ClipMacro", "ImageMacro", "VideoMacro" }) Push(Items().First(i => i.Header == part));
        Push(Item("Open DeviceMacro"));
        Assert.Equal(["Macro Recorder", "SoundMacro", "VoiceMacro", "ClipMacro", "ImageMacro", "VideoMacro", null], opened);
        Assert.Contains(Items(), i => !i.IsEnabled && i.Header!.Contains('%'));
        model.AddProfile();
        Jobs(w);
        Assert.Equal(2, Item("Profile").Menu!.Items.Count);
        Assert.Equal("Profile: New profile", Item("Profile").Header);
        Push((NativeMenuItem)Item("Profile").Menu!.Items[0]);
        Assert.Equal(model.Config.Profiles[0], model.CommonProfile);
        Assert.Equal($"Profile: {model.Config.Profiles[0].Name}", Item("Profile").Header);
        Push(Item("SoundMacro listens"));
        await Wait.Until(() => { Jobs(w); return Item("SoundMacro listens").IsChecked; }, "listening");
        Push(Item("SoundMacro listens"));
        await Wait.Until(() => { Jobs(w); return !Item("SoundMacro listens").IsChecked; }, "listening ended");
        Push(Item("Quit"));
        Assert.True(quit);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Backups_are_made_by_themselves()
    {
        using var model = HomeModel();
        string folder = Directory.CreateTempSubdirectory().FullName;
        model.Config.AutoBackup.Folder = folder;
        for (int i = 0; i < 7; i++) File.WriteAllText(Path.Combine(folder, BackupPlan.NameFor(DateTime.Now.AddDays(-100 - i))), "");
        File.WriteAllText(Path.Combine(folder, "my own.zip"), "");
        await model.BackupIfDue(DateTime.UtcNow);
        var files = Directory.GetFiles(folder).Select(f => Path.GetFileName(f)!).Order().ToList();
        Assert.Equal(BackupPlan.Always + 1, files.Count);
        Assert.Contains("my own.zip", files);
        Assert.NotNull(await model.OpenBackup(Path.Combine(folder, files.Where(f => BackupPlan.MadeAt(f) != null).Max()!)));
        await model.BackupIfDue(DateTime.UtcNow);
        Assert.Equal(files.Count, Directory.GetFiles(folder).Length);
        // A folder that can't be used is told once.
        (model.Config.AutoBackup.Last, model.Config.AutoBackup.Folder) = (null, Path.Combine(folder, "my own.zip", "x"));
        int told = 0;
        model.NoticeChanged += _ => told++;
        await model.BackupIfDue(DateTime.UtcNow);
        await model.BackupIfDue(DateTime.UtcNow);
        Assert.Equal(1, told);
    }

    [AvaloniaFact]
    public async Task Fault_report_shows_all_that_it_has()
    {
        using var model = HomeModel();
        var w = await HomeWindow(model);
        Log.Write("Something odd happened");
        string report = await model.FaultReport();
        Assert.Contains("Something odd happened", report);
        Assert.Contains("G502 X PLUS", report);
        Assert.Contains($"Version {Updater.CurrentVersion}", report);
        var window = new ReportWindow(model, report);
        _ = window.Open(w);
        Jobs(window);
        Shot(window, "516-report");
        Assert.Equal(report.ReplaceLineEndings(), window.GetVisualDescendants().OfType<TextBox>().Single().Text!.ReplaceLineEndings());
        window.Close();
        w.Close();
    }

    [AvaloniaFact]
    public async Task Fades_end_in_full_sight()
    {
        using var model = HomeModel();
        var w = await HomeWindow(model);
        Assert.False(Motion.On);
        Motion.Begin();
        try
        {
            Motion.Use(false);
            OpenPart(w, "ClipMacro");
            OpenPart(w, "Home");
            w.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.None, null);
            for (int i = 0; i < 20; i++)
            {
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                await Task.Delay(15);
            }
            Shot(w, "517-after-fades");
            Assert.True(w.GetVisualDescendants().OfType<SearchLayer>().Single().IsVisible);
        }
        finally { Motion.Use(true); }
        w.Close();
    }
}
