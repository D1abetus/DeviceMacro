using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>The cards, folders, search, favourites and dragging of the macro folders.</summary>
public class FolderViewTests
{
    static Macro Sample(string name, string folder, params MacroStep[] steps) => new() { Id = name, Name = name, Folder = folder, Steps = [.. steps] };
    static MacroStep Tap(string key) => new() { Kind = StepKind.KeyPress, Key = key };
    static MacroStep Pause(int ms) => new() { Kind = StepKind.Wait, Ms = ms };

    static void Draw(Window w) { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); Dispatcher.UIThread.RunJobs(); }
    static List<MacroCard> Cards(Window w) { Draw(w); return [.. w.GetVisualDescendants().OfType<MacroCard>().Where(c => c.IsEffectivelyVisible)]; }
    static string[] CardNames(Window w) => [.. Cards(w).Select(c => c.Macro.Name)];
    static MacroCard CardOf(Window w, string name) => Cards(w).Single(c => c.Macro.Name == name);
    static Button NamedButton(Window w, string name) { Draw(w); return w.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == name); }
    static Point Spot(Window w, Control c, double x, double y) => c.TranslatePoint(new(x < 0 ? c.Bounds.Width + x : x, y), w)!.Value;

    static void Drag(Window w, Point from, Point to, string? shot = null)
    {
        Draw(w);
        w.MouseMove(from);
        w.MouseDown(from, Avalonia.Input.MouseButton.Left);
        w.MouseMove(from + new Point(12, 0), RawInputModifiers.LeftMouseButton);
        w.MouseMove(to, RawInputModifiers.LeftMouseButton);
        if (shot != null) UiTests.Shot(w, shot);
        w.MouseUp(to, Avalonia.Input.MouseButton.Left);
        Draw(w);
    }

    static (AppModel, MainWindow) Folders(FakeInput input, FakeDesktop desk)
    {
        File.Delete(Paths.Config);
        var model = new AppModel(new FakeKeyboard(), input, desktop: desk, watcher: new FakeWatcher(), events: new EventTests.FakeEvents());
        var c = model.Config;
        string games = c.AddFolder("Games").Id, work = c.AddFolder("Work").Id;
        (c.Folders[^1].Icon, c.Folders[^1].Color, c.Folders[^2].Icon, c.Folders[^2].Color) = ("Work", "#F2789F", "Controller", "#E8C53A");
        c.Macros.AddRange([
            Sample("Collect ore", games, Tap("KeyE"), Pause(1500), new() { Kind = StepKind.Click, X = 5, Y = 5 }, new() { Kind = StepKind.IfPixel, Color = "#FF0000", X = 1, Y = 1 }, Tap("KeyQ"), new() { Kind = StepKind.EndIf }, new() { Kind = StepKind.Sound, Target = "ding.wav" }),
            Sample("Open chest", games, Tap("KeyF"), Pause(400), Tap("KeyF")),
            Sample("Heal", games, Tap("KeyH"), Pause(60_000)),
            Sample("Sprint", games, Tap("ShiftLeft")),
            Sample("Morning routine", work, new() { Kind = StepKind.Url, Target = "example.com" }, Pause(2000), new() { Kind = StepKind.Text, Text = "hello" }),
            Sample("Signature", work, new MacroStep { Kind = StepKind.Text, Text = "Best regards" }),
            Sample("Empty one", Config.General)]);
        var now = DateTime.UtcNow;
        foreach (var (i, m) in c.Macros.Index()) m.Edited = i == 3 ? null : now.AddMinutes(-7 * Math.Pow(4, i));
        var ore = c.Macros[0];
        ore.HotKey = new() { Keys = ["ControlLeft", "KeyJ"] };
        ore.Events = [new() { Kind = MacroEventKind.ProgramOpens, Target = "game.exe", On = true }];
        c.Current.ButtonsOf(DeviceIds.K95)["G1"] = new() { Kind = ActionKind.Macro, MacroId = "Collect ore" };
        c.Current.ButtonsOf(DeviceIds.K95)["G2"] = new() { Kind = ActionKind.Macro, MacroId = "Heal" };
        c.Current.ButtonsOf(DeviceIds.K95)["G3"] = new() { Kind = ActionKind.Macro, MacroId = "Morning routine" };
        c.StartMacro = "Morning routine";
        foreach (string fish in new[] { "fish1", "fish2", "fish3" })
        {
            c.Current.Sound.Clips.Add(new() { Id = fish, Name = fish });
            c.Current.ButtonsOf(DeviceIds.Sound)[fish] = new() { Kind = ActionKind.Macro, MacroId = "Open chest" };
        }
        c.Current.Voice.Words.Add(new() { Id = "w", Text = "chest" });
        c.Current.ButtonsOf(DeviceIds.Voice)["w"] = new() { Kind = ActionKind.Macro, MacroId = "Open chest" };
        model.Touch();
        var w = new MainWindow(model) { Width = 1280, Height = 760 };
        w.Show();
        UiTests.OpenPart(w, "Macro Recorder");
        return (model, w);
    }

    [AvaloniaFact]
    public async Task Macro_folders_show_cards_that_can_be_found_starred_dragged_and_played()
    {
        ScreenPick.Settle = TimeSpan.FromMilliseconds(1);
        var input = new FakeInput();
        var (model, w) = Folders(input, new FakeDesktop());
        try
        {
            var c = model.Config;
            string games = c.Folders.Single(f => f.Name == "Games").Id, work = c.Folders.Single(f => f.Name == "Work").Id;

            // --- folders and cards
            Assert.Equal(["Empty one"], CardNames(w));
            UiTests.Press(NamedButton(w, "Folder Games"));
            Assert.Equal(["Collect ore", "Open chest", "Heal", "Sprint"], CardNames(w));
            UiTests.Shot(w, "600-cards");
            string[] buttons = [.. w.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).Select(b => b.Content as string).OfType<string>()];
            Assert.Contains("Create", buttons);
            Assert.DoesNotContain("Rename", buttons);
            var texts = CardOf(w, "Collect ore").GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
            Assert.Contains("G1", texts);
            Assert.Contains(texts, t => t!.StartsWith("7 steps · 1.6 s"));
            // The app is told once, however many sounds play the macro, and the tip names them.
            var chest = CardOf(w, "Open chest").GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
            Assert.Equal((1, 1), (chest.Count(t => t == "SoundMacro"), chest.Count(t => t == "VoiceMacro")));
            Assert.DoesNotContain(chest, t => t!.Contains("fish"));
            Assert.Contains(CardOf(w, "Open chest").GetVisualDescendants().OfType<Control>(), b => ToolTip.GetTip(b) is string tip && tip.Contains("\"fish1\"") && tip.Contains("\"fish3\""));
            UiTests.Press(CardOf(w, "Heal"));
            UiTests.Shot(w, "601-card-chosen");
            Assert.Contains(w.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && b.Content as string == "Rename");
            Assert.DoesNotContain(w.GetVisualDescendants().OfType<MacroEditor>(), e => e.IsEffectivelyVisible);

            // --- favourites
            UiTests.Press(NamedButton(w, "Add Heal to favourites"));
            Assert.Equal(["Heal", "Collect ore", "Open chest", "Sprint"], CardNames(w));
            UiTests.Press(NamedButton(w, "Remove Heal from favourites"));
            Assert.Null(c.FindMacro("Heal")!.Starred);

            // --- the own order
            Drag(w, Spot(w, CardOf(w, "Sprint"), 100, 60), Spot(w, CardOf(w, "Collect ore"), 20, 60), "602-drag-order");
            Assert.Equal(["Sprint", "Collect ore", "Open chest", "Heal"], CardNames(w));
            Assert.Equal(MacroSort.Own, c.MacroSort);
            Drag(w, Spot(w, CardOf(w, "Collect ore"), 100, 60), Spot(w, CardOf(w, "Heal"), -10, 60));
            Assert.Equal(["Sprint", "Open chest", "Heal", "Collect ore"], CardNames(w));
            Assert.Equal("Collect ore", c.Macros[0].Name); // the order of the dates stays
            Assert.Equal(c.MacrosOf(games).Select(m => m.Id), Config.Parse(c.ToJson()).MacrosOf(games).Select(m => m.Id));

            // --- to another folder, all the checked ones
            CardOf(w, "Sprint").Check.IsChecked = true;
            CardOf(w, "Heal").Check.IsChecked = true;
            var row = NamedButton(w, "Folder Work");
            Drag(w, Spot(w, CardOf(w, "Heal"), 100, 60), Spot(w, row, 50, 15), "603-drag-folder");
            Assert.Equal((work, work, games), (c.FindMacro("Sprint")!.Folder, c.FindMacro("Heal")!.Folder, c.FindMacro("Open chest")!.Folder));
            Assert.Equal(["Open chest", "Collect ore"], CardNames(w));
            // Back on its own place nothing happens, and it is no click.
            Drag(w, Spot(w, CardOf(w, "Open chest"), 100, 60), Spot(w, CardOf(w, "Open chest"), 130, 60));
            Assert.Equal(["Open chest", "Collect ore"], CardNames(w));
            Assert.False(CardOf(w, "Open chest").Chosen);

            // --- the search goes through every folder, and the box keeps the keyboard
            var search = w.GetVisualDescendants().OfType<TextBox>().Single(t => t.IsEffectivelyVisible && AutomationProperties.GetName(t) == "Search macros");
            search.Focus();
            w.KeyTextInput("O");
            w.KeyTextInput("r");
            Assert.Equal(["Morning routine", "Collect ore"], CardNames(w).OrderByDescending(n => n));
            Assert.True(search.IsFocused);
            UiTests.Shot(w, "604-search");
            w.KeyPress(Avalonia.Input.Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.Equal(["Open chest", "Collect ore"], CardNames(w));

            // --- rows
            UiTests.Press(NamedButton(w, "Folder All macros"));
            UiTests.Press(NamedButton(w, "Show as rows"));
            Assert.Equal(7, Cards(w).Count);
            Assert.True(Config.Parse(c.ToJson()).MacroRows);
            UiTests.Shot(w, "605-rows");
            w.Width = 1090;
            Themes.Use(Themes.Find("light"));
            UiTests.Shot(w, "605-rows-light");
            Assert.Single(Cards(w).Select(x => x.Bounds.Width).Distinct());
            Themes.Use(Themes.Find("dark"));
            w.Width = 1280;
            string[] before = CardNames(w);
            Drag(w, Spot(w, CardOf(w, before[5]), 300, 10), Spot(w, CardOf(w, before[1]), 300, 5), "606-drag-rows");
            Assert.Equal([before[0], before[5], before[1]], CardNames(w)[..3]);
            UiTests.Press(NamedButton(w, "Show as cards"));

            // --- a run glows, and the same button stops it
            c.FindMacro("Heal")!.Steps.Insert(0, Pause(20));
            UiTests.Press(NamedButton(w, "Play Heal"));
            await Wait.Until(() => { Draw(w); return input.Log.Contains("-KeyH"); }, "the macro");
            await Wait.Until(() => CardOf(w, "Heal").IsRunning, "the glow");
            UiTests.Shot(w, "607-running");
            UiTests.Press(NamedButton(w, "Stop Heal"));
            await Wait.Until(() => { Draw(w); return !CardOf(w, "Heal").IsRunning && !w.Topmost && model.Recorder.State == RecorderState.Idle; }, "the end");
            Assert.False(NamedButton(w, "Play Empty one").IsEnabled);
            // One that clicks needs the window out of the way.
            UiTests.Press(NamedButton(w, "Play Collect ore"));
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Running.Count > 0; }, "the start");
            Assert.Equal(WindowState.Minimized, w.WindowState);
            model.StopMacros();
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return w.WindowState == WindowState.Normal; }, "the window");
            w.Close();
        }
        finally { model.Dispose(); File.Delete(Paths.Config); }
    }

    [AvaloniaFact]
    public void Empty_folders_are_behind_one_line_until_it_is_opened()
    {
        var (model, w) = Folders(new FakeInput(), new FakeDesktop());
        try
        {
            string one = model.Config.AddFolder("Nothing yet").Id, two = model.Config.AddFolder("Old games").Id;
            model.Touch();
            Draw(w);
            bool Seen(string name) => w.GetVisualDescendants().OfType<Button>().Any(b => b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b) == name);
            Assert.True(Seen("Folder Games") && !Seen("Folder Nothing yet") && !Seen("Folder Old games"));
            UiTests.Shot(w, "640-empty-folders-closed");
            UiTests.Press(NamedButton(w, "Expand empty folders"));
            Draw(w);
            Assert.True(Seen("Folder Nothing yet") && Seen("Folder Old games") && Config.Parse(model.Config.ToJson()).ShowEmptyFolders);
            UiTests.Shot(w, "641-empty-folders-open");
            // The open one stays in sight, and one that gets a macro goes among the others.
            UiTests.Press(NamedButton(w, "Folder Old games"));
            UiTests.Press(NamedButton(w, "Collapse empty folders"));
            Draw(w);
            Assert.True(!Seen("Folder Nothing yet") && Seen("Folder Old games"));
            model.Config.Macros[0].Folder = one;
            model.Touch();
            Draw(w);
            Assert.True(Seen("Folder Nothing yet"));
            w.Close();
        }
        finally { model.Dispose(); File.Delete(Paths.Config); }
    }

    [AvaloniaFact]
    public async Task A_folder_gets_its_own_color_and_icon()
    {
        var (model, w) = Folders(new FakeInput(), new FakeDesktop());
        try
        {
            var f = model.Config.Folders.Single(f => f.Name == "Games");
            UiTests.Press(NamedButton(w, "Folder Games"));
            UiTests.Press(NamedButton(w, "Change the folder"));
            Draw(w);
            void Pick(string text)
            {
                var at = Spot(w, w.GetVisualDescendants().OfType<MenuItem>().Single(i => i.IsEffectivelyVisible && i.Header as string == text), 20, 12);
                w.MouseDown(at, Avalonia.Input.MouseButton.Left);
                w.MouseUp(at, Avalonia.Input.MouseButton.Left);
                Draw(w);
            }
            Pick("Color and icon");
            UiTests.Press(NamedButton(w, "Red"));
            UiTests.Press(NamedButton(w, "Heart"));
            Assert.Equal(("#EF5350", "Heart"), (f.Color, f.Icon));
            UiTests.Shot(w, "608-folder-looks");
            w.KeyPress(Avalonia.Input.Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Draw(w);
            var copy = Config.Parse(model.Config.ToJson()).Folders.Single(x => x.Id == f.Id);
            Assert.Equal((f.Color, f.Icon), (copy.Color, copy.Icon));
            // What a newer version or a broken file has there is not trusted.
            Assert.Equal("Folder", FolderLooks.Of(new() { Id = "x", Color = "no color", Icon = "Rocket" }).Icon);
            Assert.StartsWith("#", FolderLooks.Of(new() { Id = "x", Color = "no color" }).Hex);

            // The same view where a macro is chosen for a button.
            model.Start();
            UiTests.OpenPart(w, "DeviceMacro");
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Session.Status.Connected && w.Keyboard.IsEffectivelyVisible; }, "keyboard");
            w.Keyboard.Show(KeyboardSection.Macro);
            w.Keyboard.Buttons.OpenMacros();
            // A keyboard that has just connected can still draw its page again.
            await Wait.Until(() => { Draw(w); return w.GetVisualDescendants().OfType<Button>().Any(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Folder Games"); }, "the folders");
            UiTests.Press(NamedButton(w, "Folder Games"));
            UiTests.Press(CardOf(w, "Heal"));
            UiTests.Shot(w, "609-for-a-button");
            Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "In use: Heal");
            Assert.DoesNotContain(w.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && b.Content as string is "Export" or "Import");
            w.Close();
        }
        finally { model.Dispose(); File.Delete(Paths.Config); }
    }

    [Fact]
    public void Own_order_begins_from_the_one_in_use_and_survives_deleting()
    {
        var c = Config.Fresh();
        foreach (string n in new[] { "a", "b", "c", "d" }) c.Macros.Add(Sample(n, Config.General));
        string Order() => string.Concat(c.MacrosOf(null).Select(m => m.Id));
        c.MacroSort = MacroSort.Newest;
        c.PlaceMacros([c.FindMacro("a")!], c.FindMacro("c")!);
        Assert.Equal("dacb", Order());
        c.FindMacro("b")!.Starred = true;
        Assert.Equal("bdac", Order());
        c.DeleteMacro(c.FindMacro("a")!);
        Assert.Equal(["d", "c", "b"], c.MacroOrder);
        c.Macros.Add(Sample("new", Config.General));
        Assert.Equal("bdcnew", Order());
        // A copy is no favourite, and a favourite is the same macro when it is imported again.
        Assert.Null(c.Duplicate(c.FindMacro("b")!).Starred);
        var other = Config.Parse(c.ToJson());
        other.FindMacro("b")!.Starred = null;
        Assert.Equal(0, Backup.AddMacros(other, c));
        Assert.Equal(c.ToJson(), Config.Parse(c.ToJson()).ToJson());
    }

    [Theory]
    [InlineData(400, 400, false, false, "0.4 s")]
    [InlineData(1500, 4000, false, false, "1.5 s to 4 s")]
    [InlineData(61_000, 61_000, true, false, "over 1 min 1 s")]
    [InlineData(3_720_000, 3_720_000, false, false, "1 h 2 min")]
    [InlineData(5, 5, false, true, "until stopped")]
    public void Length_of_a_macro_is_short_on_its_card(double least, double most, bool open, bool endless, string text) => Assert.Equal(text, MacroCard.Short(new(least, most, open, endless)));
}
