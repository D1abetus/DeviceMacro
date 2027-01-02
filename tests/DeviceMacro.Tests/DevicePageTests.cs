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

/// <summary>The new look of the pages of devices: colors, the card under the mouse, the list, and what a real press does.</summary>
public class DevicePageTests
{
    static Macro Heal => new() { Id = "heal", Name = "Heal", Steps = [new() { Kind = StepKind.KeyPress, Key = "KeyH" }, new() { Kind = StepKind.Wait, Ms = 60_000 }] };

    static void Fill(AppModel model, string device, string g2, string g3, string g4, string g5, string g6)
    {
        model.Config.Macros.Add(Heal);
        model.Config.Macros.Add(new() { Id = "horn", Name = "Horn", Steps = [new() { Kind = StepKind.Sound, Target = "horn.wav", Volume = 100 }] });
        var b = model.ProfileOf(device).ButtonsOf(device);
        b.Clear();
        b[g2] = new() { Kind = ActionKind.Macro, MacroId = "heal" };
        b[g3] = new() { Kind = ActionKind.Macro, MacroId = "horn" };
        b[g4] = new() { Kind = ActionKind.Shortcut, Shortcut = ["ControlLeft", "KeyJ"] };
        b[g5] = new() { Kind = ActionKind.Disabled };
        // Its macro has been deleted.
        b[g6] = new() { Kind = ActionKind.Macro, MacroId = "gone" };
        model.Touch();
    }

    static HomeCard[] Cards(Window w) => [.. w.GetVisualDescendants().OfType<SetList>().Where(l => l.IsEffectivelyVisible).SelectMany(l => l.GetVisualDescendants().OfType<HomeCard>())];
    static string[] Names(Window w) => [.. Cards(w).Select(c => AutomationProperties.GetName(c)!)];

    [Fact]
    public void Buttons_have_a_kind()
    {
        var c = new Config { Macros = { Heal, new() { Id = "horn", Name = "Horn", Steps = [new() { Kind = StepKind.Sound, Target = "a.wav" }] }, new() { Id = "empty", Name = "Empty" } } };
        ButtonSort? Of(ButtonAction? a) => SortLook.SortOf(c, a);
        Assert.Null(Of(null));
        Assert.Null(Of(new() { Kind = ActionKind.Default }));
        Assert.Null(Of(new() { Kind = ActionKind.Macro, MacroId = "gone" }));
        Assert.Equal(ButtonSort.Macro, Of(new() { Kind = ActionKind.Macro, MacroId = "heal" }));
        Assert.Equal(ButtonSort.Macro, Of(new() { Kind = ActionKind.Macro, MacroId = "empty" }));
        Assert.Equal(ButtonSort.Sound, Of(new() { Kind = ActionKind.Macro, MacroId = "horn" }));
        Assert.Equal(ButtonSort.Key, Of(new() { Kind = ActionKind.Shortcut, Shortcut = ["KeyA"] }));
        Assert.Equal(ButtonSort.Disabled, Of(new() { Kind = ActionKind.Disabled }));
        Assert.Equal(ButtonSort.Sound, Of(new() { Kind = ActionKind.Step, Step = new() { Kind = StepKind.Record } }));
        Assert.Equal(ButtonSort.Other, Of(new() { Kind = ActionKind.Page }));
    }

    [Fact]
    public void Glow_has_the_color_of_the_lights()
    {
        Color Lit(string hex) => Color.Parse(hex);
        Assert.Equal(Lit("#FF0000"), LightGlow.Of(new Lighting { BaseColor = "#FF0000" }, 0));
        Assert.Null(LightGlow.Of(new Lighting { Effect = LightEffect.Off }, 0));
        Assert.Null(LightGlow.Of(new Lighting { BaseColor = "#000000" }, 0));
        Assert.Null(LightGlow.Of(new Lighting { Brightness = 0 }, 0));
        Assert.Null(LightGlow.Of(new Lighting { Effect = LightEffect.Wave, Brightness = 0 }, 0));
        // A few keys of another color do not change it, and most of them do.
        var some = new Lighting { BaseColor = "#FF0000", Keys = { ["KeyA"] = "#00FF00" } };
        Assert.Equal(Lit("#FF0000"), LightGlow.Of(some, 0));
        foreach (var k in KeyMap.ForLayout(true)) some.Keys[k.Id] = "#0000FF";
        Assert.Equal(Lit("#0000FF"), LightGlow.Of(some, 0));
        var wave = new Lighting { Effect = LightEffect.Wave };
        Assert.NotEqual(LightGlow.Of(wave, 0), LightGlow.Of(wave, 1.3));
        Assert.Null(LightGlow.Of((MouseLight?)null, 0));
        Assert.Equal(Lit("#00FF00"), LightGlow.Of(["#00FF00", "#00ff00", "#FF0000"]));
        Assert.Null(LightGlow.Of(Array.Empty<string>()));
    }

    [AvaloniaFact]
    public async Task Keyboard_shows_what_its_keys_do_and_when_they_are_pressed()
    {
        File.Delete(Paths.Config);
        try
        {
            var kb = new FakeKeyboard();
            using var model = new AppModel(kb, new FakeInput(), mouse: new FakeMouse(), headset: new FakeHeadset());
            var w = new MainWindow(model);
            w.Show();
            model.Start();
            OpenPart(w, "DeviceMacro");
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Session.Status.Connected && w.GetVisualDescendants().OfType<DeviceCard>().Any(c => AutomationProperties.GetName(c) == "K95 RGB Platinum"); }, "keyboard");
            Press(w.GetVisualDescendants().OfType<DeviceCard>().Single(c => AutomationProperties.GetName(c) == "K95 RGB Platinum"));
            Assert.Empty(Cards(w));
            Shot(w, "300-nothing-set");
            Fill(model, DeviceIds.K95, "G2", "F5", "G4", "KeyA", "G6");
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
            Assert.Equal(["G2 key: Heal", "G4 key: Ctrl + J", "Key F5: Horn", "Key A: Disabled"], Names(w));
            Shot(w, "301-keys-set");

            // A click on a line shows the key in the picture.
            Press(Cards(w)[2]);
            Assert.Equal("F5", w.Keyboard.Buttons.Button);
            Assert.Equal(["F5"], w.Keyboard.View.Selected);

            // The card comes after a moment, and its Play plays the macro.
            var view = w.Keyboard.View;
            Point At(string id) => view.TranslatePoint(view.PointOf(id), w)!.Value;
            Button? Play() => w.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Play Heal");
            w.MouseMove(At("G1"));
            w.MouseMove(At("G2"));
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Play() != null; }, "card");
            Shot(w, "302-hover-card");
            Assert.Equal("1. Press H", w.GetVisualDescendants().OfType<TextBlock>().First(t => t.IsEffectivelyVisible && t.Text?.StartsWith("1. ") == true).Text);
            w.MouseMove(At("KeyP"));
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Play() == null; }, "card away");
            w.MouseMove(At("G2"));
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Play() != null; }, "card again");
            Press(Play()!);
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Recorder.State != RecorderState.Idle; }, "plays");
            model.StopMacros();
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Recorder.State == RecorderState.Idle; }, "stopped");

            // The real key: a flash, then a green glow and a running time while the macro plays.
            var life = view.Life!;
            kb.Hold(KeyMap.FirstGKey + 1);
            kb.Hold();
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return life.Flash("G2") > 0; }, "flash");
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return life.Runs("G2"); }, "runs");
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return life.Flash("G2") == 0; }, "flash over");
            Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.StartsWith("Playing · 0:0") == true);
            Shot(w, "303-plays");
            model.StopMacros();
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return !life.Runs("G2"); }, "over");

            foreach (string theme in new[] { "light", "black" })
            {
                Themes.Use(Themes.Find(theme));
                Shot(w, $"304-{theme}");
            }
            Themes.Use(Themes.All[0]);
            (w.Width, w.Height) = (1090, 640);
            Dispatcher.UIThread.RunJobs();
            Shot(w, "305-small");
            w.Close();
        }
        finally
        {
            Themes.Use(Themes.All[0]);
            File.Delete(Paths.Config);
        }
    }

    [AvaloniaFact]
    public async Task Glow_can_be_turned_off()
    {
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput());
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return w.GetVisualDescendants().Contains(w.Keyboard); }, "keyboard");
        var glow = w.GetVisualDescendants().OfType<LightGlow>().Single(g => g.IsEffectivelyVisible);
        model.Profile.Lighting.BaseColor = "#FF0000";
        model.Touch();
        Assert.Equal((false, true, LightEffect.Static), (model.Config.PlainDevices, w.Keyboard.LightNow(0) != null, model.Profile.Lighting.Effect));
        Assert.Equal(Colors.Red, glow.Now);
        Assert.False(glow.Moves);
        model.Profile.Lighting.Effect = LightEffect.Cycle;
        model.Touch();
        Assert.True(glow.Moves);
        Click(w, "Settings");
        var d = w.OwnedWindows.Single();
        Dispatcher.UIThread.RunJobs();
        Shot(d, "306-settings");
        d.GetVisualDescendants().OfType<CheckBox>().Single(c => (c.Content as string)?.StartsWith("Glow") == true).IsChecked = false;
        Assert.True(model.Config.PlainDevices);
        Assert.Null(glow.Now);
        Assert.False(glow.Moves);
        d.Close();
        w.Close();
        File.Delete(Paths.Config);
    }

    [AvaloniaFact]
    public async Task Profile_menu_makes_and_removes_profiles()
    {
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput());
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return w.GetVisualDescendants().Contains(w.Keyboard); }, "keyboard");
        var lines = Lines(w, "profile");
        Shot(w, "307-profile-menu");
        Assert.Equal([("New", true), ("Copy", true), ("Rename", true), ("Delete", false), ("Automatic", true)], lines.Select(i => ((string)i.Header!, i.IsEnabled)));
        w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();
        More(w, "profile", "New");
        Assert.Equal(2, model.Config.Profiles.Count);
        More(w, "profile", "Rename");
        var box = w.GetVisualDescendants().OfType<TextBox>().Single(t => t.IsEffectivelyVisible);
        box.Text = "Game";
        Click(w, "Save");
        Assert.Equal("Game", model.Config.Profiles[1].Name);
        More(w, "profile", "Delete");
        Assert.Equal(2, model.Config.Profiles.Count); // it asks first
        Shot(w, "308-delete-profile");
        Click(w, "Delete");
        Assert.Single(model.Config.Profiles);
        Assert.Equal(["Reconnect", "Disable", "Export buttons and settings", "Import buttons and settings", "Devices"], Lines(w, "device").Select(i => i.Header as string));
        Shot(w, "309-device-menu");
        w.Close();
        File.Delete(Paths.Config);
    }

    [AvaloniaFact]
    public async Task Other_devices_show_their_buttons_too()
    {
        File.Delete(Paths.Config);
        var mouse = new FakeMouse();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), mouse: mouse, launchpad: new FakeLaunchpad(), deck: new FakeDeck(), wheel: new FakeBox(G27.Simple, BoxTests.Describe(BoxTests.Wheel)));
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        DeviceCard? Tab(string name) => w.GetVisualDescendants().OfType<DeviceCard>().SingleOrDefault(c => c.IsEffectivelyVisible && AutomationProperties.GetName(c) == name);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); return new[] { "G502 X PLUS", "Launchpad", "Stream Deck", "G27" }.All(n => Tab(n) != null) && model.Mouse!.Status.Connected; }, "tabs");

        void Open(string name)
        {
            Press(Tab(name)!);
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
        }
        Open("G502 X PLUS");
        Fill(model, DeviceIds.G502X, "Back", "DpiUp", "Forward", "DpiShift", "Middle");
        Shot(w, "310-mouse");
        Assert.Equal(4, Cards(w).Length);
        Press(Cards(w).Single(c => AutomationProperties.GetName(c)!.EndsWith(": Heal")));
        Assert.Equal(("Back", "Back"), (w.Mouse!.Buttons.Button, w.Mouse.View.Selected));
        Click(w, "Sensitivity");
        Assert.Empty(Cards(w));
        Shot(w, "311-sensitivity");

        Open("Launchpad");
        string pad = w.Launchpad!.Buttons.Button, page = pad[..pad.LastIndexOf('/')];
        Fill(model, DeviceIds.Launchpad, $"{page}/1,1", $"{page}/3,3", $"{page}/5,0", "other/2,2", $"{page}/7,7");
        Assert.Equal(["Top button 6: Ctrl + J", "Pad 2, row 1: Heal", "Pad 4, row 3: Horn"], Names(w));
        Press(Cards(w)[1]);
        Assert.Equal((1, 1), w.Launchpad.View.Selected);
        Shot(w, "312-launchpad");

        Open("Stream Deck");
        string key = w.StreamDeck!.Buttons.Button;
        page = key[..key.LastIndexOf('/')];
        Fill(model, DeviceIds.StreamDeck, $"{page}/1,1", $"{page}/3,0", $"{page}/0,0", "other/2,2", $"{page}/2,1");
        Assert.Equal(["Key 1, row 1: Ctrl + J", "Key 4, row 1: Horn", "Key 2, row 2: Heal"], Names(w));
        Press(Cards(w)[2]);
        Assert.Equal("1,1", w.StreamDeck.View.Selected);
        Shot(w, "313-stream-deck");

        // A line can be of another picture of the same device.
        Open("G27");
        Fill(model, DeviceIds.G27, "Brake", "Clutch", "Throttle", G27Look.Wheel.Buttons[0].Id, "none");
        Shot(w, "314-g27");
        Press(Cards(w).Single(c => AutomationProperties.GetName(c)!.EndsWith(": Heal")));
        Shot(w, "315-g27-pedals");
        Assert.Equal("Brake", w.GetVisualDescendants().OfType<MouseView>().Single(v => v.IsEffectivelyVisible).Selected);
        w.Close();
        File.Delete(Paths.Config);
    }
}
