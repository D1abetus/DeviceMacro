using DeviceMacro.App.Images;
using SkiaSharp;

namespace DeviceMacro.App.Videos;

/// <summary>Gives the picture of a video at any time. Going forward is quick, and going back or far ahead looks for the place again.</summary>
public sealed class VideoFeed : IDisposable
{
    /// <summary>Reading on is quicker than looking for a place that is nearer than this.</summary>
    const long Near = VideoDoc.Second * 3 / 2;
    readonly IVideoReader _reader;
    readonly Lock _lock = new();
    SKBitmap? _now, _next;
    long _nowAt, _nextAt;
    bool _hasNow, _hasNext, _over, _closed;

    public VideoInfo Info => _reader.Info;
    internal long Used { get; set; }

    public VideoFeed(string file, int most) => _reader = VideoIo.Open(file, most);

    /// <summary>The picture that shows at the time. It is good until the next call.</summary>
    public SKBitmap? At(long time)
    {
        lock (_lock)
        {
            if (_closed) return null;
            long read = _hasNext ? _nextAt : _nowAt;
            if (!_hasNow || time < _nowAt || !_over && time > read + Near)
            {
                _reader.Seek(time);
                (_hasNow, _hasNext, _over) = (false, false, false);
                if (!Next()) return null;
                (_now, _next, _nowAt, _hasNow, _hasNext) = (_next, _now, _nextAt, true, false);
            }
            while (true)
            {
                if (!_hasNext && (_over || !Next())) break;
                if (_nextAt > time) break;
                (_now, _next, _nowAt, _hasNext) = (_next, _now, _nextAt, false);
            }
            return _now;
        }
    }

    bool Next()
    {
        _hasNext = _reader.Read(ref _next, out long at);
        if (_hasNext) _nextAt = at;
        else _over = true;
        return _hasNext;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_closed) return;
            _closed = true;
            _reader.Dispose();
            _now?.Dispose();
            _next?.Dispose();
        }
    }
}

/// <summary>The pictures of everything in a project, for one place where it is drawn.</summary>
/// <param name="most">The longer side of the pictures is at most this.</param>
public sealed class VideoFrames(int most) : IDisposable
{
    /// <summary>Each open video takes memory.</summary>
    const int Open = 6;
    readonly Lock _lock = new();
    readonly Dictionary<(string Id, string File), VideoFeed> _feeds = [];
    readonly Dictionary<string, SKBitmap> _images = [];
    /// <summary>Files that could not be read, and why. They are not tried again all the time.</summary>
    readonly Dictionary<string, string> _bad = [];
    long _tick;
    bool _closed;

    /// <summary>A file could not be shown. The second is why.</summary>
    public event Action<string, string>? Failed;

    public string? WhyNot(string file) { lock (_lock) return _bad.GetValueOrDefault(file); }

    /// <summary>The picture of a piece at a time in its file, or null when there is none.</summary>
    public SKBitmap? Of(TimeClip c, long inFile)
    {
        lock (_lock) if (_closed || _bad.ContainsKey(c.File)) return null;
        try
        {
            if (c.Kind == ClipKind.Image) return Image(c.File);
            // The last picture stays, also when the sound of the file goes on after it.
            return Feed(c)?.At(Math.Max(0, inFile));
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            lock (_lock) _bad[c.File] = e.Message;
            Log.Write($"VideoMacro can't show {c.File}: {e.Message}");
            Failed?.Invoke(c.File, e.Message);
            return null;
        }
    }

    readonly Dictionary<string, ColorKey> _keys = [];

    /// <summary>The picture without the color that the piece leaves out.</summary>
    public SKBitmap Without(TimeClip c, SKBitmap b)
    {
        ColorKey key;
        lock (_lock)
        {
            if (_closed) return b;
            if (_keys.Count > 12) { foreach (var old in _keys.Values) old.Dispose(); _keys.Clear(); }
            key = _keys.TryGetValue(c.Id, out var has) ? has : _keys[c.Id] = new();
        }
        return key.Of(b, c, c.Kind == ClipKind.Image);
    }

    /// <summary>A picture that has no file, for the samples of the looks.</summary>
    internal void Give(string name, SKBitmap b) { lock (_lock) _images[name] = b; }

    SKBitmap Image(string file)
    {
        lock (_lock) if (_images.TryGetValue(file, out var has)) return has;
        var b = ImageFiles.Read(file);
        var (w, h) = VideoIo.Fit(b.Width, b.Height, Math.Max(most, 64));
        if (w < b.Width)
        {
            var small = Pixel.New(w, h);
            b.ScalePixels(small, SKFilterQuality.High);
            b.Dispose();
            b = small;
        }
        lock (_lock)
        {
            if (_images.TryGetValue(file, out var has)) { b.Dispose(); return has; }
            return _images[file] = b;
        }
    }

    VideoFeed? Feed(TimeClip c)
    {
        var key = (c.Id, c.File);
        List<VideoFeed> old = [];
        lock (_lock)
        {
            if (_closed) return null;
            if (_feeds.TryGetValue(key, out var has))
            {
                has.Used = ++_tick;
                return has;
            }
        }
        var made = new VideoFeed(c.File, most);
        lock (_lock)
        {
            if (_closed || _feeds.ContainsKey(key)) old.Add(made);
            else
            {
                made.Used = ++_tick;
                _feeds[key] = made;
                foreach (var (k, f) in _feeds.OrderBy(f => f.Value.Used).Take(Math.Max(0, _feeds.Count - Open)).ToList())
                {
                    _feeds.Remove(k);
                    old.Add(f);
                }
            }
            made = _feeds.GetValueOrDefault(key);
        }
        foreach (var f in old) f.Dispose();
        return made;
    }

    /// <summary>Opens what comes next before it is needed, so that the picture does not stop at a cut.</summary>
    public void Prepare(TimeClip c)
    {
        if (c.Kind != ClipKind.Video) return;
        lock (_lock) if (_closed || _feeds.ContainsKey((c.Id, c.File))) return;
        Of(c, c.From);
    }

    /// <summary>Files are tried again, such as after one has been found.</summary>
    public void TryAgain() { lock (_lock) _bad.Clear(); }

    /// <summary>The file has changed. An old image may be on its way to the screen, so it is left for the garbage collector.</summary>
    public void Forget(string file)
    {
        List<VideoFeed> old = [];
        lock (_lock)
        {
            _images.Remove(file);
            _bad.Remove(file);
            foreach (var k in _feeds.Keys.Where(k => k.File == file).ToList())
            {
                old.Add(_feeds[k]);
                _feeds.Remove(k);
            }
            _keys.Clear();
        }
        foreach (var f in old) f.Dispose();
    }

    /// <summary>Lets go of every file.</summary>
    public void Clear()
    {
        List<IDisposable> all;
        lock (_lock)
        {
            all = [.. _feeds.Values, .. _images.Values, .. _keys.Values];
            _keys.Clear();
            _feeds.Clear();
            _images.Clear();
            _bad.Clear();
        }
        foreach (var f in all) f.Dispose();
    }

    public void Dispose()
    {
        lock (_lock) _closed = true;
        Clear();
    }
}
