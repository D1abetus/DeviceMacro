using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DeviceMacro.Core;
using Microsoft.Win32;
using NAudio.CoreAudioApi;

// Only the Windows desktop uses these, and the tests on other systems do not reach them.
#pragma warning disable CA1416

namespace DeviceMacro.App;

/// <summary>The volume of the computer and the sound devices that Windows uses.</summary>
static unsafe partial class WindowsSound
{
    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid kind, nint outer, uint where, in Guid what, out nint made);

    /// <summary>What the sound settings of Windows use themselves. Microsoft has no public function for this, but it has been the same since Windows 7.</summary>
    static readonly Guid PolicyConfig = new("870af99c-171d-4f9e-af0d-e63df40c2bc9"), Policies = new("f8679f50-850a-41cf-9c72-430f290290c8");

    static T With<T>(DataFlow flow, Func<MMDevice, T> use)
    {
        using var all = new MMDeviceEnumerator();
        MMDevice device;
        try { device = all.GetDefaultAudioEndpoint(flow, Role.Multimedia); }
        catch (COMException e) { throw new InvalidOperationException(flow == DataFlow.Render ? "Windows has no speakers or headphones now." : "Windows has no microphone now.", e); }
        using (device) return use(device);
    }

    public static int? Volume()
    {
        try { return With(DataFlow.Render, d => (int)Math.Round(d.AudioEndpointVolume.MasterVolumeLevelScalar * 100)); }
        catch (InvalidOperationException) { return null; }
    }

    public static void Change(bool playing, int? volume, Turn turn) => With(playing ? DataFlow.Render : DataFlow.Capture, d =>
    {
        var now = d.AudioEndpointVolume;
        if (volume is { } v) now.MasterVolumeLevelScalar = Math.Clamp(v, 0, 100) / 100f;
        now.Mute = volume == null && turn switch { Turn.On => false, Turn.Off => true, _ => !now.Mute };
        return 0;
    });

    public static void Use(string name, bool playing)
    {
        string wanted = name.Trim();
        if (wanted.Length == 0) throw new InvalidOperationException("No sound device is chosen.");
        using var all = new MMDeviceEnumerator();
        List<(string Name, string Id)> known = [];
        foreach (var d in all.EnumerateAudioEndPoints(playing ? DataFlow.Render : DataFlow.Capture, DeviceState.Active))
            using (d) known.Add((d.FriendlyName, d.ID));
        string id = (known.FirstOrDefault(d => d.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)).Id ?? known.FirstOrDefault(d => d.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase)).Id)
            ?? throw new InvalidOperationException($"The sound device {wanted} is not connected.");
        WindowsText.Ready();
        using var things = new WindowsText.Things();
        WindowsText.Try(CoCreateInstance(in PolicyConfig, 0, 0x17, in Policies, out nint policies));
        things.Keep(policies);
        const int setDefault = 13;
        fixed (char* to = id)
            // For programs, for music and for calls.
            for (int role = 0; role < 3; role++) WindowsText.Try(((delegate* unmanaged<nint, char*, int, int>)WindowsText.Function(policies, setDefault))(policies, to, role));
    }
}

/// <summary>The brightness of the screens, and whether they sleep.</summary>
static partial class WindowsScreen
{
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool EnumDisplayMonitors(nint dc, nint clip, delegate* unmanaged<nint, nint, nint, nint, int> found, nint all);
    [LibraryImport("dxva2.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint screen, out uint count);
    [LibraryImport("dxva2.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetPhysicalMonitorsFromHMONITOR(nint screen, uint count, Physical* all);
    [LibraryImport("dxva2.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorBrightness(nint screen, out uint least, out uint now, out uint most);
    [LibraryImport("dxva2.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetMonitorBrightness(nint screen, uint value);
    [LibraryImport("dxva2.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyPhysicalMonitor(nint screen);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(nint window, uint message, nint a, nint b);
    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint SendMessageTimeout(nint window, uint message, nint a, string b, uint how, uint ms, out nint answer);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint PowerCreateRequest(in Reason why);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PowerSetRequest(nint request, int what);
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PowerClearRequest(nint request, int what);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    unsafe struct Physical { public nint Screen; public fixed char Name[128]; }
    [StructLayout(LayoutKind.Sequential)]
    unsafe struct Reason { public uint Version, Flags; public char* Text; public nint More1, More2, More3; }

    const nint Everyone = 0xFFFF;

    [UnmanagedCallersOnly]
    static int Found(nint screen, nint dc, nint place, nint all)
    {
        ((List<nint>)GCHandle.FromIntPtr(all).Target!).Add(screen);
        return 1;
    }

    /// <summary>Screens that are joined with a cable and listen to the computer. Returns how many changed.</summary>
    static unsafe int Outside(int percent)
    {
        List<nint> screens = [];
        var all = GCHandle.Alloc(screens);
        try { EnumDisplayMonitors(0, 0, &Found, GCHandle.ToIntPtr(all)); }
        finally { all.Free(); }
        int changed = 0;
        foreach (nint screen in screens)
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(screen, out uint count) || count == 0) continue;
            var parts = new Physical[count];
            fixed (Physical* p = parts)
            {
                if (!GetPhysicalMonitorsFromHMONITOR(screen, count, p)) continue;
                for (int i = 0; i < count; i++)
                {
                    if (GetMonitorBrightness(p[i].Screen, out uint least, out _, out uint most) && most > least && SetMonitorBrightness(p[i].Screen, least + (uint)Math.Round((most - least) * percent / 100.0))) changed++;
                    DestroyPhysicalMonitor(p[i].Screen);
                }
            }
        }
        return changed;
    }

    public static async Task SetBrightness(int percent, Func<string, Task<string?>> shell, CancellationToken stop)
    {
        int changed = await Task.Run(() => Outside(percent), stop);
        // The own screen of a laptop is changed another way.
        string? problem = await shell($"$m = Get-CimInstance -Namespace root/WMI -ClassName WmiMonitorBrightnessMethods -ErrorAction Stop; $m | Invoke-CimMethod -MethodName WmiSetBrightness -Arguments @{{ Timeout = [uint32]1; Brightness = [byte]{percent} }} -ErrorAction Stop | Out-Null");
        if (changed == 0 && problem != null) throw new InvalidOperationException("No screen lets its brightness be changed by programs. In the own menu of some screens this is turned on with DDC/CI.");
    }

    public static void TurnOff() => PostMessage(Everyone, 0x0112, 0xF170, 2);

    public static void Dark(Turn turn)
    {
        const string apps = "AppsUseLightTheme", system = "SystemUsesLightTheme";
        using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        bool light = turn switch { Turn.On => false, Turn.Off => true, _ => k.GetValue(apps) is 0 };
        foreach (string what in new[] { apps, system }) k.SetValue(what, light ? 1 : 0, RegistryValueKind.DWord);
        const uint hung = 2;
        SendMessageTimeout(Everyone, 0x001A, 0, "ImmersiveColorSet", hung, 1000, out _);
    }

    static readonly Lock AwakeLock = new();
    static nint _request;
    static bool _awake;

    /// <summary>Windows forgets this by itself when the program ends.</summary>
    public static unsafe void KeepAwake(Turn turn)
    {
        lock (AwakeLock)
        {
            bool on = turn switch { Turn.On => true, Turn.Off => false, _ => !_awake };
            if (on == _awake) return;
            if (_request == 0)
            {
                fixed (char* text = "A macro of DeviceMacro keeps the computer awake") _request = PowerCreateRequest(new() { Flags = 1, Text = text });
                if (_request is 0 or -1)
                {
                    _request = 0;
                    throw new Win32Exception();
                }
            }
            // The screen and the computer.
            foreach (int what in new[] { 0, 1 })
                if (!on) PowerClearRequest(_request, what);
                else if (!PowerSetRequest(_request, what)) throw new Win32Exception();
            _awake = on;
        }
    }
}
