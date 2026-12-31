using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace DeviceMacro.App;

public sealed record Update(Version Version, string Url, string Sha256);

/// <summary>
/// Finds new versions among the project's GitHub releases, and installs one when asked to. The new version takes
/// the old one's place on disk while the app runs.
/// </summary>
public sealed class Updater(HttpClient http, string exePath, Version current)
{
    public const string LatestUrl = "https://api.github.com/repos/D1abetus/DeviceMacro/releases/latest";
    const string DownloadPrefix = "https://github.com/D1abetus/DeviceMacro/releases/download/";
    const string FileName = "DeviceMacro.exe";

    string OldPath => exePath + ".old";
    string NewPath => exePath + ".new";

    /// <summary>The path of the published program, or null for a build that runs from source.</summary>
    public static string? FinishedProgram { get; } =
        OperatingSystem.IsWindows() && Environment.ProcessPath is { } exe && Path.GetFileName(exe).Equals(FileName, StringComparison.OrdinalIgnoreCase)
            && !File.Exists(Path.Combine(AppContext.BaseDirectory, "DeviceMacro.dll")) ? exe : null;

    public static Version CurrentVersion
    {
        get
        {
            var v = typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, v.Build);
        }
    }

    /// <summary>Returns the newest version if it is newer than this one. Downloads nothing.</summary>
    public async Task<Update?> CheckAsync(CancellationToken stop = default)
    {
        using var reply = await http.GetAsync(LatestUrl, stop);
        // The repository has no release yet.
        if (reply.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        reply.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await reply.Content.ReadAsStringAsync(stop));
        var release = json.RootElement;
        if (!Version.TryParse(release.GetProperty("tag_name").GetString()?.TrimStart('v'), out var latest) || latest <= current) return null;

        var asset = release.GetProperty("assets").EnumerateArray().FirstOrDefault(a => a.GetProperty("name").GetString() == FileName);
        if (asset.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"Release {latest} has no {FileName}");
        string url = asset.GetProperty("browser_download_url").GetString() ?? "";
        string digest = asset.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
        if (!url.StartsWith(DownloadPrefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unexpected download address");
        if (!digest.StartsWith("sha256:")) throw new InvalidDataException("The release has no checksum");
        return new Update(latest, url, digest["sha256:".Length..].ToLowerInvariant());
    }

    /// <summary>Downloads the version, checks it and puts it in place. It runs from the next start.</summary>
    public async Task InstallAsync(Update update, CancellationToken stop = default)
    {
        try
        {
            await using (var file = File.Create(NewPath))
            await using (var download = await http.GetStreamAsync(update.Url, stop))
                await download.CopyToAsync(file, stop);
            await using (var file = File.OpenRead(NewPath))
            {
                string actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, stop));
                if (actual != update.Sha256) throw new InvalidDataException("The download was damaged");
            }
            Swap();
        }
        finally { File.Delete(NewPath); }
    }

    /// <summary>Windows lets a running program be renamed, but not overwritten.</summary>
    void Swap()
    {
        File.Delete(OldPath);
        File.Move(exePath, OldPath);
        try { File.Move(NewPath, exePath); }
        catch
        {
            File.Move(OldPath, exePath);
            throw;
        }
    }

    /// <summary>Removes the previous version. Call once this one has proved that it runs.</summary>
    public void CleanUp()
    {
        try { File.Delete(OldPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write($"Old version not removed yet: {e.Message}"); }
    }

    public void StartNewVersion() => Start(exePath);

    /// <summary>Starts the program again. The new one waits until this one has closed.</summary>
    public static void Start(string exe, string arguments = "") =>
        Process.Start(new ProcessStartInfo(exe, $"--restarted {arguments}") { UseShellExecute = false })?.Dispose();

    public static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        // GitHub refuses requests without a program name.
        http.DefaultRequestHeaders.UserAgent.ParseAdd("DeviceMacro");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }
}
