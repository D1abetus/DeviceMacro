namespace DeviceMacro.Core;

/// <summary>Plays a macro one step at a time: it is paused before every step, until it is told to do that one or to go on without stopping. Tells where the macro is. Used from many threads.</summary>
public sealed class MacroDebugger
{
    /// <param name="Macro">The id and name of the macro that the step is in, which can be one that the debugged macro runs.</param>
    /// <param name="Index">Which step of that macro, from 0.</param>
    public sealed record Place(string Macro, string Name, int Index, MacroStep Step);

    /// <param name="At">The step that comes next, or that is being done. Null before the first one.</param>
    /// <param name="Doing">That step has begun.</param>
    /// <param name="Before">The step that was done before it.</param>
    /// <param name="Error">Why the macro could not go on, or null.</param>
    /// <param name="Values">The variables before the step that was done last or is being done. They tell what it changed.</param>
    public sealed record Status(Place? At = null, bool Doing = false, Place? Before = null, bool Ended = false, bool Stopped = false, string? Error = null,
        IReadOnlyDictionary<string, string>? Values = null);

    volatile Status _now = new();
    volatile bool _stepping = true;

    public Status Now => _now;
    /// <summary>The steps of the debugged macro that it stops before, by their number in the first list. The person can change them meanwhile. Macros that it runs have their own in their steps.</summary>
    public IReadOnlySet<int> Stops { get => _stops; set => _stops = value; }
    volatile IReadOnlySet<int> _stops = new HashSet<int>();
    /// <summary>It stops before the next step. Off, it goes on until it is paused.</summary>
    public bool Stepping { get => _stepping; internal set => _stepping = value; }
    /// <summary>Raised on the thread of the macro.</summary>
    public event Action? Changed;

    void Set(Status now)
    {
        _now = now;
        Changed?.Invoke();
    }

    /// <summary>Steps that only mark a place do nothing, so there is no reason to stop at them.</summary>
    public static bool StopsAt(MacroStep s) => s.Kind is not (StepKind.Label or StepKind.Comment or StepKind.Else or StepKind.EndIf or StepKind.Group or StepKind.EndGroup);

    internal void Arrive(Place at) => Set(_now with { At = at, Doing = false, Before = _now.At });
    /// <param name="values">The variables before the step.</param>
    internal void Begin(IReadOnlyDictionary<string, string> values) => Set(_now with { Doing = true, Values = values });
    internal void End(bool stopped, string? error) => Set(_now with { Ended = true, Stopped = stopped, Error = error });
}
