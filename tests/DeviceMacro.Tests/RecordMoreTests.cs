using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using static DeviceMacro.Tests.UiTests;

namespace DeviceMacro.Tests;

/// <summary>Recording by the window and by pictures, and tidying a recording.</summary>
public class RecordMoreTests
{
    static SeenInput Click(bool down, int x, int y, long t) => new(SeenKind.Button, null, MouseButton.Left, down, x, y, 0, false, false, false, t);

    static MacroStep Down(string k) => new() { Kind = StepKind.KeyDown, Key = k };
    static MacroStep Up(string k) => new() { Kind = StepKind.KeyUp, Key = k };
    static MacroStep Wait(int ms) => new() { Kind = StepKind.Wait, Ms = ms };
    static MacroStep Move(int x) => new() { Kind = StepKind.MouseMove, X = x, Y = 1 };

    /// <summary>A button with something written on it.</summary>
    static void Button(FakeDesktop desk, int x, int y)
    {
        desk.Fill(new(x, y, 60, 24), new(40, 90, 200));
        for (int i = 0; i < 6; i++) desk.Fill(new(x + 8 + i * 7, y + 6 + i % 3, 4, 10 - i), new(255, 255, 255));
    }

    [Fact]
    public void Clicks_can_be_counted_from_the_window()
    {
        var front = new Area(100, 50, 200, 200);
        var r = new MacroRecorder(new() { RecordInWindow = true }, [], () => front);
        r.Add(Click(true, 130, 70, 0));
        // The click closes the window, and another one is in front when the button comes up.
        front = new(0, 0, 400, 300);
        r.Add(Click(false, 130, 70, 50));
        var s = Assert.Single(r.Finish());
        Assert.Equal((StepKind.Click, 30, 20, true), (s.Kind, s.X, s.Y, s.InWindow));
        r = new MacroRecorder(new() { RecordInWindow = true }, [], () => null);
        r.Add(Click(true, 130, 70, 0));
        r.Add(Click(false, 130, 70, 50));
        s = r.Finish()[0];
        Assert.Equal((130, 70, null), (s.X, s.Y, s.InWindow));
    }

    [Fact]
    public async Task A_button_is_found_where_it_has_moved()
    {
        var desk = new FakeDesktop();
        Button(desk, 20, 30);
        var r = new MacroRecorder(new() { RecordPictures = true }, [], null, a => a.Within(desk.Screens()) is var b ? (b, desk.Look(b)) : null);
        r.Add(Click(true, 50, 42, 0));
        r.Add(Click(false, 50, 42, 50));
        // Nothing to know the place by.
        r.Add(Click(true, 300, 200, 1000));
        r.Add(Click(false, 300, 200, 1050));
        var steps = r.Finish();
        Assert.Equal([StepKind.Click, StepKind.Wait, StepKind.Click], steps.Select(s => s.Kind));
        Assert.NotNull(steps[0].Image);
        Assert.Equal([42, 17], steps[0].Aim!);
        Assert.Null(steps[2].Image);

        async Task<(string, string?)> Play(MacroStep s)
        {
            var input = new FakeInput();
            string? error = null;
            using var player = new MacroPlayer(input) { Desktop = desk };
            player.Failed += (_, why) => error = why;
            player.Press("x", new() { Id = "m", Steps = [s] });
            await Tests.Wait.Until(() => player.Running.Count == 0, "the end");
            return (input.Log.Last(l => l.StartsWith("move")), error);
        }
        var click = steps[0];
        click.TimeoutMs = 300;
        Assert.Equal(("move:50,42", null), await Play(click));
        desk.Fill(new(0, 0, 400, 300), default);
        Button(desk, 220, 130);
        Assert.Equal(("move:250,142", null), await Play(click));
        // Nowhere: the old spot, or a stop.
        desk.Fill(new(0, 0, 400, 300), default);
        Assert.Equal(("move:50,42", null), await Play(click));
        click.GoOn = null;
        Assert.Contains("was not found", (await Play(click)).Item2);
    }

    [Fact]
    public void Tidying_makes_texts_and_keeps_the_rest()
    {
        static string? Letter(string k, bool shift) => k.StartsWith("Key") ? shift ? k[3..] : k[3..].ToLowerInvariant() : k == "Space" ? " " : null;
        // "Hei o", typed so fast that the keys overlap.
        List<MacroStep> typed = [Down("ShiftLeft"), Wait(50), Down("KeyH"), Wait(40), Up("KeyH"), Up("ShiftLeft"), Wait(90), Down("KeyE"), Wait(60), Down("KeyI"), Wait(10), Up("KeyE"), Wait(40), Up("KeyI"), Wait(100), Down("Space"), Wait(30), Up("Space"), Down("KeyO"), Wait(30), Up("KeyO")];
        List<MacroStep> Clean(params MacroStep[] s) => StepTidy.Clean(s, Letter, 1000, true);
        var now = Clean([.. typed, Wait(5000), Down("Enter"), Wait(60), Up("Enter")]);
        Assert.Equal([StepKind.Text, StepKind.Wait, StepKind.KeyPress], now.Select(s => s.Kind));
        Assert.Equal(("Hei o", 1000, "Enter"), (now[0].Text, now[1].Ms, now[2].Key));
        // A shortcut, a key held in a game, and typing with Caps Lock stay.
        Assert.Equal([StepKind.KeyDown, StepKind.KeyPress, StepKind.KeyUp], Clean(Down("ControlLeft"), Down("KeyC"), Up("KeyC"), Up("ControlLeft")).Select(s => s.Kind));
        Assert.Equal([StepKind.KeyDown, StepKind.Wait, StepKind.KeyUp], Clean(Down("KeyW"), Wait(900), Up("KeyW")).Select(s => s.Kind));
        Assert.DoesNotContain(Clean([Down("CapsLock"), Up("CapsLock"), .. typed]), s => s.Kind == StepKind.Text);
        // Of movements only the last one before something else matters. With a button down all do.
        Assert.Equal([2], Clean(Move(1), Wait(10), Move(2), new() { Kind = StepKind.Scroll, Y = 1 }).Where(s => s.Kind == StepKind.MouseMove).Select(s => s.X!.Value));
        Assert.Equal(2, Clean(new() { Kind = StepKind.MouseDown }, Move(1), Move(2), new() { Kind = StepKind.MouseUp }).Count(s => s.Kind == StepKind.MouseMove));
        Assert.Equal([700], StepTidy.Clean([Wait(300), Wait(400)], null, 1000, false).Select(s => s.Ms!.Value));
        var off = Wait(9000);
        off.Off = true;
        Assert.Same(off, Assert.Single(Clean(off)));
    }

    [AvaloniaFact]
    public void The_tidy_window_and_the_settings_open()
    {
        List<MacroStep> steps = [Down("KeyA"), Wait(50), Up("KeyA"), Wait(80), Down("KeyB"), Wait(50), Up("KeyB"), Wait(8000), Down("Enter"), Wait(50), Up("Enter")];
        var (w, model, editor, _) = StepToolTests.Open(new() { Id = "m", Name = "Recorded", Steps = steps });
        using var _ = model;
        try
        {
            Press(w.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Tidy up"));
            Dispatcher.UIThread.RunJobs();
            var d = w.OwnedWindows.OfType<TidyWindow>().Single();
            Shot(d, "m610-tidy");
            Press(d.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Tidy up"));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([StepKind.Text, StepKind.Wait, StepKind.KeyPress], editor.Macro.Steps.Select(s => s.Kind));
            Assert.Equal("ab", editor.Macro.Steps[0].Text);
            Shot(w, "m611-tidied");

            var settings = new RecorderSettingsWindow(model);
            settings.Show();
            settings.GetVisualDescendants().OfType<TabControl>().First().SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Shot(settings, "m612-record-settings");
            settings.GetVisualDescendants().OfType<CheckBox>().Single(c => (c.Content as string)?.StartsWith("Smart") == true).IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(model.Config.Recorder.RecordPictures);
            settings.Close();

            var desk = new FakeDesktop();
            Button(desk, 20, 30);
            var click = new StepDialog(model, new() { Kind = StepKind.Click, X = 50, Y = 42, Image = desk.Look(new(8, 25, 84, 34)).ToText(), Aim = [42, 17], TimeoutMs = 5000, GoOn = true, Tolerance = 24 }, "Click");
            click.Show();
            Dispatcher.UIThread.RunJobs();
            Shot(click, "m613-click-picture");
            click.Close();
        }
        finally { w.Close(); }
    }
}
