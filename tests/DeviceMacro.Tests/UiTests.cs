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
    /// <summary>Before any test, also those without a window: the folders are read once, and must never be the real ones.</summary>
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void OwnFolders()
    {
        Environment.SetEnvironmentVariable("VOICEMACRO_HOME", Directory.CreateTempSubdirectory().FullName);
        Environment.SetEnvironmentVariable("LAUNCHPADMACRO_HOME", Directory.CreateTempSubdirectory().FullName);
        Environment.SetEnvironmentVariable("DEVICEMACRO_HOME", Directory.CreateTempSubdirectory().FullName);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<DeviceMacro.App.App>().UseSkia().WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}

public partial class UiTests
{
    static readonly string? Shots = Environment.GetEnvironmentVariable("SHOTS");

    internal static void Shot(Window w, string name)
    {
        Dispatcher.UIThread.RunJobs();
        w.CaptureRenderedFrame(); // the first one can still show the frame before
        Dispatcher.UIThread.RunJobs();
        var f = w.CaptureRenderedFrame();
        if (Shots != null) f?.Save(Path.Combine(Shots, name + ".png"));
    }

    /// <summary>Last picks the button lowest in the window, when the profile row has one with the same text.</summary>
    internal static void Click(Window w, string text, bool last = false)
    {
        var all = w.GetVisualDescendants().OfType<Button>().Where(x => x.Content as string == text && x.IsEffectivelyVisible).ToList();
        // Small tools have only a picture, and their name is for screen readers.
        if (all.Count == 0) all = [.. w.GetVisualDescendants().OfType<Button>().Where(x => x.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(x) == text)];
        Press(last ? all[^1] : all[0]);
    }

    /// <summary>Presses the big button of VoiceMacro or SoundMacro, "Listen" or "Stop".</summary>
    static void PressListen(Window w, string name) =>
        Press(w.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b) == name));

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

    internal static void Press(Button b)
    {
        Assert.True(b.IsEffectivelyEnabled);
        b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Chooses a line of a menu that opens from three dots: of the "profile" or of the "device".</summary>
    internal static void More(Window w, string about, string line)
    {
        var item = Lines(w, about).Single(i => i.Header as string == line);
        w.UpdateLayout();
        // A real click, which also closes the menu.
        var at = item.TranslatePoint(new(item.Bounds.Width / 2, item.Bounds.Height / 2), w)!.Value;
        w.MouseMove(at);
        w.MouseDown(at, Avalonia.Input.MouseButton.Left);
        w.MouseUp(at, Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    internal static List<MenuItem> Lines(Window w, string about)
    {
        Press(w.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b) == $"More about the {about}"));
        return [.. w.GetVisualDescendants().OfType<MenuItem>().Where(i => i.IsEffectivelyVisible)];
    }

    /// <summary>The charge on the tab of a device, or null when it shows none.</summary>
    internal static string? Charge(Window w, string device) =>
        w.GetVisualDescendants().OfType<DeviceCard>().Single(c => c.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(c) == device).Battery;

    /// <summary>The keyboard's page opens a moment after it connects, when the window hears of it.</summary>
    static bool Showing(MainWindow w)
    {
        Dispatcher.UIThread.RunJobs();
        return w.Keyboard.IsEffectivelyVisible && w.Keyboard.View.Bounds.Width > 0;
    }

    /// <summary>A device's tab comes a moment after the device connects, when the window hears of it.</summary>
    static bool Tabs(Window w, params string[] names) => names.All(n => w.GetVisualDescendants().OfType<Button>().Any(b => ToolTip.GetTip(b) as string == n && b.IsEffectivelyVisible));

    static T? Asked<T>(Window w) where T : Window => w.OwnedWindows.OfType<T>().SingleOrDefault();

    internal static void OpenPart(MainWindow w, string name)
    {
        w.Open(name);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A step by its name in the menus, or by the name of one way of a joined step.</summary>
    internal static StepChoice Choice(string name) => StepCatalog.Groups.SelectMany(g => g.Choices).SelectMany(c => c.Ways.Select(w => w.Choice).Append(c)).First(c => c.Name == name);

    /// <summary>Picks a step from the left edge of the recorder, and says OK in its settings window. A way of a joined step is chosen at the top of that window.</summary>
    static void AddStep(Window w, string group, string text, Action<StepDialog>? set = null)
    {
        var tool = w.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Flyout is MenuFlyout && Avalonia.Automation.AutomationProperties.GetName(b) == group);
        var items = ((MenuFlyout)tool.Flyout!).Items.OfType<MenuItem>().SelectMany(i => i.ItemsSource?.OfType<MenuItem>() ?? [i]).ToList();
        StepWay? way = null;
        if (!items.Exists(i => i.Header as string == text))
        {
            var join = StepCatalog.Groups.Single(g => g.Name == group).Choices.First(c => c.Ways.Any(x => x.Choice.Name == text));
            (way, text) = (join.Ways.First(x => x.Choice.Name == text), join.Name);
        }
        items.First(i => i.Header as string == text).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        if (Asked<StepDialog>(w) is not { } d) return;
        if (way?.Label is { } label) Click(d, label);
        set?.Invoke(d);
        Dispatcher.UIThread.RunJobs();
        Click(d, "OK");
        Assert.Null(Asked<StepDialog>(w));
    }

    static Point Center(MainWindow w, string id)
    {
        w.UpdateLayout();
        return w.Keyboard.View.TranslatePoint(w.Keyboard.View.PointOf(id), w)!.Value;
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
        File.Delete(Paths.Config); // the test before may have left its settings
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
        File.Delete(Paths.Config); // the test before may have left its settings
        var keyboard = new FakeKeyboard { Memory = new FakeMemory() };
        keyboard.Memory.Fill(0, ("PROFILE.I", [0x49, .. new byte[267]]), ("PROFILE.DAT", [0x50, 1, 0, 0]), ("PROFILE.MAP", [0x41, 0, 0, 0]), ("lghtcnt.cnt", new byte[4]));
        using var model = new AppModel(keyboard, new FakeInput());
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => model.Session.Status.Connected && Showing(w), "connection");
        w.Keyboard.Show(KeyboardSection.Lights);
        Dispatcher.UIThread.RunJobs();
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
        File.Delete(Paths.Config); // the test before may have left its settings
        var kb = new FakeKeyboard();
        using var model = new AppModel(kb, new FakeInput());
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        Shot(w, "0-home");
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => model.Session.Status.Connected && Showing(w), "connect");
        Shot(w, "1-keyboard");
        Assert.Equal(KeyboardSection.Macro, w.Keyboard.Section);
        Click(w, "Lights");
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

        Click(w, "Macro");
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
        Assert.Equal(DeviceIds.K95, g3.Folder); // the device's own folder
        // A shortcut set by pressing it, in either order.
        AddStep(w, "Keyboard and text", "Press a shortcut", d =>
        {
            Click(d, "Set by pressing keys");
            d.KeyPress(Key.A, RawInputModifiers.None, PhysicalKey.A, "a");
            d.KeyPress(Key.LeftCtrl, RawInputModifiers.None, PhysicalKey.ControlLeft, null);
            d.KeyRelease(Key.A, RawInputModifiers.None, PhysicalKey.A, "a");
            d.KeyRelease(Key.LeftCtrl, RawInputModifiers.None, PhysicalKey.ControlLeft, null);
        });
        Assert.Equal(["ControlLeft", "KeyA"], g3.Steps.Single().Shortcut!);
        AddStep(w, "Keyboard and text", "Type text", d => (d.Step.Text, d.Step.Ms) = ("Hello", 40));
        AddStep(w, "Programs and files", "Activate or close a window", d => d.Step.Target = "notepad");
        AddStep(w, "Mouse", "Mouse click");
        AddStep(w, "Wait", "Wait");
        AddStep(w, "Web and network", "Open a web address", d => d.Step.Target = "youtube.com");
        AddStep(w, "Audio", "Stop sounds"); // nothing to ask
        Assert.Equal([StepKind.Shortcut, StepKind.Text, StepKind.Focus, StepKind.Click, StepKind.Wait, StepKind.Url, StepKind.StopSounds], g3.Steps.Select(s => s.Kind));
        Shot(w, "6-macro-tool");

        // Steps are handled with the mouse and the usual keys.
        var table = w.GetVisualDescendants().OfType<ListBox>().Single(l => l.IsEffectivelyVisible);
        Point Row(int i)
        {
            Dispatcher.UIThread.RunJobs();
            var row = table.ContainerFromIndex(i)!;
            return row.TranslatePoint(new Point(300, row.Bounds.Height / 2), w)!.Value;
        }
        void ClickAt(Point at, RawInputModifiers with = RawInputModifiers.None)
        {
            w.MouseDown(at, Avalonia.Input.MouseButton.Left, with);
            w.MouseUp(at, Avalonia.Input.MouseButton.Left, with);
            Dispatcher.UIThread.RunJobs();
        }
        void Press(Key key, PhysicalKey physical, RawInputModifiers with = RawInputModifiers.None)
        {
            w.KeyPress(key, with, physical, null);
            Dispatcher.UIThread.RunJobs();
        }
        void Drag(int from, Point to, bool drop = true)
        {
            var start = Row(from);
            if (!table.Selection.IsSelected(from)) ClickAt(start); // only selected steps move
            w.MouseDown(start, Avalonia.Input.MouseButton.Left);
            w.MouseMove(start + new Point(0, 20 * Math.Sign(to.Y - start.Y)), RawInputModifiers.LeftMouseButton);
            w.MouseMove(to, RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();
            if (!drop) return;
            w.MouseUp(to, Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        MacroStep[] before = [.. g3.Steps];
        int last = before.Length - 1;
        Drag(last, Row(0) - new Point(0, 10), drop: false);
        Shot(w, "6-drag");
        w.MouseUp(Row(0) - new Point(0, 10), Avalonia.Input.MouseButton.Left);
        Assert.Equal([before[last], .. before[..last]], g3.Steps); // lowest to the top
        Drag(0, Row(last) + new Point(0, 10));
        Assert.Equal(before, g3.Steps);
        Drag(1, Row(0) - new Point(0, 10), drop: false);
        Press(Key.Escape, PhysicalKey.Escape); // changes nothing
        w.MouseUp(Row(0), Avalonia.Input.MouseButton.Left);
        Assert.Equal(before, g3.Steps);
        // From a step that is not selected, the mouse draws a box that selects.
        void Paint(Point from, Point to, RawInputModifiers with = RawInputModifiers.None, string? shot = null)
        {
            w.MouseDown(from, Avalonia.Input.MouseButton.Left, with);
            w.MouseMove(from + new Point(9, 0), with | RawInputModifiers.LeftMouseButton);
            w.MouseMove(to, with | RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();
            if (shot != null) Shot(w, shot);
            w.MouseUp(to, Avalonia.Input.MouseButton.Left, with);
            Dispatcher.UIThread.RunJobs();
        }
        ClickAt(Row(last));
        Paint(Row(1), Row(3) + new Point(200, 0), shot: "56-paint-steps");
        Assert.Equal([1, 2, 3], table.Selection.SelectedIndexes);
        Paint(Row(5), Row(last) + new Point(-90, 100), RawInputModifiers.Control);
        Assert.Equal([1, 2, 3, .. Enumerable.Range(5, last - 4)], table.Selection.SelectedIndexes);
        Paint(Row(last) + new Point(0, 120), Row(last)); // from the empty part below
        Assert.Equal([last], table.Selection.SelectedIndexes);
        ClickAt(Row(last) + new Point(0, 120));
        Assert.Empty(table.Selection.SelectedIndexes);
        Assert.Equal(before, g3.Steps);
        // Two at a time.
        ClickAt(Row(0));
        ClickAt(Row(1), RawInputModifiers.Shift);
        Assert.Equal(2, table.Selection.Count);
        Drag(0, Row(last) + new Point(0, 10));
        Assert.Equal([.. before[2..], before[0], before[1]], g3.Steps);
        Press(Key.Z, PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(before, g3.Steps);

        ClickAt(Row(1));
        Press(Key.C, PhysicalKey.C, RawInputModifiers.Control);
        ClickAt(Row(0));
        Press(Key.V, PhysicalKey.V, RawInputModifiers.Control); // lands below the selected step
        Assert.Equal((before.Length + 1, "Hello", 40), (g3.Steps.Count, g3.Steps[1].Text, g3.Steps[1].Ms));
        Assert.NotSame(before[1], g3.Steps[1]);
        Press(Key.Delete, PhysicalKey.Delete);
        Assert.Equal(before, g3.Steps);
        Press(Key.A, PhysicalKey.A, RawInputModifiers.Control);
        Assert.Equal(before.Length, table.Selection.Count);
        Button Tool(string name) => w.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b) == name);
        Assert.False(Tool("Select all").IsEnabled);
        UiTests.Press(Tool("Edit"));
        Asked<StepDialog>(w)!.Step.Ms = 250;
        Shot(Asked<StepDialog>(w)!, "6-wait");
        Click(Asked<StepDialog>(w)!, "OK");
        Assert.Equal(250, g3.Steps[4].Ms);

        // The buttons beside Save.
        MacroStep[] now = [.. g3.Steps];
        string Note() => w.GetVisualDescendants().OfType<TextBlock>().Single(t => t.IsEffectivelyVisible && t.Text?.Contains("Run time: ") == true).Text!;
        ClickAt(Row(1));
        UiTests.Press(Tool("Cut"));
        Assert.Equal([now[0], .. now[2..]], g3.Steps);
        Assert.False(Tool("Redo").IsEnabled);
        UiTests.Press(Tool("Undo"));
        Assert.Equal(now, g3.Steps);
        UiTests.Press(Tool("Redo"));
        Assert.Equal(now.Length - 1, g3.Steps.Count);
        UiTests.Press(Tool("Undo"));
        Assert.False(Tool("Copy").IsEnabled); // nothing is selected
        UiTests.Press(Tool("Paste"));
        Assert.Equal((now.Length + 1, "Hello"), (g3.Steps.Count, g3.Steps[^1].Text));
        Assert.False(Tool("Redo").IsEnabled); // a new change ends it
        UiTests.Press(Tool("Delete"));
        Assert.Equal(now, g3.Steps);
        UiTests.Press(Tool("Select all"));
        Assert.Equal(now.Length, table.Selection.Count);
        Assert.StartsWith($"{now.Length} of {now.Length} steps selected. Run time: ", Note());
        ClickAt(Row(0));
        Assert.StartsWith($"{now.Length} steps. Run time: ", Note());
        Shot(w, "6-tools");

        // A double click opens the settings, and Cancel leaves the step alone.
        ClickAt(Row(1));
        ClickAt(Row(1));
        var dialog = Asked<StepDialog>(w)!;
        Shot(dialog, "6-step-open");
        dialog.Step.Text = "no";
        Click(dialog, "Cancel");
        Assert.Equal("Hello", g3.Steps[1].Text);
        var name = w.GetVisualDescendants().OfType<TextBox>().First(t => t.IsEffectivelyVisible && t.Text == g3.Name);
        name.Focus();
        Press(Key.Delete, PhysicalKey.Delete); // in a text box the key means the letter
        Assert.Equal(before.Length, g3.Steps.Count);

        Click(w, "← Back");
        Shot(w, "7-macro-list");
        Click(w, "← Back");
        Click(w, "Stop all macros");

        // Another G-key can use the same macro, and record its own.
        w.Keyboard.Buttons.Pick("G4");
        Dispatcher.UIThread.RunJobs();
        Choose(w.Keyboard.Buttons, "Macro");
        Click(w, "Create");
        AddStep(w, "Keyboard and text", "Press key");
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
        model.AddProfile();
        Assert.Equal(2, model.Config.Profiles.Count);
        kb.Hold(KeyMap.ProfileKey);
        Dispatcher.UIThread.RunJobs();
        // Only the keyboard changes with its own key.
        Assert.Equal(("Default", "New profile"), (model.ProfileOf(DeviceIds.K95).Name, model.ProfileOf(DeviceIds.G502X).Name));
        w.Close();
    }

    [AvaloniaFact]
    public async Task Tabs_follow_the_connected_devices_and_mouse_buttons_can_be_set()
    {
        File.Delete(Paths.Config); // the test before may have left its settings
        var kb = new FakeKeyboard { Present = false };
        var mouse = new FakeMouse { Plugged = false };
        var input = new FakeInput();
        using var model = new AppModel(kb, input, null, mouse);
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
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
        Assert.Equal("77%", Charge(w, "G502 X PLUS"));
        kb.Present = true;
        await Wait.Until(() => model.Session.Status.Connected && Tabs().Length == 2, "keyboard");
        Assert.Equal(["K95 RGB Platinum", "G502 X PLUS"], Tabs());
        Assert.True(w.Mouse!.IsEffectivelyVisible); // the open tab stays
        Shot(w, "9-mouse");
        // A panel out of sight is drawn again and again, and its old buttons stop listening.
        var busy = typeof(AppModel).GetField("MemoryBusyChanged", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        int Listeners() => (busy.GetValue(model) as Delegate)?.GetInvocationList().Length ?? 0;
        int listening = Listeners();
        var speed = new MouseSpeedPanel(model, model.Mouse);
        for (int i = 0; i < 3; i++) speed.Load();
        Assert.Equal(listening, Listeners());
        var around = new Window { Content = speed };
        around.Show();
        Assert.Equal(listening + 1, Listeners());
        around.Content = null;
        Assert.Equal(listening, Listeners());
        around.Close();

        // The left button asks before it stops clicking.
        var actions = model.Profile.ButtonsOf(DeviceIds.G502X);
        actions.Remove(G502X.Left);
        w.Mouse.Buttons.Pick(G502X.Left);
        Choose(w.Mouse.Buttons, "Disable");
        var sure = Asked<ChangeWarningWindow>(w)!;
        Shot(sure, "9-left-button");
        sure.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(actions.ContainsKey(G502X.Left));
        if (Asked<ChangeWarningWindow>(w) is { } still) Click(still, "Cancel");
        Assert.False(actions.ContainsKey(G502X.Left));
        Choose(w.Mouse.Buttons, "Macro");
        Click(Asked<ChangeWarningWindow>(w)!, "Cancel");
        Assert.False(w.Mouse.Buttons.IsOpen);
        Choose(w.Mouse.Buttons, "Disable");
        Click(Asked<ChangeWarningWindow>(w)!, "I know what I'm doing");
        Assert.Equal(ActionKind.Disabled, actions[G502X.Left].Kind);
        await Wait.Until(() => mouse.Mode == 2 && mouse.Map is [0, 2, ..], "the left button silent");
        Choose(w.Mouse.Buttons, "Media buttons", "Play or pause");
        Assert.Null(Asked<ChangeWarningWindow>(w)); // asked only once
        Assert.Equal(ActionKind.Media, actions[G502X.Left].Kind);
        // The way back that the window tells of: a right click and the keyboard.
        var leftSpot = w.Mouse.View.TranslatePoint(w.Mouse.View.PointOf(G502X.Left), w)!.Value;
        w.MouseDown(leftSpot, Avalonia.Input.MouseButton.Right);
        w.MouseUp(leftSpot, Avalonia.Input.MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        Shot(w, "9-mouse-right-click");
        Assert.Equal(["Undo", "Copy", "Cut", "Paste", "Clear", "Select all"], w.GetVisualDescendants().OfType<MenuItem>().Where(i => i.IsEffectivelyVisible).Select(HeaderOf));
        w.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(actions.ContainsKey(G502X.Left));
        Assert.Null(Asked<ChangeWarningWindow>(w));
        await Wait.Until(() => mouse.Mode == 1, "the left button clicks");
        // The accepted warning rests for a while, and comes again after that.
        Choose(w.Mouse.Buttons, "Disable");
        Assert.Null(Asked<ChangeWarningWindow>(w));
        Assert.True(actions.Remove(G502X.Left));
        Assert.True(model.Accepted(ChangeWarning.LeftButton, DateTime.UtcNow + ChangeWarning.Rest - TimeSpan.FromMinutes(1)));
        Assert.False(model.Accepted(ChangeWarning.LeftButton, DateTime.UtcNow + ChangeWarning.Rest + TimeSpan.FromMinutes(1)));
        Assert.False(model.Accepted(new("Another", "one")));
        model.Touch();

        // The shortcuts, also while the menu of a button is open.
        void Ctrl(Key key, PhysicalKey physical) { w.KeyPress(key, RawInputModifiers.Control, physical, null); Dispatcher.UIThread.RunJobs(); }
        void ClickOn(string id, Avalonia.Input.MouseButton button = Avalonia.Input.MouseButton.Left)
        {
            var p = w.Mouse!.View.TranslatePoint(w.Mouse.View.PointOf(id), w)!.Value;
            w.MouseDown(p, button);
            w.MouseUp(p, button);
            Dispatcher.UIThread.RunJobs();
        }
        string Now() => string.Join(";", actions.OrderBy(a => a.Key).Select(a => $"{a.Key} {a.Value.Kind}"));
        string start = Now();
        w.Mouse.Buttons.Pick("Back");
        Choose(w.Mouse.Buttons, "Shortcuts", "Copy (Ctrl + C)");
        string set = Now();
        Assert.NotEqual(start, set);
        ClickOn("Back");
        Ctrl(Key.C, PhysicalKey.C);
        Assert.Empty(w.GetVisualDescendants().OfType<OverlayPopupHost>());
        ClickOn("Forward");
        Ctrl(Key.V, PhysicalKey.V);
        Assert.Same(actions["Back"], actions["Forward"]);
        Ctrl(Key.X, PhysicalKey.X);
        Assert.Equal(set, Now());
        Ctrl(Key.Z, PhysicalKey.Z);
        Assert.True(actions.ContainsKey("Forward"));
        Ctrl(Key.Z, PhysicalKey.Z);
        Assert.Equal(set, Now());
        // All of them at once. The right mouse button keeps them, and a click chooses one again.
        Ctrl(Key.A, PhysicalKey.A);
        Assert.Equal(w.Mouse.View.Look.Spots.Count, w.Mouse.View.Group.Count);
        ClickOn("Middle", Avalonia.Input.MouseButton.Right);
        Assert.Equal(w.Mouse.View.Look.Spots.Count, w.Mouse.View.Group.Count);
        Shot(w, "9-mouse-select-all");
        Ctrl(Key.X, PhysicalKey.X);
        Assert.Empty(actions);
        ClickOn("Middle");
        Assert.Equal(["Middle"], w.Mouse.View.Group);
        Ctrl(Key.V, PhysicalKey.V);
        Assert.Equal(set, Now());
        // Pasting on the left button asks first.
        ClickOn("Back");
        Ctrl(Key.C, PhysicalKey.C);
        var rested = DateTime.UtcNow - ChangeWarning.Rest - TimeSpan.FromMinutes(1);
        model.Accept(ChangeWarning.LeftButton, rested);
        ClickOn(G502X.Left);
        Ctrl(Key.V, PhysicalKey.V);
        Click(Asked<ChangeWarningWindow>(w)!, "Cancel");
        Assert.Equal(set, Now());
        Ctrl(Key.V, PhysicalKey.V);
        Click(Asked<ChangeWarningWindow>(w)!, "I know what I'm doing");
        Assert.Equal(ActionKind.Shortcut, actions[G502X.Left].Kind);
        w.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        Assert.Equal(set, Now());
        actions.Remove("Back");
        model.Touch();
        Assert.Equal(start, Now());

        foreach (var c in G502X.Controls.Reverse())
        {
            var at = w.Mouse.View.TranslatePoint(w.Mouse.View.PointOf(c.Id), w)!.Value;
            // One click goes on to the next button, unless the open menu is on top of it.
            if (w.GetVisualDescendants().OfType<OverlayPopupHost>().Any(h => h.Bounds.Contains(at))) w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            w.MouseDown(at, Avalonia.Input.MouseButton.Left);
            w.MouseUp(at, Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Single(w.GetVisualDescendants().OfType<OverlayPopupHost>()); // the menu of the button before is gone
            Assert.Equal((c.Id, c.Id), (w.Mouse.View.Selected, w.Mouse.Buttons.Button));
        }
        w.Mouse.Buttons.Pick("DpiUp");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("DpiUp", w.Mouse.View.Selected);
        Choose(w.Mouse.Buttons, "Macro");
        Assert.False(w.Mouse.View.IsEffectivelyVisible);
        Assert.Equal(2, Tabs().Length); // the device tabs and profile row stay above the macro section
        Click(w, "Create");
        AddStep(w, "Keyboard and text", "Type text", d => d.Step.Text = "hi");
        var macro = model.Config.Macros[^1]; // other tests may have saved some
        macro.Name = "Greeting";
        model.Touch();
        Click(w, "← Back");
        Shot(w, "10-mouse-macros");
        Click(w, "← Back");
        Assert.True(w.Mouse.View.IsEffectivelyVisible);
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

        More(w, "device", "Devices");
        TextBlock[] Headings() => [.. w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text is "Everything Windows sees" or "Supported devices")];
        // Windows takes its time to list the real devices.
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Headings().Length == 2; }, "the list of devices", 20);
        w.UpdateLayout();
        Shot(w, "11-devices");
        var headings = Headings().OrderBy(t => t.TranslatePoint(default, w)!.Value.Y);
        Assert.Equal(["Everything Windows sees", "Supported devices"], headings.Select(t => t.Text));
        Assert.True(DeviceScan.IsTested(0x0FD9, 0x006C)); // Stream Deck XL
        Assert.False(DeviceScan.IsTested(0x0FD9, 0x0063)); // Mini
        Assert.True(DeviceScan.IsTested(0x046D, 0xC095));
        Assert.True(DeviceScan.IsTested(0x046D, 0xC08D)); // G502 LIGHTSPEED
        Assert.True(DeviceScan.IsTested(0x28DE, 0x1142)); // The first Steam Controller
        Assert.False(DeviceScan.IsTested(0x28DE, 0x1304));
        Assert.True(DeviceScan.IsTested(0x046D, 0xC29B)); // G27
        Assert.False(DeviceScan.IsTested(0x046D, 0xC294)); // Any old wheel in its simple mode
        Assert.False(DeviceScan.IsTested(0x046D, 0xC099));
        Assert.True(DeviceScan.IsTested(0x045E, 0x0768)); // SideWinder X4
        mouse.Unplug();
        await Wait.Until(() => !model.Mouse.Status.Present && Tabs().Length == 1, "mouse gone");
        Assert.Equal(["K95 RGB Platinum"], Tabs());
        Assert.True(w.Keyboard.IsEffectivelyVisible);
        w.Close();
    }

    /// <summary>Clicks every button of the picture, and checks that each opens itself.</summary>
    internal static void ClickAll(Window w, MouseView view, ActionPanel buttons, IEnumerable<string> ids)
    {
        foreach (string id in ids)
        {
            var at = view.TranslatePoint(view.PointOf(id), w)!.Value;
            buttons.CloseMenu();
            Dispatcher.UIThread.RunJobs();
            w.MouseDown(at, Avalonia.Input.MouseButton.Left);
            w.MouseUp(at, Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((id, id), (view.Selected, buttons.Button));
        }
        buttons.CloseMenu();
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaTheory, InlineData("G900 Chaos Spectrum", 0x4053, 11, "90-g900"), InlineData("G Pro Wireless Gaming Mouse", 0x4079, 8, "91-g-pro-wireless"), InlineData("G502 HERO", 0x407F, 11, "92-g502-hero"),
        InlineData("G305 Lightspeed", 0x4074, 6, "93-g305"), InlineData("G903 LIGHTSPEED", 0x4067, 11, "90-g903"), InlineData("G703 LIGHTSPEED w/ HERO", 0x4086, 6, "93-g703"), InlineData("Gaming Mouse G402", 0x4079, 8, "94-g402")]
    public async Task Other_gaming_mice_show_their_own_picture(string name, int id, int count, string shot)
    {
        File.Delete(Paths.Config);
        var mouse = FakeLogi.Mouse(name, id, string.Concat(Enumerable.Repeat("80010001", count))).WithLights();
        using var model = new AppModel(new FakeKeyboard { Present = false }, new FakeInput(), null, mouse);
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        var page = w.Mouse!;
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Mouse!.Status.Connected && TopLevel.GetTopLevel(page) == w && page.IsEffectivelyVisible; }, "mouse");
        Assert.Equal(G502X.ByName(name).Name, page.Title);
        ClickAll(w, page.View, page.Buttons, model.Mouse!.Model.Controls.Select(c => c.Id));
        Shot(w, shot);
        w.Close();
    }

    [AvaloniaFact]
    public async Task G915_M705_and_the_mat_have_their_own_tabs()
    {
        File.Delete(Paths.Config);
        FakeLogi keys = new("G915 KEYBOARD", 0x407E);
        keys.With(0x0005, (_, _) => null).With(0x8010, (_, a) => keys.Do($"take {a[0]}"));
        var m705 = new FakeLogi("", Marathon.Old, place: 4) { NoExtraButtons = true }.Register(0x00, 0x10, 0, 0).Register(0x01, 0x02, 0, 0).Register(0x0D, 0x41, 0, 0);
        var mat = new FakeLogi("Candy companion chip", 0, place: 7).WithLights(false);
        using var model = new AppModel(new FakeKeyboard { Present = false }, new FakeInput(), logiKeys: keys, powerplay: mat, marathon: m705);
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Tabs(w, "G915", "M705", "Powerplay") && model.LogiKeys!.Status.Connected && model.Marathon!.Status.Connected && model.Powerplay!.HasLight == true; }, "devices");
        void Tab(string name)
        {
            Press(w.GetVisualDescendants().OfType<Button>().First(b => ToolTip.GetTip(b) as string == name && b.IsEffectivelyVisible));
            Dispatcher.UIThread.RunJobs();
        }
        Tab("G915");
        ClickAll(w, w.LogiKeys!.View, w.LogiKeys.Buttons, LogiKeys.All);
        w.LogiKeys.Buttons.Pick("G3");
        Choose(w.LogiKeys.Buttons, "Media buttons", "Play or pause");
        await Wait.Until(() => keys.Calls.Contains("take 1"), "keys taken");
        Shot(w, "93-g915");
        Tab("M705");
        ClickAll(w, w.Marathon!.View, w.Marathon.Buttons, Marathon.OfOld.Select(c => c.Id));
        Shot(w, "94-m705");
        More(w, "device", "Devices");
        TextBlock[] Texts(string text) => [.. w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text == text)];
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Texts("Logitech M705 (M-R0009)").Length == 1; }, "the list of devices", 20);
        Assert.Equal([("Supported, tested", true), ("Supported, not tested", false)], w.Marathon.Models.Select(m => (m.Support, m.Here)));
        Texts("Logitech M705 (M-R0073)").Single().BringIntoView();
        Dispatcher.UIThread.RunJobs();
        Shot(w, "94-m705-devices");
        w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();
        Tab("Powerplay");
        Shot(w, "95-powerplay");
        w.Powerplay!.GetVisualDescendants().OfType<ComboBox>().First(c => c.ItemsSource is string[] { Length: 5 }).SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        await Wait.Until(() => mat.Calls.Any(c => c.StartsWith("light")), "light");
        Assert.Equal(MouseLightEffect.Static, model.Profile.MatLight!.Effect);
        Shot(w, "96-powerplay-light");
        w.Close();
    }

    [AvaloniaFact]
    public async Task Many_devices_go_on_to_new_rows_and_hide_nothing()
    {
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), mouse: new FakeMouse(), launchpad: new FakeLaunchpad(), mx: new FakeMx(), deck: new FakeDeck(), headset: new FakeHeadset(),
            wheel: new FakeBox(G27.Simple, BoxTests.Describe(BoxTests.Wheel)), sideWinder: new FakeBox(SideWinder.X4, BoxTests.Describe(BoxTests.Keys)), oldK95: new FakeKeyboard(), scimitar: new FakeScimitar());
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        List<Button> Tabs() => [.. w.GetVisualDescendants().OfType<Button>().Where(b => b is { Height: 80, IsEffectivelyVisible: true })];
        SelectableTextBlock Status() => w.GetVisualDescendants().OfType<SelectableTextBlock>().Single(t => t.IsEffectivelyVisible && t.Text?.Contains(" connected") == true);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Tabs().Count == 10; }, "ten tabs");
        Rect In(Visual v) => new(v.TranslatePoint(default, w)!.Value, v.Bounds.Size);
        foreach (int width in new[] { 1390, 1090 })
        {
            w.Width = width;
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
            var shown = Tabs().Append<Control>(Status()).Concat(w.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible
                && b.Content as string is "⋯" or "Settings" or "Stop all macros")).Select(In).ToList();
            Assert.All(shown, r => Assert.True(r.Width > 20 && r.Right <= width, $"{r} in {width}"));
            for (int a = 0; a < shown.Count; a++)
                for (int b = a + 1; b < shown.Count; b++) Assert.False(shown[a].Intersects(shown[b]), $"{shown[a]} and {shown[b]} in {width}");
            Assert.True(Tabs().Select(t => In(t).Y).Distinct().Count() > 1);
            Shot(w, $"100-many-devices-{width}");
        }
        w.Close();
    }

    [AvaloniaFact]
    public async Task Device_tabs_can_be_dragged_into_another_order()
    {
        File.Delete(Paths.Config);
        try
        {
            FakeKeyboard keyboard = null!;
            AppModel New() => new(keyboard = new FakeKeyboard(), new FakeInput(), mouse: new FakeMouse(), launchpad: new FakeLaunchpad(), mx: new FakeMx(), deck: new FakeDeck(), headset: new FakeHeadset(),
                wheel: new FakeBox(G27.Simple, BoxTests.Describe(BoxTests.Wheel)), sideWinder: new FakeBox(SideWinder.X4, BoxTests.Describe(BoxTests.Keys)));
            List<Button> Tabs(Window w) => [.. w.GetVisualDescendants().OfType<Button>().Where(b => b is { Height: 80, IsEffectivelyVisible: true })
                .OrderBy(b => b.Bounds.Y).ThenBy(b => b.Bounds.X)];
            string Tip(Button b) => (string)ToolTip.GetTip(b)!;
            string[] Names(Window w) => [.. Tabs(w).Select(Tip)];
            string Open(Window w) => Tip(Tabs(w).Single(b => b.BorderBrush == Ui.Accent));
            async Task Count(Window w, int count)
            {
                await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Tabs(w).Count == count; }, $"{count} tabs", 10);
                w.UpdateLayout();
            }
            async Task<MainWindow> Show(AppModel model)
            {
                var w = new MainWindow(model) { Width = 1090 };
                w.Show();
                model.Start();
                OpenPart(w, "DeviceMacro");
                await Count(w, 8);
                return w;
            }
            void Drop(Window w, Point start, Point end, string? shot = null)
            {
                w.CaptureRenderedFrame(); // the mouse meets what was drawn last
                w.MouseDown(start, Avalonia.Input.MouseButton.Left);
                w.MouseMove(start + (end - start) / 2, RawInputModifiers.LeftMouseButton);
                w.MouseMove(end, RawInputModifiers.LeftMouseButton);
                if (shot != null) Shot(w, shot);
                w.MouseUp(end, Avalonia.Input.MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                w.UpdateLayout();
            }
            // A spot of a tab: 0 is its left edge and 1 the right one.
            Point In(Window w, int tab, double x) => Tabs(w)[tab] is var b ? b.TranslatePoint(new(b.Bounds.Width * x, 40), w)!.Value : default;
            void Drag(Window w, int from, int to, double part, string? shot = null) => Drop(w, In(w, from, 0.5), In(w, to, part), shot);

            List<string> names;
            using (var model = New())
            {
                var w = await Show(model);
                names = [.. Names(w)];
                Assert.True(Tabs(w).Select(b => b.Bounds.Y).Distinct().Count() > 1);

                // A click, also with a hand that shakes a little, moves nothing.
                Drop(w, In(w, 1, 0.5), In(w, 1, 0.5) + new Point(4, 2));
                Assert.Equal((names[1], 0), (Open(w), model.Config.DeviceOrder.Count));
                Assert.Equal(names, Names(w));

                // To the right in a row. The open device stays open.
                void Move(int from, int to) { var n = names[from]; names.RemoveAt(from); names.Insert(to, n); }
                string open = Open(w);
                Drag(w, 0, 2, 0.9, "102-drag-device");
                Move(0, 2);
                Assert.Equal(names, Names(w));
                Assert.Equal(open, Open(w));

                // From the last row to the very front, and from the front to the very end.
                Drag(w, 7, 0, 0.1, "101-drag-device");
                Move(7, 0);
                Assert.Equal(names, Names(w));
                Drag(w, 0, 7, 0.9);
                Move(0, 7);
                Assert.Equal(names, Names(w));
                Assert.All(Tabs(w), t => Assert.True(t.RenderTransform is not Avalonia.Media.TranslateTransform && t.Opacity == 1));

                // Dropped in its own place, or far away.
                Drag(w, 3, 3, 0.95);
                Drop(w, In(w, 0, 0.5), new(600, 650));
                Assert.Equal(names, Names(w));
                Assert.Equal(open, Open(w));

                // A device that goes away and comes back has its old place.
                int k95 = names.IndexOf("K95 RGB Platinum");
                keyboard.Unplug();
                await Count(w, 7);
                names.RemoveAt(k95);
                Assert.Equal(names, Names(w));
                keyboard.Present = true;
                await Count(w, 8);
                names.Insert(k95, "K95 RGB Platinum");
                Assert.Equal(names, Names(w));
                w.Close();
            }
            // After a new start too.
            using (var model = New())
            {
                var w = await Show(model);
                Assert.Equal(names, Names(w));
                w.Close();
            }
        }
        finally { File.Delete(Paths.Config); }
    }

    [Fact]
    public void Devices_keep_their_order_while_others_are_away()
    {
        var c = Config.Fresh();
        string[] all = ["a", "b", "c", "d"];
        IEnumerable<string> Order() => c.InOrder(all, d => d);
        Assert.Equal(all, Order());
        // b is away.
        c.MoveDevice(all, ["a", "c", "d"], "d", "a");
        Assert.Equal(["d", "a", "b", "c"], Order());
        c.MoveDevice(all, ["d", "a", "c"], "d", null);
        Assert.Equal(["a", "b", "c", "d"], Order());
        // A device that a later version brings.
        all = ["new", .. all];
        Assert.Equal(["a", "b", "c", "d", "new"], Order());
        Assert.Empty(Config.Parse("""{"DeviceOrder":null}""").DeviceOrder);
        Assert.Equal(["a"], Config.Parse("""{"DeviceOrder":["a",null,"a"]}""").DeviceOrder);
    }

    [AvaloniaFact]
    public async Task G27_and_SideWinder_have_their_own_tabs()
    {
        File.Delete(Paths.Config);
        var wheel = new FakeBox(G27.Simple, BoxTests.Describe(BoxTests.Wheel));
        var x4 = new FakeBox(SideWinder.X4, BoxTests.Describe(BoxTests.Keys));
        using var model = new AppModel(new FakeKeyboard { Present = false }, new FakeInput(), wheel: wheel, sideWinder: x4, gamepad: new FakeGamepad().Open);
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Tabs(w, "G27", "SideWinder X4") && model.Wheel!.Status.Connected && model.SideWinder!.Status.Connected; }, "devices");
        void Click(Func<Button, bool> which)
        {
            Press(w.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && which(b)));
            Dispatcher.UIThread.RunJobs();
        }
        Click(b => ToolTip.GetTip(b) as string == "SideWinder X4");
        ClickAll(w, w.SideWinder!.View, w.SideWinder.Buttons, SideWinder.Controls.Select(c => c.Id));
        Shot(w, "97-sidewinder-x4");
        Click(b => ToolTip.GetTip(b) as string == "G27");
        var page = w.Wheel!;
        Shot(w, "98-g27-simple");
        Click(b => b.Content as string == "Turn on the shifter and clutch");
        await Wait.Until(() => wheel.Written.Count == 2, "switch");
        Assert.True(model.Config.WheelFull);
        ClickAll(w, page.View, page.Buttons, G27Look.Wheel.Buttons.Select(b => b.Id));
        Shot(w, "98-g27-wheel");
        page.Show(1);
        Dispatcher.UIThread.RunJobs();
        ClickAll(w, page.View, page.Buttons, G27Look.Shifter.Buttons.Select(b => b.Id));
        Shot(w, "98-g27-shifter");
        page.Show(2);
        Dispatcher.UIThread.RunJobs();
        ClickAll(w, page.View, page.Buttons, G27Look.Pedals.Buttons.Select(b => b.Id));
        Shot(w, "98-g27-pedals");
        Assert.Equal(G27.Controls.Count, new[] { G27Look.Wheel, G27Look.Shifter, G27Look.Pedals }.Sum(l => l.Buttons.Count));
        page.Show(3);
        Dispatcher.UIThread.RunJobs();
        Shot(w, "98-g27-force-simple");
        wheel.Product = G27.Full;
        wheel.Leave();
        // The wheel is away for a moment, and its tab opens again when it is back.
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return !page.IsAttachedToVisualTree(); }, "wheel away");
        model.Wheel!.Reconnect();
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return wheel.Written.Count == 3 && page.IsAttachedToVisualTree(); }, "full mode");
        Assert.Null(model.Profile.WheelTuning);
        var numbers = page.GetVisualDescendants().OfType<NumericUpDown>().Where(n => n.IsEffectivelyVisible).ToList();
        Assert.Equal([100, 0, 0, 30, 0, 900], numbers.Select(n => (int)n.Value!));
        (numbers[1].Value, numbers[2].Value, numbers[3].Value, numbers[4].Value) = (60, 20, 45, 10);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new WheelTuning { Stiffness = 60, Damping = 20, Centering = 45, Play = 10 }, model.Profile.WheelTuning);
        await Wait.Until(() => wheel.Written.Contains(Convert.ToHexString(WheelForce.Stiffness(60))), "stiffness");
        wheel.Say([0, 8, 0, 0, 0, 148, 60, 190, 128]);
        Dispatcher.UIThread.RunJobs();
        Shot(w, "98-g27-force");
        page.Show(0);
        Dispatcher.UIThread.RunJobs();
        Shot(w, "98-g27-meters-wheel");
        var meters = page.GetVisualDescendants().OfType<WheelMeters>().Single();
        Point Knob(int pedal) => meters.TranslatePoint(meters.Knob(pedal), w)!.Value;
        void Drag(int pedal, double by)
        {
            var from = Knob(pedal);
            w.MouseDown(from, Avalonia.Input.MouseButton.Left);
            w.MouseMove(from + new Point(0, by));
            w.MouseUp(from + new Point(0, by), Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.Null(model.Profile.PedalPoints);
        Drag(0, 26);
        Drag(1, -500);
        Drag(2, -17);
        Assert.Equal(new PedalPoints { Clutch = 20, Brake = 95, Throttle = 70 }, model.Profile.PedalPoints);
        // A move without the button does nothing.
        w.MouseMove(Knob(0) + new Point(0, 10));
        Assert.Equal(20, model.Profile.PedalPoints!.Clutch);
        Shot(w, "98-g27-points");
        page.Show(2);
        Dispatcher.UIThread.RunJobs();
        Shot(w, "98-g27-meters-pedals");
        List<string> Menu(string button)
        {
            page.Buttons.Pick(button);
            return page.Buttons.BuildMenu().Items.OfType<MenuItem>().Select(i => i.Header as string ?? (i.Header as TextBlock)?.Text ?? "").ToList();
        }
        Assert.DoesNotContain("Game controller", Menu("Gear1"));
        // Every button is itself until something else is chosen, and Default brings that back.
        Assert.All(G27.Controls, b => Assert.Equal($"Default ({MacroText.Lower(b.Name)})", Menu(b.Id)[0]));
        Assert.Equal("Red button 1", MacroText.Describe(model.Config, DeviceIds.G27, "Red1", G27Look.Shifter.Find("Red1").Default));
        foreach (var (pedal, axis) in new[] { ("Clutch", GamepadAxis.RightStickUp), ("Brake", GamepadAxis.L2), ("Throttle", GamepadAxis.R2) })
        {
            Assert.Equal("Game controller", Menu(pedal)[3]);
            var choice = page.Buttons.BuildMenu().Items.OfType<MenuItem>().ElementAt(3).Items.OfType<MenuItem>().ElementAt(Array.FindIndex(MacroText.Axes, a => a.Value == axis));
            choice.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            if (pedal == "Clutch") Shot(w, "98-g27-controller-one");
        }
        Assert.Equal(GamepadAxis.L2, model.Config.SetupFor(DeviceIds.G27).Axes!["Brake"]);
        // The slider is away with the macro.
        Drag(1, 30);
        Assert.Equal(95, model.Profile.PedalPoints!.Brake);
        Shot(w, "98-g27-controller");
        foreach (string pedal in new[] { "Clutch", "Brake", "Throttle" }) model.Profile.ButtonsOf(DeviceIds.G27).Remove(pedal);
        model.Touch();
        page.Show(3);
        Dispatcher.UIThread.RunJobs();
        Click(b => b.Content as string == "Use the wheel's own settings");
        Assert.Null(model.Profile.WheelTuning);
        await Wait.Until(() => wheel.Written.Contains("0014000000000000"), "own spring");
        w.Close();
    }

    [AvaloniaFact]
    public async Task Older_K95_and_Scimitar_have_their_own_tabs()
    {
        File.Delete(Paths.Config);
        var old = new FakeKeyboard();
        using var model = new AppModel(new FakeKeyboard { Present = false }, new FakeInput(), oldK95: old, scimitar: new FakeScimitar());
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Tabs(w, "K95 RGB", "Scimitar") && model.OldK95!.Status.Connected && model.Scimitar!.Status.Connected; }, "devices");
        void Tab(string name)
        {
            Press(w.GetVisualDescendants().OfType<Button>().First(b => ToolTip.GetTip(b) as string == name && b.IsEffectivelyVisible));
            Dispatcher.UIThread.RunJobs();
        }
        Tab("Scimitar");
        ClickAll(w, w.Scimitar!.View, w.Scimitar.Buttons, Scimitar.Controls.Select(c => c.Id));
        Shot(w, "99-scimitar");
        Tab("K95 RGB");
        ClickAll(w, w.OldK95!.View, w.OldK95.Buttons, OldK95.GKeys.Concat(OldK95.MKeys));
        w.OldK95.GetVisualDescendants().OfType<ComboBox>().First(c => c.ItemsSource is string[] l && l[^1] == "Lights off").SelectedIndex = 9;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(LightEffect.Off, model.Profile.Lighting.Effect);
        Shot(w, "99-k95-rgb");
        w.Close();
    }

    [AvaloniaFact]
    public async Task Naga_has_its_own_tab_and_asks_before_it_writes()
    {
        File.Delete(Paths.Config);
        if (File.Exists(Paths.NagaBackup)) File.Delete(Paths.NagaBackup);
        var mouse = new FakeNaga();
        using var model = new AppModel(new FakeKeyboard { Present = false }, new FakeInput(), watcher: new FakeWatcher(), naga: mouse);
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        var page = w.Naga!;
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Naga!.Status.Connected && TopLevel.GetTopLevel(page) == w && page.IsEffectivelyVisible; }, "mouse");
        w.UpdateLayout();
        ClickAll(w, page.View, page.Buttons, Naga.Controls.Select(c => c.Id));
        Button Take() => page.GetVisualDescendants().OfType<Button>().Single(b => b.Content is string t && (t.Contains("side buttons") || t.StartsWith("Writing")));
        Shot(w, "120-naga");
        Press(Take());
        Dispatcher.UIThread.RunJobs();
        Shot(w, "121-naga-question");
        Assert.Equal(Naga.Factory(0), mouse.Buttons[0]);
        Press(w.GetVisualDescendants().OfType<Button>().Last(b => b.Content as string == "Use the side buttons here" && b != Take()));
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Take().Content as string == "Give the side buttons back"; }, "taken");
        Assert.Equal(Naga.Taken(11), mouse.Buttons[11]);
        page.Show(MouseSection.Sensitivity);
        Dispatcher.UIThread.RunJobs();
        page.GetVisualDescendants().OfType<Slider>().Single().Value = 3000;
        await Wait.Until(() => mouse.Dpi == 3000, "speed");
        Shot(w, "122-naga-speed");
        page.Show(MouseSection.Lights);
        Dispatcher.UIThread.RunJobs();
        page.GetVisualDescendants().OfType<ComboBox>().First(c => c.ItemsSource is string[] { Length: 5 }).SelectedIndex = 1;
        await Wait.Until(() => mouse.Lights.Count > 0, "light");
        Dispatcher.UIThread.RunJobs();
        Shot(w, "123-naga-lights");
        w.Close();
        File.Delete(Paths.Config);
        File.Delete(Paths.NagaBackup);
    }

    [AvaloniaTheory, InlineData("Naga V2 HyperSpeed", true), InlineData("Naga X", false), InlineData("Basilisk V3", false), InlineData("Basilisk V3 X HyperSpeed", false), InlineData("Orochi V2", false), InlineData("Viper V3 Pro", false), InlineData("Basilisk V3 Pro 35K", false), InlineData("Cobra Pro", false), InlineData("Viper V3 HyperSpeed", false), InlineData("Aerox 5 Wireless", false), InlineData("Rival 5", false), InlineData("ROG Spatha X", false)]
    public async Task Mice_that_send_keys_have_their_own_picture_and_ask_before_they_store(string name, bool store)
    {
        File.Delete(Paths.Config);
        var known = KeyMouse.Models.First(m => m.Name == name);
        var mouse = new FakeKeyMouse(known);
        using var model = new AppModel(new FakeKeyboard { Present = false }, new FakeInput(), watcher: new FakeWatcher(), keyMouse: mouse);
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        var page = w.KeyMice!;
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.KeyMice!.Status.Connected && TopLevel.GetTopLevel(page) == w && page.IsEffectivelyVisible && page.View.Look == PlainLook.Of(known); }, "mouse and its picture");
        Assert.Equal(name, page.Title);
        w.UpdateLayout();
        ClickAll(w, page.View, page.Buttons, known.Buttons.Select(b => b.Id));
        string shot = "124-" + name.ToLowerInvariant().Replace(' ', '-');
        if (store)
        {
            model.ProfileOf(DeviceIds.KeyMouse).ButtonsOf(DeviceIds.KeyMouse)[known.Buttons[0].Id] = new() { Kind = ActionKind.Disabled };
            model.Touch();
            Button Store() => page.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Store the buttons on the mouse");
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Store().IsEffectivelyVisible; }, "button");
            Shot(w, shot);
            Press(Store());
            Dispatcher.UIThread.RunJobs();
            Shot(w, shot + "-question");
            Assert.Equal(0, mouse.Writes);
            Press(w.GetVisualDescendants().OfType<Button>().Last(b => b.Content as string == "Store"));
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return mouse.Writes == 1 && !Store().IsEffectivelyVisible; }, "stored");
        }
        else Shot(w, shot);
        w.Close();
        File.Delete(Paths.Config);
    }

    [AvaloniaFact]
    public async Task MX_Master_has_its_own_tab_buttons_and_speed()
    {
        var mouse = new FakeMx();
        var input = new FakeInput();
        using var model = new AppModel(new FakeKeyboard { Present = false }, input, mx: mouse);
        model.Profile.ButtonsOf(DeviceIds.MxMaster4).Clear(); // other tests may have saved some
        (model.Profile.MxDpi, model.Profile.MxTuning) = (null, null);
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        var page = w.Mx!;
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Mx!.Status.Connected && TopLevel.GetTopLevel(page) == w && page.IsEffectivelyVisible; }, "mouse");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Charge(w, page.Title) == "45%"; }, "battery"); // it can come a moment after the connection
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Config.Folders.Any(f => f.Name == "MX Master"); }, "folder");
        Shot(w, "70-mx-master");
        foreach (var c in MxMaster4.Controls)
        {
            var at = page.View.TranslatePoint(page.View.PointOf(c.Id), w)!.Value;
            page.Buttons.CloseMenu();
            Dispatcher.UIThread.RunJobs();
            w.MouseDown(at, Avalonia.Input.MouseButton.Left);
            w.MouseUp(at, Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((c.Id, c.Id), (page.View.Selected, page.Buttons.Button));
            Assert.Equal(!c.Locked, page.Buttons.BuildMenu().Items.OfType<MenuItem>().ElementAt(1).IsEnabled);
        }
        page.Buttons.Pick("Haptic");
        Choose(page.Buttons, "Media buttons", "Play or pause");
        page.Buttons.Pick("Gesture");
        Choose(page.Buttons, "Shortcuts", "Copy (Ctrl + C)");
        await Wait.Until(() => mouse.Taken.Count(t => t.Value) == 2, "buttons taken");
        mouse.Hold(0x1A0);
        mouse.Hold();
        await Wait.Until(() => input.Log.Contains("media:PlayPause"), "haptic panel");
        page.Buttons.CloseMenu();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Haptic", page.View.Selected); // the real button was pressed
        page.Buttons.ShowMenu(page.View, page.View.PointOf("Haptic"));
        Shot(w, "71-mx-menu");
        page.Buttons.CloseMenu();
        page.Show(MxSection.Sensitivity);
        Dispatcher.UIThread.RunJobs();
        var numbers = page.GetVisualDescendants().OfType<NumericUpDown>().Where(n => n.IsEffectivelyVisible).ToList();
        Assert.Equal([75, 50, 49, 1000], numbers.Select(n => (int)n.Value!)); // force, thumb wheel, press and speed of the mouse itself
        (numbers[0].Value, numbers[1].Value, numbers[2].Value) = (100, 30, 100);
        numbers[3].Value = 1600;
        foreach (var d in page.GetVisualDescendants().OfType<ComboBox>().Where(b => b.IsEffectivelyVisible)) d.SelectedIndex = 1;
        page.GetVisualDescendants().OfType<CheckBox>().First(b => b.Content as string == "SmartShift").IsChecked = false;
        await Wait.Until(() => (mouse.Force, mouse.ThumbTaken, mouse.Press, mouse.WheelMode, mouse.Threshold) == (100, true, 512, 4, 255), "wheel settings");
        Assert.True(model.Profile.MxTuning is { ThumbInverted: true, ThumbSpeed: 30, Smooth: null });
        await Wait.Until(() => mouse.Dpi == 1600, "speed");
        Shot(w, "72-mx-speed");
        Click(w, "Use the mouse's own speed");
        await Wait.Until(() => mouse.Dpi == 1000, "own speed");
        Click(w, "Use the mouse's own wheel");
        Click(w, "Use the mouse's own thumb wheel");
        Click(w, "Use the mouse's own press");
        await Wait.Until(() => (mouse.Force, mouse.ThumbTaken, mouse.Press, mouse.WheelMode, mouse.Threshold) == (75, false, 300, 0, 10), "own settings");
        Assert.Null(model.Profile.MxTuning);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Pads_are_saved_in_the_Launchpad_itself()
    {
        File.Delete(Paths.Config);
        foreach (string f in Directory.Exists(Paths.LaunchpadBackups) ? Directory.GetFiles(Paths.LaunchpadBackups) : []) File.Delete(f);
        var pad = new FakeLaunchpad { Model = LaunchpadModel.MiniMk3 };
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), null, new FakeMouse(), pad, new FakeSounds());
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        Button? Tab()
        {
            Dispatcher.UIThread.RunJobs();
            return w.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && ToolTip.GetTip(b) as string == "Launchpad");
        }
        await Wait.Until(() => model.Launchpad!.Status.Connected && Tab() != null, "device");
        Press(Tab()!);
        var page = w.Launchpad!;
        void Color(string name) => Press(w.GetVisualDescendants().OfType<Button>().First(b => ToolTip.GetTip(b) as string == name && b.IsEffectivelyVisible));
        async Task<T> Window<T>() where T : Window
        {
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Asked<T>(w) != null; }, typeof(T).Name);
            return Asked<T>(w)!;
        }

        page.View.Select(1, 2);
        Choose(page.Buttons, "Shortcuts", "Copy (Ctrl + C)");
        Color("Green");
        page.View.Select(3, 3);
        Choose(page.Buttons, "MIDI", "Control change (CC)…");
        var midi = await Window<MidiWindow>();
        Shot(midi, "210-launchpad-midi");
        Click(midi, "OK");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Profile.Buttons[DeviceIds.Launchpad].ContainsKey("1/3,3"); }, "midi");
        Color("Blue");
        page.View.Select(7, 5);
        Choose(page.Buttons, "Media buttons", "Mute");
        Color("Red");
        // The round buttons have no place in the memory.
        page.View.Select(8, 2);
        Assert.DoesNotContain(page.Buttons.BuildMenu().Items.OfType<MenuItem>(), i => HeaderOf(i).StartsWith("MIDI"));
        page.View.Select(3, 3);
        Shot(w, "211-launchpad-save-button");

        var old = PadMode.Build(LaunchpadModel.MiniMk3, new() { Id = "1", Name = "Old" }, new Dictionary<string, ButtonAction>(), "#FF0000").Message;
        pad.Memory[6] = old;
        Click(w, "Save to Launchpad");
        var save = await Window<SavePadsWindow>();
        Shot(save, "212-launchpad-save");
        Click(save, "Save");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Notice?.Contains("2 pads saved to User") == true; }, "saved");
        Assert.NotEqual(old, pad.Memory[6]);
        Shot(w, "213-launchpad-saved");

        Click(w, "Save to Launchpad");
        Click(await Window<SavePadsWindow>(), "Put back the old one");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Notice?.Contains("old content again") == true; }, "put back");
        Assert.Equal(old, pad.Memory[6]);

        // Without an answer nothing is replaced before the person says so.
        pad.Silent = true;
        Click(w, "Save to Launchpad");
        Click(await Window<SavePadsWindow>(), "Save");
        var ask = await Window<NoCopyWindow>();
        Assert.Equal(old, pad.Memory[6]);
        Click(ask, "Save without a copy");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Notice?.Contains("did not confirm") == true; }, "sent", 25);
        Assert.NotEqual(old, pad.Memory[6]);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Launchpad_has_its_own_tab_and_brings_in_old_pads()
    {
        string old = Path.Combine(Paths.OldLaunchpad, "layout.json");
        Directory.CreateDirectory(Paths.OldLaunchpad);
        string content = """
        {"pages": [{"name": "Main", "pads": {
          "0,1": {"label": "Previous", "color": "#8b5cf6", "steps": [{"type": "hotkey", "value": "previous_track"}]},
          "1,1": {"label": "Play / pause", "color": "#22c55e", "steps": [{"type": "hotkey", "value": "play_pause"}]},
          "2,1": {"label": "Next", "color": "#8b5cf6", "steps": [{"type": "hotkey", "value": "next_track"}]},
          "4,1": {"label": "Volume -", "color": "#f59e0b", "mode": "repeat", "steps": [{"type": "hotkey", "value": "volume_down"}]},
          "5,1": {"label": "Volume +", "color": "#f59e0b", "mode": "repeat", "steps": [{"type": "hotkey", "value": "volume_up"}]},
          "6,1": {"label": "Mute", "color": "#ef4444", "steps": [{"type": "hotkey", "value": "mute"}]},
          "0,2": {"label": "Copy", "color": "#0ea5e9", "steps": [{"type": "hotkey", "value": "ctrl+c"}]},
          "1,2": {"label": "Quiet", "color": "#0ea5e9", "effect": "off", "steps": [{"type": "hotkey", "value": "ctrl+v"}]},
          "0,3": {"label": "YouTube", "color": "#ef4444", "steps": [{"type": "open", "value": "https://www.youtube.com"}]},
          "7,8": {"label": "", "color": "#22c55e", "effect": "steady", "steps": []}}},
          {"name": "Games", "pads": {}}]}
        """;
        File.WriteAllText(old, content);
        File.Delete(Paths.Config);
        var pad = new FakeLaunchpad();
        var input = new FakeInput();
        using var model = new AppModel(new FakeKeyboard(), input, null, new FakeMouse(), pad, new FakeSounds());
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        Button? Tab()
        {
            Dispatcher.UIThread.RunJobs();
            return w.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && ToolTip.GetTip(b) as string == "Launchpad");
        }
        await Wait.Until(() => model.Launchpad!.Status.Connected && model.Session.Status.Connected && model.Mouse!.Status.Connected && Tab() != null, "devices");
        Press(Tab()!);
        var page = w.Launchpad!;
        Assert.True(page.IsEffectivelyVisible);
        Shot(w, "20-launchpad-empty");
        Click(w, "Bring them in");
        Assert.Contains("10 pads in 1 profile", model.Notice);
        Assert.Equal(content, File.ReadAllText(old));
        Assert.Equal(2, model.Profile.PadPages.Count);
        await Wait.Until(() => pad.Light(1, 1) == (0x22 / 2, 0xC5 / 2, 0x5E / 2), "light");
        page.View.Update();
        Click(w, "Dismiss");
        Shot(w, "21-launchpad");

        Point At(int x, int y) => page.View.TranslatePoint(page.View.PointOf(x, y), w)!.Value;
        void ClickPad(int x, int y)
        {
            w.MouseDown(At(x, y), Avalonia.Input.MouseButton.Left);
            w.MouseUp(At(x, y), Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        ClickPad(3, 4);
        Assert.Equal("1/3,4", page.Buttons.Button);
        Assert.True(w.GetVisualDescendants().OfType<OverlayPopupHost>().Any());
        Shot(w, "22-launchpad-menu");
        // Going on to other pads leaves only the last menu, and a click beside the pads closes it.
        int Menus() => w.GetVisualDescendants().OfType<OverlayPopupHost>().Count();
        ClickPad(1, 5);
        Assert.Equal(1, Menus());
        ClickPad(0, 7);
        Assert.Equal(1, Menus());
        var beside = page.View.TranslatePoint(new Point(3, 3), w)!.Value;
        w.MouseDown(beside, Avalonia.Input.MouseButton.Left);
        w.MouseUp(beside, Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, Menus());
        ClickPad(1, 7);
        page.StopCapture();
        Assert.Equal(0, Menus());
        ClickPad(3, 4);
        w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Choose(page.Buttons, "Shortcuts", "Paste (Ctrl + V)");
        Press(w.GetVisualDescendants().OfType<Button>().First(b => ToolTip.GetTip(b) as string == "Pink" && b.IsEffectivelyVisible));
        var spot = new PadPlace("1", 3, 4);
        Assert.Equal(("#EC4899", PadEffect.Steady), (model.Profile.LookOf(spot)!.Color, model.Profile.LookOf(spot)!.Effect));
        pad.Down(3, 4);
        pad.Up(3, 4);
        await Wait.Until(() => input.Log.Contains("-KeyV"), "pad press");

        // Dragging swaps, and undo takes it back.
        w.MouseDown(At(3, 4), Avalonia.Input.MouseButton.Left);
        w.MouseMove(At(5, 5));
        w.MouseUp(At(5, 5), Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        var buttons = () => model.Profile.Buttons[DeviceIds.Launchpad];
        Assert.False(buttons().ContainsKey("1/3,4"));
        Assert.Equal(ActionKind.Shortcut, buttons()["1/5,5"].Kind);
        Assert.Equal("1/5,5", page.Buttons.Button);
        w.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, null);
        Assert.True(buttons().ContainsKey("1/3,4"));
        page.View.Select(3, 4);
        w.KeyPress(Key.X, RawInputModifiers.Control, PhysicalKey.X, null);
        Assert.False(buttons().ContainsKey("1/3,4"));
        page.View.Select(6, 6);
        w.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, null);
        Assert.Equal("#EC4899", model.Profile.LookOf(new("1", 6, 6))!.Color);

        // A box over many pads: only their colors change, in one step.
        void Box(Point from, Point to, RawInputModifiers keys = RawInputModifiers.None)
        {
            w.MouseDown(from, Avalonia.Input.MouseButton.Left, keys);
            w.MouseMove(to, keys);
            w.MouseUp(to, Avalonia.Input.MouseButton.Left, keys);
            Dispatcher.UIThread.RunJobs();
        }
        string Actions() => string.Join(";", buttons().OrderBy(b => b.Key).Select(b => $"{b.Key} {b.Value.Kind} {b.Value.MacroId}"));
        var (actions, pads) = (Actions(), model.Profile.SavePads());
        string? LabelAt(int x, int y) => model.Profile.LookOf(new("1", x, y))?.Label;
        string? text = LabelAt(0, 1);
        Box(At(0, 1) - new Point(50, 0), At(3, 2));
        Assert.Equal(8, page.View.Group.Count);
        Assert.Equal(0, Menus());
        Press(w.GetVisualDescendants().OfType<Button>().First(b => ToolTip.GetTip(b) as string == "Green" && b.IsEffectivelyVisible));
        Assert.All(page.View.Group, p => Assert.Equal("#22C55E", model.Profile.LookOf(new("1", p.X, p.Y))!.Color));
        Assert.Equal((actions, text), (Actions(), LabelAt(0, 1)));
        Shot(w, "26-launchpad-many");
        // Delete empties them all, and one undo brings everything back.
        var (painted, macros, group) = (model.Profile.SavePads(), model.Config.Macros.Count, page.View.Group);
        Assert.Contains(group, p => buttons().ContainsKey($"1/{p.X},{p.Y}"));
        int others = buttons().Count(b => !group.Any(p => b.Key == $"1/{p.X},{p.Y}"));
        w.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        Dispatcher.UIThread.RunJobs();
        Assert.All(group, p => Assert.Null(model.Profile.LookOf(new("1", p.X, p.Y))));
        Assert.DoesNotContain(group, p => buttons().ContainsKey($"1/{p.X},{p.Y}"));
        Assert.Equal((others, macros, 8), (buttons().Count, model.Config.Macros.Count, page.View.Group.Count));
        Shot(w, "28-launchpad-cleared");
        w.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(painted, model.Profile.SavePads());
        // The order in the file may change when something is taken away and put back.
        string Looks() => string.Join(";", model.Profile.PadPages.SelectMany(p => p.Pads.Select(x => $"{p.Id} {x.Key} {x.Value}")).Order());
        string looks = Looks();
        // One macro for all of them. A macro opened by mistake gives every pad its own action back.
        void Macros() => Press(w.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && (ToolTip.GetTip(b) as string)?.Contains("for all chosen pads") == true));
        Macros();
        Shot(w, "29-launchpad-macro-many");
        Click(w, "Create");
        Click(w, "← Back");
        Assert.Equal((actions, looks), (Actions(), Looks()));
        Click(w, "Create");
        AddStep(w, "Audio", "Stop sounds");
        var shared = model.Config.Macros[^1];
        Click(w, "← Back");
        Click(w, "← Back");
        Assert.All(group, p => Assert.Equal(shared.Id, buttons()[$"1/{p.X},{p.Y}"].MacroId));
        Assert.All(group, p => Assert.Equal("#22C55E", model.Profile.LookOf(new("1", p.X, p.Y))!.Color));
        Assert.Equal((others + 8, 8), (buttons().Count, page.View.Group.Count));
        Shot(w, "30-launchpad-same-macro");
        Click(w, "Undo");
        while (buttons().Values.Any(b => b.MacroId == shared.Id)) Click(w, "Undo");
        Assert.Equal((actions, looks), (Actions(), Looks()));
        w.MouseDown(At(7, 7), Avalonia.Input.MouseButton.Left, RawInputModifiers.Control);
        w.MouseUp(At(7, 7), Avalonia.Input.MouseButton.Left, RawInputModifiers.Control);
        Assert.Contains((7, 7), page.View.Group);
        Assert.Equal(9, page.View.Group.Count);
        // Back past the macro opened by mistake, to before the painting.
        for (int i = 0; i < 6 && model.Profile.SavePads() != pads; i++) Click(w, "Undo");
        Assert.Equal(pads, model.Profile.SavePads());
        // From a pad in use, only with Shift; without it the pad would be dragged.
        page.View.Select(8, 8);
        Box(At(0, 1), At(1, 1), RawInputModifiers.Shift);
        Assert.Equal([(0, 1), (1, 1), (8, 8)], page.View.Group);
        Assert.Equal(pads, model.Profile.SavePads());

        // The right mouse button on a chosen pad keeps all of them, and on another one chooses it.
        void Right(int x, int y, string choice)
        {
            w.MouseDown(At(x, y), Avalonia.Input.MouseButton.Right);
            w.MouseUp(At(x, y), Avalonia.Input.MouseButton.Right);
            Dispatcher.UIThread.RunJobs();
            var items = w.GetVisualDescendants().OfType<MenuItem>().Where(i => i.IsEffectivelyVisible).ToList();
            Assert.Equal(["Undo", "Copy", "Cut", "Paste", "Clear", "Select all"], items.Select(i => i.Header as string));
            if (choice == "Copy") Shot(w, "31-launchpad-right-click");
            var item = items.Single(i => i.Header as string == choice);
            Assert.True(item.IsEnabled);
            item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        void Shut() { w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Dispatcher.UIThread.RunJobs(); }
        PadLook? LookAt(int x, int y) => model.Profile.LookOf(new("1", x, y));
        model.Profile.SetLook(new("1", 0, 1), (LookAt(0, 1) ?? new()) with { Label = "A" });
        model.Profile.SetLook(new("1", 1, 1), (LookAt(1, 1) ?? new()) with { Label = "B" });
        model.Touch();
        string before = Looks();
        page.View.SelectMany([(0, 1), (1, 1)]);
        Right(1, 1, "Copy");
        Shut();
        Assert.Equal(2, page.View.Group.Count);
        Right(3, 6, "Paste");
        Shut();
        Assert.Equal(("A", "B"), (LookAt(3, 6)?.Label, LookAt(4, 6)?.Label));
        Click(w, "Undo");
        Assert.Equal(before, Looks());
        page.View.SelectMany([(0, 1), (1, 1)]);
        Right(0, 1, "Cut");
        Shut();
        Assert.Equal((null, null), (LookAt(0, 1), LookAt(1, 1)));
        // The last pad of the row has room for one of the two.
        page.View.Select(8, 6);
        w.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("A", LookAt(8, 6)?.Label);
        Assert.Contains("1 pad did not fit", model.Notice);
        Click(w, "Dismiss");
        Right(8, 6, "Clear");
        Shut();
        Assert.Null(LookAt(8, 6));
        for (int i = 0; i < 3; i++) Click(w, "Undo");
        Assert.Equal(before, Looks());

        // The shortcuts work and close the menu, also when a click on a pad or the right mouse button has just opened one.
        void Ctrl(Key key, PhysicalKey physical) { w.KeyPress(key, RawInputModifiers.Control, physical, null); Dispatcher.UIThread.RunJobs(); }
        page.View.Select(6, 6);
        ClickPad(0, 1);
        Assert.Equal(1, Menus());
        Ctrl(Key.C, PhysicalKey.C);
        Assert.Equal(0, Menus());
        ClickPad(5, 7);
        Ctrl(Key.V, PhysicalKey.V);
        Assert.Equal("A", LookAt(5, 7)?.Label);
        w.MouseDown(At(5, 7), Avalonia.Input.MouseButton.Right);
        w.MouseUp(At(5, 7), Avalonia.Input.MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, Menus());
        Ctrl(Key.X, PhysicalKey.X);
        Assert.Equal((0, null), (Menus(), LookAt(5, 7)));
        Ctrl(Key.Z, PhysicalKey.Z);
        Assert.Equal("A", LookAt(5, 7)?.Label);
        Right(5, 7, "Undo");
        Shut();
        Assert.Equal(before, Looks());
        Right(5, 7, "Select all");
        Shut();
        Assert.Equal(PadPlace.All.Count(), page.View.Group.Count);
        page.View.Select(5, 7);
        // Everything is chosen, taken away and brought back.
        Ctrl(Key.A, PhysicalKey.A);
        Assert.Equal(PadPlace.All.Count(), page.View.Group.Count);
        Shot(w, "32-launchpad-select-all");
        string all = Actions();
        Ctrl(Key.X, PhysicalKey.X);
        Assert.DoesNotContain(buttons().Keys, k => k.StartsWith("1/"));
        Ctrl(Key.V, PhysicalKey.V);
        Assert.Equal((before, all), (Looks(), Actions()));
        Ctrl(Key.Z, PhysicalKey.Z);
        Ctrl(Key.Z, PhysicalKey.Z);
        Assert.Equal((before, all), (Looks(), Actions()));

        // The slider dims every light and stays while it is dragged.
        page.View.Select(6, 6);
        Dispatcher.UIThread.RunJobs();
        Click(w, "Lights");
        Dispatcher.UIThread.RunJobs();
        var slider = w.GetVisualDescendants().OfType<Slider>().First(s => s.IsEffectivelyVisible);
        slider.Focus();
        slider.Value = 50;
        Assert.Same(slider, w.GetVisualDescendants().OfType<Slider>().First(s => s.IsEffectivelyVisible));
        Assert.Equal(50, model.Config.PadBrightness);
        await Wait.Until(() => pad.Light(1, 1) == (0x11 / 2, 0x62 / 2, 0x2F / 2), "dimmed");
        Shot(w, "27-launchpad-brightness");
        slider.Value = 100;
        // A click beside the pads closes the lights.
        w.MouseDown(beside, Avalonia.Input.MouseButton.Left);
        w.MouseUp(beside, Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        page.View.Select(6, 6);

        var label = w.GetVisualDescendants().OfType<TextBox>().First(t => t.Watermark?.StartsWith("Text on the pad") == true);
        label.Focus();
        foreach (char c in "Hi there") w.KeyTextInput(c.ToString());
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Hi there", model.Profile.LookOf(new("1", 6, 6))!.Label);
        Assert.True(label.IsKeyboardFocusWithin);
        Click(w, "Undo");
        Assert.Equal("", model.Profile.LookOf(new("1", 6, 6))!.Label);

        Click(w, "Launchpad settings");
        await Task.Delay(200);
        Shot(w, "24-launchpad-settings");
        Assert.False(page.View.IsEffectivelyVisible);
        Assert.Contains(w.GetVisualDescendants().OfType<Button>(), b => b.Content as string == "Import from Launchpad Macro" && b.IsEffectivelyVisible);
        w.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null); // must not clear the hidden pad
        Assert.NotNull(model.Profile.LookOf(new("1", 6, 6)));
        string exported = Path.Combine(Paths.Folder, "pads.json");
        model.ExportPads(exported);
        int profiles = model.Config.Profiles.Count;
        Click(w, "← Back");
        Assert.True(page.View.IsEffectivelyVisible);
        model.ImportPads(exported);
        Assert.Equal(profiles + 1, model.Config.Profiles.Count);
        Assert.Equal("#EC4899", model.Profile.LookOf(new("1", 6, 6))!.Color);
        model.DeleteProfile(model.Profile);
        Dispatcher.UIThread.RunJobs();
        page.View.Select(6, 6);

        // Sound files dropped from Windows.
        string folder = Directory.CreateTempSubdirectory().FullName;
        async Task Drop(int x, int y, params string[] names)
        {
            var data = new DataTransfer();
            foreach (string name in names)
            {
                string path = Path.Combine(folder, name);
                File.WriteAllText(path, "");
                data.Add(DataTransferItem.CreateFile((await w.StorageProvider.TryGetFileFromPathAsync(new Uri(path)))!));
            }
            w.DragDrop(At(x, y), Avalonia.Input.Raw.RawDragEventType.DragEnter, data, DragDropEffects.Copy);
            w.DragDrop(At(x, y), Avalonia.Input.Raw.RawDragEventType.DragOver, data, DragDropEffects.Copy);
            w.DragDrop(At(x, y), Avalonia.Input.Raw.RawDragEventType.Drop, data, DragDropEffects.Copy);
            Dispatcher.UIThread.RunJobs();
        }
        Macro? MacroAt(string id) => model.Config.FindMacro(buttons().GetValueOrDefault(id)?.MacroId);
        await Drop(2, 7, "horn.mp3", "notes.txt", "drum_roll.wav");
        Assert.Equal((StepKind.Sound, Path.Combine(folder, "horn.mp3")), (MacroAt("1/2,7")!.Steps.Single().Kind, MacroAt("1/2,7")!.Steps.Single().Target));
        Assert.Equal(("horn", "drum_roll"), (model.Profile.LookOf(new("1", 2, 7))!.Label, MacroAt("1/3,7")!.Name));
        await Drop(4, 7, "notes.txt");
        Assert.False(buttons().ContainsKey("1/4,7"));
        // A pad that does something asks first.
        await Drop(2, 7, "drum_roll.wav");
        Shot(w, "25-launchpad-drop");
        Assert.Equal("horn", MacroAt("1/2,7")!.Name);
        MenuItem Line(string start) => w.GetVisualDescendants().OfType<MenuItem>().First(i => HeaderOf(i).StartsWith(start));
        Line("Add the sound").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(2, MacroAt("1/2,7")!.Steps.Count);
        w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        await Drop(2, 7, "drum_roll.wav");
        Line("Replace").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Assert.Equal(MacroAt("1/3,7"), MacroAt("1/2,7"));
        Click(w, "Undo");
        Assert.Equal("horn", MacroAt("1/2,7")!.Name);
        page.View.Select(6, 6);

        // Pages, with pads of their own.
        Click(w, "+ Page");
        Assert.Equal(("3", "3/6,6"), (model.Launchpad!.Page, page.Buttons.Button));
        Choose(page.Buttons, "Macro");
        Click(w, "Create");
        var macro = model.Config.Macros[^1];
        AddStep(w, "Audio", "Play a sound");
        AddStep(w, "Audio", "Stop sounds");
        AddStep(w, "Mouse", "Mouse wheel");
        foreach (string step in new[] { "Change Launchpad page", "Launchpad stealth on or off", "Change Launchpad pad color" }) AddStep(w, "Devices", step);
        Assert.Equal([StepKind.Sound, StepKind.StopSounds, StepKind.Scroll, StepKind.PadPage, StepKind.PadStealth, StepKind.PadColor], macro.Steps.Select(s => s.Kind));
        Shot(w, "23-launchpad-macro");
        // A macro may open another page while this one is being edited.
        model.Launchpad.GoToPage("1");
        Dispatcher.UIThread.RunJobs();
        Click(w, "← Back");
        Assert.Equal("3/6,6", page.Buttons.Button);
        Click(w, "← Back");
        Assert.Equal("1/6,6", page.Buttons.Button);
        Assert.Equal(macro.Id, buttons()["3/6,6"].MacroId);
        Click(w, "Stealth");
        Assert.True(model.Launchpad.Stealth);

        // The new profile has no page 3, so nothing may be set there.
        model.Launchpad.GoToPage("3");
        Dispatcher.UIThread.RunJobs();
        Choose(page.Buttons, "Macro");
        model.AddProfile();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("1/6,6", page.Buttons.Button);
        Click(w, "← Back");
        Assert.False(model.Profile.HasPads);
        Assert.Equal("1", model.Launchpad.Page);
        pad.Present = false;
        await Wait.Until(() => Tab() == null, "unplugged");
        w.Close();
        File.Delete(Paths.Config);
    }

    [AvaloniaFact]
    public void The_keyboard_is_drawn_also_after_many_sizes()
    {
        var light = new Lighting { Effect = LightEffect.Wave };
        var view = new KeyboardView { Lighting = () => light };
        var w = new Window { Content = view, Width = 700, Height = 400 };
        w.Show();
        // Enough for the kept letters to be dropped several times, while the frame before is still being drawn.
        for (int width = 700; width < 1000; width += 6)
        {
            w.Width = width;
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(w.CaptureRenderedFrame());
        }
        w.Close();
    }
}
