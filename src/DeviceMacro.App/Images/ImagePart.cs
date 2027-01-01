using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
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
    readonly TextBlock _name = new() { FontWeight = FontWeight.SemiBold }, _about = Ui.Hint(""), _tell = Ui.Hint(""), _place = Ui.Hint("");
    readonly Dictionary<ImageTool, Button> _tools = [];
    readonly StackPanel _options = new() { Orientation = Orientation.Horizontal, Spacing = 12, MinHeight = 34 };
    readonly ContentControl _side = new() { Width = 272 };
    readonly StackPanel _layers = new() { Spacing = 4 };
    readonly Control _layerPanel;
    readonly ContentControl _layerSettings = new();
    readonly Button _close, _undo, _redo, _zoom;
    readonly MenuItem _menuUndo, _menuRedo, _menuDeck;
    readonly List<Control> _needImage = [], _needSelection = [], _needMask = [];

    ImageHistory? _history;
    /// <summary>The version that is in the file.</summary>
    ImageDoc? _saved;
    string? _file;
    string _title = "";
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
    /// <summary>A file can be opened without taking the place of anything.</summary>
    public bool Empty => Image == null && !_busy && !_inPanel;
    public bool Busy => _busy;
    public string Told => _tell.Text ?? "";
    /// <summary>Choosing a layer or a part is not an edit.</summary>
    public bool Saved => Image is not { } now || _saved is { } s && ReferenceEquals(s.Layers, now.Layers);

    /// <summary>Another window was asked for, with an image in it or without.</summary>
    public event Action<(ImageDoc Doc, string Name, string? File)?>? NewWindow;
    /// <summary>What is open, for the title of the window.</summary>
    public event Action<string>? NameChanged;

    public ImagePart(AppModel model)
    {
        _model = model;
        _undo = ClipTools.Tool("Undo", ClipTools.Undo, "Ctrl+Z", Undo);
        _redo = ClipTools.Tool("Redo", ClipTools.Redo, "Ctrl+Y", Redo);
        _close = Ui.Button("Close", Close, "Closes the image that is open (Ctrl+W)");
        _menuUndo = Item("Undo", Undo, "Ctrl+Z");
        _menuRedo = Item("Redo", Redo, "Ctrl+Y");
        _menuDeck = Item("To a Stream Deck key…", AskDeck, null, "Puts the image, or the selected part, on a key");

        MenuItem Needs(MenuItem item, List<Control>? what = null)
        {
            (what ?? _needImage).Add(item);
            return item;
        }
        MenuItem Tool(ImageTool tool) => Needs(Item(ImageTools.Of(tool).Name, () => Use(tool), KeyText(tool), ImageTools.Of(tool).Tip));

        foreach (var menu in new[]
        {
            Sub("File", Item("New window", () => NewWindow?.Invoke(null), "Ctrl+Shift+N"), Item("New…", AskNew, "Ctrl+N", "An empty image"), Item("QR code…", AskQr, "Ctrl+Shift+Q", "Makes a QR code for a link, Wi-Fi, a contact and more"), Item("Open…", () => _ = PickAndOpen(), "Ctrl+O"), Needs(Item("Close", Close, "Ctrl+W")), new Separator(),
                Needs(Item("Save", () => _ = Save(), "Ctrl+S", "Saves to the same file. A new image asks for a place.")), Needs(Item("Save as…", () => _ = SaveAs(), "Ctrl+Shift+S", "Saves as PNG, JPG, WebP or BMP, or as an ImageMacro file that keeps the layers")),
                Needs(Item("Export…", AskExport, "Ctrl+E", "Chooses the size and quality first, and shows how big the file will be")), new Separator(),
                Item("Capture a part of the screen", () => _ = Capture(false), "Ctrl+Shift+C"), Item("Capture the whole screen", () => _ = Capture(true)), new Separator(),
                Needs(_menuDeck), Needs(Item("Make a macro that finds this", MakeMacro, null, "Makes a macro that looks for this image, or the selected part, on the screen and moves the mouse there")), new Separator(),
                Item("Convert files…", () => _ = AskConvert(), null, "Makes copies of many images in another format or size, without opening them here")),
            Sub("Edit", Needs(_menuUndo), Needs(_menuRedo), new Separator(), Needs(Item("Cut", () => _ = Copy(true), "Ctrl+X")), Needs(Item("Copy", () => _ = Copy(false), "Ctrl+C", "Copies the selected part of the layer, or all of it")), Needs(Item("Copy everything", () => _ = CopyAll(), "Ctrl+Shift+X", "Copies all layers together")), Item("Paste", () => _ = Paste(), "Ctrl+V", "Puts the copied image on a layer of its own"), Needs(Item("Delete", Delete, "Delete")), new Separator(),
                Needs(Item("Fill with the color", FillAll, null, "Fills the selection, or the whole layer"))),
            Sub("Select", Needs(Item("All", () => Select(Selection.All), "Ctrl+A")), Needs(Item("None", () => Select((_, _) => null), "Ctrl+D"), _needSelection), Needs(Item("The other parts", () => Select((w, h) => Selection.Invert(Image!.Selected, w, h)), "Ctrl+I", "Selects what is not selected now")), Needs(Item("Soft edge…", AskFeather), _needSelection)),
            Sub("View", Needs(Item("Zoom in", () => _view.ZoomTo(_view.Zoomed * 1.25), "Ctrl+OemPlus")), Needs(Item("Zoom out", () => _view.ZoomTo(_view.Zoomed / 1.25), "Ctrl+OemMinus")), Needs(Item("Show all", _view.Fit, "Ctrl+D0")), Needs(Item("Real size", () => _view.ZoomTo(1), "Ctrl+D1"))),
            Sub("Image", Needs(Item("Crop to the selection", CropToSelection), _needSelection), Needs(Item("Trim the edges", () => Whole("Trim", ImageEdit.Trim), null, "Takes away the see-through or one-colored edges")), new Separator(),
                Needs(Item("Change the size…", AskResize, "Ctrl+R")), Needs(Item("Room around the image…", AskCanvas, null, "Makes the canvas bigger or smaller without changing what is on it")), new Separator(),
                Needs(Item("Turn right", () => Whole("Turn right", d => ImageEdit.Turn(d, true)))), Needs(Item("Turn left", () => Whole("Turn left", d => ImageEdit.Turn(d, false)))), Needs(Item("Turn by an angle…", AskRotate)),
                Needs(Item("Mirror sideways", () => Whole("Mirror", d => ImageEdit.Flip(d, true)))), Needs(Item("Mirror upside down", () => Whole("Mirror", d => ImageEdit.Flip(d, false)))), new Separator(), Needs(Item("Join all layers", () => Whole("Join all layers", d => d.Flatten(), true)))),
            Sub("Adjust", Needs(Item("Brightness and contrast…", AskLight)), Needs(Item("Colors…", AskColor, "Ctrl+U")), Needs(Item("Automatic light", AutoLight, null, "Spreads the light from black to white")), new Separator(),
                Needs(Item("Black and white", () => Change("Black and white", b => Pixel.Each(b, Adjust.Gray)))), Needs(Item("Sepia", () => Change("Sepia", b => Pixel.Each(b, Adjust.Sepia)))), Needs(Item("Invert the colors", () => Change("Invert the colors", b => Pixel.Each(b, Adjust.Invert)))), new Separator(),
                Needs(Item("Sharpen…", () => AskOne("Sharpen", "Strength", "%", 50, 1, 300, (b, v) => Pixel.Sharpen(b, v)))), Needs(Item("Blur…", () => AskOne("Blur", "Strength", "pixels", 6, 1, 100, (b, v) => Pixel.Blur(b, v)))),
                Needs(Item("Pixelate…", () => AskOne("Pixelate", "Squares", "pixels", 12, 2, 200, (b, v) => Pixel.Pixelate(b, v, b.Info.Rect)))), Needs(Item("Round corners…", () => AskOne("Round corners", "Roundness", "pixels", 24, 1, 1000, (b, v) => ImageEdit.Round(b, v))))),
            Sub("Advanced", Needs(Item("Curves…", AskCurves, "Ctrl+M", "Light and colors with a curve")), Needs(Item("Levels…", AskLevels, "Ctrl+L", "Where black and white begin, and the middle between them")), new Separator(),
                Needs(Item("Remove the background…", AskBackground, null, "Finds the main thing in the image and hides the rest with a mask")), new Separator(),
                Needs(Item("Add a mask", AddMask, null, "Hides what is not selected, without deleting it. Without a selection the mask shows everything, and you paint on it.")), Needs(Item("Turn the mask around", () => ChangeMask("Turn the mask around", l => l with { Mask = Selection.Inverted(l.Mask!) })), _needMask), Needs(Item("Mask into the pixels", ApplyMask, null, "Deletes for good what the mask hides"), _needMask), Needs(Item("Delete the mask", () => ChangeMask("Delete the mask", l => l with { Mask = null })), _needMask), new Separator(),
                Tool(ImageTool.Clone), Tool(ImageTool.Heal))
        }) _menu.Items.Add(menu);
        // Or the next key would open the menu again.
        _menu.Closed += (_, _) => _view.Focus();

        var tools = new UniformGrid { Columns = 2, ColumnSpacing = 4, RowSpacing = 4, VerticalAlignment = VerticalAlignment.Top };
        foreach (var t in ImageTools.All)
        {
            var b = _tools[t.Tool] = ClipTools.Tool(t.Name, t.Shape, t.Tip + (t.Key == Key.None ? "" : $" ({t.Key})"), () => Use(t.Tool));
            _needImage.Add(b);
            tools.Children.Add(b);
        }

        Button Top(string name, string shape, string tip, Action act, List<Control>? needs = null)
        {
            var b = ClipTools.Tool(name, shape, tip, act);
            needs?.Add(b);
            return b;
        }
        _zoom = new Button { MinWidth = 66, Height = 31, Padding = new Thickness(6, 0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(_zoom, "Zoom");
        ToolTip.SetTip(_zoom, "Shows the image in its real size, or all of it. Ctrl and the mouse wheel zoom too.");
        _zoom.Click += (_, _) => { if (Math.Abs(_view.Zoomed - 1) < 0.001) _view.Fit(); else _view.ZoomTo(1); };
        _needImage.Add(_zoom);
        static StackPanel Near(params Control[] items)
        {
            var row = Ui.Row(items);
            row.Spacing = 4;
            return row;
        }
        var quick = Ui.Row(
            Near(Top("New", ImageTools.New, "An empty image (Ctrl+N)", AskNew), Top("Open", ImageTools.Open, "Ctrl+O", () => _ = PickAndOpen()), Top("Save", ImageTools.Save, "Ctrl+S", () => _ = Save(), _needImage), Top("Capture", ImageTools.Capture, "Draw the part of the screen to capture (Ctrl+Shift+C)", () => _ = Capture(false)), Top("QR code", ImageTools.Qr, "Makes a QR code for a link, Wi-Fi, a contact and more (Ctrl+Shift+Q)", AskQr)),
            Near(Top("Cut", ClipTools.Cut, "Ctrl+X", () => _ = Copy(true), _needImage), Top("Copy", ClipTools.Copy, "Copies the selected part of the layer, or all of it (Ctrl+C)", () => _ = Copy(false), _needImage), Top("Paste", ClipTools.Paste, "Puts the copied image on a layer of its own (Ctrl+V)", () => _ = Paste()), _undo, _redo),
            Near(Top("Turn left", ImageTools.TurnLeft, "A quarter of a turn", () => Whole("Turn left", d => ImageEdit.Turn(d, false)), _needImage), Top("Turn right", ImageTools.TurnRight, "A quarter of a turn", () => Whole("Turn right", d => ImageEdit.Turn(d, true)), _needImage)),
            Near(Top("Zoom out", ClipTools.ZoomOut, "Ctrl and the mouse wheel do the same", () => _view.ZoomTo(_view.Zoomed / 1.25), _needImage), _zoom, Top("Zoom in", ClipTools.ZoomIn, "Ctrl and the mouse wheel do the same", () => _view.ZoomTo(_view.Zoomed * 1.25), _needImage), Top("Show all", ClipTools.ZoomAll, "Fits the image to the window (Ctrl+0)", _view.Fit, _needImage)));
        quick.Spacing = 16;

        _layerPanel = LayerPanel();
        _side.Content = _layerPanel;
        var frame = new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = new Panel { Children = { _view, _cover } } };
        var middle = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 10, Children = { new ScrollViewer { Content = tools, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, frame, _side } };
        Grid.SetColumn(frame, 1);
        Grid.SetColumn(_side, 2);
        _tell.TextTrimming = _place.TextTrimming = TextTrimming.CharacterEllipsis;
        var bottom = new DockPanel { Children = { Docked(_place, Dock.Right), _tell } };
        var grid = new Grid { RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 10, Children = { quick, new ScrollViewer { Content = _options, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled }, middle, bottom } };
        foreach (var (i, c) in grid.Children.Index()) Grid.SetRow(c, i);

        var title = new TextBlock { Text = Title, FontSize = 20, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
        _close.VerticalAlignment = VerticalAlignment.Center;
        _needImage.Add(_close);
        (_about.TextWrapping, _about.TextTrimming, _name.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, TextTrimming.CharacterEllipsis);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10), Children = { Docked(title, Dock.Left), Docked(_menu, Dock.Left), Docked(_close, Dock.Right), new StackPanel { Margin = new Thickness(24, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _name, _about } } } };
        var main = Ui.Card(grid);
        Grid.SetRow(main, 1);
        Content = new Grid { RowDefinitions = new("Auto,*"), Children = { head, main } };

        _view.Edited += (doc, what) => Push(doc, what);
        _view.Chosen += Choose;
        _view.Said += Tell;
        _view.Picked += c =>
        {
            _view.Settings.Color = c;
            ShowOptions();
            Tell($"The color is #{c.Red:X2}{c.Green:X2}{c.Blue:X2}.");
        };
        _view.TextAsked += AskText;
        _view.ViewChanged += ShowPlace;
        _view.CropChanged += () => { if (_view.Tool == ImageTool.Crop) ShowCrop(); };

        AddHandler(KeyDownEvent, CopyInPanel, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = !_busy && FilesIn(e).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            e.Handled = true;
            if (FilesIn(e) is { Count: > 0 } files) _ = Add(files);
        });
        Use(ImageTool.Move);
        ShowAll();
    }

    static string? KeyText(ImageTool tool) => ImageTools.Of(tool).Key is var k && k != Key.None ? k.ToString() : null;

    static MenuItem Item(string text, Action act, string? keys = null, string? tip = null)
    {
        // The keys only show here. OnKey listens to them.
        var item = new MenuItem { Header = text, InputGesture = keys == null ? null : KeyGesture.Parse(keys) };
        if (tip != null) ToolTip.SetTip(item, tip);
        // The menu closes first, or it would take a small window that opens with it.
        item.Click += (_, _) => Dispatcher.UIThread.Post(act);
        return item;
    }

    static MenuItem Sub(string text, params Control[] items)
    {
        var sub = new MenuItem { Header = text };
        foreach (var i in items) sub.Items.Add(i);
        return sub;
    }

    static Control Docked(Control c, Dock to)
    {
        DockPanel.SetDock(c, to);
        return c;
    }

    void Tell(string text, bool wrong = false) => (_tell.Text, _tell.Foreground) = (text, wrong ? Ui.Warning : Ui.Muted);

    // --- what shows --------------------------------------------------------------------

    void ShowAll()
    {
        _view.Show(Image);
        ShowHead();
        ShowLayers();
        ShowButtons();
        if (_view.Tool == ImageTool.Move) ShowOptions();
    }

    void ShowHead()
    {
        if (Image is { } d)
        {
            _name.Text = _title;
            _about.Text = $"{d.Width} x {d.Height}  ·  {(d.Layers.Count == 1 ? "1 layer" : $"{d.Layers.Count} layers")}  ·  {(Saved ? "saved" : "not saved")}";
        }
        else (_name.Text, _about.Text) = ("No image open", "Open, paste, capture or drop an image here");
        NameChanged?.Invoke(Image == null ? "" : Saved ? _title : _title + " *");
        ShowPlace();
    }

    void ShowPlace()
    {
        _zoom.Content = $"{Math.Round(_view.Zoomed * 100)} %";
        string text = _view.Under is var (x, y) ? $"{x}, {y}" : "";
        if (Image?.Selected is { } s) text = $"Selection {s.Bounds.Width} x {s.Bounds.Height}" + (text.Length > 0 ? $"  ·  {text}" : "");
        _place.Text = text;
    }

    void ShowButtons()
    {
        bool ready = Image != null && !_busy && !_inPanel;
        foreach (var c in _needImage) c.IsEnabled = ready;
        foreach (var c in _needSelection) c.IsEnabled = ready && Image!.Selected != null;
        foreach (var c in _needMask) c.IsEnabled = ready && Image!.Layer.Mask != null;
        foreach (var (b, m, what, name) in new[] { (_undo, _menuUndo, _history?.Undoes, "Undo"), (_redo, _menuRedo, _history?.Redoes, "Redo") })
        {
            b.IsEnabled = m.IsEnabled = ready && what != null;
            m.Header = what == null ? name : $"{name}: {what}";
        }
        _menuDeck.IsEnabled = ready && _model.Devices.OfType<DeckSession>().Any();
        _view.Locked = _busy || _inPanel;
    }

    static List<string> FilesIn(DragEventArgs e) => [.. (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().Where(ImageFiles.CanRead)];

    public void Use(ImageTool tool)
    {
        _view.Tool = tool;
        foreach (var (t, b) in _tools)
            if (t == tool) b.Background = Ui.Chosen;
            else b.ClearValue(BackgroundProperty);
        ShowOptions();
        Tell(tool switch
        {
            ImageTool.Clone => "Hold Ctrl and click the place to copy from. Then paint where the copy goes.",
            ImageTool.Crop => "Drag over what you want to keep, and press Enter.",
            ImageTool.Heal => "Paint over what you want to take away.",
            _ => ""
        });
    }

    // --- the versions ------------------------------------------------------------------

    void Push(ImageDoc doc, string what, bool merge = false)
    {
        if (_history is not { } h || doc == h.Now) return;
        // A slider that moves is one edit.
        if (merge && h.Undoes == what && h.Now.Active == doc.Active && h.Redoes == null && !ReferenceEquals(_saved?.Layers, h.Now.Layers)) h.Replace(doc);
        else h.Add(doc, what);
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
        catch (OperationCanceledException) { Tell(""); }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException or Microsoft.ML.OnnxRuntime.OnnxRuntimeException)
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

    static ImageDoc Changed(ImageDoc d, Func<SKBitmap, SKBitmap> change) => d.With(d.Layer with { Pixels = Pixel.Within(PixelsOf(d), change(PixelsOf(d)), d.Selected) });

    void Change(string what, Func<SKBitmap, SKBitmap> change) => _ = WorkOn(what, d => Changed(d, change));

    void AutoLight() => _ = WorkOn("Automatic light", d =>
    {
        var (black, white) = Adjust.AutoLevels(Pixel.Histogram(PixelsOf(d), d.Selected));
        return Changed(d, b => Pixel.Each(b, Adjust.Levels(black, white, 1)));
    });

    void Select(Func<int, int, Selection?> how) => Do("Select", d => d with { Selected = how(d.Width, d.Height) });
    void CropToSelection() => Do("Crop", d => d.Selected is { } s ? ImageEdit.Crop(d, s.Bounds) : d);

    void Crop()
    {
        if (_view.CropBox is not { } box) return;
        Do("Crop", d => ImageEdit.Crop(d, box));
        Use(ImageTool.Move);
    }

    void FillAll() => Do("Fill", d => d.With(d.Layer with { Pixels = ImageEdit.Fill(PixelsOf(d), d.Selected, _view.Settings.Color) }));

    void Delete() => Do("Delete", d =>
    {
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

    /// <summary>Opens an image in the place of the one that is here.</summary>
    public void SetImage(ImageDoc doc, string name, string? file = null)
    {
        _history = new(doc);
        // What is from a file is saved. A screenshot or something pasted is not.
        (_saved, _file, _title) = (file != null ? doc : null, file, name);
        if (file != null) _model.Remember(RecentKind.Image, file);
        (_view.OnMask, _backChosen, _back) = (false, false, null);
        Tell("");
        ShowAll();
        _view.Fit();
    }

    void Close()
    {
        if (Image == null || _busy || _inPanel) return;
        IfSaved(_close, () => Clear());
    }

    void Clear()
    {
        (_history, _saved, _file, _title) = (null, null, null, "");
        Tell("");
        ShowAll();
    }

    /// <summary>For an extra window that closes.</summary>
    public void Leave() => _job?.Cancel();

    /// <summary>Goes on at once when everything is saved. Otherwise it asks, and goes on after a save or without one.</summary>
    /// <param name="from">What the question opens at.</param>
    /// <param name="more">Another way to go on.</param>
    public void IfSaved(Control from, Action then, params Button[] more)
    {
        if (Saved)
        {
            then();
            return;
        }
        var fly = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        var text = Ui.Hint($"Do you want to save the changes to \"{_title}\"?");
        text.MaxWidth = 360;
        async Task First(Func<Task<bool>> save)
        {
            // A save that failed or was cancelled keeps the image open.
            if (await save()) then();
        }
        var save = Ui.Button("Save", () => { fly.Hide(); _ = First(Save); });
        save.Classes.Add("accent");
        foreach (var b in more) b.Click += (_, _) => fly.Hide();
        var all = Ui.Column(text, Ui.Row(save, Ui.Button("Save as…", () => { fly.Hide(); _ = First(SaveAs); }), Ui.Button("Don't save", () => { fly.Hide(); then(); }), Ui.Button("Cancel", fly.Hide)));
        if (more.Length > 0) all.Children.Add(Ui.Row(more));
        fly.Content = all;
        fly.ShowAt(from);
    }

    /// <summary>A new image takes the place of an open one only when that is saved, or the person says so.</summary>
    void Take(ImageDoc doc, string name, string? file) => IfSaved(_close, () => SetImage(doc, name, file),
        Ui.Button("Open in a new window", () => NewWindow?.Invoke((doc, name, file))), Ui.Button("Add as a layer", () => AddLayer(doc, name), "Puts the new image on top of this one"));

    void AddLayer(ImageDoc doc, string name) => Do("Add a layer", d => _view.Place(d, doc.Layers.Count == 1 && doc.Layer.Pixels is { } b ? b : doc.Render(), name));

    async Task PickAndOpen()
    {
        if (_busy || _inPanel || TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Open an image", FileTypeFilter = [new("Images") { Patterns = ImageFiles.Reads }] });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) await OpenImage(path);
    }

    public Task OpenImage(string file) => Work("Opening", async () =>
    {
        var doc = await Task.Run(() => ImageFiles.Open(file));
        Take(doc, Path.GetFileName(file), file);
    });

    /// <summary>Files that are dropped on an open image go on layers of their own.</summary>
    public async Task Add(IReadOnlyList<string> files)
    {
        if (_busy || _inPanel) return;
        if (Image == null)
        {
            await OpenImage(files[0]);
            files = [.. files.Skip(1)];
        }
        foreach (string file in files)
        {
            if (Image == null) return;
            ImageDoc? doc = null;
            await Work("Opening", async () => doc = await Task.Run(() => ImageFiles.Open(file)));
            if (doc != null) AddLayer(doc, Path.GetFileNameWithoutExtension(file));
        }
        if (files.Count > 0) Use(ImageTool.Move);
    }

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
            if (picture != null) TakeCapture(picture);
        }
        catch (InvalidOperationException e) { Tell(e.Message, true); }
    }

    internal void TakeCapture(Picture picture) => Take(ImageDoc.Of(FromScreen(picture)), $"Screenshot {DateTime.Now:yyyy-MM-dd HH.mm.ss}", null);

    static unsafe SKBitmap FromScreen(Picture p)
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

    async Task<bool> SaveAs()
    {
        if (await PickPlace(null) is not { } path) return false;
        // Another file can have another background.
        _backChosen = false;
        return await SaveTo(path);
    }

    /// <param name="ending">Null lets the person choose.</param>
    async Task<string?> PickPlace(string? ending)
    {
        if (_busy || _inPanel || Image is not { } d || TopLevel.GetTopLevel(this) is not { } top) return null;
        string first = ending ?? (d.Layers.Count > 1 ? ImageFiles.Own : _file != null && ImageFiles.CanWrite(_file) ? Path.GetExtension(_file).ToLowerInvariant().Replace(".jpeg", ".jpg") : ".png");
        string folder = Path.GetDirectoryName(_file) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures, Environment.SpecialFolderOption.DoNotVerify);
        IStorageFolder? start = null;
        try { start = await top.StorageProvider.TryGetFolderFromPathAsync(folder); }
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

    public async Task<bool> SaveTo(string file)
    {
        if (Image is not { } d) return false;
        if (!ImageFiles.CanSeeThrough(file) && !_backChosen)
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
            (_saved, _file, _title, done) = (d, file, Path.GetFileName(file), true);
            _model.Remember(RecentKind.Image, file);
            ShowHead();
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

    async Task Put(SKBitmap part)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } board) return;
        _copied = part;
        await board.SetBitmapAsync(new Bitmap(new MemoryStream(ImageFiles.Encode(part, ".png"))));
        Tell($"Copied {part.Width} x {part.Height} pixels.");
    }

    async Task Copy(bool cut)
    {
        if (Image is not { } d || _busy || _inPanel || _view.Busy) return;
        if (PartOf(d.Layer.ToPixels(d.Width, d.Height), d.Selected) is not { } part)
        {
            Tell("There is nothing to copy on this layer.", true);
            return;
        }
        if (cut) Delete();
        await Put(part);
    }

    async Task CopyAll()
    {
        if (Image is { } d && !_busy && !_inPanel && PartOf(d.Render(), d.Selected) is { } part) await Put(part);
    }

    async Task Paste()
    {
        if (_busy || _inPanel || _view.Busy || TopLevel.GetTopLevel(this)?.Clipboard is not { } board) return;
        SKBitmap? image = null;
        if (_copied != null && await board.TryGetInProcessDataAsync() != null) image = _copied;
        else if (await board.TryGetBitmapAsync() is { } b)
        {
            var file = new MemoryStream();
            b.Save(file);
            file.Position = 0;
            image = ImageFiles.Read(file, "What was copied");
        }
        else if ((await board.TryGetFilesAsync() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().Where(ImageFiles.CanRead).ToList() is { Count: > 0 } files)
        {
            await Add(files);
            return;
        }
        if (image == null)
        {
            Tell("There is no image on the clipboard.", true);
            return;
        }
        if (Image == null) SetImage(ImageDoc.Of(image), "Pasted image");
        else
        {
            AddLayer(ImageDoc.Of(image), "Pasted");
            Use(ImageTool.Move);
        }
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
        if (e.Handled || _menu.IsOpen || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox or ComboBox or ComboBoxItem or Slider) return;
        int step = e.KeyModifiers == KeyModifiers.Shift ? 10 : 1;
        Action? act = (e.Key, e.KeyModifiers) switch
        {
            (Key.Z, KeyModifiers.Control) => Undo,
            (Key.Y, KeyModifiers.Control) or (Key.Z, KeyModifiers.Control | KeyModifiers.Shift) => Redo,
            (Key.N, KeyModifiers.Control) => AskNew,
            (Key.N, KeyModifiers.Control | KeyModifiers.Shift) => () => NewWindow?.Invoke(null),
            (Key.O, KeyModifiers.Control) => () => _ = PickAndOpen(),
            (Key.S, KeyModifiers.Control) => () => _ = Save(),
            (Key.S, KeyModifiers.Control | KeyModifiers.Shift) => () => _ = SaveAs(),
            (Key.C, KeyModifiers.Control | KeyModifiers.Shift) => () => _ = Capture(false),
            (Key.Q, KeyModifiers.Control | KeyModifiers.Shift) => AskQr,
            (Key.V, KeyModifiers.Control) => () => _ = Paste(),
            (Key.C, KeyModifiers.Control) when _copyPanel != null => _copyPanel,
            _ when Image == null => null,
            (Key.W, KeyModifiers.Control) => Close,
            (Key.E, KeyModifiers.Control) => AskExport,
            (Key.C, KeyModifiers.Control) => () => _ = Copy(false),
            (Key.X, KeyModifiers.Control) => () => _ = Copy(true),
            (Key.X, KeyModifiers.Control | KeyModifiers.Shift) => () => _ = CopyAll(),
            (Key.A, KeyModifiers.Control) => () => Select(Selection.All),
            (Key.D, KeyModifiers.Control) => () => Select((_, _) => null),
            (Key.I, KeyModifiers.Control) => () => Select((w, h) => Selection.Invert(Image!.Selected, w, h)),
            (Key.R, KeyModifiers.Control) => AskResize,
            (Key.U, KeyModifiers.Control) => AskColor,
            (Key.M, KeyModifiers.Control) => AskCurves,
            (Key.L, KeyModifiers.Control) => AskLevels,
            (Key.D0 or Key.NumPad0, KeyModifiers.Control) => _view.Fit,
            (Key.D1 or Key.NumPad1, KeyModifiers.Control) => () => _view.ZoomTo(1),
            (Key.OemPlus or Key.Add, KeyModifiers.Control) => () => _view.ZoomTo(_view.Zoomed * 1.25),
            (Key.OemMinus or Key.Subtract, KeyModifiers.Control) => () => _view.ZoomTo(_view.Zoomed / 1.25),
            (Key.Space, KeyModifiers.None) => () => _view.Space(true),
            (Key.Escape, KeyModifiers.None) => _inPanel ? () => _cancelPanel?.Invoke() : _view.Cancel,
            (Key.Enter, KeyModifiers.None) when _view.Tool == ImageTool.Crop && _view.CropBox != null => Crop,
            _ when _inPanel => null,
            (Key.Delete, KeyModifiers.None) => Delete,
            (Key.OemOpenBrackets, KeyModifiers.None) => () => Thicker(-1),
            (Key.OemCloseBrackets, KeyModifiers.None) => () => Thicker(1),
            (Key.Left, KeyModifiers.None or KeyModifiers.Shift) when _view.Tool == ImageTool.Move => () => _view.Nudge(-step, 0),
            (Key.Right, KeyModifiers.None or KeyModifiers.Shift) when _view.Tool == ImageTool.Move => () => _view.Nudge(step, 0),
            (Key.Up, KeyModifiers.None or KeyModifiers.Shift) when _view.Tool == ImageTool.Move => () => _view.Nudge(0, -step),
            (Key.Down, KeyModifiers.None or KeyModifiers.Shift) when _view.Tool == ImageTool.Move => () => _view.Nudge(0, step),
            (_, KeyModifiers.None) when !_busy && ImageTools.All.FirstOrDefault(t => t.Key == e.Key && t.Key != Key.None) is { } t => () => Use(t.Tool),
            _ => null
        };
        if (act == null) return;
        e.Handled = true;
        act();
    }

    void Thicker(int way)
    {
        var s = _view.Settings;
        s.BrushSize = Math.Clamp(s.BrushSize + way * Math.Max(1, s.BrushSize / 8), 1, 500);
        ShowOptions();
        _view.InvalidateVisual();
    }
}
