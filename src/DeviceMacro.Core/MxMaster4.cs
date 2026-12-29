namespace DeviceMacro.Core;

/// <summary>One button of the MX Master 4. Code is the number the mouse knows it by, or 0 for the wheels and the two main buttons.</summary>
public sealed record MxControl(string Id, string Name, string Default, ushort Code = 0, bool Locked = false);

/// <summary>What is known of the MX Master 4, from the Solaar and OpenLogi projects.</summary>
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

    /// <summary>Over Bluetooth the mouse is a device of its own. Its cable only charges it.</summary>
    public static bool IsBluetooth(int productId) => productId == 0xB042;
    public static bool IsReceiver(int productId) => productId == 0xC548;
    public static bool IsName(string name) => name.Contains("MX Master 4", StringComparison.OrdinalIgnoreCase);

    /// <summary>The nearest speed that the mouse has.</summary>
    public static int Speed(int dpi) => Math.Clamp((dpi + DpiStep / 2) / DpiStep * DpiStep, LeastDpi, MostDpi);
}
