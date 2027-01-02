using System.Collections.Concurrent;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>The cards of SoundMacro and VoiceMacro, many samples of one sound, and the level that is found by playing the sound.</summary>
public class SoundCardTests
{
    static LevelFinder Heard(double others, params double[] peaks)
    {
        var f = new LevelFinder(others);
        foreach (double p in peaks)
        {
            for (int i = 0; i < 20; i++) f.Push(p * i / 20);
            f.Push(p);
            for (int i = 0; i < 60; i++) f.Push(0.05);
        }
        return f;
    }

    [Fact]
    public void A_level_goes_between_the_sound_and_the_others()
    {
        var two = Heard(0, 0.95, 0.9);
        Assert.Equal((2, null), (two.Look().Times, two.Look().Level));
        Assert.Equal([0.95, 0.9], two.Peaks);

        // Nothing else was heard, so room is left for what may still come.
        var alone = Heard(0, 0.95, 0.9, 0.93).Look();
        Assert.Equal((3, 0.9, 0.7), (alone.Times, alone.Least, alone.Level!.Value));

        // Something else plays between, and it is not counted.
        var mixed = Heard(0.3, 0.9, 0.55, 0.94, 0.6, 0.88, 0.5).Look();
        Assert.Equal((3, 0.88, 0.6, 0.74), (mixed.Times, mixed.Least, mixed.Next, mixed.Level!.Value));

        // A faint match gets a low level, and another sound of the list that matches as well leaves none.
        Assert.InRange(Heard(0, 0.55, 0.6, 0.58).Look().Level!.Value, 0.4, 0.5);
        Assert.Null(Heard(0.87, 0.9, 0.95, 0.88).Look().Level);
        Assert.InRange(Heard(0.75, 0.9, 0.95, 0.91).Look().Level!.Value, 0.8, 0.85);
    }

    [Fact]
    public void A_sound_with_an_echo_is_heard_once()
    {
        var f = new LevelFinder(0);
        foreach (double s in new[] { 0.1, 0.5, 0.8, 0.5, 0.9, 0.6, 0.1 }) f.Push(s);
        Assert.Equal([0.9], f.Peaks);
        for (int i = 0; i < 50; i++) f.Push(0);
        f.Push(0.7);
        f.Push(0);
        Assert.Equal([0.9, 0.7], f.Peaks);
    }

    [Fact]
    public void Samples_are_copied_checked_and_removed()
    {
        var c = new SoundClip { Id = "a", File = "1.wav" };
        Assert.False(c.RemoveFile("1.wav"));
        c.AddFile("2.wav");
        var copy = c.Copy();
        c.AddFile("3.wav");
        Assert.Equal(["1.wav", "2.wav"], copy.Files);
        // The first one can go too, and the next takes its place.
        Assert.True(c.RemoveFile("1.wav"));
        Assert.Equal(["2.wav", "3.wav"], c.Files);
        Assert.True(c.RemoveFile("3.wav"));
        Assert.Null(c.More);

        var config = new Config();
        config.Current.Sound.Clips.Add(new() { Id = "a", File = "1.wav", More = ["../2.wav", "", "2.wav", "1.wav", "3.wav", "4.wav", "5.wav", "6.wav"] });
        var back = Config.Parse(config.ToJson());
        Assert.Equal(["1.wav", "2.wav", "3.wav", "4.wav", "5.wav"], back.Current.Sound.Clips[0].Files);
        Assert.Equal(5, back.Recordings.Count());
        Assert.Equal(back.Current.Sound.Clips[0].Files, back.SoundSetup().Clips[0].Files);
    }

    [Fact]
    public async Task Any_sample_of_a_sound_is_enough_and_they_share_the_cooldown()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        var (input, audio) = (new FakeInput(), new FakeAudio());
        using var player = new MacroPlayer(input);
        float[] rise = FakeAudio.Tone(800, 3000), low = FakeAudio.Tone(300, 250), bell = FakeAudio.Tone(1500, 1200);
        string first = SoundWaiter.Save(folder, rise), second = SoundWaiter.Save(folder, low), other = SoundWaiter.Save(folder, bell);
        static Macro Press(string key) => new() { Steps = [new() { Kind = StepKind.KeyPress, Key = key }] };
        SoundSetup Setup(double cooldown) => new(new("", true), false,
            [new(new("a", "mine", true, 0.75, cooldown, Press("KeyA")), first, 0.5, [second, "gone.wav"]), new(new("b", "bell", true, 0.75, 0, Press("KeyB")), other, 0.5)]);
        using var s = new SoundListener(audio, player, folder, Setup(0.5));
        var notes = new ConcurrentQueue<string>();
        s.Noted += (_, text) => notes.Enqueue(text);
        s.Start();
        await Wait.Until(() => s.State == ListenState.On, "listening");
        Assert.Contains(notes, n => n.StartsWith("One sample of mine was skipped"));
        audio.Play([.. low, .. new float[48000]]);
        await Wait.Until(() => input.Log.Count == 2, "the second sample");
        audio.Play([.. rise, .. new float[48000]]);
        await Wait.Until(() => input.Log.Count == 4, "the first sample");
        audio.Play([.. bell, .. new float[48000]]);
        await Wait.Until(() => input.Log.Count == 6, "the other sound");
        Assert.Equal(["+KeyA", "-KeyA", "+KeyA", "-KeyA", "+KeyB", "-KeyB"], input.Log);
        Assert.Equal(["a", "b"], s.GetCurves().Ids);
        Assert.Equal(["mine", "mine", "bell"], s.Trail.Get().Marks.Select(m => m.Name));
        s.SetUp(Setup(3600));
        audio.Play([.. low, .. new float[48000], .. rise, .. new float[48000], .. bell, .. new float[24000]]);
        await Wait.Until(() => input.Log.Count == 8, "the bell");
        Assert.Equal("-KeyB", input.Log.Last());
    }

    [Fact]
    public void The_trail_keeps_the_last_seconds()
    {
        var t = new SoundTrail();
        t.Mark("old");
        t.Push(new float[1000], 1000);
        Assert.Equal((50, 50, 1), (t.Get().Count, t.Get().Peaks.Length, t.Get().Marks.Length));
        t.Push([.. new float[19], -0.5f], 1000);
        Assert.Equal(0.5f, t.Get().Peaks[^1]);
        t.Push(new float[20 * SoundTrail.Kept], 1000);
        Assert.Equal(SoundTrail.Kept, t.Get().Peaks.Length);
        t.Mark("new");
        Assert.Equal("new", Assert.Single(t.Get().Marks).Name);
        t.Clear();
        Assert.Empty(t.Get().Peaks);
    }

    [AvaloniaFact]
    public async Task Cards_flash_change_to_rows_and_the_level_is_found_by_playing()
    {
        File.Delete(Paths.Config); // the test before may have left its settings
        var (input, audio, sounds) = (new FakeInput(), new FakeAudio(), new FakeSounds());
        using var model = new AppModel(new FakeKeyboard(), input, sounds: sounds, audio: audio, speech: new FakeSpeech());
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        Directory.CreateDirectory(Paths.Recordings);
        float[] fish = FakeAudio.Tone(800, 3000), bell = FakeAudio.Tone(1500, 1200);
        var clip = new SoundClip { Id = "fish", Name = "Fish bite", Threshold = 0.95, File = model.Sound!.Save(fish) };
        model.Profile.Sound.Clips.AddRange([clip, new() { Id = "bell", Name = "Bell", File = model.Sound.Save(bell) }]);
        model.Config.Macros.Add(new() { Id = "reel", Name = "Reel in", Steps = [new() { Kind = StepKind.Click }] });
        model.Profile.ButtonsOf(DeviceIds.Sound)["fish"] = new() { Kind = ActionKind.Macro, MacroId = "reel" };
        model.Touch();
        UiTests.OpenPart(w, "SoundMacro");
        w.Sound!.Reload();
        void Run() { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }
        Task Until(Func<bool> done, string what) => Wait.Until(() => { Run(); return done(); }, what);
        Run();
        Button Named(string name) => w.Sound.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == name);
        TriggerCard Card(string id) => w.Sound.GetVisualDescendants().OfType<TriggerCard>().Single(c => c.Id == id);
        bool Says(string part) => w.Sound.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text?.Contains(part) == true);
        Assert.True(Says("Reel in"));
        Assert.True(Says("No macro yet"));

        // The card plays the recording, and a click on the card chooses it.
        UiTests.Press(Named("Play Bell"));
        Assert.Contains(sounds.Log, l => l.Contains(model.Profile.Sound.Clips[1].File));
        Assert.True(Card("fish").Chosen);
        UiTests.Press(Card("bell"));
        Assert.Equal((false, true), (Card("fish").Chosen, Card("bell").Chosen));
        UiTests.Press(Card("fish"));

        // Cards and rows are one setting for both parts, and it is kept.
        UiTests.Press(Named("Show as rows"));
        Run();
        Assert.True(Config.Parse(model.Config.ToJson()).ListenRows);
        UiTests.Shot(w, "240-sound-rows");
        UiTests.Press(Named("Show as cards"));
        Run();

        // Samples.
        string sample = model.Sound.Save(FakeAudio.Tone(820, 2900));
        clip.AddFile(sample);
        model.Touch();
        w.Sound.Reload();
        Run();
        sounds.Log.Clear();
        UiTests.Press(Named("Play sample 2"));
        Assert.Contains(sounds.Log, l => l.Contains(sample));
        UiTests.Shot(w, "241-sound-samples");

        // While the level is looked for, no macros run, also when the page itself listens.
        model.Sound.Start();
        await Until(() => model.Sound.State == ListenState.On, "listening");
        UiTests.Click(w, "Find the level");
        await Until(() => audio.Opened.Count == 2, "the ear");
        Assert.True(Says("Play \"Fish bite\" 3 times"));
        // Both listeners read the same sound here, so the page stops to leave all of it to the other one.
        model.Sound.Stop();
        await Until(() => model.Sound.State == ListenState.Off, "stop");
        float[] pause = new float[48000];
        audio.Play([.. fish, .. pause]);
        await Until(() => Says("Play it 2 more times"), "once");
        audio.Play([.. bell, .. pause, .. fish.Select(x => x * 0.4f), .. pause, .. fish, .. pause]);
        await Until(() => Says("separates it from the others"), "a level");
        UiTests.Shot(w, "242-sound-level");
        UiTests.Click(w, "Use this level");
        Run();
        Assert.InRange(clip.Threshold, 0.5, 0.9);
        Assert.NotEqual(0.95, clip.Threshold);
        Assert.False(Says("separates it"));
        Assert.Empty(input.Log);
        Assert.False(model.Sound.OnlyShow);

        // Leaving the page closes the panel, so that macros run again.
        UiTests.Click(w, "Find the level");
        Run();
        Assert.True(model.Sound.OnlyShow);
        UiTests.OpenPart(w, "VoiceMacro");
        Run();
        Assert.False(model.Sound.OnlyShow);
        UiTests.OpenPart(w, "SoundMacro");
        Run();
        Assert.False(Says("Play \"Fish bite\""));
        await Wait.Until(() => { Run(); return true; }, "close");

        // With the level in use the sound runs its macro, and only its own card flashes.
        model.Sound.Start();
        await Until(() => model.Sound.State == ListenState.On, "listening again");
        audio.Play([.. fish, .. pause]);
        await Until(() => input.Log.Contains("-Left") && Card("fish").Flashes == 1, "the flash");
        Assert.Equal(0, Card("bell").Flashes);
        Assert.Equal("fish", w.Sound.GetVisualDescendants().OfType<TriggerCard>().First(c => c.Chosen).Id);
        UiTests.Shot(w, "243-sound-flash");
        model.Sound.Stop();
        await Until(() => model.Sound.State == ListenState.Off, "the end");

        // The first sample goes, and its file with it.
        string first = clip.File;
        UiTests.Press(Named("Remove sample 1"));
        Run();
        Assert.Equal([sample], clip.Files);
        Assert.False(File.Exists(Path.Combine(Paths.Recordings, first)));
        Assert.DoesNotContain(w.Sound.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b)?.StartsWith("Remove sample") == true);

        (w.Width, w.Height) = (980, 640);
        Run();
        UiTests.Shot(w, "244-sound-small");
        Themes.Use(Themes.Find("light"));
        Run();
        UiTests.Shot(w, "245-sound-light");
        Themes.Use(Themes.Find("dark"));
        // The next test counts the files.
        foreach (string f in Directory.GetFiles(Paths.Recordings)) File.Delete(f);
        w.Close();
    }
}
