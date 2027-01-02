namespace DeviceMacro.Core;

/// <summary>Listens to a device or a program and runs the macro of each recorded sound it hears.</summary>
/// <param name="folder">Where the recordings are.</param>
public sealed class SoundListener(IAudioFinder audio, MacroPlayer player, string folder, SoundSetup setup, HeardLately? heard = null) : Listener(player, DeviceIds.Sound, heard)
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

    /// <summary>The scores of 10 ms, in the order of the sounds that could be read. Comes from the thread that listens.</summary>
    public event Action<float[]>? Scored;

    static string Files(SoundSetup s) => string.Join('\n', s.Clips.Select(c => $"{c.Trigger.Id} {string.Join(' ', c.Files)} {c.MatchSeconds}"));

    protected override void Listen(CancellationToken stop)
    {
        while (true)
        {
            var s = _setup;
            var templates = new List<SoundTemplate>();
            var ids = new List<string>();
            // Which sound each template is of, because one sound can have many recordings.
            var owners = new List<int>();
            foreach (var c in s.Clips)
            {
                int before = templates.Count;
                foreach (string file in c.Files)
                    try
                    {
                        templates.Add(SoundTemplate.From(Wav.Read(Path.Combine(folder, file), Rate), c.MatchSeconds));
                        owners.Add(ids.Count);
                    }
                    catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
                    {
                        Note(NoteKind.Warning, $"{(c.More == null ? c.Trigger.Name : $"One sample of {c.Trigger.Name}")} was skipped. {e.Message}");
                    }
                if (templates.Count > before) ids.Add(c.Trigger.Id);
            }
            if (s.Clips.Count > 0 && templates.Count == 0) throw new InvalidDataException("None of the sounds could be read.");
            lock (_curveLock)
            {
                _rows.Clear();
                _hits.Clear();
                (_ids, _frame) = ([.. ids], 0);
            }
            var matcher = new SoundMatcher(templates, owners);
            var features = new SoundFeatures();
            using var input = audio.Open(s.Source, Rate);
            Show(ListenState.On);
            Note(NoteKind.Good, $"Listening to {input.Name}");
            if (templates.Count == 0) Note(NoteKind.Warning, "There are no sounds yet.");
            string files = Files(s);
            var block = new float[Block];
            // Until another profile, source or recording is chosen. Thresholds and macros change along the way.
            var now = s;
            while (true)
            {
                input.Read(block, stop);
                Trail.Push(block, Rate);
                if (_setup is var latest && latest != now)
                {
                    if (latest.Source != s.Source || Files(latest) != files) break;
                    now = latest;
                }
                foreach (var frame in features.Push(block))
                {
                    var scores = new float[ids.Count];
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
                    Scored?.Invoke(scores);
                    if (hit < 0 || Of(hit) is not { } heard) continue;
                    var (kind, result) = React(heard, now.Test);
                    Note(kind, $"{heard.Name} ({VoiceListener.Score(scores[hit])}): {result}");
                }
            }
        }
    }

    /// <summary>Saves the sound that is in a recording. Refuses one that is silent.</summary>
    public string Save(float[] recording) => SoundWaiter.Save(folder, recording);
}
