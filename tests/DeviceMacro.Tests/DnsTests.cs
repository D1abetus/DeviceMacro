using System.Net;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

#pragma warning disable CA1416 // The Windows test returns early elsewhere.

namespace DeviceMacro.Tests;

public partial class UiTests
{
    static MacroStep DnsStep(string name, bool? not = null) => new() { Kind = StepKind.IfDns, Target = name, TimeoutMs = 3000, Not = not };

    [Theory]
    [InlineData("known.example", null, "text:yes")]
    [InlineData("https://known.example/a", null, "text:yes")]
    [InlineData("unknown.example", null, "text:no")]
    [InlineData("known.example", true, "text:no")]
    [InlineData("unknown.example", true, "text:yes")]
    public async Task A_DNS_check_plays_one_side_when_an_address_comes_and_the_other_when_not(string name, bool? not, string typed)
    {
        var desk = new FakeDesktop { Names = { ["known.example"] = "192.0.2.7" } };
        var got = await PlayCommand(desk, DnsStep(name, not), new() { Kind = StepKind.Text, Text = "yes" }, new() { Kind = StepKind.Else }, new() { Kind = StepKind.Text, Text = "no" }, new() { Kind = StepKind.EndIf });
        Assert.Equal(typed, got.Typed);
        Assert.Empty(got.Problems);
        Assert.Equal([$"dns {ServerPing.HostOf(name)} 3000"], desk.Done);
    }

    [Theory]
    [InlineData("", "No name")]
    [InlineData("a b", "not the name")]
    [InlineData("192.168.1.1", "is an IP address already")]
    public async Task A_DNS_check_without_a_name_stops_the_macro(string name, string problem) =>
        Assert.Contains(problem, Assert.Single((await PlayCommand(new FakeDesktop(), DnsStep(name), new() { Kind = StepKind.EndIf })).Problems));

    [AvaloniaFact]
    public void The_DNS_step_has_its_settings()
    {
        var desk = new FakeDesktop { Names = { ["google.com"] = "142.250.74.46" } };
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: desk);
        var d = new StepDialog(model, StepCatalog.Groups.Single(g => g.Name == "Web").Choices.Single(c => c.Name == "DNS check").Make(), "DNS check", []);
        d.Show();
        void Try(string name, string says)
        {
            Dispatcher.UIThread.RunJobs();
            d.GetVisualDescendants().OfType<TextBox>().First().Text = name;
            Dispatcher.UIThread.RunJobs();
            Click(d, "Test");
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(d.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == says);
        }
        Try("gone.example", "DNS gave no IP address.");
        Try("google.com", "DNS gave 142.250.74.46.");
        Shot(d, "201-dns");
        Assert.Equal("IF DNS gives an IP address for google.com", MacroText.Describe(d.Step));
        Click(d, "IF False");
        Assert.Equal("IF DNS gives no IP address for google.com", MacroText.Describe(d.Step));
        d.Close();
    }

    /// <summary>Does nothing off Windows. The GitHub build runs it on Windows, with a real DNS server.</summary>
    [Fact]
    public async Task Windows_asks_DNS()
    {
        if (!OperatingSystem.IsWindows()) return;
        var desk = new WindowsDesktop();
        var ip = await desk.Lookup("github.com", 15_000, default);
        Assert.NotNull(ip);
        Assert.Contains(ip.AddressFamily, new[] { System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.AddressFamily.InterNetworkV6 });
        Assert.False(IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any));
        // This one is another name of github.com, which comes before the address.
        Assert.NotNull(await desk.Lookup("www.github.com", 15_000, default));
        Assert.Null(await desk.Lookup("no-such-server.invalid", 15_000, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => desk.Lookup("github.com", 15_000, new(true)));
    }
}
