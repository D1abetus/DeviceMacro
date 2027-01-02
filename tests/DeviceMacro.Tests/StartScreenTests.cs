using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.App.Images;
using DeviceMacro.App.Videos;
using DeviceMacro.Core;
using static DeviceMacro.Tests.ImageMacroTests;

namespace DeviceMacro.Tests;

/// <summary>What ClipMacro, ImageMacro and VideoMacro show when nothing is open.</summary>
public class StartScreenTests
{
    static StartScreen Start(Visual part) => part.GetVisualDescendants().OfType<StartScreen>().Single();
    static string[] Before(Visual part) => [.. Start(part).GetVisualDescendants().OfType<HomeCard>().Select(c => AutomationProperties.GetName(c)!).Where(n => n.StartsWith("Open "))];
    static async Task Pictures(Visual part, int count)
    {
        await Until(() => Start(part).GetVisualDescendants().OfType<Image>().Count(i => i.Source != null) == count, "the small pictures");
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task Editors_show_how_to_begin_and_what_was_open()
    {
        var (model, w, part) = Open();
        using var _ = model;
        string folder = Temp(), image = Path.Combine(folder, "House.png"), own = Path.Combine(folder, "Plan.imagemacro"), sound = Path.Combine(folder, "Horn.wav"), video = Path.Combine(folder, "Trip" + VideoProjects.Own), gone = Path.Combine(folder, "Gone.png");
        ImageFiles.Save(ImageDoc.Of(Scene()), image);
        ImageFiles.Save(Two(), own);
        SoundFiles.Save(new([[.. Enumerable.Range(0, 48000).Select(i => (float)(Math.Sin(i / 20.0) * Math.Sin(i / 5000.0)))]], 48000), sound);
        VideoProjects.Save(new VideoDoc { Main = [new() { Id = "a", Name = "House.png", Kind = ClipKind.Image, File = image, Length = VideoDoc.Second * 3, FileWidth = 300, FileHeight = 200 }] }, video);

        Assert.True(Start(part).IsVisible);
        Assert.Empty(Before(part));
        UiTests.Shot(w, "start-empty");
        foreach (string f in new[] { gone, own, image }) model.Remember(RecentKind.Image, f);
        model.Remember(RecentKind.Sound, sound);
        model.Remember(RecentKind.Video, video);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["Open House.png", "Open Plan.imagemacro", "Open Gone.png"], Before(part));
        await Pictures(part, 2);
        UiTests.Shot(w, "start-image");
        // A file that is gone is taken off the list.
        Press(part, "Open Gone.png");
        await Until(() => part.Told.Contains("not there any more"), "the message");
        Assert.Equal(2, Before(part).Length);
        Press(part, "Open House.png");
        await Until(() => part.Image != null, "the image");
        Assert.False(Start(part).IsVisible);
        Assert.Equal(image, part.OpenFile);
        part.GetType().GetMethod("Close", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, [])!.Invoke(part, null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(Start(part).IsVisible);
        // The codes cover it, and it comes back after them.
        Press(part, "Start: QR code");
        Assert.NotNull(part.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text == "QR code"));

        UiTests.OpenPart(w, "ClipMacro");
        await Pictures(w.ClipMacro, 1);
        UiTests.Shot(w, "start-sound");
        Press(w.ClipMacro, "Start: Paste");
        Assert.Contains("No sound has been copied", w.ClipMacro.Told);
        Press(w.ClipMacro, "Open Horn.wav");
        await Until(() => w.ClipMacro.Sound != null && !w.ClipMacro.Busy, "the sound");
        Dispatcher.UIThread.RunJobs();
        Assert.False(Start(w.ClipMacro).IsVisible);
        Press(w.ClipMacro, "New tab");
        Assert.True(Start(w.ClipMacro).IsVisible);

        UiTests.OpenPart(w, "VideoMacro");
        await Pictures(w.VideoMacro, 1);
        UiTests.Shot(w, "start-video");
        Press(w.VideoMacro, "Open Trip" + VideoProjects.Own);
        await Until(() => w.VideoMacro.Doc != null, "the project");
        Dispatcher.UIThread.RunJobs();
        Assert.False(Start(w.VideoMacro).IsVisible);
        w.Close();
    }

    /// <summary>A window that closes too early, as at the end of a test, never runs what was left for it.</summary>
    sealed class Gone : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) { }
    }

    [AvaloniaFact]
    public async Task A_window_that_is_gone_does_not_stop_the_small_pictures()
    {
        string image = Path.Combine(Temp(), "House.png");
        ImageFiles.Save(ImageDoc.Of(Scene()), image);
        var before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new Gone());
        try { _ = SmallPictures.Of(RecentKind.Image, image); }
        finally { SynchronizationContext.SetSynchronizationContext(before); }
        Assert.NotNull(await SmallPictures.Of(RecentKind.Image, image).WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void Many_macros_do_not_push_images_out_of_the_list()
    {
        var c = Config.Fresh();
        c.Remember(RecentKind.Image, "a.png");
        for (int i = 0; i < 50; i++) c.Remember(RecentKind.Macro, $"{i}");
        Assert.Equal(21, c.Recent.Count);
        Assert.Contains(Config.Parse(c.ToJson()).Recent, r => r.Id == "a.png");
    }
}
