using System.Collections.Concurrent;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

sealed class FakeInput : IInputSender
{
    public readonly ConcurrentQueue<string> Log = new();
    public void Key(InputKey key, bool down) => Log.Enqueue((down ? "+" : "-") + key.Id);
    public void Text(string text) => Log.Enqueue("text:" + text);
    public void Mouse(MouseButton button, bool down) => Log.Enqueue((down ? "+" : "-") + button);
    public void MoveMouse(int x, int y) => Log.Enqueue($"move:{x},{y}");
    public void Scroll(int vertical, int horizontal) => Log.Enqueue($"scroll:{vertical},{horizontal}");
    public void Media(MediaAction action) => Log.Enqueue("media:" + action);
    public void Focus(string program, string title) => Log.Enqueue("focus:" + program);
    public void Launch(string target, string arguments) 
    {
        if (target.EndsWith(".exe")) throw new InvalidOperationException("not found: " + target);
        Log.Enqueue("open:" + target);
    }
}

sealed class FakeKeyboard : IKeyboardLink, IKeyboardFinder
{
    public readonly ConcurrentQueue<byte[]> Written = new();
    public int Opens;
    public bool Present { get; set; } = true;
    public bool Disposed;
    /// <summary>When set, the keyboard answers questions about its memory.</summary>
    public FakeMemory? Memory;
    public string Name => "Fake K95";
    public event Action<byte[]>? Report;
    public event Action? Lost;

    public IKeyboardLink? Open(out string reason)
    {
        reason = Present ? "" : "not found";
        if (!Present) return null;
        Opens++;
        return this;
    }
    public void Start() { }
    public void Write(byte[] packet)
    {
        Written.Enqueue(packet);
        if (Memory?.Handle(packet) is { } reply) Report?.Invoke(reply);
    }
    public void Dispose() => Disposed = true;
    public void Unplug() { Present = false; Lost?.Invoke(); }

    /// <summary>Sends a report as Windows delivers it, with a leading zero for the missing report id.</summary>
    public void Hold(params int[] keys)
    {
        var r = new byte[65];
        r[1] = 3;
        foreach (int k in keys) r[2 + k / 8] |= (byte)(1 << (k % 8));
        Report?.Invoke(r);
    }
    public void Raw(byte[] r) => Report?.Invoke(r);
}

static class Wait
{
    public static async Task Until(Func<bool> done, string what)
    {
        for (int i = 0; i < 300; i++)
        {
            if (done()) return;
            await Task.Delay(10);
        }
        Assert.Fail("Timed out waiting for: " + what);
    }
}
