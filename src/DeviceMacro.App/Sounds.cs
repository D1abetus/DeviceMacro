using DeviceMacro.Core;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DeviceMacro.App;

/// <summary>Plays sound files on one output of this computer, or on two at once.</summary>
public sealed class Sounds : ISoundPlayer, IDisposable
{
    sealed record Playing(WasapiPlayer Out, WaveStream File, MMDevice Device);

    const int Most = 32;
    readonly Lock _lock = new();
    readonly List<Playing> _playing = [];
    bool _disposed;

    /// <summary>Name of the output, or empty for the one Windows uses.</summary>
    public string Output { get; set; } = "";
    /// <summary>A second output, or null for none.</summary>
    public string? Second { get; set; }

    /// <summary>Names of the outputs that are connected now.</summary>
    public static List<string> Outputs()
    {
        var names = new List<string>();
        if (!OperatingSystem.IsWindows()) return names;
        using var all = new MMDeviceEnumerator();
        foreach (var d in all.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            names.Add(d.FriendlyName);
            d.Dispose();
        }
        return names;
    }

    public void Play(string file, int volume)
    {
        if (!OperatingSystem.IsWindows()) return;
        file = Environment.ExpandEnvironmentVariables(file.Trim().Trim('"'));
        if (!File.Exists(file)) throw new FileNotFoundException($"The sound file {file} was not found.");
        Start(file, volume, Output);
        if (Second is { } second && second != Output) Start(file, volume, second);
    }

    /// <summary>WAV files are read directly. Windows itself decodes the others.</summary>
    static WaveStream Read(string file)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        return Path.GetExtension(file).Equals(".wav", StringComparison.OrdinalIgnoreCase) ? new WaveFileReader(file) : new MediaFoundationReader(file);
    }

    static MMDevice Find(string name)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var all = new MMDeviceEnumerator();
        if (name.Length == 0) return all.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        MMDevice? found = null;
        foreach (var d in all.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            if (found == null && d.FriendlyName == name) found = d;
            else d.Dispose();
        }
        return found ?? throw new InvalidOperationException($"The sound output {name} is not connected.");
    }

    void Start(string file, int volume, string output)
    {
        if (!OperatingSystem.IsWindows()) return;
        MMDevice? device = null;
        WaveStream? sound = null;
        WasapiPlayer? player = null;
        try
        {
            device = Find(output);
            sound = Read(file);
            player = new WasapiPlayerBuilder().WithDevice(device).WithSharedMode().WithEventSync().WithLatency(60).Build();
            // Squared, because that sounds even to the ear.
            player.Init(new VolumeSampleProvider(sound.ToSampleProvider()) { Volume = volume * volume / 10000f }.ToWaveProvider());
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

    void End(Playing p)
    {
        lock (_lock)
            if (!_playing.Remove(p)) return;
        try
        {
            if (!OperatingSystem.IsWindows()) return;
            p.Out.Dispose();
            p.File.Dispose();
            p.Device.Dispose();
        }
        catch (Exception e) { Log.Write($"Closing a sound failed: {e.Message}"); }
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
