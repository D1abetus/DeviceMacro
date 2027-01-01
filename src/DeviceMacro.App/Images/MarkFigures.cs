using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <summary>The shapes of the Shapes tool. The names are kept in the files of ImageMacro, so they must not change.</summary>
public enum Figure
{
    Square, RoundedSquare, Circle, Diamond, Trapezoid, Parallelogram, Triangle, RightTriangle,
    Pentagon, Hexagon, Heptagon, Octagon, Star3, Star4, Star5, Star6,
    Arrow, NotchedArrow, ArrowBox, Chevron,
    BoxCallout, RoundedCallout, EllipseCallout, Cloud,
    Lightning, Check, Cross, Gear, Heart
}

/// <summary>Shapes that fill a box between two corners.</summary>
public sealed partial record Mark
{
    public Figure Figure { get; init; }
    /// <summary>How many quarters a shape is turned to the right.</summary>
    public int Quarters { get; init; }
    /// <summary>A shape looks to the left instead of to the right. It is mirrored first, and then turned.</summary>
    public bool Mirrored { get; init; }

    /// <summary>In the groups in which they are shown.</summary>
    public static readonly (string Name, Figure[] Figures)[] FigureGroups =
    [
        ("Basic", [Figure.Square, Figure.RoundedSquare, Figure.Circle, Figure.Diamond, Figure.Trapezoid, Figure.Parallelogram, Figure.Triangle, Figure.RightTriangle]),
        ("Polygons and stars", [Figure.Pentagon, Figure.Hexagon, Figure.Heptagon, Figure.Octagon, Figure.Star3, Figure.Star4, Figure.Star5, Figure.Star6]),
        ("Arrows", [Figure.Arrow, Figure.NotchedArrow, Figure.ArrowBox, Figure.Chevron]),
        ("Callouts", [Figure.BoxCallout, Figure.RoundedCallout, Figure.EllipseCallout, Figure.Cloud]),
        ("Symbols", [Figure.Lightning, Figure.Check, Figure.Cross, Figure.Gear, Figure.Heart])
    ];

    public static string NameOf(Figure figure) => figure switch
    {
        Figure.Square => "Rectangle",
        Figure.RoundedSquare => "Rounded rectangle",
        Figure.Circle => "Oval",
        Figure.RightTriangle => "Right triangle",
        Figure.Star3 => "Star with 3 points",
        Figure.Star4 => "Star with 4 points",
        Figure.Star5 => "Star with 5 points",
        Figure.Star6 => "Star with 6 points",
        Figure.Arrow => "Wide arrow",
        Figure.NotchedArrow => "Arrow with a notch",
        Figure.ArrowBox => "Box that points",
        Figure.BoxCallout => "Box that speaks",
        Figure.RoundedCallout => "Rounded box that speaks",
        Figure.EllipseCallout => "Oval that speaks",
        Figure.Cloud => "Thought cloud",
        Figure.Check => "Check mark",
        _ => figure.ToString()
    };

    /// <summary>These look to where they are dragged. The others are never mirrored by it.</summary>
    static bool Looks(Figure f) => f is Figure.RightTriangle or Figure.Parallelogram or Figure.Arrow or Figure.NotchedArrow or Figure.ArrowBox or Figure.Chevron or Figure.BoxCallout or Figure.RoundedCallout or Figure.EllipseCallout or Figure.Cloud;

    /// <summary>A shape that was just dragged, maybe past its other corner.</summary>
    /// <param name="wasLeft">Whether its end was on the left side of its beginning before.</param>
    public Mark Looking(bool wasLeft) => Kind == MarkKind.Figure && Looks(Figure) && B.X < A.X != wasLeft ? Turned(0, true) : this;

    /// <param name="mirror">Is done first, from left to right.</param>
    public Mark Turned(int quarters, bool mirror = false) => this with { Quarters = ((mirror ? -Quarters : Quarters) + quarters + 8) % 4, Mirrored = Mirrored != mirror };

    /// <summary>Follows the image when it is turned or mirrored.</summary>
    Mark TurnedBy(SKMatrix m)
    {
        if (Kind != MarkKind.Figure) return this;
        bool mirror = m.ScaleX * m.ScaleY - m.SkewX * m.SkewY < 0;
        double angle = mirror ? Math.Atan2(-m.SkewY, -m.ScaleX) : Math.Atan2(m.SkewY, m.ScaleX);
        return Turned((int)Math.Round(angle / (Math.PI / 2)), mirror);
    }

    /// <summary>The line around the shape in its place.</summary>
    SKPath FigurePath()
    {
        var box = Box;
        bool side = Quarters % 2 != 0;
        var (w, h) = side ? (box.Height, box.Width) : (box.Width, box.Height);
        var path = PathOf(Figure, Math.Max(w, 0.01f), Math.Max(h, 0.01f));
        var m = SKMatrix.CreateTranslation(-w / 2, -h / 2);
        if (Mirrored) m = m.PostConcat(SKMatrix.CreateScale(-1, 1));
        m = m.PostConcat(SKMatrix.CreateRotationDegrees(Quarters * 90)).PostConcat(SKMatrix.CreateTranslation(box.MidX, box.MidY));
        path.Transform(m);
        return path;
    }

    /// <summary>A shape from 0, 0 to its width and height, as it is before it is turned.</summary>
    public static SKPath PathOf(Figure figure, float w, float h)
    {
        var path = new SKPath();
        float least = Math.Min(w, h);
        // In parts of the width and the height.
        SKPath Points(params (float X, float Y)[] all)
        {
            path.AddPoly([.. all.Select(p => new SKPoint(p.X * w, p.Y * h))]);
            return path;
        }
        SKPath Around(int count, Func<int, float> away, Func<int, double>? turn = null) => AroundMiddle(path, w, h, count, away, turn);
        SKPath Star(int points, float inner) => Around(points * 2, i => i % 2 == 0 ? 1 : inner);
        // What speaks has its foot at the bottom on the left.
        SKPath Speaks(Action<SKPath, SKRect> body)
        {
            body(path, new(0, 0, w, h * 0.78f));
            using var foot = new SKPath();
            foot.AddPoly([new(w * 0.02f, h), new(w * 0.14f, h * 0.55f), new(w * 0.4f, h * 0.55f), new(w * 0.34f, h * 0.76f)]);
            return path.Op(foot, SKPathOp.Union) is { } joined ? Instead(joined) : path;
        }
        SKPath Instead(SKPath other)
        {
            path.Dispose();
            return path = other;
        }
        // The tip of an arrow is as long as it is high, when there is room.
        float tip = Math.Min(h * 0.5f, w * 0.6f) / w, dent = Math.Min(h * 0.25f, w * 0.3f) / w;
        switch (figure)
        {
            case Figure.Square: path.AddRect(new(0, 0, w, h)); return path;
            case Figure.RoundedSquare: path.AddRoundRect(new(0, 0, w, h), least * 0.2f, least * 0.2f); return path;
            case Figure.Circle: path.AddOval(new(0, 0, w, h)); return path;
            case Figure.Diamond: return Points((0.5f, 0), (1, 0.5f), (0.5f, 1), (0, 0.5f));
            case Figure.Trapezoid: return Points((0.22f, 0), (0.78f, 0), (1, 1), (0, 1));
            case Figure.Parallelogram: return Points((0.28f, 0), (1, 0), (0.72f, 1), (0, 1));
            case Figure.Triangle: return Points((0.5f, 0), (1, 1), (0, 1));
            case Figure.RightTriangle: return Points((0, 0), (1, 1), (0, 1));
            case Figure.Pentagon: return Around(5, _ => 1);
            case Figure.Hexagon: return Around(6, _ => 1);
            case Figure.Heptagon: return Around(7, _ => 1);
            case Figure.Octagon: return Around(8, _ => 1, i => i * 45 + 22.5);
            case Figure.Star3: return Star(3, 0.2f);
            case Figure.Star4: return Star(4, 0.22f);
            case Figure.Star5: return Star(5, 0.4f);
            case Figure.Star6: return Star(6, 0.577f);
            case Figure.Arrow: return Points((0, 0.25f), (1 - tip, 0.25f), (1 - tip, 0), (1, 0.5f), (1 - tip, 1), (1 - tip, 0.75f), (0, 0.75f));
            case Figure.NotchedArrow: return Points((0, 0.25f), (1 - tip, 0.25f), (1 - tip, 0), (1, 0.5f), (1 - tip, 1), (1 - tip, 0.75f), (0, 0.75f), (dent, 0.5f));
            case Figure.ArrowBox: return Points((0, 0), (1 - tip, 0), (1, 0.5f), (1 - tip, 1), (0, 1));
            case Figure.Chevron: return Points((0, 0), (1 - tip, 0), (1, 0.5f), (1 - tip, 1), (0, 1), (tip, 0.5f));
            case Figure.BoxCallout: return Speaks((p, box) => p.AddRect(box));
            case Figure.RoundedCallout: return Speaks((p, box) => p.AddRoundRect(box, least * 0.15f, least * 0.15f));
            case Figure.EllipseCallout: return Speaks((p, box) => p.AddOval(box));
            case Figure.Cloud:
                foreach (var (x, y, wide, high) in new[] { (0.32f, 0.2f, 0.2f, 0.17f), (0.56f, 0.15f, 0.19f, 0.15f), (0.79f, 0.23f, 0.18f, 0.16f), (0.85f, 0.43f, 0.15f, 0.16f), (0.7f, 0.6f, 0.19f, 0.15f), (0.45f, 0.63f, 0.2f, 0.15f), (0.22f, 0.55f, 0.17f, 0.15f), (0.15f, 0.36f, 0.15f, 0.15f), (0.5f, 0.39f, 0.36f, 0.25f) })
                {
                    using var puff = new SKPath();
                    puff.AddOval(new((x - wide) * w, (y - high) * h, (x + wide) * w, (y + high) * h));
                    if (path.Op(puff, SKPathOp.Union) is { } joined) Instead(joined);
                }
                path.AddOval(new(w * 0.09f, h * 0.76f, w * 0.25f, h * 0.89f));
                path.AddOval(new(0, h * 0.91f, w * 0.1f, h));
                return path;
            case Figure.Lightning: return Points((0.39f, 0), (0.6f, 0.28f), (0.51f, 0.315f), (0.77f, 0.555f), (0.685f, 0.595f), (1, 1), (0.465f, 0.69f), (0.565f, 0.645f), (0.23f, 0.45f), (0.35f, 0.39f), (0, 0.18f));
            case Figure.Check: return Points((0, 0.58f), (0.15f, 0.43f), (0.36f, 0.65f), (0.84f, 0), (1, 0.13f), (0.38f, 1));
            case Figure.Cross: return Points((0.17f, 0), (0.5f, 0.33f), (0.83f, 0), (1, 0.17f), (0.67f, 0.5f), (1, 0.83f), (0.83f, 1), (0.5f, 0.67f), (0.17f, 1), (0, 0.83f), (0.33f, 0.5f), (0, 0.17f));
            case Figure.Gear:
                Instead(GearBody(w, h));
                path.FillType = SKPathFillType.EvenOdd;
                path.AddOval(new(w * 0.32f, h * 0.32f, w * 0.68f, h * 0.68f));
                return path;
            default: return HeartIn(path, new(0, 0, w, h));
        }
    }

    /// <summary>A gear without its hole.</summary>
    static SKPath GearBody(float w, float h) => AroundMiddle(new(), w, h, 32, i => i % 4 is 1 or 2 ? 1 : 0.77f, i => i / 4 * 45 + (i % 4) switch { 0 => -13, 1 => -8, 2 => 8, _ => 13 });

    /// <summary>Points around a middle, stretched so that they touch all sides.</summary>
    /// <param name="turn">The angle of each point from the top, when they are not evenly apart.</param>
    static SKPath AroundMiddle(SKPath path, float w, float h, int count, Func<int, float> away, Func<int, double>? turn = null)
    {
        var all = Enumerable.Range(0, count).Select(i => (Angle: (turn?.Invoke(i) ?? i * 360.0 / count) * Math.PI / 180, Away: away(i))).Select(p => (X: (float)Math.Sin(p.Angle) * p.Away, Y: -(float)Math.Cos(p.Angle) * p.Away)).ToList();
        float left = all.Min(p => p.X), right = all.Max(p => p.X), top = all.Min(p => p.Y), bottom = all.Max(p => p.Y);
        path.AddPoly([.. all.Select(p => new SKPoint((p.X - left) / (right - left) * w, (p.Y - top) / (bottom - top) * h))]);
        return path;
    }

    static SKPath HeartIn(SKPath path, SKRect box)
    {
        float w = box.Width / 2, h = box.Height;
        // The bows reach the top of the box.
        float top = box.Top;
        path.MoveTo(box.MidX, box.Bottom);
        path.CubicTo(box.MidX - w * 0.55f, top + h * 0.8f, box.Left, top + h * 0.6f, box.Left, top + h * 0.3f);
        path.CubicTo(box.Left, top - h * 0.06f, box.MidX - w * 0.28f, top - h * 0.1f, box.MidX, top + h * 0.17f);
        path.CubicTo(box.MidX + w * 0.28f, top - h * 0.1f, box.Right, top - h * 0.06f, box.Right, top + h * 0.3f);
        path.CubicTo(box.Right, top + h * 0.6f, box.MidX + w * 0.55f, top + h * 0.8f, box.MidX, box.Bottom);
        path.Close();
        return path;
    }
}
