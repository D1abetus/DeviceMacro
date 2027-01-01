using System.Text.RegularExpressions;

namespace DeviceMacro.Core;

/// <summary>A word that was read from the screen, and where it is.</summary>
public readonly record struct ScreenWord(string Text, Area Area);

/// <summary>A spot of something that was found on the screen.</summary>
public enum SpotOn { Middle, TopLeft, Top, TopRight, Left, Right, BottomLeft, Bottom, BottomRight, Any }

/// <summary>Which one the mouse goes to when the same text is in many places.</summary>
public enum WhichPlace { Top, Bottom, Left, Right, Center, Mouse, Any, None }

/// <summary>A text of a step that is on the screen, and all the places where it is.</summary>
public sealed record FoundText(string Text, IReadOnlyList<Area> Places);

/// <summary>Finds texts among the words that were read from the screen.</summary>
public static partial class ScreenText
{
    /// <summary>The first text of the list that is there. The order of the list decides, not the place on the screen.</summary>
    public static FoundText? Find(IReadOnlyList<IReadOnlyList<ScreenWord>> lines, IEnumerable<string> texts, bool wholeWords)
    {
        foreach (string text in texts)
        {
            var places = lines.SelectMany(l => FindIn(l, text, wholeWords)).ToList();
            if (places.Count > 0) return new(text.Trim(), places);
        }
        return null;
    }

    /// <summary>
    /// Reading a picture often joins or splits words, so spaces make no difference. Capital letters and the dots and accents of letters
    /// make none either, because a reader for another language leaves the dots out.
    /// </summary>
    static IEnumerable<Area> FindIn(IReadOnlyList<ScreenWord> line, string text, bool wholeWords)
    {
        string wanted = Plain(text);
        if (wanted.Length == 0) yield break;
        var words = line.Select(w => (Text: Plain(w.Text), w.Area)).Where(w => w.Text.Length > 0).ToList();
        string all = string.Concat(words.Select(w => w.Text));
        // Alone, 1 and I are too often something else.
        if (wanted.Length > 1) (wanted, all) = (Alike(wanted), Alike(all));
        // Which word each letter is in, and the how manieth of it.
        var at = words.SelectMany((w, i) => Enumerable.Range(0, w.Text.Length).Select(j => (Word: i, Letter: j))).ToArray();
        for (int start = 0; (start = all.IndexOf(wanted, start, StringComparison.Ordinal)) >= 0;)
        {
            int last = start + wanted.Length - 1;
            if (wholeWords && (Goes(start - 1, start) || Goes(last, last + 1)))
            {
                start++;
                continue;
            }
            var (first, end) = (at[start], at[last]);
            // Letters are about as wide as each other, which is near enough for a part of a word.
            int left = Along(words[first.Word], first.Letter), right = Along(words[end.Word], end.Letter + 1);
            var over = words[first.Word..(end.Word + 1)];
            int top = over.Min(w => w.Area.Y), bottom = over.Max(w => w.Area.Y + w.Area.Height);
            yield return new(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
            start = last + 1;
        }

        // Whether a word goes on from one letter to the next.
        bool Goes(int a, int b) => a >= 0 && b < all.Length && at[a].Word == at[b].Word && char.IsLetterOrDigit(all[a]) && char.IsLetterOrDigit(all[b]);
        static int Along((string Text, Area Area) w, int letters) => w.Area.X + w.Area.Width * letters / w.Text.Length;
    }

    // --- reading all of it -------------------------------------------------------------

    /// <summary>Everything that was read, as one text with a line for each line on the screen.</summary>
    /// <param name="clean">Takes out what reading a picture adds, and puts together the sentences and words that were cut at the end of a line.</param>
    public static string Of(IReadOnlyList<IReadOnlyList<ScreenWord>> lines, bool clean)
    {
        var all = lines.Select(l => string.Join(' ', l.Select(w => w.Text)));
        if (!clean) return string.Join(Environment.NewLine, all.Where(l => !string.IsNullOrWhiteSpace(l)));
        var whole = new List<string>();
        foreach (string line in all.Select(CleanLine).Where(l => l.Length > 0))
        {
            // A line that begins with a small letter goes on from the one above, unless that ended its sentence.
            if (whole.Count == 0 || !char.IsLower(line[0]) || ".!?:;".Contains(whole[^1][^1])) whole.Add(line);
            // A word that was cut in two. A hyphen with a space before it is a dash.
            else if (whole[^1] is [.., var letter, '-' or '\u00AD' or '\u2010'] && char.IsLetter(letter)) whole[^1] = whole[^1][..^1] + line;
            else whole[^1] += " " + line;
        }
        return string.Join(Environment.NewLine, whole);
    }

    /// <summary>Edges, bullets and dirt that reading takes for letters. Only alone: inside a word or an address they belong there.</summary>
    const string Stray = "|\u00A6\u2022\u00B7\u25CF\u25CB\u25A0\u25A1\u25AA\u25AB\u25BA\u25B6~^`\u00B4\u00A8\u00AC\u00AF_\uFFFD";

    static string CleanLine(string line)
    {
        string text = string.Concat(line.Where(c => !char.IsControl(c) || c == '\t'));
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(w => !w.All(Stray.Contains)));
        return AfterBracket().Replace(BeforeMark().Replace(text, "$1"), "$1");
    }

    [GeneratedRegex(@" ([,.;:!?)\]]+)(?= |$)")]
    private static partial Regex BeforeMark();
    [GeneratedRegex(@"((?:^| )[(\[]) ")]
    private static partial Regex AfterBracket();

    static string Plain(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)).Select(c => Bare(char.ToUpperInvariant(c))));

    /// <summary>Letters and numbers that a reader takes for each other: it often reads "OK" as "0K".</summary>
    static string Alike(string plain) => plain.Replace('0', 'O').Replace('1', 'I').Replace('L', 'I').Replace('|', 'I');

    static char Bare(char c) => c switch
    {
        'À' or 'Á' or 'Â' or 'Ã' or 'Ä' or 'Å' => 'A',
        'Ç' or 'Č' or 'Ć' => 'C',
        'È' or 'É' or 'Ê' or 'Ë' => 'E',
        'Ì' or 'Í' or 'Î' or 'Ï' => 'I',
        'Ñ' => 'N',
        'Ò' or 'Ó' or 'Ô' or 'Õ' or 'Ö' or 'Ø' => 'O',
        'Š' or 'Ś' => 'S',
        'Ù' or 'Ú' or 'Û' or 'Ü' => 'U',
        'Ý' => 'Y',
        'Ž' or 'Ź' or 'Ż' => 'Z',
        '’' or '‘' or '´' or '`' => '\'',
        '“' or '”' => '"',
        '–' or '—' => '-',
        _ => c
    };

    /// <summary>The place that the mouse goes to. Null when there are many and the step wants the mouse to stay then.</summary>
    /// <param name="searched">The part of the screen that was read.</param>
    public static Area? Choose(IReadOnlyList<Area> places, WhichPlace which, Area searched, (int X, int Y)? mouse)
    {
        if (places.Count < 2) return places.Count == 1 ? places[0] : null;
        return which switch
        {
            WhichPlace.None => null,
            WhichPlace.Any => places[Random.Shared.Next(places.Count)],
            WhichPlace.Center => Nearest(searched.Middle),
            WhichPlace.Mouse => Nearest(mouse ?? searched.Middle),
            WhichPlace.Bottom => First(a => -a.Middle.Y, a => a.X),
            WhichPlace.Left => First(a => a.X, a => a.Y),
            WhichPlace.Right => First(a => -a.X - a.Width, a => a.Y),
            _ => First(a => a.Middle.Y, a => a.X)
        };

        Area Nearest((int X, int Y) spot) => places.MinBy(a => Math.Pow(a.Middle.X - spot.X, 2) + Math.Pow(a.Middle.Y - spot.Y, 2));

        // Words on the same row can be a pixel or two apart, so what is nearly level counts as level.
        Area First(Func<Area, int> order, Func<Area, int> then)
        {
            var first = places.MinBy(order);
            return places.Where(a => order(a) <= order(first) + first.Height / 2).MinBy(then);
        }
    }
}
