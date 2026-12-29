using DeviceMacro.Core;
using HidSharp;
using HidSharp.Reports;
using HidSharp.Reports.Input;

namespace DeviceMacro.App;

/// <summary>Finds a G27, also while it shows itself as a simpler wheel.</summary>
public sealed class HidG27Finder() : HidBoxFinder(G27.Vendor, d => d.ProductID == G27.Full || G27.IsSimple(d.ProductID, d.ReleaseNumberBcd), _ => true, "The G27");

/// <summary>Finds a SideWinder X4. Its ordinary keys belong to Windows, and its other parts have the macro keys.</summary>
public sealed class HidSideWinderFinder() : HidBoxFinder(SideWinder.Vendor, d => d.ProductID == SideWinder.X4, IsNotKeys, "The SideWinder X4")
{
    static bool IsNotKeys(uint usage) => usage is not (0x0001_0006 or 0x0001_0002);
}

/// <summary>Finds a device that tells its buttons in ordinary USB reports, and reads them the way the device itself describes them.</summary>
public abstract class HidBoxFinder(int vendor, Func<HidDevice, bool> isOurs, Func<uint, bool> isWanted, string what) : IBoxFinder
{
    readonly HashSet<string> _described = [];

    public IBoxLink? Open(out string problem)
    {
        problem = "";
        var mine = DeviceList.Local.GetHidDevices(vendor).Where(isOurs).ToList();
        if (mine.Count == 0) return null;
        var parts = new List<(HidStream, ReportDescriptor)>();
        foreach (var d in mine)
        {
            try
            {
                var about = d.GetReportDescriptor();
                uint usage = about.DeviceItems.SelectMany(i => i.Usages.GetAllValues()).FirstOrDefault();
                if (_described.Add(d.DevicePath)) Log.Write($"Found {d.ProductID:X4}, version {d.ReleaseNumberBcd:X4}, usage {usage:X8}, in {d.GetMaxInputReportLength()}, out {d.GetMaxOutputReportLength()}");
                if (isWanted(usage) && d.GetMaxInputReportLength() > 0 && d.TryOpen(out HidStream s)) parts.Add((s, about));
            }
            catch (Exception e) { Log.Write($"Skipped {d.DevicePath}: {e.Message}"); }
        }
        if (parts.Count > 0) return new HidBoxLink(mine[0].ProductID, parts);
        problem = $"{what} is there, but it can't be opened. Unplug it and plug it back in.";
        return null;
    }
}

public sealed class HidBoxLink(int product, List<(HidStream Stream, ReportDescriptor About)> parts) : IBoxLink
{
    volatile bool _closed;

    public int Product => product;
    public event Action<IReadOnlyList<BoxValue>>? Report;
    public event Action? Lost;

    public void Start()
    {
        foreach (var (stream, about) in parts)
        {
            stream.ReadTimeout = Timeout.Infinite;
            stream.WriteTimeout = 1000;
            new Thread(() => ReadLoop(stream, new BoxReader(about))) { IsBackground = true, Name = "Button reports" }.Start();
        }
    }

    void ReadLoop(HidStream s, BoxReader reader)
    {
        while (!_closed)
        {
            byte[] report;
            try { report = s.Read(); }
            catch (TimeoutException) { continue; }
            catch (Exception e)
            {
                if (_closed) return;
                Log.Write($"Reading {product:X4} stopped: {e.Message}");
                Lost?.Invoke();
                return;
            }
            try { if (reader.Read(report) is { Count: > 0 } values) Report?.Invoke(values); }
            catch (Exception e) { Log.Write($"Report handling failed: {e}"); }
        }
    }

    public void Write(byte[] report)
    {
        var (stream, _) = parts.First(p => p.Stream.Device.GetMaxOutputReportLength() >= report.Length);
        stream.Write([.. report, .. new byte[stream.Device.GetMaxOutputReportLength() - report.Length]]);
    }

    public void Dispose()
    {
        _closed = true;
        foreach (var (s, _) in parts) s.Dispose();
    }
}

/// <summary>Turns a report into values, with the device's own description of it.</summary>
public sealed class BoxReader(ReportDescriptor about)
{
    readonly (DeviceItem Item, DeviceItemInputParser Parser)[] _items = [.. about.DeviceItems.Select(i => (i, i.CreateDeviceItemInputParser()))];
    /// <summary>Which report last told that a button is down. Two reports can have the same button, and only that one may tell that it is up.</summary>
    readonly Dictionary<uint, byte> _down = [];

    public IReadOnlyList<BoxValue> Read(byte[] bytes)
    {
        if (!about.TryGetReport(ReportType.Input, about.ReportsUseID ? bytes[0] : (byte)0, out var report)) return [];
        var values = new Dictionary<uint, BoxValue>();
        foreach (var (item, parser) in _items)
        {
            if (!item.InputReports.Contains(report) || !parser.TryParseReport(bytes, 0, report)) continue;
            for (int i = 0; i < parser.ValueCount; i++)
            {
                var v = parser.GetValue(i);
                // The parser also remembers the values of the other reports.
                if (v.DataItem?.Report != report || v.DataItem.IsConstant) continue;
                uint usage = v.Usages.FirstOrDefault();
                int value = v.GetLogicalValue();
                // A list can name thousands of buttons. Only the ones that are or were down matter.
                if (value == 0 && v.DataItem.IsArray && !_down.ContainsKey(usage)) continue;
                if (value != 0) _down[usage] = report.ReportID;
                else if (values.ContainsKey(usage) || _down.TryGetValue(usage, out byte other) && other != report.ReportID) continue;
                values[usage] = new(usage, value, v.DataItem.LogicalMinimum, v.DataItem.LogicalMaximum);
            }
        }
        foreach (var v in values.Values) if (v.Value == 0) _down.Remove(v.Usage);
        return [.. values.Values];
    }
}
