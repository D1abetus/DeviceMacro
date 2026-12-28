using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DeviceMacro.App;

/// <summary>A small picture of a device for its tab.</summary>
public abstract class DeviceIcon : Control
{
    protected const double IconHeight = 60;
}

/// <summary>A plain keyboard: its outline, a few keys and the space bar.</summary>
public sealed class KeyboardIcon : DeviceIcon
{
    static readonly IBrush Shell = new SolidColorBrush(Color.Parse("#2A2E34")), Key = new SolidColorBrush(Color.Parse("#A9B2BD"));
    static readonly IPen Outline = new Pen(Key, 2);

    public KeyboardIcon() => (Width, Height) = (104, IconHeight);

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Shell, Outline, new Rect(2, 6, 100, 48), 7, 7);
        for (int row = 0; row < 2; row++)
            for (int i = 0; i < 7; i++) dc.DrawRectangle(Key, null, new Rect(11 + i * 12, 15 + row * 12, 8, 7), 1.5, 1.5);
        dc.DrawRectangle(Key, null, new Rect(11, 39, 8, 7), 1.5, 1.5);
        dc.DrawRectangle(Key, null, new Rect(23, 39, 56, 7), 1.5, 1.5);
        dc.DrawRectangle(Key, null, new Rect(83, 39, 8, 7), 1.5, 1.5);
    }
}

/// <summary>The mouse in small, seen from above.</summary>
public sealed class MouseIcon : DeviceIcon
{
    static readonly Rect Area = new(234, 45, 236, 388);
    static readonly IPen Outline = new Pen(new SolidColorBrush(Color.Parse("#A9B2BD")), 6);

    public MouseIcon() => (Width, Height) = (IconHeight * Area.Width / Area.Height, IconHeight);

    public override void Render(DrawingContext dc)
    {
        double scale = Bounds.Height / Area.Height;
        using var _ = dc.PushTransform(Matrix.CreateTranslation(-Area.X, -Area.Y) * Matrix.CreateScale(scale, scale));
        MouseView.DrawFromAbove(dc, Outline);
    }
}
