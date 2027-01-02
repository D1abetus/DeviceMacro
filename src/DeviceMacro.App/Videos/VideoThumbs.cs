using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace DeviceMacro.App.Videos;

/// <summary>The small pictures on the timeline. They are made one by one in the background, those that were asked for last first.</summary>
public sealed class VideoThumbs : IDisposable
{
    const int Most = 160, Kept = 1500;
    readonly Lock _lock = new();
    readonly Dictionary<(string File, int At), Bitmap?> _made = [];
    readonly List<(TimeClip Clip, int At)> _wanted = [];
    readonly AutoResetEvent _wake = new(false);
    bool _quit, _begun;

    /// <summary>Called on a thread of its own.</summary>
    public event Action? Changed;

    /// <summary>One picture for at least this much of the file.</summary>
    static long Step(TimeClip c) => Math.Max(VideoDoc.Second, c.FileLength / 120);

    /// <summary>Null when it is not ready yet.</summary>
    public Bitmap? Of(TimeClip c, long inFile)
    {
        if (c.Kind is not (ClipKind.Video or ClipKind.Image)) return null;
        int at = c.Kind == ClipKind.Image ? 0 : (int)(Math.Clamp(inFile, 0, Math.Max(0, c.FileLength - 1)) / Step(c));
        lock (_lock)
        {
            if (_made.TryGetValue((c.File, at), out var has)) return has;
            _wanted.RemoveAll(w => w.At == at && w.Clip.File == c.File);
            _wanted.Add((c, at));
            if (_wanted.Count > 200) _wanted.RemoveAt(0);
            if (!_begun)
            {
                _begun = true;
                new Thread(Work) { IsBackground = true, Name = "VideoMacro pictures", Priority = ThreadPriority.BelowNormal }.Start();
            }
            _wake.Set();
            // The nearest one that is ready, so that the row does not blink.
            for (int i = at - 1; i >= Math.Max(0, at - 3); i--) if (_made.GetValueOrDefault((c.File, i)) is { } near) return near;
            return null;
        }
    }

    void Work()
    {
        VideoFeed? feed = null;
        string open = "";
        long told = 0;
        while (true)
        {
            (TimeClip Clip, int At)? next = null;
            lock (_lock)
            {
                if (_quit) break;
                if (_wanted.Count > 0)
                {
                    // The same file as before, so that it need not be opened again.
                    int i = Math.Max(_wanted.FindLastIndex(w => w.Clip.File == open), -1);
                    if (i < 0) i = _wanted.Count - 1;
                    next = _wanted[i];
                    _wanted.RemoveAt(i);
                }
            }
            if (next is not var (c, at))
            {
                feed?.Dispose();
                (feed, open) = (null, "");
                if (told > 0) Changed?.Invoke();
                told = 0;
                _wake.WaitOne();
                continue;
            }
            Bitmap? made = null;
            try
            {
                if (c.Kind == ClipKind.Image)
                {
                    using var b = Images.ImageFiles.Read(c.File);
                    var (w, h) = VideoIo.Fit(b.Width, b.Height, Most);
                    using var small = Images.Pixel.New(w, h);
                    b.ScalePixels(small, SKFilterQuality.High);
                    made = ToBitmap(small);
                }
                else
                {
                    if (open != c.File)
                    {
                        feed?.Dispose();
                        (feed, open) = (null, c.File);
                        feed = new VideoFeed(c.File, Most);
                    }
                    if (feed?.At(at * Step(c)) is { } b) made = ToBitmap(b);
                }
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException) { Log.Once($"VideoMacro has no small pictures of {c.File}: {e.Message}"); }
            lock (_lock)
            {
                if (_made.Count > Kept) _made.Clear();
                _made[(c.File, at)] = made;
            }
            if (Environment.TickCount64 - told < 120) continue;
            told = Environment.TickCount64;
            Changed?.Invoke();
        }
        feed?.Dispose();
        _wake.Dispose();
    }

    /// <summary>A file may be another one now.</summary>
    public void Forget(string file) { lock (_lock) foreach (var k in _made.Keys.Where(k => k.File == file).ToList()) _made.Remove(k); }

    internal static unsafe WriteableBitmap ToBitmap(SKBitmap b)
    {
        var to = new WriteableBitmap(new PixelSize(b.Width, b.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var locked = to.Lock();
        for (int y = 0; y < b.Height; y++) Buffer.MemoryCopy(Images.Pixel.Row(b, y), (byte*)locked.Address + (long)y * locked.RowBytes, locked.RowBytes, Math.Min(locked.RowBytes, b.RowBytes));
        return to;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_quit) return;
            _quit = true;
        }
        _wake.Set();
    }
}
