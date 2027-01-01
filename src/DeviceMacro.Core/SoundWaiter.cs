namespace DeviceMacro.Core;

/// <summary>Listens until one of some recorded sounds is heard. It compares them in the same way as SoundMacro, and the device is open only meanwhile.</summary>
/// <param name="folder">Where the recordings are.</param>
public sealed class SoundWaiter(IAudioFinder audio, string folder)
{
    const int Rate = SoundFeatures.Rate, Block = Rate / 50;
    /// <summary>The longest recording, in seconds. Only the loudest sound in it is kept.</summary>
    public const int LongestRecording = 30;

    /// <summary>The number of the sound that was heard, or -1 when the time limit of the step ran out first.</summary>
    /// <param name="paused">While it is so, nothing is heard and the time limit stands still.</param>
    public Task<int> Wait(MacroStep s, CancellationToken stop, Func<bool>? paused = null) => Task.Run(() =>
    {
        if (s.Hear is not { Clips.Count: > 0 } wanted) throw new InvalidOperationException("There are no sounds to wait for.");
        var clips = wanted.Clips;
        List<SoundTemplate> templates = [.. clips.Select(Read)];
        int timeout = MacroRunner.Clamp(s.TimeoutMs);
        using var input = audio.Open(wanted.ToSource(), Rate);
        var (matcher, features) = (new SoundMatcher(templates), new SoundFeatures());
        var (block, scores) = (new float[Block], new float[clips.Count]);
        // Counted from the sound itself, like the time of a voice command.
        double left = timeout > 0 ? timeout : double.PositiveInfinity;
        for (bool rested = false; ;)
        {
            input.Read(block, stop);
            if (paused?.Invoke() == true)
            {
                rested = true;
                continue;
            }
            // Half a sound from before the pause must not be joined to what comes after it.
            if (rested) (matcher, features, rested) = (new(templates), new(), false);
            foreach (var frame in features.Push(block))
                if (matcher.Push(frame, i => (clips[i].Threshold, 0), scores) is >= 0 and var heard) return heard;
            left -= 1000.0 * Block / Rate;
            if (left <= 0) return -1;
        }
    }, stop);

    SoundTemplate Read(SoundClip c)
    {
        try { return SoundTemplate.From(Wav.Read(Path.Combine(folder, c.File), Rate), c.MatchSeconds); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { throw new InvalidOperationException($"The sound \"{c.Name}\" is missing. Record or add it again.", e); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { throw new InvalidOperationException($"The sound \"{c.Name}\" can't be used. {e.Message}", e); }
    }

    /// <summary>Records until it is told to finish, or the longest time is full.</summary>
    public Task<float[]> Record(AudioSource source, CancellationToken finish) => Task.Run(() =>
    {
        using var input = audio.Open(source, Rate);
        var all = new List<float>();
        var block = new float[Block];
        try
        {
            while (all.Count < LongestRecording * Rate)
            {
                input.Read(block, finish);
                all.AddRange(block);
            }
        }
        catch (OperationCanceledException) { }
        return all.ToArray();
    });

    /// <summary>Saves the loudest sound of a recording, and returns the name of its file. Refuses a recording that is silent.</summary>
    public string Save(float[] recording) => Save(folder, recording);

    internal static string Save(string folder, float[] recording)
    {
        var x = SoundClips.Trim(recording, SoundClips.LongestSaved);
        SoundTemplate.From(x, 0.5);
        Directory.CreateDirectory(folder);
        string file = $"{Macro.NewId()}.wav";
        Wav.Write(Path.Combine(folder, file), x, Rate);
        return file;
    }
}
