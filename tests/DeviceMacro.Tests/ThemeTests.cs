using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public partial class UiTests
{
    /// <summary>The color of one spot of the window, as it is seen.</summary>
    static Color ColorAt(Window w, int x, int y)
    {
        Dispatcher.UIThread.RunJobs();
        w.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
        using var frame = w.CaptureRenderedFrame()!;
        var p = new byte[4];
        var held = System.Runtime.InteropServices.GCHandle.Alloc(p, System.Runtime.InteropServices.GCHandleType.Pinned);
        try { frame.CopyPixels(new(x, y, 1, 1), held.AddrOfPinnedObject(), 4, 4); }
        finally { held.Free(); }
        return frame.Format == Avalonia.Platform.PixelFormat.Bgra8888 ? Color.FromRgb(p[2], p[1], p[0]) : Color.FromRgb(p[0], p[1], p[2]);
    }

    [AvaloniaFact]
    public void Theme_is_chosen_in_the_settings_and_kept()
    {
        File.Delete(Paths.Config);
        try
        {
            using (var model = new AppModel(new FakeKeyboard(), new FakeInput(), null))
            {
                Assert.Null(model.Config.Theme);
                var w = new MainWindow(model);
                w.Show();
                Assert.Equal("dark", Themes.Now.Id);
                Click(w, "Settings");
                var tabs = w.GetVisualDescendants().OfType<TabControl>().Single(c => c.Items.OfType<TabItem>().Any(i => i.Header as string == "Theme"));
                tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(i => i.Header as string == "Theme");
                Dispatcher.UIThread.RunJobs();
                w.UpdateLayout();
                var choices = w.GetVisualDescendants().OfType<RadioButton>().Where(r => r.GroupName == "Theme").ToList();
                Assert.Equal(Themes.All.Select(t => t.Name).Append(FollowWindows.Name), choices.Select(c => c.Content as string));
                Assert.Equal("Dark", choices.Single(c => c.IsChecked == true).Content);
                foreach (var t in Themes.All.Skip(1).Append(Themes.All[0]))
                {
                    choices.Single(c => c.Content as string == t.Name).IsChecked = true;
                    // The window that is open already changes: the left edge, and the space behind everything.
                    Assert.Equal((t.Id, Color.Parse(t.Edge), Color.Parse(t.Back)), (model.Config.Theme, ColorAt(w, 3, 890), ColorAt(w, 1380, 890)));
                    Assert.Equal(t.Light ? ThemeVariant.Light : ThemeVariant.Dark, w.ActualThemeVariant);
                    Shot(w, $"170-theme-{t.Id}");
                }
                choices.Single(c => c.Content as string == "Light").IsChecked = true;
                Assert.True(model.Save());
            }
            Themes.Use(Themes.All[0]);
            using (var model = new AppModel(new FakeKeyboard(), new FakeInput(), null))
            {
                _ = new MainWindow(model);
                Assert.Equal("light", Themes.Now.Id);
            }
        }
        finally
        {
            Themes.Use(Themes.All[0]);
            File.Delete(Paths.Config);
        }
    }

    /// <summary>In 0.36.0 to 0.42.0 the app crashed when a part that was opened before the theme changed was opened again.</summary>
    [AvaloniaTheory]
    [InlineData("Macro Recorder")]
    [InlineData("Macro Recorder", true)]
    [InlineData("SoundMacro")]
    [InlineData("VoiceMacro")]
    [InlineData("ClipMacro")]
    public void Theme_can_change_while_an_opened_part_is_not_on_the_screen(string part, bool blocks = false)
    {
        File.Delete(Paths.Config);
        try
        {
            using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
            model.Config.Recorder.Blocks = blocks;
            var w = new MainWindow(model);
            w.Show();
            OpenPart(w, part);
            // An open macro has the most to draw again.
            if (part == "Macro Recorder") Click(w, "Create");
            w.UpdateLayout();
            if (part == "Macro Recorder")
            {
                Assert.Equal(blocks, w.GetVisualDescendants().OfType<BlockView>().Single().IsVisible);
                // The search of the steps has been open too.
                var search = w.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Search steps");
                search.Flyout!.ShowAt(search);
                Dispatcher.UIThread.RunJobs();
                search.Flyout.Hide();
                Dispatcher.UIThread.RunJobs();
            }
            foreach (var t in Themes.All.Skip(1).Append(Themes.All[0]))
            {
                OpenPart(w, "Home");
                w.UpdateLayout();
                Themes.Use(t);
                Dispatcher.UIThread.RunJobs();
                OpenPart(w, part);
                w.UpdateLayout();
                if (part != "Macro Recorder") continue;
                var again = w.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Search steps");
                again.Flyout!.ShowAt(again);
                Dispatcher.UIThread.RunJobs();
                again.Flyout.Hide();
                Dispatcher.UIThread.RunJobs();
            }
            w.Close();
        }
        finally
        {
            Themes.Use(Themes.All[0]);
            File.Delete(Paths.Config);
        }
    }

    [Fact]
    public void Theme_that_this_version_does_not_know_is_the_dark_one()
    {
        Assert.Equal("dark", Themes.Find(Config.Parse("""{"Theme":"from-the-future"}""").Theme).Id);
        Assert.Equal("dark", Themes.Find(Config.Fresh().Theme).Id);
        Assert.Equal(Themes.All.Count, Themes.All.DistinctBy(t => t.Id).Count());
    }

    /// <summary>The usual measure for small texts is 4.5.</summary>
    [Fact]
    public void Texts_can_be_read_in_every_theme()
    {
        static double Between(string a, string b)
        {
            var (x, y) = (Themes.Contrast(Color.Parse(a)), Themes.Contrast(Color.Parse(b)));
            return x > y ? x / y : y / x;
        }
        foreach (var t in Themes.All)
        {
            foreach (string under in new[] { t.Back, t.Panel, t.Well, t.Line }) Assert.True(Between(t.Muted, under) >= 4.5, $"{t.Name}: grey text on {under} is {Between(t.Muted, under):0.0}");
            foreach (string under in new[] { t.Chosen, t.Banner }) Assert.True(Between(t.Light ? "#000000" : "#FFFFFF", under) >= 4.5, $"{t.Name}: text on {under}");
            // Big signs and the chosen button, which is white text in every theme.
            Assert.True(Between("#FFFFFF", t.Accent) >= 2.9, $"{t.Name}: white on {t.Accent} is {Between("#FFFFFF", t.Accent):0.0}");
        }
    }
}
