using DeviceMacro.Core;
using HidSharp;

namespace DeviceMacro.App;

/// <summary>Finds a Stream Deck with the HID support built into Windows.</summary>
public sealed class HidDeckFinder : IDeckFinder
{
    readonly Seen _described = new();

    static IEnumerable<HidDevice> Devices() => new[] { DeckModel.Vendor, DeckModel.Corsair, DeckModel.Ajazz, DeckModel.Mirabox }.SelectMany(v => DeviceList.Local.GetHidDevices(v))
        .Where(d => DeckModel.Find(d.VendorID, d.ProductID) is { } m && (d.VendorID == DeckModel.Vendor || d.GetMaxOutputReportLength() >= (m.IsDock ? 513 : 1024)));

    public IReadOnlyList<Unit> Units() => Containers.Units(Devices(), d => DeckModel.Find(d.ProductID)!.Name);
    public IDeckLink? Open(out string problem) => Open(null, out problem);

    public IDeckLink? Open(string? key, out string problem)
    {
        problem = "";
        // The part that takes the images also reports the keys.
        foreach (var d in Devices().Where(d => key == null || Containers.KeyOf(d.DevicePath) == key).OrderByDescending(d => d.GetMaxOutputReportLength()))
        {
            if (_described.Add(d.DevicePath))
                Log.Device($"Found Stream Deck {d.ProductID:X4}, in {d.GetMaxInputReportLength()}, out {d.GetMaxOutputReportLength()}, feature {d.GetMaxFeatureReportLength()}");
            if (d.TryOpen(out HidStream s)) return new HidDeckLink(DeckModel.Find(d.ProductID)!, s, d.GetMaxOutputReportLength(), d.GetMaxFeatureReportLength());
            problem = "The Stream Deck is there, but another program keeps it. Quit the Stream Deck app of Elgato, iCUE and Stream Dock, and press Reconnect.";
        }
        return null;
    }
}

public sealed class HidDeckLink(DeckModel model, HidStream stream, int output, int feature) : IDeckLink
{
    volatile bool _closed, _lost;

    public DeckModel Model => model;
    public bool Present => !_lost;
    public event Action<byte[]>? Report;

    public void Start()
    {
        stream.ReadTimeout = Timeout.Infinite;
        stream.WriteTimeout = 2000;
        new Thread(ReadLoop) { IsBackground = true, Name = "Stream Deck reports" }.Start();
    }

    void ReadLoop()
    {
        while (!_closed)
        {
            byte[] report;
            try { report = stream.Read(); }
            catch (TimeoutException) { continue; }
            catch (Exception e)
            {
                if (!_closed) Log.Write($"Reading the Stream Deck stopped: {e.Message}");
                _lost = true;
                return;
            }
            Report?.Invoke(report);
        }
    }

    /// <summary>Windows only takes reports of the full length.</summary>
    static byte[] Full(byte[] message, int length)
    {
        if (message.Length < length) Array.Resize(ref message, length);
        return message;
    }

    public void Write(byte[] message) => stream.Write(Full(message, output));
    public void SetFeature(byte[] message) => stream.SetFeature(Full(message, feature));

    public void Dispose()
    {
        _closed = true;
        stream.Dispose();
    }
}
