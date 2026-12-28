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

    static void AddStep(Window w, string text)
    {
        var add = w.GetVisualDescendants().OfType<Button>().First(x => x.Content as string == "Add" && x.IsEffectivelyVisible);
        var item = ((MenuFlyout)add.Flyout!).Items.OfType<MenuItem>().First(i => i.Header as string == text);
        item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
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
    public async Task Update_is_offered_and_waits_for_the_person()
    {
        string exe = Path.Combine(Directory.CreateTempSubdirectory().FullName, "DeviceMacro.exe");
        File.WriteAllText(exe, "old");
        var (updater, web) = UpdaterTests.Make(UpdaterTests.Release("v9.0.0"), exe);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), updater);
        var w = new MainWindow(model);
        w.Show();
        int restarts = 0;
        w.RestartRequested += () => restarts++;
        Click(w, "Check for updates");
        await Wait.Until(() => !model.UpdateBusy, "check");
        Shot(w, "8-update");
        Assert.Equal(0, web.Downloads);
        Click(w, "Update now");
        await Wait.Until(() => restarts == 1, "install");
        Assert.Equal(1, web.Downloads);
        Assert.NotEqual("old", File.ReadAllText(exe));
        w.Close();
    }

    [AvaloniaFact]
    public async Task Lights_go_to_the_keyboards_memory_only_after_a_yes()
    {
        var keyboard = new FakeKeyboard { Memory = new FakeMemory() };
        keyboard.Memory.Fill(0, ("PROFILE.MAP", [0x41, 0, 0, 0]), ("PROFILE.I", new byte[268]));
        using var model = new AppModel(keyboard, new FakeInput());
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        await Wait.Until(() => model.Session.Status.Connected, "connection");
        var save = w.GetVisualDescendants().OfType<Button>().First(x => x.Content as string == "Save to keyboard" && x.Flyout != null);
        save.Flyout!.ShowAt(save);
        Shot(w, "9-save-to-keyboard");
        Assert.Equal(0, keyboard.Memory.Commits);
        var yes = ((StackPanel)((StackPanel)((Flyout)save.Flyout).Content!).Children.Last()).Children.OfType<Button>().Single();
        yes.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.False(save.IsEnabled);
        for (int i = 0; i < 1000 && model.MemoryBusy; i++) await Task.Delay(10);
        Shot(w, "10-saved");
        Assert.Contains("saved in keyboard profile 1", model.Notice);
        Assert.Equal([1, 0, 0, 0], keyboard.Memory.Slots[0]["lghtcnt.cnt"]);
        w.Close();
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

        w.View.Focus();
        w.KeyPress(Key.A, RawInputModifiers.Control, PhysicalKey.A, null);
        Assert.Equal(KeyMap.ForLayout(true).Count, w.View.Selected.Count);
        Shot(w, "4-select-all");

        w.Tabs.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        w.MouseDown(Center(w, "G3"), Avalonia.Input.MouseButton.Left);
        w.MouseUp(Center(w, "G3"), Avalonia.Input.MouseButton.Left);
        Assert.Equal(2, w.Macros.Slot);
        Shot(w, "5-empty");

        // A shortcut set by pressing it, in either order.
        var g3 = model.Profile.GKeys[2];
        AddStep(w, "Shortcut");
        Click(w, "Set by pressing keys");
        w.KeyPress(Key.A, RawInputModifiers.None, PhysicalKey.A, "a");
        w.KeyPress(Key.LeftCtrl, RawInputModifiers.None, PhysicalKey.ControlLeft, null);
        w.KeyRelease(Key.A, RawInputModifiers.None, PhysicalKey.A, "a");
        w.KeyRelease(Key.LeftCtrl, RawInputModifiers.None, PhysicalKey.ControlLeft, null);
        Assert.Equal(["ControlLeft", "KeyA"], g3.Steps.Single().Shortcut!);

        AddStep(w, "Type text");
        AddStep(w, "Bring a window to the front");
        g3.Steps[2].Target = "notepad";
        Click(w, "↑");
        Click(w, "↑");
        Assert.Equal([StepKind.Focus, StepKind.Shortcut, StepKind.Text], g3.Steps.Select(s => s.Kind));
        AddStep(w, "Wait"); // lands below the selected step
        Assert.Equal(StepKind.Wait, g3.Steps[1].Kind);
        Click(w, "↓");
        Click(w, "Remove");
        Assert.Equal([StepKind.Focus, StepKind.Shortcut, StepKind.Text], g3.Steps.Select(s => s.Kind));
        AddStep(w, "Key");
        AddStep(w, "Open a program, file or website");
        AddStep(w, "Media control");
        AddStep(w, "Mouse click");
        Shot(w, "6-steps");

        w.Macros.Pick(4);
        AddStep(w, "Mouse click");
        AddStep(w, "Move mouse");
        AddStep(w, "Key");
        var g5 = model.Profile.GKeys[4].Steps;
        foreach (var how in w.GetVisualDescendants().OfType<ComboBox>().Where(c => c.ItemsSource is string[] { Length: 3 } o && o[1] == "Hold down").ToList())
            how.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((StepKind.MouseDown, 500), (g5[0].Kind, g5[0].Ms));
        Assert.Equal((StepKind.KeyDown, 500), (g5[2].Kind, g5[2].Ms));
        Shot(w, "7-hold");
        Click(w, "Stop all macros");

        w.Macros.Pick(3);
        Dispatcher.UIThread.RunJobs();
        Click(w, "Record keys");
        w.KeyPress(Key.B, RawInputModifiers.None, PhysicalKey.B, "b");
        w.KeyPress(Key.B, RawInputModifiers.None, PhysicalKey.B, "b"); // auto-repeat
        await Task.Delay(30);
        w.KeyRelease(Key.B, RawInputModifiers.None, PhysicalKey.B, "b");
        Click(w, "Stop recording");
        Assert.Equal([StepKind.KeyDown, StepKind.Wait, StepKind.KeyUp], model.Profile.GKeys[3].Steps.Select(s => s.Kind));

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
