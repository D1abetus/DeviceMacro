namespace DeviceMacro.Core;

/// <summary>What a Logitech device that is not known here told about itself.</summary>
/// <param name="Known">It is one of the models that DeviceMacro already uses.</param>
/// <param name="Place">Its place behind the receiver, or 0xFF on a cable or Bluetooth.</param>
/// <param name="Features">The numbers of the features that it has, of those that were asked.</param>
public sealed record LogiAnswer(string Name, int Product, bool Known, byte Place, IReadOnlyList<ushort> Features, int Buttons, int? MostDpi)
{
    bool Has(ushort feature) => Features.Contains(feature);
    /// <summary>Its buttons can be tried without changing anything that stays in the device.</summary>
    public bool CanTry => Buttons > 0 || Has(LogiCheck.ButtonSpy) || Has(LogiCheck.GKeys);

    /// <summary>What DeviceMacro could use, in words.</summary>
    public IReadOnlyList<string> Can =>
    [
        .. Has(LogiCheck.GKeys) ? ["G-keys"] : Array.Empty<string>(),
        .. Buttons > 0 ? [$"{Buttons} {(Buttons == 1 ? "button" : "buttons")}"] : Has(LogiCheck.ButtonSpy) ? ["buttons"] : Array.Empty<string>(),
        .. Has(LogiCheck.Speed) ? [MostDpi is { } dpi ? $"speed up to {dpi} DPI" : "speed"] : Array.Empty<string>(),
        .. Has(LogiCheck.OldLights) || Has(LogiCheck.Lights) ? ["lights"] : Array.Empty<string>(),
        .. Has(LogiCheck.Battery) || Has(LogiCheck.OldBattery) || Has(LogiCheck.VoltBattery) ? ["battery"] : Array.Empty<string>()
    ];

    /// <summary>What is needed for adding support for it. It has nothing that tells whose device it is.</summary>
    public string Report => $"{Name}, 046D:{Product:X4}{(Place == HidppChannel.Cable ? "" : $", place {Place} of a receiver")}\nFeatures: {string.Join(" ", Features.Select(f => $"{f:X4}"))}\nButtons that can be used: {Buttons}{(MostDpi is { } dpi ? $"\nFastest: {dpi} DPI" : "")}";
}

/// <summary>
/// Asks a Logitech device what it is and what it has, with the questions of HID++ 2.0 that only read. Nothing is changed in the device.
/// Only for Logitech: the same bytes can mean something else to a device of another maker.
/// </summary>
public static class LogiCheck
{
    internal const ushort ButtonControl = 0x1B04, ButtonSpy = 0x8110, GKeys = 0x8010, Speed = 0x2201, OldLights = 0x8070, Lights = 0x8071, Battery = 0x1004, OldBattery = 0x1000, VoltBattery = 0x1001;
    static readonly ushort[] Asked = [0x0003, 0x0005, Battery, OldBattery, VoltBattery, ButtonControl, 0x1D4B, 0x2121, Speed, GKeys, 0x8020, 0x8060, OldLights, Lights, 0x8080, 0x8081, 0x8100, ButtonSpy];
    const int Divertable = 0x20, Places = 6;
    /// <summary>The left and the right button, which are needed for using the computer.</summary>
    static bool IsMain(int code) => code is 0x50 or 0x51;

    static readonly HidppFamily[] Families = [G502X.Family, MxMaster4.Family, LogiKeys.Family, Marathon.Family];
    static bool IsKnown(int model, string name) => Families.Any(f => model != 0 && f.ByProduct(model) != null || name.Length > 0 && f.ByName(name) != null);

    /// <summary>The devices behind this link that answer. Those that sleep are left out.</summary>
    public static IReadOnlyList<LogiAnswer> Ask(IHidppLink link, int timeoutMs = 500)
    {
        var all = new List<LogiAnswer>();
        foreach (byte place in link.IsReceiver ? Enumerable.Range(1, Places).Select(i => (byte)i) : [HidppChannel.Cable])
        {
            var channel = new HidppChannel(link, place, timeoutMs);
            link.Report += channel.OnReport;
            try
            {
                int model = link.IsReceiver ? channel.PairedModel() ?? channel.BoltModel()?.Model ?? 0 : link.Product;
                // Its own session is using it right now.
                if (IsKnown(model, "")) all.Add(new("", model, true, place, [], 0, null));
                else all.Add(Ask(channel, model, place));
            }
            catch (HidppException) { } // nobody there, asleep, or from before HID++ 2.0
            finally { link.Report -= channel.OnReport; }
        }
        return all;
    }

    static LogiAnswer Ask(HidppChannel device, int model, byte place)
    {
        string name = device.ReadName();
        if (IsKnown(0, name)) return new(name, model, true, place, [], 0, null);
        var features = Asked.Select(f => (Feature: f, Index: device.FeatureIndex(f))).Where(f => f.Index != 0).ToDictionary(f => f.Feature, f => f.Index);
        int buttons = features.TryGetValue(ButtonControl, out byte control) ? Codes(device, control).Count : 0;
        int? dpi = features.TryGetValue(Speed, out byte speed) ? device.MostDpi(speed) : null;
        return new(name.Length > 0 ? name : "Logitech device", model, false, place, [.. features.Keys.Order()], buttons, dpi);
    }

    static List<int> Codes(HidppChannel device, byte feature)
    {
        var codes = new List<int>();
        int count = Math.Min(device.Call(feature, 0)[0], (byte)40);
        for (byte i = 0; i < count; i++)
            if (device.Call(feature, 1, i) is var about && (about[4] & Divertable) != 0 && (about[0] << 8 | about[1]) is var code && !IsMain(code)) codes.Add(code);
        return codes;
    }

    /// <summary>
    /// Lets the buttons report to this app for a while, and tells each press. Only for a press of the person: meanwhile those buttons do nothing else.
    /// The device gets them back at the end, and also when it is switched off, because nothing is written to its memory.
    /// </summary>
    public static void Try(IHidppLink link, LogiAnswer who, Action<string> pressed, CancellationToken stop, int timeoutMs = 1000)
    {
        var device = new HidppChannel(link, who.Place, timeoutMs);
        link.Report += device.OnReport;
        byte control = 0, spy = 0, keys = 0;
        var taken = new List<int>();
        int before = 0;
        void OnEvent(byte feature, int number, byte[] data)
        {
            if (number != 0) return;
            if (feature == control && control != 0)
            {
                foreach (int i in new[] { 0, 2, 4, 6 })
                    if ((data[i] << 8 | data[i + 1]) is not 0 and var code) pressed($"Button {code}");
            }
            else if (feature == spy && spy != 0 || feature == keys && keys != 0)
            {
                int now = feature == spy ? data[0] << 8 | data[1] : data[0];
                for (int bit = 0; bit < 16; bit++)
                    if ((now & ~before & 1 << bit) != 0) pressed($"{(feature == spy ? "Button" : "G")} {bit + 1}".Replace("G ", "G"));
                before = now;
            }
        }
        device.Event += OnEvent;
        try
        {
            if (who.Features.Contains(GKeys))
            {
                keys = device.FeatureIndex(GKeys);
                device.Call(keys, 2, 1);
            }
            else if (who.Features.Contains(ButtonSpy))
            {
                spy = device.FeatureIndex(ButtonSpy);
                device.Call(spy, 1);
            }
            else if (who.Features.Contains(ButtonControl))
            {
                control = device.FeatureIndex(ButtonControl);
                foreach (int code in Codes(device, control))
                {
                    taken.Add(code);
                    device.Call(control, 3, (byte)(code >> 8), (byte)code, 3);
                }
            }
            stop.WaitHandle.WaitOne();
        }
        finally
        {
            // Each on its own, so that one that fails does not leave the others taken.
            void Back(Action act)
            {
                try { act(); }
                catch (Exception e) when (e is HidppException or IOException or ObjectDisposedException) { }
            }
            foreach (int code in taken) Back(() => device.Call(control, 3, (byte)(code >> 8), (byte)code, 2));
            if (spy != 0) Back(() => device.Call(spy, 2));
            if (keys != 0) Back(() => device.Call(keys, 2, 0));
            device.Event -= OnEvent;
            link.Report -= device.OnReport;
        }
    }
}
