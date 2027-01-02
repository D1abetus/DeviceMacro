namespace DeviceMacro.Core;

/// <summary>Loads the speech model once for all the windows of VoiceMacro, because it takes about 1 GB of memory. It is let go when the last of them has let go of it.</summary>
public sealed class SharedSpeech(ISpeechLoader loader) : ISpeechLoader
{
    readonly SemaphoreSlim _one = new(1);
    ISpeechEngine? _engine;
    int _users;

    public ISpeechEngine Load(Action<string, double> progress, CancellationToken stop)
    {
        if (!_one.Wait(0, CancellationToken.None))
        {
            progress("Loading the speech model", 0);
            _one.Wait(stop);
        }
        try
        {
            _engine ??= loader.Load(progress, stop);
            _users++;
            return new Share(this, _engine);
        }
        finally { _one.Release(); }
    }

    void LetGo()
    {
        _one.Wait();
        try
        {
            if (--_users > 0) return;
            _engine?.Dispose();
            _engine = null;
        }
        finally { _one.Release(); }
    }

    sealed class Share(SharedSpeech from, ISpeechEngine engine) : ISpeechEngine
    {
        int _gone;

        // One at a time, as when there is only one window.
        public (string Text, double[] Scores) Recognize(float[] audio, IReadOnlyList<string> words, VoiceLanguage language)
        {
            lock (engine) return engine.Recognize(audio, words, language);
        }

        public IReadOnlyList<SaidWord> Listen(float[] audio, VoiceLanguage language)
        {
            lock (engine) return engine.Listen(audio, language);
        }

        public bool Supports(string word)
        {
            lock (engine) return engine.Supports(word);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _gone, 1) == 0) from.LetGo();
        }
    }
}
