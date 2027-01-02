using System.Diagnostics;
using SkiaSharp;

namespace DeviceMacro.App.Videos;

public enum VideoQuality { Small, Good, Best }

/// <param name="Height">The shorter side, such as 1080.</param>
/// <param name="From">Only a part of the project is made, when this and To are not zero.</param>
public sealed record ExportChoice(int Height, int Fps, VideoQuality Quality, bool Hardware = false, long From = 0, long To = 0)
{
    /// <summary>The file is at most this many bytes. Zero has no limit.</summary>
    public long Most { get; init; }
    /// <summary>A portrait video for phones, whatever shape the project has. The sides are cut away.</summary>
    public bool Upright { get; init; }
}

/// <param name="Left">A guess of how long it still takes. Null before there is enough to guess from.</param>
public readonly record struct ExportProgress(double Part, TimeSpan? Left);

/// <summary>Makes the finished video.</summary>
public static class VideoExport
{
    /// <summary>The longest side that the encoder of Windows takes.</summary>
    public const int Longest = 4096;

    public static SKSizeI SizeOf(VideoDoc d, ExportChoice how)
    {
        double scale = (double)how.Height / Math.Min(d.Width, d.Height);
        scale = Math.Min(scale, (double)Longest / Math.Max(d.Width, d.Height));
        return new(VideoProjects.Even((int)Math.Round(d.Width * scale)), VideoProjects.Even((int)Math.Round(d.Height * scale)));
    }

    /// <summary>Bits in a second. More pixels and more pictures need more, but not as many times more.</summary>
    public static int BitRate(SKSizeI size, int fps, VideoQuality quality)
    {
        double good = 8_000_000 * Math.Pow(size.Width * (double)size.Height / (1920 * 1080), 0.8) * Math.Pow(fps / 30.0, 0.6);
        return (int)Math.Clamp(good * quality switch { VideoQuality.Small => 0.45, VideoQuality.Best => 2, _ => 1 }, 300_000, 100_000_000);
    }

    /// <summary>About how many bytes the file takes.</summary>
    public static long Bytes(VideoDoc d, ExportChoice how)
    {
        var (video, sound) = Rates(d, how);
        return (long)((video + sound) / 8.0 * Time(d, how) / VideoDoc.Second);
    }

    static long Time(VideoDoc d, ExportChoice how) => (how.To > 0 ? Math.Min(how.To, d.Length) : d.Length) - how.From;

    /// <summary>The bits in a second for the pictures and for the sound. A file with a limit has as many as fit in it.</summary>
    static (int Video, int Sound) Rates(VideoDoc d, ExportChoice how)
    {
        int good = BitRate(SizeOf(d, how), how.Fps, how.Quality);
        if (how.Most <= 0) return (good, 192_000);
        // Something is left for what the file itself needs.
        double all = how.Most * 8 * 0.94 / Math.Max(0.1, Time(d, how) / (double)VideoDoc.Second);
        int sound = all > 1_500_000 ? 192_000 : all > 500_000 ? 128_000 : 96_000;
        return ((int)Math.Min(good, all - sound), sound);
    }

    static readonly int[] Sizes = [2160, 1440, 1080, 720, 480, 360, 240];
    /// <summary>Less than this looks bad in any size.</summary>
    const int Least = 120_000;

    /// <summary>The biggest picture that still looks good when the file has a limit.</summary>
    /// <returns>Null when the video is too long for the limit.</returns>
    public static ExportChoice? Fit(VideoDoc d, ExportChoice how)
    {
        int own = Math.Min(d.Width, d.Height);
        foreach (int fps in new[] { how.Fps, Math.Min(how.Fps, 30) }.Distinct())
            foreach (int h in Sizes.Append(own).Where(h => h <= own).Distinct().OrderDescending())
            {
                var at = how with { Height = h, Fps = fps, Quality = VideoQuality.Good };
                // A lower one with all its pictures is better than a big one that moves badly, but 60 pictures need not be kept in a tiny one.
                if (fps > 30 && h < 720) break;
                if (Rates(d, at).Video >= BitRate(SizeOf(d, at), fps, VideoQuality.Good) * 0.4) return at;
            }
        var last = how with { Height = Math.Min(own, 240), Fps = Math.Min(how.Fps, 30), Quality = VideoQuality.Good };
        return Rates(d, last).Video >= Least ? last : null;
    }

    /// <summary>The project in the shape of a phone. Pictures of the main row fill it, and the rest keeps its place.</summary>
    public static VideoDoc Upright(VideoDoc d) => d.Height > d.Width ? d : d with { Width = d.Height, Height = d.Width, Main = [.. d.Main.Select(c => c.Kind is ClipKind.Video or ClipKind.Image ? c with { Fill = true } : c)], Layers = [.. d.Layers.Select(c => c.Kind == ClipKind.Text ? Narrow(c, new(d.Height, d.Width), (double)d.Height / d.Width) : c)] };

    /// <summary>A text as big as it was, or smaller when it would not fit between the edges.</summary>
    static TimeClip Narrow(TimeClip c, SKSizeI size, double scale)
    {
        c = c with { FontSize = Math.Max(8, (int)(c.FontSize * scale)) };
        double wide = VideoPaint.Box(c, size).Width * Math.Max(c.Size, c.To?.Size ?? 0), room = size.Width * 0.92;
        return wide > room ? c with { FontSize = Math.Max(8, (int)(c.FontSize * room / wide)) } : c;
    }

    /// <summary>A file that is there already is replaced only when the new one is ready.</summary>
    public static void Make(VideoDoc d, string file, ExportChoice how, SoundShelf shelf, Action<ExportProgress> progress, CancellationToken stop)
    {
        long from = how.From, length = (how.To > 0 ? Math.Min(how.To, d.Length) : d.Length) - from;
        if (length <= 0) throw new InvalidOperationException("There is nothing on the timeline yet.");
        if (how.Upright) d = Upright(d);
        foreach (var c in d.All.Where(c => c.File.Length > 0)) if (!File.Exists(c.File)) throw new InvalidOperationException($"{c.Name} was not found in its place: {c.File}. Right-click it on the timeline to find it.");
        var size = SizeOf(d, how);
        string half = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, $"{Path.GetFileNameWithoutExtension(file)}.{Guid.NewGuid():N}.part.mp4");
        bool heard = d.All.Any(c => c.IsHeard);
        try
        {
            var (video, sound) = Rates(d, how);
            if (how.Most > 0 && video < Least) throw new InvalidOperationException("The video is too long for a file this small.");
            VideoFormat format = new(size.Width, size.Height, how.Fps, video, heard, how.Hardware) { SoundBitRate = sound };
            try { All(format); }
            catch (Exception e) when (how.Hardware && e is not OperationCanceledException && !stop.IsCancellationRequested)
            {
                // Not every graphics card takes every size.
                Log.Write($"The graphics card did not make the video, so the processor does it: {e.Message}");
                All(format with { Hardware = false });
            }
            stop.ThrowIfCancellationRequested();
            File.Move(half, file, true);
        }
        finally { File.Delete(half); }

        // How much the encoder really uses is known only when the file is ready.
        void All(VideoFormat format)
        {
            for (int i = 0; ; i++)
            {
                Write(format);
                long made = new FileInfo(half).Length;
                if (how.Most <= 0 || made <= how.Most) return;
                if (i == 5) throw new InvalidOperationException($"The video could not be made smaller than {VideoPart.Size(made)}. Make it shorter, or allow a bigger file.");
                format = format with { BitRate = Math.Max(50_000, (int)(format.BitRate * (double)how.Most / made * 0.93)) };
                if (i == 0) continue;
                // Windows does not go under what it thinks that a picture of this size needs, so the picture gets smaller too.
                double scale = Math.Max(Math.Sqrt((double)how.Most / made) * 0.95, 96.0 / Math.Min(size.Width, size.Height));
                if (scale < 1) size = new(VideoProjects.Even((int)(size.Width * scale)), VideoProjects.Even((int)(size.Height * scale)));
                format = format with { Width = size.Width, Height = size.Height };
            }
        }

        void Write(VideoFormat format)
        {
            File.Delete(half);
            using var frames = new VideoFrames(Math.Max(size.Width, size.Height) * 2);
            string? wrong = null;
            frames.Failed += (bad, why) => wrong = $"{Path.GetFileName(bad)}: {why}";
            using var writer = VideoIo.Create(half, format);
            using var picture = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using var canvas = new SKCanvas(picture);
            long count = Math.Max(1, (long)Math.Ceiling((double)length * how.Fps / VideoDoc.Second - 0.001)), samples = heard ? SoundShelf.Samples(length) : 0, made = 0, first = SoundShelf.Samples(from);
            var clock = Stopwatch.StartNew();
            long told = -1000;
            var floats = new float[VideoIo.SoundRate / 10 * 2];
            var shorts = new short[floats.Length];
            for (long i = 0; i < count; i++)
            {
                stop.ThrowIfCancellationRequested();
                long at = At(i), next = At(i + 1);
                // The sound goes a little ahead, as the files have them.
                while (made < samples && made * VideoDoc.Second / VideoIo.SoundRate <= next)
                {
                    int n = (int)Math.Min(floats.Length / 2, samples - made);
                    shelf.Mix(d, first + made, floats.AsSpan(0, n * 2), true);
                    for (int k = 0; k < n * 2; k++) shorts[k] = (short)Math.Round(floats[k] * 32767);
                    writer.Sound(shorts.AsSpan(0, n * 2), made * VideoDoc.Second / VideoIo.SoundRate);
                    made += n;
                }
                // From the middle of the frame, so that a cut is never one picture late because of rounding.
                VideoPaint.Draw(canvas, size, d, Math.Min(from + at + (next - at) / 2, d.Length - 1), frames);
                canvas.Flush();
                if (wrong != null) throw new InvalidOperationException(wrong);
                writer.Picture(picture, at, next - at);
                if (clock.ElapsedMilliseconds - told < 150) continue;
                told = clock.ElapsedMilliseconds;
                double part = (i + 1.0) / count;
                progress(new(part, clock.ElapsedMilliseconds > 1500 ? clock.Elapsed * ((1 - part) / part) : null));
            }
            writer.Finish();
            progress(new(1, TimeSpan.Zero));
        }
        long At(long frame) => frame * VideoDoc.Second / how.Fps;
    }

    /// <summary>Only the sound, in the format of the file's ending.</summary>
    public static void MakeSound(VideoDoc d, string file, SoundShelf shelf, CancellationToken stop)
    {
        long samples = SoundShelf.Samples(d.Length);
        if (samples == 0 || !d.All.Any(c => c.IsHeard)) throw new InvalidOperationException("There is no sound on the timeline.");
        if (Core.SoundData.TooLong((int)Math.Min(int.MaxValue, samples), 2, VideoIo.SoundRate)) throw new InvalidOperationException($"Only the sound can be made of at most {Core.SoundData.LongestMinutes(2)} minutes.");
        var (l, r) = (new float[samples], new float[samples]);
        var part = new float[VideoIo.SoundRate * 2];
        for (long at = 0; at < samples; at += part.Length / 2)
        {
            stop.ThrowIfCancellationRequested();
            shelf.Mix(d, at, part, true);
            for (int i = 0; i < part.Length / 2 && at + i < samples; i++) (l[at + i], r[at + i]) = (part[i * 2], part[i * 2 + 1]);
        }
        SoundFiles.Save(new([l, r], VideoIo.SoundRate), file);
    }

    /// <summary>The sound of one piece as it is in its file, without the volume, the fades and the speed of the video.</summary>
    public static void TakeSound(TimeClip c, string file, SoundShelf shelf)
    {
        var plain = new TimeClip { Kind = ClipKind.Sound, File = c.File, FileLength = c.FileLength, From = c.From, Length = c.Length, HasSound = true };
        if (!File.Exists(c.File)) throw new InvalidOperationException($"{c.Name} was not found.");
        try { MakeSound(new() { Sounds = [plain] }, file, shelf, default); }
        catch
        {
            File.Delete(file);
            throw;
        }
    }

    /// <summary>One moment as an image, in the size of the project.</summary>
    public static SKBitmap Picture(VideoDoc d, long time)
    {
        using var frames = new VideoFrames(VideoProjects.Even(Math.Max(d.Width, d.Height)) * 2);
        var b = Images.Pixel.New(d.Width, d.Height);
        using var canvas = new SKCanvas(b);
        VideoPaint.Draw(canvas, new(d.Width, d.Height), d, Math.Clamp(time, 0, Math.Max(0, d.Length - 1)), frames);
        return b;
    }

    /// <summary>Saves a small project, makes a video of it and reads that again. Used when a version is built, because the finished program has only the parts of .NET that it needs.</summary>
    /// <returns>What came out.</returns>
    internal static string Check(string sound)
    {
        string name = Path.Combine(Path.GetTempPath(), $"devicemacro-check-{Environment.ProcessId}"), project = name + VideoProjects.Own, video = name + ".mp4";
        try
        {
            VideoProjects.Save(new() { Width = 640, Height = 360, Main = [new() { Kind = ClipKind.Color, Color = "#DC2828", Length = VideoDoc.Second }], Layers = [new() { Kind = ClipKind.Text, Text = "Check", Y = 0.8, Length = VideoDoc.Second }], Sounds = [Look(sound)] }, project);
            using var shelf = new SoundShelf();
            Make(VideoProjects.Open(project), video, new(360, 30, VideoQuality.Good), shelf, _ => { }, default);
            var made = Look(video);
            using var feed = new VideoFeed(video, 640);
            var red = feed.At(VideoDoc.Second / 2)?.GetPixel(320, 60) ?? throw new InvalidOperationException("The video has no pictures");
            if (made is not { FileWidth: 640, FileHeight: 360, HasSound: true } || red.Red < 180 || red.Green > 80) throw new InvalidOperationException($"The video is wrong: {made.FileWidth} x {made.FileHeight}, {red}");
            return $"{made.FileWidth} x {made.FileHeight}, {made.FileLength / (double)VideoDoc.Second:0.00} seconds, {new FileInfo(video).Length} bytes";
        }
        finally
        {
            File.Delete(project);
            File.Delete(video);
        }
    }

    /// <summary>Makes a piece of a file, with what is known about it.</summary>
    public static TimeClip Look(string file)
    {
        string name = Path.GetFileName(file);
        if (!File.Exists(file)) throw new InvalidOperationException($"{name} was not found.");
        if (VideoProjects.IsImage(file))
        {
            using var b = Images.ImageFiles.Read(file);
            return new() { Kind = ClipKind.Image, Name = name, File = file, Length = VideoEdit.ImageLength, FileWidth = b.Width, FileHeight = b.Height };
        }
        if (SoundFiles.IsVideo(file))
        {
            try
            {
                using var video = VideoIo.Open(file, 64);
                var i = video.Info;
                if (i.Length <= 0) throw new InvalidOperationException($"{name}: the length of the video is not known, so it can't be edited.");
                return new() { Kind = ClipKind.Video, Name = name, File = file, FileLength = i.Length, Length = i.Length, FileWidth = i.Width, FileHeight = i.Height, FileFps = i.Fps, HasSound = i.HasSound };
            }
            catch (InvalidOperationException e) when (!e.Message.StartsWith(name)) { throw new InvalidOperationException($"{name}: {e.Message}", e); }
        }
        try
        {
            var (sound, _) = SoundFiles.Stream(file, VideoIo.SoundRate);
            using (sound)
                return sound.TotalTime.Ticks is > 0 and var length ? new() { Kind = ClipKind.Sound, Name = name, File = file, FileLength = length, Length = length, HasSound = true } : throw new InvalidOperationException("There is no sound in the file.");
        }
        catch (Exception e) when (e is not (OutOfMemoryException or IOException)) { throw new InvalidOperationException($"{name} can't be read as a sound: {e.Message}", e); }
    }
}
