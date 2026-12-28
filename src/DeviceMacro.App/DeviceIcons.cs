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

/// <summary>The logo of Launchpad Macro: nine lit pads on a dark plate.</summary>
public sealed class LaunchpadIcon : DeviceIcon
{
    static readonly IBrush Plate = new SolidColorBrush(Color.Parse("#17181C"));
    static readonly IPen Outline = new Pen(new SolidColorBrush(Color.Parse("#A9B2BD")), 2);
    static readonly IBrush[] Pads =
        [.. new[] { "#8B5CF6", "#22C55E", "#06B6D4", "#F97316", "#ECEEF1", "#2563EB", "#EF4444", "#EAB308", "#EC4899" }.Select(c => new SolidColorBrush(Color.Parse(c)))];

    public LaunchpadIcon() => (Width, Height) = (IconHeight, IconHeight);

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Plate, Outline, new Rect(2, 2, 56, 56), 11, 11);
        for (int i = 0; i < Pads.Length; i++) dc.DrawRectangle(Pads[i], null, new Rect(9 + i % 3 * 14.5, 9 + i / 3 * 14.5, 13, 13), 3, 3);
    }
}
