using System.Diagnostics;
using Microsoft.Win32;

namespace DeviceMacro.App;

public static class Paths
{
    public static readonly string Folder = Environment.GetEnvironmentVariable("DEVICEMACRO_HOME")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeviceMacro");
    public static readonly string Config = Path.Combine(Folder, "settings.json");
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

/// <summary>"Start with Windows", kept in the person's own Run key, so it needs no administrator rights.</summary>
public static class Startup
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", ValueName = "DeviceMacro";

    public static bool Enabled
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(ValueName) != null;
        }
        set
        {
            if (!OperatingSystem.IsWindows()) return;
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue(ValueName, $"\"{Environment.ProcessPath}\" --hidden");
            else k.DeleteValue(ValueName, false);
        }
    }
}

public static class OtherSoftware
{
    public static bool ICueRunning()
    {
        var found = Process.GetProcessesByName("iCUE");
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }
}
