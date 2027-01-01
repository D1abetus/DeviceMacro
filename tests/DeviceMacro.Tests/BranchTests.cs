using System.Diagnostics;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>Macros whose branches play at the same time, and the steps that start and stop branches and other macros.</summary>
public class BranchTests
{
    static MacroStep Type(string text) => new() { Kind = StepKind.Text, Text = text };
    static MacroStep Wait(int ms) => new() { Kind = StepKind.Wait, Ms = ms };
    static MacroStep Branch(StepKind kind, string? name) => new() { Kind = kind, Branch = name };
    static MacroStep Label(string name) => new() { Kind = StepKind.Label, Label = name };
    static MacroStep Catch(string label, string? variable = null) => new() { Kind = StepKind.CatchFailure, Label = label, Variable = variable };
    static MacroStep Broken => new() { Kind = StepKind.Launch, Target = "gone.exe" };
    static Macro With(MacroStep[] main, params (string Name, MacroStep[] Steps)[] branches) =>
        new() { Id = "m", Name = "Both", Steps = [.. main], Branches = [.. branches.Select(b => new MacroBranch { Id = b.Name, Name = b.Name, Steps = [.. b.Steps] })] };

    /// <summary>Plays to the end and answers what came out, and what was told as a failure.</summary>
    static async Task<(List<string> Log, string? Failed)> Play(Macro m, Action<MacroPlayer, FakeInput>? prepare = null, Func<MacroPlayer, FakeInput, Task>? meanwhile = null, PlayOptions? options = null)
    {
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        string? failed = null;
        player.Failed += (_, why) => failed = why;
        prepare?.Invoke(player, input);
        player.Press("K95:G1", m, options: options);
        if (meanwhile != null) await meanwhile(player, input);
        await Until(() => !player.IsRunning("K95:G1"));
        return ([.. input.Log], failed);
    }

    static async Task Until(Func<bool> so)
    {
        for (var since = Stopwatch.StartNew(); !so(); await Task.Delay(5)) Assert.True(since.Elapsed < TimeSpan.FromSeconds(8), "It took too long.");
    }

    [Fact]
    public async Task Branches_play_at_the_same_time_and_the_macro_ends_with_the_last_one()
    {
        var (log, failed) = await Play(With([Wait(150), Type("a")], ("Branch 1", [Type("b"), Wait(400), Type("c")])));
        Assert.Null(failed);
        Assert.Equal(["text:b", "text:a", "text:c"], log);
    }

    [Fact]
    public async Task A_fork_starts_its_branch_only_when_the_macro_comes_to_it()
    {
        var m = With([Type("1"), Wait(100), Branch(StepKind.Fork, "side"), Branch(StepKind.Fork, "Side"), Branch(StepKind.WaitBranch, "Side"), Type("3")], ("Side", [Wait(100), Type("2")]));
        Assert.True(m.StartsByFork(m.Branches![0]));
        // The second fork finds it going on already.
        Assert.Equal(["text:1", "text:2", "text:3"], (await Play(m)).Log);
    }

    [Fact]
    public async Task A_branch_that_has_ended_can_be_started_again()
    {
        var m = With([new() { Kind = StepKind.Repeat, Count = 2 }, Branch(StepKind.Fork, "Side"), Branch(StepKind.WaitBranch, "Side"), new() { Kind = StepKind.EndRepeat }], ("Side", [Type("x")]));
        Assert.Equal(["text:x", "text:x"], (await Play(m)).Log);
    }

    [Fact]
    public async Task Stopping_a_branch_lets_go_of_its_keys_and_the_others_go_on()
    {
        var m = With([Wait(150), Branch(StepKind.StopBranch, "Walk"), Branch(StepKind.WaitBranch, "Walk"), Type("on")],
            ("Walk", [new() { Kind = StepKind.KeyDown, Key = "KeyW", Ms = 60_000 }, Type("never")]));
        var (log, failed) = await Play(m);
        Assert.Null(failed);
        Assert.Equal(["+KeyW", "-KeyW", "text:on"], log);
        // Without a name the branch ends itself, and another branch can stop the first list.
        Assert.Equal(["text:b"], (await Play(With([Wait(60_000), Type("a")], ("B", [Branch(StepKind.StopBranch, "main"), Type("b"), Branch(StepKind.StopBranch, null), Type("c")])))).Log);
    }

    [Fact]
    public async Task Stop_this_macro_and_a_failure_end_all_branches()
    {
        var (log, failed) = await Play(With([Wait(60_000)], ("B", [Type("b"), new() { Kind = StepKind.StopMacro }])));
        Assert.Equal((null, "text:b"), (failed, Assert.Single(log)));
        (log, failed) = await Play(With([Wait(60_000)], ("B", [Broken])));
        Assert.Equal("not found: gone.exe", failed);
        Assert.Empty(log);
        Assert.Equal("The branch \"Gone\" is not in this macro.", (await Play(With([Branch(StepKind.Fork, "Gone")], ("B", [])))).Failed);
    }

    [Fact]
    public async Task One_branch_holds_a_key_while_another_one_clicks_and_typing_is_not_mixed()
    {
        var m = With([new() { Kind = StepKind.KeyDown, Key = "KeyW", Ms = 300 }], ("Click", [Wait(100), new() { Kind = StepKind.Click, X = 5, Y = 6 }]));
        Assert.Equal(["+KeyW", "move:5,6", "+Left", "-Left", "-KeyW"], (await Play(m)).Log);

        // Each letter comes alone, so the two texts would be one mess.
        MacroStep Slow(string text) => new() { Kind = StepKind.Text, Text = text, Ms = 10, Finish = true };
        string all = string.Concat((await Play(With([Slow("aaaaaaaa")], ("B", [Slow("bbbbbbbb")])))).Log).Replace("text:", "");
        Assert.Contains(all, new[] { "aaaaaaaabbbbbbbb", "bbbbbbbbaaaaaaaa" });
    }

    [Fact]
    public async Task Pause_and_stop_are_for_all_branches()
    {
        MacroStep[] loop = [new() { Kind = StepKind.Repeat, Count = 0 }, Type("x"), Wait(20), new() { Kind = StepKind.EndRepeat }];
        var (log, _) = await Play(With([new() { Kind = StepKind.KeyDown, Key = "KeyW" }], ("A", loop), ("B", loop)), meanwhile: async (player, input) =>
        {
            await Until(() => input.Log.Count > 6);
            player.Pause("K95:G1", true);
            // The first list has ended, and still its key comes up.
            await Until(() => input.Log.Contains("-KeyW"));
            await Task.Delay(100);
            int now = input.Log.Count;
            await Task.Delay(150);
            Assert.Equal(now, input.Log.Count);
            player.Pause("K95:G1", false);
            await Until(() => input.Log.Count > now + 4);
            player.Stop("K95:G1");
        });
        Assert.Equal(2, log.Count(l => l == "+KeyW"));
        Assert.Equal(2, log.Count(l => l == "-KeyW"));
    }

    [Fact]
    public async Task A_failure_goes_to_its_label_once()
    {
        string? why = null;
        var (log, failed) = await Play(new() { Steps = [Catch("help", "why"), Broken, Type("never"), Label("help"), Type("saved"), Broken, Type("never")] }, (p, i) => p.Failed += (_, _) => why = p.Variables.Get("why"));
        Assert.Equal("text:saved", Assert.Single(log));
        Assert.Equal(("not found: gone.exe", "not found: gone.exe"), (failed, why));
        // In the branch that has it only, and for what a macro that it runs does.
        (log, failed) = await Play(With([Catch("end"), new() { Kind = StepKind.RunMacro, MacroId = "other" }, Label("end"), Type("ok")], ("B", [Wait(50), Type("b")])),
            (p, _) => p.Library = new Dictionary<string, Macro> { ["other"] = With([Wait(5000)], ("C", [Broken])) });
        Assert.Null(failed);
        Assert.Equal(["text:b", "text:ok"], log.Order());
    }

    [Fact]
    public async Task Another_macro_is_started_beside_and_stopped()
    {
        var other = new Macro { Id = "other", Name = "Other", Repeat = RepeatMode.Toggle, Steps = [Type("o"), Wait(60_000)] };
        var input = new FakeInput();
        using var player = new MacroPlayer(input) { Library = new Dictionary<string, Macro> { ["other"] = other } };
        player.Press("K95:G1", new() { Id = "m", Steps = [new() { Kind = StepKind.StartMacro, MacroId = "other" }, new() { Kind = StepKind.StartMacro, MacroId = "other" }, Type("m")] });
        await Until(() => !player.IsRunning("K95:G1") && input.Log.Count == 2);
        Assert.Equal(("other", "beside:other"), (Assert.Single(player.Running).Id, player.Running[0].Slot));
        player.Press("K95:G1", new() { Id = "m", Steps = [new() { Kind = StepKind.StopOtherMacro, MacroId = "other" }] });
        await Until(() => player.Running.Count == 0);
    }

    [Fact]
    public async Task A_line_is_written_to_the_log()
    {
        List<string> lines = [];
        await Play(new() { Steps = [new() { Kind = StepKind.CreateVariable, Variable = "n", Text = "5" }, new() { Kind = StepKind.WriteLog, Text = "Got {n}" }] }, (p, _) => p.Log = lines.Add);
        Assert.Equal(["Got 5"], lines);
    }

    [Fact]
    public async Task Debugging_goes_through_the_first_list_and_the_branches_wait_between_the_steps()
    {
        var debug = new MacroDebugger();
        await Play(With([Type("1"), Type("2")], ("B", [Type("b"), Type("c")])), options: new(1, 1, false, false, false, false, [], Debug: debug), meanwhile: async (player, input) =>
        {
            await Until(() => debug.Now.At?.Index == 0);
            await Task.Delay(50);
            Assert.Empty(input.Log);
            player.Step("K95:G1");
            await Until(() => debug.Now.At?.Index == 1);
            Assert.Contains("text:1", input.Log);
            player.Step("K95:G1");
            await Until(() => debug.Now.Ended);
            Assert.Equal(4, input.Log.Count);
        });
    }

    [Fact]
    public async Task A_branch_without_a_line_that_starts_it_does_not_play()
    {
        var m = With([Type("1"), Wait(50), Branch(StepKind.Fork, "A")], ("A", [Type("a")]), ("B", [Type("b")]));
        foreach (var b in m.Branches!) b.FromStep = true;
        Assert.Equal(["text:1", "text:a"], (await Play(m)).Log);
        // Also after the line is gone and the macro was saved, read again, copied and repeated. A branch that does not play starts no others.
        m.Steps.RemoveAt(2);
        m.Branches[0].Steps.Add(Branch(StepKind.Fork, "B"));
        m = Config.Parse(Config.Parse(new Config { Macros = [m] }.ToJson()).ToJson()).Macros[0].Copy();
        Assert.Empty(m.Reached());
        Assert.Equal(["text:1", "text:1"], (await Play(m, options: new(2, 1, false, false, false, false, []))).Log);
        m.Steps.Add(Branch(StepKind.Fork, "A"));
        Assert.Equal(["A", "B"], m.Reached().Select(b => b.Name));
        Assert.Equal(["text:1", "text:a", "text:b"], (await Play(m)).Log);
    }

    [Fact]
    public void Branches_are_saved_copied_checked_and_counted()
    {
        var m = With([Wait(1000), Branch(StepKind.Fork, "Side")], ("Side", [Wait(3000)]), ("Long", [Wait(3500)]));
        var back = Config.Parse(new Config { Macros = [m] }.ToJson()).Macros[0];
        Assert.Equal(["Side", "Long"], back.Branches!.Select(b => b.Name));
        // A branch of an older version started with the macro. Now it has a step for that at the top, which comes only once.
        Assert.Equal((5, StepKind.Fork, "Long"), (back.AllSteps.Count(), back.Steps[0].Kind, back.Steps[0].Branch));
        Assert.Equal(MacroTime.Of(m, _ => null).Least, MacroTime.Of(back, _ => null).Least);
        back.Steps.RemoveAt(0);
        back = Config.Parse(new Config { Macros = [back] }.ToJson()).Macros[0];
        Assert.Equal((4, true, false), (back.AllSteps.Count(), back.Branches![1].FromStep, back.StartsAlone(back.Branches[1])));
        var copy = m.Copy();
        copy.Branches![0].Steps[0].Ms = 1;
        Assert.Equal(3000, m.Branches![0].Steps[0].Ms);
        Assert.Equal(4000, MacroTime.Of(m, _ => null).Least);
        Assert.Equal("Branch 1", m.FreeBranchName());
        Assert.Null(MacroBlocks.Problem(m));
        m.Branches[1].Steps.Add(Branch(StepKind.WaitBranch, "Nowhere"));
        Assert.Equal("Long: Line 2 needs the branch \"Nowhere\", which is not in this macro.", MacroBlocks.Problem(m));
        m.Branches[1].Steps[1].Branch = "Long";
        Assert.Contains("waits for the end of its own branch", MacroBlocks.Problem(m));
    }

    static MacroStep Late(bool? goOn = null, string? label = null, StepKind kind = StepKind.WaitWindow) => new() { Kind = kind, Target = "nothing", Text = "?", TimeoutMs = 50, GoOn = goOn, Label = label, LateBranch = "Late" };

    [Fact]
    public async Task A_time_that_runs_out_starts_a_branch_and_the_list_goes_on_stops_or_goes_to_a_label()
    {
        (string, MacroStep[]) late = ("Late", [Wait(150), Type("late")]), other = ("Other", [Wait(400), Type("other")]);
        async Task<string> Log(MacroStep step, params MacroStep[] before)
        {
            var m = With([.. before, step, Type("next"), Wait(5), Label("There"), Type("there")], late, other);
            Assert.Null(MacroBlocks.Problem(m));
            Assert.Equal((true, false), (m.StartsByFork(m.Branches![0]), m.StartsByFork(m.Branches[1])));
            var (log, failed) = await Play(m, (p, _) => p.Desktop = new FakeDesktop());
            Assert.Null(failed);
            return string.Join(' ', log.Select(l => l[5..]));
        }
        Assert.Equal("next there late other", await Log(Late(goOn: true)));
        Assert.Equal("there late other", await Log(Late(label: "There")));
        // Only the list of the step ends, and that is not a failure.
        Assert.Equal("late other", await Log(Late()));
        Assert.Equal("late other", await Log(Late(), Catch("There")));
        // In time nothing is started.
        Assert.Equal("next there other", await Log(new() { Kind = StepKind.WaitWindow, Target = "nothing", Not = true, TimeoutMs = 50, LateBranch = "Late" }));
    }

    [Fact]
    public async Task A_question_without_an_answer_starts_a_branch()
    {
        async Task<string> Log(MacroStep step)
        {
            var (log, failed) = await Play(With([step, Type("yes"), new() { Kind = StepKind.Else }, Type("no"), new() { Kind = StepKind.EndIf }, Label("There"), Type("there")], ("Late", [Wait(100), Type("late")])),
                (p, _) => p.Desktop = new FakeDesktop { Answers = async (_, _, over) => { await Task.Delay(-1, over); return null; } });
            Assert.Null(failed);
            return string.Join(' ', log.Select(l => l[5..]));
        }
        Assert.Equal("no there late", await Log(Late(kind: StepKind.IfAsk)));
        Assert.Equal("late", await Log(Late(goOn: false, kind: StepKind.IfAsk)));
        Assert.Equal("there late", await Log(Late(label: "There", kind: StepKind.IfAsk)));
    }

    [Fact]
    public void A_branch_for_a_time_that_ran_out_is_checked_and_told()
    {
        var m = With([new() { Kind = StepKind.Repeat, If = Late(kind: StepKind.IfAsk) }, new() { Kind = StepKind.EndRepeat }], ("Late", []));
        Assert.True(m.StartsByFork(m.Branches![0]));
        Assert.Null(MacroBlocks.Problem(m));
        m.Branches[0].Name = "Else";
        Assert.Equal("Main: Line 1 needs the branch \"Late\", which is not in this macro.", MacroBlocks.Problem(m));
        Assert.Contains("then starts \"Late\" and goes on", DeviceMacro.App.MacroText.Details(Late(goOn: true)));
        Assert.Contains("then starts \"Late\" and stops this branch", DeviceMacro.App.MacroText.Details(Late()));
        Assert.Contains("then starts \"Late\" and No", DeviceMacro.App.MacroText.Details(Late(kind: StepKind.IfAsk)));
    }
}
