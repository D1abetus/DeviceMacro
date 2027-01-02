using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class TagTests
{
    static string Asset(string name) => Path.Combine(AppContext.BaseDirectory, "Assets", name);
    static readonly SoundTags Other = new("Laulu \u4F60\u597D", "Someone & Co", "", "7", "1999", "Jazz", "Two\nlines") { Cover = new("image/png", [.. Enumerable.Range(0, 1001).Select(i => (byte)i)]) };

    static void Same(SoundTags a, SoundTags b)
    {
        Assert.Equal(a with { Cover = null }, b with { Cover = null });
        Assert.Equal(a.Cover?.Kind, b.Cover?.Kind);
        Assert.Equal(a.Cover?.Data, b.Cover?.Data);
    }

    /// <summary>The files were made with ffmpeg. In front.m4a the texts are before the sound, so writing them moves the sound.</summary>
    [Theory]
    [InlineData("tags.mp3")]
    [InlineData("tags.flac")]
    [InlineData("tags.m4a")]
    [InlineData("front.m4a")]
    public void Metadata_is_read_and_written(string name)
    {
        string file = Path.Combine(Directory.CreateTempSubdirectory().FullName, name);
        File.Copy(Asset(name), file);
        Same(new("Ääni", "Joku", "Levy", "3/12", "2024", "Rock", "Hei"), SoundTags.Read(file));
        double seconds = OperatingSystem.IsWindows() ? SoundFiles.Load(file).Seconds : 0;
        foreach (var tags in new[] { Other, SoundTags.None, Other })
        {
            tags.Write(file);
            Same(tags, SoundTags.Read(file));
            if (OperatingSystem.IsWindows()) Assert.Equal(seconds, SoundFiles.Load(file).Seconds, 0.03);
        }
        long size = new FileInfo(file).Length;
        Other.Write(file);
        Assert.Equal(size, new FileInfo(file).Length);
        if (Environment.GetEnvironmentVariable("TAGGED") is { } folder) File.Copy(file, Path.Combine(folder, name), true);
    }

    [Fact]
    public void Wav_files_and_converting_keep_the_metadata()
    {
        string folder = Directory.CreateTempSubdirectory().FullName, file = Path.Combine(folder, "a.wav");
        var sound = new SoundData([ClipMacroTests.Sine(440, 0.1)], 48000);
        SoundFiles.Save(sound, file, Other);
        Same(Other, SoundTags.Read(file));
        Assert.Equal(sound.Length, SoundFiles.Load(file).Length);
        Same(Other, SoundTags.Read(SoundFiles.Convert(file, "wav")));
        if (OperatingSystem.IsWindows())
            foreach (string kind in new[] { "mp3", "m4a", "flac" })
            {
                string made = SoundFiles.Convert(file, kind);
                Same(Other, SoundTags.Read(made));
                Assert.InRange(SoundFiles.Load(made).Seconds, 0.09, 0.25);
            }
        byte[] with = File.ReadAllBytes(file);
        Other.Write(file);
        Assert.Equal(with, File.ReadAllBytes(file));
        SoundTags.None.Write(file);
        Assert.Same(SoundTags.None, SoundTags.Read(file));
        SoundFiles.Save(sound, Path.Combine(folder, "b.wav"));
        Assert.Equal(File.ReadAllBytes(Path.Combine(folder, "b.wav")), File.ReadAllBytes(file));
        if (Environment.GetEnvironmentVariable("TAGGED") is { } to) File.WriteAllBytes(Path.Combine(to, "a.wav"), with);
    }

    [Fact]
    public void Damaged_metadata_does_not_stop_a_sound_from_opening()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        var chance = new Random(5);
        foreach (string name in new[] { "tags.mp3", "tags.flac", "tags.m4a", "front.m4a" })
            for (int i = 0; i < 150; i++)
            {
                byte[] x = File.ReadAllBytes(Asset(name));
                for (int k = 0; k < 4; k++) x[chance.Next(Math.Min(x.Length, 400))] = (byte)chance.Next(256);
                if (i % 3 == 0) x = x[..chance.Next(x.Length)];
                string file = Path.Combine(folder, name);
                File.WriteAllBytes(file, x);
                Assert.NotNull(SoundFiles.Tags(file));
            }
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public async Task ClipMacro_has_many_windows()
    {
        File.Delete(Paths.Config);
        var audio = new FakeAudio();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: audio);
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        OpenPart(w, "ClipMacro");
        var first = w.ClipMacro;
        async Task Until(Func<bool> ready, string what) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return ready(); }, what);
        void Key(Window on, Key key, PhysicalKey physical)
        {
            on.KeyPress(key, RawInputModifiers.Control, physical, null);
            Dispatcher.UIThread.RunJobs();
        }
        PartWindow New()
        {
            var made = w.NewClipWindow();
            Dispatcher.UIThread.RunJobs();
            return made;
        }
        Button Find(Window on, string name) => on.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);
        PartWindow two = New(), three = New();
        ClipPart second = (ClipPart)two.Part, third = (ClipPart)three.Part;
        string folder = Directory.CreateTempSubdirectory().FullName, one = Path.Combine(folder, "One.wav"), other = Path.Combine(folder, "Other.wav");
        SoundFiles.Save(new([ClipMacroTests.Sine(440, 1)], 48000), one);
        SoundFiles.Save(new([ClipMacroTests.Sine(300, 2)], 48000), other);
        Assert.False(Find(two, "Paste").IsEnabled);
        await first.OpenSound(one);
        await second.OpenSound(other);
        Assert.Equal((48000, 96000), (first.Sound!.Length, second.Sound!.Length));
        Assert.Equal("Other - ClipMacro", two.Title);
        // Copied in one and pasted in the other.
        first.View.Select(0, 12000);
        Key(w, Avalonia.Input.Key.C, PhysicalKey.C);
        Assert.True(Find(two, "Paste").IsEnabled);
        Key(two, Avalonia.Input.Key.V, PhysicalKey.V);
        await Until(() => !second.Busy && !second.Saved, "the paste");
        Assert.Equal((48000, 108000), (first.Sound.Length, second.Sound.Length));
        Assert.Equal("Other * - ClipMacro", two.Title);
        Shot(two, "139-clipmacro-window");

        // A window gets the recording that it started, and the first one those of the buttons.
        Press(Find(three, "Record"));
        await Until(() => model.Clips!.Recording && Find(three, "Stop").IsEnabled, "recording");
        Assert.False(Find(w, "Stop").IsEnabled);
        Assert.False(Find(two, "Stop").IsEnabled);
        await Task.Delay(100);
        Press(Find(three, "Stop"));
        await Until(() => third.Sound != null && !third.Busy, "the clip");
        Assert.False(third.Saved);
        // Another recording does not take the place of one that is not saved: Record asks what to do with it.
        var kept = third.Sound!;
        PartWindow? beside = null;
        void Opened(PartWindow x) => beside = x;
        w.ClipWindowOpened += Opened;
        async Task Take(PartWindow on)
        {
            await Until(() => model.Clips!.Recording && Find(on, "Stop").IsEnabled, "recording again");
            await Task.Delay(100);
            Press(Find(on, "Stop"));
            await Until(() => !model.Clips!.Recording && on.Part is ClipPart { Sound: not null, Busy: false, Saved: false } && Find(on, "Record").IsEnabled, "the end of it");
        }
        void Ask()
        {
            Press(Find(three, "Record"));
            Dispatcher.UIThread.RunJobs();
            Assert.False(model.Clips!.Recording);
        }
        Ask();
        Shot(three, "145-clipmacro-record-question");
        Click(three, "Cancel");
        Assert.False(model.Clips!.Recording);
        Ask();
        Click(three, "Record in a new window");
        await Take(beside!);
        w.ClipWindowOpened -= Opened;
        Assert.Same(kept, third.Sound);
        // It can go on at the end, or in between at the cursor, which is then after the new part.
        Ask();
        Click(three, "Record to end");
        await Take(three);
        await Until(() => third.Sound!.Length > kept.Length, "the longer sound");
        var longer = third.Sound!;
        Assert.Equal(kept.Channels[0], longer.Channels[0][..kept.Length]);
        Assert.Equal((longer.Length, longer.Length), (third.View.From, third.View.To));
        third.View.Select(100, 100);
        Ask();
        Click(three, $"Record to selection, {WaveView.Time(100.0 / longer.Rate, 3)}");
        await Take(three);
        await Until(() => third.Sound!.Length > longer.Length, "the sound with a new part");
        int added = third.Sound!.Length - longer.Length;
        Assert.Equal(100 + added, third.View.From);
        Assert.Equal(longer.Channels[0], SoundEdit.Delete(third.Sound, 100, 100 + added).Channels[0]);
        var middle = third.Sound;
        Ask();
        Click(three, "Record to beginning");
        await Take(three);
        await Until(() => third.Sound!.Length > middle.Length, "the sound with a new start");
        added = third.Sound!.Length - middle.Length;
        Assert.Equal(added, third.View.From);
        Assert.Equal(middle.Channels[0], third.Sound.Channels[0][added..]);
        // Save and close: without a place nothing is closed or recorded.
        string? place = null;
        int asked = 0;
        third.AskPlace = _ => { asked++; return Task.FromResult(place); };
        Ask();
        Click(three, "Save and close");
        await Until(() => asked == 1 && !third.Busy, "the question of the place");
        Assert.False(model.Clips.Recording);
        Assert.False(third.Saved);
        place = Path.Combine(folder, "Kept.wav");
        int all = third.Sound.Length;
        Ask();
        Click(three, "Save and close");
        await Take(three);
        Assert.Equal(all, SoundFiles.Load(place).Length);
        Assert.Null(third.OpenFile);
        // One that is saved is only closed.
        Assert.True(await third.SaveTo(place));
        Ask();
        Click(three, "Close it");
        await Take(three);
        Assert.Null(third.OpenFile);
        Ask();
        Click(three, "Don't save");
        await Take(three);

        // The settings can choose one of them for good.
        Assert.Equal(ClipOver.Ask, model.Config.ClipOver);
        void Set(string what)
        {
            Click(three, "Settings");
            Dispatcher.UIThread.RunJobs();
            var settings = three.OwnedWindows.OfType<ClipSettingsWindow>().Single();
            var list = settings.GetVisualDescendants().OfType<ComboBox>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Record default");
            Assert.Equal(["Ask", "Cancel", "Save", "Don't save", "Record to beginning", "Record to selection", "Record to end", "Record on a new track", "Record in a new tab", "Record in a new window"], list.Items.OfType<string>());
            list.SelectedItem = what;
            Dispatcher.UIThread.RunJobs();
            settings.Close();
            Dispatcher.UIThread.RunJobs();
        }
        async Task<(SoundData Before, SoundData After, int Added)> With(string what)
        {
            var old = third.Sound!;
            Set(what);
            Press(Find(three, "Record"));
            await Take(three);
            await Until(() => third.Sound != old, what);
            return (old, third.Sound!, third.Sound!.Length - old.Length);
        }
        Set("Cancel");
        Press(Find(three, "Record"));
        Dispatcher.UIThread.RunJobs();
        Assert.False(model.Clips.Recording);
        Assert.StartsWith("Nothing was recorded", third.Told);
        var did = await With("Record to beginning");
        Assert.Equal(did.Before.Channels[0], did.After.Channels[0][did.Added..]);
        // A selection is not removed.
        third.View.Select(200, 900);
        did = await With("Record to selection");
        Assert.Equal(did.Before.Channels[0], SoundEdit.Delete(did.After, 200, 200 + did.Added).Channels[0]);
        did = await With("Record to end");
        Assert.Equal(did.Before.Channels[0], did.After.Channels[0][..did.Before.Length]);
        place = Path.Combine(folder, "Kept too.wav");
        did = await With("Save");
        Assert.Equal(did.Before.Length, SoundFiles.Load(place).Length);
        did = await With("Don't save");
        Press(Find(three, "Undo"));
        Press(Find(three, "Undo"));
        Assert.Same(did.Before, third.Sound);
        Assert.Equal(ClipOver.DontSave, Config.Parse(model.Config.ToJson()).ClipOver);
        model.Config.ClipOver = ClipOver.Ask;
        beside!.Close();
        Dispatcher.UIThread.RunJobs();
        Click(beside, "Don't save");
        Dispatcher.UIThread.RunJobs();
        Assert.False(beside.IsVisible);
        Assert.Equal((one, other), (first.OpenFile, second.OpenFile));
        await model.Clips!.Do(Turn.On);
        Dispatcher.UIThread.RunJobs();
        // It covers nothing that is open.
        Assert.All(new Window[] { w, three }, x => Assert.False(Find(x, "Stop").IsEnabled));
        await Task.Delay(100);
        await model.Clips.Do(Turn.Off);
        await Until(() => first.OpenFile != one && !first.Busy, "the clip of the button");

        // Closing asks only when edits would be lost.
        three.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.True(three.IsVisible);
        Click(three, "Don't save");
        Dispatcher.UIThread.RunJobs();
        Assert.False(three.IsVisible);
        two.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.True(two.IsVisible);
        Click(two, "Don't save");
        Dispatcher.UIThread.RunJobs();
        Assert.False(two.IsVisible);
        Key(w, Avalonia.Input.Key.C, PhysicalKey.C);
        w.Close();
    }

    [AvaloniaFact]
    public async Task ClipMacro_changes_metadata_and_takes_dropped_files()
    {
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: new FakeAudio());
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        OpenPart(w, "ClipMacro");
        var page = w.ClipMacro;
        async Task Ready() => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return !page.Busy; }, "the work");
        string folder = Directory.CreateTempSubdirectory().FullName;
        async Task<string> Tone(string name, double hz, double seconds, int rate = 48000)
        {
            string file = Path.Combine(folder, name);
            SoundFiles.Save(new([ClipMacroTests.Sine(hz, seconds)], rate), file);
            await Task.Yield();
            return file;
        }
        string one = await Tone("One.wav", 440, 1), two = await Tone("Two.wav", 300, 0.5), three = await Tone("Three.wav", 200, 0.25), text = Path.Combine(folder, "text.txt");
        File.WriteAllText(text, "no sound");
        async Task Drop(Avalonia.Point at, params string[] files)
        {
            var data = new DataTransfer();
            foreach (string f in files) data.Add(DataTransferItem.CreateFile((await w.StorageProvider.TryGetFileFromPathAsync(f))!));
            w.DragDrop(at, RawDragEventType.DragEnter, data, DragDropEffects.Copy);
            w.DragDrop(at, RawDragEventType.DragOver, data, DragDropEffects.Copy);
            Dispatcher.UIThread.RunJobs();
            if (page.View.Drop != null && files.Length == 1) Shot(w, "137-clipmacro-drop");
            w.DragDrop(at, RawDragEventType.Drop, data, DragDropEffects.Copy);
            Dispatcher.UIThread.RunJobs();
            await Ready();
            Assert.Null(page.View.Drop);
        }
        Avalonia.Point On(int sample) => page.View.TranslatePoint(page.View.PlaceOf(sample, 1), w)!.Value;
        var middle = page.View.TranslatePoint(new(300, 200), w)!.Value;

        // With nothing open the file is opened, and what is not a sound does nothing.
        await Drop(middle, text);
        Assert.Null(page.Sound);
        await Drop(middle, one);
        Assert.Equal((one, true, 48000), (page.OpenFile, page.Saved, page.Sound!.Length));
        // With a sound open the file goes to the place where it is dropped.
        var before = page.Sound;
        await Drop(On(24000), two);
        Assert.Equal((one, false, 72000), (page.OpenFile, page.Saved, page.Sound.Length));
        Assert.InRange(page.View.From, 23800, 24200);
        Assert.Equal(24000, page.View.To - page.View.From);
        Assert.Equal(before.Channels[0], SoundEdit.Delete(page.Sound, page.View.From, page.View.To).Channels[0]);
        // Several go one after another. Outside the curve they go to the end.
        await Drop(w.ClipMacro.TranslatePoint(new(200, 20), w)!.Value, two, three);
        Assert.Equal((72000 + 24000 + 12000, 72000), (page.Sound.Length, page.View.From));
        void Undo() => Press(page.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Undo"));
        Undo();
        Undo();
        Assert.True(page.Saved);

        // The metadata goes into the file, and can be undone before that.
        async Task Ask(string title)
        {
            page.GetVisualDescendants().OfType<Menu>().First().Items.OfType<MenuItem>().First(i => HeaderOf(i) == "File").Items.OfType<MenuItem>().First(i => HeaderOf(i) == "Metadata…").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            TextBox Box(string name) => w.GetVisualDescendants().OfType<TextBox>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);
            (Box("Title").Text, Box("Artist").Text, Box("Year").Text) = (title, "Someone", "2026");
            Shot(w, "138-clipmacro-metadata");
            Click(w, "OK");
            await Ready();
        }
        await Ask("First");
        Assert.False(page.Saved);
        Undo();
        Assert.True(page.Saved);
        await Ask("Song");
        Assert.True(await page.SaveTo(one));
        Assert.Equal(new SoundTags("Song", "Someone", Year: "2026"), SoundTags.Read(one));
        Assert.Equal(before.Channels[0], SoundFiles.Load(one).Channels[0]);
        await page.OpenSound(two);
        await page.OpenSound(one);
        string copy = Path.Combine(folder, "Copy.wav");
        page.View.Select(0, 100);
        Assert.True(await page.SaveTo(copy));
        Assert.Equal("Song", SoundTags.Read(copy).Title);

        void CloseTab()
        {
            Dispatcher.UIThread.RunJobs();
            Press(page.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Close ") == true));
            Dispatcher.UIThread.RunJobs();
        }
        // Closing a saved sound asks nothing.
        CloseTab();
        Assert.Null(page.Sound);
        Assert.DoesNotContain(page.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Close ") == true);
        Undo();
        Assert.Equal(copy, page.OpenFile);
        // With changes it asks: Cancel keeps it open, Save saves first, and the third closes without saving.
        await Ask("Another song");
        w.KeyPress(Avalonia.Input.Key.W, RawInputModifiers.Control, PhysicalKey.W, null);
        Dispatcher.UIThread.RunJobs();
        Shot(w, "144-clipmacro-close");
        Click(w, "Cancel");
        Assert.False(page.Saved);
        CloseTab();
        Click(w, "Save");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return page.Sound == null; }, "the sound to close");
        Assert.Equal("Another song", SoundTags.Read(copy).Title);
        await page.OpenSound(copy);
        await Ask("Not this");
        CloseTab();
        Click(w, "Don't save");
        Assert.Null(page.Sound);
        Assert.Equal("Another song", SoundTags.Read(copy).Title);
        // Save as asks for the place, and the file that was open stays as it was. Without a place the sound stays open.
        await page.OpenSound(copy);
        await Ask("Elsewhere");
        string? place = null;
        List<string> types = [];
        page.AskPlace = o => { types = [.. o.FileTypeChoices!.Select(t => t.Name)]; return Task.FromResult(place); };
        CloseTab();
        Click(w, "Save as…");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return types.Count > 0 && !page.Busy; }, "the question");
        Assert.Equal(5, types.Count);
        Assert.Equal("CLIPMACRO", types[^1]);
        Assert.Equal(Path.GetExtension(copy).TrimStart('.').ToUpperInvariant(), types[0]);
        Assert.NotNull(page.Sound);
        place = Path.Combine(Path.GetDirectoryName(copy)!, "elsewhere.wav");
        CloseTab();
        Click(w, "Save as…");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return page.Sound == null; }, "the sound to close");
        Assert.Equal(("Another song", "Elsewhere"), (SoundTags.Read(copy).Title, SoundTags.Read(place).Title));
        // The same from the keyboard.
        await page.OpenSound(copy);
        place = Path.Combine(Path.GetDirectoryName(copy)!, "again.wav");
        w.KeyPress(Avalonia.Input.Key.S, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.S, null);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return page.OpenFile == place && !page.Busy; }, "the new file");
        w.Close();
    }
}
