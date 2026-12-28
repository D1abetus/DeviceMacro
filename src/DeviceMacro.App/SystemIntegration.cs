using System.Diagnostics;
using Microsoft.Win32;

namespace DeviceMacro.App;

public static class Paths
{
    public static readonly string Folder = Environment.GetEnvironmentVariable("DEVICEMACRO_HOME")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeviceMacro");
    public static readonly string Config = Path.Combine(Folder, "settings.json");
    public static readonly string KeyboardBackups = Path.Combine(Folder, "keyboard-backup");
    /// <summary>Where the separate Launchpad Macro app keeps its pads. Only read, never changed.</summary>
    public static readonly string OldLaunchpad = Environment.GetEnvironmentVariable("LAUNCHPADMACRO_HOME")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LaunchpadMacro");
    public static readonly string LogFile = Path.Combine(Folder, "log.txt");
}

public static class Log
{
    static readonly Lock Gate = new();

    public static void Write(string line)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Paths.Folder);
                var f = new FileInfo(Paths.LogFile);
                if (f.Exists && f.Length > 1_000_000) f.Delete();
                File.AppendAllText(Paths.LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Versions 0.1 to 0.4 could start with Windows. That option is gone, so its entry must go too.</summary>
public static class OldStartup
{
    public static void Remove()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            k?.DeleteValue("DeviceMacro", false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Write($"Startup entry not removed: {e.Message}");
        }
    }
}

public static class OtherSoftware
{
    public static bool LaunchpadMacroRunning() => Running("LaunchpadMacro");
    public static bool ICueRunning() => Running("iCUE");
    public static bool GHubRunning() => Running("lghub_agent") || Running("lghub");

    static bool Running(string name)
    {
        var found = Process.GetProcessesByName(name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }
}
