using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public partial class UiTests
{
    static MacroStep PingStep(string server) => new() { Kind = StepKind.IfPing, Target = server, TimeoutMs = 3000 };

    [Theory]
    [InlineData("up.example", null, "text:yes")]
    [InlineData("https://up.example/a?b=c", null, "text:yes")]
    [InlineData("down.example", null, "text:no")]
    [InlineData("up.example", true, "text:no")]
    [InlineData("down.example", true, "text:yes")]
    public async Task A_ping_plays_one_side_when_the_server_answers_and_the_other_when_not(string server, bool? not, string typed)
    {
        var desk = new FakeDesktop { Servers = { "up.example" } };
        var step = PingStep(server);
        step.Not = not;
        var got = await PlayCommand(desk, step, new() { Kind = StepKind.Text, Text = "yes" }, new() { Kind = StepKind.Else }, new() { Kind = StepKind.Text, Text = "no" }, new() { Kind = StepKind.EndIf });
        Assert.Equal(typed, got.Typed);
        Assert.Empty(got.Problems);
        Assert.Equal([$"ping {ServerPing.HostOf(server)} 3000"], desk.Done);
    }

    [Theory]
    [InlineData(" ", "No server to ping is given.")]
    [InlineData("not a server", "not a server is not the address of a server.")]
    public async Task A_ping_without_a_server_stops_the_macro(string server, string problem) =>
        Assert.Equal([problem], (await PlayCommand(new FakeDesktop(), PingStep(server), new() { Kind = StepKind.EndIf })).Problems);

    [Theory]
    [InlineData(" google.com ", "google.com")]
    [InlineData("192.168.1.1", "192.168.1.1")]
    [InlineData("::1", "::1")]
    [InlineData("http://[::1]:80/", "::1")]
    [InlineData("example.com:8080/page", "example.com")]
    [InlineData("a b", "")]
    [InlineData(null, "")]
    public void The_server_is_found_in_what_was_typed(string? typed, string host) => Assert.Equal(host, ServerPing.HostOf(typed));

    [Fact]
    public async Task This_computer_answers_a_ping_and_an_unknown_server_does_not()
    {
        var time = Stopwatch.StartNew();
        Assert.True(await ServerPing.Answers("127.0.0.1", 4000, default));
        Assert.True(await ServerPing.Answers("127.0.0.1", 4000, default));
        // The second one waited, so that a loop does not flood the server.
        Assert.True(time.ElapsedMilliseconds >= 900);
        Assert.False(await ServerPing.Answers("no-such-server.invalid", 2000, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ServerPing.Answers("127.0.0.1", 4000, new(true)));
    }

    [AvaloniaFact]
    public void The_ping_step_has_its_settings()
    {
        var desk = new FakeDesktop { Servers = { "google.com" } };
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: desk);
        var d = new StepDialog(model, StepCatalog.Groups.Single(g => g.Name == "Web").Choices.Single(c => c.Name == "Ping server").Make(), "Ping server", []);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        var box = d.GetVisualDescendants().OfType<TextBox>().First();
        bool Says(string text) => d.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text);
        box.Text = "gone.example";
        Dispatcher.UIThread.RunJobs();
        Click(d, "Test");
        Dispatcher.UIThread.RunJobs();
        Assert.True(Says("The server does not answer."));
        box.Text = "google.com";
        Dispatcher.UIThread.RunJobs();
        Click(d, "Test");
        Dispatcher.UIThread.RunJobs();
        Assert.True(Says("The server answers."));
        Shot(d, "200-ping");
        Assert.Equal("IF the server google.com answers", MacroText.Describe(d.Step));
        Click(d, "IF False");
        Assert.Equal("IF the server google.com does not answer", MacroText.Describe(d.Step));
        Assert.Equal(["ping gone.example 4000", "ping google.com 4000"], desk.Done);
        d.Close();
    }
}
