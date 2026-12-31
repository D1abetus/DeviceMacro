namespace DeviceMacro.Core;

/// <summary>The buttons of a game controller, by their PlayStation names.</summary>
public enum GamepadButton { Cross, Circle, Square, Triangle, L1, R1, L2, R2, L3, R3, Up, Down, Left, Right, Options, Share, Ps, Touchpad,
    // Only on some of the person's own controllers. Macros can't press these.
    L4, R4, L5, R5, Quick, PadLeft, PadRight, CUp, CDown, CLeft, CRight }
public enum GamepadStick { Left, Right }
public enum StickWay { Up, UpRight, Right, DownRight, Down, DownLeft, Left, UpLeft, Center }
/// <summary>What kind of controller Windows and the games see.</summary>
public enum GamepadLook { PlayStation, Xbox }

/// <summary>Where a stick is, from -100 to 100. Right and up are positive.</summary>
public readonly record struct StickSpot(int X, int Y)
{
    /// <summary>A stick moves in a circle, so a slanted way is shorter along both edges.</summary>
    public static StickSpot Of(StickWay way, int percent)
    {
        if (way == StickWay.Center) return default;
        double angle = (int)way * Math.PI / 4, far = Math.Clamp(percent, 0, 100);
        return new((int)Math.Round(Math.Sin(angle) * far), (int)Math.Round(Math.Cos(angle) * far));
    }
}

/// <summary>What on a controller has a depth: the triggers, and each stick one way from its middle. Never change the names, because settings use them.</summary>
public enum GamepadAxis { L2, R2, LeftStickUp, LeftStickDown, LeftStickLeft, LeftStickRight, RightStickUp, RightStickDown, RightStickLeft, RightStickRight }

/// <summary>What the person's own controller holds.</summary>
public sealed record OwnPad(IReadOnlySet<GamepadButton> Down, IReadOnlyDictionary<GamepadAxis, double> Depths);

/// <summary>Everything that is pressed and tilted at one moment.</summary>
/// <param name="Depths">What a pedal holds, from 0 to 1. It is added to what macros do.</param>
public sealed record GamepadState(IReadOnlySet<GamepadButton> Down, StickSpot Left, StickSpot Right, IReadOnlyDictionary<GamepadAxis, double>? Depths = null)
{
    double Depth(GamepadAxis axis) => Depths?.GetValueOrDefault(axis) ?? 0;

    /// <summary>How deep the triggers are, from 0 to 1.</summary>
    public double LeftTrigger => Down.Contains(GamepadButton.L2) ? 1 : Depth(GamepadAxis.L2);
    public double RightTrigger => Down.Contains(GamepadButton.R2) ? 1 : Depth(GamepadAxis.R2);

    /// <summary>Where the sticks are, from -1 to 1. Right and up are positive.</summary>
    public (double X, double Y) LeftStick => Tilted(Left, GamepadAxis.LeftStickRight, GamepadAxis.LeftStickLeft, GamepadAxis.LeftStickUp, GamepadAxis.LeftStickDown);
    public (double X, double Y) RightStick => Tilted(Right, GamepadAxis.RightStickRight, GamepadAxis.RightStickLeft, GamepadAxis.RightStickUp, GamepadAxis.RightStickDown);

    (double, double) Tilted(StickSpot spot, GamepadAxis right, GamepadAxis left, GamepadAxis up, GamepadAxis down) =>
        (Math.Clamp(spot.X / 100.0 + Depth(right) - Depth(left), -1, 1), Math.Clamp(spot.Y / 100.0 + Depth(up) - Depth(down), -1, 1));
}

/// <summary>A controller that Windows sees as plugged in until this is disposed.</summary>
public interface IGamepadLink : IDisposable
{
    void Send(GamepadState state);
}

/// <summary>
/// The game controller that macros press. It is plugged in when a macro first needs it, and stays until the program closes,
/// because games look for controllers only now and then.
/// </summary>
/// <param name="open">Plugs a controller in, or throws an <see cref="InvalidOperationException"/> that says what is missing.</param>
public sealed class Gamepad(Func<GamepadLook, IGamepadLink> open) : IDisposable
{
    readonly Lock _lock = new();
    readonly HashSet<GamepadButton> _down = [];
    StickSpot _left, _right;
    IReadOnlyDictionary<GamepadAxis, double> _depths = new Dictionary<GamepadAxis, double>();
    IGamepadLink? _link;
    long _ready;
    bool _disposed;
    /// <summary>A macro, a pedal or the person has asked for this controller.</summary>
    bool _wanted;
    volatile OwnPad? _own;
    volatile bool _plugging;

    /// <summary>How long Windows and a running game get for noticing a new controller.</summary>
    public int SettleMs { get; init; } = 1500;

    public bool Connected { get { lock (_lock) return _link != null; } }

    /// <summary>A change takes the controller out, and the next use brings in the other kind.</summary>
    public GamepadLook Look
    {
        get;
        set
        {
            lock (_lock)
            {
                if (field == value) return;
                field = value;
                Unplug();
            }
        }
    }

    /// <summary>Plugs the controller in when it is not yet, and waits until games can have noticed it.</summary>
    public async Task Connect(CancellationToken stop = default)
    {
        long left;
        lock (_lock)
        {
            Plug();
            left = _ready - Environment.TickCount64;
        }
        if (left > 0) await Task.Delay((int)left, stop);
    }

    /// <summary>Plugs the controller in when it is not yet, without waiting for games.</summary>
    public void Plug()
    {
        lock (_lock)
        {
            _wanted = true;
            PlugIn();
        }
    }

    /// <summary>Plugs the controller in for <see cref="Follow"/>.</summary>
    public void PlugOwn()
    {
        lock (_lock) PlugIn();
    }

    /// <summary>The person's own controller does not need this one any more. It stays when something else has asked for it.</summary>
    public void ReleaseOwn()
    {
        Follow(null);
        lock (_lock) if (!_wanted) Unplug();
    }

    /// <summary>What the person's own controller holds now, on top of everything else. Never waits for the plugging in.</summary>
    public void Follow(OwnPad? own)
    {
        _own = own;
        // Either this sees that the controller is being plugged in, or that sees what was put here.
        Interlocked.MemoryBarrier();
        if (_plugging) return;
        lock (_lock) Send(false);
    }

    void PlugIn()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_link != null) return;
        _plugging = true;
        try { _link = open(Look); }
        finally
        {
            _plugging = false;
            Interlocked.MemoryBarrier();
        }
        _ready = Environment.TickCount64 + SettleMs;
        // A pedal or a button may be down already.
        if (_depths.Values.Any(d => d > 0) || _own is { } own && (own.Down.Count > 0 || own.Depths.Values.Any(d => d > 0))) Send(false);
    }

    public void Disconnect()
    {
        lock (_lock)
        {
            _wanted = false;
            Unplug();
        }
    }

    void Unplug()
    {
        _down.Clear();
        (_left, _right) = (default, default);
        try { _link?.Dispose(); }
        catch (Exception) { } // The driver may be gone already, and then so is the controller.
        _link = null;
    }

    public void Press(GamepadButton button, bool down)
    {
        lock (_lock)
        {
            if (down) _down.Add(button);
            else if (!_down.Remove(button)) return;
            Send(down);
        }
    }

    public void Tilt(GamepadStick stick, StickSpot to)
    {
        lock (_lock)
        {
            if (stick == GamepadStick.Left) _left = to;
            else _right = to;
            Send(to != default);
        }
    }

    /// <summary>How deep the pedals are now, in place of what they were. Without a controller it is kept for when there is one.</summary>
    public void Hold(IReadOnlyDictionary<GamepadAxis, double> depths)
    {
        lock (_lock)
        {
            _depths = depths;
            Send(false);
        }
    }

    GamepadState Together()
    {
        if (_own is not { } own) return new(_down.ToHashSet(), _left, _right, _depths);
        // The same thing can be held in two places, and the deeper one wins.
        var depths = new Dictionary<GamepadAxis, double>(_depths);
        foreach (var (axis, depth) in own.Depths) depths[axis] = Math.Max(depths.GetValueOrDefault(axis), depth);
        return new(_down.Union(own.Down).ToHashSet(), _left, _right, depths);
    }

    /// <summary>Letting go never fails: without a controller nothing is held.</summary>
    void Send(bool must)
    {
        try
        {
            if (_link == null) { if (must) throw new InvalidOperationException("The game controller is not connected any more."); }
            else _link.Send(Together());
        }
        catch (Exception e)
        {
            Unplug();
            if (must) throw e as InvalidOperationException ?? new InvalidOperationException($"The game controller stopped working: {e.Message}", e);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            Unplug();
        }
    }
}
