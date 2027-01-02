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
}
