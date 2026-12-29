using System.Collections.Concurrent;
using System.Text.Json.Nodes;

namespace DeviceMacro.Core;

/// <summary>One open connection to another program, which answers each question by its id.</summary>
/// <param name="read">The next message, or null when the other side has closed.</param>
/// <param name="idOf">The id of the question that a message answers, or null when it is something else.</param>
sealed class Wire(Func<Task<JsonObject?>> read, Func<JsonObject, Task> write, Func<JsonObject, string?> idOf, IDisposable link, string closed) : IDisposable
{
    readonly ConcurrentDictionary<string, TaskCompletionSource<JsonObject>> _asked = new();
    volatile bool _closed;

    public bool Open => !_closed;

    /// <summary>Always reads, so that the end of the connection is noticed at once.</summary>
    public void Listen() => Task.Run(async () =>
    {
        try
        {
            while (await read() is { } m)
                if (idOf(m) is { } id && _asked.TryRemove(id, out var asked)) asked.TrySetResult(m);
        }
        catch (Exception) { /* A broken connection is a closed one. */ }
        Dispose();
    });

    public async Task<JsonObject> Ask(string id, JsonObject question, TimeSpan limit, CancellationToken stop)
    {
        var answer = _asked[id] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            if (_closed) throw new InvalidOperationException(closed);
            try { await write(question).WaitAsync(limit, stop); }
            catch (Exception e) when (e is IOException or ObjectDisposedException or System.Net.WebSockets.WebSocketException) { throw new InvalidOperationException(closed); }
            return await answer.Task.WaitAsync(limit, stop);
        }
        finally { _asked.TryRemove(id, out _); }
    }

    public void Dispose()
    {
        _closed = true;
        link.Dispose();
        foreach (var a in _asked.Values) a.TrySetException(new InvalidOperationException(closed));
    }
}
