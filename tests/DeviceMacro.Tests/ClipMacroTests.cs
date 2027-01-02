using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class ClipMacroTests(Xunit.Abstractions.ITestOutputHelper log)
{
    const int Rate = 48000;
    static readonly string Folder = Directory.CreateTempSubdirectory().FullName;
    static string Asset(string name) => Path.Combine(AppContext.BaseDirectory, "Assets", name);

    internal static float[] Sine(double hz, double seconds, double loud = 0.5) => [.. Enumerable.Range(0, (int)(seconds * Rate)).Select(i => (float)(loud * Math.Sin(2 * Math.PI * hz * i / Rate)))];
    static double Loud(IEnumerable<float> x) => Math.Sqrt(x.Average(v => (double)v * v));
    static SoundData Count(int n) => new([[.. Enumerable.Range(0, n).Select(i => i / 100f)]], Rate);

    [Fact]
    public void Parts_are_cut_kept_silenced_and_pasted_without_changing_the_old_sound()
    {
        var s = Count(10);
        Assert.Equal([0, .01f, .02f, .07f, .08f, .09f], SoundEdit.Delete(s, 3, 7).Channels[0]);
        Assert.Equal([.03f, .04f], SoundEdit.Keep(s, 3, 5).Channels[0]);
        Assert.Equal([0, .01f, 0, 0, .04f], SoundEdit.Silence(Count(5), 2, 4).Channels[0]);
        Assert.Equal([0, .5f, .04f], SoundEdit.Replace(Count(5), 1, 4, new([[.5f]], Rate)).Channels[0]);
        // One channel and two make two.
        var both = SoundEdit.Replace(new([[.1f, .2f], [.3f, .4f]], Rate), 1, 1, new([[.9f]], Rate));
        Assert.Equal([.1f, .9f, .2f], both.Channels[0]);
        Assert.Equal([.3f, .9f, .4f], both.Channels[1]);
        Assert.Equal(2, SoundEdit.Replace(new([[.9f]], Rate), 1, 1, both).Channels.Length);
        Assert.Equal(Count(10).Channels[0], s.Channels[0]);
    }

    [Fact]
    public void Volume_normalize_and_fades_change_only_the_part()
    {
        var s = new SoundData([Sine(440, 1, 0.1)], Rate);
        var louder = SoundEdit.Volume(s, 0, Rate / 2, 20 * Math.Log10(2));
        Assert.Equal(0.2, SoundEdit.Peak(louder, 0, Rate / 2), 3);
        Assert.Equal(0.1, SoundEdit.Peak(louder, Rate / 2, Rate), 3);
        Assert.Equal(0.891, SoundEdit.Peak(SoundEdit.Normalize(s, 0, s.Length), 0, s.Length), 3);
        Assert.Throws<InvalidOperationException>(() => SoundEdit.Normalize(new([new float[100]], Rate), 0, 100));
        var ones = new SoundData([[1, 1, 1, 1, 1, 1]], Rate);
        Assert.Equal([1, 0, .5f, 1, 1, 1], SoundEdit.Fade(ones, 1, 4, true).Channels[0]);
        Assert.Equal([1, 1, 1, 1, .5f, 0], SoundEdit.Fade(ones, 3, 6, false).Channels[0]);
        Assert.Equal(1, SoundEdit.Fade(ones, 2, 3, true).Length / 6);
    }

    [Theory]
    [InlineData(50.03, 48000)]
    [InlineData(59.96, 16000)]
    public void Hum_goes_and_everything_else_stays(double hz, int rate)
    {
        float[] speech;
        using (var file = Core.Assets.Open("prompt_fi.wav")) speech = SoundFiles.ToRate(new([Wav.Read(file, 16000)], 16000), rate).Channels[0];
        var chance = new Random(3);
        float[] clean = [.. new float[rate], .. speech, .. new float[rate], .. speech, .. new float[rate]];
        for (int i = 0; i < clean.Length; i++) clean[i] += (float)(chance.NextDouble() - 0.5) * 0.002f;
        // The mains drifts a little all the time.
        float[] hum = [.. Enumerable.Range(0, clean.Length).Select(i =>
        {
            double phase = 2 * Math.PI * hz * i / rate + 0.1 * Math.Sin(2 * Math.PI * i / rate / 5);
            return (float)(0.02 * Math.Sin(phase) + 0.015 * Math.Sin(2 * phase + 1) + 0.01 * Math.Sin(3 * phase + 2) + 0.004 * Math.Sin(7 * phase) + 0.003 * Math.Sin(20 * phase));
        })];
        float[] x = [.. clean.Zip(hum, (a, b) => a + b)];
        static double Power(IEnumerable<float> v) => 10 * Math.Log10(v.Average(a => (double)a * a) + 1e-20);
        var tones = Dehum.Find(x, rate);
        log.WriteLine(string.Join(" ", tones.Select(t => t.ToString("0.00"))));
        Assert.Equal(5, tones.Count);
        var y = Dehum.Apply(new([x], rate), 0, x.Length).Channels[0];
        double before = Power(hum), after = Power(y.Zip(clean, (a, b) => a - b)), quiet = Power(y.Take(rate / 2)), noise = Power(clean.Take(rate / 2));
        log.WriteLine($"hum {before:0.0} -> {after:0.0} dB, speech {Power(speech):0.0} dB, start {quiet:0.0} dB with noise {noise:0.0} dB");
        Assert.True(after < before - 20);
        Assert.Equal(noise, quiet, 4.0);
        // A short part is cleaned too, and only it changes.
        int from = rate / 2, to = from + rate / 4;
        var part = Dehum.Apply(new([x], rate), from, to).Channels[0];
        Assert.True(Power(part[from..to]) < noise + 2);
        Assert.Equal(x[..from], part[..from]);
        Assert.Equal(x[to..], part[to..]);
        // Without hum there is nothing to do, also with music that is near it.
        foreach (float[] none in new[] { clean, [.. clean.Select((v, i) => v + (float)(0.05 * Math.Sin(2 * Math.PI * 440 * i / rate) + 0.05 * Math.Sin(2 * Math.PI * 55 * i / rate)))], new float[2 * rate] })
            Assert.Contains("No hum", Assert.Throws<InvalidOperationException>(() => Dehum.Apply(new([none], rate), 0, none.Length)).Message);
        Assert.Contains("too short", Assert.Throws<InvalidOperationException>(() => Dehum.Apply(new([x[..100]], rate), 0, 100)).Message);
    }

    [Fact]
    public void Crackle_goes_and_the_music_stays()
    {
        var chance = new Random(4);
        float[] music = [.. Enumerable.Range(0, 2 * Rate).Select(i => (float)(0.1 * Math.Sin(2 * Math.PI * 220 * i / Rate) + 0.08 * Math.Sin(2 * Math.PI * 660 * i / Rate) + 0.05 * Math.Sin(2 * Math.PI * 1500 * i / Rate) + (chance.NextDouble() - 0.5) * 0.001))];
        Assert.Equal(0, SoundRepair.Repair(new([music], Rate), 0, music.Length).Count);
        // 200 small clicks a second.
        float[] x = [.. music];
        for (int c = 0; c < 400; c++)
        {
            int at = chance.Next(100, x.Length - 10);
            double loud = 0.02 * Math.Pow(10, chance.NextDouble()) * (chance.Next(2) * 2 - 1);
            for (int k = 0; k < 6; k++) x[at + k] += (float)(loud * Math.Pow(-0.5, k));
        }
        var (y, count) = SoundRepair.Repair(new([x], Rate), 0, x.Length);
        double Wrong(float[] v) => 10 * Math.Log10(v.Zip(music, (a, b) => Math.Pow(a - b, 2)).Average());
        log.WriteLine($"{count} clicks, {Wrong(x):0.0} -> {Wrong(y.Channels[0]):0.0} dB");
        Assert.InRange(count, 300, 600);
        Assert.True(Wrong(y.Channels[0]) < Wrong(x) - 18);
    }

    [Theory]
    [InlineData(16000, 0.4)]
    [InlineData(32000, 0.8)]
    public void The_echo_of_a_room_goes_and_the_voice_stays(int rate, double seconds)
    {
        float[] speech;
        using (var file = Core.Assets.Open("prompt_fi.wav")) speech = SoundFiles.ToRate(new([Wav.Read(file, 16000)], 16000), rate).Channels[0];
        float[] dry = [.. speech, .. speech, .. new float[rate]];
        // A room: the sound itself, and noise after it that fades by 60 dB in the given time.
        var chance = new Random(1);
        int late = rate * 3 / 100;
        var room = new float[(int)(rate * seconds)];
        for (int i = rate / 200; i < room.Length; i++) room[i] = (float)((chance.NextDouble() - 0.5) * Math.Pow(10, -3.0 * i / room.Length));
        float size = 1 / (float)Math.Sqrt(room.Sum(v => v * v));
        for (int i = 0; i < room.Length; i++) room[i] *= size;
        room[0] = 1;
        float[] In(int length) => [.. Enumerable.Range(0, dry.Length).Select(i =>
        {
            int n = Math.Min(length, i + 1);
            float sum = 0;
            for (int k = 0; k < n; k++) sum += room[k] * dry[i - k];
            return sum;
        })];
        float[] wet = In(room.Length), wanted = In(late);
        // How far it is from the sound with no late echo, and how loud the end is after the last word.
        double Wrong(float[] y)
        {
            double mix = y.Zip(wanted, (a, b) => (double)a * b).Sum() / wanted.Sum(v => (double)v * v);
            return 10 * Math.Log10(y.Zip(wanted, (a, b) => Math.Pow(a - mix * b, 2)).Sum() / (mix * mix * wanted.Sum(v => (double)v * v)));
        }
        double Tail(float[] y) => 10 * Math.Log10(y.Skip(2 * speech.Length + rate / 20).Take(rate / 5).Sum(v => (double)v * v) + 1e-12);
        double last = 3;
        foreach (var strength in Enum.GetValues<NoiseStrength>())
        {
            var y = Dereverb.Apply(new([wet], rate), 0, wet.Length, strength).Channels[0];
            log.WriteLine($"{rate} {seconds} {strength}: error {Wrong(wet):0.0} -> {Wrong(y):0.0} dB, tail {Tail(y) - Tail(wet):0.0} dB");
            if (strength != NoiseStrength.Strong) Assert.True(Wrong(y) < Wrong(wet) - 0.5);
            double tail = Tail(wet) - Tail(y);
            Assert.True(tail > last);
            last = tail + 2;
        }
        // Only the part changes.
        int from = rate / 2, to = 3 * rate / 2;
        var part = Dereverb.Apply(new([wet, new float[wet.Length]], rate), from, to, NoiseStrength.Normal);
        Assert.Equal(wet[..from], part.Channels[0][..from]);
        Assert.Equal(wet[to..], part.Channels[0][to..]);
        Assert.NotEqual(wet[from..to], part.Channels[0][from..to]);
        Assert.All(part.Channels[1], v => Assert.Equal(0, v));
        Assert.Contains("too short", Assert.Throws<InvalidOperationException>(() => Dereverb.Apply(new([wet], rate), 0, 100, NoiseStrength.Light)).Message);
        Assert.Contains("silence", Assert.Throws<InvalidOperationException>(() => Dereverb.Apply(new([new float[rate]], rate), 0, rate, NoiseStrength.Light)).Message);
        // A long tone is not an echo.
        Assert.Contains("No echo", Assert.Throws<InvalidOperationException>(() => Dereverb.Apply(new([[.. Enumerable.Range(0, 3 * rate).Select(i => (float)Math.Sin(0.05 * i))]], rate), 0, 3 * rate, NoiseStrength.Light)).Message);
    }

    [Fact]
    public void Clips_are_set_to_the_same_loudness()
    {
        // The standard gives these for a tone at full height.
        foreach (int rate in new[] { 48000, 44100, 16000 })
        {
            float[] tone = [.. Enumerable.Range(0, 3 * rate).Select(i => (float)Math.Sin(2 * Math.PI * 997 * i / rate))], none = new float[tone.Length];
            Assert.Equal(-3.01, Loudness.Of(new([tone, none], rate))!.Value, 0.1);
            Assert.Equal(0, Loudness.Of(new([tone, tone], rate))!.Value, 0.1);
            Assert.Equal(0, Loudness.Of(new([tone], rate))!.Value, 0.1);
        }
        Assert.Null(Loudness.Of(new([new float[Rate]], Rate)));
        float[] speech;
        using (var file = Core.Assets.Open("prompt_fi.wav")) speech = Wav.Read(file, 16000);
        foreach (float times in new[] { 0.02f, 0.3f, 1f, 3f })
        {
            // A long pause does not matter.
            float[] x = [.. speech.Select(v => v * times), .. new float[32000]];
            var y = Loudness.Level(new([x], 16000), 0, x.Length);
            Assert.Equal(Loudness.Good, Loudness.Of(y)!.Value, 1.2);
            Assert.InRange(SoundEdit.Peak(y, 0, x.Length), 0.2f, 0.892f);
        }
        var part = Loudness.Level(new([Sine(440, 2, 0.05)], Rate), Rate, 2 * Rate).Channels[0];
        Assert.Equal(0.05, part[..Rate].Max(), 3);
        Assert.True(part[Rate..].Max() > 0.15);
        Assert.Throws<InvalidOperationException>(() => Loudness.Level(new([new float[100]], Rate), 0, 100));
        Assert.Equal(50, Loudness.Level(new([Sine(440, 1)[..50]], Rate), 0, 50).Length);
    }

    [Theory]
    [InlineData(0.25)]
    [InlineData(0.6)]
    [InlineData(1)]
    [InlineData(1.37)]
    [InlineData(4)]
    public void Stretching_changes_the_length_but_not_the_pitch(double times)
    {
        double Hz(float[] x) => (double)Enumerable.Range(1, x.Length - 1).Count(i => x[i - 1] < 0 && x[i] >= 0) / x.Length * Rate;
        foreach (double hz in new[] { 60, 440, 3000 })
        {
            var s = new SoundData([Sine(hz, 2), [.. Sine(hz, 2).Select(v => v / 2)]], Rate);
            var y = SoundStretch.Stretch(s, times);
            Assert.Equal((int)Math.Round(s.Length * times), y.Length);
            var middle = y.Channels[0][(y.Length / 10)..(y.Length * 9 / 10)];
            Assert.Equal(hz, Hz(middle), hz * 0.03);
            Assert.Equal(Loud(s.Channels[0]), Loud(middle), 0.02);
            for (int i = 0; i < y.Length; i += 97) Assert.Equal(y.Channels[0][i] / 2, y.Channels[1][i], 0.001f);
            // No clicks where the pieces meet, nor at the ends.
            float jump = Enumerable.Range(1, y.Length - 1).Max(i => Math.Abs(y.Channels[0][i] - y.Channels[0][i - 1])), usual = (float)(2 * Math.PI * hz / Rate * 0.5);
            Assert.True(jump < usual * 1.5 + 0.005, $"{hz}: {jump} instead of {usual}");
            Assert.Equal(s.Channels[0][^1], y.Channels[0][^1], 0.0001f);
            if (times == 1) Assert.True(s.Channels[0].Zip(y.Channels[0]).All(v => Math.Abs(v.First - v.Second) < 1e-6));
            // Like a tape, the pitch follows.
            var tape = SoundFiles.Slower(s, times);
            Assert.Equal(times, (double)tape.Length / s.Length, 2);
            if (hz < 3000) Assert.Equal(hz / times, Hz(tape.Channels[0][(tape.Length / 10)..(tape.Length * 9 / 10)]), hz / times * 0.05);
        }
        foreach (int n in new[] { 1, 7, 900 }) Assert.Equal(Math.Max(1, (int)Math.Round(n * times)), SoundStretch.Stretch(new([Sine(440, 1)[..n]], 8000), times).Length);
    }

    [Fact]
    public void Stretched_events_stay_in_their_places()
    {
        // Short sounds at known times land where the new speed puts them.
        var x = new float[4 * Rate];
        for (int k = 1; k < 8; k++) Sine(900, 0.08).CopyTo(x, k * Rate / 2);
        var y = SoundStretch.Stretch(new([x], Rate), 1.5).Channels[0];
        for (int k = 1; k < 8; k++)
        {
            int at = k * Rate * 3 / 4;
            Assert.True(Loud(y[at..(at + Rate / 10)]) > 0.15, $"sound {k}");
            Assert.True(Loud(y[(at + Rate / 4)..(at + Rate / 2)]) < 0.001, $"silence {k}");
        }
    }

    [Fact]
    public void The_envelope_goes_straight_from_point_to_point()
    {
        var ones = new SoundData([[1, 1, 1, 1, 1, 1, 1, 1]], Rate);
        EnvelopePoint[] points = [new(2, 0), new(4, 2), new(6, 1)];
        float[] wanted = [0, 0, 0, 1, 2, 1.5f, 1, 1];
        Assert.Equal(wanted, SoundEdit.Envelope(ones, points).Channels[0]);
        Assert.Equal(wanted, Enumerable.Range(0, 8).Select(i => SoundEdit.GainAt(points, i)));
        Assert.Same(ones, SoundEdit.Envelope(ones, []));
        Assert.Equal(1, SoundEdit.GainAt([], 3));
        // Points at the very ends.
        Assert.Equal([0, .25f, .5f, .75f], SoundEdit.Envelope(new([[1, 1, 1, 1]], Rate), [new(0, 0), new(4, 1)]).Channels[0]);
    }

    [Fact]
    public void A_boost_makes_louder_but_never_breaks_up()
    {
        // Quiet, with one loud moment in the middle.
        float[] x = [.. Sine(300, 1, 0.1), .. Sine(300, 0.2, 0.9), .. Sine(300, 1, 0.1)];
        var s = new SoundData([x, [.. x.Select(v => v / 2)]], Rate);
        var b = SoundEdit.Boost(s, 0, s.Length, 6);
        Assert.InRange(SoundEdit.Peak(b, 0, s.Length), 0.8f, 0.892f);
        Assert.Equal(2, Loud(b.Channels[0][..40000]) / Loud(x[..40000]), 2);
        Assert.Equal(2, Loud(b.Channels[0][^20000..]) / Loud(x[^20000..]), 1);
        // The balance of the channels stays.
        for (int i = 0; i < x.Length; i += 97) Assert.Equal(b.Channels[0][i] / 2, b.Channels[1][i], 0.0001f);
        foreach (int n in new[] { 1, 3, 200, 500 }) Assert.InRange(SoundEdit.Peak(SoundEdit.Boost(new([Sine(300, 1, 1)[..n]], Rate), 0, n, 30), 0, n), 0, 0.892f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Noise_goes_and_the_sound_stays(bool sample)
    {
        var chance = new Random(1);
        float[] noise = [.. Enumerable.Range(0, 3 * Rate).Select(_ => (float)(chance.NextDouble() - 0.5) * 0.04f)];
        var tone = Sine(700, 1);
        float[] x = [.. noise];
        for (int i = 0; i < Rate; i++) x[Rate + i] += tone[i];
        var s = new SoundData([x], Rate);
        double last = double.MaxValue;
        foreach (var strength in Enum.GetValues<NoiseStrength>())
        {
            var y = SoundEdit.ReduceNoise(s, 0, s.Length, sample ? (0, Rate / 2) : null, strength).Channels[0];
            Assert.Equal(x.Length, y.Length);
            double left = Loud(y[4000..40000]);
            Assert.True(left < Loud(x[4000..40000]) * 0.4 && left < last, $"{strength} leaves {left}");
            last = left;
            // The tone is what it was, at the same time.
            double off = Loud(Enumerable.Range(0, 30000).Select(i => y[Rate + 9000 + i] - tone[9000 + i]));
            Assert.True(off < 0.012, $"{strength} changes the tone by {off}");
        }
        // Outside the part nothing changes.
        var part = SoundEdit.ReduceNoise(s, 10000, 20000, (0, Rate / 2), NoiseStrength.Strong).Channels[0];
        Assert.Equal(x[..10000], part[..10000]);
        Assert.Equal(x[20000..], part[20000..]);
    }

    [Fact]
    public void Music_without_a_quiet_moment_is_not_taken_for_noise()
    {
        var s = new SoundData([Sine(440, 2)], Rate);
        Assert.Contains("noise sample", Assert.Throws<InvalidOperationException>(() => SoundEdit.ReduceNoise(s, 0, s.Length, null, NoiseStrength.Normal)).Message);
        var silent = new SoundData([new float[Rate]], Rate);
        Assert.Equal(silent.Channels[0], SoundEdit.ReduceNoise(silent, 0, Rate, null, NoiseStrength.Normal).Channels[0]);
        Assert.Throws<InvalidOperationException>(() => SoundEdit.ReduceNoise(s, 0, 100, null, NoiseStrength.Normal));
    }

    [Fact]
    public void Clicks_are_repaired_and_clean_speech_is_left_alone()
    {
        float[] speech;
        using (var file = Core.Assets.Open("prompt_fi.wav")) speech = Wav.Read(file, 16000);
        var clean = new SoundData([speech], 16000);
        var (same, found) = SoundRepair.Repair(clean, 0, speech.Length);
        Assert.True(found <= 2, $"{found} clicks in clean speech");

        foreach (var (name, x, rate) in new[] { ("speech", speech, 16000), ("tone", Sine(440, 3, 0.4), Rate) })
        {
            float[] broken = [.. x];
            var places = Enumerable.Range(1, 8).Select(i => i * x.Length / 9).ToArray();
            foreach (int at in places)
                for (int i = 0; i < 6; i++) broken[at + i] = Math.Clamp(broken[at + i] + (i % 2 == 0 ? 0.6f : -0.5f), -1, 1);
            var (done, count) = SoundRepair.Repair(new([broken], rate), 0, x.Length);
            double Off(float[] y) => Math.Sqrt(places.SelectMany(p => Enumerable.Range(p - 10, 30)).Average(i => Math.Pow(y[i] - x[i], 2)));
            // What a click leaves behind can count as another one.
            Assert.InRange(count, 8, 10);
            Assert.True(Off(done.Channels[0]) < Off(broken) * 0.15, $"{name}: {Off(broken)} became {Off(done.Channels[0])}");
        }
        // A short selection is the fault itself, however it looks.
        var tone = Sine(440, 1, 0.4);
        float[] gap = [.. tone];
        Array.Clear(gap, 20000, 480);
        var filled = SoundRepair.Repair(new([gap], Rate), 20000, 20480).Sound.Channels[0];
        Assert.True(Loud(Enumerable.Range(20000, 480).Select(i => filled[i] - tone[i])) < 0.03);
        Assert.Equal(gap[..20000], filled[..20000]);
        // A sound louder than the top keeps its peaks.
        var loud = Sine(440, 1, 1.8);
        float[] hole = [.. loud];
        Array.Clear(hole, 20000, 480);
        Assert.True(SoundRepair.Repair(new([hole], Rate), 20000, 20480).Sound.Channels[0][20000..20480].Max() > 1.7);
        foreach (int n in new[] { 1, 5, 40 }) Assert.Equal(n, SoundRepair.Repair(new([Sine(440, 1)[..n]], Rate), 0, n).Sound.Length);
    }

    [Fact]
    public void The_equalizer_changes_each_band_by_its_number()
    {
        double Change(double hz, double[] bands)
        {
            var s = new SoundData([Sine(hz, 1, 0.05)], Rate);
            var y = Equalizer.Apply(s, 0, s.Length, bands).Channels[0];
            return 20 * Math.Log10(Loud(y[10000..40000]) / Loud(s.Channels[0][10000..40000]));
        }
        Assert.InRange(Change(30, [8, 0, 0, 0, 0]), 7.5, 8.1);
        Assert.InRange(Change(3000, [8, 0, 0, 0, 0]), -0.1, 0.1);
        Assert.InRange(Change(18000, [0, 0, 0, 0, -8]), -8.1, -7.5);
        Assert.InRange(Change(100, [0, 0, 0, 0, -8]), -0.1, 0.1);
        for (int b = 1; b < 4; b++)
        {
            double[] bands = [0, 0, 0, 0, 0];
            bands[b] = 6;
            Assert.InRange(Change(Equalizer.Bands[b].Hz, bands), 5.9, 6.1);
        }
        // It never breaks up, the rest stays as it was, and the ends of the part do not click.
        var loud = new SoundData([Sine(60, 1, 0.8)], Rate);
        var part = Equalizer.Apply(loud, 10000, 30000, Equalizer.Presets[1].Decibels).Channels[0];
        Assert.InRange(part.Max(Math.Abs), 0.8f, 0.892f);
        Assert.Equal(loud.Channels[0][..10000], part[..10000]);
        Assert.Equal(loud.Channels[0][30000..], part[30000..]);
        Assert.True(Enumerable.Range(1, part.Length - 1).Max(i => Math.Abs(part[i] - part[i - 1])) < 0.03);
        Assert.Equal(50, Equalizer.Apply(new([Sine(60, 1)[..50]], 8000), 0, 50, Equalizer.Presets[4].Decibels).Length);
    }

    [Fact]
    public void The_curve_shows_every_peak()
    {
        var x = new float[10000];
        (x[5000], x[9999]) = (0.9f, -0.7f);
        var p = new SoundPeaks(new([x], Rate));
        Assert.Equal(0.9f, p.Loudest);
        Assert.Equal((0, 0.9f), p.Between(0, 4000, 6000));
        Assert.Equal((0.9f, 0.9f), p.Between(0, 5000, 5001));
        Assert.Equal((-0.7f, 0), p.Between(0, 9000, 20000));
    }

    [Fact]
    public void Wav_files_keep_both_channels_and_are_never_replaced_by_converting()
    {
        var s = new SoundData([Sine(440, 0.5), Sine(880, 0.5, 0.2)], 44100);
        string file = Path.Combine(Folder, "two.wav");
        SoundFiles.Save(s, file);
        var back = SoundFiles.Load(file);
        Assert.Equal((2, 44100, s.Length), (back.Channels.Length, back.Rate, back.Length));
        for (int i = 0; i < s.Length; i += 7) Assert.Equal(s.Channels[1][i], back.Channels[1][i], 0.0002f);
        string preview = Path.Combine(Folder, "preview.wav");
        Wav.Write(preview, s);
        Assert.Equal(s.Length, SoundFiles.Load(preview).Length);
        string made = SoundFiles.Convert(file, "wav");
        Assert.Equal("two (2).wav", Path.GetFileName(made));
        Assert.Equal(s.Length, SoundFiles.Load(made).Length);
        Assert.InRange(SoundFiles.ToRate(s, 48000).Seconds, s.Seconds - 0.01, s.Seconds + 0.01);
        Assert.Throws<NotSupportedException>(() => SoundFiles.Save(s, Path.Combine(Folder, "x.ogg")));
        Assert.DoesNotContain(Directory.GetFiles(Folder), f => f.Contains(".part."));
    }

    /// <summary>The other formats are done by Windows, so these run only there.</summary>
    [Fact]
    public void Windows_makes_and_reads_the_other_formats()
    {
        if (!OperatingSystem.IsWindows()) return;
        foreach (int rate in new[] { 44100, 48000, 22050 })
            foreach (int channels in new[] { 1, 2 })
                foreach (string kind in SoundFiles.Formats)
                {
                    string file = Path.Combine(Folder, $"{rate}-{channels}.{kind}");
                    var s = new SoundData([.. Enumerable.Range(0, channels).Select(_ => Sine(440, 2)[..(2 * rate)])], rate);
                    SoundFiles.Save(s, file);
                    var back = SoundFiles.Load(file);
                    Assert.Equal((kind, channels), (kind, back.Channels.Length));
                    Assert.InRange(back.Seconds, 1.9, 2.25);
                    Assert.InRange(Loud(back.Channels[0][(back.Length / 4)..(back.Length / 2)]), 0.3, 0.4);
                }
    }

    [Fact]
    public void Windows_takes_the_sound_out_of_videos()
    {
        if (!OperatingSystem.IsWindows()) return;
        foreach (string name in new[] { "tone.mp4", "tone.mkv" })
        {
            string video = Path.Combine(Folder, name);
            File.Copy(Asset(name), video, true);
            var s = SoundFiles.Load(video);
            Assert.Equal((2, 48000), (s.Channels.Length, s.Rate));
            Assert.InRange(s.Seconds, 0.9, 1.2);
            Assert.True(SoundEdit.Peak(s, 0, s.Length) > 0.05);
            foreach (int rate in ClipRecorder.Rates)
            {
                string wav = Path.Combine(Folder, $"rate{rate}.wav"), mp3 = Path.ChangeExtension(wav, ".mp3");
                Wav.Write(wav, new SoundData([new float[rate], new float[rate]], rate));
                SoundFiles.ToMp3(wav, mp3);
                Assert.InRange(SoundFiles.Load(mp3).Seconds, 0.9, 1.2);
                File.Delete(mp3);
            }
            foreach (string kind in new[] { "mp3", "wav" }) Assert.InRange(SoundFiles.Load(SoundFiles.Convert(video, kind)).Seconds, 0.9, 1.2);
            Assert.Equal(File.ReadAllBytes(Asset(name)), File.ReadAllBytes(video));
        }
        Assert.Contains("No sound", Assert.Throws<InvalidDataException>(() => SoundFiles.Load(Asset("silent.mp4"))).Message);
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public async Task A_macro_starts_and_stops_a_recording_that_opens_in_ClipMacro()
    {
        File.Delete(Paths.Config);
        var audio = new FakeAudio();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: audio);
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => Showing(w), "the keyboard");
        foreach (var (text, turn) in new[] { ("Start recording", Turn.On), ("Stop recording", Turn.Off) })
        {
            Choose(w.Keyboard.Buttons, "ClipMacro", text + "…");
            Click(w.OwnedWindows.OfType<StepDialog>().Single(), "OK");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((StepKind.Record, turn), (model.Profile.ButtonsOf(DeviceIds.K95)["G1"].Step!.Kind, model.Profile.ButtonsOf(DeviceIds.K95)["G1"].Step!.Turn));
            Assert.Equal(text, MacroText.Describe(model.Config, DeviceIds.K95, "G1", ""));
        }
        var page = w.ClipMacro;
        async Task Run(Turn turn)
        {
            model.Test(new Macro { Steps = [new() { Kind = StepKind.Record, Turn = turn }] });
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Clips!.Recording == (turn == Turn.On); }, $"{turn}");
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
        }
        async Task Opened(string what) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return !page.Busy && page.OpenFile == model.Clips!.Latest(); }, what);

        // Recorded while another part is open: it waits, and is there when ClipMacro is opened.
        await Run(Turn.On);
        await Run(Turn.Off);
        Assert.Null(page.Sound);
        OpenPart(w, "ClipMacro");
        await Opened("the waiting clip");
        // Recorded while the page is open: what is open there is not covered.
        await Run(Turn.On);
        Assert.DoesNotContain(page.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Recording");
        await Run(Turn.Off);
        await Opened("the second clip");
        // Edits are not pushed aside.
        string before = page.OpenFile!;
        page.View.Select(0, 2000);
        w.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return !page.Saved && !page.Busy; }, "the edit");
        await Run(Turn.On);
        await Run(Turn.Off);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return page.Told.StartsWith("A new clip was recorded"); }, "the note");
        Assert.Equal((before, false), (page.OpenFile, page.Saved));
        w.Close();
    }

    [AvaloniaFact]
    public async Task SoundMacro_gets_its_sound_from_ClipMacro()
    {
        File.Delete(Paths.Config);
        var audio = new FakeAudio();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: audio, speech: new FakeSpeech());
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        var page = w.ClipMacro;
        async Task Until(Func<bool> ready, string what) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return ready(); }, what);
        Button Find(string text) => w.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && (b.Content as string == text || Avalonia.Automation.AutomationProperties.GetName(b) == text));

        // Something with edits is open in ClipMacro, and must come back.
        string folder = Directory.CreateTempSubdirectory().FullName, other = Path.Combine(folder, "Other.wav");
        SoundFiles.Save(new([ClipMacroTests.Sine(440, 2)], 48000), other);
        await page.OpenSound(other);
        page.View.Select(0, 48000);
        OpenPart(w, "ClipMacro");
        Press(Find("Delete"));
        await Until(() => !page.Busy && page.Sound!.Length == 48000, "the edit");

        OpenPart(w, "SoundMacro");
        model.Profile.Sound.Device = "Speakers";
        string? latest = model.Clips!.Latest();
        Shot(w, "129-soundmacro");
        Press(Find("Record"));
        Dispatcher.UIThread.RunJobs();
        Assert.Null(page.Sound);
        Assert.False(Find("Done, to SoundMacro").IsEnabled);
        audio.Play([.. new float[9600], .. FakeAudio.Tone(800, 3000), .. new float[20000]]);
        Press(Find("Record"));
        await Until(() => audio.Left == 0, "the recording");
        Assert.Equal(new AudioSource("Speakers", true), audio.Opened.Last());
        Press(Find("Stop"));
        await Until(() => page.Sound != null && !page.Busy, "the recorded sound");
        Assert.Equal(latest, model.Clips!.Latest());
        Shot(w, "130-clipmacro-for-soundmacro");
        // What can't be used stays open with the reason.
        var all = page.Sound!;
        page.View.Select(0, all.Length);
        Press(Find("Silence"));
        await Until(() => !page.Busy && !page.Saved, "the silence");
        Press(Find("Done, to SoundMacro"));
        await Until(() => !page.Busy && page.Told.Length > 0, "the reason");
        Assert.Empty(model.Profile.Sound.Clips);
        Press(Find("Undo"));
        Press(Find("Done, to SoundMacro"));
        await Until(() => model.Profile.Sound.Clips.Count == 1 && !page.Busy, "the sound");
        Assert.Equal("Sound 1", model.Profile.Sound.Clips[0].Name);
        Assert.InRange(Wav.Read(Path.Combine(Paths.Recordings, model.Profile.Sound.Clips[0].File), SoundFeatures.Rate).Length, 10000, 20000);
        await Until(() => w.Sound!.IsEffectivelyVisible, "SoundMacro again");
        Assert.Equal((48000, false), (page.Sound!.Length, page.Saved));

        // Cancel changes nothing.
        Press(Find("Record"));
        Dispatcher.UIThread.RunJobs();
        Press(Find("Cancel"));
        Dispatcher.UIThread.RunJobs();
        Assert.True(w.Sound!.IsEffectivelyVisible);
        Assert.Equal(48000, page.Sound!.Length);
        var clip = Assert.Single(model.Profile.Sound.Clips);

        // One more recording of the same sound goes to that sound, and the next one is a new sound again.
        async Task Again(Action record)
        {
            record();
            await Until(() => w.ClipMacro.IsEffectivelyVisible, "ClipMacro");
            audio.Play([.. new float[9600], .. FakeAudio.Tone(820, 2900), .. new float[20000]]);
            Press(Find("Record"));
            await Until(() => audio.Left == 0, "the next recording");
            Press(Find("Stop"));
            await Until(() => page.Sound != null && !page.Busy, "the next sound");
            Press(Find("Done, to SoundMacro"));
            await Until(() => w.Sound!.IsEffectivelyVisible && !page.Busy, "SoundMacro once more");
        }
        var lines = ((MenuFlyout)Find("+ Sample").Flyout!).Items.OfType<MenuItem>().ToList();
        await Again(() => lines.Single(i => i.Header as string == "Record").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)));
        Assert.Equal((1, 2), (model.Profile.Sound.Clips.Count, clip.Files.Count));
        Assert.True(Find("Play sample 2").IsEnabled);
        await Again(() => Press(Find("Record")));
        Assert.Equal((2, 2), (model.Profile.Sound.Clips.Count, clip.Files.Count));
        w.Close();
    }

    [AvaloniaFact]
    public async Task ClipMacro_records_edits_and_saves()
    {
        File.Delete(Paths.Config);
        var audio = new FakeAudio();
        var sounds = new FakeSounds { Long = true };
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), sounds: sounds, audio: audio);
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        OpenPart(w, "ClipMacro");
        var page = w.ClipMacro;
        async Task Ready() => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return !page.Busy; }, "the work");
        Button Find(string text) => page.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == text || Avalonia.Automation.AutomationProperties.GetName(b) == text);
        async Task Do(string text)
        {
            Assert.True(Find(text).IsEnabled, text);
            Press(Find(text));
            await Ready();
        }
        async Task Key(Key key, PhysicalKey physical, RawInputModifiers with = RawInputModifiers.None)
        {
            w.KeyPress(key, with, physical, null);
            w.KeyRelease(key, with, physical, null);
            await Ready();
        }
        MenuItem Line(params string[] path)
        {
            var line = page.GetVisualDescendants().OfType<Menu>().First().Items.OfType<MenuItem>().First(i => HeaderOf(i) == path[0]);
            foreach (string name in path[1..]) line = line.Items.OfType<MenuItem>().First(i => HeaderOf(i) == name);
            return line;
        }
        async Task Menu(params string[] path)
        {
            Assert.True(Line(path).IsEnabled, path[^1]);
            Line(path).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            await Ready();
        }
        Shot(w, "120-clipmacro-empty");
        Assert.False(Line("File", "Save").IsEnabled);
        Assert.True(Line("File", "Open…").IsEnabled);
        Assert.False(Find("Play").IsEnabled);
        Click(w, "Settings");
        Dispatcher.UIThread.RunJobs();
        var settings = w.OwnedWindows.OfType<ClipSettingsWindow>().Single();
        IEnumerable<string?> Lists() => settings.GetVisualDescendants().OfType<ComboBox>().Select(b => Avalonia.Automation.AutomationProperties.GetName(b));
        Assert.Equal(["Record default", "Length", "File format"], Lists());
        Shot(settings, "234-clipmacro-general");
        settings.GetVisualDescendants().OfType<TabControl>().Single().SelectedIndex = 1;
        Shot(settings, "128-clipmacro-settings");
        Assert.Equal(["Record from", "Channels", "Quality", "ClipMacro plays on", "Keep the sound of"], Lists());
        // The level test shows what the boost does, and listens only until the window closes.
        var boost = settings.GetVisualDescendants().OfType<Slider>().First(s => Avalonia.Automation.AutomationProperties.GetName(s) == "Volume boost");
        boost.Value = 25;
        bool Says(string text) => settings.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains(text) == true);
        audio.Play(Enumerable.Range(0, 60 * 48000).Select(i => 0.005f * MathF.Sin(i * MathF.Tau / 100)));
        Click(settings, "Test the level");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Says("It raises the sound by 25 dB. The recording is loud enough."); }, "the level");
        Assert.True(Says("-46 dB") && Says("-21 dB"));
        Shot(settings, "233-clipmacro-level-test");
        settings.Close();
        Dispatcher.UIThread.RunJobs();
        await Task.Delay(100);
        int left = audio.Left;
        await Task.Delay(100);
        Assert.Equal(left, audio.Left);
        audio.Clear();

        int filesBefore = Directory.Exists(model.ClipFolder) ? Directory.GetFiles(model.ClipFolder).Length : 0;
        // Speech-like: tones with pauses and some hiss.
        var chance = new Random(2);
        audio.Play(Enumerable.Range(0, 5 * 48000).Select(i => (float)((chance.NextDouble() - 0.5) * 0.02 + 0.45 * Math.Sin(i / 48000.0 * 2 * Math.PI * 300) * Math.Pow(Math.Max(0, Math.Sin(i / 48000.0 * 4.4)), 2) * (0.6 + 0.4 * Math.Sin(i / 1700.0)))));
        Press(Find("Record"));
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return audio.Left == 0; }, "the recording");
        await Task.Delay(120);
        Assert.Contains(page.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("Volume boost +25 dB: ") == true);
        Shot(w, "121-clipmacro-recording");
        model.Config.ClipBoost = 0;
        model.Touch();
        Press(Find("Stop"));
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return page.Sound != null && !page.Busy; }, "the recorded clip");
        // Nothing is saved before the person does it, and closing asks first.
        await Wait.Until(() => !Directory.Exists(model.ClipFolder) || Directory.GetFiles(model.ClipFolder).Length == filesBefore, "the file to go");
        Assert.Equal((false, null), (page.Saved, page.OpenFile));
        Assert.Contains("not saved yet", model.Notice);
        int length = page.Sound!.Length;
        Assert.True(length >= 5 * 48000);

        // Dragging over the curve selects.
        Point At(double part) => page.View.TranslatePoint(page.View.PlaceOf(length * part, 1), w)!.Value;
        w.MouseDown(At(0.25), Avalonia.Input.MouseButton.Left);
        w.MouseMove(At(0.5));
        w.MouseUp(At(0.5), Avalonia.Input.MouseButton.Left);
        Assert.InRange(page.View.From, length * 0.24, length * 0.26);
        Assert.InRange(page.View.To, length * 0.49, length * 0.51);
        Shot(w, "122-clipmacro");
        int part = page.View.To - page.View.From, from = page.View.From;

        await Key(Avalonia.Input.Key.X, PhysicalKey.X, RawInputModifiers.Control);
        Assert.Equal(length - part, page.Sound.Length);
        Assert.False(page.Saved);
        await Key(Avalonia.Input.Key.V, PhysicalKey.V, RawInputModifiers.Control);
        Assert.Equal((length, from, from + part), (page.Sound.Length, page.View.From, page.View.To));
        await Key(Avalonia.Input.Key.C, PhysicalKey.C, RawInputModifiers.Control);
        await Key(Avalonia.Input.Key.Delete, PhysicalKey.Delete);
        Assert.Equal(length - part, page.Sound.Length);
        await Key(Avalonia.Input.Key.V, PhysicalKey.V, RawInputModifiers.Control);
        await Key(Avalonia.Input.Key.V, PhysicalKey.V, RawInputModifiers.Control);
        Assert.Equal(length, page.Sound.Length);
        for (int i = 0; i < 5; i++) await Key(Avalonia.Input.Key.Z, PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(length, page.Sound.Length);
        await Key(Avalonia.Input.Key.Y, PhysicalKey.Y, RawInputModifiers.Control);
        Assert.Equal(length - part, page.Sound.Length);
        await Do("Undo");

        page.View.Select(0, 0);
        foreach (string tool in new[] { "Fade in", "Fade out", "Volume boost", "Auto normalize", "Normalize", "Change volume…" }) await Menu("Effect", tool);
        Click(w, "Change");
        await Ready();
        Assert.Contains(page.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("too loud") == true);
        Shot(w, "123-clipmacro-too-loud");
        // The red can be turned off, and that is remembered.
        Assert.True(Line("View", "Show clipping").IsChecked);
        Line("View", "Show clipping").IsChecked = false;
        Assert.False(page.View.ShowClipping);
        Assert.False(Config.Parse(model.Config.ToJson()).ShowClipping);
        Line("View", "Show clipping").IsChecked = true;
        Assert.True(page.View.ShowClipping && Config.Parse("{}").ShowClipping);
        await Do("Undo");
        await Menu("Effect", "Bass boost");
        await Menu("Effect", "Equalizer…");
        Dispatcher.UIThread.RunJobs();
        Click(w, "Clear voice");
        Shot(w, "126-clipmacro-equalizer");
        Assert.Equal(4, w.GetVisualDescendants().OfType<Slider>().First(s => Avalonia.Automation.AutomationProperties.GetName(s) == "High mid").Value);
        Click(w, "Apply");
        await Ready();
        await Menu("Effect", "Remove clicks and crackle");
        Assert.Contains("clicks", page.Told);
        await Menu("Effect", "Reduce noise…");
        Dispatcher.UIThread.RunJobs();
        Shot(w, "124-clipmacro-noise");
        Click(w, "Reduce");
        await Ready();
        Assert.Equal("", page.Told);

        await Menu("Effect", "Remove hum");
        Assert.Contains("No hum", page.Told);
        await Menu("Effect", "Remove reverb…");
        Dispatcher.UIThread.RunJobs();
        Shot(w, "140-clipmacro-reverb");
        var echo = page.Sound;
        Click(w, "Remove");
        await Ready();
        Assert.Equal("", page.Told);
        Assert.NotSame(echo, page.Sound);

        // The envelope: a click makes a point, dragging moves it, and a right click takes it away.
        {
            await Key(Avalonia.Input.Key.F2, PhysicalKey.F2);
            var plain = page.Sound;
            Point On(double x, double gain) => page.View.TranslatePoint(page.View.PlaceOf(page.Sound!.Length * x, gain), w)!.Value;
            async Task Drag(Point a, Point b)
            {
                w.MouseDown(a, Avalonia.Input.MouseButton.Left);
                w.MouseMove(b);
                w.MouseUp(b, Avalonia.Input.MouseButton.Left);
                await Ready();
            }
            await Drag(On(0.2, 1), On(0.2, 1));
            Assert.Equal(plain.Channels[0], page.Sound.Channels[0]);
            await Drag(On(0.4, 1), On(0.4, 0));
            await Drag(On(0.55, 1.5), On(0.55, 1.5));
            int middle = page.Sound.Length * 2 / 5;
            Assert.Equal(0, SoundEdit.Peak(page.Sound, middle - 20, middle + 20), 2);
            Assert.Equal(SoundEdit.Peak(plain, 0, 40000), SoundEdit.Peak(page.Sound, 0, 40000), 2);
            int late = page.Sound.Length * 56 / 100;
            Assert.Equal(1.5, SoundEdit.Peak(page.Sound, late, page.Sound.Length) / SoundEdit.Peak(plain, late, page.Sound.Length), 1);
            Assert.False(page.View.HasSelection);
            w.MouseDown(On(0.55, 1.5), Avalonia.Input.MouseButton.Left);
            w.MouseMove(On(0.55, 1.7));
            Shot(w, "131-clipmacro-envelope");
            w.MouseUp(On(0.55, 1.7), Avalonia.Input.MouseButton.Left);
            await Ready();
            // The same point is moved back up. Nothing was lost while it was silent.
            await Drag(On(0.4, 0), On(0.4, 1));
            Assert.Equal(plain.Channels[0][middle - 5000], page.Sound.Channels[0][middle - 5000], 0.02f);
            await Do("Undo");
            Assert.Equal(0, SoundEdit.Peak(page.Sound, middle - 20, middle + 20), 2);
            w.MouseDown(On(0.4, 0), Avalonia.Input.MouseButton.Right);
            w.MouseUp(On(0.4, 0), Avalonia.Input.MouseButton.Right);
            await Ready();
            Assert.True(SoundEdit.Peak(page.Sound, middle - 2000, middle + 2000) >= SoundEdit.Peak(plain, middle - 2000, middle + 2000) * 0.99);
            await Menu("Effect", "Clear envelope");
            Assert.Same(plain, page.Sound);
            Assert.False(Line("Effect", "Clear envelope").IsEnabled);
            await Key(Avalonia.Input.Key.F1, PhysicalKey.F1);
            Assert.Equal("", page.Told);

            // The wheel moves, and zooms with Ctrl.
            double all = page.View.Shown;
            w.MouseWheel(On(0.5, 1), new(0, 1), RawInputModifiers.Control);
            Assert.Equal(all * 0.8, page.View.Shown, 0);
            var (first, shown) = (page.View.First, page.View.Shown);
            w.MouseWheel(On(0.5, 1), new(0, -1));
            Assert.Equal(shown, page.View.Shown);
            Assert.True(page.View.First > first);
            await Menu("View", "Show all");

            await Menu("Select", "All");
            Assert.Equal((0, page.Sound.Length), (page.View.From, page.View.To));
            await Menu("Select", "None");
            Assert.False(page.View.HasSelection);

            // The end of the box is dragged with the stretch tool: shorter is faster, and longer slower.
            int before = page.Sound.Length;
            await Key(Avalonia.Input.Key.F3, PhysicalKey.F3);
            Assert.True(page.View.Shown > before * 1.5);
            await Drag(On(1, 1), On(0.5, 1));
            Assert.Equal(0.5, (double)page.Sound.Length / before, 2);
            await Do("Undo");
            w.MouseDown(On(1, 1), Avalonia.Input.MouseButton.Left);
            w.MouseMove(On(1.4, 1));
            Shot(w, "133-clipmacro-stretch");
            w.MouseUp(On(1.4, 1), Avalonia.Input.MouseButton.Left);
            await Ready();
            Assert.Equal(1.4, (double)page.Sound.Length / before, 2);
            Assert.True(page.View.First + page.View.Shown > page.Sound.Length);
            await Do("Undo");
            Assert.Equal(before, page.Sound.Length);
            // A click on the end alone changes nothing, and dragging elsewhere selects.
            await Drag(On(1, 1), On(1, 1));
            Assert.Equal(before, page.Sound.Length);
            await Drag(On(0.2, 1), On(0.4, 1));
            Assert.Equal(before * 0.2, page.View.To - page.View.From, before * 0.01);
            // Only the selection, with a number.
            int chosen = page.View.To - page.View.From;
            await Menu("Effect", "Change speed…");
            Shot(w, "134-clipmacro-speed");
            w.GetVisualDescendants().OfType<NumericUpDown>().First(n => Avalonia.Automation.AutomationProperties.GetName(n) == "Speed").Value = 50;
            Click(w, "Change");
            await Ready();
            Assert.Equal(before + chosen, page.Sound.Length);
            Assert.Equal(2 * chosen, page.View.To - page.View.From);
            await Do("Undo");
            await Key(Avalonia.Input.Key.F1, PhysicalKey.F1);
            Assert.Equal("", page.Told);
            page.View.Select(0, 0);

            // Silence before the start and after the end.
            var kept = page.Sound;
            foreach (var (place, at) in new[] { ("At the start", 0), ("At the end", before) })
            {
                await Menu("Edit", "Add silence…");
                w.GetVisualDescendants().OfType<NumericUpDown>().First(n => Avalonia.Automation.AutomationProperties.GetName(n) == "Seconds of silence").Value = 0.5m;
                if (at == 0) Shot(w, "135-clipmacro-silence");
                Click(w, place);
                await Ready();
                Assert.Equal((before + 24000, at, at + 24000), (page.Sound.Length, page.View.From, page.View.To));
                Assert.Equal(0, SoundEdit.Peak(page.Sound, at, at + 24000));
                Assert.Equal(kept.Channels[0], SoundEdit.Delete(page.Sound, at, at + 24000).Channels[0]);
                await Do("Undo");
            }
            page.View.Select(0, 0);
            // The button in the top bar takes silence away. Half a second after the end becomes 0.2 s.
            await Menu("Edit", "Add silence…");
            Click(w, "At the end");
            await Ready();
            page.View.Select(before - 100, page.Sound.Length);
            await Do("Remove silence");
            Shot(w, "145-clipmacro-remove-silence");
            Click(w, "Shorten");
            await Ready();
            Assert.InRange(page.Sound.Length, before + 1, before + 23000);
            await Do("Undo");
            await Do("Undo");
            Assert.Equal(before, page.Sound.Length);
            page.View.Select(0, 0);

            // With a real click. The next Space plays, and does not open the menu again.
            var effect = Line("Effect");
            var spot = effect.TranslatePoint(new(10, 10), w)!.Value;
            w.MouseDown(spot, Avalonia.Input.MouseButton.Left);
            w.MouseUp(spot, Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.True(effect.IsSubMenuOpen);
            Shot(w, "132-clipmacro-menu");
            page.GetVisualDescendants().OfType<Menu>().First().Close();
            Dispatcher.UIThread.RunJobs();
            await Key(Avalonia.Input.Key.Space, PhysicalKey.Space);
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return page.View.Playing != null; }, "playing after the menu");
            await Do("Stop");
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return page.View.Playing == null; }, "the end");
            Assert.False(effect.IsSubMenuOpen);
        }

        model.Config.ClipOutput = "Headphones";
        // One button plays everything and the other what is selected.
        async Task<double> Heard(string button)
        {
            sounds.Log.Clear();
            await Do(button);
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return page.View.Playing != null; }, "playing");
            if (button == "Play selection") Shot(w, "127-clipmacro-playing");
            double seconds = SoundFiles.Load(sounds.Log.First()[..^4]).Seconds;
            await Do("Stop");
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return page.View.Playing == null; }, "the end");
            return seconds;
        }
        Assert.False(Find("Play selection").IsEnabled);
        // The times at the bottom can be written too.
        var (start, end) = (page.GetVisualDescendants().OfType<TextBox>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Selection start"), page.GetVisualDescendants().OfType<TextBox>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Selection end"));
        (start.Text, end.Text) = ("1", "0:02,000");
        end.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
        Assert.Equal((48000, 96000, "0:01.000"), (page.View.From, page.View.To, start.Text));
        start.Text = "what";
        end.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
        Assert.Equal((48000, "0:01.000"), (page.View.From, start.Text));
        Assert.Equal(1, await Heard("Play selection"), 3);
        Assert.Equal(page.Sound.Seconds, await Heard("Play"), 3);
        Assert.Equal("Headphones", sounds.Output);
        page.View.Select(0, 0);
        sounds.Log.Clear();

        // Playing goes only to the person, and can be stopped.
        await Key(Avalonia.Input.Key.Space, PhysicalKey.Space);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return sounds.Log.Any(l => l.Contains("devicemacro-")); }, "playing");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return page.View.Playing > 0; }, "the line");
        // Another Space pauses, and the next one goes on from there.
        await Task.Delay(300);
        await Key(Avalonia.Input.Key.Space, PhysicalKey.Space);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Find("Play").IsEnabled; }, "the pause");
        double paused = page.View.Playing!.Value;
        Assert.True(paused > 4800);
        await Task.Delay(100);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(paused, page.View.Playing);
        Assert.Contains(page.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == WaveView.Time(paused / 48000, 3));
        sounds.Log.Clear();
        await Key(Avalonia.Input.Key.Space, PhysicalKey.Space);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return page.View.Playing > paused; }, "going on");
        Assert.Equal((page.Sound.Length - paused) / 48000, SoundFiles.Load(sounds.Log.First()[..^4]).Seconds, 3);
        // Stop and choosing another place end the pause.
        await Key(Avalonia.Input.Key.Space, PhysicalKey.Space);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Find("Play").IsEnabled; }, "the second pause");
        await Do("Stop");
        Assert.Null(page.View.Playing);
        Assert.False(Find("Stop").IsEnabled);
        await Key(Avalonia.Input.Key.Space, PhysicalKey.Space);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return page.View.Playing > 0; }, "playing again");
        await Key(Avalonia.Input.Key.Space, PhysicalKey.Space);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Find("Play").IsEnabled; }, "the third pause");
        page.View.Select(100, 100);
        Assert.Null(page.View.Playing);
        page.View.Select(0, 0);

        string folder = Directory.CreateTempSubdirectory().FullName, saved = Path.Combine(folder, "Horn.wav");
        Assert.True(await page.SaveTo(saved));
        Assert.Equal((true, saved), (page.Saved, page.OpenFile));
        // Save goes to the same file without asking.
        page.View.Select(0, 4800);
        await Menu("Edit", "Delete");
        Assert.False(page.Saved);
        await Key(Avalonia.Input.Key.S, PhysicalKey.S, RawInputModifiers.Control);
        Assert.Equal((true, saved, page.Sound.Length), (page.Saved, page.OpenFile, SoundFiles.Load(saved).Length));
        await Menu("File", "Make a macro");
        await Menu("File", "Make a macro");
        var macro = Assert.Single(model.Config.Macros, m => m.Steps is [{ Kind: StepKind.Sound }]);
        Assert.Equal(("Horn", saved), (macro.Name, macro.Steps[0].Target));
        await page.Convert([saved, Path.Combine(folder, "missing.wav")], "wav");
        Assert.True(File.Exists(Path.Combine(folder, "Horn (2).wav")));
        Assert.Contains("Not converted: missing.wav", page.Told);

        // Opening another sound can be undone, so nothing is lost by it.
        SoundFiles.Save(new([ClipMacroTests.Sine(440, 2), ClipMacroTests.Sine(5, 2)], 48000), Path.Combine(folder, "Two.wav"));
        await page.OpenSound(Path.Combine(folder, "Two.wav"));
        page.View.Zoom(0.05);
        Assert.True(page.View.Shown < 10000);
        Shot(w, "125-clipmacro-stereo");
        await Do("Undo");
        Assert.Equal(saved, page.OpenFile);
        await page.OpenSound(Path.Combine(folder, "missing.wav"));
        Assert.Equal(saved, page.OpenFile);
        Assert.NotEqual("", page.Told);
        w.Close();
    }
}
