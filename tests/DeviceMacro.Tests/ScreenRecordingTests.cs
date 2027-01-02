using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.App.Videos;
using DeviceMacro.Core;
using SkiaSharp;
using System.Diagnostics;
using static DeviceMacro.Tests.UiTests;
using static DeviceMacro.Tests.VideoMacroTests;

namespace DeviceMacro.Tests;

/// <summary>Two screens beside each other and a window on the first one.</summary>
sealed class FakeEyes : IScreenEyes
{
    public volatile uint Color = 0xFF2040D0;
    public Area? Window = new Area(100, 50, 321, 241);
    public (int X, int Y) At = (10, 10);
    public bool Broken;
    public readonly List<Area> Seen = [];
    public IReadOnlyList<Area> Screens() => [new(0, 0, 640, 360), new(640, 0, 800, 600)];
    public (int X, int Y)? Mouse() => At;
    public nint Front() => 7;
    public IReadOnlyList<OpenWindow> Windows() => [new(7, "game", "My game"), new(8, "notepad", "Notes")];
    public Area? AreaOf(nint window) => window == 7 ? Window : null;
    public bool IsOpen(nint window) => window is 7 or 8;
    public IScreenGrab Open() => new Grab(this);

    sealed class Grab(FakeEyes of) : IScreenGrab
    {
        SKBitmap? _b;
        public SKBitmap? Take(Area a, bool cursor)
        {
            if (of.Broken) throw new InvalidOperationException("The screen is gone.");
            lock (of.Seen) if (of.Seen.Count == 0 || of.Seen[^1] != a) of.Seen.Add(a);
            if (_b?.Width != a.Width || _b.Height != a.Height) _b = new(new SKImageInfo(a.Width, a.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
            _b.Erase(new SKColor(of.Color));
            return _b;
        }
        public void Dispose() => _b?.Dispose();
    }
}

/// <summary>A tone that comes as fast as from a real device.</summary>
sealed class SteadyTone : IAudioFinder
{
    public List<AudioSource> Opened { get; } = [];
    public string? Missing;
    public IAudioStream Open(AudioSource source, int rate, int channels = 1)
    {
        if (Missing == source.Device) throw new InvalidOperationException($"{source.Device} is not connected.");
        lock (Opened) Opened.Add(source);
        return new Stream(rate, channels, source.Playing ? 500 : 700);
    }
    sealed class Stream(int rate, int channels, int tone) : IAudioStream
    {
        readonly Stopwatch _since = Stopwatch.StartNew();
        long _n;
        public string Name => "tone";
        public void Read(Span<float> block, CancellationToken stop)
        {
            long end = _n + block.Length / channels;
            while (_since.Elapsed.TotalSeconds * rate < end) { stop.ThrowIfCancellationRequested(); Thread.Sleep(2); }
            for (int i = 0; i < block.Length; i++) block[i] = 0.25f * MathF.Sin(2 * MathF.PI * tone * ((_n + i / channels) % rate) / rate);
            _n = end;
        }
        public void Dispose() { }
    }
}

[Collection("Config")]
public class ScreenRecordingTests(Xunit.Abstractions.ITestOutputHelper output)
{
    /// <summary>Needs a real screen, which GitHub's Windows has.</summary>
    [Fact]
    public async Task Windows_records_its_own_screen()
    {
        if (!OperatingSystem.IsWindows()) return;
        var eyes = new WindowsScreenEyes();
        var screen = eyes.Screens()[0];
        using (var grab = eyes.Open())
        {
            var b = grab.Take(screen, false)!;
            var same = new WindowsDesktop().Look(screen);
            int alike = 0, all = 0;
            for (int y = 5; y < screen.Height; y += 37)
                for (int x = 5; x < screen.Width; x += 41, all++)
                    if (same[x, y] is var c && b.GetPixel(x, y) is var d && (c.R, c.G, c.B) == (d.Red, d.Green, d.Blue)) alike++;
            Assert.True(alike > all * 0.95, $"{alike} of {all} spots are alike");
            var since = Stopwatch.StartNew();
            for (int i = 0; i < 30; i++) Assert.NotNull(grab.Take(screen, true));
            output.WriteLine($"{screen.Width} x {screen.Height}: {since.Elapsed.TotalMilliseconds / 30:0.0} ms a picture, from the graphics card: {((ScreenCopy)grab).Fast.Works}");
        }
        foreach (int fps in new[] { 30, 60 })
        {
            using var recorder = new ScreenRecorder(new AudioFinder(), () => new() { Folder = Folder(), Fps = fps });
            await recorder.Start(recorder.Screen(null), null, null, false, false);
            var take = recorder.Now!;
            await Task.Delay(3000);
            Assert.True(await recorder.End(take));
            var all = Read(take.File, out var info);
            output.WriteLine($"{info.Width} x {info.Height}, {all.Count} pictures at {fps}, {info.Length / 1e7:0.00} s, {new FileInfo(take.File).Length / 1000} kB. {take.Note}");
            Assert.InRange(info.Length / 1e7, 2.8, 3.6);
            Assert.True(all.Count > 30, $"{all.Count} pictures");
        }
    }

    /// <summary>The small pictures of the timeline are made on threads of their own, which must not go on in the next test.</summary>
    internal static async Task Left(MainWindow w)
    {
        w.Hide();
        foreach (var v in w.VideoWindows) v.Hide();
        foreach (var part in w.VideoWindows.Select(v => (VideoPart)v.Part).Append(w.VideoMacro)) part.Leave();
        await Task.Delay(200);
        Dispatcher.UIThread.RunJobs();
    }

    static Task Until(Func<bool> ready, string what) => Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return ready(); }, what, 10);
    static void Press(Visual within, string name)
    {
        within.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == name).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    static ScreenRecorder Make(FakeEyes eyes, IAudioFinder? audio, ScreenSettings how)
    {
        ScreenRecorder.OtherEyes = eyes;
        try { return new(audio, () => how); }
        finally { ScreenRecorder.OtherEyes = null; }
    }

    static List<(long Time, SKColor Middle)> Read(string file, out VideoInfo info)
    {
        using var r = VideoIo.Open(file);
        info = r.Info;
        List<(long, SKColor)> all = [];
        SKBitmap? b = null;
        while (r.Read(ref b, out long at)) all.Add((at, b!.GetPixel(b.Width / 2, b.Height / 2)));
        b?.Dispose();
        return all;
    }

    [Fact]
    public void Sounds_of_two_devices_are_added_at_their_own_times()
    {
        var mix = new SoundMix(2);
        float[] half = [.. Enumerable.Repeat(0.25f, 960 * 2)];
        mix.Add(0, half, 960);
        mix.Add(1, half, 1920);
        // A little late is the same sound going on, and much later is a gap.
        mix.Add(0, half, 1920 + 400);
        mix.Add(0, half, 48000);
        var (a, at) = mix.Take(1920);
        Assert.Equal((0, 1920 * 2), (at, a.Length));
        Assert.Equal((8192, 16384), ((int)a[100], (int)a[2000]));
        (a, at) = mix.Take(48000);
        Assert.Equal(1920, at);
        Assert.Equal((0, 0, 8192), ((int)a[10], (int)a[^(961 * 2)], (int)a[^1]));
    }

    [Fact]
    public async Task The_screen_is_recorded_with_its_sound_and_a_pause()
    {
        if (!FakeVideo.Ready()) return;
        string folder = Folder();
        var (eyes, sound) = (new FakeEyes(), new SteadyTone());
        using var recorder = Make(eyes, sound, new() { Microphone = true, MicrophoneName = "Mic", Height = 0, Fps = 30, Folder = folder });
        ScreenTake? saved = null;
        recorder.Saved += t => saved = t;
        await recorder.Start(recorder.Screen(null), null, null, false, false);
        var take = recorder.Now!;
        Assert.Equal([new AudioSource("", true), new("Mic")], sound.Opened);
        await Task.Delay(1000);
        recorder.SetPaused(take, true);
        eyes.Color = 0xFF10C030;
        await Task.Delay(700);
        recorder.SetPaused(take, false);
        await Task.Delay(1000);
        Assert.True(await recorder.End(take));
        Assert.Equal((take, null), (saved, recorder.Now));
        var all = Read(take.File, out var info);
        Assert.Equal((640, 360, true), (info.Width, info.Height, info.HasSound));
        // The pause is not in it.
        Assert.InRange(info.Length / (double)VideoDoc.Second, 1.9, 2.5);
        Near(new(0x20, 0x40, 0xD0), all.First(p => p.Time > VideoDoc.Second / 2).Middle, "before the pause", 8);
        Near(new(0x10, 0xC0, 0x30), all[^1].Middle, "after the pause", 8);
        Assert.InRange(all.First(p => p.Middle.Green > 120).Time / (double)VideoDoc.Second, 0.9, 1.3);
        // Two tones together, without holes.
        var heard = SoundFiles.Load(take.File);
        Assert.InRange(heard.Length / (double)heard.Rate, 1.8, 2.6);
        for (double t = 0.3; t < 0.8; t += 0.05) Assert.InRange(heard.Channels[0].AsSpan((int)(t * heard.Rate), heard.Rate / 50).ToArray().Max(), 0.2f, 0.6f);
    }

    [Fact]
    public async Task Windows_screens_and_areas_are_found_and_problems_are_told()
    {
        if (!FakeVideo.Ready()) return;
        string folder = Folder();
        var eyes = new FakeEyes();
        using var recorder = Make(eyes, new SteadyTone { Missing = "Mic" }, new() { Microphone = true, MicrophoneName = "Mic", ComputerSound = false, Folder = folder });
        Assert.Equal(new(0, 0, 640, 360), recorder.Screen(null).Area);
        eyes.At = (900, 100);
        Assert.Equal(new(640, 0, 800, 600), recorder.Screen(null).Area);
        Assert.Equal(new(0, 0, 1440, 600), recorder.Screen(0).Area);
        Assert.Throws<InvalidOperationException>(() => recorder.Screen(3));
        Assert.Equal(new SKSizeI(1920, 1080), ScreenRecorder.SizeOf(new(0, 0, 3840, 2160), 1080));
        Assert.Equal(new SKSizeI(1080, 1920), ScreenRecorder.SizeOf(new(0, 0, 1440, 2560), 1080));
        Assert.Equal(new SKSizeI(4096, 1152), ScreenRecorder.SizeOf(new(0, 0, 5120, 1440), 0));

        // The window moves, and is then minimized for a moment.
        var step = new MacroStep { Kind = StepKind.RecordScreen, Area = SearchArea.Window };
        Assert.Null(await recorder.Do(step, null, default));
        var take = recorder.Now!;
        Assert.Equal(("\"My game\"", new Area(100, 50, 320, 240)), (take.Place.Name, take.Place.Area));
        Assert.Contains("Mic is not connected.", take.Note);
        await Task.Delay(300);
        eyes.Window = new(200, 60, 200, 100);
        await Task.Delay(300);
        eyes.Window = null;
        await Task.Delay(200);
        string? file = await recorder.Do(step, null, default);
        Assert.Equal(take.File, file);
        Assert.Equal([new(100, 50, 320, 240), new(200, 60, 200, 100)], eyes.Seen);
        Read(file!, out var info);
        Assert.Equal((320, 240, false), (info.Width, info.Height, info.HasSound));

        var small = await Assert.ThrowsAsync<InvalidOperationException>(() => recorder.Do(new() { Area = SearchArea.Region, Region = [0, 0, 20, 20] }, null, default));
        Assert.Contains("too small", small.Message);
        eyes.Broken = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => recorder.Do(new() { Area = SearchArea.Screen }, null, default));
        Assert.Null(recorder.Now);
        Assert.Single(Directory.GetFiles(folder));
        // It ends in the middle, and what was recorded before is not lost without a word.
        eyes.Broken = false;
        string? why = null;
        recorder.Failed += (_, text) => why = text;
        await recorder.Do(new() { Area = SearchArea.Screen }, null, default);
        eyes.Broken = true;
        await Until(() => why != null, "the problem");
        Assert.Equal("The screen is gone.", why);
    }

    [AvaloniaFact]
    public async Task A_macro_and_VideoMacro_record_the_screen()
    {
        if (!FakeVideo.Ready()) return;
        string folder = Folder();
        File.Delete(Paths.Config);
        ScreenRecorder.OtherEyes = new FakeEyes();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: new SteadyTone(), desktop: new FakeDesktop());
        ScreenRecorder.OtherEyes = null;
        model.Config.ScreenRecording.Folder = folder;
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        ScreenBar? bar = null;
        ScreenBar.Watch(model.ScreenRecorder, b => { bar = b; b.Closed += (_, _) => bar = null; });
        var recorder = model.ScreenRecorder!;
        model.Test(new() { Steps = [new() { Kind = StepKind.RecordScreen, Turn = Turn.On, Area = SearchArea.Screen }, new() { Kind = StepKind.Wait, Ms = 500 }, new() { Kind = StepKind.RecordScreen, Turn = Turn.Off, Variable = "video_file" }] });
        await Until(() => bar != null, "the bar");
        Shot(bar!, "320-screen-bar");
        await Until(() => model.Variables.Get("video_file") is { Length: > 0 }, "the file");
        Assert.True(File.Exists(model.Variables.Get("video_file")));
        await Until(() => bar == null, "the end of the bar");
        Assert.Empty(w.VideoWindows);

        // From VideoMacro it opens there.
        OpenPart(w, "VideoMacro");
        var part = w.VideoMacro;
        part.AskWith = d => { d.Show(); Dispatcher.UIThread.RunJobs(); Shot(d, "321-screen-window"); d.Close(); return Task.FromResult(true); };
        Choose(part, "Record the screen…");
        await Until(() => bar != null, "the bar again");
        Assert.Equal(WindowState.Minimized, w.WindowState);
        await Task.Delay(400);
        recorder.SetPaused(recorder.Now!, true);
        await Task.Delay(300);
        Dispatcher.UIThread.RunJobs();
        Press(bar!, "Stop the screen recording");
        await Until(() => part.Doc is { IsEmpty: false } && !part.Busy, "the video");
        Assert.NotEqual(WindowState.Minimized, w.WindowState);
        Assert.Equal((640, 360), (part.Doc!.Width, part.Doc.Height));
        await Task.Delay(700);
        Shot(w, "322-screen-recorded");

        // A button that opens it.
        await recorder.Do(new() { Kind = StepKind.RecordScreen }, null, default);
        await Task.Delay(300);
        await recorder.Do(new() { Kind = StepKind.RecordScreen, Shot = ShotAfter.SaveAndOpen }, null, default);
        await Until(() => w.VideoWindows is [{ Part: VideoPart { Doc.IsEmpty: false, Busy: false } }], "a window of its own");
        await Left(w);
    }

    [AvaloniaFact]
    public void The_step_tells_what_it_records()
    {
        ScreenRecorder.OtherEyes = new FakeEyes();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: new FakeDesktop());
        ScreenRecorder.OtherEyes = null;
        var step = new MacroStep { Kind = StepKind.RecordScreen, Turn = Turn.On, Area = SearchArea.Screen };
        var d = new StepDialog(model, step, "Record the screen", []);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        Shot(d, "323-screen-step");
        Assert.Equal("Record the whole screen", MacroText.Describe(d.Step));
        d.Close();
        (step.Count, step.To) = (2, "D:\\Videos");
        Assert.Equal(("Record screen 2", "saves to D:\\Videos"), (MacroText.Describe(step), MacroText.Details(step)));
        var end = new MacroStep { Kind = StepKind.RecordScreen, Turn = Turn.Off, Shot = ShotAfter.SaveAndOpen };
        Assert.Equal(("Stop recording the screen", "opens VideoMacro"), (MacroText.Describe(end), MacroText.Details(end)));
        d = new StepDialog(model, end, "Record the screen", []);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        Shot(d, "324-screen-step-stop");
        d.Close();
    }
}
