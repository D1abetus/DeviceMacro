using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Sends keys, text and clicks through the Windows SendInput call.</summary>
public sealed unsafe partial class WindowsInput : IInputSender
{
    [StructLayout(LayoutKind.Sequential)]
    struct MouseInput { public int X, Y; public uint Data, Flags, Time; public nuint Extra; }

    [StructLayout(LayoutKind.Sequential)]
    struct KeyInput { public ushort Vk, Scan; public uint Flags, Time; public nuint Extra; }

    [StructLayout(LayoutKind.Explicit)]
    struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyInput Key;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Input { public uint Type; public InputUnion U; }

    internal const nuint Ours = 0x444D4143;
    const uint Extended = 1, KeyUp = 2, Unicode = 4, ScanCode = 8;

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint SendInput(uint count, Input* inputs, int size);

    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static partial uint MapVirtualKey(uint code, uint type);

    static readonly Dictionary<int, string> KeyCodes = new()
    {
        [0x08] = "Backspace", [0x09] = "Tab", [0x0D] = "Enter", [0x10] = "ShiftLeft", [0x11] = "ControlLeft", [0x12] = "AltLeft", [0x13] = "Pause", [0x14] = "CapsLock",
        [0x1B] = "Escape", [0x20] = "Space", [0x21] = "PageUp", [0x22] = "PageDown", [0x23] = "End", [0x24] = "Home", [0x25] = "ArrowLeft", [0x26] = "ArrowUp",
        [0x27] = "ArrowRight", [0x28] = "ArrowDown", [0x2C] = "PrintScreen", [0x2D] = "Insert", [0x2E] = "Delete", [0x5B] = "MetaLeft", [0x5C] = "MetaRight", [0x5D] = "ContextMenu",
        [0x6A] = "NumPadMultiply", [0x6B] = "NumPadAdd", [0x6D] = "NumPadSubtract", [0x6E] = "NumPadDecimal", [0x6F] = "NumPadDivide", [0x90] = "NumLock", [0x91] = "ScrollLock"
    };

    /// <summary>The key with this Windows key code. Signs are where the person's own keyboard language has them.</summary>
    public static string? KeyByCode(int code)
    {
        if (KeyCodes.TryGetValue(code, out var id)) return id;
        if (code is >= 'A' and <= 'Z') return $"Key{(char)code}";
        if (code is >= '0' and <= '9') return $"Digit{(char)code}";
        if (code is >= 0x60 and <= 0x69) return $"NumPad{code - 0x60}";
        if (code is >= 0x70 and <= 0x87) return $"F{code - 0x6F}";
        if (!OperatingSystem.IsWindows() || MapVirtualKey((uint)code, 0) is not (> 0 and var scan)) return null;
        return InputKeys.All.FirstOrDefault(k => !k.Extended && k.Scan == scan)?.Id;
    }

    static void Send(params Input[] inputs)
    {
        // Marks our own events, so that recording and blocking can tell them from the person's.
        for (int i = 0; i < inputs.Length; i++)
            if (inputs[i].Type == 1) inputs[i].U.Key.Extra = Ours;
            else inputs[i].U.Mouse.Extra = Ours;
        WindowsIdle.Before();
        fixed (Input* p = inputs)
        {
            uint sent = SendInput((uint)inputs.Length, p, sizeof(Input));
            int problem = Marshal.GetLastPInvokeError();
            WindowsIdle.After();
            if (sent == inputs.Length) return;
            throw new Win32Exception(problem,
                "Windows blocked the input. If the window in front runs as administrator, run DeviceMacro as administrator too.");
        }
    }

    static Input KeyEvent(ushort vk, ushort scan, uint flags) =>
        new() { Type = 1, U = new() { Key = new() { Vk = vk, Scan = scan, Flags = flags } } };

    public void Key(InputKey key, bool down)
    {
        uint flags = (key.Extended ? Extended : 0) | (down ? 0 : KeyUp);
        Send(key.Vk != 0 ? KeyEvent(key.Vk, key.Scan, flags) : KeyEvent(0, key.Scan, flags | ScanCode));
    }

    public void Text(string text)
    {
        var events = new List<Input>();
        foreach (char c in text.ReplaceLineEndings("\n"))
        {
            if (c is '\n' or '\t')
            {
                ushort scan = c == '\n' ? (ushort)0x1C : (ushort)0x0F;
                events.Add(KeyEvent(0, scan, ScanCode));
                events.Add(KeyEvent(0, scan, ScanCode | KeyUp));
            }
            else
            {
                events.Add(KeyEvent(0, c, Unicode));
                events.Add(KeyEvent(0, c, Unicode | KeyUp));
            }
        }
        // Small batches, because some programs drop letters from one long burst.
        foreach (var chunk in events.Chunk(20))
        {
            Send(chunk);
            Thread.Sleep(5);
        }
    }

    static Input MouseEvent(uint flags, int x = 0, int y = 0) => new() { U = new() { Mouse = new() { X = x, Y = y, Flags = flags } } };

    public void Mouse(MouseButton button, bool down)
    {
        // Windows has one event for both side buttons, and the data says which: 1 is back, 2 is forward.
        var (flag, data) = button switch
        {
            MouseButton.Right => (8u, 0u), MouseButton.Middle => (32u, 0u),
            MouseButton.Back => (128u, 1u), MouseButton.Forward => (128u, 2u), _ => (2u, 0u)
        };
        var e = MouseEvent(down ? flag : flag * 2);
        e.U.Mouse.Data = data;
        Send(e);
    }

    public void Scroll(int vertical, int horizontal)
    {
        const uint wheel = 0x0800, sideways = 0x1000;
        static Input Turn(uint flags, int by) => new() { U = new() { Mouse = new() { Flags = flags, Data = (uint)by } } };
        if (vertical != 0) Send(Turn(wheel, vertical));
        if (horizontal != 0) Send(Turn(sideways, horizontal));
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetCursorPos(int x, int y);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out ScreenPoint point);
    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int what);

    [StructLayout(LayoutKind.Sequential)]
    struct ScreenPoint { public int X, Y; }

    public void MoveMouse(int x, int y)
    {
        // Programs that watch mouse input only see SendInput. Its scale is coarse, so SetCursorPos then hits the exact pixel.
        const uint move = 1, allScreens = 0x4000, absolute = 0x8000;
        int left = GetSystemMetrics(76), top = GetSystemMetrics(77), width = GetSystemMetrics(78), height = GetSystemMetrics(79);
        int Scaled(int at, int start, int size) => (int)Math.Clamp((at - start) * 65535L / Math.Max(1, size - 1), 0, 65535);
        Send(MouseEvent(move | allScreens | absolute, Scaled(x, left, width), Scaled(y, top, height)));
        SetCursorPos(x, y);
        WindowsIdle.After();
    }

    public static (int X, int Y)? MousePosition() =>
        OperatingSystem.IsWindows() && GetCursorPos(out var p) ? (p.X, p.Y) : null;

    public void Media(MediaAction action)
    {
        ushort vk = action switch
        {
            MediaAction.Mute => 0xAD, MediaAction.VolumeDown => 0xAE, MediaAction.VolumeUp => 0xAF,
            MediaAction.Next => 0xB0, MediaAction.Previous => 0xB1, MediaAction.Stop => 0xB2, _ => 0xB3
        };
        Send(KeyEvent(vk, 0, Extended), KeyEvent(vk, 0, Extended | KeyUp));
    }

    public Func<bool> Launch(string target, string arguments, bool admin = false)
    {
        if (string.IsNullOrWhiteSpace(target)) throw new InvalidOperationException("No program, file or web address is set.");
        string path = Environment.ExpandEnvironmentVariables(target.Trim().Trim('"'));
        var info = new ProcessStartInfo(path, arguments) { UseShellExecute = true };
        if (admin) info.Verb = "runas";
        if (File.Exists(path)) info.WorkingDirectory = Path.GetDirectoryName(path) ?? "";
        var before = Windows.List().Select(w => w.Handle).ToHashSet();
        using var started = Process.Start(info);
        int id = started?.Id ?? 0;
        // Many programs hand over to another process, so any new window counts when the started one has none.
        return () => Windows.List().Any(w => w.ProcessId == id || !before.Contains(w.Handle));
    }

    /// <summary>The Windows key code of a key, or 0.</summary>
    [LibraryImport("user32.dll")]
    private static partial int ToUnicodeEx(uint vk, uint scan, byte* state, char* text, int size, uint flags, nint layout);
    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyExW")]
    private static partial uint MapVirtualKeyEx(uint code, uint type, nint layout);
    [LibraryImport("user32.dll")]
    private static partial nint GetKeyboardLayout(uint thread);
    [LibraryImport("user32.dll")]
    private static partial short GetKeyState(int key);
    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, nint process);

    /// <summary>What a key writes in the program in front, in its keyboard language. Null when it writes nothing by itself, such as an arrow or an accent that waits for its letter.</summary>
    public static string? Letter(string id, bool shift, bool altGr)
    {
        if (!OperatingSystem.IsWindows()) return altGr ? null : KeyLabels.Written(id, shift);
        if (InputKeys.Find(id) is not { } key) return null;
        const byte down = 0x80, on = 1;
        if (id.StartsWith("NumPad") && id.Length == 7 && char.IsAsciiDigit(id[6])) return (GetKeyState(0x90) & 1) != 0 ? id[6..] : null;
        nint layout = GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), 0));
        uint vk = key.Vk != 0 ? key.Vk : MapVirtualKeyEx(key.Scan, 1, layout);
        if (vk == 0) return null;
        byte* state = stackalloc byte[256];
        new Span<byte>(state, 256).Clear();
        if (shift) state[0x10] = down;
        if (altGr) state[0x11] = state[0x12] = down;
        if ((GetKeyState(0x14) & 1) != 0) state[0x14] = on;
        char* text = stackalloc char[8];
        // Without the flag this would take away an accent that the program in front waits for.
        const uint changesNothing = 4;
        int n = ToUnicodeEx(vk, key.Scan, state, text, 8, changesNothing, layout);
        return n > 0 ? new(text, 0, n) : null;
    }

    public static int CodeOf(string id) => Enumerable.Range(1, 254).FirstOrDefault(c => KeyByCode(c) == id);

    /// <summary>A key that nothing uses.</summary>
    internal static void Mask()
    {
        try { Send(KeyEvent(0xE8, 0, 0), KeyEvent(0xE8, 0, 2)); }
        // A window of an administrator is in front. Then the Start menu may open.
        catch (Win32Exception) { }
    }

    internal static void EmptyInput() => Send(new Input());

    public void Focus(string program, string title) => Windows.BringToFront(program, title);

    /// <summary>What is printed on a key in the person's own Windows keyboard language.</summary>
    public static string? LocalLabel(string keyId)
    {
        // The key left of a tall Enter shares its code with the backslash of the American layout.
        if (keyId == "IsoHash") keyId = "Backslash";
        if (!OperatingSystem.IsWindows() || InputKeys.Find(keyId) is not { Extended: false } key) return null;
        uint vk = MapVirtualKey(key.Scan, 1);
        char c = (char)(MapVirtualKey(vk, 2) & 0xFFFF);
        return char.IsControl(c) || char.IsWhiteSpace(c) ? null : c.ToString();
    }
}
