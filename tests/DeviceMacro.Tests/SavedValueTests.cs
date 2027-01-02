using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>What the steps save to variables, and where variables can be used.</summary>
public class SavedValueTests
{
    static MacroStep Say(string text) => new() { Kind = StepKind.Text, Text = text };
    static MacroStep End() => new() { Kind = StepKind.EndIf };

    static async Task<(List<string> Log, List<string> Failed)> Play(FakeDesktop desk, Action<MacroPlayer> set, params MacroStep[] steps)
    {
        var (input, failed) = (new FakeInput(), new List<string>());
        using var player = new MacroPlayer(input) { Desktop = desk };
        set(player);
        player.Failed += (_, why) => failed.Add(why);
        var ended = new TaskCompletionSource();
        player.Ended += _ => ended.TrySetResult();
        player.Press("x", new Macro { Steps = [.. steps] });
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));
        return ([.. input.Log], failed);
    }

    [Fact]
    public async Task The_state_of_the_computer_is_saved_also_when_the_IF_is_not_so()
    {
        var desk = new FakeDesktop { Battery = new(45, true), Idle = 12_900, Title = "Notes", InFront = "pad" };
        desk.Loads[Load.Cpu] = 31;
        desk.Servers.Add("here");
        desk.Open.Add("pad");
        var (log, failed) = await Play(desk, _ => { },
            new() { Kind = StepKind.IfBattery, Part = DeviceIds.Computer, Test = TextTest.Less, Count = 20, Variable = "battery" }, Say("wrong"), End(), Say("{battery_percent} {battery_charging}"),
            new() { Kind = StepKind.IfLoad, Load = Load.Cpu, Count = 80, Variable = "cpu" }, Say("wrong"), End(), Say("{cpu}"),
            new() { Kind = StepKind.IfIdle, Ms = 60_000, Variable = "idle" }, Say("wrong"), End(), Say("{idle}"),
            new() { Kind = StepKind.IfPing, Target = "here", Variable = "ping" }, Say("{ping}"), End(),
            new() { Kind = StepKind.IfPing, Target = "nowhere", Variable = "none" }, Say("wrong"), End(), Say("{none}"),
            new() { Kind = StepKind.IfWindow, Target = "pad", Variable = "window" }, Say("{window_title} {window_left} {window_top} {window_width} {window_height}"), End(),
            new() { Kind = StepKind.IfWindowActive, Target = "other", Variable = "second" }, Say("wrong"), End(), Say("{second_title}"),
            new() { Kind = StepKind.WaitWindow, Target = "pad", Variable = "third" }, Say("{third_title}"));
        Assert.Empty(failed);
        Assert.Equal(["text 45 yes", "text 31", "text 12", "text 23", "text {none}", "text Notes 100 50 200 200", "text {second_title}", "text Notes"], log.Select(l => l.Replace("text:", "text ")));
    }

    [Fact]
    public async Task The_path_of_a_screenshot_goes_to_the_next_steps()
    {
        string folder = Directory.CreateTempSubdirectory().FullName, to = Path.Combine(folder, "to");
        Directory.CreateDirectory(to);
        var desk = new FakeDesktop { Output = "two\nlines" };
        var (log, failed) = await Play(desk, p => p.Screenshots = new(folder, PictureFile.Encode),
            new() { Kind = StepKind.Screenshot, Text = "a", Naming = ShotName.Number, Variable = "shot" }, new() { Kind = StepKind.CopyFile, Target = "{shot}", To = to, Finish = true },
            new() { Kind = StepKind.PowerShell, Text = "Get-It", Finish = true, Variable = "said" }, Say("{said}"));
        Assert.Empty(failed);
        Assert.True(File.Exists(Path.Combine(to, "a_1.png")));
        Assert.Contains("two\nlines", Assert.Single(log));
    }

    [Fact]
    public async Task What_was_found_and_what_was_pressed_have_their_names()
    {
        var desk = new FakeDesktop();
        desk.Objects.AddRange([new("dog", 0.9, new(10, 10, 20, 20)), new("cat", 0.9, new(10, 200, 20, 20))]);
        desk.Lines.Add([new("Quit", new(100, 100, 30, 10))]);
        var watcher = new FakeWatcher();
        var play = Play(desk, p => (p.Watcher, p.Variables.KeyName) = (watcher, k => $"<{k}>"),
            new() { Kind = StepKind.FindObject, Texts = ["dog", "cat"], FoundVariable = "what", SavedWhich = WhichPlace.Bottom, TimeoutMs = 10 }, Say("{what}"),
            new() { Kind = StepKind.IfText, Texts = ["Play", "quit"], FoundVariable = "text" }, Say("{text}"), End(),
            new() { Kind = StepKind.WaitInput, Variable = "key", TimeoutMs = 5000 }, Say("{key}"), new() { Kind = StepKind.Wait, Ms = 300 }, new() { Kind = StepKind.WaitInput, Variable = "key", TimeoutMs = 5000 }, Say("{key}"));
        async Task Send(SeenInput e)
        {
            await Wait.Until(() => watcher.Count == 1, "the step");
            watcher.Send(e);
            await Wait.Until(() => watcher.Count == 0 || play.IsCompleted, "what was pressed");
        }
        await Send(new(SeenKind.Key, "F5", default, true, 0, 0, 0, false, false, false, 0));
        await Send(new(SeenKind.Button, null, MouseButton.Left, true, 0, 0, 0, false, false, false, 0));
        var (log, failed) = await play;
        Assert.Empty(failed);
        Assert.Equal(["cat", "quit", "<F5>", "Left mouse button"], log.Select(l => l[(l.IndexOf(':') + 1)..]));
    }

    [Fact]
    public async Task A_recording_gives_its_file_when_it_ends()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        var audio = new FakeAudio();
        using var clips = new ClipRecorder(audio, () => new(new("Desk microphone"), folder));
        Assert.Null(await clips.Do(new MacroStep { Kind = StepKind.Record, Turn = Turn.On }));
        audio.Play(FakeAudio.Tone(400, 900));
        await Wait.Until(() => audio.Left == 0, "the whole sound");
        await Task.Delay(50);
        string? file = await clips.Do(new MacroStep { Kind = StepKind.Record, Turn = Turn.Off });
        Assert.Equal(Assert.Single(Directory.GetFiles(folder)), file);
        Assert.Null(await clips.Do(new MacroStep { Kind = StepKind.Record, Turn = Turn.Off }));
    }

    [Fact]
    public void Names_of_many_variables_are_new_in_a_pasted_step()
    {
        MacroStep mine = new() { Kind = StepKind.IfBattery, Variable = "battery" };
        MacroStep[] pasted = [mine.Copy(), Say("{battery_percent} {battery_charging} {battery}")];
        MacroVariables.Renew(pasted, [mine]);
        Assert.Equal(("battery2", "{battery2_percent} {battery2_charging} {battery}"), (pasted[0].Variable, pasted[1].Text));
        Assert.Equal(["battery2_percent", "battery2_charging"], MacroVariables.MadeBy(pasted[0]));
        // A step that saves nothing does not begin to.
        MacroStep[] other = [new() { Kind = StepKind.Screenshot }];
        MacroVariables.Renew(other, [mine]);
        Assert.Null(other[0].Variable);
    }

    static StepDialog Open(AppModel model, MacroStep step, params MacroStep[] mine)
    {
        var d = new StepDialog(model, step, "Step", ["Start"], mine);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        return d;
    }

    static CheckBox? Box(Window d, string text) => d.GetVisualDescendants().OfType<CheckBox>().FirstOrDefault(b => b.Content as string == text);
    static ComboBox? List(Window d, string name) => d.GetVisualDescendants().OfType<ComboBox>().FirstOrDefault(c => AutomationProperties.GetName(c) == name);
    static void Press(Window d, string text, bool last = false)
    {
        var all = d.GetVisualDescendants().OfType<Button>();
        (last ? all.Reverse() : all).First(b => b.Content as string == text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Each_step_saves_when_Save_variable_is_ticked()
    {
        using var model = UiTests.Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        (MacroStep, string[])[] all =
        [
            (new() { Kind = StepKind.IfBattery, Part = DeviceIds.Computer, Count = 20 }, ["battery_percent", "battery_charging"]), (new() { Kind = StepKind.IfLoad, Load = Load.Ram }, [Load.Ram.Variable()]),
            (new() { Kind = StepKind.Screenshot }, ["screenshot_file"]), (new() { Kind = StepKind.Record, Turn = Turn.Off, After = ClipAfter.Save }, ["recording_file"]),
            (new() { Kind = StepKind.PowerShell, Text = "a", Finish = true }, ["command_output"]), (new() { Kind = StepKind.WaitInput }, ["pressed"]), (new() { Kind = StepKind.IfPing, Target = "a" }, ["ping_ms"]),
            (new() { Kind = StepKind.IfIdle, Ms = 1000 }, ["idle_seconds"]),
            .. new[] { StepKind.IfWindow, StepKind.IfWindowActive, StepKind.WaitWindow }.Select(k => (new MacroStep { Kind = k, Target = "", Title = "" }, new[] { "window_title", "window_left", "window_top", "window_width", "window_height" }))
        ];
        foreach (var (step, made) in all)
        {
            var d = Open(model, step);
            Assert.False(Box(d, "Save variable")!.IsChecked);
            Box(d, "Save variable")!.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(made, MacroVariables.MadeBy(d.Step));
            Assert.EndsWith($" → {string.Join(", ", made)}", MacroText.Describe(d.Step));
            if (step.Kind is StepKind.IfBattery or StepKind.Screenshot or StepKind.IfWindow or StepKind.PowerShell)
            {
                if (step.Kind == StepKind.Screenshot) d.GetVisualDescendants().OfType<ScrollViewer>().MaxBy(v => v.Extent.Height)!.Offset = new(0, 900);
                Dispatcher.UIThread.RunJobs();
                UiTests.Shot(d, $"240-saves-{step.Kind}");
            }
            Box(d, "Save variable")!.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(MacroVariables.MadeBy(d.Step));
            d.Close();
        }
        // What can't be saved is not offered.
        foreach (var s in new MacroStep[] { new() { Kind = StepKind.Screenshot, Shot = ShotAfter.Open }, new() { Kind = StepKind.Record, Turn = Turn.On }, new() { Kind = StepKind.PowerShell, AsAdmin = true },
            new() { Kind = StepKind.WaitInput, Key = "KeyA" }, new() { Kind = StepKind.WaitWindow, Not = true } })
        {
            var d = Open(model, s);
            Assert.Null(Box(d, "Save variable"));
            d.Close();
        }
        var find = Open(model, new() { Kind = StepKind.FindObject, Texts = ["dog", "cat"] });
        Box(find, "Save variable")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(find.Step.FoundVariable);
        Box(find, "Save which object was found to a variable")!.IsChecked = true;
        Assert.Equal("found_object", find.Step.FoundVariable);
        find.Close();
    }

    [AvaloniaFact]
    public void Places_and_files_come_from_variables()
    {
        using var model = UiTests.Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        MacroStep[] mine = [new() { Kind = StepKind.FindObject, SpotVariable = "object", SavesArea = true }, new() { Kind = StepKind.Screenshot, Variable = "screenshot_file" }];
        foreach (var step in new MacroStep[] { new() { Kind = StepKind.MouseMove, X = 5, Y = 6, InWindow = true }, new() { Kind = StepKind.Click, X = 5, Y = 6 }, new() { Kind = StepKind.Scroll, Count = 1, X = 5, Y = 6 }, new() { Kind = StepKind.WaitPixel, X = 5, Y = 6, Color = "#FF0000" } })
        {
            var d = Open(model, step, mine);
            Assert.Null(List(d, "X"));
            Press(d, "Variable", true);
            Assert.Equal(("{object_x}", "{object_y}", (bool?)null), (StepNumbers.Of(d.Step, "X"), StepNumbers.Of(d.Step, "Y"), d.Step.InWindow));
            if (step.Kind == StepKind.MouseMove) UiTests.Shot(d, "241-place-variables");
            var x = List(d, "X")!;
            x.SelectedItem = x.Items.First(i => (i as string)!.StartsWith("object_left"));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("{object_left}", StepNumbers.Of(d.Step, "X"));
            // It opens the same way again.
            var again = Open(model, d.Step, mine);
            Assert.NotNull(List(again, "X"));
            again.Close();
            Press(d, "Manual", true);
            Assert.Equal((5, 6, false), (d.Step.X, d.Step.Y, StepNumbers.Any(d.Step, "X", "Y")));
            d.Close();
        }
        var place = Open(model, new() { Kind = StepKind.PlaceWindow, Target = "", Title = "" }, mine);
        Press(place, "Variable");
        Assert.Equal(["{object_left}", "{object_top}", "{object_width}", "{object_height}"], new[] { "X", "Y", "Width", "Height" }.Select(n => StepNumbers.Of(place.Step, n)));
        UiTests.Shot(place, "242-window-variables");
        Box(place, "Move it")!.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((null, null, "{object_width}"), (place.Step.X, StepNumbers.Of(place.Step, "X"), StepNumbers.Of(place.Step, "Width")));
        place.Close();

        foreach (var kind in new[] { StepKind.CopyFile, StepKind.DeleteFile, StepKind.IfFile, StepKind.Launch, StepKind.Print, StepKind.Sound, StepKind.Wallpaper, StepKind.WaitFile, StepKind.Focus, StepKind.IfProgram })
        {
            var d = Open(model, new() { Kind = kind, Target = "", To = kind == StepKind.CopyFile ? "" : null }, mine);
            Assert.Contains(d.GetVisualDescendants().OfType<Button>(), b => b.Content as string == "Insert a variable");
            if (kind == StepKind.CopyFile)
            {
                d.GetVisualDescendants().OfType<TextBox>().First().Text = "{screenshot_file}";
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("{screenshot_file}", d.Step.Target);
                UiTests.Shot(d, "243-file-variable");
            }
            d.Close();
        }
    }

    static MacroStep Word(MacroStep s, string what, string text) { StepWords.Set(s, what, text); return s; }
    static MacroStep Number(MacroStep s, string what, string text) { StepNumbers.Set(s, what, text); return s; }
    static MacroStep Make(string name, string value) => new() { Kind = StepKind.CreateVariable, Variable = name, Text = value };

    [Fact]
    public async Task Keys_colors_images_and_macros_come_from_variables()
    {
        string file = Path.Combine(Directory.CreateTempSubdirectory().FullName, "look.png");
        var desk = new FakeDesktop();
        desk.Fill(new(30, 40, 6, 5), new(200, 30, 30));
        File.WriteAllBytes(file, PictureFile.Encode(desk.Look(new(28, 38, 10, 9)), ShotFormat.Png, 100));
        var (log, failed) = await Play(desk, p =>
            {
                p.Variables.ReadImage = ImageFile.Read;
                p.Variables.KeyName = k => k == "Semicolon" ? "Ö" : InputKeys.Label(k);
                p.Library = new Dictionary<string, Macro> { ["id"] = new() { Id = "id", Name = "Other one", Steps = [Say("other")] } };
            },
            Make("key", "ö"), Make("color", "#c81e1e"), Make("file", file), Make("macro", "other ONE"), Make("near", "10"), Make("printer", "HP LaserJet"),
            Word(new() { Kind = StepKind.KeyPress, Key = "KeyA" }, StepWords.Key, "{key}"),
            Word(new() { Kind = StepKind.FindPixel, Area = SearchArea.Screen, SpotVariable = "pixel", TimeoutMs = 10 }, StepWords.Color, "{color}"), Say("{pixel_x} {pixel_y}"),
            Make("color", "#C01E1E"), Number(Word(new() { Kind = StepKind.IfPixel, X = 30, Y = 40, Tolerance = 0 }, StepWords.Color, "{color}"), StepNumbers.Tolerance, "{near}"), Say("near"), End(),
            Word(new() { Kind = StepKind.IfImage, Area = SearchArea.Screen, SpotVariable = "image", SavedSpot = SpotOn.TopLeft }, StepWords.Image, "{file}"), Say("{image_x} {image_y}"), End(),
            Word(new() { Kind = StepKind.RunMacro }, StepWords.Macro, "{macro}"),
            Word(new() { Kind = StepKind.PrintWindow }, StepWords.Printer, "{printer}"));
        Assert.Empty(failed);
        Assert.Contains("Semicolon", string.Join(" ", log));
        Assert.DoesNotContain("KeyA", string.Join(" ", log));
        Assert.Equal(["text:30 40", "text:near", "text:28 38", "text:other"], log.Where(l => l.StartsWith("text")));
        Assert.EndsWith("on HP LaserJet", Assert.Single(desk.Done));
    }

    [Fact]
    public async Task A_variable_that_does_not_fit_stops_the_macro_and_tells_why()
    {
        foreach (var (step, why) in new (MacroStep, string)[]
        {
            (Word(new() { Kind = StepKind.KeyPress, Key = "KeyA" }, StepWords.Key, "{x}"), "\"wrong\" is not a key that macros can press."), (Word(new() { Kind = StepKind.KeyPress, Key = "KeyA" }, StepWords.Key, "{none}"), "The variable for the key, {none}, has no value."),
            (Word(new() { Kind = StepKind.KeyPress, Key = "KeyA" }, StepWords.Key, ""), "No variable is chosen for the key."), (Word(new() { Kind = StepKind.IfPixel }, StepWords.Color, "{x}"), "\"wrong\" is not a color. It must be like #FF0000."),
            (Word(new() { Kind = StepKind.RunMacro }, StepWords.Macro, "{x}"), "There is no macro called \"wrong\"."), (Word(new() { Kind = StepKind.FindImage }, StepWords.Image, "{x}"), "The image file wrong was not found.")
        })
        {
            var (log, failed) = await Play(new(), _ => { }, Make("x", "wrong"), step, Say("after"));
            Assert.Contains(why, Assert.Single(failed));
            Assert.Empty(log);
        }
    }

    [AvaloniaFact]
    public void Choices_have_Manual_and_Variable()
    {
        using var model = UiTests.Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        MacroStep[] mine = [Make("count", "1"), new() { Kind = StepKind.Screenshot, Variable = "screenshot_file" }, new() { Kind = StepKind.WaitInput, Variable = "pressed" }, Make("color", "#FF0000")];
        foreach (var (step, what, text, told) in new (MacroStep, string, string, string)[]
        {
            (new() { Kind = StepKind.KeyPress, Key = "KeyA", Modifiers = ["ControlLeft"] }, StepWords.Key, "{pressed}", "Press Ctrl + {pressed}"), (new() { Kind = StepKind.WaitInput, Key = "KeyA" }, StepWords.Key, "{pressed}", "Wait until you press {pressed}"),
            (new() { Kind = StepKind.FindPixel, Color = "#00FF00", Tolerance = 3 }, StepWords.Color, "{color}", "Find the color {color}"), (new() { Kind = StepKind.FindImage }, StepWords.Image, "{screenshot_file}", "the image {screenshot_file}"),
            (new() { Kind = StepKind.RunMacro }, StepWords.Macro, "{count}", "Run the macro {count}"), (new() { Kind = StepKind.PrintWindow }, StepWords.Printer, "{count}", ""),
            (new() { Kind = StepKind.ChangeProfile, Part = "" }, StepWords.Profile, "{count}", "{count}")
        })
        {
            var d = Open(model, step, mine);
            Press(d, "Variable");
            Assert.Equal(text, StepWords.Of(d.Step, what));
            Assert.Contains(told, MacroText.Describe(d.Step));
            if (step.Kind is StepKind.KeyPress or StepKind.FindPixel or StepKind.FindImage or StepKind.RunMacro) UiTests.Shot(d, $"244-variable-{step.Kind}");
            Press(d, "Manual");
            Assert.Null(d.Step.Words);
            Assert.Equal((step.Key, step.Color), (d.Step.Key, d.Step.Color));
            d.Close();
        }
    }

    [AvaloniaFact]
    public void A_profile_and_a_macro_are_found_by_name()
    {
        File.Delete(Paths.Config); // the test before may have left macros with the same ids
        using var model = UiTests.Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        string name = model.Config.Profiles[0].Name;
        Assert.True(model.IsActive(null, name.ToUpperInvariant()));
        Assert.Throws<InvalidOperationException>(() => model.IsActive(null, "no such"));
        Macro other = new() { Id = "b", Name = "Other" }, first = new() { Id = "a", Name = "First", Steps = [Word(new() { Kind = StepKind.RunMacro }, StepWords.Macro, "{x}")] };
        model.Config.Macros.AddRange([first, other]);
        Assert.Single(MacroExe.Unfit(model.Config, first));
        model.LendMacros();
        model.Variables.Set("x", "other");
        Assert.Equal("b", model.Variables.Fill(first.Steps[0]).MacroId);
    }
}
