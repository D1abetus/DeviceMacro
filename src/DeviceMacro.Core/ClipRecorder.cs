using System.Text.Json.Serialization;

namespace DeviceMacro.Core;

/// <summary>What is recorded, and the folder that the clips go to.</summary>
/// <param name="ToMp3">Makes an MP3 file (second) of a WAV file (first). Null keeps the WAV file.</param>
/// <param name="Seconds">How long a clip is. Null records until it is stopped.</param>
public sealed record RecordingSetup(AudioSource Source, string Folder, Action<string, string>? ToMp3 = null, int? Seconds = null)
{
    /// <summary>One, or two for stereo.</summary>
    public int Channels { get; init; } = 1;
    /// <summary>A length that a step gives, in milliseconds. It is used instead of Seconds.</summary>
    public int? Ms { get; init; }
    public int Rate { get; init; } = ClipRecorder.Rate;
    /// <summary>Only what is louder than this many decibels is recorded, and the quiet moments are left out. Null records everything.</summary>
    public int? Above { get; init; }
    /// <summary>How many decibels louder the sound is recorded. What would be too loud then is held below the top.</summary>
    public int Boost { get; init; }
    /// <summary>Saves a finished WAV file as the step wants it, and returns the new file. Folder is never null then.</summary>
    public Func<string, ClipEnd, string>? Finish { get; init; }
}

/// <summary>What happens to a recording when it is stopped: it opens in ClipMacro without being saved, it is saved ready, or it is saved and then opened.</summary>
public enum ClipAfter { Open, Save, SaveAndOpen }
/// <summary>Where ClipMacro and ImageMacro open what a macro made: a new window each time, or a tab in the window that is open.</summary>
public enum OpenIn { Window, Tab }
public enum SoundFormat { Wav, Mp3, M4a, Flac }

/// <summary>What a macro step does with the recording that it ends.</summary>
/// <param name="Folder">Where it is saved. Null is the folder of the clips.</param>
/// <param name="Minimized">The window that opens waits on the taskbar.</param>
/// <param name="Tab">It opens in a window that is open already, if there is one.</param>
public sealed record ClipEnd(ClipAfter After, string? Folder = null, SoundFormat Format = SoundFormat.Wav, IReadOnlyList<SoundFix>? Fixes = null, bool Minimized = false, bool Tab = false);

/// <summary>One recording, from its start until its file is ready.</summary>
public sealed class ClipTake
{
    /// <summary>The window that started it. Null when it was a button or a macro.</summary>
    public object? By { get; init; }
    /// <summary>That window was closed, so the recording is saved like one of a button.</summary>
    public bool Left { get; set; }
    public required AudioSource Source { get; init; }
    /// <summary>It records what is chosen in the settings, and not a device of its own.</summary>
    public bool Usual { get; init; }
    /// <summary>The step that started it gave it a length, so it goes on for that time whatever happens to the macro.</summary>
    public bool Timed { get; init; }
    /// <summary>It is opened without being saved, so its file is there only until then.</summary>
    public bool OnlyOpens => By != null && !Left || End?.After == ClipAfter.Open;
    /// <summary>What is being recorded, in words.</summary>
    public required string Name { get; init; }
    /// <summary>What is done with it at the end. Null leaves it in the folder of the clips.</summary>
    public ClipEnd? End { get; internal set; }

    /// <summary>How loud the last moment was, 0 to 1, and how long the recording is.</summary>
    public float Level => _level;
    /// <summary>How loud the same moment was before the boost, and the boost in decibels.</summary>
    public float Unboosted => _unboosted;
    public int Boost { get; init; }
    public double Seconds => _seconds;
    /// <summary>It waits for a sound that is loud enough.</summary>
    public bool Waiting => _waiting;
    /// <summary>Nothing is recorded until it goes on.</summary>
    public bool Paused => _paused;
    /// <summary>When its sound ended, as <see cref="Environment.TickCount64"/>.</summary>
    public long Ended { get; internal set; } = long.MaxValue;

    internal volatile float _level, _unboosted;
    internal double _seconds;
    internal volatile bool _waiting, _paused, _ending;
    internal readonly CancellationTokenSource Stop = new();
    internal string File { get; init; } = "";
    /// <summary>Where the recording was saved at its end. Null when nothing was, or it only opens.</summary>
    internal volatile string? Result;
    internal Task Work = Task.CompletedTask;
}

/// <summary>
/// Records sound to files. Many recordings can go on at the same time: one for each device that buttons and macros record,
/// and one for each window of ClipMacro.
/// </summary>
public sealed class ClipRecorder(IAudioFinder audio, Func<RecordingSetup> setup) : IDisposable
{
    public const int Rate = 48000;
    /// <summary>The rates that can be chosen.</summary>
    public static readonly int[] Rates = [16000, 22050, 44100, 48000, 96000];
    /// <summary>In pieces of 20 ms: what is kept from before a sound that starts the recording, so that its start is not cut, and after it.</summary>
    const int Before = 10, After = 25;
    /// <summary>A recording that was forgotten must not fill the disk.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromHours(1);

    /// <summary>Held only while a recording starts or is told to stop, so that a long finish does not keep others waiting.</summary>
    readonly SemaphoreSlim _one = new(1);
    readonly Lock _lock = new();
    /// <summary>Also those whose file is not ready yet.</summary>
    readonly List<ClipTake> _takes = [];
    bool _disposed;
    /// <summary>The newest one that a step saved to a folder of its own.</summary>
    volatile string? _elsewhere;

    public event Action<ClipTake>? Started;
    /// <summary>The recording was paused, or it goes on.</summary>
    public event Action<ClipTake>? PauseChanged;
    /// <summary>The file, and why the recording ended if nobody stopped it.</summary>
    public event Action<ClipTake, string, string?>? Saved;
    public event Action<ClipTake, string>? Failed;

    /// <summary>The recordings that go on now, the oldest first.</summary>
    public IReadOnlyList<ClipTake> Takes { get { lock (_lock) return [.. _takes.Where(t => !t._ending)]; } }
    public bool Recording => Takes.Count > 0;

    /// <summary>Listens with the settings without recording, until it is disposed.</summary>
    public LevelTest Listen() => new(audio, setup);

    SoundMemory? _memory;
    Func<RecordingSetup>? _remembered;

    /// <summary>What was heard just now. Null while it is not kept.</summary>
    public SoundMemory? Memory => _memory;

    /// <summary>Starts to keep the last moments in the memory, or stops and forgets them.</summary>
    /// <param name="what">Which device is kept, and how. Null keeps nothing.</param>
    public void Remember(Func<RecordingSetup>? what)
    {
        _remembered = what;
        if (what == null || _disposed)
        {
            _memory?.Dispose();
            _memory = null;
        }
        // It asks for the setup all the time, so a change needs nothing here.
        else _memory ??= new(audio, () => (_remembered ?? what)());
    }

    public const string NotKept = "The last 30 seconds are not kept. Turn it on in ClipMacro: Settings > Audio.";

    /// <summary>Saves what was heard just now among the clips.</summary>
    public string SaveLast()
    {
        if (_memory is not { } memory || _remembered is not { } what) throw new InvalidOperationException(NotKept);
        var sound = memory.Take() ?? throw new InvalidOperationException(memory.Problem ?? "Nothing has been heard yet.");
        var how = what();
        Directory.CreateDirectory(how.Folder);
        string file = FreeName(how.Folder);
        Wav.Write(file, sound);
        if (how.ToMp3 is { } toMp3) file = Convert(file, toMp3);
        LastSaved?.Invoke(file);
        return file;
    }

    public event Action<string>? LastSaved;

    /// <summary>Returns when the recording runs, or when its file is ready. Throws when the device can't be used.</summary>
    /// <param name="own">Used instead of the settings, when this starts a recording.</param>
    /// <param name="by">The window that asks. It starts and stops only its own recording.</param>
    /// <returns>The file of the recording that ended, or null when none did or it is not saved to one.</returns>
    public Task<string?> Do(Turn turn, CancellationToken cancel = default, RecordingSetup? own = null, object? by = null) => Do(turn, false, null, null, own, by, cancel);

    /// <summary>Does a step of a macro. One without a device starts what the settings say, and stops everything.</summary>
    /// <param name="began">Gets the recording that the step starts.</param>
    public Task<string?> Do(MacroStep s, CancellationToken cancel = default, Action<ClipTake>? began = null) =>
        Do(s.Turn ?? Turn.Toggle, s.Pauses == true, SourceOf(s), EndOf(s), null, null, cancel, began, s.RecordsFor ? Math.Clamp(s.Ms ?? 1, 1, (int)Longest.TotalMilliseconds) : null);

    internal static AudioSource? SourceOf(MacroStep s) => s.Device is { } device ? new(device, s.Playing == true) : null;

    static ClipEnd? EndOf(MacroStep s) => s.After switch
    {
        ClipAfter.Open => new(ClipAfter.Open, Fixes: s.Fixes, Minimized: s.OpensMinimized == true, Tab: s.OpenIn == OpenIn.Tab),
        ClipAfter.Save or ClipAfter.SaveAndOpen => new(s.After.Value, MacroRunner.FilePath(s.To) is { Length: > 0 } folder ? folder : null, s.SoundAs ?? SoundFormat.Wav, s.Fixes, s.OpensMinimized == true, s.OpenIn == OpenIn.Tab),
        _ => null
    };

    async Task<string?> Do(Turn turn, bool pauses, AudioSource? source, ClipEnd? end, RecordingSetup? own, object? by, CancellationToken cancel, Action<ClipTake>? began = null, int? ms = null)
    {
        List<ClipTake> ending = [];
        void Stop(ClipTake take)
        {
            if (end != null) take.End = end;
            take._ending = true;
            take.Stop.Cancel();
            ending.Add(take);
        }
        await _one.WaitAsync(cancel);
        try
        {
            var now = Takes;
            var found = by != null ? now.FirstOrDefault(t => t.By == by) : Find(now, source);
            // A button that has no settings of its own can also stop and pause what a window records.
            if (by == null && source == null && end == null && turn == Turn.Toggle) found ??= now.FirstOrDefault(t => t.By != null);
            if (turn == Turn.Off)
            {
                if (by == null && source == null) foreach (var t in now) Stop(t);
                else if (found != null) Stop(found);
            }
            // Without a device, Pause is for every recording, and Start goes on with all that are paused.
            else if (turn == Turn.On && by == null && source == null && (pauses || now.Any(t => t.Paused)))
                foreach (var t in now.Where(t => t.Paused != pauses)) SetPaused(t, pauses);
            else if (pauses && turn == Turn.On)
            {
                if (found is { Paused: false }) SetPaused(found, true);
            }
            else if (pauses || turn == Turn.On)
            {
                if (found == null) await Begin(ms == null ? null : end);
                else if (pauses || found.Paused) SetPaused(found, !found.Paused);
            }
            else if (found is { } running) Stop(running);
            else await Begin(end);
        }
        finally { _one.Release(); }
        if (ending.Count > 0) await Task.WhenAll(ending.Select(t => t.Work)).WaitAsync(cancel);
        return ending.LastOrDefault(t => t.Result != null)?.Result;

        Task Begin(ClipEnd? itsEnd) => _disposed ? Task.CompletedTask : Task.Run(() =>
        {
            var how = own ?? setup();
            if (ms != null) how = how with { Ms = ms };
            Start(source == null ? how : how with { Source = source }, source == null, itsEnd, by, began);
        }, CancellationToken.None);
    }

    /// <summary>Ends one recording, and returns when its file is ready.</summary>
    /// <param name="stop">A Stop step that tells what is done with the recording.</param>
    public async Task End(ClipTake take, MacroStep? stop = null)
    {
        await _one.WaitAsync();
        try
        {
            if (!take._ending)
            {
                if (stop != null && EndOf(stop) is { } end) take.End = end;
                take.Stop.Cancel();
            }
            take._ending = true;
        }
        finally { _one.Release(); }
        await take.Work;
    }

    /// <summary>Pauses one recording, or lets it go on. Nothing happens when it is ending.</summary>
    public async Task Pause(ClipTake take, bool paused)
    {
        await _one.WaitAsync();
        try { if (!take._ending && take.Paused != paused) SetPaused(take, paused); }
        finally { _one.Release(); }
    }

    /// <summary>What buttons and macros record from the device, or with the settings.</summary>
    ClipTake? Find(IReadOnlyList<ClipTake> now, AudioSource? source)
    {
        var ours = now.Where(t => t.By == null).ToList();
        if (source == null && ours.Find(t => t.Usual) is { } usual) return usual;
        source ??= setup().Source;
        return ours.Find(t => t.Source == source);
    }

    void SetPaused(ClipTake take, bool paused)
    {
        take._paused = paused;
        PauseChanged?.Invoke(take);
    }

    void Start(RecordingSetup how, bool usual, ClipEnd? end, object? by, Action<ClipTake>? began)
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
        var take = new ClipTake { By = by, Source = how.Source, Usual = usual, Timed = how.Ms != null, Name = input.Name, End = end, File = path, Boost = how.Boost, _waiting = how.Above != null };
        lock (_lock) _takes.Add(take);
        began?.Invoke(take);
        Started?.Invoke(take);
        take.Work = Task.Factory.StartNew(() =>
        {
            Action tell;
            try { tell = Record(take, input, file, how); }
            catch (Exception e) { tell = () => Failed?.Invoke(take, e.Message); }
            // Whoever hears of the file finds that the recording is over.
            lock (_lock) _takes.Remove(take);
            tell();
            take.Stop.Dispose();
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <summary>Returns what there is to tell about the end.</summary>
    Action Record(ClipTake take, IAudioStream input, WavWriter file, RecordingSetup how)
    {
        string? why = null;
        string path = take.File;
        using (file)
        using (input)
        {
            var block = new float[how.Rate / 50 * how.Channels];
            // Only what is recorded counts, not the time that is waited for a sound or paused.
            long left = (how.Ms is { } ms ? Math.Max(1, (long)ms * how.Rate / 1000) : (how.Seconds ?? (long)Longest.TotalSeconds) * how.Rate) * how.Channels;
            double loud = how.Above is { } db ? Math.Pow(10, db / 20.0) : 0;
            var boost = how.Boost > 0 ? new Boost(how.Boost, how.Rate, how.Channels) : null;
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
                    input.Read(block, take.Stop.Token);
                    // The device goes on meanwhile, so what comes is thrown away, and the first moment after the pause is not an old one.
                    if (take.Paused)
                    {
                        before.Clear();
                        (take._level, take._unboosted, after) = (0, 0, 0);
                        continue;
                    }
                    // The level that starts the recording is that of the sound itself, so the boost does not change what is recorded.
                    float level = block.Max(Math.Abs);
                    take._unboosted = level;
                    boost?.Raise(block);
                    take._level = boost == null ? level : block.Max(Math.Abs);
                    after = level >= loud ? After : after - 1;
                    if (take._waiting = after < 0)
                    {
                        before.Enqueue([.. block]);
                        if (before.Count > Before) before.Dequeue();
                        continue;
                    }
                    while (before.TryDequeue(out var piece)) Add(piece);
                    Add(block);
                    take._seconds = file.Seconds;
                }
                if (how.Seconds == null && how.Ms == null) why = "A clip can be one hour long.";
            }
            catch (OperationCanceledException) { }
            // What was recorded until then is still worth keeping.
            catch (Exception e) { why = e.Message; }
        }
        // From here on a new recording of the same device can start.
        take._ending = true;
        take.Ended = Environment.TickCount64;
        if (file.Samples == 0)
        {
            File.Delete(path);
            string reason = why ?? (how.Above is { } least ? $"Nothing was louder than {least} dB, the level of sound activated recording." : "The recording was stopped before any sound came.");
            return () => Failed?.Invoke(take, reason);
        }
        if (take.End is { After: ClipAfter.Save or ClipAfter.SaveAndOpen } end && how.Finish is { } finish)
            try { _elsewhere = path = finish(path, end with { Folder = end.Folder ?? how.Folder }); }
            // The WAV file is still there, so nothing is lost.
            catch (Exception e) { why = $"{why} It stayed as it was recorded, because it could not be saved as the step wants: {e.Message}".Trim(); }
        // What opens in ClipMacro is not saved yet, so there it stays exact.
        else if (!take.OnlyOpens && how.ToMp3 is { } toMp3)
            try { path = Convert(path, toMp3); }
            catch (Exception e) { why = $"{why} It stayed a WAV file, because the MP3 file could not be made: {e.Message}".Trim(); }
        if (!take.OnlyOpens) take.Result = path;
        return () => Saved?.Invoke(take, path, why);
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

    static readonly string[] Endings = [.. Enum.GetValues<SoundFormat>().Select(f => $".{f.ToString().ToLowerInvariant()}")];

    /// <summary>The newest finished clip in the folder, also from before a restart, or the one that a step saved elsewhere after it. Null when there is none.</summary>
    public string? Latest()
    {
        HashSet<string> now;
        lock (_lock) now = [.. _takes.Select(t => Path.GetFileNameWithoutExtension(t.File))];
        var folder = new DirectoryInfo(setup().Folder);
        var all = folder.Exists ? folder.EnumerateFiles("Clip *")
            .Where(f => Endings.Contains(f.Extension.ToLowerInvariant()) && !f.Name.Contains(".part.") && !now.Contains(Path.GetFileNameWithoutExtension(f.Name))) : [];
        if (_elsewhere is { } file && File.Exists(file)) all = all.Append(new(file));
        return all.MaxBy(f => f.LastWriteTimeUtc)?.FullName;
    }

    static string FreeName(string folder) => FreeName(folder, $"Clip {DateTime.Now:yyyy-MM-dd HH.mm.ss}", ".wav");

    /// <summary>A name that no sound in the folder has, whatever its format is.</summary>
    /// <param name="but">This file does not count.</param>
    public static string FreeName(string folder, string name, string ending, string? but = null)
    {
        string start = Path.Combine(folder, name), free = start;
        for (int i = 2; Endings.Any(e => free + e != but && File.Exists(free + e)); i++) free = $"{start} ({i})";
        return free + ending;
    }

    /// <summary>Saves what is being recorded.</summary>
    public void Dispose()
    {
        _disposed = true;
        Remember(null);
        Task[] works;
        lock (_lock)
        {
            foreach (var t in _takes) t.Stop.Cancel();
            works = [.. _takes.Select(t => t.Work)];
        }
        // Finishing a long clip takes a while. If this is not enough, the WAV file remains.
        Task.WaitAll(works, 15_000);
    }
}

/// <summary>The shortcuts of ClipMacro. All are empty until the person chooses them.</summary>
public sealed class ClipKeys
{
    /// <summary>These start something, pause it and let it go on.</summary>
    public List<string> RecordPause { get; set; } = [];
    public List<string> PlayPause { get; set; } = [];
    /// <summary>These start something and stop it.</summary>
    public List<string> RecordStop { get; set; } = [];
    public List<string> PlayStop { get; set; } = [];
    /// <summary>These do only one thing. Stop and Pause are for a recording and for a clip that plays.</summary>
    public List<string> Record { get; set; } = [];
    public List<string> Play { get; set; } = [];
    public List<string> Stop { get; set; } = [];
    public List<string> Pause { get; set; } = [];
    /// <summary>Saves the last 30 seconds as a clip, also inside another program.</summary>
    public List<string> SaveLast { get; set; } = [];

    internal void Repair()
    {
        (RecordPause, PlayPause, RecordStop, PlayStop) = (RecorderSettings.Known(RecordPause), RecorderSettings.Known(PlayPause), RecorderSettings.Known(RecordStop), RecorderSettings.Known(PlayStop));
        (Record, Play, Stop, Pause) = (RecorderSettings.Known(Record), RecorderSettings.Known(Play), RecorderSettings.Known(Stop), RecorderSettings.Known(Pause));
        SaveLast = RecorderSettings.Known(SaveLast);
    }
}

/// <summary>What Record in ClipMacro does when a sound is open already.</summary>
public enum ClipOver { Ask, Cancel, Save, DontSave, NewWindow, Start, Cursor, End, NewTab, NewTrack }

public sealed partial class Config
{
    public ClipKeys ClipKeys { get; set; } = new();
    /// <summary>What "Record sound" records. Null follows the audio input.</summary>
    public string? ClipDevice { get; set; }
    /// <summary>The device is an output, and what it plays is recorded.</summary>
    public bool ClipPlaying { get; set; }
    /// <summary>Where the clips go. Null is a folder in the person's music.</summary>
    public string? ClipFolder { get; set; }

    public ClipOver ClipOver { get; set; }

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
    /// <summary>How many decibels louder clips are recorded, up to <see cref="Boost.Most"/>.</summary>
    public int ClipBoost { get; set; }
    /// <summary>ClipMacro shows in red where the sound is too loud.</summary>
    public bool ShowClipping { get; set; } = true;
    /// <summary>ClipMacro shows the frequencies in colors in place of the curve.</summary>
    public bool ShowSpectrum { get; set; }
    /// <summary>The last 30 seconds are kept in the memory, so that they can be saved afterwards. Off until the person turns it on.</summary>
    public bool KeepLast { get; set; }
    /// <summary>What is kept: what an output plays, or a microphone. Empty is the default of Windows.</summary>
    public string LastDevice { get; set; } = "";
    public bool LastPlaying { get; set; } = true;
    /// <summary>The same device is kept that Record records.</summary>
    public bool LastSame { get; set; }
    [JsonIgnore] public AudioSource LastSource => LastSame ? ClipSource : new(LastDevice, LastPlaying);
    /// <summary>Where ClipMacro plays. Null is the output of all other sounds.</summary>
    public string? ClipOutput { get; set; }

    /// <summary>Without an audio input the microphone of Windows is recorded.</summary>
    [JsonIgnore] public AudioSource ClipSource => ClipDevice is { } device ? new(device, ClipPlaying) : new(SoundInput ?? "");
}
