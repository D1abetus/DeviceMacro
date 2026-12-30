using System.Diagnostics;
using System.Runtime.InteropServices;
using DeviceMacro.Core;
using NAudio.CoreAudioApi;
using NAudio.Wave;

// Everything here returns before it reaches Windows functions on other systems, where only the tests run.
#pragma warning disable CA1416

namespace DeviceMacro.App;

/// <summary>Opens microphones, what an output plays, and the sound of one program.</summary>
public sealed class AudioFinder : IAudioFinder
{
    public static bool CanHearOneProgram => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);

    public IAudioStream Open(AudioSource source, int rate, int channels = 1)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Sound works only on Windows.");
        try { return new AudioInput(source, rate, channels); }
        catch (Exception e) when (!source.Playing && e.HResult == unchecked((int)0x80070005))
        {
            throw new InvalidOperationException("Windows does not allow the microphone. Allow desktop apps under Settings, Privacy and security, Microphone.", e);
        }
    }
}

sealed class AudioInput : IAudioStream
{
    readonly WasapiRecorder _recorder;
    readonly MMDevice? _device;
    readonly Process? _program;
    readonly bool _playing;
    readonly int _channels;
    /// <summary>Samples in a second, of all channels together.</summary>
    readonly int _rate;
    readonly object _gate = new();
    readonly Queue<float> _waiting = [];
    Exception? _ended;
    bool _stopped;
    /// <summary>The time, in ticks of the stopwatch, up to which sound has been handed out.</summary>
    long _until;

    public string Name { get; }

    public AudioInput(AudioSource source, int rate, int channels)
    {
        (_playing, _rate, _channels) = (source.Playing, rate * channels, channels);
        try
        {
            if (source.Program is { } program)
            {
                if (!AudioFinder.CanHearOneProgram) throw new InvalidOperationException("Listening to one window needs Windows 10 version 2004 or newer.");
                if (program.Length == 0) throw new InvalidOperationException("Choose the window to listen to first.");
                var open = Windows.List();
                var w = Windows.Match(open, program, source.Title ?? "") ?? Windows.Match(open, program, "") ?? throw new InvalidOperationException($"{program} is not open. Open it or choose another window.");
                _program = Process.GetProcessById(w.ProcessId);
                Name = w.Title;
                _recorder = Start(b => b.WithProcessLoopback((uint)w.ProcessId, ProcessLoopbackMode.IncludeTargetProcessTree));
            }
            else
            {
                _device = Sounds.Find(source.Device, source.Playing ? DataFlow.Render : DataFlow.Capture);
                Name = _device.FriendlyName;
                _recorder = Start(b => source.Playing ? b.WithDevice(_device).WithLoopbackCapture() : b.WithDevice(_device));
            }
        }
        catch
        {
            _device?.Dispose();
            _program?.Dispose();
            throw;
        }
    }

    /// <summary>Windows changes the sound to the wanted rate by itself. Some systems take only whole numbers for one program's sound.</summary>
    WasapiRecorder Start(Func<WasapiRecorderBuilder, WasapiRecorderBuilder> from)
    {
        WasapiRecorder Try(WaveFormat format, bool numbers)
        {
            var r = from(new WasapiRecorderBuilder().WithSharedMode().WithEventSync().WithBufferLength(100).WithFormat(format)).BuildAsync().GetAwaiter().GetResult();
            r.DataAvailable += (sound, flags, _, _) => Take(sound, (flags & AudioClientBufferFlags.Silent) != 0, numbers);
            r.RecordingStopped += (_, e) =>
            {
                lock (_gate)
                {
                    (_stopped, _ended) = (true, e.Exception);
                    Monitor.PulseAll(_gate);
                }
            };
            try { r.StartRecording(); }
            catch
            {
                r.Dispose();
                throw;
            }
            return r;
        }
        try { return Try(WaveFormat.CreateIeeeFloatWaveFormat(_rate / _channels, 2), false); }
        catch (Exception e) when (_program != null)
        {
            Log.Write($"Sound of one program as decimals: {e.Message}");
            lock (_gate) (_stopped, _ended) = (false, null);
            return Try(new WaveFormat(_rate / _channels, 16, 2), true);
        }
    }

    void Add(float left, float right)
    {
        if (_channels == 1) _waiting.Enqueue((left + right) / 2);
        else
        {
            _waiting.Enqueue(left);
            _waiting.Enqueue(right);
        }
    }

    void Take(ReadOnlySpan<byte> sound, bool silent, bool numbers)
    {
        lock (_gate)
        {
            // Silence comes with a mark and may hold leftovers instead of zeros.
            if (numbers)
            {
                var x = MemoryMarshal.Cast<byte, short>(sound);
                for (int i = 0; i + 1 < x.Length; i += 2) Add(silent ? 0 : x[i] / 32768f, silent ? 0 : x[i + 1] / 32768f);
            }
            else
            {
                var x = MemoryMarshal.Cast<byte, float>(sound);
                for (int i = 0; i + 1 < x.Length; i += 2) Add(silent ? 0 : x[i], silent ? 0 : x[i + 1]);
            }
            // Recognizing speech takes a moment, and what is said meanwhile must not be lost.
            // A macro that comes late is of no use, so there the reader catches up when it has fallen behind.
            if (_waiting.Count > (_playing ? _rate / 2 : _rate * 30))
                for (int keep = _playing ? _rate / 10 : _rate * 30; _waiting.Count > keep;) _waiting.Dequeue();
            Monitor.PulseAll(_gate);
        }
    }

    public void Read(Span<float> block, CancellationToken stop)
    {
        long second = Stopwatch.Frequency, now = Stopwatch.GetTimestamp();
        if (_until < now - second / 5) _until = now;
        long end = _until + block.Length * second / _rate;
        // Windows sends nothing while nothing plays, so silence is filled in by the clock. A microphone always sends something.
        long late = _playing ? end + second * 3 / 100 : now + 5 * second;
        lock (_gate)
        {
            while (_waiting.Count < block.Length)
            {
                stop.ThrowIfCancellationRequested();
                if (_stopped) throw new InvalidOperationException($"{Name} stopped sending sound. {_ended?.Message}".Trim());
                if (_program is { HasExited: true }) throw new InvalidOperationException($"{Name} was closed.");
                double left = (late - Stopwatch.GetTimestamp()) * 1000.0 / second;
                if (left <= 0) break;
                Monitor.Wait(_gate, Math.Clamp((int)left, 1, 100));
            }
            if (!_playing && _waiting.Count < block.Length) throw new InvalidOperationException($"{Name} stopped sending sound.");
            for (int i = 0; i < block.Length; i++) block[i] = _waiting.TryDequeue(out float x) ? x : 0;
        }
        _until = end;
        stop.ThrowIfCancellationRequested();
    }

    public void Dispose()
    {
        _recorder.Dispose();
        _device?.Dispose();
        _program?.Dispose();
    }
}
