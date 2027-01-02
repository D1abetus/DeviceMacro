namespace DeviceMacro.Core;

/// <summary>Where a line leaves a box. Round and Done are for REPEAT, Jump for a step that goes somewhere else, and Fail for the label that a step goes to when it does not succeed.</summary>
public enum BlockPort { Next, Yes, No, Round, Done, Jump, Fail }

/// <param name="Step">The number of the step from 0, or <see cref="MacroMap.Start"/>.</param>
/// <param name="Moved">The person has chosen the place.</param>
public readonly record struct BlockBox(int Step, int X, int Y, bool Moved);

/// <param name="Back">Goes back to the REPEAT that it came from, and ends at the side of the box.</param>
public sealed record BlockLine(int From, BlockPort Port, int To, bool Back, IReadOnlyList<(int X, int Y)> Points);

/// <summary>
/// A macro as boxes that are joined with lines. ELSE, END IF and END REPEAT have no box, because the lines tell the same.
/// The box of a group has the steps inside it after it, as if it was a step of its own, and a closed group is only that box.
/// Boxes get their places by themselves, one under the other, with the NO side of an IF on the right. Those that the person has moved stay where they are, and the others make room for them.
/// </summary>
public sealed class MacroMap
{
    public const int Start = -1, Width = 200, Height = 120, Grid = 20;
    /// <summary>From the top of a box to the next one.</summary>
    public const int Pitch = 180;
    /// <summary>From the left side of a box to the one on its right.</summary>
    public const int Column = 280;
    const int Side = 20, Lane = 20, Above = 30, Farthest = 1_000_000;

    /// <summary>A step with the steps inside it. Its sides and bottom have room for the lines that go around it.</summary>
    sealed class Part
    {
        public int Step, End;
        public bool Loop;
        /// <summary>What is under the box: the YES side of an IF or the inside of a REPEAT. Null for other steps.</summary>
        public List<Part>? Down;
        public List<Part> Right = [];
        public int ColumnOfRight;
        public int L, R, B, InnerB;
    }

    readonly IReadOnlyList<MacroStep> _steps;
    readonly int[] _partners;
    readonly Dictionary<int, BlockBox> _boxes = [];
    readonly List<BlockLine> _lines = [];
    readonly List<(int X, int Y)> _moved = [];

    readonly List<(int Start, int End)> _groups = [];

    /// <summary>The groups that have an end, by their first and last step. Those inside a closed one are left out.</summary>
    public IReadOnlyList<(int Start, int End)> Groups => _groups;
    /// <summary>The closed group that hides a step, or the step itself.</summary>
    public int Shown(int step) => _groups.Where(g => g.Start < step && step < g.End && _steps[g.Start].IsFolded).Select(g => (int?)g.Start).FirstOrDefault() ?? step;
    public IReadOnlyCollection<BlockBox> Boxes => _boxes.Values;
    public IReadOnlyList<BlockLine> Lines => _lines;
    public BlockBox? Find(int step) => _boxes.TryGetValue(step, out var b) ? b : null;
    /// <summary>The edges of everything. The left and top ones are below zero when boxes were moved there.</summary>
    public (int Left, int Top, int Right, int Bottom) Edges { get; }

    /// <param name="start">The place of the first box, when the person has moved it.</param>
    /// <param name="held">The places of all boxes, by step, while some of them are being dragged.</param>
    public MacroMap(IReadOnlyList<MacroStep> steps, IReadOnlyList<int>? start = null, IReadOnlyDictionary<int, (int X, int Y)>? held = null)
    {
        (_steps, _partners) = (steps, MacroBlocks.Partners(steps));
        var parts = Parse(0, steps.Count);
        foreach (var at in steps.Select(s => s.BlockAt).Prepend(start)) if (Place(at) is { } p) _moved.Add(p);
        var (left, _) = Measure(parts);
        int x = Math.Max(100, 40 - left);
        Put(Start, start, x, 40);
        Arrange(parts, x, 40 + Pitch);
        if (held != null) foreach (var (step, at) in held) if (_boxes.TryGetValue(step, out var b)) _boxes[step] = b with { X = at.X, Y = at.Y };
        Surround(parts);
        int first = parts.Count > 0 ? parts[0].Step : -2;
        if (first >= 0) Join(Start, BlockPort.Next, new(first, null), 0);
        Link(parts, null, null);
        Edges = (_boxes.Values.Min(b => b.X), _boxes.Values.Min(b => b.Y), _boxes.Values.Max(b => b.X) + Width, _boxes.Values.Max(b => b.Y) + Height);
        foreach (var (px, py) in _lines.SelectMany(l => l.Points)) Edges = (Math.Min(Edges.Left, px), Math.Min(Edges.Top, py), Math.Max(Edges.Right, px), Math.Max(Edges.Bottom, py));
    }

    /// <summary>A place from the settings, or null when it is not one.</summary>
    static (int X, int Y)? Place(IReadOnlyList<int>? at) => at is [var x, var y] ? Snap(x, y) : null;
    public static (int X, int Y) Snap(double x, double y)
    {
        static int Near(double v) => (int)Math.Round(Math.Clamp(v, -Farthest, Farthest) / Grid) * Grid;
        return (Near(x), Near(y));
    }

    List<Part> Parse(int from, int to)
    {
        var parts = new List<Part>();
        for (int i = from; i < to; i++)
        {
            int end = MacroBlocks.EndOf(_steps, _partners, i);
            if (_steps[i].Kind == StepKind.EndGroup) continue;
            if (_steps[i].Kind == StepKind.Group)
            {
                if (end >= 0) _groups.Add((i, end));
                bool closed = end >= 0 && _steps[i].IsFolded;
                parts.Add(new() { Step = i, End = closed ? end : i });
                if (closed) i = end;
                continue;
            }
            var p = new Part { Step = i, End = end < 0 ? i : end, Loop = end >= 0 && _steps[i].Kind == StepKind.Repeat };
            if (end >= 0)
            {
                int middle = _partners[i];
                p.Down = Parse(i + 1, middle);
                if (middle < end) p.Right = Parse(middle + 1, end);
            }
            parts.Add(p);
            i = p.End;
        }
        return parts;
    }

    // --- the places --------------------------------------------------------------------

    /// <summary>How far the parts reach to the left and right from the left side of their column.</summary>
    static (int L, int R) Measure(List<Part> parts)
    {
        int l = -Side, r = Width + Side;
        foreach (var p in parts)
        {
            if (p.Down == null) continue;
            var (dl, dr) = Measure(p.Down);
            if (p.Loop) (dl, dr) = (dl - Lane, dr + Lane);
            else if (p.Right.Count == 0) dr += Lane;
            else
            {
                var (rl, rr) = Measure(p.Right);
                p.ColumnOfRight = dr + 2 * Lane - rl;
                dr = p.ColumnOfRight + rr;
            }
            (l, r) = (Math.Min(l, dl), Math.Max(r, dr));
        }
        return (l, r);
    }

    /// <summary>The answer is where the next box goes.</summary>
    int Arrange(List<Part> parts, int x, int y)
    {
        foreach (var p in parts)
        {
            y = Put(p.Step, _steps[p.Step].BlockAt, x, y) + Pitch;
            if (p.Down == null) continue;
            int right = Arrange(p.Right, x + p.ColumnOfRight, y);
            y = Math.Max(right, Arrange(p.Down, x, y));
            if (p.Loop) y += Lane;
        }
        return y;
    }

    /// <summary>A moved box leaves its usual place empty, so that the others do not jump.</summary>
    int Put(int step, IReadOnlyList<int>? at, int x, int y)
    {
        if (Place(at) is var (mx, my))
        {
            _boxes[step] = new(step, mx, my, true);
            return y;
        }
        // Each one that is in the way can push the box down to the next, so all of them are looked at again.
        while (_moved.Where(m => Math.Abs(m.X - x) < Width + Grid && Math.Abs(m.Y - y) < Height + Grid).Select(m => (int?)m.Y).Max() is { } in_way) y = in_way + Pitch;
        _boxes[step] = new(step, x, y, false);
        return y;
    }

    // --- the lines ---------------------------------------------------------------------

    /// <summary>Counts the sides of every part from where the boxes really are.</summary>
    void Surround(List<Part> parts)
    {
        foreach (var p in parts)
        {
            var b = _boxes[p.Step];
            (p.L, p.R, p.B) = (b.X - Side, b.X + Width + Side, b.Y + Pitch);
            if (p.Down == null) continue;
            Surround(p.Down);
            Surround(p.Right);
            foreach (var c in p.Down.Concat(p.Right)) (p.L, p.R, p.B) = (Math.Min(p.L, c.L), Math.Max(p.R, c.R), Math.Max(p.B, c.B));
            p.InnerB = p.B;
            if (p.Loop) (p.L, p.R, p.B) = (p.L - Lane, p.R + Lane, p.B + Lane);
            else if (p.Right.Count == 0) p.R += Lane;
        }
    }

    /// <param name="Loop">The line goes back to this REPEAT.</param>
    sealed record Target(int Step, Part? Loop);

    /// <param name="after">What comes after the last one of the parts.</param>
    /// <param name="out">What comes after the REPEAT around them.</param>
    void Link(List<Part> parts, Target? after, Target? @out, bool inLoop = false)
    {
        for (int k = 0; k < parts.Count; k++)
        {
            var p = parts[k];
            var s = _steps[p.Step];
            var next = k + 1 < parts.Count ? new Target(parts[k + 1].Step, null) : after;
            if (p.Down == null)
            {
                if (s.Kind == StepKind.GoToLabel) Jump(p.Step, BlockPort.Jump, MacroBlocks.FindLabel(_steps, s.Label));
                else if (s.Kind == StepKind.LeaveRepeat && inLoop)
                {
                    if (@out?.Loop != null) Join(p.Step, BlockPort.Jump, @out, p.R);
                    else if (@out != null) Jump(p.Step, BlockPort.Jump, @out.Step);
                }
                else if (!Ends(s) && next != null) Join(p.Step, BlockPort.Next, next, p.R);
            }
            else if (p.Loop)
            {
                var back = new Target(p.Step, p);
                Join(p.Step, BlockPort.Round, p.Down.Count > 0 ? new(p.Down[0].Step, null) : back, p.R);
                if (next != null) Join(p.Step, BlockPort.Done, next, p.R);
                Link(p.Down, back, next, true);
            }
            else
            {
                if ((p.Down.Count > 0 ? new(p.Down[0].Step, null) : next) is { } yes) Join(p.Step, BlockPort.Yes, yes, p.R);
                if ((p.Right.Count > 0 ? new(p.Right[0].Step, null) : next) is { } no) Join(p.Step, BlockPort.No, no, p.R);
                Link(p.Down, next, @out, inLoop);
                Link(p.Right, next, @out, inLoop);
            }
            if (CanFail(s)) Jump(p.Step, BlockPort.Fail, MacroBlocks.FindLabel(_steps, (s.If ?? s).Label));
        }
    }

    /// <summary>Nothing comes after the step.</summary>
    static bool Ends(MacroStep s) => s.Kind == StepKind.StopMacro || s is { Kind: StepKind.StopBranch, Branch: null };

    static bool CanFail(MacroStep s) => s.Kind is not (StepKind.Label or StepKind.GoToLabel) && (s.If ?? s).Label != null;

    /// <summary>The places that lines leave a box from.</summary>
    public IEnumerable<BlockPort> Ports(int step)
    {
        if (step == Start) return [BlockPort.Next];
        var s = _steps[step];
        BlockPort[] own = Ends(s) ? [] : s.Kind is StepKind.GoToLabel or StepKind.LeaveRepeat ? [BlockPort.Jump]
            : s.Kind == StepKind.Group || MacroBlocks.EndOf(_steps, _partners, step) < 0 ? [BlockPort.Next] : s.Kind == StepKind.Repeat ? [BlockPort.Round, BlockPort.Done] : [BlockPort.Yes, BlockPort.No];
        return CanFail(s) ? [.. own, BlockPort.Fail] : own;
    }

    public static (int X, int Y) PortAt(BlockBox b, BlockPort port) => port switch
    {
        BlockPort.No or BlockPort.Done => (b.X + Width, b.Y + Height / 2),
        BlockPort.Fail => (b.X + Width, b.Y + Height - 16),
        _ => (b.X + Width / 2, b.Y + Height)
    };

    /// <param name="lane">Where there is room on the right of everything that the line goes around.</param>
    void Join(int from, BlockPort port, Target to, int lane)
    {
        var p = PortAt(_boxes[from], port);
        bool side = port is BlockPort.No or BlockPort.Done;
        List<(int X, int Y)> way = [p];
        var b = _boxes[to.Step];
        if (to.Loop is { } loop)
        {
            int h = Math.Max(loop.InnerB - Above, p.Y + Above);
            if (side) way.AddRange([(lane, p.Y), (lane, h)]);
            else way.Add((p.X, h));
            way.AddRange([(loop.L, h), (loop.L, b.Y + Height / 2), (b.X, b.Y + Height / 2)]);
        }
        else
        {
            (int X, int Y) end = (b.X + Width / 2, b.Y);
            int h = end.Y - Above;
            if (side && end.X >= p.X + 2 * Lane && h >= p.Y) way.Add((end.X, p.Y));
            else
            {
                if (side) way.AddRange([(lane, p.Y), (lane, h)]);
                else if (h >= p.Y) way.Add((p.X, h));
                else
                {
                    // The next box is higher up, so the line goes between the two, or around both when there is no room.
                    int here = _boxes[from].X, beside = Side + Lane, apart = Width + 2 * beside;
                    int around = here - b.X >= apart ? here - beside : b.X - here >= apart ? here + Width + beside : Math.Max(here, b.X) + Width + beside;
                    way.AddRange([(p.X, p.Y + Above), (around, p.Y + Above), (around, h)]);
                }
                way.Add((end.X, h));
            }
            way.Add(end);
        }
        _lines.Add(new(from, port, to.Step, to.Loop != null, Clean(way)));
    }

    int _jumps;

    /// <summary>A line to a place far away goes on the right of everything between the two.</summary>
    void Jump(int from, BlockPort port, int to)
    {
        if (to < 0 || !_boxes.TryGetValue(to, out var b)) return;
        var p = PortAt(_boxes[from], port);
        int h = b.Y - Above, low = port == BlockPort.Fail ? p.Y : p.Y + Above;
        List<(int X, int Y)> way = [p];
        if (to == from + 1 && port == BlockPort.Jump && h >= p.Y) way.Add((p.X, h));
        else
        {
            var (top, bottom) = (Math.Min(h, p.Y), Math.Max(h, low));
            int lane = _boxes.Values.Where(o => o.Y < bottom && o.Y + Height > top).Select(o => o.X).Append(Math.Max(b.X, _boxes[from].X)).Max() + Width + 80 + 12 * (_jumps++ % 8);
            way.AddRange([(p.X, low), (lane, low), (lane, h)]);
        }
        way.AddRange([(b.X + Width / 2, h), (b.X + Width / 2, b.Y)]);
        _lines.Add(new(from, port, to, false, Clean(way)));
    }

    /// <summary>Without points that are on a straight line between others.</summary>
    static List<(int X, int Y)> Clean(List<(int X, int Y)> way)
    {
        for (int i = way.Count - 2; i > 0; i--)
        {
            var (a, b, c) = (way[i - 1], way[i], way[i + 1]);
            if (a == b || b == c || a.X == b.X && b.X == c.X && (b.Y - a.Y) * (long)(c.Y - b.Y) > 0 || a.Y == b.Y && b.Y == c.Y && (b.X - a.X) * (long)(c.X - b.X) > 0) way.RemoveAt(i);
        }
        return way;
    }

    // --- changing the macro ------------------------------------------------------------

    /// <summary>The steps of a box: an IF or REPEAT goes with everything inside it.</summary>
    public IEnumerable<int> Whole(int step) => step < 0 || step >= _steps.Count ? [] : Enumerable.Range(step, Math.Max(MacroBlocks.EndOf(_steps, _partners, step), step) - step + 1);

    /// <summary>The steps with new ones where a line leaves a box. An ELSE comes along when the NO side does not have one yet.</summary>
    public static List<MacroStep> Insert(IReadOnlyList<MacroStep> steps, int from, BlockPort port, IReadOnlyList<MacroStep> added)
    {
        int at = from + 1;
        // After a closed group, and not in it where nobody would see them.
        if (from >= 0 && steps[from] is { Kind: StepKind.Group, IsFolded: true }) at = Math.Max(from, MacroBlocks.EndOf(steps, MacroBlocks.Partners(steps), from)) + 1;
        if (from >= 0 && port is BlockPort.No or BlockPort.Done)
        {
            var partners = MacroBlocks.Partners(steps);
            int end = MacroBlocks.EndOf(steps, partners, from), middle = partners[from];
            if (port == BlockPort.Done) at = end + 1;
            else if (middle < end) at = middle + 1;
            else (at, added) = (end, [new() { Kind = StepKind.Else }, .. added]);
        }
        return [.. steps.Take(at), .. added, .. steps.Skip(at)];
    }

    /// <summary>
    /// The steps after the person has drawn a line from one box to another. A box further on comes next, with everything inside it.
    /// To an earlier box the macro goes back, with a label and a "Go to label" step. Null when nothing changes, and then the problem tells why, if something is wrong.
    /// </summary>
    public List<MacroStep>? Connect(int from, BlockPort port, int to, out string? problem)
    {
        problem = null;
        if (to == Start) to = 0;
        if (to >= _steps.Count || _lines.Any(l => l.From == from && l.Port == port && l.To == to)) return null;
        if (port == BlockPort.Jump && _steps[from].Kind == StepKind.LeaveRepeat)
        {
            problem = "This step always goes on after the REPEAT. To go somewhere else, use Go to label.";
            return null;
        }
        List<MacroStep> next = [.. _steps];
        if (port is BlockPort.Jump or BlockPort.Fail)
        {
            var old = _steps[from];
            var now = old.Copy();
            (now.If ?? now).Label = LabelAt(next, _steps[to]);
            next[next.IndexOf(old)] = now;
            return next;
        }
        if (to > from)
        {
            var moved = Whole(to).Select(i => _steps[i]).ToList();
            next.RemoveRange(to, moved.Count);
            return Insert(next, from, port, moved);
        }
        var source = _steps[from];
        string label = LabelAt(next, _steps[to]);
        return Insert(next, next.IndexOf(source), port, [new() { Kind = StepKind.GoToLabel, Label = label }]);
    }

    /// <summary>The name of the label at a step. One is put before it when there is none.</summary>
    static string LabelAt(List<MacroStep> steps, MacroStep target)
    {
        int at = steps.IndexOf(target);
        foreach (int i in new[] { at, at - 1 })
            if (i >= 0 && steps[i].Kind == StepKind.Label && MacroBlocks.FindLabel(steps, steps[i].Label) == i) return steps[i].Label!.Trim();
        string name = FreeLabel(MacroBlocks.Labels(steps));
        steps.Insert(at, new() { Kind = StepKind.Label, Label = name });
        return name;
    }

    /// <summary>The first name of the kind "Label 1" that is not in use.</summary>
    public static string FreeLabel(IReadOnlyCollection<string> used) => Enumerable.Range(1, used.Count + 1).Select(n => $"Label {n}").First(n => !used.Contains(n, StringComparer.OrdinalIgnoreCase));

    /// <summary>New steps after a box that the person has moved go under it, and not to where they would be without it.</summary>
    /// <param name="added">Only the steps that have just been made.</param>
    public void PutNear(int from, BlockPort port, IReadOnlyList<MacroStep> added)
    {
        if (Find(from) is not { Moved: true } b) return;
        var (x, y) = (port == BlockPort.No ? b.X + Column : b.X, b.Y + Pitch);
        var taken = _moved.ToList();
        foreach (var s in added)
        {
            if (s.Kind is StepKind.Else or StepKind.EndIf or StepKind.EndRepeat or StepKind.EndGroup) continue;
            while (taken.Any(m => Math.Abs(m.X - x) < Width + Grid && Math.Abs(m.Y - y) < Height + Grid)) x += Column;
            s.BlockAt = [x, y];
            taken.Add((x, y));
            y += Pitch;
        }
    }
}
