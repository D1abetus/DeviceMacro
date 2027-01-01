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
using static DeviceMacro.Tests.UiTests;

namespace DeviceMacro.Tests;

/// <summary>The look of the macro editor: cards for steps, menus with names, the plus between the lines and what shows playing.</summary>
public class EditorLookTests
{
    internal static List<MacroStep> Ore() =>
    [
        new() { Kind = StepKind.Launch, Target = "game.exe" }, new() { Kind = StepKind.Repeat, Count = 5 }, new() { Kind = StepKind.IfText, Texts = ["ore"] },
        new() { Kind = StepKind.Click, X = 812, Y = 440 }, new() { Kind = StepKind.Wait, Ms = 1500 }, new() { Kind = StepKind.Else }, new() { Kind = StepKind.KeyDown, Key = "KeyW", Ms = 5000 },
        new() { Kind = StepKind.EndIf }, new() { Kind = StepKind.EndRepeat }, new() { Kind = StepKind.Sound, Target = "C:\\Sounds\\Horn.wav" }
    ];

    static (Window Window, AppModel Model, MacroEditor Editor) Open(Macro macro, double width = 1390, double height = 800)
    {
        File.Delete(Paths.Config);
        var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        model.Config.Macros.Add(macro);
        var editor = new MacroEditor(model, macro);
        var w = new Window { Width = width, Height = height, Content = editor };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        return (w, model, editor);
    }

    static Button Named(Window w, string name) => w.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == name);
    static StepRow[] Rows(Window w) => [.. w.GetVisualDescendants().OfType<StepRow>().Where(r => r.IsEffectivelyVisible).OrderBy(r => r.TranslatePoint(default, w)!.Value.Y)];

    [AvaloniaFact]
    public void Values_are_parts_of_their_own()
    {
        static string Of(MacroStep s) => string.Concat(MacroText.Parts(s).Select(p => p.Value ? $"[{p.Text}]" : p.Text));
        Assert.Equal("Wait [1 s 500 ms]", Of(new() { Kind = StepKind.Wait, Ms = 1500 }));
        Assert.Equal("Hold [W] for [5 s]", Of(new() { Kind = StepKind.KeyDown, Key = "KeyW", Ms = 5000 }));
        Assert.Equal("REPEAT [5 times]", Of(new() { Kind = StepKind.Repeat, Count = 5 }));
        Assert.Equal("Type [hi \"you\"]", Of(new() { Kind = StepKind.Text, Text = "hi \"you\"" }));
        Assert.Equal("Ask [Who?] → [answer]", Of(new() { Kind = StepKind.Ask, Text = "Who?", Variable = "answer" }));
        Assert.Equal("Click the left mouse button at [8, 9]", Of(new() { Kind = StepKind.Click, X = 8, Y = 9 }));
        // Nothing is lost on the way, whatever the step is.
        static string Bare(string s) => s.Replace("\"", "").Replace("(", "").Replace(")", "");
        foreach (var c in StepCatalog.Groups.SelectMany(g => g.Choices))
        {
            var s = c.Make();
            Assert.Equal(Bare(MacroText.Describe(s)), Bare(string.Concat(MacroText.Parts(s).Select(p => p.Text))));
        }
    }

    [AvaloniaFact]
    public void The_menus_have_names_that_can_be_taken_away()
    {
        var (w, model, _) = Open(new() { Id = "m", Name = "Collect ore", Steps = Ore() });
        using var _ = model;
        try
        {
            bool Says(string text) => w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == text);
            Assert.True(Says("User input and messages") && Says("Search steps"));
            Shot(w, "500-editor");
            Press(Named(w, "Show only the pictures"));
            Dispatcher.UIThread.RunJobs();
            Assert.True(model.Config.Recorder.SmallMenus);
            Assert.False(Says("User input and messages") || Says("Search steps"));
            // They still open.
            Named(w, "Search steps"); Named(w, "Mouse");
            Shot(w, "501-editor-small-menus");
            Press(Named(w, "Show the names of the menus"));
            Dispatcher.UIThread.RunJobs();
            Assert.True(Says("User input and messages"));
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void The_lines_get_smaller_when_the_macro_is_long()
    {
        var macro = new Macro { Id = "m", Name = "Long", Steps = Ore() };
        var (w, model, editor) = Open(macro);
        using var _ = model;
        try
        {
            double Height() => Rows(w)[0].Bounds.Height;
            Assert.Equal(RowLook.Large.Whole, Height());
            editor.AddRecorded([.. Enumerable.Range(0, 7).Select(i => new MacroStep { Kind = StepKind.Wait, Ms = i + 1 })]);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(RowLook.Medium.Whole, Height());
            Shot(w, "502-editor-medium");
            // All of them are in sight, from the top on, and those that were added are selected.
            Assert.Equal(17, Rows(w).Length);
            Assert.InRange(Rows(w)[0].TranslatePoint(default, w.GetVisualDescendants().OfType<StepsPane>().Single())!.Value.Y, 0, 12);
            Assert.Equal([.. Enumerable.Repeat(false, 10), .. Enumerable.Repeat(true, 7)], Rows(w).Select(r => r.IsLit));
            editor.AddRecorded([.. Enumerable.Range(0, 7).SelectMany(_ => Ore())]);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(RowLook.Small.Whole, Height());
            w.GetVisualDescendants().OfType<StepsPane>().Single().Select([85]);
            Dispatcher.UIThread.RunJobs();
            Shot(w, "503-editor-small");
            model.Config.Recorder.Rows = RowSize.Large;
            model.Touch();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(RowLook.Large.Whole, Height());
            model.Config.Recorder.Rows = RowSize.Auto;
            macro.Steps = Ore();
            model.Touch();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(RowLook.Large.Whole, Height());
            w.Height = 560;
            Dispatcher.UIThread.RunJobs();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(RowLook.Medium.Whole, Height());
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void A_selected_step_has_its_buttons_and_the_plus_adds_between()
    {
        var macro = new Macro { Id = "m", Name = "Collect ore", Steps = Ore() };
        var (w, model, _) = Open(macro);
        using var _ = model;
        try
        {
            Point Middle(int row, double y = 0.5) => Rows(w)[row].TranslatePoint(new(300, Rows(w)[row].Bounds.Height * y), w)!.Value;
            void Click(Point at)
            {
                w.MouseMove(at);
                w.MouseDown(at, Avalonia.Input.MouseButton.Left);
                w.MouseUp(at, Avalonia.Input.MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }
            Click(Middle(4));
            Shot(w, "504-editor-selected");
            var plusAt = Named(w, "Add a step here").TranslatePoint(new(0, 11), w)!.Value.Y;
            Assert.InRange(plusAt - Rows(w)[5].TranslatePoint(default, w)!.Value.Y, -1, 1);
            Press(Named(w, "Copy step 5"));
            Press(Named(w, "Delete step 5"));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(9, macro.Steps.Count);
            Assert.DoesNotContain(macro.Steps, s => s.Kind == StepKind.Wait);

            // Between the first and the second one.
            w.MouseMove(Middle(1, 0.02));
            Dispatcher.UIThread.RunJobs();
            var plus = Named(w, "Add a step here");
            Assert.InRange(plus.TranslatePoint(new(0, 11), w)!.Value.Y - Rows(w)[1].TranslatePoint(default, w)!.Value.Y, -1, 1);
            Click(plus.TranslatePoint(new(11, 11), w)!.Value);
            var menu = w.GetVisualDescendants().OfType<MenuItem>().Concat(TopLevel.GetTopLevel(w)!.GetVisualDescendants().OfType<MenuItem>()).FirstOrDefault(i => i.Header as string == "Repeat");
            Shot(w, "505-editor-plus");
            Assert.NotNull(menu);
            var step = menu!.Items.OfType<MenuItem>().First(i => i.Header is string s && s.StartsWith("Stop repeating"));
            step.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([StepKind.Launch, StepKind.LeaveRepeat, StepKind.Repeat], macro.Steps.Take(3).Select(s => s.Kind));
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task The_step_that_is_played_glows()
    {
        var macro = new Macro { Id = "m", Name = "Rounds", Steps =
            [new() { Kind = StepKind.Repeat, Count = 5 }, new() { Kind = StepKind.Wait, Ms = 120 }, new() { Kind = StepKind.EndRepeat }, new() { Kind = StepKind.Wait, Ms = 60_000 }, .. Ore()] };
        var (w, model, editor) = Open(macro);
        using var _ = model;
        try
        {
            string[] Seen() { Dispatcher.UIThread.RunJobs(); return [.. w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text?.StartsWith("Playing") == true).Select(t => t.Text!)]; }
            editor.Play(true);
            await Wait.Until(() => Seen().Any(t => t.StartsWith("Playing step 2 · REPEAT round ") && t.EndsWith(" of 5")), "a round");
            Shot(w, "509-editor-round");
            await Wait.Until(() => Seen() is var s && s.Contains("Playing step 4") && s.Contains("Playing"), "the last step");
            Shot(w, "506-editor-playing");
            model.Recorder.StopPlaying("m");
            await Wait.Until(() => Seen().Length == 0, "the end");

            // One step alone is the one that glows, and it is played once whatever the settings say.
            model.Config.Recorder.Repeat = 0;
            macro.Steps[1].Ms = 400;
            w.GetVisualDescendants().OfType<StepsPane>().Single().Select([1]);
            Dispatcher.UIThread.RunJobs();
            Press(Named(w, "Play step 2"));
            await Wait.Until(() => Seen().Contains("Playing step 2"), "one step");
            await Wait.Until(() => Seen().Length == 0, "its end");
            Assert.False(model.Recorder.Runs("m"));
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void Every_theme_and_narrow_lists_show_the_steps()
    {
        var macro = new Macro { Id = "m", Name = "Collect ore", Steps = Ore(), Branches = [new() { Id = "b", Name = "Watch", Steps = Ore() }, new() { Id = "c", Name = "Sounds", Steps = [new() { Kind = StepKind.Comment, Text = "Plays beside the others" }] }] };
        var (w, model, _) = Open(macro);
        using var _ = model;
        try
        {
            w.GetVisualDescendants().OfType<StepsPane>().First().Select([4]);
            foreach (var t in Themes.All)
            {
                Themes.Use(t);
                Dispatcher.UIThread.RunJobs();
                Shot(w, $"507-editor-{t.Id}");
            }
            Assert.Equal(21, Rows(w).Length);
            w.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().Single(b => AutomationProperties.GetName(b) == "Block mode").IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Shot(w, "510-editor-blocks");
            Press(Named(w, "List"));
            Dispatcher.UIThread.RunJobs();
            Assert.False(model.Config.Recorder.Blocks);
            w.Width = 900;
            Dispatcher.UIThread.RunJobs();
            Shot(w, "508-editor-narrow-window");
        }
        finally { Themes.Use(Themes.All[0]); w.Close(); }
    }
}
