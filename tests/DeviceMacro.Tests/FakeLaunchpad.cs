using System.Collections.Concurrent;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>A Launchpad that remembers what its lights were set to.</summary>
sealed class FakeLaunchpad : ILaunchpadFinder, ILaunchpadLink
{
    public LaunchpadModel Model { get; init; } = LaunchpadModel.All[1];
    public bool Present { get; set; } = true;
    public string Problem = "";
    public int Opens, Disposals;
    public readonly ConcurrentQueue<byte[]> Sent = new();
    public readonly ConcurrentDictionary<int, (byte R, byte G, byte B)> Lights = new();
    public event Action<byte, byte, byte>? Message;

    public ILaunchpadLink? Open(out string problem)
    {
        problem = Problem;
        if (!Present || Problem.Length > 0) return null;
        Opens++;
        return this;
    }

    public void Start() { }
    public void Dispose() => Disposals++;

    public void Send(byte[] m)
    {
        if (!Present) throw new IOException("gone");
        Sent.Enqueue(m);
        Remember(m);
        if (m.Length > 8 && m[6] == 3)
            for (int i = 7; i + 4 < m.Length; i += 5) Lights[m[i + 1]] = (m[i + 2], m[i + 3], m[i + 4]);
    }

    // The memory, as far as is known of a real one.
    public readonly Dictionary<byte, byte[]> Memory = [];
    readonly ConcurrentQueue<byte[]> _answers = new();
    public bool Silent, Forgets;
    byte _open = 4;

    void Remember(byte[] m)
    {
        if (m.Length < 8 || m[0] != 0xF0) return;
        byte[] start = m[..6];
        if (m[6] == 0 && m.Length == 9) _open = m[7];
        else if (m[6] == 0) _answers.Enqueue([.. start, 0, _open, 0xF7]);
        else if (m[6] == 0x20 && m[8] == 0x45)
        {
            if (!Forgets) Memory[_open] = m;
            _answers.Enqueue([.. start, 0x20, 0, 0x15, 0, 0xF7]);
        }
        else if (m[6] == 0x20 && !Silent && Memory.TryGetValue(m[10] == 0x7F ? _open : m[10], out var held)) _answers.Enqueue(Told(held, _open));
    }

    /// <summary>A real one leaves out the zeros at the end of each record.</summary>
    static byte[] Told(byte[] held, byte layout)
    {
        var all = new List<byte>([.. held[..8], 0x10, 0x40, layout]);
        int at = 13 + held[12];
        at += 2 + held[at + 1];
        all.AddRange(held[11..at]);
        for (int i = 0; i < 72; i++)
        {
            int n = held[at] - 0x40;
            var record = held[(at + 2)..(at + 2 + n)].AsSpan().TrimEnd((byte)0).ToArray();
            all.AddRange([(byte)(0x40 + record.Length), (byte)i, .. record]);
            at += 2 + n;
        }
        return [.. all, .. held[at..]];
    }

    public byte[]? Receive(int milliseconds)
    {
        if (_answers.TryDequeue(out var m)) return m;
        Thread.Sleep(Math.Min(milliseconds, 10));
        return null;
    }

    static byte Number(int x, int y) => (byte)((9 - y) * 10 + x + 1);
    public (byte R, byte G, byte B) Light(int x, int y) => Lights.GetValueOrDefault(Number(x, y));
    public void Raw(byte status, byte number, byte value) => Message?.Invoke(status, number, value);
    public void Down(int x, int y) => Message?.Invoke((byte)(y == 0 || x == 8 ? 0xB0 : 0x90), Number(x, y), 100);
    public void Up(int x, int y) => Message?.Invoke((byte)(y == 0 || x == 8 ? 0xB0 : 0x90), Number(x, y), 0);
}

sealed class FakeSounds : ISoundPlayer
{
    public readonly ConcurrentQueue<string> Log = new();
    /// <summary>Sounds play until they are stopped or this is set to false.</summary>
    public bool Long;
    TaskCompletionSource _over = new();
    public Task Play(string file, int volume, CancellationToken stop = default, PauseGate? pause = null, string? only = null, SoundShape? shape = null)
    {
        Output = only;
        if (shape != null) Log.Enqueue($"{shape}");
        if (pause != null) pause.Changed += () => Log.Enqueue(pause.On ? "paused" : "goes on");
        Log.Enqueue($"{file} {volume}");
        if (!Long) return Task.CompletedTask;
        var over = _over = new(TaskCreationOptions.RunContinuationsAsynchronously);
        stop.Register(() => { Log.Enqueue("one stopped"); over.TrySetResult(); });
        return over.Task;
    }
    public string? Output;
    public Task Preview(string file, string? output = null, CancellationToken stop = default)
    {
        return Play(file, 100, stop, only: output);
    }
    public void End() => _over.TrySetResult();
    public void Stop()
    {
        Log.Enqueue("stop");
        End();
    }
}
