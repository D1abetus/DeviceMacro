using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.App.Images;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class ClipTests
{
    readonly FakeAudio _audio = new();
    readonly string _folder = Path.Combine(Directory.CreateTempSubdirectory().FullName, "clips");

    ClipRecorder Recorder(AudioSource? source = null) => new(_audio, () => new(source ?? new("Desk microphone"), _folder));
    string[] Files() => Directory.Exists(_folder) ? Directory.GetFiles(_folder) : [];

    [Fact]
    public async Task One_press_records_and_the_next_saves()
    {
        using var clips = Recorder();
        using var player = new MacroPlayer(new FakeInput()) { Clips = clips };
        var c = Config.Fresh();
        c.Current.ButtonsOf(DeviceIds.K95)["G1"] = new() { Kind = ActionKind.Step, Step = new() { Kind = StepKind.Record } };
        c = Config.Parse(c.ToJson());
        Assert.Equal("Start / stop recording", MacroText.Describe(c, DeviceIds.K95, "G1", ""));
        var macro = c.SetupFor(DeviceIds.K95).Buttons["G1"]!;
        string? saved = null, ended = "not yet";
        clips.Saved += (_, file, why) => (ended, saved) = (why, file);
        var tone = FakeAudio.Tone(400, 900);
        _audio.Play(tone);
        player.Press("k95:G1", macro);
        await Wait.Until(() => clips.Recording && !player.IsRunning("k95:G1"), "recording");
        Assert.Equal(new AudioSource("Desk microphone"), Assert.Single(_audio.Opened));
        await Wait.Until(() => _audio.Left == 0, "the whole sound");
        await Task.Delay(50);
        player.Press("k95:G1", macro);
        await Wait.Until(() => saved != null, "the file");
        Assert.False(clips.Recording);
        Assert.Null(ended);
        var x = Wav.Read(Assert.Single(Files()), ClipRecorder.Rate);
        Assert.True(x.Length >= tone.Length);
        for (int i = 0; i < tone.Length; i++) Assert.Equal(tone[i], x[i], 0.001f);
    }

    [Fact]
    public async Task Start_and_stop_can_be_separate_and_clips_are_never_replaced()
    {
        using var clips = Recorder();
        await clips.Do(Turn.Off);
        Assert.False(clips.Recording);
        for (int i = 1; i <= 3; i++)
        {
            await clips.Do(Turn.On);
            await clips.Do(Turn.On);
            await Task.Delay(50);
            await clips.Do(Turn.Off);
            Assert.Equal(i, Files().Length);
        }
        Assert.Equal(3, _audio.Opened.Count);
    }

    [Fact]
    public async Task What_was_recorded_is_kept_when_the_device_goes_away_or_the_app_quits()
    {
        var clips = Recorder();
        string? why = null;
        clips.Saved += (_, _, w) => why = w;
        await clips.Do(Turn.Toggle);
        await Task.Delay(50);
        _audio.Problem = "Desk microphone stopped sending sound.";
        // The recording ends first, and is told about when the file is ready.
        await Wait.Until(() => !clips.Recording && why != null, "the end");
        Assert.Equal(_audio.Problem, why);
        Assert.NotEmpty(Wav.Read(Assert.Single(Files()), ClipRecorder.Rate));

        await Assert.ThrowsAsync<InvalidOperationException>(() => clips.Do(Turn.Toggle));
        Assert.Single(Files());
        _audio.Problem = null;
        await clips.Do(Turn.Toggle);
        await Task.Delay(50);
        clips.Dispose();
        Assert.Equal(2, Files().Length);
        Assert.All(Files(), f => Assert.NotEmpty(Wav.Read(f, ClipRecorder.Rate)));
    }

    [Fact]
    public async Task A_clip_can_be_an_mp3_and_a_failure_keeps_the_wav()
    {
        Action<string, string> convert = (wav, mp3) => File.Copy(wav, mp3);
        using var clips = new ClipRecorder(_audio, () => new(new(""), _folder, convert));
        (string File, string? Why) saved = default;
        clips.Saved += (_, file, why) => saved = (file, why);
        async Task Clip()
        {
            await clips.Do(Turn.On);
            await Task.Delay(50);
            await clips.Do(Turn.Off);
        }
        await Clip();
        Assert.Equal(saved.File, Assert.Single(Files()));
        Assert.EndsWith(".mp3", saved.File);
        Assert.Null(saved.Why);
        convert = (_, mp3) => { File.WriteAllText(mp3, "half"); throw new InvalidOperationException("No encoder."); };
        await Clip();
        Assert.EndsWith(".wav", saved.File);
        Assert.Contains("No encoder.", saved.Why);
        Assert.Equal(2, Files().Length);
        Assert.NotEmpty(Wav.Read(saved.File!, ClipRecorder.Rate));
    }

    [Fact]
    public async Task Clips_can_be_stereo_with_another_rate()
    {
        using var clips = new ClipRecorder(_audio, () => new(new(""), _folder) { Channels = 2, Rate = 44100 });
        // Left and right take turns.
        _audio.Play(Enumerable.Range(0, 88200).Select(i => i % 2 == 0 ? 0.5f : -0.25f));
        await clips.Do(Turn.On);
        await Wait.Until(() => _audio.Left == 0 && clips.Takes[0].Seconds > 1, "the sound");
        await clips.Do(Turn.Off);
        Assert.Equal((44100, 2), _audio.Format);
        var x = SoundFiles.Load(Assert.Single(Files()));
        Assert.Equal((44100, 2), (x.Rate, x.Channels.Length));
        Assert.Equal((0.5f, -0.25f), (MathF.Round(x.Channels[0][40000], 3), MathF.Round(x.Channels[1][40000], 3)));
    }

    [Fact]
    public async Task Sound_activated_recording_leaves_the_quiet_out()
    {
        using var clips = new ClipRecorder(_audio, () => new(new(""), _folder) { Above = -40 });
        string? failed = null;
        clips.Failed += (_, why) => failed = why;
        // -46 dB is not enough.
        float[] Quiet(double seconds) => [.. Enumerable.Repeat(0.005f, (int)(seconds * ClipRecorder.Rate))];
        float[] Loud(double seconds) => [.. Enumerable.Repeat(0.5f, (int)(seconds * ClipRecorder.Rate))];
        _audio.Play(Quiet(1));
        await clips.Do(Turn.On);
        await Wait.Until(() => _audio.Left == 0, "the quiet");
        Assert.True(clips.Takes.Single().Waiting);
        await clips.Do(Turn.Off);
        Assert.Contains("-40 dB", failed);
        Assert.Empty(Files());

        _audio.Play([.. Quiet(2), .. Loud(1), .. Quiet(0.3), .. Loud(1), .. Quiet(3), .. Loud(1), .. Quiet(2)]);
        await clips.Do(Turn.On);
        await Wait.Until(() => _audio.Left == 0 && clips.Takes[0].Waiting, "the sound");
        await clips.Do(Turn.Off);
        var x = Wav.Read(Assert.Single(Files()), ClipRecorder.Rate);
        // 0.2 s before and 0.5 s after each part. The short pause stays.
        Assert.Equal(0.2 + 2.3 + 0.5 + 0.2 + 1 + 0.5, (double)x.Length / ClipRecorder.Rate, 0.021);
        Assert.Equal(3 * ClipRecorder.Rate, x.Count(v => v > 0.4));
        Assert.True(x[ClipRecorder.Rate / 10] < 0.01);
    }

    [Fact]
    public async Task A_boost_raises_the_quiet_and_holds_the_loud_back()
    {
        // The level of sound activation is that of the sound before the boost.
        int? above = null;
        using var clips = new ClipRecorder(_audio, () => new(new(""), _folder) { Boost = 20, Above = above });
        string? failed = null;
        clips.Failed += (_, why) => failed = why;
        static IEnumerable<float> Tone(float height, double seconds) => Enumerable.Range(0, (int)(seconds * ClipRecorder.Rate)).Select(i => height * MathF.Sin(i * MathF.Tau / 100));
        _audio.Play([.. Tone(0.01f, 1), .. Tone(0.5f, 1), .. Tone(0.01f, 2)]);
        await clips.Do(Turn.On);
        await Wait.Until(() => _audio.Left == 0 && clips.Takes[0].Seconds > 3.9, "the sound");
        await clips.Do(Turn.Off);
        string file = Assert.Single(Files());
        var x = Wav.Read(file, ClipRecorder.Rate);
        float Peak(double from, double to) => x[(int)(from * ClipRecorder.Rate)..(int)(to * ClipRecorder.Rate)].Max(Math.Abs);
        Assert.Equal(0.1f, Peak(0.1, 0.9), 0.002f);
        Assert.InRange(Peak(1, 2), 0.9f, 0.951f);
        Assert.Equal(0.1f, Peak(3.7, 3.9), 0.002f);

        File.Delete(file);
        above = -30;
        _audio.Play(Tone(0.01f, 1));
        await clips.Do(Turn.On);
        await Wait.Until(() => _audio.Left == 0, "the quiet");
        await clips.Do(Turn.Off);
        Assert.Contains("-30 dB", failed);
    }

    [Fact]
    public async Task The_level_test_follows_the_boost_and_the_device_and_saves_nothing()
    {
        var how = new RecordingSetup(new("First"), _folder);
        using var clips = new ClipRecorder(_audio, () => how);
        void Play() => _audio.Play(Enumerable.Repeat(0.01f, ClipRecorder.Rate));
        async Task Hears(LevelTest test, float before, float after)
        {
            Play();
            await Wait.Until(() => test.Take() is var (b, a) && b == before && MathF.Abs(a - after) < 0.001f, $"{after}");
        }
        using (var test = clips.Listen())
        {
            await Hears(test, 0.01f, 0.01f);
            how = how with { Boost = 20 };
            await Hears(test, 0.01f, 0.1f);
            how = how with { Source = new("Second", true), Channels = 2 };
            // Otherwise the first device could still hear the next sound.
            await Wait.Until(() => _audio.Opened.Count == 2, "the second device");
            await Hears(test, 0.01f, 0.1f);
            Assert.Equal([new("First"), new("Second", true)], _audio.Opened);
            Assert.False(clips.Recording);
            _audio.Problem = "It was unplugged";
            await Wait.Until(() => test.Problem == "It was unplugged", "the problem");
        }
        Assert.Empty(Files());
    }

    [Fact]
    public void The_levels_tell_in_words_if_the_boost_works()
    {
        static string About(float before, float after, int boost)
        {
            var l = new BoostLevels();
            l.Add(before, after);
            return l.About(boost);
        }
        Assert.Contains("No sound", About(0, 0, 20));
        Assert.Equal("Volume boost is off. The recording would still be quiet, so raise Volume boost.", About(0.002f, 0.002f, 0));
        Assert.Equal("Volume boost works. It raises the sound by 30 dB. The recording is loud enough.", About(0.002f, 0.0632f, 30));
        Assert.Contains("by 6 dB now, because louder would break up", About(0.475f, 0.95f, 20));
        Assert.Equal(["silent", "-54 dB", "0 dB"], new[] { 0, 0.002f, 1 }.Select(BoostLevels.Text));
    }

    [Fact]
    public void A_boost_treats_both_channels_alike_and_leaves_the_loudest_as_it_is()
    {
        float[] x = [0.5f, -0.25f, 1.2f, 0.1f];
        new Boost(40, ClipRecorder.Rate, 2).Raise(x);
        Assert.Equal([0.95f, -0.475f, 1.2f, 0.1f], x.Select(v => MathF.Round(v, 3)));
    }

    [Fact]
    public async Task The_latest_clip_is_played()
    {
        var sounds = new FakeSounds();
        using var clips = Recorder();
        using var player = new MacroPlayer(new FakeInput()) { Clips = clips, Sounds = sounds };
        string? failed = null;
        player.Failed += (_, why) => failed = why;
        var play = new Macro { Steps = [new() { Kind = StepKind.PlayClip }] };
        player.Press("k95:G2", play);
        await Wait.Until(() => failed?.StartsWith("There is no clip") == true, "the reason");
        string last = "";
        clips.Saved += (_, file, _) => last = file;
        for (int i = 0; i < 2; i++)
        {
            await clips.Do(Turn.On);
            await Task.Delay(50);
            await clips.Do(Turn.Off);
            Assert.Equal(last, clips.Latest());
        }
        // One that is still being recorded is not ready to be played.
        await clips.Do(Turn.On);
        Assert.Equal(last, clips.Latest());
        await Wait.Until(() => !player.IsRunning("k95:G2"), "the first press");
        player.Press("k95:G2", play);
        await Wait.Until(() => sounds.Log.Any(l => l.Contains(last)), "the clip");
    }

    [Fact]
    public async Task A_clip_can_have_a_set_length_and_be_stopped_before_it()
    {
        int seconds = 1;
        using var clips = new ClipRecorder(_audio, () => new(new(""), _folder, null, seconds));
        (string? File, string? Why) saved = default;
        clips.Saved += (_, file, why) => saved = (file, why);
        await clips.Do(Turn.Toggle);
        await Wait.Until(() => saved.File != null && !clips.Recording, "the end of the time");
        Assert.Null(saved.Why);
        Assert.Equal(ClipRecorder.Rate, Wav.Read(saved.File!, ClipRecorder.Rate).Length);
        saved = default;
        seconds = 3600;
        await clips.Do(Turn.Toggle);
        await Task.Delay(50);
        await clips.Do(Turn.Toggle);
        Assert.False(clips.Recording);
        Assert.InRange(Wav.Read(saved.File!, ClipRecorder.Rate).Length, 1, 3599 * ClipRecorder.Rate);
    }

    static MacroStep Step(string? device = null, bool playing = false, Turn? turn = null, bool pauses = false) =>
        new() { Kind = StepKind.Record, Device = device, Playing = playing ? true : null, Turn = turn, Pauses = pauses ? true : null };

    [Fact]
    public async Task Many_devices_are_recorded_at_the_same_time()
    {
        using var clips = Recorder();
        var saved = new System.Collections.Concurrent.ConcurrentQueue<string>();
        clips.Saved += (take, _, _) => saved.Enqueue(take.Name);
        await clips.Do(Step());
        await clips.Do(Step("Headset"));
        await clips.Do(Step("Speakers", true));
        await clips.Do(Turn.On, by: this);
        Assert.Equal(["Desk microphone", "Headset", "Speakers", "Desk microphone"], clips.Takes.Select(t => t.Name));
        // Starting one again changes nothing, and each step stops its own.
        await clips.Do(Step("Headset", turn: Turn.On));
        Assert.Equal(4, clips.Takes.Count);
        await Task.Delay(50);
        await clips.Do(Step("Headset"));
        Assert.Equal(["Headset"], saved);
        await clips.Do(Step("Speakers", true, Turn.Off));
        // The name of the device in the settings is the same recording too.
        await clips.Do(Step("Desk microphone", turn: Turn.Off));
        Assert.Equal(["Headset", "Speakers", "Desk microphone"], saved);
        Assert.Same(this, Assert.Single(clips.Takes).By);
        await clips.Do(Step("Headset", turn: Turn.Off));
        Assert.True(clips.Recording);
        await clips.Do(Step("Headset"));
        await Task.Delay(50);
        await clips.Do(Step(turn: Turn.Off));
        Assert.False(clips.Recording);
        Assert.Equal(5, Files().Length);
        Assert.All(Files(), f => Assert.NotEmpty(Wav.Read(f, ClipRecorder.Rate)));
    }

    [Fact]
    public async Task A_recording_is_paused_and_goes_on()
    {
        using var clips = Recorder();
        async Task Heard(float level)
        {
            _audio.Play(Enumerable.Repeat(level, ClipRecorder.Rate));
            await Wait.Until(() => _audio.Left == 0, "the sound");
            await Task.Delay(30);
        }
        var step = Step(pauses: true);
        await clips.Do(step);
        await Heard(0.5f);
        await clips.Do(step);
        Assert.True(Assert.Single(clips.Takes).Paused);
        await Task.Delay(30);
        await Heard(0.9f);
        await clips.Do(step);
        Assert.False(clips.Takes[0].Paused);
        await Heard(0.25f);
        await clips.Do(step);
        // Start goes on too, and a paused one can be stopped.
        await clips.Do(Step(turn: Turn.On));
        Assert.False(clips.Takes[0].Paused);
        await clips.Do(step);
        await clips.Do(Step(turn: Turn.Off));
        var x = Wav.Read(Assert.Single(Files()), ClipRecorder.Rate);
        Assert.Equal((ClipRecorder.Rate, 0, ClipRecorder.Rate), (x.Count(v => MathF.Abs(v - 0.5f) < 0.01), x.Count(v => v > 0.8), x.Count(v => MathF.Abs(v - 0.25f) < 0.01)));
    }

    [Fact]
    public async Task Pause_only_pauses_and_start_goes_on()
    {
        using var clips = Recorder();
        MacroStep pause = Step(turn: Turn.On, pauses: true), start = Step(turn: Turn.On);
        bool[] Paused() => [.. clips.Takes.Select(t => t.Paused)];
        await clips.Do(pause);
        Assert.False(clips.Recording);
        await clips.Do(Step("Headset", turn: Turn.On));
        await clips.Do(Step("Speakers", turn: Turn.On));
        await clips.Do(Turn.On, by: this);
        await clips.Do(Step("Speakers", turn: Turn.On, pauses: true));
        await clips.Do(Step("Speakers", turn: Turn.On, pauses: true));
        Assert.Equal([false, true, false], Paused());
        // Without a device it is for every recording, and nothing new starts.
        await clips.Do(pause);
        await clips.Do(pause);
        Assert.Equal([true, true, true], Paused());
        await clips.Do(Step("Headset", turn: Turn.On));
        Assert.Equal([false, true, true], Paused());
        await clips.Do(start);
        Assert.Equal([false, false, false], Paused());
        await clips.Do(start);
        Assert.Equal(4, clips.Takes.Count);
        await clips.Do(Step(turn: Turn.Off));
        Assert.Empty(clips.Takes);

        // A button can pause what a window records.
        await clips.Do(Turn.On, by: this);
        await clips.Do(Step(pauses: true));
        Assert.Equal([true], Paused());
        await clips.Do(Step(pauses: true));
        Assert.Equal([false], Paused());
    }

    [Fact]
    public async Task A_recording_is_saved_as_the_step_that_stops_it_wants()
    {
        string other = Path.Combine(Path.GetDirectoryName(_folder)!, "ready");
        Func<string, ClipEnd, string> finish = SoundFiles.Finish;
        using var clips = new ClipRecorder(_audio, () => new(new(""), _folder) { Finish = (wav, how) => finish(wav, how) });
        (string File, string? Why) saved = default;
        clips.Saved += (_, file, why) => saved = (file, why);
        async Task Clip(MacroStep stop)
        {
            await clips.Do(Step(turn: Turn.On));
            _audio.Play([.. ClipMacroTests.Sine(440, 1).Select(v => v * 0.2f), .. new float[2 * ClipRecorder.Rate], .. ClipMacroTests.Sine(440, 1).Select(v => v * 0.2f)]);
            await Wait.Until(() => _audio.Left == 0, "the sound");
            await clips.Do(stop);
        }
        var stop = Step(turn: Turn.Off);
        (stop.After, stop.To) = (ClipAfter.Save, other);
        await Clip(stop);
        Assert.Equal((other, null), (Path.GetDirectoryName(saved.File), saved.Why));
        Assert.Empty(Files());
        Assert.Equal(saved.File, clips.Latest());
        double raw = SoundFiles.Load(saved.File!).Seconds;

        stop.Fixes = [SoundFix.Normalize, SoundFix.Silence, SoundFix.Clicks, SoundFix.Hum, SoundFix.Breaths];
        await Clip(stop);
        Assert.Null(saved.Why);
        var ready = SoundFiles.Load(saved.File!);
        Assert.InRange(ready.Seconds, 2, raw - 1.5);
        Assert.InRange(SoundEdit.Peak(ready, 0, ready.Length), 0.85f, 1);
        Assert.Equal(2, Directory.GetFiles(other).Length);

        // When it can't be made, the recording stays in the folder of the clips.
        finish = (_, _) => throw new InvalidOperationException("No encoder.");
        await Clip(stop);
        Assert.Contains("No encoder.", saved.Why);
        Assert.Equal(saved.File, Assert.Single(Files()));
    }

    [Fact]
    public void Windows_makes_every_format_of_the_step()
    {
        if (!OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(_folder);
        foreach (var format in Enum.GetValues<SoundFormat>())
            foreach (var fixes in new List<SoundFix>?[] { null, [SoundFix.Normalize] })
            {
                string wav = Path.Combine(_folder, "Clip.wav");
                SoundFiles.Save(new([ClipMacroTests.Sine(440, 1)], 48000), wav);
                string made = SoundFiles.Finish(wav, new(ClipAfter.Save, null, format, fixes));
                Assert.Equal(made, Assert.Single(Files()));
                Assert.EndsWith(format.ToString(), made, StringComparison.OrdinalIgnoreCase);
                Assert.InRange(SoundFiles.Load(made).Seconds, 0.9, 1.2);
                File.Delete(made);
            }
    }

    [Fact]
    public void Quiet_and_very_short_recordings_can_be_cleaned()
    {
        SoundFix[] all = Enum.GetValues<SoundFix>();
        foreach (int length in new[] { 960, 48000 })
            foreach (float level in new[] { 0f, 0.001f })
                Assert.Equal(length, SoundFixes.Apply(new([[.. ClipMacroTests.Sine(440, 1).Take(length).Select(v => v * level)]], 48000), all).Length);
    }

    [Fact]
    public void The_step_keeps_and_tells_its_settings()
    {
        var c = Config.Fresh();
        c.Macros.Add(new() { Id = "a", Steps = [new() { Kind = StepKind.Record, Device = "Speakers", Playing = true, After = ClipAfter.Save, SoundAs = SoundFormat.Flac, To = "D:\\Clips", Fixes = [SoundFix.Hum, SoundFix.Normalize] }] });
        var s = Config.Parse(c.ToJson()).Macros.Single(m => m.Id == "a").Steps[0];
        Assert.Equal("Start / stop recording sound", MacroText.Describe(s));
        Assert.Equal("computer sound: Speakers, saves as FLAC to D:\\Clips, normalize, remove hum", MacroText.Details(s));
        Assert.Equal("Start / pause recording sound", MacroText.Describe(Step(pauses: true)));
        Assert.Equal("Start recording sound", MacroText.Describe(Step(turn: Turn.On)));
        Assert.Equal("Stop recording sound", MacroText.Describe(Step(turn: Turn.Off)));
        Assert.Equal("Pause recording sound", MacroText.Describe(Step(turn: Turn.On, pauses: true)));
        Assert.Equal("every recording", MacroText.Details(Step(turn: Turn.Off)));
        Assert.Equal("every recording", MacroText.Details(Step(turn: Turn.On, pauses: true)));
        Assert.Equal("", MacroText.Details(Step(turn: Turn.On)));
    }

    [Fact]
    public void The_audio_input_is_recorded_unless_something_else_is_chosen()
    {
        var c = Config.Fresh();
        Assert.Equal(new AudioSource(""), c.ClipSource);
        c.SoundInput = "Headset";
        Assert.Equal(new AudioSource("Headset"), c.ClipSource);
        (c.ClipDevice, c.ClipPlaying) = ("Speakers", true);
        Assert.Equal(new AudioSource("Speakers", true), Config.Parse(c.ToJson()).ClipSource);
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public async Task Record_sound_has_one_step_with_all_its_settings()
    {
        File.Delete(Paths.Config);
        var audio = new FakeAudio();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: audio);
        var d = new StepDialog(model, Choice("Record sound").Make(), "Record sound", []);
        d.Show();
        void Go(string text) { Click(d, text); Dispatcher.UIThread.RunJobs(); }
        IEnumerable<CheckBox> Fixes() => d.GetVisualDescendants().OfType<CheckBox>().Where(c => c.Content as string != "Save variable");
        bool Has(string text) => d.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string == text);
        ComboBox Device() => d.GetVisualDescendants().OfType<ComboBox>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Record from");
        string[] Ways() => [.. d.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string ?? "").Where(t => t is "Start" or "Pause" or "Stop" || t.StartsWith("Start /"))];
        Assert.Equal(["Start", "Pause", "Stop"], Ways());
        Assert.True(d.Step is { Turn: Turn.On, Pauses: null, After: null });
        Assert.False(Has("Save file") || Has("Open ClipMacro"));
        Device().SelectedIndex = 2;
        Shot(d, "202-record-start");
        Go("Pause");
        Assert.False(Has("Save file") || Has("Open ClipMacro"));
        Assert.True(d.Step is { Turn: Turn.On, Pauses: true });
        Shot(d, "203-record-pause");
        Go("Stop");
        Assert.True(d.Step is { Turn: Turn.Off, Pauses: null, After: ClipAfter.Open });
        Shot(d, "200-record-open");
        Assert.Equal(6, Fixes().Count());
        Assert.Equal("Open as minimized", Fixes().First().Content);
        Fixes().First().IsChecked = true;
        Assert.True(d.Step.OpensMinimized);
        Assert.Null(d.Step.OpenIn);
        Go("Tab");
        Assert.Equal((OpenIn.Tab, true), (d.Step.OpenIn, d.Step.OpensMinimized));
        Assert.Contains("opens ClipMacro in a tab minimized", MacroText.Details(d.Step));
        Shot(d, "204-record-tab");
        // What is chosen stays when the other way is looked at.
        Fixes().Last().IsChecked = true;
        Go("Save file");
        Assert.Equal([SoundFix.Clicks], d.Step.Fixes);
        Fixes().Last().IsChecked = false;
        Assert.Equal(["Normalize", "Remove hum", "Remove breaths", "Remove silence", "Remove clicks and crackles"], Fixes().Select(c => c.Content));
        foreach (var c in Fixes().Take(2)) c.IsChecked = true;
        Fixes().First().IsChecked = false;
        Go("MP3");
        Shot(d, "201-record-save");
        Go("Save file and open ClipMacro");
        Shot(d, "205-record-both");
        Assert.Equal(ClipAfter.SaveAndOpen, d.Step.After);
        Go("Save file");
        Assert.True(d.Step is { Turn: Turn.Off, Pauses: null, Device: "", Playing: true, After: ClipAfter.Save, SoundAs: SoundFormat.Mp3, Fixes: [SoundFix.Hum] });
        d.Close();

        // A step from an older version keeps its way until another one is chosen.
        foreach (var (name, pauses) in new[] { ("Start / Stop", (bool?)null), ("Start / Pause", true) })
        {
            d = new StepDialog(model, new() { Kind = StepKind.Record, Pauses = pauses }, "Record sound", []);
            d.Show();
            Assert.Equal([name, "Start", "Pause", "Stop"], Ways());
            Assert.Equal((null, pauses), (d.Step.Turn, d.Step.Pauses));
            Go("Pause");
            Assert.Equal(["Start", "Pause", "Stop"], Ways());
            d.Close();
        }
    }

    [AvaloniaFact]
    public async Task Every_recording_of_a_step_opens_in_a_window_of_its_own()
    {
        File.Delete(Paths.Config);
        var audio = new FakeAudio();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: audio);
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        OpenPart(w, "ClipMacro");
        var made = new List<PartWindow>();
        w.ClipWindowOpened += made.Add;
        async Task Until(Func<bool> ready, string what) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return ready(); }, what);
        string[] devices = ["Headset", "Desk microphone"];
        Macro Of(string device) => new() { Steps = [new() { Kind = StepKind.Record, Device = device, After = ClipAfter.Open }] };
        for (int i = 0; i < 2; i++)
        {
            model.Test(Of(devices[i]));
            await Until(() => model.Clips!.Takes.Count == i + 1 && model.Running.Count == 0, "the start");
        }
        await Task.Delay(100);
        for (int i = 0; i < 2; i++)
        {
            // The second one waits on the taskbar.
            var end = Of(devices[i]);
            end.Steps[0].OpensMinimized = i == 1;
            model.Test(end);
            await Until(() => made.Count == i + 1 && made[i].Part is ClipPart { Busy: false, Sound: not null }, "the window");
            // The other one goes on, and what was open stays open.
            Assert.Equal(1 - i, model.Clips!.Takes.Count);
        }
        Assert.All(made, m => Assert.False(((ClipPart)m.Part).Saved));
        Assert.True(made.All(m => m.IsVisible));
        Assert.Equal([(WindowState.Normal, true), (WindowState.Minimized, false)], made.Select(m => (m.WindowState, m.ShowActivated)));
        // The next one follows a window that has a place on the screen.
        var next = w.NewClipWindow();
        Assert.Equal(made[0].Position + new Avalonia.PixelPoint(40, 40), next.Position);
        next.Close();
        made.Remove(next);
        made[1].BringForward();
        Assert.Equal(WindowState.Normal, made[1].WindowState);
        Assert.Null(w.ClipMacro.Sound);
        foreach (var m in made)
        {
            m.Close();
            Click(m, "Don't save");
        }
        w.Close();
    }

    [AvaloniaFact]
    public async Task Screenshots_of_a_macro_open_as_tabs_in_one_ImageMacro_window()
    {
        File.Delete(Paths.Config);
        using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        string folder = Directory.CreateTempSubdirectory().FullName;
        async Task Until(Func<bool> ready, string what) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return ready(); }, what);
        async Task Shoot(ShotAfter after, bool minimized, Func<bool> ready)
        {
            model.Test(new() { Steps = [new() { Kind = StepKind.Screenshot, Area = SearchArea.Screen, To = folder, Shot = after, OpensMinimized = minimized }] });
            await Until(ready, $"{after}");
        }
        // Without saving, on the taskbar.
        await Shoot(ShotAfter.Open, true, () => w.ImageWindows.Count == 1 && ((ImagePart)w.ImageWindows[0].Part).Tabs == 1);
        var its = w.ImageWindows[0];
        var part = (ImagePart)its.Part;
        Assert.Equal((WindowState.Minimized, false, false), (its.WindowState, its.ShowActivated, part.AllSaved));
        Assert.Empty(Directory.GetFiles(folder));
        // The next one is saved, and comes to the same window. It comes to the front only when that is asked for.
        await Shoot(ShotAfter.SaveAndOpen, true, () => part.Tabs == 2);
        Assert.True(part.HasFile(Assert.Single(Directory.GetFiles(folder))));
        Assert.Equal(WindowState.Minimized, its.WindowState);
        await Shoot(ShotAfter.Open, false, () => part.Tabs == 3);
        Assert.Equal((WindowState.Normal, 1), (its.WindowState, w.ImageWindows.Count));
        // A window of its own.
        model.Test(new() { Steps = [new() { Kind = StepKind.Screenshot, Area = SearchArea.Screen, Shot = ShotAfter.Open, OpenIn = OpenIn.Window }] });
        await Until(() => w.ImageWindows.Count == 2 && ((ImagePart)w.ImageWindows[1].Part).Tabs == 1, "the other window");
        // Only saved, as before.
        await Shoot(ShotAfter.Save, false, () => Directory.GetFiles(folder).Length == 2);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(3, part.Tabs);

        // A program made of a macro has no ImageMacro.
        var macro = new Macro { Id = "x", Steps = [new() { Kind = StepKind.Screenshot, Shot = ShotAfter.Open }, new() { Kind = StepKind.Screenshot }] };
        Assert.Same(macro.Steps[0], Assert.Single(MacroExe.Unfit(new Config { Macros = [macro] }, macro)));
        Assert.Throws<InvalidOperationException>(() => new Screenshots(folder, PictureFile.Encode).Take(new FakeDesktop(), macro.Steps[0]));
        w.Close();
    }

    [AvaloniaFact]
    public async Task Recordings_of_steps_open_as_tabs_in_one_window()
    {
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: new FakeAudio());
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        var made = new List<PartWindow>();
        w.ClipWindowOpened += made.Add;
        async Task Until(Func<bool> ready, string what) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return ready(); }, what);
        // One step stops them all, so that they come at the same time.
        for (int i = 0; i < 3; i++)
        {
            model.Test(new() { Steps = [new() { Kind = StepKind.Record, Turn = Turn.On, Device = $"Microphone {i}" }] });
            await Until(() => model.Clips!.Takes.Count == i + 1 && model.Running.Count == 0, "the start");
        }
        await Task.Delay(100);
        model.Test(new() { Steps = [new() { Kind = StepKind.Record, Turn = Turn.Off, After = ClipAfter.Open, OpenIn = OpenIn.Tab, Fixes = [SoundFix.Normalize] }] });
        await Until(() => made.Count > 0 && made[0].Part is ClipPart { Free: true, TabCount: 3, Sound: not null }, "three tabs");
        Assert.Single(made);
        Assert.Empty(model.Clips!.Takes);
        Assert.Null(w.ClipMacro.Sound);

        // Saved and opened: the file stays, and the tab has nothing to save.
        string folder = Directory.CreateTempSubdirectory().FullName;
        var both = new MacroStep { Kind = StepKind.Record, Turn = Turn.Off, After = ClipAfter.SaveAndOpen, OpenIn = OpenIn.Tab, To = folder, SoundAs = SoundFormat.Wav };
        Assert.Contains("opens ClipMacro in a tab, saves as WAV", MacroText.Details(both));
        model.Test(new() { Steps = [new() { Kind = StepKind.Record, Turn = Turn.On, Device = "Microphone" }] });
        await Until(() => model.Clips.Takes.Count == 1 && model.Running.Count == 0, "the start");
        await Task.Delay(100);
        model.Test(new() { Steps = [both] });
        var part = (ClipPart)made[0].Part;
        await Until(() => part is { Free: true, TabCount: 4 }, "the saved one");
        Assert.EndsWith(".wav", Assert.Single(Directory.GetFiles(folder)));
        Assert.True(part.ShowFile(Directory.GetFiles(folder)[0]));
        Assert.Single(made);
        w.Close();
    }

    [AvaloniaFact]
    public async Task A_recording_opens_cleaned_and_Undo_brings_it_back()
    {
        File.Delete(Paths.Config);
        var audio = new FakeAudio();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: audio);
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        PartWindow? made = null;
        string place = Directory.CreateTempSubdirectory().FullName;
        if (Directory.Exists(model.ClipFolder)) foreach (string old in Directory.GetFiles(model.ClipFolder)) File.Delete(old);
        w.ClipWindowOpened += x => made = x;
        async Task Until(Func<bool> ready, string what) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return ready(); }, what);
        var step = new MacroStep { Kind = StepKind.Record, After = ClipAfter.Open, Fixes = [SoundFix.Normalize, SoundFix.Silence] };
        Assert.Equal("opens ClipMacro, normalize, remove silence", MacroText.Details(step));
        // Ready before the recording starts. Otherwise a busy computer reads faster than this is added, and gets silence in the middle of the sound.
        audio.Play([.. ClipMacroTests.Sine(440, 1).Select(v => v * 0.2f), .. new float[2 * 48000], .. ClipMacroTests.Sine(440, 1).Select(v => v * 0.2f)]);
        await model.Clips!.Do(step);
        await Until(() => audio.Left == 0, "the sound");
        await model.Clips.Do(step);
        await Until(() => made?.Part is ClipPart { Busy: false, Sound: not null }, "the window");
        var page = (ClipPart)made!.Part;
        // Nothing is left in the folder until the person saves it.
        await Until(() => !Directory.Exists(model.ClipFolder) || Directory.GetFiles(model.ClipFolder).Length == 0, "the empty folder");
        Assert.Equal((null, false), (page.OpenFile, page.Saved));
        // Two seconds of sound and at most three short silences of 0.2 seconds, which end at whole blocks.
        Assert.InRange(page.Sound!.Seconds, 2, 2.8);
        Assert.InRange(SoundEdit.Peak(page.Sound, 0, page.Sound.Length), 0.85f, 1);
        Press(made.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Undo"));
        Dispatcher.UIThread.RunJobs();
        // The whole recording, with the silence that the fake device gives until it is stopped.
        Assert.True(page.Sound.Seconds >= 4, $"{page.Sound.Seconds} s");
        Assert.InRange(SoundEdit.Peak(page.Sound, 0, page.Sound.Length), 0.09f, 0.11f);
        Assert.False(page.Saved);
        // Closing asks first, and saving asks for a place.
        made.Close();
        Assert.True(made.IsVisible);
        string wanted = Path.Combine(place, "Mine.wav");
        page.AskPlace = _ => Task.FromResult<string?>(wanted);
        Click(made, "Save");
        await Until(() => !made.IsVisible, "the save");
        Assert.True(File.Exists(wanted));
        w.Close();
    }

    [AvaloniaFact]
    public async Task Recording_is_given_to_a_button_and_set_up()
    {
        File.Delete(Paths.Config);
        var audio = new FakeAudio();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: audio);
        var w = new MainWindow(model) { Width = 1280, Height = 860 };
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => Showing(w), "the keyboard");
        foreach (var (text, turn, pauses) in new (string, Turn?, bool?)[] { ("Start / stop recording", null, null), ("Start / pause recording", null, true), ("Start recording", Turn.On, null), ("Pause recording", Turn.On, true), ("Stop recording", Turn.Off, null) })
        {
            Choose(w.Keyboard.Buttons, "ClipMacro", text + "…");
            var d = w.OwnedWindows.OfType<StepDialog>().Single();
            bool Has(string t) => d.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string == t);
            // The way was chosen in the menu, so only the device and what happens at the end are asked.
            Assert.False(Has("Start") || Has("Pause") || Has("Stop"));
            Assert.Equal(turn != Turn.On && pauses != true, Has("Open ClipMacro") && Has("Save file"));
            Shot(d, $"205-quick-{text.Replace(" / ", "-").Replace(' ', '-').ToLowerInvariant()}");
            Click(d, "OK");
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return !d.IsVisible; }, "the button");
            var given = model.Profile.ButtonsOf(DeviceIds.K95)["G1"].Step!;
            Assert.Equal((StepKind.Record, turn, pauses), (given.Kind, given.Turn, given.Pauses));
            Assert.Equal(text, MacroText.Describe(model.Config, DeviceIds.K95, "G1", ""));
        }
        var menu = w.Keyboard.Buttons.BuildMenu();
        menu.ShowAt(w.Keyboard.Buttons);
        Dispatcher.UIThread.RunJobs();
        var group = menu.Items.OfType<MenuItem>().Single(i => HeaderOf(i) == "ClipMacro");
        Assert.Equal(["Start / stop recording…", "Start / pause recording…", "Start recording…", "Pause recording…", "Stop recording…", "Save the last 30 seconds", "Play the latest clip"], group.Items.OfType<MenuItem>().Select(HeaderOf));
        group.IsSubMenuOpen = true;
        Shot(w, "204-clipmacro-quick-menu");
        menu.Hide();
        Choose(w.Keyboard.Buttons, "ClipMacro", "Play the latest clip");
        Assert.Equal("Play the latest clip", MacroText.Describe(model.Config, DeviceIds.K95, "G1", ""));
        var step = new MacroStep { Kind = StepKind.Record };
        Assert.True(StepCatalog.HasSettings(step));
        var macro = new Macro { Steps = [step] };
        model.Test(macro);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Notice == "Recording default"; }, "recording");
        await Task.Delay(100);
        model.StopMacros();
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Notice?.StartsWith("The clip was saved") == true; }, "the clip");

        OpenPart(w, "Home");
        Click(w, "Settings");
        w.GetVisualDescendants().OfType<TabItem>().Single(t => t.Header as string == "Audio").IsSelected = true;
        Dispatcher.UIThread.RunJobs();
        var from = w.GetVisualDescendants().OfType<ComboBox>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Record from");
        Assert.Equal(0, from.SelectedIndex);
        Shot(w, "98-record-settings");
        from.SelectedIndex = 2;
        Assert.Equal(new AudioSource("", true), model.Config.ClipSource);
        from.SelectedIndex = 1;
        Assert.Equal(new AudioSource(""), model.Config.ClipSource);
        Assert.NotNull(model.Config.ClipDevice);
        from.SelectedIndex = 0;
        Assert.Null(model.Config.ClipDevice);
        ComboBox Box(string name) => w.GetVisualDescendants().OfType<ComboBox>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);
        Box("Channels").SelectedIndex = 1;
        Assert.Equal(3, Box("Quality").SelectedIndex);
        Box("Quality").SelectedIndex = 2;
        var level = w.GetVisualDescendants().OfType<Slider>().First(s => Avalonia.Automation.AutomationProperties.GetName(s) == "Level");
        Assert.False(level.IsEnabled);
        w.GetVisualDescendants().OfType<CheckBox>().First(b => b.Content as string == "Record only while there is sound").IsChecked = true;
        Assert.True(level.IsEnabled);
        level.Value = -35;
        w.GetVisualDescendants().OfType<Slider>().First(s => Avalonia.Automation.AutomationProperties.GetName(s) == "Volume boost").Value = 25;
        Shot(w, "100-record-boost");
        Box("ClipMacro plays on").SelectedIndex = 1;
        Assert.True(Config.Parse(model.Config.ToJson()) is { ClipStereo: true, ClipRate: 44100, ClipActivated: true, ClipLevel: -35, ClipBoost: 25, ClipOutput: "" });
        Assert.Equal((48000, 0, Boost.Most), Config.Parse("""{"ClipRate":7,"ClipLevel":50,"ClipBoost":90}""") is var odd ? (odd.ClipRate, odd.ClipLevel, odd.ClipBoost) : default);
        // The next recording uses them.
        model.Test(macro);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return audio.Format == (44100, 2) && model.Clips!.Takes is [{ Waiting: true }]; }, "waiting for a sound");
        model.StopMacros();
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Notice?.Contains("-35 dB") == true; }, "the reason");
        Box("ClipMacro plays on").SelectedIndex = 0;
        Assert.Null(model.Config.ClipOutput);
        var format = w.GetVisualDescendants().OfType<ComboBox>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "File format");
        format.SelectedIndex = 1;
        Assert.True(Config.Parse(model.Config.ToJson()).ClipMp3);
        Assert.DoesNotContain(w.GetVisualDescendants().OfType<NumericUpDown>(), n => Avalonia.Automation.AutomationProperties.GetName(n) == "Seconds");
        w.GetVisualDescendants().OfType<ComboBox>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Length").SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        var seconds = w.GetVisualDescendants().OfType<NumericUpDown>().First(n => Avalonia.Automation.AutomationProperties.GetName(n) == "Seconds");
        Assert.Equal(10, seconds.Value);
        Shot(w, "99-record-length");
        seconds.Value = 15;
        Assert.True(Config.Parse(model.Config.ToJson()) is { ClipTimed: true, ClipSeconds: 15 });
        w.Close();
    }
}
