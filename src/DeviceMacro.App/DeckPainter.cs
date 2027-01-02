using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Platform;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.App;

/// <summary>Draws the keys of the Stream Deck, the same way for the device and for the window.</summary>
public sealed class DeckPainter : IDeckPainter
{
    /// <summary>The biggest key is 120 pixels, and a sharp screen shows it bigger.</summary>
    const int MostSide = 288;
    public static readonly string[] Types = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.webp", "*.ico"];

    static readonly Lazy<SKTypeface> Font = new(() =>
    {
        try
        {
            using var s = AssetLoader.Open(new Uri("avares://Avalonia.Fonts.Inter/Assets/Inter-SemiBold.ttf"));
            return SKTypeface.FromStream(s) ?? SKTypeface.Default;
        }
        catch (Exception e) when (e is IOException or InvalidOperationException) { return SKTypeface.Default; }
    });
    readonly ConcurrentDictionary<string, SKBitmap?> _pictures = new();
    readonly ConcurrentDictionary<string, DeckAnimation?> _animations = new();

    public static bool IsPicture(string file) => Types.Contains($"*{Path.GetExtension(file).ToLowerInvariant()}");

    /// <summary>Copies a picture to the app's folder, so that the original can go. Returns its name there, or null when it can't be read.</summary>
    public static string? Keep(string file)
    {
        if (DeckAnimation.CanPlay(file))
        {
            byte[] moving = File.ReadAllBytes(file);
            return Store(moving, Path.GetExtension(file).ToLowerInvariant());
        }
        using var all = SKBitmap.Decode(file);
        if (all == null || all.Width == 0 || all.Height == 0) return null;
        double scale = Math.Min(1, (double)MostSide / Math.Max(all.Width, all.Height));
        using var small = all.Resize(new SKImageInfo(Math.Max(1, (int)(all.Width * scale)), Math.Max(1, (int)(all.Height * scale)), SKColorType.Bgra8888, SKAlphaType.Premul), SKFilterQuality.High);
        if (small == null) return null;
        using var data = small.Encode(SKEncodedImageFormat.Png, 100);
        return Store(data.ToArray(), ".png");
    }

    static string Store(byte[] picture, string type)
    {
        string name = $"{Convert.ToHexString(SHA256.HashData(picture))[..24].ToLowerInvariant()}{type}";
        Directory.CreateDirectory(Paths.DeckImages);
        File.WriteAllBytes(Path.Combine(Paths.DeckImages, name), picture);
        return name;
    }

    /// <summary>Only a plain name, because settings can come from elsewhere.</summary>
    static string? PathOf(string name) => Path.GetFileName(name) == name && Path.Combine(Paths.DeckImages, name) is var path && File.Exists(path) ? path : null;

    SKBitmap? Picture(string name) => name.StartsWith(LivePictures.Mark) ? Live(name) : _pictures.GetOrAdd(name, n => PathOf(n) is { } path ? SKBitmap.Decode(path) : null);

    /// <summary>The covers of the last songs, so that they are not read again for each drawing. Older ones are left for the collector, because another thread may be drawing them.</summary>
    readonly ConcurrentQueue<(string Name, SKBitmap? Picture)> _live = new();
    SKBitmap? Live(string name)
    {
        if (_live.FirstOrDefault(l => l.Name == name) is { Picture: { } known }) return known;
        if (LivePictures.Find(name) is not { } data) return null;
        var picture = SKBitmap.Decode(data);
        _live.Enqueue((name, picture));
        if (_live.Count > 8) _live.TryDequeue(out _);
        return picture;
    }

    DeckAnimation? Animation(string name) => _animations.GetOrAdd(name, n => PathOf(n) is { } path && DeckAnimation.CanPlay(path) ? new DeckAnimation(path) : null);

    public int? FrameOf(string image, long time) => Animation(image)?.FrameAt(time);

    public byte[] Key(DeckModel model, DeckFace face)
    {
        using var upright = Draw(face, model.KeyWidth, model.KeyHeight);
        return Encode(model, upright);
    }

    public byte[] Window(DeckModel model, IReadOnlyList<DeckFace> parts)
    {
        using var all = new SKBitmap(new SKImageInfo(model.WindowWidth, model.WindowHeight, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(all))
        {
            canvas.Clear(SKColors.Black);
            int width = model.WindowWidth / parts.Count;
            foreach (var (i, face) in parts.Index())
            {
                using var part = Draw(face, width, model.WindowHeight);
                canvas.DrawBitmap(part, i * width, 0);
            }
        }
        return Encode(model, all);
    }

    // --- drawing -----------------------------------------------------------------------

    public SKBitmap Draw(DeckFace face, int width, int height)
    {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bitmap);
        var back = SKColor.TryParse(face.Color, out var c) ? c.WithAlpha(255) : SKColors.Black;
        int side = Math.Min(width, height);
        var ink = Ground(canvas, face.Style, back, width, height);
        using var frame = face is { Image: { } moving, Frame: { } at } ? Animation(moving)?.Frame(at) : null;
        var picture = frame ?? (face.Image == null ? null : Picture(face.Image));
        if (picture != null)
        {
            float scale = Math.Min((float)width / picture.Width, (float)height / picture.Height);
            var (w, h) = (picture.Width * scale, picture.Height * scale);
            using var smooth = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
            canvas.DrawBitmap(picture, SKRect.Create((width - w) / 2, (height - h) / 2, w, h), smooth);
        }
        string text = face.Text.Trim();
        var icon = picture == null && !face.IsBig && face.Icon != null ? Shape(face.Icon) : null;
        if (icon != null) Icon(canvas, icon, face, SKColor.TryParse(face.IconColor, out var own) ? own.WithAlpha(255) : ink, text.Length > 0, width, height);
        if (face.IsBig && picture == null) Time(canvas, text.Split('\n', 2), ink, width, height);
        else if (text.Length > 0)
        {
            using var paint = new SKPaint { IsAntialias = true, Color = picture == null ? ink : SKColors.White };
            // The edge of neon needs room below the text.
            bool under = picture != null || icon != null, framed = face.Style == DeckStyle.Neon && picture == null;
            float room = width - side * 0.12f;
            var (size, lines) = Fit(text, framed ? room - side * 0.1f : room, under ? 1 : side < 80 ? 2 : 3, side * (under ? 0.17f : 0.23f), side * 0.14f);
            float line = size * 1.18f, top = under ? height - line - side * (framed ? 0.11f : 0.05f) : (height - lines.Count * line) / 2;
            if (picture != null)
            {
                // Keeps the text readable on any picture.
                using var shade = new SKPaint { Color = SKColors.Black.WithAlpha(150) };
                canvas.DrawRect(0, top - side * 0.03f, width, height, shade);
            }
            foreach (var (i, l) in lines.Index()) DrawText(canvas, l, (width - Measure(l, size)) / 2, top + i * line + size * 0.95f, size, paint);
        }
        if (face.Active)
        {
            float edge = side * 0.06f;
            using var ring = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = edge, IsAntialias = true };
            canvas.DrawRoundRect(SKRect.Create(edge / 2, edge / 2, width - edge, height - edge), edge * 1.5f, edge * 1.5f, ring);
        }
        return bitmap;
    }

    static SKColor On(SKColor back) => 0.3 * back.Red + 0.59 * back.Green + 0.11 * back.Blue > 150 ? SKColors.Black : SKColors.White;

    /// <summary>A style needs a color to shine in, and black has none.</summary>
    static SKColor Shining(SKColor c) => Math.Max(c.Red, Math.Max(c.Green, c.Blue)) < 60 ? new(0x3D, 0x9B, 0xE9) : c;
    static SKColor Blend(SKColor a, SKColor b, float part) => new((byte)(a.Red + (b.Red - a.Red) * part), (byte)(a.Green + (b.Green - a.Green) * part), (byte)(a.Blue + (b.Blue - a.Blue) * part));

    /// <summary>Draws what is behind everything on the key. Returns the color for its texts and icon.</summary>
    static SKColor Ground(SKCanvas canvas, DeckStyle style, SKColor back, int width, int height)
    {
        int side = Math.Min(width, height);
        var bright = Shining(back);
        switch (style)
        {
            case DeckStyle.Neon:
                canvas.Clear(new(8, 9, 12));
                var area = SKRect.Create(side * 0.07f, side * 0.07f, width - side * 0.14f, height - side * 0.14f);
                using (var glow = new SKPaint { Color = bright.WithAlpha(210), Style = SKPaintStyle.Stroke, StrokeWidth = side * 0.05f, IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, side * 0.05f) })
                    canvas.DrawRoundRect(area, side * 0.15f, side * 0.15f, glow);
                using (var line = new SKPaint { Color = Blend(bright, SKColors.White, 0.35f), Style = SKPaintStyle.Stroke, StrokeWidth = side * 0.025f, IsAntialias = true })
                    canvas.DrawRoundRect(area, side * 0.15f, side * 0.15f, line);
                return Blend(bright, SKColors.White, 0.45f);
            case DeckStyle.Glass:
                var deep = Blend(back, SKColors.Black, 0.35f);
                using (var fill = new SKPaint { Shader = SKShader.CreateLinearGradient(new(0, 0), new(0, height), [Blend(back, SKColors.White, 0.22f), deep], SKShaderTileMode.Clamp) })
                    canvas.DrawRect(0, 0, width, height, fill);
                // The light that a glass gives back, with a round lower edge.
                using (var shine = new SKPaint { Shader = SKShader.CreateLinearGradient(new(0, 0), new(0, height * 0.5f), [SKColors.White.WithAlpha(90), SKColors.White.WithAlpha(18)], SKShaderTileMode.Clamp), IsAntialias = true })
                    canvas.DrawOval(width / 2f, height * 0.05f, width * 0.85f, height * 0.42f, shine);
                using (var rim = new SKPaint { Color = SKColors.White.WithAlpha(70), Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1, side * 0.018f), IsAntialias = true })
                    canvas.DrawRoundRect(SKRect.Create(side * 0.02f, side * 0.02f, width - side * 0.04f, height - side * 0.04f), side * 0.1f, side * 0.1f, rim);
                return On(Blend(back, deep, 0.5f));
            case DeckStyle.Single:
                canvas.Clear(Blend(SKColors.Black, bright, 0.16f));
                return Blend(bright, SKColors.White, 0.25f);
            default:
                canvas.Clear(back);
                return On(back);
        }
    }

    static readonly ConcurrentDictionary<string, SKPath?> Shapes = new();
    static SKPath? Shape(string icon) => Shapes.GetOrAdd(icon, n => DeckIcons.Find(n) is { } i ? SKPath.ParseSvgPathData(i.Path) : null);

    /// <summary>In the middle, or a little smaller above the text.</summary>
    static void Icon(SKCanvas canvas, SKPath shape, DeckFace face, SKColor color, bool withText, int width, int height)
    {
        int side = Math.Min(width, height);
        float size = side * face.IconSize / 100f * (withText ? face.Style == DeckStyle.Neon ? 0.74f : 0.82f : 1), room = height - (withText ? side * (face.Style == DeckStyle.Neon ? 0.26f : 0.2f) : 0);
        if (size > room * 0.94f) size = room * 0.94f;
        canvas.Save();
        canvas.Translate((width - size) / 2, (room - size) / 2 + (withText ? side * 0.02f : 0));
        canvas.Scale(size / 24);
        using var pen = new SKPaint { Color = color, Style = SKPaintStyle.Stroke, StrokeWidth = 1.9f, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round, IsAntialias = true };
        if (face.Style == DeckStyle.Neon)
        {
            using var glow = pen.Clone();
            (glow.Color, glow.StrokeWidth, glow.MaskFilter) = (color.WithAlpha(150), 3.2f, SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 1.1f));
            canvas.DrawPath(shape, glow);
        }
        canvas.DrawPath(shape, pen);
        canvas.Restore();
    }

    /// <summary>The time or the number as big as the key is wide, and the rest small below it.</summary>
    static void Time(SKCanvas canvas, string[] lines, SKColor ink, int width, int height)
    {
        int side = Math.Min(width, height);
        float room = width - side * 0.12f;
        using var paint = new SKPaint { IsAntialias = true, Color = ink };
        // Always as wide as with the same number of eights, so that the size stays the same while the time changes.
        string widest = string.Concat(lines[0].Select(c => char.IsDigit(c) ? '8' : c));
        float big = Math.Min(side * 0.4f, side * 0.4f * room / Measure(widest, side * 0.4f));
        var (small, below) = lines.Length > 1 ? Fit(lines[1], room, 1, side * 0.21f, side * 0.14f) : (0, []);
        float top = (height - big * 1.18f - below.Count * small * 1.18f) / 2;
        DrawText(canvas, lines[0], (width - Measure(lines[0], big)) / 2, top + big * 0.95f, big, paint);
        foreach (string l in below) DrawText(canvas, l, (width - Measure(l, small)) / 2, top + big * 1.18f + small * 0.95f, small, paint);
    }

    /// <summary>The biggest size at which the text fits, and its lines. What does not fit at the smallest one is cut.</summary>
    static (float Size, List<string> Lines) Fit(string text, float room, int most, float biggest, float smallest)
    {
        for (float size = biggest; ; size -= 1)
        {
            var lines = Wrap(text, room, size);
            if (lines.Count <= most && lines.All(l => Measure(l, size) <= room)) return (size, lines);
            if (size > smallest) continue;
            var kept = lines.Take(most).ToList();
            for (int i = 0; i < kept.Count; i++)
                if (Measure(kept[i], size) > room || i == most - 1 && lines.Count > most) kept[i] = Cut(kept[i], room, size);
            return (size, kept);
        }
    }

    static List<string> Wrap(string text, float room, float size)
    {
        var lines = new List<string>();
        foreach (string line in text.Split('\n'))
        {
            int start = lines.Count;
            foreach (string word in line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                if (lines.Count > start && Measure($"{lines[^1]} {word}", size) <= room) lines[^1] += $" {word}";
                else lines.Add(word);
        }
        return lines;
    }

    static string Cut(string text, float room, float size)
    {
        var runes = text.EnumerateRunes().ToList();
        while (runes.Count > 1 && Measure(string.Concat(runes) + "…", size) > room) runes.RemoveAt(runes.Count - 1);
        return string.Concat(runes).TrimEnd() + "…";
    }

    /// <summary>The app's font has no emoji or Asian letters, so those come from a font of Windows.</summary>
    static IEnumerable<(string Text, SKTypeface Face)> Runs(string text)
    {
        var run = new StringBuilder();
        SKTypeface? face = null;
        foreach (var rune in text.EnumerateRunes())
        {
            var next = Font.Value.ContainsGlyph(rune.Value) ? Font.Value : Other.GetOrAdd(rune.Value, v => SKFontManager.Default.MatchCharacter(v) ?? Font.Value);
            if (face != null && next.FamilyName != face.FamilyName)
            {
                yield return (run.ToString(), face);
                run.Clear();
            }
            face = next;
            run.Append(rune);
        }
        if (face != null) yield return (run.ToString(), face);
    }

    static readonly ConcurrentDictionary<int, SKTypeface> Other = new();

    static float Measure(string text, float size)
    {
        using var p = new SKPaint { TextSize = size };
        return Runs(text).Sum(r => { p.Typeface = r.Face; return p.MeasureText(r.Text); });
    }

    static void DrawText(SKCanvas canvas, string text, float x, float y, float size, SKPaint paint)
    {
        paint.TextSize = size;
        foreach (var (part, face) in Runs(text))
        {
            paint.Typeface = face;
            canvas.DrawText(part, x, y, paint);
            x += paint.MeasureText(part);
        }
    }

    // --- the forms that the devices want -----------------------------------------------

    static byte[] Encode(DeckModel model, SKBitmap upright)
    {
        using var turned = Turn(upright, model.Turn);
        if (model.IsBitmap) return Bitmap(turned);
        using var data = turned.Encode(SKEncodedImageFormat.Jpeg, 92);
        return data.ToArray();
    }

    internal static SKBitmap Turn(SKBitmap from, DeckTurn turn)
    {
        bool side = turn is DeckTurn.Left or DeckTurn.Mirrored;
        var to = new SKBitmap(new SKImageInfo(side ? from.Height : from.Width, side ? from.Width : from.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(to);
        canvas.SetMatrix(turn switch
        {
            DeckTurn.Half => new SKMatrix(-1, 0, from.Width, 0, -1, from.Height, 0, 0, 1),
            DeckTurn.Left => new SKMatrix(0, 1, 0, -1, 0, from.Width, 0, 0, 1),
            DeckTurn.Mirrored => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            _ => SKMatrix.Identity
        });
        canvas.DrawBitmap(from, 0, 0);
        return to;
    }

    /// <summary>A plain 24-bit bitmap file, whose rows start from the bottom.</summary>
    internal static byte[] Bitmap(SKBitmap b)
    {
        const int head = 54;
        int row = (b.Width * 3 + 3) / 4 * 4;
        var file = new byte[head + row * b.Height];
        void Int(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at), value);
        (file[0], file[1]) = ((byte)'B', (byte)'M');
        Int(2, file.Length);
        Int(10, head);
        Int(14, 40);
        Int(18, b.Width);
        Int(22, b.Height);
        (file[26], file[28]) = (1, 24);
        Int(34, row * b.Height);
        Int(38, 3780);
        Int(42, 3780);
        var pixels = b.GetPixelSpan();
        for (int y = 0; y < b.Height; y++)
            for (int x = 0; x < b.Width; x++)
                pixels.Slice(y * b.RowBytes + x * 4, 3).CopyTo(file.AsSpan(head + (b.Height - 1 - y) * row + x * 3));
        return file;
    }
}
