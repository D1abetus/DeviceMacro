using DeviceMacro.App.Videos;
using SkiaSharp;

namespace DeviceMacro.App.Images;

public enum GifFor { Deck, Discord, Own }

/// <summary>What a GIF is made of.</summary>
public sealed record GifPlan
{
    /// <summary>Image files in the order in which they show.</summary>
    public IReadOnlyList<string> Files { get; init; } = [];
    public string? Video { get; init; }
    /// <summary>An image whose layers show one after another.</summary>
    public ImageDoc? Layers { get; init; }
    /// <summary>The bottom layer is seen behind each of the others.</summary>
    public bool Behind { get; init; }
    /// <summary>How long each image shows, in milliseconds.</summary>
    public int Each { get; init; } = 500;
    /// <summary>The part of the video, in seconds.</summary>
    public double From { get; init; }
    public double Length { get; init; } = 5;
    public int Fps { get; init; } = 15;
    public GifFor For { get; init; }
    /// <summary>The longer side in pixels when the size is the person's own.</summary>
    public int Side { get; init; } = 320;
    /// <summary>Cuts the edges so that a square key is full. Otherwise they are see-through.</summary>
    public bool Fills { get; init; } = true;

    public bool Empty => Files.Count == 0 && Video == null && Layers == null;
}

/// <param name="Frames">The images as they are in the file.</param>
public sealed record GifMade(byte[] File, IReadOnlyList<GifFrame> Frames)
{
    public int Ms => Frames.Sum(f => f.Ms);
}

/// <summary>Makes short GIFs of images, layers and videos. The messages of the exceptions are for the person.</summary>
public static class GifMaker
{
    public const int DeckSide = 144, DiscordSide = 480, MostSide = 800, MostSeconds = 20;
    /// <summary>What everyone can send in Discord. The limit has been raised since, but this much always goes.</summary>
    public const int DiscordBytes = 10_000_000;
    /// <summary>All images together, so that the memory is enough.</summary>
    const long MostPixels = 80_000_000;

    public static GifMade Make(GifPlan plan, CancellationToken stop = default)
    {
        int side = plan.For switch { GifFor.Deck => DeckSide, GifFor.Discord => DiscordSide, _ => Math.Clamp(plan.Side, 16, MostSide) };
        while (true)
        {
            var frames = Frames(plan, side, stop);
            byte[] file;
            try { file = GifWriter.Write(frames, stop); }
            finally { foreach (var f in frames) f.Picture.Dispose(); }
            if (plan.For != GifFor.Discord || file.Length <= DiscordBytes || side <= 100) return new(file, Read(file, stop));
            // The file shrinks about as the number of pixels does.
            side = Math.Max(100, (int)(side * Math.Min(0.9, Math.Sqrt((double)DiscordBytes / file.Length) * 0.95)));
        }
    }

    static List<GifFrame> Frames(GifPlan plan, int side, CancellationToken stop)
    {
        var all = new List<GifFrame>();
        SKSizeI? size = null;
        try
        {
            void Add(SKBitmap b, int ms)
            {
                stop.ThrowIfCancellationRequested();
                // The first one decides the shape.
                var s = size ??= plan.For == GifFor.Deck ? new(side, side) : Fit(b.Width, b.Height, side);
                if ((all.Count + 1L) * s.Width * s.Height > MostPixels) throw new InvalidOperationException("The GIF would be too big. Make it shorter or smaller.");
                var to = Pixel.New(s.Width, s.Height);
                all.Add(new(to, ms));
                double scale = plan.For == GifFor.Deck && plan.Fills ? Math.Max((double)s.Width / b.Width, (double)s.Height / b.Height) : Math.Min((double)s.Width / b.Width, (double)s.Height / b.Height);
                float w = (float)(b.Width * scale), h = (float)(b.Height * scale);
                // A pixel that is missing at the edge because of rounding would be a see-through line.
                if (s.Width - w is > 0 and < 1.5f) w = s.Width;
                if (s.Height - h is > 0 and < 1.5f) h = s.Height;
                using var canvas = new SKCanvas(to);
                canvas.DrawBitmap(b, SKRect.Create((s.Width - w) / 2, (s.Height - h) / 2, w, h), new SKPaint { FilterQuality = SKFilterQuality.High });
            }
            if (plan.Video is { } video)
            {
                using var feed = new VideoFeed(video, 960);
                double length = Math.Min(Math.Clamp(plan.Length, 0.1, MostSeconds), (double)feed.Info.Length / VideoDoc.Second - plan.From);
                int fps = Math.Clamp(plan.Fps, 1, 50), count = Math.Max(1, (int)Math.Round(length * fps));
                for (int i = 0; i < count; i++)
                    if (feed.At((long)((plan.From + (double)i / fps) * VideoDoc.Second)) is { } b) Add(b, (i + 1) * 1000 / fps - i * 1000 / fps);
                if (all.Count == 0) throw new InvalidOperationException("The video has nothing at that time.");
            }
            else if (plan.Layers is { } doc)
            {
                var layers = doc.Layers.Where(l => l.Visible).ToList();
                bool behind = plan.Behind && layers.Count > 1;
                foreach (var l in layers.Skip(behind ? 1 : 0))
                {
                    using var b = (doc with { Layers = behind ? [layers[0], l] : [l], Active = 0 }).Render();
                    Add(b, plan.Each);
                }
                if (all.Count == 0) throw new InvalidOperationException("No layer shows.");
            }
            else
                foreach (string file in plan.Files)
                {
                    // One that moves already brings all its images and their times.
                    if (!ImageFiles.KeepsLayers(file) && Moving(file, Add)) continue;
                    using var b = ImageFiles.Open(file).Render();
                    Add(b, plan.Each);
                }
            return all;
        }
        catch
        {
            foreach (var f in all) f.Picture.Dispose();
            throw;
        }
    }

    static SKSizeI Fit(int w, int h, int side)
    {
        double scale = Math.Min(1, (double)side / Math.Max(w, h));
        return new(Math.Max(1, (int)Math.Round(w * scale)), Math.Max(1, (int)Math.Round(h * scale)));
    }

    static bool Moving(string file, Action<SKBitmap, int> add)
    {
        using var codec = SKCodec.Create(file);
        if (codec == null || codec.FrameCount < 2) return false;
        ImageDoc.Check(codec.Info.Width, codec.Info.Height);
        Each(codec, add);
        return true;
    }

    public static IReadOnlyList<GifFrame> Read(byte[] file, CancellationToken stop = default)
    {
        using var data = SKData.CreateCopy(file);
        using var codec = SKCodec.Create(data);
        var all = new List<GifFrame>();
        Each(codec, (b, ms) => { stop.ThrowIfCancellationRequested(); all.Add(new(Pixel.Copy(b), ms)); });
        return all;
    }

    static void Each(SKCodec codec, Action<SKBitmap, int> add)
    {
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var whole = new SKBitmap(info);
        var times = codec.FrameInfo;
        for (int i = 0; i < Math.Max(1, times.Length); i++)
        {
            // Most images only hold what changed, and the one before is still in the bitmap.
            var result = i > 0 && times[i].RequiredFrame >= 0 ? codec.GetPixels(info, whole.GetPixels(), new SKCodecOptions(i, i - 1)) : SKCodecResult.InvalidParameters;
            if (result != SKCodecResult.Success) result = codec.GetPixels(info, whole.GetPixels(), new SKCodecOptions(i));
            if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) break;
            whole.NotifyPixelsChanged();
            add(whole, times.Length == 0 ? 100 : times[i].Duration <= 10 ? 100 : times[i].Duration);
        }
    }
}
