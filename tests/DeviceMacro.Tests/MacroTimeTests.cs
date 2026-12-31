using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class MacroTimeTests
{
    static MacroStep Wait(int ms, int? least = null, int? most = null) => new() { Kind = StepKind.Wait, Ms = ms, RandomMinMs = least, RandomMs = most };
    static MacroStep Of(StepKind kind, int? count = null) => new() { Kind = kind, Count = count };
    static string Time(params MacroStep[] steps) => MacroTime.Of(new() { Steps = [.. steps] }, _ => null).ToString();

    [Fact]
    public void Time_is_written_in_hours_minutes_seconds_and_milliseconds()
    {
        Assert.Equal("0ms", Time());
        Assert.Equal("1h 2min 3sec 4ms", Time(Wait(3_723_004)));
        Assert.Equal("2min", Time(Wait(60_000), Wait(60_000)));
        Assert.Equal("1sec 500ms (Random 3sec)", Time(Wait(1000, 500, 2000)));
        Assert.Equal("30h", Time(Wait(54_000_000), Wait(54_000_000)));
    }

    [Fact]
    public void Steps_take_the_time_that_the_player_takes()
    {
        Assert.Equal("30ms", Time(new MacroStep { Kind = StepKind.KeyPress, Key = "KeyA" }));
        Assert.Equal("200ms", Time(new() { Kind = StepKind.KeyDown, Key = "KeyA", Ms = 200 }, new() { Kind = StepKind.KeyUp, Key = "KeyA" }));
        Assert.Equal("135ms", Time(new MacroStep { Kind = StepKind.Click, X = 5, Y = 5, Count = 2 }));
        Assert.Equal("70ms", Time(new MacroStep { Kind = StepKind.MousePath, Trail = "1,1,30 5,5,40" }));
        // Typing that goes on beside the next steps is waited for at the end.
        var text = new MacroStep { Kind = StepKind.Text, Text = "Hello", Ms = 100, Finish = false };
        Assert.Equal("500ms", Time(text, Wait(200)));
        Assert.Equal("800ms", Time(text, Wait(800)));
        text.Finish = null;
        Assert.Equal("700ms", Time(text, Wait(200)));
    }

    [Fact]
    public void A_wandering_mouse_stays_between_the_two_times()
    {
        var (least, most) = MouseTrail.Time((0, 0), (500, 300));
        for (int i = 0; i < 50; i++) Assert.InRange(MouseTrail.Between((0, 0), (500, 300), 60, new Random(i)).Sum(p => p.Ms), least, most);
        Assert.Equal($"{least}ms (Random {most}ms)", Time(new() { Kind = StepKind.MouseMove, X = 0, Y = 0 }, new() { Kind = StepKind.MouseMove, X = 500, Y = 300, Wander = 60 }));
    }

    [Fact]
    public void Blocks_are_counted()
    {
        var (repeat, end) = (Of(StepKind.Repeat, 3), Of(StepKind.EndRepeat));
        var (check, other, endIf) = (Of(StepKind.IfWindow), Of(StepKind.Else), Of(StepKind.EndIf));
        var (leave, stop) = (Of(StepKind.LeaveRepeat), Of(StepKind.StopMacro));
        Assert.Equal("3sec 100ms (Random 6sec 100ms)", Time(repeat, Wait(1000, 0, 1000), end, Wait(100)));
        Assert.Equal("9sec", Time(repeat, repeat, Wait(1000), end, end));
        Assert.Equal("2sec", Time(check, Wait(1000), other, Wait(2000), endIf));
        Assert.Equal("1sec", Time(repeat, Wait(1000), leave, Wait(1000), end));
        Assert.Equal("1sec", Time(Wait(1000), stop, Wait(1000)));
        Assert.Equal("1sec", Time(repeat, Wait(1000), stop, end, Wait(1000)));
        Assert.Equal("until stopped", Time(Of(StepKind.Repeat, 0), Wait(1000), end));
        Assert.Equal("at least 1sec", Time(Of(StepKind.Repeat, 0), check, leave, endIf, Wait(1000), end));
        Assert.Equal("at least 3sec", Time(Of(StepKind.Repeat, 0), repeat, check, stop, endIf, Wait(1000), end, end));
        Assert.Equal("at least 1sec", Time(Of(StepKind.WaitWindow), Wait(1000)));
        Assert.Equal("at least 1sec", Time(Of(StepKind.WaitPixel), Wait(1000)));
        Assert.Equal("at least 1sec", Time(Of(StepKind.IfPing), Wait(1000), Of(StepKind.EndIf)));
        Assert.Equal("at least 1sec", Time(Of(StepKind.IfDns), Wait(1000), Of(StepKind.EndIf)));
        MacroStep RepeatIf(int count) => new() { Kind = StepKind.Repeat, Count = count, If = check };
        Assert.Equal("4sec", Time(RepeatIf(3), Wait(1000), end, Wait(1000)));
        Assert.Equal("at least 2sec", Time(RepeatIf(0), Wait(1000), end, Wait(1000)));
        Assert.Equal("2sec", Time(RepeatIf(3), Wait(1000), stop, end, Wait(1000)));
        // Blocks without an end or a beginning.
        Assert.Equal("1sec", Time(repeat, Wait(1000)));
        Assert.Equal("1sec", Time(end, other, endIf, leave, Wait(1000)));
    }

    [Fact]
    public void Going_to_a_label_is_counted_as_far_as_it_is_known()
    {
        MacroStep Label(string name) => new() { Kind = StepKind.Label, Label = name };
        MacroStep GoTo(string name) => new() { Kind = StepKind.GoToLabel, Label = name };
        Assert.Equal("until stopped", Time(Label("a"), Wait(1000), GoTo("a")));
        Assert.Equal("at least 1sec", Time(Label("a"), Wait(1000), Of(StepKind.IfWindow), GoTo("b"), Of(StepKind.EndIf), GoTo("a"), Label("b")));
        Assert.Equal("at least 1sec", Time(Label("a"), Wait(1000), new() { Kind = StepKind.WaitWindow, TimeoutMs = 10, Label = "b" }, GoTo("a"), Label("b")));
        Assert.Equal("at least 1sec", Time(Wait(1000), GoTo("b"), Wait(1000), Label("b")));
    }

    [Fact]
    public void Macros_that_it_runs_are_counted()
    {
        MacroStep Run(string id) => new() { Kind = StepKind.RunMacro, MacroId = id };
        var all = new Dictionary<string, Macro> { ["a"] = new() { Id = "a", Steps = [Wait(1000), Wait(0, 0, 500)] }, ["self"] = new() { Id = "self", Steps = [Wait(10), Run("self")] } };
        string Time(params MacroStep[] steps) => MacroTime.Of(new() { Steps = [.. steps] }, all.GetValueOrDefault).ToString();
        Assert.Equal("2sec (Random 3sec)", Time(Run("a"), Run("a"), Run("gone")));
        Assert.StartsWith("at least ", Time(Run("self")));
    }
}
