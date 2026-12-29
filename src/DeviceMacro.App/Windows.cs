using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DeviceMacro.App;

public sealed record OpenWindow(nint Handle, string Program, string Title, int ProcessId = 0);

/// <summary>Lists the open windows and brings one to the front.</summary>
public static unsafe partial class Windows
{
    const int ExtendedStyle = -20, Cloaked = 14, Restore = 9;
    const long ToolWindow = 0x80;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumWindows(delegate* unmanaged<nint, nint, int> each, nint state);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint window);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW")]
    private static partial int GetWindowText(nint window, char* text, int max);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLong(nint window, int index);
    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint process);
    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int how);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(nint window, uint message, nuint w, nint l);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out Edges edges);
    [StructLayout(LayoutKind.Sequential)]
    struct Edges { public int Left, Top, Right, Bottom; }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(nint window, int what, out int value, int size);

    [UnmanagedCallersOnly]
    static int Collect(nint window, nint state)
    {
        ((List<nint>)GCHandle.FromIntPtr(state).Target!).Add(window);
        return 1;
    }

    /// <summary>Windows that a person would see in Alt+Tab, front to back.</summary>
    public static List<OpenWindow> List()
    {
        var found = new List<OpenWindow>();
        if (!OperatingSystem.IsWindows()) return found;
        var handles = new List<nint>();
        var state = GCHandle.Alloc(handles);
        try { EnumWindows(&Collect, GCHandle.ToIntPtr(state)); }
        finally { state.Free(); }

        char* text = stackalloc char[512];
        foreach (nint w in handles)
        {
            if (!IsWindowVisible(w) || (GetWindowLong(w, ExtendedStyle) & ToolWindow) != 0) continue;
            // Store apps keep hidden windows around that still count as visible.
            if (DwmGetWindowAttribute(w, Cloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
            int n = GetWindowText(w, text, 512);
            if (n == 0) continue;
            GetWindowThreadProcessId(w, out uint id);
            if (id == Environment.ProcessId) continue;
            try
            {
                using var p = Process.GetProcessById((int)id);
                found.Add(new(w, p.ProcessName, new string(text, 0, n), (int)id));
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { } // It closed just now.
        }
        return found;
    }

    /// <summary>A program name matches with or without ".exe" or a folder in front.</summary>
    public static OpenWindow? Match(IEnumerable<OpenWindow> windows, string program, string title)
    {
        string name = DeviceMacro.Core.ProgramRule.NameOf(program);
        title = title.Trim();
        if (name.Length == 0 && title.Length == 0) return null;
        return windows.FirstOrDefault(w =>
            (name.Length == 0 || w.Program.Equals(name, StringComparison.OrdinalIgnoreCase)) &&
            w.Title.Contains(title, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The window in front, also when it is one of ours or has no title.</summary>
    public static DeviceMacro.Core.Area? FrontArea() =>
        OperatingSystem.IsWindows() && GetForegroundWindow() is var w && w != 0 && GetWindowRect(w, out var e) ? new(e.Left, e.Top, e.Right - e.Left, e.Bottom - e.Top) : null;

    static (nint Window, uint Id, string Program) _front;

    /// <summary>The program in front, also when its window has no title. Null when there is none, or it is this app. Used from the UI thread.</summary>
    public static DeviceMacro.Core.FrontProgram? FrontProgram()
    {
        if (!OperatingSystem.IsWindows() || GetForegroundWindow() is var w && w == 0) return null;
        GetWindowThreadProcessId(w, out uint id);
        if (id == 0 || id == Environment.ProcessId) return null;
        // This is asked all the time, and the name of a program does not change.
        if ((_front.Window, _front.Id) != (w, id))
        {
            try
            {
                using var p = Process.GetProcessById((int)id);
                _front = (w, id, p.ProcessName);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; } // It closed just now.
        }
        char* text = stackalloc char[512];
        return new(_front.Program, new string(text, 0, GetWindowText(w, text, 512)));
    }

    [LibraryImport("user32.dll")]
    private static partial nint WindowFromPoint(long point);
    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint window, uint which);

    /// <summary>The whole window under a spot of the screen.</summary>
    public static DeviceMacro.Core.Area? AreaAt(int x, int y)
    {
        const uint root = 2;
        if (!OperatingSystem.IsWindows()) return null;
        nint w = GetAncestor(WindowFromPoint((long)y << 32 | (uint)x), root);
        return w != 0 && GetWindowRect(w, out var e) ? new(e.Left, e.Top, e.Right - e.Left, e.Bottom - e.Top) : null;
    }

    public static bool IsInFront(string program, string title) => GetForegroundWindow() is var front && Match(List().Where(w => w.Handle == front), program, title) != null;

    /// <summary>Asks the window to close, like its X button does.</summary>
    public static void Close(string program, string title)
    {
        const uint close = 0x0010;
        if (program.Trim().Length == 0 && title.Trim().Length == 0) throw new InvalidOperationException("No window is chosen.");
        var w = Match(List(), program, title) ?? throw new InvalidOperationException($"No open window found for {(program.Trim().Length > 0 ? program : title)}.");
        PostMessage(w.Handle, close, 0, 0);
    }

    public static void BringToFront(string program, string title)
    {
        if (program.Trim().Length == 0 && title.Trim().Length == 0) throw new InvalidOperationException("No window is chosen.");
        string wanted = title.Trim().Length == 0 ? program : program.Trim().Length == 0 ? $"\"{title}\"" : $"{program} with \"{title}\"";
        var w = Match(List(), program, title) ?? throw new InvalidOperationException($"No open window found for {wanted}.");
        if (IsIconic(w.Handle)) ShowWindow(w.Handle, Restore);
        for (int i = 0; i < 25; i++)
        {
            if (GetForegroundWindow() == w.Handle) return;
            // Windows only lets the program that sent the latest input change the front window.
            // An empty mouse move counts as input and does nothing else.
            if (i % 5 == 0)
            {
                WindowsInput.EmptyInput();
                SetForegroundWindow(w.Handle);
            }
            Thread.Sleep(20);
        }
        throw new InvalidOperationException($"Windows did not let {wanted} come to the front.");
    }
}
