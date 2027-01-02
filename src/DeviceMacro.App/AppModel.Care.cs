using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>What the app does by itself to keep the person's work safe and the program new, and what it counts.</summary>
public sealed partial class AppModel
{
    static readonly TimeSpan CareFirst = TimeSpan.FromMinutes(1), CareNext = TimeSpan.FromHours(1);
    bool _backupTold;

    /// <summary>The automatic backups and the weekly look for a newer version go on for as long as the program runs.</summary>
    public async Task TakeCare()
    {
        // The start has enough to do already.
        await Task.Delay(CareFirst);
        while (!_disposed)
        {
            await BackupIfDue(DateTime.UtcNow);
            // With "always", each opening of the window looks for one.
            if (Config.UpdateCheck == UpdateCheck.Weekly) await CheckForUpdateByItself();
            await Task.Delay(CareNext);
        }
    }

    /// <summary>Looks for a newer version, if the person's choice lets the app do it now.</summary>
    public Task CheckForUpdateByItself() => Config.WantsUpdateCheck(DateTime.UtcNow) ? CheckForUpdate() : Task.CompletedTask;

    /// <summary>Where the automatic backups go.</summary>
    public string BackupFolder => Config.AutoBackup.Folder ?? Paths.Backups;
    /// <summary>An automatic backup was made.</summary>
    public event Action? BackupMade;

    internal async Task BackupIfDue(DateTime now)
    {
        if (!Config.AutoBackup.IsDue(now)) return;
        if (await BackupByItself(BackupFolder) is not { } problem) _backupTold = false;
        else if (!_backupTold)
        {
            // It tries again every hour, but tells it only once.
            _backupTold = true;
            Say($"The automatic backup could not be made: {problem} Its folder is in Settings > Backup on the home page.");
        }
    }

    /// <summary>A backup in the folder, and the too old ones away. Null when it worked, and otherwise what went wrong.</summary>
    internal async Task<string?> BackupByItself(string folder, string why = "")
    {
        if (_replaced) return null;
        var plan = Config.AutoBackup;
        string file = Path.Combine(folder, BackupPlan.NameFor(DateTime.Now, why));
        try
        {
            var write = Backup.Prepare(file, Config, Paths.Folder, Updater.CurrentVersion);
            await Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                write();
            });
        }
        catch (Exception e) when (IsFileProblem(e))
        {
            Log.Write($"Automatic backup to {folder} failed: {e.Message}");
            return e.Message;
        }
        Log.Write($"Automatic backup: {file}");
        plan.Last = DateTime.UtcNow;
        SaveSoon();
        try
        {
            await Task.Run(() =>
            {
                foreach (string old in plan.TooOld(Directory.GetFiles(folder), DateTime.Now))
                {
                    File.Delete(old);
                    Log.Write($"Removed the old automatic backup {old}");
                }
            });
        }
        catch (Exception e) when (IsFileProblem(e)) { Log.Write($"Old backups not removed: {e.Message}"); }
        BackupMade?.Invoke();
        return null;
    }

    /// <summary>An update is never stopped by this, because the new version can also be what mends the fault.</summary>
    async Task BackupBeforeUpdate()
    {
        if (!Config.AutoBackup.BeforeUpdate) return;
        if (await BackupByItself(BackupFolder, "-before-update") != null && BackupFolder != Paths.Backups) await BackupByItself(Paths.Backups, "-before-update");
    }

    /// <summary>The search of everything was asked for in some window of the app.</summary>
    /// <summary>The person wants to see a button of a device, or the part for words or sounds.</summary>
    internal event Action<string, string>? ButtonAsked;
    internal void AskButton(string device, string button) => ButtonAsked?.Invoke(device, button);

    internal event Action? SearchAsked;
    internal void AskSearch() => SearchAsked?.Invoke();

    // --- statistics --------------------------------------------------------------------

    public event Action? StatisticsChanged;
    readonly DispatcherTimer _countTimer = new() { Interval = TimeSpan.FromMinutes(1) };

    void CountPlay(string macro, double savedMs)
    {
        if (_disposed || Config.Statistics.Off || Config.FindMacro(macro) == null) return;
        Config.Statistics.Add(macro, savedMs, DateTime.UtcNow);
        // A macro can end many times in a second, so the numbers are written only now and then, and when the app closes.
        _dirty = true;
        if (!_countTimer.IsEnabled) _countTimer.Start();
        StatisticsChanged?.Invoke();
    }

    public void ChangeStatistics(Action<PlayStatistics> change)
    {
        change(Config.Statistics);
        SaveSoon();
        StatisticsChanged?.Invoke();
    }

    // --- fault report ------------------------------------------------------------------

    /// <summary>Everything that helps to find a fault, as text for the person to read before it goes anywhere. Nothing is sent.</summary>
    public async Task<string> FaultReport()
    {
        var devices = Devices.Where(d => d.Status.Present || d.Off).Select(d => $"{PartName(d.Device)}: {(d.Off ? "disabled" : d.Status.Text)}").ToList();
        var c = Config;
        string settings = $"""
            Theme {c.Theme ?? "dark"}, text {c.TextSize}%, keyboard {c.KeyboardNow}
            {Count(c.Profiles.Count, "profile")}, {Count(c.Macros.Count, "macro")}, {Count(c.Folders.Count, "folder")}
            VoiceMacro {(Voice == null ? "not here" : Voice.State)}, SoundMacro {(Sound == null ? "not here" : Sound.State)}
            """;
        return await Task.Run(() =>
        {
            var b = new StringBuilder();
            void Part(string title, IEnumerable<string> lines) => b.AppendLine($"== {title} ==").AppendJoin(Environment.NewLine, lines.DefaultIfEmpty("None")).AppendLine().AppendLine();
            Part("DeviceMacro", [$"Version {Updater.CurrentVersion}{(Program == null ? ", from source" : "")}", $"Report made {DateTime.Now:yyyy-MM-dd HH:mm}", $"{RuntimeInformation.OSDescription}, {RuntimeInformation.OSArchitecture}", RuntimeInformation.FrameworkDescription]);
            Part("Devices in DeviceMacro", devices);
            IEnumerable<string> seen;
            try { seen = [.. DeviceScan.List().Select(d => $"{d.Name} ({d.Code}){(d.Supported ? ", supported" : "")}")]; }
            catch (Exception e) { seen = [$"Could not be read: {e.Message}"]; }
            Part("Devices that Windows sees", seen);
            Part("Settings", [settings]);
            Part("Log, the newest lines last", Log.Tail(2000));
            return WithoutNames(b.ToString(), Environment.UserName, Environment.MachineName, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        });
    }

    /// <summary>Takes out the names of the person's Windows account and computer.</summary>
    internal static string WithoutNames(string text, string user, string computer, string home)
    {
        if (home.Length > 3) text = text.Replace(home, "<home>", StringComparison.OrdinalIgnoreCase);
        // A very short name would be found inside ordinary words and numbers.
        foreach (var (name, instead) in new[] { (computer, "<computer>"), (user, "<user>") })
            if (name.Length > 2) text = Regex.Replace(text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}])", instead, RegexOptions.IgnoreCase);
        return text;
    }
}
