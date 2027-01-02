using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <summary>What a numbered step looks like. The names are kept in the files of ImageMacro, so they must not change.</summary>
public enum StepShape { Circle, Number, Box, Triangle, Hexagon, Star, Heart, Question, Exclamation, Up, UpRight, Right, DownRight, Down, DownLeft, Left, UpLeft, Gear, Check, Cross }

/// <summary>The shapes of numbered steps. The number is inside a shape that has room for it, and otherwise beside it. All of it together has its middle at A.</summary>
public sealed partial record Mark
{
    public StepShape Shape { get; init; }

    public static string NameOf(StepShape shape) => shape switch
    {
        StepShape.Number => "Only the number",
        StepShape.Question => "Question mark",
        StepShape.Exclamation => "Exclamation mark",
        StepShape.Check => "Check mark",
        StepShape.Up => "Arrow up",
        StepShape.UpRight => "Arrow up and right",
        StepShape.Right => "Arrow right",
        StepShape.DownRight => "Arrow down and right",
        StepShape.Down => "Arrow down",
        StepShape.DownLeft => "Arrow down and left",
        StepShape.Left => "Arrow left",
        StepShape.UpLeft => "Arrow up and left",
        _ => shape.ToString()
    };

    /// <summary>Where the parts of a step are.</summary>
    /// <param name="Number">The middle of the number.</param>
    /// <param name="Fits">How wide the number can be inside the shape. 0 is beside it, where it has room.</param>
    readonly record struct StepPlace(SKRect All, SKPoint Number, float Fits, SKPoint Tail = default, SKPoint Tip = default);

    StepPlace Placed()
    {
        float r = StepRadius;
        SKRect Around(float left, float top, float right, float bottom) => new(A.X + left * r, A.Y + top * r, A.X + right * r, A.Y + bottom * r);
        switch (Shape)
        {
            case StepShape.Circle: return new(Around(-1, -1, 1, 1), A, r * 1.6f);
            case StepShape.Box: return new(Around(-0.95f, -0.95f, 0.95f, 0.95f), A, r * 1.6f);
            case StepShape.Hexagon: return new(Around(-1.15f, -1, 1.15f, 1), A, r * 1.65f);
            case StepShape.Triangle: return new(Around(-1.5f, -1.35f, 1.5f, 1.15f), new(A.X, A.Y + r * 0.42f), r * 1.35f);
            case StepShape.Star: return new(Around(-1.6f, -1.55f, 1.6f, 1.5f), new(A.X, A.Y + r * 0.08f), r * 1.35f);
            case StepShape.Gear: return new(Around(-1.4f, -1.4f, 1.4f, 1.4f), A, r * 1.6f);
            case StepShape.Heart: return new(Around(-1.3f, -1.1f, 1.3f, 1.25f), new(A.X, A.Y - r * 0.12f), r * 1.7f);
        }
        float wide = Math.Max(WidthOf(0, Text.Length), FontSize * 0.3f), high = FontSize * 0.73f, gap = FontSize * 0.2f;
        SKRect Box(SKPoint middle) => new(middle.X - wide / 2, middle.Y - high / 2, middle.X + wide / 2, middle.Y + high / 2);
        if (Shape == StepShape.Number)
        {
            var box = Box(A);
            box.Inflate(gap / 2, gap / 2);
            return new(box, A, 0);
        }
        if (Shape is StepShape.Check or StepShape.Cross)
        {
            // The mark is where a list has it, before the number.
            float mark = FontSize * 1.25f, half = (mark + gap + wide) / 2;
            return new(new(A.X - half, A.Y - mark / 2, A.X + half, A.Y + mark / 2), new(A.X + half - wide / 2, A.Y), 0);
        }
        if (Shape is StepShape.Question or StepShape.Exclamation)
        {
            // On the same line, like the end of a sentence.
            using var sign = SignPen;
            float signWide = sign.MeasureText(Sign), tall = sign.TextSize * 0.73f, half = (signWide + gap / 2 + wide) / 2;
            return new(new(A.X - half, A.Y - tall / 2, A.X + half, A.Y + tall / 2), new(A.X + half - wide / 2, A.Y + tall / 2 - high / 2), 0);
        }
        // The number is behind the arrow, so that it points from the number to what it is about.
        double turn = (Shape - StepShape.Up) * Math.PI / 4;
        float x = (float)Math.Sin(turn), y = -(float)Math.Cos(turn), length = FontSize * 1.9f;
        float Away(float room, float part) => MathF.Abs(part) < 0.01f ? float.MaxValue : room / MathF.Abs(part);
        float behind = Math.Min(Away(wide / 2 + gap, x), Away(high / 2 + gap, y)), whole = length + behind * 2 - gap;
        var tip = new SKPoint(A.X + x * whole / 2, A.Y + y * whole / 2);
        var tail = new SKPoint(tip.X - x * length, tip.Y - y * length);
        var number = new SKPoint(tail.X - x * behind, tail.Y - y * behind);
        var arrow = new SKRect(Math.Min(tip.X, tail.X), Math.Min(tip.Y, tail.Y), Math.Max(tip.X, tail.X), Math.Max(tip.Y, tail.Y));
        arrow.Inflate(FontSize * 0.25f, FontSize * 0.25f);
        return new(SKRect.Union(arrow, Box(number)), number, 0, tail, tip);
    }

    string Sign => Shape == StepShape.Question ? "?" : "!";
    SKPaint SignPen => new() { Typeface = Strong.Value, TextSize = FontSize * 2.1f, Color = Color, IsAntialias = true };

    void DrawStep(SKCanvas canvas, SKPaint full)
    {
        var at = Placed();
        var box = at.All;
        float r = StepRadius;
        // The corners are a little round.
        using var soft = new SKPaint { Color = Color, IsAntialias = true, PathEffect = SKPathEffect.CreateCorner(r * 0.22f) };
        using var path = new SKPath();
        switch (Shape)
        {
            case StepShape.Circle: canvas.DrawCircle(A, r, full); break;
            case StepShape.Box: canvas.DrawRoundRect(box, r * 0.25f, r * 0.25f, full); break;
            case StepShape.Hexagon: Corners(6, r * 1.15f, r * 1.15f, 90, A); break;
            case StepShape.Triangle:
                path.AddPoly([new(box.MidX, box.Top), new(box.Right, box.Bottom), new(box.Left, box.Bottom)]);
                canvas.DrawPath(path, soft);
                break;
            case StepShape.Star: Corners(10, r * 1.7f, r * 0.98f, 0, new(A.X, A.Y + r * 0.12f)); break;
            case StepShape.Heart:
                HeartIn(path, box);
                canvas.DrawPath(path, full);
                break;
            case StepShape.Gear: InPlace(GearBody(box.Width, box.Height)); break;
            case StepShape.Check: InPlace(PathOf(Figure.Check, box.Height, box.Height)); break;
            case StepShape.Cross: InPlace(PathOf(Figure.Cross, box.Height, box.Height)); break;
            case StepShape.Number: break;
            case StepShape.Question or StepShape.Exclamation:
                using (var sign = SignPen) canvas.DrawText(Sign, box.Left, box.Bottom, sign);
                break;
            default: new Mark { Kind = MarkKind.Arrow, A = at.Tail, B = at.Tip, Color = Color, Size = FontSize * 0.17f }.Draw(canvas); break;
        }

        void InPlace(SKPath made)
        {
            using (made)
            {
                made.Offset(box.Left, box.Top);
                canvas.DrawPath(made, full);
            }
        }

        // Every other corner is at another distance.
        void Corners(int count, float far, float near, double first, SKPoint middle)
        {
            path.AddPoly([.. Enumerable.Range(0, count).Select(i =>
            {
                double angle = (first + i * 360.0 / count) * Math.PI / 180;
                float away = i % 2 == 0 ? far : near;
                return new SKPoint(middle.X + (float)Math.Sin(angle) * away, middle.Y - (float)Math.Cos(angle) * away);
            })]);
            canvas.DrawPath(path, soft);
        }

        using var ink = new SKPaint { Color = at.Fits > 0 ? On(Color) : Color, IsAntialias = true };
        float wide = WidthOf(0, Text.Length);
        canvas.Save();
        canvas.Translate(at.Number.X, at.Number.Y);
        // A long number still fits in the shape.
        if (at.Fits > 0) canvas.Scale(Math.Min(1, at.Fits / Math.Max(1, wide)));
        Write(canvas, 0, Text.Length, -wide / 2, 0, ink);
        canvas.Restore();
    }
}
