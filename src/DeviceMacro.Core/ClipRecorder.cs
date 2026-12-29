using System.Text.Json.Serialization;

namespace DeviceMacro.Core;

/// <summary>What is recorded, and the folder that the clips go to.</summary>
public sealed record RecordingSetup(AudioSource Source, string Folder);

/// <summary>Records sound to a WAV file from one press to the next. There is one recording at a time, whichever button started it.</summary>
public sealed class ClipRecorder(IAudioFinder audio, Func<RecordingSetup> setup) : IDisposable
{
    public const int Rate = 48000;
    /// <summary>A recording that was forgotten must not fill the disk.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromHours(1);

    readonly SemaphoreSlim _one = new(1);
    CancellationTokenSource? _stop;
    Task _work = Task.CompletedTask;
    bool _disposed;

    /// <summary>The name of what is being recorded.</summary>
    public event Action<string>? Started;
    /// <summary>The file, and why the recording ended if nobody stopped it.</summary>
    public event Action<string, string?>? Saved;
    public event Action<string>? Failed;

    public bool Recording => !_work.IsCompleted;

    /// <summary>Returns when the recording runs, or when its file is ready. Throws when the device can't be used.</summary>
    public async Task Do(Turn turn, CancellationToken cancel = default)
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
            else if (turn != Turn.Off && !_disposed) await Task.Run(Start, CancellationToken.None);
        }
        finally { _one.Release(); }
    }

    void Start()
    {
        var (source, folder) = setup();
        var input = audio.Open(source, Rate);
        WavWriter? file = null;
        string path;
        try
        {
            Directory.CreateDirectory(folder);
            path = FreeName(folder);
            file = new(path, Rate);
        }
        catch
        {
            input.Dispose();
            throw;
        }
        _stop?.Dispose();
        var stop = (_stop = new()).Token;
        Started?.Invoke(input.Name);
        _work = Task.Factory.StartNew(() => Record(input, file, path, stop), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    void Record(IAudioStream input, WavWriter file, string path, CancellationToken stop)
    {
        string? why = null;
        try
        {
            using (file)
            using (input)
            {
                var block = new float[Rate / 50];
                long left = (long)Longest.TotalSeconds * Rate;
                try
                {
                    for (; left > 0; left -= block.Length)
                    {
                        input.Read(block, stop);
                        file.Add(block);
                    }
                    why = "A clip can be one hour long.";
                }
                catch (OperationCanceledException) { }
                // What was recorded until then is still worth keeping.
                catch (Exception e) { why = e.Message; }
            }
            if (file.Samples > 0)
            {
                Saved?.Invoke(path, why);
                return;
            }
            File.Delete(path);
            Failed?.Invoke(why ?? "The recording was stopped before any sound came.");
        }
        catch (Exception e) { Failed?.Invoke(e.Message); }
    }

    static string FreeName(string folder)
    {
        string name = $"Clip {DateTime.Now:yyyy-MM-dd HH.mm.ss}", path = Path.Combine(folder, $"{name}.wav");
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{name} ({i}).wav");
        return path;
    }

    /// <summary>Saves what is being recorded.</summary>
    public void Dispose()
    {
        _disposed = true;
        try { _stop?.Cancel(); }
        catch (ObjectDisposedException) { }
        _work.Wait(3000);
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

    /// <summary>Without an audio input the microphone of Windows is recorded.</summary>
    [JsonIgnore] public AudioSource ClipSource => ClipDevice is { } device ? new(device, ClipPlaying) : new(SoundInput ?? "");
}
