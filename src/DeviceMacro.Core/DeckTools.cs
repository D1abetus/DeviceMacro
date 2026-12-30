namespace DeviceMacro.Core;

/// <summary>A key that keeps a number or a time of its own.</summary>
/// <param name="Id">What it has reached is kept under this, so that the key can be moved.</param>
/// <param name="Seconds">How long a timer runs.</param>
public sealed record DeckTool(ActionKind Kind, string Id, int Seconds = 0)
{
    public const int FirstSeconds = 300, MostSeconds = 99 * 3600 + 59 * 60 + 59;

    public static bool Is(ActionKind kind) => kind is ActionKind.Counter or ActionKind.Stopwatch or ActionKind.Timer;

    public static DeckTool? Of(ButtonAction a) => Is(a.Kind) && a.Tool is { Length: > 0 } id ? new(a.Kind, id, a.Kind == ActionKind.Timer ? Math.Clamp(a.Seconds ?? FirstSeconds, 1, MostSeconds) : 0) : null;

    /// <summary>What one press does.</summary>
    public DeckTally Press(DeckTally t, DateTimeOffset now) => Kind == ActionKind.Counter ? t with { Value = t.Value + 1 }
        : t.IsOver(now) ? new()
        : t.Since == null ? t with { Since = now, Seconds = Seconds }
        : new(t.Passed(now));

    public string Text(DeckTally t, DateTimeOffset now)
    {
        if (Kind == ActionKind.Counter) return $"{t.Value}";
        // A timer shows its last second until that is over, and a stopwatch a second once it is full.
        long s = Kind == ActionKind.Stopwatch ? t.Passed(now) / 1000 : Math.Max(0, Seconds * 1000L - t.Passed(now) + 999) / 1000;
        return Length(s);
    }

    public static string Length(long seconds) => seconds < 3600 ? $"{seconds / 60}:{seconds % 60:00}" : $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}";
}

/// <summary>What a counter, stopwatch or timer has reached. It is saved, so that a stopwatch goes on when the app is started again.</summary>
/// <param name="Value">The count, or the milliseconds before it was last started.</param>
/// <param name="Since">When it was started, while it runs.</param>
/// <param name="Seconds">How long it runs, for a timer.</param>
public sealed record DeckTally(long Value = 0, DateTimeOffset? Since = null, int Seconds = 0)
{
    // The clock of the computer can be set back.
    public long Passed(DateTimeOffset now) => Value + (Since is { } s ? Math.Max(0, (long)(now - s).TotalMilliseconds) : 0);

    public bool IsOver(DateTimeOffset now) => Seconds > 0 && Since != null && Passed(now) >= Seconds * 1000L;
}

public sealed partial class Config
{
    /// <summary>What the counters, stopwatches and timers of the Stream Deck have reached.</summary>
    public Dictionary<string, DeckTally> DeckTallies { get; set; } = [];

    /// <summary>Without those of the other Stream Decks, because only the one that has a timer knows how far it is.</summary>
    Dictionary<string, DeckTally> TalliesOf(string device)
    {
        var others = Profiles.SelectMany(p => p.AllButtons).Where(b => b.Key != device && DeviceIds.KindOf(b.Key) == DeviceIds.StreamDeck).SelectMany(b => b.Value.Values.Select(a => a.Tool)).OfType<string>().ToHashSet();
        return DeckTallies.Where(t => !others.Contains(t.Key)).ToDictionary();
    }

    void RepairTallies()
    {
        var used = Profiles.SelectMany(p => p.AllButtons).Where(b => DeviceIds.KindOf(b.Key) == DeviceIds.StreamDeck).SelectMany(b => b.Value.Values.Select(a => a.Tool)).OfType<string>().ToHashSet();
        DeckTallies = (DeckTallies ?? []).Where(t => t.Value != null && used.Contains(t.Key)).ToDictionary();
    }
}
