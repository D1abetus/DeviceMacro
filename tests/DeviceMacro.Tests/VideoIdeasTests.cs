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
        VideoExport.Make(noise, made, new(180, 30, VideoQuality.Best) { Most = 120_000 }, shelf, _ => { }, default);
        Assert.InRange(new FileInfo(made).Length, 20_000, 120_000);
        VideoExport.Make(noise, made, new(180, 30, VideoQuality.Small) { Upright = true }, shelf, _ => { }, default);
        Assert.Equal((180, 320), VideoExport.Look(made) is var l ? (l.FileWidth, l.FileHeight) : default);
    }
}
