using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The On-Screen Keyboard of Windows, osk.exe.</summary>
static partial class WindowsScreenKeyboard
{
    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindow(string kind, string? title);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint window);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(nint window, uint message, nuint w, nint l);

    static readonly SemaphoreSlim One = new(1);

    static nint Window() => OperatingSystem.IsWindows() && FindWindow("OSKMainClass", null) is var w && w != 0 && IsWindowVisible(w) ? w : 0;
    internal static bool IsOpen => Window() != 0;

    /// <summary>Only the shell may start it without administrator rights.</summary>
    static void Start() => Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "osk.exe")) { UseShellExecute = true })?.Dispose();

    static bool Runs()
    {
        var all = Process.GetProcessesByName("osk");
        foreach (var p in all) p.Dispose();
        return all.Length > 0;
    }

    public static async Task Change(Turn turn, CancellationToken stop)
    {
        const uint systemCommand = 0x0112, close = 0xF060;
        // Two macros at once would both see the keyboard as it was.
        await One.WaitAsync(stop);
        try
        {
            nint window = Window();
            bool open = turn == Turn.Toggle ? window == 0 : turn == Turn.On;
            if (open == (window != 0)) return;
            if (open) Start();
            // Windows refuses WM_CLOSE from ordinary programs to this window, but takes the command of its X button.
            else if (!PostMessage(window, systemCommand, close, 0) && IsOpen) throw new Win32Exception(Marshal.GetLastPInvokeError(), "Windows did not let the On-Screen Keyboard be closed.");
            long begun = Environment.TickCount64, started = begun;
            while (IsOpen != open)
            {
                long now = Environment.TickCount64;
                if (now - begun > (open ? 20_000 : 8000))
                {
                    Log.Write($"On-Screen Keyboard: its program is {(Runs() ? "" : "not ")}running");
                    throw new InvalidOperationException($"Windows did not {(open ? "open" : "close")} the On-Screen Keyboard.");
                }
                // One that starts while the one before is still closing goes away without a window.
                if (open && now - started > 1000 && !Runs())
                {
                    Start();
                    started = now;
                }
                await Task.Delay(50, stop);
            }
            // So that the next step, or the person, can open it again right away.
            for (begun = Environment.TickCount64; !open && Runs() && Environment.TickCount64 - begun < 2000;) await Task.Delay(50, stop);
        }
        finally { One.Release(); }
    }
}
