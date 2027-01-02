namespace DeviceMacro.Core;

public enum RecentKind { Macro, Sound, Image, Video }

/// <summary>Something that the person opened or changed.</summary>
/// <param name="Id">The id of a macro, or the path of a sound, an image or a video project.</param>
/// <param name="At">In UTC.</param>
public sealed record RecentItem(RecentKind Kind, string Id, DateTime At);

public sealed partial class Config
{
    /// <summary>Of each kind, so that many macros don't push the images out.</summary>
    const int MostRecent = 20;

    /// <summary>What was opened or changed last, the newest first. A macro that has been deleted can still be here.</summary>
    public List<RecentItem> Recent { get; set; } = [];

    /// <summary>The newest version whose news the person has seen. Null when an older version made the settings.</summary>
    public string? NewsSeen { get; set; }

    /// <summary>The home page has no moving colors.</summary>
    public bool PlainHome { get; set; }

    /// <summary>The pages of devices do not glow in the color of the device's lights.</summary>
    public bool PlainDevices { get; set; }

    public void Remember(RecentKind kind, string id, DateTime? now = null)
    {
        Forget(kind, id);
        Recent.Insert(0, new(kind, id, now ?? DateTime.UtcNow));
        Recent = Newest(Recent);
    }

    // Windows takes big and small letters in a path as the same.
    public void Forget(RecentKind kind, string id) => Recent.RemoveAll(r => r.Kind == kind && string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));

    static List<RecentItem> Newest(IEnumerable<RecentItem> all)
    {
        var counts = new Dictionary<RecentKind, int>();
        return [.. all.Where(r => (counts[r.Kind] = counts.GetValueOrDefault(r.Kind) + 1) <= MostRecent)];
    }

    void RepairRecent() => Recent = Newest((Recent ?? []).Where(r => r is { Id.Length: > 0 }));
}
