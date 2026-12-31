using System.Text;
using System.Text.RegularExpressions;

namespace DeviceMacro.Core;

/// <summary>
/// The variables of macros: texts that have a name. All macros share them, and they are gone when the app closes.
/// Capitals do not count in the names. In the texts of a step, {name} is the value of a variable.
/// </summary>
public sealed partial class MacroVariables
{
    /// <summary>A macro that adds to a text in every round must not take all of the memory.</summary>
    public const int MostLetters = 5_000_000;

    readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, int> _places = [];
    readonly Lock _lock = new();

    /// <summary>The value, or null when there is no such variable.</summary>
    public string? Get(string? name)
    {
        lock (_lock) return _values.GetValueOrDefault(Clean(name));
    }

    /// <summary>Gives the variable a value, and makes it first when there is none.</summary>
    public void Set(string? name, string value)
    {
        string clean = Clean(name);
        if (clean.Length == 0) throw new InvalidOperationException("No variable is chosen.");
        if (value.Length > MostLetters) throw new InvalidOperationException($"The text is too long for the variable \"{clean}\".");
        lock (_lock) _values[clean] = value;
    }

    /// <summary>A name as it is kept: without the braces that mark it in a text.</summary>
    public static string Clean(string? name) => string.Concat((name ?? "").Where(c => c is not ('{' or '}') && !char.IsControl(c))).Trim();

    /// <summary>The text with values in the place of {names}. What is not a variable stays as it is.</summary>
    public string Fill(string text) => !text.Contains('{') ? text : Marks().Replace(text, m => Get(m.Groups[1].Value) ?? m.Value);

    [GeneratedRegex(@"\{([^{}\r\n]+)\}")]
    private static partial Regex Marks();

    /// <summary>The names of the variables that the steps make or change, in their order.</summary>
    public static List<string> Of(IEnumerable<MacroStep> steps) =>
        [.. steps.Where(s => s.Kind != StepKind.SaveVariable).Select(s => Clean(s.Variable)).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>The name, or the first one after it that is not taken: text, text2 and so on.</summary>
    public static string Free(string name, IReadOnlyCollection<string> taken) =>
        Enumerable.Range(1, taken.Count + 1).Select(n => n == 1 ? name : $"{name}{n}").First(n => !taken.Contains(n, StringComparer.OrdinalIgnoreCase));

    /// <summary>Where a data list goes on the next time that its macro is played.</summary>
    internal int this[string list]
    {
        get { lock (_lock) return _places.GetValueOrDefault(list); }
        set { lock (_lock) _places[list] = value; }
    }

    // --- files -------------------------------------------------------------------------

    /// <summary>Writes a value to a file.</summary>
    /// <param name="append">Adds it to the end, on a line of its own, instead of replacing what is there.</param>
    /// <param name="create">Makes the file and its folder when they do not exist.</param>
    internal static void Save(string value, string path, bool append, bool create)
    {
        if (path.Length == 0) throw new InvalidOperationException("Choose the file that the variable is saved to.");
        bool there = File.Exists(path);
        if (!there)
        {
            if (!create) throw new InvalidOperationException($"The file {path} does not exist.");
            if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
        }
        if (!append)
        {
            File.WriteAllText(path, value);
            return;
        }
        // What is added must be in the same encoding as the rest.
        Encoding encoding = new UTF8Encoding(false);
        bool newLine = false;
        if (there && new FileInfo(path).Length > 0)
        {
            using (var reader = new StreamReader(path, encoding, true))
            {
                reader.Peek();
                encoding = reader.CurrentEncoding;
            }
            using var file = File.OpenRead(path);
            var end = new byte[Math.Min(file.Length, encoding.GetByteCount("\n"))];
            file.Seek(-end.Length, SeekOrigin.End);
            file.ReadExactly(end);
            newLine = encoding.GetString(end) != "\n";
        }
        File.AppendAllText(path, (newLine ? Environment.NewLine : "") + value + Environment.NewLine, encoding);
    }

    /// <summary>The lines of a data list, from its file or as they were written. Empty lines at the end do not count.</summary>
    /// <param name="file">Null when the lines are in the step.</param>
    public static List<string> Lines(MacroStep s, string? file)
    {
        if (file is { Length: 0 }) throw new InvalidOperationException("Choose the file of the data list.");
        if (file != null && !File.Exists(file)) throw new InvalidOperationException($"The file {file} was not found.");
        List<string> lines = file != null ? [.. File.ReadAllLines(file)] : [.. (s.Text ?? "").ReplaceLineEndings("\n").Split('\n')];
        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1])) lines.RemoveAt(lines.Count - 1);
        return lines;
    }
}
