namespace DeviceMacro.Core;

/// <summary>A place where a macro has had the mouse.</summary>
/// <param name="Click">A mouse button went down there.</param>
public readonly record struct PathPoint(int X, int Y, bool Click = false);

/// <summary>The way that a macro has moved the mouse in its latest round. Written by the macro and read by the window that draws it.</summary>
public sealed class MousePath
{
    /// <summary>A round that never ends keeps only the end of its way.</summary>
    internal const int Most = 10_000;
    /// <summary>Movements shorter than this many pixels can't be told apart on the screen.</summary>
    const int Step = 3;

    readonly Lock _lock = new();
    readonly List<PathPoint> _points = [];
    (int X, int Y)? _start;
    bool _begins;
    PathAhead _ahead = PathAhead.None;
    int _version;

    /// <summary>Changes whenever the way does.</summary>
    public int Version => Volatile.Read(ref _version);
    public PathPoint[] Points { get { lock (_lock) return [.. _points]; } }
    /// <summary>The whole way that this round is going to take, as far as it can be known, see <see cref="PathPlan"/>.</summary>
    public PathAhead Ahead { get { lock (_lock) return _ahead; } }

    internal static bool Near(PathPoint p, int x, int y) => Math.Abs(p.X - x) + Math.Abs(p.Y - y) < Step;

    /// <summary>A new round begins. The way of the one before stays until the mouse is used, so that short rounds do not flicker.</summary>
    internal void Begin((int X, int Y)? mouse, PathAhead ahead)
    {
        lock (_lock)
        {
            (_start, _begins, _ahead) = (mouse, true, ahead);
            _version++;
        }
    }

    internal void Add(PathPoint p)
    {
        lock (_lock)
        {
            if (_begins)
            {
                _begins = false;
                _points.Clear();
                if (_start is var (x, y)) _points.Add(new(x, y));
            }
            if (!p.Click && _points.Count > 0 && Near(_points[^1], p.X, p.Y)) return;
            if (_points.Count >= Most) _points.RemoveRange(0, Most / 10);
            _points.Add(p);
            _version++;
        }
    }
}

/// <summary>Sends everything on and writes down where the mouse goes and clicks.</summary>
sealed class PathSender(IInputSender to, MousePath path, IDesktop? desktop) : IInputSender
{
    (int X, int Y)? _last;

    public void MoveMouse(int x, int y)
    {
        to.MoveMouse(x, y);
        _last = (x, y);
        path.Add(new(x, y));
    }

    public void Mouse(MouseButton button, bool down)
    {
        to.Mouse(button, down);
        // The person can have moved the mouse meanwhile.
        if (down && (desktop?.MousePosition() ?? _last) is var (x, y)) path.Add(new(x, y, true));
    }

    public void Key(InputKey key, bool down) => to.Key(key, down);
    public void Text(string text) => to.Text(text);
    public void Scroll(int vertical, int horizontal) => to.Scroll(vertical, horizontal);
    public void Media(MediaAction action) => to.Media(action);
    public Func<bool> Launch(string target, string arguments, bool admin = false) => to.Launch(target, arguments, admin);
    public void Focus(string program, string title) => to.Focus(program, title);
}
