using DeviceMacro.Core;
using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace DeviceMacro.App;

/// <summary>The sound that Windows plays for notices.</summary>
public static partial class Alert
{
    public static void Play()
    {
        if (OperatingSystem.IsWindows()) MessageBeep(0x40);
    }

    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static partial bool MessageBeep(uint type);
}

/// <summary>The clock follows the formats chosen in the Windows settings.</summary>
public static class WindowsClock
{
    public static void Use()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\International");
            DeckClock.UseFormats(k?.GetValue("sShortTime") as string, k?.GetValue("sTimeFormat") as string, k?.GetValue("sShortDate") as string);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Log.Write($"Clock format not read: {e.Message}"); }
    }
}

public static class Paths
{
    public static readonly string Folder = Environment.GetEnvironmentVariable("DEVICEMACRO_HOME")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeviceMacro");
    public static readonly string Config = Path.Combine(Folder, "settings.json");
    /// <summary>How full each battery has been during the last days.</summary>
    public static readonly string Batteries = Path.Combine(Folder, "batteries.json");
    public static readonly string KeyboardBackups = Path.Combine(Folder, "keyboard-backup");
    public static readonly string MouseBackups = Path.Combine(Folder, "mouse-backup");
    /// <summary>What the Launchpad's custom modes were before DeviceMacro replaced them.</summary>
    public static readonly string LaunchpadBackups = Path.Combine(Folder, "launchpad-backup");
    /// <summary>What a Razer Naga had before DeviceMacro changed it.</summary>
    public static readonly string NagaBackup = Path.Combine(MouseBackups, "naga-epic-chroma.txt");
    /// <summary>What the keys of keyboards with VIA were before DeviceMacro changed them.</summary>
    public static readonly string ViaBackups = Path.Combine(KeyboardBackups, "via");
    /// <summary>The variables that a macro asked to keep.</summary>
    public static readonly string Variables = Path.Combine(Folder, "variables.json");
    /// <summary>Where the separate Launchpad Macro app keeps its pads. Only read, never changed.</summary>
    public static readonly string OldLaunchpad = Environment.GetEnvironmentVariable("LAUNCHPADMACRO_HOME")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LaunchpadMacro");
    /// <summary>Where the separate VoiceMacro app keeps its words and its speech model. Only read, never changed.</summary>
    public static readonly string OldVoice = Path.Combine(Environment.GetEnvironmentVariable("VOICEMACRO_HOME")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VoiceMacro"), "settings.json");
    /// <summary>The OBS password and Discord's permission, apart from the settings.</summary>
    public static readonly string Connections = Path.Combine(Folder, "connections.dat");
    /// <summary>Where OBS keeps the port and password of its WebSocket server. Read only when the person asks for it.</summary>
    public static readonly string ObsSettings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio", "plugin_config", "obs-websocket", "config.json");
    static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static readonly string OldSpeechModel = Path.Combine(Local, "VoiceMacro", "model");
    /// <summary>650 MB, so not in the folder that Windows may copy between computers. The uninstaller removes it.</summary>
    public static readonly string SpeechModel = Path.Combine(Local, "DeviceMacro", "model");
    /// <summary>The picture beside the notifications of Windows. The uninstaller removes it.</summary>
    public static readonly string NotificationIcon = Path.Combine(Local, "DeviceMacro", "notification.png");
    /// <summary>For taking the vocals out of a song. In the same folder, so the uninstaller removes it too.</summary>
    public static readonly string VocalModel = Path.Combine(SpeechModel, "vocals");
    /// <summary>For recognizing objects. In the same folder, so the uninstaller removes it too.</summary>
    public static readonly string ObjectModel = Path.Combine(SpeechModel, "objects");
    /// <summary>For removing the background of images. In the same folder, so the uninstaller removes it too.</summary>
    public static readonly string BackgroundModel = Path.Combine(SpeechModel, "backgrounds");
    public static readonly string Recordings = Path.Combine(Folder, Core.Backup.Recordings);
    /// <summary>The pictures on the keys of the Stream Deck.</summary>
    public static readonly string DeckImages = Path.Combine(Folder, Core.Backup.Images);
    /// <summary>Copies of the settings from before a backup was restored, and the automatic backups when no other folder is chosen.</summary>
    public static readonly string Backups = Path.Combine(Folder, "backups");
    /// <summary>Where recorded clips go when no other folder is chosen. They are the person's own files, so not among the settings.</summary>
    public static readonly string Clips = Path.Combine(Environment.GetEnvironmentVariable("DEVICEMACRO_HOME")
        ?? Environment.GetFolderPath(Environment.SpecialFolder.MyMusic, Environment.SpecialFolderOption.DoNotVerify), "DeviceMacro clips");
    /// <summary>Recordings of the screen, and the copies of sounds and images that are edited for a video.</summary>
    public static readonly string Videos = Path.Combine(Environment.GetEnvironmentVariable("DEVICEMACRO_HOME")
        ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos, Environment.SpecialFolderOption.DoNotVerify), "DeviceMacro videos");
    /// <summary>The same for the screenshots of macros.</summary>
    public static readonly string Screenshots = Path.Combine(Environment.GetEnvironmentVariable("DEVICEMACRO_HOME")
        ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures, Environment.SpecialFolderOption.DoNotVerify), "DeviceMacro screenshots");
    /// <summary>Where ImageMacro saves. It is the folder of Windows' own screenshots.</summary>
    public static readonly string Images = Path.Combine(Environment.GetEnvironmentVariable("DEVICEMACRO_HOME")
        ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures, Environment.SpecialFolderOption.DoNotVerify), "Screenshots");
    public static readonly string LogFile = Path.Combine(Folder, "log.txt");
}

/// <summary>Only the same Windows user on the same computer can read what is protected.</summary>
public static class Secrets
{
    public static byte[] Protect(byte[] data) => OperatingSystem.IsWindows() ? ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser) : data;
    public static byte[] Unprotect(byte[] data) => OperatingSystem.IsWindows() ? ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser) : data;
    public static ConnectionStore Store(string file) => new(file, Protect, Unprotect);

    /// <summary>A text as the settings keep it, for <see cref="MacroStep.Secret"/>.</summary>
    public static string Hide(string text) => Convert.ToBase64String(Protect(System.Text.Encoding.UTF8.GetBytes(text)));
    public static string Reveal(string hidden)
    {
        try { return System.Text.Encoding.UTF8.GetString(Unprotect(Convert.FromBase64String(hidden))); }
        catch (Exception e) when (e is FormatException or CryptographicException) { throw new InvalidOperationException("The hidden text was written on another computer or by another Windows user. Write it again in the step.", e); }
    }
}

public static class Log
{
    static LogSettings _settings = new();
    /// <summary>The size in bytes at which a new file is started. There are two files, so each gets a half.</summary>
    internal static long Full => _settings.Megabytes * 500_000L;
    /// <summary>A macro that is a program of its own writes somewhere else.</summary>
    internal static string File { get; set; } = Paths.LogFile;
    static readonly Lock Gate = new();
    static readonly HashSet<string> Told = [];

    /// <summary>For what comes up again on every search for devices: written only the first time.</summary>
    public static void Once(string line)
    {
        lock (Gate) if (!Told.Add(line)) return;
        Write(line);
    }

    /// <summary>What a device is and what it sends. Also small faults with it, because these tell most when it does not work.</summary>
    public static void Device(string line) { if (_settings.Devices) Write(line); }

    /// <summary>What macros do. A macro that fails is always told.</summary>
    public static void Macro(string line) { if (_settings.Macros) Write(line); }

    /// <summary>Takes the person's choices in use. With a smaller size the oldest lines go at once.</summary>
    public static void Use(LogSettings settings)
    {
        lock (Gate)
        {
            _settings = settings;
            try
            {
                // A line may take a file a little over the limit, which is fine.
                if (new FileInfo(File) is { Exists: true } now && now.Length > Full + 100_000)
                {
                    now.MoveTo(File + ".old", true);
                    Shorten(File + ".old");
                }
                else if (new FileInfo(File + ".old") is { Exists: true } old && old.Length > Full + 100_000) Shorten(old.FullName);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Keeps the newest whole lines.</summary>
    static void Shorten(string file)
    {
        byte[] end;
        using (var from = System.IO.File.OpenRead(file))
        {
            from.Seek(-Full, SeekOrigin.End);
            from.ReadExactly(end = new byte[Full]);
        }
        System.IO.File.WriteAllBytes(file, end[(Array.IndexOf(end, (byte)'\n') + 1)..]);
    }

    /// <summary>How many bytes the log takes now.</summary>
    public static long Size()
    {
        lock (Gate) return new[] { File, File + ".old" }.Select(f => new FileInfo(f)).Sum(f => f.Exists ? f.Length : 0);
    }

    /// <summary>The newest lines, the oldest of them first.</summary>
    public static IReadOnlyList<string> Tail(int most)
    {
        lock (Gate)
        {
            var lines = new List<string>();
            foreach (string f in new[] { File + ".old", File })
                try { if (System.IO.File.Exists(f)) lines.AddRange(System.IO.File.ReadAllLines(f)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { lines.Add($"{Path.GetFileName(f)} could not be read: {e.Message}"); }
            return lines.Count <= most ? lines : lines[^most..];
        }
    }

    public static void Write(string line)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(File)!);
                var f = new FileInfo(File);
                // The last full log stays beside the new one.
                if (f.Exists && f.Length > Full) f.MoveTo(File + ".old", true);
                System.IO.File.AppendAllText(File, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Whether the app opens when the person signs in to Windows.</summary>
public interface IStartup
{
    bool On { get; }
    /// <summary>Throws when Windows does not allow it.</summary>
    void Set(bool on);
}

/// <summary>The entry that opens the app with Windows, for this Windows user only. Off until the person turns it on. The uninstaller removes it.</summary>
public sealed class WindowsStartup(string program, string name = "DeviceMacro") : IStartup
{
    const string Entries = @"Software\Microsoft\Windows\CurrentVersion\Run", Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    /// <summary>Tells the entry from that of versions 0.1 to 0.4, whose choice does not count any more.</summary>
    public const string Mark = "--with-windows";

    string Entry => $"\"{program}\" {Mark}";

    static string? Read(string name)
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var k = Registry.CurrentUser.OpenSubKey(Entries);
        return k?.GetValue(name) as string;
    }

    public bool On
    {
        get
        {
            if (!OperatingSystem.IsWindows() || Read(name)?.EndsWith(Mark) != true) return false;
            // Turned off in the Task Manager or in the settings of Windows: the entry stays, and an odd number here says so.
            using var k = Registry.CurrentUser.OpenSubKey(Approved);
            return k?.GetValue(name) is not byte[] { Length: > 0 } state || state[0] % 2 == 0;
        }
    }

    public void Set(bool on)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var k = Registry.CurrentUser.CreateSubKey(Entries);
        if (on) k.SetValue(name, Entry);
        else k.DeleteValue(name, false);
        using var approved = Registry.CurrentUser.OpenSubKey(Approved, true);
        approved?.DeleteValue(name, false);
    }

    /// <summary>Removes the entry of an old version, and corrects one whose program has been moved away.</summary>
    public void Repair()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            if (Read(name) is not { } entry || entry == Entry) return;
            using var k = Registry.CurrentUser.OpenSubKey(Entries, true);
            if (!entry.EndsWith(Mark)) k?.DeleteValue(name, false);
            else if (!File.Exists(entry[..^Mark.Length].Trim().Trim('"'))) k?.SetValue(name, Entry);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Log.Write($"Startup entry not corrected: {e.Message}"); }
    }
}

/// <summary>The entry in the installed apps of Windows, made by installer/DeviceMacro.iss.</summary>
public static class InstalledApp
{
    /// <summary>The program updates itself without the installer, so it also keeps the version in the list right.</summary>
    public static void ShowVersion(Version version)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\DeviceMacro_is1", true);
            // Another copy, such as one in Downloads, is not the installed one.
            if (k?.GetValue("InstallLocation") is not string folder
                || !Path.TrimEndingDirectorySeparator(folder).Equals(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase)) return;
            if (k.GetValue("DisplayVersion") as string != version.ToString()) k.SetValue("DisplayVersion", version.ToString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Write($"Version in installed apps not changed: {e.Message}");
        }
    }
}

public static class OtherSoftware
{
    public static bool LaunchpadMacroRunning() => Running("LaunchpadMacro");
    public static bool ICueRunning() => Running("iCUE");
    public static bool GHubRunning() => Running("lghub_agent") || Running("lghub");
    public static bool OptionsRunning() => Running("logioptionsplus_agent") || Running("LogiOptionsMgr");

    public static bool SynapseRunning() => Running("RazerAppEngine") || Running("Razer Synapse 3") || Running("RzSynapse");
    public static bool ArmouryRunning() => Running("ArmouryCrate") || Running("ArmouryCrate.UserSessionHelper");
    public static bool StreamDeckRunning() => Running("StreamDeck");
    public static bool SteelSeriesRunning() => Running("SteelSeriesGG") || Running("SteelSeriesGGClient") || Running("SteelSeriesEngine");

    static bool Running(string name)
    {
        var found = Process.GetProcessesByName(name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }
}
