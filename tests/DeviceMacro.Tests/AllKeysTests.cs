using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>Ordinary keys of a keyboard that do what the person chose.</summary>
public class AllKeysTests
{
    const int A = 37, Q = 25, LeftWindows = 61, G1 = 120;

    static Macro Text(string t) => new() { Steps = [new() { Kind = StepKind.Text, Text = t }] };
    static DeviceSetup Setup(params string[] ids) => new(new(), ids.ToDictionary(i => i, i => (Macro?)Text(i)));

    /// <summary>How the keyboard was last told to report a key: 0x40 is only to the app, and 0x80 is as a keyboard.</summary>
    static int Mode(FakeKeyboard k, int key) => k.Written.Where(p => p[0] == 7 && p[1] == 0x40)
        .SelectMany(p => Enumerable.Range(0, p[2]).Select(i => (Key: p[4 + i * 2], Mode: p[5 + i * 2]))).Last(x => x.Key == key).Mode;

    [Fact]
    public void Every_key_of_the_picture_has_one_number()
    {
        var ids = Enumerable.Range(-1, 200).Select(KeyMap.KeyAt).OfType<string>().ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(KeyMap.All.Where(k => !k.IsLightBar && k.GNumber == 0).Select(k => k.Id).Distinct().Order(), ids.Order());
        Assert.Equal(("MetaLeft", "MetaRight", "Profile", "Brightness", "WinLock"), (KeyMap.KeyAt(KeyMap.LeftWindowsKey), KeyMap.KeyAt(KeyMap.RightWindowsKey),
            KeyMap.KeyAt(KeyMap.ProfileKey), KeyMap.KeyAt(KeyMap.BrightnessKey), KeyMap.KeyAt(KeyMap.WinLockKey)));
    }

    [Fact]
    public async Task K95_keeps_only_the_keys_that_are_set_from_Windows()
    {
        var k = new FakeKeyboard();
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new KeyboardSession(k, player, Setup("KeyA", "Profile"));
        int profiles = 0, reports = 0;
        s.ProfileKeyPressed += () => profiles++;
        s.ReportSeen += _ => reports++;
        s.Start();
        await Wait.Until(() => s.Status.Connected, "keyboard");
        Assert.Equal((0x40, 0x80, 0x40), (Mode(k, A), Mode(k, Q), Mode(k, G1)));
        k.Hold(A);
        k.Hold();
        await Wait.Until(() => input.Log.Contains("text:KeyA"), "A");
        k.Hold(KeyMap.ProfileKey);
        k.Hold();
        await Wait.Until(() => input.Log.Contains("text:Profile"), "profile key");
        Assert.Equal((0, 0), (profiles, reports)); // what is typed never goes to the log

        // On the lock screen A types again, and G-keys and the profile key stay.
        s.KeysAside = true;
        await Wait.Until(() => Mode(k, A) == 0x80, "A given back");
        Assert.Equal(0x40, Mode(k, G1));
        k.Hold(KeyMap.ProfileKey);
        k.Hold();
        Assert.Equal(1, profiles);
        s.KeysAside = false;
        await Wait.Until(() => Mode(k, A) == 0x40, "A taken again");

        s.SetUp(Setup("KeyQ"));
        await Wait.Until(() => Mode(k, Q) == 0x40 && Mode(k, A) == 0x80, "Q instead of A");
    }

    [Fact]
    public async Task A_key_that_is_given_back_while_down_is_let_go()
    {
        var k = new FakeKeyboard();
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var hold = Macro.Holding(new() { Kind = StepKind.KeyDown, Key = "KeyB" });
        using var s = new KeyboardSession(k, player, new(new(), new Dictionary<string, Macro?> { ["KeyA"] = hold }));
        s.Start();
        await Wait.Until(() => s.Status.Connected, "keyboard");
        k.Hold(A);
        await Wait.Until(() => input.Log.Contains("+KeyB"), "B down");
        s.SetUp(DeviceSetup.Empty);
        await Wait.Until(() => input.Log.Contains("-KeyB"), "B up");
    }

    [Fact]
    public async Task Lock_key_turns_off_a_Windows_key_that_has_a_macro()
    {
        var k = new FakeKeyboard();
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new KeyboardSession(k, player, Setup("MetaLeft"));
        s.Start();
        await Wait.Until(() => s.Status.Connected, "keyboard");
        k.Hold(KeyMap.WinLockKey);
        k.Hold();
        k.Hold(LeftWindows);
        k.Hold();
        k.Hold(KeyMap.WinLockKey);
        k.Hold();
        Assert.Empty(input.Log);
        k.Hold(LeftWindows);
        await Wait.Until(() => input.Log.Count == 1, "macro");
    }

    [Fact]
    public async Task Other_keyboards_take_the_keys_from_Windows()
    {
        var watcher = new FakeWatcher();
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var taken = new TakenKeys(watcher, player);
        void Use(params (string, Macro?)[] keys) => taken.Use([("sidewinder", keys.ToDictionary(k => k.Item1, k => k.Item2))]);
        Use(("S1", Text("no"))); // a macro key is not an ordinary one
        Assert.Equal(0, watcher.Count);

        Use(("KeyA", Macro.Holding(new() { Kind = StepKind.KeyDown, Key = "KeyB" })), ("IsoHash", Text("hash")), ("AltRight", null), ("MediaPlayPause", Text("play")));
        Assert.Equal(1, watcher.Count);
        Assert.False(watcher.Key("KeyQ", true));
        // Held, so Windows repeats it.
        Assert.True(watcher.Key("KeyA", true));
        Assert.True(watcher.Key("KeyA", true));
        await Wait.Until(() => input.Log.Contains("+KeyB"), "B down");
        Assert.True(watcher.Key("KeyA", false));
        await Wait.Until(() => input.Log.Contains("-KeyB"), "B up");
        Assert.Equal(1, input.Log.Count(l => l == "+KeyB"));
        // A macro can type the key itself.
        Assert.False(watcher.Send(new(SeenKind.Key, "KeyA", default, true, 0, 0, 0, false, true, true, 0)));
        Assert.True(watcher.Key("Backslash", true));
        await Wait.Until(() => input.Log.Contains("text:hash"), "key beside Enter");
        SeenInput Other(string what) => new(SeenKind.Key, null, default, true, 0, 0, 0, false, false, false, 0) { Other = what };
        Assert.True(watcher.Send(Other(SeenInput.AltGr)));
        Assert.True(watcher.Send(Other("MediaPlayPause")));
        Assert.False(watcher.Send(Other("Mute")));
        await Wait.Until(() => input.Log.Contains("text:play"), "media key");

        // A key that was down before it was taken comes up for everybody.
        Assert.False(watcher.Key("KeyW", true));
        Use(("KeyW", null));
        Assert.False(watcher.Key("KeyW", false));
        Use();
        Assert.Equal(0, watcher.Count);
    }

    static void Choose(MenuFlyout menu, string line) => menu.Items.OfType<MenuItem>().First(i => (i.Header as TextBlock)?.Text == line).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));

    [AvaloniaFact]
    public async Task Keys_are_set_on_the_pictures_after_one_warning()
    {
        File.Delete(Paths.Config);
        var k95 = new FakeKeyboard();
        var watcher = new FakeWatcher();
        var desktop = new FakeDesktop();
        FakeLogi g915 = new("G915 KEYBOARD", 0x407E);
        g915.With(0x0005, (_, _) => null).With(0x8010, (_, a) => g915.Do($"take {a[0]}"));
        using var model = new AppModel(k95, new FakeInput(), desktop: desktop, watcher: watcher, logiKeys: g915, oldK95: new FakeKeyboard(), sideWinder: new FakeBox(SideWinder.X4, SideWinder.ReadRaw));
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Devices.All(d => d.Status.Connected); }, "keyboards");
        void Tab(string title) => w.GetVisualDescendants().OfType<Button>().First(b => ToolTip.GetTip(b) as string == title).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

        void Click(KeyboardView view, string id)
        {
            w.UpdateLayout();
            var at = view.TranslatePoint(view.PointOf(id), w)!.Value;
            w.MouseDown(at, Avalonia.Input.MouseButton.Left);
            w.MouseUp(at, Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        UiTests.OpenPart(w, "DeviceMacro");
        Tab("K95 RGB Platinum");
        w.Keyboard.Show(KeyboardSection.Macro);
        Dispatcher.UIThread.RunJobs();
        Click(w.Keyboard.View, "KeyA");
        Assert.Equal("KeyA", w.Keyboard.Buttons.Button);
        UiTests.Shot(w, "170-all-keys-menu");
        w.Keyboard.Buttons.CloseMenu();
        Choose(w.Keyboard.Buttons.BuildMenu(), "Disable");
        Dispatcher.UIThread.RunJobs();
        var ask = w.OwnedWindows.OfType<ChangeWarningWindow>().Single();
        UiTests.Shot(ask, "171-all-keys-warning");
        Assert.Empty(model.Profile.ButtonsOf(DeviceIds.K95));
        ask.Close(true);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(ActionKind.Disabled, model.Profile.ButtonsOf(DeviceIds.K95)["KeyA"].Kind);
        await Wait.Until(() => Mode(k95, A) == 0x40, "A taken");
        // The next key does not ask again.
        Click(w.Keyboard.View, "Enter");
        w.Keyboard.Buttons.CloseMenu();
        Choose(w.Keyboard.Buttons.BuildMenu(), "Disable");
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(w.OwnedWindows.OfType<ChangeWarningWindow>());
        Assert.Equal(2, model.Profile.ButtonsOf(DeviceIds.K95).Count);
        UiTests.Shot(w, "172-all-keys-set");
        // The right mouse button opens the menu for copying, on G-keys too, and copies go from one device to another.
        void Right(string id)
        {
            var at = w.Keyboard.View.TranslatePoint(w.Keyboard.View.PointOf(id), w)!.Value;
            w.MouseDown(at, Avalonia.Input.MouseButton.Right);
            w.MouseUp(at, Avalonia.Input.MouseButton.Right);
            Dispatcher.UIThread.RunJobs();
        }
        Right("Enter");
        UiTests.Shot(w, "176-keyboard-right-click");
        w.KeyPress(Avalonia.Input.Key.X, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.X, null);
        Right("G2");
        w.KeyPress(Avalonia.Input.Key.V, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.V, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["G2", "KeyA"], model.Profile.ButtonsOf(DeviceIds.K95).Keys.Order());
        Assert.Equal("Disabled", model.CopiedButtons!.Buttons.Single().Action!.Kind.ToString());
        Assert.Equal("K95 key A", model.ButtonTitle(model.Profile, DeviceIds.K95, "KeyA"));

        desktop.Locked = true;
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Mode(k95, A) == 0x80; }, "A on the lock screen");
        desktop.Locked = false;
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Mode(k95, A) == 0x40; }, "A after it");

        // The other keyboards have a picture of their own for these keys.
        Assert.Equal(0, watcher.Count);
        foreach (var (title, shot, open, keys, panel, device) in new (string, string, Action, OrdinaryKeys, ActionPanel, string)[]
        {
            ("SideWinder X4", "173-all-keys-x4", () => w.SideWinder!.Show(1), w.SideWinder!.Keys!, w.SideWinder.Buttons, DeviceIds.SideWinder),
            ("K95 RGB", "174-all-keys-old-k95", () => w.OldK95!.Show(1), w.OldK95!.Keys!, w.OldK95.Buttons, DeviceIds.OldK95),
            ("G915", "175-all-keys-g915", () => w.LogiKeys!.Show(true), w.LogiKeys!.Keys, w.LogiKeys.Buttons, DeviceIds.LogiKeys)
        })
        {
            Tab(title);
            open();
            Dispatcher.UIThread.RunJobs();
            Click(keys.View, "KeyJ");
            Assert.Equal("KeyJ", panel.Button);
            panel.CloseMenu();
            Choose(panel.BuildMenu(), "Disable");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(ActionKind.Disabled, model.Profile.ButtonsOf(device)["KeyJ"].Kind);
            UiTests.Shot(w, shot);

            // Copied from one keyboard to all chosen keys of it, and back.
            var set = model.Profile.ButtonsOf(device);
            void Ctrl(Avalonia.Input.Key key, Avalonia.Input.PhysicalKey physical) { w.KeyPress(key, Avalonia.Input.RawInputModifiers.Control, physical, null); Dispatcher.UIThread.RunJobs(); }
            Ctrl(Avalonia.Input.Key.C, Avalonia.Input.PhysicalKey.C);
            Click(keys.View, "KeyK");
            Ctrl(Avalonia.Input.Key.V, Avalonia.Input.PhysicalKey.V);
            Assert.Equal(ActionKind.Disabled, set["KeyK"].Kind);
            Ctrl(Avalonia.Input.Key.A, Avalonia.Input.PhysicalKey.A);
            Assert.True(keys.View.Group.Count > 90);
            w.KeyPress(Avalonia.Input.Key.Delete, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Delete, null);
            Assert.DoesNotContain(set.Keys, KeyMap.IsKey);
            Ctrl(Avalonia.Input.Key.Z, Avalonia.Input.PhysicalKey.Z);
            Assert.Equal(ActionKind.Disabled, set["KeyJ"].Kind);
            Ctrl(Avalonia.Input.Key.Z, Avalonia.Input.PhysicalKey.Z);
            Assert.False(set.ContainsKey("KeyK"));
        }
        Assert.True(watcher.Key("KeyJ", true));
        Assert.True(watcher.Key("KeyJ", false));
        using (model.Recorder.StepAside()) Assert.False(watcher.Key("KeyJ", true)); // a window asks for keys
        // A macro that blocks the keyboard has only its shortcut to stop it, so these keys are themselves while it plays.
        var wait = new Macro { Id = "wait", Name = "Wait", Steps = [new() { Kind = StepKind.Wait, Ms = 60_000 }] };
        void Play(bool block, bool taken)
        {
            model.Config.Recorder.BlockKeyboard = block;
            model.Recorder.StartPlaying(wait);
            // The block itself keeps the key from others, so it is told by what the K95 does.
            Assert.Equal(!taken, model.Devices.OfType<KeyboardSession>().First().KeysAside);
            model.Recorder.StopPlaying();
        }
        Play(false, true);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Recorder.State == RecorderState.Idle; }, "stopped");
        Play(true, false);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Recorder.State == RecorderState.Idle; }, "stopped again");
        Assert.False(model.Devices.OfType<KeyboardSession>().First().KeysAside);
        await Task.Delay(100);
        Assert.DoesNotContain("take 1", g915.Calls); // the G-keys are left as they were
        w.Close();
    }
}
