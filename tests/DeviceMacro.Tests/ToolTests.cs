using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using static DeviceMacro.Tests.UiTests;

namespace DeviceMacro.Tests;

/// <summary>Abbreviations, the wheel menu and the auto clicker.</summary>
public class ToolTests
{
    static SeenInput Key(string key, bool down, bool ours = false) => new(SeenKind.Key, key, default, down, 0, 0, 0, false, ours, ours, 0);

    static string? Letter(string key, bool shift, bool altGr) => key switch
    {
        "Comma" => shift ? ";" : ",", "Space" => " ", _ when key.StartsWith("Key") => altGr ? null : shift ? key[3..] : key[3..].ToLowerInvariant(), _ => null
    };

    static readonly Dictionary<char, string> Keys = new() { [';'] = "Comma", [' '] = "Space" };

    /// <summary>Types, and tells which letters reached the program.</summary>
    static string Type(Func<SeenInput, bool> seen, string text)
    {
        string through = "";
        foreach (char c in text)
        {
            bool shift = c == ';' || char.IsUpper(c);
            string key = Keys.GetValueOrDefault(c) ?? $"Key{char.ToUpperInvariant(c)}";
            if (shift) seen(Key("ShiftLeft", true));
            if (!seen(Key(key, true))) through += c;
            seen(Key(key, false));
            if (shift) seen(Key("ShiftLeft", false));
        }
        return through;
    }

    [Fact]
    public void An_abbreviation_is_seen_when_it_is_complete()
    {
        List<Abbreviation> all = [new() { Short = ";os" }, new() { Short = "btw" }, new() { Short = "off", On = false }, new() { Short = "" }];
        var found = new List<string>();
        var w = new TypedWatch(() => all, Letter, (a, n) => found.Add($"{a.Short}{n}"));
        Assert.Equal("hei;o", Type(w.Seen, "hei;os"));
        Assert.Equal([";os2"], found);
        // A part of a word, other capitals, and one that is off.
        Type(w.Seen, "abtw Btw off ");
        Assert.Single(found);
        Assert.Equal("bt", Type(w.Seen, "btw"));
        Assert.Equal("btw2", found[^1]);
        // The key is still held down.
        Type(w.Seen, " bt");
        Assert.True(w.Seen(Key("KeyW", true)));
        Assert.True(w.Seen(Key("KeyW", true)));
        Assert.False(w.Seen(Key("KeyW", false)));
        Assert.Equal(3, found.Count);
        // A corrected letter counts, and an arrow or a shortcut begins anew. What macros type is not looked at.
        Type(w.Seen, " bx");
        w.Seen(Key("Backspace", true));
        Type(w.Seen, "tw");
        Assert.Equal(4, found.Count);
        Type(w.Seen, " ;o");
        w.Seen(Key("ArrowLeft", true));
        Type(w.Seen, "s ;");
        w.Seen(Key("ControlLeft", true));
        w.Seen(Key("KeyO", true));
        w.Seen(Key("ControlLeft", false));
        Type(w.Seen, "s");
        foreach (string k in new[] { "Space", "KeyB", "KeyT", "KeyW" }) w.Seen(Key(k, true, true));
        Assert.Equal(4, found.Count);
    }

    [Fact]
    public void The_wheel_knows_where_the_mouse_points()
    {
        Assert.Null(WheelPlace.At(10, 10, 50));
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7], new[] { (0, -9), (9, -9), (9, 0), (9, 9), (0, 9), (-9, 9), (-9, 0), (-9, -9) }.Select(p => WheelPlace.At(p.Item1 * 10, p.Item2 * 10, 50)!.Value));
        Assert.Equal(0, WheelPlace.At(-10, -100, 50));
    }

    [AvaloniaFact]
    public async Task Abbreviations_type_only_when_they_are_on()
    {
        File.Delete(Paths.Config);
        var (input, watcher) = (new FakeInput(), new FakeWatcher());
        using var model = Model(input, new FakeDesktop(), watcher);
        model.Config.Macros.Add(new() { Id = "m", Name = "One", Steps = [new() { Kind = StepKind.Text, Text = "from macro" }] });
        model.Config.Abbreviations.AddRange([new() { Short = "btw", Text = "by the way" }, new() { Short = "mm", MacroId = "m" }, new() { Short = "xx", MacroId = "gone" }]);
        model.Touch();
        Assert.False(model.Config.AbbreviationsOn);
        Assert.Equal(0, watcher.Count);
        model.Config.AbbreviationsOn = true;
        model.Touch();
        Assert.Equal(1, watcher.Count);
        HotKeys.ModifiersDown = () => false;
        Assert.Equal("bt", Type(watcher.Send, "btw"));
        async Task Until(string what)
        {
            for (int i = 0; i < 200 && !input.Log.Contains(what); i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(10); }
            Assert.Contains(what, input.Log);
        }
        await Until("text:by the way");
        Assert.Equal(2, input.Log.Count(l => l.StartsWith('+') && l.Contains("Backspace")));
        Type(watcher.Send, " mm");
        await Until("text:from macro");
        using (model.Recorder.StepAside())
        {
            input.Log.Clear();
            Assert.Equal(" btw", Type(watcher.Send, " btw"));
        }
        model.Config.AbbreviationsOn = false;
        model.Touch();
        Assert.Equal(0, watcher.Count);

        var w = new Window { Width = 400, Height = 300 };
        w.Show();
        var d = new AbbreviationsWindow(model);
        _ = d.Open(w);
        model.Config.Abbreviations[0].Short = ";address";
        model.Config.Abbreviations[0].Text = "Example Street 1\n00100 Helsinki";
        Press(d.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Add an abbreviation"));
        Dispatcher.UIThread.RunJobs();
        Shot(d, "m630-abbreviations");
        d.Close();
        w.Close();
    }

    [AvaloniaFact]
    public async Task The_wheel_plays_what_was_pointed_at()
    {
        File.Delete(Paths.Config);
        var (input, desk, watcher) = (new FakeInput(), new FakeDesktop { Mouse = (300, 300) }, new FakeWatcher());
        using var model = Model(input, desk, watcher);
        model.Config.Macros.AddRange([new() { Id = "a", Name = "Open the mail", Steps = [new() { Kind = StepKind.Text, Text = "up" }] }, new() { Id = "b", Name = "A macro with quite a long name in it", Steps = [new() { Kind = StepKind.Text, Text = "right" }] }]);
        model.Config.Wheel = ["a", null, "b"];
        bool held = true;
        model.OpenWheel(() => held);
        var wheel = (WheelWindow)typeof(AppModel).GetField("_wheel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(model)!;
        desk.Mouse = (400, 305);
        wheel.Look();
        Assert.Equal(2, wheel.Pointed);
        Shot(wheel, "m631-wheel");
        held = false;
        wheel.Look();
        await Wait.Until(() => input.Log.Contains("text:right"), "the macro");
        Assert.False(wheel.IsVisible);

        // Opened by a step, it waits for a click, which the program under it does not get.
        desk.Mouse = (300, 300);
        model.OpenWheel();
        desk.Mouse = (300, 200);
        wheel = (WheelWindow)typeof(AppModel).GetField("_wheel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(model)!;
        wheel.Look();
        SeenInput Click(bool down) => new(SeenKind.Button, null, MouseButton.Left, down, 300, 200, 0, false, false, false, 0);
        Assert.True(watcher.Send(Click(true)));
        Assert.True(watcher.Send(Click(false)));
        Dispatcher.UIThread.RunJobs();
        await Wait.Until(() => input.Log.Contains("text:up"), "the macro");
        Assert.Equal(0, watcher.Count);

        var w = new Window { Width = 400, Height = 300 };
        w.Show();
        var d = new WheelSettingsWindow(model);
        _ = d.Open(w);
        Dispatcher.UIThread.RunJobs();
        Shot(d, "m632-wheel-settings");
        Assert.Equal(8, d.GetVisualDescendants().OfType<ComboBox>().Count());
        d.Close();
        w.Close();
    }

    [AvaloniaFact]
    public async Task The_clicker_clicks_until_it_is_stopped()
    {
        File.Delete(Paths.Config);
        var input = new FakeInput();
        using var model = Model(input, new FakeDesktop(), new FakeWatcher());
        (model.Config.AutoClick.Ms, model.Config.AutoClick.X, model.Config.AutoClick.Y) = (5, 30, 40);
        model.OnHotKey(HotKeys.Use.AutoClick);
        Assert.False(model.Clicks); // the window is not open
        model.OpenClicker(null);
        Dispatcher.UIThread.RunJobs();
        Shot(model.Clicker!, "m633-auto-clicker");
        model.OnHotKey(HotKeys.Use.AutoClick);
        await Wait.Until(() => input.Log.ToArray().Count(l => l == "move:30,40") > 3, "clicks");
        Assert.True(model.Clicks);
        model.Clicker!.Close();
        await Wait.Until(() => !model.Clicks, "the end");
        model.Config.AutoClick.Count = 3;
        var steps = model.Config.AutoClick.ToMacro().Steps;
        Assert.Null(MacroBlocks.Problem(steps));
        Assert.Equal(3, steps[0].Count);
    }
}
