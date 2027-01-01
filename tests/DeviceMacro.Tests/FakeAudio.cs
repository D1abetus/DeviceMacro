using System.Collections.Concurrent;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>Plays what the test gives it, and silence in between, faster than real time.</summary>
sealed class FakeAudio : IAudioFinder
{
    public readonly ConcurrentQueue<AudioSource> Opened = new();
    readonly ConcurrentQueue<float> _sound = new();
    public (int Rate, int Channels) Format;
    public string? Problem;
    /// <summary>How much of the sound has not been read yet.</summary>
    public int Left => _sound.Count;

    public void Play(IEnumerable<float> sound) { foreach (float x in sound) _sound.Enqueue(x); }

    public void Clear() => _sound.Clear();

    public IAudioStream Open(AudioSource source, int rate, int channels = 1)
    {
        Format = (rate, channels);
        if (Problem != null) throw new InvalidOperationException(Problem);
        Opened.Enqueue(source);
        return new Stream(this, source);
    }

    sealed class Stream(FakeAudio from, AudioSource source) : IAudioStream
    {
        public string Name => source.Program ?? (source.Device.Length > 0 ? source.Device : "default");
        public void Read(Span<float> block, CancellationToken stop)
        {
            if (from.Problem != null) throw new InvalidOperationException(from.Problem);
            stop.ThrowIfCancellationRequested();
            if (from._sound.IsEmpty) Thread.Sleep(1);
            for (int i = 0; i < block.Length; i++) block[i] = from._sound.TryDequeue(out float x) ? x : 0;
        }
        public void Dispose() { }
    }

    /// <summary>A short sound that is not like the others.</summary>
    public static float[] Tone(double from, double to, double seconds = 0.3) =>
        [.. Enumerable.Range(0, (int)(seconds * 48000)).Select(i => i / 48000.0).Select(t => (float)(0.5 * Math.Sin(2 * Math.PI * (from + (to - from) * t) * t) * Math.Exp(-6 * t)))];
}

/// <summary>Hears in every sound the text that the test sets.</summary>
sealed class FakeSpeech : ISpeechLoader, ISpeechEngine
{
    public volatile string Says = "";
    public int Loads, Disposed;
    public TimeSpan LoadTime;

    public ISpeechEngine Load(Action<string, double> progress, CancellationToken stop)
    {
        progress("Loading the speech model", 0.5);
        if (stop.WaitHandle.WaitOne(LoadTime)) throw new OperationCanceledException(stop);
        Loads++;
        return this;
    }
    public (string Text, double[] Scores) Recognize(float[] audio, IReadOnlyList<string> words, VoiceLanguage language) =>
        (Says, [.. words.Select(w => Words.Spellings(w).Contains(Words.Normalize(Says)) ? 0.95 : 0.1)]);
    public bool Supports(string word) => !word.Contains('7');
    public void Dispose() => Disposed++;

    /// <summary>Real speech, with silence after it so that it ends.</summary>
    public static float[] Speech()
    {
        using var file = Assets.Open("prompt_fi.wav");
        return [.. new float[8000], .. Wav.Read(file, ParakeetEngine.Rate), .. new float[16000]];
    }
}
