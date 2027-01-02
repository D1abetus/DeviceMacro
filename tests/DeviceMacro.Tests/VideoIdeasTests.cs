using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.App.Videos;
using DeviceMacro.Core;
using SkiaSharp;
using static DeviceMacro.Tests.ImageMacroTests;
using static DeviceMacro.Tests.UiTests;
using static DeviceMacro.Tests.VideoMacroTests;

namespace DeviceMacro.Tests;

/// <summary>VideoMacro: movement, a color that goes away, ready exports, captions, and working together with the other parts.</summary>
public class VideoIdeasTests
{
    const long S = VideoDoc.Second;
    static readonly SKColor Red = new(220, 40, 40), Blue = new(40, 60, 220);

    [Fact]
    public void A_picture_moves_from_one_place_to_another()
    {
        var c = new TimeClip { Id = "a", Kind = ClipKind.Color, Color = "#DC2828", Length = 4 * S, X = 0.2, Size = 0.2, To = new(0.8, 0.5, 0.6, 90), Even = true };
        Assert.Equal((0.5, 0.4, 45.0), c.At(0, 2 * S) is var m ? (Math.Round(m.X, 6), Math.Round(m.Size, 6), Math.Round(m.Turn, 6)) : default);
        Assert.Equal(0.2 + 0.6 * 0.15625, (c with { Even = false }).At(0, S).X, 6);

        // Cut in two, everything goes on exactly as before.
        var d = new VideoDoc { Main = [new() { Kind = ClipKind.Color, Color = "#283CDC", Length = 9 * S }], Layers = [c with { Even = false }] };
        var cut = d.Split(S, ["a"]);
        Assert.Equal(2, cut.Layers.Count);
        foreach (long t in new[] { S / 2, S * 3 / 2, S * 3 })
        {
            var (one, two) = (d.Layers[0].At(0, t), cut.Layers.First(x => x.Start <= t && t < x.End) is var x ? x.At(x.Start, t) : null!);
            Assert.Equal((one.X, one.Size, one.Turn), (two.X, two.Size, two.Turn));
        }
        // A part of a movement can be changed by itself.
        var own = cut.Layers[1].OwnPath();
        Assert.Equal(d.Layers[0].At(0, S).X, own.X, 6);
        Assert.Equal(0.8, own.To!.X, 6);

        // What the mouse does at any moment shows exactly then, and the farther end stays.
        foreach (double at in new[] { 0, 0.3, 0.6, 0.99 })
        {
            long t = (long)(at * 4 * S);
            var put = c.Put(0, t, c.At(0, t) with { X = 0.4, Y = 0.3 });
            Assert.Equal((0.4, 0.3), (Math.Round(put.At(0, t).X, 6), Math.Round(put.At(0, t).Y, 6)));
            if (at < 0.5) Assert.Equal(c.To, put.To);
            else Assert.Equal((c.X, c.Y), (put.X, put.Y));
        }

        Near(Red, VideoMacroTests.Draw(d, 0.05, (0.2, 0.5))[0], "at the start");
        Near(Blue, VideoMacroTests.Draw(d, 0.05, (0.8, 0.5))[0], "not there yet");
        Near(Red, VideoMacroTests.Draw(d, 3.95, (0.8, 0.5))[0], "at the end");
        Near(Blue, VideoMacroTests.Draw(d, 3.95, (0.2, 0.5))[0], "gone from the start");
    }

    [Fact]
    public void A_green_background_goes_away()
    {
        string picture = Path.Combine(Folder(), "green.png");
        using (var b = new SKBitmap(320, 180))
        {
            using var c = new SKCanvas(b);
            // Lit unevenly, as they are.
            using var back = new SKPaint { Shader = SKShader.CreateLinearGradient(new(0, 0), new(320, 180), [new(20, 150, 40), new(60, 220, 90)], SKShaderTileMode.Clamp) };
            c.DrawRect(0, 0, 320, 180, back);
            foreach (var (i, color) in new SKColor[] { Red, new(220, 180, 150), SKColors.White, new(25, 25, 25), Blue }.Index())
            {
                using var fill = new SKPaint { Color = color };
                c.DrawRect(30 + i * 55, 60, 40, 60, fill);
            }
            c.Flush();
            using var to = File.Create(picture);
            b.Encode(to, SKEncodedImageFormat.Png, 100);
            var guess = ColorKey.Guess(b);
            Assert.True(guess.Green > guess.Red + 60 && guess.Green > guess.Blue + 60, $"{guess}");
        }
        var piece = VideoExport.Look(picture) with { Key = "#28B941" };
        var d = new VideoDoc { Main = [new() { Kind = ClipKind.Color, Color = "#FF00FF", Length = 5 * S }], Layers = [piece] };
        var got = VideoMacroTests.Draw(d, 1, (0.02, 0.05), (0.98, 0.95), (50 / 320.0, 0.5), (105 / 320.0, 0.5), (160 / 320.0, 0.5), (215 / 320.0, 0.5), (270 / 320.0, 0.5));
        Near(new(255, 0, 255), got[0], "the dark corner");
        Near(new(255, 0, 255), got[1], "the light corner");
        foreach (var (i, color) in new SKColor[] { Red, new(220, 180, 150), SKColors.White, new(25, 25, 25), Blue }.Index()) Near(color, got[i + 2], $"what is in front, {i}");
        Near(new(40, 185, 65), VideoMacroTests.Draw(d.Change([piece.Id], c => c with { Key = "" }), 1, (0.5, 0.05))[0], "without it", 40);
    }

    [Fact]
    public void A_file_with_a_limit_stays_under_it()
    {
        var d = new VideoDoc { Main = [new() { Kind = ClipKind.Color, Length = 60 * S }] };
        var discord = new ExportChoice(1080, 30, VideoQuality.Good) { Most = 20_000_000 };
        Assert.Equal(720, VideoExport.Fit(d, discord)!.Height);
        Assert.Equal(1080, VideoExport.Fit(d, discord with { Most = 200_000_000 })!.Height);
        // A short part of it can be big.
        Assert.Equal(1080, VideoExport.Fit(d, discord with { To = 10 * S })!.Height);
        Assert.InRange(VideoExport.Bytes(d, VideoExport.Fit(d, discord)!), 10_000_000, 20_000_000);
        Assert.Null(VideoExport.Fit(d.Change([d.Main[0].Id], c => c with { Length = 3600 * S }), discord));

        var up = VideoExport.Upright(new VideoDoc { Main = [new() { Kind = ClipKind.Video, Length = S }], Layers = [new() { Kind = ClipKind.Text, Text = "A rather long text that would not fit", FontSize = 90, Length = S }] });
        Assert.Equal((1080, 1920, true), (up.Width, up.Height, up.Main[0].Fill));
        Assert.True(VideoPaint.Box(up.Layers[0], new(1080, 1920)).Width <= 1080 * 0.93);

        if (!FakeVideo.Ready()) return;
        // Noise is the hardest there is to pack.
        string folder = Folder(), file = Path.Combine(folder, "noise.mp4");
        var random = new Random(1);
        FakeVideo.Make(file, 320, 180, [SKColors.Black, SKColors.Black, SKColors.Black], 30, true, (c, _) =>
        {
            using var p = new SKPaint();
            for (int i = 0; i < 1500; i++)
            {
                p.Color = new((uint)random.Next() | 0xFF000000);
                c.DrawRect(random.Next(320), random.Next(180), 9, 9, p);
            }
        });
        var noise = new VideoDoc { Width = 320, Height = 180, Main = [VideoExport.Look(file)] };
        using var shelf = new SoundShelf();
        string made = Path.Combine(folder, "small.mp4");
        VideoExport.Make(noise, made, new(180, 30, VideoQuality.Best) { Most = 220_000 }, shelf, _ => { }, default);
        Assert.InRange(new FileInfo(made).Length, 20_000, 220_000);
        VideoExport.Make(noise, made, new(180, 30, VideoQuality.Small) { Upright = true }, shelf, _ => { }, default);
        Assert.Equal((180, 320), VideoExport.Look(made) is var l ? (l.FileWidth, l.FileHeight) : default);
    }

    static List<SaidWord> Say(string text, double each = 0.4, double from = 0) => [.. text.Split(' ').Select((w, i) => new SaidWord(w, from + i * each, from + i * each + 0.3))];

    [Fact]
    public void Words_become_captions()
    {
        var all = Captions.Lines([.. Say("Hei kaikki. Tänään menemme järvelle, koska siellä on lämmintä ja vesi on juuri nyt sopivaa uimiseen."), .. Say("Loppu.", from: 20)], 30);
        Assert.All(all, l => Assert.True(l.Text.Split('\n') is { Length: <= 2 } rows && rows.All(r => r.Length <= 30), l.Text));
        Assert.Equal("Loppu.", all[^1].Text);
        Assert.Equal(20, all[^1].From);
        Assert.True(all[^1].To - all[^1].From > 0.89);
        foreach (var (a, b) in all.Zip(all.Skip(1))) Assert.True(a.To <= b.From && a.To > a.From);
        Assert.Equal("Hei kaikki. Tänään menemme järvelle, koska siellä on lämmintä ja vesi on juuri nyt sopivaa uimiseen. Loppu.", string.Join(" ", all.Select(l => l.Text.Replace('\n', ' '))));
        // A word that is longer than a row does not stop it.
        Assert.Single(Captions.Lines(Say("Lentokonesuihkuturbiinimoottoriapumekaanikkoaliupseerioppilas"), 20));

        var d = new VideoDoc { Main = [new() { Kind = ClipKind.Color, Length = 30 * S }], Layers = [new() { Id = "logo", Kind = ClipKind.Color, Length = 30 * S }] };
        var look = Captions.Plain(d);
        var made = Captions.Add(d, all, look, 0, 30 * S);
        Assert.Equal(all.Count, Captions.Of(made).Count());
        Assert.All(Captions.Of(made), c => Assert.Equal(1, c.Row));
        // Made again, they take the place of the old ones.
        Assert.Equal(all.Count, Captions.Of(Captions.Add(made, all, look, 0, 30 * S)).Count());
        string srt = Captions.ToSrt(made);
        Assert.StartsWith("1\r\n00:00:00,000 --> ", srt);
        Assert.Contains("00:00:20,000 --> 00:00:2", srt);
    }

    static (AppModel, MainWindow, VideoPart) OpenVideos(ISpeechLoader? speech = null)
    {
        File.Delete(Paths.Config);
        var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: new FakeAudio(), speech: speech);
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        OpenPart(w, "VideoMacro");
        w.VideoMacro.MakeSpeaker = () => null;
        return (model, w, w.VideoMacro);
    }

    [AvaloniaFact]
    public async Task Speech_becomes_captions_that_can_be_corrected()
    {
        string folder = Folder(), file = Path.Combine(folder, "Speech.wav");
        float[] silence = new float[32000];
        SoundFiles.Save(new([[.. silence, .. FakeSpeech.Speech(), .. silence, .. FakeSpeech.Speech()]], 16000), file);
        var speech = new FakeSpeech { Says = "Hei maailma tänään" };
        var (model, w, part) = OpenVideos(speech);
        using var _ = model;
        await part.Add([file]);
        part.AskWith = d => { d.Show(); Dispatcher.UIThread.RunJobs(); Shot(d, "310-video-captions"); d.Close(); return Task.FromResult(true); };
        Choose(part, "Captions from speech…");
        await Until(() => !part.Busy && part.Doc!.Layers.Count > 0, "the captions");
        var all = Captions.Of(part.Doc!).ToList();
        Assert.Equal(2, all.Count);
        Assert.All(all, c => Assert.Equal("Hei maailma tänään", c.Text.Replace('\n', ' ')));
        Assert.InRange(all[0].Start / (double)S, 2, 3);
        Assert.Equal(1, speech.Disposed);

        part.AskWith = d =>
        {
            var list = (CaptionListWindow)d;
            (list.Rows[0].Text, list.Rows[1].Gone) = ("Hei kaikki!", true);
            d.Show();
            Dispatcher.UIThread.RunJobs();
            Shot(d, "311-video-caption-list");
            d.Close();
            return Task.FromResult(true);
        };
        Choose(part, "All captions…");
        Assert.Equal(["Hei kaikki!"], Captions.Of(part.Doc!).Select(c => c.Text));

        string srt = Path.Combine(folder, "a.srt");
        part.AskPlace = o => Task.FromResult<string?>(srt);
        Choose(part, "Save the captions…");
        await Until(() => File.Exists(srt) && !part.Busy, "the file");
        Assert.Contains("Hei kaikki!", File.ReadAllText(srt));
        await ScreenRecordingTests.Left(w);
    }

    [AvaloniaFact]
    public async Task A_sound_and_an_image_are_edited_in_the_other_parts()
    {
        if (!FakeVideo.Ready()) return;
        string folder = Folder(), video = Path.Combine(folder, "Film.mp4"), picture = Path.Combine(folder, "Logo.png");
        await Task.Run(() => FakeVideo.Make(video, 320, 180, [Red, Blue, Red]));
        File.WriteAllBytes(picture, DeviceMacro.App.Images.ImageFiles.Encode(Scene(300, 200), ".png"));
        var (model, w, part) = OpenVideos();
        using var _ = model;
        await part.Add([video, picture]);
        await part.SaveTo(Path.Combine(folder, "My.videomacro"));
        string clip = part.Doc!.Main[0].Id, image = part.Doc.Main[1].Id;
        part.Line.Choose(clip);
        Choose(part, "Edit the sound in ClipMacro");
        string copy = Path.Combine(folder, "My files", "Film edited.wav");
        await Until(() => w.ClipMacro.OpenFile == copy && w.ClipMacro.Free, "the sound in ClipMacro");
        Assert.Equal(3, w.ClipMacro.Sound!.Length / (double)w.ClipMacro.Sound.Rate, 0.1);
        // Nothing has changed in the video before the save.
        Assert.False(part.Doc.Main[0].Muted);
        model.TellSaved(copy);
        await Until(() => part.Doc.Sounds.Count == 1, "the sound in the video");
        Assert.True(part.Doc.Main[0].Muted);
        Assert.Equal((copy, 0, part.Doc.Main[0].Duration), (part.Doc.Sounds[0].File, part.Doc.Sounds[0].Start, part.Doc.Sounds[0].Duration));
        // Saved again, it is not there twice.
        SoundFiles.Save(new([new float[96000]], 48000), copy);
        model.TellSaved(copy);
        await Until(() => part.Doc.Sounds[0].Duration == 2 * S, "the shorter sound");
        Assert.Single(part.Doc.Sounds);

        OpenPart(w, "VideoMacro");
        part.Line.Choose(image);
        Choose(part, "Edit the image in ImageMacro");
        string png = Path.Combine(folder, "My files", "Logo edited.png");
        await Until(() => w.ImageMacro.HasFile(png), "the image in ImageMacro");
        await w.ImageMacro.SaveTo(png);
        await Until(() => part.Doc.Find(image)!.File == png, "the image in the video");
        Assert.True(File.Exists(picture));
        await ScreenRecordingTests.Left(w);
    }

    [AvaloniaFact]
    public async Task Movement_and_the_background_are_set_beside_the_picture()
    {
        string folder = Folder(), picture = Path.Combine(folder, "Green.png");
        using (var b = new SKBitmap(640, 360))
        {
            using var c = new SKCanvas(b);
            c.Clear(new(30, 190, 60));
            using var fill = new SKPaint { Color = new(230, 190, 160), IsAntialias = true };
            c.DrawCircle(320, 150, 70, fill);
            fill.Color = Blue;
            c.DrawRoundRect(220, 220, 200, 200, 50, 50, fill);
            using var to = File.Create(picture);
            b.Encode(to, SKEncodedImageFormat.Png, 100);
        }
        string back = Path.Combine(folder, "Back.png");
        File.WriteAllBytes(back, DeviceMacro.App.Images.ImageFiles.Encode(Scene(640, 360), ".png"));
        var (model, w, part) = OpenVideos();
        using var _ = model;
        await part.Add([back]);
        await part.Add([picture], (0, false, 0));
        string id = part.Doc!.Layers[0].Id;
        part.Line.Choose(id);
        Dispatcher.UIThread.RunJobs();
        Press(w, "Green background");
        w.GetVisualDescendants().OfType<CheckBox>().First(c => c.Content as string == "Take a color away").IsChecked = true;
        await Until(() => !part.Busy && part.Doc.Find(id)!.Key.Length > 0, "the color");
        Near(new(30, 190, 60), SKColor.Parse(part.Doc.Find(id)!.Key), "the background", 6);

        Press(w, "Zoom in");
        Assert.Equal(1.25, part.Doc.Find(id)!.To!.Size);
        Press(w, "End");
        Assert.True(part.Time > 4 * S);
        // What the mouse does here is for the end.
        var place = part.View.Place;
        Pull(w, part.View.TranslatePoint(place.Center, w)!.Value, part.View.TranslatePoint(new(place.X + place.Width * 0.7, place.Center.Y), w)!.Value);
        var now = part.Doc.Find(id)!;
        Assert.Equal(0.5, now.X);
        Assert.InRange(now.To!.X, 0.67, 0.73);
        await Task.Delay(500);
        Dispatcher.UIThread.RunJobs();
        Shot(w, "312-video-movement");
        Press(w, "No movement");
        Assert.Null(part.Doc.Find(id)!.To);

        // The samples move only under the mouse.
        part.Line.Choose(part.Doc.Main[0].Id);
        Press(w, "Text");
        await Until(() => w.GetVisualDescendants().OfType<VideoSample>().Any(), "the samples");
        var sample = w.GetVisualDescendants().OfType<VideoSample>().First(s => s.IsEffectivelyVisible);
        Assert.False(sample.Moves);
        w.MouseMove(sample.TranslatePoint(new(20, 20), w)!.Value);
        Dispatcher.UIThread.RunJobs();
        Assert.True(sample.Moves);
        Shot(w, "313-video-samples");
        w.MouseMove(new(5, 5));
        Dispatcher.UIThread.RunJobs();
        Assert.False(sample.Moves);

        foreach (var (shot, name) in new[] { ("314-video-export-discord", "Discord"), ("315-video-export-tiktok", "TikTok") })
        {
            var ask = new VideoExportWindow(part.Doc, null);
            ask.Show();
            Press(ask, name);
            Dispatcher.UIThread.RunJobs();
            Shot(ask, shot);
            Assert.Equal(name == "Discord" ? 20_000_000 : 0, ask.Choice.Most);
            Assert.Equal(name == "TikTok", ask.Choice.Upright);
            Press(ask, "My own choices");
            ask.Close();
        }
        await ScreenRecordingTests.Left(w);
    }
}
