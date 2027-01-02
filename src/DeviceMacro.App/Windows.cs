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
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial nint SetWindowLong(nint window, int index, nint value);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetLayeredWindowAttributes(nint window, uint color, byte alpha, uint what);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowDisplayAffinity(nint window, uint how);
    const uint LeaveOut = 0x11;
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowDisplayAffinity(nint window, out uint how);
    [LibraryImport("user32.dll")]
    private static partial nint GetMessageExtraInfo();
    /// <summary>Whether the click that is being handled was made by a macro of this app and not by a person. Only for the UI thread, while it handles the click.</summary>
    internal static bool IsOwnClick() => OperatingSystem.IsWindows() && GetMessageExtraInfo() == (nint)WindowsInput.Ours;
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

    /// <summary>All windows, front to back.</summary>
    static List<nint> Handles()
    {
        var handles = new List<nint>();
        var state = GCHandle.Alloc(handles);
        try { EnumWindows(&Collect, GCHandle.ToIntPtr(state)); }
        finally { state.Free(); }
        return handles;
    }

    /// <summary>Makes what shows of this app's own windows black in a picture of the screen, and its fourth byte 0.</summary>
    public static void HideOurs(DeviceMacro.Core.Area area, byte[] pixels)
    {
        // Windows that let the mouse through are the see-through ones that some programs, and our mouse path, keep on top of everything.
        const long seeThrough = 0x20;
        var shown = new List<(bool Ours, DeviceMacro.Core.Area Area)>();
        foreach (nint w in Handles())
        {
            if (!IsWindowVisible(w) || IsIconic(w) || DwmGetWindowAttribute(w, Cloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
            GetWindowThreadProcessId(w, out uint id);
            bool ours = id == Environment.ProcessId;
            // What reads the screen sees through these already.
            if (ours && GetWindowDisplayAffinity(w, out uint how) && how == LeaveOut) continue;
            if ((GetWindowLong(w, ExtendedStyle) & seeThrough) != 0 || Measure(w)?.Seen.Within(area) is not { IsEmpty: false } seen) continue;
            shown.Add((ours, seen));
        }
        HideOurs(area, pixels, shown);
    }

    /// <param name="shown">Front to back. All of them are inside the area.</param>
    internal static void HideOurs(DeviceMacro.Core.Area area, byte[] pixels, IReadOnlyList<(bool Ours, DeviceMacro.Core.Area Area)> shown)
    {
        if (!shown.Any(s => s.Ours)) return;
        // From back to front, so that a window on top of ours stays.
        var hide = new bool[area.Width * area.Height];
        foreach (var (ours, a) in Enumerable.Reverse(shown))
            for (int y = 0; y < a.Height; y++) hide.AsSpan((a.Y - area.Y + y) * area.Width + a.X - area.X, a.Width).Fill(ours);
        for (int i = 0; i < hide.Length; i++) if (hide[i]) pixels.AsSpan(i * 4, 4).Clear();
    }

    /// <summary>Windows that a person would see in Alt+Tab, front to back.</summary>
    public static List<OpenWindow> List()
    {
        var found = new List<OpenWindow>();
        if (!OperatingSystem.IsWindows()) return found;
        char* text = stackalloc char[512];
        foreach (nint w in Handles())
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
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { } // It closed just now.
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

    /// <summary>The title of an open window, and its place unless it is minimized.</summary>
    public static (string Title, DeviceMacro.Core.Area? Area)? See(string program, string title, bool front)
    {
        var all = List();
        if (front) all.RemoveAll(w => w.Handle != GetForegroundWindow());
        return Match(all, program, title) is { } w ? (w.Title, IsIconic(w.Handle) ? null : Measure(w.Handle)?.Seen) : null;
    }

    /// <summary>Asks the window to close, like its X button does.</summary>
    public static void Close(string program, string title)
    {
        const uint close = 0x0010;
        if (program.Trim().Length == 0 && title.Trim().Length == 0) throw new InvalidOperationException("No window is chosen.");
        var w = Match(List(), program, title) ?? throw new InvalidOperationException($"No open window found for {(program.Trim().Length > 0 ? program : title)}.");
        PostMessage(w.Handle, close, 0, 0);
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint how);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsZoomed(nint window);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsHungAppWindow(nint window);
    [LibraryImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static partial int GetFrame(nint window, int what, out Edges edges, int size);

    /// <summary>The chosen window. Without a program and a title it is the one in front, or the next one when that is ours.</summary>
    public static OpenWindow? Chosen(string program, string title)
    {
        var all = List();
        if (program.Trim().Length > 0 || title.Trim().Length > 0) return Match(all, program, title);
        nint front = OperatingSystem.IsWindows() ? GetForegroundWindow() : 0;
        return all.FirstOrDefault(w => w.Handle == front) ?? all.FirstOrDefault(w => !IsIconic(w.Handle));
    }

    /// <summary>What shows of a window, and how much the real one is bigger: Windows leaves invisible edges around it for the mouse.</summary>
    static (DeviceMacro.Core.Area Seen, Edges Extra)? Measure(nint window)
    {
        const int frame = 9;
        if (!GetWindowRect(window, out var all)) return null;
        if (GetFrame(window, frame, out var e, sizeof(Edges)) != 0) e = all;
        return (new(e.Left, e.Top, e.Right - e.Left, e.Bottom - e.Top), new() { Left = e.Left - all.Left, Top = e.Top - all.Top, Right = all.Right - e.Right, Bottom = all.Bottom - e.Bottom });
    }

    public static DeviceMacro.Core.Area? AreaOf(string program, string title) => Chosen(program, title) is { } w && !IsIconic(w.Handle) ? Measure(w.Handle)?.Seen : null;

    public static void Place(string program, string title, int? x, int? y, int? width, int? height)
    {
        const uint noSize = 0x1, noMove = 0x2, noOrder = 0x4, noActivate = 0x10;
        string wanted = program.Trim().Length > 0 ? program : title.Trim().Length > 0 ? $"\"{title}\"" : "the window in front";
        var w = Chosen(program, title)?.Handle ?? throw new InvalidOperationException($"No open window found for {wanted}.");
        if (IsHungAppWindow(w)) throw new InvalidOperationException($"The window of {wanted} does not answer now, so it was not moved.");
        // A minimized or full window has no place of its own.
        if (IsIconic(w) || IsZoomed(w)) ShowWindow(w, Restore);
        bool moves = x != null || y != null, sizes = width != null || height != null;
        // On a screen with another scale the window can change its size when it arrives there, so it is looked at again.
        for (int i = 0; i < 3 && Measure(w) is var (seen, extra); i++)
        {
            DeviceMacro.Core.Area goal = new(x ?? seen.X, y ?? seen.Y, width ?? seen.Width, height ?? seen.Height);
            if (goal == seen) return;
            if (!SetWindowPos(w, 0, goal.X - extra.Left, goal.Y - extra.Top, goal.Width + extra.Left + extra.Right, goal.Height + extra.Top + extra.Bottom,
                noOrder | noActivate | (moves ? 0 : noMove) | (sizes ? 0 : noSize)))
                throw new InvalidOperationException($"Windows did not let the window of {wanted} be moved. A program that runs as administrator can only be moved when DeviceMacro does too.");
        }
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLayeredWindowAttributes(nint window, out uint color, out byte alpha, out uint what);

    const long Layered = 0x80000, TopMost = 0x8;
    const uint AlphaCounts = 2;

    /// <summary>The windows that were made layered here, with their process, because Windows can give the number of a closed window to a new one.</summary>
    static readonly HashSet<(nint, int)> MadeLayered = [];

    public static void Change(string program, string title, DeviceMacro.Core.WindowChange change, DeviceMacro.Core.Turn turn, int seeThrough)
    {
        const int maximize = 3, minimize = 6;
        string wanted = program.Trim().Length > 0 ? program : title.Trim().Length > 0 ? $"\"{title}\"" : "the window in front";
        // The desktop is a window too.
        if (Chosen(program, title) is not { } found || found.Handle == GetShellWindow()) throw new InvalidOperationException($"No open window found for {wanted}.");
        nint w = found.Handle;
        if (IsHungAppWindow(w)) throw new InvalidOperationException($"The window of {wanted} does not answer now, so it was not changed.");
        bool done = change switch
        {
            DeviceMacro.Core.WindowChange.Minimize => Show(minimize, () => IsIconic(w)),
            DeviceMacro.Core.WindowChange.Maximize => Show(maximize, () => IsZoomed(w)),
            // A window that was maximized before it was minimized comes back maximized.
            DeviceMacro.Core.WindowChange.Restore => IsIconic(w) ? Show(Restore, () => !IsIconic(w)) : Show(Restore, () => !IsZoomed(w)),
            DeviceMacro.Core.WindowChange.OnTop => KeepOnTop(w, turn),
            _ => SeeThrough(found, turn, seeThrough)
        };
        if (!done) throw new InvalidOperationException($"Windows did not let the window of {wanted} be changed. A program that runs as administrator can only be changed when DeviceMacro does too.");

        bool Show(int how, Func<bool> so)
        {
            if (so()) return true;
            ShowWindow(w, how);
            for (int i = 0; i < 25 && !so(); i++) Thread.Sleep(20);
            return so();
        }
    }

    internal static long StyleOf(nint w) => GetWindowLong(w, ExtendedStyle);

    internal static bool IsOnTop(nint w) => (GetWindowLong(w, ExtendedStyle) & TopMost) != 0;

    static bool KeepOnTop(nint w, DeviceMacro.Core.Turn turn)
    {
        const uint noSize = 0x1, noMove = 0x2, noActivate = 0x10;
        const nint top = -1, notTop = -2;
        bool on = turn == DeviceMacro.Core.Turn.Toggle ? !IsOnTop(w) : turn == DeviceMacro.Core.Turn.On;
        if (IsOnTop(w) != on) SetWindowPos(w, on ? top : notTop, 0, 0, 0, 0, noSize | noMove | noActivate);
        return IsOnTop(w) == on;
    }

    /// <summary>How much of a window shows, 0 to 255.</summary>
    internal static byte Alpha(nint w) =>
        (GetWindowLong(w, ExtendedStyle) & Layered) != 0 && GetLayeredWindowAttributes(w, out _, out byte alpha, out uint what) && (what & AlphaCounts) != 0 ? alpha : (byte)255;

    static bool SeeThrough(OpenWindow window, DeviceMacro.Core.Turn turn, int percent)
    {
        nint w = window.Handle;
        bool on = turn == DeviceMacro.Core.Turn.Toggle ? Alpha(w) == 255 : turn == DeviceMacro.Core.Turn.On;
        if (!on && Alpha(w) == 255) return true;
        byte alpha = on ? (byte)Math.Round(255 * (100 - Math.Clamp(percent, 1, DeviceMacro.Core.IDesktop.MostSeeThrough)) / 100.0) : (byte)255;
        nint style = GetWindowLong(w, ExtendedStyle);
        uint color = 0, what = 0;
        if ((style & Layered) == 0)
        {
            SetWindowLong(w, ExtendedStyle, style | (nint)Layered);
            if ((GetWindowLong(w, ExtendedStyle) & Layered) == 0) return false;
            lock (MadeLayered) MadeLayered.Add((w, window.ProcessId));
        }
        // A window that draws its own see-through parts would stop showing anything new.
        else if (!GetLayeredWindowAttributes(w, out color, out _, out what)) throw new InvalidOperationException("This window takes care of its own see-through, so it can't be changed.");
        if (!SetLayeredWindowAttributes(w, color, alpha, what | AlphaCounts)) return false;
        if (!on)
        {
            bool ours;
            lock (MadeLayered) ours = MadeLayered.Remove((w, window.ProcessId));
            if (ours) SetWindowLong(w, ExtendedStyle, GetWindowLong(w, ExtendedStyle) & ~(nint)Layered);
        }
        return Alpha(w) == alpha;
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetShellWindow();

    /// <summary>Gives the keyboard to the window that is next behind ours, or to the desktop. True when we do not have it any more.</summary>
    public static bool LeaveFront()
    {
        if (!OperatingSystem.IsWindows()) return false;
        // Not to the see-through windows that some programs keep on top of everything.
        const long noKeys = 0x08000000 | 0x20;
        nint next = List().FirstOrDefault(w => !IsIconic(w.Handle) && (GetWindowLong(w.Handle, ExtendedStyle) & noKeys) == 0)?.Handle ?? GetShellWindow();
        for (int i = 0; i < 25; i++)
        {
            nint front = GetForegroundWindow();
            uint id = 0;
            if (front != 0) GetWindowThreadProcessId(front, out id);
            if (front != 0 && id != Environment.ProcessId) return true;
            if (i % 5 == 0)
            {
                WindowsInput.EmptyInput();
                SetForegroundWindow(next);
            }
            Thread.Sleep(20);
        }
        return false;
    }

    /// <summary>The window stays in sight, but the mouse and what reads the screen go through it to what is behind. Windows before version 2004 can't leave it out of what reads the screen.</summary>
    public static void LetThrough(nint window, bool on)
    {
        const nint through = 0x20 | 0x80000;
        const uint opaque = 2;
        nint style = GetWindowLong(window, ExtendedStyle);
        SetWindowLong(window, ExtendedStyle, on ? style | through : style & ~through);
        // A layered window is not drawn until it is told how see-through it is.
        if (on) SetLayeredWindowAttributes(window, 0, 255, opaque);
        HideFromScreenReading(window, on);
    }

    [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW")]
    private static partial nint SetWindowsHook(int kind, delegate* unmanaged<int, nint, nint, nint> hook, nint module, uint thread);
    [LibraryImport("user32.dll")]
    private static partial nint CallNextHookEx(nint hook, int code, nint window, nint data);
    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    static readonly HashSet<nint> Passive = [];
    static nint _passiveHook;

    /// <summary>
    /// The window never gets the keyboard, not even when it is clicked. Its style tells Windows the same, but Avalonia moves the keyboard to a clicked window by itself.
    /// Only for the UI thread. Say false when the window is closed, because Windows uses the same numbers again.
    /// </summary>
    internal static void NeverTakesKeyboard(nint window, bool never)
    {
        const int beforeActivating = 5;
        if (!never) Passive.Remove(window);
        else if (Passive.Add(window) && _passiveHook == 0) _passiveHook = SetWindowsHook(beforeActivating, &BeforeActivating, 0, GetCurrentThreadId());
    }

    [UnmanagedCallersOnly]
    static nint BeforeActivating(int code, nint window, nint data)
    {
        const int activate = 5, focus = 9;
        return code is activate or focus && Passive.Contains(window) ? 1 : CallNextHookEx(0, code, window, data);
    }

    internal static bool HideFromScreenReading(nint window, bool hide)
    {
        return SetWindowDisplayAffinity(window, hide ? LeaveOut : 0);
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(nint window);

    public static bool IsOpen(nint window) => OperatingSystem.IsWindows() && IsWindow(window);
    /// <summary>What shows of a window on the screen. Null when it is minimized, hidden or closed.</summary>
    public static DeviceMacro.Core.Area? SeenOf(nint window) => OperatingSystem.IsWindows() && IsWindowVisible(window) && !IsIconic(window) ? Measure(window)?.Seen : null;
    internal static void Show(nint window)
    {
        if (!OperatingSystem.IsWindows()) return;
        if (IsIconic(window)) ShowWindow(window, Restore);
        SetForegroundWindow(window);
    }

    public static nint Front() => OperatingSystem.IsWindows() ? GetForegroundWindow() : 0;

    [LibraryImport("user32.dll", EntryPoint = "GetWindow")]
    private static partial nint WindowBeside(nint window, uint which);

    /// <summary>Cancels a window of Windows itself that is open over ours, such as the one that chooses a file.</summary>
    public static void CancelOver(nint window)
    {
        const uint topmostOver = 6, close = 0x10;
        if (OperatingSystem.IsWindows() && window != 0 && WindowBeside(window, topmostOver) is var over && over != 0 && over != window) PostMessage(over, close, 0, 0);
    }

    /// <summary>Gives the keyboard to a window, if it is still there.</summary>
    public static void GiveFront(nint window)
    {
        if (!OperatingSystem.IsWindows() || window == 0) return;
        for (int i = 0; i < 25 && GetForegroundWindow() != window; i++)
        {
            if (i % 5 == 0)
            {
                WindowsInput.EmptyInput();
                SetForegroundWindow(window);
            }
            Thread.Sleep(20);
        }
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
