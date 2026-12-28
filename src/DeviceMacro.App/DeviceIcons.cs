using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>A small picture of a device for its tab.</summary>
public abstract class DeviceIcon : Control
{
    protected const double IconHeight = 60;
}

/// <summary>The keyboard in small, in its own light colors.</summary>
public sealed class KeyboardIcon : DeviceIcon
{
    static readonly IBrush Case = new SolidColorBrush(Color.Parse("#0E1012")), Cap = new SolidColorBrush(Color.Parse("#2A2E34"));
    const double Pad = 3, Unit = (IconHeight - 2 * Pad) / KeyMap.Height;

    readonly Func<Lighting> _lighting;
    readonly Func<bool> _iso;

    public KeyboardIcon(Func<Lighting> lighting, Func<bool> iso)
    {
        (_lighting, _iso) = (lighting, iso);
        (Width, Height) = (KeyMap.Width * Unit + 2 * Pad, IconHeight);
    }

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Case, null, new Rect(Bounds.Size), 4, 4);
        var leds = new Rgb[Protocol.LedCount];
        LightRenderer.Render(_lighting(), 0, leds);
        foreach (var k in KeyMap.ForLayout(_iso()))
        {
            var c = leds[k.Led];
            var light = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
            var r = new Rect(Pad + k.X * Unit, Pad + k.Y * Unit, k.W * Unit, k.H * Unit);
            if (k.IsLightBar)
            {
                dc.DrawRectangle(light, null, r);
                continue;
            }
            r = r.Deflate(0.5);
            // The cap first, so that keys still show when the lights are off.
            dc.DrawRectangle(Cap, null, r, 1, 1);
            dc.DrawRectangle(null, new Pen(light, 1), r.Deflate(0.5), 1, 1);
        }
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
