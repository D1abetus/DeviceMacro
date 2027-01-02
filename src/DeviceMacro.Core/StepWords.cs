namespace DeviceMacro.Core;

/// <summary>What is chosen in a step, such as a key or a color, when it comes from a variable instead. Each is a text with {names}, by the name of the property.</summary>
public static class StepWords
{
    public const string Key = nameof(MacroStep.Key), Color = nameof(MacroStep.Color), Image = nameof(MacroStep.Image), Macro = nameof(MacroStep.MacroId),
        Profile = nameof(MacroStep.Profile), Printer = nameof(MacroStep.Printer);

    /// <summary>The text in the place of the choice, or null when it is chosen by hand.</summary>
    public static string? Of(MacroStep s, string what) => s.Words?.GetValueOrDefault(what);

    /// <summary>Null goes back to what was chosen by hand.</summary>
    public static void Set(MacroStep s, string what, string? text)
    {
        if (text != null) (s.Words ??= [])[what] = text;
        else if (s.Words?.Remove(what) == true && s.Words.Count == 0) s.Words = null;
    }

    /// <summary>Puts the values in the step. Throws when there is none, because pressing or looking for something else would be worse.</summary>
    internal static void Work(MacroStep s, MacroVariables variables)
    {
        if (s.Words == null) return;
        foreach (var (what, text) in s.Words)
        {
            // It stays from a time when the step asked for something else.
            if (s.Kind == StepKind.Choose && s.Choice != ChoiceOf.Color) continue;
            string name = what switch { Key => "key", Color => "color", Image => "image file", Macro => "macro", Profile => "profile", _ => "printer" };
            if (string.IsNullOrWhiteSpace(text)) throw new InvalidOperationException($"No variable is chosen for the {name}.");
            string value = variables.Fill(text).Trim();
            if (value.Length == 0 || MacroVariables.IsOneVariable(value)) throw new InvalidOperationException($"The variable for the {name}, {text.Trim()}, has no value.");
            switch (what)
            {
                case Key: s.Key = InputKeys.Named(value, variables.KeyName)?.Id ?? throw new InvalidOperationException($"\"{value}\" is not a key that macros can press."); break;
                case Color: s.Color = Rgb.TryParse(value, out var color) ? color.ToHex() : throw new InvalidOperationException($"\"{value}\" is not a color. It must be like #FF0000."); break;
                case Image: (s.Image, s.Frame) = (variables.ImageOf(MacroRunner.FilePath(value)), null); break;
                case Macro: s.MacroId = variables.MacroNamed(value) ?? throw new InvalidOperationException($"There is no macro called \"{value}\"."); break;
                case Profile: s.Profile = value; break;
                case Printer: s.Printer = value; break;
            }
        }
        s.Words = null;
    }
}
