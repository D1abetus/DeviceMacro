namespace DeviceMacro.Core;

/// <summary>The order of the macros in the folders.</summary>
public enum MacroSort { Oldest, Newest, Name, NameBack, Own }

public sealed partial class Config
{
    public MacroSort MacroSort { get; set; }
    /// <summary>The ids of the macros in the order that the person has dragged them to. A macro that is not in it is after the others.</summary>
    public List<string> MacroOrder { get; set; } = [];
    /// <summary>The folders without macros are in sight in the list of folders. Otherwise they are behind one line.</summary>
    public bool ShowEmptyFolders { get; set; }
    /// <summary>The folders show the macros as rows instead of cards.</summary>
    public bool MacroRows { get; set; }

    /// <summary>The macros of a folder, or all of them for null, with the favourites first. New macros go to the end of the list, so its order is that of their dates.</summary>
    public IEnumerable<Macro> MacrosOf(string? folder)
    {
        var macros = Macros.Where(m => folder == null || m.Folder == folder);
        return Sorted(macros).OrderByDescending(m => m.Starred == true);
    }

    IEnumerable<Macro> Sorted(IEnumerable<Macro> macros)
    {
        if (MacroSort == MacroSort.Own)
        {
            var at = MacroOrder.Index().ToDictionary(i => i.Item, i => i.Index);
            return macros.OrderBy(m => at.GetValueOrDefault(m.Id, int.MaxValue));
        }
        return MacroSort switch
        {
            MacroSort.Newest => macros.Reverse(),
            MacroSort.Name => macros.OrderBy(m => m.Name, NameOrder.Instance),
            MacroSort.NameBack => macros.OrderByDescending(m => m.Name, NameOrder.Instance),
            _ => macros
        };
    }

    /// <summary>Puts macros to another place among the others. From then on the order is the person's own, and it begins from the one that was in use.</summary>
    /// <param name="before">The one that comes after them, or null when they go to the end.</param>
    /// <param name="last">The one that they come after when there is none to come before.</param>
    public void PlaceMacros(IReadOnlyList<Macro> moved, Macro? before, Macro? last = null)
    {
        var order = Sorted(Macros).Except(moved).ToList();
        int at = before != null ? order.IndexOf(before) : last != null ? order.IndexOf(last) + 1 : order.Count;
        order.InsertRange(at < 0 ? order.Count : at, moved);
        (MacroOrder, MacroSort) = ([.. order.Select(m => m.Id)], MacroSort.Own);
    }
}

/// <summary>Capital and small letters are the same, "Step 2" comes before "Step 10", and å, ä and ö come after z. The app has no language data of Windows to ask.</summary>
public sealed class NameOrder : IComparer<string>
{
    public static readonly NameOrder Instance = new();

    static int Rank(char c) => char.ToLowerInvariant(c) switch { 'å' => 'z' + 1, 'ä' => 'z' + 2, 'ö' => 'z' + 3, var l when l > 'z' => l + 3, var l => l };

    public int Compare(string? x, string? y)
    {
        var (a, b) = ((x ?? "").Trim(), (y ?? "").Trim());
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
            {
                var (m, n) = (Number(a, ref i), Number(b, ref j));
                int by = m.Length != n.Length ? m.Length - n.Length : string.CompareOrdinal(m, n);
                if (by != 0) return by;
            }
            else if (Rank(a[i++]) - Rank(b[j++]) is var by and not 0) return by;
        }
        return (a.Length - i) - (b.Length - j);
    }

    /// <summary>The digits from here on, without the zeros in front.</summary>
    static string Number(string s, ref int i)
    {
        int from = i;
        while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
        return s[from..i].TrimStart('0');
    }
}
