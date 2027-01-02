using DeviceMacro.Core;
using HidSharp;
using HidSharp.Reports;
using HidSharp.Reports.Input;

namespace DeviceMacro.App;

/// <summary>Finds a G27, also while it shows itself as a simpler wheel.</summary>
public sealed class HidG27Finder() : HidBoxFinder(G27.Vendor, d => d.ProductID == G27.Full || G27.IsSimple(d.ProductID, d.ReleaseNumberBcd), _ => true, "The G27");

/// <summary>Finds a SideWinder X4. Its ordinary keys belong to Windows, and its other parts have the macro keys.</summary>
public sealed class HidSideWinderFinder() : HidBoxFinder(SideWinder.Vendor, d => d.ProductID == SideWinder.X4, IsNotKeys, "The SideWinder X4", SideWinder.ReadRaw)
{
    static bool IsNotKeys(uint usage) => usage is not (0x0001_0006 or 0x0001_0002);
}

/// <summary>Finds a device that tells its buttons in ordinary USB reports, and reads them the way the device itself describes them.</summary>
/// <param name="raw">Reads the reports of a part whose description HidSharp can't put together from what Windows tells. Without it, such a part is left out.</param>
public abstract class HidBoxFinder(int vendor, Func<HidDevice, bool> isOurs, Func<uint, bool> isWanted, string what, Func<byte[], IReadOnlyList<BoxValue>>? raw = null) : IBoxFinder
{
    readonly Seen _described = new();

    public IReadOnlyList<Unit> Units() => Containers.Units(DeviceList.Local.GetHidDevices(vendor).Where(isOurs), _ => what.Replace("The ", ""));
    public IBoxLink? Open(out string problem) => Open(null, out problem);

    public IBoxLink? Open(string? key, out string problem)
    {
        problem = "";
        var mine = DeviceList.Local.GetHidDevices(vendor).Where(d => isOurs(d) && (key == null || Containers.KeyOf(d.DevicePath) == key)).ToList();
        if (mine.Count == 0) return null;
        var parts = new List<(HidStream, Func<byte[], IReadOnlyList<BoxValue>>)>();
        foreach (var d in mine)
        {
            try
            {
                ReportDescriptor about;
                try { about = d.GetReportDescriptor(); }
                catch (NotSupportedException) when (raw != null)
                {
                    // Windows keeps ordinary keys to itself, so a part with those does not open here either.
                    bool opened = d.TryOpen(out HidStream plain);
                    if (_described.Add(d.DevicePath)) Log.Device($"Found {d.ProductID:X4}, version {d.ReleaseNumberBcd:X4}, without a description, in {d.GetMaxInputReportLength()}, {(opened ? "opened" : "did not open")}");
                    if (opened) parts.Add((plain, Told(raw, d.ProductID)));
                    continue;
                }
                uint usage = about.DeviceItems.SelectMany(i => i.Usages.GetAllValues()).FirstOrDefault();
                if (_described.Add(d.DevicePath)) Log.Device($"Found {d.ProductID:X4}, version {d.ReleaseNumberBcd:X4}, usage {usage:X8}, in {d.GetMaxInputReportLength()}, out {d.GetMaxOutputReportLength()}");
                if (isWanted(usage) && d.GetMaxInputReportLength() > 0 && d.TryOpen(out HidStream s)) parts.Add((s, new BoxReader(about).Read));
            }
            catch (Exception e) { Log.Once($"Skipped {d.DevicePath}: {e.Message}"); }
        }
        if (parts.Count > 0) return new HidBoxLink(mine[0].ProductID, parts);
        problem = $"{what} is there, but it can't be opened. Unplug it and plug it back in.";
        return null;
    }

    /// <summary>The first reports go to the log, because nothing else tells what such a part sends.</summary>
    static Func<byte[], IReadOnlyList<BoxValue>> Told(Func<byte[], IReadOnlyList<BoxValue>> read, int product)
    {
        int left = 20;
        return report =>
        {
            if (left > 0)
            {
                left--;
                Log.Device($"Report of {product:X4}: {Convert.ToHexString(report)}");
            }
            return read(report);
        };
    }
}

public class HidBoxLink(int product, List<(HidStream Stream, Func<byte[], IReadOnlyList<BoxValue>> Read)> parts) : IBoxLink
{
    volatile bool _closed;

    protected IEnumerable<HidStream> Streams => parts.Select(p => p.Stream);
    public int Product => product;
    public event Action<IReadOnlyList<BoxValue>>? Report;
    public event Action? Lost;

    public void Start()
    {
        foreach (var (stream, read) in parts)
        {
            stream.ReadTimeout = Timeout.Infinite;
            stream.WriteTimeout = 1000;
            new Thread(() => ReadLoop(stream, read)) { IsBackground = true, Name = "Button reports" }.Start();
        }
    }

    void ReadLoop(HidStream s, Func<byte[], IReadOnlyList<BoxValue>> read)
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
            try { if (read(report) is { Count: > 0 } values) Report?.Invoke(values); }
            catch (Exception e) { Log.Write($"Report handling failed: {e}"); }
        }
    }

    public virtual void Write(byte[] report)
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

/// <summary>Finds the wheels, shifters and flight sticks in <see cref="Sticks"/>. It only reads, and never sends anything to them.</summary>
public sealed class HidStickFinder : IBoxFinder
{
    readonly Seen _described = new();
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _names = new();

    /// <summary>The name is asked only once, and only when the number of the device does not tell what it is.</summary>
    StickModel? ModelOf(HidDevice d)
    {
        if (!Sticks.IsMaker(d.VendorID) || HidUsage.IsXbox(d)) return null;
        if (Sticks.Find(d.VendorID, d.ProductID) is { } known) return known;
        if (d.VendorID != Sticks.Thrustmaster) return null;
        if (!_names.TryGetValue(d.DevicePath, out string? name))
            try { _names[d.DevicePath] = name = d.GetProductName() ?? ""; }
            catch (Exception e)
            {
                Log.Once($"No name for {d.DevicePath}: {e.Message}");
                return null;
            }
        return Sticks.Find(d.VendorID, d.ProductID, name);
    }

    IEnumerable<(HidDevice Device, StickModel Model)> Mine() =>
        DeviceList.Local.GetHidDevices().Select(d => (Device: d, Model: ModelOf(d))).Where(d => d.Model != null && HidUsage.Of(d.Device) is { } usage && Sticks.IsStick(usage)).Select(d => (d.Device, d.Model!));

    public IReadOnlyList<Unit> Units() => [.. Mine().Select(m => new Unit(Containers.KeyOf(m.Device.DevicePath), m.Model.Name)).DistinctBy(u => u.Key)];
    public IBoxLink? Open(out string problem)
    {
        problem = "";
        return null;
    }

    public IBoxLink? Open(string key, out string problem)
    {
        problem = "";
        var mine = Mine().Where(m => Containers.KeyOf(m.Device.DevicePath) == key).ToList();
        if (mine.Count == 0) return null;
        var parts = new List<(HidStream, Func<byte[], IReadOnlyList<BoxValue>>)>();
        foreach (var (d, _) in mine)
            try
            {
                var about = d.GetReportDescriptor();
                if (_described.Add(d.DevicePath)) Log.Device($"Found {d.VendorID:X4}:{d.ProductID:X4}, version {d.ReleaseNumberBcd:X4}, in {d.GetMaxInputReportLength()}");
                if (d.TryOpen(out HidStream s)) parts.Add((s, new OnlyChanges(new BoxReader(about).Read).Read));
            }
            catch (Exception e) { Log.Once($"Skipped {d.DevicePath}: {e.Message}"); }
        if (parts.Count > 0) return new HidStickLink(mine[0].Model, Sticks.Code(mine[0].Device.VendorID, mine[0].Device.ProductID), parts);
        problem = $"The {mine[0].Model.Name} is there, but it can't be opened. Unplug it and plug it back in.";
        return null;
    }
}

sealed class HidStickLink(StickModel model, int product, List<(HidStream, Func<byte[], IReadOnlyList<BoxValue>>)> parts) : HidBoxLink(product, parts), IStickLink
{
    public StickModel Model => model;
}

/// <summary>Finds the keypads, dials, pedals and older gaming keyboards in <see cref="Panels"/>.</summary>
public sealed class HidPanelFinder : IBoxFinder
{
    readonly Seen _described = new();

    static IEnumerable<(HidDevice Device, PanelModel Model)> Mine() =>
        DeviceList.Local.GetHidDevices().Select(d => (Device: d, Model: Panels.Find(d.VendorID, d.ProductID))).Where(d => d.Model != null).Select(d => (d.Device, d.Model!));

    public IReadOnlyList<Unit> Units() => [.. Mine().Select(m => new Unit(Containers.KeyOf(m.Device.DevicePath), m.Model.Name)).DistinctBy(u => u.Key)];
    public IBoxLink? Open(out string problem)
    {
        problem = "";
        return null;
    }

    /// <summary>Ordinary keys and mice belong to Windows. The keys of X-keys are in the part that is called a consumer control, and their other parts only send what a program tells them to.</summary>
    internal static bool IsWanted(PanelModel model, uint usage) => usage is not (0x0001_0006 or 0x0001_0002) && (model.MostKind == 0 || usage == 0x000C_0001);

    public IBoxLink? Open(string key, out string problem)
    {
        problem = "";
        var mine = Mine().Where(m => Containers.KeyOf(m.Device.DevicePath) == key).ToList();
        if (mine.Count == 0) return null;
        var model = mine[0].Model;
        var parts = new List<(HidStream, Func<byte[], IReadOnlyList<BoxValue>>)>();
        foreach (var (d, _) in mine)
            try
            {
                ReportDescriptor? about = null;
                // Some descriptions can't be put together from what Windows tells. The places of the keys are known without them.
                try { about = d.GetReportDescriptor(); }
                catch (NotSupportedException) when (model.Way == PanelWay.Bits) { }
                uint? usage = about?.DeviceItems.SelectMany(i => i.Usages.GetAllValues()).FirstOrDefault();
                if (_described.Add(d.DevicePath)) Log.Device($"Found {d.VendorID:X4}:{d.ProductID:X4}, version {d.ReleaseNumberBcd:X4}, usage {usage:X8}, in {d.GetMaxInputReportLength()}, out {d.GetMaxOutputReportLength()}, feature {d.GetMaxFeatureReportLength()}");
                if (usage is { } u && !IsWanted(model, u) || d.GetMaxInputReportLength() < model.Length || !d.TryOpen(out HidStream s)) continue;
                parts.Add((s, model.Way == PanelWay.Described ? new BoxReader(about!).Read : new PanelReader(model).Read));
            }
            catch (Exception e) { Log.Once($"Skipped {d.DevicePath}: {e.Message}"); }
        if (parts.Count > 0) return new HidPanelLink(Sticks.Code(model.Vendor, mine[0].Device.ProductID), parts);
        problem = $"The {model.Name} is there, but it can't be opened. Quit its own software, unplug it and plug it back in.";
        return null;
    }
}

/// <summary>A command goes only to the part of the device that has a report with its number.</summary>
sealed class HidPanelLink(int product, List<(HidStream, Func<byte[], IReadOnlyList<BoxValue>>)> parts) : HidBoxLink(product, parts), IPanelLink
{
    HidStream For(ReportType type, byte number) => Streams.FirstOrDefault(s => Has(s.Device, type, number)) ?? throw new IOException($"It has no report {number} for this.");

    /// <summary>A part that can't tell its reports gets no commands.</summary>
    static bool Has(HidDevice d, ReportType type, byte number)
    {
        try { return d.GetReportDescriptor().TryGetReport(type, number, out _); }
        catch (NotSupportedException) { return false; }
    }

    static byte[] Full(byte[] report, int length) => report.Length < length ? [.. report, .. new byte[length - report.Length]] : report;

    public override void Write(byte[] report)
    {
        var s = For(ReportType.Output, report[0]);
        s.Write(Full(report, s.Device.GetMaxOutputReportLength()));
    }

    public void SetFeature(byte[] report)
    {
        var s = For(ReportType.Feature, report[0]);
        s.SetFeature(Full(report, s.Device.GetMaxFeatureReportLength()));
    }
}

/// <summary>What a part of a device is by its own description, such as a joystick or a keyboard.</summary>
static class HidUsage
{
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, uint> Known = new();

    /// <summary>Null when it can't be read now.</summary>
    public static uint? Of(HidDevice d)
    {
        if (Known.TryGetValue(d.DevicePath, out uint known)) return known;
        try { return Known[d.DevicePath] = d.GetReportDescriptor().DeviceItems.SelectMany(i => i.Usages.GetAllValues()).FirstOrDefault(); }
        catch (Exception e)
        {
            Log.Once($"No description of {d.DevicePath}: {e.Message}");
            return null;
        }
    }

    /// <summary>Windows marks the ones that it shows as Xbox controllers. Those are read through XInput.</summary>
    public static bool IsXbox(HidDevice d) => IsXbox(d.DevicePath);
    public static bool IsXbox(string path) => path.Contains("&ig_", StringComparison.OrdinalIgnoreCase);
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
