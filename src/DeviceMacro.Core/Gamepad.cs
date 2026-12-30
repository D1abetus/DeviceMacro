namespace DeviceMacro.Core;

/// <summary>The buttons of a game controller, by their PlayStation names.</summary>
public enum GamepadButton { Cross, Circle, Square, Triangle, L1, R1, L2, R2, L3, R3, Up, Down, Left, Right, Options, Share, Ps, Touchpad,
    // Only on some of the person's own controllers. Macros can't press these.
    L4, R4, L5, R5, Quick, PadLeft, PadRight }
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

/// <summary>Everything that is pressed and tilted at one moment.</summary>
public sealed record GamepadState(IReadOnlySet<GamepadButton> Down, StickSpot Left, StickSpot Right);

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
    IGamepadLink? _link;
    long _ready;
    bool _disposed;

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
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_link == null)
            {
                _link = open(Look);
                _ready = Environment.TickCount64 + SettleMs;
            }
            left = _ready - Environment.TickCount64;
        }
        if (left > 0) await Task.Delay((int)left, stop);
    }

    public void Disconnect()
    {
        lock (_lock) Unplug();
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

    /// <summary>Letting go never fails: without a controller nothing is held.</summary>
    void Send(bool must)
    {
        try
        {
            if (_link == null) { if (must) throw new InvalidOperationException("The game controller is not connected any more."); }
            else _link.Send(new(_down.ToHashSet(), _left, _right));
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
