using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DeviceMacro.Core;

/// <summary>How one track is heard with the others.</summary>
/// <param name="Decibels">Louder or quieter than the track itself is.</param>
/// <param name="Quieter">It gets quieter by itself while the other tracks are heard, as music does under speech.</param>
public sealed record TrackMix(string Name = "Track 1", double Decibels = 0, bool Muted = false, bool Quieter = false)
{
    public const int Least = -40, Most = 12;
}

public sealed record SoundTrack(TrackMix Mix, SoundData Sound, IReadOnlyList<SoundLabel> Labels);

/// <summary>Joins tracks of the same rate into one sound. All of them start at the same time.</summary>
public static class TrackMixer
{
    /// <summary>How much quieter the music is under speech, in decibels, until the person changes it.</summary>
    public const double UsualDuck = 12, MostDuck = 40;
    /// <summary>It goes down in this time before the speech starts, waits this long after it, and comes back in this time.</summary>
    const double Down = 0.25, Wait = 0.5, Back = 0.7;
    const int FramesInSecond = 100;

    public static int Length(IReadOnlyList<SoundTrack> tracks) => tracks.Max(t => t.Sound.Length);

    /// <param name="to">Null is the end of the longest track.</param>
    public static SoundData Mix(IReadOnlyList<SoundTrack> tracks, double duck, int from = 0, int? to = null)
    {
        int end = to ?? Length(tracks), n = end - from, rate = tracks[0].Sound.Rate;
        var heard = tracks.Where(t => !t.Mix.Muted).ToList();
        var mix = Enumerable.Range(0, tracks.Max(t => t.Sound.Channels.Length)).Select(_ => new float[n]).ToArray();
        var quiet = heard.Any(t => t.Mix.Quieter) ? Duck([.. heard.Where(t => !t.Mix.Quieter)], duck, Length(tracks), rate) : null;
        int frame = rate / FramesInSecond;
        foreach (var t in heard)
        {
            float gain = (float)Math.Pow(10, t.Mix.Decibels / 20);
            for (int c = 0; c < mix.Length; c++)
            {
                float[] x = t.Sound.Channels[c % t.Sound.Channels.Length], y = mix[c];
                int last = Math.Min(end, x.Length);
                if (!t.Mix.Quieter || quiet == null)
                    for (int i = from; i < last; i++) y[i - from] += x[i] * gain;
                else
                    for (int i = from; i < last; i++)
                    {
                        int k = i / frame;
                        float a = quiet[k], b = quiet[Math.Min(k + 1, quiet.Length - 1)];
                        y[i - from] += x[i] * gain * (a + (b - a) * (i % frame) / frame);
                    }
            }
        }
        var made = new SoundData(mix, rate);
        // Together they can be too loud. Those moments are held back.
        return n > 0 && SoundEdit.Peak(made, 0, n) > 1 ? SoundEdit.Boost(made, 0, n, 0) : made;
    }

    /// <summary>How many times quieter the music is at each hundredth of a second.</summary>
    static float[]? Duck(IReadOnlyList<SoundTrack> speech, double decibels, int length, int rate)
    {
        if (speech.Count == 0) return null;
        int frame = rate / FramesInSecond, count = length / frame + 2;
        var loud = new double[count];
        foreach (var t in speech)
        {
            double gain = Math.Pow(10, t.Mix.Decibels / 10);
            foreach (var x in t.Sound.Channels)
                for (int k = 0; k * frame < x.Length; k++)
                {
                    double sum = 0;
                    foreach (float v in x.AsSpan(k * frame, Math.Min(frame, x.Length - k * frame))) sum += v * v;
                    loud[k] += sum * gain / frame / t.Sound.Channels.Length;
                }
        }
        // The speech itself tells what is loud in it, so that the noise of the room does not count.
        double[] sorted = [.. loud.Where(l => l > 1e-7).Order()];
        if (sorted.Length == 0) return null;
        double least = Math.Max(1e-6, sorted[(int)(sorted.Length * 0.9)] * Math.Pow(10, -2.2));
        var quiet = new float[count];
        int before = (int)(Down * FramesInSecond), after = (int)(Wait * FramesInSecond), next = -1, last = -count;
        double now = 0;
        for (int k = 0; k < count; k++)
        {
            if (loud[k] > least) last = k;
            if (next < k)
                for (next = k; next < count && loud[next] <= least;) next++;
            bool speaks = next < count && next - k <= before || k - last <= after;
            now = speaks ? Math.Max(-decibels, now - decibels / before) : Math.Min(0, now + decibels / (Back * FramesInSecond));
            quiet[k] = (float)Math.Pow(10, now / 20);
        }
        return quiet;
    }
}

/// <summary>A file of ClipMacro that keeps the tracks apart, and every sample as it is.</summary>
public sealed record ClipProject(IReadOnlyList<SoundTrack> Tracks, int Active, double Duck, SoundTags Tags)
{
    public const string Ending = ".clipmacro";
    public static bool Is(string? file) => file?.EndsWith(Ending, StringComparison.OrdinalIgnoreCase) == true;

    /// <param name="small">Packs the samples, which takes longer.</param>
    public void Save(string file, bool small = true)
    {
        file = Path.GetFullPath(file);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        // First beside it, so that the old file is not lost if something goes wrong.
        string half = $"{file}.{Guid.NewGuid():N}.part";
        try
        {
            using (var to = new FileStream(half, FileMode.CreateNew))
            {
                using (var zip = new ZipArchive(to, ZipArchiveMode.Create, true)) Write(zip, small ? CompressionLevel.Fastest : CompressionLevel.NoCompression);
                to.Flush(true);
            }
            File.Move(half, file, true);
        }
        finally { File.Delete(half); }
    }

    void Write(ZipArchive zip, CompressionLevel level)
    {
        var tracks = new JsonArray();
        foreach (var (i, t) in Tracks.Index())
        {
            tracks.Add((JsonNode)new JsonObject
            {
                ["name"] = t.Mix.Name, ["decibels"] = t.Mix.Decibels, ["muted"] = t.Mix.Muted, ["quieter"] = t.Mix.Quieter, ["channels"] = t.Sound.Channels.Length, ["length"] = t.Sound.Length,
                ["labels"] = new JsonArray([.. t.Labels.Select(l => (JsonNode)new JsonObject { ["from"] = l.From, ["to"] = l.To, ["text"] = l.Text })])
            });
            foreach (var (c, x) in t.Sound.Channels.Index())
            {
                using var s = zip.CreateEntry($"{i}-{c}.f32", level).Open();
                for (int at = 0; at < x.Length; at += 1 << 20) s.Write(MemoryMarshal.AsBytes(x.AsSpan(at, Math.Min(1 << 20, x.Length - at))));
            }
        }
        var tags = new JsonObject { ["title"] = Tags.Title, ["artist"] = Tags.Artist, ["album"] = Tags.Album, ["track"] = Tags.Track, ["year"] = Tags.Year, ["genre"] = Tags.Genre, ["comment"] = Tags.Comment };
        if (Tags.Cover is { } cover) (tags["coverKind"], tags["cover"]) = (cover.Kind, Convert.ToBase64String(cover.Data));
        using var about = zip.CreateEntry("sound.json", CompressionLevel.Fastest).Open();
        about.Write(System.Text.Encoding.UTF8.GetBytes(new JsonObject { ["version"] = 1, ["rate"] = Tracks[0].Sound.Rate, ["active"] = Active, ["duck"] = Duck, ["tracks"] = tracks, ["tags"] = tags }.ToJsonString()));
    }

    public static ClipProject Load(string file)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            JsonNode all;
            using (var s = Entry("sound.json").Open()) all = JsonNode.Parse(s)!;
            int rate = (int)all["rate"]!;
            if (rate is < 1000 or > 384000) throw new InvalidDataException();
            var tracks = new List<SoundTrack>();
            foreach (var t in all["tracks"]!.AsArray())
            {
                int length = (int)t!["length"]!, channels = (int)t["channels"]!;
                if (channels is not (1 or 2) || length < 0 || SoundData.TooLong(length, channels, rate)) throw new InvalidDataException();
                var x = new float[channels][];
                for (int c = 0; c < channels; c++)
                {
                    var entry = Entry($"{tracks.Count}-{c}.f32");
                    // Checked before the memory is taken.
                    if (entry.Length != (long)length * sizeof(float)) throw new InvalidDataException();
                    x[c] = new float[length];
                    using var s = entry.Open();
                    for (int at = 0; at < length; at += 1 << 20) s.ReadExactly(MemoryMarshal.AsBytes(x[c].AsSpan(at, Math.Min(1 << 20, length - at))));
                }
                int Place(JsonNode? at) => Math.Clamp((int)at!, 0, length);
                tracks.Add(new(new((string?)t["name"] ?? "", Math.Clamp((double)t["decibels"]!, TrackMix.Least, TrackMix.Most), (bool)t["muted"]!, (bool)t["quieter"]!), new(x, rate),
                    [.. t["labels"]!.AsArray().Select(l => new SoundLabel(Place(l!["from"]), Math.Max(Place(l["from"]), Place(l["to"])), (string?)l["text"] ?? "")).OrderBy(l => l.From)]));
            }
            if (tracks.Count == 0) throw new InvalidDataException();
            string Tag(string name) => (string?)all["tags"]?[name] ?? "";
            var tags = new SoundTags(Tag("title"), Tag("artist"), Tag("album"), Tag("track"), Tag("year"), Tag("genre"), Tag("comment")) { Cover = Tag("cover") is { Length: > 0 } data ? new(Tag("coverKind"), Convert.FromBase64String(data)) : null };
            return new(tracks, Math.Clamp((int)all["active"]!, 0, tracks.Count - 1), Math.Clamp((double)all["duck"]!, 0, TrackMixer.MostDuck), tags);

            ZipArchiveEntry Entry(string name) => zip.GetEntry(name) ?? throw new InvalidDataException();
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or InvalidOperationException or FormatException or NullReferenceException or EndOfStreamException or OverflowException)
        {
            throw new InvalidDataException($"{Path.GetFileName(file)} is not a whole ClipMacro file.", e);
        }
    }
}
