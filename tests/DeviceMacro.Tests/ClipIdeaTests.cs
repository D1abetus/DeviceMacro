using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>What ClipMacro got from the list of ideas: frequencies, voices, tracks, the last 30 seconds and text from speech.</summary>
public class ClipIdeaTests
{
    static float[] Sine(double hz, double seconds, double loud = 0.5) => [.. Enumerable.Range(0, (int)(seconds * 48000)).Select(i => (float)(loud * Math.Sin(2 * Math.PI * hz * i / 48000)))];
    static SoundData Of(params float[][] channels) => new(channels, 48000);
    static double Loud(float[] x, double from, double to) => Math.Sqrt(x[(int)(from * 48000)..(int)(to * 48000)].Average(v => (double)v * v));
    /// <summary>How many times the wave goes up through zero in a second.</summary>
    static double Hertz(float[] x, double from, double to) => Enumerable.Range((int)(from * 48000), (int)((to - from) * 48000)).Count(i => x[i] < 0 && x[i + 1] >= 0) / (to - from);

    [Fact]
    public void The_average_is_below_the_peaks()
    {
        var peaks = new SoundPeaks(Of([.. Sine(440, 1, 0.8), .. new float[48000]]));
        foreach (var (from, to) in new[] { (1000, 1400), (0, 48000) })
        {
            var (low, high, average) = peaks.Look(0, from, to);
            Assert.InRange(high, 0.79, 0.81);
            Assert.InRange(low, -0.81, -0.79);
            Assert.InRange(average, 0.53, 0.6);
        }
        Assert.Equal((0, 0, 0), peaks.Look(0, 60000, 90000));
    }

    [Theory]
    [InlineData(48000), InlineData(2000)]
    public void A_hum_and_a_whistle_are_seen_at_their_own_heights(int shown)
    {
        var s = Of([.. Sine(50, 1, 0.1).Zip(Sine(3000, 1, 0.1), (a, b) => a + b)]);
        const int width = 20, height = 200;
        var picture = Spectrogram.Make(s, 0, shown == 48000 ? 0 : 20000, shown, width, height);
        float At(double hz) => picture[(int)((1 - Spectrogram.PlaceOf(hz, 48000)) * height) * width + width / 2];
        Assert.True(At(50) > 0.7 && At(3000) > 0.7, $"{At(50)} {At(3000)}");
        Assert.True(At(500) < 0.35 && At(10000) < 0.35, $"{At(500)} {At(10000)}");
        Assert.Equal(1000, Spectrogram.FrequencyAt(Spectrogram.PlaceOf(1000, 48000), 48000), 3);
        // Before the start there is nothing.
        Assert.All(Spectrogram.Make(s, 0, -96000, 48000, 4, 10), b => Assert.Equal(0, b));
    }

    [Fact]
    public void The_voice_changer_changes_only_the_part()
    {
        var s = Of([.. Sine(300, 3)]);
        var (from, to) = (48000, 96000);
        var high = ClipPart.Higher(s, from, to, 12);
        Assert.Equal(s.Length, high.Length);
        Assert.InRange(Hertz(high.Channels[0], 1.2, 1.8), 590, 610);
        Assert.InRange(Hertz(ClipPart.Higher(s, from, to, -12).Channels[0], 1.2, 1.8), 145, 155);
        var robot = VoiceEffects.Robot(s, from, to, 100);
        // Every beat of the tone is the same, whatever the voice does.
        var beats = robot.Channels[0];
        Assert.All(Enumerable.Range(60000, 2000), i => Assert.Equal(beats[i], beats[i + 480], 0.02f));
        var radio = VoiceEffects.Radio(Of([.. Sine(80, 3).Zip(Sine(1000, 3, 0.1), (a, b) => a + b)]), from, to, 0.6);
        Assert.InRange(Hertz(radio.Channels[0], 1.2, 1.8), 980, 1020);
        Assert.InRange(Hertz(radio.Channels[0], 0.2, 0.8), 70, 200);
        foreach (var made in new[] { high, robot, radio })
        {
            Assert.Equal(s.Length, made.Length);
            Assert.InRange(Loud(made.Channels[0], 1.1, 1.9), 0.15, 0.5);
        }
        foreach (var made in new[] { high, robot })
        {
            Assert.Equal(s.Channels[0][..from], made.Channels[0][..from]);
            Assert.Equal(s.Channels[0][to..], made.Channels[0][to..]);
        }
        var back = VoiceEffects.Backwards(s, from, to);
        Assert.Equal(s.Channels[0][from], back.Channels[0][to - 1]);
        Assert.Equal(s.Channels[0], VoiceEffects.Backwards(back, from, to).Channels[0]);
    }

    [Fact]
    public void An_echo_comes_back_quieter_and_goes_on_after_the_end()
    {
        var s = Of([.. Sine(500, 0.1), .. new float[48000]]);
        var made = VoiceEffects.Echo(s, 0, 4800, 0.3, 0.5);
        Assert.Equal(s.Length, made.Length);
        Assert.Equal(Loud(s.Channels[0], 0, 0.1) / 2, Loud(made.Channels[0], 0.3, 0.4), 3);
        Assert.Equal(Loud(s.Channels[0], 0, 0.1) / 4, Loud(made.Channels[0], 0.6, 0.7), 3);
        Assert.InRange(VoiceEffects.Echo(Of(Sine(500, 0.5)), 0, 24000, 0.3, 0.5).Seconds, 1.5, 3);
    }

    [Fact]
    public void Music_gets_quieter_under_speech()
    {
        SoundTrack speech = new(new("Speech"), Of([.. new float[3 * 48000], .. Sine(300, 2), .. new float[4 * 48000]]), []), music = new(new("Music", Quieter: true), Of(Sine(1000, 10, 0.2), Sine(1000, 10, 0.2)), []);
        double full = 0.2 / Math.Sqrt(2);
        // Only the music, with the other one as silent as it can be after it has told where it speaks.
        float[] Music(double duck)
        {
            var mix = TrackMixer.Mix([speech, music], duck);
            Assert.Equal((2, 480000), (mix.Channels.Length, mix.Length));
            return [.. mix.Channels[1].Select((v, i) => i < speech.Sound.Length ? v - speech.Sound.Channels[0][i] : v)];
        }
        var x = Music(12);
        Assert.Equal(full, Loud(x, 1, 2.5), 3);
        // It is down already when the speech starts, and comes back a while after it.
        Assert.Equal(full / 3.98, Loud(x, 3, 5.4), 3);
        Assert.Equal(full, Loud(x, 6.5, 10), 3);
        // A part of it is the same as in the whole.
        Assert.Equal(TrackMixer.Mix([speech, music], 12).Channels[0][100000..200000], TrackMixer.Mix([speech, music], 12, 100000, 200000).Channels[0]);
        Assert.Equal(0, Loud(TrackMixer.Mix([speech with { Mix = new(Muted: true) }, music with { Mix = new(Muted: true) }], 12).Channels[0], 0, 9));
        Assert.Equal(full / 2, Loud(TrackMixer.Mix([music with { Mix = new(Decibels: -6.02) }], 12).Channels[0], 0, 9), 3);
        // Too loud together is held back.
        Assert.True(SoundEdit.Peak(TrackMixer.Mix([new(new(), Of(Sine(300, 1, 0.9)), []), new(new(), Of(Sine(300, 1, 0.9)), [])], 12), 0, 48000) <= 1);
    }

    [Fact]
    public void A_file_of_ClipMacro_keeps_the_tracks()
    {
        string file = Path.Combine(Directory.CreateTempSubdirectory().FullName, "Two.clipmacro");
        // Over the top too, because nothing is rounded.
        var project = new ClipProject([new(new("Speech", -3, true), Of(Sine(300, 1, 1.5)), [new(10, 20, "Hi, \"ä\"")]), new(new("Music", 2, false, true), Of(Sine(500, 2), Sine(600, 2)), [])], 1, 15, new("Title", Comment: "More") { Cover = new("image/png", [1, 2, 3]) });
        project.Save(file);
        project.Save(file, false);
        var back = ClipProject.Load(file);
        Assert.Equal((1, 15.0, "Title", "More"), (back.Active, back.Duck, back.Tags.Title, back.Tags.Comment));
        Assert.Equal([1, 2, 3], back.Tags.Cover!.Data);
        foreach (var (a, b) in project.Tracks.Zip(back.Tracks))
        {
            Assert.Equal(a.Mix, b.Mix);
            Assert.Equal(a.Labels, b.Labels);
            Assert.Equal(a.Sound.Channels, b.Sound.Channels);
        }
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(file)!));
        File.WriteAllBytes(file, File.ReadAllBytes(file)[..5000]);
        Assert.Throws<InvalidDataException>(() => ClipProject.Load(file));
    }

    [Fact]
    public async Task The_last_30_seconds_are_kept_and_older_ones_forgotten()
    {
        var audio = new FakeAudio();
        string folder = Directory.CreateTempSubdirectory().FullName;
        using var clips = new ClipRecorder(audio, () => new(new(""), folder));
        Assert.Throws<InvalidOperationException>(() => clips.SaveLast());
        // Each second has a level of its own.
        audio.Play(Enumerable.Range(1, 40).SelectMany(n => Enumerable.Repeat(n / 100f, 8000)));
        clips.Remember(() => new(new("Speakers", true), folder) { Rate = 8000 });
        var memory = clips.Memory!;
        SoundData sound = null!;
        await Wait.Until(() => audio.Left == 0 && (sound = memory.Take()!) != null && sound.Channels[0].Contains(0.4f), "the sound");
        Assert.Equal(30, sound.Seconds);
        Assert.DoesNotContain(0.05f, sound.Channels[0]);
        // In the right order, also after the ring has gone around.
        Assert.Equal(sound.Channels[0].Where(v => v > 0).Order(), sound.Channels[0].Where(v => v > 0));
        Assert.Equal(new("Speakers", true), audio.Opened.Single());
        string file = clips.SaveLast();
        Assert.Equal(file, clips.Latest());
        Assert.Equal(30, SoundFiles.Load(file).Seconds);
        clips.Remember(null);
        Assert.Null(clips.Memory);
        await Wait.Until(() => memory.Take() == null, "the memory to be empty");
        Assert.Throws<InvalidOperationException>(() => clips.SaveLast());
    }

    [Fact]
    public async Task A_recording_can_be_opened_after_a_crash()
    {
        var audio = new FakeAudio();
        string folder = Directory.CreateTempSubdirectory().FullName;
        using var clips = new ClipRecorder(audio, () => new(new(""), folder));
        audio.Play(Sine(440, 10));
        await clips.Do(Turn.On);
        await Wait.Until(() => audio.Left == 0, "the sound");
        // As the disk has it now, while the recording goes on.
        string now = Path.Combine(folder, "copy.wav");
        using (var from = new FileStream(Directory.GetFiles(folder, "Clip *.wav").Single(), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var to = File.Create(now)) from.CopyTo(to);
        Assert.True(SoundFiles.Load(now).Seconds >= 8);
        await clips.Do(Turn.Off);
    }

    [Fact]
    public void Speech_is_written_with_its_times()
    {
        var speech = new FakeSpeech { Says = "Hei kaikki." };
        // After three seconds of silence, and again after that.
        float[] said = FakeSpeech.Speech(), audio = [.. new float[48000], .. said, .. said];
        var told = new List<string>();
        var parts = Transcript.Make(audio, speech, VoiceLanguage.Finnish, (text, _) => told.Add(text), default);
        Assert.True(parts.Count >= 2);
        Assert.InRange(parts[0].From, 3.3, 4.5);
        Assert.All(parts, p => Assert.True(p.To > p.From && p.To <= audio.Length / 16000.0));
        Assert.Equal(parts.OrderBy(p => p.From), parts);
        Assert.Contains(Transcript.Writing, told);
        Assert.Equal(1, speech.Disposed);
        SpokenPart[] some = [new(3.25, 5, "Hei."), new(3725.5, 3727, "Moi.")];
        Assert.Equal($"0:03  Hei.{Environment.NewLine}1:02:05  Moi.", Transcript.Lines(some));
        Assert.Equal("1\n00:00:03,250 --> 00:00:05,000\nHei.\n\n2\n01:02:05,500 --> 01:02:07,000\nMoi.\n\n", Transcript.Subtitles(some));
        speech.Says = "...";
        Assert.Empty(Transcript.Make(audio, speech, VoiceLanguage.English, (_, _) => { }, default));
    }
}
