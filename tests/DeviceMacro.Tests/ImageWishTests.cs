using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.App.Images;
using DeviceMacro.Core;
using SkiaSharp;
using static DeviceMacro.Tests.ImageMacroTests;

namespace DeviceMacro.Tests;

/// <summary>Tabs, selections, writing and the other things that were asked for after the first version of ImageMacro.</summary>
public class ImageWishTests
{
    static void Jobs() => Dispatcher.UIThread.RunJobs();
    static void Push(MainWindow w, Key key, RawInputModifiers with = RawInputModifiers.None)
    {
        w.KeyPress(key, with, PhysicalKey.None, null);
        w.KeyRelease(key, with, PhysicalKey.None, null);
        Jobs();
    }
    static T One<T>(Visual w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().First(c => c.IsEffectivelyVisible && AutomationProperties.GetName(c) == name);
    static bool Says(Visual w, string text) => w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text?.Contains(text) == true);
    static (AppModel, MainWindow, ImagePart) OpenScene()
    {
        var (model, w, part) = Open();
        part.SetImage(ImageDoc.Of(Scene()), "House.png");
        Jobs();
        return (model, w, part);
    }
    static int Count(Selection? s, int w, int h)
    {
        int n = 0;
        if (s != null)
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) if (s.Mask.GetPixel(x, y).Alpha > 127) n++;
        return n;
    }
    static Selection Rect(int l, int t, int r, int b)
    {
        using var p = new SKPath();
        p.AddRect(new(l, t, r, b));
        return Selection.Of(p, 100, 100)!;
    }

    [Theory]
    [InlineData(SelectHow.New, 400)]
    [InlineData(SelectHow.Add, 700)]
    [InlineData(SelectHow.Subtract, 300)]
    [InlineData(SelectHow.Both, 100)]
    [InlineData(SelectHow.One, 600)]
    public void Selections_are_joined_in_five_ways(SelectHow how, int pixels) => Assert.Equal(pixels, Count(Selection.Join(Rect(0, 0, 20, 20), Rect(10, 10, 30, 30), how), 100, 100));

    [Fact]
    public void The_outline_of_a_selection_is_whole_lines()
    {
        Assert.Equal(4, Assert.Single(Rect(10, 10, 30, 30).Contours).Length);
        var ring = Selection.Join(Rect(0, 0, 30, 30), Rect(10, 10, 20, 20), SelectHow.Subtract)!;
        Assert.Equal(2, ring.Contours.Count());
        Assert.Equal(new SKRectI(40, 40, 60, 60), Rect(0, 0, 10, 10).Moved(new(40, 40, 60, 60))!.Bounds);
    }

    [AvaloniaFact]
    public void Selecting_has_ways_and_sizes()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        part.Use(ImageTool.SelectEllipse);
        Drag(w, 100, 100, 400, 300);
        UiTests.Shot(w, "wish-select-ellipse");
        part.Use(ImageTool.Lasso);
        var from = Spot(w, 500, 100);
        w.MouseMove(from);
        w.MouseDown(from, Avalonia.Input.MouseButton.Left);
        for (int i = 0; i <= 40; i++) w.MouseMove(Spot(w, 600 + 100 * Math.Cos(Math.PI + i * 0.14), 100 + 90 * Math.Sin(i * 0.2) + i * 4));
        UiTests.Shot(w, "wish-select-lasso-1");
        w.MouseUp(Spot(w, 600, 260), Avalonia.Input.MouseButton.Left);
        Jobs();
        Assert.True(part.Image!.Selected!.Bounds.Left > 450);
        part.Use(ImageTool.SelectBox);
        Press(part, "Add");
        Drag(w, 100, 100, 200, 200);
        Assert.Equal(100, part.Image.Selected!.Bounds.Left);
        UiTests.Shot(w, "wish-select-added");
        Press(part, "New selection");
        var size = One<ComboBox>(part, "Size of the selection");
        size.SelectedIndex = 1;
        Jobs();
        One<NumericUpDown>(part, "Selection width").Value = 120;
        One<NumericUpDown>(part, "Selection height").Value = 90;
        Drag(w, 300, 300, 301, 300);
        Assert.Equal((120, 90), (part.Image.Selected!.Bounds.Width, part.Image.Selected.Bounds.Height));
        One<ComboBox>(part, "Size of the selection").SelectedIndex = 2;
        Jobs();
        Drag(w, 100, 100, 420, 200);
        Assert.Equal((320, 180), (part.Image.Selected!.Bounds.Width, part.Image.Selected.Bounds.Height));
        UiTests.Shot(w, "wish-select-ratio");

        // The selection moves, and the image does not.
        var before = part.Image.Layers;
        part.Use(ImageTool.MoveSelection);
        Drag(w, 200, 200, 300, 250);
        Assert.Equal(new SKRectI(200, 150, 520, 330), part.Image.Selected!.Bounds);
        Assert.Same(before, part.Image.Layers);
        Pull(w, Spot(w, 520, 330), Spot(w, 560, 400));
        Assert.Equal(new SKRectI(200, 150, 560, 400), part.Image.Selected!.Bounds);
        UiTests.Shot(w, "wish-select-move");
        w.Close();
    }

    [AvaloniaFact]
    public void Sliders_are_long_and_exact()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        foreach (var t in new[] { ImageTool.Wand, ImageTool.Fill, ImageTool.Brush, ImageTool.Eraser, ImageTool.Text, ImageTool.Rectangle, ImageTool.Hide })
        {
            part.Use(t);
            Jobs();
            UiTests.Shot(w, $"wish-slider-{t}");
        }
        part.Use(ImageTool.Brush);
        Jobs();
        var s = part.View.Settings;
        var bar = One<Slider>(part, "Size slider");
        // Every size can be written, and the slider stays with it.
        foreach (int size in new[] { 1, 2, 3, 50, 499, 500 })
        {
            One<NumericUpDown>(part, "Size").Value = size;
            Assert.Equal(size, s.BrushSize);
        }
        bar.Value = bar.Maximum / 2;
        Assert.InRange(s.BrushSize, 120, 130);
        int was = s.BrushSize;
        var at = bar.TranslatePoint(new(bar.Bounds.Width / 2, bar.Bounds.Height / 2), w)!.Value;
        w.MouseWheel(at, new(0, 1));
        Jobs();
        Assert.Equal(was + 1, s.BrushSize);
        bar.Focus();
        Push(w, Key.Left);
        Push(w, Key.Left);
        Assert.Equal(was - 1, s.BrushSize);
        w.Close();
    }

    [Fact]
    public void Tools_with_new_names_keep_their_shortcuts()
    {
        var c = new Config { ImageKeys = { ["Tools: Hand"] = "Ctrl+H", ["Tools: Move the selection"] = "" } };
        string file = Path.Combine(Temp(), "config.json");
        c.Save(file);
        Assert.Equal([("Tools: Move selection", ""), ("Tools: Pan", "Ctrl+H")], Config.Load(file, out _).ImageKeys.OrderBy(k => k.Key).Select(k => (k.Key, k.Value)));
        Assert.All(new[] { "Pan", "Move selected pixels", "Move selection" }, n => Assert.Contains(ImageTools.All, t => t.Name == n));
    }

    [AvaloniaFact]
    public void The_point_of_the_wand_moves()
    {
        var (model, w, part) = Open();
        using var _ = model;
        part.SetImage(Two(400, 200), "Two.png");
        Jobs();
        part.Use(ImageTool.Wand);
        Drag(w, 50, 50, 50, 50);
        Assert.Equal(new SKRectI(0, 0, 200, 200), part.Image!.Selected!.Bounds);
        UiTests.Shot(w, "wish-wand");
        Drag(w, 50, 50, 300, 100);
        Assert.Equal(new SKRectI(200, 0, 400, 200), part.Image.Selected!.Bounds);
        // By the sign beside it.
        Pull(w, Spot(w, 300, 100) + new Point(20, 20), Spot(w, 100, 100) + new Point(20, 20));
        Assert.Equal(new SKRectI(0, 0, 200, 200), part.Image.Selected!.Bounds);
        w.Close();
    }

    [AvaloniaFact]
    public void The_canvas_grows_from_its_edges()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        Pull(w, Spot(w, 900, 300) + new Point(12, 0), Spot(w, 1000, 300) + new Point(12, 0), shot: "wish-canvas");
        Assert.Equal((1000, 600, 0), (part.Image!.Width, part.Image.Height, (int)At(part.Image, 950, 300).Alpha));
        var was = At(part.Image, 100, 100);
        Pull(w, Spot(w, 0, 0) + new Point(-12, -12), Spot(w, -50, -20) + new Point(-12, -12));
        Assert.Equal((1050, 620, was), (part.Image.Width, part.Image.Height, At(part.Image, 150, 120)));
        Pull(w, Spot(w, 500, 620) + new Point(25 * part.View.Zoomed, 12), Spot(w, 500, 520) + new Point(25 * part.View.Zoomed, 12));
        Assert.Equal(520, part.Image.Height);
        w.Close();
    }

    [AvaloniaFact]
    public async Task The_image_stays_in_its_place_when_its_edge_is_dragged()
    {
        var (model, w, part) = Open();
        using var _ = model;
        part.SetImage(Two(400, 200), "Two.png");
        Jobs();
        // The middle of the picture, where the colors meet.
        var (place, zoom) = (Spot(w, 200, 100), part.View.Zoomed);
        void Same(double x, double y)
        {
            Assert.Equal(zoom, part.View.Zoomed);
            Assert.InRange(Point.Distance(place, Spot(w, x, y)), 0, 0.01);
        }
        Pull(w, Spot(w, 400, 100) + new Point(12, 0), Spot(w, 460, 100) + new Point(12, 0));
        Same(200, 100);
        Pull(w, Spot(w, 0, 0) + new Point(-12, -12), Spot(w, -50, -20) + new Point(-12, -12));
        Assert.Equal((510, 220), (part.Image!.Width, part.Image.Height));
        Same(250, 120);
        UiTests.Shot(w, "wish-canvas-stays");
        // The same on another tab and back, and when it is undone and done again.
        part.AddTab(Two(), "Other.png");
        Press(part, "Tab Two.png");
        Same(250, 120);
        part.View.Focus();
        Push(w, Key.Z, RawInputModifiers.Control);
        Same(200, 100);
        Push(w, Key.Y, RawInputModifiers.Control);
        Same(250, 120);
        // A new size in the menu shows all of it again.
        Menu(part, "Turn right");
        await Until(() => !part.Busy, "the turn");
        Assert.NotEqual(place, Spot(w, 250, 120));
        w.Close();
    }

    [AvaloniaFact]
    public void Text_is_written_on_the_image()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        part.Use(ImageTool.Text);
        part.View.Settings.FontSize = 60;
        Drag(w, 100, 150, 100, 150);
        Jobs();
        Assert.Single(part.Image!.Layers);
        w.KeyTextInput("Hello");
        Jobs();
        UiTests.Shot(w, "wish-text-1");
        Push(w, Key.Escape);
        Assert.Equal((2, "Hello"), (part.Image.Layers.Count, part.Image.Layer.Mark!.Text));
        // Stretched, the lines are as wide as the frame. Turned, it stays where it is.
        part.Use(ImageTool.Move);
        var m = part.Image.Layer.Mark!;
        var b = m.Bounds;
        Pull(w, Spot(w, b.Right, b.MidY) + new Point(9, 0), Spot(w, b.Right + 300, b.MidY) + new Point(9, 0));
        Assert.InRange(part.Image.Layer.Mark!.Wide, b.Width + 250, b.Width + 350);
        b = part.Image.Layer.Mark!.Bounds;
        Pull(w, Spot(w, b.MidX, b.Top) + new Point(0, -35), Spot(w, b.MidX + 200, b.MidY - 100));
        Assert.InRange(part.Image.Layer.Mark!.Angle, 30, 80);
        UiTests.Shot(w, "wish-text-2");
        part.Use(ImageTool.Text);
        Drag(w, b.MidX, b.MidY, b.MidX, b.MidY);
        Jobs();
        w.KeyTextInput("Another text that is long and goes on many lines");
        Jobs();
        UiTests.Shot(w, "wish-text-3");
        Pull(w, Spot(w, 20, 580), Spot(w, 20, 580));
        Assert.Equal((2, "Another text that is long and goes on many lines"), (part.Image.Layers.Count, part.Image.Layer.Mark!.Text));
        Push(w, Key.Z, RawInputModifiers.Control);
        Assert.Equal("Hello", part.Image.Layer.Mark!.Text);
        w.Close();
    }

    [AvaloniaFact]
    public void Letters_are_bold_italic_underlined_and_crossed_out()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        part.Use(ImageTool.Text);
        part.View.Settings.FontSize = 70;
        Drag(w, 60, 150, 60, 150);
        Jobs();
        w.KeyTextInput("Hello");
        Press(part, "Underline");
        Press(part, "Strikethrough");
        Push(w, Key.I, RawInputModifiers.Control);
        // The field still has the keys.
        w.KeyTextInput(" you");
        Jobs();
        Assert.Equal(Ui.Chosen, One<Button>(part, "Italic").Background);
        UiTests.Shot(w, "wish-letters-1");
        Push(w, Key.Escape);
        var all = Letters.Italic | Letters.Underline | Letters.Strikethrough;
        Assert.Equal(("Hello you", all), (part.Image!.Layer.Mark!.Text, part.Image.Layer.Mark.Letters));
        // A ready text is changed with the same buttons, and a file keeps how it looks.
        part.Use(ImageTool.Move);
        Press(part, "Bold");
        Press(part, "Italic");
        Assert.Equal(all ^ Letters.Italic | Letters.Bold, part.Image.Layer.Mark!.Letters);
        UiTests.Shot(w, "wish-letters-2");
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ImageFiles.Own);
        ImageFiles.Save(part.Image, file);
        Assert.Equal(part.Image.Layer.Mark, ImageFiles.Open(file).Layer.Mark);
        File.Delete(file);
        w.Close();
    }

    [AvaloniaTheory]
    [InlineData(Letters.Plain, false, false)]
    [InlineData(Letters.Underline, true, false)]
    [InlineData(Letters.Strikethrough, false, true)]
    public void A_line_goes_under_or_through_the_letters(Letters look, bool under, bool through)
    {
        using var b = new SKBitmap(300, 130);
        using (var canvas = new SKCanvas(b)) new Mark { Kind = MarkKind.Text, Text = "i i", FontSize = 100, Letters = look }.Draw(canvas);
        var m = new Mark { Kind = MarkKind.Text, Text = "i i", FontSize = 100 };
        // Between the letters there is only the line.
        int x = (int)(m.TextRoom.Width / 2);
        Assert.Equal((under, through), (b.GetPixel(x, 111).Alpha > 200, b.GetPixel(x, 71).Alpha > 200));
    }

    [Fact]
    public void Blurring_keeps_the_edges()
    {
        var b = Pixel.Blur(Two(400, 200).Layer.Pixels!, 30);
        foreach (var (x, y) in new[] { (0, 0), (399, 0), (0, 199), (399, 199), (200, 0) }) Assert.Equal(255, b.GetPixel(x, y).Alpha);
        Assert.Equal(220, b.GetPixel(0, 0).Red, 3.0);
        Assert.InRange(b.GetPixel(200, 100).Red, 100, 140);
    }

    [AvaloniaFact]
    public async Task Blur_and_pixelate_are_one_tool()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        var first = part.Image!.Render();
        bool Same(int x, int y) => part.Image!.Render().GetPixel(x, y) == first.GetPixel(x, y);
        part.Use(ImageTool.Hide);
        part.View.Settings.Strength = 30;
        part.View.Settings.BrushSize = 80;
        Drag(w, 360, 420, 500, 420);
        Assert.False(Same(357, 420));
        Assert.True(Same(357, 520));
        UiTests.Shot(w, "wish-hide-pen");
        Push(w, Key.Z, RawInputModifiers.Control);
        Assert.True(Same(357, 420));
        Press(part, "Blur");
        Press(part, "Layer");
        await Task.Delay(400);
        UiTests.Shot(w, "wish-hide-layer");
        Assert.True(Same(357, 420));
        Press(part, "Apply");
        await Until(() => !part.Busy, "the blur");
        Assert.False(Same(357, 420));
        w.Close();
    }

    [AvaloniaFact]
    public async Task Layers_are_dragged_and_joined()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        Press(part, "New layer");
        Press(part, "New layer");
        string[] Names() => [.. part.Image!.Layers.Select(l => l.Name)];
        Assert.Equal(["Background", "Layer 2", "Layer 3"], Names());
        Point On(string name)
        {
            var c = One<Control>(part, "Layer " + name);
            return c.TranslatePoint(new(c.Bounds.Width / 2, c.Bounds.Height / 2), w)!.Value;
        }
        Pull(w, On("Layer 3"), On("Background") + new Point(0, 15), shot: "wish-layers");
        Assert.Equal(["Layer 3", "Background", "Layer 2"], Names());
        Push(w, Key.Z, RawInputModifiers.Control);
        Assert.Equal(["Background", "Layer 2", "Layer 3"], Names());
        Press(part, "Join all layers");
        await Until(() => !part.Busy, "the join");
        Assert.Single(part.Image!.Layers);
        w.Close();
    }

    [AvaloniaFact]
    public void The_eraser_can_be_a_box()
    {
        var (model, w, part) = Open();
        using var _ = model;
        part.SetImage(Two(400, 200), "Two.png");
        Jobs();
        part.Use(ImageTool.Eraser);
        Press(part, "Box");
        (part.View.Settings.BrushSize, part.View.Settings.Hardness) = (40, 100);
        Drag(w, 100, 100, 100, 100);
        Assert.Equal((0, 255), ((int)At(part.Image!, 117, 117).Alpha, (int)At(part.Image!, 125, 100).Alpha));
        UiTests.Shot(w, "wish-eraser");
        w.Close();
    }

    [AvaloniaFact]
    public async Task Images_are_on_tabs()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        part.AddTab(Two(400, 200), "Two.png");
        part.AddTab(Two(200, 400), "Third.png");
        Jobs();
        Assert.Equal((3, 200), (part.Tabs, part.Image!.Width));
        UiTests.Shot(w, "wish-tabs");
        part.Use(ImageTool.Move);
        Press(part, "New layer");
        // Each has an undo of its own.
        var tab = One<Control>(part, "Tab Two.png");
        var at = tab.TranslatePoint(new(8, tab.Bounds.Height / 2), w)!.Value;
        Pull(w, at, at);
        Assert.Equal((400, 1), (part.Image!.Width, part.Image.Layers.Count));
        // To a window of its own.
        Press(part, "Own window Two.png");
        Assert.Equal(2, part.Tabs);
        // What is not saved is asked about.
        Press(part, "Close House.png");
        Assert.Equal((2, 900), (part.Tabs, part.Image!.Width));
        UiTests.Shot(w, "wish-tabs-close");
        string folder = Temp(), file = Path.Combine(folder, "a.png");
        part.AskPlace = o => Task.FromResult<string?>(file);
        Push(w, Key.Escape);
        Press(part, "Save");
        await Until(() => part.Saved && !part.Busy, "the save");
        for (int i = 0; i < 7; i++) part.AddTab(Two(), $"More {i}.png");
        Jobs();
        UiTests.Shot(w, "wish-tabs-many");
        w.Width = 1000;
        Jobs();
        UiTests.Shot(w, "wish-tabs-narrow");
        for (int i = 0; i < 7; i++) Press(part, $"Own window More {i}.png");
        Press(part, "Close a.png");
        Assert.Equal((1, 2), (part.Tabs, part.Image!.Layers.Count));
        w.Close();
    }

    [AvaloniaFact]
    public async Task What_is_dropped_asks_where_it_goes()
    {
        var (model, w, part) = Open();
        using var _ = model;
        string folder = Temp(), small = Path.Combine(folder, "small.png"), big = Path.Combine(folder, "big.png");
        ImageFiles.Save(Two(), small);
        ImageFiles.Save(Two(2000, 500), big);
        ImageAdd next = ImageAdd.Ask;
        int asked = 0;
        part.AskWhere = ask =>
        {
            asked++;
            ask.Show();
            Jobs();
            UiTests.Shot(ask, "wish-add-" + asked);
            if (next != ImageAdd.Ask) Press(ask, next switch { ImageAdd.Expand => "Expand canvas", ImageAdd.Keep => "Keep canvas size", _ => "New tab" });
            else ask.Close(false);
            return Task.FromResult(next != ImageAdd.Ask);
        };
        // Nothing is open yet, so there is nothing to ask.
        await part.Add([small]);
        Assert.Equal((0, 40, 1), (asked, part.Image!.Width, part.Tabs));
        await part.Add([big]);
        Assert.Equal((1, 40, 1), (asked, part.Image.Width, part.Tabs));
        next = ImageAdd.Keep;
        await part.Add([big]);
        Assert.Equal((40, 20, 2), (part.Image.Width, part.Image.Height, part.Image.Layers.Count));
        // It has its own size, and what is over the edges comes in sight when it is moved.
        Assert.Equal((Red, Blue), (At(part.Image, 0, 10), At(part.Image, 39, 10)));
        Drag(w, 10, 5, 110, 5);
        Assert.Equal((Red, Red), (At(part.Image, 0, 10), At(part.Image, 39, 10)));
        Drag(w, 10, 5, -190, 5);
        Assert.Equal((Blue, Blue), (At(part.Image, 0, 10), At(part.Image, 39, 10)));
        next = ImageAdd.Expand;
        await part.Add([big]);
        Assert.Equal((2000, 500, 3, 1), (part.Image.Width, part.Image.Height, part.Image.Layers.Count, part.Tabs));
        next = ImageAdd.Tab;
        await part.Add([big]);
        Assert.Equal((2000, 1, 2), (part.Image.Width, part.Image.Layers.Count, part.Tabs));
        // The answer can be kept.
        model.Config.ImageAdd = ImageAdd.Keep;
        await part.Add([small]);
        Assert.Equal((4, 2, 2), (asked, part.Image.Layers.Count, part.Tabs));
        w.Close();
    }

    [AvaloniaFact]
    public async Task A_new_image_has_ready_sizes()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        foreach (var (g, all) in ImageSizes.All) Assert.Equal(all.Length, all.Select(s => s.Name).Distinct().Count());
        part.AskSize = ask =>
        {
            ask.Show();
            Jobs();
            var groups = One<ListBox>(ask, "Groups of sizes");
            foreach (var (name, i) in groups.ItemsSource!.Cast<string>().Select((n, i) => (n, i)))
            {
                groups.SelectedItem = name;
                Jobs();
                UiTests.Shot(ask, $"wish-new-{i}");
            }
            // A star takes a size to the favorites, and away from there.
            groups.SelectedItem = "Favorites";
            Jobs();
            Assert.True(Says(ask, "Click the star"));
            groups.SelectedItem = "Instagram";
            Jobs();
            Press(ask, "Star Instagram: Story or Reel");
            Press(ask, "Star Instagram: Profile picture");
            UiTests.Shot(ask, "wish-new-stars");
            groups.SelectedItem = "Favorites";
            Jobs();
            UiTests.Shot(ask, "wish-new-favorites");
            Press(ask, "Star Instagram: Profile picture");
            Assert.Equal(["Instagram: Story or Reel"], model.Config.ImageSizes);
            ask.GetVisualDescendants().OfType<Button>().First(b => b.Tag is (int, int)).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            One<NumericUpDown>(ask, "Height").Value = 333;
            Jobs();
            Press(ask, "Make");
            return Task.FromResult(true);
        };
        Menu(part, "New…");
        await Until(() => part.Tabs == 2, "the new image");
        Assert.Equal((2, 1080, 333), (part.Tabs, part.Image!.Width, part.Image.Height));
        w.Close();
    }

    [AvaloniaFact]
    public async Task A_new_image_has_the_size_of_the_copied_one()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        var sizes = new List<(int, int)>();
        bool told = false;
        part.AskSize = ask =>
        {
            ask.Show();
            Jobs();
            sizes.Add(ask.Size);
            told = Says(ask, "The size of the copied image");
            if (told) UiTests.Shot(ask, "wish-new-copied");
            if (sizes.Count == 1) One<NumericUpDown>(ask, "Height").Value = 444;
            Jobs();
            Press(ask, "Make");
            return Task.FromResult(true);
        };
        async Task New(int nth)
        {
            Menu(part, "New…");
            await Until(() => sizes.Count == nth && part.Tabs == nth + 1, "the new image");
        }
        var board = TopLevel.GetTopLevel(w)!.Clipboard!;
        await board.ClearAsync();
        await New(1);
        Assert.False(told);
        var small = new SKBitmap(321, 123);
        small.Erase(SKColors.Teal);
        part.SetImage(ImageDoc.Of(small), "Small");
        Menu(part, "Copy everything");
        await Until(() => part.Told.StartsWith("Copied"), "the copy");
        await New(2);
        Assert.Equal(((321, 123), true), (sizes[1], told));
        Assert.Equal((321, 123), (part.Image!.Width, part.Image.Height));
        // A text in its place: the size that was chosen by hand is there again.
        await board.SetTextAsync("a text");
        await New(3);
        Assert.Equal((444, false), (sizes[2].Item2, told));
        w.Close();
    }

    [AvaloniaFact]
    public void Shortcuts_can_be_changed()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        var all = part.Commands;
        Assert.Equal(all.Count, all.Select(c => c.Id).Distinct().Count());
        var twice = all.Where(c => c.Usual.Length > 0).GroupBy(c => c.Usual).Where(g => g.Count() > 1).Select(g => g.Key);
        Assert.Empty(twice);
        var window = new ImageSettingsWindow(model, all);
        window.Show();
        Jobs();
        UiTests.Shot(window, "wish-keys");
        Press(window, "Brush keys");
        window.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.None, null);
        Jobs();
        Assert.Contains("Ctrl+K", model.Config.ImageKeys.Values);
        // Keys that were another one's move here.
        Press(window, "Crop keys");
        window.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.None, null);
        Jobs();
        Assert.True(Says(window, "was the shortcut of Brush"));
        Press(window, "Brush keys");
        window.KeyPress(Key.Q, RawInputModifiers.None, PhysicalKey.None, null);
        Jobs();
        UiTests.Shot(window, "wish-keys-2");
        window.Close(true);
        part.View.Focus();
        Push(w, Key.Q);
        Assert.Equal(ImageTool.Brush, part.View.Tool);
        Push(w, Key.K, RawInputModifiers.Control);
        Assert.Equal(ImageTool.Crop, part.View.Tool);
        w.Close();
    }

    [AvaloniaFact]
    public void Shortcuts_can_be_changed_on_the_home_page()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        var main = new MainWindow(model);
        main.Show();
        Jobs();
        Press(main, "Settings");
        void Choose(string tab)
        {
            var at = main.GetVisualDescendants().OfType<TabItem>().Last(t => t.Header as string == tab); // the settings have a General of their own
            at.IsSelected = true;
            Jobs();
        }
        Choose("Shortcuts");
        Choose("ImageMacro");
        Press(main, "Brush keys");
        Assert.True(model.Recorder.Aside);
        main.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.None, null);
        Jobs();
        Assert.False(model.Recorder.Aside);
        Assert.Contains("Ctrl+K", model.Config.ImageKeys.Values);
        UiTests.Shot(main, "wish-keys-home");
        // An ImageMacro that is open in another window has them at once.
        part.View.Focus();
        Push(w, Key.K, RawInputModifiers.Control);
        Assert.Equal(ImageTool.Brush, part.View.Tool);
        // Leaving the page ends the waiting.
        Press(main, "Crop keys");
        Choose("General");
        Assert.False(model.Recorder.Aside);
        Choose("ImageMacro");
        Press(main, "Crop keys");
        Press(main, "← Back");
        Assert.False(model.Recorder.Aside);
        main.KeyPress(Key.J, RawInputModifiers.Control, PhysicalKey.None, null);
        Assert.DoesNotContain("Ctrl+J", model.Config.ImageKeys.Values);
        main.Close();
        w.Close();
    }

    [AvaloniaFact]
    public void The_frame_of_a_text_shows_that_it_moves()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        string On(Point p)
        {
            w.MouseMove(p);
            Jobs();
            var at = w.InputHitTest(p) as InputElement;
            while (at is { Cursor: null }) at = at.GetVisualParent<InputElement>();
            return at?.Cursor?.ToString() ?? "";
        }
        part.Use(ImageTool.Text);
        part.View.Settings.FontSize = 60;
        Drag(w, 200, 200, 200, 200);
        Jobs();
        w.KeyTextInput("Hello you");
        Jobs();
        var b = part.View.Writing!.Bounds;
        Point Left() => Spot(w, b.Left, b.Top + b.Height / 4) - new Point(8, 0);
        Point Right() => Spot(w, b.Right, b.Top + b.Height / 4) + new Point(8, 0);
        Point Above() => Spot(w, b.Left + b.Width / 4, b.Top) - new Point(0, 8);
        foreach (var p in new[] { Left(), Right(), Above() }) Assert.Equal("SizeAll", On(p));
        Assert.Equal("Ibeam", On(Spot(w, b.MidX + 20, b.MidY)));
        Assert.Equal("SizeWestEast", On(Spot(w, b.Right, b.MidY) + new Point(8, 0)));
        // It moves from there, and the writing goes on.
        Pull(w, Right(), Right() + new Point(40, 30));
        var now = part.View.Writing!.Bounds;
        Assert.InRange(now.Left - b.Left, 30, 80);
        Assert.Equal("Hello you", part.View.Writing.Text);
        b = now;
        Push(w, Key.Escape);
        part.Use(ImageTool.Move);
        Assert.Equal("SizeAll", On(Above()));
        Assert.Equal("Arrow", On(Spot(w, 700, 500)));
        w.Close();
    }

    [AvaloniaFact]
    public void Numbered_steps_have_many_shapes()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        part.SetImage(ImageDoc.Empty(1100, 620, SKColors.White), "Steps");
        Jobs();
        part.Use(ImageTool.Step);
        part.View.Settings.FontSize = 50;
        var all = Enum.GetValues<StepShape>();
        void Choose(StepShape s)
        {
            Press(part, "Shape of the step");
            if (s == StepShape.Star) UiTests.Shot(w, "wish-steps-menu");
            // The tool for boxes has the same name as one of them.
            w.GetVisualDescendants().OfType<Button>().Last(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == Mark.NameOf(s)).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Jobs();
        }
        foreach (var (i, shape) in all.Index())
        {
            Choose(shape);
            var at = Spot(w, 90 + i % 7 * 150, 110 + i / 7 * 200);
            Pull(w, at, at);
            var m = part.Image!.Layer.Mark!;
            Assert.Equal((shape, (i + 1).ToString()), (m.Shape, m.Text));
            // All of it is inside its frame, and the frame is around the place that was clicked.
            var b = m.Bounds;
            Assert.InRange(Math.Abs(b.MidX - m.A.X) + Math.Abs(b.MidY - m.A.Y), 0, 40);
            using var drawn = part.Image.Layer.ToPixels(1100, 620).Copy();
            b.Inflate(3, 3);
            for (int y = 0; y < 620; y += 2)
                for (int x = 0; x < 1100; x += 2)
                    if (drawn.GetPixel(x, y).Alpha > 60) Assert.True(b.Contains(x, y), $"{shape} {x} {y}");
        }
        UiTests.Shot(w, "wish-steps");
        // A ready one is changed with the same button, and a file keeps its shape.
        part.Use(ImageTool.Move);
        Choose(StepShape.Heart);
        Assert.Equal((StepShape.Heart, "20"), (part.Image!.Layer.Mark!.Shape, part.Image.Layer.Mark.Text));
        UiTests.Shot(w, "wish-steps-change");
        string file = Path.Combine(Temp(), "steps" + ImageFiles.Own);
        ImageFiles.Save(part.Image, file);
        Assert.Equal(part.Image.Layers.Select(l => l.Mark), ImageFiles.Open(file).Layers.Select(l => l.Mark));
        w.Close();
    }

    [AvaloniaFact]
    public void The_shapes_tool_draws_many_shapes()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        part.SetImage(ImageDoc.Empty(1100, 620, SKColors.White), "Shapes");
        Jobs();
        // It is right under the tools for an ellipse and a box.
        int place = Array.FindIndex(ImageTools.All, t => t.Tool == ImageTool.Figure);
        Assert.Equal(ImageTool.Ellipse, ImageTools.All[place - 2].Tool);
        part.Use(ImageTool.Figure);
        part.View.Settings.LineSize = 5;
        void Choose(Figure f)
        {
            Press(part, "Shape");
            if (f == Figure.Star5) UiTests.Shot(w, "wish-shapes-menu");
            w.GetVisualDescendants().OfType<Button>().Last(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == Mark.NameOf(f)).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Jobs();
        }
        var all = Enum.GetValues<Figure>();
        Assert.Equal(all.Order(), Mark.FigureGroups.SelectMany(g => g.Figures).Order());
        foreach (var (i, figure) in all.Index())
        {
            Choose(figure);
            part.View.Settings.Filled = i % 2 == 1;
            float x = 30 + i % 8 * 133, y = 20 + i / 8 * 150;
            Pull(w, Spot(w, x, y), Spot(w, x + 105, y + 105));
            var m = part.Image!.Layer.Mark!;
            Assert.Equal((MarkKind.Figure, figure, i % 2 == 1), (m.Kind, m.Figure, m.Filled));
            // It fills the box that was dragged, and stays in its frame.
            using var path = Mark.PathOf(figure, 200, 100);
            var b = path.TightBounds;
            Assert.InRange(Math.Abs(b.Left) + Math.Abs(b.Top) + Math.Abs(b.Right - 200) + Math.Abs(b.Bottom - 100), 0, 12);
            // It turns and is mirrored with the image.
            foreach (var turn in new[] { SKMatrix.CreateRotationDegrees(90, 60, 60), SKMatrix.CreateScale(-1, 1, 60, 60), SKMatrix.CreateScale(1, -1, 60, 60) })
            {
                var one = (m with { A = new(20, 30), B = new(100, 80), Filled = true }).Turned(1);
                Assert.InRange(Differ(c => { c.SetMatrix(turn); one.Draw(c); }, c => one.Through(turn, 1).Draw(c)), 0, 40);
            }
        }
        UiTests.Shot(w, "wish-shapes");

        // An arrow looks to where it is dragged.
        Choose(Figure.Arrow);
        Pull(w, Spot(w, 980, 500), Spot(w, 860, 560));
        Assert.True(part.Image!.Layer.Mark!.Mirrored);
        // A ready one is changed and turned with the same buttons, and a file keeps it.
        part.Use(ImageTool.Move);
        Choose(Figure.Cloud);
        Press(part, "Turn the shape");
        var now = part.Image!.Layer.Mark!;
        Assert.Equal((Figure.Cloud, 1, true), (now.Figure, now.Quarters, now.Mirrored));
        UiTests.Shot(w, "wish-shapes-change");
        string file = Path.Combine(Temp(), "shapes" + ImageFiles.Own);
        ImageFiles.Save(part.Image, file);
        Assert.Equal(part.Image.Layers.Select(l => l.Mark), ImageFiles.Open(file).Layers.Select(l => l.Mark));
        w.Close();

        // How many points of two pictures are clearly different.
        static int Differ(Action<SKCanvas> a, Action<SKCanvas> b)
        {
            using var one = Draw(a);
            using var two = Draw(b);
            return Enumerable.Range(0, 120 * 120).Count(i => Math.Abs(one.GetPixel(i % 120, i / 120).Alpha - two.GetPixel(i % 120, i / 120).Alpha) > 128);
        }
        static SKBitmap Draw(Action<SKCanvas> draw)
        {
            var made = new SKBitmap(120, 120);
            using var canvas = new SKCanvas(made);
            canvas.Clear();
            draw(canvas);
            return made;
        }
    }

    [AvaloniaFact]
    public void Many_layers_are_chosen_and_changed_together()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        part.SetImage(ImageDoc.Empty(1100, 620, SKColors.White), "Many");
        Jobs();
        void Draw(ImageTool tool, int x)
        {
            part.Use(tool);
            Pull(w, Spot(w, x, 100), Spot(w, x + 100, 200));
        }
        Draw(ImageTool.Rectangle, 100);
        Draw(ImageTool.Ellipse, 300);
        Press(part, "New layer");
        part.View.Settings.BrushSize = 40;
        Draw(ImageTool.Brush, 500);
        Draw(ImageTool.Arrow, 700);
        part.Use(ImageTool.Move);
        Jobs();
        string[] Names() => [.. part.Image!.Layers.Select(l => l.Name)];
        string Chosen() => string.Join(",", part.Image!.Chosen);
        Point On(string name)
        {
            var c = One<Control>(part, "Layer " + name);
            return c.TranslatePoint(new(c.Bounds.Width - 20, c.Bounds.Height / 2), w)!.Value;
        }
        void Click(string name, RawInputModifiers with = RawInputModifiers.None)
        {
            w.MouseDown(On(name), Avalonia.Input.MouseButton.Left, with);
            w.MouseUp(On(name), Avalonia.Input.MouseButton.Left, with);
            Jobs();
        }
        void Tick(string name)
        {
            var c = One<CheckBox>(part, "Choose " + name);
            var at = c.TranslatePoint(new(c.Bounds.Width / 2, c.Bounds.Height / 2), w)!.Value;
            w.MouseDown(at, Avalonia.Input.MouseButton.Left);
            w.MouseUp(at, Avalonia.Input.MouseButton.Left);
            Jobs();
        }
        SKRect Box(int i) => part.Image!.Layers[i] is var l && l.Mark is { } m ? m.Bounds : Pixel.Bounds(l.Pixels!);
        void Moved(SKRect was, SKRect now, float x, float y) => Assert.InRange(Math.Abs(now.Left - was.Left - x) + Math.Abs(now.Top - was.Top - y), 0, 2);
        Assert.Equal(["Background", "Rectangle", "Ellipse", "Layer 4", "Arrow"], Names());

        // The check marks, one click, Ctrl and Shift.
        Assert.Equal("4", Chosen());
        Tick("Rectangle");
        Assert.Equal("1,4", Chosen());
        Tick("Arrow");
        Assert.Equal("1", Chosen());
        Tick("Rectangle");
        Assert.Equal("1", Chosen());
        Click("Arrow", RawInputModifiers.Control);
        Assert.Equal("1,4", Chosen());
        Click("Rectangle");
        Assert.Equal("1", Chosen());
        Click("Arrow", RawInputModifiers.Shift);
        Assert.Equal("1,2,3,4", Chosen());
        UiTests.Shot(w, "wish-many");

        // All of them are moved with the mouse and the arrow keys, and Undo takes them back together.
        var was = Enumerable.Range(0, 5).Select(Box).ToList();
        Pull(w, Spot(w, 350, 100), Spot(w, 410, 300), shot: "wish-many-drag");
        Assert.Equal("1,2,3,4", Chosen());
        for (int i = 1; i < 5; i++) Moved(was[i], Box(i), 60, 200);
        Push(w, Key.Right, RawInputModifiers.Shift);
        for (int i = 1; i < 5; i++) Moved(was[i], Box(i), 70, 200);
        Moved(was[0], Box(0), 0, 0);
        // What goes over the edge comes back.
        for (int i = 0; i < 40; i++) Push(w, Key.Down, RawInputModifiers.Shift);
        for (int i = 0; i < 40; i++) Push(w, Key.Up, RawInputModifiers.Shift);
        Moved(was[3], Box(3), 70, 200);
        Assert.Equal(was[3].Height, Box(3).Height);
        while (part.Image!.Layers[1].Mark!.Bounds != was[1]) Push(w, Key.Z, RawInputModifiers.Control);
        for (int i = 0; i < 5; i++) Moved(was[i], Box(i), 0, 0);

        // The color is for all marks, as all of them are chosen.
        One<Button>(part, "#3CCB7F").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Jobs();
        Assert.All(new[] { 1, 2, 4 }, i => Assert.Equal(SKColor.Parse("#3CCB7F"), part.Image!.Layers[i].Mark!.Color));
        // The order, copies, hiding, joining and deleting.
        Click("Ellipse");
        Click("Arrow", RawInputModifiers.Control);
        Press(part, "Layer down");
        Assert.Equal(["Background", "Ellipse", "Rectangle", "Arrow", "Layer 4"], Names());
        Assert.Equal("1,3", Chosen());
        Press(part, "Copy the layer");
        Assert.Equal(["Background", "Ellipse", "Rectangle", "Arrow", "Ellipse copy", "Arrow copy", "Layer 4"], Names());
        Assert.Equal("4,5", Chosen());
        Press(part, "Join with the one below");
        Assert.Equal(["Background", "Ellipse", "Rectangle", "Arrow", "Ellipse copy", "Layer 4"], Names());
        Assert.NotNull(part.Image!.Layer.Pixels);
        Click("Rectangle", RawInputModifiers.Shift);
        Assert.Equal("2,3,4", Chosen());
        Pull(w, On("Arrow"), On("Background") + new Point(0, 15));
        Assert.Equal(["Rectangle", "Arrow", "Ellipse copy", "Background", "Ellipse", "Layer 4"], Names());
        Assert.Equal("0,1,2", Chosen());
        part.View.Focus();
        Push(w, Key.Delete);
        Assert.Equal(["Background", "Ellipse", "Layer 4"], Names());

        // Ctrl+A is for the layers after a click on them, and for the whole image after a click on that.
        Click("Ellipse");
        Push(w, Key.A, RawInputModifiers.Control);
        Assert.Equal("0,1,2", Chosen());
        Assert.Null(part.Image!.Selected);
        UiTests.Shot(w, "wish-many-all");
        var step = part.GetVisualDescendants().OfType<Border>().Last(b => AutomationProperties.GetName(b)?.StartsWith("Step ") == true);
        var seen = step.FindAncestorOfType<ScrollViewer>()!;
        Assert.InRange(step.TranslatePoint(new(0, step.Bounds.Height), seen)!.Value.Y, 0, seen.Bounds.Height + 1);
        Push(w, Key.Delete);
        Assert.True(Says(w, "at least one layer"));
        Click("Ellipse");
        Pull(w, Spot(w, 1000, 550), Spot(w, 1000, 550));
        Push(w, Key.A, RawInputModifiers.Control);
        Assert.Equal(new SKRectI(0, 0, 1100, 620), part.Image!.Selected!.Bounds);
        Assert.False(part.Image.Many);
        // All layers can move with the whole image selected too.
        Push(w, Key.A, RawInputModifiers.Control | RawInputModifiers.Shift);
        was = [.. Enumerable.Range(0, 3).Select(Box)];
        Push(w, Key.Right, RawInputModifiers.Shift);
        for (int i = 0; i < 3; i++) Moved(was[i], Box(i), 10, 0);
        // The keys with Ctrl work after a slider was moved too.
        Push(w, Key.D, RawInputModifiers.Control);
        Assert.Null(part.Image!.Selected);
        One<Slider>(part, "Opacity slider").Focus();
        Push(w, Key.A, RawInputModifiers.Control);
        Assert.NotNull(part.Image!.Selected);
        w.Close();
    }

    [AvaloniaFact]
    public void The_history_shows_what_was_done()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        part.SetImage(ImageDoc.Empty(1100, 620, SKColors.White), "History");
        Jobs();
        List<Border> Rows() => [.. part.GetVisualDescendants().OfType<Border>().Where(b => AutomationProperties.GetName(b)?.StartsWith("Step ") == true)];
        void Lists(params string[] names) => Assert.Equal(names, Rows().Select(r => AutomationProperties.GetName(r)![5..]));
        void Click(int i)
        {
            var r = Rows()[i];
            var at = r.TranslatePoint(new(20, 8), w)!.Value;
            w.MouseDown(at, Avalonia.Input.MouseButton.Left);
            w.MouseUp(at, Avalonia.Input.MouseButton.Left);
            Jobs();
        }
        Button Below(string name) => part.GetVisualDescendants().OfType<Button>().Where(b => AutomationProperties.GetName(b) == name).MaxBy(b => b.TranslatePoint(default, w)!.Value.Y)!;
        void Draw(ImageTool tool, int x)
        {
            part.Use(tool);
            Pull(w, Spot(w, x, 100), Spot(w, x + 100, 200));
        }
        Lists("New image");
        Assert.False(Below("Undo").IsEffectivelyEnabled);
        Draw(ImageTool.Rectangle, 50);
        Draw(ImageTool.Figure, 200);
        Draw(ImageTool.SelectBox, 400);
        part.View.Focus();
        w.KeyPress(Key.D, RawInputModifiers.Control, PhysicalKey.D, "d");
        w.KeyPress(Key.A, RawInputModifiers.Control, PhysicalKey.A, "a");
        Jobs();
        Draw(ImageTool.Arrow, 600);
        string[] all = ["New image", "Rectangle", "Triangle", "Select", "Deselect", "Select all", "Arrow"];
        Lists(all);
        UiTests.Shot(w, "wish-history");
        // A click goes to a step, back and forth, and what was taken back stays in the list.
        var last = part.Image;
        Click(1);
        Assert.Equal(2, part.Image!.Layers.Count);
        Lists(all);
        Assert.True(Rows()[1].Opacity == 1 && Rows()[2].Opacity < 1);
        UiTests.Shot(w, "wish-history-back");
        Below("Redo").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Jobs();
        Assert.Equal(3, part.Image!.Layers.Count);
        Click(6);
        Assert.Same(last, part.Image);
        Assert.False(Below("Redo").IsEffectivelyEnabled);
        Below("Undo").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Click(2);
        // Something new takes the place of what was taken back.
        Draw(ImageTool.Line, 400);
        Lists("New image", "Rectangle", "Triangle", "Line");
        // Each image has a history of its own, and the newest step is in sight.
        part.AddTab(ImageDoc.Empty(300, 200, SKColors.White), "Other");
        Jobs();
        Lists("New image");
        for (int i = 0; i < 30; i++) Draw(i % 2 == 0 ? ImageTool.Ellipse : ImageTool.Line, 20 + i * 5);
        Assert.Equal(31, Rows().Count);
        var list = Rows()[0].FindAncestorOfType<ScrollViewer>()!;
        Assert.InRange(list.Offset.Y + list.Viewport.Height, list.Extent.Height - 1, list.Extent.Height + 1);
        UiTests.Shot(w, "wish-history-long");
        w.Width = 1090;
        w.Height = 640;
        Jobs();
        UiTests.Shot(w, "wish-history-small");
        w.Close();
    }

    [AvaloniaFact]
    public void Pan_moves_an_image_that_fits_in_the_view()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        part.Use(ImageTool.Pan);
        Jobs();
        Press(part, "Show all");
        var start = Spot(w, 0, 0);
        void Moves(double x, double y, Action drag)
        {
            var was = Spot(w, 0, 0);
            drag();
            var by = Spot(w, 0, 0) - was;
            Assert.InRange(Math.Abs(by.X - x) + Math.Abs(by.Y - y), 0, 2);
        }
        var from = Spot(w, 400, 300);
        Moves(60, 45, () => Pull(w, from, from + new Point(60, 45)));
        UiTests.Shot(w, "wish-pan");
        // The space bar does the same with another tool, and the image itself stays as it was.
        part.Use(ImageTool.Brush);
        part.View.Focus();
        w.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        Moves(-90, 20, () => Pull(w, from, from + new Point(-90, 20)));
        w.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        Assert.True(part.Image!.Layers.Count == 1 && !part.View.Busy);
        Assert.False(One<Button>(part, "Undo").IsEffectivelyEnabled);
        // The row above the image is as high as at first only with the same tool.
        part.Use(ImageTool.Pan);
        Jobs();
        Press(part, "Show all");
        Assert.InRange(Math.Abs(Spot(w, 0, 0).X - start.X) + Math.Abs(Spot(w, 0, 0).Y - start.Y), 0, 2);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Any_tool_closes_the_codes()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        bool Scans() => Says(part, "Reads QR codes, barcodes and other codes.");
        Press(part, "Read a code");
        Assert.True(Scans());
        // Looking closer does not close it.
        Press(part, "Zoom in");
        Assert.True(Scans());
        Push(w, Key.Delete);
        Assert.Single(part.Image!.Layers);
        Assert.True(Scans());
        Press(part, "Brush");
        Assert.Equal((false, ImageTool.Brush), (Scans(), part.View.Tool));
        Press(part, "Read a code");
        Press(part, "QR code");
        Assert.False(Scans());
        // Nothing was written yet, so there is nothing to ask.
        Press(part, "Lasso");
        Assert.Equal((true, ImageTool.Lasso), (part.Free, part.View.Tool));

        Press(part, "QR code");
        One<TextBox>(part, "Address").Text = "example.com";
        await Until(() => Says(part, "The code can be read."), "the code");
        Press(part, "Brush");
        Assert.True(Says(w, "This code is not saved."));
        Assert.Equal((false, ImageTool.Lasso), (part.Free, part.View.Tool));
        UiTests.Shot(w, "wish-code-question");
        w.GetVisualDescendants().OfType<Button>().Last(b => b.IsEffectivelyVisible && b.Content as string == "Cancel").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Jobs();
        Assert.False(part.Free);
        Assert.False(part.AllSaved);
        string file = Path.Combine(Temp(), "code.png");
        part.AskPlace = o => Task.FromResult<string?>(file);
        Press(part, "Brush");
        Press(w, "Save…");
        await Until(() => part.Free, "the save");
        Assert.Equal((true, ImageTool.Brush), (File.Exists(file), part.View.Tool));
        // It is saved now. Another one is not, and can be left so.
        Press(part, "QR code");
        await Until(() => Says(part, "The code can be read."), "the same code");
        Press(part, "Lasso");
        Assert.True(part.Free);
        Press(part, "QR code");
        One<TextBox>(part, "Address").Text = "example.org";
        Jobs();
        Push(w, Key.Escape);
        Press(w, "Don't save");
        Assert.True(part.Free);
        w.Close();
    }

    [AvaloniaFact]
    public void The_question_about_saving_is_always_in_the_middle()
    {
        var (model, main, part) = OpenScene();
        using var _ = model;
        // Where the middle of the question is, compared with that of the image's place.
        void InTheMiddle(Window w, ImagePart p, string name, string shot)
        {
            Jobs();
            var text = w.GetVisualDescendants().OfType<TextBlock>().Last(t => t.IsEffectivelyVisible && t.Text == $"Do you want to save the changes to \"{name}\"?");
            var box = text.FindAncestorOfType<FlyoutPresenter>()!;
            Point Middle(Visual v) => v.TranslatePoint(new(v.Bounds.Width / 2, v.Bounds.Height / 2), w)!.Value;
            var away = Middle(box) - Middle(p.View);
            Assert.InRange(Math.Abs(away.X) + Math.Abs(away.Y), 0, 20);
            UiTests.Shot(w, shot);
        }
        void Answer(Window w, string name)
        {
            w.GetVisualDescendants().OfType<Button>().Last(b => b.IsEffectivelyVisible && b.Content as string == name).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Jobs();
        }
        part.Use(ImageTool.Brush);
        Drag(main, 100, 100, 200, 200);
        foreach (var way in new Action[] { () => Press(part, "Close House.png"), () => Push(main, Key.W, RawInputModifiers.Control), () => Menu(part, "Close") })
        {
            way();
            InTheMiddle(main, part, "House.png", "wish-save-tab");
            Answer(main, "Cancel");
            Assert.Equal(1, part.Tabs);
        }

        // Quitting asks about the main window and then about each tab of the others.
        var own = main.NewImageWindow((ImageDoc.Of(Scene()), "One", null));
        var other = (ImagePart)own.Part;
        other.AddTab(ImageDoc.Of(Scene()), "Two");
        Jobs();
        bool quits = false;
        main.IfWorkSaved(() => quits = true);
        InTheMiddle(main, part, "House.png", "wish-save-quit");
        Answer(main, "Don't save");
        InTheMiddle(own, other, "One", "wish-save-window");
        Answer(own, "Don't save");
        InTheMiddle(own, other, "Two", "wish-save-window-2");
        Assert.False(quits);
        Answer(own, "Don't save");
        Assert.True(quits);
        // The cross of the window asks in the same way.
        own.Close();
        InTheMiddle(own, other, "One", "wish-save-cross");
        Answer(own, "Don't save");
        Answer(own, "Don't save");
        Assert.False(own.IsVisible);
        main.Close();
    }

    [AvaloniaFact]
    public async Task A_barcode_is_made_and_read()
    {
        var (model, w, part) = Open();
        using var _ = model;
        Press(part, "QR code");
        One<ComboBox>(part, "Kind of code").SelectedIndex = 2;
        Jobs();
        Assert.True(Says(part, "On products in shops in Europe"));
        One<TextBox>(part, "Text of the code").Text = "641234";
        Jobs();
        Assert.True(Says(part, "needs 12 numbers"));
        One<TextBox>(part, "Text of the code").Text = "641234567890";
        Jobs();
        Assert.True(Says(part, "The code can be read."));
        UiTests.Shot(w, "wish-barcode");
        string folder = Temp();
        part.AskPlace = o => Task.FromResult<string?>(Path.Combine(folder, "code"));
        foreach (string kind in new[] { "PNG", "SVG", "PDF" })
        {
            Press(part, kind + "…");
            await Until(() => part.Told.EndsWith("code." + kind.ToLowerInvariant()), kind);
        }
        Press(part, "Open in the editor");
        Assert.Equal(1, part.Tabs);
        Menu(part, "Read a QR code or barcode…");
        await Until(() => Says(part, "1 code in the open image"), "the code");
        var text = One<SelectableTextBlock>(part, "What the code says").Text;
        Assert.StartsWith("641234567890", text);
        UiTests.Shot(w, "wish-scan");
        part.GetVisualDescendants().OfType<Button>().Last(b => b.IsEffectivelyVisible && b.Content as string == "Close").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Jobs();
        // The kind stays for the next time, and a QR code can be chosen again.
        Press(part, "QR code");
        One<ComboBox>(part, "Kind of code").SelectedIndex = 0;
        Jobs();
        Assert.NotNull(One<TextBox>(part, "Address"));
        w.Close();
    }

    [AvaloniaFact]
    public async Task The_background_goes_also_when_a_mark_is_chosen()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        part.Use(ImageTool.Ellipse);
        Drag(w, 100, 100, 200, 200);
        Assert.NotNull(part.Image!.Layer.Mark);
        await part.RemoveBackground(new Halver());
        Jobs();
        Assert.Equal(0, At(part.Image!, 800, 100).Alpha);
        UiTests.Shot(w, "wish-background");
        w.Close();
    }
}
