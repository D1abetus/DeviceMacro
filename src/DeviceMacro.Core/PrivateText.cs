using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace DeviceMacro.Core;

/// <summary>Something in a picture that may be private.</summary>
/// <param name="Kind">What it looks like, for the person.</param>
public readonly record struct PrivateFind(string Kind, string Text, Area Area);

/// <summary>Looks for e-mail addresses, phone numbers and other private things among the words that were read from a picture. It only guesses, so the person always looks at the result.</summary>
public static partial class PrivateText
{
    [GeneratedRegex(@"[\w.+\-]+ ?@ ?[\w\-]+(?:\.[\w\-]+)+")]
    private static partial Regex Mail();
    [GeneratedRegex(@"\b[A-Z]{2}\d{2}(?: ?[A-Z0-9]{4}){2,7}(?: ?[A-Z0-9]{1,3})?\b")]
    private static partial Regex Account();
    [GeneratedRegex(@"(?<![\d.,])\d(?:[ \-]?\d){12,18}(?![\d.,]*\d)")]
    private static partial Regex Card();
    /// <summary>The Finnish one: the birthday, a mark for the century, a number and a letter that checks them.</summary>
    [GeneratedRegex(@"\b(\d{6})[-+A-FU-Y](\d{3})([0-9A-Y])\b")]
    private static partial Regex Person();
    [GeneratedRegex(@"(?<![\d.])\d{1,3}(?:\.\d{1,3}){3}(?![\d.]*\d)")]
    private static partial Regex Address();
    [GeneratedRegex(@"(?<![\w.,:/\-])(?:\(?\+ ?\d{1,3}\)?|\(?0)(?:[ \-./]{0,2}\(?\d\)?){5,13}(?![\w:/]|[.,]\d)")]
    private static partial Regex Phone();
    [GeneratedRegex(@"^(?:\d{1,2}[./\-]\d{1,2}[./\-]\d{2,4}|\d{4}[./\-]\d{1,2}[./\-]\d{1,2})\b")]
    private static partial Regex Day();
    [GeneratedRegex(@"\b(?:password|passcode|pin(?: code)?|salasana|tunnusluku)\b ?[:=] ?(\S+)", RegexOptions.IgnoreCase)]
    private static partial Regex Secret();

    /// <summary>The surest kinds come first, because a card number has a phone number in it.</summary>
    static readonly (string Kind, Func<Regex> Look, Func<Match, bool> Fits)[] Kinds =
    [
        ("Password", Secret, _ => true), ("E-mail address", Mail, _ => true), ("Bank account", Account, m => IsAccount(m.Value)), ("Card number", Card, m => IsCard(m.Value)),
        ("Personal identity code", Person, m => "0123456789ABCDEFHJKLMNPRSTUVWXY"[int.Parse(m.Groups[1].Value + m.Groups[2].Value) % 31] == m.Groups[3].Value[0]),
        ("IP address", Address, m => m.Value.Split('.').All(p => int.Parse(p) < 256)), ("Phone number", Phone, m => !Day().IsMatch(m.Value) && m.Value.Count(char.IsAsciiDigit) >= 7)
    ];

    /// <param name="own">Words that the person wants to hide too, such as names.</param>
    public static List<PrivateFind> Find(IReadOnlyList<IReadOnlyList<ScreenWord>> lines, IEnumerable<string> own)
    {
        var found = new List<PrivateFind>();
        foreach (var line in lines)
        {
            string all = string.Join(' ', line.Select(w => w.Text));
            bool[] taken = new bool[all.Length];
            foreach (var (kind, look, fits) in Kinds)
                foreach (Match m in look().Matches(all))
                {
                    // Only the word after "password:", so that it still shows what was there.
                    var part = kind == "Password" ? m.Groups[1] : (Capture)m;
                    if (taken.AsSpan(part.Index, part.Length).Contains(true) || !fits(m)) continue;
                    taken.AsSpan(part.Index, part.Length).Fill(true);
                    found.Add(new(kind, part.Value, PlaceOf(line, part.Index, part.Length)));
                }
        }
        foreach (string word in own.Select(w => w.Trim()).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            if (ScreenText.Find(lines, [word], false) is { } f) found.AddRange(f.Places.Select(p => new PrivateFind("Your own word", word, p)));
        // A tall picture is read in parts that go over each other, so the same one can be there twice.
        var once = new List<PrivateFind>();
        foreach (var f in found) if (!once.Any(o => o.Text == f.Text && !o.Area.Within(f.Area).IsEmpty)) once.Add(f);
        return once;
    }

    /// <summary>Whole words are hidden, because the place of a letter in a word is only a guess.</summary>
    static Area PlaceOf(IReadOnlyList<ScreenWord> line, int start, int length)
    {
        int at = 0;
        var over = new List<Area>();
        foreach (var w in line)
        {
            if (at < start + length && at + w.Text.Length > start) over.Add(w.Area);
            at += w.Text.Length + 1;
        }
        int x = over.Min(a => a.X), y = over.Min(a => a.Y);
        return new(x, y, over.Max(a => a.X + a.Width) - x, over.Max(a => a.Y + a.Height) - y);
    }

    /// <summary>The last number of a card checks the others.</summary>
    static bool IsCard(string text)
    {
        int sum = 0;
        foreach (var (i, c) in text.Where(char.IsAsciiDigit).Reverse().Index())
        {
            int n = (c - '0') * (i % 2 + 1);
            sum += n > 9 ? n - 9 : n;
        }
        return sum % 10 == 0;
    }

    static bool IsAccount(string text)
    {
        string plain = text.Replace(" ", "");
        var number = new StringBuilder();
        foreach (char c in plain[4..] + plain[..4]) number.Append(char.IsAsciiDigit(c) ? c - '0' : c - 'A' + 10);
        return BigInteger.Parse(number.ToString()) % 97 == 1;
    }

    /// <summary>Windows makes a long picture smaller before reading, and then small text is lost. So it is read in parts.</summary>
    public static IReadOnlyList<IReadOnlyList<ScreenWord>> ReadInParts(Picture picture, Func<Picture, IReadOnlyList<IReadOnlyList<ScreenWord>>> read)
    {
        const int part = 2400, over = 200;
        if (picture.Height <= part) return read(picture);
        var all = new List<IReadOnlyList<ScreenWord>>();
        for (int top = 0; ; top += part - over)
        {
            int height = Math.Min(part, picture.Height - top);
            all.AddRange(read(picture.Cut(new(0, top, picture.Width, height))).Select(l => l.Select(w => w with { Area = w.Area with { Y = w.Area.Y + top } }).ToList()));
            if (top + height >= picture.Height) return all;
        }
    }
}
