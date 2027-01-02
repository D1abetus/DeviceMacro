namespace DeviceMacro.Core;

/// <summary>A light animation that is drawn on the pads image by image.</summary>
public sealed class PadShow
{
    public const int MostFrames = 200, LeastMs = 50, MostMs = 5000;
    /// <summary>Steps point to it by this, so it can be renamed.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>How long each image is shown.</summary>
    public int FrameMs { get; set; } = 150;
    /// <summary>The colors by place, such as "3,1". A pad that is missing is dark.</summary>
    public List<Dictionary<string, string>> Frames { get; set; } = [[]];
    /// <summary>Pads without a color in an image keep their own light.</summary>
    public bool Over { get; set; }

    public PadShow Copy() => new() { Id = Id, Name = Name, FrameMs = FrameMs, Over = Over, Frames = [.. Frames.Select(f => new Dictionary<string, string>(f))] };

    internal void Repair()
    {
        Id ??= "";
        Name ??= "";
        FrameMs = Math.Clamp(FrameMs, LeastMs, MostMs);
        Frames = [.. (Frames ?? []).Where(f => f != null).Take(MostFrames).Select(f => f.Where(p => PadPlace.ParseKey(p.Key) != null && Rgb.TryParse(p.Value, out _)).ToDictionary())];
        if (Frames.Count == 0) Frames.Add([]);
    }

    /// <summary>The image to show after this time, or null when it has been played so many rounds. 0 rounds go on until stopped.</summary>
    public int? FrameAt(long ms, int rounds)
    {
        long image = ms / Math.Max(1, FrameMs);
        return rounds > 0 && image >= (long)rounds * Frames.Count ? null : (int)(image % Frames.Count);
    }
}

public sealed partial class Config
{
    /// <summary>The light shows of the Launchpad. All profiles have the same ones.</summary>
    public List<PadShow> PadShows { get; set; } = [];

    public PadShow? FindShow(string? id) => PadShows.FirstOrDefault(s => s.Id == id);

    public PadShow AddShow()
    {
        string name = "Light show";
        for (int i = 2; PadShows.Any(s => s.Name == name); i++) name = $"Light show {i}";
        var show = new PadShow { Id = Macro.NewId(), Name = name };
        PadShows.Add(show);
        return show;
    }

    void RepairShows()
    {
        PadShows = [.. (PadShows ?? []).Where(s => s is { Id.Length: > 0 }).DistinctBy(s => s.Id)];
        foreach (var s in PadShows) s.Repair();
    }
}
