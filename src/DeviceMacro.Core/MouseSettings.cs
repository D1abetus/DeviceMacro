namespace DeviceMacro.Core;

public enum MouseLightEffect { Off, Static, Breathing, Cycle }

public sealed class MouseLight
{
    public MouseLightEffect Effect { get; set; } = MouseLightEffect.Static;
    public string Color { get; set; } = "#00A3FF";
    /// <summary>1 to 100, for the moving effects.</summary>
    public int Brightness { get; set; } = 100;
    /// <summary>Seconds for one round of a moving effect.</summary>
    public double Seconds { get; set; } = 5;

    internal void Repair()
    {
        if (!Rgb.TryParse(Color, out _)) Color = "#00A3FF";
        Brightness = Math.Clamp(Brightness, 1, 100);
        Seconds = Math.Clamp(Seconds, 1, 20);
    }

    public MouseLight Copy() => (MouseLight)MemberwiseClone();
}

/// <summary>The mouse's speeds and lights in one profile. Anything that is null stays as the mouse itself has it.</summary>
public sealed class MouseSettings
{
    public const int MostSteps = 5, LeastDpi = 100, MostDpi = 25600;

    /// <summary>The speeds that DPI up and down step through, slowest first.</summary>
    public List<int>? Dpi { get; set; }
    /// <summary>The speed the mouse starts with.</summary>
    public int DpiStart { get; set; } = 800;
    /// <summary>The speed while DPI shift is held.</summary>
    public int DpiShift { get; set; } = 400;
    /// <summary>Milliseconds between two reports. 1 is a thousand times a second.</summary>
    public int? WirelessRate { get; set; }
    public int? CableRate { get; set; }
    public MouseLight? Light { get; set; }

    public bool IsEmpty => Dpi == null && WirelessRate == null && CableRate == null && Light == null;

    internal void Repair()
    {
        if (Dpi != null)
        {
            Dpi = [.. Dpi.Select(d => Math.Clamp(d, LeastDpi, MostDpi)).Distinct().Order().Take(MostSteps)];
            if (Dpi.Count == 0) Dpi = null;
            else if (!Dpi.Contains(DpiStart)) DpiStart = Dpi.MinBy(d => Math.Abs(d - DpiStart));
        }
        DpiShift = Math.Clamp(DpiShift, LeastDpi, MostDpi);
        if (WirelessRate is < 1 or > 8) WirelessRate = null;
        if (CableRate is < 1 or > 8) CableRate = null;
        Light?.Repair();
    }

    public MouseSettings Copy()
    {
        var c = (MouseSettings)MemberwiseClone();
        c.Dpi = Dpi == null ? null : [.. Dpi];
        c.Light = Light?.Copy();
        return c;
    }
}

public sealed partial class Profile
{
    /// <summary>Null leaves the speeds and lights of the mouse alone.</summary>
    public MouseSettings? Mouse { get; set; }
    /// <summary>The speed of the MX Master. Null leaves it as the mouse has it.</summary>
    public int? MxDpi { get; set; }
    /// <summary>The speed of the Naga. Null leaves it as the mouse has it.</summary>
    public int? NagaDpi { get; set; }
    /// <summary>The light of the Naga. Null leaves it as the mouse has it.</summary>
    public MouseLight? NagaLight { get; set; }
    /// <summary>The light of the Powerplay mat. Null leaves it as the mat has it.</summary>
    public MouseLight? MatLight { get; set; }
}

/// <summary>How full the battery of a wireless device is.</summary>
public sealed record BatteryLevel(int Percent, bool Charging)
{
    // From Solaar's measurements of Logitech's batteries.
    static readonly (int Above, int Percent)[] Volts =
        [(4186, 100), (4067, 90), (3989, 80), (3922, 70), (3859, 60), (3811, 50), (3778, 40), (3751, 30), (3717, 20), (3671, 10), (3646, 5), (3579, 2)];

    /// <summary>Reads the answer and the report of HID++ feature 0x1001: millivolts and flags. The percent is an estimate.</summary>
    public static BatteryLevel? ReadVolts(ReadOnlySpan<byte> d) =>
        (d[0] << 8 | d[1]) is > 2500 and < 5000 and var v ? new(Volts.FirstOrDefault(x => x.Above < v).Percent, (d[2] & 0x80) != 0) : null;

    /// <summary>Reads the answer and the report of HID++ feature 0x1000: percent, the next percent it will tell, charging state.</summary>
    public static BatteryLevel? ReadOld(ReadOnlySpan<byte> d) => d[0] is 0 or > 100 ? null : new(d[0], d[2] is >= 1 and <= 4);

    /// <summary>Reads the answer and the report of HID++ feature 0x1004: percent, rough level, charging state. Null when the device gives no percent.</summary>
    public static BatteryLevel? Read(ReadOnlySpan<byte> d) =>
        d[0] > 100 || d[0] == 0 && d[1] > 1 ? null : new(d[0], d[2] is >= 1 and <= 4);
}

/// <summary>What the connected mouse can do and has stored.</summary>
public sealed record MouseAbilities(IReadOnlyList<int> Dpi, int DpiShift, int DpiNow, IReadOnlyList<int> Rates, bool Lights, bool Wireless, int MostDpi = MouseSettings.MostDpi);

/// <summary>Writes speeds and lights into a profile stored on the mouse. The layout is the one that libratbag documents for the G502 X PLUS.</summary>
public static class MouseProfile
{
    const int DpiAt = 3, LightsAt = 208, LightSize = 11, LightCount = 4, LeastSize = 255;

    public static ushort Checksum(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (byte b in data)
        {
            int x = crc >> 8 ^ b;
            x ^= x >> 4;
            crc = (ushort)(crc << 8 ^ x << 12 ^ x << 5 ^ x);
        }
        return crc;
    }

    public static bool IsWhole(byte[] profile) => Checksum(profile.AsSpan(..^2)) == (profile[^2] << 8 | profile[^1]);

    static int Dpi(byte[] p, int i) => p[DpiAt + i * 2] | p[DpiAt + i * 2 + 1] << 8;

    /// <summary>A copy of the profile with these settings. Throws when the profile does not look the way it should.</summary>
    public static byte[] With(byte[] profile, MouseSettings s, bool cable)
    {
        if (profile.Length < LeastSize || !IsWhole(profile) || profile[0] is < 1 or > 8
            || Enumerable.Range(0, 5).Any(i => Dpi(profile, i) is not 0 and (< 50 or > MouseSettings.MostDpi) && Dpi(profile, i) != 0xFFFF))
            throw new HidppException("The profile stored on the mouse is not of the known kind, so nothing was written.", false);
        var p = profile.ToArray();
        if ((cable ? s.CableRate : s.WirelessRate) is { } rate) p[0] = (byte)rate;
        if (s.Dpi is { } steps)
        {
            // The shift speed must be one of the five too.
            List<int> all = [.. steps];
            if (!all.Contains(s.DpiShift))
            {
                if (all.Count == MouseSettings.MostSteps) throw new HidppException("The mouse has room for five speeds, and the DPI shift speed is one of them. Remove one speed, or use one of them for DPI shift.", false);
                all.Add(s.DpiShift);
                all.Sort();
            }
            for (int i = 0; i < 5; i++)
            {
                int d = i < all.Count ? all[i] : 0;
                (p[DpiAt + i * 2], p[DpiAt + i * 2 + 1]) = ((byte)d, (byte)(d >> 8));
            }
            p[1] = (byte)Math.Max(0, all.IndexOf(s.DpiStart));
            p[2] = (byte)all.IndexOf(s.DpiShift);
        }
        if (s.Light is { } light)
            for (int i = 0; i < LightCount; i++) Light(light).CopyTo(p, LightsAt + i * LightSize);
        ushort crc = Checksum(p.AsSpan(..^2));
        (p[^2], p[^1]) = ((byte)(crc >> 8), (byte)crc);
        return p;
    }

    /// <summary>The effect's number in Logitech's lists, and its ten bytes of settings.</summary>
    public static byte[] Light(MouseLight l)
    {
        var b = new byte[LightSize];
        Rgb.TryParse(l.Color, out var c);
        int ms = (int)(l.Seconds * 1000);
        switch (l.Effect)
        {
            case MouseLightEffect.Static:
                c = c.Scale(l.Brightness / 100.0);
                (b[0], b[1], b[2], b[3]) = (0x01, c.R, c.G, c.B);
                break;
            case MouseLightEffect.Breathing:
                (b[0], b[1], b[2], b[3], b[4], b[5], b[7]) = (0x0A, c.R, c.G, c.B, (byte)(ms >> 8), (byte)ms, (byte)l.Brightness);
                break;
            case MouseLightEffect.Cycle:
                (b[0], b[6], b[7], b[8]) = (0x03, (byte)(ms >> 8), (byte)ms, (byte)l.Brightness);
                break;
        }
        return b;
    }
}
