using System.Buffers.Binary;
using System.Text;

namespace DeviceMacro.Core;

/// <summary>One file of a profile in the keyboard's memory.</summary>
public sealed record MemoryFile(string Name, byte[] Data);

/// <summary>
/// Turns lighting settings into the files that the K95 Platinum plays by itself.
/// The formats come from davidedg's corsair-protocol notes on this keyboard with firmware 3.29.
/// </summary>
public static class StoredLights
{
    public const int MaxLayers = 5;
    public const string CountFile = "lghtcnt.cnt", InfoFile = "PROFILE.I";
    const byte RainbowWave = 3, StaticColor = 7, Gradient = 11;
    const int Samples = 128;

    public static string LayerFile(int layer, char kind) => $"lght_{layer:00}.{kind}";

    /// <summary>The profile, brightness and lock keys have fixed colors in memory, outside the lighting files.</summary>
    static bool HasCell(KeyInfo k) => k.Id is not ("Profile" or "Brightness" or "WinLock");

    /// <summary>The number that the lighting files use for a light.</summary>
    public static byte Cell(int led)
    {
        if (led >= 144) return (byte)led;
        int c = led / 12, r = led % 12;
        return (byte)(r < 8 ? 8 * c + r : 8 * (12 + c % 6) + 4 * (c / 6) + r - 8);
    }

    /// <summary>The keyboard's lights in the order that Corsair's own software writes them.</summary>
    public static KeyInfo[] Lights(bool iso)
    {
        var lights = KeyMap.ForLayout(iso).Where(HasCell).ToArray();
        return [.. lights.Where(k => !k.IsLightBar).OrderBy(k => k.Led % 12).ThenBy(k => k.Led), .. lights.Where(k => k.IsLightBar)];
    }

    /// <summary>The layer files, without the layer count, which must be written last. Throws if the lights don't fit.</summary>
    public static List<MemoryFile> Build(Lighting l, bool iso)
    {
        var lights = Lights(iso);
        var duration = (int)Math.Round(Math.Clamp(l.Seconds, 0.1, 99.9) * 10);
        double brightness = l.Brightness / 100.0;
        if (l.Effect == LightEffect.Off || l.Brightness == 0) return [];
        if (l.Effect == LightEffect.Wave)
        {
            byte speed = (byte)(l.Seconds > 7 ? 1 : l.Seconds > 3 ? 2 : 3);
            const byte toTheRight = 2;
            var d = new byte[13];
            new byte[] { RainbowWave, speed, 0, toTheRight }.CopyTo(d, 0);
            return [new(LayerFile(0, 'd'), d)];
        }
        if (l.Effect == LightEffect.Cycle)
            return [Curve(0, duration, t => Rgb.FromHue(t).Scale(brightness)), Cells(0, lights)];

        var colors = new Rgb[Protocol.LedCount];
        LightRenderer.Render(new Lighting { BaseColor = l.BaseColor, Keys = l.Keys, Brightness = l.Brightness }, 0, colors);
        var layers = lights.GroupBy(k => colors[k.Led]).Where(g => g.Key != Rgb.Black).ToArray();
        if (layers.Length > MaxLayers)
            throw new KeyboardMemoryException($"The keyboard's memory has room for {MaxLayers} colors besides black, and these lights use {layers.Length}. Use fewer colors and save again.");
        var files = new List<MemoryFile>();
        for (int i = 0; i < layers.Length; i++)
        {
            var color = layers[i].Key;
            var keys = layers[i].ToArray();
            if (l.Effect == LightEffect.Breathing)
            {
                files.Add(Curve(i, duration, t => color.Scale(0.5 - 0.5 * Math.Cos(t * 2 * Math.PI))));
                files.Add(Cells(i, keys));
                continue;
            }
            var d = new byte[37];
            d[0] = StaticColor;
            d[18] = 1; // starts with the profile
            var r = new byte[1024];
            for (int k = 0; k < keys.Length; k++) Put(r, k * 4, color);
            files.AddRange([new(LayerFile(i, 'd'), d), Cells(i, keys), new(LayerFile(i, 'r'), r)]);
        }
        return files;
    }

    public static bool IsLayer(MemoryFile f) => f.Name.StartsWith("lght_");

    public static int LayerCount(IEnumerable<MemoryFile> layers) => layers.Count(f => f.Name.EndsWith(".d"));

    public static MemoryFile Count(int layers)
    {
        var data = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(data, layers);
        return new(CountFile, data);
    }

    static MemoryFile Cells(int layer, KeyInfo[] keys)
    {
        var data = new byte[4 + keys.Length];
        BinaryPrimitives.WriteInt32LittleEndian(data, keys.Length);
        for (int i = 0; i < keys.Length; i++) data[4 + i] = Cell(keys[i].Led);
        return new(LayerFile(layer, 'k'), data);
    }

    /// <summary>All keys of a layer go through one curve of colors, over and over.</summary>
    static MemoryFile Curve(int layer, int tenths, Func<double, Rgb> color)
    {
        var d = new byte[41 + Samples * 4];
        d[0] = Gradient;
        d[18] = 1; // starts with the profile
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(21), (ushort)tenths);
        d[37] = Samples;
        for (int i = 0; i < Samples; i++) Put(d, 41 + i * 4, color((double)i / Samples));
        return new(LayerFile(layer, 'd'), d);
    }

    static void Put(byte[] data, int at, Rgb c) => new byte[] { c.R, c.G, c.B, 255 }.CopyTo(data, at);

    /// <summary>The files of a new profile with no key changes, for an unused place in the memory.</summary>
    public static List<MemoryFile> EmptyProfile(int slot, ReadOnlySpan<byte> idAndRevision)
    {
        var info = new byte[268];
        info[0] = 0x49;
        idAndRevision.CopyTo(info.AsSpan(2));
        Encoding.Unicode.GetBytes($"HW Profile {slot + 1}").CopyTo(info, 22);
        // Colors of the profile and brightness keys, and of the lock key when on and off.
        new byte[] { 255, 0, 0, 255, 255, 255, 0, 255, 255, 255, 0, 0 }.CopyTo(info, 253);
        return [new("PROFILE.DAT", [0x50, 1, 0, 0]), new(InfoFile, info), new("PROFILE.MAP", [0x41, 0, 0, 0])];
    }
}
