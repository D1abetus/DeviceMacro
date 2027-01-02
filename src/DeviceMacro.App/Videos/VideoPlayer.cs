using System.Diagnostics;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace DeviceMacro.App.Videos;

/// <summary>Shows a project at any moment and plays it. Everything heavy is done on a thread of its own.</summary>
public sealed class VideoPlayer : IDisposable
{
    /// <summary>The preview is at most this big, so that it also goes smoothly on an ordinary computer.</summary>
    public const int Most = 1280;
    const double Late = 0.06;

    readonly SoundShelf _shelf;
    readonly Func<IVideoSpeaker?> _speaker;
    readonly VideoFrames _frames = new(Most);
    readonly Thread _thread;
    readonly AutoResetEvent _wake = new(false);
    readonly Lock _lock = new();
    // One shows, one may still be on its way to the screen, and one is drawn.
    readonly WriteableBitmap?[] _pictures = new WriteableBitmap?[3];
    int _turn;
    VideoDoc _doc = new();
    long _time;
    bool _asked, _quit;
    volatile Playing? _playing;

    sealed class Playing(long from, long until)
    {
        public readonly long From = from, Until = until;
        readonly Stopwatch _clock = Stopwatch.StartNew();
        readonly Lock _lock = new();
        double _shift;
        public long Heard;
        public IVideoSpeaker? Speaker;

        /// <summary>The time that is heard now.</summary>
        public long Now { get { lock (_lock) return From + Math.Max(0, (long)((_clock.Elapsed.TotalSeconds + _shift) * VideoDoc.Second)); } }

        /// <summary>The clock of the sound device is the right one, because a fault in the sound is noticed first.</summary>
        public void Filled(int samples)
        {
            lock (_lock)
            {
                double should = (double)Heard / SoundTape.Rate - Late, off = should - (_clock.Elapsed.TotalSeconds + _shift);
                // At the start and after a stop at once, and otherwise little by little.
                _shift += Heard == 0 || Math.Abs(off) > 0.25 ? off : off * 0.03;
                Heard += samples;
            }
        }
    }

    /// <summary>A picture is ready, for its time. Called on the player's own thread.</summary>
    public event Action<Bitmap, long>? Shown;
    /// <summary>It came to the end or could not go on.</summary>
    public event Action<string?>? Ended;
    public event Action<string, string>? Failed;

    public bool IsPlaying => _playing != null;
    public VideoFrames Frames => _frames;

    /// <param name="speaker">Null plays without sound.</param>
    public VideoPlayer(SoundShelf shelf, Func<IVideoSpeaker?> speaker)
    {
        (_shelf, _speaker) = (shelf, speaker);
        _frames.Failed += (file, why) => Failed?.Invoke(file, why);
        _thread = new Thread(Loop) { IsBackground = true, Name = "VideoMacro" };
        _thread.Start();
    }

    /// <summary>Shows a moment. If many are asked for, only the newest is drawn.</summary>
    public void Show(VideoDoc d, long time)
    {
        lock (_lock) (_doc, _time, _asked) = (d, time, true);
        _wake.Set();
    }

    public void Play(VideoDoc d, long from)
    {
        Stop();
        if (from >= d.Length) from = 0;
        var p = new Playing(from, d.Length);
        lock (_lock) (_doc, _time, _playing) = (d, from, p);
        // Opening the sound device can take a while.
        Task.Run(() =>
        {
            try
            {
                var speaker = _speaker();
                if (speaker == null) return;
                p.Speaker = speaker;
                long at = SoundShelf.Samples(from);
                speaker.Start(into =>
                {
                    VideoDoc now;
                    lock (_lock) now = _doc;
                    if (_playing == p) _shelf.Mix(now, at + p.Heard, into, false);
                    else into.Clear();
                    p.Filled(into.Length / 2);
                });
                if (_playing != p) speaker.Dispose();
            }
            catch (Exception e)
            {
                Log.Write($"VideoMacro plays without sound: {e.Message}");
                Failed?.Invoke("", $"The sound can't be heard: {e.Message}");
            }
        });
        _wake.Set();
    }

    /// <summary>The project was changed while it plays.</summary>
    public void Change(VideoDoc d) { lock (_lock) _doc = d; }

    public long Now => _playing?.Now ?? _time;

    public void Stop()
    {
        Playing? p;
        lock (_lock)
        {
            p = _playing;
            if (p == null) return;
            (_time, _playing) = (Math.Min(p.Now, p.Until), null);
        }
        // Closing waits for Windows.
        Task.Run(() =>
        {
            try { p.Speaker?.Dispose(); }
            catch (Exception e) { Log.Write($"Closing the sound of a video failed: {e.Message}"); }
        });
    }

    void Loop()
    {
        while (true)
        {
            if (_playing == null) _wake.WaitOne();
            if (_quit) break;
            VideoDoc d;
            long time;
            var p = _playing;
            lock (_lock)
            {
                if (p == null && !_asked) continue;
                _asked = false;
                d = _doc;
                time = p?.Now ?? _time;
            }
            long end = d.Length;
            if (p != null && time >= end)
            {
                Stop();
                lock (_lock) _time = end;
                Draw(d, Math.Max(0, end - d.Frame), end);
                Ended?.Invoke(null);
                continue;
            }
            try
            {
                Draw(d, time, time);
                if (p == null) continue;
                // What comes within a second is opened beforehand.
                var next = d.Places().FirstOrDefault(c => c.Start > time && c.Start < time + VideoDoc.Second);
                foreach (var c in d.Layers.Where(c => c.Start > time && c.Start < time + VideoDoc.Second).Append(next.Clip)) if (c != null) _ = Task.Run(() => _frames.Prepare(c));
                long wait = d.TimeOf(d.FrameAt(time) + 1) - p.Now;
                if (wait > 0) Thread.Sleep((int)Math.Min(100, wait / 10000));
            }
            catch (Exception e)
            {
                Log.Write($"VideoMacro could not draw: {e}");
                Stop();
                Ended?.Invoke(e.Message);
            }
        }
        foreach (var b in _pictures) b?.Dispose();
        _frames.Dispose();
        _wake.Dispose();
    }

    /// <summary>The size of the preview.</summary>
    public static SKSizeI SizeOf(VideoDoc d) => VideoIo.Fit(d.Width, d.Height, Most) is var (w, h) ? new(w, h) : default;

    void Draw(VideoDoc d, long time, long told)
    {
        var size = SizeOf(d);
        ref var to = ref _pictures[_turn];
        _turn = (_turn + 1) % _pictures.Length;
        if (to == null || to.PixelSize.Width != size.Width || to.PixelSize.Height != size.Height)
            // The old one may still be on the screen, so it is left for the garbage collector.
            to = new WriteableBitmap(new PixelSize(size.Width, size.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var locked = to.Lock())
        {
            using var surface = SKSurface.Create(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Opaque), locked.Address, locked.RowBytes);
            VideoPaint.Draw(surface.Canvas, size, d, time, _frames);
            surface.Canvas.Flush();
        }
        Shown?.Invoke(to, told);
    }

    public void Dispose()
    {
        Stop();
        _quit = true;
        _wake.Set();
    }
}
