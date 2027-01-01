namespace DeviceMacro.Core;

/// <summary>A voice that can read a text aloud.</summary>
/// <param name="Language">Such as fi-FI.</param>
public sealed record SpeakerVoice(string Name, string Language);

/// <summary>Turns text into speech.</summary>
public interface ISpeaker
{
    /// <summary>The voices that this computer has.</summary>
    IReadOnlyList<SpeakerVoice> Voices();
    /// <summary>Makes a sound file where the text is said.</summary>
    /// <param name="voice">The name of the voice, or null for the one Windows uses.</param>
    Task Make(string text, string? voice, string file, CancellationToken stop);
}

/// <summary>The steps of macros that talk with the person: saying a text, and asking for a Yes or a No that is spoken.</summary>
public static class Talking
{
    /// <summary>What counts as a Yes and what as a No, in the form of two lines of a word list.</summary>
    public static IReadOnlyList<string> YesAndNo(VoiceLanguage language) => language == VoiceLanguage.Finnish
        ? ["kyllä, joo, juu, jep", "ei, en, ei kiitos"]
        : ["yes, yeah, yep, sure, okay", "no, nope, nah, no thanks"];

    /// <summary>Says the text of a step, and returns when all is said. Nothing is said when the text is empty.</summary>
    public static async Task Say(ISpeaker? speaker, ISoundPlayer? sounds, MacroStep s, PauseGate? pause, CancellationToken stop)
    {
        if (speaker == null || sounds == null) throw new InvalidOperationException("Text can't be read aloud here.");
        if (string.IsNullOrWhiteSpace(s.Text)) return;
        string file = Path.Combine(Path.GetTempPath(), $"devicemacro-speech-{Guid.NewGuid():N}.wav");
        try
        {
            await speaker.Make(s.Text, s.Voice, file, stop);
            await sounds.Play(file, 100, stop, pause, s.Output);
            stop.ThrowIfCancellationRequested();
        }
        finally
        {
            try { File.Delete(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Windows empties the folder itself. */ }
        }
    }

    /// <summary>Asks the question of an <see cref="StepKind.IfVoice"/> step, in a window or aloud, and listens for the answer. Null when none came in time.</summary>
    public static async Task<bool?> Ask(MacroStep s, VoiceCommands voice, IDesktop desk, Func<CancellationToken, Task> say, Func<bool>? paused, Action<string, double>? progress, CancellationToken stop)
    {
        static bool? Answer(int heard) => heard < 0 ? null : heard == 0;
        Task<int> Listen(Func<Task> ready, CancellationToken until) =>
            voice.Listen(s, YesAndNo(s.Language ?? VoiceLanguage.English), until, ready, paused, progress);
        // It listens only after the question, or it would hear itself.
        if (s.Aloud == true) return Answer(await Listen(() => say(stop), stop));

        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var listening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var shown = desk.AskYesNo(s.Text ?? "", over.Token, listening.Task);
        var heard = Listen(() => { listening.TrySetResult(); return Task.CompletedTask; }, over.Token);
        await Task.WhenAny(shown, heard);
        over.Cancel();
        // The window must be gone and the microphone free before the next step.
        bool? pressed = null;
        try { pressed = await shown; }
        catch (OperationCanceledException) { }
        int said = -1;
        try { said = await heard; }
        catch (OperationCanceledException) { }
        // The buttons work without a microphone too.
        catch (Exception) when (pressed != null) { }
        stop.ThrowIfCancellationRequested();
        return pressed ?? Answer(said);
    }
}

/// <summary>Listens to a microphone until one of some words is said, or writes down what is said. It uses the same speech model as VoiceMacro, and the microphone is open only meanwhile.</summary>
public sealed class VoiceCommands(IAudioFinder audio, ISpeechLoader loader) : IDisposable
{
    /// <summary>How well a word must match, as for a new word of VoiceMacro.</summary>
    public const double UsualThreshold = 0.6, LeastThreshold = 0.05;
    /// <summary>The model takes about 1 GB of memory and a few seconds to load, so it stays for a while after each use.</summary>
    public TimeSpan KeepModel { get; init; } = TimeSpan.FromMinutes(5);

    readonly CancellationTokenSource _end = new();

    /// <summary>The number of the line that was heard, or -1 when the time limit of the step ran out first. Loading the model does not use up the time.</summary>
    /// <param name="s">Has the microphone, the language, the threshold, whether sentences count and the time limit.</param>
    /// <param name="words">Forms that mean the same have commas between them.</param>
    /// <param name="ready">Called when the model has been loaded, before the microphone is opened.</param>
    /// <param name="paused">While it is so, nothing is heard and the time limit stands still.</param>
    /// <param name="progress">Gets how the download and the loading of the model go, as a text and a part from 0 to 1.</param>
    /// <param name="other">Gets what was said when it was none of the words, the number of the line that was nearest and how well it matched, 0 to 1.</param>
    public Task<int> Listen(MacroStep s, IReadOnlyList<string> words, CancellationToken stop, Func<Task>? ready = null, Func<bool>? paused = null, Action<string, double>? progress = null, Action<string, int, double>? other = null)
    {
        if (words.Count == 0) throw new InvalidOperationException("There are no words to listen for.");
        return WithModel(progress, stop, async engine =>
        {
            if (words.FirstOrDefault(w => !engine.Supports(w)) is { } odd) throw new InvalidOperationException($"The speech model can't spell \"{odd}\", so it can't be heard. Use only letters.");
            if (ready != null) await ready();
            return Hear(engine, s, words, paused, other, stop);
        });
    }

    Task<T> WithModel<T>(Action<string, double>? progress, CancellationToken stop, Func<ISpeechEngine, Task<T>> use) => Task.Run(async () =>
    {
        var engine = loader.Load(progress ?? ((_, _) => { }), stop);
        try { return await use(engine); }
        finally { _ = Task.Delay(KeepModel, _end.Token).ContinueWith(_ => engine.Dispose(), TaskScheduler.Default); }
    }, stop);

    int Hear(ISpeechEngine engine, MacroStep s, IReadOnlyList<string> words, Func<bool>? paused, Action<string, int, double>? other, CancellationToken stop)
    {
        List<TriggerSetup> all = [.. words.Select((w, i) => new TriggerSetup(i.ToString(), w, true, Math.Clamp(s.Threshold ?? UsualThreshold, LeastThreshold, 1), 0, null))];
        int timeout = MacroRunner.Clamp(s.TimeoutMs);
        // Counted from the sound itself, so that what was said in time counts also when recognizing it takes longer.
        double left = timeout > 0 ? timeout : double.PositiveInfinity;
        using var input = audio.Open(new(s.Device ?? ""), ParakeetEngine.Rate);
        var cutter = new SpeechCutter();
        try
        {
            for (bool rested = false; ;)
            {
                var block = new float[SpeechCutter.Block];
                input.Read(block, stop);
                if (paused?.Invoke() == true)
                {
                    rested = true;
                    continue;
                }
                if (rested)
                {
                    // Half a word from before the pause must not be joined to what is said after it.
                    cutter.Dispose();
                    cutter = new();
                    rested = false;
                }
                left -= 1000.0 * SpeechCutter.Block / ParakeetEngine.Rate;
                if (cutter.Push(block) is { } said)
                {
                    var (text, scores) = engine.Recognize(said, words, s.Language ?? VoiceLanguage.English);
                    stop.ThrowIfCancellationRequested();
                    if (VoiceListener.Decide(text, scores, all, s.Sentences != false) is [var (word, _), ..]) return all.IndexOf(word);
                    if (Words.Normalize(text).Length > 0) other?.Invoke(text, Array.IndexOf(scores, scores.Max()), scores.Max());
                }
                // A word that has begun is heard to its end.
                if (left <= 0 && !cutter.Speaking) return -1;
            }
        }
        finally { cutter.Dispose(); }
    }

    /// <summary>The progress of a dictation when the microphone is open.</summary>
    public const string SpeakNow = "Speak now";
    /// <summary>How long a silence ends a dictation, in milliseconds.</summary>
    public const int UsualSilence = 2000, LeastSilence = 500, MostSilence = 60_000;
    /// <summary>After this many seconds the next short pause is a place to cut, so that a long dictation is written in parts. Without a pause it is cut at the longest.</summary>
    const int LongPart = 20, LongestPart = 35;

    /// <summary>Writes down what the person says until they are silent. Null when they did not begin in the time limit of the step.</summary>
    /// <param name="s">Has the microphone, the language, the silence that ends it and the time limit.</param>
    /// <param name="paused">While it is so, nothing is heard and the time stands still.</param>
    /// <param name="progress">Tells how the loading of the model goes, as a text and a part from 0 to 1, and then <see cref="SpeakNow"/>.</param>
    /// <param name="finished">When it is so, the dictation ends at once with what has been said.</param>
    public Task<string?> Dictate(MacroStep s, CancellationToken stop, Func<bool>? paused = null, Action<string, double>? progress = null, Func<bool>? finished = null) =>
        WithModel(progress, stop, engine => Task.FromResult(Write(engine, s, paused, progress, finished, stop)));

    string? Write(ISpeechEngine engine, MacroStep s, Func<bool>? paused, Action<string, double>? progress, Func<bool>? finished, CancellationToken stop)
    {
        const double blockMs = 1000.0 * SpeechCutter.Block / ParakeetEngine.Rate;
        int timeout = MacroRunner.Clamp(s.TimeoutMs);
        double left = timeout > 0 ? timeout : double.PositiveInfinity;
        int silence = (int)Math.Ceiling(Math.Clamp(s.Ms ?? UsualSilence, LeastSilence, MostSilence) / blockMs);
        List<string> texts = [];
        // The sound that has not been written yet. Short pauses stay in it, because whole sentences are recognized better than pieces of them.
        List<float[]> sound = [];
        // Where the last speech in it ended, or 0 when there is none, and how many blocks of silence have come after it.
        int end = 0, quiet = 0;

        void WriteDown(int count)
        {
            string text = engine.Recognize([.. sound.Take(count).SelectMany(b => b)], [], s.Language ?? VoiceLanguage.English).Text.Trim();
            stop.ThrowIfCancellationRequested();
            // A cough has no words in it.
            if (Words.Normalize(text).Length > 0) texts.Add(text);
            sound.RemoveRange(0, count);
            end = 0;
        }

        string Said() => s.PlainWords == true ? Words.Plain(string.Join(' ', texts)) : string.Join(' ', texts);

        using var input = audio.Open(new(s.Device ?? ""), ParakeetEngine.Rate);
        var cutter = new SpeechCutter();
        try
        {
            progress?.Invoke(SpeakNow, 0);
            for (bool rested = false; ;)
            {
                var block = new float[SpeechCutter.Block];
                input.Read(block, stop);
                if (paused?.Invoke() == true)
                {
                    rested = true;
                    continue;
                }
                if (rested)
                {
                    // What was said before the pause is kept, but not joined to what is said after it.
                    if (end > 0 || cutter.Speaking) WriteDown(cutter.Speaking ? sound.Count : end);
                    sound.Clear();
                    cutter.Dispose();
                    cutter = new();
                    (rested, quiet) = (false, 0);
                }
                left -= blockMs;
                sound.Add(block);
                if (cutter.Push(block) != null)
                {
                    (end, quiet) = (sound.Count, SpeechCutter.EndBlocks);
                    if (sound.Count * blockMs > LongestPart * 1000) WriteDown(end);
                }
                else if (!cutter.Speaking) quiet++;
                if (finished?.Invoke() == true)
                {
                    progress?.Invoke("Writing", 0);
                    // The last word may be still going on.
                    if (end > 0 || cutter.Speaking) WriteDown(cutter.Speaking ? sound.Count : end);
                    return texts.Count > 0 ? Said() : null;
                }
                if (cutter.Speaking) continue;
                if (end > 0 && quiet > SpeechCutter.EndBlocks + 1 && sound.Count * blockMs > LongPart * 1000) WriteDown(end);
                if (quiet >= silence && (end > 0 || texts.Count > 0))
                {
                    progress?.Invoke("Writing", 0);
                    if (end > 0) WriteDown(end);
                    if (texts.Count > 0) return Said();
                    progress?.Invoke(SpeakNow, 0);
                }
                if (end > 0 || texts.Count > 0) continue;
                if (left <= 0) return null;
                // The beginning of a word is a little before it is noticed.
                if (sound.Count > 10) sound.RemoveRange(0, sound.Count - 10);
            }
        }
        finally { cutter.Dispose(); }
    }

    public void Dispose() => _end.Cancel();
}
