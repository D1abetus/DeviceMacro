using System.Collections.Concurrent;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>An MX Master 4 that answers HID++ questions, over Bluetooth or in the third place of a Bolt receiver.</summary>
sealed class FakeMx(bool receiver = false) : IHidppLink, IMouseFinder
{
    // The features and their places, as listed by a real MX Master 4.
    static readonly Dictionary<int, byte> Features = new() { [0x0005] = 3, [0x1D4B] = 4, [0x1004] = 9, [0x1B04] = 13, [0x19C0] = 12, [0x2111] = 17, [0x2121] = 18, [0x2150] = 19, [0x2201] = 20 };
    static readonly (int Code, bool Divertable)[] Buttons = [(0x50, false), (0x51, false), (0x52, true), (0x53, true), (0x56, true), (0xC3, true), (0xC4, true), (0x1A0, true), (0xD7, true)];

    readonly byte _place = receiver ? (byte)3 : (byte)0xFF;
    public string Name = "MX Master 4";
    public int Model = 0xB042, Kind = 2, NamesRead;
    public bool Plugged = true, Asleep;
    public int Dpi = 1000;
    public byte WheelMode, ThumbInvert;
    public bool ThumbTaken;
    /// <summary>The threshold where the wheel lets go, the force of its notches, and how hard the haptic panel is.</summary>
    public int Threshold = 10, Force = 75, Press = 300;
    public readonly ConcurrentDictionary<int, bool> Taken = new();
    public readonly ConcurrentQueue<string> Calls = new();
    /// <summary>Another way to a mouse, listed before this one.</summary>
    public FakeMx? Before;

    public bool IsReceiver => receiver;
    public bool CablePresent => false;
    public event Action<byte[]>? Report;
    public event Action? Lost;

    public IReadOnlyList<IHidppLink> Open(out string problem)
    {
        problem = "";
        return Plugged ? Before != null ? [Before, this] : [this] : [];
    }

    public void Start() { }
    public void Dispose() { }

    static byte[] Long(byte[] start) => [.. start, .. new byte[20 - start.Length]];

    public void Write(byte[] q)
    {
        if (!Plugged || Asleep && !receiver) throw new IOException("gone");
        if (q[0] == 0x10)
        {
            Assert.True(receiver);
            Report?.Invoke(q[4] == 0x50 + _place ? Long([0x11, 0xFF, 0x83, 0xB5, q[4], (byte)(0x20 | Kind), (byte)Model, (byte)(Model >> 8)]) : [0x10, 0xFF, 0x8F, 0x83, 0xB5, 3, 0]);
            return;
        }
        if (q[1] != _place || Asleep)
        {
            Report?.Invoke([0x10, q[1], 0x8F, q[2], q[3], 9, 0]);
            return;
        }
        var a = q[4..];
        int code = a[0] << 8 | a[1];
        byte[]? r = (q[2], q[3] >> 4) switch
        {
            (0, 0) => [Features.GetValueOrDefault(code)],
            (3, 0) => [(byte)Name.Length],
            (3, 1) => ReadName(a[0]),
            (9, 1) => [45, 4, 0, 0],
            (12, 0) => [1],
            (12, 1) => [0, 1, 1, 44, 2, 0, 0, 100], // can be changed, usually 300, from 100 to 512
            (12, 2) => [(byte)(Press >> 8), (byte)Press],
            (12, 3) when a[0] == 0 => Do($"press {Press = a[1] << 8 | a[2]}"),
            (17, 0) => [1, 10, 75, 60],
            (17, 1) => [2, (byte)Threshold, (byte)Force],
            (17, 2) when a[0] == 2 => Do($"notches {Threshold = a[1]},{Force = a[2]}"),
            (13, 0) => [(byte)Buttons.Length],
            (13, 1) => [(byte)(Buttons[a[0]].Code >> 8), (byte)Buttons[a[0]].Code, 0, 0, Buttons[a[0]].Divertable ? (byte)0x31 : (byte)0x01],
            (13, 2) => [a[0], a[1], Taken.GetValueOrDefault(code) ? (byte)1 : (byte)0],
            (13, 3) when Buttons.Any(b => b.Code == code && b.Divertable) && a[2] is 2 or 3 && a[3] == 0 && a[4] == 0 => Do($"{(Taken[code] = a[2] == 3 ? true : false) switch { true => "take", _ => "leave" }} {code:X}"),
            (18, 0) => [15],
            (18, 1) => [WheelMode],
            (18, 2) => Do($"wheel {WheelMode = a[0]}"),
            (19, 0) => [0, 20, 0, 120, 1],
            (19, 1) => [ThumbTaken ? (byte)1 : (byte)0, ThumbInvert],
            (19, 2) => Do($"thumb {ThumbTaken = a[0] == 1},{ThumbInvert = a[1]}"),
            (20, 1) => [0, 0, 200, 0xE0, 50, 0x1F, 0x40],
            (20, 2) => [0, (byte)(Dpi >> 8), (byte)Dpi, 3, 0xE8],
            (20, 3) => Do($"dpi {Dpi = a[1] << 8 | a[2]}"),
            _ => null
        };
        if (r == null) Calls.Enqueue($"refused {q[2]}/{q[3] >> 4}");
        Report?.Invoke(r == null ? Long([0x11, _place, 0xFF, q[2], q[3], 2]) : Long([0x11, _place, q[2], q[3], .. r]));
    }

    byte[] ReadName(int from)
    {
        if (from == 0) NamesRead++;
        return [.. System.Text.Encoding.ASCII.GetBytes(Name)[from..].Take(16)];
    }

    byte[] Do(string call)
    {
        Calls.Enqueue(call);
        return [];
    }

    /// <summary>The buttons that are down now. Those that nobody has taken go to Windows and are not reported.</summary>
    public void Hold(params int[] codes)
    {
        var data = new byte[8];
        int i = 0;
        foreach (int c in codes.Where(c => Taken.GetValueOrDefault(c))) (data[i++], data[i++]) = ((byte)(c >> 8), (byte)c);
        Report?.Invoke(Long([0x11, _place, 13, 0, .. data]));
    }

    public void Turn(short notches) => Report?.Invoke(Long([0x11, _place, 18, 0, 1, (byte)(notches >> 8), (byte)notches]));
    public void TurnFine(short parts) => Report?.Invoke(Long([0x11, _place, 18, 0, 0x11, (byte)(parts >> 8), (byte)parts]));
    public void TurnThumb(short counts) => Report?.Invoke(Long([0x11, _place, 19, 0, (byte)(counts >> 8), (byte)counts]));

    /// <summary>The power switch: the mouse forgets its setup, and says so when it is back.</summary>
    public void TurnOffAndOn()
    {
        Taken.Clear();
        (WheelMode, ThumbTaken, ThumbInvert, Dpi, Threshold, Force, Press) = (0, false, 0, 1000, 10, 75, 300);
        Report?.Invoke(Long([0x11, _place, 4, 0, 1, 1, 1]));
    }

    public void Unplug()
    {
        Plugged = false;
        Lost?.Invoke();
    }
}
