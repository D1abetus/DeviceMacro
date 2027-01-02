using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Makes a whole theme from two colors, so that every text in it can be read.</summary>
static class ThemeMaker
{
    static Color Mix(Color a, Color b, double part) => Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * part), (byte)Math.Round(a.G + (b.G - a.G) * part), (byte)Math.Round(a.B + (b.B - a.B) * part));
    static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    internal static double Between(Color a, Color b)
    {
        var (x, y) = (Themes.Contrast(a), Themes.Contrast(b));
        return x > y ? x / y : y / x;
    }

    /// <summary>Goes toward another color only as far as it must.</summary>
    static Color Until(Color c, Color to, Func<Color, bool> good)
    {
        for (int i = 0; i <= 50; i++)
            if (Mix(c, to, i / 50.0) is var now && good(now)) return now;
        return to;
    }

    public static Theme Make(string id, string name, string accent, string back)
    {
        Color white = Colors.White, black = Colors.Black, a = Color.Parse(accent), b = Color.Parse(back);
        bool light = Between(b, black) > Between(b, white);
        Color ink = light ? black : white, far = light ? white : black;
        // No grey text can be read on a color of middle brightness.
        b = Until(b, far, c => Between(c, ink) >= (light ? 16 : 12));
        Color edge = Mix(b, black, light ? 0.06 : 0.4), panel = Mix(b, white, light ? 0.8 : 0.05), well = light ? panel : Mix(b, black, 0.2), line = Mix(b, ink, light ? 0.08 : 0.1);
        Color[] under = [b, edge, panel, well, line];
        var muted = Until(Mix(ink, b, 0.5), ink, c => under.All(u => Between(c, u) >= 4.8));
        // Buttons in the main color have white text, and their edge must still stand out from the page.
        a = Until(a, black, c => Between(c, white) >= 3);
        if (!light) a = Until(a, white, c => Between(c, b) >= 2.2);
        Color Over(double part) => Until(Mix(b, a, part), far, c => Between(c, ink) >= (light ? 9 : 5.5));
        return new(id, name, Hex(b), Hex(edge), Hex(panel), Hex(well), Hex(line), Hex(Mix(b, ink, light ? 0.24 : 0.28)), Hex(muted), Hex(Over(light ? 0.28 : 0.45)), Hex(Over(light ? 0.16 : 0.28)), Hex(a), Hex(light ? panel : Mix(b, white, 0.08)), light);
    }

    public static Theme Of(OwnTheme t) => Make(t.Id, t.Name, t.Accent, t.Back);

    /// <summary>The theme that the settings ask for.</summary>
    public static Theme Of(Config c) => c.Theme == Config.WindowsTheme ? FollowWindows.Now() : c.OwnThemes.FirstOrDefault(t => t.Id == c.Theme) is { } own ? Of(own) : Themes.Find(c.Theme);
}

/// <summary>The dark or light theme as Windows has it, with the accent color of Windows.</summary>
static class FollowWindows
{
    public const string Name = "Follow Windows";
    /// <summary>What Windows says now. A test can say something else.</summary>
    internal static Func<(bool Light, Color Accent)>? Instead;

    static (bool, Color) Ask()
    {
        if (Instead != null) return Instead();
        var c = Application.Current?.PlatformSettings?.GetColorValues();
        return c == null ? (false, Color.Parse(Themes.All[0].Accent)) : (c.ThemeVariant == PlatformThemeVariant.Light, c.AccentColor1);
    }

    public static Theme Now()
    {
        var (light, accent) = Ask();
        var usual = Themes.All.First(t => t.Id == (light ? "light" : "dark"));
        var made = ThemeMaker.Make(Config.WindowsTheme, Name, $"#{accent.R:X2}{accent.G:X2}{accent.B:X2}", usual.Back);
        return usual with { Id = made.Id, Name = made.Name, Accent = made.Accent, Chosen = made.Chosen, Banner = made.Banner };
    }

    /// <summary>Changes the colors when Windows does. For the whole program, once.</summary>
    public static void Watch(Config config)
    {
        if (Application.Current?.PlatformSettings is { } s) s.ColorValuesChanged += (_, _) => Dispatcher.UIThread.Post(() => Changed(config));
    }

    internal static void Changed(Config config)
    {
        if (config.Theme == Config.WindowsTheme) Themes.Use(Now());
    }
}
