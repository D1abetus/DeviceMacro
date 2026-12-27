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

    const uint Extended = 1, KeyUp = 2, Unicode = 4, ScanCode = 8;

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint SendInput(uint count, Input* inputs, int size);

    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static partial uint MapVirtualKey(uint code, uint type);

    static void Send(params Input[] inputs)
    {
        fixed (Input* p = inputs)
        {
            if (SendInput((uint)inputs.Length, p, sizeof(Input)) == inputs.Length) return;
            throw new Win32Exception(Marshal.GetLastPInvokeError(),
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

    public void Click(MouseButton button)
    {
        var (down, up) = button switch { MouseButton.Right => (8u, 16u), MouseButton.Middle => (32u, 64u), _ => (2u, 4u) };
        Send(new Input { U = new() { Mouse = new() { Flags = down } } }, new Input { U = new() { Mouse = new() { Flags = up } } });
    }

    public void Media(MediaAction action)
    {
        ushort vk = action switch
        {
            MediaAction.Mute => 0xAD, MediaAction.VolumeDown => 0xAE, MediaAction.VolumeUp => 0xAF,
            MediaAction.Next => 0xB0, MediaAction.Previous => 0xB1, MediaAction.Stop => 0xB2, _ => 0xB3
        };
        Send(KeyEvent(vk, 0, Extended), KeyEvent(vk, 0, Extended | KeyUp));
    }

    public void Launch(string target, string arguments)
    {
        if (string.IsNullOrWhiteSpace(target)) throw new InvalidOperationException("No program, file or web address is set.");
        string path = Environment.ExpandEnvironmentVariables(target.Trim().Trim('"'));
        var info = new ProcessStartInfo(path, arguments) { UseShellExecute = true };
        if (File.Exists(path)) info.WorkingDirectory = Path.GetDirectoryName(path) ?? "";
        Process.Start(info)?.Dispose();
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
