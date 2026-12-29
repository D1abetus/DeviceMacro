namespace DeviceMacro.Core;

/// <summary>
/// The lights of a Logitech device that has feature 0x8070, known from the Solaar and libratbag projects.
/// Only the working state is changed, and nothing is written to the device's memory.
/// </summary>
sealed class ColorLeds
{
    public const ushort Feature = 0x8070;
    const int Info = 0, ZoneInfo = 1, EffectInfo = 2, Set = 3, Control = 8, Get = 14;

    readonly HidppChannel _device;
    readonly byte _feature;
    /// <summary>For each light, the place of each effect in its list.</summary>
    readonly List<Dictionary<int, byte>> _zones = [];
    readonly bool _readable;
    /// <summary>What each light showed before this app changed it.</summary>
    List<byte[]> _before = [];

    ColorLeds(HidppChannel device, byte feature)
    {
        (_device, _feature) = (device, feature);
        var about = device.Call(feature, Info);
        _readable = (about[4] & 1) != 0;
        for (byte zone = 0; zone < Math.Min(about[0], (byte)8); zone++)
        {
            int count = Math.Min(device.Call(feature, ZoneInfo, zone)[3], (byte)32);
            var effects = new Dictionary<int, byte>();
            for (byte i = 0; i < count; i++)
            {
                var effect = device.Call(feature, EffectInfo, zone, i);
                effects.TryAdd(effect[2] << 8 | effect[3], i);
            }
            _zones.Add(effects);
        }
    }

    /// <summary>The lights of this device, or null when it has none of this kind.</summary>
    public static ColorLeds? Find(HidppChannel device) => device.FeatureIndex(Feature) is > 0 and var f && new ColorLeds(device, f) is { _zones.Count: > 0 } leds ? leds : null;

    public bool Taken { get; private set; }

    public override string ToString() => string.Join(" / ", _zones.Select(z => string.Join(",", z.Keys))) + (_readable ? ", readable" : "");

    /// <summary>The device was off, and has its own lights again.</summary>
    public void Forget() => Taken = false;

    public void Give(MouseLight light)
    {
        if (!Taken)
        {
            _before = _readable ? [.. _zones.Select((_, zone) => _device.Call(_feature, Get, (byte)zone)[..12])] : [];
            // Not every device has this switch.
            Quietly(() => _device.Call(_feature, Control, 1));
        }
        Taken = true;
        byte[] look = MouseProfile.Light(light);
        for (byte zone = 0; zone < _zones.Count; zone++)
        {
            byte[] shown = look;
            // Without an effect for darkness, a black light does the same.
            if (shown[0] == 0 && !_zones[zone].ContainsKey(0)) (shown = new byte[look.Length])[0] = 1;
            if (_zones[zone].TryGetValue(shown[0], out byte place)) _device.Call(_feature, Set, [zone, place, .. shown[1..], 0]);
        }
    }

    /// <summary>Gives the lights back to the device.</summary>
    public void Leave()
    {
        if (!Taken) return;
        Taken = false;
        foreach (var own in _before) Quietly(() => _device.Call(_feature, Set, [.. own, 0]));
        Quietly(() => _device.Call(_feature, Control, 0));
    }

    static void Quietly(Action a)
    {
        try { a(); }
        catch (HidppException e) when (!e.Unreachable) { }
    }
}
