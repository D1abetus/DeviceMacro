using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Draws a G502 X from above and from its left side, side by side, with a line to every button.</summary>
public sealed class MouseView : Control
{
    enum Side { Left, Right, Top }
    sealed record Spot(string Id, Point At, Side Side, double LineY, double LabelX);

    const double CanvasWidth = 1140, CanvasHeight = 436, LabelWidth = 180, Radius = 7;

    // The view from above starts at x 0 and the one from the side at x 690.
    static readonly Spot[] Spots =
    [
        new(G502X.Left, new(316, 118), Side.Left, 56, 40),
        new("DpiUp", new(288, 130), Side.Left, 112, 40),
        new("TiltLeft", new(351, 146), Side.Left, 168, 40),
        new("DpiDown", new(279, 190), Side.Left, 224, 40),
        new(G502X.WheelDown, new(368, 172), Side.Left, 280, 40),
        new(G502X.WheelUp, new(368, 120), Side.Top, 36, 278),
        new("Middle", new(368, 146), Side.Right, 56, 480),
        new("Right", new(420, 118), Side.Right, 112, 480),
        new("TiltRight", new(385, 146), Side.Right, 168, 480),
        new("Profile", new(368, 232), Side.Right, 240, 480),
        new("DpiShift", new(966, 160), Side.Left, 150, 716),
        new("Forward", new(1006, 214), Side.Left, 206, 716),
        new("Back", new(1019, 270), Side.Left, 262, 716)
    ];

    static readonly IBrush Back = Brush("#0E1012"), Shell = Brush("#2A2E34"), Cap = Brush("#383D45"), Dark = Brush("#17191D"), Grip = Brush("#1F2227");
    static readonly IBrush Accent = Brush("#3D9BE9"), Dot = Brush("#E8EBEE");
    static readonly IPen Edge = new Pen(Brush("#4B525C"), 1.5), Line = new Pen(Brush("#6B737D"), 1), ChosenLine = new Pen(Accent, 2), Groove = new Pen(Brush("#121417"), 2);
    static readonly Typeface Face = new("Inter"), Bold = new("Inter", FontStyle.Normal, FontWeight.SemiBold);

    static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color)).ToImmutable();

    static readonly (Geometry Shape, IBrush Fill, IPen? Pen)[] FromAbove =
    [
        // Thumb rest, shell, palm, the two main buttons, the middle strip, then the small buttons.
        (G("M 264,212 C 246,226 240,262 240,292 C 239,312 246,326 268,328 L 300,340 L 290,212 Z"), Grip, Edge),
        (G("M 300,74 C 318,60 350,52 385,50 C 408,52 426,64 436,84 C 450,126 460,176 461,212 C 462,250 468,288 464,330 C 460,362 450,384 438,392 C 430,416 402,428 366,428 C 330,426 312,414 302,392 C 292,360 284,340 274,322 C 268,300 264,240 266,206 C 270,150 280,104 300,74 Z"), Shell, Edge),
        (G("M 284,256 C 330,238 410,230 452,204 C 456,250 456,290 440,330 L 428,346 C 390,352 330,344 300,322 Z"), Cap, null),
        (G("M 304,78 C 316,66 330,60 346,57 L 346,242 L 284,258 C 288,220 296,140 304,78 Z"), Cap, Groove),
        (G("M 392,52 C 410,56 424,68 432,88 C 444,126 452,166 453,202 L 392,226 Z"), Cap, Groove),
        (G("M 346,57 L 392,52 L 392,246 C 380,258 358,262 350,258 L 346,242 Z"), Dark, Edge),
        (R(356, 108, 25, 76, 9), Brush("#30353C"), Edge),
        (R(359, 194, 19, 24, 8), Cap, Edge),
        (R(359, 220, 19, 25, 8), Cap, Edge),
        (G("M 294,94 C 286,108 280,124 278,140 L 294,142 L 302,96 Z"), Brush("#4A515B"), Groove),
        (G("M 277,146 C 270,166 266,190 266,206 C 270,216 274,226 280,232 L 292,150 Z"), Brush("#5A626D"), Groove)
    ];

    static readonly (Geometry Shape, IBrush Fill, IPen? Pen)[] FromSide =
    [
        // Body with the grip, top shell, wheel, then the three thumb buttons.
        (Ellipse(1055, 118, 13, 24), Brush("#30353C"), Edge),
        (G("M 992,16 C 1010,22 1030,60 1048,100 C 1066,150 1078,200 1076,240 C 1074,270 1070,296 1060,314 C 1052,350 1020,394 980,402 C 958,392 950,352 938,330 C 924,306 922,290 924,262 C 924,200 928,150 938,120 C 950,84 976,48 992,16 Z"), Shell, Edge),
        (G("M 938,134 C 926,170 922,260 924,290 C 930,320 950,340 962,356 C 1000,344 1040,322 1060,312 C 1030,290 1010,230 990,140 Z"), Grip, Edge),
        (G("M 992,18 C 1006,60 1032,110 1042,160 C 1052,214 1054,260 1052,296 C 1070,290 1076,262 1074,232 C 1070,180 1050,110 1034,76 C 1020,46 1006,22 992,18 Z"), Cap, Groove),
        (G("M 948,146 C 956,136 972,132 986,136 L 990,172 C 978,180 962,182 950,180 Z"), Brush("#5A626D"), Groove),
        (G("M 994,184 L 1008,180 C 1016,200 1020,220 1022,238 L 1008,242 C 1000,224 996,204 994,184 Z"), Brush("#5A626D"), Groove),
        (G("M 1008,248 L 1022,244 C 1028,262 1032,280 1036,298 L 1024,300 C 1016,284 1010,266 1008,248 Z"), Brush("#5A626D"), Groove)
    ];

    static Geometry G(string path) => Geometry.Parse(path);
    static Geometry R(double x, double y, double w, double h, double r) => new RectangleGeometry(new Rect(x, y, w, h), r, r);
    static Geometry Ellipse(double x, double y, double rx, double ry) => new EllipseGeometry(new Rect(x - rx, y - ry, 2 * rx, 2 * ry));

    string? _over;
    public string Selected { get; private set; } = G502X.Left;
    public event Action? SelectionChanged;
    /// <summary>A button was clicked, also when it was chosen already. Carries the point below its text.</summary>
    public event Action<string, Point>? Clicked;
    /// <summary>What a button does now.</summary>
    public Func<string, string>? Describe { get; set; }

    public void Select(string id)
    {
        if (id == Selected) return;
        Selected = id;
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    double Scale => Math.Min(Bounds.Width / CanvasWidth, Bounds.Height / CanvasHeight);
    Point Shift => new((Bounds.Width - Scale * CanvasWidth) / 2, (Bounds.Height - Scale * CanvasHeight) / 2);

    /// <summary>Where a button is in this control.</summary>
    public Point PointOf(string id) => Spots.First(s => s.Id == id).At * Scale + Shift;

    static Rect LabelArea(Spot s) => new(s.LabelX, s.LineY - 24, LabelWidth, 42);

    string? Hit(Point p)
    {
        if (Scale <= 0) return null;
        var at = (p - Shift) / Scale;
        var near = Spots.MinBy(s => Point.Distance(s.At, at))!;
        return Point.Distance(near.At, at) < 13 ? near.Id : Spots.FirstOrDefault(s => LabelArea(s).Contains(at))?.Id;
    }

    /// <summary>An outline replaces all fine lines, for a picture so small that they would vanish.</summary>
    public static void DrawFromAbove(DrawingContext dc, IPen? outline = null)
    {
        foreach (var (shape, fill, pen) in FromAbove) dc.DrawGeometry(fill, outline ?? pen, shape);
        if (outline != null) return;
        for (double y = 114; y < 182; y += 6) dc.DrawLine(Groove, new(358, y), new(379, y));
    }

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Back, null, new Rect(Bounds.Size), 10, 10);
        using var _ = dc.PushTransform(Matrix.CreateScale(Scale, Scale) * Matrix.CreateTranslation(Shift.X, Shift.Y));
        DrawFromAbove(dc);
        foreach (var (shape, fill, pen) in FromSide) dc.DrawGeometry(fill, pen, shape);
        // The chosen button last, so that its line is on top.
        foreach (var s in Spots.OrderBy(s => s.Id == Selected)) Draw(dc, s);
    }

    void Draw(DrawingContext dc, Spot s)
    {
        bool chosen = s.Id == Selected;
        var pen = chosen ? ChosenLine : Line;
        double right = s.LabelX + LabelWidth;
        if (s.Side == Side.Top)
        {
            dc.DrawLine(pen, new(s.LabelX, s.LineY), new(right, s.LineY));
            dc.DrawLine(pen, new(s.At.X, s.LineY), s.At);
        }
        else
        {
            double inner = s.Side == Side.Left ? right : s.LabelX, outer = s.Side == Side.Left ? s.LabelX : right;
            dc.DrawLine(pen, new(outer, s.LineY), new(inner, s.LineY));
            dc.DrawLine(pen, new(inner, s.LineY), s.At);
        }
        dc.DrawEllipse(chosen ? Accent : Dot, s.Id == _over ? ChosenLine : null, s.At, Radius, Radius);

        var control = G502X.Find(s.Id);
        FormattedText Text(string text, Typeface face, double size, IBrush brush) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush)
        {
            MaxTextWidth = LabelWidth, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
            TextAlignment = s.Side switch { Side.Left => TextAlignment.Left, Side.Right => TextAlignment.Right, _ => TextAlignment.Center }
        };
        dc.DrawText(Text(Describe?.Invoke(s.Id) ?? control.Default, Bold, 14, chosen ? Accent : Brushes.White), new(s.LabelX, s.LineY - 21));
        if (s.Side != Side.Top) dc.DrawText(Text(control.Name, Face, 11, Ui.Muted), new(s.LabelX, s.LineY + 3));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (Hit(e.GetPosition(this)) is { } id) Select(id);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (Hit(e.GetPosition(this)) is not { } id || id != Selected) return;
        var s = Spots.First(x => x.Id == id);
        Clicked?.Invoke(id, new Point(s.LabelX, s.LineY + 4) * Scale + Shift);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var over = Hit(e.GetPosition(this));
        if (over == _over) return;
        _over = over;
        Cursor = over == null ? Cursor.Default : new Cursor(StandardCursorType.Hand);
        InvalidateVisual();
    }
}
