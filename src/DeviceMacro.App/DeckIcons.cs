using System.IO.Compression;

namespace DeviceMacro.App;

/// <summary>An icon of the library, drawn with lines on 24 by 24.</summary>
/// <param name="Path">In the form of SVG paths.</param>
public sealed record DeckIcon(string Name, string Category, string Words, string Path)
{
    /// <summary>The name as it is read, such as "Player play".</summary>
    public string Title => char.ToUpperInvariant(Name[0]) + Name[1..].Replace('-', ' ');
}

/// <summary>The icons for the keys of a Stream Deck: the outline icons of Tabler Icons (MIT license, by Paweł Kuna), which are in the program itself.</summary>
public static class DeckIcons
{
    static readonly Lazy<Dictionary<string, DeckIcon>> Library = new(() =>
    {
        using var packed = typeof(DeckIcons).Assembly.GetManifestResourceStream("deck-icons.txt.gz")!;
        using var text = new StreamReader(new GZipStream(packed, CompressionMode.Decompress));
        var all = new Dictionary<string, DeckIcon>();
        while (text.ReadLine() is { } line)
            if (line.Split('\t') is [var name, var category, var words, var path]) all[name] = new(name, category, words, path);
        return all;
    });

    public static IReadOnlyCollection<DeckIcon> All => Library.Value.Values;
    public static IEnumerable<string> Categories => All.Select(i => i.Category).Where(c => c.Length > 0).Distinct().Order();
    public static DeckIcon? Find(string? name) => name == null ? null : Library.Value.GetValueOrDefault(name);
    /// <summary>The same icon crossed over, or null when there is none.</summary>
    public static string? Crossed(string name) => Library.Value.ContainsKey(name + "-off") ? name + "-off" : null;

    /// <summary>The icons whose name or words have every word of the text, the best first.</summary>
    public static IReadOnlyList<DeckIcon> Search(string text, string? category = null)
    {
        string[] words = text.ToLowerInvariant().Split([' ', '-', ','], StringSplitOptions.RemoveEmptyEntries);
        int Rank(DeckIcon i)
        {
            string[] names = i.Name.Split('-');
            int sum = 0;
            foreach (string w in words)
                if (i.Name == w) sum += 0;
                else if (names[0] == w) sum += 1;
                else if (names.Contains(w)) sum += 2;
                else if (i.Words.Split(',').Contains(w)) sum += 3;
                else if (names.Any(n => n.StartsWith(w))) sum += 4;
                else if (i.Words.Contains(w) || i.Category.Contains(w, StringComparison.OrdinalIgnoreCase)) sum += 6;
                else return -1;
            return sum * 100 + names.Length;
        }
        return [.. All.Where(i => category == null || i.Category == category).Select(i => (Icon: i, Rank: Rank(i))).Where(i => i.Rank >= 0).OrderBy(i => i.Rank).Select(i => i.Icon)];
    }
}
