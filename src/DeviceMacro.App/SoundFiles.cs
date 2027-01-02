using DeviceMacro.Core;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

// Everything here returns before it reaches Windows functions on other systems, where only the tests run.
#pragma warning disable CA1416

namespace DeviceMacro.App;

/// <summary>Opens and saves whole sounds for ClipMacro, also the sound of videos. Windows itself does the formats other than WAV.</summary>
public static class SoundFiles
{
    /// <summary>What can be saved, by the ending of the file.</summary>
    public static readonly string[] Formats = ["wav", "mp3", "m4a", "flac"];
    public static readonly string[] Patterns = ["*.wav", "*.mp3", "*.flac", "*.ogg", "*.m4a", "*.aac", "*.wma"];
    public static readonly string[] VideoPatterns = ["*.mp4", "*.m4v", "*.mov", "*.mkv", "*.webm", "*.avi", "*.wmv"];
    public static bool IsVideo(string file) => VideoPatterns.Contains("*" + Path.GetExtension(file).ToLowerInvariant());
    const int BitRate = 192_000;

    /// <param name="limit">A file can't have more than the top. Between two edits what goes over it is kept, so that Normalize can still bring it back.</param>
    sealed class Source(SoundData sound, bool limit) : ISampleProvider
    {
        int _at;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(sound.Rate, sound.Channels.Length);
        public int Read(Span<float> buffer)
        {
            int channels = sound.Channels.Length, n = Math.Min(buffer.Length / channels, sound.Length - _at);
            for (int c = 0; c < channels; c++)
                for (int i = 0; i < n; i++) buffer[i * channels + c] = limit ? Math.Clamp(sound.Channels[c][_at + i], -1, 1) : sound.Channels[c][_at + i];
            _at += n;
            return n * channels;
        }
    }

    /// <summary>The front left and right of surround sound.</summary>
    sealed class FrontTwo(ISampleProvider from) : ISampleProvider
    {
        float[] _all = [];
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(from.WaveFormat.SampleRate, 2);
        public int Read(Span<float> buffer)
        {
            int channels = from.WaveFormat.Channels, wanted = buffer.Length / 2 * channels;
            if (_all.Length < wanted) _all = new float[wanted];
            int n = from.Read(_all.AsSpan(0, wanted)) / channels;
            for (int i = 0; i < n; i++) (buffer[2 * i], buffer[2 * i + 1]) = (_all[i * channels], _all[i * channels + 1]);
            return 2 * n;
        }
    }

    /// <summary>Takes the place of Windows on other systems, where only the tests run.</summary>
    internal static Func<string, WaveStream?>? OtherReader { get; set; }

    static WaveStream Read(string file)
    {
        // The reader for the others is a part of Windows.
        if (!OperatingSystem.IsWindows()) return OtherReader?.Invoke(file) ?? new WaveFileReader(file);
        try { return Sounds.Read(file); }
        catch (Exception e) when (IsVideo(file) && e is not IOException) { throw new InvalidDataException($"No sound was found in the video, or Windows can't read this kind of video. ({e.Message})", e); }
    }

    static ISampleProvider Samples(WaveStream file) => file.ToSampleProvider() is var s && s.WaveFormat.Channels > 2 ? new FrontTwo(s) : s;

    /// <summary>The sound of any file or video as it goes, in two channels at the wanted rate.</summary>
    internal static (WaveStream File, ISampleProvider Samples) Stream(string file, int rate)
    {
        var sound = Read(file);
        try
        {
            var s = Samples(sound);
            if (s.WaveFormat.Channels == 1) s = new MonoToStereoSampleProvider(s);
            return (sound, s.WaveFormat.SampleRate == rate ? s : new WdlResamplingSampleProvider(s, rate));
        }
        catch
        {
            sound.Dispose();
            throw;
        }
    }

    public static SoundData Load(string file)
    {
        using var sound = Read(file);
        return Collect(Samples(sound));
    }

    static SoundData Collect(ISampleProvider from, bool limit = true)
    {
        int channels = from.WaveFormat.Channels, rate = from.WaveFormat.SampleRate;
        var x = Enumerable.Range(0, channels).Select(_ => new List<float>()).ToArray();
        var part = new float[4800 * channels];
        for (int n; (n = from.Read(part)) > 0;)
        {
            for (int c = 0; c < channels; c++)
                for (int i = c; i < n; i += channels) x[c].Add(part[i]);
            if (limit && SoundData.TooLong(x[0].Count, channels, rate)) throw new InvalidDataException($"It is longer than {SoundData.LongestMinutes(channels)} minutes, which is the most that can be edited. Convert files works with longer ones too.");
        }
        int length = x.Min(l => l.Count);
        if (length == 0) throw new InvalidDataException("There is no sound in the file.");
        return new([.. x.Select(l => l.GetRange(0, length).ToArray())], rate);
    }

    public static SoundData ToRate(SoundData sound, int rate) => sound.Rate == rate ? sound : Collect(new WdlResamplingSampleProvider(new Source(sound, false), rate), false);

    /// <summary>Like a tape that runs slower: the sound gets longer and lower, or shorter and higher.</summary>
    public static SoundData Slower(SoundData sound, double times) => ToRate(sound, Math.Max(1, (int)Math.Round(sound.Rate * times))) with { Rate = sound.Rate };

    public static float[] ToOneChannel(SoundData sound, int rate)
    {
        var x = ToRate(sound, rate).Channels;
        return x.Length == 1 ? x[0] : [.. x[0].Zip(x[1], (a, b) => (a + b) / 2)];
    }

    /// <summary>One channel for the speech model, read piece by piece, so that a long meeting fits in the memory too.</summary>
    public static float[] ForSpeech(string file)
    {
        const int rate = ParakeetEngine.Rate, hours = 6;
        var (sound, samples) = Stream(file, rate);
        using (sound)
        {
            var x = new List<float>();
            var part = new float[2 * 4800];
            for (int n; (n = samples.Read(part)) > 0;)
            {
                for (int i = 0; i + 1 < n; i += 2) x.Add((part[i] + part[i + 1]) / 2);
                if (x.Count > hours * 3600L * rate) throw new InvalidDataException($"It is longer than {hours} hours, which is the most that can be written at once.");
            }
            return [.. x];
        }
    }

    /// <summary>Saves in the format of the file's ending. A file that is already there is replaced only when the new one is ready.</summary>
    public static void Save(SoundData sound, string file, SoundTags? tags = null) => Save(new Source(sound, true), file, true, tags);

    /// <summary>Changes only the metadata, so the sound is not packed again and loses nothing.</summary>
    public static void SaveTags(string file, SoundTags tags) => Make(file, true, half =>
    {
        File.Copy(file, half);
        tags.Write(half);
    });

    /// <summary>The metadata of a file. A sound can be used even when its metadata is damaged.</summary>
    public static SoundTags Tags(string file)
    {
        try { return SoundTags.Read(file); }
        catch (Exception e)
        {
            Log.Write($"The metadata of {file} was not read: {e.Message}");
            return SoundTags.None;
        }
    }

    static void Save(ISampleProvider sound, string file, bool replace, SoundTags? tags) => Make(file, replace, half =>
    {
        if (half.EndsWith(".wav")) WaveFileWriter.CreateWaveFile16(half, sound);
        else Encode(sound, half, Path.GetExtension(half)[1..]);
        if (tags is { IsEmpty: false }) tags.Write(half);
    });

    static void Make(string file, bool replace, Action<string> write)
    {
        string kind = Path.GetExtension(file).TrimStart('.').ToLowerInvariant();
        if (!Formats.Contains(kind)) throw new NotSupportedException($"Files ending in .{kind} can't be made. Use {string.Join(", ", Formats)}.");
        // Windows picks the kind of the file by its ending.
        string half = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, $"{Path.GetFileNameWithoutExtension(file)}.{Guid.NewGuid():N}.part.{kind}");
        try
        {
            write(half);
            File.Move(half, file, replace);
        }
        finally { File.Delete(half); }
    }

    static void Encode(ISampleProvider sound, string file, string kind)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException($"{kind.ToUpperInvariant()} files can be made only on Windows.");
        // The encoders of Windows take only the common rates.
        if (sound.WaveFormat.SampleRate is not (44100 or 48000)) sound = new WdlResamplingSampleProvider(sound, 48000);
        NAudio.MediaFoundation.MediaFoundationApi.Startup();
        var from = new SampleToWaveProvider16(sound);
        switch (kind)
        {
            case "mp3": MediaFoundationEncoder.EncodeToMp3(from, file, BitRate); break;
            case "m4a": MediaFoundationEncoder.EncodeToAac(from, file, BitRate); break;
            default: MediaFoundationEncoder.EncodeToFlac(from, file); break;
        }
    }

    /// <summary>Makes an MP3 file of a recording with the encoder of Windows.</summary>
    public static void ToMp3(string wav, string mp3)
    {
        using var sound = Read(wav);
        Encode(Samples(sound), mp3, "mp3");
    }

    /// <summary>Saves a recording ready: cleaned, in the wanted format and folder. The WAV file goes when the new one is there.</summary>
    public static string Finish(string wav, ClipEnd how)
    {
        string folder = how.Folder ?? Path.GetDirectoryName(wav)!, ending = $".{how.Format.ToString().ToLowerInvariant()}";
        Directory.CreateDirectory(folder);
        string made = ClipRecorder.FreeName(folder, Path.GetFileNameWithoutExtension(wav), ending, wav);
        if (how.Fixes is { Count: > 0 } fixes) Save(SoundFixes.Apply(Load(wav), fixes), made);
        else if (how.Format == SoundFormat.Wav)
        {
            if (made != wav) File.Move(wav, made);
            return made;
        }
        else
            // Piece by piece, so the length does not matter.
            using (var sound = Read(wav)) Save(Samples(sound), made, false, null);
        if (made != wav) File.Delete(wav);
        return made;
    }

    /// <summary>Makes a copy in another format beside the file, piece by piece, so the length does not matter. Nothing that is there is replaced.</summary>
    public static string Convert(string file, string kind)
    {
        string start = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, Path.GetFileNameWithoutExtension(file)), made = $"{start}.{kind}";
        for (int i = 2; File.Exists(made); i++) made = $"{start} ({i}).{kind}";
        using var sound = Read(file);
        Save(Samples(sound), made, false, Tags(file));
        return made;
    }
}
