using DeviceMacro.App.Images;
using SkiaSharp;

namespace DeviceMacro.App.Videos;

/// <summary>Draws one moment of a project. The preview and the finished video are made here, so they look the same.</summary>
public static class VideoPaint
{
    /// <param name="canvas">As big as the size.</param>
    public static void Draw(SKCanvas canvas, SKSizeI size, VideoDoc d, long time, VideoFrames frames)
    {
        var back = Parse(d.Back, SKColors.Black);
        canvas.Clear(back);
        var now = d.Places().Where(p => p.Has(time)).ToList();
        if (now.Count > 1 && now[^1].Clip.Passage is not Passage.None and var how) Pass(canvas, size, d, time, now[^2], now[^1], how, frames, back);
        else if (now.Count > 0) One(canvas, size, d, now[^1], time, frames);
        foreach (var c in d.Layers.Where(c => time >= c.Start && time < c.End).OrderBy(c => c.Row)) One(canvas, size, d, new(c, c.Start, c.End, 0), time, frames);
    }

    /// <summary>Two pieces of the main row that change into each other.</summary>
    static void Pass(SKCanvas canvas, SKSizeI size, VideoDoc d, long time, Placed old, Placed now, Passage how, VideoFrames frames, SKColor back)
    {
        float p = Math.Clamp((float)(time - now.Start) / now.Passage, 0, 1);
        // Begins and ends gently.
        float soft = p * p * (3 - 2 * p);
        void Scene(Placed of, float seen = 1, Action? place = null)
        {
            using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(255 * seen)) };
            canvas.SaveLayer(paint);
            place?.Invoke();
            using (var fill = new SKPaint { Color = back }) canvas.DrawRect(0, 0, size.Width, size.Height, fill);
            One(canvas, size, d, of, time, frames);
            canvas.Restore();
        }
        void Cover(SKColor color, float part)
        {
            using var fill = new SKPaint { Color = color.WithAlpha((byte)Math.Round(255 * part)) };
            canvas.DrawRect(0, 0, size.Width, size.Height, fill);
        }
        switch (how)
        {
            case Passage.Black or Passage.White:
                One(canvas, size, d, p < 0.5f ? old : now, time, frames);
                Cover(how == Passage.Black ? SKColors.Black : SKColors.White, p < 0.5f ? p * 2 : 2 - p * 2);
                break;
            case Passage.Slide:
                Scene(old, 1, () => canvas.Translate(-soft * size.Width, 0));
                Scene(now, 1, () => canvas.Translate((1 - soft) * size.Width, 0));
                break;
            case Passage.Wipe:
                Scene(old);
                canvas.Save();
                canvas.ClipRect(new(0, 0, soft * size.Width, size.Height));
                Scene(now);
                canvas.Restore();
                break;
            case Passage.Zoom:
                Scene(now);
                Scene(old, 1 - soft, () => canvas.Scale(1 + soft * 0.6f, 1 + soft * 0.6f, size.Width / 2f, size.Height / 2f));
                break;
            default:
                Scene(old);
                Scene(now, p);
                break;
        }
    }

    /// <summary>How much of a piece shows, when it comes up or goes away.</summary>
    public static double Seen(TimeClip c, long start, long time)
    {
        double part = 1;
        if (c.FadeIn > 0) part = Math.Min(part, (double)(time - start) / c.FadeIn);
        if (c.FadeOut > 0) part = Math.Min(part, (double)(start + c.Duration - time) / c.FadeOut);
        return Math.Clamp(part, 0, 1);
    }

    static void One(SKCanvas canvas, SKSizeI size, VideoDoc d, Placed p, long time, VideoFrames frames)
    {
        var c = p.Clip.At(p.Start, time);
        double seen = Seen(c, p.Start, time) * Math.Clamp(c.Opacity, 0, 100) / 100;
        if (seen <= 0) return;
        byte alpha = (byte)Math.Round(255 * seen);
        canvas.Save();
        var place = Place(c, size);
        canvas.Concat(ref place);
        if (c.Kind == ClipKind.Text) Write(canvas, size, c, alpha);
        else if (c.Kind == ClipKind.Color)
        {
            using var fill = new SKPaint { Color = Parse(c.Color, SKColors.White).WithAlpha(alpha), IsAntialias = true };
            canvas.DrawRect(Box(c, size), fill);
        }
        else if (frames.Of(c, c.InFile(p.Start, time)) is { } b)
        {
            if (c.Key.Length > 0) b = frames.Without(c, b);
            using var pixels = b.PeekPixels();
            // Without copying, because the picture changes only after this has been drawn.
            using var image = SKImage.FromPixels(pixels);
            var from = new SKRect((float)(c.CutLeft * b.Width), (float)(c.CutTop * b.Height), (float)((1 - c.CutRight) * b.Width), (float)((1 - c.CutBottom) * b.Height));
            var to = Box(c, size);
            using var colors = Filter(c);
            using var paint = new SKPaint { Color = SKColors.White.WithAlpha(alpha), ColorFilter = colors, IsAntialias = c.Turn % 90 != 0, FilterQuality = from.Width > to.Width * c.Size * 2 ? SKFilterQuality.Medium : SKFilterQuality.Low };
            canvas.DrawImage(image, from, to, paint);
        }
        else Missing(canvas, Box(c, size), c, alpha);
        canvas.Restore();
    }

    /// <summary>From the middle of the picture to its place in the video.</summary>
    public static SKMatrix Place(TimeClip c, SKSizeI size)
    {
        // Letters have a size of their own too.
        // The size is for when they move.
        float scale = (float)c.Size;
        return SKMatrix.CreateTranslation((float)(c.X * size.Width), (float)(c.Y * size.Height))
            .PreConcat(SKMatrix.CreateRotationDegrees((float)c.Turn)).PreConcat(SKMatrix.CreateScale(c.MirrorX ? -scale : scale, c.MirrorY ? -scale : scale));
    }

    /// <summary>The picture around its own middle, as big as it is at size 1.</summary>
    public static SKRect Box(TimeClip c, SKSizeI size)
    {
        if (c.Kind == ClipKind.Text)
        {
            var (_, room, edge) = Lines(c, size.Height / 1080f);
            return new(-room.Width / 2 - edge, -room.Height / 2 - edge, room.Width / 2 + edge, room.Height / 2 + edge);
        }
        float w = size.Width, h = size.Height;
        if (c.Kind != ClipKind.Color && c is { FileWidth: > 0, FileHeight: > 0 })
        {
            double wide = c.FileWidth * Math.Max(0.01, 1 - c.CutLeft - c.CutRight), high = c.FileHeight * Math.Max(0.01, 1 - c.CutTop - c.CutBottom);
            double scale = c.Fill ? Math.Max(w / wide, h / high) : Math.Min(w / wide, h / high);
            (w, h) = ((float)(wide * scale), (float)(high * scale));
        }
        return new(-w / 2, -h / 2, w / 2, h / 2);
    }

    static void Missing(SKCanvas canvas, SKRect box, TimeClip c, byte alpha)
    {
        using var fill = new SKPaint { Color = new SKColor(0x3A, 0x20, 0x24, alpha) };
        canvas.DrawRect(box, fill);
        using var ink = new SKPaint { Color = SKColors.White.WithAlpha(alpha), IsAntialias = true, Typeface = Mark.UsualFace, TextSize = Math.Max(8, box.Height / 20), TextAlign = SKTextAlign.Center };
        canvas.DrawText("Can't show " + c.Name, 0, 0, ink);
    }

    internal static SKColor Parse(string color, SKColor other) => SKColor.TryParse(color, out var c) ? c : other;

    // --- texts -------------------------------------------------------------------------

    const float LinePart = 1.25f;

    static (List<(List<(string Text, SKTypeface Face)> Pieces, float Width)> Lines, SKSize Room, float Edge) Lines(TimeClip c, float scale)
    {
        float size = c.FontSize * scale, wide = 0;
        var face = Mark.FaceOf(c.Font, c.Bold, c.Italic);
        List<(List<(string, SKTypeface)>, float)> all = [];
        foreach (string line in c.Text.ReplaceLineEndings("\n").Split('\n'))
        {
            var pieces = Mark.Pieces(line, face);
            float w = 0;
            foreach (var (text, its) in pieces)
            {
                using var pen = new SKPaint { Typeface = its, TextSize = size };
                w += pen.MeasureText(text);
            }
            wide = Math.Max(wide, w);
            all.Add((pieces, w));
        }
        return (all, new(wide, all.Count * size * LinePart), c.Box.Length > 0 ? size * 0.35f : size * 0.1f);
    }

    static void Write(SKCanvas canvas, SKSizeI size, TimeClip c, byte alpha)
    {
        float scale = size.Height / 1080f, big = c.FontSize * scale;
        var (lines, room, edge) = Lines(c, scale);
        var box = new SKRect(-room.Width / 2 - edge, -room.Height / 2 - edge, room.Width / 2 + edge, room.Height / 2 + edge);
        // All of it fades as one, or the letters would show through each other.
        using var whole = new SKPaint { Color = SKColors.White.WithAlpha(alpha) };
        canvas.SaveLayer(whole);
        if (c.Box.Length > 0)
        {
            using var fill = new SKPaint { Color = Parse(c.Box, SKColors.Black), IsAntialias = true };
            canvas.DrawRoundRect(box, big * 0.15f, big * 0.15f, fill);
        }
        void All(SKPaint paint, float dx = 0, float dy = 0)
        {
            foreach (var (i, (pieces, wide)) in lines.Index())
            {
                float x = c.Side switch { TextSide.Left => -room.Width / 2, TextSide.Right => room.Width / 2 - wide, _ => -wide / 2 } + dx, foot = -room.Height / 2 + (i + 0.5f) * big * LinePart + big * 0.36f + dy;
                foreach (var (text, face) in pieces)
                {
                    using var font = new SKFont(face, big) { Edging = SKFontEdging.Antialias, Subpixel = true, SkewX = c.Italic && !face.IsItalic ? -0.21f : 0 };
                    canvas.DrawText(text, x, foot, font, paint);
                    using var pen = new SKPaint { Typeface = face, TextSize = big };
                    x += pen.MeasureText(text);
                }
            }
        }
        if (c.Shadow)
        {
            using var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, Math.Max(0.5f, big * 0.05f));
            using var dark = new SKPaint { Color = new SKColor(0, 0, 0, 190), IsAntialias = true, MaskFilter = blur };
            All(dark, big * 0.04f, big * 0.05f);
        }
        if (c.Edge.Length > 0)
        {
            using var line = new SKPaint { Color = Parse(c.Edge, SKColors.Black), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = big * 0.12f, StrokeJoin = SKStrokeJoin.Round };
            All(line);
        }
        using var ink = new SKPaint { Color = Parse(c.Color, SKColors.White), IsAntialias = true };
        All(ink);
        canvas.Restore();
    }

    // --- colors ------------------------------------------------------------------------

    static SKColorFilter? Filter(TimeClip c)
    {
        if (c is { Light: 0, Contrast: 0, Colors: 0, Warmth: 0, Look: ColorLook.None }) return null;
        float[] all = Gray(1);
        // The ready looks first, so that the sliders change what is seen.
        all = c.Look switch
        {
            ColorLook.BlackWhite => Gray(0),
            ColorLook.Sepia => [0.393f, 0.769f, 0.189f, 0, 0, 0.349f, 0.686f, 0.168f, 0, 0, 0.272f, 0.534f, 0.131f, 0, 0, 0, 0, 0, 1, 0],
            ColorLook.Warm => Each(1.1f, 1.02f, 0.86f, 0.01f),
            ColorLook.Cool => Each(0.88f, 1, 1.13f, 0.01f),
            ColorLook.Vivid => Then(Gray(1.45f), Steep(1.12f)),
            ColorLook.Faded => Then(Gray(0.75f), Each(0.84f, 0.84f, 0.86f, 0.09f)),
            _ => all
        };
        if (c.Colors != 0) all = Then(all, Gray(1 + c.Colors / 100f));
        if (c.Warmth != 0) all = Then(all, Each(1 + c.Warmth / 400f, 1, 1 - c.Warmth / 400f, 0));
        if (c.Contrast != 0) all = Then(all, Steep(c.Contrast > 0 ? 1 + c.Contrast / 60f : 1 + c.Contrast / 125f));
        if (c.Light != 0) all = Then(all, c.Light > 0 ? Each(1 + c.Light / 100f, 1 + c.Light / 100f, 1 + c.Light / 100f, c.Light / 800f) : Each(1 + c.Light / 115f, 1 + c.Light / 115f, 1 + c.Light / 115f, 0));
        return SKColorFilter.CreateColorMatrix(all);
    }

    /// <param name="colors">0 is gray, 1 is as it was.</param>
    static float[] Gray(float colors)
    {
        float r = 0.2126f * (1 - colors), g = 0.7152f * (1 - colors), b = 0.0722f * (1 - colors);
        return [r + colors, g, b, 0, 0, r, g + colors, b, 0, 0, r, g, b + colors, 0, 0, 0, 0, 0, 1, 0];
    }

    static float[] Each(float r, float g, float b, float add) => [r, 0, 0, 0, add, 0, g, 0, 0, add, 0, 0, b, 0, add, 0, 0, 0, 1, 0];
    static float[] Steep(float by) => Each(by, by, by, 0.5f * (1 - by));

    /// <summary>First one and then the other.</summary>
    static float[] Then(float[] a, float[] b)
    {
        var c = new float[20];
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 5; x++)
            {
                for (int k = 0; k < 4; k++) c[y * 5 + x] += b[y * 5 + k] * a[k * 5 + x];
                if (x == 4) c[y * 5 + 4] += b[y * 5 + 4];
            }
        return c;
    }
}
