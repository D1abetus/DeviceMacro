using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public partial class UiTests
{
    static MacroStep Change(WindowChange change, string program = "chrome", Turn? turn = null, int? count = null) => new() { Kind = StepKind.ChangeWindow, Change = change, Target = program, Turn = turn, Count = count };

    [Fact]
    public async Task Macros_change_windows()
    {
        var desk = new FakeDesktop();
        using var player = new MacroPlayer(new FakeInput()) { Desktop = desk };
        var (ended, problems) = (new TaskCompletionSource(), new List<string>());
        player.Ended += _ => ended.TrySetResult();
        player.Failed += (_, e) => problems.Add(e);
        var counted = Change(WindowChange.SeeThrough, turn: Turn.On, count: 30);
        // All of it see-through would lose the window.
        counted.Numbers = new() { [StepNumbers.Count] = "50 * 2" };
        player.Press("x", new Macro { Steps = [Change(WindowChange.Minimize), Change(WindowChange.Maximize), Change(WindowChange.Restore, ""), Change(WindowChange.OnTop), Change(WindowChange.OnTop, turn: Turn.Off),
            Change(WindowChange.SeeThrough, count: 45), counted] });
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(problems);
        Assert.Equal(["Minimize chrome", "Maximize chrome", "Restore ", "OnTop chrome Toggle", "OnTop chrome Off", "SeeThrough chrome Toggle 45", "SeeThrough chrome On 90"], desk.Done);
    }

    [Fact]
    public void Window_steps_have_words()
    {
        Assert.Equal("Minimize the window chrome", MacroText.Describe(Change(WindowChange.Minimize)));
        Assert.Equal("Restore the window in front", MacroText.Describe(Change(WindowChange.Restore, "")));
        Assert.Equal("Keep the window chrome always on top", MacroText.Describe(Change(WindowChange.OnTop, turn: Turn.On)));
        Assert.Equal("Make the window chrome 40% see-through or solid again", MacroText.Describe(Change(WindowChange.SeeThrough, count: 40)));
        var titled = Change(WindowChange.OnTop);
        titled.Title = "mail";
        Assert.Equal("title contains \"mail\"", MacroText.Details(titled));
    }

    [AvaloniaFact]
    public void Window_steps_are_set_and_tried()
    {
        var desk = new FakeDesktop();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: desk);
        StepDialog Open(string name, string shot)
        {
            var d = new StepDialog(model, StepCatalog.Groups.Single(g => g.Name == "Windows").Choices.Single(c => c.Name == name).Make(), name);
            d.Show();
            Dispatcher.UIThread.RunJobs();
            d.GetVisualDescendants().OfType<TextBox>().First(t => t.Watermark == "Such as chrome").Text = "chrome";
            Shot(d, shot);
            return d;
        }
        var d = Open("Minimize or maximize a window", "240-minimize-window");
        Click(d, "Maximize");
        Click(d, "Test");
        d.Close();
        d = Open("Keep a window always on top", "241-window-on-top");
        Click(d, "Test");
        d.Close();
        d = Open("Make a window see-through", "242-window-see-through");
        Click(d, "See-through");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((Turn.On, 30), (d.Step.Turn, d.Step.Count));
        Click(d, "Test");
        Click(d, "Solid again");
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(d.GetVisualDescendants().OfType<NumberBox>());
        d.Close();
        Assert.Equal(["Maximize chrome", "OnTop chrome Toggle", "SeeThrough chrome On 30"], desk.Done);
    }
}
