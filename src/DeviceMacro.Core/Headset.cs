namespace DeviceMacro.Core;

/// <summary>What the outside microphones are used for. The numbers are the headset's own.</summary>
public enum NoiseControl { Off, Transparency, Cancelling }
/// <summary>What a macro step changes on the headset.</summary>
public enum HeadsetChange { Noise, Equalizer, Sidetone, Microphone }

/// <summary>The headset's settings in one profile. Anything that is null is left as it is.</summary>
public sealed class HeadsetSettings
{
    /// <summary>0 to 3 are the headset's ready-made ones, and <see cref="NovaPro.Custom"/> is <see cref="Bands"/>.</summary>
    public int? Equalizer { get; set; }
    /// <summary>Ten bands in half decibels, -20 to 20.</summary>
    public List<int>? Bands { get; set; }
    /// <summary>How loud your own voice is in the headset, 0 to 3.</summary>
    public int? Sidetone { get; set; }
    /// <summary>1 to 10.</summary>
    public int? Microphone { get; set; }
    /// <summary>A place in <see cref="NovaPro.AutoOffMinutes"/>.</summary>
    public int? AutoOff { get; set; }
    /// <summary>The brightness of the light on the microphone, 1 to 10.</summary>
    public int? Light { get; set; }

    internal void Repair()
    {
        static int? In(int? v, int least, int most) => v is { } x ? Math.Clamp(x, least, most) : null;
        Equalizer = In(Equalizer, 0, NovaPro.Custom);
        Sidetone = In(Sidetone, 0, 3);
        Microphone = In(Microphone, 1, 10);
        AutoOff = In(AutoOff, 0, NovaPro.AutoOffMinutes.Length - 1);
        Light = In(Light, 1, 10);
        if (Bands != null) Bands = Bands.Count == NovaPro.BandCount ? [.. Bands.Select(b => Math.Clamp(b, -NovaPro.MostBand, NovaPro.MostBand))] : null;
    }

    public HeadsetSettings Copy()
    {
        var c = (HeadsetSettings)MemberwiseClone();
        c.Bands = Bands == null ? null : [.. Bands];
        return c;
    }
}

public sealed partial class Profile
{
    /// <summary>Null leaves the headset alone.</summary>
    public HeadsetSettings? Headset { get; set; }
}

/// <summary>What the headset tells about itself. Batteries are null when the value makes no sense.</summary>
public sealed record HeadsetState(bool On, BatteryLevel? Battery, BatteryLevel? Spare, NoiseControl? Noise, int? Transparency);

/// <summary>
/// The commands of the SteelSeries Arctis Nova Pro Wireless. They go to its base station, on report 6. The base station tells of changes on report 7.
/// SteelSeries has not published them. They are known from HeadsetControl, nova-chatmix-linux and OpenChatMix.
/// </summary>
public static class NovaPro
{
    public const int VendorId = 0x1038, ReportLength = 64, BandCount = 10, MostBand = 20, Custom = 4;
    const byte Command = 6, Event = 7, StatusOf = 0xB0;

    public static bool Is(int product) => product is 0x12E0 or 0x12E5 or 0x225D;

    public static readonly string[] Presets = ["Flat", "Bass boost", "Focus", "Smiley", "Custom"];
    public static readonly string[] BandNames = ["31", "62", "125", "250", "500", "1k", "2k", "4k", "8k", "16k"];
    public static readonly int[] AutoOffMinutes = [0, 1, 5, 10, 15, 30, 60];

    static byte[] Make(byte what, params byte[] values)
    {
        var r = new byte[ReportLength];
        (r[0], r[1]) = (Command, what);
        values.CopyTo(r, 2);
        return r;
    }

    public static byte[] AskStatus() => Make(StatusOf);
    public static byte[] Noise(NoiseControl mode) => Make(0xBD, (byte)mode);
    public static byte[] Transparency(int level) => Make(0xB9, (byte)Math.Clamp(level, 1, 10));
    public static byte[] Sidetone(int level) => Make(0x39, (byte)Math.Clamp(level, 0, 3));
    public static byte[] Microphone(int level) => Make(0x37, (byte)Math.Clamp(level, 1, 10));
    public static byte[] AutoOff(int place) => Make(0xC1, (byte)Math.Clamp(place, 0, AutoOffMinutes.Length - 1));
    public static byte[] Light(int level) => Make(0xBF, (byte)Math.Clamp(level, 1, 10));
    public static byte[] Preset(int preset) => Make(0x2E, (byte)Math.Clamp(preset, 0, Custom));
    /// <summary>Twenty is no change, and each step is half a decibel.</summary>
    public static byte[] Bands(IReadOnlyList<int> bands) => Make(0x33, [.. bands.Take(BandCount).Select(b => (byte)(Math.Clamp(b, -MostBand, MostBand) + MostBand))]);

    public static bool IsStatus(byte[] r) => r.Length >= 16 && r[0] == Command && r[1] == StatusOf;
    /// <summary>The headset was switched, its battery changed or its noise control button was pressed.</summary>
    public static bool IsChange(byte[] r) => r.Length > 2 && r[0] == Event && r[1] is 0xB5 or 0xB7 or 0xB9 or 0xBD;

    public static HeadsetState ReadStatus(byte[] r)
    {
        // The charge comes in eighths.
        static BatteryLevel? Level(byte v, bool charging) => v <= 8 ? new((int)Math.Round(v * 12.5), charging) : null;
        const byte Offline = 1, OnCable = 2;
        bool on = r[15] != Offline;
        return new(on, on ? Level(r[6], r[15] == OnCable) : null, Level(r[7], false),
            on && r[10] <= 2 ? (NoiseControl)r[10] : null, r[8] is >= 1 and <= 10 ? r[8] : null);
    }
}
