using System.Globalization;

namespace DeviceMacro.Core;

/// <summary>What was said, and when, in seconds.</summary>
public sealed record SpokenPart(double From, double To, string Text);

/// <summary>Writes down the speech of a recording with the speech model that VoiceMacro uses. Nothing leaves the computer.</summary>
public static class Transcript
{
    public const string Writing = "Writing the text";

    /// <param name="audio">One channel at <see cref="ParakeetEngine.Rate"/>.</param>
    /// <param name="progress">A text and a part from 0 to 1. The first time the model is downloaded.</param>
    public static IReadOnlyList<SpokenPart> Make(float[] audio, ISpeechLoader loader, VoiceLanguage language, Action<string, double> progress, CancellationToken stop)
    {
        using var engine = loader.Load(progress, stop);
        using var cutter = new SpeechCutter();
        var parts = new List<SpokenPart>();
        // A little silence after the end, so that the last words end too.
        int blocks = audio.Length / SpeechCutter.Block + 1 + SpeechCutter.EndBlocks + 1;
        for (int i = 0; i < blocks; i++)
        {
            stop.ThrowIfCancellationRequested();
            progress(Writing, (double)i / blocks);
            var block = new float[SpeechCutter.Block];
            int from = i * SpeechCutter.Block;
            if (from < audio.Length) audio.AsSpan(from, Math.Min(block.Length, audio.Length - from)).CopyTo(block);
            if (cutter.Push(block) is not { } said) continue;
            string text = engine.Recognize(said, [], language).Text.Trim();
            // A cough has no words in it.
            if (Words.Normalize(text).Length == 0) continue;
            var (start, end) = Loud(said);
            int first = from + SpeechCutter.Block - said.Length;
            parts.Add(new(Math.Max(0, first + start) / (double)ParakeetEngine.Rate, Math.Min(audio.Length, first + end) / (double)ParakeetEngine.Rate, text));
        }
        return parts;
    }

    /// <summary>The part begins a moment before the speech and ends after it. This finds the speech itself.</summary>
    static (int, int) Loud(float[] said)
    {
        const int step = 160;
        var tops = said.Chunk(step).Select(c => c.Max(Math.Abs)).ToList();
        float least = tops.Max() * 0.08f;
        int first = tops.FindIndex(t => t >= least), last = tops.FindLastIndex(t => t >= least);
        return (Math.Max(0, first - 5) * step, Math.Min(said.Length, (last + 6) * step));
    }

    public static string Time(double seconds) => TimeSpan.FromSeconds(Math.Floor(seconds)) is var t && t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);

    /// <summary>One line for each part, with its time in front.</summary>
    public static string Lines(IEnumerable<SpokenPart> parts, bool times = true) => string.Join(Environment.NewLine, parts.Select(p => times ? $"{Time(p.From)}  {p.Text}" : p.Text));

    /// <summary>Subtitles, which video players and editors can open.</summary>
    public static string Subtitles(IEnumerable<SpokenPart> parts)
    {
        static string At(double seconds) => TimeSpan.FromMilliseconds(Math.Round(seconds * 1000)).ToString(@"hh\:mm\:ss\,fff", CultureInfo.InvariantCulture);
        return string.Concat(parts.Select((p, i) => $"{i + 1}\n{At(p.From)} --> {At(p.To)}\n{p.Text}\n\n"));
    }
}
