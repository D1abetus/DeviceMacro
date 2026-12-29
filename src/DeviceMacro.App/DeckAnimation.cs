using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.App;

/// <summary>A GIF or another picture that moves. Its images are read in the background, and the first one stands still until then.</summary>
public sealed class DeckAnimation
{
    /// <summary>Bigger than any key, and small enough to keep.</summary>
    const int MostSide = 144;
    const int MostFrames = 200, MostPixels = 2048 * 2048, MostBytes = 30_000_000;

    /// <summary>Every image as a small file, and the time when it ends.</summary>
    volatile (byte[] Png, long End)[] _frames = [];
    /// <summary>For tests, which wait until everything is read.</summary>
    internal Task Loading { get; }

    /// <summary>Whether the file has more than one image and is small enough.</summary>
    public static bool CanPlay(string file)
    {
        if (Path.GetExtension(file).ToLowerInvariant() is not (".gif" or ".webp") || new FileInfo(file).Length > MostBytes) return false;
        using var codec = SKCodec.Create(file);
        return codec is { FrameCount: > 1 } && (long)codec.Info.Width * codec.Info.Height <= MostPixels;
    }

    public DeckAnimation(string file) => Loading = Task.Run(() =>
    {
        try { _frames = Read(file); }
        catch (Exception e) { Log.Write($"Animation not read: {e.Message}"); }
    });

    static (byte[], long)[] Read(string file)
    {
        using var codec = SKCodec.Create(file);
        if (codec == null) return [];
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var whole = new SKBitmap(info);
        double scale = Math.Min(1, (double)MostSide / Math.Max(info.Width, info.Height));
        var small = info.WithSize(Math.Max(1, (int)(info.Width * scale)), Math.Max(1, (int)(info.Height * scale)));
        var frames = new List<(byte[], long)>();
        var all = codec.FrameInfo;
        // A long animation keeps its speed and loses images in between.
        int step = (all.Length + MostFrames - 1) / MostFrames;
        long end = 0;
        for (int i = 0; i < all.Length; i++)
        {
            // Most images only hold what changed, so the one before is still in the bitmap. Some need an older one, which the decoder then finds by itself.
            var result = all[i].RequiredFrame >= 0 ? codec.GetPixels(info, whole.GetPixels(), new SKCodecOptions(i, i - 1)) : SKCodecResult.InvalidParameters;
            if (result != SKCodecResult.Success) result = codec.GetPixels(info, whole.GetPixels(), new SKCodecOptions(i));
            if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) break;
            // Browsers do the same with times that are too short to be meant.
            end += all[i].Duration <= 10 ? 100 : all[i].Duration;
            if (i % step != 0)
            {
                frames[^1] = (frames[^1].Item1, end);
                continue;
            }
            whole.NotifyPixelsChanged();
            using var one = whole.Resize(small, SKFilterQuality.High);
            using var data = one.Encode(SKEncodedImageFormat.Png, 100);
            frames.Add((data.ToArray(), end));
        }
        return [.. frames];
    }

    /// <summary>Null until the images are read.</summary>
    public int? FrameAt(long time)
    {
        var frames = _frames;
        if (frames.Length == 0) return null;
        long now = time % frames[^1].End;
        return Array.FindIndex(frames, f => now < f.End);
    }

    public SKBitmap? Frame(int index) => index >= 0 && index < _frames.Length ? SKBitmap.Decode(_frames[index].Png) : null;
}
