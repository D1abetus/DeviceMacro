using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using DeviceMacro.Core;
using static DeviceMacro.App.WindowsText;

namespace DeviceMacro.App;

/// <summary>When the person last used the keyboard or mouse.</summary>
static partial class WindowsIdle
{
    [StructLayout(LayoutKind.Sequential)]
    struct LastInput { public uint Size, Time; }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInput info);

    static readonly IdleClock Clock = new();

    /// <summary>Windows tells the time in 32 bits, which go round every 49 days.</summary>
    static long Last(long now)
    {
        var info = new LastInput { Size = 8 };
        return GetLastInputInfo(ref info) ? now - Math.Max(0, unchecked((int)((uint)now - info.Time))) : now;
    }

    /// <summary>Call before the app presses or moves something, and <see cref="After"/> when it has.</summary>
    public static void Before() => Clock.Look(Last(Environment.TickCount64));
    public static void After() => Clock.Sent(Environment.TickCount64);

    public static long Time()
    {
        long now = Environment.TickCount64;
        return Clock.Idle(Last(now), now);
    }
}

public sealed partial class WindowsDesktop
{
    [StructLayout(LayoutKind.Sequential)]
    struct PowerStatus { public byte Plugged, Battery, Percent, Saver; public uint Left, Full; }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out PowerStatus status);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid type, nint outer, uint where, in Guid wanted, out nint made);

    static readonly Guid NetworkList = new("dcb00c01-570f-4a9b-8d69-199fdba5723b"), NetworkListManager = new("dcb00000-570f-4a9b-8d69-199fdba5723b");

    public Task<int?> Load(Load what, CancellationToken stop) => WindowsLoad.Shared.Ask(what, stop);

    public long IdleTime() => WindowsIdle.Time();

    public BatteryLevel? ComputerBattery()
    {
        const byte none = 128;
        // 255 is not known, for all of them.
        return GetSystemPowerStatus(out var s) && (s.Battery == 255 || (s.Battery & none) == 0) && s.Percent <= 100 ? new(s.Percent, s.Plugged == 1) : null;
    }

    public bool IsOnline(NetworkKind network)
    {
        if (network == NetworkKind.Internet) return HasInternet();
        return NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up && network switch
        {
            NetworkKind.WiFi => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211,
            NetworkKind.Cable => n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet,
            _ => n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
        } && HasWayOut(n));
    }

    /// <summary>The networks that Windows makes only for programs inside the computer, such as virtual machines, have no router.</summary>
    static bool HasWayOut(NetworkInterface n) => n.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(System.Net.IPAddress.Any) && !g.Address.Equals(System.Net.IPAddress.IPv6Any));

    /// <summary>What Windows itself knows, as the picture on the taskbar shows it. This app asks nothing from the network.</summary>
    static unsafe bool HasInternet()
    {
        const uint anywhere = 0x17;
        Ready();
        using var things = new Things();
        Try(CoCreateInstance(in NetworkList, 0, anywhere, in NetworkListManager, out nint made));
        nint list = things.Keep(made);
        short yes = 0;
        // The functions of INetworkListManager begin after the 7 of IDispatch, and IsConnectedToInternet is the fifth.
        Try(((delegate* unmanaged<nint, short*, int>)Function(list, 11))(list, &yes));
        return yes != 0;
    }
}
