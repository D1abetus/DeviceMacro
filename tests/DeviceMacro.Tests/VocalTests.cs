using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>Takes a quarter of the loudness for the vocals.</summary>
sealed class FakeVocals : IVocalSplitter
{
    public bool Ready { get; set; }
    public int Runs;
    public volatile bool Wait;
    public SoundData Vocals(SoundData sound, Action<string, double> progress, CancellationToken stop)
    {
        Runs++;
        Assert.Equal(VocalSplitter.Rate, sound.Rate);
        progress("Separating the vocals", 0.4);
        while (Wait) { stop.ThrowIfCancellationRequested(); Thread.Sleep(5); }
        Ready = true;
        return sound with { Channels = [.. sound.Channels.Select(c => c.Select(v => v / 4).ToArray())] };
    }
}

public class VocalTests
{
    [Fact]
    public void The_transform_is_right_for_every_size()
    {
        var chance = new Random(3);
        foreach (int n in new[] { 1, 2, 15, 30, 7680 })
        {
            double[] a = [.. Enumerable.Range(0, n).Select(_ => chance.NextDouble() - 0.5)], b = [.. a.Select(_ => chance.NextDouble() - 0.5)], re = [.. a], im = [.. b];
            var fft = new MixedFft(n);
            fft.Turn(ref re, ref im);
            foreach (int k in new[] { 0, 1 % n, n / 3, n - 1 })
            {
                double r = 0, i = 0;
                for (int t = 0; t < n; t++)
                {
                    var (s, c) = Math.SinCos(-2 * Math.PI * ((long)k * t % n) / n);
                    (r, i) = (r + a[t] * c - b[t] * s, i + a[t] * s + b[t] * c);
                }
                Assert.Equal(r, re[k], 8);
                Assert.Equal(i, im[k], 8);
            }
            fft.Turn(ref im, ref re);
            for (int t = 0; t < n; t += 1 + n / 50)
            {
                Assert.Equal(a[t], re[t] / n, 8);
                Assert.Equal(b[t], im[t] / n, 8);
            }
        }
    }

    [Theory]
    [InlineData(100)]
    [InlineData(253440)]
    [InlineData(700000)]
    public void Pieces_of_a_song_fit_together(int length)
    {
        float[] left = [.. Enumerable.Range(0, length).Select(i => (float)(0.4 * Math.Sin(i * 0.05)))], right = [.. Enumerable.Range(0, length).Select(i => (float)(0.3 * Math.Sin(i * 0.011)))];
        double last = -1;
        // A network that changes nothing gives the song back.
        var y = VocalSplitter.Split(new([left, right], VocalSplitter.Rate), picture => picture, part => { Assert.True(part > last); last = part; }, default);
        Assert.Equal(1, last);
        for (int i = 50; i < length - 50; i += 13)
        {
            Assert.Equal(left[i] * 1.021f, y.Channels[0][i], 0.002f);
            Assert.Equal(right[i] * 1.021f, y.Channels[1][i], 0.002f);
        }
        Assert.Single(VocalSplitter.Split(new([left], VocalSplitter.Rate), picture => picture, _ => { }, default).Channels);
        Assert.Throws<OperationCanceledException>(() => VocalSplitter.Split(new([left], VocalSplitter.Rate), picture => picture, _ => { }, new(true)));
    }

    sealed class Web(byte[] file) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file) });
    }

    [Fact]
    public async Task The_network_is_downloaded_once_and_checked()
    {
        string folder = Path.Combine(Directory.CreateTempSubdirectory().FullName, "vocals");
        byte[] file = [1, 2, 3];
        var damaged = new VocalSplitter(new(new Web(file)), folder);
        await Assert.ThrowsAsync<InvalidDataException>(() => damaged.Download((_, _) => { }, default));
        Assert.False(damaged.Ready);
        Assert.Empty(Directory.GetFiles(folder));
        var good = new VocalSplitter(new(new Web(file)), folder) { Sha256 = Convert.ToHexStringLower(SHA256.HashData(file)) };
        await good.Download((_, part) => Assert.Equal(1, part), default);
        Assert.True(good.Ready);
        Assert.Single(Directory.GetFiles(folder));
    }

    /// <summary>Runs only where VOCAL_MODEL is a folder for the real network, because it is large and slow.</summary>
    [Fact]
    public void The_real_network_takes_speech_out_of_music()
    {
        if (Environment.GetEnvironmentVariable("VOCAL_MODEL") is not { } folder) return;
        float[] speech;
        using (var file = Core.Assets.Open("prompt_fi.wav")) speech = Wav.Read(file, 16000);
        speech = SoundFiles.ToRate(new([speech], 16000), VocalSplitter.Rate).Channels[0];
        int n = 12 * VocalSplitter.Rate;
        float top = speech.Max(Math.Abs);
        var voice = Enumerable.Range(0, n).Select(i => speech[i % speech.Length] / top * 0.4f).ToArray();
        var music = new float[n];
        var chance = new Random(1);
        for (int beat = 0; beat < 24; beat++)
            for (int i = beat * VocalSplitter.Rate / 2; i < n; i++)
            {
                double t = (double)i / VocalSplitter.Rate - beat / 2.0, hz = new[] { 110, 146.8, 164.8, 130.8 }[beat / 4 % 4], v = 0;
                if (t > 3) break;
                for (int h = 1; h < 6; h++) v += 0.05 / h * (Math.Sin(2 * Math.PI * hz * h * t) + Math.Sin(2 * Math.PI * hz * 1.5 * h * t)) * Math.Exp(-3 * t);
                music[i] += (float)(v + 0.3 * Math.Sin(2 * Math.PI * 55 * t) * Math.Exp(-12 * t) + 0.05 * (chance.NextDouble() - 0.5) * Math.Exp(-40 * t));
            }
        float[] song = [.. voice.Zip(music, (a, b) => a + b)];
        var clock = Stopwatch.StartNew();
        var got = new VocalSplitter(new HttpClient(), folder).Vocals(new([song, song], VocalSplitter.Rate), (_, _) => { }, default).Channels[0];
        double Power(IEnumerable<float> x) => x.Sum(v => (double)v * v);
        double before = 10 * Math.Log10(Power(voice) / Power(music)), after = 10 * Math.Log10(Power(voice) / Power(voice.Zip(got, (a, b) => a - b)));
        File.WriteAllText(Path.Combine(folder, "result.txt"), $"{before:0.0} dB became {after:0.0} dB in {clock.Elapsed.TotalSeconds:0.0} s for 12 s, {Process.GetCurrentProcess().PeakWorkingSet64 >> 20} MB");
        Assert.True(after > 14, $"{before} dB became {after} dB");
        using var stop = new CancellationTokenSource(300);
        clock.Restart();
        Assert.Throws<OperationCanceledException>(() => new VocalSplitter(new HttpClient(), folder).Vocals(new([song, song], VocalSplitter.Rate), (_, _) => { }, stop.Token));
        Assert.True(clock.Elapsed.TotalSeconds < 4);
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public async Task ClipMacro_separates_vocals()
    {
        File.Delete(Paths.Config);
        var splitter = new FakeVocals();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: new FakeAudio(), vocals: splitter);
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        OpenPart(w, "ClipMacro");
        var page = w.ClipMacro;
        async Task Until(Func<bool> ready, string what) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return ready(); }, what);
        async Task Ask(string button)
        {
            var effect = page.GetVisualDescendants().OfType<Menu>().First().Items.OfType<MenuItem>().First(i => HeaderOf(i) == "Effect");
            var line = effect.Items.OfType<MenuItem>().First(i => HeaderOf(i) == "Separate vocals…");
            Assert.True(line.IsEnabled);
            line.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            if (!splitter.Ready) Shot(w, "136-clipmacro-vocals");
            Click(w, button);
            await Task.Yield();
        }
        string folder = Directory.CreateTempSubdirectory().FullName, song = Path.Combine(folder, "Song.wav");
        SoundFiles.Save(new([ClipMacroTests.Sine(440, 2), ClipMacroTests.Sine(300, 2)], 48000), song);
        await page.OpenSound(song);
        int length = page.Sound!.Length;

        // It can be stopped, and then nothing is changed.
        splitter.Wait = true;
        await Ask("Vocals only");
        await Until(() => page.Told.Contains("40 %"), "the progress");
        Press(page.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Stop"));
        await Until(() => !page.Busy && page.Told.Contains("stopped"), "the end");
        Assert.True(page.Saved);
        splitter.Wait = false;

        await Ask("Vocals only");
        await Until(() => !page.Busy && !page.Saved, "the vocals");
        Assert.Equal((length, 2, ""), (page.Sound.Length, page.Sound.Channels.Length, page.Told));
        Assert.Equal(0.125f, SoundEdit.Peak(page.Sound, 10000, 80000), 0.005f);
        // The other half does not need the work again.
        Press(page.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Undo"));
        await Ask("Background only");
        await Until(() => !page.Busy && !page.Saved, "the background");
        Assert.Equal(0.375f, SoundEdit.Peak(page.Sound, 10000, 80000), 0.005f);
        Assert.Equal(2, splitter.Runs);
        Press(page.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Undo"));
        await Ask("Both as files");
        await Until(() => !page.Busy && page.Told.StartsWith("Made"), "the files");
        Assert.True(page.Saved);
        Assert.Equal(["Song background.wav", "Song vocals.wav", "Song.wav"], Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        // Only the selection.
        page.View.Select(48000, 72000);
        await Ask("Background only");
        await Until(() => !page.Busy && !page.Saved, "the part");
        Assert.Equal((3, 48000, 72000), (splitter.Runs, page.View.From, page.View.To));
        Assert.Equal(0.5, SoundEdit.Peak(page.Sound, 0, 47000), 2);
        Assert.Equal(0.375f, SoundEdit.Peak(page.Sound, 50000, 70000), 0.005f);
        w.Close();
    }
}
