using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace DeviceMacro.App;

/// <summary>The colors of the windows. The pictures of devices and sounds have their own dark background and look the same in every theme.</summary>
/// <param name="Id">Is kept in the settings, so it must not change.</param>
/// <param name="Back">Behind everything.</param>
/// <param name="Edge">The left edge of the main window.</param>
/// <param name="Panel">Cards and small windows.</param>
/// <param name="Well">Lists and other places that are deeper than the rest.</param>
/// <param name="Border">Around the buttons on the left edge.</param>
/// <param name="Popup">Menus and lists that open. Null is the usual grey.</param>
public sealed record Theme(string Id, string Name, string Back, string Edge, string Panel, string Well, string Line, string Border, string Muted, string Chosen, string Banner, string Accent, string? Popup, bool Light = false);

public static class Themes
{
    public static readonly IReadOnlyList<Theme> All =
    [
        new("dark", "Dark", "#16181B", "#0C0D0F", "#1D2024", "#111316", "#282C32", "#4A5058", "#9AA3AD", "#27507A", "#1F3A56", "#3D9BE9", null),
        new("black", "Black", "#000000", "#000000", "#101114", "#08090A", "#212429", "#3C4148", "#9AA3AD", "#1F4870", "#16304A", "#3D9BE9", "#16181B"),
        new("light", "Light", "#F1F3F6", "#E1E5EA", "#FFFFFF", "#FFFFFF", "#DDE2E8", "#B4BCC6", "#5A636E", "#BBDAF7", "#D3E7FA", "#1B6FB8", "#FFFFFF", true),
        new("blue", "Blue", "#0E1A2B", "#081120", "#15253B", "#0A1422", "#20344F", "#3F587A", "#9DB0C8", "#1F5A94", "#1B4168", "#3D96E6", "#1A2C45"),
        new("purple", "Purple", "#1A1426", "#100B1A", "#251C36", "#130E1D", "#35294B", "#5A4A78", "#ADA2C2", "#553A8A", "#3F2D66", "#8B6CF0", "#2B2140"),
        new("green", "Green", "#101C17", "#09120E", "#182922", "#0B1511", "#243B31", "#456355", "#9DB5A9", "#1F6144", "#1B4A36", "#279F69", "#1C3028"),
        new("red", "Red", "#1F1315", "#140A0C", "#2C1B1E", "#170D0F", "#40282C", "#6B474C", "#BFA5A8", "#7A2D36", "#592630", "#DC5560", "#33201F")
    ];

    /// <summary>The one in use.</summary>
    public static Theme Now { get; private set; } = All[0];

    /// <summary>The first one, when the settings have a theme that this version does not know.</summary>
    public static Theme Find(string? id) => All.FirstOrDefault(t => t.Id == id) ?? All[0];

    // One brush for each use. A theme changes their colors, and everything drawn with them follows by itself.
    static readonly List<(SolidColorBrush Brush, Func<Theme, Color> Of)> Brushes = [];

    internal static IBrush Brush(Func<Theme, string> of) => Add(t => Color.Parse(of(t)));

    /// <summary>A color for signs and texts. It is darker in a light theme, so that it can be seen there.</summary>
    internal static IBrush Tone(string color)
    {
        var bright = Color.Parse(color);
        var dark = bright;
        while (Contrast(dark) < 4) dark = Color.FromRgb((byte)(dark.R * 0.95), (byte)(dark.G * 0.95), (byte)(dark.B * 0.95));
        return Add(t => t.Light ? dark : bright);
    }

    static IBrush Add(Func<Theme, Color> of)
    {
        var b = new SolidColorBrush(of(Now));
        Brushes.Add((b, of));
        return b;
    }

    /// <summary>How well a color stands out from white, 1 to 21.</summary>
    internal static double Contrast(Color c)
    {
        static double Part(byte v) => v / 255.0 is var s && s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        return 1.05 / (0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B) + 0.05);
    }

    static ColorPaletteResources Palette(Theme t)
    {
        var p = new ColorPaletteResources { Accent = Color.Parse(t.Accent), RegionColor = Color.Parse(t.Back) };
        if (t.Popup is { } popup) p.ChromeMediumLow = p.ChromeMedium = Color.Parse(popup);
        return p;
    }

    internal static ThemeVariant VariantOf(Theme theme) => theme.Light ? ThemeVariant.Light : ThemeVariant.Dark;

    /// <summary>The styles of Avalonia's own controls in the colors of the theme.</summary>
    internal static FluentTheme Styles(Theme theme) => new() { Palettes = { [VariantOf(theme)] = Palette(theme) } };

    /// <summary>
    /// Keeps the looks of Avalonia's controls from the styles that the app started with. Only the colors come from the newest ones.
    /// With new looks, a part that was opened before and is not on the screen now would crash the app when it is opened again.
    /// </summary>
    sealed class SameLooks(FluentTheme first) : ResourceProvider
    {
        public override bool HasResources => true;
        public override bool TryGetResource(object key, ThemeVariant? theme, out object? value)
        {
            value = null;
            // The looks are kept by the type of the control, and the colors by a name.
            return key is Type && first.TryGetResource(key, theme, out value);
        }
    }

    /// <summary>Changes every open window at once.</summary>
    public static void Use(Theme theme)
    {
        if (theme == Now || Application.Current is not { } app) return;
        Now = theme;
        foreach (var (brush, of) in Brushes) brush.Color = of(theme);
        // New ones, because a changed palette is not noticed by what is on the screen already.
        var old = app.Styles.OfType<FluentTheme>().First();
        if (!app.Resources.MergedDictionaries.OfType<SameLooks>().Any()) app.Resources.MergedDictionaries.Add(new SameLooks(old));
        app.Styles[app.Styles.IndexOf(old)] = Styles(theme);
        app.RequestedThemeVariant = VariantOf(theme);
    }
}

/// <summary>The themes on the home page's settings. A click takes one into use at once.</summary>
sealed class ThemeSettings : ContentControl
{
    public ThemeSettings(AppModel model)
    {
        var list = new WrapPanel { ItemSpacing = 12, LineSpacing = 12 };
        foreach (var t in Themes.All)
        {
            var choice = new RadioButton { Content = t.Name, GroupName = "Theme", IsChecked = t == Themes.Now, Margin = new Thickness(2, 0, 0, 0) };
            choice.IsCheckedChanged += (_, _) =>
            {
                if (choice.IsChecked != true || t == Themes.Now) return;
                Themes.Use(t);
                model.Config.Theme = t.Id;
                model.Touch();
            };
            AutomationProperties.SetName(choice, t.Name);
            var picture = Picture(t);
            // The picture is a bigger place to click.
            picture.PointerPressed += (_, _) => choice.IsChecked = true;
            list.Children.Add(new StackPanel { Spacing = 6, Children = { picture, choice } });
        }
        var card = Ui.Card(Ui.Column(Ui.Heading("Theme"), Ui.Hint("Changes the colors of every window at once. The pictures of your devices and sounds stay dark."), list));
        var moving = new CheckBox { Content = "Moving colors behind the home page", IsChecked = !model.Config.PlainHome };
        moving.IsCheckedChanged += (_, _) =>
        {
            model.Config.PlainHome = moving.IsChecked != true;
            model.Touch();
        };
        var home = Ui.Card(Ui.Column(Ui.Heading("Home page"), moving, Ui.Hint("The colors of the theme move slowly. They rest while another program or window is in use.")));
        Content = new StackPanel { Spacing = 14, Width = 760, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { card, home } };
    }

    /// <summary>The main window in small, in the colors of the theme.</summary>
    static Border Picture(Theme t)
    {
        static IBrush Paint(string color) => new SolidColorBrush(Color.Parse(color));
        static Border Bar(string color, double width, double height) => new() { Background = Paint(color), Width = width, Height = height, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
        var edge = new Border
        {
            Width = 34, Background = Paint(t.Edge), Padding = new Thickness(5, 8),
            Child = new StackPanel { Spacing = 5, Children = { Bar(t.Accent, 24, 11), Bar(t.Panel, 24, 11), Bar(t.Panel, 24, 11) } }
        };
        DockPanel.SetDock(edge, Dock.Left);
        var card = new Border
        {
            Background = Paint(t.Panel), CornerRadius = new CornerRadius(4), Margin = new Thickness(9), Padding = new Thickness(9),
            Child = new StackPanel { Spacing = 7, Children = { Bar(t.Light ? "#000000" : "#FFFFFF", 58, 6), Bar(t.Muted, 84, 5), Bar(t.Muted, 70, 5), Bar(t.Accent, 34, 11) } }
        };
        return new Border
        {
            Width = 164, Height = 92, Background = Paint(t.Back), BorderBrush = Ui.Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), ClipToBounds = true,
            Child = new DockPanel { Children = { edge, card } }
        };
    }
}
