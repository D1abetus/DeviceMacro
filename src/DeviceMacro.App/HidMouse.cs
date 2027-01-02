using DeviceMacro.Core;
using HidSharp;

namespace DeviceMacro.App;

/// <summary>Finds a G502, G900 or G PRO Wireless on its cable or behind a LIGHTSPEED receiver, with the HID support built into Windows.</summary>
public sealed class HidMouseFinder() : LightspeedFinder(G502X.IsCable, "mouse");

/// <summary>Finds a G915, G913 or G815 on its cable or behind a LIGHTSPEED receiver.</summary>
public sealed class HidLogiKeysFinder() : LightspeedFinder(LogiKeys.IsCable, "keyboard");

/// <summary>Finds the receivers that an M705 can be behind.</summary>
public sealed class HidMarathonFinder() : LightspeedFinder(_ => false, "mouse", id => MxMaster4.IsUnifying(id) || id == NanoReceiver)
{
    const int NanoReceiver = 0xC52F;
}

/// <summary>Finds the receiver that is built into the Powerplay mat.</summary>
public sealed class HidPowerplayFinder() : LightspeedFinder(_ => false, "mat", id => id == Powerplay.Product);

public abstract class LightspeedFinder(Func<int, bool> isCable, string what, Func<int, bool>? isReceiver = null) : IMouseFinder
{
    internal const int Logitech = 0x046D;
    readonly Func<int, bool> IsReceiver = isReceiver ?? G502X.IsReceiver;
    readonly Seen _described = new();

    static IEnumerable<HidDevice> Devices() => DeviceList.Local.GetHidDevices(Logitech);

    public IReadOnlyCollection<(int Product, string Plug)>? Look() => Devices().Where(d => isCable(d.ProductID) || IsReceiver(d.ProductID)).Select(d => (d.ProductID, Containers.PlugOf(d.DevicePath))).Distinct().ToList();

    public bool CablePresent => Devices().Any(d => isCable(d.ProductID));

    public IReadOnlyList<IHidppLink> Open(out string problem)
    {
        problem = "";
        var links = new List<IHidppLink>();
        // Two connected receivers can be the same model, so the USB plug tells them apart.
        var groups = Devices().Where(d => isCable(d.ProductID) || IsReceiver(d.ProductID))
            .GroupBy(d => (d.ProductID, Plug: Containers.PlugOf(d.DevicePath)))
            .OrderBy(g => IsReceiver(g.Key.ProductID));
        foreach (var g in groups)
        {
            bool receiver = IsReceiver(g.Key.ProductID);
            var (brief, full, _) = OpenChannel(g, page => page == 0xFF00, _described);
            if (full != null) links.Add(new HidMouseLink(brief, full, receiver, g.Key.ProductID, g.Key.Plug));
            else
            {
                brief?.Dispose();
                if (!receiver) problem = $"The {what} is there, but its control channel can't be opened. Unplug it and plug it back in.";
            }
        }
        return links;
    }

    /// <summary>Opens the parts of one device that carry its short and its long messages. Seen tells whether there is any such part.</summary>
    internal static (HidStream? Brief, HidStream? Full, bool Seen) OpenChannel(IEnumerable<HidDevice> parts, Func<int, bool> isChannel, Seen described)
    {
        HidStream? brief = null, full = null;
        bool seen = false;
        foreach (var d in parts)
        {
            int page = HidKeyboardFinder.UsagePage(d), output = d.GetMaxOutputReportLength();
            if (described.Add(d.DevicePath)) Log.Device($"Found {d.ProductID:X4}, page {page:X4}, in {d.GetMaxInputReportLength()}, out {output}");
            if (!isChannel(page)) continue;
            seen = true;
            if (output == HidppChannel.ShortLength && brief == null && d.TryOpen(out HidStream a)) brief = a;
            else if (output == HidppChannel.LongLength && full == null && d.TryOpen(out HidStream b)) full = b;
        }
        return (brief, full, seen);
    }

    /// <summary>
    /// Windows gives each part of a device its own path, such as "hid#vid_046d&amp;pid_c547&amp;mi_02&amp;col01#8&amp;1a2b3c&amp;0&amp;0000#{...}".
    /// Only the last number of the middle part differs between the parts of one plug.
    /// </summary>
    public static string Plug(string path)
    {
        var parts = path.Split('#');
        if (parts.Length < 3) return "";
        string id = parts[2];
        int cut = id.LastIndexOf('&');
        return cut < 0 ? id : id[..cut];
    }
}

/// <summary>Finds an MX Master on Bluetooth or behind a receiver.</summary>
public sealed class HidMxFinder : IMouseFinder
{
    // Over Bluetooth the same messages are on a page of their own, and only the long kind.
    const int ReceiverPage = 0xFF00, BluetoothPage = 0xFF43;
    readonly Seen _described = new();

    static IEnumerable<HidDevice> Devices() => DeviceList.Local.GetHidDevices(LightspeedFinder.Logitech).Where(d => MxMaster4.IsBluetooth(d.ProductID) || MxMaster4.IsReceiver(d.ProductID));

    public IReadOnlyCollection<(int Product, string Plug)>? Look() => Devices().Select(d => (d.ProductID, Containers.PlugOf(d.DevicePath))).Distinct().ToList();

    /// <summary>Its cable carries no data.</summary>
    public bool CablePresent => false;

    public IReadOnlyList<IHidppLink> Open(out string problem)
    {
        problem = "";
        var links = new List<IHidppLink>();
        var groups = Devices()
            .GroupBy(d => (d.ProductID, Plug: Containers.PlugOf(d.DevicePath))).OrderBy(g => MxMaster4.IsReceiver(g.Key.ProductID));
        foreach (var g in groups)
        {
            bool receiver = MxMaster4.IsReceiver(g.Key.ProductID);
            var (brief, full, seen) = LightspeedFinder.OpenChannel(g, page => page is ReceiverPage or BluetoothPage, _described);
            if (full != null) links.Add(new HidMouseLink(brief, full, receiver, g.Key.ProductID, g.Key.Plug));
            else
            {
                brief?.Dispose();
                if (!receiver && seen) problem = "The MX Master is there, but its control channel can't be opened. Switch the mouse off and on.";
            }
        }
        return links;
    }
}

public sealed class HidMouseLink(HidStream? brief, HidStream full, bool receiver, int product, string plug) : IHidppLink
{
    public string Plug => plug;
    public int Product => product;
    volatile bool _closed;

    public bool IsReceiver => receiver;
    public event Action<byte[]>? Report;
    public event Action? Lost;

    public void Start()
    {
        foreach (var s in new[] { brief, full }.OfType<HidStream>())
        {
            s.ReadTimeout = Timeout.Infinite;
            s.WriteTimeout = 1000;
            new Thread(() => ReadLoop(s)) { IsBackground = true, Name = "Mouse reports" }.Start();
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
                Log.Write($"Reading the mouse stopped: {e.Message}");
                Lost?.Invoke();
                return;
            }
            try { Report?.Invoke(report); }
            catch (Exception e) { Log.Write($"Mouse report handling failed: {e}"); }
        }
    }

    public void Write(byte[] report)
    {
        if (report[0] == HidppChannel.Long) full.Write(report);
        else (brief ?? throw new HidppException("The receiver has no short channel.", false)).Write(report);
    }

    public void Dispose()
    {
        _closed = true;
        brief?.Dispose();
        full.Dispose();
    }
}

public sealed record ConnectedDevice(string Name, string Code, bool Supported, bool Tested = false)
{
    /// <summary>A keyboard, mouse or game controller, and not for example a screen or an uninterruptible power supply.</summary>
    public bool Input { get; init; } = true;
    /// <summary>By which it is known again. All MIDI devices have the same code.</summary>
    public string Key => Code == "MIDI" ? $"{Code} {Name}" : Code;
    public bool IsLogitech => Code.StartsWith("046D:");
}

/// <param name="Here">This is the model that the state of the page is about.</param>
public sealed record SupportedModel(string Name, string Support, bool Here = true);

/// <summary>Lists the keyboards, mice and similar devices that Windows has connected.</summary>
public static class DeviceScan
{
    public static bool IsSupported(int vendor, int product) =>
        vendor == Protocol.VendorId && (product is Protocol.PlatinumPid or Protocol.PlatinumSePid or Protocol.OldK95Pid || Scimitar.Products.Contains(product) || Bragi.Find(product) != null) || vendor == 0x046D && (G502X.IsCable(product) || MxMaster4.IsBluetooth(product) || LogiKeys.IsCable(product) || product == Powerplay.Product)
        || vendor == Naga.Vendor && (product is Naga.Cable or Naga.Wireless or BlackWidow.Product)
        || KeyMouse.ByProduct(vendor, product) != null
        || DeckModel.Find(vendor, product) != null
        || vendor == G27.Vendor && product == G27.Full || vendor == SideWinder.Vendor && product == SideWinder.X4
        || Controllers.KindOf(vendor, product) != null || vendor == Controllers.Microsoft && XboxControllers.Contains(product) || LikeXbox.Contains((vendor, product))
        || Sticks.Find(vendor, product) != null || Panels.Find(vendor, product) != null
        || vendor == NovaPro.VendorId && NovaPro.Is(product);

    /// <summary>Xbox 360, One, Elite and Series controllers, on the cable, with an adapter and over Bluetooth. Others that work like them are found through Windows, whatever their number is.</summary>
    static readonly int[] XboxControllers = [0x028E, 0x028F, 0x0291, 0x0719, 0x02A1, 0x02D1, 0x02DD, 0x02E0, 0x02E3, 0x02EA, 0x02FD, 0x02FF, 0x0B00, 0x0B05, 0x0B12, 0x0B13, 0x0B20, 0x0B21, 0x0B22];

    /// <summary>Some that work like Xbox controllers in Windows and keep a number of their own, from the Linux kernel (xpad) and SDL.</summary>
    static readonly (int, int)[] LikeXbox =
    [
        // Logitech F310 and F710 with their switch on X, Razer Wolverine V3 Pro, Turtle Beach Stealth Ultra, GameSir Super Nova, and the X mode of 8BitDo.
        (0x046D, 0xC21D), (0x046D, 0xC21F), (0x1532, 0x0A3F), (0x1532, 0x0A57), (0x1532, 0x0A59), (0x10F5, 0x7070), (0x10F5, 0x7073), (0x3537, 0x103E),
        (0x2DC8, 0x3106), (0x2DC8, 0x3109), (0x2DC8, 0x310B)
    ];

    /// <summary>Tried on a real device. The others are made from their protocol and tested only against imitations.</summary>
    public static bool IsTested(int vendor, int product) =>
        vendor == Protocol.VendorId && product == Protocol.PlatinumPid || vendor == LightspeedFinder.Logitech && (product == G502X.PlusCable || product == G502X.Lightspeed.Cable)
        || vendor == DeckModel.Vendor && DeckModel.Find(product) == DeckModel.Xl || vendor == SideWinder.Vendor && product == SideWinder.X4
        // Not the number of the simple mode, because other old wheels have it too.
        || vendor == G27.Vendor && product == G27.Full
        // The first Steam Controller, through its receiver.
        || vendor == Controllers.Valve && product == 0x1142;

    public static string Support(bool tested) => tested ? "Supported, tested" : "Supported, not tested";

    /// <summary>A receiver is not a device of its own: what matters is the mouse behind it.</summary>
    public static IReadOnlyList<ConnectedDevice> List() =>
        // A Launchpad is a MIDI device, so it is not among the others.
        [.. MidiLaunchpadFinder.Names().Select(n => new ConnectedDevice($"Novation {n}", "MIDI", true, n == LaunchpadModel.MiniMk3.Name)), .. HidDevices()];

    static IEnumerable<ConnectedDevice> HidDevices() =>
        DeviceList.Local.GetHidDevices().GroupBy(d => (d.VendorID, d.ProductID)).Select(g =>
        {
            string name = g.Select(d => Read(d.GetProductName)).FirstOrDefault(n => n.Length > 0) ?? "Unnamed device";
            string maker = g.Select(d => Read(d.GetManufacturer)).FirstOrDefault(n => n.Length > 0) ?? "";
            if (maker.Length > 0 && !name.Contains(maker, StringComparison.OrdinalIgnoreCase)) name = $"{maker} {name}";
            return new ConnectedDevice(name, $"{g.Key.VendorID:X4}:{g.Key.ProductID:X4}", IsSupported(g.Key.VendorID, g.Key.ProductID) || g.Any(HidViaFinder.IsKeyboard) || Sticks.Find(g.Key.VendorID, g.Key.ProductID, name) != null, IsTested(g.Key.VendorID, g.Key.ProductID)) { Input = g.Any(IsInput) };
        }).OrderByDescending(d => d.Supported).ThenBy(d => d.Name);

    /// <summary>By what the device tells Windows: mouse, joystick, game controller, keyboard or one with many axes.</summary>
    static bool IsInput(HidDevice d)
    {
        try { return d.GetReportDescriptor().DeviceItems.Any(i => i.Usages.GetAllValues().Any(u => u is 0x10002 or 0x10004 or 0x10005 or 0x10006 or 0x10008)); }
        catch (Exception) { return false; } // as with the names
    }

    static string Read(Func<string> what)
    {
        try { return what()?.Trim() ?? ""; }
        catch (Exception) { return ""; } // Many devices have no name, and each driver fails in its own way.
    }
}
