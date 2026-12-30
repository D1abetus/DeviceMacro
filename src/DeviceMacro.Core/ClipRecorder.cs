using System.Text.Json.Serialization;

namespace DeviceMacro.Core;

/// <summary>What is recorded, and the folder that the clips go to.</summary>
/// <param name="ToMp3">Makes an MP3 file (second) of a WAV file (first). Null keeps the WAV file.</param>
/// <param name="Seconds">How long a clip is. Null records until it is stopped.</param>
public sealed record RecordingSetup(AudioSource Source, string Folder, Action<string, string>? ToMp3 = null, int? Seconds = null)
{
    /// <summary>One, or two for stereo.</summary>
    public int Channels { get; init; } = 1;
    public int Rate { get; init; } = ClipRecorder.Rate;
    /// <summary>Only what is louder than this many decibels is recorded, and the quiet moments are left out. Null records everything.</summary>
    public int? Above { get; init; }
}

/// <summary>Records sound to a file from one press to the next, or for a set time. There is one recording at a time, whichever button started it.</summary>
public sealed class ClipRecorder(IAudioFinder audio, Func<RecordingSetup> setup) : IDisposable
{
    public const int Rate = 48000;
    /// <summary>The rates that can be chosen.</summary>
    public static readonly int[] Rates = [16000, 22050, 44100, 48000, 96000];
    /// <summary>In pieces of 20 ms: what is kept from before a sound that starts the recording, so that its start is not cut, and after it.</summary>
    const int Before = 10, After = 25;
    /// <summary>A recording that was forgotten must not fill the disk.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromHours(1);

    readonly SemaphoreSlim _one = new(1);
    CancellationTokenSource? _stop;
    Task _work = Task.CompletedTask;
    bool _disposed;
    /// <summary>The file that is being recorded now.</summary>
    volatile string? _unfinished;

    /// <summary>The name of what is being recorded.</summary>
    public event Action<string>? Started;
    /// <summary>The file, and why the recording ended if nobody stopped it.</summary>
    public event Action<string, string?>? Saved;
    public event Action<string>? Failed;

    public bool Recording => !_work.IsCompleted;

    /// <summary>The window that started the recording that runs now or was the last. Null when it was a button or a macro.</summary>
    public object? By { get; private set; }

    /// <summary>How loud the last moment of the recording was, 0 to 1, and how long the recording is.</summary>
    public float Level => _level;
    public double Seconds => _seconds;
    /// <summary>The recording waits for a sound that is loud enough.</summary>
    public bool Waiting => _waiting;
    volatile bool _waiting;
    volatile float _level;
    double _seconds;

    /// <summary>Returns when the recording runs, or when its file is ready. Throws when the device can't be used.</summary>
    /// <param name="own">Used instead of the settings, when this starts a recording.</param>
    /// <param name="by">Who starts it, see <see cref="By"/>.</param>
    public async Task Do(Turn turn, CancellationToken cancel = default, RecordingSetup? own = null, object? by = null)
    {
        await _one.WaitAsync(cancel);
        try
        {
            if (Recording)
            {
                if (turn == Turn.On) return;
                _stop!.Cancel();
                await _work;
            }
            else if (turn != Turn.Off && !_disposed) await Task.Run(() =>
                {
                    By = by;
                    Start(own ?? setup());
                }, CancellationToken.None);
        }
        finally { _one.Release(); }
    }

    void Start(RecordingSetup how)
    {
        string folder = how.Folder;
        var input = audio.Open(how.Source, how.Rate, how.Channels);
        WavWriter? file = null;
        string path;
        try
        {
            Directory.CreateDirectory(folder);
            path = FreeName(folder);
            file = new(path, how.Rate, how.Channels);
        }
        catch
        {
            input.Dispose();
            throw;
        }
        _unfinished = path;
        (_level, _seconds, _waiting) = (0, 0, how.Above != null);
        _stop?.Dispose();
        var stop = (_stop = new()).Token;
        Started?.Invoke(input.Name);
        _work = Task.Factory.StartNew(() => Record(input, file, path, how, stop), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    void Record(IAudioStream input, WavWriter file, string path, RecordingSetup how, CancellationToken stop)
    {
        string? why = null;
        try
        {
            using (file)
            using (input)
            {
                var block = new float[how.Rate / 50 * how.Channels];
                // Only what is recorded counts, not the time that is waited for a sound.
                long left = (how.Seconds ?? (long)Longest.TotalSeconds) * how.Rate * how.Channels;
                double loud = how.Above is { } db ? Math.Pow(10, db / 20.0) : 0;
                var before = new Queue<float[]>();
                int after = 0;
                void Add(float[] piece)
                {
                    file.Add(piece);
                    left -= piece.Length;
                }
                try
                {
                    while (left > 0)
                    {
                        input.Read(block, stop);
                        float level = _level = block.Max(Math.Abs);
                        after = level >= loud ? After : after - 1;
                        if (_waiting = after < 0)
                        {
                            before.Enqueue([.. block]);
                            if (before.Count > Before) before.Dequeue();
                            continue;
                        }
                        while (before.TryDequeue(out var piece)) Add(piece);
                        Add(block);
                        _seconds = file.Seconds;
                    }
                    if (how.Seconds == null) why = "A clip can be one hour long.";
                }
                catch (OperationCanceledException) { }
                // What was recorded until then is still worth keeping.
                catch (Exception e) { why = e.Message; }
            }
            if (file.Samples > 0)
            {
                if (how.ToMp3 is { } toMp3)
                    try { path = Convert(path, toMp3); }
                    // The WAV file is still there, so nothing is lost.
                    catch (Exception e) { why = $"{why} It stayed a WAV file, because the MP3 file could not be made: {e.Message}".Trim(); }
                _unfinished = null;
                Saved?.Invoke(path, why);
                return;
            }
            File.Delete(path);
            Failed?.Invoke(why ?? (how.Above is { } least ? $"Nothing was louder than {least} dB, the level of sound activated recording." : "The recording was stopped before any sound came."));
        }
        catch (Exception e) { Failed?.Invoke(e.Message); }
    }

    /// <summary>The WAV file goes only when the whole MP3 file is ready.</summary>
    static string Convert(string wav, Action<string, string> toMp3)
    {
        string mp3 = Path.ChangeExtension(wav, ".mp3"), half = Path.ChangeExtension(wav, ".part.mp3");
        try
        {
            toMp3(wav, half);
            File.Move(half, mp3);
        }
        catch
        {
            File.Delete(half);
            throw;
        }
        File.Delete(wav);
        return mp3;
    }

    /// <summary>The newest finished clip in the folder, also from before a restart. Null when there is none.</summary>
    public string? Latest()
    {
        string folder = setup().Folder;
        string? now = _unfinished is { } file ? Path.GetFileNameWithoutExtension(file) : null;
        if (!Directory.Exists(folder)) return null;
        return new DirectoryInfo(folder).EnumerateFiles("Clip *")
            .Where(f => f.Extension.ToLowerInvariant() is ".wav" or ".mp3" && !f.Name.EndsWith(".part.mp3") && Path.GetFileNameWithoutExtension(f.Name) != now)
            .MaxBy(f => f.LastWriteTimeUtc)?.FullName;
    }

    static string FreeName(string folder)
    {
        string name = $"Clip {DateTime.Now:yyyy-MM-dd HH.mm.ss}", path = Path.Combine(folder, $"{name}.wav");
        for (int i = 2; File.Exists(path) || File.Exists(Path.ChangeExtension(path, ".mp3")); i++) path = Path.Combine(folder, $"{name} ({i}).wav");
        return path;
    }

    /// <summary>Saves what is being recorded.</summary>
    public void Dispose()
    {
        _disposed = true;
        try { _stop?.Cancel(); }
        catch (ObjectDisposedException) { }
        // Making an MP3 file of a long clip takes a while. If it is not enough, the WAV file remains.
        _work.Wait(15_000);
    }
}

public sealed partial class Config
{
    /// <summary>What "Record sound" records. Null follows the audio input.</summary>
    public string? ClipDevice { get; set; }
    /// <summary>The device is an output, and what it plays is recorded.</summary>
    public bool ClipPlaying { get; set; }
    /// <summary>Where the clips go. Null is a folder in the person's music.</summary>
    public string? ClipFolder { get; set; }

    /// <summary>A clip ends by itself after <see cref="ClipSeconds"/>. Otherwise it goes on until it is stopped.</summary>
    public bool ClipTimed { get; set; }
    public int ClipSeconds { get; set; } = 10;
    /// <summary>The clips are saved as MP3 instead of WAV.</summary>
    public bool ClipMp3 { get; set; }

    public bool ClipStereo { get; set; }
    public int ClipRate { get; set; } = ClipRecorder.Rate;
    /// <summary>Records only while it is louder than <see cref="ClipLevel"/>, in decibels.</summary>
    public bool ClipActivated { get; set; }
    public int ClipLevel { get; set; } = -50;
    /// <summary>ClipMacro shows in red where the sound is too loud.</summary>
    public bool ShowClipping { get; set; } = true;
    /// <summary>Where ClipMacro plays. Null is the output of all other sounds.</summary>
    public string? ClipOutput { get; set; }

    /// <summary>Without an audio input the microphone of Windows is recorded.</summary>
    [JsonIgnore] public AudioSource ClipSource => ClipDevice is { } device ? new(device, ClipPlaying) : new(SoundInput ?? "");
}
