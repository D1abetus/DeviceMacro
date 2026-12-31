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
        if (m.Length > 8 && m[6] == 3)
            for (int i = 7; i + 4 < m.Length; i += 5) Lights[m[i + 1]] = (m[i + 2], m[i + 3], m[i + 4]);
    }

    static byte Number(int x, int y) => (byte)((9 - y) * 10 + x + 1);
    public (byte R, byte G, byte B) Light(int x, int y) => Lights.GetValueOrDefault(Number(x, y));
    public void Down(int x, int y) => Message?.Invoke((byte)(y == 0 || x == 8 ? 0xB0 : 0x90), Number(x, y), 100);
    public void Up(int x, int y) => Message?.Invoke((byte)(y == 0 || x == 8 ? 0xB0 : 0x90), Number(x, y), 0);
}

sealed class FakeSounds : ISoundPlayer
{
    public readonly ConcurrentQueue<string> Log = new();
    /// <summary>Sounds play until they are stopped or this is set to false.</summary>
    public bool Long;
    TaskCompletionSource _over = new();
    public Task Play(string file, int volume, CancellationToken stop = default, PauseGate? pause = null)
    {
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
        Output = output;
        return Play(file, 100, stop);
    }
    public void End() => _over.TrySetResult();
    public void Stop()
    {
        Log.Enqueue("stop");
        End();
    }
}
