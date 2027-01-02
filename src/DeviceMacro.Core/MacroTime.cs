namespace DeviceMacro.Core;

/// <summary>How long one round of a macro takes, in milliseconds and at its own speed.</summary>
/// <param name="Least">With the shortest random waits.</param>
/// <param name="Most">With the longest random waits.</param>
/// <param name="Open">Something in it takes a time that nobody can know, such as waiting for a window or going to a label. That is not counted.</param>
/// <param name="Endless">It goes on until it is stopped.</param>
public readonly record struct MacroTime(double Least, double Most, bool Open, bool Endless)
{
    /// <param name="find">Finds the macro that a "Run macro" step starts.</param>
    public static MacroTime Of(Macro macro, Func<string, Macro?> find)
    {
        var t = new Counter(find).Whole(macro);
        // A round ends only when the work beside it is done.
        return new(t.Least + t.LeastBeside, t.Most + t.MostBeside, t.Open, t.Endless);
    }

    /// <summary>Like "1h 2min 3sec 4ms". Parts that are zero are left out.</summary>
    public static string Text(double ms)
    {
        decimal left = (decimal)Math.Clamp(Math.Round(ms), 0, 1e18);
        var parts = new List<string>();
        foreach (var (unit, name) in new[] { (3_600_000m, "h"), (60_000m, "min"), (1000m, "sec"), (1m, "ms") })
        {
            if (left >= unit) parts.Add($"{Math.Floor(left / unit):0}{name}");
            left %= unit;
        }
        return parts.Count == 0 ? "0ms" : string.Join(' ', parts);
    }

    /// <summary>Like "2sec (Random 5sec)". The brackets are there only when something is random.</summary>
    public override string ToString() => Endless ? "until stopped" : $"{(Open ? "at least " : "")}{Text(Least)}{(Most > Least ? $" (Random {Text(Most)})" : "")}";

    /// <summary>What comes after a part: the next step, the end of the REPEAT around it, or nothing.</summary>
    enum Then { Next, Leave, Stop }

    /// <summary>Beside is how much longer the text goes on that is typed while the next steps already play.</summary>
    readonly record struct Part(double Least, double Most, double LeastBeside = 0, double MostBeside = 0, bool Open = false, bool Endless = false, bool MayLeave = false, bool MayStop = false, Then Then = Then.Next)
    {
        public static Part operator +(Part a, Part b) => new(a.Least + b.Least, a.Most + b.Most, Math.Max(a.LeastBeside - b.Least, b.LeastBeside), Math.Max(a.MostBeside - b.Most, b.MostBeside),
            a.Open || b.Open, a.Endless || b.Endless, a.MayLeave || b.MayLeave, a.MayStop || b.MayStop, b.Then);
    }

    sealed class Counter(Func<string, Macro?> find)
    {
        readonly Dictionary<string, Part> _known = [];
        /// <summary>Where the mouse is, as far as the steps tell. A way that wanders takes longer the longer it is.</summary>
        (int X, int Y, bool InWindow)? _mouse;

        public Part Whole(Macro m)
        {
            m = m.AsPlayed();
            var before = (_now, _mouse);
            _now = m;
            try
            {
                var sum = new Part();
                // Those that start with the macro go on beside the first list.
                foreach (var b in m.Branches ?? []) if (m.StartsAlone(b)) sum += Branch(b);
                sum += All(m.Steps);
                // Nobody knows which branch stops the others, or when.
                return m.Branches != null && m.AllSteps.Any(s => s.Kind is StepKind.StopMacro or StepKind.StopBranch) ? sum with { Open = true } : sum;
            }
            finally { (_now, _mouse) = (before._now, m.Branches == null ? _mouse : null); }
        }

        /// <summary>The macro whose steps are counted now, and the branches that are being counted.</summary>
        Macro? _now;
        readonly HashSet<MacroBranch> _inside = [];

        Part All(List<MacroStep> steps) => Steps(steps, MacroBlocks.Partners(steps), 0, steps.Count, false);

        Part Branch(MacroBranch? b)
        {
            if (b == null || !_inside.Add(b)) return default;
            var mouse = _mouse;
            _mouse = null;
            var p = All(b.Steps);
            _mouse = mouse;
            _inside.Remove(b);
            return new(0, 0, p.Least + p.LeastBeside, p.Most + p.MostBeside, p.Open, p.Endless);
        }

        /// <summary>The steps from one line up to another, with the blocks inside them.</summary>
        Part Steps(IReadOnlyList<MacroStep> steps, int[] partner, int from, int to, bool inRepeat)
        {
            var sum = new Part();
            for (int i = from; i < to; i++)
            {
                var s = steps[i];
                int end = Math.Min(partner[i], to);
                // Nobody knows how soon a server, DNS or the person answers.
                if ((s.If ?? s).Kind is StepKind.IfPing or StepKind.IfDns or StepKind.IfAsk or StepKind.IfVoice or StepKind.IfNearWifi or StepKind.IfNearBluetooth) sum += new Part(0, 0, Open: true, MayStop: (s.If ?? s).Label != null);
                // Nobody knows whether its branch is started.
                if ((s.If ?? s).LateBranch != null) sum += new Part(0, 0, Open: true, MayStop: true);
                if (s.IsCondition)
                {
                    var yes = Steps(steps, partner, i + 1, end, inRepeat);
                    var no = new Part();
                    if (end < to && steps[end].Kind == StepKind.Else)
                    {
                        int last = Math.Min(partner[end], to);
                        no = Steps(steps, partner, end + 1, last, inRepeat);
                        end = last;
                    }
                    sum += Longer(yes, no);
                    i = end;
                }
                else if (s.Kind == StepKind.Repeat)
                {
                    var round = Steps(steps, partner, i + 1, end, true);
                    // Without an end the block is played once.
                    if (StepNumbers.Any(s, StepNumbers.Count)) round = Longer(round, new Part()) with { Open = true };
                    // Only the file or the variable knows how many lines it has.
                    int count = s.Count is > 0 and var n ? n : 0;
                    if (s.Each == true)
                    {
                        bool unknown = s.Target != null || MacroVariables.IsOneVariable(s.Text);
                        count = unknown ? 1 : MacroVariables.Lines(s, null).Count;
                        if (count == 0 || unknown) round = count == 0 ? new Part() : Longer(round, new Part()) with { Open = true };
                        count = Math.Max(1, count);
                    }
                    // Nobody knows after which round it is so.
                    if (s.Until == true && count == 0) round = round with { MayLeave = true };
                    var all = end == to && partner[i] >= steps.Count ? round with { Then = round.Then == Then.Stop ? Then.Stop : Then.Next, MayLeave = false } : Rounds(round, count);
                    // With a condition it can also end before any round, like an IF.
                    sum += s.If == null || s.Until == true ? all : Longer(all, new Part());
                    i = end;
                }
                else if (s.Kind == StepKind.LeaveRepeat && inRepeat) return sum + new Part(0, 0, Then: Then.Leave);
                else if (s.Kind == StepKind.StopMacro || s is { Kind: StepKind.StopBranch, Branch: null }) return sum + new Part(0, 0, Then: Then.Stop);
                else if (s.Kind == StepKind.GoToLabel)
                {
                    // Back to an earlier line without any other way out goes round for ever. Otherwise nobody knows what is still played.
                    bool round = from == 0 && to == steps.Count && !sum.MayStop && MacroBlocks.FindLabel(steps, s.Label) is >= 0 and var at && at < i;
                    return sum + new Part(0, 0, Open: !round, Endless: round, Then: Then.Stop);
                }
                // One that still goes on is not started again, and nobody knows that.
                else if (s.Kind == StepKind.Fork) sum += Branch(_now?.Branches?.FirstOrDefault(b => MacroBlocks.SameLabel(b.Name, s.Branch)));
                else sum += s.Kind == StepKind.RunMacro ? Other(s.MacroId) : Step(s);
                if (sum.Then != Then.Next) return sum;
            }
            return sum;
        }

        /// <summary>The longer way of an IF.</summary>
        static Part Longer(Part a, Part b)
        {
            var p = a.Most >= b.Most ? a : b;
            bool same = a.Then == b.Then;
            return p with
            {
                Open = a.Open || b.Open || a.Endless != b.Endless, Endless = a.Endless && b.Endless,
                MayLeave = a.MayLeave || b.MayLeave || !same && (a.Then == Then.Leave || b.Then == Then.Leave), MayStop = a.MayStop || b.MayStop || !same && (a.Then == Then.Stop || b.Then == Then.Stop),
                Then = same ? a.Then : Then.Next
            };
        }

        /// <param name="count">0 is without an end.</param>
        static Part Rounds(Part round, int count)
        {
            if (round.Then != Then.Next) return round with { Then = round.Then == Then.Stop ? Then.Stop : Then.Next, MayLeave = false };
            // Who knows in which round an IF ends it.
            if (count == 0) return round.MayLeave || round.MayStop ? round with { Open = true, MayLeave = false } : round with { Endless = true };
            return round with { Least = round.Least * count, Most = round.Most * count, MayLeave = false };
        }

        Part Other(string? id)
        {
            if (id == null || find(id) is not { } other) return default;
            if (_known.TryGetValue(id, out var known)) return known;
            // A macro that comes back to itself has no time of its own.
            _known[id] = new(0, 0, Open: true);
            return _known[id] = Whole(other);
        }

        Part Step(MacroStep s)
        {
            // Only the variables know how long it takes.
            if (s.Kind != StepKind.Record && StepNumbers.Any(s, StepNumbers.Ms, StepNumbers.RandomMinMs, StepNumbers.RandomMs)) return new(0, 0, Open: true);
            int ms = MacroRunner.Clamp(s.Ms);
            switch (s.Kind)
            {
                case StepKind.Wait:
                    int least = MacroRunner.Clamp(s.RandomMinMs);
                    return new((double)ms + least, (double)ms + Math.Max(least, MacroRunner.Clamp(s.RandomMs)));
                case StepKind.KeyPress or StepKind.Shortcut or StepKind.Office or StepKind.PasteClipboard: return Just(MacroPlayer.Tap);
                case StepKind.KeyDown or StepKind.GamepadDown or StepKind.GamepadStick: return Just(ms);
                case StepKind.VirtualDesktop: return s.Desktop == DesktopAction.GoTo ? new(0, 0, Open: true) : Just(MacroPlayer.Tap);
                case StepKind.GamepadPress: return Just(2 * MacroPlayer.GamepadTap);
                case StepKind.Click: return ToSpot(s) + Just(s.Count == 2 ? 2 * MacroPlayer.Tap + MacroPlayer.DoubleClickGap : MacroPlayer.Tap);
                case StepKind.MouseDown: return ToSpot(s) + Just(ms);
                case StepKind.MouseUp or StepKind.Scroll: return ToSpot(s);
                case StepKind.MouseMove: return Way(s);
                case StepKind.MouseDrag:
                    var drag = ToSpot(s) + Just(ms + 2 * MacroPlayer.Settle);
                    if (_mouse != null) _mouse = (s.ToX ?? 0, s.ToY ?? 0, s.InWindow == true);
                    return drag;
                case StepKind.Zip or StepKind.Unzip: return new(0, 0, Open: s.Finish == true);
                case StepKind.DiscordMessage or StepKind.Email or StepKind.CameraPicture or StepKind.MakeCode: return new(0, 0, Open: true);
                case StepKind.MousePath:
                    var way = MouseTrail.Parse(s.Trail);
                    if (way.Count > 0) _mouse = (way[^1].X, way[^1].Y, false);
                    return Just(way.Sum(p => (double)p.Ms));
                case StepKind.Text when ms > 0:
                    double typing = (double)ms * (s.Text ?? "").ReplaceLineEndings("\n").EnumerateRunes().Count();
                    return s.Finish == false ? new(0, 0, typing, typing) : Just(typing);
                case StepKind.ScanWifi or StepKind.ScanBluetooth: return new(0, 0, Open: true);
                case StepKind.WaitSignal or StepKind.ConnectWifi or StepKind.ConnectBluetooth or StepKind.WaitWindow or StepKind.WaitInput or StepKind.WaitVoice or StepKind.Dictate or StepKind.WaitSound or StepKind.WaitProcess or StepKind.Message or StepKind.Print or StepKind.PrintWindow or StepKind.WaitPixel or StepKind.WaitImage or StepKind.WaitObject or StepKind.WaitScreen or StepKind.WaitClipboard or StepKind.WaitFile or StepKind.FindPixel or StepKind.FindImage or StepKind.FindText or StepKind.ScanCode or StepKind.ReadText or StepKind.ReadCode or StepKind.FindObject or StepKind.ScanObjects: return new(0, 0, Open: true, MayStop: s.Label != null);
                case StepKind.Screenshot or StepKind.RecordScreen when s.Area == SearchArea.Drawn: return new(0, 0, Open: true, MayStop: s.Label != null);
                case StepKind.WaitBranch: return new(0, 0, Open: true, MayStop: s.Label != null);
                case StepKind.WaitTime or StepKind.Speak: return new(0, 0, Open: true);
                // Giving up can stop the macro or go to a label.
                case StepKind.Ask or StepKind.Choose: return new(0, 0, Open: true, MayStop: s.GoOn != true);
                case StepKind.AppVolume when s.Label != null: return new(0, 0, Open: true, MayStop: true);
                // Nobody knows in which round the list ends.
                case StepKind.DataList when s.StartOver != true && s.GoOn != true: return new(0, 0, Open: s.Label != null, MayStop: true);
                case StepKind.PowerShell: return new(0, 0, Open: s.Finish == true, MayStop: s.Finish == true && s.Label != null);
                case StepKind.Launch or StepKind.CopyFile or StepKind.MoveFile: return new(0, 0, Open: s.Finish == true);
                default: return default;
            }
        }

        static Part Just(double ms) => new(ms, ms);

        Part ToSpot(MacroStep s) => s.X == null ? default : Way(s) + Just(MacroPlayer.Settle);

        Part Way(MacroStep s)
        {
            if (StepNumbers.Any(s, StepNumbers.X, StepNumbers.Y))
            {
                _mouse = null;
                return default;
            }
            var (from, to) = (_mouse, (s.X ?? 0, s.Y ?? 0, s.InWindow == true));
            _mouse = to;
            // Nobody knows where the mouse is before the first spot, or where a window is.
            if (s.Wander == null || from is not { } start || start.InWindow != to.Item3) return default;
            var (least, most) = MouseTrail.Time((start.X, start.Y), (to.Item1, to.Item2));
            return new(least, most);
        }
    }
}
