using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using DeviceMacro.Core;
using static DeviceMacro.App.MouseLook;

namespace DeviceMacro.App;

public enum LabelSide { Left, Right, Top }
/// <summary>Where a button is in the picture, and where its text goes.</summary>
public sealed record MouseSpot(string Id, Point At, LabelSide Side, double LineY, double LabelX);
public sealed record MouseShape(Geometry Shape, IBrush Fill, IPen? Pen);

/// <summary>The picture of one mouse, from above and from its left side. Drawn on a canvas of 1140 by 436.</summary>
/// <param name="Grooves">The left end of each groove on the wheels, and its length.</param>
/// <param name="IconArea">The part of the canvas that the view from above fills.</param>
public sealed record MouseLook(IReadOnlyList<DeviceButton> Buttons, IReadOnlyList<MouseSpot> Spots, IReadOnlyList<MouseShape> FromAbove, IReadOnlyList<MouseShape> FromSide,
    IReadOnlyList<(Point From, double Length)> Grooves, Rect IconArea)
{
    internal static readonly IBrush Shell = PictureTone.Shade("#3A4048", "#1D2025", "#F3F5F7", "#D9DEE4"), Cap = PictureTone.Shade("#4A515B", "#2A2E35", "#FFFFFF", "#E8ECF0"), Dark = PictureTone.Fill("#17191D"), Grip = PictureTone.Shade("#2A2E35", "#17191D", "#D3D9DF", "#BCC4CC"), Wheel = PictureTone.Shade("#454C56", "#23272D", "#C9D0D7", "#A9B2BC"), Small = PictureTone.Shade("#6C7581", "#474E58", "#FFFFFF", "#CBD2DA");
    internal static readonly IPen Edge = new Pen(PictureTone.Ink("#4B525C"), 1.5), Groove = new Pen(Themes.Brush(t => t.Light ? "#B0B8C1" : "#121417"), 2);

    /// <summary>Follows the theme.</summary>
    internal static IBrush Brush(string color) => PictureTone.Fill(color);
    internal static IBrush Always(string color) => new SolidColorBrush(Color.Parse(color)).ToImmutable();
    internal static Geometry G(string path) => Geometry.Parse(path);
    internal static Geometry R(double x, double y, double w, double h, double r) => new RectangleGeometry(new Rect(x, y, w, h), r, r);
    internal static Geometry Ellipse(double x, double y, double rx, double ry) => new EllipseGeometry(new Rect(x - rx, y - ry, 2 * rx, 2 * ry));

    public DeviceButton Find(string id) => Buttons.First(b => b.Id == id);

    /// <summary>An outline replaces all fine lines, for a picture so small that they would vanish.</summary>
    public void DrawFromAbove(DrawingContext dc, IPen? outline = null)
    {
        foreach (var (shape, fill, pen) in FromAbove) dc.DrawGeometry(fill, outline ?? pen, shape);
        if (outline != null) return;
        foreach (var (from, length) in Grooves) dc.DrawLine(Groove, from, new(from.X + length, from.Y));
    }
}

/// <summary>How the mice of the G502 family look.</summary>
public static class G502XLook
{
    static MouseLook? _noWheel;
    /// <summary>The picture of any gaming mouse this app knows.</summary>
    public static MouseLook Of(G502Model model) => model.Name switch
    {
        "G900" or "G903" or "G903 HERO" => SymmetricLook.G900,
        "G PRO Wireless" => SymmetricLook.GPro,
        "G305" or "G203" or "G703" or "G703 HERO" or "G403" or "G403 Wireless" or "G402" => PlainLook.Of(model),
        _ => model.Wheel ? Look : _noWheel ??= Look with { Spots = [.. Spots.Where(s => s.Id is not (G502X.WheelUp or G502X.WheelDown))] }
    };

    // The view from above starts at x 0 and the one from the side at x 690.
    static readonly MouseSpot[] Spots =
    [
        new(G502X.Left, new(316, 118), LabelSide.Left, 56, 40),
        new("DpiUp", new(288, 130), LabelSide.Left, 112, 40),
        new("TiltLeft", new(351, 146), LabelSide.Left, 168, 40),
        new("DpiDown", new(279, 190), LabelSide.Left, 224, 40),
        new(G502X.WheelDown, new(368, 172), LabelSide.Left, 280, 40),
        new(G502X.WheelUp, new(368, 120), LabelSide.Top, 36, 278),
        new("Middle", new(368, 146), LabelSide.Right, 56, 480),
        new("Right", new(420, 118), LabelSide.Right, 112, 480),
        new("TiltRight", new(385, 146), LabelSide.Right, 168, 480),
        new("Profile", new(368, 232), LabelSide.Right, 240, 480),
        new("DpiShift", new(966, 160), LabelSide.Left, 150, 716),
        new("Forward", new(1006, 214), LabelSide.Left, 206, 716),
        new("Back", new(1019, 270), LabelSide.Left, 262, 716)
    ];

    static readonly MouseShape[] FromAbove =
    [
        // Thumb rest, shell, palm, the two main buttons, the middle strip, then the small buttons.
        new(G("M 264,212 C 246,226 240,262 240,292 C 239,312 246,326 268,328 L 300,340 L 290,212 Z"), Grip, Edge),
        new(G("M 300,74 C 318,60 350,52 385,50 C 408,52 426,64 436,84 C 450,126 460,176 461,212 C 462,250 468,288 464,330 C 460,362 450,384 438,392 C 430,416 402,428 366,428 C 330,426 312,414 302,392 C 292,360 284,340 274,322 C 268,300 264,240 266,206 C 270,150 280,104 300,74 Z"), Shell, Edge),
        new(G("M 284,256 C 330,238 410,230 452,204 C 456,250 456,290 440,330 L 428,346 C 390,352 330,344 300,322 Z"), Cap, null),
        new(G("M 304,78 C 316,66 330,60 346,57 L 346,242 L 284,258 C 288,220 296,140 304,78 Z"), Cap, Groove),
        new(G("M 392,52 C 410,56 424,68 432,88 C 444,126 452,166 453,202 L 392,226 Z"), Cap, Groove),
        new(G("M 346,57 L 392,52 L 392,246 C 380,258 358,262 350,258 L 346,242 Z"), Dark, Edge),
        new(R(356, 108, 25, 76, 9), Wheel, Edge),
        new(R(359, 194, 19, 24, 8), Cap, Edge),
        new(R(359, 220, 19, 25, 8), Cap, Edge),
        new(G("M 294,94 C 286,108 280,124 278,140 L 294,142 L 302,96 Z"), Brush("#4A515B"), Groove),
        new(G("M 277,146 C 270,166 266,190 266,206 C 270,216 274,226 280,232 L 292,150 Z"), Small, Groove)
    ];

    static readonly MouseShape[] FromSide =
    [
        // Body with the grip, top shell, wheel, then the three thumb buttons.
        new(Ellipse(1055, 118, 13, 24), Wheel, Edge),
        new(G("M 992,16 C 1010,22 1030,60 1048,100 C 1066,150 1078,200 1076,240 C 1074,270 1070,296 1060,314 C 1052,350 1020,394 980,402 C 958,392 950,352 938,330 C 924,306 922,290 924,262 C 924,200 928,150 938,120 C 950,84 976,48 992,16 Z"), Shell, Edge),
        new(G("M 938,134 C 926,170 922,260 924,290 C 930,320 950,340 962,356 C 1000,344 1040,322 1060,312 C 1030,290 1010,230 990,140 Z"), Grip, Edge),
        new(G("M 992,18 C 1006,60 1032,110 1042,160 C 1052,214 1054,260 1052,296 C 1070,290 1076,262 1074,232 C 1070,180 1050,110 1034,76 C 1020,46 1006,22 992,18 Z"), Cap, Groove),
        new(G("M 948,146 C 956,136 972,132 986,136 L 990,172 C 978,180 962,182 950,180 Z"), Small, Groove),
        new(G("M 994,184 L 1008,180 C 1016,200 1020,220 1022,238 L 1008,242 C 1000,224 996,204 994,184 Z"), Small, Groove),
        new(G("M 1008,248 L 1022,244 C 1028,262 1032,280 1036,298 L 1024,300 C 1016,284 1010,266 1008,248 Z"), Small, Groove)
    ];

    public static readonly MouseLook Look = new([.. G502X.Controls.Select(c => new DeviceButton(c.Id, c.Name, c.Default))], Spots, FromAbove, FromSide,
        [.. Enumerable.Range(0, 12).Select(i => (new Point(358, 114 + i * 6), 21.0))], new Rect(234, 45, 236, 388));
}

/// <summary>Draws a mouse from above and from its left side, side by side, with a line to every button.</summary>
public sealed class MouseView : Control, IButtonPicture, ILivePicture
{
    MouseLook look;

    public MouseView(MouseLook look)
    {
        (this.look, Selected, ClipToBounds) = (look, look.Buttons[0].Id, true);
        PictureTone.Redraw(this);
    }

    const double CanvasWidth = 1140, CanvasHeight = 436, LabelWidth = 180, Radius = 7, BadgeRadius = 11;

    static readonly IBrush Shadow = new SolidColorBrush(Colors.Black, 0.07).ToImmutable(), BadgeBack = Themes.Brush(t => t.Light ? "#FFFFFF" : "#16181B"), Accent = PictureTone.Chosen, Dot = Themes.Brush(t => t.Light ? "#4A515B" : "#E8EBEE");
    static readonly IPen Line = new Pen(Themes.Brush(t => t.Light ? "#98A1AB" : "#6B737D"), 1), ChosenLine = new Pen(Accent, 2);
    static readonly Typeface Face = new("Inter"), Bold = new("Inter", FontStyle.Normal, FontWeight.SemiBold);

    string? _over;
    bool _all;
    public string Selected { get; private set; }
    /// <summary>The chosen button, or all of them. The buttons of another picture are left out.</summary>
    public IReadOnlyList<string> Group => [.. look.Spots.Select(s => s.Id).Where(id => _all || id == Selected)];
    public event Action? SelectionChanged;
    public event Action<Point>? MenuAsked;
    /// <summary>A button was clicked, also when it was chosen already. Carries the point below its text.</summary>
    public event Action<string, Point>? Clicked;
    /// <summary>What a button does now.</summary>
    public Func<string, string>? Describe { get; set; }

    public event Action<string?, Rect>? Hovered;
    public ButtonLife? Life
    {
        get;
        set
        {
            field = value;
            if (value != null) value.Changed += InvalidateVisual;
        }
    }

    /// <summary>The model in the picture.</summary>
    public MouseLook Look => look;

    /// <summary>Shows another model.</summary>
    public void Show(MouseLook other)
    {
        if (other == look) return;
        (look, _all) = (other, false);
        if (look.Spots.All(s => s.Id != Selected)) Select(look.Spots[0].Id);
        InvalidateVisual();
    }

    public void Select(string id)
    {
        if (id == Selected && !_all) return;
        (Selected, _all) = (id, false);
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    public void SelectAll()
    {
        _all = true;
        InvalidateVisual();
    }

    /// <summary>As big as fits, so that what is under the picture comes right after it. In a high window the mouse grows between its texts.</summary>
    protected override Size MeasureOverride(Size space)
    {
        if (double.IsInfinity(space.Width) || double.IsInfinity(space.Height)) return default;
        double scale = Math.Min(space.Width / CanvasWidth, space.Height / CanvasHeight);
        return scale <= 0 ? default : new(CanvasWidth * scale, CanvasHeight * scale * GrowthOf(space.Height / scale));
    }

    double Scale => Math.Min(Bounds.Width / CanvasWidth, Bounds.Height / CanvasHeight);
    double Growth => Scale > 0 ? GrowthOf(Bounds.Height / Scale) : 1;
    Point Shift => new((Bounds.Width - Scale * CanvasWidth) / 2, (Bounds.Height - Scale * CanvasHeight * Growth) / 2);

    /// <summary>The view from above or the one from the side, and the room that it has between the texts beside it.</summary>
    readonly record struct Body(Rect Area, double Left, double Right, double Most)
    {
        /// <summary>Makes the body bigger and keeps it inside its room.</summary>
        public Matrix At(double growth)
        {
            double half = Area.Width * growth / 2, middle = growth <= 1 ? Area.Center.X : Math.Clamp(Area.Center.X, Left + half, Right - half);
            return Matrix.CreateTranslation(-Area.Center.X, 0) * Matrix.CreateScale(growth, growth) * Matrix.CreateTranslation(middle, 0);
        }
    }

    const double MostGrowth = 1.45, Narrower = 30, Air = 12;
    (MouseLook Look, Body Above, Body Side)? _bodies;

    (Body Above, Body Side) Bodies
    {
        get
        {
            if (_bodies is var (known, above, side) && known == look) return (above, side);
            static Rect Around(IReadOnlyList<MouseShape> shapes) => shapes.Count == 0 ? default : shapes.Select(s => s.Shape.Bounds).Aggregate((a, b) => a.Union(b));
            Rect first = Around(look.FromAbove), second = Around(look.FromSide);
            Body Make(Rect area, double left, double right, bool isSide)
            {
                var mine = look.Spots.Where(s => OnSide(s, second) == isSide).ToList();
                foreach (var s in mine)
                    if (s.Side == LabelSide.Left) left = Math.Max(left, s.LabelX + LabelWidth - Narrower + Air);
                    else if (s.Side == LabelSide.Right) right = Math.Min(right, s.LabelX + Narrower - Air);
                // The body already touches its texts in some pictures, and then it stays as it is.
                bool fits = area.Left >= left && area.Right <= right && area.Width > 0;
                return new(area, left, right, fits ? Math.Clamp((right - left) / area.Width, 1, MostGrowth) : 1);
            }
            double between = second.Width == 0 ? CanvasWidth - Air : look.Spots.Where(s => OnSide(s, second)).Select(s => s.LabelX).Append(second.Left).Min() - Air;
            _bodies = (look, above = Make(first, Air, between, false), side = second.Width == 0 ? new(default, 0, 0, MostGrowth) : Make(second, between + Air, CanvasWidth - Air, true));
            return (above, side);
        }
    }

    static bool OnSide(MouseSpot s, Rect side) => side.Width > 0 && side.Inflate(20).Contains(s.At);

    /// <param name="height">How high the picture can be, on the canvas.</param>
    double GrowthOf(double height)
    {
        double most = Math.Min(Bodies.Above.Most, Bodies.Side.Most), growth = Math.Min(height / CanvasHeight, most);
        return growth < 1.02 ? 1 : growth;
    }

    /// <summary>A button with its text, in the places where the size of the picture puts them.</summary>
    readonly record struct Place(Point At, double LineY, double LabelX, double Width);

    Place PlaceOf(MouseSpot s)
    {
        double growth = Growth;
        if (growth <= 1) return new(s.At, s.LineY, s.LabelX, LabelWidth);
        var body = (OnSide(s, Bodies.Side.Area) ? Bodies.Side : Bodies.Above).At(growth);
        return s.Side switch
        {
            LabelSide.Left => new(s.At * body, s.LineY * growth, s.LabelX, LabelWidth - Narrower),
            LabelSide.Right => new(s.At * body, s.LineY * growth, s.LabelX + Narrower, LabelWidth - Narrower),
            _ => new(s.At * body, s.LineY * growth, (new Point(s.LabelX + LabelWidth / 2, 0) * body).X - LabelWidth / 2, LabelWidth)
        };
    }

    /// <summary>Where a button is in this control.</summary>
    public Point PointOf(string id) => PlaceOf(look.Spots.First(s => s.Id == id)).At * Scale + Shift;

    /// <summary>The color of the device's lights now, when they show in the picture.</summary>
    public Func<Color?>? Light { get; set; }

    /// <summary>The text of a button, in this control.</summary>
    Rect AreaOf(string id) => LabelArea(look.Spots.First(s => s.Id == id)) is var r ? new(r.TopLeft * Scale + Shift, r.Size * Scale) : default;

    Rect LabelArea(MouseSpot s) => PlaceOf(s) is var p ? new(p.LabelX, p.LineY - 24, p.Width, 42) : default;

    string? Hit(Point p)
    {
        if (Scale <= 0) return null;
        var at = (p - Shift) / Scale;
        var near = look.Spots.MinBy(s => Point.Distance(PlaceOf(s).At, at))!;
        return Point.Distance(PlaceOf(near).At, at) < 13 ? near.Id : look.Spots.FirstOrDefault(s => LabelArea(s).Contains(at))?.Id;
    }

    public override void Render(DrawingContext dc)
    {
        KeyboardView.DrawBase(dc, new Rect(Bounds.Size));
        using var scaled = dc.PushTransform(Matrix.CreateScale(Scale, Scale) * Matrix.CreateTranslation(Shift.X, Shift.Y));
        var (above, side) = Bodies;
        DrawBody(above, look.FromAbove, () => look.DrawFromAbove(dc));
        DrawBody(side, look.FromSide, () => { foreach (var (shape, fill, pen) in look.FromSide) dc.DrawGeometry(fill, pen, shape); });
        void DrawBody(Body body, IReadOnlyList<MouseShape> shapes, Action draw)
        {
            if (shapes.Count == 0) return;
            using var _ = dc.PushTransform(body.At(Growth));
            if (Light?.Invoke() is { } light)
            {
                var around = body.Area.Inflate(new Thickness(body.Area.Width * 0.3, body.Area.Height * 0.16));
                Color Part(byte alpha) => Color.FromArgb((byte)(alpha * light.A / 255), light.R, light.G, light.B);
                dc.DrawEllipse(new RadialGradientBrush { GradientStops = { new(Part(0x70), 0.5), new(Part(0), 1) } }.ToImmutable(), null, around.Center, around.Width / 2, around.Height / 2);
            }
            // Many faint copies, lower and lower, make a soft shadow.
            for (int i = 1; i <= 6; i++)
                using (dc.PushTransform(Matrix.CreateTranslation(0, i * 2)))
                    foreach (var (shape, _, _) in shapes) dc.DrawGeometry(Shadow, null, shape);
            draw();
        }
        // The chosen button last, so that its line is on top.
        foreach (var s in look.Spots.OrderBy(s => s.Id == Selected)) Draw(dc, s);
    }

    void Draw(DrawingContext dc, MouseSpot spot)
    {
        var (s, side, id) = (PlaceOf(spot), spot.Side, spot.Id);
        bool chosen = _all || id == Selected;
        var pen = chosen ? ChosenLine : Line;
        double right = s.LabelX + s.Width;
        if (side == LabelSide.Top)
        {
            dc.DrawLine(pen, new(s.LabelX, s.LineY), new(right, s.LineY));
            dc.DrawLine(pen, new(Math.Clamp(s.At.X, s.LabelX, right), s.LineY), s.At);
        }
        else
        {
            double inner = side == LabelSide.Left ? right : s.LabelX, outer = side == LabelSide.Left ? s.LabelX : right;
            dc.DrawLine(pen, new(outer, s.LineY), new(inner, s.LineY));
            dc.DrawLine(pen, new(inner, s.LineY), s.At);
        }
        var kind = Life?.LookOf(id);
        if (Life?.Runs(id) == true) SortLook.Glow(dc, new Rect(s.At.X - BadgeRadius, s.At.Y - BadgeRadius, 2 * BadgeRadius, 2 * BadgeRadius), BadgeRadius, ButtonLife.Green, 1);
        if (kind == null) dc.DrawEllipse(chosen ? Accent : Dot, id == _over ? ChosenLine : null, s.At, Radius, Radius);
        else
        {
            dc.DrawEllipse(BadgeBack, chosen || id == _over ? ChosenLine : kind.DarkEdge, s.At, BadgeRadius, BadgeRadius);
            kind.DrawShape(dc, s.At, 13, true);
        }
        if (Life?.Flash(id) is > 0 and var flash)
        {
            double round = BadgeRadius + (1 - flash) * 16;
            dc.DrawEllipse(new SolidColorBrush(Colors.White, flash * 0.5), new Pen(new SolidColorBrush(Colors.White, flash), 2), s.At, round, round);
        }

        var control = look.Find(id);
        FormattedText Text(string text, Typeface face, double size, IBrush brush) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush)
        {
            MaxTextWidth = s.Width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
            TextAlignment = side switch { LabelSide.Left => TextAlignment.Left, LabelSide.Right => TextAlignment.Right, _ => TextAlignment.Center }
        };
        string does = Describe?.Invoke(id) ?? control.Default;
        dc.DrawText(Text(does, Bold, 14, chosen ? Accent : kind?.PictureInk ?? PictureTone.White), new(s.LabelX, s.LineY - 21));
        // Only when the name tells something more. The line of a label on top goes down from it, so the name is above.
        if (does != control.Name) dc.DrawText(Text(control.Name, Face, 11, PictureTone.Ink("#9AA3AD")), new(s.LabelX, s.LineY + (side == LabelSide.Top ? -35 : 3)));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (Hit(e.GetPosition(this)) is not { } id) return;
        // Among all of them, the right mouse button keeps them.
        if (!_all || e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) Select(id);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (Hit(e.GetPosition(this)) is not { } id || !_all && id != Selected) return;
        if (e.InitialPressMouseButton == Avalonia.Input.MouseButton.Right)
        {
            MenuAsked?.Invoke(e.GetPosition(this));
            return;
        }
        if (id != Selected) return;
        var s = PlaceOf(look.Spots.First(x => x.Id == id));
        Clicked?.Invoke(id, new Point(s.LabelX, s.LineY + 4) * Scale + Shift);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var over = Hit(e.GetPosition(this));
        if (over == _over) return;
        _over = over;
        Hovered?.Invoke(over, over == null ? default : AreaOf(over));
        Cursor = over == null ? Cursor.Default : new Cursor(StandardCursorType.Hand);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_over == null) return;
        _over = null;
        Hovered?.Invoke(null, default);
        InvalidateVisual();
    }
}
