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

    [Fact]
    public async Task The_address_goes_to_the_variable_of_the_step_and_stays_when_none_comes()
    {
        var desk = new FakeDesktop { Names = { ["known.example"] = "192.0.2.7" } };
        MacroStep Named(string name, string? variable) { var s = DnsStep(name); s.Variable = variable; return s; }
        MacroStep Say(string text) => new() { Kind = StepKind.Text, Text = text };
        MacroStep end = new() { Kind = StepKind.EndIf };
        var got = await PlayCommand(desk, Named("known.example", ""), Say("{dns_ip}"), end, Named("known.example", "dns_ip"), Say("{DNS_IP}"), end, Named("unknown.example", "dns_ip"), end, Say("still {dns_ip}"),
            // A name can come from a variable too.
            new() { Kind = StepKind.CreateVariable, Variable = "server", Text = "known.example" }, Named("{server}", "other"), Say("{other}"), end);
        Assert.Equal("text:{dns_ip} text:192.0.2.7 text:still 192.0.2.7 text:192.0.2.7", got.Typed);
        Assert.Empty(got.Problems);
    }

    [Fact]
    public void A_DNS_check_gets_a_name_that_no_macro_has()
    {
        string? Named(MacroStep s, params MacroStep[] others) { MacroVariables.GiveNames(s, others, true); return s.Variable; }
        MacroStep Made(string variable) => new() { Kind = StepKind.SetVariable, Variable = variable };
        MacroStep New() => StepCatalog.Conditions.Single(c => c.Name == "IF DNS gives an address").Make();
        Assert.Equal("dns_ip", Named(New()));
        Assert.Equal("dns_ip2", Named(New(), Made("DNS_IP")));
        Assert.Equal("dns_ip3", Named(New(), Made("dns_ip2"), new() { Kind = StepKind.Repeat, If = new() { Kind = StepKind.IfDns, Variable = "dns_ip" } }));
        // A copy gets its own, and the steps copied with it use that.
        MacroStep first = DnsStep("a");
        first.Variable = "dns_ip";
        MacroStep[] pasted = [first.Copy(), new() { Kind = StepKind.Text, Text = "{dns_ip}" }];
        MacroVariables.Renew(pasted, [first]);
        Assert.Equal(("dns_ip2", "{dns_ip2}"), (pasted[0].Variable, pasted[1].Text));
        Assert.Equal("IF DNS gives an IP address for a → dns_ip2", MacroText.Describe(pasted[0]));
        // One that was left empty stays so.
        Assert.Equal("", Named(new() { Kind = StepKind.IfDns, Variable = "" }));
    }

    [AvaloniaFact]
    public void Two_DNS_checks_in_one_macro_get_their_own_variables()
    {
        var macro = new Macro { Id = "m", Name = "m" };
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: new FakeDesktop());
        model.Config.Macros.Add(macro);
        var w = new Window { Width = 1390, Height = 760, Content = new MacroEditor(model, macro) };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        for (int i = 0; i < 2; i++) AddStep(w, "Web and network", "IF DNS gives an address", d =>
        {
            d.Step.Target = "google.com";
            Assert.Null(d.Step.Variable);
            d.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Save the IP address to a variable").IsChecked = true;
        });
        Assert.Equal(["dns_ip", "dns_ip2"], MacroVariables.Of(macro.Steps).Order());
        Assert.Equal(2, macro.Steps.Count(s => s.Kind == StepKind.EndIf));
        w.Close();
    }

    [AvaloniaFact]
    public void The_DNS_step_has_its_settings()
    {
        var desk = new FakeDesktop { Names = { ["google.com"] = "142.250.74.46" } };
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: desk);
        var step = Choice("IF DNS gives an address").Make();
        MacroVariables.GiveNames(step, []);
        var d = new StepDialog(model, step, "IF DNS gives an address", []);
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
        Assert.Null(d.Step.Variable);
        d.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Save the IP address to a variable").IsChecked = true;
        Assert.Equal("dns_ip", d.Step.Variable);
        Assert.Equal("IF DNS gives an IP address for google.com → dns_ip", MacroText.Describe(d.Step));
        Click(d, "IF False");
        Assert.Equal("IF DNS gives no IP address for google.com → dns_ip", MacroText.Describe(d.Step));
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
