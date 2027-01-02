using DeviceMacro.Core;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

// Everything here returns before it reaches Windows functions on other systems, where only the tests run.
#pragma warning disable CA1416

namespace DeviceMacro.App;

/// <summary>Plays sound files on one output of this computer, or on two at once. A microphone can be mixed into the second.</summary>
public sealed class Sounds : ISoundPlayer, IDisposable
{
    sealed record Playing(WasapiPlayer Out, WaveStream File, MMDevice Device)
    {
        public readonly TaskCompletionSource Over = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    const int Most = 32;
    static readonly string[] Endings = [".wav", ".mp3", ".flac", ".ogg", ".m4a", ".aac", ".wma"];
    public static bool IsSound(string file) => Endings.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

    readonly Lock _lock = new();
    readonly List<Playing> _playing = [];
    bool _disposed;

    /// <summary>Name of the output, or empty for the one Windows uses.</summary>
    volatile string _output = "";
    /// <summary>A second output, or null for none.</summary>
    volatile string? _second;
    string? _input;
    Microphone? _microphone;

    public event Action<string>? Problem;

    public void Use(string? input, string output, string? second)
    {
        (_output, bool same) = (output, input == _input && second == _second);
        (_input, _second) = (input, second);
        if (same) return;
        var old = _microphone;
        _microphone = null;
        // Closing waits for Windows, so not on the window's thread.
        var next = input != null && second != null && OperatingSystem.IsWindows() ? new Microphone(input, second, text => Problem?.Invoke(text)) : null;
        _microphone = next;
        Task.Run(() =>
        {
            old?.Dispose();
            next?.Start();
        });
    }

    public static List<string> Outputs() => Names(DataFlow.Render);
    public static List<string> Inputs() => Names(DataFlow.Capture);

    /// <summary>Names of the devices that are connected now.</summary>
    static List<string> Names(DataFlow flow)
    {
        var names = new List<string>();
        if (!OperatingSystem.IsWindows()) return names;
        using var all = new MMDeviceEnumerator();
        foreach (var d in all.EnumerateAudioEndPoints(flow, DeviceState.Active))
        {
            names.Add(d.FriendlyName);
            d.Dispose();
        }
        return names;
    }

    public Task Play(string file, int volume, CancellationToken stop = default, PauseGate? pause = null, string? only = null, SoundShape? shape = null)
    {
        if (!OperatingSystem.IsWindows()) return Task.CompletedTask;
        file = Environment.ExpandEnvironmentVariables(file.Trim().Trim('"'));
        if (!File.Exists(file)) throw new FileNotFoundException($"The sound file {file} was not found.");
        if (only != null) return Start(file, volume, only, stop, pause, shape);
        string output = _output;
        var first = Start(file, volume, output, stop, pause, shape);
        return _second is { } second && second != output ? Task.WhenAll(first, Start(file, volume, second, stop, pause, shape)) : first;
    }

    public Task Preview(string file, string? output = null, CancellationToken stop = default) => Start(file, 100, output ?? _output, stop);

    /// <summary>WAV files are read directly. Windows itself decodes the others.</summary>
    internal static WaveStream Read(string file)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        return Path.GetExtension(file).Equals(".wav", StringComparison.OrdinalIgnoreCase) ? new WaveFileReader(file) : new MediaFoundationReader(file);
    }

    internal static MMDevice Find(string name, DataFlow flow = DataFlow.Render)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var all = new MMDeviceEnumerator();
        if (name.Length == 0) return all.GetDefaultAudioEndpoint(flow, Role.Multimedia);
        MMDevice? found = null;
        foreach (var d in all.EnumerateAudioEndPoints(flow, DeviceState.Active))
        {
            if (found == null && d.FriendlyName == name) found = d;
            else d.Dispose();
        }
        return found ?? throw new InvalidOperationException($"The sound device {name} is not connected.");
    }

    /// <summary>Reads a sound file of any kind as one channel at the rate that sounds are compared in.</summary>
    public static float[] Decode(string file)
    {
        const int longest = 60;
        using var sound = Read(file);
        if (sound.TotalTime.TotalSeconds > longest) throw new InvalidDataException("The file is longer than one minute.");
        var samples = sound.ToSampleProvider();
        if (samples.WaveFormat.SampleRate != SoundFeatures.Rate) samples = new WdlResamplingSampleProvider(samples, SoundFeatures.Rate);
        int channels = samples.WaveFormat.Channels;
        var part = new float[4800 * channels];
        var all = new List<float>();
        for (int n; (n = samples.Read(part)) > 0;)
            for (int i = 0; i + channels <= n; i += channels) all.Add(part.AsSpan(i, channels).ToArray().Average());
        return [.. all];
    }

    Task Start(string file, int volume, string output, CancellationToken stop, PauseGate? pause = null, SoundShape? shape = null)
    {
        if (!OperatingSystem.IsWindows()) return Task.CompletedTask;
        MMDevice? device = null;
        WaveStream? sound = null;
        WasapiPlayer? player = null;
        try
        {
            device = Find(output);
            sound = Read(file);
            player = new WasapiPlayerBuilder().WithDevice(device).WithSharedMode().WithEventSync().WithLatency(60).Build();
            // Squared, because that sounds even to the ear.
            var reader = sound;
            var shaped = shape == null ? null : new ShapedSound(sound.ToSampleProvider(), () => reader.Position = 0, shape);
            player.Init(new VolumeSampleProvider(shaped ?? sound.ToSampleProvider()) { Volume = volume * volume / 10000f }.ToWaveProvider());
            var p = new Playing(player, sound, device);
            // Not on the sound's own thread, which has to end first.
            player.PlaybackStopped += (_, e) => Task.Run(() =>
            {
                if (e.Exception != null) Log.Write($"Sound stopped: {e.Exception.Message}");
                End(p);
            });
            Playing? oldest = null;
            lock (_lock)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(Sounds));
                _playing.Add(p);
                if (_playing.Count > Most) oldest = _playing[0];
            }
            if (oldest != null) End(oldest);
            player.Play();
            // Closing waits for the sound's thread, so not on the thread that stops it.
            var asked = stop.Register(() => Task.Run(() =>
            {
                // One that stands still can't be heard going quiet.
                if (shape is { FadeOut: > 0 } && pause is not { On: true }) shaped!.GoQuiet();
                else End(p);
            }));
            // Pausing waits for Windows as well. Whichever comes last reads what is wanted now.
            void Follow() => Task.Run(() => Hold(p, pause!));
            if (pause != null)
            {
                pause.Changed += Follow;
                if (pause.On) Follow();
            }
            p.Over.Task.ContinueWith(_ =>
            {
                asked.Dispose();
                if (pause != null) pause.Changed -= Follow;
            }, TaskScheduler.Default);
            return p.Over.Task;
        }
        catch
        {
            lock (_lock) _playing.RemoveAll(p => p.Out == player);
            player?.Dispose();
            sound?.Dispose();
            device?.Dispose();
            throw;
        }
    }

    /// <summary>Makes a sound stand still or go on, as the gate says now.</summary>
    void Hold(Playing p, PauseGate gate)
    {
        lock (p)
        {
            lock (_lock) if (!_playing.Contains(p)) return;
            if (!OperatingSystem.IsWindows()) return;
            try
            {
                if (gate.On && p.Out.PlaybackState == PlaybackState.Playing) p.Out.Pause();
                else if (!gate.On && p.Out.PlaybackState == PlaybackState.Paused) p.Out.Play();
            }
            catch (Exception e) { Log.Write($"Pausing a sound failed: {e.Message}"); }
        }
    }

    void End(Playing p)
    {
        lock (_lock)
            if (!_playing.Remove(p)) return;
        try
        {
            if (!OperatingSystem.IsWindows()) return;
            // Not in the middle of pausing it.
            lock (p) p.Out.Dispose();
            p.File.Dispose();
            p.Device.Dispose();
        }
        catch (Exception e) { Log.Write($"Closing a sound failed: {e.Message}"); }
        finally { p.Over.TrySetResult(); }
    }

    public void Stop()
    {
        Playing[] all;
        lock (_lock) all = [.. _playing];
        foreach (var p in all) End(p);
    }

    public void Dispose()
    {
        lock (_lock) _disposed = true;
        _microphone?.Dispose();
        Stop();
    }

    /// <summary>For the check of the finished program: reads a file to its end and counts its samples.</summary>
    public static long Measure(string file)
    {
        using var sound = Read(file);
        var samples = sound.ToSampleProvider();
        var part = new float[4800];
        long total = 0;
        for (int n; (n = samples.Read(part)) > 0; total += n) { }
        return total;
    }
}

/// <summary>A sound that starts over without a pause, and comes and goes softly.</summary>
/// <param name="again">Puts the sound back to its start.</param>
sealed class ShapedSound(ISampleProvider from, Action again, SoundShape shape) : ISampleProvider
{
    long _heard;
    /// <summary>It has had some sound since its start.</summary>
    bool _found;
    volatile bool _quiet;
    long? _quietFrom;

    public WaveFormat WaveFormat => from.WaveFormat;

    /// <summary>It fades out from here and then ends. Can be called from any thread.</summary>
    public void GoQuiet() => _quiet = true;

    public int Read(Span<float> buffer)
    {
        int channels = WaveFormat.Channels, done = 0;
        long In(int ms) => Math.Max(1, (long)ms * WaveFormat.SampleRate / 1000);
        while (done < buffer.Length)
        {
            int n = from.Read(buffer[done..]);
            if (n > 0) _found = true;
            // A file without any sound must not go round for ever.
            else if (!shape.Loop || !_found) break;
            else
            {
                _found = false;
                again();
            }
            done += n;
        }
        if (_quiet) _quietFrom ??= _heard;
        long rise = In(shape.FadeIn), fall = In(shape.FadeOut);
        for (int i = 0; i < done / channels; i++, _heard++)
        {
            if (_quietFrom is { } since && _heard - since >= fall) return i * channels;
            float gain = shape.FadeIn > 0 && _heard < rise ? (float)_heard / rise : 1;
            if (_quietFrom is { } at) gain *= 1 - (float)(_heard - at) / fall;
            // Squared, because that sounds even to the ear.
            if (gain < 1) for (int c = 0; c < channels; c++) buffer[i * channels + c] *= gain * gain;
        }
        return done;
    }
}

/// <summary>Plays a microphone on an output for as long as this lives. A device that goes away is waited for.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
sealed class Microphone : IDisposable
{
    readonly string _input, _output;
    readonly Action<string> _problem;
    readonly Thread _thread;
    readonly ManualResetEventSlim _quit = new();
    readonly Lock _lock = new();
    bool _started;

    public Microphone(string input, string output, Action<string> problem)
    {
        (_input, _output, _problem) = (input, output, problem);
        _thread = new Thread(Loop) { IsBackground = true, Name = "Microphone" };
    }

    public void Start()
    {
        lock (_lock)
        {
            if (_started || _quit.IsSet) return;
            _started = true;
            _thread.Start();
        }
    }

    void Loop()
    {
        string last = "";
        while (!_quit.IsSet)
        {
            try
            {
                Run();
                last = "";
            }
            catch (Exception e)
            {
                // Said once, not on every try.
                if (e.Message != last) _problem($"The audio input can't be used: {e.Message} If Windows blocks it, allow desktop apps under Settings, Privacy and security, Microphone.");
                last = e.Message;
            }
            _quit.Wait(5000);
        }
    }

    void Run()
    {
        using var from = Sounds.Find(_input, DataFlow.Capture);
        using var to = Sounds.Find(_output);
        using var stopped = new ManualResetEventSlim();
        using var capture = new WasapiRecorderBuilder().WithDevice(from).WithSharedMode().WithEventSync().WithBufferLength(30).Build();
        // Full means late, so what is old is thrown away. The two devices never run at exactly the same speed.
        var waiting = new BufferedWaveProvider(capture.WaveFormat, TimeSpan.FromMilliseconds(200)) { DiscardOnBufferOverflow = true, ReadFully = true };
        using var player = new WasapiPlayerBuilder().WithDevice(to).WithSharedMode().WithEventSync().WithLatency(40).Build();
        Exception? why = null;
        capture.DataAvailable += (sound, flags, _, _) =>
        {
            if (waiting.BufferedDuration > TimeSpan.FromMilliseconds(150)) waiting.ClearBuffer();
            // Silence comes with a mark and may hold leftovers instead of zeros.
            if ((flags & AudioClientBufferFlags.Silent) == 0) waiting.AddSamples(sound);
        };
        void Ended(object? sender, StoppedEventArgs e)
        {
            why ??= e.Exception;
            try { stopped.Set(); }
            catch (ObjectDisposedException) { }
        }
        capture.RecordingStopped += Ended;
        player.PlaybackStopped += Ended;
        player.Init(waiting);
        capture.StartRecording();
        player.Play();
        Log.Write($"Audio input: {from.FriendlyName} is heard on {to.FriendlyName}");
        WaitHandle.WaitAny([_quit.WaitHandle, stopped.WaitHandle]);
        if (!_quit.IsSet && why != null) throw why;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _quit.Set();
            if (!_started) return;
        }
        _thread.Join(3000);
    }
}
