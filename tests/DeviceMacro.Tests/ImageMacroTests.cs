using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.App.Images;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.Tests;

public class ImageMacroTests
{
    internal static readonly SKColor Red = new(220, 30, 30), Blue = new(20, 60, 200);

    /// <summary>Red on the left and blue on the right.</summary>
    internal static ImageDoc Two(int w = 40, int h = 20)
    {
        var b = Pixel.New(w, h);
        using var c = new SKCanvas(b);
        c.Clear(Red);
        using var p = new SKPaint { Color = Blue };
        c.DrawRect(w / 2, 0, w, h, p);
        return ImageDoc.Of(b);
    }

    internal static SKColor At(ImageDoc d, int x, int y) => d.Render().GetPixel(x, y);
    internal static string Temp() => Directory.CreateTempSubdirectory().FullName;

    [Fact]
    public void Cropping_turning_and_resizing_keep_the_right_pixels()
    {
        var d = Two();
        var crop = ImageEdit.Crop(d, new(15, 5, 25, 15));
        Assert.Equal((10, 10, Red, Blue), (crop.Width, crop.Height, At(crop, 4, 5), At(crop, 5, 5)));
        var right = ImageEdit.Turn(d, true);
        Assert.Equal((20, 40, Red, Blue), (right.Width, right.Height, At(right, 10, 2), At(right, 10, 37)));
        var left = ImageEdit.Turn(d, false);
        Assert.Equal((Blue, Red), (At(left, 10, 2), At(left, 10, 37)));
        Assert.Equal((Blue, Red), (At(ImageEdit.Flip(d, true), 1, 1), At(ImageEdit.Flip(d, true), 38, 1)));
        var small = ImageEdit.Resize(d, 20, 10);
        Assert.Equal((20, 10, Red, Blue), (small.Width, small.Height, At(small, 3, 5), At(small, 16, 5)));
        var wide = ImageEdit.Canvas(d, 60, 20);
        Assert.Equal((0, Red), ((int)At(wide, 5, 5).Alpha, At(wide, 12, 5)));
        Assert.Equal((40, 20), (ImageEdit.Trim(wide).Width, ImageEdit.Trim(wide).Height));
        Assert.Throws<InvalidOperationException>(() => ImageDoc.Check(20000, 5));
        // The old version is as it was.
        Assert.Equal((40, 20, Red), (d.Width, d.Height, At(d, 0, 0)));
    }

    [Fact]
    public void Selections_are_joined_and_found_by_color()
    {
        var d = Two();
        var wand = Selection.Wand(d.Layer.Pixels!, 2, 2, 10, true)!;
        Assert.Equal(new SKRectI(0, 0, 20, 20), wand.Bounds);
        Assert.Equal(new SKRectI(20, 0, 40, 20), Selection.Invert(wand, 40, 20)!.Bounds);
        Assert.Null(Selection.Invert(Selection.All(40, 20), 40, 20));
        var filled = d.With(d.Layer with { Pixels = ImageEdit.Fill(d.Layer.Pixels!, wand, SKColors.Lime) });
        Assert.Equal((SKColors.Lime, Blue), (At(filled, 5, 5), At(filled, 30, 5)));
    }

    [Fact]
    public void Curves_and_levels_change_the_light()
    {
        var same = Adjust.Curve([(0, 0), (1, 1)]);
        Assert.All(Enumerable.Range(0, 256), i => Assert.InRange(same[i], i - 1, i + 1));
        var levels = Adjust.LevelTable(50, 200, 1);
        Assert.Equal((0, 0, 255, 255), (levels[0], levels[50], levels[200], levels[255]));
        Assert.InRange(levels[125], 126, 129);
        var gray = Pixel.Each(Two().Layer.Pixels!, Adjust.Gray).GetPixel(0, 0);
        Assert.Equal((gray.Red, gray.Red), (gray.Green, gray.Blue));
    }

    [Fact]
    public void Undo_brings_back_the_older_version()
    {
        var first = Two();
        var h = new ImageHistory(first);
        h.Add(first.Add(new() { Name = "x", Pixels = Pixel.New(40, 20) }), "New layer");
        Assert.Equal((2, "New layer", null), (h.Now.Layers.Count, h.Undoes, h.Redoes));
        Assert.True(h.Undo());
        Assert.Same(first, h.Now);
        Assert.Equal((null, "New layer"), (h.Undoes, h.Redoes));
        Assert.False(h.Undo());
        Assert.True(h.Redo());
        Assert.Equal(2, h.Now.Layers.Count);
    }

    [Fact]
    public void A_file_keeps_the_layers_and_others_join_them()
    {
        var d = Two().Add(new() { Name = "Note", Mark = new() { Kind = MarkKind.Text, A = new(3, 3), B = new(3, 3), Color = SKColors.White, Text = "Hei ä", FontSize = 9 }, Opacity = 80 });
        d = d.Add(new() { Name = "Half", Pixels = Pixel.New(40, 20), Mask = Pixel.NewMask(40, 20, 128), Visible = false, Blend = SKBlendMode.Multiply });
        string file = Path.Combine(Temp(), "a" + ImageFiles.Own), png = Path.ChangeExtension(file, ".png");
        ImageFiles.Save(d, file);
        var back = ImageFiles.Open(file);
        Assert.Equal(["Background", "Note", "Half"], back.Layers.Select(l => l.Name));
        Assert.Equal(d.Layers[1].Mark, back.Layers[1].Mark);
        Assert.Equal((80, false, SKBlendMode.Multiply, (byte)128), (back.Layers[1].Opacity, back.Layers[2].Visible, back.Layers[2].Blend, back.Layers[2].Mask!.GetPixel(3, 3).Alpha));
        Assert.Equal(d.Render().Bytes, back.Render().Bytes);
        ImageFiles.Save(d, png);
        Assert.Equal(d.Render().Bytes, ImageFiles.Open(png).Render().Bytes);
        foreach (string ending in new[] { ".jpg", ".webp", ".bmp" })
        {
            string to = Path.ChangeExtension(file, ending);
            ImageFiles.Save(Two(), to);
            var c = At(ImageFiles.Open(to), 3, 10);
            Assert.True(c.Red > 200 && c.Blue < 60, ending);
        }
        File.WriteAllText(png, "not an image");
        Assert.Throws<InvalidOperationException>(() => ImageFiles.Open(png));
        File.WriteAllText(file, "not an image");
        Assert.Throws<InvalidOperationException>(() => ImageFiles.Open(file));
    }

    internal sealed class Halver : IBackgroundRemover
    {
        public bool Ready => true;
        public Task Prepare(Action<double>? progress, CancellationToken stop) => Task.CompletedTask;
        public byte[] Look(Picture p, CancellationToken stop) => [.. Enumerable.Range(0, p.Width * p.Height).Select(i => (byte)(i % p.Width < p.Width / 2 ? 255 : 0))];
    }

    internal static Button Named(Visual w, string name) => w.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && (b.Content as string == name || AutomationProperties.GetName(b) == name));
    internal static void Press(Visual w, string name)
    {
        var b = Named(w, name);
        Assert.True(b.IsEffectivelyEnabled, name);
        b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }
    internal static async Task Until(Func<bool> ready, string what) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return ready(); }, what);
    static IEnumerable<MenuItem> Lines(ItemsControl of) => of.Items.OfType<MenuItem>().SelectMany(i => Lines(i).Prepend(i));
    internal static void Menu(ImagePart part, string name)
    {
        var item = Lines(part.GetVisualDescendants().OfType<Menu>().First()).First(i => i.Header as string == name);
        Assert.True(item.IsEnabled, name);
        item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    internal static (AppModel, MainWindow, ImagePart) Open()
    {
        File.Delete(Paths.Config);
        var model = new AppModel(new FakeKeyboard(), new FakeInput(), deck: new FakeDeck()) { Backgrounds = new Halver() };
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        UiTests.OpenPart(w, "ImageMacro");
        return (model, w, w.ImageMacro);
    }

    /// <summary>A landscape with a house, made here so that it is nobody's.</summary>
    internal static SKBitmap Scene(int w = 900, int h = 600)
    {
        var b = Pixel.New(w, h);
        using var c = new SKCanvas(b);
        using var p = new SKPaint { IsAntialias = true, Shader = SKShader.CreateLinearGradient(new(0, 0), new(0, h), [new(0x4A, 0x90, 0xD9), new(0xFB, 0xD9, 0xA5)], SKShaderTileMode.Clamp) };
        c.DrawRect(0, 0, w, h, p);
        p.Shader = null;
        void Draw(string color, Action<SKPath> make)
        {
            using var path = new SKPath();
            make(path);
            p.Color = SKColor.Parse(color);
            c.DrawPath(path, p);
        }
        Draw("#FFF3C4", x => x.AddCircle(700, 150, 55));
        Draw("#4D7C5A", x => x.AddPoly([new(0, 430), new(260, 230), new(480, 420), new(650, 300), new(900, 440), new(900, 600), new(0, 600)]));
        Draw("#6FA352", x => x.AddOval(new(-200, 410, 1100, 900)));
        Draw("#C8553D", x => x.AddRect(new(330, 380, 520, 510)));
        Draw("#5B2A22", x => x.AddPoly([new(305, 390), new(425, 295), new(545, 390)]));
        Draw("#F8E9C8", x => { x.AddRect(new(355, 410, 400, 455)); x.AddRect(new(445, 420, 490, 510)); });
        return b;
    }

    /// <summary>The place of a pixel of the image in the window.</summary>
    internal static Point Spot(MainWindow w, double x, double y) => w.ImageMacro.View.TranslatePoint(w.ImageMacro.View.ToView(new((float)x, (float)y)), w)!.Value;
    internal static void Drag(MainWindow w, double x1, double y1, double x2, double y2, RawInputModifiers with = RawInputModifiers.None) => Pull(w, Spot(w, x1, y1), Spot(w, x2, y2), with);
    internal static void Pull(MainWindow w, Point from, Point to, RawInputModifiers with = RawInputModifiers.None, string? shot = null)
    {
        w.MouseMove(from, with);
        w.MouseDown(from, Avalonia.Input.MouseButton.Left, with);
        w.MouseMove((from + to) / 2, with | RawInputModifiers.LeftMouseButton);
        w.MouseMove(to, with | RawInputModifiers.LeftMouseButton);
        if (shot != null) UiTests.Shot(w, shot);
        w.MouseUp(to, Avalonia.Input.MouseButton.Left, with);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task The_editor_edits_an_image()
    {
        var (model, w, part) = Open();
        using var _ = model;
        UiTests.Shot(w, "im-1-empty");
        Assert.True(part.Saved);
        part.SetImage(ImageDoc.Of(Scene()), "House.png");
        Dispatcher.UIThread.RunJobs();
        Assert.False(part.Saved);
        void Drag(double x1, double y1, double x2, double y2) => ImageMacroTests.Drag(w, x1, y1, x2, y2);
        part.Use(ImageTool.Arrow);
        Drag(180, 180, 330, 330);
        Assert.Equal(MarkKind.Arrow, part.Image!.Layer.Mark!.Kind);
        part.Use(ImageTool.Rectangle);
        Drag(290, 280, 560, 530);
        part.Use(ImageTool.Brush);
        Drag(620, 520, 800, 540);
        Assert.NotNull(part.Image.Layer.Pixels);
        part.View.Settings.HideWith = HideWith.Box;
        part.Use(ImageTool.Hide);
        Drag(630, 80, 770, 220);
        part.Use(ImageTool.SelectEllipse);
        Drag(60, 60, 260, 200);
        Assert.InRange(part.Image.Selected!.Bounds.Width, 195, 205);
        UiTests.Shot(w, "im-2-tools");
        int layers = part.Image.Layers.Count;
        Press(part, "New layer");
        Assert.Equal(layers + 1, part.Image.Layers.Count);
        w.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(layers, part.Image.Layers.Count);
        Menu(part, "Crop to the selection");
        Assert.InRange(part.Image.Width, 195, 205);
        Press(part, "Undo");
        Assert.Equal(900, part.Image.Width);

        string file = Path.Combine(Temp(), "saved.png");
        part.AskPlace = o => Task.FromResult<string?>(file);
        Press(part, "Save");
        await Until(() => part.Saved && !part.Busy, "the save");
        Assert.Contains("layers are joined", part.Told);
        Assert.Equal(900, ImageFiles.Open(file).Width);
        Menu(part, "Close");
        Assert.Null(part.Image);
        w.Close();
    }

    [AvaloniaFact]
    public async Task The_advanced_tools_work()
    {
        var (model, w, part) = Open();
        using var _ = model;
        part.SetImage(ImageDoc.Of(Scene()), "House.png");
        Dispatcher.UIThread.RunJobs();
        Menu(part, "Curves…");
        var curve = part.GetVisualDescendants().OfType<CurveView>().Single();
        curve.Set(0.5, 0.8);
        await Task.Delay(300);
        UiTests.Shot(w, "im-3-curves");
        var before = At(part.Image!, 400, 550);
        Press(part, "OK");
        await Until(() => !part.Busy && part.Image!.Layer.Pixels!.GetPixel(400, 550) != before, "the curves");
        Assert.True(At(part.Image!, 400, 550).Green > before.Green);

        foreach (var (name, shot) in new[] { ("Levels…", "levels"), ("Colors…", "colors"), ("Change the size…", "size"), ("Room around the image…", "room"), ("Turn by an angle…", "turn"), ("Export…", "export"), ("Remove the background…", "background") })
        {
            Menu(part, name);
            await Task.Delay(shot == "export" ? 900 : 50);
            UiTests.Shot(w, "im-4-" + shot);
            Press(part, "Cancel");
        }
        await part.RemoveBackground(new Halver());
        Assert.StartsWith("The background is hidden", part.Told);
        Assert.Equal((255, 0), ((int)At(part.Image!, 100, 100).Alpha, (int)At(part.Image!, 800, 100).Alpha));
        Dispatcher.UIThread.RunJobs();
        Assert.True(part.View.OnMask);
        UiTests.Shot(w, "im-5-mask");
        Menu(part, "Turn the mask around");
        Assert.Equal(0, At(part.Image!, 100, 100).Alpha);
        Menu(part, "Mask into the pixels");
        Assert.Null(part.Image!.Layer.Mask);
        Assert.Equal(0, part.Image.Layer.Pixels!.GetPixel(100, 100).Alpha);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Saving_as_JPG_asks_for_the_background()
    {
        var (model, w, part) = Open();
        using var _ = model;
        string folder = Temp(), file = Path.Combine(folder, "a.jpg");
        part.AskPlace = o => Task.FromResult<string?>(file);
        bool Asks() => part.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text?.Contains("JPG can't have them") == true);
        // Without see-through parts there is nothing to ask.
        part.SetImage(ImageDoc.Of(Scene()), "House.png");
        Press(part, "Save");
        await Until(() => part.Saved && !part.Busy, "the save");
        await part.RemoveBackground(new Halver());
        UiTests.Shot(w, "back-0-squares");
        Press(part, "Save");
        await Until(Asks, "the question");
        UiTests.Shot(w, "back-1-auto");
        part.GetVisualDescendants().OfType<Button>().Last(b => b.IsEffectivelyVisible && b.Content as string == "Cancel").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Until(() => !Asks() && !part.Busy, "the end");
        Assert.False(part.Saved);
        Press(part, "Save");
        await Until(Asks, "the question again");
        part.GetVisualDescendants().OfType<ComboBox>().Single(c => c.IsEffectivelyVisible && AutomationProperties.GetName(c) == "Background").SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Press(part, "#3CCB7F");
        UiTests.Shot(w, "back-2-own");
        part.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content as string == "Save").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Until(() => part.Saved && !part.Busy, "the save with a color");
        var c = ImageFiles.Open(file).Render().GetPixel(800, 300);
        Assert.True(Math.Abs(c.Red - 0x3C) < 5 && Math.Abs(c.Green - 0xCB) < 5 && Math.Abs(c.Blue - 0x7F) < 5, $"{c}");
        // The editor still has it see-through, and the same file is not asked about again.
        Assert.Equal(0, part.Image!.Render().GetPixel(800, 300).Alpha);
        Press(part, "New layer");
        Press(part, "Save");
        await Until(() => part.Saved && !part.Busy, "the second save");

        Menu(part, "Export…");
        part.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible && c.ItemCount == 4).SelectedIndex = 1;
        await Until(() => part.GetVisualDescendants().OfType<ComboBox>().Any(c => c.IsEffectivelyVisible && AutomationProperties.GetName(c) == "Background"), "the choice in Export");
        await Task.Delay(300);
        UiTests.Shot(w, "back-3-export");
        w.Close();
    }

    [AvaloniaFact]
    public async Task An_image_goes_to_macros_keys_and_other_formats()
    {
        var (model, w, part) = Open();
        using var _ = model;
        part.SetImage(ImageDoc.Of(Scene()), "House.png");
        Menu(part, "Make a macro that finds this");
        Assert.Contains("at most 600", part.Told);
        part.SetImage(Two(), "Two.png");
        Menu(part, "Make a macro that finds this");
        var macro = model.Config.Macros.Single(m => m.Name == "Find Two");
        var picture = Picture.Parse(macro.Steps.Single().Image!);
        Assert.Equal((40, 20), (picture!.Width, picture.Height));
        await Until(() => model.Devices.OfType<DeckSession>().Any(), "the deck");
        Menu(part, "To a Stream Deck key…");
        UiTests.Shot(w, "im-6-deck");
        var deck = model.Devices.OfType<DeckSession>().First();
        var place = new DeckPlace(deck.Page, "1,0");
        Press(part, place.Name);
        Assert.NotNull(model.ProfileOf(deck.Device).DeckLookOf(place)?.Image);

        string folder = Temp(), one = Path.Combine(folder, "one.png"), bad = Path.Combine(folder, "bad.png");
        ImageFiles.Save(ImageDoc.Of(Scene()), one);
        File.WriteAllText(bad, "x");
        for (int i = 0; i < 2; i++) await part.Convert([one, bad], ".jpg", 80, 300);
        Assert.Contains("bad.png", part.Told);
        Assert.Equal((300, 200), (ImageFiles.Open(Path.Combine(folder, "one 2.jpg")).Width, ImageFiles.Open(Path.Combine(folder, "one.jpg")).Height));
        var next = w.NewImageWindow((Two(), "Other", null));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Other * - ImageMacro", next.Title);
        w.Close();
    }

    [AvaloniaFact]
    public async Task The_QR_tool_makes_a_code()
    {
        var (model, w, part) = Open();
        using var _ = model;
        Press(part, "QR code");
        TextBlock? Says(string text) => part.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.IsEffectivelyVisible && t.Text?.StartsWith(text) == true);
        TextBox Box(string name) => part.GetVisualDescendants().OfType<TextBox>().First(t => AutomationProperties.GetName(t) == name);
        await Until(() => Says("Write what the code has") != null, "the hint");
        Press(part, "Open in the editor");
        Assert.Null(part.Image);
        Box("Address").Text = "example.com";
        await Until(() => Says("The code can be read.") != null, "the code");
        UiTests.Shot(w, "qr-1-content");
        Press(part, "Colors");
        UiTests.Shot(w, "qr-2-colors");
        Press(part, "Look Ocean");
        // A tool on the left has the same name as this page.
        part.GetVisualDescendants().OfType<Button>().Last(b => b.IsEffectivelyVisible && b.Content as string == "Shapes").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Press(part, "Squares of the code: Dots");
        await Until(() => Says("The code can be read.") != null, "the look");
        UiTests.Shot(w, "qr-3-shapes");
        Press(part, "Logo");
        Press(part, "Logo Link");
        await Task.Delay(400);
        await Until(() => Says("The code can be read.") != null, "the logo");
        UiTests.Shot(w, "qr-4-logo");
        // The button, and Ctrl+C with the cursor in a text or elsewhere.
        async Task Copied(Action copy, bool image)
        {
            var board = TopLevel.GetTopLevel(w)!.Clipboard!;
            await board.ClearAsync();
            copy();
            for (int i = 0; i < 20; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(10); }
            Assert.Equal(image, await board.TryGetBitmapAsync() != null);
            if (image) Assert.Equal("Copied 1000 x 1000 pixels.", part.Told);
        }
        void CtrlC()
        {
            w.KeyPress(Key.C, RawInputModifiers.Control, PhysicalKey.C, "c");
            w.KeyRelease(Key.C, RawInputModifiers.Control, PhysicalKey.C, "c");
            Dispatcher.UIThread.RunJobs();
        }
        // The editor's own Copy is above it, and waits.
        await Copied(() => part.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Copy").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)), true);
        Press(part, "Content");
        Box("Address").Focus();
        Box("Address").ClearSelection();
        await Copied(CtrlC, true);
        Box("Address").SelectAll();
        await Copied(CtrlC, false);
        Named(part, "Logo").Focus();
        await Copied(CtrlC, true);
        UiTests.Shot(w, "qr-8-copy");
        string folder = Temp();
        part.AskPlace = o => Task.FromResult<string?>(Path.Combine(folder, "code"));
        foreach (string kind in new[] { "PNG", "SVG", "PDF" })
        {
            Press(part, kind + "…");
            await Until(() => File.Exists(Path.Combine(folder, "code." + kind.ToLowerInvariant())) && part.Told.EndsWith(kind.ToLowerInvariant()), kind);
        }
        string? Read(SKBitmap b) => CodeReader.Read(new Picture(b.Width, b.Height, b.Bytes)).SingleOrDefault()?.Text;
        Assert.Equal("https://example.com", Read(ImageFiles.Open(Path.Combine(folder, "code.png")).Render()));
        Press(part, "Size");
        UiTests.Shot(w, "qr-5-size");
        Press(part, "Open in the editor");
        Assert.Equal((1000, "https://example.com"), (part.Image!.Width, Read(part.Image.Render())));

        // On top of another image.
        part.SetImage(ImageDoc.Of(Scene()), "House.png");
        Press(part, "QR code");
        Press(part, "Content");
        var kinds = part.GetVisualDescendants().OfType<ComboBox>().First(c => c.ItemCount == 10);
        for (int i = 0; i < 10; i++)
        {
            kinds.SelectedIndex = i;
            Dispatcher.UIThread.RunJobs();
            if (i is 5 or 6 or 8) UiTests.Shot(w, $"qr-6-kind-{i}");
            kinds = part.GetVisualDescendants().OfType<ComboBox>().First(c => c.ItemCount == 10);
        }
        kinds.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Box("Text").Text = "Moi";
        await Task.Delay(300);
        await Until(() => Says("The code can be read.") != null, "the text");
        Press(part, "Add as a layer");
        Assert.Equal((2, 900, "Moi"), (part.Image.Layers.Count, part.Image.Width, Read(part.Image.Render())));
        UiTests.Shot(w, "qr-7-layer");
        w.Close();
    }
}

public class BackgroundTests
{
    static readonly SKColor Cream = new(240, 230, 200);

    /// <param name="draw">On a see-through image of 100 x 80.</param>
    static SKColor Back(Action<SKCanvas, SKPaint> draw)
    {
        using var b = Pixel.New(100, 80);
        using var c = new SKCanvas(b);
        using var p = new SKPaint { IsAntialias = true };
        draw(c, p);
        return BackColor.For(b);
    }

    [Fact]
    public void The_background_is_chosen_from_the_image()
    {
        SKColor With(SKColor around, Action<SKCanvas, SKPaint> cut) => Back((c, p) => { c.Clear(around); (p.Color, p.BlendMode) = (SKColors.Transparent, SKBlendMode.Src); cut(c, p); });
        // A hole in the middle, and one that reaches an edge.
        Assert.Equal(Cream, With(Cream, (c, p) => c.DrawCircle(50, 40, 20, p)));
        Assert.Equal(Cream, With(Cream, (c, p) => c.DrawRect(50, 20, 50, 30, p)));
        Assert.Equal(SKColors.White, With(new(253, 252, 254), (c, p) => c.DrawCircle(50, 40, 20, p)));
        // A person whose shirt is at the bottom has no background left.
        Assert.Equal(SKColors.White, Back((c, p) => { p.Color = new(30, 60, 160); c.DrawRect(0, 62, 100, 18, p); p.Color = new(180, 130, 100); c.DrawCircle(50, 40, 20, p); }));
        // White would hide a white logo.
        Assert.Equal(SKColors.Black, Back((c, p) => { p.Color = SKColors.White; c.DrawCircle(50, 40, 20, p); }));
        Assert.Equal(SKColors.White, Back((_, _) => { }));
    }

    [Fact]
    public void A_file_gets_the_background()
    {
        using var b = Pixel.New(40, 40);
        b.SetPixel(20, 20, SKColors.Red);
        foreach (string ending in new[] { ".jpg", ".bmp" })
        {
            var c = ImageFiles.Read(new MemoryStream(ImageFiles.Encode(b, ending, 92, new(30, 90, 200))), "x").GetPixel(2, 2);
            Assert.True(Math.Abs(c.Red - 30) < 4 && Math.Abs(c.Green - 90) < 4 && Math.Abs(c.Blue - 200) < 4, ending);
        }
        Assert.Equal(0, ImageFiles.Read(new MemoryStream(ImageFiles.Encode(b, ".png", 92, SKColors.Blue)), "x").GetPixel(2, 2).Alpha);
    }

    [Fact]
    public void A_picture_is_shrunk_and_the_answer_is_grown_back()
    {
        var bytes = new byte[640 * 400 * 4];
        for (int i = 0; i < bytes.Length; i += 4) (bytes[i + 2], bytes[i + 3]) = (255, 255);
        var small = BackgroundRemover.Shrink(new Picture(640, 400, bytes));
        // All of it is red, which comes first.
        Assert.True(small[0] > 2 && small[small.Length / 3] < -1.9 && small[^1] < -1.7);
        byte[] big = BackgroundRemover.Grow([0.2f, 0.7f, 0.2f, 0.7f], 100, 60);
        Assert.Equal((6000, 0, 255), (big.Length, (int)big[0], (int)big[99]));
        Assert.InRange(big[50], 120, 136);
    }
}
