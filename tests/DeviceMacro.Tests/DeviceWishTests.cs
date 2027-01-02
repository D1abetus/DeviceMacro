using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using static DeviceMacro.Tests.UiTests;

namespace DeviceMacro.Tests;

/// <summary>What the person chose from the list of ideas for the devices.</summary>
public class DeviceWishTests
{
    /// <summary>The main window with these devices, open on the devices.</summary>
    internal static async Task<(AppModel, MainWindow)> Window(Func<AppModel> make, string tab, double width = 1390, double height = 900, Action<Config>? set = null)
    {
        File.Delete(Paths.Config);
        if (set != null)
        {
            var c = Config.Fresh();
            set(c);
            Directory.CreateDirectory(Path.GetDirectoryName(Paths.Config)!);
            File.WriteAllText(Paths.Config, c.ToJson());
        }
        var model = make();
        var w = new MainWindow(model) { Width = width, Height = height };
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        await OpenTab(w, tab);
        return (model, w);
    }

    internal static async Task OpenTab(MainWindow w, string tab)
    {
        DeviceCard? Card() => w.GetVisualDescendants().OfType<DeviceCard>().FirstOrDefault(c => AutomationProperties.GetName(c) == tab);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Card() != null; }, tab);
        Press(Card()!);
        Dispatcher.UIThread.RunJobs();
    }

    internal static void End(AppModel model, MainWindow w)
    {
        w.Close();
        model.Dispose();
        Themes.Use(Themes.Find("dark"));
        File.Delete(Paths.Config);
    }

    static void Choose(Window w, string now, string other)
    {
        var box = w.GetVisualDescendants().OfType<ComboBox>().First(b => b.IsEffectivelyVisible && b.ItemsSource is string[] s && s.Contains(now) && s.Contains(other));
        box.SelectedIndex = Array.IndexOf((string[])box.ItemsSource!, other);
        Dispatcher.UIThread.RunJobs();
    }

    static CheckBox Box(Window w, string text) => w.GetVisualDescendants().OfType<CheckBox>().First(b => b.IsEffectivelyVisible && b.Content as string == text);
    internal static bool Sees(Window w, string text) => w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text?.Contains(text) == true);

    [AvaloniaFact]
    public async Task Sticks_of_a_controller_are_set_to_move_the_mouse()
    {
        var (model, w) = await Window(() => new(new FakeKeyboard(), new FakeInput(), controller: new FakeController(ControllerKind.Xbox)), "Game controller");
        try
        {
            Click(w, "Sticks as a mouse");
            Box(w, "Move the mouse with the sticks").IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Choose(w, "The left stick", "The right stick");
            Shot(w, "wish-sticks");
            Assert.Equal(new StickMouse { On = true, RightMoves = true }, model.Profile.StickMouse);
        }
        finally { End(model, w); }
    }

    [AvaloniaFact]
    public async Task Light_shows_are_drawn_on_the_Launchpads_page_and_music_lights_its_pads()
    {
        var (model, w) = await Window(() => new(new FakeKeyboard(), new FakeInput(), launchpad: new FakeLaunchpad()), "Launchpad", set: c => c.Profiles[0].SetLook(new("1", 2, 3), new PadLook { Color = "#EF4444", Effect = PadEffect.Steady }));
        try
        {
            var page = w.Launchpad!;
            await Wait.Until(() => model.Launchpad!.Status.Connected, "Launchpad");
            Shot(w, "wish-pads");
            Click(w, "Light shows");
            Click(w, "+ New");
            var editor = w.GetVisualDescendants().OfType<ShowEditor>().Single();
            Dispatcher.UIThread.RunJobs();
            Point At(int x, int y) => editor.View.TranslatePoint(editor.View.PointOf(x, y), w)!.Value;
            void Line((int X, int Y) from, (int X, int Y) to, Avalonia.Input.MouseButton b = Avalonia.Input.MouseButton.Left)
            {
                w.MouseDown(At(from.X, from.Y), b);
                w.MouseMove(At(to.X, to.Y));
                w.MouseUp(At(to.X, to.Y), b);
                Dispatcher.UIThread.RunJobs();
            }
            var show = Assert.Single(model.Config.PadShows);
            Line((1, 2), (5, 2));
            Assert.Equal(["1,2", "2,2", "3,2", "4,2", "5,2"], show.Frames[0].Keys.Order());
            Line((5, 2), (4, 2), Avalonia.Input.MouseButton.Right);
            Assert.Equal(3, show.Frames[0].Count);
            Click(w, "+ Image");
            Press(w.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "↓" && b.IsEffectivelyVisible));
            Assert.Equal(["1,3", "2,3", "3,3"], show.Frames[1].Keys.Order());
            Assert.Equal(["1,2", "2,2", "3,2"], show.Frames[0].Keys.Order());
            for (int i = 0; i < 4; i++)
            {
                Click(w, "+ Image");
                Press(w.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "↓" && b.IsEffectivelyVisible));
            }
            Assert.Equal(6, show.Frames.Count);
            Shot(w, "wish-show");
            editor.OnKey(new KeyEventArgs { Key = Key.Z, KeyModifiers = KeyModifiers.Control });
            Assert.Equal(show.Frames[4].Keys, show.Frames[5].Keys);
            Click(w, "Play");
            Assert.True(model.Launchpad!.ShowRuns(show.Id));
            Click(w, "Stop");
            Assert.False(model.Launchpad!.ShowRuns(show.Id));
            Click(w, "← Back");
            Assert.True(page.View.IsEffectivelyVisible);

            Click(w, "Lights");
            Box(w, "Bars of the music on the page \"Main\"").IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Shot(w, "wish-pads-lights");
            Assert.True(model.Profile.PadPages[0].Music);
        }
        finally { End(model, w); }
    }

    [AvaloniaFact]
    public async Task Lights_have_new_effects_meters_and_one_color_for_all()
    {
        var (model, w) = await Window(() => new(new FakeKeyboard(), new FakeInput(), mouse: new FakeMouse()), "K95 RGB Platinum");
        try
        {
            Click(w, "Lights");
            Dispatcher.UIThread.RunJobs();
            var light = model.SettingsOf(DeviceIds.K95).Lighting;
            Choose(w, "Static", "Rain");
            Assert.Equal(LightEffect.Rain, light.Effect);
            Assert.True(Sees(w, "Color of the drops"));
            Shot(w, "wish-lights-rain");
            Choose(w, "Static", "Music");
            Assert.True(Sees(w, "nothing is recorded"));
            Choose(w, "Static", "Gradient of two colors");
            Choose(w, "Volume of the computer", "CPU load");
            Assert.Equal(KeyMeter.Cpu, light.Meter);
            w.Keyboard.View.Select(["Pause"]);
            Click(w, "Use the selected key");
            Assert.Equal("Pause", light.BatteryKey);
            Shot(w, "wish-lights-gradient");

            Box(w, "Same lights on all devices").IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(Sees(w, "come back when this is turned off"));
            Assert.Equal(LightEffect.Static, model.Config.LightingNow(DeviceIds.K95).Effect);
            Assert.Equal(KeyMeter.Cpu, model.Config.LightingNow(DeviceIds.K95).Meter);
            Assert.NotNull(model.Config.SetupFor(DeviceIds.G502X).Mouse!.Light);
            Shot(w, "wish-lights-same");
            Box(w, "Same lights on all devices").IsChecked = false;
            Assert.Equal(LightEffect.Gradient, model.Config.LightingNow(DeviceIds.K95).Effect);
        }
        finally { End(model, w); }
    }

    [AvaloniaFact]
    public async Task Pictures_grow_show_lights_and_are_light_in_a_light_theme()
    {
        static void Set(Config c)
        {
            var b = c.Current.ButtonsOf(DeviceIds.K95);
            b["G1"] = new() { Kind = ActionKind.Key, Key = "KeyA" };
            b["KeyR"] = new() { Kind = ActionKind.Shortcut, Shortcut = ["ControlLeft", "KeyR"] };
            c.Current.ButtonsOf(DeviceIds.G502X)["Back"] = new() { Kind = ActionKind.Media, Media = MediaAction.PlayPause };
            c.Current.Lighting.BaseColor = "#8A00FF";
            c.Current.Mouse = new() { Light = new() { Color = "#00E5FF", Brightness = 100 } };
        }
        var (model, w) = await Window(() => new(new FakeKeyboard(), new FakeInput(), mouse: new FakeMouse()), "G502 X PLUS", set: Set);
        try
        {
            var view = w.Mouse!.View;
            double usual = view.Bounds.Width * 436 / 1140;
            Assert.True(view.Bounds.Height > usual * 1.1, $"{view.Bounds.Height} {usual}");
            // Each button is still where it is drawn, and clicking finds it.
            foreach (string id in new[] { "Forward", "Left", "Profile", "TiltRight" })
            {
                var at = view.TranslatePoint(view.PointOf(id), w)!.Value;
                w.MouseDown(at, Avalonia.Input.MouseButton.Left);
                Assert.Equal(id, view.Selected);
                w.MouseUp(at, Avalonia.Input.MouseButton.Left);
                w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                w.Mouse.StopCapture();
                Dispatcher.UIThread.RunJobs();
            }
            Shot(w, "wish-mouse-big");
            model.Config.LightsInPictures = true;
            model.Touch();
            Shot(w, "wish-mouse-lit");
            await OpenTab(w, "K95 RGB Platinum");
            Shot(w, "wish-keys-lit");
            Themes.Use(Themes.Find("light"));
            Shot(w, "wish-keys-light");
            await OpenTab(w, "G502 X PLUS");
            Shot(w, "wish-mouse-light");
            await OpenTab(w, "K95 RGB Platinum");
            model.Config.LightsInPictures = false;
            Click(w, "Lights");
            Shot(w, "wish-lights-light");
        }
        finally { End(model, w); }
    }

    [AvaloniaFact]
    public async Task A_bubble_tells_about_a_new_profile_and_speed()
    {
        var (model, w) = await Window(() => new(new FakeKeyboard(), new FakeInput(), mouse: new FakeMouse()), "G502 X PLUS");
        try
        {
            bool busy = true;
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Session.Status.Connected; }, "keyboard");
            var seen = new List<string>();
            ChangeBubble? last = null;
            ChangeBubble.Watch(model, () => w.Pages, () => busy, b => { seen.Add(b.Text); last = b; });
            model.Config.Profiles.Add(new() { Name = "Gaming" });
            model.Touch();
            model.Select(1);
            Assert.Empty(seen); // the person sees it in the window
            busy = false;
            model.Select(0);
            Assert.Equal([$"{model.Config.Profiles[0].Name} | Profile on all devices"], seen);
            model.Select(1, DeviceIds.G502X);
            Assert.Equal("Gaming | Profile of G502 X PLUS", seen[^1]);
            Shot(last!, "wish-bubble");
            int before = seen.Count;
            model.Touch();
            Assert.Equal(before, seen.Count);
            model.TellSpeed(DeviceIds.G502X, 1600);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("1600 DPI | G502 X PLUS", seen[^1]);
            model.Config.NoChangeNotices = true;
            model.Select(0);
            Assert.Equal(before + 1, seen.Count);
            last!.Close();
        }
        finally { End(model, w); }
    }

    [AvaloniaFact]
    public async Task Stream_Deck_has_icons_styles_and_keys_that_show_states()
    {
        static void Set(Config c)
        {
            var b = c.Current.ButtonsOf(DeviceIds.StreamDeck);
            b["1/0,0"] = new() { Kind = ActionKind.Step, Step = new() { Kind = StepKind.Discord, Discord = DiscordAction.Microphone } };
            b["1/1,0"] = new() { Kind = ActionKind.Media, Media = MediaAction.Next };
            b["1/2,0"] = new() { Kind = ActionKind.Clock };
            b["1/3,0"] = new() { Kind = ActionKind.Shortcut, Shortcut = ["ControlLeft", "KeyC"] };
            b["1/4,0"] = new() { Kind = ActionKind.Variable, Variable = "score" };
            b["1/0,1"] = new() { Kind = ActionKind.Page, Page = "+" };
            c.Current.DeckPages[0].Keys["1,0"] = new() { Icon = "player-track-next", Label = "Next", Color = "#15803D" };
            c.Current.DeckPages[0].Keys["3,0"] = new() { Icon = "copy", Color = "#DB2777" };
            c.Current.DeckPages[0].Keys["0,1"] = new() { Icon = "folder", Label = "Games", Color = "#EA580C" };
        }
        var (model, w) = await Window(() => new(new FakeKeyboard(), new FakeInput(), deck: new FakeDeck()) { ClaudeSetup = new(Path.Combine(Directory.CreateTempSubdirectory("claude").FullName, "settings.json"), "DeviceMacro.exe") }, "Stream Deck", set: Set);
        try
        {
            var page = w.StreamDeck!;
            page.View.Select("0,0");
            Dispatcher.UIThread.RunJobs();
            var profile = model.Config.Current;
            Shot(w, "wish-deck-plain");
            // An icon that fits is offered, and it is crossed over when the microphone is muted.
            Press(w.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Microphone"));
            Assert.Equal("microphone", profile.DeckPages[0].Keys["0,0"].Icon);
            Assert.True(Sees(w, "When it is muted"));
            Box(w, "Change the look by the state").IsChecked = false;
            Assert.True(profile.DeckPages[0].Keys["0,0"].Still);
            Assert.False(Sees(w, "When it is muted"));
            Box(w, "Change the look by the state").IsChecked = true;
            Shot(w, "wish-deck-icon");

            Click(w, "Style");
            Dispatcher.UIThread.RunJobs();
            Shot(w, "wish-deck-styles");
            var box = Box(w, "The same color on every key");
            Assert.False(box.IsChecked);
            Click(w, "Use on this page");
            Assert.Equal((DeckStyle.Neon, "#15803D", "#DB2777"), (profile.DeckPages[0].Keys["1,0"].Style, profile.DeckPages[0].Keys["1,0"].Color, profile.DeckPages[0].Keys["3,0"].Color));
            Shot(w, "wish-deck-neon");
            foreach (var (style, name) in new[] { (DeckStyle.Glass, "glass"), (DeckStyle.Single, "single") })
            {
                profile.DeckPages[0].UseStyle(style, style == DeckStyle.Single ? "#00E5FF" : null);
                model.Touch();
                Shot(w, "wish-deck-" + name);
            }
            page.View.Select("1,1");
            profile.ButtonsOf(DeviceIds.StreamDeck)["1/1,1"] = new() { Kind = ActionKind.ClaudeAnswer, Claude = ClaudeKey.Allow };
            model.Touch();
            Click(w, "Connect Claude Code");
            Dispatcher.UIThread.RunJobs();
            Shot(w, "wish-deck-claude");
            Click(w, "Connect");
            Dispatcher.UIThread.RunJobs();
            Assert.True(model.ClaudeSetup.IsConnected);
            Assert.True(Sees(w, "Connected"));
            model.ClaudeSetup.Disconnect();
            page.OnKey(new KeyEventArgs { Key = Key.Z, KeyModifiers = KeyModifiers.Control }, true);
            // A new key has the look of the page, and choosing just that does not fill the settings.
            var place = new DeckPlace("1", "3,2");
            Assert.Equal((DeckStyle.Single, "#00E5FF"), (profile.DeckLookNow(place).Style, profile.DeckLookNow(place).Color));
            profile.SetDeckLook(place, profile.DeckLookNow(place));
            Assert.Null(profile.DeckLookOf(place));
            page.OnKey(new KeyEventArgs { Key = Key.Z, KeyModifiers = KeyModifiers.Control }, true);
            Assert.Equal(DeckStyle.Glass, profile.DeckPages[0].Style);
        }
        finally { End(model, w); }
    }

    [AvaloniaFact]
    public async Task Icon_library_is_searched()
    {
        var w = new IconWindow();
        w.Show();
        var box = w.GetVisualDescendants().OfType<TextBox>().First();
        box.Text = "microphone";
        Button? Off() => w.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => AutomationProperties.GetName(b) == "Microphone off");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Off() != null; }, "the icon");
        Shot(w, "wish-icons");
        Press(Off()!);
        Assert.Equal("microphone-off", w.Chosen);
        Assert.False(w.IsVisible);
        var c = new Config { Macros = { new() { Id = "a", Name = "Open camera", Steps = [new() { Kind = StepKind.Url, Target = "https://x.y" }] } } };
        Assert.Equal(["camera", "world"], IconIdeas.For(c, new() { Kind = ActionKind.Macro, MacroId = "a" }).Take(2).Select(i => i.Name));
        Assert.Empty(IconIdeas.For(c, null));
    }

    [AvaloniaFact]
    public async Task Settings_of_devices_can_be_turned_on_and_off()
    {
        var (model, w) = await Window(() => new(new FakeKeyboard(), new FakeInput()), "K95 RGB Platinum");
        try
        {
            var d = new LayoutWindow(model);
            d.Show();
            Shot(d, "wish-settings");
            Box(d, "Tell at the edge of the screen when the profile or DPI changes").IsChecked = false;
            Box(d, "Show the lights faintly in the picture also in the Macro section").IsChecked = true;
            Assert.True(model.Config.NoChangeNotices && model.Config.LightsInPictures);
            d.Close();
        }
        finally { End(model, w); }
    }
}
