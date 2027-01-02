using System.Collections.Concurrent;
using System.Diagnostics;

namespace DeviceMacro.Core;

/// <summary>Something that was said, and how well it matched each active word.</summary>
/// <param name="Words">The active words, in the order of the scores.</param>
public sealed record Spoken(string Text, double[] Scores, IReadOnlyList<TriggerSetup> Words);

/// <summary>Listens to a microphone and runs the macro of each listed word it hears.</summary>
public sealed class VoiceListener(IAudioFinder audio, ISpeechLoader loader, MacroPlayer player, VoiceSetup setup, HeardLately? heard = null) : Listener(player, DeviceIds.Voice, heard)
{
    /// <summary>The model takes about 1 GB of memory, so it does not stay forever after listening ends.</summary>
    public TimeSpan KeepModel { get; init; } = TimeSpan.FromMinutes(5);

    readonly Lock _engineLock = new();
    ISpeechEngine? _engine;
    CancellationTokenSource? _unload;
    volatile VoiceSetup _setup = setup;
    readonly ConcurrentDictionary<string, long> _lastRun = [];

    /// <summary>How loud the microphone is, from 0 to 1.</summary>
    public float Level { get; private set; }

    /// <summary>Everything that was said, also when it is no word of the list.</summary>
    public event Action<Spoken>? Said;

    public void SetUp(VoiceSetup setup) => _setup = setup;

    // --- while a key is held down ------------------------------------------------------

    /// <summary>The key is down. The other one is whether the listening that goes on now was started by it.</summary>
    volatile bool _held, _byKey;
    readonly Lock _keyLock = new();
    /// <summary>The last listening was by the key, and nothing went wrong.</summary>
    volatile bool _leaves;
    /// <summary>People let go of the key while the last sound is still on its way. 8 blocks are a quarter of a second.</summary>
    const int TailBlocks = 8;

    public override bool ByKey => _byKey;
    protected override bool LeavesMacros => _leaves;

    /// <summary>Listens until <see cref="Release"/>. Does nothing when it listens already for another reason.</summary>
    public void Hold()
    {
        lock (_keyLock)
        {
            if (!_byKey && State is ListenState.Starting or ListenState.On) return;
            (_held, _byKey) = (true, true);
            Start();
        }
    }

    /// <summary>Closes the microphone. What was said before this is still recognized.</summary>
    public void Release() => _held = false;

    /// <summary>The key went down again just when the last listening was ending.</summary>
    protected override void Ended()
    {
        lock (_keyLock)
        {
            // Not when a new one has begun already.
            if (State == ListenState.Off) _byKey = false;
            if (_held) Hold();
        }
    }

    /// <summary>
    /// The microphone is read here and words are recognized on another thread, so that it is always known what was said before the key came up.
    /// What is said while the model still loads is kept until it is ready.
    /// </summary>
    void ListenHeld(CancellationToken outer)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(outer);
        var stop = ending.Token;
        using var said = new BlockingCollection<float[]>();
        int waiting = 0;
        bool ready = false, open = false;
        var work = Task.Run(() =>
        {
            var engine = Engine(stop);
            string? spelled = _spelled;
            CheckWords(engine, ref spelled);
            _spelled = spelled;
            Volatile.Write(ref ready, true);
            if (Volatile.Read(ref open)) Show(ListenState.On);
            foreach (var sound in said.GetConsumingEnumerable(stop))
            {
                Hear(engine, sound);
                Interlocked.Decrement(ref waiting);
            }
        }, stop);
        void Add(float[]? sound)
        {
            if (sound == null) return;
            Interlocked.Increment(ref waiting);
            said.Add(sound, stop);
        }
        try
        {
            do
            {
                int heard = 0;
                using (var input = audio.Open(new(_setup.Input), ParakeetEngine.Rate))
                using (var cutter = new SpeechCutter())
                {
                    Volatile.Write(ref open, true);
                    if (Volatile.Read(ref ready)) Show(ListenState.On);
                    for (int tail = 0; tail < TailBlocks && !work.IsFaulted; tail = _held ? 0 : tail + 1)
                    {
                        var block = new float[SpeechCutter.Block];
                        input.Read(block, stop);
                        Level = Math.Max(block.Max(Math.Abs), Level * 0.8f);
                        Trail.Push(block, ParakeetEngine.Rate);
                        if (cutter.Push(block) is not { } sound) continue;
                        heard++;
                        Add(sound);
                    }
                    if (cutter.End() is { } last)
                    {
                        heard++;
                        Add(last);
                    }
                    Volatile.Write(ref open, false);
                }
                Level = 0;
                if (heard == 0 && !work.IsFaulted) Note(NoteKind.Quiet, "Nothing was said while the key was down");
                while (!_held && !work.IsCompleted && !(Volatile.Read(ref ready) && Volatile.Read(ref waiting) == 0)) stop.WaitHandle.WaitOne(10);
                stop.ThrowIfCancellationRequested();
            } while (_held && !work.IsFaulted);
            said.CompleteAdding();
            work.GetAwaiter().GetResult();
            _leaves = true;
        }
        finally
        {
            // Something went wrong or Stop was pressed: the key must be pressed again.
            if (!_leaves) _held = false;
            ending.Cancel();
            try { work.Wait(CancellationToken.None); }
            catch (AggregateException) { } // told already, or the end of the work that was cancelled
        }
    }

    /// <summary>The words whose spelling was checked last while a key was held, so that the same warning does not come at every press.</summary>
    string? _spelled;

    void CheckWords(ISpeechEngine engine, ref string? spelled)
    {
        string words = string.Join('\n', _setup.Words.Select(w => w.Name));
        if (words != spelled)
            foreach (var w in _setup.Words.Where(w => !engine.Supports(w.Name)))
                Note(NoteKind.Warning, $"The speech model can't spell \"{w.Name}\", so it can't be heard. Use only letters.");
        spelled = words;
    }

    // --- all the time ------------------------------------------------------------------

    ISpeechEngine Engine(CancellationToken stop)
    {
        lock (_engineLock)
        {
            _unload?.Cancel();
            _unload = null;
            return _engine ??= loader.Load((text, part) => Show(ListenState.Starting, part > 0 ? $"{text} {part:P0}" : text), stop);
        }
    }

    void UnloadLater()
    {
        CancellationToken again;
        lock (_engineLock) again = (_unload = new()).Token;
        Task.Delay(KeepModel, again).ContinueWith(_ =>
        {
            lock (_engineLock)
            {
                if (again.IsCancellationRequested) return;
                _engine?.Dispose();
                _engine = null;
            }
        }, TaskContinuationOptions.OnlyOnRanToCompletion);
    }

    protected override void Listen(CancellationToken stop)
    {
        _leaves = false;
        try
        {
            if (_byKey)
            {
                ListenHeld(stop);
                return;
            }
            var engine = Engine(stop);
            Show(ListenState.Starting, "Warming up");
            var s = _setup;
            engine.Recognize(new float[ParakeetEngine.Rate], [.. s.Words.Where(w => w.Active).Select(w => w.Name)], s.Language);
            string? spelled = null;
            while (true)
            {
                stop.ThrowIfCancellationRequested();
                s = _setup;
                using var input = audio.Open(new(s.Input), ParakeetEngine.Rate);
                using var cutter = new SpeechCutter();
                Show(ListenState.On);
                Note(NoteKind.Good, $"Listening to {input.Name}");
                if (!s.Words.Any(w => w.Active)) Note(NoteKind.Warning, "No active words yet. What is heard still shows here.");
                // Until another microphone is chosen.
                while (_setup.Input == s.Input)
                {
                    CheckWords(engine, ref spelled);
                    var block = new float[SpeechCutter.Block];
                    input.Read(block, stop);
                    Level = Math.Max(block.Max(Math.Abs), Level * 0.8f);
                    Trail.Push(block, ParakeetEngine.Rate);
                    if (cutter.Push(block) is { } said) Hear(engine, said);
                }
            }
        }
        finally { UnloadLater(); }
    }

    void Hear(ISpeechEngine engine, float[] said)
    {
        var s = _setup;
        var active = s.Words.Where(w => w.Active).ToList();
        var (text, scores) = engine.Recognize(said, [.. active.Select(w => w.Name)], s.Language);
        Said?.Invoke(new(text, scores, active));
        var found = Decide(text, scores, active, s.Sentences);
        if (found.Count == 0)
        {
            int best = scores.Length == 0 ? -1 : Array.IndexOf(scores, scores.Max());
            string close = best >= 0 && scores[best] >= 0.05 ? $", closest {active[best].Name} {Score(scores[best])}" : "";
            Note(NoteKind.Quiet, $"{(Words.Normalize(text).Length > 0 ? $"\"{text}\"" : "Sound")}: no match{close}");
        }
        foreach (var (w, score) in found)
        {
            string how = score is { } v ? Score(v) : "in a sentence";
            if (!s.Test && _lastRun.TryGetValue(w.Id, out long last) && Stopwatch.GetElapsedTime(last).TotalSeconds < w.Cooldown)
            {
                Note(NoteKind.Warning, $"{w.Name} ({how}): still in cooldown");
                continue;
            }
            var (kind, result) = React(w, s.Test);
            if (!s.Test && kind == NoteKind.Good) _lastRun[w.Id] = Stopwatch.GetTimestamp();
            Note(kind, $"{w.Name} ({how}): {result}");
        }
    }

    public static string Score(double v) => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>At most one word by its sound. Otherwise, if allowed, every listed word in the written sentence.</summary>
    public static List<(TriggerSetup Word, double? Score)> Decide(string text, double[] scores, IReadOnlyList<TriggerSetup> words, bool sentences)
    {
        int best = -1;
        for (int i = 0; i < words.Count; i++)
            if (scores[i] >= words[i].Threshold && (best < 0 || scores[i] > scores[best])) best = i;
        if (best >= 0) return [(words[best], scores[best])];
        if (!sentences || !Words.Normalize(text).Contains(' ')) return [];
        return [.. Words.InSentence(text, [.. words.Select(w => w.Name)]).Select(i => (words[i], (double?)null))];
    }

    public override void Dispose()
    {
        base.Dispose();
        lock (_engineLock)
        {
            _unload?.Cancel();
            _engine?.Dispose();
            _engine = null;
        }
    }
}
