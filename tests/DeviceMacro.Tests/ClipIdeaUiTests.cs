using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.App.Images;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.Tests;

public partial class UiTests
{
    /// <summary>Words with pauses between them, or music that is as loud all the time.</summary>
    static string SoundFile(string folder, string name, double seconds, bool speech)
    {
        string file = Path.Combine(folder, name + ".wav");
        var random = new Random(name.Length);
        float[] wave = new float[(int)(seconds * 48000)];
        double[] loud = [.. Enumerable.Range(0, 400).Select(_ => 0.25 + 0.75 * random.NextDouble())];
        for (int i = 0; i < wave.Length; i++)
        {
            double t = i / 48000.0, word = t * 3;
            wave[i] = speech
                ? (float)((int)word / 9 % 2 == 1 ? 0 : 0.6 * loud[(int)word] * Math.Pow(Math.Abs(Math.Sin(word * Math.PI)), 0.6) * (Math.Sin(2 * Math.PI * 160 * t) + 0.6 * Math.Sin(2 * Math.PI * 800 * t) + 0.3 * random.NextDouble()) / 1.6)
                : (float)(0.3 * (Math.Sin(2 * Math.PI * (220 + 110 * ((int)(t * 2) % 4)) * t) * Math.Exp(-3 * (t * 2 % 1)) + 0.35 * Math.Sin(2 * Math.PI * 110 * t) + 0.1 * random.NextDouble()));
        }
        SoundFiles.Save(new([wave], 48000), file);
        return file;
    }

    static T Named<T>(Visual on, string name) where T : Control
    {
        Dispatcher.UIThread.RunJobs();
        return on.GetVisualDescendants().OfType<T>().First(c => AutomationProperties.GetName(c) == name);
    }

    static MenuItem MenuOf(ClipPart page, string menu, string line)
    {
        var top = page.GetVisualDescendants().OfType<Menu>().First().Items.OfType<MenuItem>().Single(m => m.Header as string == menu);
        return top.Items.OfType<MenuItem>().Single(m => m.Header as string == line);
    }

    static void Pick(ClipPart page, string menu, string line)
    {
        var item = MenuOf(page, menu, line);
        Assert.True(item.IsEnabled, line);
        item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    static async Task Ready(Func<bool> ready, string what, int seconds = 5) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return ready(); }, what, seconds);

    static (MainWindow W, ClipPart Page) Clips(AppModel model)
    {
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        OpenPart(w, "ClipMacro");
        return (w, w.ClipMacro);
    }

    [AvaloniaFact]
    public async Task ClipMacro_has_tracks()
    {
        File.Delete(Paths.Config);
        var sounds = new FakeSounds();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), sounds: sounds, audio: new FakeAudio());
        var (w, page) = Clips(model);
        string folder = Directory.CreateTempSubdirectory().FullName;
        Assert.True(await page.OpenSound(SoundFile(folder, "Speech", 9, true)));
        Assert.Equal(1, page.TrackCount);
        Assert.True(await page.AddTrackFiles([SoundFile(folder, "Music", 12, false)]));
        Assert.Equal((2, 12.0, false), (page.TrackCount, page.Sound!.Seconds, page.Saved));
        Assert.Equal(["Speech", "Music"], page.Tracks.Select(t => t.Mix.Name));
        Named<CheckBox>(w, "Quieter under speech, track 2").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(page.Tracks[1].Mix.Quieter);
        // One drag of the slider is one step.
        var volume = Named<Slider>(w, "Volume of track 2");
        foreach (int db in new[] { -1, -2, -3 }) volume.Value = db;
        await Ready(() => page.Tracks[1].Mix.Decibels == -3, "the volume");
        Assert.Same(volume, Named<Slider>(w, "Volume of track 2"));
        Shot(w, "620-clip-tracks");
        Press(Named<Button>(w, "Undo"));
        Assert.Equal((0, true), (page.Tracks[1].Mix.Decibels, page.Tracks[1].Mix.Quieter));
        Assert.Equal(0, Named<Slider>(w, "Volume of track 2").Value);

        // A click on the other track chooses it, and an edit is only for that one.
        var still = page.GetVisualDescendants().OfType<WaveView>().Single(v => v.Still);
        var at = still.TranslatePoint(new(still.Bounds.Width / 2, still.Bounds.Height / 2), w)!.Value;
        w.MouseDown(at, Avalonia.Input.MouseButton.Left);
        w.MouseUp(at, Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(9, page.Sound!.Seconds);
        Assert.InRange(page.View.From / 48000.0, 5.5, 6.5);
        Assert.False(page.View.Still);
        page.View.Select(0, 48000);
        Pick(page, "Edit", "Delete");
        await Ready(() => !page.Busy && page.Sound!.Seconds == 8, "the edit");
        Assert.Equal([8.0, 12.0], page.Tracks.Select(t => t.Sound.Seconds));
        // Both views show the same place.
        page.View.Look(48000, 96000);
        Assert.All(page.GetVisualDescendants().OfType<WaveView>(), v => Assert.Equal((48000, 96000), (v.First, v.Shown)));

        // Play plays them together, to the end of the longest one.
        Press(Named<Button>(w, "Play"));
        await Ready(() => sounds.Log.Count == 1, "the playing");
        await Ready(() => Named<Button>(w, "Play").IsEnabled, "the end");

        // Saving asks for a file that keeps the tracks. A sound file has them together, and the work is still not saved.
        string mix = Path.Combine(folder, "Mix.wav"), own = Path.Combine(folder, "Two.clipmacro");
        Assert.True(await page.SaveTo(mix));
        Assert.Equal(12, SoundFiles.Load(mix).Seconds);
        Assert.False(page.Saved);
        IReadOnlyList<string>? kinds = null;
        page.AskPlace = o =>
        {
            kinds = [.. o.FileTypeChoices!.Select(t => t.Patterns![0])];
            return Task.FromResult<string?>(own);
        };
        Pick(page, "File", "Save");
        await Ready(() => page.Saved && !page.Busy, "the save");
        Assert.Equal("*.clipmacro", kinds![0]);
        Assert.Equal(own, page.OpenFile);
        Pick(page, "File", "New tab");
        Press(Named<Button>(w, "Close Two"));
        Assert.True(await page.OpenSound(own));
        Assert.Equal((2, 8.0, true), (page.TrackCount, page.Sound!.Seconds, page.Saved));
        Assert.True(page.Tracks[1].Mix.Quieter);
        Pick(page, "Track", "Remove the track");
        Assert.Equal((1, 12.0), (page.TrackCount, page.Sound!.Seconds));
        Assert.DoesNotContain(page.GetVisualDescendants().OfType<WaveView>(), v => v.Still);
        Press(Named<Button>(w, "Undo"));
        Assert.Equal((2, true), (page.TrackCount, page.Saved));

        // A selection goes to a track of its own and stays at the same time.
        page.View.Select(48000, 96000);
        Pick(page, "Track", "Selection to a new track");
        await Ready(() => !page.Busy && page.TrackCount == 3, "the new track");
        var x = page.Tracks;
        Assert.All(x[0].Sound.Channels[0][48000..96000], v => Assert.Equal(0, v));
        Assert.All(x[1].Sound.Channels[0][..48000], v => Assert.Equal(0, v));
        Assert.Contains(x[1].Sound.Channels[0][48000..96000], v => v != 0);
        // A recording too, from the cursor on.
        Pick(page, "Track", "Record on a new track");
        await Ready(() => model.Clips!.Takes.Count == 1 && model.Clips.Takes[0].Seconds > 0.1, "the recording");
        Press(Named<Button>(w, "Stop"));
        await Ready(() => !page.Busy && page.TrackCount == 4, "the recording on its track");
        Assert.True(page.Sound!.Seconds > 1.1);
        await page.SaveTo(own);
        w.Close();
    }

    [AvaloniaFact]
    public async Task ClipMacro_shows_frequencies()
    {
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), sounds: new FakeSounds { Long = true }, audio: new FakeAudio());
        var (w, page) = Clips(model);
        string folder = Directory.CreateTempSubdirectory().FullName, file = SoundFile(folder, "Hum", 9, true);
        var s = SoundFiles.Load(file).Channels[0];
        for (int i = 0; i < s.Length; i++) s[i] += (float)(0.02 * Math.Sin(2 * Math.PI * 50 * i / 48000) + (i / 48000 is 4 or 5 ? 0.02 * Math.Sin(2 * Math.PI * 6000 * i / 48000) : 0));
        SoundFiles.Save(new([s], 48000), file);
        await page.OpenSound(file);
        // What has been played is lighter.
        Press(Named<Button>(w, "Play"));
        await Ready(() => page.View.Playing > 48000, "the playing");
        Shot(w, "621-clip-curve");
        Press(Named<Button>(w, "Stop"));
        await Ready(() => page.View.Playing == null, "the end");
        MenuOf(page, "View", "Show frequencies").IsChecked = true;
        Assert.True(model.Config.ShowSpectrum);
        w.CaptureRenderedFrame();
        await Ready(() => page.View.SpectrumReady, "the picture");
        Shot(w, "622-clip-frequencies");
        page.View.Zoom(0.5);
        w.CaptureRenderedFrame();
        await Ready(() => page.View.SpectrumReady, "the picture of a part");
        MenuOf(page, "View", "Show frequencies").IsChecked = false;
        Assert.False(page.View.SpectrumReady);
        w.Close();
    }

    [AvaloniaFact]
    public async Task ClipMacro_plays_an_effect_before_it_is_used()
    {
        File.Delete(Paths.Config);
        var sounds = new FakeSounds { Long = true };
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), sounds: sounds, audio: new FakeAudio());
        var (w, page) = Clips(model);
        string folder = Directory.CreateTempSubdirectory().FullName;
        await page.OpenSound(SoundFile(folder, "Voice", 9, true));
        var before = page.Sound;
        int Played() => sounds.Log.Count(l => l.Contains("devicemacro-"));
        foreach (string effect in new[] { "Change volume…", "Equalizer…", "Reduce noise…", "Remove reverb…", "Remove silence…", "Change speed…", "Voice changer…" })
        {
            Pick(page, "Effect", effect);
            int was = Played();
            Click(w, "Preview");
            await Ready(() => Played() == was + 1, $"the preview of {effect} ({page.Told})");
            await Ready(() => page.View.Playing != null, "the line");
            if (effect == "Voice changer…")
            {
                // It goes on with the new choice at once.
                Named<Slider>(w, "Higher or lower slider").Value = -5;
                Assert.Equal(-5, Named<NumericUpDown>(w, "Higher or lower").Value);
                await Ready(() => Played() == was + 2, "the new choice");
                var kinds = Named<ComboBox>(w, "Voice");
                for (int i = 0; i < 5; i++)
                {
                    kinds.SelectedIndex = i;
                    Shot(w, $"623-clip-voice-{i}");
                }
                kinds.SelectedIndex = 0;
            }
            Click(w, "Stop", true);
            await Ready(() => page.View.Playing == null, "the end");
            Assert.Same(before, page.Sound);
            if (effect == "Voice changer…") break;
            w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
        }
        Click(w, "Apply");
        await Ready(() => !page.Busy && !page.Saved, "the effect");
        Assert.Equal(before!.Length, page.Sound!.Length);
        await page.SaveTo(Path.Combine(folder, "done.wav"));
        w.Close();
    }

    /// <summary>Makes the copies look as if another run of the program had left them.</summary>
    static string FromAnotherRun(string part)
    {
        string folder = Path.Combine(Paths.Folder, part);
        foreach (string file in Directory.GetFiles(folder)) File.Move(file, Path.Combine(folder, "1-other-" + Path.GetFileName(file)));
        return folder;
    }

    [AvaloniaFact]
    public async Task ClipMacro_opens_what_was_not_saved_before_a_crash()
    {
        File.Delete(Paths.Config);
        string copies = Path.Combine(Paths.Folder, "ClipMacro"), folder = Directory.CreateTempSubdirectory().FullName;
        if (Directory.Exists(copies)) Directory.Delete(copies, true);
        using (var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: new FakeAudio()))
        {
            var (w, page) = Clips(model);
            string file = SoundFile(folder, "Speech", 4, true);
            await page.OpenSound(file);
            await page.KeepCopies();
            Assert.False(Directory.Exists(copies) && Directory.GetFiles(copies).Length > 0);
            await page.AddTrackFiles([SoundFile(folder, "Music", 5, false)]);
            await page.KeepCopies();
            Assert.Equal(2, Directory.GetFiles(copies).Length);
            // Saved, so nothing is kept any more.
            await page.SaveTo(Path.Combine(folder, "Saved.clipmacro"));
            Assert.Empty(Directory.GetFiles(copies));
            page.RemoveTrack(1);
            await page.KeepCopies();
            FromAnotherRun("ClipMacro");
            w.Close();
        }
        using (var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: new FakeAudio()))
        {
            var (w, page) = Clips(model);
            Shot(w, "624-clip-recovered");
            Click(w, "Open");
            await Ready(() => page.Sound != null && !page.Busy && !Directory.GetFiles(copies).Any(f => Path.GetFileName(f).StartsWith("1-other-")), "the sound");
            Assert.Equal((4.0, false, Path.Combine(folder, "Saved.clipmacro")), (page.Sound!.Seconds, page.Saved, page.OpenFile));
            // There is a new copy, until the person answers that it is not wanted.
            Assert.Equal(2, Directory.GetFiles(copies).Length);
            bool done = false;
            page.IfSaved(page.View, () => done = true);
            Dispatcher.UIThread.RunJobs();
            Click(w, "Don't save");
            Assert.True(done);
            Assert.Empty(Directory.GetFiles(copies));
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task ImageMacro_opens_what_was_not_saved_before_a_crash()
    {
        File.Delete(Paths.Config);
        string copies = Path.Combine(Paths.Folder, "ImageMacro");
        if (Directory.Exists(copies)) Directory.Delete(copies, true);
        using (var model = new AppModel(new FakeKeyboard(), new FakeInput()))
        {
            var w = new MainWindow(model) { Width = 1390, Height = 900 };
            w.Show();
            model.Start();
            OpenPart(w, "ImageMacro");
            w.ImageMacro.AddTab(ImageDoc.Empty(300, 200, SKColors.Orange), "Plan");
            w.ImageMacro.AddTab(ImageDoc.Empty(100, 50, SKColors.Blue), "Logo");
            await w.ImageMacro.KeepCopies();
            Assert.Equal(4, Directory.GetFiles(copies).Length);
            FromAnotherRun("ImageMacro");
            w.Close();
        }
        using (var model = new AppModel(new FakeKeyboard(), new FakeInput()))
        {
            var w = new MainWindow(model) { Width = 1390, Height = 900 };
            w.Show();
            model.Start();
            OpenPart(w, "ImageMacro");
            Shot(w, "625-image-recovered");
            Click(w, "Open");
            await Ready(() => w.ImageMacro.Tabs == 2 && !Directory.GetFiles(copies).Any(f => Path.GetFileName(f).StartsWith("1-other-")), "the images");
            Assert.False(w.ImageMacro.AllSaved);
            Assert.Contains(w.ImageMacro.Image!.Width, new[] { 300, 100 });
            bool done = false;
            w.ImageMacro.IfAllSaved(() => done = true);
            for (int i = 0; i < 2; i++)
            {
                Dispatcher.UIThread.RunJobs();
                Click(w, "Don't save");
                Dispatcher.UIThread.RunJobs();
            }
            Assert.True(done);
            Assert.Empty(Directory.GetFiles(copies));
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task ClipMacro_opens_the_last_30_seconds()
    {
        File.Delete(Paths.Config);
        var audio = new FakeAudio();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: audio);
        var (w, page) = Clips(model);
        // Nothing is listened to before it is turned on.
        Assert.Empty(audio.Opened);
        Press(Named<Button>(w, "Last 30 s"));
        Shot(w, "626-clip-last");
        Click(w, "Turn on");
        Assert.True(model.Config.KeepLast);
        await Ready(() => audio.Opened.Count == 1, "the listening");
        Assert.Equal(new("", true), audio.Opened.Single());
        audio.Play(ClipMacroTests.Sine(440, 2));
        await Ready(() => audio.Left == 0, "the sound");
        Press(Named<Button>(w, "Last 30 s"));
        await Ready(() => page.Sound != null && !page.Busy, "the last seconds");
        Assert.False(page.Saved);
        Assert.Contains(page.Sound!.Channels[0], v => v > 0.4f);
        var settings = new ClipSettingsWindow(model, ["Mic"], ["Speakers"]);
        settings.Show();
        settings.GetVisualDescendants().OfType<TabControl>().First().SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        settings.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.IsEffectivelyVisible).ScrollToEnd();
        Shot(settings, "627-clip-last-settings");
        var of = Named<ComboBox>(settings, "Keep the sound of");
        of.SelectedIndex = of.ItemCount - 1;
        await Ready(() => audio.Opened.Last() == new AudioSource("Speakers", true), "the other device");
        settings.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Keep the last 30 seconds").IsChecked = false;
        Assert.Null(model.Clips!.Memory);
        settings.Close();
        page.IfSaved(page.View, () => { });
        w.Close();
    }

    [AvaloniaFact]
    public async Task ClipMacro_writes_down_speech()
    {
        File.Delete(Paths.Config);
        var speech = new FakeSpeech { Says = "Hei kaikki, tervetuloa." };
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: new FakeAudio(), speech: speech);
        var (w, page) = Clips(model);
        string folder = Directory.CreateTempSubdirectory().FullName, file = Path.Combine(folder, "Meeting.wav");
        SoundFiles.Save(SoundFiles.ToRate(new([[.. FakeSpeech.Speech(), .. FakeSpeech.Speech()]], ParakeetEngine.Rate), 48000), file);
        await page.OpenSound(file);
        TranscriptWindow? text = null;
        page.TextShown = t => text = t;
        Pick(page, "File", "Speech to text…");
        Shot(w, "628-clip-text");
        Click(w, "This sound");
        await Ready(() => text != null && !page.Busy, "the text", 20);
        Assert.Matches(@"^0:0\d  Hei kaikki, tervetuloa\.", text!.Shown);
        text.Show();
        Shot(text, "629-clip-text-window");
        foreach (string ending in new[] { "txt", "srt" })
        {
            string to = Path.Combine(folder, "Text." + ending);
            text.AskPlace = () => Task.FromResult<string?>(to);
            await text.Save();
            Assert.Contains("Hei kaikki", File.ReadAllText(to));
        }
        Assert.Contains("-->", File.ReadAllText(Path.Combine(folder, "Text.srt")));
        Click(text, "Add as labels");
        Assert.True(page.Labels.Count >= 2);
        text.Close();
        // The same from a file that is not open.
        Assert.True(SoundFiles.ForSpeech(file).Length > 16000);
        await page.SaveTo(file);
        w.Close();
    }
}
