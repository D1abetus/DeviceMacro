using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DeviceMacro.App;

/// <summary>
/// The colors of the pictures of keyboards and mice. They are written as they are in a dark theme, and a light theme makes light ones of them.
/// Launchpads, Stream Decks and sounds stay dark, because their lights and images are made for a dark background.
/// </summary>
static class PictureTone
{
    /// <summary>Draws a picture again when the theme changes, because not everything in it is a brush that follows by itself.</summary>
    public static void Redraw(Control picture)
    {
        picture.AttachedToVisualTree += (_, _) => Themes.Changed += picture.InvalidateVisual;
        picture.DetachedFromVisualTree += (_, _) => Themes.Changed -= picture.InvalidateVisual;
    }

    static readonly Dictionary<string, IBrush> Fills = [], Inks = [];

    public static IBrush White { get; } = Themes.Brush(t => t.Light ? "#1D2227" : "#FFFFFF");
    /// <summary>The chosen button.</summary>
    public static IBrush Chosen { get; } = Themes.Brush(t => t.Light ? "#1B6FB8" : "#3D9BE9");

    /// <summary>A surface. What is lighter than another one stays so.</summary>
    public static IBrush Fill(string dark) => Of(Fills, dark, LightFill);

    /// <summary>A line or a text on a surface.</summary>
    public static IBrush Ink(string dark) => Of(Inks, dark, LightInk);

    /// <summary>A little lighter at the top, like something that the light falls on.</summary>
    public static IBrush Shade(string top, string bottom, string? lightTop = null, string? lightBottom = null)
    {
        GradientStop Stop(string dark, string? light, double at)
        {
            var (d, l) = (Color.Parse(dark), light == null ? LightFill(Color.Parse(dark)) : Color.Parse(light));
            var stop = new GradientStop(d, at);
            Themes.Follow(t => stop.Color = t.Light ? l : d);
            return stop;
        }
        return new LinearGradientBrush { StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(0, 1, RelativeUnit.Relative), GradientStops = { Stop(top, lightTop, 0), Stop(bottom, lightBottom, 1) } };
    }

    static IBrush Of(Dictionary<string, IBrush> known, string dark, Func<Color, Color> light)
    {
        if (known.TryGetValue(dark, out var b)) return b;
        string other = light(Color.Parse(dark)).ToString();
        return known[dark] = Themes.Brush(t => t.Light ? other : dark);
    }

    // What has a clear color of its own, like a red button, keeps it.
    internal static Color LightFill(Color c) => c.ToHsl() is { S: > 0.4 } ? c : Grey(c, l => 0.75 + 0.55 * l);
    internal static Color LightInk(Color c) => c.ToHsl() is { S: > 0.4 } ? c : Grey(c, l => l > 0.5 ? 1 - l * 0.75 : 0.52 + 0.3 * l);

    static Color Grey(Color c, Func<double, double> light)
    {
        var h = c.ToHsl();
        var made = new HslColor(h.A, h.H, h.S * 0.7, Math.Clamp(light(h.L), 0, 1)).ToRgb();
        return made;
    }

    /// <summary>The color of a light as it is seen on the surface of the picture, so that its letters can be read.</summary>
    public static Color Legend(Color light) => Legend(light, Themes.Now.Light);
    public static Color Legend(Color light, bool onLight)
    {
        double seen = (0.3 * light.R + 0.59 * light.G + 0.11 * light.B) / 255;
        if (!onLight)
        {
            // Legends stay readable when a light is dark, off or deep blue.
            double lift = Math.Max(0, 0.42 - seen);
            byte Lift(byte v) => (byte)(v + (255 - v) * lift);
            return Color.FromRgb(Lift(light.R), Lift(light.G), Lift(light.B));
        }
        double less = seen > 0.36 ? 0.36 / seen : 1;
        return Color.FromRgb((byte)(light.R * less), (byte)(light.G * less), (byte)(light.B * less));
    }
}
