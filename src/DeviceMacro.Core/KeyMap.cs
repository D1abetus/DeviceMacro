namespace DeviceMacro.Core;

public enum KeyLayout { Both, Ansi, Iso }

/// <summary>One lit key or light bar segment. Position and size are in key widths.</summary>
public sealed record KeyInfo(string Id, string Label, int Led, double X, double Y, double W, double H, KeyLayout Layout)
{
    public bool IsLightBar => Id.StartsWith("Bar");
    /// <summary>1 to 6 for G-keys, otherwise 0.</summary>
    public int GNumber => Id.Length == 2 && Id[0] == 'G' ? Id[1] - '0' : 0;
}

public static class KeyMap
{
    // The keyboard numbers keys one way for input (these) and another way for LEDs (KeyInfo.Led).
    public const int LeftWindowsKey = 61, RightWindowsKey = 68;
    public const int ProfileKey = 70, BrightnessKey = 71, WinLockKey = 96;
    public const int FirstGKey = 120, GKeyCount = 6;

    public const double Width = 23.9, Height = 7.75;

    public static bool IsGKey(int input) => input is >= FirstGKey and < FirstGKey + GKeyCount;
    public static bool IsWindowsKey(int input) => input is LeftWindowsKey or RightWindowsKey;
    public static bool IsAppKey(int input) => IsGKey(input) || input is ProfileKey or BrightnessKey or WinLockKey;

    /// <summary>The keys by the number that the keyboard gives them for input. The numbers are from ckb-next.</summary>
    static readonly string[] ByInput =
    [
        "Escape", "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11",
        "Backquote", "Digit1", "Digit2", "Digit3", "Digit4", "Digit5", "Digit6", "Digit7", "Digit8", "Digit9", "Digit0", "Minus",
        "Tab", "KeyQ", "KeyW", "KeyE", "KeyR", "KeyT", "KeyY", "KeyU", "KeyI", "KeyO", "KeyP", "BracketLeft",
        "CapsLock", "KeyA", "KeyS", "KeyD", "KeyF", "KeyG", "KeyH", "KeyJ", "KeyK", "KeyL", "Semicolon", "Quote",
        "ShiftLeft", "IntlBackslash", "KeyZ", "KeyX", "KeyC", "KeyV", "KeyB", "KeyN", "KeyM", "Comma", "Period", "Slash",
        "ControlLeft", "MetaLeft", "AltLeft", "", "Space", "", "", "AltRight", "MetaRight", "ContextMenu", "Profile", "Brightness",
        "F12", "PrintScreen", "ScrollLock", "Pause", "Insert", "Home", "PageUp", "BracketRight", "Backslash", "IsoHash", "Enter", "",
        "Equal", "", "Backspace", "Delete", "End", "PageDown", "ShiftRight", "ControlRight", "ArrowUp", "ArrowLeft", "ArrowDown", "ArrowRight",
        "WinLock", "Mute", "MediaStop", "MediaTrackPrevious", "MediaPlayPause", "MediaTrackNext", "NumLock", "NumPadDivide", "NumPadMultiply", "NumPadSubtract", "NumPadAdd", "NumPadEnter",
        "NumPad7", "NumPad8", "NumPad9", "", "NumPad4", "NumPad5", "NumPad6", "NumPad1", "NumPad2", "NumPad3", "NumPad0", "NumPadDecimal",
    ];

    /// <summary>The id of a key that every keyboard has, or of a special key above them. Null for G-keys, which differ between the models.</summary>
    public static string? KeyAt(int input) => input >= 0 && input < ByInput.Length && ByInput[input] is { Length: > 0 } id ? id : null;

    static readonly HashSet<string> Every = [.. ByInput.Where(id => id.Length > 0)];
    /// <summary>Whether this is the id of a key other than a G-key.</summary>
    public static bool IsKey(string id) => Every.Contains(id);
    /// <summary>The keys that work inside the keyboard or the app, and not in Windows.</summary>
    public static bool IsSpecial(string id) => id is "Profile" or "Brightness" or "WinLock";
    public static bool IsMedia(string id) => id == "Mute" || id.StartsWith("Media");

    public static IReadOnlyList<KeyInfo> ForLayout(bool iso) =>
        All.Where(k => k.Layout == KeyLayout.Both || k.Layout == (iso ? KeyLayout.Iso : KeyLayout.Ansi)).ToArray();

    public static readonly IReadOnlyList<KeyInfo> All =
    [
        new("Bar1", "", 0x90, 0.0, 0, 1.258, 0.35, KeyLayout.Both),
        new("Bar2", "", 0x91, 1.258, 0, 1.258, 0.35, KeyLayout.Both),
        new("Bar3", "", 0x92, 2.516, 0, 1.258, 0.35, KeyLayout.Both),
        new("Bar4", "", 0x9E, 3.774, 0, 1.258, 0.35, KeyLayout.Both),
        new("Bar5", "", 0xA0, 5.032, 0, 1.258, 0.35, KeyLayout.Both),
        new("Bar6", "", 0x93, 6.289, 0, 1.258, 0.35, KeyLayout.Both),
        new("Bar7", "", 0x94, 7.547, 0, 1.258, 0.35, KeyLayout.Both),
        new("Bar8", "", 0x95, 8.805, 0, 1.258, 0.35, KeyLayout.Both),
        new("Bar9", "", 0x96, 10.063, 0, 1.258, 0.35, KeyLayout.Both),
        new("Bar10", "", 0x97, 11.321, 0, 1.258, 0.35, KeyLayout.Both),
        new("Bar11", "", 0x98, 12.579, 0, 1.258, 0.35, KeyLayout.Both),
        new("Bar12", "", 0x99, 13.837, 0, 1.258, 0.35, KeyLayout.Both),
        new("Bar13", "", 0x9A, 15.095, 0, 1.258, 0.35, KeyLayout.Both),
        new("Bar14", "", 0x9B, 16.353, 0, 1.258, 0.35, KeyLayout.Both),
        new("Bar15", "", 0x9F, 17.611, 0, 1.258, 0.35, KeyLayout.Both),
        new("Bar16", "", 0xA2, 18.868, 0, 1.258, 0.35, KeyLayout.Both),
        new("Bar17", "", 0xA1, 20.126, 0, 1.258, 0.35, KeyLayout.Both),
        new("Bar18", "", 0x9C, 21.384, 0, 1.258, 0.35, KeyLayout.Both),
        new("Bar19", "", 0x9D, 22.642, 0, 1.258, 0.35, KeyLayout.Both),
        new("Profile", "Profile", 0x7D, 1.4, 0.6, 1, 0.7, KeyLayout.Both),
        new("Brightness", "Light", 0x89, 2.4, 0.6, 1, 0.7, KeyLayout.Both),
        new("WinLock", "Lock", 0x08, 3.4, 0.6, 1, 0.7, KeyLayout.Both),
        new("Mute", "Mute", 0x14, 19.9, 0.6, 1, 0.7, KeyLayout.Both),
        new("G1", "G1", 0x0A, 0, 1.5, 1, 1, KeyLayout.Both),
        new("G2", "G2", 0x16, 0, 2.75, 1, 1, KeyLayout.Both),
        new("G3", "G3", 0x22, 0, 3.75, 1, 1, KeyLayout.Both),
        new("G4", "G4", 0x2E, 0, 4.75, 1, 1, KeyLayout.Both),
        new("G5", "G5", 0x3A, 0, 5.75, 1, 1, KeyLayout.Both),
        new("G6", "G6", 0x46, 0, 6.75, 1, 1, KeyLayout.Both),
        new("Escape", "Esc", 0x00, 1.4, 1.5, 1, 1, KeyLayout.Both),
        new("F1", "F1", 0x0C, 3.4, 1.5, 1, 1, KeyLayout.Both),
        new("F2", "F2", 0x18, 4.4, 1.5, 1, 1, KeyLayout.Both),
        new("F3", "F3", 0x24, 5.4, 1.5, 1, 1, KeyLayout.Both),
        new("F4", "F4", 0x30, 6.4, 1.5, 1, 1, KeyLayout.Both),
        new("F5", "F5", 0x3C, 7.9, 1.5, 1, 1, KeyLayout.Both),
        new("F6", "F6", 0x48, 8.9, 1.5, 1, 1, KeyLayout.Both),
        new("F7", "F7", 0x54, 9.9, 1.5, 1, 1, KeyLayout.Both),
        new("F8", "F8", 0x60, 10.9, 1.5, 1, 1, KeyLayout.Both),
        new("F9", "F9", 0x6C, 12.4, 1.5, 1, 1, KeyLayout.Both),
        new("F10", "F10", 0x78, 13.4, 1.5, 1, 1, KeyLayout.Both),
        new("F11", "F11", 0x84, 14.4, 1.5, 1, 1, KeyLayout.Both),
        new("F12", "F12", 0x06, 15.4, 1.5, 1, 1, KeyLayout.Both),
        new("PrintScreen", "PrtSc", 0x12, 16.65, 1.5, 1, 1, KeyLayout.Both),
        new("ScrollLock", "ScrLk", 0x1E, 17.65, 1.5, 1, 1, KeyLayout.Both),
        new("Pause", "Pause", 0x2A, 18.65, 1.5, 1, 1, KeyLayout.Both),
        new("MediaStop", "Stop", 0x20, 19.9, 1.5, 1, 1, KeyLayout.Both),
        new("MediaTrackPrevious", "Prev", 0x2C, 20.9, 1.5, 1, 1, KeyLayout.Both),
        new("MediaPlayPause", "Play", 0x38, 21.9, 1.5, 1, 1, KeyLayout.Both),
        new("MediaTrackNext", "Next", 0x44, 22.9, 1.5, 1, 1, KeyLayout.Both),
        new("Backquote", "`", 0x01, 1.4, 2.75, 1, 1, KeyLayout.Both),
        new("Digit1", "1", 0x0D, 2.4, 2.75, 1, 1, KeyLayout.Both),
        new("Digit2", "2", 0x19, 3.4, 2.75, 1, 1, KeyLayout.Both),
        new("Digit3", "3", 0x25, 4.4, 2.75, 1, 1, KeyLayout.Both),
        new("Digit4", "4", 0x31, 5.4, 2.75, 1, 1, KeyLayout.Both),
        new("Digit5", "5", 0x3D, 6.4, 2.75, 1, 1, KeyLayout.Both),
        new("Digit6", "6", 0x49, 7.4, 2.75, 1, 1, KeyLayout.Both),
        new("Digit7", "7", 0x55, 8.4, 2.75, 1, 1, KeyLayout.Both),
        new("Digit8", "8", 0x61, 9.4, 2.75, 1, 1, KeyLayout.Both),
        new("Digit9", "9", 0x6D, 10.4, 2.75, 1, 1, KeyLayout.Both),
        new("Digit0", "0", 0x79, 11.4, 2.75, 1, 1, KeyLayout.Both),
        new("Minus", "-", 0x85, 12.4, 2.75, 1, 1, KeyLayout.Both),
        new("Equal", "=", 0x07, 13.4, 2.75, 1, 1, KeyLayout.Both),
        new("Backspace", "Backspace", 0x1F, 14.4, 2.75, 2, 1, KeyLayout.Both),
        new("Insert", "Ins", 0x36, 16.65, 2.75, 1, 1, KeyLayout.Both),
        new("Home", "Home", 0x42, 17.65, 2.75, 1, 1, KeyLayout.Both),
        new("PageUp", "PgUp", 0x4E, 18.65, 2.75, 1, 1, KeyLayout.Both),
        new("NumLock", "Num", 0x50, 19.9, 2.75, 1, 1, KeyLayout.Both),
        new("NumPadDivide", "/", 0x5C, 20.9, 2.75, 1, 1, KeyLayout.Both),
        new("NumPadMultiply", "*", 0x68, 21.9, 2.75, 1, 1, KeyLayout.Both),
        new("NumPadSubtract", "-", 0x74, 22.9, 2.75, 1, 1, KeyLayout.Both),
        new("Tab", "Tab", 0x02, 1.4, 3.75, 1.5, 1, KeyLayout.Both),
        new("KeyQ", "Q", 0x0E, 2.9, 3.75, 1, 1, KeyLayout.Both),
        new("KeyW", "W", 0x1A, 3.9, 3.75, 1, 1, KeyLayout.Both),
        new("KeyE", "E", 0x26, 4.9, 3.75, 1, 1, KeyLayout.Both),
        new("KeyR", "R", 0x32, 5.9, 3.75, 1, 1, KeyLayout.Both),
        new("KeyT", "T", 0x3E, 6.9, 3.75, 1, 1, KeyLayout.Both),
        new("KeyY", "Y", 0x4A, 7.9, 3.75, 1, 1, KeyLayout.Both),
        new("KeyU", "U", 0x56, 8.9, 3.75, 1, 1, KeyLayout.Both),
        new("KeyI", "I", 0x62, 9.9, 3.75, 1, 1, KeyLayout.Both),
        new("KeyO", "O", 0x6E, 10.9, 3.75, 1, 1, KeyLayout.Both),
        new("KeyP", "P", 0x7A, 11.9, 3.75, 1, 1, KeyLayout.Both),
        new("BracketLeft", "[", 0x86, 12.9, 3.75, 1, 1, KeyLayout.Both),
        new("BracketRight", "]", 0x5A, 13.9, 3.75, 1, 1, KeyLayout.Both),
        new("Backslash", "\\", 0x66, 14.9, 3.75, 1.5, 1, KeyLayout.Ansi),
        new("Delete", "Del", 0x2B, 16.65, 3.75, 1, 1, KeyLayout.Both),
        new("End", "End", 0x37, 17.65, 3.75, 1, 1, KeyLayout.Both),
        new("PageDown", "PgDn", 0x43, 18.65, 3.75, 1, 1, KeyLayout.Both),
        new("NumPad7", "7", 0x09, 19.9, 3.75, 1, 1, KeyLayout.Both),
        new("NumPad8", "8", 0x15, 20.9, 3.75, 1, 1, KeyLayout.Both),
        new("NumPad9", "9", 0x21, 21.9, 3.75, 1, 1, KeyLayout.Both),
        new("NumPadAdd", "+", 0x80, 22.9, 3.75, 1, 2, KeyLayout.Both),
        new("Enter", "Enter", 0x7E, 15.15, 3.75, 1.25, 2, KeyLayout.Iso),
        new("CapsLock", "Caps", 0x03, 1.4, 4.75, 1.75, 1, KeyLayout.Both),
        new("KeyA", "A", 0x0F, 3.15, 4.75, 1, 1, KeyLayout.Both),
        new("KeyS", "S", 0x1B, 4.15, 4.75, 1, 1, KeyLayout.Both),
        new("KeyD", "D", 0x27, 5.15, 4.75, 1, 1, KeyLayout.Both),
        new("KeyF", "F", 0x33, 6.15, 4.75, 1, 1, KeyLayout.Both),
        new("KeyG", "G", 0x3F, 7.15, 4.75, 1, 1, KeyLayout.Both),
        new("KeyH", "H", 0x4B, 8.15, 4.75, 1, 1, KeyLayout.Both),
        new("KeyJ", "J", 0x57, 9.15, 4.75, 1, 1, KeyLayout.Both),
        new("KeyK", "K", 0x63, 10.15, 4.75, 1, 1, KeyLayout.Both),
        new("KeyL", "L", 0x6F, 11.15, 4.75, 1, 1, KeyLayout.Both),
        new("Semicolon", ";", 0x7B, 12.15, 4.75, 1, 1, KeyLayout.Both),
        new("Quote", "'", 0x87, 13.15, 4.75, 1, 1, KeyLayout.Both),
        new("Enter", "Enter", 0x7E, 14.15, 4.75, 2.25, 1, KeyLayout.Ansi),
        new("NumPad4", "4", 0x39, 19.9, 4.75, 1, 1, KeyLayout.Both),
        new("NumPad5", "5", 0x45, 20.9, 4.75, 1, 1, KeyLayout.Both),
        new("NumPad6", "6", 0x51, 21.9, 4.75, 1, 1, KeyLayout.Both),
        new("IsoHash", "#", 0x72, 14.15, 4.75, 1, 1, KeyLayout.Iso),
        new("ShiftLeft", "Shift", 0x04, 1.4, 5.75, 2.25, 1, KeyLayout.Ansi),
        new("ShiftLeft", "Shift", 0x04, 1.4, 5.75, 1.25, 1, KeyLayout.Iso),
        new("IntlBackslash", "<", 0x10, 2.65, 5.75, 1, 1, KeyLayout.Iso),
        new("KeyZ", "Z", 0x1C, 3.65, 5.75, 1, 1, KeyLayout.Both),
        new("KeyX", "X", 0x28, 4.65, 5.75, 1, 1, KeyLayout.Both),
        new("KeyC", "C", 0x34, 5.65, 5.75, 1, 1, KeyLayout.Both),
        new("KeyV", "V", 0x40, 6.65, 5.75, 1, 1, KeyLayout.Both),
        new("KeyB", "B", 0x4C, 7.65, 5.75, 1, 1, KeyLayout.Both),
        new("KeyN", "N", 0x58, 8.65, 5.75, 1, 1, KeyLayout.Both),
        new("KeyM", "M", 0x64, 9.65, 5.75, 1, 1, KeyLayout.Both),
        new("Comma", ",", 0x70, 10.65, 5.75, 1, 1, KeyLayout.Both),
        new("Period", ".", 0x7C, 11.65, 5.75, 1, 1, KeyLayout.Both),
        new("Slash", "/", 0x88, 12.65, 5.75, 1, 1, KeyLayout.Both),
        new("ShiftRight", "Shift", 0x4F, 13.65, 5.75, 2.75, 1, KeyLayout.Both),
        new("ArrowUp", "Up", 0x67, 17.65, 5.75, 1, 1, KeyLayout.Both),
        new("NumPad1", "1", 0x5D, 19.9, 5.75, 1, 1, KeyLayout.Both),
        new("NumPad2", "2", 0x69, 20.9, 5.75, 1, 1, KeyLayout.Both),
        new("NumPad3", "3", 0x75, 21.9, 5.75, 1, 1, KeyLayout.Both),
        new("NumPadEnter", "Enter", 0x8C, 22.9, 5.75, 1, 2, KeyLayout.Both),
        new("ControlLeft", "Ctrl", 0x05, 1.4, 6.75, 1.5, 1, KeyLayout.Both),
        new("MetaLeft", "Win", 0x11, 2.9, 6.75, 1, 1, KeyLayout.Both),
        new("AltLeft", "Alt", 0x1D, 3.9, 6.75, 1.25, 1, KeyLayout.Both),
        new("Space", "Space", 0x35, 5.15, 6.75, 6.5, 1, KeyLayout.Both),
        new("AltRight", "Alt", 0x59, 11.65, 6.75, 1.25, 1, KeyLayout.Both),
        new("MetaRight", "Win", 0x65, 12.9, 6.75, 1, 1, KeyLayout.Both),
        new("ContextMenu", "Menu", 0x71, 13.9, 6.75, 1, 1, KeyLayout.Both),
        new("ControlRight", "Ctrl", 0x5B, 14.9, 6.75, 1.5, 1, KeyLayout.Both),
        new("ArrowLeft", "Left", 0x73, 16.65, 6.75, 1, 1, KeyLayout.Both),
        new("ArrowDown", "Down", 0x7F, 17.65, 6.75, 1, 1, KeyLayout.Both),
        new("ArrowRight", "Right", 0x8B, 18.65, 6.75, 1, 1, KeyLayout.Both),
        new("NumPad0", "0", 0x81, 19.9, 6.75, 2, 1, KeyLayout.Both),
        new("NumPadDecimal", ".", 0x8D, 21.9, 6.75, 1, 1, KeyLayout.Both),
    ];
}
