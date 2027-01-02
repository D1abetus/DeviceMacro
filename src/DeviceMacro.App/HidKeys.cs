using System.Collections.Concurrent;
using DeviceMacro.Core;
using HidSharp;

namespace DeviceMacro.App;

/// <summary>Finds Corsair's newer keyboards, which take commands on one part and tell their keys on the next.</summary>
public sealed class HidBragiFinder : IBoxFinder
{
    readonly Seen _described = new();

    static IEnumerable<HidDevice> Devices() => DeviceList.Local.GetHidDevices(Protocol.VendorId).Where(d => Bragi.Find(d.ProductID) != null);

    public IReadOnlyList<Unit> Units() => Containers.Units(Devices(), d => Bragi.Find(d.ProductID)!.Name);
    public IBoxLink? Open(out string problem) => Open(null, out problem);

    public IBoxLink? Open(string? key, out string problem)
    {
        problem = "";
        var mine = Devices().Where(d => key == null || Containers.KeyOf(d.DevicePath) == key).ToList();
        if (mine.Count == 0) return null;
        foreach (var d in mine)
            if (_described.Add(d.DevicePath)) Log.Device($"Found {d.ProductID:X4}, {Part(d)}, page {CorsairFinder.UsagePage(d):X4}, in {d.GetMaxInputReportLength()}, out {d.GetMaxOutputReportLength()}");
        var model = Bragi.Find(mine[0].ProductID)!;
        var commands = mine.Where(d => IsPart(d, model.Commands)).MaxBy(d => d.GetMaxOutputReportLength());
        var keys = mine.Where(d => IsPart(d, model.Commands + 1)).MaxBy(d => d.GetMaxInputReportLength());
        problem = $"The {model.Name} is there, but its control channel is missing. Unplug it and plug it back in.";
        // Only a part of the known size gets commands.
        if (commands == null || keys == null || commands.GetMaxOutputReportLength() < model.Packet) return null;
        problem = "Another program is holding the Corsair keyboard. Close iCUE and other RGB software.";
        if (!commands.TryOpen(out HidStream talk)) return null;
        if (!keys.TryOpen(out HidStream hear))
        {
            talk.Dispose();
            return null;
        }
        problem = "";
        return new HidAskLink(commands, model.Name, talk, [(hear, r => Bragi.Values(model, r.AsSpan(1)))]);
    }

    static bool IsPart(HidDevice d, int number) => Part(d) == $"mi_{number:00}" && CorsairFinder.UsagePage(d) >= 0xFF00;

    /// <summary>Which USB interface it is, such as "mi_01".</summary>
    internal static string Part(HidDevice d) => d.DevicePath.IndexOf("mi_", StringComparison.OrdinalIgnoreCase) is >= 0 and var at && at + 5 <= d.DevicePath.Length ? d.DevicePath.Substring(at, 5).ToLowerInvariant() : "";
}

/// <summary>Finds keyboards that the VIA program can change.</summary>
public sealed class HidViaFinder : IBoxFinder
{
    readonly Seen _described = new();

    static IEnumerable<HidDevice> Devices() => new[] { Via.Keychron, Via.Lemokey, Via.Gmmk }.SelectMany(v => DeviceList.Local.GetHidDevices(v)).Where(IsKeyboard);

    /// <summary>Mice and receivers of the same maker have no such part, so only those with it are asked anything.</summary>
    public static bool IsKeyboard(HidDevice d)
    {
        if (d.VendorID is not (Via.Keychron or Via.Lemokey) && (d.VendorID, d.ProductID) != (Via.Gmmk, Via.GmmkNumpad)) return false;
        try { return d.GetMaxOutputReportLength() == Via.Length + 1 && d.GetMaxInputReportLength() == Via.Length + 1 && CorsairFinder.UsagePage(d) == Via.UsagePage; }
        catch (Exception e)
        {
            Log.Once($"Skipped {d.DevicePath}: {e.Message}");
            return false;
        }
    }

    public IReadOnlyList<Unit> Units() => [];
    public IBoxLink? Open(string? key, out string problem) => Open(out problem);

    public IBoxLink? Open(out string problem)
    {
        problem = "";
        foreach (var d in Devices().OrderBy(d => d.DevicePath))
        {
            string name = NameOf(d);
            if (_described.Add(d.DevicePath)) Log.Device($"Found {d.VendorID:X4}:{d.ProductID:X4}, {name}, with VIA");
            if (d.TryOpen(out HidStream s)) return new HidAskLink(d, name, s, []);
            problem = $"The {name} is there, but another program keeps it. Close VIA and Keychron Launcher.";
        }
        return null;
    }

    static string NameOf(HidDevice d)
    {
        try { if (d.GetProductName() is { Length: > 0 } name) return name.Trim(); }
        catch (Exception e) { Log.Once($"No name for {d.DevicePath}: {e.Message}"); }
        return d.VendorID == Via.Lemokey ? "Lemokey" : d.VendorID == Via.Gmmk ? "GMMK Numpad" : "Keychron";
    }
}

/// <summary>A device that answers commands on one part, and may tell about its keys on others.</summary>
public sealed class HidAskLink(HidDevice device, string name, HidStream talk, List<(HidStream Stream, Func<byte[], IReadOnlyList<BoxValue>> Read)> parts) : IAskLink
{
    const int AnswerMs = 500;
    readonly BlockingCollection<byte[]> _answers = new(new ConcurrentQueue<byte[]>(), 64);
    readonly int _length = device.GetMaxOutputReportLength();
    readonly Lock _one = new();
    volatile bool _closed;
    bool _hears;

    public int Product => device.ProductID;
    public string Name => name;
    public event Action<IReadOnlyList<BoxValue>>? Report;
    public event Action? Lost;

    public void Start()
    {
        Hear();
        foreach (var (stream, read) in parts) Follow(stream, r => { if (read(r) is { Count: > 0 } values) Report?.Invoke(values); });
    }

    /// <summary>The sessions ask the keyboard things already before they start to listen to its keys.</summary>
    void Hear()
    {
        lock (_one)
        {
            if (_hears) return;
            _hears = true;
            talk.WriteTimeout = 1000;
            Follow(talk, r => _answers.TryAdd(r[1..]));
        }
    }

    void Follow(HidStream s, Action<byte[]> use)
    {
        s.ReadTimeout = Timeout.Infinite;
        new Thread(() =>
        {
            while (!_closed)
            {
                byte[] report;
                try { report = s.Read(); }
                catch (TimeoutException) { continue; }
                catch (Exception e)
                {
                    if (_closed) return;
                    Log.Write($"Reading {Product:X4} stopped: {e.Message}");
                    Lost?.Invoke();
                    return;
                }
                try { use(report); }
                catch (Exception e) { Log.Write($"Report handling failed: {e}"); }
            }
        }) { IsBackground = true, Name = $"{name} reports" }.Start();
    }

    /// <summary>The next command waits for the answer to this one, because these keyboards lose commands that come too fast.</summary>
    public void Write(byte[] report) => Ask(report);

    public byte[]? Ask(byte[] report)
    {
        Hear();
        // What came by itself or too late is not the answer.
        while (_answers.TryTake(out _)) { }
        if (report.Length < _length) Array.Resize(ref report, _length);
        talk.Write(report);
        return _answers.TryTake(out var answer, AnswerMs) ? answer : null;
    }

    public void Dispose()
    {
        _closed = true;
        talk.Dispose();
        foreach (var (stream, _) in parts) stream.Dispose();
    }
}

/// <summary>Finds a BlackWidow V4 Pro.</summary>
public sealed class HidBlackWidowFinder : IBoxFinder
{
    readonly Seen _described = new();

    static IEnumerable<HidDevice> Devices() => DeviceList.Local.GetHidDevices(Naga.Vendor, BlackWidow.Product);

    public IReadOnlyList<Unit> Units() => Containers.Units(Devices(), _ => BlackWidow.Name);
    public IBoxLink? Open(out string problem) => Open(null, out problem);

    public IBoxLink? Open(string? key, out string problem)
    {
        problem = "";
        var mine = Devices().Where(d => key == null || Containers.KeyOf(d.DevicePath) == key).ToList();
        if (mine.Count == 0) return null;
        NagaLink? control = null;
        var keys = new List<HidStream>();
        // The commands go to the fourth part. Another one of the same size is the second choice.
        foreach (var d in mine.OrderBy(d => HidBragiFinder.Part(d) != "mi_03"))
        {
            try
            {
                if (_described.Add(d.DevicePath)) Log.Device($"Found {d.ProductID:X4}, {HidBragiFinder.Part(d)}, page {CorsairFinder.UsagePage(d):X4}, in {d.GetMaxInputReportLength()}, feature {d.GetMaxFeatureReportLength()}");
                if (control == null && d.GetMaxFeatureReportLength() == Naga.Length + 1) control = NagaLink.TryOpen(d);
                // Windows keeps the ordinary keys and the pointer to itself, so those parts don't open here.
                if (d.GetMaxInputReportLength() > 1 && d.TryOpen(out HidStream s)) keys.Add(s);
            }
            catch (Exception e) { Log.Once($"Skipped {d.DevicePath}: {e.Message}"); }
        }
        if (control != null && keys.Count > 0) return new Link(control, keys);
        control?.Dispose();
        foreach (var s in keys) s.Dispose();
        problem = "The BlackWidow is there, but its control channel can't be opened. Unplug it and plug it back in.";
        return null;
    }

    sealed class Link(NagaLink control, List<HidStream> keys) : IBoxLink, IRazerLink
    {
        readonly HidBoxLink _keys = new(BlackWidow.Product, [.. keys.Select(s => (s, (Func<byte[], IReadOnlyList<BoxValue>>)BlackWidow.Values))]);

        public int Product => BlackWidow.Product;
        public bool Present => control.Present;
        public event Action<IReadOnlyList<BoxValue>>? Report { add => _keys.Report += value; remove => _keys.Report -= value; }
        public event Action? Lost { add => _keys.Lost += value; remove => _keys.Lost -= value; }
        public void Start() => _keys.Start();
        public void Write(byte[] report) => control.Send(report);
        public void Send(byte[] command) => control.Send(command);
        public byte[] Receive() => control.Receive();

        public void Dispose()
        {
            _keys.Dispose();
            control.Dispose();
        }
    }
}
