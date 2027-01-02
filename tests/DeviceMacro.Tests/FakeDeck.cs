using System.Collections.Concurrent;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>A Stream Deck that puts the images it gets back together.</summary>
sealed class FakeDeck(int product = 0x0080) : IDeckFinder, IDeckLink
{
    public DeckModel Model { get; } = DeckModel.Find(product)!;
    public bool Present { get; set; } = true;
    public string Problem = "";
    public readonly ConcurrentQueue<byte[]> Features = new();
    public readonly ConcurrentDictionary<int, byte[]> Images = new();
    public byte[]? Window;
    public int ImageCount;
    readonly List<byte> _parts = [];
    readonly bool[] _keys = new bool[40];
    public event Action<byte[]>? Report;

    public IDeckLink? Open(out string problem)
    {
        problem = Problem;
        return Present && Problem.Length == 0 ? this : null;
    }

    public void Start() { }
    public void Dispose() { }
    public void SetFeature(byte[] m) => Features.Enqueue(m);

    public void Write(byte[] m)
    {
        if (!Present) throw new IOException("gone");
        if (Model.IsDock)
        {
            Dock(m);
            return;
        }
        Assert.Equal(Model.Kind == DeckModel.Family.Original ? 8191 : 1024, m.Length);
        Assert.Equal(2, m[0]);
        if (Model.IsBitmap)
        {
            _parts.AddRange(m.AsSpan(16));
            if (m[4] == 0) return;
            (Images[Raw(m[5] - 1)], ImageCount) = ([.. _parts], ImageCount + 1);
            _parts.Clear();
            return;
        }
        bool screen = m[1] == 0x0C;
        if (screen) Assert.Equal((0, 0, Model.WindowWidth, Model.WindowHeight), (m[2] | m[3] << 8, m[4] | m[5] << 8, m[6] | m[7] << 8, m[8] | m[9] << 8));
        _parts.AddRange(screen ? m.AsSpan(16, m[13] | m[14] << 8) : m.AsSpan(8, m[4] | m[5] << 8));
        if (m[screen ? 10 : 3] == 0) return;
        if (m[1] == 7) (Images[m[2]], ImageCount) = ([.. _parts], ImageCount + 1);
        else Window = [.. _parts];
        _parts.Clear();
    }

    public readonly ConcurrentQueue<string> Commands = new();
    int _left, _key;

    /// <summary>A Stream Dock: commands, and images that follow the command that tells their size.</summary>
    void Dock(byte[] m)
    {
        Assert.Equal((513, 0), (m.Length, m[0]));
        if (_left > 0)
        {
            _parts.AddRange(m.AsSpan(1, Math.Min(512, _left)));
            if ((_left -= 512) > 0) return;
            (Images[_key], ImageCount) = ([.. _parts], ImageCount + 1);
            _parts.Clear();
            return;
        }
        Assert.Equal("CRT\0\0", System.Text.Encoding.ASCII.GetString(m, 1, 5));
        string name = System.Text.Encoding.ASCII.GetString(m, 6, 3);
        if (name == "BAT") (_left, _key) = (m[11] << 8 | m[12], m[13]);
        else Commands.Enqueue($"{name} {m[11]} {m[12]}");
    }

    /// <summary>Presses a key of a Stream Dock by its own number.</summary>
    public void DockKey(byte number) => Send([0, .. "ACK"u8, 0, 0, .. "OK"u8, 0, 0, number, 1]);

    void Send(params byte[] start)
    {
        Array.Resize(ref start, 512);
        Report?.Invoke(start);
    }

    /// <summary>The first model counts each row from the right.</summary>
    int Raw(int key) => Model.Kind == DeckModel.Family.Original ? key / 5 * 5 + 4 - key % 5 : key;

    public void Key(int key, bool down)
    {
        _keys[Model.IsBitmap ? Raw(key) : key] = down;
        if (Model.IsBitmap) Send([1, .. _keys.Select(k => k ? (byte)1 : (byte)0)]);
        else Send([1, 0, (byte)(Model.KeyCount + Model.TouchKeys), 0, .. _keys.Select(k => k ? (byte)1 : (byte)0)]);
    }

    public void Dial(int dial, bool down) => Send([1, 3, 5, 0, 0, .. Enumerable.Range(0, 6).Select(i => i == dial && down ? (byte)1 : (byte)0)]);
    public void Turn(int dial, sbyte notches) => Send([1, 3, 5, 0, 1, .. Enumerable.Range(0, 6).Select(i => i == dial ? (byte)notches : (byte)0)]);
    public void Touch(int x, bool hold = false) => Send(1, 2, 10, 0, hold ? (byte)2 : (byte)1, 0, (byte)x, (byte)(x >> 8), 50, 0);
    public void Swipe(int from, int to) => Send(1, 2, 14, 0, 3, 0, (byte)from, (byte)(from >> 8), 50, 0, (byte)to, (byte)(to >> 8), 50, 0);
}
