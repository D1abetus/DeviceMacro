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

    public enum Use { Voice = 1, Sound, Record, Play, StopAll, Capture, RecordPause, PlayPause, OnlyRecord, OnlyPlay, OnlyStop, OnlyPause, Step, ClipRecordPause, ClipRecordStop, ClipPlayPause, ClipPlayStop, ClipRecord, ClipPlay, ClipStop, ClipPause, ScreenPart, ScreenAll, ScreenScroll, ClipSaveLast, Wheel, AutoClick }

    const uint HotKey = 0x0312, Quit = 0x0012, Change = 0x8000, Settled = 0x8001, NoRepeat = 0x4000;

    readonly ManualResetEventSlim _ready = new();
    readonly Dictionary<int, long> _wanted = [];
    /// <summary>The shortcuts of macros have the numbers from this on. A number is not used again for another macro, because a press can still be on its way.</summary>
    const int FirstMacro = 100;
    readonly List<string> _macros = [];
    uint _thread;

    public event Action<Use>? Pressed;
    /// <summary>The key of VoiceMacro's shortcut came up. Ctrl and the like may come up before it.</summary>
    public event Action<Use>? Released;
    /// <summary>Another program has the shortcut already.</summary>
    public event Action<Use>? Taken;
    /// <summary>The same two for the shortcut of a macro, by the macro's id.</summary>
    public event Action<string>? MacroPressed, MacroTaken;

    /// <summary>Takes those that Windows does not give. Null when the keyboard can't be watched.</summary>
    readonly WinKeys? _fromWindows;

    public HotKeys(IInputWatcher? watcher = null)
    {
        _fromWindows = watcher == null ? null : new(watcher, id => Tell(id, Pressed, MacroPressed));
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
        Set((int)use, Code(keys));
    }

    static long Code(IReadOnlyCollection<string>? keys) => keys != null && Parse(keys) is var (m, k) ? (long)m << 16 | k : 0;

    void Set(int id, long wanted)
    {
        if (_thread == 0 || _wanted.GetValueOrDefault(id) == wanted) return;
        _wanted[id] = wanted;
        PostThreadMessage(_thread, Change, (nuint)id, (nint)wanted);
    }

    /// <summary>The shortcuts of macros, by the macro's id. Those that are not here are let go.</summary>
    /// <param name="others">Sets the other shortcuts. Done in between, so that a key can move from a macro to them and back.</param>
    public void SetMacros(IReadOnlyDictionary<string, List<string>> keys, Action others)
    {
        int IdOf(string macro)
        {
            int at;
            lock (_macros)
            {
                at = _macros.IndexOf(macro);
                if (at < 0)
                {
                    at = _macros.Count;
                    _macros.Add(macro);
                }
            }
            return FirstMacro + at;
        }
        string[] known;
        lock (_macros) known = [.. _macros];
        foreach (string id in known)
            if (IdOf(id) is var n && _wanted.GetValueOrDefault(n) != Code(keys.GetValueOrDefault(id))) Set(n, 0);
        others();
        foreach (var (id, k) in keys) Set(IdOf(id), Code(k));
    }

    /// <summary>True while Ctrl, Shift, Alt or Win is down. What a macro types then would become something else.</summary>
    internal static Func<bool> ModifiersDown { get; set; } = () => OperatingSystem.IsWindows() && new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C }.Any(k => GetAsyncKeyState(k) < 0);

    /// <summary>Whether all of these keys are down now.</summary>
    internal static Func<IReadOnlyCollection<string>, bool> AreDown { get; set; } = keys => OperatingSystem.IsWindows() && keys.All(k =>
        (k switch { "ControlLeft" or "ControlRight" => 0x11, "ShiftLeft" or "ShiftRight" => 0x10, "AltLeft" or "AltRight" => 0x12, _ => WindowsInput.CodeOf(k) }) is > 0 and var code && GetAsyncKeyState(code) < 0);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    readonly ManualResetEventSlim _settled = new();

    /// <summary>Only for tests: waits until Windows has been told of every change so far.</summary>
    internal bool WaitForChanges()
    {
        _settled.Reset();
        return PostThreadMessage(_thread, Settled, 0, 0) && _settled.Wait(5000);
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
            int id = (int)m.W;
            if (m.Kind == HotKey)
            {
                Tell(id, Pressed, MacroPressed);
                if (id == (int)Use.Voice) _ = WaitForRelease(Use.Voice, (int)(m.L >> 16) & 0xFFFF);
            }
            if (m.Kind == Settled) _settled.Set();
            if (m.Kind != Change) continue;
            UnregisterHotKey(0, id);
            _fromWindows?.Set(id, null);
            var (held, key) = ((uint)(m.L >> 16), (uint)(m.L & 0xFFFF));
            if (m.L == 0 || RegisterHotKey(0, id, held | NoRepeat, key)) continue;
            if (_fromWindows != null && (held & 8) != 0) _fromWindows.Set(id, (held, key));
            else Tell(id, Taken, MacroTaken);
        }
    }

    /// <summary>Windows tells only when a shortcut is pressed, so the key is looked at until it is up.</summary>
    async Task WaitForRelease(Use use, int key)
    {
        while (GetAsyncKeyState(key) < 0) await Task.Delay(15).ConfigureAwait(false);
        Released?.Invoke(use);
    }

    void Tell(int id, Action<Use>? use, Action<string>? macro)
    {
        if (id < FirstMacro)
        {
            use?.Invoke((Use)id);
            return;
        }
        string? which;
        lock (_macros) which = _macros.ElementAtOrDefault(id - FirstMacro);
        if (which != null) macro?.Invoke(which);
    }

    public void Dispose()
    {
        _fromWindows?.Dispose();
        if (_thread != 0) PostThreadMessage(_thread, Quit, 0, 0);
    }
}
