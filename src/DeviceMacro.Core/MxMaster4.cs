namespace DeviceMacro.Core;

/// <summary>One button of the MX Master 4. Code is the number the mouse knows it by, or 0 for the wheels and the two main buttons.</summary>
public sealed record MxControl(string Id, string Name, string Default, ushort Code = 0, bool Locked = false);

/// <summary>One mouse of the MX Master family.</summary>
/// <param name="Bluetooth">Its ids over Bluetooth. A Bolt receiver tells the same ones.</param>
/// <param name="Paired">Its ids behind a Unifying receiver.</param>
/// <param name="ThumbWheel">In the two oldest ones, programs can't take the thumb wheel the way this app does it.</param>
public sealed record MxModel(string Name, int[] Bluetooth, int[] Paired, bool ThumbWheel = true, bool Haptic = false)
{
    public bool Has(MxControl c) => (Haptic || c.Id != "Haptic") && (ThumbWheel || c.Id is not (MxMaster4.ThumbForward or MxMaster4.ThumbBack));
}

/// <summary>What is known of the MX Master 4 and the older MX Masters, from the Solaar and OpenLogi projects. All use the same numbers for their buttons.</summary>
public static class MxMaster4
{
    public const string WheelUp = "WheelUp", WheelDown = "WheelDown", ThumbForward = "ThumbForward", ThumbBack = "ThumbBack";
    public const int LeastDpi = 200, MostDpi = 8000, DpiStep = 50, StandardDpi = 1000;

    /// <summary>The mouse does not let programs change its two main buttons.</summary>
    public static readonly IReadOnlyList<MxControl> Controls =
    [
        new("Left", "Left button", "Left click", Locked: true),
        new("Right", "Right button", "Right click", Locked: true),
        new("Middle", "Wheel button", "Middle click", 0x0052),
        new("Back", "Back button", "Back", 0x0053),
        new("Forward", "Forward button", "Forward", 0x0056),
        new("Gesture", "Gesture button", "Task view", 0x00C3),
        new("WheelMode", "Wheel mode button", "Wheel mode", 0x00C4),
        // Without Logi Options+ nothing answers to it.
        new("Haptic", "Haptic panel", "Nothing", 0x01A0),
        new(WheelUp, "Wheel up", "Scroll up"),
        new(WheelDown, "Wheel down", "Scroll down"),
        new(ThumbForward, "Thumb wheel forward", "Scroll left"),
        new(ThumbBack, "Thumb wheel back", "Scroll right")
    ];

    public static MxControl Find(string id) => Controls.First(c => c.Id == id);

    public static readonly MxModel Four = new("MX Master 4", [0xB042], [], Haptic: true);
    /// <summary>The first one whose name fits is the right one, so the shortest name is last.</summary>
    public static readonly MxModel[] Models =
    [
        Four,
        new("MX Master 3S", [0xB034], []),
        new("MX Master 3", [0xB023, 0xB028], [0x4082]),
        new("MX Master 2S", [0xB019], [0x4069], ThumbWheel: false),
        new("MX Master", [0xB012], [0x4041, 0x4071], ThumbWheel: false)
    ];

    const int Bolt = 0xC548, Unifying = 0xC52B;
    /// <summary>Over Bluetooth the mouse is a device of its own. Its cable only charges it.</summary>
    public static bool IsBluetooth(int productId) => Models.Any(m => m.Bluetooth.Contains(productId));
    public static bool IsReceiver(int productId) => productId is Bolt or Unifying;
    public static bool IsUnifying(int productId) => productId == Unifying;
    public static MxModel? ByProduct(int id) => Models.FirstOrDefault(m => m.Bluetooth.Contains(id) || m.Paired.Contains(id));
    public static MxModel? ByName(string name) => Models.FirstOrDefault(m => name.Contains(m.Name, StringComparison.OrdinalIgnoreCase));

    /// <summary>How the mice are told apart.</summary>
    public static readonly HidppFamily Family = new(DeviceIds.MxMaster4, id => id == 0 ? null : ByProduct(id)?.Name, name => ByName(name)?.Name, 6, MxSession.Asleep) { Bolt = true, IsOther = id => id is Marathon.Old or Marathon.New };

    /// <summary>The nearest speed that the mouse has.</summary>
    public static int Speed(int dpi) => Math.Clamp((dpi + DpiStep / 2) / DpiStep * DpiStep, LeastDpi, MostDpi);
}
