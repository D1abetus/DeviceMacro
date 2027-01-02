using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using DeviceMacro.Core;

namespace DeviceMacro.App.Images;

/// <summary>Asks the size and the background of a new image, with ready sizes in groups.</summary>
public sealed class NewFileWindow : Dialog
{
    const string Favorites = "Favorites";
    static string? _lastGroup;
    static string _lastBack = "white";
    readonly AppModel _model;
    static (int Width, int Height) _last = (1920, 1080);

    readonly NumericUpDown _wide, _high;
    readonly TextBlock _wrong = Ui.Hint(""), _from = Ui.Hint("The size of the copied image");
    readonly (int Width, int Height)? _copied;
    readonly StackPanel _list = new() { Spacing = 4 };
    readonly Border _shape = new() { Background = Ui.Well, BorderBrush = Ui.Edge, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    public (int Width, int Height) Size { get; private set; } = _last;
    /// <summary>Which background: white, none, black or color.</summary>
    public string Back { get; private set; } = _lastBack;
    public bool OwnWindow { get; private set; }

    /// <param name="copied">The size of the image on the clipboard. It is ready in the fields.</param>
    public NewFileWindow(AppModel model, (int Width, int Height)? copied = null) : base("New image", ok: "Make")
    {
        _model = model;
        if ((_copied = copied) is { } size) Size = size;
        NumericUpDown Side(string name, int now, Action<int> set)
        {
            var n = Ui.Number(now, 1, ImageDoc.MostSide, 1, v => { set(v); ShowSize(); });
            AutomationProperties.SetName(n, name);
            (n.Width, n.HorizontalAlignment) = (130, HorizontalAlignment.Left);
            return n;
        }
        _wide = Side("Width", Size.Width, v => Size = (v, Size.Height));
        _high = Side("Height", Size.Height, v => Size = (Size.Width, v));
        var turn = ClipTools.Tool("Turn", ImageTools.Swap, "Changes the width and the height with each other", () => Set(Size.Height, Size.Width));
        _wrong.Foreground = Ui.Warning;

        var groups = new ListBox { Width = 190, Height = 470, Background = Ui.Well, CornerRadius = new CornerRadius(6), ItemsSource = ImageSizes.All.Select(g => g.Name).Prepend(Favorites).ToArray() };
        AutomationProperties.SetName(groups, "Groups of sizes");
        groups.SelectionChanged += (_, _) => { if (groups.SelectedItem is string name) ShowGroup(name); };
        // Without any favorites the first ready sizes show.
        groups.SelectedItem = _lastGroup ?? (Stars().Any() ? Favorites : ImageSizes.All[0].Name);

        var side = Ui.Column(new Border { Width = 230, Height = 150, Child = _shape }, Ui.Row(Ui.Field("Width in pixels", _wide), new Border { Padding = new Thickness(0, 18, 0, 0), Child = turn }), Ui.Field("Height in pixels", _high), _from,
            Ui.Field("Background", Ui.Choice([("White", "white"), ("See-through", "none"), ("Black", "black"), ("The chosen color", "color")], Back, v => { Back = v; ShowSize(); })),
            Ui.Field("Open in", Ui.Choice([("A new tab", false), ("A new window", true)], false, v => OwnWindow = v)), _wrong);
        side.Width = 230;
        SetBody(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { groups, new ScrollViewer { Width = 320, Height = 470, Content = _list }, side } });
        ShowSize();
        Opened += (_, _) => _wide.Focus();
    }

    void Set(int w, int h)
    {
        _wide.Value = w;
        _high.Value = h;
    }

    void ShowGroup(string name)
    {
        _lastGroup = name;
        _list.Children.Clear();
        var all = name == Favorites ? Stars().ToList() : [.. ImageSizes.All.First(g => g.Name == name).Sizes.Select(s => (name, s))];
        if (all.Count == 0) _list.Children.Add(Ui.Hint("Click the star of a size in the other groups, and it shows here."));
        foreach (var (group, s) in all)
        {
            double scale = 30.0 / Math.Max(s.Width, s.Height);
            var shape = new Border { Width = 34, Height = 34, Child = new Border { Width = Math.Max(3, s.Width * scale), Height = Math.Max(3, s.Height * scale), BorderBrush = Ui.Outline, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            var b = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 5, 44, 5), Tag = (s.Width, s.Height), Content = Ui.Row(shape, new StackPanel { Children = { new TextBlock { Text = s.Name }, Small(name == Favorites ? $"{s.Width} x {s.Height}  ·  {group}" : $"{s.Width} x {s.Height}") } }) };
            AutomationProperties.SetName(b, s.Name);
            b.Click += (_, _) => Set(s.Width, s.Height);
            b.DoubleTapped += (_, _) => { if (Accept()) Close(true); };
            // The star is on the button of the size.
            _list.Children.Add(new Panel { Margin = new Thickness(0, 0, 14, 0), Children = { b, Star(group, s, () => ShowGroup(name)) } });
        }
        ShowSize();
    }

    /// <summary>The sizes with a star, in the order in which they got it.</summary>
    IEnumerable<(string Group, ImageSizes.Size Size)> Stars() => _model.Config.ImageSizes.SelectMany(id => ImageSizes.All.SelectMany(g => g.Sizes.Where(s => Id(g.Name, s) == id).Select(s => (g.Name, s))));
    static string Id(string group, ImageSizes.Size s) => $"{group}: {s.Name}";

    Button Star(string group, ImageSizes.Size s, Action changed)
    {
        string id = Id(group, s);
        bool on = _model.Config.ImageSizes.Contains(id);
        var b = new Button
        {
            Width = 40, Padding = default, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Background = Brushes.Transparent,
            Content = new Avalonia.Controls.Shapes.Path { Data = FolderLooks.Star, Width = 18, Height = 18, Stretch = Stretch.Uniform, StrokeThickness = 1.5, Stroke = on ? Gold : Ui.Muted, Fill = on ? Gold : null }
        };
        AutomationProperties.SetName(b, "Star " + id);
        ToolTip.SetTip(b, on ? "Takes it away from Favorites" : "Adds it to Favorites");
        b.Click += (_, _) =>
        {
            if (!_model.Config.ImageSizes.Remove(id)) _model.Config.ImageSizes.Add(id);
            _model.Touch();
            changed();
        };
        return b;
    }
    static readonly IBrush Gold = new SolidColorBrush(Color.Parse("#F2B134"));

    static TextBlock Small(string text) => new() { Text = text, Foreground = Ui.Muted, FontSize = 12 };

    void ShowSize()
    {
        foreach (var b in _list.Children.OfType<Panel>().SelectMany(r => r.Children.OfType<Button>()).Where(b => b.Tag != null))
            if (b.Tag is (int w, int h) && (w, h) == Size) b.Background = Ui.Chosen;
            else b.ClearValue(BackgroundProperty);
        double scale = Math.Min(220.0 / Size.Width, 140.0 / Size.Height);
        (_shape.Width, _shape.Height) = (Math.Max(2, Size.Width * scale), Math.Max(2, Size.Height * scale));
        _shape.Background = Back switch { "white" => Brushes.White, "black" => Brushes.Black, "color" => Ui.Accent, _ => Brushes.Transparent };
        _wrong.Text = "";
        _from.IsVisible = Size == _copied;
    }

    protected override bool Accept()
    {
        try { ImageDoc.Check(Size.Width, Size.Height); }
        catch (InvalidOperationException e)
        {
            _wrong.Text = e.Message;
            return false;
        }
        // The next one without a copied image begins with the size that was chosen by hand.
        if (Size != _copied) _last = Size;
        _lastBack = Back;
        return true;
    }
}

/// <summary>Asks what to do with an image that is pasted or dropped while another one is open.</summary>
public sealed class AddImageWindow : Dialog
{
    public ImageAdd Choice { get; private set; } = ImageAdd.Ask;
    public bool OwnWindow { get; private set; }
    /// <summary>The same is done from now on without asking.</summary>
    public bool Always { get; private set; }

    /// <param name="first">The image, or the first of them.</param>
    /// <param name="fits">It is not bigger than the one that is open.</param>
    internal AddImageWindow(string title, Bitmap first, string about, bool fits) : base(title)
    {
        Ends.Children.Remove(OkButton);
        Button Row(string name, string tells, string shape, ImageAdd choice, bool window = false)
        {
            var text = new StackPanel { Spacing = 2, Width = 330, Children = { new TextBlock { Text = name, FontSize = 15, FontWeight = FontWeight.SemiBold }, Ui.Hint(tells) } };
            var b = new Button
            {
                Padding = new Thickness(12, 9), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Content = Ui.Row(new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(shape), Width = 24, Height = 24, Stretch = Stretch.Uniform, Stroke = Ui.Accent, StrokeThickness = 1.5, Margin = new Thickness(0, 0, 8, 0) }, text)
            };
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) =>
            {
                (Choice, OwnWindow) = (choice, window);
                Close(true);
            };
            return b;
        }
        var tab = Row("New tab", "Opens it beside the image that is open.", "M2,6 H8 V3 H14 V6 H18 V17 H2 Z M11,9 V14 M8.5,11.5 H13.5", ImageAdd.Tab);
        tab.IsDefault = true;
        tab.Background = Ui.Chosen;
        var always = new CheckBox { Content = "Do the same from now on without asking" };
        ToolTip.SetTip(always, "You can change it in Edit > Settings and shortcuts");
        always.IsCheckedChanged += (_, _) => Always = always.IsChecked == true;
        var rows = Ui.Column(tab, Row("Expand canvas", fits ? "Adds it to this image as a layer. It fits, so the canvas stays as it is." : "Adds it to this image as a layer, and makes the canvas bigger so that all of it fits.", "M2,7 H13 V18 H2 Z M10,10 L18,2 M12.5,2 H18 V7.5", ImageAdd.Expand),
            Row("Keep canvas size", fits ? "Adds it to this image as a layer." : "Adds it to this image as a layer in its own size. Move it so that the part you want is on the canvas.", "M2,2 H18 V18 H2 Z M6,6 H14 V14 H6 Z", ImageAdd.Keep),
            Row("New window", "Opens it in an ImageMacro of its own.", ImageTools.Window, ImageAdd.Tab, true), always);
        rows.Spacing = 6;
        var picture = new Border { Width = 170, Height = 150, Background = Ui.Well, CornerRadius = new CornerRadius(6), Padding = new Thickness(8), Child = new Avalonia.Controls.Image { Source = first, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly } };
        var what = Ui.Hint(about);
        what.Width = 170;
        var left = Ui.Column(picture, what);
        SetBody(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 18, Children = { left, rows } });
        Opened += (_, _) => tab.Focus();
    }
}

/// <summary>The keys of a shortcut of ImageMacro as they are kept in the settings, such as Ctrl+Shift+N.</summary>
static class ImageKeys
{
    public static string Text(Key key, KeyModifiers with)
    {
        // The number pad does the same as the keys above the letters.
        if (key is >= Key.NumPad0 and <= Key.NumPad9) key = Key.D0 + (key - Key.NumPad0);
        else if (key == Key.Add) key = Key.OemPlus;
        else if (key == Key.Subtract) key = Key.OemMinus;
        string text = key.ToString();
        foreach (var (m, name) in new[] { (KeyModifiers.Meta, "Win"), (KeyModifiers.Alt, "Alt"), (KeyModifiers.Shift, "Shift"), (KeyModifiers.Control, "Ctrl") })
            if (with.HasFlag(m)) text = $"{name}+{text}";
        return text;
    }

    public static bool OnlyModifier(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.None or Key.DeadCharProcessed or Key.ImeProcessed or Key.System;

    /// <summary>For the menus. Null when there are none.</summary>
    public static KeyGesture? Gesture(string text)
    {
        if (text.Length == 0) return null;
        try { return KeyGesture.Parse(text); }
        catch (Exception e) when (e is ArgumentException or FormatException) { return null; }
    }

    /// <summary>As the person reads them.</summary>
    public static string Show(string text)
    {
        int last = text.LastIndexOf('+') + 1;
        string key = text[last..];
        return text[..last] + (key switch
        {
            "OemPlus" => "+", "OemMinus" => "-", "OemComma" => ",", "OemPeriod" => ".", "OemOpenBrackets" => "[", "OemCloseBrackets" => "]", "Back" => "Backspace", "Return" => "Enter", "Next" => "Page Down", "Prior" => "Page Up",
            _ => key is ['D', >= '0' and <= '9'] ? key[1..] : key
        });
    }
}

/// <summary>Something in ImageMacro or VideoMacro that can have a shortcut.</summary>
sealed class ImageCommand(string name, string usual, Action act, Func<bool> on)
{
    /// <summary>Also its name in the settings file, so it must not change.</summary>
    public string Name { get; } = name;
    public string Group { get; set; } = "Other";
    /// <summary>The keys that it has until the person changes them.</summary>
    public string Usual { get; } = usual;
    public Action Act { get; } = act;
    /// <summary>It can be done now.</summary>
    public Func<bool> On { get; } = on;

    /// <summary>Where the settings have the keys that were changed.</summary>
    public Func<Config, Dictionary<string, string>> Store { get; init; } = c => c.ImageKeys;

    public string Id => $"{Group}: {Name}";
    public string Keys(Config c) => Store(c).GetValueOrDefault(Id, Usual);
    public void Set(Config c, string keys)
    {
        if (keys == Usual) Store(c).Remove(Id);
        else Store(c)[Id] = keys;
    }
}

/// <summary>The shortcuts of everything in ImageMacro or VideoMacro, for its own settings and those of the home page. Changes are kept as they are made.</summary>
public sealed class ImageKeysPanel : UserControl
{
    readonly AppModel _model;
    readonly IReadOnlyList<ImageCommand> _all;
    readonly StackPanel _rows = new() { Spacing = 3, Margin = new Thickness(0, 0, 14, 0) };
    readonly TextBlock _note = Ui.Hint("");
    ImageCommand? _listens;
    /// <summary>A shortcut that is chosen here must not run what it is for.</summary>
    IDisposable? _aside;
    string _search = "", _shown = "";

    readonly string _part;
    readonly Func<Key, KeyModifiers, bool> _fixed;

    /// <param name="isFixed">The keys that can't be chosen. Null is those of ImageMacro.</param>
    internal ImageKeysPanel(AppModel model, IReadOnlyList<ImageCommand> all, string part = "ImageMacro", Func<Key, KeyModifiers, bool>? isFixed = null)
    {
        (_model, _all, _part, _fixed) = (model, all, part, isFixed ?? ImagePart.Fixed);
        var search = Ui.Input("", "Search", v => { _search = v; Stop(); });
        AutomationProperties.SetName(search, "Search");
        search.Width = 250;
        var usual = Ui.Button("All back to the usual ones", () =>
        {
            all[0].Store(model.Config).Clear();
            model.Touch();
            _note.Text = "All shortcuts are as they were at first.";
            Stop();
        });
        _note.MinHeight = 20;
        Content = new DockPanel { Children = { At(Ui.Row(search, usual), Dock.Top), At(_note, Dock.Top), new ScrollViewer { Content = _rows } } };
        _note.Margin = new Thickness(0, 8);
        Load();
        AttachedToVisualTree += (_, _) => { model.Changed += Follow; Avalonia.Threading.Dispatcher.UIThread.Post(Follow); };
        DetachedFromVisualTree += (_, _) =>
        {
            model.Changed -= Follow;
            // The rows can't be changed while they are being taken off the screen.
            EndWait();
            Avalonia.Threading.Dispatcher.UIThread.Post(Load);
        };
    }

    string AllKeys() => string.Join("\n", _all.Select(c => c.Keys(_model.Config)));

    /// <summary>They can be changed in another window too.</summary>
    void Follow() { if (_shown != AllKeys()) Load(); }

    static Control At(Control c, Dock side)
    {
        DockPanel.SetDock(c, side);
        return c;
    }

    /// <summary>No longer waits for the new keys.</summary>
    public void StopCapture() { if (_listens != null) Stop(); }

    void Stop()
    {
        EndWait();
        Load();
    }

    void EndWait()
    {
        _listens = null;
        _aside?.Dispose();
        _aside = null;
    }

    void Load()
    {
        _shown = AllKeys();
        _rows.Children.Clear();
        foreach (var group in _all.Where(c => _search.Length == 0 || c.Name.Contains(_search, StringComparison.OrdinalIgnoreCase) || ImageKeys.Show(c.Keys(_model.Config)).Contains(_search, StringComparison.OrdinalIgnoreCase)).GroupBy(c => c.Group))
        {
            var head = Ui.Heading(group.Key);
            head.Margin = new Thickness(0, 8, 0, 2);
            _rows.Children.Add(head);
            foreach (var c in group)
            {
                string now = c.Keys(_model.Config);
                bool listens = c == _listens;
                var set = Ui.Button(listens ? "Press the keys" : now.Length == 0 ? "None" : ImageKeys.Show(now), () =>
                {
                    Stop();
                    _note.Text = listens ? "" : $"Press the new keys for {c.Name}. Esc leaves them as they are.";
                    if (listens) return;
                    _listens = c;
                    _aside = _model.Recorder.StepAside();
                    Load();
                }, "Click and press the new keys");
                AutomationProperties.SetName(set, c.Name + " keys");
                (set.Width, set.HorizontalContentAlignment) = (170, HorizontalAlignment.Center);
                if (listens) set.Background = Ui.Chosen;
                var none = ClipTools.Tool("Take away", ImageTools.Cross, c.Name + " has no shortcut then", () => Set(c, ""));
                none.IsEnabled = now.Length > 0;
                var back = ClipTools.Tool("The usual one", ClipTools.Undo, c.Usual.Length == 0 ? "None" : ImageKeys.Show(c.Usual), () => Set(c, c.Usual));
                back.IsEnabled = now != c.Usual;
                var row = new DockPanel { Children = { At(Ui.Row(set, none, back), Dock.Right), new TextBlock { Text = c.Name, VerticalAlignment = VerticalAlignment.Center } } };
                _rows.Children.Add(row);
            }
        }
        if (_rows.Children.Count == 0) _rows.Children.Add(Ui.Hint("Nothing has that name."));
    }

    void Set(ImageCommand c, string keys)
    {
        var others = keys.Length == 0 ? [] : _all.Where(o => o != c && o.Keys(_model.Config) == keys).ToList();
        foreach (var o in others) o.Set(_model.Config, "");
        c.Set(_model.Config, keys);
        _model.Touch();
        _note.Text = others.Count > 0 ? $"{ImageKeys.Show(keys)} was the shortcut of {string.Join(", ", others.Select(o => o.Name))}, which has none now." : "";
        Stop();
    }

    /// <summary>Called before any control sees the key.</summary>
    public void OnKey(KeyEventArgs e, bool down)
    {
        if (_listens is not { } c) return;
        e.Handled = true;
        if (!down || ImageKeys.OnlyModifier(e.Key)) return;
        if (e.Key == Key.Escape)
        {
            _note.Text = "";
            Stop();
        }
        else if (_fixed(e.Key, e.KeyModifiers)) _note.Text = $"{ImageKeys.Show(ImageKeys.Text(e.Key, e.KeyModifiers))} has a use of its own in {_part}. Press other keys.";
        else Set(c, ImageKeys.Text(e.Key, e.KeyModifiers));
    }
}

/// <summary>The shortcuts that capture the screen in every program.</summary>
public sealed class ScreenKeys : UserControl
{
    public ScreenKeys(AppModel model)
    {
        var rows = Ui.Column(Ui.Hint("These work in every program and game while DeviceMacro is running. The picture is copied too, so you can paste it at once. What else is done with it is chosen in the settings of ImageMacro."));
        foreach (var use in Shortcuts.OfScreen) rows.Children.Add(Ui.Field(Shortcuts.NameOf(use), new ShortcutRow(model, use)));
        var snipping = Ui.Button("Use Win + Shift + S for a part of the screen", () => _ = Take(), "ImageMacro opens instead of Windows' Snipping Tool, as long as DeviceMacro is running");
        rows.Children.Add(snipping);
        async Task Take()
        {
            List<string> keys = [.. Shortcuts.Snipping];
            if (await Shortcuts.MakeRoom(model.Config, this, keys, model.Config.ScreenPartKeys) is not { } room) return;
            room();
            model.Config.ScreenPartKeys = keys;
            model.Touch();
        }
        void Show() => snipping.IsVisible = HotKeys.Parse(model.Config.ScreenPartKeys) != HotKeys.Parse(Shortcuts.Snipping);
        Show();
        Content = rows;
        AttachedToVisualTree += (_, _) => { model.Changed += Show; Show(); };
        DetachedFromVisualTree += (_, _) => model.Changed -= Show;
    }
}

/// <summary>The settings of ImageMacro. Changes are kept as they are made.</summary>
public sealed class ImageSettingsWindow : Dialog
{
    readonly ImageKeysPanel _keys;

    internal ImageSettingsWindow(AppModel model, IReadOnlyList<ImageCommand> all) : base("ImageMacro settings", false, "Close")
    {
        OkButton.IsDefault = false;
        _keys = new ImageKeysPanel(model, all);
        var adds = Ui.Choice([("Ask each time", ImageAdd.Ask), ("Open in a new tab", ImageAdd.Tab), ("Add, and expand the canvas", ImageAdd.Expand), ("Add, and keep the canvas size", ImageAdd.Keep)], model.Config.ImageAdd, v => { model.Config.ImageAdd = v; model.Touch(); });
        adds.MinWidth = 300;
        AutomationProperties.SetName(adds, "When an image is pasted or dropped");
        var closes = Ui.Choice([("Ask each time", ImageClose.Ask), ("Save", ImageClose.Save), ("Save as", ImageClose.SaveAs), ("Don't save", ImageClose.Discard)], model.Config.ImageClose, v => { model.Config.ImageClose = v; model.Touch(); });
        closes.MinWidth = 300;
        AutomationProperties.SetName(closes, "When an image that is not saved is closed");
        var general = Ui.Column(Folder(model, "Save in this folder", () => ImagePlaces.Folder(model.Config), v => model.Config.ImageFolder = v),
            Ui.Field("File type", Kind(model, "File type", ImagePlaces.Ending(model.Config), v => model.Config.ImageEnding = v!, null)), Ui.Hint("Save as begins with these. An image with many layers is still offered as an ImageMacro file, which keeps the layers."),
            Ui.Field("When an image that is not saved is closed", closes), Ui.Hint("Save uses the image's own file. A new image goes to the folder above without a question."),
            Ui.Field("When an image is pasted or dropped and another one is open", adds), Ui.Hint("When nothing is open, it always opens by itself."));
        static TabItem Tab(string name, Control body) => new() { Header = name, FontSize = 16, Content = new ContentControl { Content = body, FontSize = 14 } };
        SetBody(new TabControl { Width = 600, Height = 560, Padding = new Thickness(0, 14, 0, 0), Items = { Tab("Shortcuts", _keys), Tab("Screenshots", Shots(model)), Tab("General", general) } });
    }

    /// <summary>What a capture of the screen does, and its shortcuts.</summary>
    static ScrollViewer Shots(AppModel model)
    {
        var c = model.Config;
        var parts = new ContentControl();
        void Show()
        {
            var after = Ui.Choice([("Save file", ShotAfter.Save), ("Open ImageMacro", ShotAfter.Open), ("Save file and open ImageMacro", ShotAfter.SaveAndOpen)], c.ShotAfter, v => { c.ShotAfter = v; model.Touch(); Show(); });
            after.MinWidth = 300;
            AutomationProperties.SetName(after, "After a screenshot");
            var all = Ui.Column(Ui.Field("After a screenshot", after));
            if (c.ShotAfter != ShotAfter.Open)
                all.Children.AddRange([Folder(model, "Save screenshots in this folder", () => ImagePlaces.ShotFolder(c), v => c.ShotFolder = v), Ui.Field("File type", Kind(model, "File type of screenshots", c.ShotEnding, v => c.ShotEnding = v, "Same as in General"))]);
            if (c.ShotAfter != ShotAfter.Save)
            {
                var small = new CheckBox { Content = "Open as minimized", IsChecked = c.ShotMinimized };
                small.IsCheckedChanged += (_, _) => { c.ShotMinimized = small.IsChecked == true; model.Touch(); };
                all.Children.AddRange([small, Ui.Hint("After a shortcut, the window waits on the taskbar and does not come in front of a game.")]);
            }
            all.Children.Add(Ui.Hint("This is for the shortcuts below and for the File menu. A screenshot step of a macro has settings of its own."));
            parts.Content = all;
        }
        Show();
        return new() { Content = new Border { Padding = new Thickness(0, 0, 16, 0), Child = Ui.Column(parts, Ui.Heading("Shortcuts"), new ScreenKeys(model)) } };
    }

    static ComboBox Kind(AppModel model, string name, string? now, Action<string?> set, string? same)
    {
        IEnumerable<(string, string?)> all = ImageFiles.Writes.Select(w => (w.Name, (string?)w.Ending));
        var box = Ui.Choice(same == null ? all : all.Prepend((same, null)), now, v => { set(v); model.Touch(); });
        box.MinWidth = 300;
        AutomationProperties.SetName(box, name);
        return box;
    }

    /// <summary>Shows a folder and lets the person choose another. Null given to <paramref name="set"/> is the usual one again.</summary>
    static Control Folder(AppModel model, string name, Func<string> now, Action<string?> set)
    {
        var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 340 };
        void Show() { text.Text = now(); ToolTip.SetTip(text, now()); }
        void Set(string? folder)
        {
            set(folder);
            model.Touch();
            Show();
        }
        var choose = Ui.Button("Choose…", async () =>
        {
            if (TopLevel.GetTopLevel(text) is { } top && await top.StorageProvider.OpenFolderPickerAsync(new() { Title = name }) is [var f, ..] && f.TryGetLocalPath() is { } path) Set(path);
        });
        // The folder of screenshots follows the other one until it is chosen.
        text.AttachedToVisualTree += (_, _) => Show();
        Show();
        return Ui.Field(name, Ui.Row(choose, Ui.Button("Usual folder", () => Set(null)), text));
    }

    protected override void OnKey(KeyEventArgs e, bool down) => _keys.OnKey(e, down);
}
