using System.Collections.Concurrent;
using DeviceMacro.Core;
using Microsoft.Win32.SafeHandles;
using NAudio.Wave;

namespace DeviceMacro.App.Videos;

/// <summary>The whole sound of a file, unpacked to a temporary file, because packed sound can't be read exactly from any place. It can be used while it is still being made.</summary>
public sealed class SoundTape : IDisposable
{
    public const int Rate = VideoIo.SoundRate;
    /// <summary>How many of the loudest moments there are in a second, for the picture of the sound.</summary>
    public const int PeaksPerSecond = 50;
    const int Block = Rate / PeaksPerSecond;

    readonly SafeFileHandle _file;
    readonly CancellationTokenSource _stop = new();
    readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Lock _lock = new();
    readonly List<byte> _peaks = [];
    readonly ConcurrentDictionary<(double Speed, long Part), Lazy<Task<float[]>>> _stretched = [];
    long _length;

    /// <summary>Everything is there, or it failed and the rest is silence.</summary>
    public Task Ready => _ready.Task;
    public string? Problem { get; private set; }
    /// <summary>More of it is there.</summary>
    public event Action? Grew;

    public SoundTape(string from)
    {
        string name = Path.Combine(Path.GetTempPath(), $"devicemacro-video-{Guid.NewGuid():N}.pcm");
        // Windows deletes it also when the program ends in some other way.
        _file = File.OpenHandle(name, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, FileOptions.DeleteOnClose);
        Task.Run(() => Fill(from));
    }

    void Fill(string from)
    {
        try
        {
            var (file, samples) = SoundFiles.Stream(from, Rate);
            using var _ = file;
            var part = new float[Rate / 2 * 2];
            var bytes = new short[part.Length];
            long at = 0, told = Environment.TickCount64;
            float top = 0;
            int inBlock = 0;
            List<byte> peaks = [];
            for (int n; !_stop.IsCancellationRequested && (n = samples.Read(part)) > 0;)
            {
                n -= n % 2;
                for (int i = 0; i < n; i += 2)
                {
                    bytes[i] = (short)Math.Round(Math.Clamp(part[i], -1, 1) * 32767);
                    bytes[i + 1] = (short)Math.Round(Math.Clamp(part[i + 1], -1, 1) * 32767);
                    top = Math.Max(top, Math.Max(Math.Abs(part[i]), Math.Abs(part[i + 1])));
                    if (++inBlock < Block) continue;
                    peaks.Add((byte)Math.Round(Math.Min(1, top) * 255));
                    (top, inBlock) = (0, 0);
                }
                RandomAccess.Write(_file, System.Runtime.InteropServices.MemoryMarshal.AsBytes(bytes.AsSpan(0, n)), at * 4);
                at += n / 2;
                Interlocked.Exchange(ref _length, at);
                lock (_lock) _peaks.AddRange(peaks);
                peaks.Clear();
                if (Environment.TickCount64 - told < 400) continue;
                told = Environment.TickCount64;
                Grew?.Invoke();
            }
        }
        catch (Exception e)
        {
            // A video can be without sound, and a piece without sound can still be shown.
            if (!_stop.IsCancellationRequested) Log.Write($"VideoMacro can't read the sound of {from}: {e.Message}");
            Problem = e.Message;
        }
        _ready.TrySetResult();
        Grew?.Invoke();
    }

    /// <summary>The loudest moments between two times, 0 to 255.</summary>
    public byte Peak(long from, long to)
    {
        int a = (int)(from * PeaksPerSecond / VideoDoc.Second), b = (int)(to * PeaksPerSecond / VideoDoc.Second);
        byte top = 0;
        lock (_lock) for (int i = Math.Max(0, a); i <= b && i < _peaks.Count; i++) top = Math.Max(top, _peaks[i]);
        return top;
    }

    /// <summary>Reads from a place. What is not there is silence.</summary>
    void Read(long at, Span<float> into)
    {
        into.Clear();
        if (at < 0)
        {
            int skip = (int)Math.Min(-at, into.Length / 2);
            into = into[(skip * 2)..];
            at = 0;
        }
        int n = (int)Math.Min(into.Length / 2, Interlocked.Read(ref _length) - at);
        if (n <= 0) return;
        var bytes = System.Buffers.ArrayPool<short>.Shared.Rent(n * 2);
        try
        {
            int got = RandomAccess.Read(_file, System.Runtime.InteropServices.MemoryMarshal.AsBytes(bytes.AsSpan(0, n * 2)), at * 4) / 2;
            for (int i = 0; i < got; i++) into[i] = bytes[i] / 32768f;
        }
        catch (ObjectDisposedException) { }
        finally { System.Buffers.ArrayPool<short>.Shared.Return(bytes); }
    }

    // --- other speeds ------------------------------------------------------------------

    /// <summary>A piece of the file that is made slower or faster at once, and how much of its neighbours it has at both ends for a soft join.</summary>
    const int Part = Rate * 20, Join = Rate / 25;

    /// <param name="at">In samples of the slower or faster sound, counted from the start of the file.</param>
    /// <param name="wait">Otherwise a part that is not ready yet is silence.</param>
    public void Read(long at, Span<float> into, double speed, bool wait)
    {
        if (speed == 1)
        {
            Read(at, into);
            return;
        }
        into.Clear();
        // The whole numbers of samples that a part takes, so that the parts meet exactly.
        long each = Math.Max(1, (long)Math.Round(Part / speed));
        int join = (int)(Join / speed);
        for (int i = 0; i < into.Length / 2;)
        {
            long here = at + i;
            if (here < 0) { i = (int)Math.Min(-at, into.Length / 2); continue; }
            long part = here / each;
            int inside = (int)(here - part * each), n = (int)Math.Min(into.Length / 2 - i, each - inside);
            if (Stretched(speed, part, wait) is { } now)
            {
                // The end of the part before goes on a little under the start of this one.
                var before = part > 0 && inside < join ? Stretched(speed, part - 1, wait) : null;
                for (int k = 0; k < n; k++)
                    for (int c = 0; c < 2; c++)
                    {
                        float v = Of(now, (inside + k) * 2 + c);
                        if (before != null && inside + k < join)
                        {
                            float p = (float)(inside + k) / join;
                            v = v * p + Of(before, (int)(each + inside + k) * 2 + c) * (1 - p);
                        }
                        into[(i + k) * 2 + c] = v;
                    }
            }
            i += n;
        }
        // It is made ready before it is needed.
        long next = (at + into.Length / 2) / each + 1;
        if (next * Part < Interlocked.Read(ref _length)) _ = Stretched(speed, next, false);
        static float Of(float[] all, int i) => i < all.Length ? all[i] : 0;
    }

    float[]? Stretched(double speed, long part, bool wait)
    {
        // What has not been unpacked yet would stay silent for good.
        if (!Ready.IsCompleted && (part + 1) * Part + Join > Interlocked.Read(ref _length))
        {
            if (!wait) return null;
            Ready.Wait(_stop.Token);
        }
        if (_stretched.Count > 24) foreach (var old in _stretched.Keys.Where(k => k.Speed != speed || Math.Abs(k.Part - part) > 4)) _stretched.TryRemove(old, out _);
        var made = _stretched.GetOrAdd((speed, part), _ => new(() => Task.Run(() =>
        {
            var from = new float[(Part + Join) * 2];
            Read(part * Part, from);
            var (l, r) = (new float[from.Length / 2], new float[from.Length / 2]);
            for (int i = 0; i < l.Length; i++) (l[i], r[i]) = (from[i * 2], from[i * 2 + 1]);
            var s = SoundStretch.Stretch(new([l, r], Rate), 1 / speed).Channels;
            var to = new float[s[0].Length * 2];
            for (int i = 0; i < s[0].Length; i++) (to[i * 2], to[i * 2 + 1]) = (s[0][i], s[1][i]);
            return to;
        }))).Value;
        if (wait) return made.GetAwaiter().GetResult();
        return made.IsCompletedSuccessfully ? made.Result : null;
    }

    public void Dispose()
    {
        _stop.Cancel();
        // The one that fills it may still be writing.
        Ready.ContinueWith(_ => _file.Dispose(), TaskScheduler.Default);
    }
}

/// <summary>The sounds of the files that are used in any open project. A file is unpacked once.</summary>
public sealed class SoundShelf : IDisposable
{
    readonly Lock _lock = new();
    readonly Dictionary<string, SoundTape> _tapes = new(StringComparer.OrdinalIgnoreCase);
    bool _closed;

    public event Action? Changed;

    public SoundTape? Of(TimeClip c)
    {
        if (!(c.Kind == ClipKind.Sound || c is { Kind: ClipKind.Video, HasSound: true })) return null;
        lock (_lock)
        {
            if (_closed) return null;
            if (_tapes.TryGetValue(c.File, out var has)) return has;
            if (!File.Exists(c.File)) return null;
            try
            {
                var made = new SoundTape(c.File);
                made.Grew += () => Changed?.Invoke();
                return _tapes[c.File] = made;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Write($"VideoMacro could not make a temporary file: {e.Message}");
                return null;
            }
        }
    }

    /// <summary>Lets go of the files that no project uses any more.</summary>
    public void Keep(IEnumerable<string> files)
    {
        var used = files.ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<SoundTape> gone = [];
        lock (_lock)
            foreach (string f in _tapes.Keys.Where(f => !used.Contains(f)).ToList())
            {
                gone.Add(_tapes[f]);
                _tapes.Remove(f);
            }
        foreach (var t in gone) t.Dispose();
    }

    /// <summary>The file has changed, so it is read again.</summary>
    public void Forget(string file)
    {
        SoundTape? old;
        lock (_lock) _tapes.Remove(file, out old);
        old?.Dispose();
        Changed?.Invoke();
    }

    public void Dispose()
    {
        lock (_lock) _closed = true;
        Keep([]);
    }

    // --- everything together -----------------------------------------------------------

    /// <summary>The sound of a project from a place, in samples from its start.</summary>
    public void Mix(VideoDoc d, long at, Span<float> into, bool wait)
    {
        into.Clear();
        var part = new float[into.Length];
        int n = into.Length / 2;
        var places = d.Places();
        foreach (var (i, p) in places.Index())
            Add(p, i + 1 < places.Count ? places[i + 1].Passage : 0, into, part);
        foreach (var c in d.Layers.Concat(d.Sounds)) Add(new(c, c.Start, c.End, 0), 0, into, part);
        for (int i = 0; i < into.Length; i++) into[i] = Math.Clamp(into[i], -1, 1);

        void Add(Placed p, long goes, Span<float> into, float[] part)
        {
            var c = p.Clip;
            long start = Samples(p.Start), end = Samples(p.End);
            if (!c.IsHeard || end <= at || start >= at + n || Of(c) is not { } tape) return;
            if (wait) tape.Ready.Wait();
            int a = (int)Math.Max(0, start - at), b = (int)Math.Min(n, end - at);
            tape.Read((long)Math.Round(Samples(c.From) / c.Speed) + at + a - start, part.AsSpan(a * 2, (b - a) * 2), c.Speed, wait);
            // Squared, because that sounds even to the ear.
            float volume = c.Volume * c.Volume / 10000f;
            long come = Samples(c.FadeIn), go = Samples(c.FadeOut), over = Samples(p.Passage), under = Samples(goes);
            for (int i = a; i < b; i++)
            {
                long here = at + i - start, left = end - at - i;
                float v = volume;
                if (here < come) v *= (float)here / come;
                if (left < go) v *= (float)left / go;
                // Two that change into each other are together as loud as one.
                if (here < over) v *= MathF.Sin(MathF.PI / 2 * here / over);
                if (left < under) v *= MathF.Sin(MathF.PI / 2 * left / under);
                into[i * 2] += part[i * 2] * v;
                into[i * 2 + 1] += part[i * 2 + 1] * v;
            }
        }
    }

    public static long Samples(long time) => (long)Math.Round((double)time * SoundTape.Rate / VideoDoc.Second);
}

/// <summary>Where the sound of the preview goes.</summary>
public interface IVideoSpeaker : IDisposable
{
    /// <param name="fill">Asked for the next samples, in two channels.</param>
    void Start(Action<Span<float>> fill);
}

/// <summary>An output of this computer.</summary>
#pragma warning disable CA1416 // It is made only in Windows.
public sealed class WindowsVideoSpeaker(string output) : IVideoSpeaker
{
    sealed class Filler(Action<Span<float>> fill) : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SoundTape.Rate, 2);
        public int Read(Span<float> buffer)
        {
            fill(buffer);
            return buffer.Length;
        }
    }

    NAudio.CoreAudioApi.MMDevice? _device;
    WasapiPlayer? _player;

    public void Start(Action<Span<float>> fill)
    {
        _device = Sounds.Find(output);
        _player = new WasapiPlayerBuilder().WithDevice(_device).WithSharedMode().WithEventSync().WithLatency(60).Build();
        _player.Init(new Filler(fill).ToWaveProvider());
        _player.Play();
    }

    public void Dispose()
    {
        _player?.Dispose();
        _device?.Dispose();
    }
}
#pragma warning restore CA1416
