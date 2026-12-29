using DeviceMacro.Core;
using HidSharp;

namespace DeviceMacro.App;

/// <summary>Finds the base station of an Arctis Nova Pro Wireless with the HID support built into Windows.</summary>
public sealed class HidHeadsetFinder : IHeadsetFinder
{
    readonly HashSet<string> _described = [];

    public IHeadsetLink? Open(out string problem)
    {
        problem = "";
        var mine = DeviceList.Local.GetHidDevices(NovaPro.VendorId).Where(d => NovaPro.Is(d.ProductID)).ToList();
        if (mine.Count == 0) return null;
        var own = new List<(HidDevice Device, int Page)>();
        foreach (var d in mine)
        {
            int page = HidKeyboardFinder.UsagePage(d);
            if (_described.Add(d.DevicePath)) Log.Write($"Found headset {d.ProductID:X4}, page {page:X4}, in {d.GetMaxInputReportLength()}, out {d.GetMaxOutputReportLength()}, {Part(d.DevicePath)}");
            // The other pages are the media keys and such, which Windows needs.
            if (page >= 0xFF00) own.Add((d, page));
        }
        // The commands are on interface 4, so it is asked first.
        var streams = new List<(HidStream Stream, int Output)>();
        foreach (var (d, _) in own.OrderByDescending(x => Part(x.Device.DevicePath).StartsWith("mi_04")))
            if (d.TryOpen(out HidStream s)) streams.Add((s, d.GetMaxOutputReportLength()));
        if (streams.Any(s => s.Output > 1)) return new HidHeadsetLink(streams);
        foreach (var (s, _) in streams) s.Dispose();
        problem = "The headset's base station is there, but its control channel can't be opened. Unplug it and plug it back in.";
        return null;
    }

    /// <summary>Such as "mi_04&amp;col01", from the path that Windows gives.</summary>
    static string Part(string path) => path.ToLowerInvariant() is var p && p.IndexOf("mi_") is >= 0 and var at ? p[at..].Split('#')[0] : "one part";
}

public sealed class HidHeadsetLink : IHeadsetLink
{
    readonly List<(HidStream Stream, int Output)> _streams;
    readonly List<(HidStream Stream, int Output)> _writable;
    volatile bool _closed;

    public string Name => "Arctis Nova Pro Wireless";
    public int Parts => _writable.Count;
    public event Action<byte[]>? Report;
    public event Action? Lost;

    public HidHeadsetLink(List<(HidStream Stream, int Output)> streams) => (_streams, _writable) = (streams, [.. streams.Where(s => s.Output > 1)]);

    public void Start()
    {
        foreach (var (s, _) in _streams)
        {
            s.ReadTimeout = Timeout.Infinite;
            s.WriteTimeout = 1000;
            new Thread(() => ReadLoop(s)) { IsBackground = true, Name = "Headset reports" }.Start();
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
                Log.Write($"Reading the headset stopped: {e.Message}");
                Lost?.Invoke();
                return;
            }
            try { Report?.Invoke(report); }
            catch (Exception e) { Log.Write($"Headset report handling failed: {e}"); }
        }
    }

    public void Write(int part, byte[] report)
    {
        var (stream, length) = _writable[part];
        // Windows wants exactly the length that the device tells.
        var whole = new byte[length];
        report.AsSpan(0, Math.Min(report.Length, length)).CopyTo(whole);
        stream.Write(whole);
    }

    public void Dispose()
    {
        _closed = true;
        foreach (var (s, _) in _streams) s.Dispose();
    }
}
