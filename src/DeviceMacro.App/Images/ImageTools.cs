using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace DeviceMacro.App.Images;

/// <summary>The pictures and names of the tools.</summary>
static class ImageTools
{
    public sealed record About(ImageTool Tool, string Name, string Shape, string Tip, Key Key = Key.None);

    /// <summary>In two columns, row by row. The person chose the order.</summary>
    public static readonly About[] All =
    [
        new(ImageTool.SelectBox, "Select a box", "M2,5 V2 H5 M8,2 H12 M15,2 H18 V5 M18,8 V12 M18,15 V18 H15 M12,18 H8 M5,18 H2 V15 M2,12 V8", "Drag over a part to select it. Shift adds to the selection and Alt takes away from it.", Key.M),
        new(ImageTool.Move, "Move selected pixels", "M10,1.5 V18.5 M1.5,10 H18.5 M7.5,4 L10,1.5 L12.5,4 M7.5,16 L10,18.5 L12.5,16 M4,7.5 L1.5,10 L4,12.5 M16,7.5 L18.5,10 L16,12.5", "Moves the picture: the selected part, the whole layer, or the mark that you click. Drag the small squares to change the size.", Key.V),
        new(ImageTool.SelectEllipse, "Select an ellipse", "M7.5,2.4 A8,8 0 0 1 12.5,2.4 M15.9,4.6 A8,8 0 0 1 18,8.5 M17.9,12 A8,8 0 0 1 15.5,15.8 M12.3,17.7 A8,8 0 0 1 7.7,17.7 M4.4,15.7 A8,8 0 0 1 2.1,12 M2,8.5 A8,8 0 0 1 4.1,4.6", "Drag over a part to select it. Shift adds to the selection and Alt takes away from it."),
        new(ImageTool.MoveSelection, "Move selection", "M2,4.5 V2 H4.5 M7,2 H9 M11.5,2 H14 V4.5 M2,7 V9 M2,11.5 V14 H4.5 M12,8 V18 M7,13 H17 M10.5,9.5 L12,8 L13.5,9.5 M10.5,16.5 L12,18 L13.5,16.5 M8.5,11.5 L7,13 L8.5,14.5 M15.5,11.5 L17,13 L15.5,14.5", "Moves only the selected area, and the picture stays as it is. The small squares change its size.", Key.D),
        new(ImageTool.Lasso, "Lasso", "M6,13.5 C2,12 1,8 4,5 C7,2 14,1.8 17,5 C20,9 15,13.5 9,13.2 M6,13.5 A2,2 0 1 0 8,11.8 A2,2 0 0 0 6,13.5 C6.5,15.5 6,17 4,18.5", "Draw around a part to select it.", Key.L),
        new(ImageTool.Pan, "Pan", "M5,10 V5.5 A1.3,1.3 0 0 1 7.6,5.5 V9 M7.6,8 V3 A1.3,1.3 0 0 1 10.2,3 V9 M10.2,8 V3.8 A1.3,1.3 0 0 1 12.8,3.8 V9 M12.8,8 V5.5 A1.3,1.3 0 0 1 15.4,5.5 V12 A6,6 0 0 1 9.5,18 C6.5,18 5,16 2.5,11.8 A1.4,1.4 0 0 1 5,10.4", "Moves the view, and nothing in the image. The space bar or the middle mouse button does the same with any tool.", Key.H),
        new(ImageTool.Wand, "Magic wand", "M2,18 L11,9 M13,1.5 V4.5 M13,10 V13 M7.5,7 H10 M16,7 H18.5 M9.5,3.5 L10.8,4.8 M16.5,3.5 L15.2,4.8 M16.5,10.5 L15.2,9.2", "Click to select what has nearly the same color. Then drag the small square to another place, or change the tolerance.", Key.W),
        new(ImageTool.Text, "Text", "M3,5 V3 H17 V5 M10,3 V17 M7.5,17 H12.5", "Click the image and write straight on it. Click an older text to change it.", Key.T),
        new(ImageTool.Eraser, "Eraser", "M7,17.5 L2,12.5 L11.5,3 L17.5,9 L9,17.5 Z M6.5,8 L12.5,14 M7,17.5 H18", "Makes the layer see-through. [ and ] change the size.", Key.E),
        new(ImageTool.Brush, "Brush", "M18,2 L9,11 M18,2 C15,2 9,7.5 7.5,10 L10,12.5 C12.5,11 18,5 18,2 Z M6.8,11.5 C4,11.5 4,14.5 1.8,16.5 C5,18.5 9,17.5 9,13.7 Z", "Paints with the color. [ and ] change the size.", Key.B),
        new(ImageTool.Picker, "Pick a color", "M2,18 L3,14.5 L10.5,7 L13,9.5 L5.5,17 Z M9,5.5 L14.5,11 M12,5.5 L14.5,3 A1.8,1.8 0 0 1 17,5.5 L14.5,8", "Click the image to take its color into use.", Key.I),
        new(ImageTool.Fill, "Fill", "M8,3 L15.5,10.5 L8.5,17.5 L1.5,10.5 L9.5,2.5 M2,10.5 H15 M17.5,13 C19,15.5 19,17.5 17.5,17.5 C16,17.5 16,15.5 17.5,13 Z", "Fills what has nearly the same color, inside the selection.", Key.G),
        new(ImageTool.Line, "Line", "M3,17 L17,3", "Drag a line. Shift keeps it straight.", Key.K),
        new(ImageTool.Arrow, "Arrow", "M3,17 L16,4 M8,3.5 H16.5 V12", "Drag from the end to the tip. Shift keeps it straight.", Key.A),
        new(ImageTool.Ellipse, "Ellipse", "M18,10 A8,6.5 0 1 1 2,10 A8,6.5 0 1 1 18,10 Z", "Drag an ellipse. Shift makes it a circle.", Key.O),
        new(ImageTool.Rectangle, "Box", "M2,4 H18 V16 H2 Z", "Drag a box. Shift makes it a square.", Key.R),
        new(ImageTool.Figure, "Shapes", "M2,2 H11 V11 H2 Z M14,12 A4.5,4.5 0 1 1 5,12 A4.5,4.5 0 1 1 14,12 Z M15,4 L19,14 H11 Z", "Drag a star, an arrow, a heart or another shape. Shift makes it as wide as it is high.", Key.U),
        new(ImageTool.Crop, "Crop", "M5,1 V15 H19 M1,5 H15 V19", "Drag over what you want to keep, and press Enter.", Key.C),
        new(ImageTool.Step, "Numbered step", "M18,10 A8,8 0 1 1 2,10 A8,8 0 1 1 18,10 Z M8,7.5 L10.5,6 V14 M8.5,14 H12.5", "Each click adds the next number.", Key.N),
        new(ImageTool.Bubble, "Speech bubble", "M2,3 H18 V13 H9 L5,17.5 V13 H2 Z", "Drag from what it points at to the place of the text."),
        new(ImageTool.Highlight, "Highlighter", "M3,18 H17 M6,13 L13,3 L17,6 L10,15.5 H6.5 Z", "Drag over a text to mark it.", Key.Q),
        new(ImageTool.Hide, "Blur and pixelate", "M2,2 H18 V18 H2 Z M2,7.3 H18 M2,12.6 H18 M7.3,2 V18 M12.6,2 V18", "Draw over names, faces and other private things to hide them, or use it on the whole layer. It goes into the image for good.", Key.P),
        new(ImageTool.Clone, "Clone stamp", "M8,11 C8,8 6,7 6,5 A4,4 0 0 1 14,5 C14,7 12,8 12,11 M4,11 H16 L17,15 H3 Z M3,18 H17", "Copies one place over another. Hold Ctrl and click where to copy from, and then paint.", Key.S),
        new(ImageTool.Heal, "Repair brush", "M5,11 L11,5 A3.5,3.5 0 0 1 16,10 L10,16 A3.5,3.5 0 0 1 4,11.5 M8,8 L13,13 M10,8.5 L10.1,8.6 M11.5,10 L11.6,10.1 M8.5,10 L8.6,10.1 M10,11.5 L10.1,11.6", "Paint over a spot, a scratch or a small thing, and it is replaced with what is around it.", Key.J),
        new(ImageTool.Gradient, "Gradient", "M2,4 H18 V16 H2 Z M6,4 V16 M9,4 V16 M11.5,4 V16 M13.5,4 V16 M15,4 V16 M16.3,4 V16", "Drag from where the first color is to where the second one is. It fills the selection, or the whole layer. Shift keeps it straight.", Key.F)
    ];

    public static About Of(ImageTool tool) => All.First(a => a.Tool == tool);

    /// <summary>The same button with a colored part under its lines.</summary>
    static Button Filled(Button b, string fill)
    {
        var line = (Avalonia.Controls.Shapes.Path)b.Content!;
        b.Content = null;
        // On the same scale as the lines.
        b.Content = new Panel { Width = 17, Height = 17, Children = { new Canvas { Width = 20, Height = 20, RenderTransform = new ScaleTransform(0.85, 0.85), RenderTransformOrigin = RelativePoint.TopLeft, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, Children = { new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(fill), Fill = Ui.Accent }, new Avalonia.Controls.Shapes.Path { Data = line.Data, Stroke = Ui.Outline, StrokeThickness = 1.5 } } } } };
        return b;
    }

    /// <summary>The button of a tool. The one for shapes has colors, because it opens many kinds of them.</summary>
    public static Button ToolButton(About t, Action click)
    {
        var b = ClipTools.Tool(t.Name, t.Shape, t.Tip, click);
        if (t.Tool != ImageTool.Figure) return b;
        static Avalonia.Controls.Shapes.Path Part(string shape, string color) => new() { Data = Geometry.Parse(shape), Fill = new SolidColorBrush(Color.Parse(color)), Stroke = Ui.Outline, StrokeThickness = 1.2, StrokeJoin = PenLineJoin.Round };
        b.Content = null;
        b.Content = new Canvas { Width = 22, Height = 17, Children = { Part("M1,1 H11 V11 H1 Z", "#4A86C5"), Part("M14.5,11 A4.7,4.7 0 1 1 5.1,11 A4.7,4.7 0 1 1 14.5,11 Z", "#9A6CC0"), Part("M16,2 L21.3,12 H10.7 Z", "#6FA893") } };
        b.PropertyChanged += (_, e) => { if (e.Property == Avalonia.Input.InputElement.IsEffectivelyEnabledProperty && b.Content is Control c) c.Opacity = b.IsEffectivelyEnabled ? 1 : 0.35; };
        return b;
    }

    /// <summary>A button for a way to join selections. The filled part is what will be selected.</summary>
    public static Button HowButton(SelectHow how, bool chosen, Action click)
    {
        var (name, tip, fill) = how switch
        {
            SelectHow.New => ("New selection", "Takes the place of the old one", "M4,4 H16 V16 H4 Z"),
            SelectHow.Add => ("Add", "Adds to the selection. Shift does the same while you draw.", "M2,2 H13 V7 H18 V18 H7 V13 H2 Z"),
            SelectHow.Subtract => ("Take away", "Takes away from the selection. Alt does the same while you draw.", "M2,2 H13 V7 H7 V13 H2 Z"),
            SelectHow.Both => ("Only the common part", "Keeps what is in both. Shift and Alt together do the same while you draw.", "M7,7 H13 V13 H7 Z"),
            _ => ("Everything but the common part", "Turns the new part around: what was selected in it is not, and the rest is", "F0 M2,2 H13 V13 H2 Z M7,7 H18 V18 H7 Z")
        };
        var b = Filled(ClipTools.Tool(name, how == SelectHow.New ? "M4,4 H16 V16 H4 Z" : "M2,2 H13 V13 H2 Z M7,7 H18 V18 H7 Z", tip, click), fill);
        if (chosen) b.Background = Ui.Chosen;
        return b;
    }

    public const string Window = "M2,6 H13 V18 H2 Z M6,6 V2 H18 V13 H13", Cross = "M4,4 L16,16 M16,4 L4,16", Swap = "M3,7 H16 L12.5,3.5 M17,13 H4 L7.5,16.5", Scan = "M2,6 V2 H6 M14,2 H18 V6 M18,14 V18 H14 M6,18 H2 V14 M6,6 V14 M9,6 V14 M11.5,6 V14 M14,6 V14",
        New = "M4,2 H12 L16,6 V18 H4 Z M12,2 V6 H16", Open = "M2,16 V4 H8 L10,6 H17 V8 M2,16 L5,8 H19 L16,16 Z", Save = "M3,3 H14 L17,6 V17 H3 Z M6,3 V8 H13 V3 M6,17 V12 H14 V17", Capture = "M2,6 V2 H6 M14,2 H18 V6 M18,14 V18 H14 M6,18 H2 V14 M13.5,10 A3.5,3.5 0 1 1 6.5,10 A3.5,3.5 0 1 1 13.5,10",
        Eye = "M1.5,10 C4.5,5 15.5,5 18.5,10 C15.5,15 4.5,15 1.5,10 Z M12.5,10 A2.5,2.5 0 1 1 7.5,10 A2.5,2.5 0 1 1 12.5,10", NoEye = "M1.5,10 C4.5,5 15.5,5 18.5,10 C15.5,15 4.5,15 1.5,10 Z M3,17 L17,3",
        Qr = "M2,2 H8 V8 H2 Z M12,2 H18 V8 H12 Z M2,12 H8 V18 H2 Z M5,4.9 V5.1 M15,4.9 V5.1 M5,14.9 V15.1 M11.5,12 H14 V14.5 M18,12 V14 M12,18 V16.5 M15,18 H18 V16.5",
        Plus = "M10,3 V17 M3,10 H17", Up = "M10,16 V4 M5,9 L10,4 L15,9", Down = "M10,4 V16 M5,11 L10,16 L15,11", Merge = "M10,2 V12 M6,8 L10,12 L14,8 M3,17 H17", MergeAll = "M10,1 V11 M6,7 L10,11 L14,7 M4,2 H6 M14,2 H16 M2,15 L10,18.5 L18,15 L15,13.5 M2,15 L5,13.5", Mask = "M2,3 H18 V17 H2 Z M14,10 A4,4 0 1 1 6,10 A4,4 0 1 1 14,10 Z", TurnRight = "M15.5,6 A7,7 0 1 0 17,11 M16,2 V6.5 H11.5", TurnLeft = "M4.5,6 A7,7 0 1 1 3,11 M4,2 V6.5 H8.5";
}

/// <summary>The curves of brightness and colors. Click to add a point, drag to move it, and drag it far out to delete it.</summary>
public sealed class CurveView : Control
{
    const double Side = 236, Near = 10;
    readonly List<(double X, double Y)>[] _points = [Straight(), Straight(), Straight(), Straight()];
    static readonly IPen[] Pens = [.. new[] { "#FFFFFF", "#FF6B6B", "#4ADE80", "#60A5FA" }.Select(c => (IPen)new Pen(new SolidColorBrush(Color.Parse(c)), 2))];
    static readonly IBrush Back = new SolidColorBrush(Color.Parse("#111316")), Bars = new SolidColorBrush(Color.Parse("#3A4048"));
    readonly int[] _histogram;
    int _channel, _held = -1;

    /// <summary>0 is everything, then red, green and blue.</summary>
    public int Channel
    {
        get => _channel;
        set { _channel = value; InvalidateVisual(); }
    }
    public event Action? Changed;

    public CurveView(int[] histogram)
    {
        _histogram = histogram;
        (Width, Height, Cursor) = (Side, Side, new Cursor(StandardCursorType.Cross));
        AutomationProperties.SetName(this, "Curve");
        ToolTip.SetTip(this, "Click the line to add a point and drag it. Up is brighter. Drag a point out of the box to delete it.");
        ToolTip.SetShowDelay(this, 1200);
    }

    static List<(double X, double Y)> Straight() => [(0, 0), (1, 1)];
    public bool Plain => _points.All(p => p is [(0, 0), (1, 1)]);
    public Pixel.Change Change => Adjust.Curves(Adjust.Curve(_points[0]), Adjust.Curve(_points[1]), Adjust.Curve(_points[2]), Adjust.Curve(_points[3]));

    public void Reset()
    {
        _points[_channel] = Straight();
        InvalidateVisual();
        Changed?.Invoke();
    }

    /// <summary>Puts a point, as a click and a drag do.</summary>
    public void Set(double x, double y)
    {
        var p = _points[_channel];
        p.RemoveAll(a => Math.Abs(a.X - x) < 0.01);
        p.Add((x, y));
        p.Sort();
        InvalidateVisual();
        Changed?.Invoke();
    }

    (double X, double Y) ValueAt(Point p) => (p.X / Side, 1 - p.Y / Side);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var at = e.GetPosition(this);
        var p = _points[_channel];
        _held = p.FindIndex(a => Math.Abs(a.X * Side - at.X) <= Near && Math.Abs((1 - a.Y) * Side - at.Y) <= Near);
        if (_held < 0)
        {
            double x = Math.Clamp(ValueAt(at).X, 0.01, 0.99);
            if (p.Count >= 16 || p.Any(a => Math.Abs(a.X - x) < 0.02)) return;
            _held = p.FindIndex(a => a.X > x);
            p.Insert(_held, (x, Math.Clamp(ValueAt(at).Y, 0, 1)));
            Changed?.Invoke();
        }
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_held < 0) return;
        var at = e.GetPosition(this);
        var p = _points[_channel];
        bool end = _held == 0 || _held == p.Count - 1;
        if (!end && (at.X < -30 || at.Y < -30 || at.X > Side + 30 || at.Y > Side + 30))
        {
            p.RemoveAt(_held);
            _held = -1;
        }
        else
        {
            var (x, y) = ValueAt(at);
            // A point can't go past its neighbors.
            p[_held] = (Math.Clamp(x, _held == 0 ? 0 : p[_held - 1].X + 0.01, _held == p.Count - 1 ? 1 : p[_held + 1].X - 0.01), Math.Clamp(y, 0, 1));
        }
        InvalidateVisual();
        Changed?.Invoke();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _held = -1;
    }

    public override void Render(DrawingContext dc)
    {
        dc.FillRectangle(Back, new Rect(0, 0, Side, Side));
        DrawBars(dc, _histogram, Side, Side, Bars);
        for (int i = 1; i < 4; i++)
        {
            dc.DrawLine(new Pen(Ui.DarkLine), new(Side * i / 4, 0), new(Side * i / 4, Side));
            dc.DrawLine(new Pen(Ui.DarkLine), new(0, Side * i / 4), new(Side, Side * i / 4));
        }
        foreach (int c in Enumerable.Range(0, 4).Where(c => c != _channel && _points[c] is not [(0, 0), (1, 1)]).Append(_channel))
        {
            byte[] table = Adjust.Curve(_points[c]);
            using var _ = dc.PushOpacity(c == _channel ? 1 : 0.4);
            for (int i = 1; i < 256; i++) dc.DrawLine(Pens[c], new((i - 1) * Side / 255, Side - table[i - 1] * Side / 255), new(i * Side / 255, Side - table[i] * Side / 255));
        }
        foreach (var (x, y) in _points[_channel]) dc.DrawEllipse(Pens[_channel].Brush, null, new Point(x * Side, (1 - y) * Side), 4.5, 4.5);
    }

    /// <summary>How many pixels there are of each brightness. One very common color does not flatten the others.</summary>
    internal static void DrawBars(DrawingContext dc, int[] histogram, double width, double height, IBrush brush)
    {
        double most = Math.Max(1, histogram.OrderDescending().Skip(4).First() * 1.05);
        for (int i = 0; i < 256; i++)
        {
            double h = Math.Min(1, histogram[i] / most) * height;
            dc.FillRectangle(brush, new Rect(i * width / 256, height - h, width / 256 + 0.5, h));
        }
    }
}

/// <summary>The brightness of the image, with lines where black and white begin.</summary>
sealed class HistogramView : Control
{
    static readonly IBrush Back = new SolidColorBrush(Color.Parse("#111316")), Bars = new SolidColorBrush(Color.Parse("#9AA3AD"));
    static readonly IPen Edge = new Pen(new SolidColorBrush(Color.Parse("#2EC4D6")), 1.5);
    readonly int[] _all;
    (int Black, int White) _ends = (0, 255);
    public (int Black, int White) Ends
    {
        set { _ends = value; InvalidateVisual(); }
    }

    public HistogramView(int[] all) => (_all, Width, Height) = (all, 236, 90);

    public override void Render(DrawingContext dc)
    {
        dc.FillRectangle(Back, new Rect(Bounds.Size));
        CurveView.DrawBars(dc, _all, Bounds.Width, Bounds.Height, Bars);
        foreach (int v in new[] { _ends.Black, _ends.White }) dc.DrawLine(Edge, new(v * Bounds.Width / 255, 0), new(v * Bounds.Width / 255, Bounds.Height));
    }
}
