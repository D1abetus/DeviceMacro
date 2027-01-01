using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.Tests;

public partial class UiTests
{
    static string MakePicture(SKEncodedImageFormat kind, string name)
    {
        string file = Path.Combine(Directory.CreateTempSubdirectory("dm äö").FullName, name);
        using var b = new SKBitmap(64, 40);
        b.Erase(SKColors.Teal);
        using var data = b.Encode(kind, 90);
        File.WriteAllBytes(file, data.ToArray());
        return file;
    }

    [AvaloniaFact]
    public async Task The_wallpaper_step_has_its_choices()
    {
        string file = MakePicture(SKEncodedImageFormat.Png, "sea.png");
        var desk = new FakeDesktop();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: desk);
        var d = new StepDialog(model, ComputerGroup.Choices.Single(c => c.Name == "Set wallpaper").Make(), "Set wallpaper", []);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        ComboBox Box(int i) => d.GetVisualDescendants().OfType<ComboBox>().ElementAt(i);
        void Press()
        {
            Click(d, "Set it now");
            Dispatcher.UIThread.RunJobs();
        }
        Press();
        Assert.Contains(d.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "No picture is chosen for the wallpaper.");

        d.GetVisualDescendants().OfType<TextBox>().First().Text = file;
        Dispatcher.UIThread.RunJobs();
        Box(1).SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        d.GetVisualDescendants().OfType<NumericUpDown>().Single().Value = 2;
        Press();
        Assert.Contains(d.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Done.");
        Assert.Equal(("Set the wallpaper sea.png", "fill, screen 2"), (MacroText.Describe(d.Step), MacroText.Details(d.Step)));
        Assert.Equal(file, d.GetVisualDescendants().OfType<TextBox>().First().Text);
        Shot(d, "280-wallpaper");

        // One picture over all screens can't be on one of them.
        Box(0).SelectedIndex = 5;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((WallpaperFit.Span, null), (d.Step.Fit, d.Step.Count));
        Assert.Single(d.GetVisualDescendants().OfType<ComboBox>());
        Assert.Empty((await PlayCommand(desk, d.Step)).Problems);
        Assert.Equal(["wallpaper sea.png Fill on screen 2", "wallpaper sea.png Span on all"], desk.Done);
        d.Close();
    }

    [Theory]
    [InlineData("", "No picture is chosen")]
    [InlineData("/not/there.png", "was not found")]
    public async Task A_macro_stops_when_there_is_no_picture_for_the_wallpaper(string file, string why)
    {
        var desk = new FakeDesktop();
        var (typed, problems) = await PlayCommand(desk, new MacroStep { Kind = StepKind.Wallpaper, Target = file }, new MacroStep { Kind = StepKind.Text, Text = "next" });
        Assert.Equal("", typed);
        Assert.Contains(why, Assert.Single(problems));
        Assert.Empty(desk.Done);
    }

    [Fact]
    public void Only_pictures_that_Windows_shows_can_be_wallpapers()
    {
        WindowsWallpaper.Check(MakePicture(SKEncodedImageFormat.Png, "a.png"));
        WindowsWallpaper.Check(MakePicture(SKEncodedImageFormat.Jpeg, "a.jpg"));
        // The name does not tell what is in the file.
        string text = Path.Combine(Directory.CreateTempSubdirectory().FullName, "text.png");
        File.WriteAllText(text, "not a picture");
        foreach (string wrong in new[] { MakePicture(SKEncodedImageFormat.Webp, "webp.png"), text })
            Assert.Contains("can't be a wallpaper", Assert.Throws<InvalidOperationException>(() => WindowsWallpaper.Check(wrong)).Message);
    }

    [Fact]
    public void Screens_are_counted_from_the_left_without_those_that_are_not_connected()
    {
        WindowsWallpaper.Sides At(int x, int y, int width, int height) => new() { Left = x, Top = y, Right = x + width, Bottom = y + height };
        Assert.Equal(["left", "upper", "lower"], WindowsWallpaper.InOrder([("lower", At(0, 0, 1920, 1080)), ("gone", default), ("upper", At(0, -1080, 1920, 1080)), ("left", At(-2560, 0, 2560, 1440))]));
    }

    /// <summary>Changes the real wallpaper and puts the old one back. Only on GitHub's Windows, so that it never touches anyone's own desktop.</summary>
    [Fact]
    public async Task Windows_changes_the_wallpaper()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        string png = MakePicture(SKEncodedImageFormat.Png, "sea ä.png"), jpg = MakePicture(SKEncodedImageFormat.Jpeg, "wood.jpg");
        var desk = new WindowsDesktop();
        var before = WindowsWallpaper.Now(1);
        // Windows takes the picture at once and shows it a moment later.
        async Task Shows(string file, WallpaperFit fit)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (WindowsWallpaper.Now(1) != (file, fit))
            {
                using var key = OperatingSystem.IsWindows() ? Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop") : null;
                Assert.True(clock.ElapsedMilliseconds < 15_000, $"Wanted {file} {fit}. Windows has {WindowsWallpaper.Now(1)}, its settings {key?.GetValue("WallPaper")} {key?.GetValue("WallpaperStyle")}. Before: {before}.");
                await Task.Delay(50);
            }
        }
        try
        {
            await desk.Wallpaper(png, WallpaperFit.Fit, null, default);
            await Shows(png, WallpaperFit.Fit);
            await desk.Wallpaper(jpg, WallpaperFit.Center, 1, default);
            await Shows(jpg, WallpaperFit.Center);
            Assert.Contains("There is no screen 50.", (await Assert.ThrowsAsync<InvalidOperationException>(() => desk.Wallpaper(png, WallpaperFit.Fill, 50, default))).Message);
            Assert.Equal(jpg, WindowsWallpaper.Now(1).File);
        }
        finally
        {
            if (File.Exists(before.File)) await desk.Wallpaper(before.File, before.Fit, null, default);
        }
    }
}
