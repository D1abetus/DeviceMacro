using System.Globalization;
using Avalonia.Platform;
using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <summary>The names are kept in the files of ImageMacro, so they must not change.</summary>
public enum MarkKind { Arrow, Line, Rectangle, Ellipse, Text, Step, Bubble, Highlight }

/// <summary>How the letters of a text look.</summary>
[Flags]
public enum Letters { Plain = 0, Bold = 1, Italic = 2, Underline = 4, Strikethrough = 8 }

/// <summary>Something that was drawn on the image and can still be moved and changed.</summary>
public sealed record Mark
{
    public required MarkKind Kind { get; init; }
    /// <summary>The corners of a box, or the ends of a line. A text begins at A, a numbered step has its middle there, and a speech bubble points at B from a box at A.</summary>
    public SKPoint A { get; init; }
    public SKPoint B { get; init; }
    public SKColor Color { get; init; } = SKColors.Red;
    /// <summary>How thick the line is.</summary>
    public float Size { get; init; } = 6;
    /// <summary>A box or an ellipse is full of color instead of only its edge.</summary>
    public bool Filled { get; init; }
    public string Text { get; init; } = "";
    public float FontSize { get; init; } = 32;
    /// <summary>Empty is the font of the app.</summary>
    public string Font { get; init; } = "";
    public Letters Letters { get; init; }
    /// <summary>A text is turned around A, in degrees to the right.</summary>
    public float Angle { get; init; }
    /// <summary>How wide a text can be before it goes on to the next line. 0 has no limit.</summary>
    public float Wide { get; init; }

    public bool HasText => Kind is MarkKind.Text or MarkKind.Bubble or MarkKind.Step;

    public string Name => Kind switch
    {
        MarkKind.Text => Text.Length > 0 ? Short(Text) : "Text",
        MarkKind.Step => $"Step {Text}",
        MarkKind.Bubble => Text.Length > 0 ? Short(Text) : "Speech bubble",
        _ => Kind.ToString()
    };

    static string Short(string text) => text.ReplaceLineEndings(" ") is var t && t.Length > 24 ? t[..24] + "…" : t;

    public Mark Moved(float x, float y) => this with { A = new(A.X + x, A.Y + y), B = new(B.X + x, B.Y + y) };

    /// <summary>The same mark after the image was turned or made bigger. Texts stay upright.</summary>
    public Mark Through(SKMatrix m, float scale) => this with { A = m.MapPoint(A), B = m.MapPoint(B), Size = Size * scale, FontSize = FontSize * scale, Wide = Wide * scale };

    SKRect Box => new(Math.Min(A.X, B.X), Math.Min(A.Y, B.Y), Math.Max(A.X, B.X), Math.Max(A.Y, B.Y));
    float StepRadius => FontSize * 0.85f;

    SKMatrix Turn => SKMatrix.CreateRotationDegrees(Angle, A.X, A.Y);

    /// <summary>Where the mark is, for choosing and moving it.</summary>
    public SKRect Bounds => Angle == 0 ? Frame : Turn.MapRect(Frame);

    /// <summary>The same before a text is turned.</summary>
    public SKRect Frame
    {
        get
        {
            var r = Kind switch
            {
                // An empty one still shows where it is.
                MarkKind.Text => TextSize() is var t ? new SKRect(A.X, A.Y, A.X + Math.Max(t.Width, FontSize * 0.3f), A.Y + t.Height) : default,
                MarkKind.Step => new SKRect(A.X - StepRadius, A.Y - StepRadius, A.X + StepRadius, A.Y + StepRadius),
                MarkKind.Bubble => SKRect.Union(BubbleBox, new(B.X, B.Y, B.X + 1, B.Y + 1)),
                _ => Box
            };
            float more = Kind switch { MarkKind.Arrow => Size * 2, MarkKind.Line or MarkKind.Rectangle or MarkKind.Ellipse => Size / 2, _ => 0 };
            r.Inflate(more, more);
            return r;
        }
    }

    SKRect BubbleBox
    {
        get
        {
            var size = TextSize();
            float pad = FontSize * 0.5f;
            return new(A.X, A.Y, A.X + Math.Max(size.Width, FontSize) + 2 * pad, A.Y + size.Height + 2 * pad);
        }
    }

    /// <summary>A text whose corner or side is dragged to a place. The opposite one stays. The left and right sides change how wide the lines are, and the others the size of the letters.</summary>
    public Mark Stretched((int X, int Y) side, SKPoint p)
    {
        var f = Frame;
        // From 0 to 1 over the frame: what stays where it is.
        float ax = (1 - side.X) / 2f, ay = (1 - side.Y) / 2f;
        var stays = Turn.MapPoint(new(f.Left + ax * f.Width, f.Top + ay * f.Height));
        var to = SKMatrix.CreateRotationDegrees(-Angle).MapPoint(p - stays);
        float wide = Math.Max(1, to.X * side.X), high = Math.Max(1, to.Y * side.Y);
        Mark m;
        if (side.Y == 0) m = this with { Wide = Math.Max(FontSize * 0.6f, wide) };
        else
        {
            float size = Math.Clamp(FontSize * (side.X == 0 ? high / f.Height : Math.Max(wide / f.Width, high / f.Height)), 4, 2000);
            m = this with { FontSize = size, Wide = Wide * size / FontSize };
        }
        var now = m.Frame;
        return m with { A = stays - SKMatrix.CreateRotationDegrees(Angle).MapPoint(new SKPoint(ax * now.Width, ay * now.Height)) };
    }

    /// <summary>A text whose handle above it is dragged to a place. It turns around its middle.</summary>
    /// <param name="steps">Only every 15 degrees.</param>
    public Mark TurnedTo(SKPoint p, bool steps)
    {
        var f = Frame;
        var middle = Turn.MapPoint(new(f.MidX, f.MidY));
        float angle = MathF.Atan2(p.Y - middle.Y, p.X - middle.X) * 180 / MathF.PI + 90;
        if (steps) angle = MathF.Round(angle / 15) * 15;
        // Straight is easy to find again.
        else if (MathF.Abs(angle - MathF.Round(angle / 90) * 90) < 2) angle = MathF.Round(angle / 90) * 90;
        angle = (angle + 360) % 360;
        return this with { Angle = angle, A = middle - SKMatrix.CreateRotationDegrees(angle).MapPoint(new SKPoint(f.Width / 2, f.Height / 2)) };
    }

    /// <summary>Where the first line of the text begins.</summary>
    public SKPoint TextAt => Kind switch { MarkKind.Bubble => new(A.X + FontSize * 0.5f, A.Y + FontSize * 0.5f), MarkKind.Step => new(A.X - WidthOf(Text) / 2, A.Y - LineHeight / 2), _ => A };
    /// <summary>How much room the text takes.</summary>
    public SKSize TextRoom => TextSize();

    public bool IsAt(SKPoint p, float near)
    {
        if (Angle != 0 && Turn.TryInvert(out var back)) p = back.MapPoint(p);
        if (Kind is MarkKind.Line or MarkKind.Arrow)
        {
            float dx = B.X - A.X, dy = B.Y - A.Y, all = dx * dx + dy * dy, t = all == 0 ? 0 : Math.Clamp(((p.X - A.X) * dx + (p.Y - A.Y) * dy) / all, 0, 1);
            return SKPoint.Distance(p, new(A.X + t * dx, A.Y + t * dy)) <= near + Size;
        }
        var r = Frame;
        r.Inflate(near, near);
        return r.Contains(p);
    }

    static readonly Lazy<SKTypeface> Regular = new(() => Own("Inter-Regular")), Strong = new(() => Own("Inter-Bold"));

    static SKTypeface Own(string name)
    {
        try
        {
            using var s = AssetLoader.Open(new Uri($"avares://Avalonia.Fonts.Inter/Assets/{name}.ttf"));
            return SKTypeface.FromStream(s) ?? SKTypeface.Default;
        }
        catch (Exception e) when (e is IOException or InvalidOperationException) { return SKTypeface.Default; }
    }

    /// <summary>The font of the app.</summary>
    public static SKTypeface UsualFace => Regular.Value;

    bool Is(Letters look) => Letters.HasFlag(look);

    SKTypeface Face => Font.Length == 0 ? (Is(Letters.Bold) ? Strong : Regular).Value
        : SKTypeface.FromFamilyName(Font, (Is(Letters.Bold), Is(Letters.Italic)) switch { (true, true) => SKFontStyle.BoldItalic, (true, false) => SKFontStyle.Bold, (false, true) => SKFontStyle.Italic, _ => SKFontStyle.Normal }) ?? Regular.Value;

    /// <summary>Pieces that one font can write. Letters that the chosen font does not have come from another one on the computer.</summary>
    static List<(string Text, SKTypeface Face)> Pieces(string line, SKTypeface face)
    {
        var all = new List<(string Text, SKTypeface Face)>();
        for (var e = StringInfo.GetTextElementEnumerator(line); e.MoveNext();)
        {
            string part = e.GetTextElement();
            int code = char.ConvertToUtf32(part, 0) is var c && !char.IsSurrogate(part[0]) ? c : char.IsSurrogatePair(part, 0) ? char.ConvertToUtf32(part, 0) : '?';
            var from = face.ContainsGlyph(code) ? face : SKFontManager.Default.MatchCharacter(code) ?? face;
            if (all.Count > 0 && all[^1].Face.FamilyName == from.FamilyName) all[^1] = (all[^1].Text + part, all[^1].Face);
            else all.Add((part, from));
        }
        return all;
    }

    string[] TextLines => Text.ReplaceLineEndings("\n").Split('\n') is var all && Wide > 0 && Kind == MarkKind.Text ? [.. all.SelectMany(Fitted)] : all;

    /// <summary>Breaks a line between words, and inside a word that is too long by itself.</summary>
    IEnumerable<string> Fitted(string line)
    {
        string now = "";
        foreach (string word in System.Text.RegularExpressions.Regex.Matches(line, @"\S*\s*").Select(m => m.Value).Where(v => v.Length > 0))
        {
            if (now.Length > 0 && WidthOf((now + word).TrimEnd()) > Wide)
            {
                yield return now;
                now = "";
            }
            now += word;
            while (now.TrimEnd().Length > 1 && WidthOf(now.TrimEnd()) > Wide)
            {
                int fits = 1;
                while (fits < now.Length && WidthOf(now[..(fits + 1)]) <= Wide) fits++;
                if (char.IsHighSurrogate(now[fits - 1])) fits = fits > 1 ? fits - 1 : 2;
                if (fits >= now.Length) break;
                yield return now[..fits];
                now = now[fits..];
            }
        }
        yield return now;
    }

    public const float LinePart = 1.25f;
    float LineHeight => FontSize * LinePart;

    SKSize TextSize()
    {
        float wide = 0;
        foreach (string line in TextLines) wide = Math.Max(wide, WidthOf(line));
        return new(Kind == MarkKind.Text && Wide > 0 ? Wide : wide, TextLines.Length * LineHeight);
    }

    float WidthOf(string line)
    {
        float all = 0;
        foreach (var (text, face) in Pieces(line, Face))
        {
            using var pen = new SKPaint { Typeface = face, TextSize = FontSize };
            all += pen.MeasureText(text);
        }
        return all;
    }

    void Write(SKCanvas canvas, string line, float x, float middle, SKPaint paint)
    {
        float foot = middle + FontSize * 0.36f, thick = FontSize * (Is(Letters.Bold) ? 0.09f : 0.06f), wide = WidthOf(line.TrimEnd());
        if (wide > 0 && Is(Letters.Underline)) canvas.DrawRect(x, foot + FontSize * 0.1f, wide, thick, paint);
        // Through the middle of the small letters.
        if (wide > 0 && Is(Letters.Strikethrough)) canvas.DrawRect(x, foot - FontSize * 0.27f - thick / 2, wide, thick, paint);
        foreach (var (text, face) in Pieces(line, Face))
        {
            // A font with no leaning letters of its own is leaned here.
            using var font = new SKFont(face, FontSize) { Edging = SKFontEdging.Antialias, Subpixel = true, SkewX = Is(Letters.Italic) && !face.IsItalic ? -0.21f : 0 };
            canvas.DrawText(text, x, foot, font, paint);
            using var pen = new SKPaint { Typeface = face, TextSize = FontSize };
            x += pen.MeasureText(text);
        }
    }

    /// <summary>Black or white, whichever can be read on the color.</summary>
    public static SKColor On(SKColor c) => c.Red * 299 + c.Green * 587 + c.Blue * 114 > 150_000 ? SKColors.Black : SKColors.White;

    public void Draw(SKCanvas canvas)
    {
        using var full = new SKPaint { Color = Color, IsAntialias = true };
        using var line = new SKPaint { Color = Color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Size, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        switch (Kind)
        {
            case MarkKind.Line: canvas.DrawLine(A, B, line); break;
            case MarkKind.Rectangle: canvas.DrawRoundRect(Box, Filled ? 0 : Size / 2, Filled ? 0 : Size / 2, Filled ? full : line); break;
            case MarkKind.Ellipse: canvas.DrawOval(Box, Filled ? full : line); break;
            // Its layer multiplies, like a marker pen, so dark letters stay dark.
            case MarkKind.Highlight: canvas.DrawRect(Box, full); break;
            case MarkKind.Arrow: DrawArrow(canvas, full, line); break;
            case MarkKind.Text:
                canvas.Save();
                canvas.RotateDegrees(Angle, A.X, A.Y);
                foreach (var (i, text) in TextLines.Index()) Write(canvas, text, A.X, A.Y + (i + 0.5f) * LineHeight, full);
                canvas.Restore();
                break;
            case MarkKind.Step:
                canvas.DrawCircle(A, StepRadius, full);
                using (var on = new SKPaint { Color = On(Color), IsAntialias = true })
                {
                    canvas.Save();
                    // A long number still fits in the circle.
                    float fits = Math.Min(1, StepRadius * 1.6f / Math.Max(1, WidthOf(Text)));
                    canvas.Translate(A.X, A.Y);
                    canvas.Scale(fits);
                    Write(canvas, Text, -WidthOf(Text) / 2, 0, on);
                    canvas.Restore();
                }
                break;
            case MarkKind.Bubble: DrawBubble(canvas, full); break;
        }
    }

    void DrawArrow(SKCanvas canvas, SKPaint full, SKPaint line)
    {
        float length = SKPoint.Distance(A, B);
        if (length < 0.5f) return;
        float head = Math.Min(Size * 4 + 4, length), wide = head * 0.45f, x = (B.X - A.X) / length, y = (B.Y - A.Y) / length;
        var neck = new SKPoint(B.X - x * head, B.Y - y * head);
        canvas.DrawLine(A, new(neck.X + x * head * 0.3f, neck.Y + y * head * 0.3f), line);
        using var tip = new SKPath();
        tip.MoveTo(B);
        tip.LineTo(neck.X - y * wide, neck.Y + x * wide);
        tip.LineTo(neck.X + y * wide, neck.Y - x * wide);
        tip.Close();
        canvas.DrawPath(tip, full);
    }

    void DrawBubble(SKCanvas canvas, SKPaint full)
    {
        var box = BubbleBox;
        float round = FontSize * 0.4f, foot = FontSize * 0.45f;
        using var body = new SKPath();
        body.AddRoundRect(box, round, round);
        if (!box.Contains(B))
        {
            // The foot starts inside the box, so that there is no gap between them.
            float cx = Math.Clamp(B.X, box.Left + round + foot, Math.Max(box.Left + round + foot, box.Right - round - foot)), cy = Math.Clamp(B.Y, box.Top + round, Math.Max(box.Top + round, box.Bottom - round));
            bool side = B.X < box.Left - foot || B.X > box.Right + foot;
            if (B.Y > box.Bottom || B.Y < box.Top) side = false;
            using var tail = new SKPath();
            tail.MoveTo(B);
            if (side) { tail.LineTo(box.MidX, cy - foot); tail.LineTo(box.MidX, cy + foot); }
            else { tail.LineTo(cx - foot, box.MidY); tail.LineTo(cx + foot, box.MidY); }
            tail.Close();
            using var joined = body.Op(tail, SKPathOp.Union);
            canvas.DrawPath(joined ?? body, full);
        }
        else canvas.DrawPath(body, full);
        using var on = new SKPaint { Color = On(Color), IsAntialias = true };
        foreach (var (i, text) in TextLines.Index()) Write(canvas, text, box.Left + FontSize * 0.5f, box.Top + FontSize * 0.5f + (i + 0.5f) * LineHeight, on);
    }
}
