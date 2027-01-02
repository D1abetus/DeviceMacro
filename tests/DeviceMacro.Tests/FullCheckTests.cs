using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.App.Images;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.Tests;

/// <summary>Faults that were found when everything in the app was tried.</summary>
public class FullCheckTests
{
    static void Jobs() => Dispatcher.UIThread.RunJobs();
    static async Task Until(Func<bool> ready, string what) => await Wait.Until(() => { Jobs(); return ready(); }, what);
    static SKBitmap Plain(int w, int h, SKColor color)
    {
        var b = Pixel.New(w, h);
        b.Erase(color);
        return b;
    }

    static (AppModel, MainWindow, ImagePart) OpenImages()
    {
        File.Delete(Paths.Config);
        var model = new AppModel(new FakeKeyboard(), new FakeInput());
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        w.Open("ImageMacro");
        Jobs();
        return (model, w, w.GetVisualDescendants().OfType<ImagePart>().Single());
    }

    static void Menu(ImagePart part, string name)
    {
        IEnumerable<MenuItem> All(ItemsControl of) => of.Items.OfType<MenuItem>().SelectMany(i => All(i).Prepend(i));
        var bar = part.GetVisualDescendants().OfType<Menu>().First();
        All(bar).First(i => i.Header as string == name).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Jobs();
    }

    [AvaloniaFact]
    public void Every_way_of_an_OBS_step_can_be_chosen_in_its_window()
    {
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput());
        foreach (var action in Enum.GetValues<ObsAction>())
        {
            var d = new StepDialog(model, new() { Kind = StepKind.Obs, Obs = action }, "OBS", []);
            d.Show();
            Jobs();
            foreach (string name in new[] { "Pause or go on", "Save the replay", "Start or stop", "Start", "Stop" })
            {
                d.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Content as string == name)?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Jobs();
            }
            d.Close();
        }
    }

    [Theory]
    [InlineData(50, 100)]
    [InlineData(50, 40)]
    [InlineData(100, 50)]
    public void Joined_layers_look_as_they_did(int low, int top)
    {
        var doc = ImageDoc.Of(Plain(4, 4, SKColors.Red));
        doc = doc.With(doc.Layer with { Opacity = low });
        doc = doc.Add(new() { Name = "Top", Pixels = Plain(4, 4, SKColors.Blue), Opacity = top });
        SKColor was = doc.Render().GetPixel(1, 1), now = doc.MergeDown().Render().GetPixel(1, 1);
        Assert.All(new[] { was.Red - now.Red, was.Green - now.Green, was.Blue - now.Blue, was.Alpha - now.Alpha }, d => Assert.InRange(d, -2, 2));
    }

    [AvaloniaFact]
    public async Task Cut_takes_nothing_away_when_the_clipboard_is_busy()
    {
        var (model, w, part) = OpenImages();
        using var _ = model;
        var doc = ImageDoc.Of(Plain(20, 10, SKColors.Teal)).Add(new() { Name = "Top", Pixels = Plain(20, 10, SKColors.Red) });
        part.SetImage(doc, "Small");
        Jobs();
        var put = part.PutImage;
        part.PutImage = (_, _) => Task.FromException(new System.Runtime.InteropServices.COMException("The clipboard is busy."));
        Menu(part, "Cut");
        await Until(() => part.Told.Contains("The clipboard is busy."), "the reason");
        Assert.Equal(2, part.Image!.Layers.Count);
        part.PutImage = put;
        Menu(part, "Cut");
        await Until(() => part.Image!.Layers.Count == 1, "the cut");
        w.Close();
    }

    [AvaloniaFact]
    public async Task A_big_image_can_be_looked_at_turned()
    {
        // Turned by 45 degrees it is bigger than an image can be.
        var big = ImageDoc.Of(Plain(8200, 6200, SKColors.Teal));
        string tooBig = Assert.Throws<InvalidOperationException>(() => ImageEdit.Rotate(big, 45)).Message;
        var (model, w, part) = OpenImages();
        using var _ = model;
        part.SetImage(big, "Big");
        Jobs();
        // One that nobody catches would end the whole app.
        System.Collections.Concurrent.ConcurrentQueue<string> wrong = [];
        void Failed(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e) { if (e.Exception is InvalidOperationException && e.Exception.Message == tooBig) wrong.Enqueue(e.Exception.Message); }
        AppDomain.CurrentDomain.FirstChanceException += Failed;
        Menu(part, "Turn by an angle…");
        w.GetVisualDescendants().OfType<NumericUpDown>().First(n => n.IsEffectivelyVisible && AutomationProperties.GetName(n) == "Angle").Value = 45;
        for (int i = 0; i < 40; i++) { Jobs(); await Task.Delay(50); }
        Assert.Empty(wrong);
        Assert.Same(big, part.Image);
        AppDomain.CurrentDomain.FirstChanceException -= Failed;
        Assert.Equal((8200, 6200), (ImageEdit.Turned(big, 45).Width, ImageEdit.Turned(big, 45).Height));
        w.Close();
    }
}
