using System.Runtime.InteropServices;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Hears empty mouse events through the raw input of Windows. It only listens, and only while somebody needs it.</summary>
public sealed unsafe partial class NamelessButtons : INamelessButtons
{
    [StructLayout(LayoutKind.Sequential)]
    struct Message { public nint Window; public uint Kind; public nuint W; public nint L; public uint Time; public int X, Y; public uint Private; }
    [StructLayout(LayoutKind.Sequential)]
    struct Listening { public ushort Page, Usage; public uint Flags; public nint Window; }
    [StructLayout(LayoutKind.Sequential)]
    struct Header { public uint Kind, Size; public nint Device; public nuint W; }
    [StructLayout(LayoutKind.Sequential)]
    struct MouseEvent { public Header Header; public ushort Flags; public uint Buttons, Raw; public int X, Y; public uint Extra; }

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindow(uint extra, string kind, string? name, uint style, int x, int y, int width, int height, nint parent, nint menu, nint module, nint value);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint window);
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterRawInputDevices(Listening* what, uint count, uint size);
    [LibraryImport("user32.dll")]
    private static partial uint GetRawInputData(nint input, uint what, void* data, ref uint size, uint header);
    [LibraryImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
    private static partial uint GetRawInputDeviceInfo(nint device, uint what, char* data, ref uint size);
    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")]
    private static partial int GetMessage(out Message message, nint window, uint first, uint last);
    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static partial nint DispatchMessage(in Message message);
    [LibraryImport("user32.dll", EntryPoint = "PostThreadMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostThreadMessage(uint thread, uint kind, nuint w, nint l);
    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    const uint Input = 0x00FF, Quit = 0x0012;
    int _heard;

    /// <summary>All mouse events so far, for the check of the app.</summary>
    internal int Heard => Volatile.Read(ref _heard);

    sealed record Listener(int Product, string Plug, Action Happened);
    readonly Lock _lock = new();
    /// <summary>Read on the listening thread, so replaced as a whole.</summary>
    volatile Listener[] _all = [];
    Thread? _loop;
    uint _thread;

    public IDisposable Watch(int product, string plug, Action happened)
    {
        var mine = new Listener(product, plug, happened);
        lock (_lock)
        {
            _all = [.. _all, mine];
            // Windows keeps only one listener for a program, so all of them share it.
            if (_all.Length == 1) Begin();
        }
        return new Ending(() =>
        {
            lock (_lock)
            {
                _all = [.. _all.Where(l => l != mine)];
                if (_all.Length > 0) return;
                PostThreadMessage(_thread, Quit, 0, 0);
                // Listening again must not begin before this has ended.
                if (Thread.CurrentThread != _loop) _loop!.Join(1000);
            }
        });
    }

    void Begin()
    {
        using var ready = new ManualResetEventSlim();
        // A thread of its own, so that a busy window never holds up a macro.
        _loop = new Thread(() =>
        {
            const int messagesOnly = -3;
            const uint evenInBackground = 0x100, remove = 0x1;
            nint window = CreateWindow(0, "STATIC", null, 0, 0, 0, 0, 0, messagesOnly, 0, 0, 0);
            var mouse = new Listening { Page = 1, Usage = 2, Flags = evenInBackground, Window = window };
            if (window == 0 || !RegisterRawInputDevices(&mouse, 1, (uint)sizeof(Listening))) Log.Write($"Raw input failed: {Marshal.GetLastPInvokeError()}");
            _thread = GetCurrentThreadId();
            ready.Set();
            while (GetMessage(out var m, 0, 0, 0) > 0)
            {
                if (m.Kind == Input)
                    try { Hear(m.L); }
                    catch (Exception e) { Log.Write($"Raw input: {e}"); }
                // Windows frees the event here.
                DispatchMessage(m);
            }
            mouse = new() { Page = 1, Usage = 2, Flags = remove };
            RegisterRawInputDevices(&mouse, 1, (uint)sizeof(Listening));
            DestroyWindow(window);
        }) { IsBackground = true, Name = "Raw input" };
        _loop.Start();
        ready.Wait();
    }

    void Hear(nint input)
    {
        const uint read = 0x10000003;
        MouseEvent e;
        uint size = (uint)sizeof(MouseEvent);
        if (GetRawInputData(input, read, &e, ref size, (uint)sizeof(Header)) != (uint)sizeof(MouseEvent) || e.Header.Kind != 0) return;
        Interlocked.Increment(ref _heard);
        // Names are asked only for the empty ones, because there are up to a thousand others in a second.
        if (e.Flags != 0 || e.Buttons != 0 || e.X != 0 || e.Y != 0 || e.Header.Device == 0) return;
        string name = NameOf(e.Header.Device);
        foreach (var l in _all)
            if (IsFrom(name, l.Product) && (Containers.Of(name) is not { } from || !Guid.TryParse(l.Plug, out var plug) || from == plug)) l.Happened();
    }

    static string NameOf(nint device)
    {
        const uint name = 0x20000007;
        char* text = stackalloc char[512];
        uint length = 512;
        uint got = GetRawInputDeviceInfo(device, name, text, ref length);
        return got is 0 or uint.MaxValue ? "" : new string(text);
    }

    /// <summary>Names are like \\?\HID#VID_046D&amp;PID_C52B&amp;MI_01&amp;Col01#8&amp;1a2b3c&amp;0&amp;0000#{...}.</summary>
    public static bool IsFrom(string name, int product) => name.Contains($"VID_{LightspeedFinder.Logitech:X4}&PID_{product:X4}", StringComparison.OrdinalIgnoreCase);

    sealed class Ending(Action end) : IDisposable
    {
        Action? _end = end;
        public void Dispose() => Interlocked.Exchange(ref _end, null)?.Invoke();
    }
}
