namespace DeviceMacro.Core;

/// <param name="Lines">The lines that the mouse will draw. There are many when it is not known how it gets from one to the next.</param>
/// <param name="Areas">Where random movements can go: polygons that all turn the same way, so that they can be filled as one.</param>
public sealed record PathAhead(PathPoint[][] Lines, PathPoint[][] Areas)
{
    public static readonly PathAhead None = new([], []);
}

/// <summary>
/// The way that a macro is going to move the mouse, as far as its steps tell it before they are played. Both sides of an IF are in it, and a loop once.
/// Lines go straight to the middle of random places, and areas tell how far from them the mouse can go. What is only found on the screen while playing is left out.
/// </summary>
public static class PathPlan
{
    /// <summary>So that macros that run each other many times do not take long.</summary>
    const int MostSteps = 100_000;

    sealed class Walk(IReadOnlyDictionary<string, Macro> library, IDesktop? desktop, (int X, int Y)? start)
    {
        public readonly List<List<PathPoint>> Lines = [];
        public readonly List<PathPoint[]> Areas = [];
        readonly HashSet<Macro> _inside = [];
        /// <summary>Where the mouse is, or null when that can't be known.</summary>
        (int X, int Y)? _at = start;
        /// <summary>How many pixels to each side the mouse can be from there.</summary>
        int _off;
        /// <summary>The window in front, or null when it is not known which one it will be.</summary>
        Area? _front = desktop?.FrontWindow();
        /// <summary>The last line ends where the mouse is.</summary>
        bool _joined;
        int _steps;

        void Go((int X, int Y)? to, bool click = false, int off = 0, int wander = 0)
        {
            if (to is var (x, y))
            {
                Areas.AddRange(Around(_at, _off, (x, y), off, wander));
                if (!_joined || Lines.Count == 0) Lines.Add(_at is var (fromX, fromY) ? [new(fromX, fromY)] : []);
                var line = Lines[^1];
                if (click || line.Count == 0 || !MousePath.Near(line[^1], x, y)) line.Add(new(x, y, click));
            }
            (_at, _joined, _off) = (to, to != null, off);
        }

        void Jump((int X, int Y)? to) => (_at, _joined, _off) = (to, false, 0);

        (int X, int Y)? SpotOf(MacroStep s) => StepNumbers.Any(s, StepNumbers.X, StepNumbers.Y) ? null : s.InWindow != true ? (s.X ?? 0, s.Y ?? 0) : _front is { } f ? (f.X + (s.X ?? 0), f.Y + (s.Y ?? 0)) : null;

        void Do(MacroStep s)
        {
            int off = Math.Clamp(s.RandomPixels ?? 0, 0, 1000), wander = Math.Clamp(s.Wander ?? 0, 0, 100);
            switch (s.Kind)
            {
                case StepKind.MouseMove: Go(SpotOf(s), false, off, wander); break;
                case StepKind.MouseDrag:
                    Go(SpotOf(s), true, off, wander);
                    Go(SpotOf(MacroRunner.EndOfDrag(s)), false, 0, wander);
                    break;
                case StepKind.Click or StepKind.MouseDown or StepKind.MouseUp:
                    bool click = s.Kind != StepKind.MouseUp;
                    if (s.X != null) Go(SpotOf(s), click, off, wander);
                    else if (click && _at != null) Go(_at, true, _off);
                    break;
                case StepKind.Scroll when s.X != null: Go(SpotOf(s), false, off, wander); break;
                case StepKind.MousePath: foreach (var p in MouseTrail.Parse(s.Trail)) Go((p.X, p.Y)); break;
                case StepKind.IfPixel when s.MoveThere == true: Go(SpotOf(s), false, 0, wander); break;
                case StepKind.FindPixel or StepKind.FindImage or StepKind.WaitImage or StepKind.WaitObject or StepKind.FindText or StepKind.ScanCode or StepKind.FindObject or StepKind.IfImage or StepKind.IfText or StepKind.IfCode or StepKind.IfObject when s.MoveThere == true: Jump(null); break;
                // The person has the mouse meanwhile.
                case StepKind.ReadText or StepKind.ReadCode or StepKind.ScanObjects or StepKind.Screenshot or StepKind.RecordScreen when s.Area == SearchArea.Drawn: Jump(null); break;
                case StepKind.Ask or StepKind.Choose or StepKind.IfAsk or StepKind.IfVoice: Jump(null); break;
                case StepKind.Focus: _front = desktop?.WindowArea(s.Target ?? "", s.Title ?? ""); break;
                case StepKind.Launch or StepKind.Url or StepKind.PlaceWindow or StepKind.ChangeWindow or StepKind.CloseWindow or StepKind.WaitWindow or StepKind.Message or StepKind.PowerShell or StepKind.Office or StepKind.VirtualDesktop or StepKind.Print: _front = null; break;
            }
        }

        public void Through(Macro macro)
        {
            // A macro that runs itself goes the same way again.
            if (!_inside.Add(macro)) return;
            var played = macro.AsPlayed();
            Through(played.Steps);
            foreach (var b in played.Reached())
            {
                // Nobody knows where the other branches have left the mouse.
                Jump(null);
                Through(b.Steps);
            }
            if (macro.Branches != null) Jump(null);
            _inside.Remove(macro);
        }

        void Through(List<MacroStep> steps)
        {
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
                    if (s is { If: { } first, Until: not true }) Do(first);
                }
                else if (s.Kind == StepKind.EndRepeat)
                {
                    if (opener.TryGetValue(i, out int loop) && steps[loop] is { If: { } last, Until: true }) Do(last);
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
                else if (s.Kind is StepKind.StopMacro or StepKind.GoToLabel or StepKind.LeaveRepeat || s is { Kind: StepKind.StopBranch, Branch: null }) dead = true;
                else if (s.Kind == StepKind.RunMacro)
                {
                    if (library.GetValueOrDefault(s.MacroId ?? "") is { } next) Through(next);
                }
                else Do(s);
            }
            if (dead) Jump(null);
        }
    }

    /// <summary>The smallest area without dents around the points.</summary>
    static PathPoint[] Hull(List<PathPoint> points)
    {
        List<PathPoint> sorted = [.. points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y)], hull = [];
        if (sorted.Count < 3) return [.. sorted];
        void Side(IEnumerable<PathPoint> way)
        {
            int start = hull.Count;
            foreach (var p in way)
            {
                while (hull.Count >= start + 2 && hull[^2] is var a && hull[^1] is var b && (long)(b.X - a.X) * (p.Y - a.Y) - (long)(b.Y - a.Y) * (p.X - a.X) <= 0) hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }
            hull.RemoveAt(hull.Count - 1);
        }
        Side(sorted);
        Side(Enumerable.Reverse(sorted));
        return [.. hull];
    }

    /// <summary>The areas that a movement stays in: a square of random places at its end, and the way there from anywhere in the square where it begins.</summary>
    static IEnumerable<PathPoint[]> Around((int X, int Y)? from, int fromOff, (int X, int Y) to, int toOff, int wander)
    {
        if (from is var (x, y) && (fromOff > 0 || toOff > 0 || wander > 0) && (x, y) != to)
        {
            // A movement is a line between the two random spots, bent to the side by up to "bend" times its length. Each part of it is somewhere in a
            // box around the middle line, that is moved to both sides.
            double dx = to.X - x, dy = to.Y - y;
            const int parts = 16;
            List<PathPoint> before = [];
            for (int i = 0; i <= parts; i++)
            {
                double t = (double)i / parts, u = 1 - t, along = 0.9 * u * u * t + 2.1 * u * t * t + t * t * t, bend = 3 * u * t * MouseTrail.MostBend(1, wander);
                double box = fromOff * (1 - along) + toOff * along + bend * (fromOff + toOff);
                List<PathPoint> now = [];
                foreach (int side in (int[])[-1, 1])
                    foreach (int right in (int[])[-1, 1])
                        foreach (int lower in (int[])[-1, 1])
                            now.Add(new((int)Math.Round(x + dx * along - side * bend * dy + right * box), (int)Math.Round(y + dy * along + side * bend * dx + lower * box)));
                if (i > 0) yield return Hull([.. before, .. now]);
                before = now;
            }
            yield break;
        }
        if (toOff > 0) yield return [new(to.X - toOff, to.Y - toOff), new(to.X + toOff, to.Y - toOff), new(to.X + toOff, to.Y + toOff), new(to.X - toOff, to.Y + toOff)];
    }

    public static PathAhead Of(Macro macro, IReadOnlyDictionary<string, Macro> library, IDesktop? desktop, (int X, int Y)? start)
    {
        var walk = new Walk(library, desktop, start);
        walk.Through(macro);
        // A very long way is drawn with fewer corners instead of leaving its end out.
        int nth = walk.Lines.Sum(l => l.Count) / MousePath.Most + 1;
        return new([.. walk.Lines.Select(l => l.Where((p, i) => p.Click || i % nth == 0 || i == l.Count - 1).ToArray())], [.. walk.Areas]);
    }
}
