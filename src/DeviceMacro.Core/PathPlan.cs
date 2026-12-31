namespace DeviceMacro.Core;

/// <summary>
/// The way that a macro is going to move the mouse, as far as its steps tell it before they are played. Both sides of an IF are in it, and a loop once.
/// Random ways and places are drawn straight to the middle. What is only found on the screen while playing is left out.
/// </summary>
public static class PathPlan
{
    /// <summary>So that macros that run each other many times do not take long.</summary>
    const int MostSteps = 100_000;

    sealed class Walk(IReadOnlyDictionary<string, Macro> library, IDesktop? desktop, (int X, int Y)? start)
    {
        public readonly List<List<PathPoint>> Lines = [];
        readonly HashSet<Macro> _inside = [];
        /// <summary>Where the mouse is, or null when that can't be known.</summary>
        (int X, int Y)? _at = start;
        /// <summary>The window in front, or null when it is not known which one it will be.</summary>
        Area? _front = desktop?.FrontWindow();
        /// <summary>The last line ends where the mouse is.</summary>
        bool _joined;
        int _steps;

        void Go((int X, int Y)? to, bool click = false)
        {
            if (to is var (x, y))
            {
                if (!_joined || Lines.Count == 0) Lines.Add(_at is var (fromX, fromY) ? [new(fromX, fromY)] : []);
                var line = Lines[^1];
                if (click || line.Count == 0 || !MousePath.Near(line[^1], x, y)) line.Add(new(x, y, click));
            }
            (_at, _joined) = (to, to != null);
        }

        void Jump((int X, int Y)? to) => (_at, _joined) = (to, false);

        (int X, int Y)? SpotOf(MacroStep s) => s.InWindow != true ? (s.X ?? 0, s.Y ?? 0) : _front is { } f ? (f.X + (s.X ?? 0), f.Y + (s.Y ?? 0)) : null;

        void Do(MacroStep s)
        {
            switch (s.Kind)
            {
                case StepKind.MouseMove: Go(SpotOf(s)); break;
                case StepKind.Click or StepKind.MouseDown or StepKind.MouseUp:
                    bool click = s.Kind != StepKind.MouseUp;
                    if (s.X != null) Go(SpotOf(s), click);
                    else if (click && _at != null) Go(_at, true);
                    break;
                case StepKind.Scroll when s.X != null: Go(SpotOf(s)); break;
                case StepKind.MousePath: foreach (var p in MouseTrail.Parse(s.Trail)) Go((p.X, p.Y)); break;
                case StepKind.IfPixel when s.MoveThere == true: Go(SpotOf(s)); break;
                case StepKind.FindPixel or StepKind.FindImage or StepKind.FindText or StepKind.IfImage or StepKind.IfText when s.MoveThere == true: Jump(null); break;
                case StepKind.Focus: _front = desktop?.WindowArea(s.Target ?? "", s.Title ?? ""); break;
                case StepKind.Launch or StepKind.Url or StepKind.PlaceWindow or StepKind.CloseWindow or StepKind.WaitWindow or StepKind.Message or StepKind.PowerShell: _front = null; break;
            }
        }

        public void Through(Macro macro)
        {
            // A macro that runs itself goes the same way again.
            if (!_inside.Add(macro)) return;
            var steps = macro.Steps;
            var partner = MacroBlocks.Partners(steps);
            var opener = new Dictionary<int, int>();
            for (int i = 0; i < partner.Length; i++) if (partner[i] > i) opener.TryAdd(partner[i], i);
            // For each IF, where the mouse is when its steps are passed by, and for each ELSE, where the steps before it leave the mouse. Null when they never get there.
            var other = new Dictionary<int, ((int X, int Y)? At, Area? Front)?>();
            bool dead = false;
            for (int i = 0; i < steps.Count && _steps++ < MostSteps; i++)
            {
                var s = steps[i];
                if (dead)
                {
                    // Nothing comes here until a label, or the end of the block that this is in.
                    if (s.Kind != StepKind.Label && !(opener.TryGetValue(i, out int o) && other.ContainsKey(o))) continue;
                    if (s.Kind is StepKind.Label or StepKind.EndRepeat) { dead = false; Jump(null); }
                }
                if (s.IsCondition)
                {
                    other[i] = (_at, _front);
                    Do(s);
                }
                else if (s.Kind == StepKind.Repeat)
                {
                    other[i] = null;
                    if (s.If != null) Do(s.If);
                }
                else if (s.Kind is StepKind.Else or StepKind.EndIf && opener.TryGetValue(i, out int from))
                {
                    var left = other.GetValueOrDefault(from);
                    if (s.Kind == StepKind.Else) other[i] = dead ? null : (_at, _front);
                    if (left is { } l && (s.Kind == StepKind.Else || dead || steps[from].Kind == StepKind.Else))
                    {
                        if (l.At != _at || dead) Jump(l.At);
                        _front = l.Front;
                        dead = false;
                    }
                    else if (left == null && !dead && steps[from].Kind != StepKind.Else) Jump(null);
                }
                else if (s.Kind is StepKind.StopMacro or StepKind.GoToLabel or StepKind.LeaveRepeat) dead = true;
                else if (s.Kind == StepKind.RunMacro)
                {
                    if (library.GetValueOrDefault(s.MacroId ?? "") is { } next) Through(next);
                }
                else Do(s);
            }
            if (dead) Jump(null);
            _inside.Remove(macro);
        }
    }

    /// <summary>The lines that the mouse will draw. There are many when it is not known how it gets from one to the next.</summary>
    public static PathPoint[][] Of(Macro macro, IReadOnlyDictionary<string, Macro> library, IDesktop? desktop, (int X, int Y)? start)
    {
        var walk = new Walk(library, desktop, start);
        walk.Through(macro);
        // A very long way is drawn with fewer corners instead of leaving its end out.
        int nth = walk.Lines.Sum(l => l.Count) / MousePath.Most + 1;
        return [.. walk.Lines.Select(l => l.Where((p, i) => p.Click || i % nth == 0 || i == l.Count - 1).ToArray())];
    }
}
