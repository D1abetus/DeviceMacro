namespace DeviceMacro.Core;

/// <summary>The step that a list of a macro does now.</summary>
/// <param name="Step">From 0.</param>
/// <param name="Round">Which round of the innermost REPEAT around it this is, or 0 when there is none.</param>
/// <param name="Rounds">-1 is without an end, or not known.</param>
/// <param name="First">The line of that REPEAT, and Last is its end.</param>
public sealed record PlayPlace(int Step, int Round = 0, int Rounds = -1, int First = 0, int Last = 0);

/// <summary>Tells a macro and its sounds to stand still, and later to go on from there. Used from many threads.</summary>
public sealed class PauseGate
{
    readonly Lock _lock = new();
    TaskCompletionSource _pausing = New(), _going = Done();
    volatile bool _on;

    static TaskCompletionSource New() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    static TaskCompletionSource Done()
    {
        var t = New();
        t.SetResult();
        return t;
    }

    public bool On => _on;
    /// <summary>What the macro does just now, when the person has to know it, such as that they can speak. Null otherwise.</summary>
    public volatile string? Doing;
    /// <summary>A dictation listens, and this ends it at once with what has been said. Null otherwise.</summary>
    public volatile Action? FinishSpeaking;
    /// <summary>Where each list of the macro's own steps is now, by the number of the list. 0 is the first one.</summary>
    public readonly System.Collections.Concurrent.ConcurrentDictionary<int, PlayPlace> Places = [];
    /// <summary>It was turned on or off. Raised on the thread that did it.</summary>
    public event Action? Changed;
    /// <summary>Ready while it is on.</summary>
    public Task Pausing { get { lock (_lock) return _pausing.Task; } }
    /// <summary>Ready while it is off.</summary>
    public Task Going { get { lock (_lock) return _going.Task; } }

    /// <summary>False when it was so already.</summary>
    public bool Set(bool on)
    {
        TaskCompletionSource done;
        lock (_lock)
        {
            if (_on == on) return false;
            _on = on;
            if (on) (done, _going) = (_pausing, New());
            else (done, _pausing) = (_going, New());
        }
        done.SetResult();
        Changed?.Invoke();
        return true;
    }
}
