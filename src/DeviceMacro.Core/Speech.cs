using System.Globalization;
using System.Numerics.Tensors;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.ML.OnnxRuntime;

namespace DeviceMacro.Core;

public enum VoiceLanguage { English, Finnish }

/// <summary>Turns speech into text, and says how well each word of a list fits what was said.</summary>
public interface ISpeechEngine : IDisposable
{
    /// <summary>One score from 0 to 1 for each word, in the same order. The audio is 16 kHz.</summary>
    (string Text, double[] Scores) Recognize(float[] audio, IReadOnlyList<string> words, VoiceLanguage language);
    /// <summary>False when the model has no way to spell the word.</summary>
    bool Supports(string word);
    /// <summary>The words that were said, with the seconds when they were. The audio is 16 kHz. An engine that does not know the times spreads them evenly.</summary>
    IReadOnlyList<SaidWord> Listen(float[] audio, VoiceLanguage language)
    {
        var words = Recognize(audio, [], language).Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        double each = audio.Length / 16000.0 / Math.Max(1, words.Length);
        return [.. words.Select((w, i) => new SaidWord(w, i * each, (i + 1) * each))];
    }
}

/// <param name="From">In seconds from the start of the sound.</param>
public readonly record struct SaidWord(string Text, double From, double To);

public interface ISpeechLoader
{
    /// <summary>Gets the speech model, from the internet the first time. Progress is a text and a part from 0 to 1.</summary>
    ISpeechEngine Load(Action<string, double> progress, CancellationToken stop);
}

/// <summary>Compares words as text.</summary>
public static partial class Words
{
    [GeneratedRegex(@"[^\w\s]")] private static partial Regex Signs();
    // Not those inside a word or a number, such as 8.30.
    [GeneratedRegex(@"(?<!\w)[.,?!:;""…“”„«»]+|[.,?!:;""…“”„«»]+(?!\w)")] private static partial Regex Punctuation();

    public static string Normalize(string text) =>
        string.Join(' ', Signs().Replace(text.ToLowerInvariant(), " ").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Small letters without punctuation. Words such as don't stay whole.</summary>
    public static string Plain(string text) =>
        string.Join(' ', Punctuation().Replace(text.ToLowerInvariant(), " ").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>"kala, kalaa" is one word with two accepted spellings.</summary>
    public static List<string> Spellings(string word) => [.. word.Split(',').Select(Normalize).Where(s => s.Length > 0)];

    /// <summary>What the text alone says: exact, or a near miss of a long word.</summary>
    internal static double Match(string plain, string word)
    {
        double best = 0;
        foreach (string s in Spellings(word))
        {
            if (plain == s) return 0.9;
            string a = plain.Replace(" ", ""), b = s.Replace(" ", "");
            if (b.Length >= 7 && Likeness(a, b) is >= 0.88 and var ratio) best = Math.Max(best, 0.85 * ratio);
        }
        return best;
    }

    /// <summary>How alike two texts are, from 0 to 1: the share of letters in common runs.</summary>
    internal static double Likeness(string a, string b)
    {
        static int Common(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
        {
            int best = 0, atA = 0, atB = 0;
            for (int i = 0; i < a.Length; i++)
                for (int j = 0; j < b.Length; j++)
                {
                    int n = a[i..].CommonPrefixLength(b[j..]);
                    if (n > best) (best, atA, atB) = (n, i, j);
                }
            return best == 0 ? 0 : best + Common(a[..atA], b[..atB]) + Common(a[(atA + best)..], b[(atB + best)..]);
        }
        return a.Length + b.Length == 0 ? 1 : 2.0 * Common(a, b) / (a.Length + b.Length);
    }

    /// <summary>Numbers of the listed words that are whole words of the sentence, in the order they were said.</summary>
    public static List<int> InSentence(string text, IReadOnlyList<string> words)
    {
        string sentence = $" {Normalize(text)} ";
        return [.. words.Select((w, i) => (At: Spellings(w).Select(s => sentence.IndexOf($" {s} ", StringComparison.Ordinal)).Where(at => at >= 0).DefaultIfEmpty(-1).Min(), i))
            .Where(f => f.At >= 0).OrderBy(f => f.At).Select(f => f.i)];
    }
}

/// <summary>
/// The Parakeet speech model. Instead of only writing down what was said and comparing texts, every listed word
/// is scored directly against the sound. That is much more reliable for single words.
/// </summary>
public sealed class ParakeetEngine : ISpeechEngine
{
    public const int Rate = 16000;
    /// <summary>Samples behind one frame of the encoder's output.</summary>
    const int Frame = 1280;
    /// <summary>The token that means nothing new, and the number of tokens with it. After them the joiner gives 5 durations.</summary>
    const int Blank = 8192, Vocabulary = 8193, Durations = 5;
    /// <summary>What is longer than this is only searched as text.</summary>
    const double LongestWord = 3.5;
    const int Mels = 128, StateSize = 640;

    readonly InferenceSession _encoder, _decoder, _joiner;
    readonly RunOptions _run = new();
    readonly string[] _tokens;
    readonly Dictionary<string, int> _ids = [];
    readonly Dictionary<string, double> _merges = [];
    readonly bool[] _foreign = new bool[Vocabulary];
    readonly Dictionary<VoiceLanguage, (float[] Audio, int[] Said)> _prompts = [];
    readonly Dictionary<string, List<int[]>> _variants = [];
    readonly Dictionary<string, float[]> _predictions = [];
    readonly Fft _fft = new(512);
    readonly double[] _window = new double[512];
    readonly double[][] _filters = MelFilters();

    /// <summary>What the encoder made of the sound: Size values for each of Count frames, stored value by value.</summary>
    sealed record Encoded(float[] Data, int Size, int Count)
    {
        public Encoded From(int first)
        {
            int left = Math.Max(0, Count - first);
            var d = new float[Size * left];
            for (int i = 0; i < Size; i++) Data.AsSpan(i * Count + Count - left, left).CopyTo(d.AsSpan(i * left));
            return new(d, Size, left);
        }

        public Encoded At(int frame)
        {
            var d = new float[Size];
            for (int i = 0; i < Size; i++) d[i] = Data[i * Count + frame];
            return new(d, Size, 1);
        }
    }

    public ParakeetEngine(string folder)
    {
        SpeechLibrary.NoStatistics();
        using var options = new SessionOptions { IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) };
        // About 0.7 GB less memory.
        options.AddSessionConfigEntry("session.disable_prepacking", "1");
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        InferenceSession Open(string name) => new(Path.Combine(folder, $"{name}.int8.onnx"), options);
        (_encoder, _decoder, _joiner) = (Open("encoder"), Open("decoder"), Open("joiner"));
        _tokens = [.. File.ReadAllText(Path.Combine(folder, "tokens.txt")).Split('\n').Where(l => l.Length > 0).Select(l => l[..l.LastIndexOf(' ')])];
        for (int i = 0; i < _tokens.Length; i++) _ids[_tokens[i]] = i;
        foreach (string line in File.ReadAllText(Path.Combine(folder, "bpe.vocab")).Split('\n'))
            if (line.IndexOf('\t') is > 0 and var tab) _merges[line[..tab]] = double.Parse(line[(tab + 1)..], CultureInfo.InvariantCulture);
        for (int i = 0; i < Blank; i++) _foreign[i] = _tokens[i].EnumerateRunes().Any(r => Rune.IsLetter(r) && !IsLatin(r.Value));
        Fft.Hann(400).CopyTo(_window, 56);
    }

    static bool IsLatin(int c) => c is >= 'A' and <= 'z' or >= 0xC0 and <= 0x2AF or >= 0x1E00 and <= 0x1EFF or >= 0x2C60 and <= 0x2C7F
        or >= 0xA722 and <= 0xA7FF or >= 0xFB00 and <= 0xFB06 or >= 0xFF21 and <= 0xFF5A;

    // --- text --------------------------------------------------------------------------

    internal int[]? Encode(string text)
    {
        var parts = ("▁" + text.Replace(' ', '▁')).EnumerateRunes().Select(r => r.ToString()).ToList();
        while (true)
        {
            (double Score, int At) best = (double.NegativeInfinity, -1);
            for (int i = 0; i + 1 < parts.Count; i++)
                if (_merges.TryGetValue(parts[i] + parts[i + 1], out double score) && score > best.Score) best = (score, i);
            if (best.At < 0) break;
            parts[best.At] += parts[best.At + 1];
            parts.RemoveAt(best.At + 1);
        }
        return parts.All(_ids.ContainsKey) ? [.. parts.Select(p => _ids[p])] : null;
    }

    public bool Supports(string word) => Words.Spellings(word) is { Count: > 0 } all && all.All(s => Encode(s) != null);

    List<int[]> Variants(string word)
    {
        if (_variants.TryGetValue(word, out var known)) return known;
        var found = new List<int[]>();
        foreach (string s in Words.Spellings(word))
            foreach (string cased in new[] { s, char.ToUpperInvariant(s[0]) + s[1..] }.Distinct())
                foreach (string end in new[] { "", "." })
                    if (Encode(cased + end) is { } ids) found.Add(ids);
        if (_variants.Count > 4000) _variants.Clear();
        return _variants[word] = found;
    }

    // --- sound -------------------------------------------------------------------------

    static double[][] MelFilters()
    {
        static double ToMel(double f) => f < 1000 ? f * 3 / 200 : 15 + Math.Log(f / 1000) / (Math.Log(6.4) / 27);
        static double ToHz(double m) => m < 15 ? m * 200 / 3 : 1000 * Math.Exp((m - 15) * Math.Log(6.4) / 27);
        double top = ToMel(Rate / 2.0);
        var at = Enumerable.Range(0, Mels + 2).Select(i => ToHz(top * i / (Mels + 1))).ToArray();
        return [.. Enumerable.Range(0, Mels).Select(m => Enumerable.Range(0, 257).Select(k =>
        {
            double f = k * (Rate / 2.0) / 256;
            double up = (f - at[m]) / (at[m + 1] - at[m]), down = (at[m + 2] - f) / (at[m + 2] - at[m + 1]);
            return Math.Max(0, Math.Min(up, down)) * 2 / (at[m + 2] - at[m]);
        }).ToArray())];
    }

    /// <summary>The spectrum of the sound over time, as the encoder wants it.</summary>
    (float[] Data, int Frames) Features(float[] audio)
    {
        var x = new float[audio.Length + 512];
        for (int i = 0; i < audio.Length; i++) x[256 + i] = i == 0 ? audio[0] : audio[i] - 0.97f * audio[i - 1];
        int frames = audio.Length / 160 + 1;
        var mel = new double[Mels, frames];
        var power = new double[257];
        for (int t = 0; t < frames; t++)
        {
            _fft.Power(x.AsSpan(t * 160, 512), _window, power);
            for (int m = 0; m < Mels; m++) mel[m, t] = Math.Log(TensorPrimitives.Dot<double>(_filters[m], power) + Math.Pow(2, -24));
        }
        var data = new float[Mels * frames];
        for (int m = 0; m < Mels; m++)
        {
            double mean = 0, spread = 0;
            for (int t = 0; t < frames; t++) mean += mel[m, t] / frames;
            for (int t = 0; t < frames; t++) spread += (mel[m, t] - mean) * (mel[m, t] - mean);
            spread = Math.Sqrt(spread / Math.Max(1, frames - 1)) + 1e-5;
            for (int t = 0; t < frames; t++) data[m * frames + t] = (float)((mel[m, t] - mean) / spread);
        }
        return (data, frames);
    }

    // --- the network -------------------------------------------------------------------

    IDisposableReadOnlyCollection<OrtValue> Run(InferenceSession net, params OrtValue[] inputs)
    {
        try { return net.Run(_run, net.InputNames, inputs, net.OutputNames); }
        finally { foreach (var i in inputs) i.Dispose(); }
    }

    static OrtValue Tensor<T>(T[] data, params long[] shape) where T : unmanaged => OrtValue.CreateTensorValueFromMemory(data, shape);

    Encoded EncodeSound(float[] audio)
    {
        var (data, frames) = Features(audio);
        using var result = Run(_encoder, Tensor(data, 1, Mels, frames), Tensor(new long[] { frames }, 1));
        var shape = result[0].GetTensorTypeAndShape().Shape;
        var all = new Encoded(result[0].GetTensorDataAsSpan<float>().ToArray(), (int)shape[1], (int)shape[2]);
        int count = (int)result[1].GetTensorDataAsSpan<long>()[0];
        if (count == all.Count) return all;
        var cut = new float[all.Size * count];
        for (int i = 0; i < all.Size; i++) all.Data.AsSpan(i * all.Count, count).CopyTo(cut.AsSpan(i * count));
        return new(cut, all.Size, count);
    }

    /// <summary>What the prediction network expects after these tokens.</summary>
    float[] Predict(ReadOnlySpan<int> before)
    {
        string key = string.Join(',', before.ToArray());
        if (_predictions.TryGetValue(key, out var known)) return known;
        int[] ids = [Blank, .. before];
        using var result = Run(_decoder, Tensor(ids, 1, ids.Length), Tensor(new[] { ids.Length }, 1),
            Tensor(new float[2 * StateSize], 2, 1, StateSize), Tensor(new float[2 * StateSize], 2, 1, StateSize));
        var all = result[0].GetTensorDataAsSpan<float>();
        var last = new float[all.Length / ids.Length];
        for (int i = 0; i < last.Length; i++) last[i] = all[i * ids.Length + ids.Length - 1];
        if (_predictions.Count > 8000) _predictions.Clear();
        return _predictions[key] = last;
    }

    /// <summary>Calls back with the raw values of every pair of frame and state: tokens first, then durations.</summary>
    void Join(Encoded sound, IReadOnlyList<float[]> states, PairReader each)
    {
        int size = states[0].Length, count = states.Count;
        var joined = new float[size * count];
        for (int s = 0; s < count; s++)
            for (int i = 0; i < size; i++) joined[i * count + s] = states[s][i];
        using var result = Run(_joiner, Tensor(sound.Data, 1, sound.Size, sound.Count), Tensor(joined, 1, size, count));
        var all = result[0].GetTensorDataAsSpan<float>();
        const int one = Vocabulary + Durations;
        for (int t = 0; t < sound.Count; t++)
            for (int s = 0; s < count; s++) each(t, s, all.Slice((t * count + s) * one, one));
    }

    delegate void PairReader(int frame, int state, ReadOnlySpan<float> values);

    /// <summary>The logarithm of the sum of e to each value.</summary>
    static double LogSum(ReadOnlySpan<float> values, float[] scratch)
    {
        float top = TensorPrimitives.Max(values);
        var part = scratch.AsSpan(0, values.Length);
        TensorPrimitives.Subtract(values, top, part);
        TensorPrimitives.Exp(part, part);
        return top + Math.Log(TensorPrimitives.Sum<float>(part));
    }

    static double LogAdd(double a, double b)
    {
        if (a < b) (a, b) = (b, a);
        return double.IsNegativeInfinity(b) ? a : a + Math.Log(1 + Math.Exp(b - a));
    }

    /// <summary>Writes down what was said, always taking the likeliest next token.</summary>
    /// <param name="times">Gets the frame of each token.</param>
    int[] Transcribe(Encoded sound, int[] before, List<int>? times = null)
    {
        List<int> said = [.. before];
        for (int t = 0, stay = 0; t < sound.Count;)
        {
            int best = Blank, step = 0;
            Join(sound.At(t), [Predict(said.ToArray())], (_, _, values) =>
            {
                for (int i = 0; i < Vocabulary; i++)
                    if (!_foreign[i] && (values[i] > values[best] || values[i] == values[best] && i < best)) best = i;
                step = TensorPrimitives.IndexOfMax(values[Vocabulary..]);
            });
            if (best != Blank)
            {
                said.Add(best);
                times?.Add(t);
                stay++;
            }
            if (best == Blank || stay > 5) step = Math.Max(step, 1);
            if (step > 0) stay = 0;
            t += step;
        }
        return [.. said.Skip(before.Length)];
    }

    /// <summary>How likely each row of tokens is for the sound, as a logarithm, over every way to place it in time.</summary>
    double[] Score(Encoded sound, int[] before, List<int[]> rows)
    {
        // Rows that start the same share their states.
        var numbers = new Dictionary<string, int>();
        var states = new List<float[]>();
        var wanted = new List<HashSet<int>>();
        var index = new int[rows.Count][];
        for (int k = 0; k < rows.Count; k++)
        {
            index[k] = new int[rows[k].Length + 1];
            for (int u = 0; u <= rows[k].Length; u++)
            {
                string key = string.Join(',', rows[k][..u]);
                if (!numbers.TryGetValue(key, out int n))
                {
                    numbers[key] = n = states.Count;
                    states.Add(Predict([.. before, .. rows[k][..u]]));
                    wanted.Add([]);
                }
                index[k][u] = n;
                if (u < rows[k].Length) wanted[n].Add(rows[k][u]);
            }
        }
        int frames = sound.Count;
        var blank = new double[frames, states.Count];
        var stay = new double[frames, states.Count, Durations];
        var token = new Dictionary<int, double>[frames, states.Count];
        var scratch = new float[Vocabulary];
        const int block = 32; // the joiner's output is large
        for (int first = 0; first < states.Count; first += block)
            Join(sound, states.GetRange(first, Math.Min(block, states.Count - first)), (t, s, values) =>
            {
                s += first;
                double all = LogSum(values[..Vocabulary], scratch), time = LogSum(values[Vocabulary..], scratch);
                blank[t, s] = values[Blank] - all;
                for (int d = 0; d < Durations; d++) stay[t, s, d] = values[Vocabulary + d] - time;
                var tokens = token[t, s] = [];
                foreach (int id in wanted[s]) tokens[id] = values[id] - all;
            });

        var result = new double[rows.Count];
        for (int k = 0; k < rows.Count; k++)
        {
            int length = rows[k].Length;
            var at = new double[frames + Durations, length + 1];
            for (int t = 0; t < frames + Durations; t++)
                for (int u = 0; u <= length; u++) at[t, u] = double.NegativeInfinity;
            at[0, 0] = 0;
            for (int t = 0; t < frames; t++)
                for (int u = 0; u <= length; u++)
                {
                    double now = at[t, u];
                    if (double.IsNegativeInfinity(now)) continue;
                    int s = index[k][u];
                    double next = u < length ? token[t, s][rows[k][u]] : double.NegativeInfinity;
                    if (u < length) at[t, u + 1] = LogAdd(at[t, u + 1], now + next + stay[t, s, 0]);
                    for (int d = 1; d < Durations; d++)
                    {
                        at[t + d, u] = LogAdd(at[t + d, u], now + blank[t, s] + stay[t, s, d]);
                        if (u < length) at[t + d, u + 1] = LogAdd(at[t + d, u + 1], now + next + stay[t, s, d]);
                    }
                }
            result[k] = double.NegativeInfinity;
            for (int t = frames; t < frames + Durations; t++) result[k] = LogAdd(result[k], at[t, length]);
        }
        return result;
    }

    /// <summary>
    /// A short spoken sentence in front of the sound steers the model to Finnish. In testing it helped Finnish and hurt English.
    /// </summary>
    (float[] Audio, int[] Said) Prompt(VoiceLanguage language)
    {
        if (_prompts.TryGetValue(language, out var known)) return known;
        if (language != VoiceLanguage.Finnish) return _prompts[language] = ([], []);
        using var file = Assets.Open("prompt_fi.wav");
        float[] audio = [.. Wav.Read(file, Rate), .. new float[(int)(0.3 * Rate)]];
        audio = audio[..(audio.Length / Frame * Frame)];
        return _prompts[language] = (audio, Transcribe(EncodeSound(audio), []));
    }

    /// <summary>How far below the free text a word may be, in logarithms, before its score is 0.</summary>
    static double Scale(VoiceLanguage language) => language == VoiceLanguage.Finnish ? 20 : 10;

    public IReadOnlyList<SaidWord> Listen(float[] audio, VoiceLanguage language)
    {
        var (prompt, before) = Prompt(language);
        var sound = EncodeSound([.. prompt, .. audio]).From(prompt.Length / Frame);
        List<int> times = [];
        var ids = Transcribe(sound, before, times);
        List<SaidWord> all = [];
        foreach (var (i, id) in ids.Index())
        {
            // A token that begins a word has this sign in front.
            string text = _tokens[id];
            double at = times[i] * (double)Frame / Rate, end = Math.Min(at + 0.24, audio.Length / (double)Rate);
            if (all.Count == 0 || text.StartsWith('▁')) all.Add(new(text.Replace("▁", ""), at, end));
            // A full stop can come long after the word itself.
            else all[^1] = new(all[^1].Text + text, all[^1].From, text.Any(char.IsLetterOrDigit) ? end : all[^1].To);
        }
        return [.. all.Where(w => w.Text.Length > 0)];
    }

    public (string Text, double[] Scores) Recognize(float[] audio, IReadOnlyList<string> words, VoiceLanguage language)
    {
        var (prompt, before) = Prompt(language);
        var sound = EncodeSound([.. prompt, .. audio]).From(prompt.Length / Frame);
        var ids = Transcribe(sound, before);
        string text = string.Concat(ids.Select(i => _tokens[i])).Replace('▁', ' ').Trim();
        var scores = new double[words.Count];
        if (words.Count > 0 && audio.Length <= LongestWord * Rate)
        {
            List<int[]> rows = [ids, []];
            var owner = new List<int> { -1, -1 };
            for (int w = 0; w < words.Count; w++)
                foreach (var v in Variants(words[w]))
                {
                    rows.Add(v);
                    owner.Add(w);
                }
            var s = Score(sound, before, rows);
            double free = LogAdd(s[0], s[1]);
            var sums = Enumerable.Repeat(double.NegativeInfinity, words.Count).ToArray();
            for (int i = 2; i < rows.Count; i++) sums[owner[i]] = LogAdd(sums[owner[i]], s[i]);
            for (int w = 0; w < words.Count; w++)
                if (!double.IsNegativeInfinity(sums[w])) scores[w] = Math.Clamp(1 + (sums[w] - free) / Scale(language), 0, 1);
        }
        string plain = Words.Normalize(text);
        for (int w = 0; w < words.Count; w++) scores[w] = Math.Max(scores[w], Words.Match(plain, words[w]));
        return (text, scores);
    }

    public void Dispose()
    {
        _encoder.Dispose();
        _decoder.Dispose();
        _joiner.Dispose();
        _run.Dispose();
    }
}

/// <summary>The speech library, ONNX Runtime, writes statistics of its use for Microsoft unless it is told not to.</summary>
static class SpeechLibrary
{
    /// <summary>
    /// The library describes the computer as soon as it starts, before the statistics can be turned off. It leaves that out too
    /// when this variable is set. Only needed for the start, and removed so that programs started by macros do not get it.
    /// </summary>
    static SpeechLibrary()
    {
        const string quiet = "ORT_RUNNING_UNIT_TESTS";
        Environment.SetEnvironmentVariable(quiet, "1");
        try { OrtEnv.Instance(); }
        finally { Environment.SetEnvironmentVariable(quiet, null); }
    }

    /// <summary>Call before each model is opened: Windows can turn the statistics on again when its own tracing changes.</summary>
    public static void NoStatistics() => OrtEnv.Instance().DisableTelemetryEvents();
}

static class Assets
{
    public static Stream Open(string name) => typeof(Assets).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
}

/// <summary>Cuts 16 kHz sound into the parts where someone speaks, with the Silero voice activity model.</summary>
public sealed class SpeechCutter : IDisposable
{
    public const int Block = 512;
    internal const int EndBlocks = 11;
    const int LongestBlocks = 375, FewestVoiced = 5; // 0.35 s of silence, 12 s

    readonly InferenceSession _net;
    readonly RunOptions _run = new();
    float[] _h = new float[128], _c = new float[128];
    List<float[]> _before = [];
    List<float[]>? _speech;
    int _voiced, _quiet;

    public SpeechCutter()
    {
        SpeechLibrary.NoStatistics();
        using var options = new SessionOptions { IntraOpNumThreads = 1 };
        using var file = Assets.Open("silero_vad.onnx");
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        _net = new(bytes, options);
    }

    float IsSpeech(float[] block)
    {
        using OrtValue x = OrtValue.CreateTensorValueFromMemory(block, [1, Block]), h = OrtValue.CreateTensorValueFromMemory(_h, [2, 1, 64]), c = OrtValue.CreateTensorValueFromMemory(_c, [2, 1, 64]);
        using var result = _net.Run(_run, ["x", "h", "c"], [x, h, c], _net.OutputNames);
        (_h, _c) = (result[1].GetTensorDataAsSpan<float>().ToArray(), result[2].GetTensorDataAsSpan<float>().ToArray());
        return result[0].GetTensorDataAsSpan<float>()[0];
    }

    /// <summary>Somebody is in the middle of saying something.</summary>
    public bool Speaking => _speech != null;

    /// <summary>Takes the next 512 samples. Returns what was said once it has ended, or null.</summary>
    public float[]? Push(float[] block)
    {
        float speech = IsSpeech(block);
        if (_speech == null)
        {
            _before.Add(block);
            if (_before.Count > 10) _before.RemoveAt(0);
            if (speech > 0.5f) (_speech, _before, _voiced, _quiet) = (_before, [], 1, 0);
            return null;
        }
        _speech.Add(block);
        if (speech > 0.35f) (_voiced, _quiet) = (_voiced + 1, 0);
        else _quiet++;
        return _quiet < EndBlocks && _speech.Count < LongestBlocks ? null : End();
    }

    /// <summary>Ends what is being said without waiting for a silence. Returns it, or null when nobody was speaking.</summary>
    public float[]? End()
    {
        if (_speech is not { } done) return null;
        (_speech, _before) = (null, done[^Math.Min(4, done.Count)..]);
        return _voiced >= FewestVoiced && done.Max(b => TensorPrimitives.MaxMagnitude(b)) is var loudest && Math.Abs(loudest) > 0.006f ? [.. done.SelectMany(b => b)] : null;
    }

    public void Dispose()
    {
        _net.Dispose();
        _run.Dispose();
    }
}
