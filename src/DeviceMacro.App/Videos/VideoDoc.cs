using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeviceMacro.App.Videos;

public enum ClipKind { Video, Image, Color, Text, Sound }
/// <summary>How a part of the main row comes after the one before it.</summary>
public enum Passage { None, Fade, Black, White, Slide, Wipe, Zoom }
public enum ColorLook { None, BlackWhite, Sepia, Warm, Cool, Vivid, Faded }
public enum TextSide { Left, Middle, Right }

/// <summary>One piece on the timeline. All times are in units of 100 ns, as in the video functions of Windows.</summary>
public sealed record TimeClip
{
    public string Id { get; set; } = NewId();
    public ClipKind Kind { get; set; }
    public string Name { get; set; } = "";
    public string File { get; set; } = "";
    /// <summary>How long the file is. Zero for images, colors and texts, which have no end of their own.</summary>
    public long FileLength { get; set; }
    /// <summary>The size of the picture in the file.</summary>
    public int FileWidth { get; set; }
    public int FileHeight { get; set; }
    public double FileFps { get; set; }
    public bool HasSound { get; set; }
    /// <summary>One picture of a video, which stays as long as wanted and has no sound.</summary>
    public bool Still { get; set; }

    /// <summary>Where the piece begins in the file, and how much of the file it takes.</summary>
    public long From { get; set; }
    public long Length { get; set; }
    /// <summary>2 is twice as fast.</summary>
    public double Speed { get; set; } = 1;
    /// <summary>The place on the timeline. Those of the main row come one after another, so theirs is not used.</summary>
    public long Start { get; set; }
    public int Row { get; set; }
    public Passage Passage { get; set; }
    public long PassageLength { get; set; }

    /// <summary>The middle of the picture, as a part of the width and height of the video.</summary>
    public double X { get; set; } = 0.5;
    public double Y { get; set; } = 0.5;
    /// <summary>1 is as big as fits in the video.</summary>
    public double Size { get; set; } = 1;
    public double Turn { get; set; }
    /// <summary>Covers the whole video, and what does not fit is left out.</summary>
    public bool Fill { get; set; }
    public bool MirrorX { get; set; }
    public bool MirrorY { get; set; }
    /// <summary>How much of each side is cut away, as a part of the picture.</summary>
    public double CutLeft { get; set; }
    public double CutTop { get; set; }
    public double CutRight { get; set; }
    public double CutBottom { get; set; }
    public int Opacity { get; set; } = 100;
    /// <summary>Where the picture is at the end of the piece. It moves there from its own place. Null stays still.</summary>
    public Pose? To { get; set; }
    /// <summary>The part of the whole movement that this piece has, when the piece has been cut in two.</summary>
    public double PathFrom { get; set; }
    public double PathTo { get; set; } = 1;
    /// <summary>The movement goes at the same speed all the time. Otherwise it starts and ends gently.</summary>
    public bool Even { get; set; }
    /// <summary>What is of this color does not show, such as a green background. Empty is none.</summary>
    public string Key { get; set; } = "";
    /// <summary>How far from the color still goes away, and how soft the edge is, 0 to 100.</summary>
    public int KeyRange { get; set; } = 40;
    public int KeySoft { get; set; } = 20;

    /// <summary>-100 to 100, and 0 is as it was.</summary>
    public int Light { get; set; }
    public int Contrast { get; set; }
    public int Colors { get; set; }
    public int Warmth { get; set; }
    public ColorLook Look { get; set; }

    public int Volume { get; set; } = 100;
    public bool Muted { get; set; }
    /// <summary>The picture and the sound come up and go away during these.</summary>
    public long FadeIn { get; set; }
    public long FadeOut { get; set; }

    public string Text { get; set; } = "";
    /// <summary>Empty is Inter.</summary>
    public string Font { get; set; } = "";
    /// <summary>In pixels of a video that is 1080 high.</summary>
    public int FontSize { get; set; } = 80;
    /// <summary>The color of the letters, or of a color piece.</summary>
    public string Color { get; set; } = "#FFFFFF";
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public TextSide Side { get; set; } = TextSide.Middle;
    /// <summary>The color around the letters and behind them. Empty is none.</summary>
    public string Edge { get; set; } = "";
    public string Box { get; set; } = "";
    public bool Shadow { get; set; }
    /// <summary>One of the captions, which are made and changed together.</summary>
    public bool Caption { get; set; }

    /// <summary>How long it takes on the timeline.</summary>
    [JsonIgnore] public long Duration => Speed == 1 ? Length : (long)Math.Round(Length / Speed);
    [JsonIgnore] public long End => Start + Duration;
    [JsonIgnore] public bool HasPicture => Kind != ClipKind.Sound;
    [JsonIgnore] public bool IsHeard => (Kind == ClipKind.Sound || Kind == ClipKind.Video && HasSound && !Still) && !Muted && Volume > 0;
    /// <summary>It can't be longer than its file.</summary>
    [JsonIgnore] public bool HasEnd => !Still && Kind is ClipKind.Video or ClipKind.Sound;
    /// <summary>The place in the file at a time of the timeline.</summary>
    public long InFile(long start, long time) => Still ? From : From + (long)Math.Round((time - start) * Speed);

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];
}

/// <summary>The place, size and angle of a picture.</summary>
public sealed record Pose(double X, double Y, double Size, double Turn);

/// <summary>A piece with its place on the timeline.</summary>
public readonly record struct Placed(TimeClip Clip, long Start, long End, long Passage)
{
    public bool Has(long time) => time >= Start && time < End;
}

/// <summary>A whole video project. It is never changed: every edit makes a new one, which is how Undo works.</summary>
public sealed record VideoDoc
{
    /// <summary>One second, and the shortest piece.</summary>
    public const long Second = 10_000_000, Shortest = Second / 20;
    public const int MostRows = 12;

    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
    public int Fps { get; set; } = 30;
    public string Back { get; set; } = "#000000";
    /// <summary>The main row: these come one after another without gaps.</summary>
    public ImmutableList<TimeClip> Main { get; set; } = [];
    /// <summary>Videos, images and texts on top of the main row. A higher row is in front.</summary>
    public ImmutableList<TimeClip> Layers { get; set; } = [];
    public ImmutableList<TimeClip> Sounds { get; set; } = [];

    [JsonIgnore] public bool IsEmpty => Main.Count + Layers.Count + Sounds.Count == 0;
    [JsonIgnore] public long Frame => Second / Fps;
    [JsonIgnore] public IEnumerable<TimeClip> All => Main.Concat(Layers).Concat(Sounds);
    [JsonIgnore] public long Length => Math.Max(Layers.Concat(Sounds).Select(c => c.End).DefaultIfEmpty().Max(), Places() is [.., var last] ? last.End : 0);

    public long FrameAt(long time) => (long)Math.Floor((double)time * Fps / Second + 1e-6);
    public long TimeOf(long frame) => (long)Math.Ceiling((double)frame * Second / Fps);
    public long Snap(long time) => TimeOf((long)Math.Round((double)time * Fps / Second));

    /// <summary>The pieces of the main row with their times. Two that change into each other are on top of each other for a while.</summary>
    public List<Placed> Places()
    {
        var all = new List<Placed>(Main.Count);
        long at = 0;
        foreach (var (i, c) in Main.Index())
        {
            long over = i == 0 || c.Passage == Passage.None ? 0 : Math.Min(c.PassageLength, Math.Min(Main[i - 1].Duration, c.Duration) / 2);
            at -= over;
            all.Add(new(c, at, at + c.Duration, over));
            at += c.Duration;
        }
        return all;
    }

    public TimeClip? Find(string? id) => id == null ? null : All.FirstOrDefault(c => c.Id == id);
    public Placed? PlaceOf(string id)
    {
        foreach (var p in Places()) if (p.Clip.Id == id) return p;
        return Layers.Concat(Sounds).FirstOrDefault(c => c.Id == id) is { } own ? new(own, own.Start, own.End, 0) : null;
    }

    public bool InMain(string id) => Main.Any(c => c.Id == id);
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(VideoFile))]
internal partial class VideoJson : JsonSerializerContext;

/// <summary>What is in a file of a project. The videos themselves are not in it, only where they are.</summary>
public sealed record VideoFile
{
    public int Version { get; set; } = 1;
    /// <summary>The folder where the project was saved, so that videos beside it are found also when both have been moved.</summary>
    public string Folder { get; set; } = "";
    public VideoDoc Doc { get; set; } = new();
}

/// <summary>Opens and saves projects. The messages of the exceptions are for the person.</summary>
public static class VideoProjects
{
    public const string Own = ".videomacro";
    public static readonly string[] Images = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.gif"];
    /// <summary>Everything that can be put on the timeline.</summary>
    public static readonly string[] Media = [.. SoundFiles.VideoPatterns, .. SoundFiles.Patterns, .. Images];
    public static bool IsProject(string file) => Path.GetExtension(file).Equals(Own, StringComparison.OrdinalIgnoreCase);
    public static bool IsImage(string file) => Images.Contains("*" + Path.GetExtension(file).ToLowerInvariant());
    public static bool IsMedia(string file) => IsImage(file) || SoundFiles.IsVideo(file) || SoundFiles.Patterns.Contains("*" + Path.GetExtension(file).ToLowerInvariant());

    public static string ToText(VideoDoc doc, string file) => JsonSerializer.Serialize(new VideoFile { Folder = Path.GetDirectoryName(Path.GetFullPath(file)) ?? "", Doc = doc }, VideoJson.Default.VideoFile);

    /// <summary>First beside it, so that the old file is not lost if something goes wrong.</summary>
    public static void Save(VideoDoc doc, string file)
    {
        string half = file + ".part";
        try
        {
            using (var to = File.Create(half))
            {
                to.Write(System.Text.Encoding.UTF8.GetBytes(ToText(doc, file)));
                to.Flush(true);
            }
            File.Move(half, file, true);
        }
        finally { File.Delete(half); }
    }

    public static VideoDoc Open(string file)
    {
        VideoFile? read;
        try { read = JsonSerializer.Deserialize(File.ReadAllText(file), VideoJson.Default.VideoFile); }
        catch (JsonException e) { throw new InvalidOperationException($"{Path.GetFileName(file)} is damaged, or it is from a newer version.", e); }
        if (read is not { Version: 1, Doc: { } doc }) throw new InvalidOperationException($"{Path.GetFileName(file)} is from a newer version of DeviceMacro.");
        string now = Path.GetDirectoryName(Path.GetFullPath(file)) ?? "";
        return Repair(doc) is var good ? good with { Main = Near(good.Main), Layers = Near(good.Layers), Sounds = Near(good.Sounds) } : doc;

        ImmutableList<TimeClip> Near(ImmutableList<TimeClip> clips) => [.. clips.Select(c =>
        {
            if (c.File.Length == 0 || File.Exists(c.File)) return c;
            string[] tries = [read.Folder.Length > 0 ? Path.Combine(now, Path.GetRelativePath(read.Folder, c.File)) : c.File, Path.Combine(now, c.File[(c.File.LastIndexOfAny(['/', '\\']) + 1)..])];
            return tries.FirstOrDefault(File.Exists) is { } found ? c with { File = Path.GetFullPath(found) } : c;
        })];
    }

    /// <summary>Brings what someone may have written by hand back to what can be played.</summary>
    static VideoDoc Repair(VideoDoc d)
    {
        static ImmutableList<TimeClip> Good(ImmutableList<TimeClip>? clips, Func<ClipKind, bool> may) => [.. (clips ?? []).Where(c => c != null && may(c.Kind) && c.Length > 0).Select(c => c with
        {
            Id = string.IsNullOrEmpty(c.Id) ? TimeClip.NewId() : c.Id, File = c.File ?? "", Name = c.Name ?? "", Text = c.Text ?? "", Font = c.Font ?? "", Color = c.Color ?? "#FFFFFF", Edge = c.Edge ?? "", Box = c.Box ?? "", Key = c.Key ?? "", KeyRange = Math.Clamp(c.KeyRange, 0, 100), KeySoft = Math.Clamp(c.KeySoft, 0, 100),
            To = c.To is { } to && double.IsFinite(to.X + to.Y + to.Size + to.Turn) ? to with { Size = Math.Clamp(to.Size, VideoEdit.Smallest, VideoEdit.Biggest) } : null, PathFrom = double.IsFinite(c.PathFrom) ? Math.Clamp(c.PathFrom, 0, 1) : 0, PathTo = double.IsFinite(c.PathTo) ? Math.Clamp(c.PathTo, 0, 1) : 1,
            Speed = double.IsFinite(c.Speed) ? Math.Clamp(c.Speed, VideoEdit.Slowest, VideoEdit.Fastest) : 1, From = Math.Max(0, c.From), Start = Math.Max(0, c.Start), Row = Math.Clamp(c.Row, 0, VideoDoc.MostRows - 1),
            Size = double.IsFinite(c.Size) ? Math.Clamp(c.Size, VideoEdit.Smallest, VideoEdit.Biggest) : 1, Volume = Math.Clamp(c.Volume, 0, VideoEdit.Loudest), FontSize = Math.Clamp(c.FontSize, 8, 600)
        })];
        return d with
        {
            Width = Even(d.Width), Height = Even(d.Height), Fps = Math.Clamp(d.Fps, 1, 120), Back = d.Back ?? "#000000",
            Main = Good(d.Main, k => k is ClipKind.Video or ClipKind.Image or ClipKind.Color), Layers = Good(d.Layers, k => k != ClipKind.Sound), Sounds = Good(d.Sounds, k => k is ClipKind.Sound)
        };
    }

    /// <summary>The video formats need even sizes.</summary>
    public static int Even(int size) => Math.Clamp(size, 16, 4096) / 2 * 2;
}
