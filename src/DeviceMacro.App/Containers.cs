using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using DeviceMacro.Core;
using HidSharp;

namespace DeviceMacro.App;

/// <summary>
/// Windows gives all parts of one device the same container id, which no other device has. It comes from the device's serial number or Bluetooth
/// address when there is one, and otherwise from its place, so that it can change when the device is moved to another USB port.
/// </summary>
public static partial class Containers
{
    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey { public Guid Set; public uint Number; }

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint Locate(out uint node, string instance, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW")]
    private static partial uint GetProperty(uint node, in PropertyKey key, out uint type, out Guid value, ref uint size, uint flags);

    static readonly ConcurrentDictionary<string, Guid> Known = new();

    /// <summary>The instance id in a path such as "\\?\hid#vid_046d&amp;pid_c547&amp;mi_02&amp;col01#8&amp;1a2b3c&amp;0&amp;0000#{...}", or null when it is not such a path.</summary>
    public static string? InstanceOf(string path)
    {
        if (!path.StartsWith(@"\\?\") || path.LastIndexOf("#{", StringComparison.Ordinal) is not (> 4 and var end)) return null;
        return path[4..end].Replace('#', '\\');
    }

    /// <summary>The container of the device with this path, or null when Windows does not tell it.</summary>
    public static Guid? Of(string path)
    {
        if (Known.TryGetValue(path, out var known)) return known;
        if (!OperatingSystem.IsWindows() || InstanceOf(path) is not { } instance) return null;
        try
        {
            var key = new PropertyKey { Set = new("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), Number = 2 };
            uint size = 16;
            if (Locate(out uint node, instance, 0) != 0 || GetProperty(node, key, out _, out var id, ref size, 0) != 0 || size != 16) return null;
            // These are of parts that belong to the computer itself.
            if (id == Guid.Empty || id == new Guid("00000000-0000-0000-ffff-ffffffffffff")) return null;
            return Known[path] = id;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Once($"Containers can't be read: {e.Message}");
            return null;
        }
    }

    /// <summary>What tells two devices of the same model apart while they are connected.</summary>
    public static string PlugOf(string path) => Of(path)?.ToString() ?? LightspeedFinder.Plug(path);

    /// <summary>The key of a <see cref="Unit"/>.</summary>
    public static string KeyOf(string path) => Of(path) is { } id ? KeyOf(id) : $"@{LightspeedFinder.Plug(path)}";

    public static string KeyOf(Guid id)
    {
        string text = id.ToString();
        if (text.StartsWith("00000000-0000-0000-ffff-")) return Address(text[24..]);
        // The fifth kind is made of a serial number.
        return text[14] == '5' ? text : $"@{text}";
    }

    /// <summary>One for each of these devices, whatever parts Windows shows of it.</summary>
    public static List<Unit> Units(IEnumerable<HidDevice> devices, Func<HidDevice, string> model) =>
        [.. devices.Select(d => new Unit(KeyOf(d.DevicePath), model(d))).DistinctBy(u => u.Key)];

    /// <summary>The key of a device with this Bluetooth address, however it is connected now.</summary>
    public static string Address(string hex) => $"bt:{hex.ToLowerInvariant()}";
}

/// <summary>What has been told to the log already. Devices are looked for on many threads.</summary>
sealed class Seen
{
    readonly HashSet<string> _all = [];
    public bool Add(string what)
    {
        lock (_all) return _all.Add(what);
    }
}
