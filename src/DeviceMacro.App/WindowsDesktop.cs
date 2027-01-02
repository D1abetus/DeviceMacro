using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Reads the screen, windows, programs and clipboard for macro steps.</summary>
public sealed unsafe partial class WindowsDesktop : IDesktop
{
    public INetworkControl Network { get; } = new WindowsNetwork();
    public Task<int?> Ping(string host, int timeout, CancellationToken stop) => ServerPing.Answers(host, timeout, stop);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int what);
    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint window);
    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint window, nint dc);
    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")]
    private static partial nint CreateDIBSection(nint dc, in BitmapInfo info, uint usage, out byte* bits, nint section, uint offset);
    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint dc, nint what);
    [LibraryImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BitBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, uint how);
    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint what);
    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(nint dc);

    [StructLayout(LayoutKind.Sequential)]
    struct BitmapInfo { public uint Size; public int Width, Height; public ushort Planes, Bits; public uint Compression, ImageSize; public int PerMeterX, PerMeterY; public uint Used, Important; public uint Colors; }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenClipboard(nint owner);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseClipboard();
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EmptyClipboard();
    [LibraryImport("user32.dll")]
    private static partial uint GetClipboardSequenceNumber();
    [LibraryImport("user32.dll")]
    private static partial nint GetClipboardData(uint format);
    [LibraryImport("user32.dll")]
    private static partial nint SetClipboardData(uint format, nint data);
    [LibraryImport("kernel32.dll")]
    private static partial nint GlobalAlloc(uint flags, nuint size);
    [LibraryImport("kernel32.dll")]
    private static partial char* GlobalLock(nint data);
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(nint data);
    [LibraryImport("kernel32.dll")]
    private static partial nuint GlobalSize(nint data);
    [LibraryImport("kernel32.dll")]
    private static partial nint GlobalFree(nint data);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LockWorkStation();
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ExitWindowsEx(uint how, uint why);
    [LibraryImport("powrprof.dll")]
    private static partial byte SetSuspendState(byte hibernate, byte force, byte wakeEventsDisabled);

    [StructLayout(LayoutKind.Sequential)]
    struct FileOperation { public nint Window; public uint What; public char* From, To; public ushort Flags; public int Aborted; public nint Names; public char* Title; }
    [LibraryImport("shell32.dll", EntryPoint = "SHFileOperationW")]
    private static partial int FileOperationCall(ref FileOperation operation);

    public (int X, int Y)? MousePosition() => WindowsInput.MousePosition();
    public Area Screens() => OperatingSystem.IsWindows() ? new(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79)) : default;
    public Area? FrontWindow() => Windows.FrontArea();
    [LibraryImport("user32.dll")]
    private static partial nint OpenInputDesktop(uint flags, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint access);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseDesktop(nint desktop);

    public bool IsLocked()
    {
        const uint read = 1;
        if (!OperatingSystem.IsWindows()) return false;
        // The lock screen is on a desktop of its own, which Windows does not open for programs.
        nint desktop = OpenInputDesktop(0, false, read);
        if (desktop == 0) return true;
        CloseDesktop(desktop);
        return false;
    }

    public FrontProgram? ProgramInFront() => Windows.FrontProgram();

    public Picture Look(Area a)
    {
        const uint copy = 0x00CC0020, layered = 0x40000000;
        nint screen = GetDC(0), dc = CreateCompatibleDC(screen), bitmap = 0, old = 0;
        try
        {
            // A negative height puts the top row first.
            var info = new BitmapInfo { Size = 40, Width = a.Width, Height = -a.Height, Planes = 1, Bits = 32 };
            bitmap = CreateDIBSection(dc, in info, 0, out byte* bits, 0, 0);
            if (bitmap == 0) throw new InvalidOperationException("The screen could not be read: not enough memory.");
            old = SelectObject(dc, bitmap);
            if (!BitBlt(dc, 0, 0, a.Width, a.Height, screen, a.X, a.Y, copy | layered)) throw new Win32Exception(Marshal.GetLastPInvokeError(), "Windows did not let the screen be read.");
            return new(a.Width, a.Height, new ReadOnlySpan<byte>(bits, a.Width * a.Height * 4).ToArray());
        }
        finally
        {
            if (old != 0) SelectObject(dc, old);
            if (bitmap != 0) DeleteObject(bitmap);
            DeleteDC(dc);
            ReleaseDC(0, screen);
        }
    }

    public Picture LookWithoutOurs(Area a)
    {
        byte[] pixels = Look(a).Pixels;
        for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        Windows.HideOurs(a, pixels);
        return new(a.Width, a.Height, pixels, true);
    }

    readonly Lock _readLock = new();
    (Area Area, byte[] Print, IReadOnlyList<IReadOnlyList<ScreenWord>> Lines)? _read;

    public IReadOnlyList<IReadOnlyList<ScreenWord>> ReadText(Area a, CancellationToken stop = default)
    {
        var picture = Look(a);
        Windows.HideOurs(a, picture.Pixels);
        // Reading is slow, and while a macro waits for a text, the screen often stays as it is.
        byte[] print = System.Security.Cryptography.SHA256.HashData(picture.Pixels);
        lock (_readLock) if (_read is var (area, old, lines) && area == a && old.AsSpan().SequenceEqual(print)) return lines;
        IReadOnlyList<IReadOnlyList<ScreenWord>> now =
            [.. WindowsText.Read(picture, stop).Select(l => l.Select(w => w with { Area = w.Area with { X = w.Area.X + a.X, Y = w.Area.Y + a.Y } }).ToList())];
        lock (_readLock) _read = (a, print, now);
        return now;
    }

    public IReadOnlyList<IReadOnlyList<ScreenWord>> ReadText(Picture picture) => WindowsText.Read(picture, CancellationToken.None);

    public Task<Area?> DrawArea(int timeout, CancellationToken stop) => ScreenPick.ForMacro(this, timeout, stop);

    public IReadOnlyList<ScreenCode> ReadCodes(Area a)
    {
        var picture = Look(a);
        Windows.HideOurs(a, picture.Pixels);
        return [.. CodeReader.Read(picture).Select(c => c with { Area = c.Area with { X = c.Area.X + a.X, Y = c.Area.Y + a.Y } })];
    }

    /// <summary>Recognizes objects. Null where no macros are played.</summary>
    public IObjectFinder? Objects { get; init; }
    IObjectFinder Finder => Objects ?? throw new InvalidOperationException("Objects can't be recognized here.");
    // A macro that waits for the download can still be stopped.
    public Task PrepareObjects(Action<double> progress, CancellationToken stop) => Finder.Prepare(progress, stop);

    public IReadOnlyList<ScreenObject> FindObjects(Area a, CancellationToken stop = default)
    {
        var picture = Look(a);
        Windows.HideOurs(a, picture.Pixels);
        return [.. Finder.Look(picture, stop).Select(o => o with { Area = o.Area with { X = o.Area.X + a.X, Y = o.Area.Y + a.Y } })];
    }

    public bool IsWindowOpen(string program, string title) => Windows.Match(Windows.List(), program, title) != null;
    public bool IsWindowInFront(string program, string title) => Windows.IsInFront(program, title);
    public (string Title, Area? Area)? SeeWindow(string program, string title, bool front) => Windows.See(program, title, front);
    public Area? WindowArea(string program, string title) => Windows.AreaOf(program, title);
    public void PlaceWindow(string program, string title, int? x, int? y, int? width, int? height) => Windows.Place(program, title, x, y, width, height);
    public void ChangeWindow(string program, string title, WindowChange change, Turn turn, int seeThrough) => Windows.Change(program, title, change, turn, seeThrough);
    public void CloseWindow(string program, string title) => Windows.Close(program, title);

    public bool LeaveFront() => Windows.LeaveFront();
    public bool IsRunning(string program)
    {
        string name = Path.GetFileName(program.Trim().Trim('"').Replace('\\', '/'));
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        if (name.Length == 0) return false;
        var found = Process.GetProcessesByName(name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    public IReadOnlyList<string> SoundPrograms() => AppSound.Programs();
    public bool ChangeSound(string program, int? volume, Turn turn) => AppSound.Change(program, volume, turn);

    public int? SystemVolume() => WindowsSound.Volume();
    public void SetSystemVolume(int? volume, Turn turn) => WindowsSound.Change(true, volume, turn);
    public void SetMicrophone(Turn turn) => WindowsSound.Change(false, null, turn);
    public void UseSoundDevice(string name, bool playing) => WindowsSound.Use(name, playing);
    public Task SetBrightness(int percent, CancellationToken stop) => WindowsScreen.SetBrightness(percent, command => PowerShell(command, false, stop), stop);
    public void TurnScreenOff() => WindowsScreen.TurnOff();
    public void SetDarkMode(Turn turn) => WindowsScreen.Dark(turn);
    public void KeepAwake(Turn turn) => WindowsScreen.KeepAwake(turn);
    public IReadOnlyList<string> Cameras() => WindowsCamera.Names();
    public Picture TakePhoto(string? camera, CancellationToken stop) => WindowsCamera.Take(camera, stop);
    public Task ShowPicture(Picture picture, string title, CancellationToken stop) => Dispatcher.UIThread.InvokeAsync(() => PictureWindow.Show(picture, title, stop));

    public void Recycle(string path)
    {
        const uint delete = 3;
        const ushort undo = 0x40, noQuestion = 0x10, silent = 0x4, noErrors = 0x400;
        fixed (char* from = Path.GetFullPath(path) + "\0")
        {
            var o = new FileOperation { What = delete, From = from, Flags = undo | noQuestion | silent | noErrors };
            int problem = FileOperationCall(ref o);
            if (problem != 0 || o.Aborted != 0) throw new InvalidOperationException($"{path} could not be deleted. It may be open in another program.");
        }
    }

    const uint UnicodeText = 13;

    /// <summary>Another program may be using the clipboard for a moment.</summary>
    static void WithClipboard(Action use)
    {
        for (int i = 0; !OpenClipboard(0); i++)
        {
            if (i == 20) throw new InvalidOperationException("Another program is holding the clipboard.");
            Thread.Sleep(25);
        }
        try { use(); }
        finally { CloseClipboard(); }
    }

    public uint ClipboardChanges() => GetClipboardSequenceNumber();

    public string ClipboardText()
    {
        string text = "";
        WithClipboard(() =>
        {
            nint data = GetClipboardData(UnicodeText);
            if (data == 0 || GlobalLock(data) is var p && p == null) return;
            var all = new ReadOnlySpan<char>(p, (int)(GlobalSize(data) / 2));
            int end = all.IndexOf('\0');
            text = new string(end < 0 ? all : all[..end]);
            GlobalUnlock(data);
        });
        return text;
    }

    public void SetClipboard(string? text) => WithClipboard(() =>
    {
        EmptyClipboard();
        if (text == null) return;
        nint data = GlobalAlloc(0x42, (nuint)(text.Length + 1) * 2); // movable, and filled with zeros
        var p = GlobalLock(data);
        text.CopyTo(new Span<char>(p, text.Length));
        GlobalUnlock(data);
        // Windows owns the memory once it has taken it.
        if (SetClipboardData(UnicodeText, data) == 0) GlobalFree(data);
    });

    public void Power(PowerAction action)
    {
        Log.Macro($"A macro step: {action}");
        switch (action)
        {
            case PowerAction.Lock: LockWorkStation(); break;
            case PowerAction.LogOut:
                // Open programs can still ask about unsaved work.
                if (!ExitWindowsEx(0, 0)) throw new Win32Exception(Marshal.GetLastPInvokeError(), "Windows did not log out.");
                break;
            case PowerAction.Sleep: SetSuspendState(0, 0, 0); break;
            default:
                // Ten seconds leave time for "shutdown /a", and open programs can still ask about unsaved work.
                Process.Start(new ProcessStartInfo("shutdown.exe", $"{(action == PowerAction.Restart ? "/r" : "/s")} /t 10") { CreateNoWindow = true, UseShellExecute = false })?.Dispose();
                break;
        }
    }

    public (int Current, int Count)? VirtualDesktops()
    {
        if (!OperatingSystem.IsWindows()) return null;
        const string explorer = @"Software\Microsoft\Windows\CurrentVersion\Explorer\";
        using var here = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(explorer + "VirtualDesktops");
        var current = here?.GetValue("CurrentVirtualDesktop") as byte[];
        if (current == null)
        {
            // Windows 10 keeps it apart for each sign-in.
            using var me = Process.GetCurrentProcess();
            using var session = Microsoft.Win32.Registry.CurrentUser.OpenSubKey($@"{explorer}SessionInfo\{me.SessionId}\VirtualDesktops");
            current = session?.GetValue("CurrentVirtualDesktop") as byte[];
        }
        return DesktopOf(here?.GetValue("VirtualDesktopIDs") as byte[], current);
    }

    /// <summary>Windows keeps the ids of all desktops in a row, 16 bytes each, and none at all before the second desktop is made.</summary>
    internal static (int Current, int Count)? DesktopOf(byte[]? all, byte[]? current)
    {
        int count = (all?.Length ?? 0) / 16;
        if (count <= 1) return (1, 1);
        for (int i = 0; i < count; i++) if (current != null && all.AsSpan(i * 16, 16).SequenceEqual(current)) return (i + 1, count);
        return null;
    }

    public Task Wallpaper(string file, WallpaperFit fit, int? screen, CancellationToken stop) => Task.Run(() => WindowsWallpaper.Change(file, fit, screen), stop).WaitAsync(stop);

    public Task ScreenKeyboard(Turn turn, CancellationToken stop) => WindowsScreenKeyboard.Change(turn, stop);

    public IReadOnlyList<string> Printers() => WindowsPrinter.Names();
    // The macro can stop while Windows asks something, such as where the printer of PDF files saves. Pages not sent yet are left out then.
    public Task Print(string file, string? printer, CancellationToken stop) => Task.Run(() => WindowsPrinter.Print(file, printer, stop), stop).WaitAsync(stop);
    public Task Print(Picture picture, string name, string? printer, CancellationToken stop) => Task.Run(() => WindowsPrinter.Print(picture, name, printer, stop), stop).WaitAsync(stop);

    public Task Message(string text, CancellationToken stop) => Dispatcher.UIThread.InvokeAsync(() => MessageWindow.Show(text, stop));
    public Task<string?> AskText(string question, string first, CancellationToken stop) => AskWindow.ForMacro(() => AskWindow.Text(question, first, stop));
    public Task<string?> Choose(MacroStep s, CancellationToken stop) => AskWindow.ForMacro(() => ChooseWindow.Ask(s, stop));
    public string? Notify(string title, string text, bool silent) => WindowsNotifier.Show(title, text, silent);
    public Task<bool> AskYesNo(string question, CancellationToken stop, Task? listening = null) => AskWindow.ForMacro(() => AskWindow.YesNo(question, stop, listening));
}
