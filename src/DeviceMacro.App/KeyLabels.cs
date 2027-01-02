using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>What is printed on the keys of the chosen keyboard.</summary>
public static class KeyLabels
{
    public static readonly (string Name, Keyboards Value)[] Layouts =
    [
        ("Nordic (Finnish, Swedish)", Keyboards.Nordic), ("American (US)", Keyboards.UnitedStates), ("British (UK)", Keyboards.UnitedKingdom),
        ("German", Keyboards.German), ("French", Keyboards.French), ("Spanish", Keyboards.Spanish)
    ];

    static readonly Dictionary<Keyboards, Dictionary<string, string>> Printing = new()
    {
        [Keyboards.UnitedStates] = [],
        [Keyboards.Nordic] = new()
        {
            ["Backquote"] = "§", ["Minus"] = "+", ["Equal"] = "´", ["BracketLeft"] = "Å", ["BracketRight"] = "¨",
            ["Semicolon"] = "Ö", ["Quote"] = "Ä", ["IsoHash"] = "'", ["IntlBackslash"] = "<", ["Slash"] = "-"
        },
        [Keyboards.UnitedKingdom] = new() { ["IsoHash"] = "#", ["IntlBackslash"] = "\\" },
        [Keyboards.German] = new()
        {
            ["KeyY"] = "Z", ["KeyZ"] = "Y", ["Backquote"] = "^", ["Minus"] = "ß", ["Equal"] = "´", ["BracketLeft"] = "Ü", ["BracketRight"] = "+",
            ["Semicolon"] = "Ö", ["Quote"] = "Ä", ["IsoHash"] = "#", ["IntlBackslash"] = "<", ["Slash"] = "-"
        },
        [Keyboards.French] = new()
        {
            ["KeyQ"] = "A", ["KeyA"] = "Q", ["KeyW"] = "Z", ["KeyZ"] = "W", ["Semicolon"] = "M", ["KeyM"] = ",", ["Comma"] = ";", ["Period"] = ":", ["Slash"] = "!",
            ["Backquote"] = "²", ["Minus"] = ")", ["Equal"] = "=", ["BracketLeft"] = "^", ["BracketRight"] = "$", ["Quote"] = "Ù", ["IsoHash"] = "*", ["IntlBackslash"] = "<"
        },
        [Keyboards.Spanish] = new()
        {
            ["Backquote"] = "º", ["Minus"] = "'", ["Equal"] = "¡", ["BracketLeft"] = "`", ["BracketRight"] = "+", ["Semicolon"] = "Ñ", ["Quote"] = "´",
            ["IsoHash"] = "Ç", ["IntlBackslash"] = "<", ["Slash"] = "-"
        }
    };

    // An English Windows says nothing about the letters on a European keyboard, so those use the table.
    static readonly bool WindowsIsEnglish = (WindowsInput.LocalLabel("Semicolon") ?? ";") == ";";

    public static Keyboards Layout { get; set; }

    /// <summary>The short text for a key on the keyboard picture.</summary>
    public static string OnKey(KeyInfo k) => k.Label.Length == 1 && !k.Id.StartsWith("NumPad") ? Printed(k.Id) ?? k.Label : k.Label;

    /// <summary>The name of a key in a macro.</summary>
    public static string InMacro(string? id) =>
        InputKeys.Find(id) is { Label.Length: 1 } k ? Printed(k.Id) ?? k.Label : InputKeys.Label(id);

    /// <summary>What a key writes on this keyboard, or null when only Windows knows it. Of the digits and signs only what comes without Shift is known.</summary>
    public static string? Written(string id, bool shift) => id == "Space" ? " " : id.StartsWith("NumPad") || InMacro(id) is not { Length: 1 } label ? null
        : char.IsLetter(label[0]) ? shift ? label.ToUpperInvariant() : label.ToLowerInvariant() : shift ? null : label;

    static string? Printed(string id)
    {
        // Danish and Norwegian keyboards differ a little from the table, and Windows knows how.
        if (Layout == Keyboards.Nordic && !WindowsIsEnglish) return WindowsInput.LocalLabel(id);
        // The key left of a tall Enter shares its code with the backslash of the American layout.
        if (id == "Backslash" && Layout != Keyboards.UnitedStates) id = "IsoHash";
        return Printing[Layout].GetValueOrDefault(id);
    }
}
