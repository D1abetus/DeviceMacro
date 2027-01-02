using System.Diagnostics;
using DeviceMacro.App.Videos;
using SkiaSharp;
namespace DeviceMacro.Tests;
public class SpeedNow
{
    [Fact]
    public async Task Measure()
    {
        if (!FakeVideo.Ready()) return;
        string folder = Directory.CreateTempSubdirectory().FullName;
        var all = new List<string>();
        var w = Stopwatch.StartNew();
        string f = FakeVideo.Make(Path.Combine(folder, "a.mp4"), 1920, 1080, [SKColors.Red, SKColors.Green, SKColors.Blue, SKColors.Gray], 30, true, (c, t) => { using var p = new SKPaint { Color = SKColors.White }; for (int i = 0; i < 300; i++) c.DrawCircle((float)((i * 97 + t * 300) % 1920), i * 53 % 1080, 30, p); });
        all.Add($"made 120 in {w.ElapsedMilliseconds} ms");
        var clip = await Task.Run(() => VideoExport.Look(f));
        var d = new VideoDoc { Width = 1920, Height = 1080, Main = [clip, clip with { Id = "b", Passage = Passage.Fade, PassageLength = VideoDoc.Second }] }.AddLayer(new() { Kind = ClipKind.Text, Text = "Hello", Shadow = true, Length = 7 * VideoDoc.Second });
        await Task.Run(() =>
        {
            using (var frames = new VideoFrames(1280))
            {
                using var b = new SKBitmap(1280, 720); using var c = new SKCanvas(b);
                w.Restart();
                for (int i = 0; i < 200; i++) VideoPaint.Draw(c, new(1280, 720), d, i * VideoDoc.Second / 30, frames);
                all.Add($"preview {w.ElapsedMilliseconds / 200.0} ms a picture");
                w.Restart();
                foreach (double t in new[] { 3.5, 0.5, 2.9, 1.1 }) VideoPaint.Draw(c, new(1280, 720), d, (long)(t * VideoDoc.Second), frames);
                all.Add($"jump {w.ElapsedMilliseconds / 4.0} ms");
            }
            using var shelf = new SoundShelf();
            w.Restart();
            VideoExport.Make(d, Path.Combine(folder, "b.mp4"), new(1080, 30, VideoQuality.Good), shelf, _ => { }, default);
            all.Add($"export of {d.Length / 1e7} s took {w.ElapsedMilliseconds} ms, {new FileInfo(Path.Combine(folder, "b.mp4")).Length} bytes");
        });
        Assert.Fail("SPEED " + string.Join(" | ", all) + $" | {Environment.ProcessorCount} cores");
    }
}
