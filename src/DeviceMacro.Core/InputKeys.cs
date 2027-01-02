namespace DeviceMacro.Core;

/// <summary>A key a macro can press. Scan codes are what games read; Vk is used where a scan code alone is not enough.</summary>
public sealed record InputKey(string Id, string Label, ushort Scan, bool Extended = false, ushort Vk = 0);

public static class InputKeys
{
    static readonly Dictionary<string, InputKey> Map = Build();

    public static IReadOnlyCollection<InputKey> All => Map.Values;
    public static InputKey? Find(string? id) => id != null && Map.TryGetValue(id, out var k) ? k : null;
    public static string Label(string? id) => Find(id)?.Label ?? id ?? "?";
    /// <summary>The key with this name, as <paramref name="label"/> or the American keyboard calls it. Null when there is none.</summary>
    public static InputKey? Named(string name, Func<string, string> label) => Find(name)
        ?? All.FirstOrDefault(k => string.Equals(label(k.Id), name, StringComparison.OrdinalIgnoreCase)) ?? All.FirstOrDefault(k => string.Equals(k.Label, name, StringComparison.OrdinalIgnoreCase));
    public static bool IsModifier(string id) => id is "ControlLeft" or "ControlRight" or "ShiftLeft" or "ShiftRight"
        or "AltLeft" or "AltRight" or "MetaLeft" or "MetaRight";

    static Dictionary<string, InputKey> Build()
    {
        var m = new Dictionary<string, InputKey>();
        void Add(string id, string label, int scan, bool ext = false, int vk = 0) => m[id] = new(id, label, (ushort)scan, ext, (ushort)vk);
        void Run(string prefix, string letters, int first)
        {
            for (int i = 0; i < letters.Length; i++) Add(prefix + letters[i], letters[i].ToString(), first + i);
        }

        Run("Key", "QWERTYUIOP", 0x10);
        Run("Key", "ASDFGHJKL", 0x1E);
        Run("Key", "ZXCVBNM", 0x2C);
        Run("Digit", "1234567890", 0x02);
        for (int i = 1; i <= 10; i++) Add($"F{i}", $"F{i}", 0x3A + i);
        Add("F11", "F11", 0x57);
        Add("F12", "F12", 0x58);
        for (int i = 13; i <= 23; i++) Add($"F{i}", $"F{i}", 0x64 + i - 13);
        Add("F24", "F24", 0x76);

        Add("Escape", "Esc", 0x01);
        Add("Minus", "-", 0x0C);
        Add("Equal", "=", 0x0D);
        Add("Backspace", "Backspace", 0x0E);
        Add("Tab", "Tab", 0x0F);
        Add("BracketLeft", "[", 0x1A);
        Add("BracketRight", "]", 0x1B);
        Add("Enter", "Enter", 0x1C);
        Add("Semicolon", ";", 0x27);
        Add("Quote", "'", 0x28);
        Add("Backquote", "`", 0x29);
        Add("Backslash", "\\", 0x2B);
        Add("Comma", ",", 0x33);
        Add("Period", ".", 0x34);
        Add("Slash", "/", 0x35);
        Add("Space", "Space", 0x39);
        Add("CapsLock", "Caps Lock", 0x3A);
        Add("IntlBackslash", "<", 0x56);

        Add("ControlLeft", "Ctrl", 0x1D);
        Add("ControlRight", "Right Ctrl", 0x1D, true);
        Add("ShiftLeft", "Shift", 0x2A);
        Add("ShiftRight", "Right Shift", 0x36);
        Add("AltLeft", "Alt", 0x38);
        Add("AltRight", "Right Alt", 0x38, true);
        Add("MetaLeft", "Win", 0x5B, true);
        Add("MetaRight", "Right Win", 0x5C, true);
        Add("ContextMenu", "Menu", 0x5D, true);

        Add("Insert", "Insert", 0x52, true);
        Add("Delete", "Delete", 0x53, true);
        Add("Home", "Home", 0x47, true);
        Add("End", "End", 0x4F, true);
        Add("PageUp", "Page Up", 0x49, true);
        Add("PageDown", "Page Down", 0x51, true);
        Add("ArrowUp", "Up", 0x48, true);
        Add("ArrowDown", "Down", 0x50, true);
        Add("ArrowLeft", "Left", 0x4B, true);
        Add("ArrowRight", "Right", 0x4D, true);
        Add("PrintScreen", "Print Screen", 0x37, true);
        Add("ScrollLock", "Scroll Lock", 0x46);
        Add("Pause", "Pause", 0x45, false, 0x13);
        Add("NumLock", "Num Lock", 0x45, true, 0x90);

        int[] pad = [0x52, 0x4F, 0x50, 0x51, 0x4B, 0x4C, 0x4D, 0x47, 0x48, 0x49];
        for (int i = 0; i < 10; i++) Add($"NumPad{i}", $"Num {i}", pad[i]);
        Add("NumPadDecimal", "Num .", 0x53);
        Add("NumPadAdd", "Num +", 0x4E);
        Add("NumPadSubtract", "Num -", 0x4A);
        Add("NumPadMultiply", "Num *", 0x37);
        Add("NumPadDivide", "Num /", 0x35, true);
        Add("NumPadEnter", "Num Enter", 0x1C, true);
        return m;
    }
}
