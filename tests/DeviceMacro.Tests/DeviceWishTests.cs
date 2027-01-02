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

    static void End(AppModel model, MainWindow w)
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
    static bool Sees(Window w, string text) => w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text?.Contains(text) == true);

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
