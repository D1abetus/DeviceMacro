using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.App.Images;
using DeviceMacro.App.Videos;
using DeviceMacro.Core;
using SkiaSharp;
using static DeviceMacro.Tests.ImageMacroTests;
using static DeviceMacro.Tests.UiTests;

namespace DeviceMacro.Tests;

/// <summary>VideoMacro: what can be done to a project, how it is drawn and heard, and the finished video.</summary>
public class VideoMacroTests
{
    const long S = VideoDoc.Second;
    static readonly SKColor Red = new(220, 40, 40), Green = new(40, 200, 60), Blue = new(40, 60, 220);
    static string Folder() => Directory.CreateTempSubdirectory("videomacro").FullName;

    static TimeClip Clip(string id, double seconds, ClipKind kind = ClipKind.Video, double from = 0, double start = 0) =>
        new() { Id = id, Name = id, Kind = kind, FileLength = 60 * S, From = (long)(from * S), Length = (long)(seconds * S), Start = (long)(start * S), HasSound = true, FileWidth = 160, FileHeight = 90 };
    static VideoDoc Three() => new() { Main = [Clip("a", 4), Clip("b", 6, from: 10), Clip("c", 5)], Width = 160, Height = 90 };
    static string Order(VideoDoc d) => string.Join(" ", d.Places().Select(p => $"{p.Clip.Name}{p.Start / (double)S:0.##}-{p.End / (double)S:0.##}"));

    static void Near(SKColor wanted, SKColor got, string what = "", int off = 26) => Assert.True(Math.Abs(wanted.Red - got.Red) <= off && Math.Abs(wanted.Green - got.Green) <= off && Math.Abs(wanted.Blue - got.Blue) <= off, $"{what}: {got} and not {wanted}");

    [Fact]
    public void Pieces_are_split_trimmed_and_moved()
    {
        var d = Three();
        Assert.Equal("a0-4 b4-10 c10-15", Order(d));
        var cut = d.Split(6 * S);
        Assert.Equal("a0-4 b4-6 b6-10 c10-15", Order(cut));
        Assert.Equal([10, 12], cut.Main.Where(c => c.Name == "b").Select(c => c.From / S));
        Assert.Throws<InvalidOperationException>(() => d.Split(4 * S));
        Assert.Equal("a0-4 b4-9 c9-14", Order(d.TrimStart("b", S)));
        Assert.Equal(11 * S, d.TrimStart("b", S).Find("b")!.From);
        // No more than the file has before it.
        Assert.Equal(0, d.TrimStart("b", -100 * S).Find("b")!.From);
        Assert.Equal(60 * S, d.TrimEnd("b", 100 * S).Find("b") is var b ? b!.From + b.Length : 0);
        Assert.Equal(VideoDoc.Shortest, d.TrimEnd("b", -100 * S).Find("b")!.Duration);
        Assert.Equal("b0-6 a6-10 c10-15", Order(d.MoveMain("a", 1)));
        Assert.Equal("a0-4 b4-7 c7-12", Order(d.SetSpeed("b", 2)));
        // The old one never changes.
        Assert.Equal("a0-4 b4-10 c10-15", Order(d));

        // Two that fade are on top of each other for a while.
        var fade = d.Change(["b"], c => c with { Passage = Passage.Fade, PassageLength = S });
        Assert.Equal("a0-4 b3-9 c9-14", Order(fade));
        Assert.Equal(14 * S, fade.Length);

        // A quick one is cut at the right place of its file.
        var quick = d.SetSpeed("b", 2).Split(5 * S);
        Assert.Equal((12 * S, 4 * S), quick.Main.Last(c => c.Name == "b") is var q ? (q.From, q.Length) : default);
    }

    [Fact]
    public void Layers_and_sounds_follow_the_piece_under_them()
    {
        var d = Three();
        d = d.AddLayer(Clip("text", 2, ClipKind.Text, start: 5)).AddSound(Clip("music", 15, ClipKind.Sound)).AddSound(Clip("clap", 1, ClipKind.Sound, start: 11));
        // They overlap, so the other one has a row of its own.
        Assert.Equal([0, 1], d.Sounds.Select(c => c.Row));
        long At(VideoDoc x, string id) => x.Find(id)!.Start / S;
        var gone = VideoEdit.Follow(d, d.Remove(["a"]));
        Assert.Equal((1, 0, 7), (At(gone, "text"), At(gone, "music"), At(gone, "clap")));
        var moved = VideoEdit.Follow(d, d.MoveMain("b", 2));
        Assert.Equal((10, 5), (At(moved, "text"), At(moved, "clap")));
        // The speed changes also how far into the piece it is.
        Assert.Equal(6, At(VideoEdit.Follow(d, d.TrimEnd("a", S)), "text"));

        // A moved one never lands on another.
        var on = d.MoveFree("clap", 3 * S, 0);
        Assert.Equal((3, 1), (At(on, "clap"), on.Find("clap")!.Row));
        var apart = d.TakeSound("a");
        Assert.True(apart.Find("a")!.Muted);
        Assert.Equal(4 * S, apart.Sounds[^1].Duration);
        Assert.Throws<InvalidOperationException>(() => apart.TakeSound("a"));
        var up = d.ToLayer("c");
        Assert.Equal(("a0-4 b4-10", 10), (Order(up), At(up, "c")));
        Assert.Equal("a0-4 b4-10 c10-15", Order(up.ToMain("c")));

        var still = Three().Freeze(6 * S, Clip("still", 2) with { Still = true, From = 12 * S });
        Assert.Equal("a0-4 b4-6 still6-8 b8-12 c12-17", Order(still));
        Assert.False(still.Find("still")!.IsHeard);
        Assert.Equal(12 * S, still.Find("still")!.InFile(6 * S, 7 * S));
    }

    [Fact]
    public void A_project_is_saved_and_found_after_its_folder_has_moved()
    {
        string root = Folder(), old = Path.Combine(root, "old"), now = Path.Combine(root, "new");
        Directory.CreateDirectory(Path.Combine(old, "clips"));
        string video = Path.Combine(old, "clips", "a.mp4");
        File.WriteAllText(video, "x");
        var d = new VideoDoc { Width = 1080, Height = 1920, Fps = 60, Main = [Clip("a", 4) with { File = video, Passage = Passage.Wipe, Look = ColorLook.Warm }], Layers = [Clip("t", 2, ClipKind.Text) with { Text = "Hei ä\n2", Box = "#112233" }] };
        string file = Path.Combine(old, "my.videomacro");
        VideoProjects.Save(d, file);
        var same = VideoProjects.Open(file);
        Assert.Equal((d.Main[0], d.Layers[0], d.Width, d.Fps), (same.Main[0], same.Layers[0], same.Width, same.Fps));
        Directory.Move(old, now);
        Assert.Equal(Path.Combine(now, "clips", "a.mp4"), VideoProjects.Open(Path.Combine(now, "my.videomacro")).Main[0].File);
        File.WriteAllText(file = Path.Combine(now, "bad.videomacro"), "{ not");
        Assert.Contains("damaged", Assert.Throws<InvalidOperationException>(() => VideoProjects.Open(file)).Message);
        File.WriteAllText(file, """{ "Version": 1, "Doc": { "Width": 3, "Fps": 0, "Main": [ null, { "Kind": "Text", "Length": 5 }, { "Kind": "Color", "Length": 50000000, "Speed": 99, "Color": null } ], "Sounds": null } }""");
        var odd = VideoProjects.Open(file);
        Assert.Equal((16, 1, 1, 4.0, "#FFFFFF"), (odd.Width, odd.Fps, odd.Main.Count, odd.Main[0].Speed, odd.Main[0].Color));
        Assert.Empty(odd.Sounds);
    }

    static SKColor[] Draw(VideoDoc d, double seconds, params (double X, double Y)[] at)
    {
        using var frames = new VideoFrames(640);
        using var b = new SKBitmap(new SKImageInfo(320, 180, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var c = new SKCanvas(b);
        VideoPaint.Draw(c, new(320, 180), d, (long)(seconds * S), frames);
        c.Flush();
        return [.. at.Select(p => b.GetPixel((int)(p.X * 319), (int)(p.Y * 179)))];
    }

    [Fact]
    public void Everything_is_drawn_in_its_place()
    {
        static TimeClip Of(string color, double seconds, double start = 0) => new() { Kind = ClipKind.Color, Color = color, Length = (long)(seconds * S), Start = (long)(start * S) };
        var d = new VideoDoc { Main = [Of("#DC2828", 2), Of("#283CDC", 2) with { Passage = Passage.Fade, PassageLength = S }], Back = "#101010" };
        (double, double) middle = (0.5, 0.5);
        Near(Red, Draw(d, 0.5, middle)[0], "the first");
        Near(new(130, 50, 130), Draw(d, 1.5, middle)[0], "the middle of the fade");
        Near(Blue, Draw(d, 2.5, middle)[0], "the second");
        foreach (var how in Enum.GetValues<Passage>())
        {
            var x = d.Change([d.Main[1].Id], c => c with { Passage = how });
            Near(Red, Draw(x, 0.9, middle)[0], $"before {how}");
            Near(Blue, Draw(x, how == Passage.None ? 2.1 : 2.05, middle)[0], $"after {how}", 40);
        }
        Near(SKColors.Black, Draw(d.Change([d.Main[1].Id], c => c with { Passage = Passage.Black }), 1.5, middle)[0], "through black", 40);
        // A layer is on top in its own place, size and time.
        var over = d.AddLayer(Of("#28C83C", 1, 0) with { Size = 0.25, X = 0.25, Y = 0.25 });
        var got = Draw(over, 0.5, (0.25, 0.25), (0.75, 0.75));
        Near(Green, got[0], "the layer");
        Near(Red, got[1], "beside the layer");
        Near(Red, Draw(over, 0.999, (0.75, 0.25))[0], "after the layer");
        // Half of it shows through.
        Near(new(130, 120, 50), Draw(over.Change([over.Layers[0].Id], c => c with { Opacity = 50 }), 0.5, (0.25, 0.25))[0], "half");
        // Letters cover a part of their box, and the box has its color.
        var text = d.AddLayer(new() { Kind = ClipKind.Text, Text = "MMMM", FontSize = 300, Bold = true, Length = S, Box = "#28C83C" });
        var row = Draw(text, 0.5, [.. Enumerable.Range(0, 100).Select(i => (0.2 + i * 0.006, 0.5))]);
        Assert.InRange(row.Count(c => c.Red > 230 && c.Green > 230 && c.Blue > 230), 10, 90);
        Assert.Contains(row, c => c.Green > 180 && c.Red < 70);
        // A gray look takes the colors away.
        var gray = Draw(d.Change([d.Main[0].Id], c => c with { Kind = ClipKind.Color, Look = ColorLook.BlackWhite }), 0.5, middle)[0];
        Assert.True(gray == Draw(d, 0.5, middle)[0] || gray.Red == gray.Blue);
        Near(new(16, 16, 16), Draw(new() { Back = "#101010", Layers = [Of("#DC2828", 1, 3)] }, 1, middle)[0], "nothing there");
    }

    [Fact]
    public async Task A_finished_video_has_what_was_on_the_timeline()
    {
        if (!FakeVideo.Ready()) return;
        string folder = Folder(), a = FakeVideo.Make(Path.Combine(folder, "a.mp4"), 320, 180, [Red, Green, Blue]);
        var clip = await Task.Run(() => VideoExport.Look(a));
        Assert.Equal((ClipKind.Video, 320, 180, true), (clip.Kind, clip.FileWidth, clip.FileHeight, clip.HasSound));
        Assert.InRange(clip.FileLength / (double)S, 2.9, 3.15);
        Assert.InRange(clip.FileFps, 29.9, 30.1);

        // Green and blue come first and red after them, twice as fast. A layer is on the last second.
        var d = new VideoDoc { Width = 320, Height = 180, Fps = 30, Main = [clip with { Id = "1", From = S, Length = 2 * S }, clip with { Id = "2", Length = S, Speed = 2, Muted = true }] };
        d = d.AddLayer(new() { Kind = ClipKind.Color, Color = "#FFFFFF", Size = 0.3, X = 0.2, Y = 0.5, Start = S, Length = S });
        using var shelf = new SoundShelf();
        string file = Path.Combine(folder, "made.mp4");
        File.WriteAllText(file, "old");
        List<double> parts = [];
        await Task.Run(() => VideoExport.Make(d, file, new(180, 30, VideoQuality.Best), shelf, p => parts.Add(p.Part), default));
        Assert.Equal((1.0, true), (parts[^1], parts.SequenceEqual(parts.Order())));
        Assert.Equal(["a.mp4", "made.mp4"], Directory.GetFiles(folder).Select(Path.GetFileName).Order());

        using (var made = new VideoFeed(file, 320))
        {
            Assert.Equal((320, 180, true), (made.Info.Width, made.Info.Height, made.Info.HasSound));
            Assert.InRange(made.Info.Length / (double)S, 2.4, 2.65);
            SKColor At(double t, double x) => made.At((long)(t * S))!.GetPixel((int)(x * 319), 90);
            Near(Green, At(0.5, 0.8), "green");
            Near(Blue, At(1.5, 0.8), "blue");
            Near(SKColors.White, At(1.5, 0.2), "the layer");
            Near(Red, At(2.3, 0.8), "red");
            Near(Green, At(0.9, 0.2), "back again");
        }
        // The muted piece at the end is silent.
        var sound = await Task.Run(() => VideoExport.Look(file));
        var heard = new float[9600];
        double Loud(double at)
        {
            shelf.Mix(new() { Main = [sound] }, SoundShelf.Samples((long)(at * S)), heard, true);
            return heard.Max(Math.Abs);
        }
        await Task.Run(() =>
        {
            Assert.InRange(Loud(0.5), 0.15, 0.35);
            Assert.InRange(Loud(2.25), 0, 0.03);
        });

        // Cancelled, it leaves nothing behind and the old one as it was.
        long size = new FileInfo(file).Length;
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Run(() => VideoExport.Make(d, file, new(180, 30, VideoQuality.Good), shelf, _ => stop.Cancel(), stop.Token)));
        Assert.Equal(size, new FileInfo(file).Length);
        Assert.Equal(2, Directory.GetFiles(folder).Length);

        // Only the sound.
        string wav = Path.Combine(folder, "made.wav");
        await Task.Run(() => VideoExport.MakeSound(d, wav, shelf, default));
        Assert.InRange(VideoExport.Look(wav).FileLength / (double)S, 2.49, 2.51);
        // Another size, a part, and without sound.
        string small = Path.Combine(folder, "small.mp4");
        await Task.Run(() => VideoExport.Make(d.Change(["1"], c => c with { Muted = true }), small, new(90, 25, VideoQuality.Small, true, S, 2 * S), shelf, _ => { }, default));
        using var half = new VideoFeed(small, 320);
        Assert.Equal((160, 90, false), (half.Info.Width, half.Info.Height, half.Info.HasSound));
        Assert.InRange(half.Info.Length / (double)S, 0.95, 1.1);
        Near(Blue, half.At(S / 2)!.GetPixel(140, 45), "the part");
    }

    [Fact]
    public void A_video_of_a_phone_stands_upright()
    {
        if (!FakeVideo.Ready()) return;
        string file = Path.Combine(AppContext.BaseDirectory, "Assets", "standing.mp4");
        using var v = new VideoFeed(file, 1000);
        var b = v.At(0)!;
        Assert.Equal((48, 128, 48, 128), (v.Info.Width, v.Info.Height, b.Width, b.Height));
        Near(new(0, 0, 254), b.GetPixel(24, 20), "the upper half", 40);
        Near(new(254, 0, 0), b.GetPixel(24, 110), "the lower half", 40);
        Assert.False(v.Info.HasSound);
    }

    [Fact]
    public void Diagnose()
    {
        if (!OperatingSystem.IsWindows()) return;
#pragma warning disable CA1416
        var all = new System.Text.StringBuilder();
        string folder = Folder();
        foreach (var (w, h) in new[] { (320, 180), (1280, 720) })
        {
            string f = FakeVideo.Make(Path.Combine(folder, $"{h}.mp4"), w, h, [Green], 10, false);
            using var v = new WindowsVideoReader(f, 4000);
            SKBitmap? b = null;
            v.Read(ref b, out _);
            all.AppendLine($"DIAG {h}: {v.Tell()} got {b!.GetPixel(w / 2, h / 2)}");
            all.AppendLine($"FILE {h} {Convert.ToBase64String(File.ReadAllBytes(f))} END");
        }
        using (var v = new WindowsVideoReader(Path.Combine(AppContext.BaseDirectory, "Assets", "standing.mp4"), 4000))
        {
            SKBitmap? b = null;
            v.Read(ref b, out _);
            all.AppendLine($"DIAG standing: {v.Tell()} got {b!.Width}x{b.Height} {b.GetPixel(24, 20)} {b.GetPixel(24, 110)}");
        }
        Assert.Fail(all.ToString());
    }

    [Fact]
    public void A_file_that_is_no_video_tells_why()
    {
        if (!FakeVideo.Ready()) return;
        string file = Path.Combine(Folder(), "bad.mp4");
        File.WriteAllText(file, "this is not a video");
        Assert.StartsWith("bad.mp4", Assert.Throws<InvalidOperationException>(() => VideoExport.Look(file)).Message);
        Assert.Contains("not found", Assert.Throws<InvalidOperationException>(() => VideoExport.Look(file + "x.mp4")).Message);
    }

    // --- the window --------------------------------------------------------------------

    sealed class Speaker : IVideoSpeaker
    {
        readonly CancellationTokenSource _stop = new();
        public static float Loudest;
        public void Start(Action<Span<float>> fill) => _ = Task.Run(async () =>
        {
            var part = new float[1920];
            while (!_stop.IsCancellationRequested)
            {
                fill(part);
                Loudest = Math.Max(Loudest, part.Max());
                await Task.Delay(20);
            }
        });
        public void Dispose() => _stop.Cancel();
    }

    static (AppModel, MainWindow, VideoPart) OpenVideos()
    {
        File.Delete(Paths.Config);
        var model = new AppModel(new FakeKeyboard(), new FakeInput());
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        OpenPart(w, "VideoMacro");
        w.VideoMacro.MakeSpeaker = () => new Speaker();
        return (model, w, w.VideoMacro);
    }

    static IEnumerable<MenuItem> Lines(ItemsControl of) => of.Items.OfType<MenuItem>().SelectMany(i => Lines(i).Prepend(i));
    static void Choose(VideoPart part, string name)
    {
        var item = Lines(part.GetVisualDescendants().OfType<Menu>().First()).First(i => i.Header as string == name);
        Assert.True(item.IsEnabled, name);
        item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }
    static void Key(Window w, PhysicalKey key, RawInputModifiers with = RawInputModifiers.None)
    {
        w.KeyPressQwerty(key, with);
        w.KeyReleaseQwerty(key, with);
        Dispatcher.UIThread.RunJobs();
    }
    static T Called<T>(Visual w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().First(c => AutomationProperties.GetName(c) == name && c.IsEffectivelyVisible);
    static Point On(Control c, Window w, double x, double y) => c.TranslatePoint(new(x, y), w)!.Value;

    /// <summary>A little film: a sun goes over the hills.</summary>
    static void Film(SKCanvas c, double t)
    {
        using var scene = Scene(640, 360);
        c.DrawBitmap(scene, 0, 0);
        using var p = new SKPaint { IsAntialias = true, Color = new(0xFF, 0xF3, 0xC4) };
        c.DrawCircle((float)(60 + t * 120), 70, 26, p);
    }

    [AvaloniaFact]
    public async Task A_video_is_edited_from_the_files_to_the_finished_one()
    {
        if (!FakeVideo.Ready()) return;
        string folder = Folder();
        var (a, b) = await Task.Run(() => (FakeVideo.Make(Path.Combine(folder, "Holiday.mp4"), 640, 360, [Red, Red, Red, Red], 25, true, Film), FakeVideo.Make(Path.Combine(folder, "Colors.mp4"), 320, 180, [Red, Green, Blue])));
        string music = Path.Combine(folder, "Music.wav");
        SoundFiles.Save(new([[.. Enumerable.Range(0, 48000 * 7).Select(i => (float)(0.4 * Math.Sin(i * 0.03) * (0.4 + 0.6 * Math.Abs(Math.Sin(i / 9000.0)))))]], 48000), music);
        string picture = Path.Combine(folder, "Logo.png");
        File.WriteAllBytes(picture, ImageFiles.Encode(Scene(300, 300), ".png"));

        var (model, w, part) = OpenVideos();
        using var _ = model;
        Shot(w, "300-video-empty");
        Assert.False(Named(w, "Export video").IsEffectivelyEnabled);
        await part.Add([a, b, music]);
        Assert.Equal("", part.Told);
        // The first video tells the shape of the project.
        Assert.Equal((640, 360, 25), (part.Doc!.Width, part.Doc.Height, part.Doc.Fps));
        Assert.Equal((2, 0, 1), (part.Doc.Main.Count, part.Doc.Layers.Count, part.Doc.Sounds.Count));
        var line = part.Line;
        Assert.Equal(3, line.Chosen_.Count);

        // The line goes where the mouse clicks, and S cuts there.
        var at = line.RectOf(part.Doc.Main[0].Id)!.Value;
        void Point_(long time) => Pull(w, On(line, w, line.XOf(time), 10), On(line, w, line.XOf(time) + 0.5, 10));
        Point_(2 * S);
        Assert.InRange(part.Time / (double)S, 1.9, 2.1);
        Key(w, PhysicalKey.Escape);
        Assert.Empty(line.Chosen_);
        Key(w, PhysicalKey.S);
        Assert.Equal(3, part.Doc.Main.Count);
        Key(w, PhysicalKey.ArrowRight);
        Assert.Equal(part.Doc.TimeOf(part.Doc.FrameAt(part.Time)), part.Time);
        Key(w, PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(2, part.Doc.Main.Count);
        Key(w, PhysicalKey.Y, RawInputModifiers.Control);
        Assert.Equal(3, part.Doc.Main.Count);

        // A text, and it is written in its field.
        Press(w, "Text");
        await Until(() => w.FocusManager!.GetFocusedElement() is TextBox, "the field of the text");
        var box = Called<TextBox>(w, "Text");
        box.Text = "Kesä 2026";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Kesä 2026", part.Doc.Layers[0].Text);
        Assert.Equal(box, w.FocusManager!.GetFocusedElement());
        // Letters are written and not shortcuts.
        int pieces = part.Doc.Main.Count;
        Key(w, PhysicalKey.S);
        Assert.Equal(pieces, part.Doc.Main.Count);
        Press(w, "Yellow");
        Key(w, PhysicalKey.Escape);

        // It is dragged in the picture.
        await Until(() => part.View.GetVisualRoot() != null, "the view");
        var place = part.View.Place;
        var was = part.Doc.Layers[0];
        Pull(w, On(part.View, w, place.X + was.X * place.Width, place.Y + was.Y * place.Height), On(part.View, w, place.X + 0.3 * place.Width, place.Y + 0.25 * place.Height));
        Assert.InRange(part.Doc.Layers[0].X, 0.27, 0.33);
        Assert.InRange(part.Doc.Layers[0].Y, 0.22, 0.28);

        // An image over the video.
        await part.Add([picture], (0, false, 1));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, part.Doc.Layers.Count);
        var logo = part.Doc.Layers[1];
        Assert.Equal((1, 0), (logo.Row, logo.Start));
        Press(w, "Place and shape");
        Called<NumericUpDown>(w, "Opacity").Value = 80;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(80, part.Doc.Find(logo.Id)!.Opacity);
        // A corner makes it smaller.
        double half = place.Height / 2;
        Pull(w, On(part.View, w, place.Center.X - half, place.Center.Y - half), On(part.View, w, place.Center.X - half * 0.4, place.Center.Y - half * 0.4));
        Assert.InRange(part.Doc.Find(logo.Id)!.Size, 0.35, 0.45);
        place = part.View.Place;
        Pull(w, On(part.View, w, place.Center.X, place.Center.Y), On(part.View, w, place.Right - 70, place.Bottom - 60));

        // The end of a piece is dragged, and what comes after follows.
        line.ShowAll();
        var last = part.Doc.Places()[^1];
        long before = part.Doc.Length;
        var r = line.RectOf(last.Clip.Id)!.Value;
        Pull(w, On(line, w, r.Right - 3, r.Center.Y), On(line, w, r.Right - 60, r.Center.Y));
        Assert.True(part.Doc.Find(last.Clip.Id)!.Duration < last.Clip.Duration);
        Assert.Equal([last.Clip.Id], line.Chosen_);
        // The last piece of the main row goes to the beginning.
        r = line.RectOf(last.Clip.Id)!.Value;
        Pull(w, On(line, w, r.Center.X, r.Center.Y), On(line, w, 30, r.Center.Y), default, "301-video-moving");
        Assert.Equal(last.Clip.Id, part.Doc.Main[0].Id);
        Choose(part, "Undo: Move");
        Assert.Equal(last.Clip.Id, part.Doc.Main[^1].Id);

        // The sign between two opens the choices.
        r = line.RectOf(part.Doc.Main[1].Id)!.Value;
        Pull(w, On(line, w, r.Left, r.Center.Y), On(line, w, r.Left, r.Center.Y));
        var how = Called<ComboBox>(Root(w), "Transition");
        how.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((Passage.Fade, S / 2), (part.Doc.Main[1].Passage, part.Doc.Main[1].PassageLength));
        Shot(w, "302-video-between");
        Key(w, PhysicalKey.Escape);
        Dispatcher.UIThread.RunJobs();

        // It plays with sound, and stops where it was stopped.
        Key(w, PhysicalKey.Home);
        Speaker.Loudest = 0;
        Key(w, PhysicalKey.Space);
        Assert.True(part.IsPlaying);
        await Until(() => part.Time > S / 2 && Speaker.Loudest > 0.05f, "the sound and the line");
        Key(w, PhysicalKey.Space);
        Assert.False(part.IsPlaying);
        long stopped = part.Time;
        await Task.Delay(100);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(stopped, part.Time);

        line.Choose(part.Doc.Layers[0].Id);
        Point_(S);
        await Task.Delay(800);
        Shot(w, "303-video-text");
        line.Choose(part.Doc.Main[0].Id);
        Dispatcher.UIThread.RunJobs();
        Press(w, "Colors");
        Called<ComboBox>(w, "Look").SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(ColorLook.Vivid, part.Doc.Main[0].Look);
        await Task.Delay(500);
        Shot(w, "304-video-piece");
        Press(w, "Colors");

        // Saved, closed and opened again.
        Assert.False(part.AllSaved);
        string project = Path.Combine(folder, "Trip.videomacro");
        part.AskPlace = o => Task.FromResult<string?>(project);
        Key(w, PhysicalKey.S, RawInputModifiers.Control);
        await Until(() => part.AllSaved, "the save");
        int all = part.Doc.All.Count();
        Press(w, "Close Trip.videomacro");
        Assert.Equal(0, part.Tabs);
        await part.OpenProject(project);
        Assert.Equal((1, all), (part.Tabs, part.Doc!.All.Count()));
        Assert.Contains(model.Config.Recent, x => x.Kind == RecentKind.Video && x.Id == project);

        // The finished video.
        string made = Path.Combine(folder, "Trip.mp4");
        part.AskPlace = o => Task.FromResult<string?>(made);
        part.AskWith = async window =>
        {
            window.Show(w);
            Shot(window, "305-video-export");
            window.Close();
            await Task.Yield();
            return true;
        };
        Key(w, PhysicalKey.E, RawInputModifiers.Control);
        await Until(() => part.Busy, "the beginning");
        Shot(w, "306-video-making");
        await Until(() => !part.Busy, "the finished video");
        Assert.StartsWith("The video is ready", part.Told);
        Assert.InRange((await Task.Run(() => VideoExport.Look(made))).FileLength / (double)S, part.Doc.Length / (double)S - 0.1, part.Doc.Length / (double)S + 0.15);
        w.Close();
    }

    static Visual Root(Window w) => w.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.OverlayLayer>().FirstOrDefault(l => l.Children.Count > 0) ?? (Visual)w;

    [AvaloniaFact]
    public async Task Tabs_windows_and_projects_that_were_left_behind()
    {
        string folder = Path.Combine(Paths.Folder, "VideoMacro");
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        VideoProjects.Save(new() { Main = [new() { Kind = ClipKind.Color, Name = "Left", Length = S }] }, Path.Combine(folder, "0-x.videomacro"));
        var (model, w, part) = OpenVideos();
        using var _ = model;
        // A project from a program that ended without asking.
        Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "VideoMacro closed before a project was saved.");
        Click(w, "Open");
        Assert.Equal(("Left", false), (part.Doc!.Main[0].Name, part.AllSaved));
        Assert.DoesNotContain(Directory.GetFiles(folder), f => f.EndsWith("0-x.videomacro"));
        Assert.Single(Directory.GetFiles(folder));

        part.AskWith = window =>
        {
            var shape = (VideoShapeWindow)window;
            shape.Show(w);
            Press(shape, "Portrait 9 : 16");
            Shot(shape, "307-video-new");
            shape.Close();
            return Task.FromResult(true);
        };
        Key(w, PhysicalKey.N, RawInputModifiers.Control);
        Assert.Equal((2, 1080, 1920), (part.Tabs, part.Doc!.Width, part.Doc.Height));
        Press(w, "Color");
        Choose(part, "Duplicate");
        Assert.Equal(2, part.Doc.Main.Count);
        Key(w, PhysicalKey.A, RawInputModifiers.Control);
        Key(w, PhysicalKey.Delete);
        Assert.True(part.Doc.IsEmpty);
        Key(w, PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(2, part.Doc.Main.Count);
        await Task.Delay(300);
        Shot(w, "308-video-standing");

        // To a window of its own, with what was done to it.
        Press(w, "Own window New video");
        Assert.Equal(1, part.Tabs);
        var own = Assert.Single(w.VideoWindows);
        var its = (VideoPart)own.Part;
        Assert.Equal((2, "New video * - VideoMacro"), (its.Doc!.Main.Count, own.Title));
        Choose(its, "Undo: Duplicate");
        Assert.Single(its.Doc.Main);

        // Closing asks, and goes on without saving.
        own.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.True(own.IsVisible);
        Click(own, "Don't save");
        await Until(() => w.VideoWindows.Count == 0, "the window closes");

        // Quitting asks too.
        bool quit = false;
        OpenPart(w, "Home");
        w.IfWorkSaved(() => quit = true);
        Dispatcher.UIThread.RunJobs();
        Assert.False(quit);
        Click(w, "Don't save");
        await Until(() => quit, "the end");
        Assert.Empty(Directory.GetFiles(folder));
    }

    [AvaloniaFact]
    public async Task A_picture_goes_to_ImageMacro()
    {
        var (model, w, part) = OpenVideos();
        using var _ = model;
        Press(w, "Color");
        Choose(part, "Open this picture in ImageMacro");
        await Until(() => w.ImageMacro.Tabs == 1, "the picture");
        Assert.Equal((1920, 1080), (w.ImageMacro.Image!.Width, w.ImageMacro.Image.Height));
    }
}
