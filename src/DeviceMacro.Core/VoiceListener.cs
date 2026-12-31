using System.Collections.Concurrent;
using System.Diagnostics;

namespace DeviceMacro.Core;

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

    public void SetUp(VoiceSetup setup) => _setup = setup;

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
        try
        {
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
                    string words = string.Join('\n', _setup.Words.Select(w => w.Name));
                    if (words != spelled)
                        foreach (var w in _setup.Words.Where(w => !engine.Supports(w.Name)))
                            Note(NoteKind.Warning, $"The speech model can't spell \"{w.Name}\", so it can't be heard. Use only letters.");
                    spelled = words;
                    var block = new float[SpeechCutter.Block];
                    input.Read(block, stop);
                    Level = Math.Max(block.Max(Math.Abs), Level * 0.8f);
                    if (cutter.Push(block) is { } said) Hear(engine, said);
                }
            }
        }
        finally
        {
            Level = 0;
            UnloadLater();
        }
    }

    void Hear(ISpeechEngine engine, float[] said)
    {
        var s = _setup;
        var active = s.Words.Where(w => w.Active).ToList();
        var (text, scores) = engine.Recognize(said, [.. active.Select(w => w.Name)], s.Language);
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

    internal static string Score(double v) => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>At most one word by its sound. Otherwise, if allowed, every listed word in the written sentence.</summary>
    internal static List<(TriggerSetup Word, double? Score)> Decide(string text, double[] scores, IReadOnlyList<TriggerSetup> words, bool sentences)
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
