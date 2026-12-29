namespace DeviceMacro.Core;

/// <summary>Listens to a device or a program and runs the macro of each recorded sound it hears.</summary>
/// <param name="folder">Where the recordings are.</param>
public sealed class SoundListener(IAudioFinder audio, MacroPlayer player, string folder, SoundSetup setup) : Listener(player, DeviceIds.Sound)
{
    const int Rate = SoundFeatures.Rate, Block = Rate / 50;
    /// <summary>How many frames of 10 ms the monitor shows.</summary>
    public const int Shown = 500;

    volatile SoundSetup _setup = setup;
    readonly Lock _curveLock = new();
    readonly Queue<float[]> _rows = [];
    readonly Queue<(long Frame, string Id)> _hits = [];
    string[] _ids = [];
    long _frame;

    public void SetUp(SoundSetup setup) => _setup = setup;

    /// <summary>The latest scores. Ids tells whose each column is, and Hits at which row a sound was heard.</summary>
    public sealed record Curves(string[] Ids, float[][] Rows, (int Row, string Id)[] Hits);

    public Curves GetCurves()
    {
        lock (_curveLock)
        {
            long first = _frame - _rows.Count;
            return new(_ids, [.. _rows], [.. _hits.Where(h => h.Frame > first).Select(h => ((int)(h.Frame - first - 1), h.Id))]);
        }
    }

    static string Files(SoundSetup s) => string.Join('\n', s.Clips.Select(c => $"{c.Trigger.Id} {c.File} {c.MatchSeconds}"));

    protected override void Listen(CancellationToken stop)
    {
        while (true)
        {
            var s = _setup;
            var templates = new List<SoundTemplate>();
            var ids = new List<string>();
            foreach (var c in s.Clips)
                try
                {
                    templates.Add(SoundTemplate.From(Wav.Read(Path.Combine(folder, c.File), Rate), c.MatchSeconds));
                    ids.Add(c.Trigger.Id);
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    Note(NoteKind.Warning, $"{c.Trigger.Name} was skipped. {e.Message}");
                }
            if (s.Clips.Count > 0 && templates.Count == 0) throw new InvalidDataException("None of the sounds could be read.");
            lock (_curveLock)
            {
                _rows.Clear();
                _hits.Clear();
                (_ids, _frame) = ([.. ids], 0);
            }
            var matcher = new SoundMatcher(templates);
            var features = new SoundFeatures();
            using var input = audio.Open(s.Source, Rate);
            Show(ListenState.On);
            Note(NoteKind.Good, $"Listening to {input.Name}");
            if (templates.Count == 0) Note(NoteKind.Warning, "This profile has no sounds yet.");
            string files = Files(s);
            var block = new float[Block];
            // Until another profile, source or recording is chosen. Thresholds and macros change along the way.
            var now = s;
            while (true)
            {
                input.Read(block, stop);
                if (_setup is var latest && latest != now)
                {
                    if (latest.Source != s.Source || Files(latest) != files) break;
                    now = latest;
                }
                foreach (var frame in features.Push(block))
                {
                    var scores = new float[templates.Count];
                    TriggerSetup? Of(int i) => now.Clips.FirstOrDefault(c => c.Trigger.Id == ids[i])?.Trigger;
                    int hit = matcher.Push(frame, i => Of(i) is { Active: true } t ? (t.Threshold, t.Cooldown) : (null, 0), scores);
                    lock (_curveLock)
                    {
                        _rows.Enqueue(scores);
                        if (_rows.Count > Shown) _rows.Dequeue();
                        _frame = matcher.Frame;
                        if (hit >= 0) _hits.Enqueue((_frame, ids[hit]));
                        if (_hits.Count > 60) _hits.Dequeue();
                    }
                    if (hit < 0 || Of(hit) is not { } heard) continue;
                    var (kind, result) = React(heard, now.Test);
                    Note(kind, $"{heard.Name} ({VoiceListener.Score(scores[hit])}): {result}");
                }
            }
        }
    }

    /// <summary>Records what is heard and keeps only the sound in it. Returns the name of the new file.</summary>
    public string Record(int seconds, Action<string> progress, CancellationToken stop, int countdown = 3)
    {
        for (int i = countdown; i > 0; i--)
        {
            progress($"Recording starts in {i}");
            if (stop.WaitHandle.WaitOne(1000)) throw new OperationCanceledException(stop);
        }
        var all = new float[seconds * Rate];
        using (var input = audio.Open(_setup.Source, Rate))
            for (int at = 0; at < all.Length; at += Rate / 10)
            {
                progress($"Play the sound now! {(all.Length - at) / (double)Rate:0.0} s left");
                input.Read(all.AsSpan(at, Rate / 10), stop);
            }
        // 0.003 is -50 dB.
        if (all.Max(Math.Abs) < 0.003f) throw new InvalidDataException("No sound was heard. Check the audio source, and play the sound after the countdown.");
        return Save(all);
    }

    /// <summary>Saves the sound that is in a recording. Refuses one that is silent.</summary>
    public string Save(float[] recording)
    {
        var x = SoundClips.Trim(recording, SoundClips.LongestSaved);
        SoundTemplate.From(x, 0.5);
        Directory.CreateDirectory(folder);
        string file = $"{Macro.NewId()}.wav";
        Wav.Write(Path.Combine(folder, file), x, Rate);
        return file;
    }
}
