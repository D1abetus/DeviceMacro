using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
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

/// <summary>What was chosen for ImageMacro from the list of ideas.</summary>
public class ImageIdeaTests
{
    static void Jobs() => Dispatcher.UIThread.RunJobs();
    static void Push(MainWindow w, Key key, RawInputModifiers with = RawInputModifiers.None)
    {
        w.KeyPress(key, with, PhysicalKey.None, null);
        w.KeyRelease(key, with, PhysicalKey.None, null);
        Jobs();
    }
    static T One<T>(Visual w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().First(c => c.IsEffectivelyVisible && AutomationProperties.GetName(c) == name);
    /// <summary>For looking at, when a folder for pictures is given.</summary>
    static void Save(SKBitmap b, string name)
    {
        if (Environment.GetEnvironmentVariable("SHOTS") is { Length: > 0 } folder) File.WriteAllBytes(Path.Combine(folder, name + ".png"), ImageFiles.Encode(b, ".png"));
    }
    static (AppModel, MainWindow, ImagePart) OpenScene()
    {
        var (model, w, part) = Open();
        part.SetImage(ImageDoc.Of(Scene()), "House.png");
        Jobs();
        return (model, w, part);
    }

    [AvaloniaFact]
    public void One_word_can_be_bold_or_in_another_color()
    {
        var (model, w, part) = OpenScene();
        using var _ = model;
        part.Use(ImageTool.Text);
        part.View.Settings.FontSize = 46;
        part.View.Settings.Color = SKColors.White;
        Drag(w, 20, 150, 20, 150);
        Jobs();
        w.KeyTextInput("This word is red");
        var box = One<TextBox>(part, "Text");
        (box.SelectionStart, box.SelectionEnd) = (5, 9);
        Jobs();
        Press(part, "Bold");
        Press(part, "#EF5350");
        Jobs();
        Assert.Equal((5, 9), (box.SelectionStart, box.SelectionEnd));
        Assert.Equal(Ui.Chosen, One<Button>(part, "Bold").Background);
        UiTests.Shot(w, "part-text-1");
        // The cursor is where the letters of the image are.
        var mark = part.Image!.Layer.Mark ?? part.View.Writing!;
        var letters = box.GetVisualDescendants().OfType<TextPresenter>().Single();
        double end = letters.TextLayout.HitTestTextPosition(16).X / part.View.Zoomed;
        Assert.InRange(end, mark.TextRoom.Width - 1.5, mark.TextRoom.Width + 1.5);
        Assert.True(mark.TextRoom.Width > new Mark { Kind = MarkKind.Text, Text = mark.Text, FontSize = 46 }.TextRoom.Width + 1);
        // New letters in the word look like it, and the rest moves on.
        (box.SelectionStart, box.SelectionEnd, box.CaretIndex) = (9, 9, 9);
        Jobs();
        w.KeyTextInput("s");
        Jobs();
        Assert.NotEqual(Ui.Chosen, One<Button>(part, "Bold").Background);
        Push(w, Key.Escape);
        mark = part.Image!.Layer.Mark!;
        Assert.Equal(("This words is red", Letters.Plain, SKColors.White), (mark.Text, mark.Letters, mark.Color));
        Assert.Equal([new TextPart(5, 5, Letters.Bold, SKColor.Parse("#EF5350"))], mark.Parts.All.ToArray());
        // A file keeps it.
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ImageFiles.Own);
        ImageFiles.Save(part.Image, file);
        Assert.Equal(mark, ImageFiles.Open(file).Layer.Mark);
        File.Delete(file);
        // With no word chosen, all of the text changes.
        part.Use(ImageTool.Move);
        Press(part, "Italic");
        Assert.Equal((Letters.Italic, Letters.Bold | Letters.Italic), (part.Image.Layer.Mark!.Letters, part.Image.Layer.Mark.Parts.All[0].Letters));
        Press(part, "#3CCB7F");
        Assert.Null(part.Image.Layer.Mark!.Parts.All[0].Color);
        w.Close();
    }

    // The font of the app is found only with the app.
    [AvaloniaFact]
    public void The_look_of_a_word_follows_it()
    {
        var m = new Mark { Kind = MarkKind.Text, Text = "one two\r\nthree", FontSize = 20 }.WithPart(4, 3, l => l | Letters.Bold, _ => SKColors.Blue);
        string Bold(Mark x) => string.Concat(x.Text.Where((_, i) => x.LookAt(i).Letters == Letters.Bold));
        Assert.Equal("two", Bold(m));
        Assert.Equal("two", Bold(m.WithText("zero one two\r\nthree")));
        Assert.Equal("to", Bold(m.WithText("one to\r\nthree")));
        Assert.Equal("", Bold(m.WithText("one \r\nthree")));
        Assert.Equal(m, m.WithText(m.Text));
        Assert.Equal(2 * 20 * Mark.LinePart, m.TextRoom.Height);
        // All of it bold is the same as a bold text.
        Assert.Empty(m.WithLetters(Letters.Bold).WithColor(SKColors.Red).Parts.All);
        using var b = new SKBitmap(200, 60);
        using (var canvas = new SKCanvas(b)) m.Draw(canvas);
        Assert.Contains(b.Pixels, p => p == SKColors.Blue);
        Assert.Contains(b.Pixels, p => p == SKColors.Red);
    }

    /// <summary>A red box of 100 x 60 pixels at 50, 50 on its own layer, over a white image.</summary>
    static ImageDoc BoxOn(int width = 800, int height = 600)
    {
        var b = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        b.Erase(SKColors.Transparent);
        using (var canvas = new SKCanvas(b)) canvas.DrawRect(50, 50, 100, 60, new SKPaint { Color = SKColors.Red });
        return ImageDoc.Empty(width, height, SKColors.White).Add(new() { Name = "Box", Pixels = b });
    }
    static SKRectI Red(ImagePart part) => Pixel.Bounds(part.Image!.Layer.Pixels!);

    [AvaloniaFact]
    public void What_moves_sticks_to_edges_middles_and_guides()
    {
        var (model, w, part) = Open();
        using var _ = model;
        part.SetImage(BoxOn(), "Box.png");
        part.Use(ImageTool.Move);
        Jobs();
        // Near the left edge and the middle, but not quite there.
        Drag(w, 100, 80, 53, 303);
        Assert.Equal(new SKRectI(0, 270, 100, 330), Red(part));
        // Ctrl lets it go past.
        Drag(w, 50, 300, 54, 300, RawInputModifiers.Control);
        Assert.Equal(new SKRectI(4, 270, 104, 330), Red(part));

        model.Config.ImageRulers = true;
        model.Touch();
        part.ShowAids();
        Jobs();
        var ruler = part.View.TranslatePoint(new Point(8, 200), w)!.Value;
        Pull(w, ruler, Spot(w, 250, 200));
        ruler = part.View.TranslatePoint(new Point(300, 8), w)!.Value;
        Pull(w, ruler, Spot(w, 200, 120));
        Assert.Equal([new Guide(true, 250), new Guide(false, 120)], part.Image!.Guides.ToArray());
        // Both at once, with the corner of the box.
        Drag(w, 54, 300, 54 + 149, 300 - 147);
        Assert.Equal(new SKRectI(150, 120, 250, 180), Red(part));
        // A corner that is dragged keeps the shape.
        Drag(w, 250, 180, 448, 295);
        Assert.Equal(new SKRectI(150, 120, 450, 300), Red(part));
        part.View.Grid = true;
        w.MouseDown(Spot(w, 300, 200), Avalonia.Input.MouseButton.Left);
        w.MouseMove(Spot(w, 402, 262));
        Jobs();
        UiTests.Shot(w, "aids-1");
        w.MouseUp(Spot(w, 402, 262), Avalonia.Input.MouseButton.Left);
        Jobs();
        // A guide goes away on its ruler, and a file keeps the other one.
        Pull(w, Spot(w, 250, 20), part.View.TranslatePoint(new Point(5, 200), w)!.Value);
        Assert.Equal([new Guide(false, 120)], part.Image.Guides.ToArray());
        Assert.Equal([new Guide(true, 600 - 120)], ImageEdit.Turn(part.Image, true).Guides.ToArray());
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ImageFiles.Own);
        ImageFiles.Save(part.Image, file);
        Assert.Equal([new Guide(false, 120)], ImageFiles.Open(file).Guides.ToArray());
        File.Delete(file);
        Push(w, Key.Z, RawInputModifiers.Control);
        Assert.Equal(2, part.Image.Guides.Length);
        w.Close();
    }

    [AvaloniaFact]
    public void A_new_shape_sticks_to_the_grid()
    {
        var (model, w, part) = Open();
        using var _ = model;
        model.Config.ImageGrid = true;
        model.Config.ImageGridSize = 50;
        part.ShowAids();
        part.SetImage(BoxOn(), "Box.png");
        part.Use(ImageTool.Rectangle);
        Jobs();
        Drag(w, 203, 198, 404, 297);
        var m = part.Image!.Layer.Mark!;
        Assert.Equal((new SKPoint(200, 200), new SKPoint(400, 300)), (m.A, m.B));
        // Turned off, it goes where the mouse is.
        model.Config.ImageSnap = false;
        part.ShowAids();
        Drag(w, 203, 398, 404, 497);
        Assert.NotEqual(200, part.Image.Layer.Mark!.A.X);
        w.Close();
    }

    [AvaloniaFact]
    public async Task A_layer_gets_a_shadow_a_glow_and_a_border()
    {
        var (model, w, part) = Open();
        using var _ = model;
        part.SetImage(BoxOn(), "Box.png");
        part.Use(ImageTool.Move);
        Jobs();
        Press(w, "Shadow, glow and border…");
        foreach (string name in new[] { "Shadow", "Border" }) part.GetVisualDescendants().OfType<CheckBox>().First(c => c.Content as string == name).IsChecked = true;
        One<NumericUpDown>(part, "Width of the border").Value = 10;
        One<NumericUpDown>(part, "To the right").Value = 30;
        One<NumericUpDown>(part, "Down").Value = 30;
        await Until(() => part.View.ColorAt(145, 130) is { Red: < 250 }, "the shadow shows");
        UiTests.Shot(w, "effects-1");
        Press(w, "OK");
        Jobs();
        var l = part.Image!.Layer;
        Assert.Equal((10, 30, false), (l.Effects.Border!.Width, l.Effects.Shadow!.X, l.Effects.Glow != null));
        // What is on the layer is as it was.
        Assert.Equal(new SKRectI(50, 50, 150, 110), Red(part));
        using (var all = part.Image.Render())
        {
            Assert.Equal(SKColors.Red, all.GetPixel(51, 51));
            Assert.True(all.GetPixel(100, 125) is { Red: < 200 } gray && gray.Red == gray.Blue);
            Assert.Equal(SKColors.White, all.GetPixel(300, 300));
        }
        Push(w, Key.Z, RawInputModifiers.Control);
        Assert.False(part.Image!.Layer.Effects.Any);
        Push(w, Key.Y, RawInputModifiers.Control);
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ImageFiles.Own);
        ImageFiles.Save(part.Image, file);
        Assert.Equal(part.Image.Layer.Effects, ImageFiles.Open(file).Layer.Effects);
        File.Delete(file);
        // Joined with the one below, they are in its pixels.
        Assert.False(part.Image.MergeDown().Layer.Effects.Any);
        Assert.Equal(20, ImageEdit.Resize(part.Image, 1600, 1200).Layer.Effects.Border!.Width);
        w.Close();
    }

    [AvaloniaFact]
    public void A_border_has_round_corners_and_the_same_width_everywhere()
    {
        var doc = BoxOn(200, 200);
        doc = doc.With(doc.Layer with { Effects = new(Border: new(SKColors.Blue, 20)) });
        using var all = doc.Render();
        Assert.Equal((SKColors.Blue, SKColors.White), (all.GetPixel(100, 31), all.GetPixel(100, 28)));
        // 20 pixels from the corner at 50, 50 is not 20 to the left and 20 up.
        Assert.Equal((SKColors.White, SKColors.Blue), (all.GetPixel(32, 32), all.GetPixel(37, 37)));
        var text = new Mark { Kind = MarkKind.Text, Text = "Glow", FontSize = 90, A = new(20, 40), Color = SKColors.White, Letters = Letters.Bold };
        var back = ImageDoc.Empty(600, 200, new SKColor(0x20, 0x24, 0x40));
        ImageDoc Look(ImageDoc d, float x, LayerEffects e) => d.Add(new() { Name = "Text", Mark = text.Moved(x, 0), Effects = e });
        back = Look(Look(back, 0, new(Glow: new(new(0x2E, 0xC4, 0xD6), 24, 100))), 280, new(Shadow: new(SKColors.Black, 8, 8, 10, 80), Border: new(SKColors.OrangeRed, 8)));
        using var shown = back.Render();
        // The glow has its own color beside the letters.
        Assert.True(shown.GetPixel(16, 95) is { Green: > 100, Red: < 60 });
        Save(shown, "effects-2");
    }

    [AvaloniaFact]
    public void A_gradient_goes_from_one_color_to_the_other()
    {
        var (model, w, part) = Open();
        using var _ = model;
        part.Use(ImageTool.Gradient);
        (part.View.Settings.Color, part.View.Settings.SecondColor) = (SKColors.Red, SKColors.Blue);
        Jobs();
        part.SetImage(ImageDoc.Empty(800, 600, SKColors.White) with { Selected = Selection.Of(Box(100, 100, 700, 500), 800, 600) }, "White.png");
        Jobs();
        w.MouseDown(Spot(w, 100, 300), Avalonia.Input.MouseButton.Left);
        w.MouseMove(Spot(w, 700, 302), RawInputModifiers.Shift);
        Jobs();
        UiTests.Shot(w, "gradient-1");
        w.MouseUp(Spot(w, 700, 302), Avalonia.Input.MouseButton.Left, RawInputModifiers.Shift);
        Jobs();
        var b = part.Image!.Layer.Pixels!;
        Assert.Equal(SKColors.White, b.GetPixel(50, 300));
        Assert.True(b.GetPixel(104, 300).Red > 248 && b.GetPixel(695, 300).Blue > 248);
        Assert.InRange(b.GetPixel(400, 150).Red, 120, 135);
        // Round, and out to nothing.
        part.Use(ImageTool.Gradient);
        part.SetImage(ImageDoc.Empty(800, 600, SKColors.White), "White.png");
        Jobs();
        (part.View.Settings.Round, part.View.Settings.Fades, part.View.Settings.Color) = (true, true, SKColors.Lime);
        Drag(w, 400, 300, 400, 500);
        b = part.Image.Layer.Pixels!;
        Assert.True(b.GetPixel(400, 302).Green > 245);
        Assert.Equal(SKColors.White, b.GetPixel(20, 20));
        // On a mask it hides little by little.
        part.SetImage(BoxOn(), "Box.png");
        Press(w, "Gradient");
        Menu(part, "Add a mask");
        Jobs();
        Drag(w, 50, 80, 150, 80);
        var l = part.Image.Layer;
        Assert.Equal(new SKRectI(50, 50, 150, 110), Red(part));
        Assert.InRange(l.Mask!.GetPixel(100, 80).Alpha, 120, 135);
        UiTests.Shot(w, "gradient-2");
        w.Close();
    }
    static SKPath Box(float left, float top, float right, float bottom)
    {
        var p = new SKPath();
        p.AddRect(new(left, top, right, bottom));
        return p;
    }

    /// <summary>A page that is higher than the place where it shows, with a bar that stays at the top and another one at the bottom.</summary>
    sealed class Page : IInputSender
    {
        public readonly SKBitmap All = new(new SKImageInfo(500, 2600, SKColorType.Bgra8888, SKAlphaType.Premul));
        public readonly FakeDesktop Desk = new();
        public int At, Bars, EachNotch = 53;
        public Action<int>? Scrolled;

        public Page(bool alike = false)
        {
            using var canvas = new SKCanvas(All);
            canvas.Clear(SKColors.White);
            for (int i = 0; i * 26 < 2600; i++)
                new Mark { Kind = MarkKind.Text, Text = alike && i % 8 != 0 ? "The same line again" : $"Line {i} of the page {i * 7919 % 1000}", FontSize = 15, A = new(20 + (alike ? 0 : i % 5 * 9), i * 26), Color = SKColors.Black }.Draw(canvas);
            Show();
        }

        public void Show()
        {
            using var b = new SKBitmap(new SKImageInfo(400, 300, SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(b))
            {
                canvas.Clear(SKColors.Gray);
                canvas.ClipRect(new(10, 10, 390, 290));
                canvas.DrawBitmap(All, 10, 10 - At);
                if (Bars > 0) canvas.DrawRect(10, 10, 380, Bars, new() { Color = SKColors.Navy });
                if (Bars > 0) canvas.DrawRect(10, 290 - Bars, 380, Bars, new() { Color = SKColors.Green });
                // The handle of a scroll bar.
                canvas.DrawRect(380, 10 + At / 10, 10, 20, new() { Color = SKColors.Black });
            }
            b.Bytes.CopyTo(Desk.Screen.Pixels, 0);
        }

        public void Scroll(int vertical, int horizontal)
        {
            At = Math.Clamp(At - vertical / 120 * EachNotch, 0, 2600 - 280 + Bars);
            Show();
            Scrolled?.Invoke(At);
        }
        public void MoveMouse(int x, int y) => Desk.Mouse = (x, y);
        public void Key(InputKey key, bool down) { }
        public void Text(string text) { }
        public void Mouse(DeviceMacro.Core.MouseButton button, bool down) { }
        public void Media(MediaAction action) { }
        public Func<bool> Launch(string target, string arguments, bool admin = false) => () => true;
        public void Focus(string program, string title) { }
        public Task<(Picture Picture, ScrollCapture.End Why)> Take(FakeWatcher? keys = null) => ScrollCapture.Take(Desk, this, keys, new(10, 10, 380, 280));
    }

    [AvaloniaTheory]
    [InlineData(0, false, 53)]
    [InlineData(0, false, 120)]
    [InlineData(30, false, 53)]
    [InlineData(0, true, 78)]
    public async Task A_page_that_scrolls_becomes_one_long_image(int bars, bool alike, int notch)
    {
        (var was, ScrollCapture.Settle) = (ScrollCapture.Settle, TimeSpan.FromMilliseconds(3));
        try
        {
            var page = new Page(alike) { Bars = bars, EachNotch = notch };
            page.Show();
            var (p, why) = await page.Take();
            Assert.Equal((ScrollCapture.End.Bottom, 380, 2600 + bars), (why, p.Width, p.Height));
            // Every row is from the right place. The scroll bar is at the right edge.
            for (int y = bars; y < p.Height - bars; y += 7)
                for (int x = 0; x < 360; x += 3)
                    if (p[x, y] is var c && page.All.GetPixel(x, y) is var real && (c.R, c.G, c.B) != (real.Red, real.Green, real.Blue)) Assert.Fail($"{x}, {y}: {c} is not {real}");
            Save(ImagePart.FromScreen(p), $"long-{bars}-{alike}");
        }
        finally { ScrollCapture.Settle = was; }
    }

    [AvaloniaFact]
    public async Task Capturing_a_page_stops_by_itself_and_when_asked()
    {
        (var was, ScrollCapture.Settle) = (ScrollCapture.Settle, TimeSpan.FromMilliseconds(3));
        try
        {
            // The mouse was moved.
            var page = new Page();
            page.Scrolled = at => { if (at > 300) page.Desk.Mouse = (300, 20); };
            var (p, why) = await page.Take();
            Assert.Equal(ScrollCapture.End.Stopped, why);
            Assert.InRange(p.Height, 500, 1500);
            // Another page came in the middle.
            page = new Page();
            page.Scrolled = at => { if (at > 300) page.Desk.Fill(new(10, 10, 380, 280), new(200, 10, 10)); };
            Assert.Equal(ScrollCapture.End.Lost, (await page.Take()).Why);
            // Nothing scrolls here.
            page = new Page { EachNotch = 0 };
            (p, why) = await page.Take();
            Assert.Equal((ScrollCapture.End.Bottom, 280), (why, p.Height));
        }
        finally { ScrollCapture.Settle = was; }
    }

    [AvaloniaFact]
    public async Task A_shortcut_of_Windows_opens_ImageMacro_instead()
    {
        // What Windows does is played by the two below: it refuses the shortcut, and then the keyboard is watched.
        var was = WinKeys.Modifiers;
        uint held = 0;
        WinKeys.Modifiers = () => held;
        try
        {
            var board = new FakeWatcher();
            var got = new System.Collections.Concurrent.ConcurrentQueue<int>();
            using var keys = new WinKeys(board, got.Enqueue);
            Assert.Equal(0, board.Count);
            keys.Set(7, HotKeys.Parse(Shortcuts.Snipping));
            held = 8;
            Assert.False(board.Key("KeyS", true));
            board.Key("KeyS", false);
            held = 8 | 4;
            Assert.False(board.Key("KeyD", true));
            Assert.True(board.Key("KeyS", true, 1000));
            // It repeats while it is down, and is for one capture only.
            Assert.True(board.Key("KeyS", true, 1500));
            Assert.True(board.Key("KeyS", false, 1600));
            Assert.False(board.Key("KeyS", false));
            await Until(() => got.Count == 1, "the capture");
            Assert.True(board.Key("KeyS", true, 2000));
            await Until(() => got.Count == 2, "another capture");
            // The keyboard is left alone when nothing needs it.
            keys.Set(7, null);
            Assert.Equal(0, board.Count);
        }
        finally { WinKeys.Modifiers = was; }
        Assert.Contains("locks", Shortcuts.Shape(["MetaLeft", "KeyL"]));
        Assert.Equal("", Shortcuts.Shape(Shortcuts.Snipping));
    }

    [AvaloniaFact]
    public async Task The_whole_screen_comes_to_ImageMacro_from_a_shortcut()
    {
        File.Delete(Paths.Config);
        var desk = new FakeDesktop();
        desk.Fill(new(0, 0, 400, 300), new(10, 200, 30));
        var board = new FakeWatcher();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), deck: new FakeDeck(), desktop: desk, watcher: board);
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        Jobs();
        var ask = new ShortcutWindow(model, "Capture a part of the screen", () => model.Config.ScreenPartKeys, k => Shortcuts.Set(model.Config, HotKeys.Use.ScreenPart, k), "");
        ask.Show();
        ask.Activate();
        Jobs();
        Press(ask, "Set by pressing keys");
        foreach (string k in Shortcuts.Snipping) Assert.True(board.Key(k, true));
        foreach (string k in Shortcuts.Snipping) Assert.True(board.Key(k, false));
        await Until(() => model.Config.ScreenPartKeys.Count == 3, "the keys");
        Assert.Equal(Shortcuts.Snipping, model.Config.ScreenPartKeys);
        // Afterwards they are for Windows again.
        Assert.False(board.Key("MetaLeft", true));
        ask.Close();
        Jobs();

        var keys = new Window { Content = new ScreenKeys(model), Width = 700, Height = 420 };
        keys.Show();
        Jobs();
        UiTests.Shot(keys, "screen-keys");
        keys.Close();
        model.OnHotKey(HotKeys.Use.ScreenAll);
        await Until(() => w.ImageWindows.Count == 1, "a window");
        var part = (ImagePart)w.ImageWindows[0].Part;
        await Until(() => part.Image != null, "the picture");
        Assert.Equal((400, 300, new SKColor(10, 200, 30)), (part.Image!.Width, part.Image.Height, part.Image.Layer.Pixels!.GetPixel(5, 5)));
        w.ImageWindows[0].Close();
        w.Close();
    }

    static ScreenWord[] Line(string text, int y, int letter = 10)
    {
        int x = 20;
        return [.. text.Split(' ').Select(w =>
        {
            var at = new Area(x, y, w.Length * letter, 20);
            x += (w.Length + 1) * letter;
            return new ScreenWord(w, at);
        })];
    }

    [Theory]
    [InlineData("Write to matti.m@example.com today", "E-mail address", "matti.m@example.com")]
    [InlineData("Call 040 123 4567 or", "Phone number", "040 123 4567")]
    [InlineData("Tel. +358 40 123 4567", "Phone number", "+358 40 123 4567")]
    [InlineData("Card 4111 1111 1111 1111", "Card number", "4111 1111 1111 1111")]
    [InlineData("IBAN FI21 1234 5600 0007 85", "Bank account", "FI21 1234 5600 0007 85")]
    [InlineData("Code 131052-308T here", "Personal identity code", "131052-308T")]
    [InlineData("Server 192.168.1.20", "IP address", "192.168.1.20")]
    [InlineData("Password: kissa123 and", "Password", "kissa123")]
    [InlineData("Made 02.01.2027 at 12:30:45", null, null)]
    [InlineData("Version 0.49.0 costs 1 234 567,00", null, null)]
    [InlineData("Order 4111 1111 1111 1112", null, null)]
    public void Private_things_are_found(string text, string? kind, string? what)
    {
        var found = PrivateText.Find([Line(text, 10)], []);
        if (kind == null) Assert.Empty(found);
        else
        {
            var f = Assert.Single(found);
            Assert.Equal((kind, what!), (f.Kind, f.Text));
            Assert.Equal(new Area(20 + text.IndexOf(what!) * 10, 10, what!.Length * 10, 20), f.Area);
        }
    }

    [Fact]
    public void A_long_picture_is_read_in_parts()
    {
        var tops = new List<int>();
        var picture = new Picture(100, 5000, new byte[100 * 5000 * 4]);
        var lines = PrivateText.ReadInParts(picture, p => { tops.Add(p.Height); return [Line("a@b.fi", p.Height - 100)]; });
        Assert.Equal([2400, 2400, 600], tops);
        Assert.Equal([2300, 4500, 4900], lines.Select(l => l[0].Area.Y));
        // The parts go over each other, and what is in both is there once.
        Assert.Single(PrivateText.Find([Line("a@b.fi", 10), Line("a@b.fi", 11)], []));
    }

    [AvaloniaFact]
    public async Task Private_things_are_hidden_for_good_on_every_layer()
    {
        File.Delete(Paths.Config);
        var desk = new FakeDesktop();
        string[] texts = ["Meeting with Matti", "matti.m@example.com", "040 123 4567"];
        for (int i = 0; i < 3; i++) desk.Lines.Add(Line(texts[i], 40 + i * 60, 12));
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), deck: new FakeDeck(), desktop: desk);
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        var page = Pixel.New(500, 300);
        using (var canvas = new SKCanvas(page))
        {
            canvas.Clear(SKColors.White);
            foreach (var word in desk.Lines.SelectMany(l => l))
                canvas.DrawRect(SKRect.Create(word.Area.X, word.Area.Y, word.Area.Width, word.Area.Height), new SKPaint { Color = SKColors.Blue });
            foreach (var word in desk.Lines.SelectMany(l => l))
                canvas.DrawText(word.Text, word.Area.X + 2, word.Area.Y + 17, new SKPaint { Color = SKColors.White, TextSize = 17, IsAntialias = true });
        }
        var under = Pixel.Copy(page);
        UiTests.OpenPart(w, "ImageMacro");
        var part = w.ImageMacro;
        part.SetImage(ImageDoc.Of(page).Add(new() { Name = "Hidden copy", Pixels = under, Visible = false }), "Page.png");
        Jobs();
        Menu(part, "Find private information…");
        await Until(() => w.GetVisualDescendants().OfType<CheckBox>().Any(c => AutomationProperties.GetName(c)?.StartsWith("Phone number") == true), "the finds");
        One<TextBox>(w, "Your own words to hide").Text = "Matti";
        Jobs();
        UiTests.Shot(w, "private-1");
        // The name is in the address too, and that one is left as it is.
        One<CheckBox>(w, "Phone number 040 123 4567").IsChecked = false;
        Jobs();
        Press(w, "Hide");
        await Until(() => part.Image!.Layers.Count == 3, "the boxes");
        var (mail, phone, name, other) = (new SKPointI(60, 102), new SKPointI(30, 162), new SKPointI(190, 42), new SKPointI(40, 42));
        using var done = part.Image!.Render();
        Assert.Equal([SKColors.Black, SKColors.Blue, SKColors.Black, SKColors.Blue], new[] { mail, phone, name, other }.Select(p => done.GetPixel(p.X, p.Y)));
        // Nothing is left under the boxes.
        Assert.All(part.Image.Layers.Take(2), l => Assert.Equal(0, l.Pixels!.GetPixel(mail.X, mail.Y).Alpha));
        UiTests.Shot(w, "private-2");
        var squares = ImagePart.Cover(ImageDoc.Of(page), [new(0, 90, 300, 130)], CoverWith.Squares);
        Assert.Single(squares.Layers);
        Assert.NotEqual(SKColors.Blue, squares.Layer.Pixels!.GetPixel(25, 101));
        w.Close();
    }

    static SKBitmap Plain(int w, int h, SKColor c, Action<SKCanvas>? draw = null)
    {
        var b = Pixel.New(w, h);
        using var canvas = new SKCanvas(b);
        canvas.Clear(c);
        draw?.Invoke(canvas);
        return b;
    }
    static void Near(SKColor a, SKColor b, int off = 14) => Assert.True(Math.Abs(a.Red - b.Red) <= off && Math.Abs(a.Green - b.Green) <= off && Math.Abs(a.Blue - b.Blue) <= off && Math.Abs(a.Alpha - b.Alpha) <= off, $"{a} {b}");

    [Fact]
    public void A_gif_keeps_its_images_colors_and_times()
    {
        // Few colors stay exact, and an image that is the same as the one before only makes it longer.
        var red = Plain(60, 40, SKColors.Red);
        var dot = Plain(60, 40, SKColors.Red, c => c.DrawRect(10, 10, 5, 5, new SKPaint { Color = SKColors.Yellow }));
        var back = GifMaker.Read(GifWriter.Write([new(red, 100), new(red, 50), new(dot, 200), new(red, 70)]));
        Assert.Equal([150, 200, 70], back.Select(f => f.Ms));
        Assert.Equal([SKColors.Red, SKColors.Yellow, SKColors.Red], back.Select(f => f.Picture.GetPixel(12, 12)));
        Assert.All(back, f => Assert.Equal(SKColors.Red, f.Picture.GetPixel(50, 30)));
        // With holes, what was there before does not stay.
        var left = Plain(60, 40, SKColors.Transparent, c => c.DrawRect(0, 0, 20, 40, new SKPaint { Color = SKColors.Blue }));
        var right = Plain(60, 40, SKColors.Transparent, c => c.DrawRect(40, 0, 20, 40, new SKPaint { Color = SKColors.Blue }));
        back = GifMaker.Read(GifWriter.Write([new(left, 100), new(right, 100)]));
        Assert.Equal([(255, 0), (0, 255)], back.Select(f => ((int)f.Picture.GetPixel(5, 5).Alpha, (int)f.Picture.GetPixel(50, 5).Alpha)));
    }

    [AvaloniaFact]
    public void A_gif_of_many_colors_looks_the_same()
    {
        // Noise fills the packing's table many times over, which a plain image would not do.
        var noise = Scene(300, 200);
        var random = new Random(5);
        for (int y = 0; y < 100; y++) for (int x = 0; x < 300; x++) noise.SetPixel(x, y, new((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)));
        byte[] file = GifWriter.Write([new(noise, 100), new(Scene(300, 200), 100)]);
        if (Environment.GetEnvironmentVariable("SHOTS") is { } shots) File.WriteAllBytes(Path.Combine(shots, "noise.gif"), file);
        var back = GifMaker.Read(file);
        Assert.Equal(2, back.Count);
        foreach (var (frame, was) in new[] { (back[0].Picture, noise), (back[1].Picture, Scene(300, 200)) })
        {
            long off = 0;
            for (int y = 0; y < 200; y++) for (int x = 0; x < 300; x++) { var (a, b) = (frame.GetPixel(x, y), was.GetPixel(x, y)); off += Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue); }
            Assert.True(off / 180000.0 < 14, $"{off / 180000.0}");
        }
    }

    [AvaloniaFact]
    public async Task A_gif_of_images_goes_to_a_key_and_of_a_video_to_Discord()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        string[] files = [.. new[] { SKColors.Red, SKColors.Lime }.Select((c, i) =>
        {
            string file = Path.Combine(folder, $"{i}.png");
            File.WriteAllBytes(file, ImageFiles.Encode(Plain(400, 200, c), ".png"));
            return file;
        })];
        var w = new GifWindow(BoxOn(), true);
        w.Show();
        w.Use(new() { Files = files });
        await Until(() => w.Made != null, "the gif");
        Assert.Equal((2, 1000, 144, 144), (w.Made!.Frames.Count, w.Made.Ms, w.Made.Frames[0].Picture.Width, w.Made.Frames[0].Picture.Height));
        // The square is full, and the order can be changed.
        Assert.Equal(SKColors.Red, w.Made.Frames[0].Picture.GetPixel(70, 2));
        Press(w, "Later");
        await Until(() => w.Made?.Frames[0].Picture.GetPixel(70, 70) == SKColors.Lime, "the other order");
        string key = Path.Combine(folder, "key.gif");
        File.WriteAllBytes(key, w.Made!.File);
        Assert.True(DeckAnimation.CanPlay(key));
        // A GIF that moves can be made again in another size with its own times.
        w.Use(new() { Files = [key], For = GifFor.Own, Side = 50 });
        await Until(() => w.Made != null, "the gif of a gif");
        Assert.Equal((2, 1000, 50), (w.Made!.Frames.Count, w.Made.Ms, w.Made.Frames[0].Picture.Width));
        // The layers, with the lowest behind the others.
        Press(w, "Layers of the open image");
        await Until(() => w.Made?.Frames.Count == 2, "the layers");
        w.Use(w.Plan with { Behind = true });
        await Until(() => w.Made?.Frames.Count == 1, "one on the other");

        if (FakeVideo.Ready())
        {
            string video = FakeVideo.Make(Path.Combine(folder, "a.mp4"), 640, 360, [SKColors.DarkBlue, SKColors.DarkGreen], draw: (c, at) => c.DrawCircle(80 + (float)at * 240, 180, 60, new SKPaint { Color = SKColors.Orange, IsAntialias = true }));
            await w.UseVideo(video);
            w.Use(w.Plan with { For = GifFor.Discord, From = 0.5, Length = 1 });
            await Until(() => w.Made?.Frames.Count > 5, "the gif of a video");
            var made = w.Made!;
            Assert.Equal((480, 270, 1000), (made.Frames[0].Picture.Width, made.Frames[0].Picture.Height, made.Ms));
            Near(SKColors.DarkBlue, made.Frames[0].Picture.GetPixel(400, 20));
            Near(SKColors.DarkGreen, made.Frames[^1].Picture.GetPixel(400, 20));
            Near(SKColors.Orange, made.Frames[0].Picture.GetPixel(150, 135));
            UiTests.Shot(w, "gif-1");
        }
        w.Close();
        Directory.Delete(folder, true);
    }

    [AvaloniaFact]
    public async Task Closing_follows_the_settings()
    {
        var (model, w, part) = OpenScene();
        string folder = Directory.CreateTempSubdirectory().FullName;
        Assert.Equal((".png", ImageClose.Ask, ShotAfter.Open), (ImagePlaces.Ending(model.Config), model.Config.ImageClose, model.Config.ShotAfter));
        Assert.Equal("Screenshots", Path.GetFileName(ImagePlaces.Folder(model.Config)));
        (model.Config.ImageFolder, model.Config.ImageEnding, model.Config.ImageClose) = (folder, ".webp", ImageClose.Save);
        // A new image goes to the folder without a question, and a file that is there is not touched.
        File.WriteAllText(Path.Combine(folder, "House.webp"), "old");
        part.AskPlace = _ => throw new InvalidOperationException("Nothing is asked");
        Menu(part, "Close");
        await Until(() => part.Image == null, "the image closes");
        Assert.Equal("old", File.ReadAllText(Path.Combine(folder, "House.webp")));
        Assert.Equal(900, ImageFiles.Read(Path.Combine(folder, "House (2).webp")).Width);
        // Layers are not lost.
        part.SetImage(BoxOn(), "Box.png");
        Menu(part, "Close");
        await Until(() => part.Image == null, "the layers close");
        Assert.Equal(2, ImageFiles.Open(Path.Combine(folder, "Box" + ImageFiles.Own)).Layers.Count);
        // A place that can't be used keeps the image open.
        model.Config.ImageFolder = Path.Combine(folder, "House.webp");
        part.SetImage(BoxOn(), "Box.png");
        Menu(part, "Close");
        await Until(() => !part.AllSaved && part.Image != null, "it stays");
        model.Config.ImageClose = ImageClose.SaveAs;
        int asked = 0;
        part.AskPlace = o => { asked++; return Task.FromResult<string?>(null); };
        await Task.Delay(300);
        Jobs();
        Menu(part, "Close");
        await Until(() => asked == 1, "the question of the place");
        Assert.NotNull(part.Image);
        model.Config.ImageClose = ImageClose.Discard;
        Menu(part, "Close");
        await Until(() => part.Image == null, "gone");
        w.Close();
        Directory.Delete(folder, true);
    }

    [AvaloniaFact]
    public async Task A_screenshot_does_what_the_settings_tell()
    {
        File.Delete(Paths.Config);
        string folder = Directory.CreateTempSubdirectory().FullName;
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), deck: new FakeDeck(), desktop: new FakeDesktop());
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        Jobs();
        var c = model.Config;
        (c.ImageFolder, c.ShotEnding, c.ShotAfter) = (folder, ".jpg", ShotAfter.Save);
        int Files() => Directory.GetFiles(folder, "Screenshot*.jpg").Length;
        model.OnHotKey(HotKeys.Use.ScreenAll);
        await Until(() => Files() == 1, "the file");
        await Task.Delay(300);
        Jobs();
        Assert.Empty(w.ImageWindows);
        (c.ShotAfter, c.ShotMinimized) = (ShotAfter.SaveAndOpen, true);
        model.OnHotKey(HotKeys.Use.ScreenAll);
        await Until(() => w.ImageWindows.Count == 1 && ((ImagePart)w.ImageWindows[0].Part).Image != null, "the window");
        Assert.Equal((2, WindowState.Minimized, true), (Files(), w.ImageWindows[0].WindowState, ((ImagePart)w.ImageWindows[0].Part).AllSaved));
        // One that can't be saved is opened and not lost.
        (c.ShotAfter, c.ShotFolder) = (ShotAfter.Save, Directory.GetFiles(folder)[0]);
        await Task.Delay(300);
        Jobs();
        model.OnHotKey(HotKeys.Use.ScreenAll);
        await Until(() => !((ImagePart)w.ImageWindows[0].Part).AllSaved, "the one that was not saved");

        var ask = new ImageSettingsWindow(model, []);
        c.ShotAfter = ShotAfter.SaveAndOpen;
        ask.Close();
        ask = new ImageSettingsWindow(model, []);
        ask.Show();
        var tabs = ask.GetVisualDescendants().OfType<TabControl>().First();
        tabs.SelectedIndex = 1;
        Jobs();
        UiTests.Shot(ask, "settings-shots");
        tabs.SelectedIndex = 2;
        Jobs();
        UiTests.Shot(ask, "settings-general");
        ask.Close();
        c.ImageClose = ImageClose.Discard;
        w.ImageWindows[0].Close();
        w.Close();
        Directory.Delete(folder, true);
    }
}
