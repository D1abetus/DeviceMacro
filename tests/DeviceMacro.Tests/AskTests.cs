using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public partial class UiTests
{
    static MacroStep AskStep(string question, Action<MacroStep>? change = null)
    {
        var s = new MacroStep { Kind = StepKind.Ask, Text = question, Variable = "answer" };
        change?.Invoke(s);
        return s;
    }

    static MacroStep Typed(string text) => new() { Kind = StepKind.Text, Text = text };

    [Fact]
    public async Task The_answer_goes_to_the_variable_and_the_next_steps_use_it()
    {
        string? first = null;
        var desk = new FakeDesktop { Answers = (_, f, _) => { first = f; return Task.FromResult<string?>("Ada"); } };
        var got = await PlayCommand(desk, new() { Kind = StepKind.CreateVariable, Variable = "who", Text = "you" }, AskStep("Name of {who}?", s => s.Arguments = "not {who}"), Typed("Hi {answer}"));
        Assert.Equal("text:Hi Ada", got.Typed);
        Assert.Empty(got.Problems);
        Assert.Equal(["ask Name of you?"], desk.Done);
        Assert.Equal("not you", first);
        // An empty answer is an answer too.
        desk.Answers = (_, _, _) => Task.FromResult<string?>("");
        Assert.Equal("text:[]", (await PlayCommand(desk, AskStep("?"), Typed("[{answer}]"))).Typed);
    }

    [Fact]
    public async Task Giving_up_stops_quietly_goes_on_or_goes_to_a_label()
    {
        var desk = new FakeDesktop();
        MacroStep[] Steps(Action<MacroStep>? change = null) => [AskStep("?", change), Typed("next"), new() { Kind = StepKind.StopMacro }, new() { Kind = StepKind.Label, Label = "No answer" }, Typed("label")];
        var stopped = await PlayCommand(desk, Steps());
        Assert.Equal("", stopped.Typed);
        Assert.Empty(stopped.Problems);
        Assert.Equal("text:next", (await PlayCommand(desk, Steps(s => s.GoOn = true))).Typed);
        Assert.Equal("text:label", (await PlayCommand(desk, Steps(s => s.Label = "No answer"))).Typed);
    }

    [Fact]
    public async Task A_question_goes_away_when_its_time_runs_out()
    {
        bool gone = false;
        var desk = new FakeDesktop
        {
            Answers = async (_, _, stop) =>
            {
                try { await Task.Delay(Timeout.Infinite, stop); }
                finally { gone = true; }
                return "late";
            }
        };
        var got = await PlayCommand(desk, AskStep("?", s => s.TimeoutMs = 100), Typed("next"));
        Assert.True(gone);
        Assert.Equal("", got.Typed);
        Assert.Equal(["The question was not answered in time."], got.Problems);
        // For Yes or No it is a No.
        got = await PlayCommand(desk, new() { Kind = StepKind.IfAsk, Text = "?", TimeoutMs = 100 }, Typed("yes"), new() { Kind = StepKind.Else }, Typed("no"), new() { Kind = StepKind.EndIf });
        Assert.Equal("text:no", got.Typed);
        Assert.Empty(got.Problems);
    }

    [Theory]
    [InlineData("yes", null, "text:yes")]
    [InlineData("no", null, "text:no")]
    [InlineData("yes", true, "text:no")]
    [InlineData("no", true, "text:yes")]
    public async Task Yes_or_No_plays_one_side(string answer, bool? not, string typed)
    {
        var desk = new FakeDesktop { Answers = (_, _, _) => Task.FromResult<string?>(answer) };
        var got = await PlayCommand(desk, new() { Kind = StepKind.IfAsk, Text = "Go on?", Not = not }, Typed("yes"), new() { Kind = StepKind.Else }, Typed("no"), new() { Kind = StepKind.EndIf });
        Assert.Equal(typed, got.Typed);
        Assert.Equal(["yes or no Go on?"], desk.Done);
    }

    [Fact]
    public async Task A_repeat_can_ask_whether_to_go_on()
    {
        int asked = 0;
        var desk = new FakeDesktop { Answers = (_, _, _) => Task.FromResult<string?>(++asked == 3 ? "yes" : "no") };
        var got = await PlayCommand(desk, new() { Kind = StepKind.Repeat, Count = 0, Until = true, If = new() { Kind = StepKind.IfAsk, Text = "Enough?" } }, Typed("a"), new() { Kind = StepKind.EndRepeat });
        Assert.Equal("text:a text:a text:a", got.Typed);
    }

    [Fact]
    public async Task Nothing_is_blocked_while_a_question_waits()
    {
        var answer = new TaskCompletionSource<string?>();
        bool shown = false;
        var desk = new FakeDesktop { Answers = (_, _, stop) => { shown = true; return answer.Task.WaitAsync(stop); } };
        var watcher = new FakeWatcher();
        using var player = new MacroPlayer(new FakeInput()) { Desktop = desk, Watcher = watcher };
        player.Press("x", new Macro { Steps = [AskStep("?"), new() { Kind = StepKind.Wait, Ms = 60_000 }] }, options: new(1, 1, true, true, false, false, ["F10"]));
        await Wait.Until(() => shown, "the question");
        Assert.False(watcher.Key("KeyB", true));
        Assert.False(watcher.Key("KeyB", false));
        // The question stays when the macro is paused, and its answer counts.
        player.Pause("x", true);
        await Task.Delay(50);
        answer.SetResult("b");
        await Wait.Until(() => player.Variables.Get("answer") == "b", "the answer");
        player.Pause("x", false);
        await Wait.Until(() => watcher.Key("KeyB", true), "the keyboard to be blocked again");
        player.StopSlot("x");
        await Wait.Until(() => player.Running.Count == 0, "the end");
    }

    [AvaloniaFact]
    public void Every_question_gets_its_own_variable_and_says_what_it_does()
    {
        MacroStep New(string name) => StepCatalog.Groups.Single(g => g.Name == "User input").Choices.Single(c => c.Name == name).Make();
        var first = New("Ask for a text");
        MacroVariables.GiveNames(first, []);
        first.Text = "Your name?";
        Assert.Equal("Ask \"Your name?\" → answer", MacroText.Describe(first));
        MacroStep[] pasted = [first.Copy(), Typed("{answer}")];
        MacroVariables.Renew(pasted, [first]);
        Assert.Equal(("answer2", "{answer2}"), (pasted[0].Variable, pasted[1].Text));
        var yes = New("Ask Yes or No");
        Assert.Equal("IF the answer to (no question given) is Yes", MacroText.Describe(yes));
        (yes.Text, yes.Not) = ("Enough?", true);
        Assert.Equal("REPEAT UNTIL the answer to \"Enough?\" is No", MacroText.Describe(new MacroStep { Kind = StepKind.Repeat, Until = true, If = yes }));
        Assert.Equal("No variable is chosen on line 1.", MacroBlocks.Problem([AskStep("?", s => s.Variable = "")]));
        Assert.Contains(StepCatalog.Conditions, c => c.Name == "Ask Yes or No");
    }

    [AvaloniaFact]
    public void The_question_window_takes_an_answer()
    {
        static AskWindow Open(List<Window> seen) { Dispatcher.UIThread.RunJobs(); return (AskWindow)seen[^1]; }
        List<Window> seen = [];
        using var _ = Window.WindowOpenedEvent.AddClassHandler<AskWindow>((w, _) => seen.Add(w));
        T Done<T>(Task<T> t) { Dispatcher.UIThread.RunJobs(); Assert.True(t.IsCompleted); return t.GetAwaiter().GetResult(); }

        var text = AskWindow.Text("What is the order number?", "1000", default);
        var w = Open(seen);
        Shot(w, "250-ask-text");
        // The first answer is selected, so that writing replaces it.
        w.KeyTextInput("42");
        w.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Assert.Equal("42", Done(text));
        text = AskWindow.Text("?", "x", default);
        Open(seen).KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Assert.Null(Done(text));

        var yes = AskWindow.YesNo("Delete the old files?", default);
        w = Open(seen);
        Shot(w, "251-ask-yes-no");
        Click(w, "Yes");
        Assert.True(Done(yes));
        yes = AskWindow.YesNo("?", default);
        Click(Open(seen), "No");
        Assert.False(Done(yes));

        using var stop = new CancellationTokenSource();
        yes = AskWindow.YesNo("?", stop.Token);
        w = Open(seen);
        stop.Cancel();
        Dispatcher.UIThread.RunJobs();
        Assert.False(w.IsVisible);
        Assert.True(yes.IsCanceled);
    }

    [AvaloniaTheory]
    [InlineData("Ask for a text", "Ada", "The answer was \"Ada\".")]
    [InlineData("Ask for a text", null, "No answer was given.")]
    [InlineData("Ask Yes or No", "yes", "The answer was Yes.")]
    [InlineData("Ask Yes or No", "no", "The answer was No.")]
    public void The_question_steps_have_their_settings(string name, string? answer, string says)
    {
        var desk = new FakeDesktop { Answers = (_, _, _) => Task.FromResult(answer) };
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: desk);
        var step = StepCatalog.Groups.Single(g => g.Name == "User input").Choices.Single(c => c.Name == name).Make();
        MacroVariables.GiveNames(step, []);
        var d = new StepDialog(model, step, name, []);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        d.GetVisualDescendants().OfType<TextBox>().First().Text = "Well?";
        Click(d, "Test");
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(d.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == says);
        Assert.Equal("Well?", d.Step.Text);
        Shot(d, name == "Ask for a text" ? "252-ask-text-settings" : "253-ask-yes-no-settings");
        d.Close();
    }
}
