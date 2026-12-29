namespace DeviceMacro.Core;

/// <summary>
/// Builds and reads the 64-byte packets of the K95 RGB Platinum.
/// Protocol facts come from the ckb-next, OpenRGB and corsair-protocol projects' reverse engineering.
/// </summary>
public static class Protocol
{
    public const int VendorId = 0x1B1C;
    public const int PlatinumPid = 0x1B2D;
    public const int PlatinumSePid = 0x1B82;
    public const int PlatinumXtPid = 0x1B89;
    public const int OldK95Pid = 0x1B11;
    public const int ControlUsagePage = 0xFFC2;

    public const int PacketSize = 64;
    public const int LedCount = 168;
    public const int KeyCount = 152;

    const byte Set = 0x07, Get = 0x0E, Bulk = 0x7F;
    const byte FieldIdent = 0x01, FieldSpecial = 0x04, FieldLighting = 0x05, FieldColor = 0x28, FieldOldColor = 0x27, FieldKeyInput = 0x40;
    const byte Hardware = 0x01, Software = 0x02;

    // How a key reports: as a normal keyboard key, or only to this app.
    const byte ReportAsKeyboard = 0x80, ReportToApp = 0x40;
    const byte ActionBrightness = 1;

    internal static byte[] Packet(params byte[] head)
    {
        var p = new byte[PacketSize];
        head.CopyTo(p, 0);
        return p;
    }

    public static byte[] AskFirmware() => Packet(Get, FieldIdent);
    public static byte[] SpecialKeysSoftware() => Packet(Set, FieldSpecial, Software);
    public static byte[] SpecialKeysHardware() => Packet(Set, FieldSpecial, Hardware);
    public static byte[] LightingSoftware() => Packet(Set, FieldLighting, Software, 0, 0x03);

    /// <summary>
    /// Normal keys stay plain keyboard keys, so typing never passes through this app.
    /// Only G-keys and the profile, brightness and lock keys report here.
    /// </summary>
    public static List<byte[]> SoftwareKeyInput(bool windowsKeyLocked, Func<int, bool>? isAppKey = null) => KeyInput(k =>
        (isAppKey ?? KeyMap.IsAppKey)(k) || (windowsKeyLocked && KeyMap.IsWindowsKey(k)) ? ReportToApp : ReportAsKeyboard);

    /// <summary>
    /// The key setup that iCUE leaves behind when it closes. Leaving the G-keys and the profile key as plain
    /// keyboard keys would stop the keyboard's own macros and profile key until it is unplugged.
    /// </summary>
    public static List<byte[]> HardwareKeyInput() => KeyInput(k =>
        (byte)(ReportAsKeyboard | ReportToApp | (k == KeyMap.BrightnessKey ? ActionBrightness : 0)));

    static List<byte[]> KeyInput(Func<int, byte> mode)
    {
        var packets = new List<byte[]>();
        for (int k = 0; k < KeyCount;)
        {
            var p = Packet(Set, FieldKeyInput);
            int pairs = 0;
            for (; pairs < 30 && k < KeyCount; pairs++, k++)
            {
                p[4 + pairs * 2] = (byte)k;
                p[5 + pairs * 2] = mode(k);
            }
            p[2] = (byte)pairs;
            packets.Add(p);
        }
        return packets;
    }

    /// <summary>Colors are sent one channel at a time: three data packets, then a commit.</summary>
    public static List<byte[]> Colors(ReadOnlySpan<Rgb> leds)
    {
        if (leds.Length != LedCount) throw new ArgumentException($"Expected {LedCount} LEDs", nameof(leds));
        var packets = new List<byte[]>(12);
        for (int channel = 0; channel < 3; channel++)
        {
            for (int part = 0; part < 3; part++)
            {
                int size = part == 2 ? 48 : 60;
                var p = Packet(Bulk, (byte)(part + 1), (byte)size);
                for (int i = 0; i < size; i++)
                {
                    var c = leds[part * 60 + i];
                    p[4 + i] = channel switch { 0 => c.R, 1 => c.G, _ => c.B };
                }
                packets.Add(p);
            }
            packets.Add(Packet(Set, FieldColor, (byte)(channel + 1), 3, (byte)(channel == 2 ? 2 : 1)));
        }
        return packets;
    }

    /// <summary>The older K95 RGB takes 512 colors: three bits for each channel, upside down, two lights in each byte.</summary>
    public static List<byte[]> OldColors(ReadOnlySpan<Rgb> leds)
    {
        const int lights = 144;
        var all = new byte[3 * lights / 2];
        for (int i = 0; i < lights; i++)
            for (int channel = 0; channel < 3; channel++)
            {
                var c = leds[i];
                int level = 7 - (channel switch { 0 => c.R, 1 => c.G, _ => c.B } >> 5);
                all[channel * lights / 2 + i / 2] |= (byte)(i % 2 == 0 ? level : level << 4);
            }
        var packets = new List<byte[]>(5);
        for (int at = 0; at < all.Length; at += 60)
        {
            int size = Math.Min(60, all.Length - at);
            packets.Add(Packet([Bulk, (byte)(at / 60 + 1), (byte)size, 0, .. all.AsSpan(at, size)]));
        }
        packets.Add(Packet(Set, FieldOldColor, 0, 0, 0xD8));
        return packets;
    }

    /// <summary>Drops the empty report id that Windows puts in front of unnumbered reports.</summary>
    internal static ReadOnlySpan<byte> Body(ReadOnlySpan<byte> report) =>
        report.Length > 1 && report[0] == 0 ? report[1..] : report;

    /// <summary>True for an answer to a question, as opposed to a key press.</summary>
    public static bool IsReply(ReadOnlySpan<byte> report) => Body(report) is [Get, ..];

    /// <summary>Reads a key report into the set of app keys now held. False if it is another kind of report.</summary>
    public static bool TryReadKeys(ReadOnlySpan<byte> report, HashSet<int> held)
    {
        var b = Body(report);
        if (b.Length < 1 + KeyCount / 8 || b[0] != 0x03) return false;
        held.Clear();
        for (int k = 0; k < KeyCount; k++)
            if ((b[1 + k / 8] >> (k % 8) & 1) != 0) held.Add(k);
        return true;
    }

    public static bool TryReadFirmware(ReadOnlySpan<byte> report, out FirmwareInfo info)
    {
        info = default;
        var b = Body(report);
        if (b.Length < 24 || b[0] != Get || b[1] != FieldIdent) return false;
        info = new FirmwareInfo($"{b[9]:X}.{b[8]:X2}", b[23] == 1);
        return true;
    }
}

public readonly record struct FirmwareInfo(string Version, bool IsIso);

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static readonly Rgb Black = default;

    public Rgb Scale(double f)
    {
        f = Math.Clamp(f, 0, 1);
        return new((byte)Math.Round(R * f), (byte)Math.Round(G * f), (byte)Math.Round(B * f));
    }

    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

    public static bool TryParse(string? s, out Rgb c)
    {
        c = default;
        s = s?.Trim().TrimStart('#');
        if (s?.Length != 6 || !int.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out int v)) return false;
        c = new((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    public static Rgb FromHue(double hue)
    {
        hue = (hue % 1 + 1) % 1 * 6;
        double x = 1 - Math.Abs(hue % 2 - 1);
        var (r, g, b) = (int)hue switch
        {
            0 => (1.0, x, 0.0), 1 => (x, 1.0, 0.0), 2 => (0.0, 1.0, x),
            3 => (0.0, x, 1.0), 4 => (x, 0.0, 1.0), _ => (1.0, 0.0, x)
        };
        return new((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
    }
}
