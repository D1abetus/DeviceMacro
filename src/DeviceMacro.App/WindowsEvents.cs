using System.Diagnostics;
using System.Runtime.InteropServices;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Reads from Windows what can start a macro.</summary>
public sealed unsafe partial class WindowsEvents : IEventSource
{
    [StructLayout(LayoutKind.Sequential)]
    readonly record struct PropertyKey(Guid Group, uint Id);

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_List_SizeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint DeviceListSize(out uint length, string filter, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_ListW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint DeviceList(string filter, char* ids, uint length, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint Locate(out uint device, string id, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW")]
    private static partial uint Property(uint device, in PropertyKey key, out uint type, char* value, ref uint bytes, uint flags);
    [LibraryImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SessionInformation(nint server, uint session, int what, out int* answer, out uint bytes);
    [LibraryImport("wtsapi32.dll")]
    private static partial void WTSFreeMemory(void* memory);

    static readonly Guid Usual = new("a45c254e-df1c-4efd-8020-67d146a850e0");
    static readonly PropertyKey ToldByDevice = new(new("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), 4), FriendlyName = new(Usual, 14), Description = new(Usual, 2), Service = new(Usual, 6);

    public IReadOnlySet<string> Programs()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
            using (p)
                try { names.Add(p.ProcessName); }
                catch (InvalidOperationException) { } // It has just ended.
        return names;
    }

    /// <summary>The ids that Windows has for what is in the USB ports now, such as USB\VID_046D&amp;PID_C547\1234. Null when it does not tell.</summary>
    static List<string>? Ids()
    {
        const uint byPlace = 1, present = 0x100, tooSmall = 0x1A;
        // Something can be plugged in between the two questions.
        for (int i = 0; i < 5; i++)
        {
            if (DeviceListSize(out uint length, "USB", byPlace | present) != 0) return null;
            var text = new char[length + 1];
            uint problem;
            fixed (char* p = text) problem = DeviceList("USB", p, length, byPlace | present);
            if (problem == 0) return [.. new string(text).Split('\0', StringSplitOptions.RemoveEmptyEntries)];
            if (problem != tooSmall) return null;
        }
        return null;
    }

    /// <summary>The maker and model in an id, or null for hubs of the computer itself and the parts of a device.</summary>
    internal static string? ModelOf(string id) =>
        id.Split('\\') is [_, var model, ..] && model.StartsWith("VID_", StringComparison.OrdinalIgnoreCase) && !model.Contains("&MI_", StringComparison.OrdinalIgnoreCase) ? model.ToUpperInvariant() : null;

    public IReadOnlySet<string>? Plugged() => Ids()?.Select(ModelOf).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<(string Model, string Name)> PluggedNames()
    {
        var all = new Dictionary<string, string>();
        foreach (string id in Ids() ?? [])
        {
            if (ModelOf(id) is not { } model || all.ContainsKey(model) || Locate(out uint device, id, 0) != 0) continue;
            if (Text(device, Service)?.StartsWith("usbhub", StringComparison.OrdinalIgnoreCase) == true) continue;
            all[model] = Text(device, ToldByDevice) ?? Text(device, FriendlyName) ?? Text(device, Description) ?? model;
        }
        return [.. all.Select(a => (a.Key, a.Value)).OrderBy(a => a.Value, StringComparer.CurrentCultureIgnoreCase)];
    }

    static string? Text(uint device, in PropertyKey key)
    {
        const uint text = 0x12;
        char* value = stackalloc char[512];
        uint bytes = 1024;
        if (Property(device, key, out uint type, value, ref bytes, 0) != 0 || type != text) return null;
        return new ReadOnlySpan<char>(value, (int)bytes / 2).ToString().Trim('\0', ' ') is { Length: > 0 } s ? s : null;
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryUnbiasedInterruptTime(out ulong time);

    /// <summary>One clock of Windows goes on while the computer sleeps, and the other one does not.</summary>
    public long? Slept() => QueryUnbiasedInterruptTime(out ulong awake) ? Environment.TickCount64 - (long)(awake / 10_000) : null;

    /// <summary>Asked from the session itself, because a question for administrator rights also hides the desktop.</summary>
    public bool? Locked()
    {
        const uint current = uint.MaxValue;
        const int more = 25;
        if (!SessionInformation(0, current, more, out int* answer, out uint bytes)) return null;
        // The level, which is 1, and padding. Then the number of the session, its state, and whether it is locked: 0 is locked and 1 is not.
        try { return bytes < 20 || answer[0] != 1 ? null : answer[4] switch { 0 => true, 1 => false, _ => null }; }
        finally { WTSFreeMemory(answer); }
    }
}
