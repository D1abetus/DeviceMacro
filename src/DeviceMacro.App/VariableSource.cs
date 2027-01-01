using Avalonia.Controls;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>A variable, and the step that makes it. With many steps alike, the names alone would not tell which one is whose.</summary>
sealed record VariableSource(string Name, string From)
{
    /// <summary>The variables of all macros, those of the open macro first.</summary>
    /// <param name="mine">The steps of the open macro as they are now.</param>
    public static List<VariableSource> All(IEnumerable<MacroStep> mine, IEnumerable<Macro> macros)
    {
        var all = new List<VariableSource>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(MacroStep s, string where)
        {
            foreach (string name in MacroVariables.MadeBy(s))
                if (seen.Add(name)) all.Add(new(name, $"{where}: {Cut(MacroText.What(s), 60)}"));
        }
        foreach (var (i, s) in mine.Index()) Add(s, $"line {i + 1}");
        foreach (var m in macros) foreach (var s in m.AllSteps) Add(s, $"in {Cut(m.Name, 30)}");
        return all;
    }

    static string Cut(string text, int most) => text.Length > most ? text[..most] + "…" : text;

    /// <summary>For lists.</summary>
    public override string ToString() => $"{Name}  ({From})";

    public MenuItem Line()
    {
        // Plain text blocks, because a menu header would swallow underscores.
        var from = Ui.Hint(From);
        from.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        return new() { Header = Ui.Row(new TextBlock { Text = Name }, from) };
    }
}
