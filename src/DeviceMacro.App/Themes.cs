using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The colors of the windows. The pictures of devices and sounds have their own background, which only changes between dark and light.</summary>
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

    static readonly List<Action<Theme>> Others = [];
    /// <summary>Another theme is in use, and its brushes are ready.</summary>
    internal static event Action? Changed;

    /// <summary>For what is not one plain color. Is told the theme now and after each change, and never goes away, so only for what the app has once.</summary>
    internal static void Follow(Action<Theme> put)
    {
        Others.Add(put);
        put(Now);
    }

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
        foreach (var put in Others) put(theme);
        Changed?.Invoke();
        // New ones, because a changed palette is not noticed by what is on the screen already.
        var old = app.Styles.OfType<FluentTheme>().First();
        if (!app.Resources.MergedDictionaries.OfType<SameLooks>().Any()) app.Resources.MergedDictionaries.Add(new SameLooks(old));
        app.Styles[app.Styles.IndexOf(old)] = Styles(theme);
        app.RequestedThemeVariant = VariantOf(theme);
    }
}

/// <summary>How the app looks: the themes, those of the person's own, the size of texts and what moves. A click on a theme takes it into use at once.</summary>
sealed class ThemeSettings : ContentControl
{
    static readonly FilePickerFileType Kind = new("DeviceMacro theme") { Patterns = ["*.devicemacro-theme"] };
    readonly AppModel _model;
    readonly WrapPanel _list = new() { ItemSpacing = 12, LineSpacing = 12 };
    readonly ContentControl _own = new();
    readonly DispatcherTimer _later = new() { Interval = TimeSpan.FromMilliseconds(150) };

    public ThemeSettings(AppModel model)
    {
        _model = model;
        _later.Tick += (_, _) =>
        {
            _later.Stop();
            Use(model.Config.Theme);
            Load();
        };
        var open = Ui.Button("Open a theme file", () => _ = OpenFile(), "Brings a theme that somebody has saved to a file");
        var card = Ui.Card(Ui.Column(Ui.Heading("Theme"), Ui.Hint("Changes the colors of every window at once. A light theme has light pictures of keyboards and mice. Launchpads, Stream Decks and sounds stay dark."), _list,
            Ui.Row(Ui.Button("Make your own", New, "Choose the main color and the background, and the app works out the rest"), open), _own));
        var c = model.Config;
        var size = SettingCards.Choice("Text size", new[] { 90, 100, 110, 120, 130, 140, 150 }.Append(c.TextSize).Distinct().Order().Select(p => ($"{p} %", p)), c.TextSize, p =>
        {
            c.TextSize = p;
            TextZoom.Use(p);
            if (TopLevel.GetTopLevel(this) is Window w) TextZoom.Grow(w);
            model.SaveSoon();
        });
        var texts = Ui.Card(Ui.Column(Ui.Heading("Text size"), Ui.Field("In the whole app", size), Ui.Hint("Everything around the texts grows with them. A window that is too small for the size gets the biggest one that fits, so make the window bigger if nothing changes.")));
        var moving = SettingCards.Check("Moving colors behind the home page", !c.PlainHome, on =>
        {
            c.PlainHome = !on;
            model.Touch();
        });
        var fades = SettingCards.Check("Short fades and slides when menus, windows, devices and cards open", !c.NoMotion, on =>
        {
            c.NoMotion = !on;
            Motion.Use(c.NoMotion);
            moving.IsEnabled = on;
            model.Touch();
        });
        moving.IsEnabled = !c.NoMotion;
        var motion = Ui.Card(Ui.Column(Ui.Heading("Movement"), fades, moving,
            Ui.Hint("Without the fades nothing moves by itself. They are off also when Windows is set to show no animation effects. The colors of the home page rest while another program or window is in use.")));
        Load();
        Content = SettingCards.Of(card, texts, motion);
    }

    void Load()
    {
        var c = _model.Config;
        _list.Children.Clear();
        foreach (var t in Themes.All.Append(FollowWindows.Now()).Concat(c.OwnThemes.Select(ThemeMaker.Of)))
        {
            var choice = new RadioButton { Content = t.Name, MaxWidth = 164, GroupName = "Theme", IsChecked = t.Id == Themes.Now.Id, Margin = new Thickness(2, 0, 0, 0) };
            choice.IsCheckedChanged += (_, _) =>
            {
                if (choice.IsChecked != true || t.Id == Themes.Now.Id) return;
                c.Theme = t.Id;
                Use(t.Id);
                _model.Touch();
                ShowOwn();
            };
            AutomationProperties.SetName(choice, t.Name);
            if (t.Id == Config.WindowsTheme) ToolTip.SetTip(choice, "Dark or light as Windows is now, with the accent color of Windows");
            var picture = Picture(t);
            // The picture is a bigger place to click.
            picture.PointerPressed += (_, _) => choice.IsChecked = true;
            _list.Children.Add(new StackPanel { Spacing = 6, Children = { picture, choice } });
        }
        if (_own.Content == null) ShowOwn();
    }

    void Use(string? id)
    {
        _model.Config.Theme = id;
        Themes.Use(ThemeMaker.Of(_model.Config));
    }

    void Add(OwnTheme t)
    {
        _model.Config.OwnThemes.Add(t);
        Use(t.Id);
        _model.Touch();
        _own.Content = null;
        Load();
    }

    void New()
    {
        int n = 1;
        string name;
        do name = n++ == 1 ? "My theme" : $"My theme {n - 1}"; while (_model.Config.OwnThemes.Any(t => t.Name == name));
        Add(new() { Id = OwnTheme.NewId(), Name = name, Accent = Themes.Now.Accent, Back = Themes.Now.Back });
    }

    /// <summary>The choices of the person's own theme, when one is in use.</summary>
    void ShowOwn()
    {
        if (_model.Config.OwnThemes.FirstOrDefault(t => t.Id == _model.Config.Theme) is not { } own)
        {
            _own.Content = null;
            return;
        }
        // Dragging in the colors changes them many times in a second.
        void Later()
        {
            _model.SaveSoon();
            _later.Stop();
            _later.Start();
        }
        var name = new TextBox { Text = own.Name, Width = 200, MaxLength = 40 };
        AutomationProperties.SetName(name, "Name of the theme");
        name.TextChanged += (_, _) =>
        {
            if (name.Text == own.Name || string.IsNullOrWhiteSpace(name.Text)) return;
            own.Name = name.Text.Trim();
            Later();
        };
        ColorPicker Pick(string what, string now, Action<string> set)
        {
            var pick = Ui.PickColor(now, hex => { set(hex); Later(); });
            AutomationProperties.SetName(pick, what);
            return pick;
        }
        var delete = new Button { Content = "Delete" };
        delete.Click += (_, _) => Ui.Confirm(delete, $"Delete the theme \"{own.Name}\"?", "Delete", () =>
        {
            _later.Stop();
            _model.Config.OwnThemes.Remove(own);
            Use(null);
            _model.Touch();
            _own.Content = null;
            Load();
        });
        var fields = Ui.Row(Ui.Field("Name", name), Ui.Field("Main color", Pick("Main color", own.Accent, h => own.Accent = h)), Ui.Field("Background", Pick("Background", own.Back, h => own.Back = h)));
        fields.Spacing = 16;
        _own.Content = Ui.Frame("Your own theme", Ui.Panel, fields, Ui.Row(Ui.Button("Save to a file", () => _ = SaveFile(own), "For a friend, or for another computer"), delete),
            Ui.Hint("The other colors are worked out from these two, so that all texts can be read. A background of middle brightness is therefore made a little darker or lighter."));
    }

    async Task SaveFile(OwnTheme own)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        string name = string.Concat(own.Name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '-' : ch));
        var file = await top.StorageProvider.SaveFilePickerAsync(new() { Title = "Save the theme", SuggestedFileName = name, DefaultExtension = "devicemacro-theme", FileTypeChoices = [Kind] });
        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            await File.WriteAllTextAsync(path, own.ToFile());
            _model.Say($"The theme was saved to {path}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _model.Say($"The theme could not be saved: {e.Message}"); }
    }

    async Task OpenFile()
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        if (await top.StorageProvider.OpenFilePickerAsync(new() { Title = "Open a theme", FileTypeFilter = [Kind] }) is [var f, ..] && f.TryGetLocalPath() is { } path) await Open(path);
    }

    internal async Task Open(string path)
    {
        try
        {
            if (new FileInfo(path).Length > 100_000) throw new InvalidDataException("This file is not a theme of DeviceMacro.");
            Add(OwnTheme.FromFile(await File.ReadAllTextAsync(path)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { _model.Say($"The theme could not be opened: {e.Message}"); }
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
