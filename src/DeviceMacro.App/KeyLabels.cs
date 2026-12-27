using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>What is printed on the keys: the Nordic letters, or those of the person's own Windows language.</summary>
public static class KeyLabels
{
    static readonly Dictionary<string, string> Nordic = new()
    {
        ["Backquote"] = "§", ["Minus"] = "+", ["Equal"] = "´", ["BracketLeft"] = "Å", ["BracketRight"] = "¨",
        ["Semicolon"] = "Ö", ["Quote"] = "Ä", ["IsoHash"] = "'", ["IntlBackslash"] = "<", ["Slash"] = "-"
    };

    // An English Windows says nothing about the letters on a European keyboard, so those use Nordic.
    static readonly bool WindowsIsEnglish = (WindowsInput.LocalLabel("Semicolon") ?? ";") == ";";

    public static bool IsNordic { get; set; } = true;

    /// <summary>The short text for a key on the keyboard picture.</summary>
    public static string OnKey(KeyInfo k) => k.Label.Length == 1 && !k.Id.StartsWith("NumPad") ? Printed(k.Id) ?? k.Label : k.Label;

    /// <summary>The name of a key in a macro.</summary>
    public static string InMacro(string? id) =>
        InputKeys.Find(id) is { Label.Length: 1 } k ? Printed(k.Id) ?? k.Label : InputKeys.Label(id);

    static string? Printed(string id) => !IsNordic ? null
        : WindowsIsEnglish ? Nordic.GetValueOrDefault(id) : WindowsInput.LocalLabel(id);
}
