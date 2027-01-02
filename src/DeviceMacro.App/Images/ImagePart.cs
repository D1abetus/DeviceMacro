using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <summary>ImageMacro: edits images and screenshots.</summary>
public sealed partial class ImagePart : AppPart
{
    readonly AppModel _model;
    readonly ImageView _view = new();
    readonly Menu _menu = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel _nothing = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly StartScreen _begin;
    readonly TextBlock _tell = Ui.Hint(""), _place = Ui.Hint("");
    readonly Dictionary<ImageTool, Button> _tools = [];
    readonly StackPanel _options = new() { Orientation = Orientation.Horizontal, Spacing = 12, MinHeight = 34 };
    readonly ContentControl _side = new() { Width = 272 };
    readonly StackPanel _layers = new() { Spacing = 4 };
    readonly Control _layerPanel;
    readonly ContentControl _layerSettings = new();
    readonly Button _undo, _redo, _zoom;
    readonly MenuItem _menuUndo, _menuRedo, _menuDeck;
    readonly List<Control> _needImage = [], _needSelection = [], _needMask = [], _needView = [];

    /// <summary>The size of the image and if it is saved, for the corner at the bottom.</summary>
    string _about = "";
    bool _busy, _inPanel;
    CancellationTokenSource? _job;
    /// <summary>What was copied here last. Its see-through parts would not always survive on the clipboard of Windows.</summary>
    static SKBitmap? _copied;

    public override string Title => "ImageMacro";
    public override PartIcon NewIcon() => new ImageIcon();
    protected override Page? Open => null;

    public ImageView View => _view;
    public ImageDoc? Image => _history?.Now;
    public string? OpenFile => _file;
    /// <summary>A file can be opened here now.</summary>
    public bool Free => !_busy && !_inPanel;
    public bool Busy => _busy;
    internal IReadOnlyList<ImageCommand> Commands => _commands;
    public string Told => _tell.Text ?? "";
    /// <summary>Choosing a layer or a part is not an edit.</summary>
    public bool Saved => Image == null || _tab!.Saved;

    /// <summary>An image goes to a window of its own, with everything that was done to it.</summary>
    internal event Action<ImageTab>? MovedOut;
    /// <summary>Another window was asked for, with an image in it or without.</summary>
    public event Action<(ImageDoc Doc, string Name, string? File)?>? NewWindow;
    /// <summary>What is open, for the title of the window.</summary>
    public event Action<string>? NameChanged;

    public ImagePart(AppModel model)
    {
        _model = model;
        _undo = ClipTools.Tool("Undo", ClipTools.Undo, "", () => Run(Undo));
        _redo = ClipTools.Tool("Redo", ClipTools.Redo, "", () => Run(Redo));
        (_keyTips[_undo], _keyTips[_redo]) = (("Undo", "Undo", "Takes back what was done last"), ("Redo", "Redo", "Does it again"));
        foreach (var t in ImageTools.All) _commands.Add(new(t.Name, t.Key == Key.None ? "" : t.Key.ToString(), () => Use(t.Tool), Ready) { Group = "Tools" });
        _menuUndo = Item("Undo", Undo, "Ctrl+Z");
        _menuRedo = Item("Redo", Redo, "Ctrl+Y");
        _menuDeck = Item("To a Stream Deck key…", AskDeck, null, "Puts the image, or the selected part, on a key");

        MenuItem Needs(MenuItem item, List<Control>? what = null)
        {
            (what ?? _needImage).Add(item);
            return item;
        }
        MenuItem Tool(ImageTool tool)
        {
            // It has its keys as a tool already.
            var item = Plain(ImageTools.Of(tool).Name, () => Use(tool), ImageTools.Of(tool).Tip);
            _keyItems[item] = _commands.First(c => c.Name == ImageTools.Of(tool).Name);
            return Needs(item);
        }

        foreach (var menu in new[]
        {
            Sub("File", Item("New window", Stay(() => NewWindow?.Invoke(null)), "Ctrl+Shift+N"), Item("New…", AskNew, "Ctrl+N", "An empty image in the size that you choose"), Item("Make a QR code or barcode…", AskQr, "Ctrl+Shift+Q", "Makes a QR code for a link, Wi-Fi, a contact and more, or a barcode"), Item("Make a GIF…", AskGif, "Ctrl+Alt+F", "A short animation of images, layers or a video, for a Stream Deck key or Discord"), Item("Read a QR code or barcode…", AskScan, "Ctrl+Shift+R", "Reads the codes of the open image, the screen or a file"), Item("Open…", () => _ = PickAndOpen(), "Ctrl+O"), Needs(Item("Close", Close, "Ctrl+W")), new Separator(),
                Needs(Item("Save", () => _ = Save(), "Ctrl+S", "Saves to the same file. A new image asks for a place.")), Needs(Item("Save as…", () => _ = SaveAs(), "Ctrl+Shift+S", "Saves as PNG, JPG, WebP or BMP, or as an ImageMacro file that keeps the layers")),
                Needs(Item("Export…", AskExport, "Ctrl+E", "Chooses the size and quality first, and shows how big the file will be")), new Separator(),
                Item("Capture a part of the screen", () => _ = Capture(false), "Ctrl+Shift+C"), Item("Capture the whole screen", () => _ = Capture(true)), Item("Capture while scrolling", () => _ = CaptureLong(), "Ctrl+Alt+C", "Draw the part that scrolls, such as a web page. It is scrolled to the end, and the pictures become one long image."), new Separator(),
                Needs(_menuDeck), Needs(Item("Make a macro that finds this", MakeMacro, null, "Makes a macro that looks for this image, or the selected part, on the screen and moves the mouse there")), new Separator(),
                Item("Convert files…", () => _ = AskConvert(), null, "Makes copies of many images in another format or size, without opening them here")),
            Sub("Edit", Needs(_menuUndo), Needs(_menuRedo), new Separator(), Needs(Item("Cut", () => _ = Copy(true), "Ctrl+X")), Needs(Item("Copy", CopyNow, "Ctrl+C", "Copies the selected part of the layer, or all of it")), Needs(Item("Copy everything", () => _ = CopyAll(), "Ctrl+Shift+X", "Copies all layers together")), Item("Paste", () => _ = Paste(), "Ctrl+V", "Asks whether the copied image opens in a tab or goes on this image"), Needs(Item("Delete", Delete, "Delete")), new Separator(),
                Needs(Item("Fill with the color", FillAll, null, "Fills the selection, or the whole layer")), new Separator(), Item("Settings and shortcuts…", Stay(ShowSettings), null, "Choose the keys for everything in ImageMacro, and what happens when you paste")),
            Sub("Select", Needs(Item("All", () => Select(Selection.All, "Select all"), "Ctrl+A")), Needs(Item("All layers", ChooseAllLayers, "Ctrl+Shift+A", "Chooses all layers, so that they are moved together. Ctrl+A does the same after a click on the list of layers.")), Needs(Item("None", () => Select((_, _) => null), "Ctrl+D"), _needSelection), Needs(Item("The other parts", () => Select((w, h) => Selection.Invert(Image!.Selected, w, h), "Select the other parts"), "Ctrl+I", "Selects what is not selected now")), Needs(Item("Soft edge…", AskFeather), _needSelection)),
            Sub("View", Needs(Item("Zoom in", Stay(() => _view.ZoomTo(_view.Zoomed * 1.25)), "Ctrl+OemPlus"), _needView), Needs(Item("Zoom out", Stay(() => _view.ZoomTo(_view.Zoomed / 1.25)), "Ctrl+OemMinus"), _needView), Needs(Item("Show all", Stay(_view.Fit), "Ctrl+D0"), _needView), Needs(Item("Real size", Stay(() => _view.ZoomTo(1)), "Ctrl+D1"), _needView), new Separator(),
                Switch("Rulers", c => c.ImageRulers, (c, on) => c.ImageRulers = on, "Ctrl+Alt+R", "At the top and the left edge. Drag a guide from them to the image, and back to take it away."), Switch("Grid", c => c.ImageGrid, (c, on) => c.ImageGrid = on, "Ctrl+Alt+G", "Lines on the image that are not in the ready file"), Needs(Item("Size of the grid…", AskGrid)),
                Switch("Stick to edges", c => c.ImageSnap, (c, on) => c.ImageSnap = on, "Ctrl+Alt+S", "What you move stops at the edges and the middles of the image and its layers, at guides and at the grid. Ctrl lets it go past them."), new Separator(),
                Needs(Item("Guides in the middle", () => Do("Add a guide", d => d with { Guides = [.. d.Guides.Union([new(true, d.Width / 2), new(false, d.Height / 2)])] }), null, "One across and one from top to bottom")), Needs(Item("Remove the guides", () => Do("Remove a guide", d => d.Guides.IsEmpty ? d : d with { Guides = [] })))),
            Sub("Image", Needs(Item("Crop to the selection", CropToSelection), _needSelection), Needs(Item("Trim the edges", () => Whole("Trim", ImageEdit.Trim), null, "Takes away the see-through or one-colored edges")), new Separator(),
                Needs(Item("Change the size…", AskResize, "Ctrl+R")), Needs(Item("Room around the image…", AskCanvas, null, "Makes the canvas bigger or smaller without changing what is on it")), new Separator(),
                Needs(Item("Turn right", () => Whole("Turn right", d => ImageEdit.Turn(d, true)))), Needs(Item("Turn left", () => Whole("Turn left", d => ImageEdit.Turn(d, false)))), Needs(Item("Turn by an angle…", AskRotate)),
                Needs(Item("Mirror sideways", () => Whole("Mirror", d => ImageEdit.Flip(d, true)))), Needs(Item("Mirror upside down", () => Whole("Mirror", d => ImageEdit.Flip(d, false)))), new Separator(), Needs(Item("Join all layers", () => Whole("Join all layers", d => d.Flatten(), true)))),
            Sub("Adjust", Needs(Item("Brightness and contrast…", AskLight)), Needs(Item("Colors…", AskColor, "Ctrl+U")), Needs(Item("Automatic light", AutoLight, null, "Spreads the light from black to white")), new Separator(), Needs(Item("Shadow, glow and border…", AskEffects, null, "What is around the chosen layer or text. It can be changed later.")), new Separator(),
                Needs(Item("Black and white", () => Change("Black and white", b => Pixel.Each(b, Adjust.Gray)))), Needs(Item("Sepia", () => Change("Sepia", b => Pixel.Each(b, Adjust.Sepia)))), Needs(Item("Invert the colors", () => Change("Invert the colors", b => Pixel.Each(b, Adjust.Invert)))), new Separator(),
                Needs(Item("Sharpen…", () => AskOne("Sharpen", "Strength", "%", 50, 1, 300, (b, v) => Pixel.Sharpen(b, v)))), Needs(Item("Blur…", () => AskOne("Blur", "Strength", "pixels", 6, 1, 100, (b, v) => Pixel.Blur(b, v)))),
                Needs(Item("Pixelate…", () => AskOne("Pixelate", "Squares", "pixels", 12, 2, 200, (b, v) => Pixel.Pixelate(b, v, b.Info.Rect)))), Needs(Item("Round corners…", () => AskOne("Round corners", "Roundness", "pixels", 24, 1, 1000, (b, v) => ImageEdit.Round(b, v))))),
            Sub("Advanced", Needs(Item("Find private information…", AskPrivate, "Ctrl+Alt+P", "Finds e-mail addresses, phone numbers and other private things, and suggests to hide them")), new Separator(),
                Needs(Item("Curves…", AskCurves, "Ctrl+M", "Light and colors with a curve")), Needs(Item("Levels…", AskLevels, "Ctrl+L", "Where black and white begin, and the middle between them")), new Separator(),
                Needs(Item("Remove the background…", AskBackground, null, "Finds the main thing in the image and hides the rest with a mask")), new Separator(),
                Needs(Item("Add a mask", AddMask, null, "Hides what is not selected, without deleting it. Without a selection the mask shows everything, and you paint on it.")), Needs(Item("Turn the mask around", () => ChangeMask("Turn the mask around", l => l with { Mask = Selection.Inverted(l.Mask!) })), _needMask), Needs(Item("Mask into the pixels", ApplyMask, null, "Deletes for good what the mask hides"), _needMask), Needs(Item("Delete the mask", () => ChangeMask("Delete the mask", l => l with { Mask = null })), _needMask), new Separator(),
                Tool(ImageTool.Clone), Tool(ImageTool.Heal))
        }) _menu.Items.Add(menu);
        // Or the next key would open the menu again.
        _menu.Closed += (_, _) => _view.Focus();

        var tools = new UniformGrid { Columns = 2, ColumnSpacing = 4, RowSpacing = 4, VerticalAlignment = VerticalAlignment.Top };
        foreach (var t in ImageTools.All)
        {
            var b = _tools[t.Tool] = ImageTools.ToolButton(t, () => Run(() => Use(t.Tool)));
            _keyTips[b] = (t.Name, t.Name, t.Tip);
            _needImage.Add(b);
            tools.Children.Add(b);
        }

        Button Top(string name, string shape, string tip, Action act, List<Control>? needs = null, string? id = null)
        {
            var b = ClipTools.Tool(name, shape, tip, () => Run(act));
            if (id != null) _keyTips[b] = (id, name, tip);
            needs?.Add(b);
            return b;
        }
        _zoom = new Button { MinWidth = 66, Height = 31, Padding = new Thickness(6, 0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(_zoom, "Zoom");
        ToolTip.SetTip(_zoom, "Shows the image in its real size, or all of it. Ctrl and the mouse wheel zoom too.");
        _zoom.Click += (_, _) => { if (Math.Abs(_view.Zoomed - 1) < 0.001) _view.Fit(); else _view.ZoomTo(1); };
        _needView.Add(_zoom);
        static StackPanel Near(params Control[] items)
        {
            var row = Ui.Row(items);
            row.Spacing = 4;
            return row;
        }
        var quick = Ui.Row(
            Near(Top("New", ImageTools.New, "An empty image", AskNew, null, "New…"), Top("Open", ImageTools.Open, "Opens an image from a file", () => _ = PickAndOpen(), null, "Open…"), Top("Save", ImageTools.Save, "Saves to the same file", () => _ = Save(), _needImage, "Save"), Top("Capture", ImageTools.Capture, "Draw the part of the screen to capture", () => _ = Capture(false), null, "Capture a part of the screen"), Top("QR code", ImageTools.Qr, "Makes a QR code or a barcode", AskQr, null, "Make a QR code or barcode…"), Top("Read a code", ImageTools.Scan, "Reads QR codes and barcodes from the open image, the screen or a file", AskScan, null, "Read a QR code or barcode…")),
            Near(Top("Cut", ClipTools.Cut, "Copies and deletes", () => _ = Copy(true), _needImage, "Cut"), Top("Copy", ClipTools.Copy, "Copies the selected part of the layer, or all of it", CopyNow, _needImage, "Copy"), Top("Paste", ClipTools.Paste, "Asks whether the copied image opens in a tab or goes on this image", () => _ = Paste(), null, "Paste"), _undo, _redo),
            Near(Top("Turn left", ImageTools.TurnLeft, "A quarter of a turn", () => Whole("Turn left", d => ImageEdit.Turn(d, false)), _needImage), Top("Turn right", ImageTools.TurnRight, "A quarter of a turn", () => Whole("Turn right", d => ImageEdit.Turn(d, true)), _needImage)),
            Near(Top("Zoom out", ClipTools.ZoomOut, "Ctrl and the mouse wheel do the same", Stay(() => _view.ZoomTo(_view.Zoomed / 1.25)), _needView, "Zoom out"), _zoom, Top("Zoom in", ClipTools.ZoomIn, "Ctrl and the mouse wheel do the same", Stay(() => _view.ZoomTo(_view.Zoomed * 1.25)), _needView, "Zoom in"), Top("Show all", ClipTools.ZoomAll, "Fits the image to the window", _view.Fit, _needView, "Show all")));
        quick.Spacing = 16;

        // The bar between them can be dragged.
        var between = new GridSplitter { Height = 10, Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Rows };
        var beside = new Grid { RowDefinitions = [new(2, GridUnitType.Star) { MinHeight = 120 }, new(GridLength.Auto), new(3, GridUnitType.Star) { MinHeight = 230 }], Children = { HistoryPanel(), between, LayerPanel() } };
        foreach (var (i, c) in beside.Children.Index()) Grid.SetRow(c, i);
        _layerPanel = beside;
        _side.Content = _layerPanel;
        _begin = new StartScreen(model, RecentKind.Image, new ImageIcon(), "Edit an image", "Open, paste, capture or drop an image here",
        [
            new("Open", ImageTools.Open, "Opens an image from a file (Ctrl+O)", () => Run(() => _ = PickAndOpen())), new("New", ImageTools.New, "An empty image in the size that you choose (Ctrl+N)", () => Run(AskNew)),
            new("Paste", ClipTools.Paste, "Opens the image that was copied (Ctrl+V)", () => Run(() => _ = Paste())), new("Part of screen", ImageTools.Capture, "Draw the part of the screen to capture (Ctrl+Shift+C)", () => Run(() => _ = Capture(false))),
            new("Whole screen", "M2,3 H18 V14 H2 Z M10,14 V17 M6,17.5 H14", "Takes a picture of the whole screen", () => Run(() => _ = Capture(true))), new("QR code", ImageTools.Qr, "Makes a QR code or a barcode", () => Run(AskQr))
        ], OpenImage, text => Tell(text, true));
        _middle.Child = new Panel { Children = { _view, _begin, _writes, _cover, _alert } };
        var middle = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 10, Children = { new ScrollViewer { Content = tools, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, _middle, _side } };
        Grid.SetColumn(_middle, 1);
        Grid.SetColumn(_side, 2);
        _tell.TextTrimming = _place.TextTrimming = TextTrimming.CharacterEllipsis;
        var bottom = new DockPanel { Children = { Docked(_place, Dock.Right), _tell } };
        _tabRow.Chosen += key => Run(() => ShowTab((ImageTab)key));
        _tabRow.CloseAsked += key => Run(() => CloseTab((ImageTab)key));
        _tabRow.WindowAsked += key => Run(() => MoveOut((ImageTab)key));
        _tabRow.Moved += MoveTab;
        var grid = new Grid { RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 10, Children = { quick, new ScrollViewer { Content = _options, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled }, middle, bottom } };
        foreach (var (i, c) in grid.Children.Index()) Grid.SetRow(c, i);

        var title = new TextBlock { Text = Title, FontSize = 20, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
        // The tabs take its place when something is open.
        var hint = Ui.Hint("Open, paste, capture or drop an image here");
        (hint.TextWrapping, hint.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        _nothing.Children.AddRange([new TextBlock { Text = "No image open", FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, hint]);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10), Children = { Docked(title, Dock.Left), Docked(_menu, Dock.Left), new Panel { Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _nothing, _tabRow } } } };
        var main = Ui.Card(grid);
        Grid.SetRow(_left, 1);
        Grid.SetRow(main, 2);
        Content = new Grid { RowDefinitions = new("Auto,Auto,*"), Children = { head, _left, main } };

        _view.Edited += (doc, what) => Push(doc, what);
        _view.Chosen += Choose;
        _view.Said += Tell;
        _view.Picked += c =>
        {
            _view.Settings.Color = c;
            ShowOptions();
            Tell($"The color is #{c.Red:X2}{c.Green:X2}{c.Blue:X2}.");
        };
        _view.TextAsked += Write;
        _view.WritingDone += FinishText;
        _view.WritingChanged += SetWriting;
        _view.ViewChanged += PlaceWriting;
        _view.Reselected += doc => Push(doc, "Select", true);
        _view.ViewChanged += ShowPlace;
        _view.CropChanged += () => { if (_view.Tool == ImageTool.Crop) ShowCrop(); };

        AddHandler(KeyDownEvent, CopyInPanel, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = !_busy && !_inPanel && FilesIn(e).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            e.Handled = true;
            if (FilesIn(e) is { Count: > 0 } files) _ = Add(files);
        });
        _commands.Add(new("Smaller brush", "OemOpenBrackets", Stay(() => Thicker(-1)), Ready) { Group = "Tools" });
        _commands.Add(new("Bigger brush", "OemCloseBrackets", Stay(() => Thicker(1)), Ready) { Group = "Tools" });
        Use(ImageTool.Move);
        AttachedToVisualTree += (_, _) => { model.Changed += ShowKeys; ShowKeys(); if (!_left.IsVisible) ShowLeft(); };
        _keep.Tick += (_, _) =>
        {
            _keep.Stop();
            _ = KeepCopies();
        };
        DetachedFromVisualTree += (_, _) => model.Changed -= ShowKeys;
        ShowKeys();
        ShowAll();
    }

    /// <summary>A line of the menu, which can have a shortcut.</summary>
    /// <param name="keys">Those that it has until the person changes them.</param>
    MenuItem Item(string text, Action act, string? keys = null, string? tip = null)
    {
        var item = Plain(text, act, tip);
        _commands.Add(_keyItems[item] = new(text, keys ?? "", act, () => item.IsEnabled));
        return item;
    }

    readonly List<Action> _switches = [];

    /// <summary>A line of the menu that turns something on and off in every window.</summary>
    MenuItem Switch(string text, Func<Config, bool> now, Action<Config, bool> set, string keys, string tip)
    {
        var item = Item(text, Stay(() =>
        {
            set(_model.Config, !now(_model.Config));
            _model.Touch();
            ShowAids();
        }), keys, tip);
        item.ToggleType = MenuItemToggleType.CheckBox;
        _switches.Add(() => item.IsChecked = now(_model.Config));
        return item;
    }

    internal void ShowAids()
    {
        foreach (var show in _switches) show();
        var c = _model.Config;
        (_view.Rulers, _view.Grid, _view.GridSize, _view.Snaps) = (c.ImageRulers, c.ImageGrid, c.ImageGridSize, c.ImageSnap);
    }

    MenuItem Plain(string text, Action act, string? tip)
    {
        var item = new MenuItem { Header = text };
        if (tip != null) ToolTip.SetTip(item, tip);
        // The menu closes first, or it would take a small window that opens with it.
        item.Click += (_, _) => Dispatcher.UIThread.Post(() => Run(act));
        return item;
    }

    MenuItem Sub(string text, params Control[] items)
    {
        var sub = new MenuItem { Header = text };
        foreach (var i in items)
        {
            sub.Items.Add(i);
            if (i is MenuItem m && _keyItems.TryGetValue(m, out var c) && c.Group == "Other") c.Group = text;
        }
        return sub;
    }

    static Control Docked(Control c, Dock to)
    {
        DockPanel.SetDock(c, to);
        return c;
    }

    void Tell(string text, bool wrong = false)
    {
        (_tell.Text, _tell.Foreground) = (text, wrong ? Ui.Warning : Ui.Muted);
        _alert.IsVisible = wrong && text.Length > 0;
        if (_alert.IsVisible) _alert.Child = Ui.Row(new TextBlock { Text = "⚠", FontSize = 18, Foreground = Ui.Warning }, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 520 }, ClipTools.Tool("Hide the message", ImageTools.Cross, "", () => _alert.IsVisible = false));
    }
    /// <summary>Over the image, because a line at the bottom is easy to miss when something did not work.</summary>
    readonly Border _alert = new()
    {
        IsVisible = false, Background = Ui.Panel, BorderBrush = Ui.Warning, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 8, 8, 8), Margin = new Thickness(20), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top
    };

    /// <summary>The place of the image.</summary>
    readonly Border _middle = new() { CornerRadius = new CornerRadius(6), ClipToBounds = true };

    // --- what shows --------------------------------------------------------------------

    void ShowAll()
    {
        _view.Show(Image);
        ShowHead();
        ShowHistory();
        ShowLayers();
        ShowButtons();
        ShowTabs();
        if (_view.Tool == ImageTool.Move) ShowOptions();
    }

    void ShowHead()
    {
        _keep.Stop();
        _keep.Start();
        if (Image is { } d)
            _about = $"{d.Width} x {d.Height}  ·  {(d.Layers.Count == 1 ? "1 layer" : $"{d.Layers.Count} layers")}  ·  {(Saved ? "saved" : "not saved")}";
        else _about = "";
        _nothing.IsVisible = _begin.IsVisible = Image == null;
        NameChanged?.Invoke(Image == null ? "" : Saved ? _title : _title + " *");
        ShowPlace();
    }

    void ShowPlace()
    {
        _zoom.Content = $"{Math.Round(_view.Zoomed * 100)} %";
        string text = _view.Under is var (x, y) ? $"{x}, {y}" : "";
        if (Image?.Selected is { } s) text = $"Selection {s.Bounds.Width} x {s.Bounds.Height}" + (text.Length > 0 ? $"  ·  {text}" : "");
        _place.Text = text.Length > 0 && _about.Length > 0 ? $"{_about}  ·  {text}" : _about + text;
    }

    void ShowButtons()
    {
        bool ready = Ready();
        foreach (var c in _needImage) c.IsEnabled = ready;
        // Any of them closes the codes, also when no image is open.
        if (_codes != null && !_busy) foreach (var b in _tools.Values) b.IsEnabled = true;
        foreach (var c in _needView) c.IsEnabled = Image != null && _cover.IsVisible == false;
        foreach (var c in _needSelection) c.IsEnabled = ready && Image!.Selected != null;
        foreach (var c in _needMask) c.IsEnabled = ready && Image!.Layer.Mask != null;
        foreach (var (b, m, what, name) in new[] { (_undo, _menuUndo, _history?.Undoes, "Undo"), (_redo, _menuRedo, _history?.Redoes, "Redo") })
        {
            b.IsEnabled = m.IsEnabled = ready && what != null;
            m.Header = what == null ? name : $"{name}: {what}";
            (b == _undo ? _undoBelow : _redoBelow).IsEnabled = b.IsEnabled;
        }
        _menuDeck.IsEnabled = ready && _model.Devices.OfType<DeckSession>().Any();
        _steps.IsHitTestVisible = ready;
        _view.Locked = _busy || _inPanel;
    }

    static List<string> FilesIn(DragEventArgs e) => [.. (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().Where(ImageFiles.CanRead)];

    public void Use(ImageTool tool)
    {
        FinishText();
        EndHidePreview();
        _view.Tool = tool;
        foreach (var (t, b) in _tools)
            if (t == tool) b.Background = Ui.Chosen;
            else b.ClearValue(BackgroundProperty);
        ShowOptions();
        Tell(tool switch
        {
            ImageTool.Clone => "Hold Ctrl and click the place to copy from. Then paint where the copy goes.",
            ImageTool.Crop => "Drag over what you want to keep, and press Enter.",
            ImageTool.Gradient => "Drag from the first color to the second one.",
            ImageTool.Heal => "Paint over what you want to take away.",
            ImageTool.Text => "Click the image and write.",
            ImageTool.MoveSelection => Image is { Selected: null } ? "Select a part first with one of the selection tools." : "",
            _ => ""
        });
    }

    // --- the versions ------------------------------------------------------------------

    void Push(ImageDoc doc, string what, bool merge = false)
    {
        if (_history is not { } h || doc == h.Now) return;
        if (what == "Select" && doc.Selected == null) what = "Deselect";
        // A slider that moves is one edit.
        if (merge && !_chosenSince && h.Undoes == what && h.Now.Active == doc.Active && h.Redoes == null && !ReferenceEquals(_saved?.Layers, h.Now.Layers)) h.Replace(doc);
        else h.Add(doc, what, doc.Layer.Mark is { } m && m != h.Now.Layer.Mark ? m.Kind : null);
        _chosenSince = false;
        Tell("");
        ShowAll();
    }

    void Undo()
    {
        if (_busy || _inPanel || _view.Busy || _history?.Undo() != true) return;
        ShowAll();
    }

    void Redo()
    {
        if (_busy || _inPanel || _view.Busy || _history?.Redo() != true) return;
        ShowAll();
    }

    /// <summary>Does an edit, and tells why when it can't be done.</summary>
    void Do(string what, Func<ImageDoc, ImageDoc> edit)
    {
        FinishText();
        if (Image is not { } d || _busy || _inPanel || _view.Busy) return;
        try { Push(edit(d), what); }
        catch (InvalidOperationException e) { Tell(e.Message, true); }
    }

    /// <summary>Takes time with a big image, so it is not done in the window's own thread.</summary>
    async Task Work(string what, Func<Task> act)
    {
        if (_busy) return;
        _busy = true;
        ShowButtons();
        Tell($"{what}…");
        try
        {
            await act();
            if (_tell.Text == $"{what}…") Tell("");
        }
        catch (OperationCanceledException e) when (e.InnerException is TimeoutException) { Tell($"{what} took too long. Check the connection and try again.", true); }
        catch (OperationCanceledException) { Tell(""); }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException or InvalidDataException or HttpRequestException or Microsoft.ML.OnnxRuntime.OnnxRuntimeException)
        {
            Tell(e.Message, true);
            Log.Write($"ImageMacro, {what}: {e.Message}");
        }
        finally
        {
            _busy = false;
            ShowButtons();
        }
    }

    void Whole(string what, Func<ImageDoc, ImageDoc> edit, bool keepSelection = false) => _ = WorkOn(what, d => edit(keepSelection ? d : d with { Selected = null }));

    async Task WorkOn(string what, Func<ImageDoc, ImageDoc> edit)
    {
        if (Image is not { } d || _inPanel || _view.Busy) return;
        await Work(what, async () =>
        {
            var made = await Task.Run(() => edit(d));
            Push(made, what);
        });
    }

    /// <summary>The chosen layer, when it has pixels to change.</summary>
    static SKBitmap PixelsOf(ImageDoc d) => d.Layer.Pixels ?? throw new InvalidOperationException($"\"{d.Layer.Name}\" is a mark and not an image. Choose a layer with an image in the list of layers, or choose Image > Join all layers first.");

    /// <summary>Changes the image that is chosen, or the one under the mark that is chosen.</summary>
    static ImageDoc Changed(ImageDoc d, Func<SKBitmap, SKBitmap> change)
    {
        d = d.OnPixels();
        return d.With(d.Layer with { Pixels = Pixel.Within(PixelsOf(d), change(PixelsOf(d)), d.Selected) });
    }

    void Change(string what, Func<SKBitmap, SKBitmap> change) => _ = WorkOn(what, d => Changed(d, change));

    void AutoLight() => _ = WorkOn("Automatic light", d =>
    {
        d = d.OnPixels();
        var (black, white) = Adjust.AutoLevels(Pixel.Histogram(PixelsOf(d), d.Selected));
        return Changed(d, b => Pixel.Each(b, Adjust.Levels(black, white, 1)));
    });

    void Select(Func<int, int, Selection?> how, string what = "Select") => Do(what, d => d with { Selected = how(d.Width, d.Height) });
    void CropToSelection() => Do("Crop", d => d.Selected is { } s ? ImageEdit.Crop(d, s.Bounds) : d);

    void Crop()
    {
        if (_view.CropBox is not { } box) return;
        Do("Crop", d => ImageEdit.Crop(d, box));
        Use(ImageTool.Move);
    }

    void FillAll() => Do("Fill", d => d.OnPixels() is var i ? i.With(i.Layer with { Pixels = ImageEdit.Fill(PixelsOf(i), d.Selected, _view.Settings.Color) }) : d);

    void Delete() => Do(Called("Delete", "Delete layers"), d =>
    {
        if (d.Many)
        {
            // Of images only the selected part goes, when there is one. Marks go whole.
            if (d.Selected is not { } part) return d.Delete();
            var marks = d.Chosen.Where(i => d.Layers[i].Mark != null).ToList();
            d = d.WithEach(l => l.Pixels is { } b ? l with { Pixels = ImageEdit.Fill(b, part, SKColors.Transparent) } : l);
            return marks.Count == 0 ? d : d.Choose(marks, marks[0]).Delete();
        }
        if (d.Layer.Mark != null) return d.Layers.Count > 1 ? d.Delete() : d;
        return d.Selected != null ? d.With(d.Layer with { Pixels = ImageEdit.Fill(PixelsOf(d), d.Selected, SKColors.Transparent) }) : d.Layers.Count > 1 ? d.Delete() : throw new InvalidOperationException("Select the part to delete first.");
    });

    void AddMask() => Do("Add a mask", d =>
    {
        if (d.Layer.Mask != null) throw new InvalidOperationException("The layer has a mask already.");
        Dispatcher.UIThread.Post(() => { SetOnMask(true); Tell("The brush shows and the eraser hides parts of the layer now."); });
        return d.With(d.Layer with { Mask = d.Selected is { } s ? Pixel.Copy(s.Mask) : Pixel.NewMask(d.Width, d.Height, 255) }) with { Selected = null };
    });

    void ChangeMask(string what, Func<ImageLayer, ImageLayer> change) => Do(what, d => d.Layer.Mask == null ? d : d.With(change(d.Layer)));

    void ApplyMask() => Do("Mask into the pixels", d =>
    {
        if (d.Layer.Mask == null) return d;
        var b = Pixel.New(d.Width, d.Height);
        using (var canvas = new SKCanvas(b)) (d.Layer with { Opacity = 100, Blend = SKBlendMode.SrcOver, Visible = true }).Draw(canvas);
        return d.With(d.Layer with { Pixels = b, Mark = null, Mask = null });
    });

    // --- opening and closing -----------------------------------------------------------

    /// <summary>For an extra window that closes.</summary>
    public void Leave()
    {
        _job?.Cancel();
        _keep.Stop();
    }

    /// <summary>Goes on at once when the image is saved. Otherwise it asks, and goes on after a save or without one.</summary>
    void IfSaved(Action then)
    {
        FinishText();
        if (Saved)
        {
            then();
            return;
        }
        async Task First(Func<Task<bool>> save)
        {
            // A save that failed or was cancelled keeps the image open.
            if (await save()) then();
        }
        switch (_model.Config.ImageClose)
        {
            case ImageClose.Save: _ = First(SaveAlone); return;
            case ImageClose.SaveAs: _ = First(SaveAs); return;
            case ImageClose.Discard: then(); return;
        }
        AskToSave($"Do you want to save the changes to \"{_title}\"?", ("Save", () => _ = First(Save)), ("Save as…", () => _ = First(SaveAs)), ("Don't save", then));
    }

    /// <summary>All questions about what is not saved come here, in the middle of the image that they are about.</summary>
    void AskToSave(string question, params (string Text, Action Act)[] ways)
    {
        _question?.Hide();
        var fly = _question = new Flyout { Placement = PlacementMode.Center };
        var text = Ui.Hint(question);
        text.MaxWidth = 360;
        // The next question can open only after this one has closed.
        var buttons = Ui.Row([.. ways.Select(w => Ui.Button(w.Text, () => { fly.Hide(); Dispatcher.UIThread.Post(w.Act); })), Ui.Button("Cancel", fly.Hide)]);
        ((Button)buttons.Children[0]).Classes.Add("accent");
        fly.Content = Ui.Column(text, buttons);
        fly.ShowAt(_middle);
    }
    Flyout? _question;

    async Task PickAndOpen()
    {
        if (_busy || _inPanel || TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Open an image", FileTypeFilter = [new("Images") { Patterns = ImageFiles.Reads }] });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) await OpenImage(path);
    }

    public Task OpenImage(string file) => Work("Opening", async () =>
    {
        if (_tabs.FirstOrDefault(t => file.Equals(t.File, StringComparison.OrdinalIgnoreCase)) is { } open)
        {
            SwitchTo(open);
            return;
        }
        var doc = await Task.Run(() => ImageFiles.Open(file));
        AddTab(doc, Path.GetFileName(file), file);
    });

    async Task Capture(bool all)
    {
        if (_busy || _inPanel) return;
        if (_model.Desktop is not { } desk)
        {
            Tell("The screen can only be captured in Windows.", true);
            return;
        }
        try
        {
            var picture = all ? await ScreenPick.Behind(this, () => Task.Run(() => (Picture?)desk.Look(desk.Screens()))) : await ScreenPick.Area(this, _model) is var (_, p) ? p : null;
            if (picture != null) await Captured(picture);
        }
        catch (InvalidOperationException e) { Tell(e.Message, true); }
    }

    async Task CaptureLong()
    {
        if (_busy || _inPanel) return;
        if (_model.Desktop is not { } desk)
        {
            Tell("The screen can only be captured in Windows.", true);
            return;
        }
        try
        {
            if (await ScreenPick.Scrolling(this, _model) is not var (picture, why)) return;
            await Captured(picture);
            Tell($"{AfterScroll(picture, why)} {(_model.Config.ShotAfter == ShotAfter.Save ? _tell.Text : "")}".Trim(), why == ScrollCapture.End.Lost);
        }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.ExternalException) { Tell(e.Message, true); }
    }

    internal static string AfterScroll(Picture p, ScrollCapture.End why) => why switch
    {
        ScrollCapture.End.Lost => "The page changed too much while it scrolled, so the image ends there. Try a smaller area without videos or other moving things.",
        ScrollCapture.End.Full => $"The image is {p.Height} pixels high, which is the most that fits. The page goes on after it.",
        ScrollCapture.End.Stopped => "Stopped. The image has what was seen so far.",
        _ => $"The image is {p.Width} x {p.Height} pixels. If the page did not scroll, draw the area over the part that does."
    };

    /// <summary>Saves and opens a capture that was made from here, as the settings tell.</summary>
    internal async Task Captured(Picture picture)
    {
        string? file = null;
        if (_model.Config.ShotAfter != ShotAfter.Open)
        {
            await Work("Saving", async () => file = await Task.Run(() => ImagePlaces.SaveShot(_model.Config, picture)));
            if (file != null) _model.Remember(RecentKind.Image, file);
        }
        string told = _tell.Text ?? "";
        // One that could not be saved is opened, so that it is not lost.
        if (file == null || _model.Config.ShotAfter != ShotAfter.Save) TakeShot(picture, file);
        if (file != null) Tell($"Saved: {file}");
        else if (_model.Config.ShotAfter != ShotAfter.Open) Tell(told, true);
    }

    internal void TakeCapture(Picture picture) => AddTab(ImageDoc.Of(FromScreen(picture)), ImagePlaces.ShotName(), null);

    /// <summary>It can be pasted to another program at once, as after Windows' own tool.</summary>
    /// <param name="tells">Something that the person should know about it, or nothing.</param>
    internal async Task TakeAndCopy(Picture picture, string? file, string tells)
    {
        TakeShot(picture, file);
        if (file != null) tells = $"Saved: {file}. {tells}";
        if (await Put(FromScreen(picture))) Tell($"The capture is copied too, so you can paste it in another program. {tells}".Trim());
    }

    /// <summary>A screenshot of a macro comes to a tab of its own.</summary>
    /// <param name="file">Where the macro has saved it, or null.</param>
    internal void TakeShot(Picture picture, string? file)
    {
        if (file == null) TakeCapture(picture);
        else AddTab(ImageDoc.Of(FromScreen(picture)), Path.GetFileName(file), file);
    }

    /// <summary>Nothing is being done that a new tab would disturb.</summary>
    internal bool CanTake => Free && !_view.Busy;

    internal static unsafe SKBitmap FromScreen(Picture p)
    {
        var b = Pixel.New(p.Width, p.Height);
        for (int y = 0; y < p.Height; y++)
        {
            p.Pixels.AsSpan(y * p.Width * 4, p.Width * 4).CopyTo(new Span<byte>(Pixel.Row(b, y), p.Width * 4));
            // The screen has nothing useful in the fourth byte.
            byte* row = Pixel.Row(b, y);
            for (int x = 0; x < p.Width; x++) row[x * 4 + 3] = 255;
        }
        return b;
    }

    // --- saving ------------------------------------------------------------------------

    /// <summary>Takes the place of the window that asks where to save. Used by tests.</summary>
    internal Func<FilePickerSaveOptions, Task<string?>>? AskPlace { get; set; }

    Task<bool> Save() => _file != null && ImageFiles.CanWrite(_file) ? SaveTo(_file) : SaveAs();

    /// <summary>Saves without asking anything. A new image goes to the usual folder, and one with layers keeps them.</summary>
    async Task<bool> SaveAlone()
    {
        if (Image is not { } d) return false;
        if (_file != null && ImageFiles.CanWrite(_file)) return await SaveTo(_file, false);
        string? file = null;
        await Work("Saving", async () => file = await Task.Run(() => ImagePlaces.Free(ImagePlaces.Folder(_model.Config), Path.GetFileNameWithoutExtension(ImageFiles.CanRead(_title) ? _title : _title + ".png"), d.Layers.Count > 1 ? ImageFiles.Own : ImagePlaces.Ending(_model.Config))));
        return file != null && await SaveTo(file, false);
    }

    async Task<bool> SaveAs()
    {
        if (await PickPlace(null) is not { } path) return false;
        // Another file can have another background.
        if (_tab != null) _tab.BackChosen = false;
        return await SaveTo(path);
    }

    /// <param name="ending">Null lets the person choose.</param>
    async Task<string?> PickPlace(string? ending)
    {
        if (_busy || _inPanel || Image is not { } d || TopLevel.GetTopLevel(this) is not { } top) return null;
        string first = ending ?? (d.Layers.Count > 1 ? ImageFiles.Own : _file != null && ImageFiles.CanWrite(_file) ? Path.GetExtension(_file).ToLowerInvariant().Replace(".jpeg", ".jpg") : ImagePlaces.Ending(_model.Config));
        string folder = Path.GetDirectoryName(_file) ?? ImagePlaces.Folder(_model.Config);
        IStorageFolder? start = null;
        try
        {
            if (_file == null) Directory.CreateDirectory(folder);
            start = await top.StorageProvider.TryGetFolderFromPathAsync(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { } // The dialog then opens where Windows wants.
        var kinds = ending == null ? ImageFiles.Writes.OrderByDescending(w => w.Ending == first).ToArray() : [.. ImageFiles.Writes.Where(w => w.Ending == ending)];
        var options = new FilePickerSaveOptions
        {
            Title = "Save the image", SuggestedFileName = Path.GetFileNameWithoutExtension(_title), DefaultExtension = first[1..], SuggestedStartLocation = start,
            FileTypeChoices = [.. kinds.Select(w => new FilePickerFileType(w.Name) { Patterns = ["*" + w.Ending] })]
        };
        string? path = AskPlace != null ? await AskPlace(options) : (await top.StorageProvider.SaveFilePickerAsync(options))?.TryGetLocalPath();
        // Someone may have typed a name with another ending. One that is known is followed.
        return path == null ? null : ImageFiles.CanWrite(path) ? path : path + first;
    }

    /// <param name="asks">Otherwise the background of a see-through image is chosen from the image.</param>
    public async Task<bool> SaveTo(string file, bool asks = true)
    {
        if (Image is not { } d) return false;
        if (asks && !ImageFiles.CanSeeThrough(file) && !_backChosen)
        {
            SKBitmap? open = null;
            await Work("Saving", async () => open = await Task.Run(() => { var b = d.Render(); return BackColor.IsNeeded(b) ? b : null; }));
            if (open != null && !await AskBack(open, Path.GetExtension(file)[1..].ToUpperInvariant().Replace("JPEG", "JPG"))) return false;
        }
        bool done = false;
        var back = _back;
        await Work("Saving", async () =>
        {
            await Task.Run(() => ImageFiles.Save(d, file, back: back));
            (_tab!.SavedDoc, _tab.File, _tab.Title, done) = (d, file, Path.GetFileName(file), true);
            _model.Remember(RecentKind.Image, file);
            _model.TellSaved(file);
            ShowHead();
            ShowTabs();
            Tell(d.Layers.Count > 1 && !ImageFiles.KeepsLayers(file) ? $"Saved: {file}. The layers are joined in the file. Save as ImageMacro too if you want to change them later." : $"Saved: {file}");
        });
        return done;
    }

    // --- the clipboard -----------------------------------------------------------------

    /// <summary>The selected part of the layer, cut out of its edges. Null when there is nothing.</summary>
    static SKBitmap? PartOf(SKBitmap from, Selection? where)
    {
        var only = ImageEdit.Only(from, where);
        var box = where?.Bounds ?? Pixel.Bounds(only);
        if (box.IsEmpty) return null;
        var part = Pixel.New(box.Width, box.Height);
        using var canvas = new SKCanvas(part);
        canvas.DrawBitmap(only, -box.Left, -box.Top);
        return part;
    }

    /// <summary>False when it could not be copied. Another program can hold the clipboard.</summary>
    async Task<bool> Put(SKBitmap part)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } board) return false;
        try { await PutImage(board, new(new MemoryStream(ImageFiles.Encode(part, ".png")))); }
        catch (Exception e)
        {
            Log.Write($"ImageMacro could not copy: {e}");
            Tell($"It could not be copied: {e.Message} Try again.", true);
            return false;
        }
        _copied = part;
        Tell($"Copied {part.Width} x {part.Height} pixels.");
        return true;
    }

    /// <summary>Puts an image on the clipboard. Tests change it.</summary>
    internal Func<IClipboard, Bitmap, Task> PutImage { get; set; } = (board, image) => board.SetBitmapAsync(image);

    async Task Copy(bool cut)
    {
        if (Image is not { } d || _busy || _inPanel || _view.Busy) return;
        if (PartOf(d.Many || d.Layer.Effects.Any ? d.RenderChosen() : d.Layer.ToPixels(d.Width, d.Height), d.Selected) is not { } part)
        {
            Tell(d.Many ? "There is nothing to copy on these layers." : "There is nothing to copy on this layer.", true);
            return;
        }
        // Nothing is taken away before it is safe on the clipboard.
        if (await Put(part) && cut && Image == d) Delete();
    }

    async Task CopyAll()
    {
        if (Image is { } d && !_busy && !_inPanel && PartOf(d.Render(), d.Selected) is { } part) await Put(part);
    }

    /// <summary>Whether the clipboard still has the image that was copied here, and not a text that was copied in this program later.</summary>
    static async Task<bool> HasOwn(IClipboard board) => (await board.TryGetInProcessDataAsync())?.Formats.Contains(DataFormat.Bitmap) == true;

    /// <summary>How big the image on the clipboard is, or the first one of copied files. Null when there is none that could be used.</summary>
    async Task<(int Width, int Height)?> CopiedSize()
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } board) return null;
        try
        {
            (int Width, int Height)? size = null;
            if (_copied is { } own && await HasOwn(board)) size = (own.Width, own.Height);
            else if (await board.TryGetBitmapAsync() is { } b) using (b) size = (b.PixelSize.Width, b.PixelSize.Height);
            else if ((await board.TryGetFilesAsync() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().FirstOrDefault(ImageFiles.CanRead) is { } file)
                size = await Task.Run(() => ImageFiles.Open(file) is var d ? (d.Width, d.Height) : default);
            if (size is var (w, h)) ImageDoc.Check(w, h);
            return size;
        }
        // Another program can hold the clipboard, and a new image can be made without it.
        catch (Exception e)
        {
            Log.Write($"ImageMacro, the size of the copied image: {e.Message}");
            return null;
        }
    }

    async Task Paste()
    {
        if (_busy || _inPanel || _view.Busy || TopLevel.GetTopLevel(this)?.Clipboard is not { } board) return;
        SKBitmap? image = null;
        List<string> files = [];
        try
        {
            if (_copied != null && await HasOwn(board)) image = _copied;
            else if (await board.TryGetBitmapAsync() is { } b)
            {
                var file = new MemoryStream();
                using (b) b.Save(file);
                file.Position = 0;
                image = ImageFiles.Read(file, "What was copied");
            }
            else files = [.. (await board.TryGetFilesAsync() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().Where(ImageFiles.CanRead)];
        }
        // Another program can hold the clipboard, or the image can be too big.
        catch (Exception e)
        {
            Log.Write($"ImageMacro could not paste: {e}");
            Tell($"It could not be pasted: {e.Message}", true);
            return;
        }
        if (files.Count > 0)
        {
            await Add(files, "Paste");
            return;
        }
        if (image == null)
        {
            Tell("There is no image on the clipboard.", true);
            return;
        }
        await AskAdd("Paste", [(ImageDoc.Of(image), "Pasted image", null)]);
    }

    // --- keys --------------------------------------------------------------------------

    public override void Reload() { }
    public override void Refresh() { }
    public override void StopCapture() => _view.Space(false);

    public override void OnKey(KeyEventArgs e, bool down)
    {
        if (!down)
        {
            if (e.Key == Key.Space) _view.Space(false);
            return;
        }
        if (e.Handled || _menu.IsOpen || ImageKeys.OnlyModifier(e.Key)) return;
        string keys = ImageKeys.Text(e.Key, e.KeyModifiers);
        var focus = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        // What is written on the image keeps the keys of a text.
        if (focus == _box ? !e.KeyModifiers.HasFlag(KeyModifiers.Control) || keys is "Ctrl+C" or "Ctrl+X" or "Ctrl+V" or "Ctrl+A" or "Ctrl+Z" or "Ctrl+Y" or "Ctrl+B" or "Ctrl+I" or "Ctrl+U" || e.KeyModifiers.HasFlag(KeyModifiers.Alt) : focus is TextBox or ComboBoxItem || focus is ComboBox or Slider && !e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        int step = e.KeyModifiers == KeyModifiers.Shift ? 10 : 1;
        bool moves = _view.Tool is ImageTool.Move or ImageTool.MoveSelection && !_inPanel;
        Action? act = (e.Key, e.KeyModifiers) switch
        {
            (Key.C, KeyModifiers.Control) when _copyPanel != null => _copyPanel,
            (Key.Escape, KeyModifiers.None) => _inPanel ? AskLeave : _view.Cancel,
            _ when Image == null => null,
            (Key.Space, KeyModifiers.None) => () => _view.Space(true),
            (Key.Enter, KeyModifiers.None) when _view.Tool == ImageTool.Crop && _view.CropBox != null => Crop,
            (Key.Left, KeyModifiers.None or KeyModifiers.Shift) when moves => () => _view.Nudge(-step, 0),
            (Key.Right, KeyModifiers.None or KeyModifiers.Shift) when moves => () => _view.Nudge(step, 0),
            (Key.Up, KeyModifiers.None or KeyModifiers.Shift) when moves => () => _view.Nudge(0, -step),
            (Key.Down, KeyModifiers.None or KeyModifiers.Shift) when moves => () => _view.Nudge(0, step),
            _ => null
        };
        if (act == null && !Fixed(e.Key, e.KeyModifiers))
        {
            var command = _commands.FirstOrDefault(c => c.Keys(_model.Config) == keys);
            // Many programs have these for Redo too.
            if (command == null && keys == "Ctrl+Shift+Z") command = _commands.First(c => c.Name == "Redo");
            // Delete and the like are not for the image while codes are open over it.
            if (command?.Name == "All" && _inLayers) command = _commands.First(c => c.Name == "All layers");
            if (command?.On() == true && !(_codes != null && command.Group == "Edit")) act = () => Run(command.Act);
        }
        if (act == null) return;
        e.Handled = true;
        act();
    }

    /// <summary>Keys that can't be chosen for anything else.</summary>
    internal static bool Fixed(Key key, KeyModifiers with) => with == KeyModifiers.None && key is Key.Escape or Key.Enter or Key.Space || with is KeyModifiers.None or KeyModifiers.Shift && key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Tab;

    bool Ready() => Image != null && !_busy && (!_inPanel || _codes != null);

    /// <summary>Does what a button, a menu or a shortcut is for. A text that is being written is finished first.</summary>
    void Run(Action act)
    {
        FinishText();
        if (_codes == null || _stays.Contains(act) || act == (Action)CopyNow && _copyPanel != null) act();
        else if (act != _codes) LeaveCodes(act);
    }

    /// <summary>What can be done without closing the codes.</summary>
    readonly HashSet<Action> _stays = [];
    Action Stay(Action act)
    {
        _stays.Add(act);
        return act;
    }

    void CopyNow()
    {
        if (_copyPanel != null) _copyPanel();
        else _ = Copy(false);
    }

    readonly List<ImageCommand> _commands = [];
    readonly Dictionary<MenuItem, ImageCommand> _keyItems = [];
    /// <summary>The buttons that tell the shortcut of a command.</summary>
    readonly Dictionary<Button, (string Id, string Name, string Tip)> _keyTips = [];
    string? _keysShown;

    /// <summary>They can be changed in another window and on the home page too.</summary>
    void ShowKeys()
    {
        ShowAids();
        string now = string.Join("\n", _commands.Select(c => c.Keys(_model.Config)));
        if (now == _keysShown) return;
        _keysShown = now;
        foreach (var (item, c) in _keyItems) item.InputGesture = ImageKeys.Gesture(c.Keys(_model.Config));
        foreach (var (b, (id, name, tip)) in _keyTips)
        {
            string keys = ImageKeys.Show(_commands.First(c => c.Name == id).Keys(_model.Config));
            ToolTip.SetTip(b, $"{name}. {tip}{(keys.Length > 0 ? $" ({keys})" : "")}");
        }
    }

    async void ShowSettings()
    {
        await new ImageSettingsWindow(_model, _commands).Open(this);
    }

    void Thicker(int way)
    {
        var s = _view.Settings;
        s.BrushSize = Math.Clamp(s.BrushSize + way * Math.Max(1, s.BrushSize / 8), 1, 500);
        ShowOptions();
        _view.InvalidateVisual();
    }
}
