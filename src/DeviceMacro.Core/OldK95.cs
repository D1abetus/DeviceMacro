namespace DeviceMacro.Core;

/// <summary>What differs between the keyboards that <see cref="KeyboardSession"/> drives.</summary>
/// <param name="Button">The name of the key that can have a macro, or null.</param>
/// <param name="Pause">Milliseconds between the packets of one picture.</param>
/// <param name="Frame">Milliseconds between the pictures of a moving effect.</param>
public sealed record KeyboardModel(string Device, Func<int, string?> Button, Func<Rgb[], List<byte[]>> Colors, int Pause, int Frame)
{
    public static readonly KeyboardModel Platinum = new(DeviceIds.K95, k => KeyMap.IsGKey(k) ? $"G{k - KeyMap.FirstGKey + 1}" : null, leds => Protocol.Colors(leds), 0, 33);
    public static readonly KeyboardModel Old = new(DeviceIds.OldK95, OldK95.Button, leds => Protocol.OldColors(leds), 3, 50);

    /// <summary>Any key that can have a macro.</summary>
    public string? Key(int k) => Button(k) ?? KeyMap.KeyAt(k);
    public bool IsAppKey(int k) => Button(k) != null || KeyMap.IsAppKey(k);
}

/// <summary>The first K95 RGB, with 18 G-keys and the keys M1 to M3 and MR. The numbers of its keys are from ckb-next.</summary>
public static class OldK95
{
    public static readonly string[] GKeys = [.. Enumerable.Range(1, 18).Select(i => $"G{i}")], MKeys = ["M1", "M2", "M3", "MR"];

    public static string? Button(int key) => key switch
    {
        >= 120 and <= 129 => $"G{key - 119}",
        132 => "MR",
        >= 133 and <= 135 => $"M{key - 132}",
        >= 136 and <= 143 => $"G{key - 125}",
        _ => null
    };
}
