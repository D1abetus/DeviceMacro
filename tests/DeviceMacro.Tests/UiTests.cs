using Avalonia.Input.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using DeviceMacro.Tests;
using MouseButton = DeviceMacro.Core.MouseButton;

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
        w.CaptureRenderedFrame(); // the first one can still show the frame before
        Dispatcher.UIThread.RunJobs();
        var f = w.CaptureRenderedFrame();
        if (Shots != null) f?.Save(Path.Combine(Shots, name + ".png"));
    }

    /// <summary>Last picks the button lowest in the window, when the profile row has one with the same text.</summary>
    static void Click(Window w, string text, bool last = false)
    {
        var all = w.GetVisualDescendants().OfType<Button>().Where(x => x.Content as string == text && x.IsEffectivelyVisible).ToList();
        Press(last ? all[^1] : all[0]);
    }

    static string HeaderOf(MenuItem i) => i.Header as string ?? ((TextBlock)i.Header!).Text!;

    /// <summary>Picks a line in the menu of the chosen button, through its submenus.</summary>
    static void Choose(ActionPanel panel, params string[] path)
    {
        System.Collections.IEnumerable items = panel.BuildMenu().Items;
        MenuItem? item = null;
        foreach (string name in path)
        {
            item = items.OfType<MenuItem>().First(i => HeaderOf(i) == name);
            Assert.True(item.IsEnabled);
            items = item.Items;
        }
        item!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    static void Press(Button b)
    {
        Assert.True(b.IsEffectivelyEnabled);
        b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>The keyboard's page opens a moment after it connects, when the window hears of it.</summary>
    static bool Showing(MainWindow w)
    {
        Dispatcher.UIThread.RunJobs();
        return w.Keyboard.IsEffectivelyVisible && w.Keyboard.View.Bounds.Width > 0;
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
        double u = (w.Keyboard.View.Bounds.Width - 24) / KeyMap.Width;
        var k = KeyMap.All.First(x => x.Id == id);
        return w.Keyboard.View.TranslatePoint(new Point(12 + (k.X + k.W / 2) * u, 12 + (k.Y + k.H / 2) * u), w)!.Value;
    }

    [Fact]
    public void Every_macro_key_can_be_pressed_and_recorded()
    {
        var pressable = Enum.GetValues<PhysicalKey>().Select(MacroEditor.KeyId).ToHashSet();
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
        Shot(w, "12-update");

        var notice = w.GetVisualDescendants().OfType<SelectableTextBlock>().Single(t => t.Text!.StartsWith("Version 9.0.0"));
        var start = notice.TranslatePoint(new Point(1, notice.Bounds.Height / 2), w)!.Value;
        var end = notice.TranslatePoint(new Point(notice.Bounds.Width - 1, notice.Bounds.Height / 2), w)!.Value;
        w.MouseDown(start, Avalonia.Input.MouseButton.Left);
        w.MouseMove(end, RawInputModifiers.LeftMouseButton);
        w.MouseUp(end, Avalonia.Input.MouseButton.Left);
        w.KeyPress(Key.C, RawInputModifiers.Control, PhysicalKey.C, "c");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(notice.Text, await w.Clipboard!.TryGetTextAsync());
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
        keyboard.Memory.Fill(0, ("PROFILE.I", [0x49, .. new byte[267]]), ("PROFILE.DAT", [0x50, 1, 0, 0]), ("PROFILE.MAP", [0x41, 0, 0, 0]), ("lghtcnt.cnt", new byte[4]));
        using var model = new AppModel(keyboard, new FakeInput());
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        await Wait.Until(() => model.Session.Status.Connected && Showing(w), "connection");
        var save = w.GetVisualDescendants().OfType<Button>().First(x => x.Content as string == "Save to keyboard" && x.Flyout != null);
        save.Flyout!.ShowAt(save);
        Shot(w, "14-save-to-keyboard");
        Assert.Equal(0, keyboard.Memory.Commits);
        var yes = ((StackPanel)((StackPanel)((Flyout)save.Flyout).Content!).Children.Last()).Children.OfType<Button>().Single();
        yes.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.False(save.IsEnabled);
        for (int i = 0; i < 1000 && model.MemoryBusy; i++) await Task.Delay(10);
        Shot(w, "15-saved");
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
        await Wait.Until(() => model.Session.Status.Connected && Showing(w), "connect");
        Shot(w, "1-lights");

        var a = Center(w, "KeyA");
        w.MouseDown(a, Avalonia.Input.MouseButton.Left);
        w.MouseUp(a, Avalonia.Input.MouseButton.Left);
        Assert.Equal(["KeyA"], w.Keyboard.View.Selected);
        var red = w.GetVisualDescendants().OfType<Button>().First(b => ToolTip.GetTip(b) as string == "#FF0000");
        red.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("#FF0000", model.Profile.Lighting.Keys["KeyA"]);
        Assert.Single(model.Profile.Lighting.Keys);

        w.MouseDown(Center(w, "KeyQ"), Avalonia.Input.MouseButton.Left);
        w.MouseMove(Center(w, "KeyC"));
        w.MouseUp(Center(w, "KeyC"), Avalonia.Input.MouseButton.Left);
        Assert.Contains("KeyS", w.Keyboard.View.Selected);
        Assert.Single(model.Profile.Lighting.Keys);
        Shot(w, "2-selected");

        var shade = w.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ColorSpectrum>().First();
        var spot = shade.TranslatePoint(new Point(200, 60), w)!.Value;
        w.MouseMove(spot);
        w.MouseDown(spot, Avalonia.Input.MouseButton.Left);
        w.MouseUp(spot, Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(w.Keyboard.View.Selected.Order(), model.Profile.Lighting.Keys.Keys.Order());
        Assert.NotEqual("#FF0000", model.Profile.Lighting.Keys["KeyS"]);

        model.Profile.Lighting.Effect = LightEffect.Wave;
        model.Touch();
        Shot(w, "3-wave");

        w.Keyboard.View.Focus();
        w.KeyPress(Key.A, RawInputModifiers.Control, PhysicalKey.A, null);
        Assert.Equal(KeyMap.ForLayout(true).Count, w.Keyboard.View.Selected.Count);
        Shot(w, "4-select-all");

        w.Keyboard.Tabs.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        w.MouseDown(Center(w, "G3"), Avalonia.Input.MouseButton.Left);
        w.MouseUp(Center(w, "G3"), Avalonia.Input.MouseButton.Left);
        Assert.Equal("G3", w.Keyboard.Buttons.Button);
        Shot(w, "5-g-key-menu");
        ButtonAction Action(string id) => model.Profile.Buttons[DeviceIds.K95][id];

        // A macro opened by mistake leaves nothing behind.
        Assert.True(w.GetVisualDescendants().OfType<OverlayPopupHost>().Any()); // the click opened the menu
        w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Choose(w.Keyboard.Buttons, "Macro");
        Click(w, "Create");
        Assert.False(w.Keyboard.View.IsEffectivelyVisible); // room for the macro tool
        Click(w, "← Back");
        Assert.Empty(model.Config.Macros);
        Click(w, "← Back");
        Assert.True(w.Keyboard.View.IsEffectivelyVisible);
        Assert.False(model.Profile.Buttons[DeviceIds.K95].ContainsKey("G3"));

        Choose(w.Keyboard.Buttons, "Macro");
        Click(w, "Create");
        var g3 = model.Config.FindMacro(Action("G3").MacroId)!;
        // A shortcut set by pressing it, in either order.
        AddStep(w, "Shortcut");
        Click(w, "Set by pressing keys");
        w.KeyPress(Key.A, RawInputModifiers.None, PhysicalKey.A, "a");
        w.KeyPress(Key.LeftCtrl, RawInputModifiers.None, PhysicalKey.ControlLeft, null);
        w.KeyRelease(Key.A, RawInputModifiers.None, PhysicalKey.A, "a");
        w.KeyRelease(Key.LeftCtrl, RawInputModifiers.None, PhysicalKey.ControlLeft, null);
        Assert.Equal(["ControlLeft", "KeyA"], g3.Steps.Single().Shortcut!);

        AddStep(w, "Type text");
        g3.Steps[1].Text = "Hello";
        g3.Steps[1].Ms = 40;
        AddStep(w, "Activate window");
        g3.Steps[2].Target = "notepad";
        Click(w, "↑");
        Click(w, "↑");
        Assert.Equal([StepKind.Focus, StepKind.Shortcut, StepKind.Text], g3.Steps.Select(s => s.Kind));
        AddStep(w, "Wait"); // lands below the selected step
        Assert.Equal(StepKind.Wait, g3.Steps[1].Kind);
        Click(w, "↓");
        Click(w, "Delete", last: true);
        Assert.Equal([StepKind.Focus, StepKind.Shortcut, StepKind.Text], g3.Steps.Select(s => s.Kind));
        AddStep(w, "Mouse move");
        AddStep(w, "Open file");
        AddStep(w, "Open URL");
        g3.Steps[^1].Target = "youtube.com";
        AddStep(w, "Media button");
        foreach (var (step, down) in new[] { ("Key", StepKind.KeyDown), ("Mouse click", StepKind.MouseDown) })
        {
            AddStep(w, step);
            void How(int index)
            {
                w.GetVisualDescendants().OfType<ComboBox>().First(c => c.ItemsSource is string[] { Length: 4 } o && o[1] == "Press down").SelectedIndex = index;
                Dispatcher.UIThread.RunJobs();
            }
            How(1);
            Assert.Equal((down, null), (g3.Steps[^1].Kind, g3.Steps[^1].Ms));
            How(3);
            Assert.Equal((down, 500), (g3.Steps[^1].Kind, g3.Steps[^1].Ms));
        }
        Shot(w, "6-macro-tool");
        Click(w, "Close step");
        Click(w, "← Back");
        Shot(w, "7-macro-list");
        Click(w, "← Back");
        Click(w, "Stop all macros");

        // Another G-key can use the same macro, and record its own.
        w.Keyboard.Buttons.Pick("G4");
        Dispatcher.UIThread.RunJobs();
        Choose(w.Keyboard.Buttons, "Macro");
        Click(w, "Create");
        Click(w, "Record keys");
        w.KeyPress(Key.B, RawInputModifiers.None, PhysicalKey.B, "b");
        w.KeyPress(Key.B, RawInputModifiers.None, PhysicalKey.B, "b"); // auto-repeat
        await Task.Delay(30);
        w.KeyRelease(Key.B, RawInputModifiers.None, PhysicalKey.B, "b");
        Click(w, "Stop recording");
        Assert.Equal([StepKind.KeyDown, StepKind.Wait, StepKind.KeyUp], model.Config.FindMacro(Action("G4").MacroId)!.Steps.Select(s => s.Kind));
        Click(w, "← Back");
        Click(w, "← Back");
        Assert.Equal(2, model.Config.Macros.Count);

        w.Keyboard.Buttons.Pick("G5");
        Dispatcher.UIThread.RunJobs();
        Choose(w.Keyboard.Buttons, "Media buttons", "Mute");
        Assert.Equal((ActionKind.Media, MediaAction.Mute), (Action("G5").Kind, Action("G5").Media));
        Choose(w.Keyboard.Buttons, "Shortcuts", "Paste (Ctrl + V)");
        Assert.Equal(["ControlLeft", "KeyV"], Action("G5").Shortcut!);
        Choose(w.Keyboard.Buttons, "Shortcuts", "Your own shortcut");
        Click(w, "Set by pressing keys");
        w.KeyPress(Key.F5, RawInputModifiers.None, PhysicalKey.F5, null);
        w.KeyRelease(Key.F5, RawInputModifiers.None, PhysicalKey.F5, null);
        Assert.Equal(["F5"], Action("G5").Shortcut!);
        Shot(w, "8-own-shortcut");
        Click(w, "← Back");
        Shot(w, "8-overview");
        Choose(w.Keyboard.Buttons, "Key", "Alphabet", "Ö");
        Assert.Equal((ActionKind.Key, "Semicolon"), (Action("G5").Kind, Action("G5").Key));
        Choose(w.Keyboard.Buttons, "Key", "Special", "Ctrl, Shift, Alt and Win", "Alt");
        Assert.Equal("AltLeft", Action("G5").Key);
        Choose(w.Keyboard.Buttons, "Mouse click", "Forward");
        Assert.Equal((ActionKind.Click, MouseButton.Forward), (Action("G5").Kind, Action("G5").Button));
        Assert.Equal("Forward", MacroText.Describe(model.Config, DeviceIds.K95, "G5", ""));
        Choose(w.Keyboard.Buttons, "Mouse click", "Middle");
        Assert.Equal((ActionKind.Click, MouseButton.Middle), (Action("G5").Kind, Action("G5").Button));
        Choose(w.Keyboard.Buttons, "Disable");
        Assert.Equal(ActionKind.Disabled, Action("G5").Kind);
        Choose(w.Keyboard.Buttons, "Default (nothing)");
        Assert.False(model.Profile.Buttons[DeviceIds.K95].ContainsKey("G5"));

        kb.Hold(KeyMap.FirstGKey);
        kb.Hold();
        model.AddProfile(false);
        Assert.Equal(2, model.Config.Profiles.Count);
        kb.Hold(KeyMap.ProfileKey);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, model.Config.Active);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Tabs_follow_the_connected_devices_and_mouse_buttons_can_be_set()
    {
        var kb = new FakeKeyboard { Present = false };
        var mouse = new FakeMouse { Plugged = false };
        var input = new FakeInput();
        using var model = new AppModel(kb, input, null, mouse);
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        string[] Tabs()
        {
            Dispatcher.UIThread.RunJobs();
            string[] names = [w.Keyboard.Title, w.Mouse!.Title];
            return [.. w.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).Select(b => ToolTip.GetTip(b) as string).Where(t => names.Contains(t)).Select(t => t!)];
        }
        Assert.Empty(Tabs());
        Shot(w, "13-no-device");
        mouse.Plugged = true;
        model.Mouse!.Reconnect();
        await Wait.Until(() => model.Mouse.Status.Connected && Tabs().Length == 1, "mouse");
        Assert.Equal(["G502 X PLUS"], Tabs());
        kb.Present = true;
        await Wait.Until(() => model.Session.Status.Connected && Tabs().Length == 2, "keyboard");
        Assert.Equal(["K95 RGB Platinum", "G502 X PLUS"], Tabs());
        Assert.True(w.Mouse!.IsEffectivelyVisible); // the open tab stays
        Shot(w, "9-mouse");

        Assert.All(w.Mouse.Buttons.BuildMenu().Items.OfType<MenuItem>().Skip(1), i => Assert.False(i.IsEnabled)); // left click is safe
        foreach (var c in G502X.Controls.Reverse())
        {
            var at = w.Mouse.View.TranslatePoint(w.Mouse.View.PointOf(c.Id), w)!.Value;
            w.MouseDown(at, Avalonia.Input.MouseButton.Left);
            w.MouseUp(at, Avalonia.Input.MouseButton.Left);
            w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); // closes the menu
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((c.Id, c.Id), (w.Mouse.View.Selected, w.Mouse.Buttons.Button));
        }
        w.Mouse.Buttons.Pick("DpiUp");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("DpiUp", w.Mouse.View.Selected);
        Choose(w.Mouse.Buttons, "Macro");
        Assert.False(w.Mouse.View.IsVisible);
        Assert.Equal(2, Tabs().Length); // the device tabs and profile row stay above the macro section
        Click(w, "Create");
        AddStep(w, "Type text");
        var macro = model.Config.Macros[^1]; // other tests may have saved some
        (macro.Name, macro.Steps[0].Text) = ("Greeting", "hi");
        model.Touch();
        Click(w, "← Back");
        Shot(w, "10-mouse-macros");
        Click(w, "← Back");
        Assert.True(w.Mouse.View.IsVisible);
        w.Mouse.Buttons.Pick("Back");
        Dispatcher.UIThread.RunJobs();
        Choose(w.Mouse.Buttons, "Shortcuts", "Copy (Ctrl + C)");
        w.Mouse.Buttons.Pick("DpiUp");
        Dispatcher.UIThread.RunJobs();
        var spot = w.Mouse.View.TranslatePoint(w.Mouse.View.PointOf("DpiDown"), w)!.Value;
        w.MouseDown(spot, Avalonia.Input.MouseButton.Left);
        w.MouseUp(spot, Avalonia.Input.MouseButton.Left);
        void Expand(string name)
        {
            Dispatcher.UIThread.RunJobs();
            w.CaptureRenderedFrame();
            w.GetVisualDescendants().OfType<MenuItem>().First(i => HeaderOf(i) == name).IsSubMenuOpen = true;
        }
        Expand("Key");
        Shot(w, "10-mouse-menu");
        Expand("Alphabet");
        await Task.Delay(300);
        Shot(w, "10-mouse-menu-key");
        w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        w.Mouse.Buttons.Pick("DpiUp");
        await Wait.Until(() => mouse.Map.Length > 0 && mouse.Map[3] == 0, "mouse setup");
        mouse.Hold(7);
        mouse.Hold();
        await Wait.Until(() => input.Log.Contains("text:hi"), "macro from the mouse");

        Click(w, "Devices");
        await Task.Delay(1500);
        Shot(w, "11-devices");
        mouse.Unplug();
        await Wait.Until(() => !model.Mouse.Status.Present && Tabs().Length == 1, "mouse gone");
        Assert.Equal(["K95 RGB Platinum"], Tabs());
        Assert.True(w.Keyboard.IsEffectivelyVisible);
        w.Close();
    }
}
