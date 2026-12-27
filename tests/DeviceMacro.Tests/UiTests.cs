using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using DeviceMacro.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace DeviceMacro.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        Environment.SetEnvironmentVariable("DEVICEMACRO_HOME", Directory.CreateTempSubdirectory().FullName);
        return AppBuilder.Configure<DeviceMacro.App.App>().UseSkia().WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}

public class UiTests
{
    static readonly string? Shots = Environment.GetEnvironmentVariable("SHOTS");

    static void Shot(Window w, string name)
    {
        Dispatcher.UIThread.RunJobs();
        var f = w.CaptureRenderedFrame();
        if (Shots != null) f?.Save(Path.Combine(Shots, name + ".png"));
    }

    static void Click(Window w, string text)
    {
        var b = w.GetVisualDescendants().OfType<Button>().First(x => x.Content as string == text && x.IsEffectivelyVisible);
        b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    static Point Center(MainWindow w, string id)
    {
        double u = (w.View.Bounds.Width - 24) / KeyMap.Width;
        var k = KeyMap.All.First(x => x.Id == id);
        return w.View.TranslatePoint(new Point(12 + (k.X + k.W / 2) * u, 12 + (k.Y + k.H / 2) * u), w)!.Value;
    }

    [Fact]
    public void Every_macro_key_can_be_pressed_and_recorded()
    {
        var pressable = Enum.GetValues<PhysicalKey>().Select(MacroPanel.KeyId).ToHashSet();
        Assert.Subset(pressable, InputKeys.All.Select(k => k.Id).ToHashSet());
    }

    [AvaloniaFact]
    public async Task Person_can_color_keys_and_record_macros()
    {
        var kb = new FakeKeyboard();
        using var model = new AppModel(kb, new FakeInput());
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        await Wait.Until(() => model.Session.Status.Connected, "connect");
        Shot(w, "1-lights");

        var a = Center(w, "KeyA");
        w.MouseDown(a, Avalonia.Input.MouseButton.Left);
        w.MouseUp(a, Avalonia.Input.MouseButton.Left);
        Assert.Equal(["KeyA"], w.View.Selected);
        var red = w.GetVisualDescendants().OfType<Button>().First(b => ToolTip.GetTip(b) as string == "#FF0000");
        red.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("#FF0000", model.Profile.Lighting.Keys["KeyA"]);
        Assert.Single(model.Profile.Lighting.Keys);

        w.MouseDown(Center(w, "KeyQ"), Avalonia.Input.MouseButton.Left);
        w.MouseMove(Center(w, "KeyC"));
        w.MouseUp(Center(w, "KeyC"), Avalonia.Input.MouseButton.Left);
        Assert.Contains("KeyS", w.View.Selected);
        Assert.Single(model.Profile.Lighting.Keys);
        Shot(w, "2-selected");

        var shade = w.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ColorSpectrum>().First();
        var spot = shade.TranslatePoint(new Point(200, 60), w)!.Value;
        w.MouseMove(spot);
        w.MouseDown(spot, Avalonia.Input.MouseButton.Left);
        w.MouseUp(spot, Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(w.View.Selected.Order(), model.Profile.Lighting.Keys.Keys.Order());
        Assert.NotEqual("#FF0000", model.Profile.Lighting.Keys["KeyS"]);

        model.Profile.Lighting.Effect = LightEffect.Wave;
        model.Touch();
        Shot(w, "3-wave");

        w.Tabs.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        w.MouseDown(Center(w, "G3"), Avalonia.Input.MouseButton.Left);
        w.MouseUp(Center(w, "G3"), Avalonia.Input.MouseButton.Left);
        Assert.Equal(2, w.Macros.Slot);

        model.Profile.GKeys[0] = new() { Kind = MacroKind.Text, Text = "gg wp" };
        model.Profile.GKeys[1] = new() { Kind = MacroKind.Launch, Target = "https://example.com" };
        model.Profile.GKeys[2].Kind = MacroKind.Shortcut;
        w.Macros.Load();
        Dispatcher.UIThread.RunJobs();
        Click(w, "Set by pressing keys");
        w.KeyPress(Key.A, RawInputModifiers.None, PhysicalKey.A, "a");
        w.KeyPress(Key.LeftCtrl, RawInputModifiers.None, PhysicalKey.ControlLeft, null);
        w.KeyRelease(Key.A, RawInputModifiers.None, PhysicalKey.A, "a");
        w.KeyRelease(Key.LeftCtrl, RawInputModifiers.None, PhysicalKey.ControlLeft, null);
        Assert.Equal(["ControlLeft", "KeyA"], model.Profile.GKeys[2].Shortcut);
        Shot(w, "4-shortcut");

        w.Macros.Pick(3);
        model.Profile.GKeys[3].Kind = MacroKind.Sequence;
        w.Macros.Load();
        Dispatcher.UIThread.RunJobs();
        Click(w, "Record keys");
        w.KeyPress(Key.B, RawInputModifiers.None, PhysicalKey.B, "b");
        w.KeyPress(Key.B, RawInputModifiers.None, PhysicalKey.B, "b"); // auto-repeat
        await Task.Delay(30);
        w.KeyRelease(Key.B, RawInputModifiers.None, PhysicalKey.B, "b");
        Click(w, "Stop recording");
        Click(w, "Add text");
        var kinds = model.Profile.GKeys[3].Steps.Select(s => s.Kind);
        Assert.Equal([StepKind.KeyDown, StepKind.Wait, StepKind.KeyUp, StepKind.Text], kinds);
        Shot(w, "5-sequence");

        kb.Hold(KeyMap.FirstGKey);
        kb.Hold();
        model.AddProfile(false);
        Assert.Equal(2, model.Config.Profiles.Count);
        kb.Hold(KeyMap.ProfileKey);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, model.Config.Active);
        w.Close();
    }
}
