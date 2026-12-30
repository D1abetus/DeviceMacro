using System.Collections.Concurrent;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>Any device behind a Logitech receiver or on its cable, made of a list of features and their answers.</summary>
sealed class FakeLogi(string name, int model, byte place = 1, bool receiver = true, int product = 0) : IHidppLink, IMouseFinder
{
    public delegate byte[]? Answer(int function, byte[] arguments);
    readonly List<(int Feature, Answer Answer)> _features = [];
    readonly Dictionary<(byte Place, int Feature), byte[]> _registers = [];
    public readonly ConcurrentQueue<string> Calls = new();
    public bool Asleep, Plugged = true, Cable = !receiver;
    public int Model = model;
    /// <summary>An old mouse that says yes to reporting its extra buttons but does not do it.</summary>
    public bool NoExtraButtons;
    /// <summary>Everything the app writes to a receiver itself.</summary>
    public Action<byte[]>? OnReceiver;
    /// <summary>Another receiver or cable that is listed before this one.</summary>
    public FakeLogi? Before;

    /// <summary>The number that no other device has, and whether its receiver knows it too.</summary>
    public string? Unit, Serial;
    public string Plug { get; init; } = "";

    byte Place => receiver ? place : (byte)0xFF;
    public bool IsReceiver => receiver;
    public int Product => product;
    public bool CablePresent => Cable;
    public event Action<byte[]>? Report;
    public event Action? Lost;

    public FakeLogi With(int feature, Answer answer)
    {
        _features.Add((feature, answer));
        return this;
    }

    public FakeLogi Register(byte register, params byte[] value)
    {
        _registers[(Place, register)] = value;
        return this;
    }

    public byte[] RegisterNow(byte register) => _registers[(Place, register)];

    public IReadOnlyList<IHidppLink> Open(out string problem)
    {
        problem = "";
        return Plugged ? Before != null ? [Before, this] : [this] : [];
    }

    public void Start() { }
    public void Dispose() { }
    public void Unplug()
    {
        Plugged = false;
        Lost?.Invoke();
    }

    public byte[] Do(string call)
    {
        Calls.Enqueue(call);
        return [];
    }

    static byte[] Long(byte[] r) => [.. r, .. new byte[Math.Max(0, 20 - r.Length)]];
    public void Send(params byte[] report) => Report?.Invoke(report[0] == 0x10 ? report : Long(report));

    /// <summary>Something that a feature reports by itself.</summary>
    public void Tell(int feature, params byte[] data) => Send([0x11, Place, (byte)(1 + _features.FindIndex(f => f.Feature == feature)), 0, .. data]);

    public void Write(byte[] q)
    {
        if (!Plugged) throw new IOException("gone");
        if (q[0] == 0x10 && q[1] == 0xFF)
        {
            if (q[2] == 0x83 && q[4] == 0x30 + place - 1 && Serial != null) Send([0x11, 0xFF, 0x83, 0xB5, q[4], .. Convert.FromHexString(Serial)]);
            else if (q[2] == 0x83) Send(q[4] == 0x20 + place - 1 && Model != 0 ? [0x11, 0xFF, 0x83, 0xB5, q[4], 0, 0, (byte)(Model >> 8), (byte)Model] : [0x10, 0xFF, 0x8F, 0x83, 0xB5, 3, 0]);
            else OnReceiver?.Invoke(q);
            return;
        }
        if (q[1] != Place || Asleep)
        {
            Send(0x10, q[1], 0x8F, q[2], q[3], 9, 0);
            return;
        }
        if (q[0] == 0x10)
        {
            if (!_registers.ContainsKey((q[1], q[3]))) Send(0x10, q[1], 0x8F, q[2], q[3], 2, 0);
            else if (q[2] == 0x81) Send([0x10, q[1], 0x81, q[3], .. _registers[(q[1], q[3])]]);
            else
            {
                _registers[(q[1], q[3])] = q[4..7];
                if (q[3] == 0 && NoExtraButtons) _registers[(q[1], q[3])][0] &= 0xF7;
                Do($"register {q[3]:X2} {Convert.ToHexString(q[4..7])}");
                Send(0x10, q[1], 0x80, q[3], 0, 0, 0);
            }
            return;
        }
        var a = q[4..];
        byte[]? r;
        if (_features.Count == 0) r = null;
        else if (q[2] == 0) r = [(byte)(1 + _features.FindIndex(f => f.Feature == (a[0] << 8 | a[1])))];
        else if (_features[q[2] - 1] is { Feature: 0x0005 }) r = q[3] >> 4 == 0 ? [(byte)name.Length] : [.. System.Text.Encoding.ASCII.GetBytes(name)[a[0]..].Take(16)];
        else r = _features[q[2] - 1].Answer(q[3] >> 4, a);
        if (r == null) Do($"refused {(_features.Count == 0 || q[2] == 0 ? 0 : _features[q[2] - 1].Feature):X4}/{q[3] >> 4}");
        Send(r == null ? [0x11, q[1], 0xFF, q[2], q[3], 2] : [0x11, q[1], q[2], q[3], .. r]);
    }

    /// <summary>The older kind of lights: one zone that can be static, breathing or cycling, but has no effect for darkness.</summary>
    public FakeLogi WithLights(bool readable = true) => With(0x8070, (f, a) => f switch
    {
        0 => [1, 0, 0, 0, readable ? (byte)1 : (byte)0],
        1 => [0, 0, 2, 3, 1],
        2 => [0, a[1], 0, new byte[] { 1, 3, 10 }[a[1]]],
        3 => Do("light " + Convert.ToHexString(a[..13])),
        8 => Do($"control {a[0]}"),
        14 => [0, 1, .. new byte[10]],
        _ => null
    });

    /// <summary>A gaming mouse with a stored profile that has these buttons, eight digits for each.</summary>
    public static FakeLogi Mouse(string name, int model, string buttons, byte place = 1, bool receiver = true, int product = 0, string plug = "")
    {
        var profile = new byte[256];
        (profile[3], profile[4], profile[5], profile[6]) = (0x90, 1, 0x20, 3); // 400 and 800
        Convert.FromHexString(buttons).CopyTo(profile, 32);
        FakeLogi m = new(name, model, place, receiver, product) { Plug = plug };
        int dpi = 400;
        m.With(0x0005, (_, _) => null).With(0x0003, (_, _) => m.Unit == null ? [1] : [1, .. Convert.FromHexString(m.Unit)]);
        return m
            .With(0x8100, (f, a) => f switch { 0 => [1, 1, 1, 5, 1, (byte)(buttons.Length / 8), 16, 1, 0], 1 => m.Do($"mode {a[0]}"), 4 => [0, 1], 5 => profile[(a[2] << 8 | a[3])..][..16], _ => null })
            .With(0x8110, (f, a) => f switch { 1 => m.Do("spy"), 2 => m.Do("spy off"), 4 => m.Do("map " + string.Join(",", a[..(buttons.Length / 8)])), _ => null })
            .With(0x2201, (f, a) => f switch { 1 => [0, 0, 100, 0xE0, 50, 0x2E, 0xE0], 2 => [0, (byte)(dpi >> 8), (byte)dpi], 3 => m.Do($"dpi {dpi = a[1] << 8 | a[2]}"), _ => null });
    }

    public void Buttons(int bits) => Tell(0x8110, (byte)(bits >> 8), (byte)bits);
}
