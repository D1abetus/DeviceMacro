using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public partial class UiTests
{
    [AvaloniaFact]
    public async Task ClipMacro_has_tabs()
    {
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: new FakeAudio());
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        OpenPart(w, "ClipMacro");
        var page = w.ClipMacro;
        async Task Until(Func<bool> ready, string what) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return ready(); }, what);
        Button Find(Window on, string name)
        {
            Dispatcher.UIThread.RunJobs();
            return on.GetVisualDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b) == name);
        }
        string[] Tabs(Window on)
        {
            Dispatcher.UIThread.RunJobs();
            return [.. on.GetVisualDescendants().OfType<PartTabs>().First(t => t.IsEffectivelyVisible).GetVisualDescendants().OfType<Button>().Select(AutomationProperties.GetName).OfType<string>().Where(n => n.StartsWith("Tab ")).Select(n => n[4..])];
        }
        void Key(Key key, PhysicalKey physical, RawInputModifiers with = RawInputModifiers.Control)
        {
            w.KeyPress(key, with, physical, null);
            Dispatcher.UIThread.RunJobs();
        }
        string folder = Directory.CreateTempSubdirectory().FullName;
        string File_(string name, double seconds)
        {
            string file = Path.Combine(folder, name + ".wav");
            // Words with pauses between them, each file with its own, so that the small pictures differ.
            var words = new Random((int)(seconds * 7));
            float[] wave = ClipMacroTests.Sine(440, seconds), loud = [.. Enumerable.Range(0, 200).Select(_ => words.NextSingle())];
            SoundFiles.Save(new([[.. wave.Select((v, i) => i * 24.0 / wave.Length is var at ? v * loud[(int)at] * (float)Math.Abs(Math.Sin(at * Math.PI)) : v)]], 48000), file);
            return file;
        }
        string one = File_("One", 1), two = File_("Two", 2), three = File_("Three", 3);

        // The first sound goes where nothing is open, and the next ones beside it.
        Assert.True(await page.OpenTab(one));
        Assert.Equal(["One"], Tabs(w));
        page.View.Select(100, 2000);
        page.View.Look(0, 4000);
        var (first, shown) = (page.View.First, page.View.Shown);
        Assert.True(await page.OpenTab(two));
        Assert.True(await page.OpenTab(three));
        Assert.Equal(["One", "Two", "Three"], Tabs(w));
        Assert.Equal(three, page.OpenFile);
        // One that is open already only comes in sight, with its place as it was.
        Assert.True(await page.OpenTab(one));
        Assert.Equal((3, one, 48000), (page.TabCount, page.OpenFile, page.Sound!.Length));
        Assert.Equal((100, 2000, first, shown), (page.View.From, page.View.To, page.View.First, page.View.Shown));
        // A file that can't be opened leaves no tab, and tells why.
        Assert.False(await page.OpenTab(Path.Combine(folder, "missing.wav")));
        Assert.Equal((3, one), (page.TabCount, page.OpenFile));
        Assert.NotEqual("", page.Told);

        // Each tab has its own changes and its own Undo.
        Key(Avalonia.Input.Key.Delete, PhysicalKey.Delete, RawInputModifiers.None);
        await Until(() => !page.Busy && page.Sound!.Length == 48000 - 1900, "the edit");
        Press(Find(w, "Tab Two"));
        Assert.Equal((two, 96000), (page.OpenFile, page.Sound!.Length));
        Assert.False(Find(w, "Cut").IsEnabled);
        Assert.False(page.Saved);
        Shot(w, "400-clipmacro-tabs");
        // All on one row, and the button for a new one is right after the last.
        Rect Place(string name) => Find(w, name) is var b ? new(b.TranslatePoint(default, w)!.Value, b.Bounds.Size) : default;
        Assert.Equal(Place("Tab One").Y, Place("Tab Three").Y);
        Assert.InRange(Place("New tab").X - Place("Close Three").Right, 0, 20);
        Key(Avalonia.Input.Key.Tab, PhysicalKey.Tab);
        Assert.Equal(three, page.OpenFile);
        Key(Avalonia.Input.Key.Tab, PhysicalKey.Tab);
        Assert.Equal(48000 - 1900, page.Sound!.Length);
        Press(Find(w, "Undo"));
        Assert.Equal((48000, true), (page.Sound!.Length, page.Saved));
        Press(Find(w, "Redo"));

        // The cross of a saved one closes it at once, and one with changes comes in sight and asks.
        Press(Find(w, "Tab Three"));
        Press(Find(w, "Close Two"));
        Assert.Equal(["One", "Three"], Tabs(w));
        Assert.Equal(three, page.OpenFile);
        Press(Find(w, "Close One"));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(one, page.OpenFile);
        Click(w, "Cancel");
        Assert.Equal(2, page.TabCount);

        // A tab goes to a window of its own with its changes and its Undo.
        PartWindow? own = null;
        w.ClipWindowOpened += x => own = x;
        Press(Find(w, "Own window One"));
        Dispatcher.UIThread.RunJobs();
        var other = (ClipPart)own!.Part;
        Assert.Equal((1, three), (page.TabCount, page.OpenFile));
        Assert.Equal((one, 48000 - 1900, false, "One * - ClipMacro"), (other.OpenFile, other.Sound!.Length, other.Saved, own.Title));
        Press(Find(own, "Undo"));
        Assert.Equal((48000, true), (other.Sound.Length, other.Saved));
        // There is nothing to take out of a window with one tab.
        var before = own;
        Press(Find(own, "Own window One"));
        Assert.Same(before, own);
        Assert.Equal(1, other.TabCount);

        // A new tab is for the next sound, and a recording in it leaves the others alone.
        Key(Avalonia.Input.Key.T, PhysicalKey.T);
        Key(Avalonia.Input.Key.T, PhysicalKey.T);
        Assert.Equal(["Three", "New tab"], Tabs(w));
        Assert.Null(page.Sound);
        Key(Avalonia.Input.Key.W, PhysicalKey.W);
        Assert.Equal(["Three"], Tabs(w));
        Press(Find(w, "Record"));
        Dispatcher.UIThread.RunJobs();
        Click(w, "Record in a new tab");
        await Until(() => model.Clips!.Recording && Find(w, "Stop").IsEnabled, "recording");
        Assert.Equal(["Three", "Recording"], Tabs(w));
        Assert.False(Find(w, "Tab Three").IsEffectivelyEnabled);
        await Task.Delay(100);
        Press(Find(w, "Stop"));
        await Until(() => page is { Sound: not null, Busy: false, Free: true }, "the clip");
        Assert.Equal((2, false), (page.TabCount, page.Saved));
        Press(Find(w, "Tab Three"));
        Assert.Equal((three, 144000), (page.OpenFile, page.Sound!.Length));

        // Saving over a file that another tab has open: that tab is not what is in the file any more.
        Assert.True(await page.OpenTab(two));
        Assert.True(await page.SaveTo(three));
        Press(Find(w, "Tab Three"));
        Assert.Equal((144000, three), (page.Sound!.Length, page.OpenFile));
        Press(Find(w, "Close Three"));
        Dispatcher.UIThread.RunJobs();
        Click(w, "Cancel");
        Assert.Equal(2, Tabs(w).Count(t => t == "Three"));

        // A window that closes asks about every tab with changes.
        Assert.True(await other.OpenTab(two));
        foreach (string name in new[] { "Tab One", "Tab Two" })
        {
            Press(Find(own, name));
            other.View.Select(0, 1000);
            Press(Find(own, "Delete"));
            await Until(() => !other.Busy && other.Sound!.Length % 48000 != 0, "the edit");
        }
        bool closed = false;
        own.Closed += (_, _) => closed = true;
        own.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(two, other.OpenFile);
        Click(own, "Don't save");
        Dispatcher.UIThread.RunJobs();
        Assert.False(closed);
        Assert.Equal(one, other.OpenFile);
        Click(own, "Don't save");
        Dispatcher.UIThread.RunJobs();
        Assert.True(closed);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Quitting_asks_about_sounds_that_are_not_saved()
    {
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: new FakeAudio());
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        string folder = Directory.CreateTempSubdirectory().FullName;
        async Task Until(Func<bool> ready, string what) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return ready(); }, what);
        async Task Change(Window on, ClipPart page, string name)
        {
            string file = Path.Combine(folder, name + ".wav");
            SoundFiles.Save(new([ClipMacroTests.Sine(440, 1)], 48000), file);
            Assert.True(await page.OpenTab(file));
            page.View.Select(0, 1000);
            Dispatcher.UIThread.RunJobs();
            Press(on.GetVisualDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b) == "Delete" && b.IsEffectivelyVisible));
            await Until(() => page is { Busy: false, Saved: false } && page.Sound!.Length == 47000, "the edit");
        }
        int quits = 0;
        void Quit()
        {
            w.IfWorkSaved(() => quits++);
            Dispatcher.UIThread.RunJobs();
        }
        // Nothing to save, nothing to ask.
        Quit();
        Assert.Equal(1, quits);

        OpenPart(w, "ClipMacro");
        var page = w.ClipMacro;
        await Change(w, page, "One");
        await Change(w, page, "Two");
        var own = w.NewClipWindow();
        var other = (ClipPart)own.Part;
        await Change(own, other, "Three");

        // The window may be only an icon by the clock, and show another part.
        OpenPart(w, "ImageMacro");
        w.Hide();
        Quit();
        Assert.True(w.IsVisible && page.IsEffectivelyVisible);
        Shot(w, "402-clipmacro-quit");
        Click(w, "Cancel");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, quits);
        Assert.Equal((2, 47000), (page.TabCount, page.Sound!.Length));

        // Each tab is asked about, and then the other window. Save really saves.
        Quit();
        Assert.Equal("Two.wav", Path.GetFileName(page.OpenFile));
        Click(w, "Save");
        await Until(() => Path.GetFileName(page.OpenFile) == "One.wav", "the next question");
        Assert.Equal(47000, SoundFiles.Load(Path.Combine(folder, "Two.wav")).Length);
        Click(w, "Don't save");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, quits);
        Click(own, "Don't save");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, quits);
        Assert.Equal(48000, SoundFiles.Load(Path.Combine(folder, "Three.wav")).Length);

        // While something is recorded, it tells what to do first.
        page.NewTab();
        page.StartRecording();
        await Until(() => model.Clips!.Recording && !page.Free, "recording");
        Quit();
        Assert.Equal(2, quits);
        Assert.StartsWith("Press Stop first.", page.Told);
        own.Close();
        Click(own, "Don't save");
        w.Close();
    }

    [AvaloniaFact]
    public async Task The_cross_on_the_box_removes_the_sound()
    {
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: new FakeAudio());
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        OpenPart(w, "ClipMacro");
        var page = w.ClipMacro;
        string file = Path.Combine(Directory.CreateTempSubdirectory().FullName, "Box.wav");
        SoundFiles.Save(new([ClipMacroTests.Sine(440, 1)], 48000), file);
        Assert.True(await page.OpenSound(file));
        Dispatcher.UIThread.RunJobs();
        void ClickCross(bool away = false)
        {
            var at = page.View.TranslatePoint(page.View.Cross.Center, w)!.Value;
            w.MouseMove(at);
            w.MouseDown(at, Avalonia.Input.MouseButton.Left);
            if (away) w.MouseMove(at += new Point(-200, 100));
            w.MouseUp(at, Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        Shot(w, "401-clipmacro-cross");
        // Let go of somewhere else, nothing happens.
        ClickCross(true);
        Assert.NotNull(page.Sound);
        Assert.False(page.View.HasSelection);
        // It stays in sight when the end is not, and asks when there are changes.
        page.View.Look(1000, 5000);
        Assert.InRange(page.View.Cross.Right, 1, page.View.Bounds.Width);
        page.View.Select(0, 1000);
        Press(page.GetVisualDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b) == "Delete"));
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return !page.Busy && !page.Saved; }, "the edit");
        ClickCross();
        Assert.NotNull(page.Sound);
        Click(w, "Cancel");
        Press(page.GetVisualDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b) == "Undo"));
        ClickCross();
        Assert.Null(page.Sound);
        // Undo brings it back.
        Press(page.GetVisualDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b) == "Undo"));
        Assert.Equal(file, page.OpenFile);
        w.Close();
    }
}
