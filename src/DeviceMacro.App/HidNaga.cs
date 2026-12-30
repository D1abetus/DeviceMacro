using System.Runtime.InteropServices;
using DeviceMacro.Core;
using HidSharp;
using Microsoft.Win32.SafeHandles;

namespace DeviceMacro.App;

/// <summary>Finds a Naga Epic Chroma on its cable or behind its receiver.</summary>
public sealed class HidNagaFinder : IRazerFinder
{
    readonly HashSet<string> _described = [];

    public IRazerLink? Open(out string problem)
    {
        problem = "";
        var mine = DeviceList.Local.GetHidDevices(Naga.Vendor).Where(d => d.ProductID is Naga.Cable or Naga.Wireless).OrderBy(d => d.ProductID != Naga.Cable).ToList();
        foreach (var d in mine)
        {
            int size;
            try { size = d.GetMaxFeatureReportLength(); }
            catch (Exception e)
            {
                Log.Once($"Skipped {d.DevicePath}: {e.Message}");
                continue;
            }
            if (_described.Add(d.DevicePath)) Log.Write($"Found {d.ProductID:X4}, page {HidKeyboardFinder.UsagePage(d):X4}, feature {size}");
            // The report has its number, 0, in front.
            if (size == Naga.Length + 1 && NagaLink.TryOpen(d) is { } link) return link;
        }
        if (mine.Count > 0) problem = "The Naga is there, but its control channel can't be opened. Unplug it and plug it back in.";
        return null;
    }
}

/// <summary>
/// The control channel is on the part of the mouse that moves the pointer. Windows keeps that part to itself, but lets a program that
/// asks for neither reading nor writing send these reports.
/// </summary>
public sealed partial class NagaLink : IRazerLink
{
    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint how, uint flags, nint template);
    [LibraryImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool HidD_SetFeature(SafeFileHandle device, byte[] report, int length);
    [LibraryImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool HidD_GetFeature(SafeFileHandle device, [In, Out] byte[] report, int length);

    readonly SafeFileHandle _handle;
    readonly string _path;

    NagaLink(SafeFileHandle handle, HidDevice device) => (_handle, _path, Product) = (handle, device.DevicePath, device.ProductID);

    public static NagaLink? TryOpen(HidDevice device)
    {
        const uint shared = 3, existing = 3;
        if (!OperatingSystem.IsWindows()) return null;
        var handle = CreateFile(device.DevicePath, 0, shared, 0, existing, 0, 0);
        if (!handle.IsInvalid) return new(handle, device);
        Log.Once($"Opening {device.DevicePath} failed: {Marshal.GetLastPInvokeError()}");
        handle.Dispose();
        return null;
    }

    public int Product { get; }
    public bool Present => DeviceList.Local.GetHidDevices(Naga.Vendor, Product).Any(d => d.DevicePath == _path);

    public void Send(byte[] command)
    {
        if (!HidD_SetFeature(_handle, [0, .. command], command.Length + 1)) throw new IOException($"Sending failed ({Marshal.GetLastPInvokeError()}).");
    }

    public byte[] Receive()
    {
        var report = new byte[Naga.Length + 1];
        if (!HidD_GetFeature(_handle, report, report.Length)) throw new IOException($"Reading failed ({Marshal.GetLastPInvokeError()}).");
        return report[1..];
    }

    public void Dispose() => _handle.Dispose();
}
