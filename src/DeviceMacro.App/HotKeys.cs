using System.Runtime.InteropServices;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Shortcuts that work while another program or a game is in front. That program does not get them.</summary>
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

    public enum Use { Voice = 1, Sound, Record, Play, StopAll, Capture }

    const uint HotKey = 0x0312, Quit = 0x0012, Change = 0x8000, NoRepeat = 0x4000;

    readonly ManualResetEventSlim _ready = new();
    readonly Dictionary<Use, long> _wanted = [];
    uint _thread;

    public event Action<Use>? Pressed;
    /// <summary>Another program has the shortcut already.</summary>
    public event Action<Use>? Taken;

    public HotKeys()
    {
        if (!OperatingSystem.IsWindows()) return;
        new Thread(Loop) { IsBackground = true, Name = "Hot keys" }.Start();
        _ready.Wait();
    }

    /// <summary>One key, with Ctrl, Shift, Alt or Win if wanted. Null when Windows can't listen for these keys.</summary>
    public static (uint Modifiers, uint Key)? Parse(IReadOnlyCollection<string> keys)
    {
        uint modifiers = 0, key = 0;
        foreach (string id in keys)
        {
            uint m = id switch { "AltLeft" or "AltRight" => 1, "ControlLeft" or "ControlRight" => 2, "ShiftLeft" or "ShiftRight" => 4, "MetaLeft" or "MetaRight" => 8, _ => 0 };
            modifiers |= m;
            if (m != 0) continue;
            if (key != 0 || WindowsInput.CodeOf(id) is not (> 0 and var code)) return null;
            key = (uint)code;
        }
        return key == 0 ? null : (modifiers, key);
    }

    /// <summary>Null or no keys turns it off.</summary>
    public void Set(Use use, IReadOnlyCollection<string>? keys)
    {
        if (_thread == 0) return;
        long wanted = keys != null && Parse(keys) is var (m, k) ? m << 16 | k : 0;
        if (_wanted.GetValueOrDefault(use) == wanted) return;
        _wanted[use] = wanted;
        PostThreadMessage(_thread, Change, (nuint)use, (nint)wanted);
    }

    /// <summary>Only for tests, where there is no Windows to press it.</summary>
    internal void Press(Use use) => Pressed?.Invoke(use);

    void Loop()
    {
        _thread = GetCurrentThreadId();
        // Makes the queue that messages are posted to.
        PeekMessage(out _, 0, 0, 0, 0);
        _ready.Set();
        // Keys belong to the thread that asked for them, and go away with it.
        while (GetMessage(out var m, 0, 0, 0) > 0)
        {
            var use = (Use)m.W;
            if (m.Kind == HotKey) Pressed?.Invoke(use);
            if (m.Kind != Change) continue;
            UnregisterHotKey(0, (int)use);
            if (m.L != 0 && !RegisterHotKey(0, (int)use, (uint)(m.L >> 16) | NoRepeat, (uint)(m.L & 0xFFFF))) Taken?.Invoke(use);
        }
    }

    public void Dispose()
    {
        if (_thread != 0) PostThreadMessage(_thread, Quit, 0, 0);
    }
}
