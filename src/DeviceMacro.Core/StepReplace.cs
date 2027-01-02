namespace DeviceMacro.Core;

/// <summary>Finds the same text, key, image or color in many steps and changes it in all of them.</summary>
public static class StepReplace
{
    /// <summary>A change that gives null when the step does not have what is looked for.</summary>
    static MacroStep? Changed(MacroStep s, Func<MacroStep, bool> change)
    {
        var now = s.Copy();
        bool any = change(now);
        if (now.If is { } inside) any |= change(inside);
        return any ? now : null;
    }

    /// <summary>A text anywhere in the step: what it types, files, windows, questions and names of variables and labels. Without what it is replaced with, only tells whether it is there.</summary>
    public static MacroStep? Text(MacroStep s, string from, string to, bool exact = false)
    {
        if (from.Length == 0) return null;
        var how = exact ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return Changed(s, x =>
        {
            bool any = false;
            string? In(string? text)
            {
                if (text == null || !text.Contains(from, how)) return text;
                any = true;
                return text.Replace(from, to, how);
            }
            (x.Text, x.Target, x.Arguments, x.Title, x.To, x.Label) = (In(x.Text), In(x.Target), In(x.Arguments), In(x.Title), In(x.To), In(x.Label));
            (x.Variable, x.FoundVariable, x.SpotVariable) = (In(x.Variable), In(x.FoundVariable), In(x.SpotVariable));
            x.Texts = x.Texts?.Select(t => In(t)!).ToList();
            x.Words = x.Words?.ToDictionary(w => w.Key, w => In(w.Value)!);
            x.Numbers = x.Numbers?.ToDictionary(n => n.Key, n => In(n.Value)!);
            return any;
        });
    }

    public static MacroStep? Key(MacroStep s, string from, string to) => Changed(s, x =>
    {
        bool any = false;
        List<string>? In(List<string>? keys)
        {
            if (keys == null || !keys.Contains(from)) return keys;
            any = true;
            return [.. keys.Select(k => k == from ? to : k).Distinct()];
        }
        if (x.Key == from) (x.Key, any) = (to, true);
        (x.Shortcut, x.Modifiers) = (In(x.Shortcut), In(x.Modifiers));
        return any;
    });

    public static MacroStep? Image(MacroStep s, string from, string to) => Changed(s, x =>
    {
        if (x.Image != from) return false;
        // The frame was for the old one.
        (x.Image, x.Frame) = (to, from == to ? x.Frame : null);
        return true;
    });

    public static MacroStep? Color(MacroStep s, string from, string to) => Changed(s, x =>
    {
        if (!string.Equals(x.Color?.Trim(), from.Trim(), StringComparison.OrdinalIgnoreCase)) return false;
        x.Color = to;
        return true;
    });

    /// <summary>What the steps use, each once, in the order of the steps.</summary>
    public static List<string> Keys(IEnumerable<MacroStep> steps) => [.. Inner(steps).SelectMany(s => new[] { s.Key }.Concat(s.Shortcut ?? []).Concat(s.Modifiers ?? [])).OfType<string>().Where(k => k.Length > 0).Distinct()];
    public static List<string> Images(IEnumerable<MacroStep> steps) => [.. Inner(steps).Select(s => s.Image).OfType<string>().Where(i => i.Length > 0).Distinct()];
    public static List<string> Colors(IEnumerable<MacroStep> steps) => [.. Inner(steps).Select(s => s.Color?.Trim().ToUpperInvariant()).OfType<string>().Where(c => c.Length > 0).Distinct()];

    static IEnumerable<MacroStep> Inner(IEnumerable<MacroStep> steps) => steps.SelectMany(s => s.If == null ? new[] { s } : [s, s.If]);
}
