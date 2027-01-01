using DeviceMacro.Core;
using HidSharp;

namespace DeviceMacro.App;

/// <summary>Finds a Razer, SteelSeries or ASUS mouse whose buttons can be told to send keys.</summary>
public sealed class HidKeyMouseFinder : IKeyMouseFinder
{
    readonly Seen _described = new();

    public IRazerLink? Open(out KeyMouseModel? model, out string problem)
    {
        (model, problem) = (null, "");
        var mine = DeviceList.Local.GetHidDevices().Select(d => (Device: d, Model: KeyMouse.ByProduct(d.VendorID, d.ProductID))).Where(x => x.Model != null)
            .GroupBy(x => (x.Model, x.Device.ProductID)).OrderBy(g => Array.IndexOf(KeyMouse.Models, g.Key.Model)).ThenBy(g => g.Key.Model!.IsWireless(g.Key.ProductID));
        foreach (var g in mine)
        {
            var known = g.Key.Model!;
            if (g.Select(x => x.Device).FirstOrDefault(d => Fits(d, known)) is { } channel && Open(channel, known) is { } link)
            {
                model = known;
                return link;
            }
            problem = $"The {known.Name} is there, but its control channel can't be opened. Close its own software, unplug it and plug it back in.";
        }
        return null;
    }

    static IRazerLink? Open(HidDevice d, KeyMouseModel model) => model.Way == KeyMouseWay.Razer ? NagaLink.TryOpen(d) : d.TryOpen(out HidStream s) ? new ReportLink(s) : null;

    bool Fits(HidDevice d, KeyMouseModel model)
    {
        try
        {
            int size = model.Way == KeyMouseWay.Razer ? d.GetMaxFeatureReportLength() : d.GetMaxOutputReportLength();
            if (_described.Add(d.DevicePath)) Log.Device($"Found {d.VendorID:X4}:{d.ProductID:X4}, page {HidKeyboardFinder.UsagePage(d):X4}, in {d.GetMaxInputReportLength()}, out {d.GetMaxOutputReportLength()}, feature {d.GetMaxFeatureReportLength()}, {d.DevicePath}");
            if (model.Part >= 0 && !d.DevicePath.Contains($"mi_{model.Part:X2}", StringComparison.OrdinalIgnoreCase)) return false;
            // The report has its number in front.
            return model.Way == KeyMouseWay.Razer ? size == Naga.Length + 1 : size >= 65 && (model.Way == KeyMouseWay.SteelSeries || d.GetMaxInputReportLength() >= 65 && HidKeyboardFinder.UsagePage(d) >= 0xFF00);
        }
        catch (Exception e)
        {
            Log.Once($"Skipped {d.DevicePath}: {e.Message}");
            return false;
        }
    }

    /// <summary>A channel that takes commands and answers in ordinary reports.</summary>
    sealed class ReportLink : IRazerLink
    {
        readonly HidStream _stream;
        readonly HidDevice _device;

        public ReportLink(HidStream stream)
        {
            (_stream, _device) = (stream, stream.Device);
            (_stream.ReadTimeout, _stream.WriteTimeout) = (250, 1000);
        }

        public int Product => _device.ProductID;
        public bool Present => DeviceList.Local.GetHidDevices(_device.VendorID, _device.ProductID).Any(d => d.DevicePath == _device.DevicePath);

        public void Send(byte[] command)
        {
            var report = new byte[_device.GetMaxOutputReportLength()];
            command.CopyTo(report, 1);
            _stream.Write(report);
            // rivalcfg waits as long after each one.
            Thread.Sleep(50);
        }

        public byte[] Receive()
        {
            try { return _stream.Read()[1..]; }
            catch (TimeoutException) { return []; }
        }

        public void Dispose() => _stream.Dispose();
    }
}
