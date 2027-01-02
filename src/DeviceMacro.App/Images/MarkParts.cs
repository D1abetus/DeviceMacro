using System.Collections.Immutable;
using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <summary>A part of a text that looks different from the rest of it.</summary>
/// <param name="Color">Null is the color of the whole text.</param>
public readonly record struct TextPart(int Start, int Length, Letters Letters, SKColor? Color);

/// <summary>The parts of one text, in order. Two lists with the same parts are equal, so that a text that did not change is known.</summary>
public sealed class TextParts(ImmutableArray<TextPart> all) : IEquatable<TextParts>
{
    public static readonly TextParts None = new([]);
    public ImmutableArray<TextPart> All { get; } = all;
    public bool Equals(TextParts? other) => other != null && All.AsSpan().SequenceEqual(other.All.AsSpan());
    public override bool Equals(object? o) => Equals(o as TextParts);
    public override int GetHashCode() => All.Length == 0 ? 0 : HashCode.Combine(All.Length, All[0]);
}

public sealed partial record Mark
{
    public TextParts Parts { get; init; } = TextParts.None;

    (Letters Letters, SKColor? Color) Usual => (Letters, null);

    /// <summary>The look of each letter.</summary>
    (Letters Letters, SKColor? Color)[] Looks()
    {
        var all = new (Letters, SKColor?)[Text.Length];
        Array.Fill(all, Usual);
        foreach (var p in Parts.All)
            for (int i = Math.Max(0, p.Start); i < Math.Min(all.Length, p.Start + p.Length); i++) all[i] = (p.Letters, p.Color);
        return all;
    }

    Mark With((Letters Letters, SKColor? Color)[] looks)
    {
        var all = ImmutableArray.CreateBuilder<TextPart>();
        for (int i = 0, end; i < looks.Length; i = end)
        {
            for (end = i + 1; end < looks.Length && looks[end] == looks[i];) end++;
            if (looks[i] != Usual) all.Add(new(i, end - i, looks[i].Letters, looks[i].Color));
        }
        return this with { Parts = all.Count == 0 ? TextParts.None : new(all.ToImmutable()) };
    }

    /// <summary>How the letter at a place looks.</summary>
    public (Letters Letters, SKColor? Color) LookAt(int at) => at >= 0 && at < Text.Length ? Looks()[at] : Usual;

    /// <summary>A part of the text in another look.</summary>
    public Mark WithPart(int start, int length, Func<Letters, Letters> letters, Func<SKColor?, SKColor?> color)
    {
        var all = Looks();
        for (int i = Math.Max(0, start); i < Math.Min(all.Length, start + length); i++) all[i] = (letters(all[i].Letters), color(all[i].Color));
        return With(all);
    }

    /// <summary>The whole text with other letters. What is different only in a part of it stays so, apart from what changes.</summary>
    public Mark WithLetters(Letters next)
    {
        var changed = Letters ^ next;
        var all = Looks();
        foreach (ref var look in all.AsSpan()) look.Letters = look.Letters & ~changed | next & changed;
        return (this with { Letters = next }).With(all);
    }

    /// <summary>The whole mark in one color.</summary>
    public Mark WithColor(SKColor next)
    {
        var all = Looks();
        // The color of a speech bubble is behind its letters, so they keep theirs.
        if (Kind != MarkKind.Bubble) foreach (ref var look in all.AsSpan()) look.Color = null;
        return (this with { Color = next }).With(all);
    }

    /// <summary>The text after it was written in. The looks stay on their own letters, and new letters look like the one before them.</summary>
    public Mark WithText(string next)
    {
        if (Parts.All.Length == 0) return this with { Text = next };
        var old = Looks();
        int least = Math.Min(Text.Length, next.Length), before = 0, after = 0;
        while (before < least && Text[before] == next[before]) before++;
        while (after < least - before && Text[^(after + 1)] == next[^(after + 1)]) after++;
        bool replaced = Text.Length - after > before;
        var look = replaced ? old[before] : before > 0 ? old[before - 1] : Usual;
        return (this with { Text = next }).With([.. old[..before], .. Enumerable.Repeat(look, next.Length - before - after), .. old[(Text.Length - after)..]]);
    }

    /// <summary>The pieces of a part of the text, each with one look.</summary>
    IEnumerable<(string Text, Letters Letters, SKColor? Color)> Runs(int start, int length)
    {
        int at = start, end = Math.Min(Text.Length, start + length);
        foreach (var p in Parts.All)
        {
            int from = Math.Clamp(p.Start, at, end), to = Math.Clamp(p.Start + p.Length, from, end);
            if (from == to) continue;
            if (from > at) yield return (Text[at..from], Letters, null);
            yield return (Text[from..to], p.Letters, p.Color);
            at = to;
        }
        if (at < end) yield return (Text[at..end], Letters, null);
    }
}
