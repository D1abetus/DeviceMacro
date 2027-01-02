using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DeviceMacro.App;

/// <summary>A small picture of a device for its tab.</summary>
public abstract class DeviceIcon : Control
{
    protected const double IconHeight = 60;
}

/// <summary>Another copy of the picture of a device, because each window has a tab for it.</summary>
sealed class IconCopy : Control
{
    readonly DeviceIcon _of;
    public IconCopy(DeviceIcon of)
    {
        _of = of;
        Show();
    }

    /// <summary>Another model can have come in the place of the first one.</summary>
    public void Show()
    {
        (Width, Height) = (_of.Width, _of.Height);
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc) => _of.Render(dc);
}

/// <summary>The logo of the app: a hexagon with the steps of a macro and a play sign. Drawn on a canvas of 100 by 100.</summary>
public sealed class AppLogo : Control
{
    static readonly IBrush Fill = new SolidColorBrush(Color.Parse("#12161C")), Play = Brushes.White;
    static readonly IPen Edge = new Pen(new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops = { new(Color.Parse("#3D9BE9"), 0), new(Color.Parse("#8B7CF6"), 1) }
    }, 7, lineJoin: PenLineJoin.Round);
    static readonly Geometry Hexagon = Geometry.Parse("M50,6 L88.1,28 L88.1,72 L50,94 L11.9,72 L11.9,28 Z"), Triangle = Geometry.Parse("M47,34 L72,50 L47,66 Z");
    static readonly IPen TriangleEdge = new Pen(Play, 5, lineJoin: PenLineJoin.Round);
    static readonly (double Y, double From, IPen Pen)[] Steps =
        [.. new[] { (36.0, 27.0, "#3D9BE9"), (50.0, 23.0, "#8B7CF6"), (64.0, 27.0, "#3CCB7F") }.Select(s => (s.Item1, s.Item2, (IPen)new Pen(new SolidColorBrush(Color.Parse(s.Item3)), 6, lineCap: PenLineCap.Round)))];

    public AppLogo(double size) => (Width, Height) = (size, size);

    public override void Render(DrawingContext dc)
    {
        using var _ = dc.PushTransform(Matrix.CreateScale(Bounds.Width / 100, Bounds.Height / 100));
        dc.DrawGeometry(Fill, Edge, Hexagon);
        foreach (var (y, from, pen) in Steps) dc.DrawLine(pen, new(from, y), new(36, y));
        dc.DrawGeometry(Play, TriangleEdge, Triangle);
    }
}

/// <summary>The picture of one of the parts of the app, on the left edge.</summary>
public abstract class PartIcon : Control
{
    protected PartIcon() => (Width, Height) = (44, 36);
    protected static IPen Line(string color, double width) => new Pen(new SolidColorBrush(Color.Parse(color)), width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
}

/// <summary>A blue keyboard with a white mouse in front of it.</summary>
public sealed class DevicesIcon : PartIcon
{
    static readonly IBrush Blue = new SolidColorBrush(Color.Parse("#3D9BE9")), Board = new SolidColorBrush(Color.Parse("#16324A")), Body = Themes.Brush(t => t.Light ? "#FFFFFF" : "#2B3037");
    static readonly IPen Edge = Line("#3D9BE9", 3), Apart = new Pen(Ui.Panel, 7), Mouse = new Pen(Ui.Ink, 3), Wheel = new Pen(Ui.Ink, 3, lineCap: PenLineCap.Round);

    public override void Render(DrawingContext dc)
    {
        // Drawn on a canvas of 56 by 48.
        using var _ = dc.PushTransform(Matrix.CreateScale(44 / 56.0, 44 / 56.0) * Matrix.CreateTranslation(0, -2));
        dc.DrawRectangle(Board, Edge, new Rect(3, 8, 40, 27), 5, 5);
        for (int row = 0; row < 2; row++)
            for (int i = 0; i < 5; i++) dc.DrawRectangle(Blue, null, new Rect(8.5 + i * 6.4, 13.5 + row * 6.3, 4, 4), 1, 1);
        dc.DrawRectangle(Blue, null, new Rect(13, 27, 15, 3.6), 1.5, 1.5);
        var mouse = new Rect(35, 17, 18, 27);
        // The edge in the color of the card keeps the mouse apart from the keyboard.
        dc.DrawRectangle(null, Apart, mouse, 9, 9);
        dc.DrawRectangle(Body, Mouse, mouse, 9, 9);
        dc.DrawLine(Wheel, new(44, 23), new(44, 28));
    }
}

/// <summary>An orange robot. One eye is the record button and the other the play sign, because it repeats what it was shown.</summary>
public sealed class RecorderIcon : PartIcon
{
    static readonly IBrush Orange = new SolidColorBrush(Color.Parse("#F59E42")), Face = new SolidColorBrush(Color.Parse("#4A3017")), Red = new SolidColorBrush(Color.Parse("#EF5350"));
    static readonly IPen Edge = Line("#F59E42", 2.6), Mouth = Line("#F59E42", 2.2), Play = new Pen(Brushes.White, 1.6, lineJoin: PenLineJoin.Round);
    static readonly Geometry Triangle = Geometry.Parse("M25.4,15.6 L31,19 L25.4,22.4 Z");

    public override void Render(DrawingContext dc)
    {
        dc.DrawLine(Edge, new(22, 6), new(22, 10));
        dc.DrawEllipse(Orange, null, new Point(22, 4), 3, 3);
        dc.DrawRectangle(Orange, null, new Rect(3.5, 17, 4, 9), 2, 2);
        dc.DrawRectangle(Orange, null, new Rect(36.5, 17, 4, 9), 2, 2);
        dc.DrawRectangle(Face, Edge, new Rect(9, 10, 26, 23), 6.5, 6.5);
        dc.DrawEllipse(Red, null, new Point(16.2, 19), 3.7, 3.7);
        dc.DrawGeometry(Brushes.White, Play, Triangle);
        dc.DrawLine(Mouth, new(17, 27.5), new(27, 27.5));
    }
}

/// <summary>A red microphone.</summary>
public sealed class VoiceIcon : PartIcon
{
    static readonly IPen Pen = Line("#EF5350", 2.6);

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(new SolidColorBrush(Color.Parse("#8E2F2D")), Pen, new Rect(17, 3, 10, 18), 5, 5);
        dc.DrawGeometry(null, Pen, Geometry.Parse("M12,15 v1 a10,10 0 0 0 20,0 v-1 M22,26 v7 M16.5,33 h11"));
    }
}

/// <summary>A purple loudspeaker.</summary>
public sealed class SoundIcon : PartIcon
{
    static readonly IPen Pen = Line("#8B7CF6", 2.6);

    public override void Render(DrawingContext dc) =>
        dc.DrawGeometry(null, Pen, Geometry.Parse("M8,13 h6 l8,-7 v24 l-8,-7 h-6 z M27,13 a7,7 0 0 1 0,10 M31.5,8.5 a13.5,13.5 0 0 1 0,19"));
}

/// <summary>A green sound wave that scissors cut.</summary>
public sealed class ClipIcon : PartIcon
{
    static readonly IPen Wave = Line("#3CCB7F", 2.8), Scissors = new Pen(Ui.Ink, 2.2, lineCap: PenLineCap.Round);

    public override void Render(DrawingContext dc)
    {
        foreach (var (x, half) in new[] { (3.5, 3.0), (9, 8), (14.5, 12) }) dc.DrawLine(Wave, new(x, 18 - half), new(x, 18 + half));
        dc.DrawLine(Scissors, new(22, 5), new(33.4, 24.4));
        dc.DrawLine(Scissors, new(36, 5), new(24.6, 24.4));
        dc.DrawEllipse(null, Scissors, new Point(22.6, 28), 4, 4);
        dc.DrawEllipse(null, Scissors, new Point(35.4, 28), 4, 4);
    }
}

/// <summary>A turquoise picture of mountains that a pencil draws.</summary>
public sealed class ImageIcon : PartIcon
{
    static readonly IBrush Sky = new SolidColorBrush(Color.Parse("#15474F")), Hills = new SolidColorBrush(Color.Parse("#2EC4D6")), Sun = new SolidColorBrush(Color.Parse("#FFCF4A"));
    static readonly IPen Frame = Line("#2EC4D6", 2.6);
    static readonly Geometry Mountains = Geometry.Parse("M4,29 L4,27.5 L12.5,16.5 L18,23 L22.5,18.5 L31,27.5 L34,29 Z"), Pencil = Geometry.Parse("M23.5,31.5 L25.2,25.2 L37.2,13.2 A2.3,2.3 0 0 1 40.4,13.2 L41.8,14.6 A2.3,2.3 0 0 1 41.8,17.8 L29.8,29.8 Z");

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Sky, Frame, new Rect(3, 4, 32, 26), 4.5, 4.5);
        dc.DrawGeometry(Hills, null, Mountains);
        dc.DrawEllipse(Sun, null, new Point(24.5, 11.5), 3.3, 3.3);
        // The dark edge keeps the pencil apart from the picture behind it.
        dc.DrawGeometry(Ui.Ink, new Pen(Ui.Panel, 3.4, lineJoin: PenLineJoin.Round), Pencil);
        dc.DrawGeometry(Ui.Ink, null, Pencil);
        dc.DrawLine(new Pen(Ui.Panel, 1.5), new(34.6, 15.8), new(39.2, 20.4));
    }
}

/// <summary>A pink film with a play sign and a cut.</summary>
public sealed class VideoIcon : PartIcon
{
    static readonly IBrush Film = new SolidColorBrush(Color.Parse("#4A1B3A")), Pink = new SolidColorBrush(Color.Parse("#F062A8"));
    static readonly IPen Frame = Line("#F062A8", 2.6), Sign = new Pen(Ui.Ink, 2, lineJoin: PenLineJoin.Round), Cut = new Pen(Ui.Ink, 2.2, lineCap: PenLineCap.Round);
    static readonly Geometry Triangle = Geometry.Parse("M14,12.5 L22.5,18 L14,23.5 Z");

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Film, Frame, new Rect(3, 4, 38, 28), 4.5, 4.5);
        for (int i = 0; i < 6; i++)
            foreach (double y in new[] { 7.2, 26.4 }) dc.DrawRectangle(Pink, null, new Rect(6.6 + i * 5.6, y, 2.8, 2.4), 0.8, 0.8);
        dc.DrawGeometry(Ui.Ink, Sign, Triangle);
        dc.DrawLine(Cut, new(31, 1.5), new(31, 34.5));
    }
}

/// <summary>A yellow pad of keys. One of them has been lifted out of it and plays a macro by itself.</summary>
public sealed class PadIcon : PartIcon
{
    static readonly IBrush Plate = new SolidColorBrush(Color.Parse("#4D3E12")), Yellow = new SolidColorBrush(Color.Parse("#F2C230")), Faint = new SolidColorBrush(Color.Parse("#F2C230"), 0.45);
    static readonly IPen Frame = Line("#F2C230", 2.6), Apart = new Pen(Ui.Panel, 5.5, lineJoin: PenLineJoin.Round), Edge = new Pen(Ui.Ink, 1.8), Play = Line("#2A210A", 1.6);
    static readonly IBrush Sign = new SolidColorBrush(Color.Parse("#2A210A"));
    static readonly Geometry Triangle = Geometry.Parse("M30.6,20.8 L36.6,24.5 L30.6,28.2 Z");

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Plate, Frame, new Rect(3, 3, 30, 27), 5, 5);
        for (int i = 0; i < 5; i++) dc.DrawRectangle(i % 2 == 0 ? Yellow : Faint, null, new Rect(7.6 + i % 3 * 7.6, 7.6 + i / 3 * 9.6, 5.8, 7.4), 1.6, 1.6);
        // The edge in the color of the card keeps the lifted key apart from the pad.
        var key = new Rect(24, 16, 18, 17);
        dc.DrawRectangle(null, Apart, key, 4.5, 4.5);
        dc.DrawRectangle(Yellow, Edge, key, 4.5, 4.5);
        dc.DrawGeometry(Sign, Play, Triangle);
    }
}

/// <summary>A plain keyboard: its outline, a few keys and the space bar.</summary>
public sealed class KeyboardIcon : DeviceIcon
{
    static readonly IBrush Shell = new SolidColorBrush(Color.Parse("#2A2E34")), Key = new SolidColorBrush(Color.Parse("#A9B2BD"));
    static readonly IPen Outline = new Pen(Ui.Outline, 2);

    readonly IBrush? _macroKeys;

    /// <summary>The keyboards are told apart by the color of their column of macro keys.</summary>
    public KeyboardIcon(string? macroKeys = null) => (_macroKeys, Width, Height) = (macroKeys == null ? null : new SolidColorBrush(Color.Parse(macroKeys)), 104, IconHeight);

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Shell, Outline, new Rect(2, 6, 100, 48), 7, 7);
        for (int row = 0; row < 2; row++)
            for (int i = 0; i < 7; i++) dc.DrawRectangle(Key, null, new Rect(11 + i * 12, 15 + row * 12, 8, 7), 1.5, 1.5);
        dc.DrawRectangle(Key, null, new Rect(11, 39, 8, 7), 1.5, 1.5);
        dc.DrawRectangle(Key, null, new Rect(23, 39, 56, 7), 1.5, 1.5);
        dc.DrawRectangle(Key, null, new Rect(83, 39, 8, 7), 1.5, 1.5);
        for (int row = 0; _macroKeys != null && row < 3; row++) dc.DrawRectangle(_macroKeys, null, new Rect(11, 15 + row * 12, 8, 7), 1.5, 1.5);
    }
}

/// <summary>The Powerplay mat with its module in the corner and a flash for charging.</summary>
public sealed class PowerplayIcon : DeviceIcon
{
    static readonly IBrush Plate = new SolidColorBrush(Color.Parse("#17181C")), Module = new SolidColorBrush(Color.Parse("#3A4049")), Flash = new SolidColorBrush(Color.Parse("#3D9BE9"));
    static readonly IPen Outline = new Pen(Ui.Outline, 2);
    static readonly Geometry Bolt = Geometry.Parse("M46,15 L31,34 L41,34 L37,49 L53,29 L43,29 Z");

    public PowerplayIcon() => (Width, Height) = (84, IconHeight);

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Plate, Outline, new Rect(2, 8, 80, 48), 7, 7);
        dc.DrawRectangle(Module, Outline, new Rect(6, 3, 24, 12), 3, 3);
        dc.DrawGeometry(Flash, null, Bolt);
    }
}

/// <summary>A steering wheel with three spokes.</summary>
public sealed class WheelIcon : DeviceIcon
{
    static readonly IBrush Light = Ui.Outline;
    static readonly IPen Rim = new Pen(Light, 7), Spoke = new Pen(Light, 6);

    public WheelIcon() => (Width, Height) = (IconHeight, IconHeight);

    public override void Render(DrawingContext dc)
    {
        var c = new Point(IconHeight / 2, IconHeight / 2);
        double r = IconHeight / 2 - 5;
        dc.DrawEllipse(null, Rim, c, r, r);
        dc.DrawLine(Spoke, new(c.X - r, c.Y - 3), new(c.X + r, c.Y - 3));
        dc.DrawLine(Spoke, c, new(c.X, c.Y + r));
        dc.DrawEllipse(Light, null, c, 9, 9);
    }
}

/// <summary>The mouse in small, seen from above.</summary>
public sealed class MouseIcon : DeviceIcon
{
    static readonly IPen Outline = new Pen(Ui.Outline, 6);
    MouseLook _look = null!;

    public MouseIcon(MouseLook look) => Show(look);

    public void Show(MouseLook look)
    {
        if (look == _look) return;
        (_look, Width, Height) = (look, IconHeight * look.IconArea.Width / look.IconArea.Height, IconHeight);
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        double scale = Height / _look.IconArea.Height;
        using var _ = dc.PushTransform(Matrix.CreateTranslation(-_look.IconArea.X, -_look.IconArea.Y) * Matrix.CreateScale(scale, scale));
        _look.DrawFromAbove(dc, Outline);
    }
}

/// <summary>The logo of Launchpad Macro: nine lit pads on a dark plate.</summary>
public sealed class LaunchpadIcon : DeviceIcon
{
    static readonly IBrush Plate = new SolidColorBrush(Color.Parse("#17181C"));
    static readonly IPen Outline = new Pen(Ui.Outline, 2);
    static readonly IBrush[] Pads =
        [.. new[] { "#8B5CF6", "#22C55E", "#06B6D4", "#F97316", "#ECEEF1", "#2563EB", "#EF4444", "#EAB308", "#EC4899" }.Select(c => new SolidColorBrush(Color.Parse(c)))];

    public LaunchpadIcon() => (Width, Height) = (IconHeight, IconHeight);

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Plate, Outline, new Rect(2, 2, 56, 56), 11, 11);
        for (int i = 0; i < Pads.Length; i++) dc.DrawRectangle(Pads[i], null, new Rect(9 + i % 3 * 14.5, 9 + i / 3 * 14.5, 13, 13), 3, 3);
    }
}

/// <summary>A Stream Deck: rows of dark keys, some of them lit.</summary>
public sealed class StreamDeckIcon : DeviceIcon
{
    static readonly IBrush Plate = new SolidColorBrush(Color.Parse("#17181C")), Dark = new SolidColorBrush(Color.Parse("#3A4049"));
    static readonly IPen Outline = new Pen(Ui.Outline, 2);
    static readonly Dictionary<int, IBrush> Lit = new() { [0] = Brush("#3D9BE9"), [3] = Brush("#8B7CF6"), [6] = Brush("#3CCB7F"), [9] = Brush("#F59E42"), [12] = Brush("#EF5350") };
    static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));

    public StreamDeckIcon() => (Width, Height) = (84, IconHeight);

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Plate, Outline, new Rect(2, 4, 80, 52), 9, 9);
        for (int i = 0; i < 15; i++) dc.DrawRectangle(Lit.GetValueOrDefault(i, Dark), null, new Rect(9.5 + i % 5 * 13.5, 11 + i / 5 * 13.5, 11, 11), 2.5, 2.5);
    }
}
