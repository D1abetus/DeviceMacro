using System.Globalization;
using System.Text;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.App.Images;

public enum QrBody { Square, Small, Dots, Rounded, Vertical, Horizontal, Diamond, Star }
/// <summary>The rings in three corners, and what is inside them.</summary>
public enum QrCorner { Square, Rounded, Circle, Leaf, Diamond, Dots }
public enum QrBlend { None, Across, Down, Slanted, Round }

/// <summary>How a QR code looks.</summary>
public sealed record QrLook
{
    public SKColor Color { get; init; } = SKColors.Black;
    /// <summary>The other end of the blend.</summary>
    public SKColor Second { get; init; } = new(0x3D, 0x6B, 0xE9);
    public QrBlend Blend { get; init; }
    /// <summary>Null is the same as the rest.</summary>
    public SKColor? CornerColor { get; init; }
    public SKColor Back { get; init; } = SKColors.White;
    public bool SeeThrough { get; init; }
    public QrBody Body { get; init; }
    public QrCorner Frame { get; init; }
    public QrCorner Ball { get; init; }
    public SKBitmap? Logo { get; init; }
    /// <summary>In percents of the code's side.</summary>
    public int LogoSize { get; init; } = 22;
    /// <summary>No squares behind the logo.</summary>
    public bool ClearBehind { get; init; } = true;
    /// <summary>The empty edge, in squares of the code. Readers want four.</summary>
    public int Margin { get; init; } = 4;
    public QrLevel Level { get; init; }

    /// <summary>A logo hides a part of the code, so it then needs the most spare parts.</summary>
    public QrLevel RealLevel => Level != QrLevel.Auto ? Level : Logo != null ? QrLevel.H : QrLevel.M;
}

/// <summary>Draws QR codes.</summary>
public static class QrPainter
{
    public static SKBitmap Draw(bool[,] code, QrLook look, int side)
    {
        var b = Pixel.New(side, side);
        using var canvas = new SKCanvas(b);
        Draw(canvas, code, look, side);
        return b;
    }

    /// <summary>A file with shapes instead of pixels, which stays sharp in every size.</summary>
    public static byte[] Svg(bool[,] code, QrLook look, int side)
    {
        // Written here, because Skia leaves a blend from the middle out of its own SVG files.
        static string N(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        static string Hex(SKColor c) => $"#{c.Red:X2}{c.Green:X2}{c.Blue:X2}";
        var (cell, at) = Place(code, look, side);
        int n = code.GetLength(0);
        var t = new StringBuilder($"<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" width=\"{side}\" height=\"{side}\" viewBox=\"0 0 {side} {side}\">\n");
        string fill = Hex(look.Color);
        if (look.Blend != QrBlend.None)
        {
            string stops = $"<stop offset=\"0\" stop-color=\"{Hex(look.Color)}\"/><stop offset=\"1\" stop-color=\"{Hex(look.Second)}\"/>";
            t.Append("<defs>").Append(look.Blend == QrBlend.Round ? $"<radialGradient id=\"blend\" gradientUnits=\"userSpaceOnUse\" cx=\"{N(n / 2f)}\" cy=\"{N(n / 2f)}\" r=\"{N(n * 0.7f)}\">{stops}</radialGradient>"
                : $"<linearGradient id=\"blend\" gradientUnits=\"userSpaceOnUse\" x1=\"0\" y1=\"0\" x2=\"{(look.Blend == QrBlend.Down ? 0 : n)}\" y2=\"{(look.Blend == QrBlend.Across ? 0 : n)}\">{stops}</linearGradient>").Append("</defs>\n");
            fill = "url(#blend)";
        }
        if (!look.SeeThrough) t.Append($"<rect width=\"{side}\" height=\"{side}\" fill=\"{Hex(look.Back)}\"/>\n");
        t.Append($"<g transform=\"translate({N(at)} {N(at)}) scale({N(cell)})\">\n");
        var (body, corners, logo) = Shapes(code, look);
        using (body)
        using (corners)
        {
            t.Append($"<path fill=\"{fill}\" d=\"{body.ToSvgPathData()}\"/>\n");
            t.Append($"<path fill=\"{(look.CornerColor is { } c ? Hex(c) : fill)}\" fill-rule=\"evenodd\" d=\"{corners.ToSvgPathData()}\"/>\n");
        }
        if (look.Logo is { } l) t.Append($"<image x=\"{N(logo.Left)}\" y=\"{N(logo.Top)}\" width=\"{N(logo.Width)}\" height=\"{N(logo.Height)}\" xlink:href=\"data:image/png;base64,{Convert.ToBase64String(ImageFiles.Encode(l, ".png"))}\"/>\n");
        return Encoding.UTF8.GetBytes(t.Append("</g>\n</svg>\n").ToString());
    }

    public static byte[] Pdf(bool[,] code, QrLook look, int side)
    {
        using var to = new MemoryStream();
        using (var doc = SKDocument.CreatePdf(to))
        {
            Draw(doc.BeginPage(side, side), code, look, side);
            doc.EndPage();
            doc.Close();
        }
        return to.ToArray();
    }

    /// <summary>How big one square is, and where the first one begins.</summary>
    static (float Cell, float At) Place(bool[,] code, QrLook look, int side)
    {
        int n = code.GetLength(0);
        float cell = (float)side / (n + 2 * look.Margin);
        // Whole pixels keep the squares sharp. What is left over goes to the edge.
        if (cell >= 1) cell = MathF.Floor(cell);
        return (cell, MathF.Floor((side - n * cell) / 2));
    }

    /// <summary>The squares, the corners and the place of the logo, counted in squares of the code.</summary>
    static (SKPath Body, SKPath Corners, SKRect Logo) Shapes(bool[,] code, QrLook look)
    {
        int n = code.GetLength(0);
        SKRect hole = default, place = default;
        if (look.Logo is { } logo)
        {
            float big = n * look.LogoSize / 100f, scale = Math.Min(big / logo.Width, big / logo.Height);
            place = SKRect.Create((n - logo.Width * scale) / 2, (n - logo.Height * scale) / 2, logo.Width * scale, logo.Height * scale);
            if (look.ClearBehind) hole = SKRect.Inflate(place, 0.4f, 0.4f);
        }
        bool On(int x, int y) => x >= 0 && y >= 0 && x < n && y < n && code[y, x] && !InCorner(x, y, n) && !(hole.Width > 0 && hole.IntersectsWith(SKRect.Create(x + 0.01f, y + 0.01f, 0.98f, 0.98f)));
        var corners = new SKPath { FillType = SKPathFillType.EvenOdd };
        foreach (var (x, y, sharp) in new[] { (0, 0, 2), (n - 7, 0, 3), (0, n - 7, 1) })
        {
            using var frame = Frame(look.Frame, x, y, sharp);
            using var ball = Ball(look.Ball, x + 2, y + 2, sharp);
            corners.AddPath(frame);
            corners.AddPath(ball);
        }
        return (Body(look.Body, n, On), corners, place);
    }

    static void Draw(SKCanvas canvas, bool[,] code, QrLook look, int side)
    {
        var (cell, at) = Place(code, look, side);
        if (!look.SeeThrough)
        {
            using var back = new SKPaint { Color = look.Back };
            canvas.DrawRect(0, 0, side, side, back);
        }
        canvas.Save();
        canvas.Translate(at, at);
        canvas.Scale(cell);
        var (body, corners, logo) = Shapes(code, look);
        using var blend = Blend(look, code.GetLength(0));
        using (body)
        using (corners)
        using (var paint = new SKPaint { IsAntialias = true, Color = look.Color, Shader = blend })
        {
            canvas.DrawPath(body, paint);
            if (look.CornerColor is { } other) (paint.Color, paint.Shader) = (other, null);
            canvas.DrawPath(corners, paint);
        }
        if (look.Logo is { } l)
        {
            using var smooth = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.High };
            canvas.DrawBitmap(l, logo, smooth);
        }
        canvas.Restore();
    }

    static bool InCorner(int x, int y, int n) => x < 7 && y < 7 || x >= n - 7 && y < 7 || x < 7 && y >= n - 7;

    static SKShader? Blend(QrLook look, int n)
    {
        SKColor[] colors = [look.Color, look.Second];
        return look.Blend switch
        {
            QrBlend.Across => SKShader.CreateLinearGradient(new(0, 0), new(n, 0), colors, SKShaderTileMode.Clamp),
            QrBlend.Down => SKShader.CreateLinearGradient(new(0, 0), new(0, n), colors, SKShaderTileMode.Clamp),
            QrBlend.Slanted => SKShader.CreateLinearGradient(new(0, 0), new(n, n), colors, SKShaderTileMode.Clamp),
            QrBlend.Round => SKShader.CreateRadialGradient(new(n / 2f, n / 2f), n * 0.7f, colors, SKShaderTileMode.Clamp),
            _ => null
        };
    }

    static SKPath Body(QrBody kind, int n, Func<int, int, bool> on)
    {
        var p = new SKPath();
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                if (!on(x, y)) continue;
                float mx = x + 0.5f, my = y + 0.5f;
                switch (kind)
                {
                    case QrBody.Square:
                        // Neighbours in a row are one box, so that no thin lines show between them.
                        int from = x;
                        while (on(x + 1, y)) x++;
                        p.AddRect(new(from, y, x + 1, y + 1));
                        break;
                    case QrBody.Small: p.AddRect(new(x + 0.1f, y + 0.1f, x + 0.9f, y + 0.9f)); break;
                    case QrBody.Dots: p.AddCircle(mx, my, 0.46f); break;
                    case QrBody.Diamond: p.AddPoly([new(mx, y - 0.08f), new(x + 1.08f, my), new(mx, y + 1.08f), new(x - 0.08f, my)]); break;
                    case QrBody.Star:
                        p.AddPoly([.. Enumerable.Range(0, 10).Select(i => (Turn: i * MathF.PI / 5 - MathF.PI / 2, Far: i % 2 == 0 ? 0.62f : 0.36f)).Select(s => new SKPoint(mx + MathF.Cos(s.Turn) * s.Far, my + MathF.Sin(s.Turn) * s.Far))]);
                        break;
                    case QrBody.Vertical:
                        if (on(x, y - 1)) break;
                        int end = y;
                        while (on(x, end + 1)) end++;
                        p.AddRoundRect(new(x + 0.08f, y + 0.03f, x + 0.92f, end + 0.97f), 0.42f, 0.42f);
                        break;
                    case QrBody.Horizontal:
                        int start = x;
                        while (on(x + 1, y)) x++;
                        p.AddRoundRect(new(start + 0.03f, y + 0.08f, x + 0.97f, y + 0.92f), 0.42f, 0.42f);
                        break;
                    case QrBody.Rounded:
                        // A corner is round where nothing touches it.
                        bool left = on(x - 1, y), up = on(x, y - 1), right = on(x + 1, y), down = on(x, y + 1);
                        float R(bool a, bool b) => a || b ? 0 : 0.5f;
                        Add(p, new(x, y, x + 1, y + 1), R(left, up), R(right, up), R(right, down), R(left, down));
                        break;
                }
            }
        return p;
    }

    static void Add(SKPath p, SKRect box, float a, float b, float c, float d)
    {
        using var r = new SKRoundRect();
        r.SetRectRadii(box, [new(a, a), new(b, b), new(c, c), new(d, d)]);
        p.AddRoundRect(r);
    }

    static float[] Radii(float round, int sharp) => [.. Enumerable.Range(0, 4).Select(i => i == sharp ? 0 : round)];

    static SKPath Frame(QrCorner kind, int x, int y, int sharp)
    {
        var p = new SKPath { FillType = SKPathFillType.EvenOdd };
        SKRect outside = SKRect.Create(x, y, 7, 7), inside = SKRect.Create(x + 1, y + 1, 5, 5);
        switch (kind)
        {
            case QrCorner.Circle:
                p.AddOval(outside);
                p.AddOval(inside);
                break;
            case QrCorner.Rounded:
                p.AddRoundRect(outside, 2, 2);
                p.AddRoundRect(inside, 1.2f, 1.2f);
                break;
            case QrCorner.Leaf:
                float[] o = Radii(2.8f, sharp), i = Radii(1.9f, sharp);
                Add(p, outside, o[0], o[1], o[2], o[3]);
                Add(p, inside, i[0], i[1], i[2], i[3]);
                break;
            case QrCorner.Diamond:
                // Cut corners. A whole diamond could not be read.
                foreach (var (box, cut) in new[] { (outside, 1.8f), (inside, 1.2f) })
                    p.AddPoly([new(box.Left + cut, box.Top), new(box.Right - cut, box.Top), new(box.Right, box.Top + cut), new(box.Right, box.Bottom - cut), new(box.Right - cut, box.Bottom), new(box.Left + cut, box.Bottom), new(box.Left, box.Bottom - cut), new(box.Left, box.Top + cut)]);
                break;
            case QrCorner.Dots:
                p.FillType = SKPathFillType.Winding;
                for (int k = 0; k < 7; k++)
                    for (int j = 0; j < 7; j++)
                        if (k is 0 or 6 || j is 0 or 6) p.AddCircle(x + k + 0.5f, y + j + 0.5f, 0.48f);
                break;
            default:
                p.AddRect(outside);
                p.AddRect(inside);
                break;
        }
        return p;
    }

    static SKPath Ball(QrCorner kind, int x, int y, int sharp)
    {
        var p = new SKPath();
        var box = SKRect.Create(x, y, 3, 3);
        switch (kind)
        {
            case QrCorner.Circle: p.AddOval(box); break;
            case QrCorner.Rounded: p.AddRoundRect(box, 0.8f, 0.8f); break;
            case QrCorner.Leaf:
                float[] r = Radii(1.3f, sharp);
                Add(p, box, r[0], r[1], r[2], r[3]);
                break;
            case QrCorner.Diamond: p.AddPoly([new(x + 1.5f, y - 0.3f), new(x + 3.3f, y + 1.5f), new(x + 1.5f, y + 3.3f), new(x - 0.3f, y + 1.5f)]); break;
            case QrCorner.Dots:
                // Four dots that meet in the middle. Dots that stand apart could not be read.
                SKPath flower = new();
                flower.AddRect(new(x + 0.15f, y + 0.9f, x + 2.85f, y + 2.1f));
                foreach (var (i, j) in new[] { (0, 0), (1, 0), (0, 1), (1, 1) })
                {
                    using var dot = new SKPath();
                    dot.AddCircle(x + 0.78f + i * 1.44f, y + 0.78f + j * 1.44f, 0.78f);
                    flower = flower.Op(dot, SKPathOp.Union);
                }
                p.Dispose();
                return flower;
            default: p.AddRect(box); break;
        }
        return p;
    }

    static readonly SKColor SampleColor = new(0x7F, 0x93, 0xA8);

    static SKBitmap Sample(float side, Func<SKPath> make)
    {
        var b = Pixel.New(56, 56);
        using var canvas = new SKCanvas(b);
        canvas.Scale(56 / (side + 1));
        canvas.Translate(0.5f, 0.5f);
        using var paint = new SKPaint { IsAntialias = true, Color = SampleColor };
        using var path = make();
        canvas.DrawPath(path, paint);
        return b;
    }

    /// <summary>A small picture of the shape, for its button.</summary>
    public static SKBitmap Sample(QrBody kind)
    {
        string[] some = ["11010", "01110", "11011", "00110", "10101"];
        return Sample(5, () => Body(kind, 5, (x, y) => x >= 0 && y >= 0 && x < 5 && y < 5 && some[y][x] == '1'));
    }
    public static SKBitmap SampleFrame(QrCorner kind) => Sample(7, () => Frame(kind, 0, 0, 2));
    public static SKBitmap SampleBall(QrCorner kind) => Sample(3, () => Ball(kind, 0, 0, 2));

    public static readonly string[] Logos = ["Link", "Mail", "Phone", "Wi-Fi", "Place", "Person", "Heart"];

    /// <summary>A simple picture for the middle of a code.</summary>
    public static SKBitmap Logo(string name, SKColor color)
    {
        var b = Pixel.New(240, 240);
        using var canvas = new SKCanvas(b);
        canvas.Scale(12);
        using var fill = new SKPaint { IsAntialias = true, Color = color };
        using var white = new SKPaint { IsAntialias = true, Color = SKColors.White };
        using var line = new SKPaint { IsAntialias = true, Color = SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        canvas.DrawRoundRect(0, 0, 20, 20, 4.5f, 4.5f, fill);
        void Line(string path)
        {
            using var p = SKPath.ParseSvgPathData(path);
            canvas.DrawPath(p, line);
        }
        void Fill(string path)
        {
            using var p = SKPath.ParseSvgPathData(path);
            canvas.DrawPath(p, white);
        }
        switch (name)
        {
            case "Mail": Line("M4,6 H16 V14.5 H4 Z M4,6.5 L10,11 L16,6.5"); break;
            case "Phone": Fill("M5,4 L8,3.5 L9.3,7 L7.6,8.4 C8.4,10.2 9.8,11.6 11.6,12.4 L13,10.7 L16.5,12 L16,15 C15.8,16 15,16.5 14,16.4 C8.5,15.8 4.2,11.5 3.6,6 C3.5,5 4,4.2 5,4 Z"); break;
            case "Wi-Fi":
                Line("M3.5,8.5 C7.2,4.9 12.8,4.9 16.5,8.5 M5.9,11.1 C8.3,8.9 11.7,8.9 14.1,11.1 M8.1,13.4 C9.2,12.4 10.8,12.4 11.9,13.4");
                canvas.DrawCircle(10, 15.6f, 1, white);
                break;
            case "Place":
                Fill("M10,17 C6.5,12.8 5,10.6 5,8 A5,5 0 0 1 15,8 C15,10.6 13.5,12.8 10,17 Z");
                canvas.DrawCircle(10, 8, 1.9f, fill);
                break;
            case "Person":
                canvas.DrawCircle(10, 7, 3, white);
                Fill("M4.2,16 C4.2,9.8 15.8,9.8 15.8,16 Z");
                break;
            case "Heart": Fill("M10,16 C4,11.8 3.4,9.4 3.6,7.6 C4,4.6 8,3.8 10,6.8 C12,3.8 16,4.6 16.4,7.6 C16.6,9.4 16,11.8 10,16 Z"); break;
            default: Line("M8.8,11.2 L11.2,8.8 M9.4,6.9 L11,5.3 A2.6,2.6 0 0 1 14.7,9 L13.1,10.6 M10.6,13.1 L9,14.7 A2.6,2.6 0 0 1 5.3,11 L6.9,9.4"); break;
        }
        return b;
    }
}
