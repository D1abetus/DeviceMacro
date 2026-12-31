using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace DeviceMacro.App;

public sealed partial class WindowsDesktop
{
    [LibraryImport("kernel32.dll")]
    private static partial uint GetOEMCP();

    /// <summary>Windows takes about 32000 letters, and every quotation mark can take two.</summary>
    const int LongestCommand = 15_000;
    const int Refused = 1223;

    public Task<string?> PowerShell(string command, bool admin, CancellationToken stop)
    {
        if (string.IsNullOrWhiteSpace(command)) throw new InvalidOperationException("No PowerShell command is given.");
        if (command.Length > LongestCommand) throw new InvalidOperationException($"The PowerShell command is too long. It can have {LongestCommand} characters. Save it as a script file and run that.");
        // Starting waits for the person's answer when Windows asks for permission.
        return Task.Run(() => RunPowerShell(command, admin, stop), stop);
    }

    static async Task<string?> RunPowerShell(string command, bool admin, CancellationToken stop)
    {
        // The whole path, so that no other program of the same name gets the administrator's rights.
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        // Nobody sees its questions, so it must not ask any.
        foreach (string a in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", command }) info.ArgumentList.Add(a);
        if (admin) (info.UseShellExecute, info.Verb, info.WindowStyle) = (true, "runas", ProcessWindowStyle.Hidden);
        else
        {
            (info.CreateNoWindow, info.RedirectStandardError) = (true, true);
            info.StandardErrorEncoding = CodePagesEncodingProvider.Instance.GetEncoding((int)GetOEMCP()) ?? Encoding.UTF8;
        }

        Process? started;
        try { started = Process.Start(info); }
        catch (Win32Exception e) when (admin && e.NativeErrorCode == Refused) { return "Windows was not given the permission to run the PowerShell command as administrator."; }
        using var process = started ?? throw new InvalidOperationException("PowerShell did not start.");
        var errors = admin ? null : process.StandardError.ReadToEndAsync(CancellationToken.None);
        try { await process.WaitForExitAsync(stop); }
        catch (OperationCanceledException)
        {
            // Not allowed for one that runs as administrator, and it may have just ended.
            try { process.Kill(true); }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or AggregateException) { }
            throw;
        }
        if (process.ExitCode == 0) return null;
        // A program that the command left open keeps the errors open too, and is not waited for.
        string said = errors != null && await Task.WhenAny(errors, Task.Delay(1000, CancellationToken.None)) == errors ? (await errors).Trim() : "";
        said = string.Join(" ", said.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return said.Length == 0 ? $"The PowerShell command failed (code {process.ExitCode})." : $"The PowerShell command failed: {(said.Length > 300 ? said[..300] + "…" : said)}";
    }
}
