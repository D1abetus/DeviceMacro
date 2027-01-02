using System.Globalization;

namespace DeviceMacro.Core;

/// <summary>Backups that the app makes by itself: how often, where, and how long they are kept.</summary>
public sealed class BackupPlan
{
    /// <summary>The newest ones stay whatever their age is, so that a computer that was off for months still has them.</summary>
    public const int Always = 5;
    const string Start = "DeviceMacro-auto-", Format = "yyyyMMdd-HHmmss";

    /// <summary>In days. 0 is off.</summary>
    public int EveryDays { get; set; } = 7;
    /// <summary>In days. 0 keeps them all. The newest <see cref="Always"/> are kept in any case.</summary>
    public int KeepDays { get; set; } = 30;
    public bool BeforeUpdate { get; set; } = true;
    /// <summary>Null is the app's own folder.</summary>
    public string? Folder { get; set; }
    /// <summary>When the last one was finished, in UTC.</summary>
    public DateTime? Last { get; set; }

    public bool IsDue(DateTime now) => EveryDays > 0 && (Last is not { } last || now - last >= TimeSpan.FromDays(EveryDays) || last > now.AddHours(1));

    public static string NameFor(DateTime local, string why = "") => $"{Start}{local.ToString(Format, CultureInfo.InvariantCulture)}{why}.zip";

    /// <summary>When a backup was made, or null for any file that the app did not make by itself.</summary>
    public static DateTime? MadeAt(string file)
    {
        string name = Path.GetFileName(file);
        return name.StartsWith(Start, StringComparison.Ordinal) && name.EndsWith(".zip", StringComparison.Ordinal) && name.Length >= Start.Length + Format.Length
            && DateTime.TryParseExact(name.AsSpan(Start.Length, Format.Length), Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;
    }

    /// <summary>The backups that are old enough to go. Other files in the folder are never among them.</summary>
    public IReadOnlyList<string> TooOld(IEnumerable<string> files, DateTime local) => KeepDays <= 0 ? [] :
        [.. files.Select(f => (File: f, At: MadeAt(f))).Where(f => f.At != null).OrderByDescending(f => f.At).Skip(Always).Where(f => local - f.At > TimeSpan.FromDays(KeepDays)).Select(f => f.File)];

    internal void Repair()
    {
        EveryDays = Math.Clamp(EveryDays, 0, 365);
        KeepDays = Math.Clamp(KeepDays, 0, 3650);
        if (string.IsNullOrWhiteSpace(Folder)) Folder = null;
    }
}
