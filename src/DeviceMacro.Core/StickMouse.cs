namespace DeviceMacro.Core;

/// <summary>The sticks of a game controller as a mouse: one moves the pointer and the other scrolls.</summary>
public sealed record StickMouse
{
    public bool On { get; set; }
    /// <summary>The right stick moves the pointer, and the left one scrolls.</summary>
    public bool RightMoves { get; set; }
    /// <summary>From 1 to 100.</summary>
    public int Speed { get; set; } = 50;
    /// <summary>How fast it scrolls, from 1 to 100.</summary>
    public int Scroll { get; set; } = 50;

    internal void Repair() => (Speed, Scroll) = (Math.Clamp(Speed, 1, 100), Math.Clamp(Scroll, 1, 100));
}

public sealed partial class Profile
{
    public StickMouse? StickMouse { get; set; }
}

/// <summary>Moves the mouse for as long as a stick is tilted.</summary>
sealed class StickMover(MacroPlayer player) : IDisposable
{
    /// <summary>Sticks rarely rest exactly in the middle.</summary>
    internal const double Dead = 0.16;
    const int EveryMs = 8, FastestPixels = 3200, FastestNotches = 40, LeastScroll = 40;

    readonly Lock _lock = new();
    StickMouse? _use;
    PadMotion _now;
    Timer? _timer;
    double _x, _y, _up, _right;
    long _last;

    public void Use(StickMouse? use)
    {
        lock (_lock)
        {
            _use = use is { On: true } ? use : null;
            Turn();
        }
    }

    public void Move(PadMotion now)
    {
        lock (_lock)
        {
            _now = now;
            Turn();
        }
    }

    static bool Tilted(double x, double y) => x * x + y * y > Dead * Dead;

    /// <summary>The timer runs only while there is something to move.</summary>
    void Turn()
    {
        bool on = _use != null && (Tilted(_now.LeftX, _now.LeftY) || Tilted(_now.RightX, _now.RightY));
        if (on == (_timer != null)) return;
        _timer?.Dispose();
        _timer = null;
        (_x, _y, _up, _right) = (0, 0, 0, 0);
        if (!on) return;
        _last = System.Diagnostics.Stopwatch.GetTimestamp();
        _timer = new(_ => Go(), null, 0, EveryMs);
    }

    /// <summary>Gentle near the middle, and fast only at the edge.</summary>
    internal static (double X, double Y) Curve(double x, double y)
    {
        double tilt = Math.Sqrt(x * x + y * y);
        if (tilt <= Dead) return (0, 0);
        double part = Math.Min(1, (tilt - Dead) / (1 - Dead)), speed = part * part / tilt;
        return (x * speed, y * speed);
    }

    void Go()
    {
        int dx, dy, up, right;
        lock (_lock)
        {
            if (_timer == null || _use is not { } use) return;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            // A computer that was busy does not make the pointer jump.
            double time = Math.Min(0.05, System.Diagnostics.Stopwatch.GetElapsedTime(_last, now).TotalSeconds);
            _last = now;
            var left = Curve(_now.LeftX, _now.LeftY);
            var other = Curve(_now.RightX, _now.RightY);
            var (move, scroll) = use.RightMoves ? (other, left) : (left, other);
            double pixels = FastestPixels * use.Speed / 100.0 * time, notches = 120 * FastestNotches * use.Scroll / 100.0 * time;
            (_x, _y) = (_x + move.X * pixels, _y - move.Y * pixels);
            (_right, _up) = (_right + scroll.X * notches, _up + scroll.Y * notches);
            (dx, dy) = ((int)_x, (int)_y);
            (_x, _y) = (_x - dx, _y - dy);
            static int Whole(ref double left)
            {
                int whole = (int)(left / LeastScroll) * LeastScroll;
                left -= whole;
                return whole;
            }
            (up, right) = (Whole(ref _up), Whole(ref _right));
        }
        try
        {
            if ((dx, dy) != (0, 0) && player.Desktop?.MousePosition() is var (x, y)) player.Sender.MoveMouse(x + dx, y + dy);
            if ((up, right) != (0, 0)) player.Sender.Scroll(up, right);
        }
        // Windows takes no input on the lock screen.
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    public void Dispose() => Use(null);
}
