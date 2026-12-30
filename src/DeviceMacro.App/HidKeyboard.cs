using DeviceMacro.Core;
using HidSharp;
using HidSharp.Reports;

namespace DeviceMacro.App;

/// <summary>Finds and opens the keyboard with the HID support built into Windows. No driver is installed.</summary>
public sealed class HidKeyboardFinder() : CorsairFinder("K95 RGB Platinum", Protocol.PlatinumPid, Protocol.PlatinumSePid);

public sealed class HidOldK95Finder() : CorsairFinder("K95 RGB", Protocol.OldK95Pid);

/// <summary>Finds the Scimitar mice, which have the same control channel as the keyboards.</summary>
public sealed class HidScimitarFinder : IBoxFinder
{
    readonly CorsairFinder _finder = new("Scimitar", Scimitar.Products);

    public IReadOnlyList<Unit> Units() => _finder.Units();
    public IBoxLink? Open(out string problem) => Open(null, out problem);

    public IBoxLink? Open(string? key, out string problem)
    {
        var link = _finder.Open(key, out problem);
        if (!_finder.Present) problem = "";
        return link == null ? null : new Link(link, ((HidKeyboardLink)link).Product);
    }

    sealed class Link : IBoxLink
    {
        readonly IKeyboardLink _link;
        public int Product { get; }
        public event Action<IReadOnlyList<BoxValue>>? Report;
        public event Action? Lost;

        public Link(IKeyboardLink link, int product)
        {
            (_link, Product) = (link, product);
            link.Report += r => { if (Scimitar.Values(r) is { Count: > 0 } values) Report?.Invoke(values); };
            link.Lost += () => Lost?.Invoke();
        }

        public void Start() => _link.Start();
        public void Write(byte[] report) => _link.Write(report[1..]);
        public void Dispose() => _link.Dispose();
    }
}

public class CorsairFinder(string name, params int[] products) : IKeyboardFinder
{
    bool _described;
    public bool Present { get; private set; }

    public IReadOnlyList<Unit> Units() => Containers.Units(DeviceList.Local.GetHidDevices(Protocol.VendorId).Where(d => products.Contains(d.ProductID)), _ => name);

    public IKeyboardLink? Open(out string reason) => Open(null, out reason);

    public IKeyboardLink? Open(string? key, out string reason)
    {
        var all = DeviceList.Local.GetHidDevices(Protocol.VendorId).ToArray();
        var mine = all.Where(d => products.Contains(d.ProductID) && (key == null || Containers.KeyOf(d.DevicePath) == key)).ToArray();
        Present = mine.Length > 0;
        if (!Present)
        {
            reason = products.Contains(Protocol.PlatinumPid) && all.Any(d => d.ProductID == Protocol.PlatinumXtPid)
                ? "Found a K95 Platinum XT. It speaks a different protocol that this version does not support yet."
                : $"{name} not found. Check that its USB plugs are in.";
            return null;
        }
        if (!_described)
        {
            // Helps to sort out a keyboard that behaves differently from the ones this was written for.
            _described = true;
            foreach (var d in mine)
                Log.Write($"Found {d.ProductID:X4}, page {UsagePage(d):X4}, in {d.GetMaxInputReportLength()}, out {d.GetMaxOutputReportLength()}");
        }
        var vendor = mine.Select(d => (Device: d, Page: UsagePage(d))).Where(x => x.Page >= 0xFF00).ToArray();
        var control = vendor.FirstOrDefault(x => IsControl(x.Page, x.Device.GetMaxOutputReportLength())).Device;
        if (control == null)
        {
            reason = "The device is there, but its control channel is missing. Unplug it and plug it back in. If that does not help, it may be in BIOS mode.";
            return null;
        }
        if (!control.TryOpen(out HidStream stream))
        {
            reason = "Another program is holding it. Close iCUE and other RGB software.";
            return null;
        }
        var streams = new List<HidStream> { stream };
        foreach (var (device, _) in vendor)
            if (device != control && device.GetMaxInputReportLength() > 0 && device.TryOpen(out HidStream extra)) streams.Add(extra);
        reason = "";
        return new HidKeyboardLink(streams, control.GetMaxOutputReportLength(), name, control.ProductID);
    }

    /// <summary>
    /// The keyboard has two channels on this page, and Windows lists them in any order. Only one takes commands.
    /// </summary>
    public static bool IsControl(int usagePage, int outputLength) =>
        usagePage == Protocol.ControlUsagePage && outputLength >= Protocol.PacketSize;

    internal static int UsagePage(HidDevice d)
    {
        try
        {
            foreach (var item in d.GetReportDescriptor().DeviceItems)
                foreach (uint usage in item.Usages.GetAllValues()) return (int)(usage >> 16);
        }
        catch (Exception e) { Log.Once($"Skipped {d.DevicePath}: {e.Message}"); }
        return 0;
    }
}

public sealed class HidKeyboardLink(List<HidStream> streams, int reportLength, string name, int product) : IKeyboardLink
{
    public int Product => product;
    volatile bool _closed;

    public string Name => name;
    public event Action<byte[]>? Report;
    public event Action? Lost;

    public void Start()
    {
        streams[0].WriteTimeout = 1000;
        foreach (var s in streams)
        {
            s.ReadTimeout = Timeout.Infinite;
            new Thread(() => ReadLoop(s)) { IsBackground = true, Name = "Keyboard reports" }.Start();
        }
    }

    void ReadLoop(HidStream s)
    {
        while (!_closed)
        {
            byte[] report;
            try { report = s.Read(); }
            catch (TimeoutException) { continue; }
            catch (Exception e)
            {
                if (_closed) return;
                Log.Write($"Reading stopped: {e.Message}");
                Lost?.Invoke();
                return;
            }
            try { Report?.Invoke(report); }
            catch (Exception e) { Log.Write($"Report handling failed: {e}"); }
        }
    }

    public void Write(byte[] packet)
    {
        // Byte 0 is the report id, which is 0 on this keyboard.
        var report = new byte[reportLength];
        packet.AsSpan(0, Math.Min(packet.Length, reportLength - 1)).CopyTo(report.AsSpan(1));
        streams[0].Write(report);
    }

    public void Dispose()
    {
        _closed = true;
        foreach (var s in streams) s.Dispose();
    }
}
