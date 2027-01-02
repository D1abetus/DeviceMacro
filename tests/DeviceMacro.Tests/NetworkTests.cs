using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public partial class UiTests
{
    static MacroStep Say(string text) => new() { Kind = StepKind.Text, Text = text };
    static MacroStep FromMenu(string menu, string name) => Choice(name).Make();

    [Fact]
    public async Task Macros_turn_Wifi_and_Bluetooth_on_and_off()
    {
        var desk = new FakeDesktop();
        var got = await PlayCommand(desk, new() { Kind = StepKind.Wifi, Turn = Turn.Off }, new() { Kind = StepKind.Bluetooth, Turn = Turn.On }, new() { Kind = StepKind.Bluetooth });
        Assert.Equal(["Wifi Off", "Bluetooth On", "Bluetooth Toggle"], desk.Net.Done);
        Assert.Empty(got.Problems);
    }

    [Theory]
    [InlineData(StepKind.IfWifi, "", null, "text:yes")]
    [InlineData(StepKind.IfWifi, "Home", null, "text:yes")]
    [InlineData(StepKind.IfBluetooth, "Other", null, "text:no")]
    [InlineData(StepKind.IfBluetooth, "Other", true, "text:yes")]
    public async Task An_IF_tells_whether_a_network_or_device_is_connected(StepKind kind, string name, bool? not, string typed)
    {
        var desk = new FakeDesktop { Net = { Connected = { "Home" } } };
        var got = await PlayCommand(desk, new() { Kind = kind, Target = name, Not = not }, Say("yes"), new() { Kind = StepKind.Else }, Say("no"), new() { Kind = StepKind.EndIf });
        Assert.Equal((typed, 0), (got.Typed, got.Problems.Count));
    }

    [Fact]
    public async Task Connecting_is_tried_again_until_it_works_or_the_time_runs_out()
    {
        MacroStep To(string name, int ms, bool? on = null) => new() { Kind = StepKind.ConnectWifi, Target = name, TimeoutMs = ms, GoOn = on };
        var desk = new FakeDesktop { Net = { Saved = { "Home" }, Fails = 1 } };
        var got = await PlayCommand(desk, To(" Home ", 4000), Say("in"));
        Assert.Equal(("text:in", 0, 2), (got.Typed, got.Problems.Count, desk.Net.Done.Count));

        desk.Net.Fails = 100;
        Assert.Equal(["Home is far away."], (await PlayCommand(desk, To("Home", 200), Say("in"))).Problems);
        Assert.Equal("text:on", (await PlayCommand(desk, To("Home", 200, true), Say("on"))).Typed);
        // Waiting would not help these.
        Assert.Equal(["Gone is not known."], (await PlayCommand(desk, To("Gone", 0))).Problems);
        Assert.Equal(["No Wi-Fi network is chosen."], (await PlayCommand(desk, To(" ", 0))).Problems);
        Assert.Equal(["No Bluetooth device is chosen."], (await PlayCommand(desk, new MacroStep { Kind = StepKind.ConnectBluetooth })).Problems);
    }

    [Theory]
    [InlineData(50, null, null, "text:yes")]
    [InlineData(61, null, null, "text:no")]
    [InlineData(null, 60, null, "text:yes")]
    [InlineData(null, 59, null, "text:no")]
    [InlineData(70, 50, null, "text:yes")]
    [InlineData(50, 70, true, "text:no")]
    public async Task An_IF_compares_the_strength_of_Wifi(int? least, int? most, bool? not, string typed)
    {
        var desk = new FakeDesktop();
        desk.Net.Signals.Enqueue(60);
        desk.Net.WifiSignal();
        var got = await PlayCommand(desk, new() { Kind = StepKind.IfSignal, Least = least, Most = most, Not = not }, Say("yes"), new() { Kind = StepKind.Else }, Say("no"), new() { Kind = StepKind.EndIf });
        Assert.Equal((typed, 0), (got.Typed, got.Problems.Count));
    }

    [Fact]
    public async Task The_strength_of_Wifi_is_waited_for_and_saved()
    {
        MacroStep Wait(int ms, bool? not = null) => new() { Kind = StepKind.WaitSignal, Least = 50, TimeoutMs = ms, Variable = "s", Not = not };
        var desk = new FakeDesktop();
        foreach (int s in new[] { 30, 80 }) desk.Net.Signals.Enqueue(s);
        var got = await PlayCommand(desk, Wait(4000), Say("{s}"), new() { Kind = StepKind.ReadSignal, Variable = "r" }, Say("{r}"));
        Assert.Equal(("text:80 text:80", 0), (got.Typed, got.Problems.Count));
        Assert.Single((await PlayCommand(desk, Wait(150, true))).Problems);
        Assert.Equal([0, 0, 60, 100, 100], new[] { -120, -100, -70, -50, -30 }.Select(NetworkSteps.Percent));
        MacroStep first = FromMenu("Wi-Fi and Bluetooth", "Wi-Fi signal strength"), second = FromMenu("Wi-Fi and Bluetooth", "IF Wi-Fi signal strength");
        MacroVariables.GiveNames(first, []);
        MacroVariables.GiveNames(second, [first]);
        Assert.Null(second.Variable);
        MacroVariables.GiveNames(second, [first], true);
        Assert.Equal(("Read the signal strength of Wi-Fi → wifi_signal", "wifi_signal2"), (MacroText.Describe(first), second.Variable));
        Assert.Contains("No variable is chosen", MacroBlocks.Problem([new() { Kind = StepKind.ReadSignal }]));
    }

    static readonly Nearby[] Around = [new("Cafe", false, "00-00-00-00-00-01", 90, WifiSecurity.Open), new("Home", true, "00-00-00-00-00-02", 60, WifiSecurity.Wpa2)];

    [Fact]
    public async Task The_networks_and_devices_near_are_saved_as_a_list()
    {
        var desk = new FakeDesktop();
        desk.Net.Near.AddRange(Around);
        var got = await PlayCommand(desk, new() { Kind = StepKind.ScanWifi, Variable = "w", LastScan = true }, new() { Kind = StepKind.Repeat, Each = true, Variable = "line", Text = "{w}" }, Say("<{line}>"), new() { Kind = StepKind.EndRepeat },
            new() { Kind = StepKind.ScanBluetooth, Variable = "b", KnownOnly = true }, Say("{b}"));
        Assert.Equal(("text:<Cafe> text:<Home> text:Home", 0), (got.Typed, got.Problems.Count));
        Assert.Equal(["scan Wifi last", "scan Bluetooth"], desk.Net.Done);
        Assert.Equal("Home\t60%\tWPA2\tsaved\t00-00-00-00-00-02", NetworkSteps.List(new() { Kind = StepKind.ScanWifi, Details = true, Security = WifiSecurity.Wpa2 }, Around));
        Assert.Equal("Home\tpaired\t00-00-00-00-00-02", NetworkSteps.List(new() { Kind = StepKind.ScanBluetooth, Details = true, KnownOnly = true }, Around));
        Assert.Contains("No variable is chosen", MacroBlocks.Problem([new() { Kind = StepKind.ScanBluetooth }]));
    }

    [Theory]
    [InlineData(StepKind.IfNearWifi, "Cafe", null, "text:yes90")]
    [InlineData(StepKind.IfNearWifi, "", null, "text:yes60")]
    [InlineData(StepKind.IfNearWifi, "Other", null, "text:no0")]
    [InlineData(StepKind.IfNearWifi, "Other", true, "text:yes0")]
    [InlineData(StepKind.IfNearBluetooth, "Home", null, "text:yes")]
    [InlineData(StepKind.IfNearBluetooth, "Other", null, "text:no")]
    public async Task An_IF_tests_whether_a_network_or_device_is_near(StepKind kind, string name, bool? not, string typed)
    {
        var desk = new FakeDesktop();
        desk.Net.Near.AddRange(Around);
        string signal = kind == StepKind.IfNearWifi ? "{s}" : "";
        var got = await PlayCommand(desk, new() { Kind = kind, Target = name, Not = not, Variable = "s" }, Say("yes" + signal), new() { Kind = StepKind.Else }, Say("no" + signal), new() { Kind = StepKind.EndIf });
        Assert.Equal((typed, 0), (got.Typed, got.Problems.Count));
    }

    [Fact]
    public void Each_network_is_once_in_the_list_and_the_strongest_is_first()
    {
        Nearby[] found = [new("Home", false, "", 70, WifiSecurity.Wpa2), new("", false, "x", 99), new("Cafe", false, "y", 80), new("Home", true, "z", 60, WifiSecurity.Wpa2)];
        Assert.Equal([new("Cafe", false, "y", 80), new("Home", true, "z", 70, WifiSecurity.Wpa2)], WindowsNetwork.OneOfEach(found));
        Assert.Equal([WifiSecurity.Open, WifiSecurity.Wep, WifiSecurity.Wpa2, WifiSecurity.Wpa3], new[] { WindowsNetwork.SecurityOf(1, false), WindowsNetwork.SecurityOf(1, true), WindowsNetwork.SecurityOf(7, true), WindowsNetwork.SecurityOf(9, true) }.Select(x => x!.Value));
    }

    [Fact]
    public async Task A_macro_wakes_a_computer_by_its_MAC_address()
    {
        var desk = new FakeDesktop();
        var got = await PlayCommand(desk, new MacroStep { Kind = StepKind.WakeComputer, Target = "00:1a:2b:3c:4d:5e" }, new() { Kind = StepKind.WakeComputer, Target = "PC" });
        Assert.Equal(["wake 001A2B3C4D5E"], desk.Net.Done);
        Assert.Contains("PC is not a MAC address", Assert.Single(got.Problems));
    }

    [Theory]
    [InlineData("00-1A-2B-3C-4D-5E", "00-1A-2B-3C-4D-5E")]
    [InlineData(" 001a.2b3c.4d5e ", "00-1A-2B-3C-4D-5E")]
    [InlineData("00-1A-2B-3C-4D", null)]
    [InlineData("00-1A-2B-3C-4D-5G", null)]
    [InlineData(null, null)]
    public void A_MAC_address_is_read_in_every_usual_form(string? typed, string? mac) => Assert.Equal(mac, WakeOnLan.Read(typed) is { } m ? WakeOnLan.Text(m) : null);

    [Fact]
    public async Task The_waking_message_is_sent_to_the_own_network()
    {
        var mac = WakeOnLan.Read("00-1A-2B-3C-4D-5E")!;
        byte[] packet = WakeOnLan.Packet(mac);
        Assert.Equal(102, packet.Length);
        Assert.True(packet.Take(6).All(b => b == 0xFF) && packet.Skip(6).Chunk(6).All(c => c.SequenceEqual(mac.GetAddressBytes())));
        Assert.Equal("192.168.7.255", WakeOnLan.Everyone(IPAddress.Parse("192.168.4.20"), IPAddress.Parse("255.255.252.0")).ToString());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WakeOnLan.Send(mac, new(true)));
        await WakeOnLan.Send(mac, default);
    }

    [AvaloniaFact]
    public void The_Wifi_and_Bluetooth_steps_have_their_settings()
    {
        var desk = new FakeDesktop { Net = { Saved = { "Home" }, Connected = { "Home" }, Macs = { ["OFFICE-PC"] = "001A2B3C4D5E" } } };
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: desk);
        StepDialog Open(string menu, string name)
        {
            var d = new StepDialog(model, FromMenu(menu, name), name, []);
            d.Show();
            Dispatcher.UIThread.RunJobs();
            return d;
        }
        void Try(StepDialog d, string button, string says)
        {
            Click(d, button);
            // The signal is asked on another thread, so the answer can come a moment later.
            SpinWait.SpinUntil(() => { Dispatcher.UIThread.RunJobs(); return d.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == says); }, 5000);
            Assert.Contains(says, d.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        }
        void Write(StepDialog d, string text) { d.GetVisualDescendants().OfType<TextBox>().First().Text = text; Dispatcher.UIThread.RunJobs(); }

        const string menu = "Wi-Fi and Bluetooth";
        var d = Open(menu, "Wi-Fi on or off");
        Assert.Equal("Turn Wi-Fi on or off", MacroText.Describe(d.Step));
        Shot(d, "270-wifi");
        d.Close();

        d = Open(menu, "IF Bluetooth is connected");
        Assert.Equal("IF a Bluetooth device is connected", MacroText.Describe(d.Step));
        Write(d, "Other");
        Try(d, "Test", "No, it is not connected now.");
        Assert.Equal("IF the Bluetooth device Other is connected", MacroText.Describe(d.Step));
        d.Close();

        d = Open(menu, "Connect to Wi-Fi");
        Try(d, "Test", "No Wi-Fi network is chosen.");
        Write(d, "Home");
        Try(d, "Test", "It is connected.");
        Assert.Equal(("Connect to the Wi-Fi network Home", 30_000), (MacroText.Describe(d.Step), d.Step.TimeoutMs));
        Shot(d, "271-connect-wifi");
        d.Close();

        d = Open(menu, "Wait for Wi-Fi signal strength");
        Assert.Equal("Wait until the signal of Wi-Fi is at least 50%", MacroText.Describe(d.Step));
        Try(d, "Test", "The signal is 0% now.");
        Shot(d, "274-wait-signal");
        d.Close();

        var between = new StepDialog(model, new() { Kind = StepKind.IfSignal, Least = 20, Most = 60 }, "IF Wi-Fi signal strength", []);
        between.Show();
        Assert.Equal("IF the signal of Wi-Fi is 20 to 60%", MacroText.Describe(between.Step));
        Shot(between, "275-if-signal");
        between.Close();

        desk.Net.Near.AddRange(Around);
        d = Open(menu, "Scan for Wi-Fi networks");
        Assert.Equal("Scan for Wi-Fi networks", MacroText.Describe(d.Step));
        d.Step.Details = true;
        Try(d, "Test", "Cafe\t90%\tOpen\tnot saved\t00-00-00-00-00-01\nHome\t60%\tWPA2\tsaved\t00-00-00-00-00-02");
        Shot(d, "276-scan-wifi");
        d.Close();

        d = Open(menu, "IF Wi-Fi network is found");
        Assert.Equal("IF a saved Wi-Fi network is found", MacroText.Describe(d.Step));
        Write(d, "Cafe");
        Assert.Equal("IF the Wi-Fi network Cafe is found", MacroText.Describe(d.Step));
        Shot(d, "277-if-wifi-found");
        d.Close();

        d = Open(menu, "Scan for Bluetooth devices");
        Shot(d, "278-scan-bluetooth");
        d.Close();

        d = Open(menu, "IF Bluetooth device is found");
        Write(d, "Home");
        Shot(d, "279-if-bluetooth-found");
        d.Close();

        d = Open(menu, "Connect a Bluetooth device");
        Shot(d, "272-connect-bluetooth");
        d.Close();

        d = Open("Computer", "Wake another computer");
        Write(d, "OFFICE-PC");
        Try(d, "Find the MAC address", "Found.");
        Assert.Equal(("00-1A-2B-3C-4D-5E", "Wake the computer OFFICE-PC"), (d.Step.Target, MacroText.Describe(d.Step)));
        Try(d, "Wake it now", "The message was sent.");
        Shot(d, "273-wake");
        d.Close();
    }

    /// <summary>Does nothing off Windows. The GitHub build runs it on Windows, which has no Wi-Fi or Bluetooth, so it tells only that Windows takes the questions.</summary>
    [Fact]
    public async Task Windows_answers_about_Wifi_and_Bluetooth()
    {
        if (!OperatingSystem.IsWindows()) return;
        var net = new WindowsNetwork();
        foreach (var what in Enum.GetValues<Wireless>())
        {
            Assert.False(await net.IsConnected(what, "no such thing", default));
            await Refuses(() => net.Switch(what, Turn.On, default), "This computer has no", "Windows does not let");
            await Refuses(() => net.Connect(what, "no such thing", default), "This computer has no Wi-Fi.", "Windows has not saved", "No Bluetooth device called");
        }
        Assert.Equal(0, net.WifiSignal());
        await Refuses(() => net.Scan(Wireless.Wifi, true, default), "This computer has no Wi-Fi.");
        // No device answers, because there is no Bluetooth to ask with.
        Assert.False(WindowsNetwork.Answers("001122334455", default));
        Assert.Empty(await net.Scan(Wireless.Bluetooth, true, default));
        Assert.Null(await net.Find(Wireless.Bluetooth, "no such thing", true, default));
        Assert.Empty(await net.Known(Wireless.Bluetooth, default));
        await net.Wake(WakeOnLan.Read("02-00-00-00-00-01")!, default);
        // The router of the network answers.
        var router = NetworkInterface.GetAllNetworkInterfaces().SelectMany(n => n.GetIPProperties().GatewayAddresses).Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
        if (router != null) Assert.NotNull(await net.FindMac(router.ToString(), default));

        static async Task Refuses(Func<Task> work, params string[] texts)
        {
            var e = await Assert.ThrowsAsync<InvalidOperationException>(work);
            Assert.True(texts.Any(e.Message.StartsWith), e.Message);
        }
    }

    [Theory]
    [InlineData("Bluetooth#Bluetooth00:11:22:33:44:55-66:77:88:99:aa:bb", "66778899AABB")]
    [InlineData("something else", "")]
    public void The_address_of_a_Bluetooth_device_is_in_its_id(string id, string address) => Assert.Equal(address, WindowsNetwork.AddressOf(id));
}
