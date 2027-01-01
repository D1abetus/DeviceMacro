using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace DeviceMacro.Core;

public enum Wireless { Wifi, Bluetooth }

/// <summary>The Wi-Fi and Bluetooth of the computer, and the other computers of its network. Questions fail with a text for the person when Windows does not answer them.</summary>
public interface INetworkControl
{
    /// <summary>Turns Wi-Fi or Bluetooth on or off, like the button in Windows.</summary>
    Task Switch(Wireless what, Turn turn, CancellationToken stop);
    /// <summary>The names of the Wi-Fi networks that Windows has saved, or of the Bluetooth devices that are paired.</summary>
    Task<IReadOnlyList<string>> Known(Wireless what, CancellationToken stop);
    /// <summary>Whether the network or device is connected now. Without a name, whether any is.</summary>
    Task<bool> IsConnected(Wireless what, string name, CancellationToken stop);
    /// <summary>Tries once to connect to a saved network or a paired device. Null when it is connected, and otherwise why it is not yet. Fails when trying again would not help.</summary>
    Task<string?> Connect(Wireless what, string name, CancellationToken stop);
    /// <summary>How strong the signal of the Wi-Fi network in use is, 0 to 100. 0 when no network is connected or Wi-Fi is off.</summary>
    int WifiSignal();
    /// <summary>The MAC address of another computer of the network, by its name or IP address. Null when it does not answer.</summary>
    Task<PhysicalAddress?> FindMac(string host, CancellationToken stop);
    /// <summary>Sends the message that wakes a computer up.</summary>
    Task Wake(PhysicalAddress mac, CancellationToken stop);
}

/// <summary>Wakes another computer with a "magic packet", for <see cref="StepKind.WakeComputer"/>. The packet goes only to the networks that this computer is in.</summary>
public static class WakeOnLan
{
    public const int Port = 9;
    const int Times = 3, Between = 100;

    /// <summary>The MAC address in what was typed, such as AA-BB-CC-DD-EE-FF, aa:bb:cc:dd:ee:ff or aabbccddeeff. Null when it is not one.</summary>
    public static PhysicalAddress? Read(string? typed)
    {
        string hex = string.Concat((typed ?? "").Where(c => c is not ('-' or ':' or '.') && !char.IsWhiteSpace(c)));
        return hex.Length == 12 && hex.All(char.IsAsciiHexDigit) ? new PhysicalAddress(Convert.FromHexString(hex)) : null;
    }

    public static string Text(PhysicalAddress mac) => string.Join('-', mac.GetAddressBytes().Select(b => b.ToString("X2")));

    /// <summary>Six bytes of FF, and then the address sixteen times.</summary>
    public static byte[] Packet(PhysicalAddress mac) => [.. Enumerable.Repeat((byte)0xFF, 6), .. Enumerable.Repeat(mac.GetAddressBytes(), 16).SelectMany(b => b)];

    /// <summary>The address that reaches every computer of a network.</summary>
    public static IPAddress Everyone(IPAddress own, IPAddress mask) => new([.. own.GetAddressBytes().Zip(mask.GetAddressBytes(), (a, m) => (byte)(a | ~m))]);

    public static async Task Send(PhysicalAddress mac, CancellationToken stop)
    {
        var own = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork).ToList();
        if (own.Count == 0) throw new InvalidOperationException("This computer is not in any network, so it can't wake another computer.");
        int sent = 0;
        SocketException? failure = null;
        // Nobody answers the packet, and one can get lost on the way.
        for (int i = 0; i < Times; i++)
        {
            if (i > 0) await Task.Delay(Between, stop);
            foreach (var a in own)
                try
                {
                    // Windows would send it to only one of the networks without the own address.
                    using var udp = new UdpClient(new IPEndPoint(a.Address, 0)) { EnableBroadcast = true };
                    foreach (var to in new[] { IPAddress.Broadcast, Everyone(a.Address, a.IPv4Mask) }.Distinct())
                    {
                        await udp.SendAsync(Packet(mac), new IPEndPoint(to, Port), stop);
                        sent++;
                    }
                }
                catch (SocketException e) { failure = e; } // One network can be closed while another works.
        }
        if (sent == 0) throw new InvalidOperationException($"The message that wakes the computer could not be sent: {failure?.Message}");
    }
}

public static class NetworkSteps
{
    public const int UsualTime = 30_000;

    /// <summary>The strength in percent, counted like in Windows: -100 dBm or less is 0 and -50 dBm or more is 100.</summary>
    public static int Percent(int dBm) => Math.Clamp(2 * (dBm + 100), 0, 100);

    /// <summary>Whether a strength is between the limits of the step. They can be given in either order.</summary>
    public static bool IsBetween(MacroStep s, int signal)
    {
        int a = s.Least ?? 0, b = s.Most ?? 100;
        return signal >= Math.Min(a, b) && signal <= Math.Max(a, b);
    }

    public static Wireless Of(MacroStep s) => s.Kind is StepKind.Bluetooth or StepKind.IfBluetooth or StepKind.ConnectBluetooth ? Wireless.Bluetooth : Wireless.Wifi;

    /// <summary>The name that the step connects to.</summary>
    public static string NameToConnect(MacroStep s) =>
        (s.Target ?? "").Trim() is { Length: > 0 } name ? name : throw new InvalidOperationException(Of(s) == Wireless.Wifi ? "No Wi-Fi network is chosen." : "No Bluetooth device is chosen.");

    public static PhysicalAddress MacToWake(MacroStep s) =>
        string.IsNullOrWhiteSpace(s.Target) ? throw new InvalidOperationException("The MAC address of the computer to wake is not given.")
        : WakeOnLan.Read(s.Target) ?? throw new InvalidOperationException($"{s.Target.Trim()} is not a MAC address. It has 12 letters and numbers, such as 00-1A-2B-3C-4D-5E.");

    /// <summary>Tries until it is connected, and ends with an <see cref="InvalidOperationException"/> when that can't work.</summary>
    /// <param name="failed">Told why each try failed.</param>
    public static async Task Connect(this INetworkControl net, MacroStep s, Action<string> failed, CancellationToken stop)
    {
        string name = NameToConnect(s);
        while (await net.Connect(Of(s), name, stop) is { } why)
        {
            failed(why);
            await Task.Delay(Again, stop);
        }
    }

    const int Again = 1000;
}
