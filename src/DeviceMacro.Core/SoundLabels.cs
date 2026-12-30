using System.Globalization;
using System.Text;

namespace DeviceMacro.Core;

/// <summary>A text at a spot of a sound, or over a part of it when To is after From.</summary>
public sealed record SoundLabel(int From, int To, string Text);

/// <summary>A part of a sound that became another length. Without Stretch the old part is gone and something else is there.</summary>
public readonly record struct Splice(int From, int To, int Length, bool Stretch = false);

public static class SoundLabels
{
    /// <summary>Labels stay with the sound that they are about when something before them is cut, added or stretched.</summary>
    /// <param name="splices">In order, with places in the old sound, and not on top of each other.</param>
    public static IReadOnlyList<SoundLabel> Move(IReadOnlyList<SoundLabel> labels, IReadOnlyList<Splice> splices)
    {
        if (splices.Count == 0 || labels.Count == 0) return labels;
        int Place(int at, bool start)
        {
            long moved = at;
            foreach (var s in splices)
            {
                // What is added right at a label goes before its start, but after its end.
                if (s.To < at || s.To == at && (start || s.From < s.To)) moved += s.Length - (s.To - s.From);
                else if (s.From < at) moved += s.Stretch ? (long)((at - s.From) * ((double)s.Length / (s.To - s.From) - 1)) : start ? s.To - at + s.Length - (s.To - s.From) : s.From - at;
            }
            return (int)Math.Max(0, moved);
        }
        return [.. labels.Where(l => !splices.Any(s => !s.Stretch && s.To > s.From && s.From <= l.From && l.To <= s.To && l.From < s.To))
            .Select(l => Place(l.From, true) is var from ? l with { From = from, To = l.To == l.From ? from : Math.Max(from, Place(l.To, false)) } : l)];
    }

    /// <summary>Audacity reads and writes the same kind of file.</summary>
    public static string FileOf(string sound) => sound + ".labels.txt";

    /// <summary>Saves the labels beside the sound. Without labels an old file of them is taken away.</summary>
    public static void Save(string sound, IReadOnlyList<SoundLabel> labels, int rate)
    {
        string file = FileOf(sound);
        if (labels.Count == 0)
        {
            // Someone's own text file could have the same name.
            if (File.Exists(file) && Read(file, rate, int.MaxValue) is { Count: > 0 }) File.Delete(file);
            return;
        }
        string Seconds(int at) => ((double)at / rate).ToString("0.000000", CultureInfo.InvariantCulture);
        File.WriteAllText(file, string.Concat(labels.Select(l => $"{Seconds(l.From)}\t{Seconds(l.To)}\t{l.Text}\n")), new UTF8Encoding(false));
    }

    public static IReadOnlyList<SoundLabel> Load(string sound, int rate, int length) => File.Exists(FileOf(sound)) ? Read(FileOf(sound), rate, length) : [];

    static List<SoundLabel> Read(string file, int rate, int length)
    {
        if (new FileInfo(file).Length > 5_000_000) return [];
        var labels = new List<SoundLabel>();
        foreach (string line in File.ReadLines(file))
        {
            string[] parts = line.Split('\t', 3);
            if (parts.Length < 2 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double a) || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double b)) continue;
            if (!double.IsFinite(a) || !double.IsFinite(b)) continue;
            int At(double seconds) => (int)Math.Clamp(Math.Round(seconds * rate), 0, length);
            labels.Add(new(At(a), Math.Max(At(a), At(b)), parts.Length > 2 ? parts[2].Trim() : ""));
        }
        return [.. labels.OrderBy(l => l.From)];
    }
}
