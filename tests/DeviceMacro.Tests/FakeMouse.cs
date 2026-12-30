using System.Collections.Concurrent;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>A G502 X PLUS that answers HID++ questions, on its cable or behind a receiver.</summary>
sealed class FakeMouse(bool receiver = true) : IHidppLink, IMouseFinder
{
    // The features and their places, as listed by a real G502 X PLUS.
    static readonly Dictionary<int, byte> Features = new() { [0x0005] = 3, [0x1004] = 6, [0x1D4B] = 4, [0x2201] = 7, [0x2121] = 8, [0x8100] = 11, [0x8110] = 12, [0x8060] = 13, [0x8071] = 14 };
    const string Name = "G502 X PLUS";

    public static readonly byte[] Factory = MakeProfile("8001000180010002800100048001000880010010900700009004000090030000900A00009001000090020000");

    readonly byte _place = receiver ? (byte)1 : (byte)0xFF;
    public byte[] Stored = Factory;
    public byte Mode = 1, WheelMode;
    public byte[] Map = [];
    /// <summary>The report rate and light functions, which not every mouse has.</summary>
    public bool Full, Forgetful;
    public int RateNow = 1;
    public byte[] Battery = [77, 4, 0, 0];
    readonly List<byte> _written = [];
    public bool Spying, Plugged = true, Asleep, Cable = !receiver;
    public int Dpi = 1600, Model = 0x4099;
    public readonly ConcurrentQueue<string> Calls = new();

    public bool IsReceiver => receiver;
    public bool CablePresent => Cable;
    public event Action<byte[]>? Report;
    public event Action? Lost;

    static byte[] MakeProfile(string buttons)
    {
        var p = new byte[255];
        p[1] = 1;
        p[2] = 0;
        int[] dpi = [400, 1600, 3200, 0, 0];
        for (int i = 0; i < 5; i++) (p[3 + i * 2], p[4 + i * 2]) = ((byte)dpi[i], (byte)(dpi[i] >> 8));
        Convert.FromHexString(buttons).CopyTo(p, 32);
        p[0] = 1;
        ushort crc = MouseProfile.Checksum(p.AsSpan(..^2));
        (p[^2], p[^1]) = ((byte)(crc >> 8), (byte)crc);
        return p;
    }

    public IReadOnlyList<IHidppLink> Open(out string problem)
    {
        problem = "";
        return Plugged ? [this] : [];
    }

    public void Start() { }
    public void Dispose() { }

    public void Write(byte[] q)
    {
        if (!Plugged) throw new IOException("gone");
        if (q[0] == 0x10)
        {
            Assert.Equal(7, q.Length);
            Report?.Invoke(q[4] == 0x20 ? Long([0x11, 0xFF, 0x83, 0xB5, 0x20, 0, 0, (byte)(Model >> 8), (byte)Model]) : [0x10, 0xFF, 0x8F, 0x83, 0xB5, 3, 0]);
            return;
        }
        Assert.Equal(20, q.Length);
        if (q[1] != _place || Asleep)
        {
            Report?.Invoke([0x10, q[1], 0x8F, q[2], q[3], 9, 0]);
            return;
        }
        var a = q[4..];
        byte[]? r = (q[2], q[3] >> 4) switch
        {
            (0, 0) => [Features.GetValueOrDefault(a[0] << 8 | a[1]) is var f && (Full || f < 13) ? f : (byte)0],
            (3, 0) => [(byte)Name.Length],
            (3, 1) => System.Text.Encoding.ASCII.GetBytes(Name)[a[0]..],
            (6, 1) => Battery,
            (7, 1) => [0, 0, 100, 0xE0, 50, 0x64, 0],
            (7, 2) => [0, (byte)(Dpi >> 8), (byte)Dpi],
            (7, 3) => Do($"dpi {Dpi = a[1] << 8 | a[2]}"),
            (8, 1) => [WheelMode],
            (8, 2) => Do($"wheel {WheelMode = a[0]}"),
            (11, 0) => [1, 5, 1, 5, 1, 11, 16, 0, 255],
            (11, 1) => Do($"mode {Mode = a[0]}"),
            (11, 4) => [0, 1],
            (11, 5) => Read(a),
            (11, 6) when Full => Begin(a),
            (11, 7) when Full => Take(a),
            (11, 8) when Full => End(),
            (13, 0) => [0b10001011],
            (13, 1) => [(byte)RateNow],
            (13, 2) => Do($"rate {RateNow = a[0]}"),
            // One group of lights with four effects.
            (14, 0) when a[0] == 0xFF => [0xFF, 0xFF, 1],
            (14, 0) when a[1] == 0xFF => [0, 0xFF, 0, 0, 4],
            (14, 0) => [a[0], a[1], 0, new byte[] { 0, 1, 3, 10 }[a[1]]],
            (14, 1) => Do("light " + string.Join(",", a[..13])),
            (14, 5) => Do($"control {a[1]},{a[2]}"),
            (12, 1) => Do($"spy {Spying = true}"),
            (12, 2) => Do($"spy {Spying = false}"),
            (12, 4) => Do("map " + string.Join(",", (Map = a[..11]).Select(b => b))),
            _ => null
        };
        // Anything unexpected, above all a write to its memory, is refused and noted.
        if (r == null) Calls.Enqueue($"refused {q[2]}/{q[3] >> 4}");
        Report?.Invoke(r == null ? Long([0x11, _place, 0xFF, q[2], q[3], 2]) : Long([0x11, _place, q[2], q[3], .. r]));
    }

    byte[] Do(string call)
    {
        Calls.Enqueue(call);
        return [];
    }

    byte[] Begin(byte[] a)
    {
        _written.Clear();
        return Do($"write {a[0] << 8 | a[1]} {a[4] << 8 | a[5]}");
    }

    byte[] Take(byte[] a)
    {
        _written.AddRange(a[..16]);
        return [];
    }

    byte[] End()
    {
        // A mouse that loses a byte once.
        var p = _written.Take(255).ToArray();
        if (Forgetful) p[40] ^= 1;
        Forgetful = false;
        Stored = p;
        return Do("written");
    }

    byte[]? Read(byte[] a)
    {
        int at = a[2] << 8 | a[3];
        return at + 16 > 255 ? null : (a[0] == 1 ? Factory : Stored)[at..(at + 16)];
    }

    static byte[] Long(byte[] r) => [.. r, .. new byte[Math.Max(0, 20 - r.Length)]];

    /// <summary>Holds these buttons, by number, and lets go of the others.</summary>
    public void Hold(params int[] buttons)
    {
        int bits = buttons.Sum(b => 1 << b);
        Report?.Invoke(Long([0x11, _place, 12, 0, (byte)(bits >> 8), (byte)bits]));
    }

    /// <summary>The report that the mouse sends by itself when its charge changes.</summary>
    public void Charge(params byte[] now)
    {
        Battery = now;
        Report?.Invoke(Long([0x11, _place, 6, 0, .. now]));
    }

    public void Turn(short notches) => Report?.Invoke(Long([0x11, _place, 8, 0, 1, (byte)(notches >> 8), (byte)notches]));

    /// <summary>The power switch: the mouse forgets its setup, and says so when it is back.</summary>
    public void TurnOffAndOn()
    {
        (Mode, WheelMode, Spying, Map) = (1, 0, false, []);
        Report?.Invoke(Long([0x11, _place, 4, 0, 1, 1, 1]));
    }

    public void Unplug()
    {
        Plugged = false;
        Lost?.Invoke();
    }

    public static byte[] WithButton(int number, string bytes)
    {
        var p = Factory.ToArray();
        Convert.FromHexString(bytes).CopyTo(p, 32 + number * 4);
        return p;
    }
}
