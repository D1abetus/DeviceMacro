using System.Runtime.InteropServices;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>
/// Sees keys and mouse events before other programs do, through the low level hooks of Windows.
/// They are in place only while something needs them: recording, the ripple light, a step that waits for a key, or playing with blocked input.
/// </summary>
public sealed unsafe partial class InputHooks : IInputWatcher, IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Message { public nint Window; public uint Kind; public nuint W; public nint L; public uint Time; public int X, Y; public uint Private; }
    [StructLayout(LayoutKind.Sequential)]
    struct KeyEvent { public uint Code, Scan, Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct MouseEvent { public int X, Y; public uint Data, Flags, Time; public nuint Extra; }

    [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    private static partial nint SetWindowsHook(int kind, delegate* unmanaged<int, nuint, nint, nint> each, nint module, uint thread);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnhookWindowsHookEx(nint hook);
    [LibraryImport("user32.dll")]
    private static partial nint CallNextHookEx(nint hook, int code, nuint w, nint l);
    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")]
    private static partial int GetMessage(out Message message, nint window, uint first, uint last);
    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")]
    private static partial int PeekMessage(out Message message, nint window, uint first, uint last, uint remove);
    [LibraryImport("user32.dll", EntryPoint = "PostThreadMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostThreadMessage(uint thread, uint kind, nuint w, nint l);
    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();
    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandle(string? name);

    const uint Change = 0x8000, Quit = 0x0012;
    /// <summary>Windows calls a plain function, so there can be only one of these.</summary>
    static InputHooks? _one;

    sealed record Watcher(bool Keys, bool Mouse, Func<SeenInput, bool> Seen);

    readonly Lock _lock = new();
    readonly ManualResetEventSlim _ready = new();
    volatile Watcher[] _watchers = [];
    uint _thread;
    nint _keyHook, _mouseHook;

    public IDisposable Watch(bool keys, bool mouse, Func<SeenInput, bool> seen)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Only Windows lets programs see the keyboard and mouse.");
        var w = new Watcher(keys, mouse, seen);
        lock (_lock)
        {
            if (_thread == 0)
            {
                _one = this;
                // The hooks run on this thread, so nothing slow in the window can hold up the mouse.
                new Thread(Loop) { IsBackground = true, Name = "Input hooks", Priority = ThreadPriority.Highest }.Start();
                _ready.Wait();
            }
            _watchers = [.. _watchers, w];
            PostThreadMessage(_thread, Change, 0, 0);
        }
        return new Ending(() =>
        {
            lock (_lock)
            {
                _watchers = [.. _watchers.Where(x => x != w)];
                PostThreadMessage(_thread, Change, 0, 0);
            }
        });
    }

    sealed class Ending(Action end) : IDisposable
    {
        Action? _end = end;
        public void Dispose() => Interlocked.Exchange(ref _end, null)?.Invoke();
    }

    void Loop()
    {
        const int keyboard = 13, mouse = 14;
        _thread = GetCurrentThreadId();
        PeekMessage(out _, 0, 0, 0, 0);
        _ready.Set();
        nint module = GetModuleHandle(null);
        while (GetMessage(out var m, 0, 0, 0) > 0)
        {
            if (m.Kind != Change) continue;
            var now = _watchers;
            Put(ref _keyHook, now.Any(w => w.Keys), keyboard, &OnKey);
            Put(ref _mouseHook, now.Any(w => w.Mouse), mouse, &OnMouse);
        }
        Put(ref _keyHook, false, keyboard, &OnKey);
        Put(ref _mouseHook, false, mouse, &OnMouse);

        void Put(ref nint hook, bool on, int kind, delegate* unmanaged<int, nuint, nint, nint> each)
        {
            if (on && hook == 0)
            {
                hook = SetWindowsHook(kind, each, module, 0);
                if (hook == 0) Log.Write($"Input hook {kind} failed: {Marshal.GetLastPInvokeError()}");
            }
            else if (!on && hook != 0)
            {
                UnhookWindowsHookEx(hook);
                hook = 0;
            }
        }
    }

    bool Tell(SeenInput e)
    {
        bool keep = false;
        foreach (var w in _watchers)
        {
            if (e.Kind == SeenKind.Key ? !w.Keys : !w.Mouse) continue;
            try { keep |= w.Seen(e); }
            catch (Exception x) { Log.Write($"Input watcher failed: {x}"); }
        }
        return keep;
    }

    static readonly Dictionary<(uint Scan, bool Extended), string> KeysByScan = InputKeys.All.Where(k => k.Vk == 0).GroupBy(k => ((uint)k.Scan, k.Extended)).ToDictionary(g => g.Key, g => g.First().Id);

    /// <summary>The key by its place, so that it is right in every keyboard language.</summary>
    static string? KeyOf(KeyEvent e) => e.Code switch
    {
        0x13 => "Pause", 0x90 => "NumLock", 0xA1 => "ShiftRight", 0x2C => "PrintScreen",
        // AltGr also makes a left Ctrl that nobody pressed. It has a scan code of its own.
        _ when e.Scan == 0x21D => null,
        _ when Media(e.Code) != null => null,
        _ => KeysByScan.GetValueOrDefault((e.Scan & 0xFF, (e.Flags & 1) != 0)) ?? WindowsInput.KeyByCode((int)e.Code)
    };

    static string? Media(uint code) => code switch
    {
        0xAD => "Mute", 0xB0 => "MediaTrackNext", 0xB1 => "MediaTrackPrevious", 0xB2 => "MediaStop", 0xB3 => "MediaPlayPause", _ => null
    };

    [UnmanagedCallersOnly]
    static nint OnKey(int code, nuint w, nint l)
    {
        if (code == 0 && _one is { } one)
        {
            var e = *(KeyEvent*)l;
            const uint madeFlag = 0x10, up = 0x80;
            if (one.Tell(new(SeenKind.Key, KeyOf(e), default, (e.Flags & up) == 0, 0, 0, 0, false, (e.Flags & madeFlag) != 0, e.Extra == WindowsInput.Ours, Environment.TickCount64)
                { Other = e.Scan == 0x21D ? SeenInput.AltGr : Media(e.Code) })) return 1;
        }
        return CallNextHookEx(0, code, w, l);
    }

    [UnmanagedCallersOnly]
    static nint OnMouse(int code, nuint w, nint l)
    {
        if (code == 0 && _one is { } one)
        {
            var e = *(MouseEvent*)l;
            bool made = (e.Flags & 1) != 0, ours = e.Extra == WindowsInput.Ours;
            int high = (short)(e.Data >> 16);
            var side = high == 1 ? MouseButton.Back : MouseButton.Forward;
            (SeenKind Kind, MouseButton Button, bool Down)? what = (uint)w switch
            {
                0x200 => (SeenKind.Move, default, false),
                0x201 => (SeenKind.Button, MouseButton.Left, true), 0x202 => (SeenKind.Button, MouseButton.Left, false),
                0x204 => (SeenKind.Button, MouseButton.Right, true), 0x205 => (SeenKind.Button, MouseButton.Right, false),
                0x207 => (SeenKind.Button, MouseButton.Middle, true), 0x208 => (SeenKind.Button, MouseButton.Middle, false),
                0x20B => (SeenKind.Button, side, true), 0x20C => (SeenKind.Button, side, false),
                0x20A or 0x20E => (SeenKind.Wheel, default, false),
                _ => null
            };
            if (what is var (kind, button, down)
                && one.Tell(new(kind, null, button, down, e.X, e.Y, kind == SeenKind.Wheel ? high : 0, w == 0x20E, made, ours, Environment.TickCount64))) return 1;
        }
        return CallNextHookEx(0, code, w, l);
    }

    public void Dispose()
    {
        _watchers = [];
        if (_thread != 0) PostThreadMessage(_thread, Quit, 0, 0);
    }
}
