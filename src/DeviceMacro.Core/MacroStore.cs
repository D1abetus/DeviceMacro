using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DeviceMacro.Core;

/// <summary>A macro as it was at a moment.</summary>
public sealed record KeptMacro(string File, DateTime When, Macro Macro);

/// <summary>Older versions of macros, and macros that were deleted. Each is a small file in the app's own folder, and they are not in the settings or in backups.</summary>
/// <param name="home">The app's own folder.</param>
public sealed class MacroStore(string home)
{
    public const int MostVersions = 10, DaysInBin = 30;
    const string Stamp = "yyyyMMdd-HHmmss-fff", Ending = ".json";

    /// <summary>Gets a line when a file could not be written or removed.</summary>
    public Action<string>? Log { get; init; }
    /// <summary>A macro is gone for good, and with it perhaps the last use of its sounds.</summary>
    public Action<Macro>? Gone { get; init; }

    string Bin => Path.Combine(home, "deleted-macros");
    string VersionsOf(string id) => Path.Combine(home, "macro-versions", Plain(id));

    /// <summary>An id can come from a file that somebody else made, so it must not reach other folders.</summary>
    static string Plain(string id) => id.Length is > 0 and <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c)) ? id : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..32];

    static bool IsFileProblem(Exception e) => e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException;

    static string TextOf(Macro m) => new Config { Macros = [m] }.ToJson();

    /// <summary>Whether both do the same. Names, shortcuts and events are not versions.</summary>
    public static bool Same(Macro a, Macro b)
    {
        static string Steps(Macro m) => TextOf(new Macro { Id = "m", Steps = m.Steps, Branches = m.Branches });
        return Steps(a) == Steps(b);
    }

    /// <summary>Keeps how a macro was, unless it was empty or the newest version is the same.</summary>
    public void Keep(Macro m, DateTime when)
    {
        if (!m.AllSteps.Any()) return;
        try
        {
            string folder = VersionsOf(m.Id);
            var old = Files(folder);
            if (old is [var newest, ..] && Read(newest.File) is { } last && Same(last, m)) return;
            SafeFile.Write(Path.Combine(folder, when.ToString(Stamp, CultureInfo.InvariantCulture) + Ending), TextOf(m));
            foreach (var (file, _) in Files(folder).Skip(MostVersions))
            {
                if (Gone != null && Read(file) is { } oldest) Gone(oldest);
                File.Delete(file);
            }
        }
        // A macro can be changed also when its older versions can't be kept.
        catch (Exception e) when (IsFileProblem(e)) { Log?.Invoke($"An older version of a macro was not kept: {e.Message}"); }
    }

    /// <summary>The newest first.</summary>
    public List<KeptMacro> Versions(string id) => Open(VersionsOf(id));

    /// <summary>Puts a macro that is being deleted in the bin.</summary>
    public void Drop(Macro m, DateTime when)
    {
        try { SafeFile.Write(Path.Combine(Bin, $"{when.ToString(Stamp, CultureInfo.InvariantCulture)}-{Plain(m.Id)}{Ending}"), TextOf(m)); }
        catch (Exception e) when (IsFileProblem(e)) { Log?.Invoke($"A deleted macro did not go to the recycle bin: {e.Message}"); }
    }

    public List<KeptMacro> Dropped() => Open(Bin);
    public int DroppedCount() => Files(Bin).Count;

    /// <summary>Everything that can still be taken back.</summary>
    public IEnumerable<Macro> All()
    {
        string versions = Path.Combine(home, "macro-versions");
        return Dropped().Concat(Directory.Exists(versions) ? Directory.GetDirectories(versions).SelectMany(Open) : []).Select(k => k.Macro);
    }

    /// <summary>Removes one from the bin. Its older versions stay when it was taken back.</summary>
    public void Remove(KeptMacro k, bool restored)
    {
        try
        {
            File.Delete(k.File);
            if (restored) return;
            Gone?.Invoke(k.Macro);
            if (Gone != null) foreach (var v in Versions(k.Macro.Id)) Gone(v.Macro);
            if (Directory.Exists(VersionsOf(k.Macro.Id))) Directory.Delete(VersionsOf(k.Macro.Id), true);
        }
        catch (Exception e) when (IsFileProblem(e)) { Log?.Invoke($"A deleted macro could not be removed: {e.Message}"); }
    }

    /// <summary>Removes what has been in the bin for too long.</summary>
    public void Clean(DateTime now)
    {
        foreach (var (file, when) in Files(Bin))
            if (now - when > TimeSpan.FromDays(DaysInBin))
            {
                if (Read(file) is { } m) Remove(new(file, when, m), false);
                else try { File.Delete(file); } catch (Exception e) when (IsFileProblem(e)) { }
            }
    }

    static List<KeptMacro> Open(string folder) => [.. Files(folder).Select(f => Read(f.File) is { } m ? new KeptMacro(f.File, f.When, m) : null).OfType<KeptMacro>()];

    static Macro? Read(string file)
    {
        try { return Config.Parse(File.ReadAllText(file)).Macros.FirstOrDefault(); }
        catch (Exception e) when (IsFileProblem(e)) { return null; }
    }

    static List<(string File, DateTime When)> Files(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return [];
            return [.. Directory.GetFiles(folder, "*" + Ending)
                .Select(f => (File: f, Ok: Path.GetFileName(f) is var n && n.Length >= Stamp.Length && DateTime.TryParseExact(n[..Stamp.Length], Stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out _), Name: Path.GetFileName(f)))
                .Where(f => f.Ok).OrderByDescending(f => f.Name, StringComparer.Ordinal)
                .Select(f => (f.File, DateTime.ParseExact(f.Name[..Stamp.Length], Stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal)))];
        }
        catch (Exception e) when (IsFileProblem(e)) { return []; }
    }
}
