using System.Runtime.InteropServices;

namespace DeviceMacro.App;

/// <summary>Keys that work while another program or a game is in front. That program does not get them.</summary>
public sealed partial class HotKeys : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Message { public nint Window; public uint Kind; public nuint W; public nint L; public uint Time; public int X, Y; public uint Private; }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(nint window, int id);
    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")]
    private static partial int GetMessage(out Message message, nint window, uint first, uint last);
    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")]
    private static partial int PeekMessage(out Message message, nint window, uint first, uint last, uint remove);
    [LibraryImport("user32.dll", EntryPoint = "PostThreadMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostThreadMessage(uint thread, uint kind, nuint w, nint l);
    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    public const int F7 = 0x76, F8 = 0x77;
    const uint HotKey = 0x0312, Quit = 0x0012, Change = 0x8000, NoRepeat = 0x4000;

    readonly ManualResetEventSlim _ready = new();
    readonly Dictionary<int, bool> _wanted = [];
    uint _thread;

    public event Action<int>? Pressed;
    /// <summary>Another program has the key already.</summary>
    public event Action<int>? Taken;

    public HotKeys()
    {
        if (!OperatingSystem.IsWindows()) return;
        new Thread(Loop) { IsBackground = true, Name = "Hot keys" }.Start();
        _ready.Wait();
    }

    public void Set(int key, bool on)
    {
        if (_thread == 0 || _wanted.GetValueOrDefault(key) == on) return;
        _wanted[key] = on;
        PostThreadMessage(_thread, Change, (nuint)key, on ? 1 : 0);
    }

    void Loop()
    {
        _thread = GetCurrentThreadId();
        // Makes the queue that messages are posted to.
        PeekMessage(out _, 0, 0, 0, 0);
        _ready.Set();
        // Keys belong to the thread that asked for them, and go away with it.
        while (GetMessage(out var m, 0, 0, 0) > 0)
        {
            int key = (int)m.W;
            if (m.Kind == HotKey) Pressed?.Invoke(key);
            else if (m.Kind == Change && m.L == 0) UnregisterHotKey(0, key);
            else if (m.Kind == Change && !RegisterHotKey(0, key, NoRepeat, (uint)key)) Taken?.Invoke(key);
        }
    }

    public void Dispose()
    {
        if (_thread != 0) PostThreadMessage(_thread, Quit, 0, 0);
    }
}
