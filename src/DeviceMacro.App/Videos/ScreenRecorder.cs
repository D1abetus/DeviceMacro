using System.Diagnostics;
using System.Runtime.InteropServices;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.App.Videos;

/// <summary>What is recorded: a part of the screen, or a window wherever it goes.</summary>
public sealed record ScreenPlace(string Name, Area Area, nint Window = 0);

/// <summary>One recording of the screen.</summary>
public sealed class ScreenTake
{
    public required ScreenPlace Place { get; init; }
    public required string File { get; init; }
    /// <summary>The VideoMacro that started it. Null when it was a button or a macro.</summary>
    public object? By { get; init; }
    /// <summary>It opens in VideoMacro when it is ready, on the taskbar if it is minimized.</summary>
    public bool Opens { get; internal set; }
    public bool Minimized { get; internal set; }
    public double Seconds => Volatile.Read(ref _time) / (double)VideoDoc.Second;
    public bool Paused => _paused;
    /// <summary>What did not go as it was wanted, such as a microphone that was not found.</summary>
    public string? Note { get; internal set; }

    internal long _time;
    internal volatile bool _paused, _ending;
    /// <summary>The time of the recording, which stands still during a pause.</summary>
    internal readonly Stopwatch Clock = new();
    internal readonly CancellationTokenSource Stop = new();
    internal Task<bool> Work = Task.FromResult(false);
}

/// <summary>Adds the sounds of many devices together, each at its own time. Two channels.</summary>
sealed class SoundMix(int devices)
{
    const int Rate = VideoIo.SoundRate, Room = Rate * 8;
    /// <summary>A device may be this much before or after the clock. Small differences are not heard, but mending them would be.</summary>
    const int Loose = Rate / 10;
    readonly float[] _ring = new float[Room * 2];
    readonly long[] _at = [.. Enumerable.Repeat(-1L, devices)];
    readonly Lock _lock = new();
    long _out;

    /// <param name="end">The time now, when the block has just been heard, in samples.</param>
    public void Add(int device, ReadOnlySpan<float> block, long end)
    {
        lock (_lock)
        {
            int n = block.Length / 2;
            long start = end - n;
            if (_at[device] < 0 || Math.Abs(start - _at[device]) > Loose) _at[device] = Math.Max(0, start);
            for (int i = 0; i < n; i++)
            {
                long to = _at[device] + i;
                if (to < _out || to >= _out + Room) continue;
                _ring[to % Room * 2] += block[i * 2];
                _ring[to % Room * 2 + 1] += block[i * 2 + 1];
            }
            _at[device] += n;
        }
    }

    /// <summary>What was heard before a time and has not been taken yet, and where it begins.</summary>
    public (short[] Samples, long At) Take(long until)
    {
        lock (_lock)
        {
            long from = _out;
            int n = (int)Math.Clamp(until - _out, 0, Room);
            var all = new short[n * 2];
            for (int i = 0; i < n; i++, _out++)
                for (int k = 0; k < 2; k++)
                {
                    ref float s = ref _ring[_out % Room * 2 + k];
                    all[i * 2 + k] = (short)Math.Clamp(MathF.Round(s * 32767), short.MinValue, short.MaxValue);
                    s = 0;
                }
            return (all, from);
        }
    }
}

/// <summary>Records the screen with its sound to a video. One recording at a time.</summary>
public sealed partial class ScreenRecorder : IScreenRecorder, IDisposable
{
    /// <summary>Smaller pictures can't be packed.</summary>
    const int Smallest = 64;
    /// <summary>The recording ends when the disk has less room than this.</summary>
    const long Spare = 500_000_000;
    /// <summary>The sound comes a little later than the picture of the same moment.</summary>
    const long Late = VideoDoc.Second * 3 / 10;

    readonly IAudioFinder? _audio;
    readonly Func<ScreenSettings> _settings;
    readonly IScreenEyes _eyes;
    readonly SemaphoreSlim _one = new(1);
    volatile ScreenTake? _now;
    bool _disposed;

    /// <summary>Takes the place of Windows in the tests.</summary>
    internal static IScreenEyes? OtherEyes { get; set; }
    internal IScreenEyes Eyes => _eyes;

    public ScreenRecorder(IAudioFinder? audio, Func<ScreenSettings> settings) => (_audio, _settings, _eyes) = (audio, settings, OtherEyes ?? new WindowsScreenEyes());

    /// <summary>The recording that goes on now.</summary>
    public ScreenTake? Now => _now is { _ending: false } t ? t : null;

    public event Action<ScreenTake>? Started;
    public event Action<ScreenTake>? PauseChanged;
    /// <summary>The file is ready.</summary>
    public event Action<ScreenTake>? Saved;
    public event Action<ScreenTake, string>? Failed;
    /// <summary>The recording is over, and its file may still be on its way.</summary>
    public event Action<ScreenTake>? Ended;

    public bool Begins(MacroStep s) => Now == null && s.Turn != Turn.Off && !(s.Turn == Turn.On && s.Pauses == true);

    public async Task<string?> Do(MacroStep s, Area? drawn, CancellationToken stop)
    {
        bool pauses = s.Pauses == true;
        if (Now is not { } now)
        {
            if (!Begins(s)) return null;
            await Start(PlaceOf(s, drawn), s.To is { Length: > 0 } to ? to : null, null, s.Shot == ShotAfter.SaveAndOpen, s.OpensMinimized == true, stop);
            return null;
        }
        if (s.Turn == Turn.On || pauses && s.Turn != Turn.Off)
        {
            SetPaused(now, s.Turn == Turn.On ? pauses : !now.Paused);
            return null;
        }
        // The step that ends it tells what is done then.
        (now.Opens, now.Minimized) = (s.Shot == ShotAfter.SaveAndOpen, s.OpensMinimized == true);
        return await End(now).WaitAsync(stop) ? now.File : null;
    }

    /// <summary>The screen with the mouse, unless a screen was chosen.</summary>
    /// <param name="number">From the left, from 1. 0 is all of them.</param>
    internal ScreenPlace Screen(int? number)
    {
        var all = _eyes.Screens();
        if (all.Count == 0) throw new InvalidOperationException("No screen was found.");
        if (number == 0 && all.Count > 1)
        {
            var (x, y) = (all.Min(a => a.X), all.Min(a => a.Y));
            return new("all screens", new(x, y, all.Max(a => a.X + a.Width) - x, all.Max(a => a.Y + a.Height) - y));
        }
        if (number > all.Count) throw new InvalidOperationException($"There is no screen {number}. This computer has {all.Count}.");
        int at = number is > 0 and int n ? n - 1 : _eyes.Mouse() is var (mx, my) ? Math.Max(0, all.ToList().FindIndex(a => mx >= a.X && mx < a.X + a.Width && my >= a.Y && my < a.Y + a.Height)) : 0;
        return new(all.Count == 1 ? "the screen" : $"screen {at + 1}", all[at]);
    }

    ScreenPlace PlaceOf(MacroStep s, Area? drawn) => s.Area switch
    {
        SearchArea.Window => WindowPlace(_eyes.Front()),
        SearchArea.Drawn => new("an area", drawn ?? throw new InvalidOperationException("No area was drawn on the screen.")),
        SearchArea.Region when s.Region is [var x, var y, var w, var h] => new("an area", new(x, y, w, h)),
        _ => Screen(s.Count)
    };

    internal ScreenPlace WindowPlace(nint window) => new(_eyes.Windows().FirstOrDefault(w => w.Handle == window)?.Title is { Length: > 0 } title ? $"\"{title}\"" : "a window",
        _eyes.AreaOf(window) ?? throw new InvalidOperationException("The window does not show now, so it can't be recorded."), window);

    /// <summary>Returns when the recording runs. Throws when it can't be started.</summary>
    public async Task Start(ScreenPlace place, string? folder, object? by, bool opens, bool minimized, CancellationToken stop = default)
    {
        await _one.WaitAsync(stop);
        try
        {
            if (_disposed || Now != null) return;
            // The file of the one before is made ready first.
            if (_now is { } before) await before.Work;
            var how = _settings();
            var ready = new TaskCompletionSource();
            folder ??= how.Folder is { Length: > 0 } chosen ? chosen : Paths.Videos;
            var area = Inside(place.Area);
            if (area.Width < Smallest || area.Height < Smallest) throw new InvalidOperationException($"The area is too small for a video. It must be at least {Smallest} × {Smallest} pixels.");
            Directory.CreateDirectory(folder);
            var take = new ScreenTake { Place = place with { Area = area }, File = FreeName(folder), By = by, Opens = opens, Minimized = minimized };
            take.Work = Task.Factory.StartNew(() => Run(take, how, ready), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            _now = take;
            try { await ready.Task; }
            catch
            {
                await take.Work;
                _now = null;
                throw;
            }
        }
        finally { _one.Release(); }
        if (Now is { } t) Started?.Invoke(t);
    }

    /// <summary>Only what is on the screens, in even pixels, because videos have a color for each four pixels.</summary>
    Area Inside(Area a)
    {
        var all = Screen(0).Area;
        a = a.Within(all);
        return a with { Width = a.Width & ~1, Height = a.Height & ~1 };
    }

    static string FreeName(string folder)
    {
        string name = $"Recording {DateTime.Now:yyyy-MM-dd HH.mm.ss}", file = Path.Combine(folder, name + ".mp4");
        for (int i = 2; File.Exists(file); i++) file = Path.Combine(folder, $"{name} ({i}).mp4");
        return file;
    }

    public void SetPaused(ScreenTake take, bool paused)
    {
        lock (take.Clock)
        {
            if (take._ending || take.Paused == paused) return;
            take._paused = paused;
            if (paused) take.Clock.Stop();
            else take.Clock.Start();
        }
        PauseChanged?.Invoke(take);
    }

    /// <summary>Ends the recording, and returns when its file is ready. False when there is none.</summary>
    public Task<bool> End(ScreenTake take)
    {
        take.Stop.Cancel();
        return take.Work;
    }

    /// <summary>The size of the video.</summary>
    internal static SKSizeI SizeOf(Area a, int most)
    {
        double scale = Math.Min(1, (double)VideoExport.Longest / Math.Max(a.Width, a.Height));
        if (most > 0) scale = Math.Min(scale, (double)most / Math.Min(a.Width, a.Height));
        return new(VideoProjects.Even((int)Math.Round(a.Width * scale)), VideoProjects.Even((int)Math.Round(a.Height * scale)));
    }

    [LibraryImport("winmm.dll")]
    private static partial uint timeBeginPeriod(uint ms);
    [LibraryImport("winmm.dll")]
    private static partial uint timeEndPeriod(uint ms);

    /// <summary>Returns whether there is a file.</summary>
    bool Run(ScreenTake take, ScreenSettings how, TaskCompletionSource ready)
    {
        if (OperatingSystem.IsWindows()) timeBeginPeriod(1);
        IVideoWriter? to = null;
        List<IAudioStream> heard = [];
        List<Thread> ears = [];
        string? wrong = null;
        long pictures = 0;
        var area = take.Place.Area;
        var size = SizeOf(area, how.Height);
        try
        {
            using var grab = _eyes.Open();
            Thread.CurrentThread.Priority = ThreadPriority.AboveNormal;
            if (how.ComputerSound) Hear(new("", true), "The sound of the computer");
            if (how.Microphone) Hear(new(how.MicrophoneName), "The microphone");
            void Hear(AudioSource source, string name)
            {
                try { heard.Add((_audio ?? throw new InvalidOperationException("no sound devices")).Open(source, VideoIo.SoundRate, 2)); }
                // The picture is still worth recording.
                catch (Exception e) { take.Note = $"{take.Note} {name} is not recorded: {e.Message}".Trim(); }
            }
            int fps = how.GoodFps;
            var format = new VideoFormat(size.Width, size.Height, fps, VideoExport.BitRate(size, fps, VideoQuality.Good), heard.Count > 0, how.Hardware);
            try { to = VideoIo.Create(take.File, format); }
            catch (Exception e) when (how.Hardware && e is not PlatformNotSupportedException)
            {
                to = VideoIo.Create(take.File, format with { Hardware = false });
                take.Note = $"{take.Note} The graphics card could not pack the video, so the processor does it.".Trim();
            }
            // The first picture is there before anyone hears that the recording runs.
            var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
            using var waiting = new SKBitmap(info);
            waiting.Erase(SKColors.Black);
            using var draws = new SKCanvas(waiting);
            using var smooth = new SKPaint { FilterQuality = SKFilterQuality.Medium };
            Look();
            var mix = new SoundMix(heard.Count);
            take.Clock.Start();
            foreach (var (i, h) in heard.Index())
            {
                var ear = new Thread(() => Listen(take, h, i, mix)) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "Sound of the screen recording" };
                ears.Add(ear);
                ear.Start();
            }
            ready.TrySetResult();

            long last = 0, left = 0, looked = 0;
            while (!take.Stop.IsCancellationRequested)
            {
                long time = Time(take), now = time * fps / VideoDoc.Second;
                if (take.Paused || now <= last)
                {
                    int ms = take.Paused ? 20 : (int)Math.Clamp(((last + 1) * VideoDoc.Second / fps - time) / 10_000, 1, 20);
                    take.Stop.Token.WaitHandle.WaitOne(ms);
                    continue;
                }
                Write(last, now);
                left += now - last - 1;
                last = now;
                Look();
                if (time - looked > 5 * VideoDoc.Second)
                {
                    looked = time;
                    if (Room(take.File) < Spare)
                    {
                        take.Note = $"{take.Note} The recording ended, because the disk is almost full.".Trim();
                        break;
                    }
                }
            }
            take._ending = true;
            long end = Math.Max(last + 1, Time(take) * fps / VideoDoc.Second);
            Ended?.Invoke(take);
            Write(last, end);
            if (heard.Count > 0) Sound(end * VideoDoc.Second / fps);
            to.Finish();
            if (end > fps * 3 && left > end * 0.15) take.Note = $"{take.Note} The computer could not keep up, so the video may not be smooth. A smaller picture or fewer pictures per second in VideoMacro's Record the screen helps.".Trim();

            long At(long n) => n * VideoDoc.Second / fps;
            void Write(long from, long until)
            {
                if (heard.Count > 0) Sound(At(until) - Late);
                to!.Picture(waiting, At(from), At(until) - At(from));
                pictures++;
                Volatile.Write(ref take._time, At(until));
            }
            void Sound(long until)
            {
                var (samples, at) = mix.Take(until * VideoIo.SoundRate / VideoDoc.Second);
                if (samples.Length > 0) to!.Sound(samples, at * VideoDoc.Second / VideoIo.SoundRate);
            }
            void Look()
            {
                var place = take.Place.Window == 0 ? area : _eyes.AreaOf(take.Place.Window) is { } there ? Inside(there) : default;
                // Nothing of it shows, so the last picture stays.
                if (place.Width < 2 || place.Height < 2 || grab.Take(place, how.Cursor) is not { } seen) return;
                if (seen.Width == size.Width && seen.Height == size.Height) Copy(seen, waiting);
                else
                {
                    // A window that has another size now is fitted in the same picture.
                    float scale = Math.Min((float)size.Width / seen.Width, (float)size.Height / seen.Height), w = seen.Width * scale, h = seen.Height * scale;
                    draws.Clear(SKColors.Black);
                    draws.DrawBitmap(seen, SKRect.Create((size.Width - w) / 2, (size.Height - h) / 2, w, h), smooth);
                    draws.Flush();
                }
            }
        }
        catch (Exception e)
        {
            wrong = e.Message;
            if (!ready.TrySetException(e)) Log.Write($"The recording of the screen failed: {e}");
        }
        finally
        {
            take._ending = true;
            take.Stop.Cancel();
            foreach (var e in ears) e.Join(2000);
            foreach (var h in heard) h.Dispose();
            to?.Dispose();
            if (OperatingSystem.IsWindows()) timeEndPeriod(1);
        }
        if (wrong != null && ready.Task.IsFaulted)
        {
            Delete(take.File);
            return false;
        }
        if (wrong != null)
        {
            if (pictures == 0) Delete(take.File);
            Ended?.Invoke(take);
            Failed?.Invoke(take, wrong);
            return false;
        }
        Saved?.Invoke(take);
        return true;
    }

    static void Delete(string file)
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static long Room(string file)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(file))!).AvailableFreeSpace; }
        // A folder on the network, for example.
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return long.MaxValue; }
    }

    static long Time(ScreenTake take) { lock (take.Clock) return take.Clock.Elapsed.Ticks; }

    static unsafe void Copy(SKBitmap from, SKBitmap to)
    {
        byte* a = (byte*)from.GetPixels(), b = (byte*)to.GetPixels();
        int row = from.Width * 4;
        for (int y = 0; y < from.Height; y++) Buffer.MemoryCopy(a + (long)y * from.RowBytes, b + (long)y * to.RowBytes, row, row);
    }

    static void Listen(ScreenTake take, IAudioStream from, int device, SoundMix mix)
    {
        var block = new float[VideoIo.SoundRate / 50 * 2];
        try
        {
            while (true)
            {
                from.Read(block, take.Stop.Token);
                // The device goes on during a pause, so what comes then is thrown away.
                if (!take.Paused) mix.Add(device, block, Time(take) * VideoIo.SoundRate / VideoDoc.Second);
            }
        }
        catch (OperationCanceledException) { }
        // The picture goes on without it.
        catch (Exception e) { take.Note = $"{take.Note} The sound stopped: {e.Message}".Trim(); }
    }

    /// <summary>The video is made ready before the app ends.</summary>
    public void Dispose()
    {
        _disposed = true;
        if (_now is not { } t) return;
        t.Opens = false;
        End(t).Wait(TimeSpan.FromSeconds(20));
    }
}
