namespace DeviceMacro.Core;

/// <summary>Where the home page has its cards. The card of the running macros, with the button that stops them all, is always there.</summary>
public sealed class HomeLayout
{
    public const string Devices = "devices", Apps = "apps", Recent = "recent", Statistics = "statistics";
    /// <summary>The parts of the page in the app's own order.</summary>
    public static readonly IReadOnlyList<string> AllSections = [Devices, Apps, Recent, Statistics];

    /// <summary>The parts of the page, from the top. Those that are missing come last.</summary>
    public List<string> Sections { get; set; } = [];
    /// <summary>The names of the apps in the person's order. Devices have one order everywhere, see <see cref="Config.DeviceOrder"/>.</summary>
    public List<string> AppOrder { get; set; } = [];
    /// <summary>Parts of the page and single cards that are not shown, see <see cref="Card"/>.</summary>
    public List<string> Hidden { get; set; } = [];
    /// <summary>Cards that are twice as wide, and parts that show more.</summary>
    public List<string> Big { get; set; } = [];

    /// <summary>A card in a part of the page, for the lists above.</summary>
    public static string Card(string section, string id) => $"{section}:{id}";

    public IEnumerable<T> InOrder<T>(List<string> order, IEnumerable<T> all, Func<T, string> id) =>
        all.OrderBy(d => order.IndexOf(id(d)) is var i && i >= 0 ? i : int.MaxValue);

    public IReadOnlyList<string> SectionsNow => [.. InOrder(Sections, AllSections, s => s)];

    /// <summary>Moves one right before another, or last.</summary>
    public static List<string> Moved(IEnumerable<string> now, string what, string? before)
    {
        var order = now.ToList();
        if (what == before) return order;
        order.Remove(what);
        int at = before == null ? -1 : order.IndexOf(before);
        order.Insert(at < 0 ? order.Count : at, what);
        return order;
    }

    public static void Put(List<string> list, string what, bool on)
    {
        list.RemoveAll(x => x == what);
        if (on) list.Add(what);
    }

    public bool IsOwn => Sections.Count + AppOrder.Count + Hidden.Count + Big.Count > 0;

    internal void Repair()
    {
        static List<string> Clean(List<string>? l) => [.. (l ?? []).Where(x => !string.IsNullOrEmpty(x)).Distinct()];
        (Sections, AppOrder, Hidden, Big) = (Clean(Sections), Clean(AppOrder), Clean(Hidden), Clean(Big));
    }
}

/// <summary>Two colors that the person chose. The app works out the rest from them.</summary>
public sealed class OwnTheme
{
    public const string Mark = "DeviceMacroTheme";
    /// <summary>Only in a file of its own: tells it from other files.</summary>
    [System.Text.Json.Serialization.JsonPropertyName(Mark)] public int? Format { get; set; }
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Accent { get; set; } = "#3D9BE9";
    public string Back { get; set; } = "#16181B";

    public static string NewId() => "own-" + Guid.NewGuid().ToString("N")[..8];

    internal static bool IsGood(OwnTheme? t) => t is { Id.Length: > 0 } && Rgb.TryParse(t.Accent ?? "", out _) && Rgb.TryParse(t.Back ?? "", out _);

    /// <summary>The text of a file that can be given to somebody else.</summary>
    public string ToFile() => System.Text.Json.JsonSerializer.Serialize(new OwnTheme { Format = 1, Name = Name, Accent = Accent, Back = Back }, ConfigJson.Default.OwnTheme);

    /// <exception cref="InvalidDataException">It is not a theme.</exception>
    public static OwnTheme FromFile(string text)
    {
        OwnTheme? t = null;
        try { t = System.Text.Json.JsonSerializer.Deserialize(text, ConfigJson.Default.OwnTheme); }
        catch (System.Text.Json.JsonException) { }
        if (t is not { Format: > 0 }) throw new InvalidDataException("This file is not a theme of DeviceMacro.");
        t.Id = NewId();
        if (!IsGood(t)) throw new InvalidDataException("The colors in the file can't be read.");
        t.Format = null;
        t.Name = string.IsNullOrWhiteSpace(t.Name) ? "Own theme" : t.Name.Trim() is var n && n.Length > 40 ? n[..40] : t.Name.Trim();
        return t;
    }
}

/// <summary>When newer versions are looked for. None is installed before the person says so.</summary>
public enum UpdateCheck { Always, Weekly, Button }

public sealed partial class Config
{
    /// <summary>The theme that follows the colors of Windows.</summary>
    public const string WindowsTheme = "windows";
    public const int LeastText = 90, MostText = 150;

    public HomeLayout Home { get; set; } = new();
    public List<OwnTheme> OwnThemes { get; set; } = [];
    /// <summary>The size of texts and everything around them in the windows, in percent.</summary>
    public int TextSize { get; set; } = 100;
    /// <summary>Menus, windows and cards come at once, and nothing moves by itself.</summary>
    public bool NoMotion { get; set; }
    public UpdateCheck UpdateCheck { get; set; }
    /// <summary>When newer versions were last looked for with an answer, in UTC.</summary>
    public DateTime? UpdateChecked { get; set; }
    public BackupPlan AutoBackup { get; set; } = new();
    /// <summary>The start guide has been gone through or skipped. Null for a person who had the app before the guide.</summary>
    public bool? GuideDone { get; set; }
    public PlayStatistics Statistics { get; set; } = new();

    /// <summary>Whether it is time for a check that the person did not ask for.</summary>
    public bool WantsUpdateCheck(DateTime now) => UpdateCheck switch
    {
        UpdateCheck.Always => true,
        // A clock that was set back must not stop the checks.
        UpdateCheck.Weekly => UpdateChecked is not { } last || now - last >= TimeSpan.FromDays(7) || last > now.AddHours(1),
        _ => false
    };

    void RepairHome()
    {
        Home ??= new();
        Home.Repair();
        OwnThemes = [.. (OwnThemes ?? []).Where(OwnTheme.IsGood).DistinctBy(t => t.Id)];
        foreach (var t in OwnThemes) t.Name ??= "";
        TextSize = Math.Clamp(TextSize, LeastText, MostText);
        if (!Enum.IsDefined(UpdateCheck)) UpdateCheck = UpdateCheck.Always;
        AutoBackup ??= new();
        AutoBackup.Repair();
        Statistics ??= new();
        Statistics.Repair();
    }
}
