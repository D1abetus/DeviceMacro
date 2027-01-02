using System.ComponentModel;
using System.Diagnostics;

namespace DeviceMacro.Core;

/// <summary>Finds which steps belong together: IF with its ELSE and END IF, and REPEAT and a group with their ends.</summary>
public static class MacroBlocks
{
    /// <summary>
    /// For IF its ELSE or END IF, for ELSE its END IF, for REPEAT and a group its end and the other way round. An open block reaches to the end of the macro.
    /// -1 for all other steps, and for an ELSE or an end that has no beginning.
    /// </summary>
    public static int[] Partners(IReadOnlyList<MacroStep> steps)
    {
        var partner = new int[steps.Count];
        Array.Fill(partner, -1);
        var open = new Stack<int>();
        for (int i = 0; i < steps.Count; i++)
        {
            var kind = steps[i].Kind;
            if (steps[i].IsCondition || kind is StepKind.Repeat or StepKind.Group)
            {
                partner[i] = steps.Count;
                open.Push(i);
            }
            else if (kind is StepKind.Else or StepKind.EndIf or StepKind.EndRepeat or StepKind.EndGroup)
            {
                if (!open.TryPeek(out int start) || (steps[start].Kind == StepKind.Repeat) != (kind == StepKind.EndRepeat) || (steps[start].Kind == StepKind.Group) != (kind == StepKind.EndGroup) || kind == StepKind.Else && steps[start].Kind == StepKind.Else) continue;
                open.Pop();
                partner[start] = i;
                if (kind is StepKind.EndRepeat or StepKind.EndGroup) partner[i] = start;
                if (kind != StepKind.Else) continue;
                partner[i] = steps.Count;
                open.Push(i);
            }
        }
        return partner;
    }

    /// <summary>The END IF, END REPEAT or end of group of the block that begins at a step, past its ELSE. -1 when nothing begins there or it has no end.</summary>
    public static int EndOf(IReadOnlyList<MacroStep> steps, int[] partners, int start)
    {
        if (!steps[start].IsCondition && steps[start].Kind is not (StepKind.Repeat or StepKind.Group)) return -1;
        int end = partners[start];
        if (end < steps.Count && steps[end].Kind == StepKind.Else) end = partners[end];
        return end < steps.Count ? end : -1;
    }

    /// <summary>Two steps are on the two sides of the same IF and ELSE, so that only one of them is played. Inside a REPEAT both can have their turn.</summary>
    public static bool EitherOr(IReadOnlyList<MacroStep> steps, int a, int b)
    {
        var partner = Partners(steps);
        var (first, second) = (Math.Min(a, b), Math.Max(a, b));
        for (int i = 0; i < first; i++)
        {
            if (partner[i] <= first) continue;
            if (steps[i].Kind == StepKind.Repeat) return false;
            if (steps[i].IsCondition && partner[i] < second && steps[partner[i]].Kind == StepKind.Else && partner[partner[i]] > second) return true;
        }
        return false;
    }

    /// <summary>How far each step is indented.</summary>
    public static int[] Depths(IReadOnlyList<MacroStep> steps)
    {
        var partner = Partners(steps);
        var depth = new int[steps.Count];
        int now = 0;
        var ends = partner.ToHashSet();
        for (int i = 0; i < steps.Count; i++)
        {
            bool closes = steps[i].Kind == StepKind.EndIf && ends.Contains(i) || steps[i].Kind is StepKind.EndRepeat or StepKind.EndGroup && partner[i] >= 0 || steps[i].Kind == StepKind.Else && partner[i] >= 0;
            if (closes) now--;
            depth[i] = now;
            if (partner[i] > i) now++;
        }
        return depth;
    }

    /// <summary>Capitals and spaces around a name do not count.</summary>
    public static bool SameLabel(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The names of the labels, in the order of the steps.</summary>
    public static List<string> Labels(IEnumerable<MacroStep> steps) =>
        [.. steps.Where(s => s.Kind == StepKind.Label && !string.IsNullOrWhiteSpace(s.Label)).Select(s => s.Label!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>The line of a label, or -1. Of many with the same name, the first one counts.</summary>
    public static int FindLabel(IReadOnlyList<MacroStep> steps, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return -1;
        for (int i = 0; i < steps.Count; i++) if (steps[i].Kind == StepKind.Label && SameLabel(steps[i].Label, name)) return i;
        return -1;
    }

    /// <summary>The steps after one of them got new settings. What went to a label follows it to its new name.</summary>
    public static List<MacroStep> Replace(IReadOnlyList<MacroStep> steps, MacroStep old, MacroStep now)
    {
        List<MacroStep> next = [.. steps.Select(s => s == old ? now : s)];
        // The end of a group shows its name and color too.
        if (now.Kind == StepKind.Group && next.IndexOf(now) is >= 0 and var at && EndOf(next, Partners(next), at) is >= 0 and var end && (next[end].Text, next[end].Color) != (now.Text, now.Color))
        {
            next[end] = next[end].Copy();
            (next[end].Text, next[end].Color) = (now.Text, now.Color);
        }
        if (old.Kind != StepKind.Label || string.IsNullOrWhiteSpace(old.Label) || string.IsNullOrWhiteSpace(now.Label) || SameLabel(old.Label, now.Label) || FindLabel(next, old.Label) >= 0) return next;
        for (int i = 0; i < next.Count; i++)
        {
            if (next[i].Kind == StepKind.Label || !SameLabel((next[i].If ?? next[i]).Label, old.Label)) continue;
            next[i] = next[i].Copy();
            (next[i].If ?? next[i]).Label = now.Label;
        }
        return next;
    }

    /// <summary>Which steps are off, with everything inside an IF, REPEAT or group that is.</summary>
    public static bool[] Off(IReadOnlyList<MacroStep> steps)
    {
        var off = new bool[steps.Count];
        if (steps.All(s => s.Off != true)) return off;
        var partner = Partners(steps);
        for (int i = 0; i < steps.Count; i++)
        {
            // The ends belong to their beginning, and could not be off alone.
            if (steps[i].Off != true || steps[i].Kind is StepKind.Else or StepKind.EndIf or StepKind.EndRepeat or StepKind.EndGroup) continue;
            int end = Math.Max(i, EndOf(steps, partner, i));
            for (; i <= end; i++) off[i] = true;
            i = end;
        }
        return off;
    }

    static readonly MacroStep Nothing = new() { Kind = StepKind.Comment, Text = "" };

    /// <summary>The same steps with an empty line in place of each one that is off.</summary>
    internal static List<MacroStep> Played(List<MacroStep> steps) => Off(steps) is var off && off.Contains(true) ? [.. steps.Select((s, i) => off[i] ? Nothing : s)] : steps;

    /// <summary>The lines from the first to the last one, and more when they would cut a block in two.</summary>
    public static (int From, int To) Whole(IReadOnlyList<MacroStep> steps, int from, int to)
    {
        var partner = Partners(steps);
        for (bool more = true; more;)
        {
            more = false;
            for (int i = 0; i < steps.Count; i++)
            {
                int end = EndOf(steps, partner, i);
                // Steps inside one side of an IF or inside a REPEAT or group are whole without it.
                if (end < 0 || to < i || from > end || from <= i && end <= to || i < from && to < end && !(steps[i].IsCondition && partner[i] < end && from <= partner[i] && partner[i] <= to)) continue;
                (from, to, more) = (Math.Min(from, i), Math.Max(to, end), true);
            }
        }
        return (from, to);
    }

    /// <summary>What is wrong with any list of a macro, or null.</summary>
    public static string? Problem(Macro macro) => Problems(macro).FirstOrDefault()?.ToString();

    /// <summary>What is wrong with the blocks and labels, or null.</summary>
    public static string? Problem(IReadOnlyList<MacroStep> steps) => Problems(steps).Select(p => p.Text).FirstOrDefault();

    /// <summary>All that is wrong with the blocks, labels, variables and branches. Steps that are off can have nothing wrong.</summary>
    public static IEnumerable<MacroProblem> Problems(Macro macro)
    {
        macro = macro.AsPlayed();
        bool many = macro.Branches != null;
        foreach (var (name, steps) in macro.Lists)
        {
            foreach (var (line, text) in Problems(steps)) yield return new(name, line, text, many);
            for (int i = 0; i < steps.Count; i++)
            {
                string? wrong = null;
                if (steps[i].Kind is StepKind.Fork or StepKind.WaitBranch or StepKind.StopBranch && !(steps[i].Kind == StepKind.StopBranch && steps[i].Branch == null))
                    wrong = string.IsNullOrWhiteSpace(steps[i].Branch) ? $"No branch is chosen on line {i + 1}."
                        : !macro.Lists.Any(l => SameLabel(l.Name, steps[i].Branch)) ? $"Line {i + 1} needs the branch \"{steps[i].Branch!.Trim()}\", which is not in this macro."
                        : steps[i].Kind == StepKind.WaitBranch && SameLabel(name, steps[i].Branch) ? $"Line {i + 1} waits for the end of its own branch, which never comes." : null;
                else if (steps[i].Starts is { } late)
                    wrong = string.IsNullOrWhiteSpace(late) ? $"No branch is chosen on line {i + 1}."
                        : !macro.Lists.Any(l => SameLabel(l.Name, late)) ? $"Line {i + 1} needs the branch \"{late.Trim()}\", which is not in this macro." : null;
                if (wrong != null) yield return new(name, i, wrong, many);
            }
        }
    }

    static IEnumerable<(int Line, string Text)> Problems(IReadOnlyList<MacroStep> steps)
    {
        var partner = Partners(steps);
        // The innermost open one is what keeps the others open too, so it comes first.
        for (int i = steps.Count - 1; i >= 0; i--)
            if (partner[i] == steps.Count) yield return (i, steps[i].Kind switch
            {
                StepKind.Repeat => $"The REPEAT on line {i + 1} has no END REPEAT, so it reaches to the end.",
                StepKind.Else => $"The ELSE on line {i + 1} has no END IF, so it reaches to the end.",
                StepKind.Group => $"The group on line {i + 1} has no end, so it reaches to the end.",
                _ => $"The IF on line {i + 1} has no END IF, so it reaches to the end."
            });
        var ends = partner.ToHashSet();
        for (int i = 0; i < steps.Count; i++)
        {
            var kind = steps[i].Kind;
            if (kind is StepKind.Else or StepKind.EndRepeat or StepKind.EndGroup && partner[i] < 0 || kind == StepKind.EndIf && !ends.Contains(i)) yield return (i, $"Line {i + 1} ends something that never began, so it does nothing.");
        }
        for (int i = 0; i < steps.Count; i++)
        {
            if (NeedsVariable(steps[i]) && MacroVariables.Clean((steps[i].If ?? steps[i]).Variable).Length == 0) yield return (i, $"No variable is chosen on line {i + 1}.");
            if ((steps[i].If ?? steps[i]).Label is not { } name) continue;
            int at = FindLabel(steps, name);
            if (steps[i].Kind == StepKind.Label)
            {
                if (at < 0) yield return (i, $"The label on line {i + 1} has no name.");
                else if (at != i) yield return (i, $"The label \"{name.Trim()}\" is on lines {at + 1} and {i + 1}. Only the first one is used.");
            }
            else if (at < 0) yield return (i, string.IsNullOrWhiteSpace(name) ? $"Line {i + 1} goes to a label, but none is chosen." : $"Line {i + 1} goes to the label \"{name.Trim()}\", which is not in this macro.");
        }
    }

    static bool NeedsVariable(MacroStep s) => s is { Kind: StepKind.ScanCode or StepKind.ReadText or StepKind.ReadCode or StepKind.ScanObjects, SaveTo: SaveTo.Variable } || s.Each == true
        || s.Kind is StepKind.ChangeText or StepKind.ReadFile or StepKind.ListFolder or StepKind.ReadExcel or StepKind.CreateVariable or StepKind.SetVariable or StepKind.Calculate or StepKind.SaveVariable or StepKind.DataList or StepKind.Ask or StepKind.Choose or StepKind.SaveLoad or StepKind.ReadSignal or StepKind.ReadZone or StepKind.ScanWifi or StepKind.ScanBluetooth
        || (s.If ?? s).Kind == StepKind.IfVariable;
}

/// <summary>Something that is wrong with a step.</summary>
/// <param name="Branch">The name of the list that the step is in.</param>
/// <param name="Line">The number of the step from 0.</param>
/// <param name="Named">The macro has many lists, so the name of this one is told too.</param>
/// <param name="Note">It can be meant to be so.</param>
public sealed record MacroProblem(string Branch, int Line, string Text, bool Named = false, bool Note = false)
{
    public override string ToString() => Named ? $"{Branch}: {Text}" : Text;
}

/// <summary>The question of an "IF file or folder exists" step.</summary>
public static class MacroFiles
{
    public static bool Exists(string? path) => MacroRunner.FileExists(path);
    /// <summary>The file that a step prints, or what is wrong with it.</summary>
    public static string ToPrint(string? typed) => Found(typed, "No file to print is chosen.");
    /// <summary>The picture that a step sets as the wallpaper, or what is wrong with it.</summary>
    public static string ToShow(string? typed) => Found(typed, "No picture is chosen for the wallpaper.");

    public static string ReadText(string? typed) => FileWork.Read(MacroRunner.FilePath(typed));
    public static string ListFolder(MacroStep s) => FileWork.List(MacroRunner.FilePath(s.Target), s.Arguments, s.Details == true, s.AllMatches == true);
    public static List<string> ReadExcel(MacroStep s) => OfficeFiles.Read(MacroRunner.FilePath(s.Target), s);

    /// <summary>What goes along with a message, or null.</summary>
    public static (string Name, byte[] Data)? ToSend(MacroStep s, IDesktop desk, Screenshots? shots)
    {
        if (s.Attach is null or Attachment.None) return null;
        if (s.Attach == Attachment.File)
        {
            string file = Found(s.Target, "No file to send is chosen.");
            return new FileInfo(file).Length > Messages.MostForMail ? throw new InvalidOperationException("The file is too big to send.") : (Path.GetFileName(file), File.ReadAllBytes(file));
        }
        var picture = s.Attach == Attachment.Window ? desk.LookAtFront() : desk.Look(desk.Screens());
        return ("screenshot.png", (shots ?? throw new InvalidOperationException("Screenshots can't be taken here.")).Encode(picture, ShotFormat.Png));
    }

    static string Found(string? typed, string none)
    {
        if (string.IsNullOrWhiteSpace(typed)) throw new InvalidOperationException(none);
        string path = MacroRunner.FilePath(typed);
        return File.Exists(path) ? path : throw new InvalidOperationException($"The file {typed} was not found.");
    }
}

/// <summary>Plays the steps of one macro.</summary>
sealed class MacroRunner(MacroPlayer player, IInputSender sender, string slot, HeldInput held, PlayOptions? options, PauseGate gate, CancellationToken stop, Func<Task<bool>>? locked = null, MacroRunner.Common? common = null)
{
    /// <summary>What all branches of a macro share.</summary>
    internal sealed class Common
    {
        public long MouseMoved = long.MinValue;
        /// <summary>How many steps let the person draw an area or answer a question now. Nothing of theirs is blocked then, and their mouse does not pause the macro.</summary>
        public int Answering;
        /// <summary>The next line of every data list that this run has used.</summary>
        public readonly Dictionary<string, int> Lines = [];
        /// <summary>There is one mouse and one keyboard, so the branches use them one step at a time.</summary>
        public readonly SemaphoreSlim Input = new(1);

        /// <summary>Nobody would do the same thing by hand more times than this, so a macro that clicks for hours does not count them all.</summary>
        const int MostOfOne = 100;
        readonly Dictionary<MacroStep, int> _done = [];
        /// <summary>About how long the steps so far would have taken by hand, in milliseconds.</summary>
        public double ByHand { get; private set; }
        /// <param name="step">The step as it is in the macro.</param>
        /// <param name="filled">With its variables in place.</param>
        public void Done(MacroStep step, MacroStep filled)
        {
            if (PlayStatistics.ByHand(filled) is not (> 0 and var ms)) return;
            lock (_done)
            {
                int n = _done.GetValueOrDefault(step);
                if (n >= MostOfOne) return;
                _done[step] = n + 1;
                ByHand += ms;
            }
        }
    }

    /// <summary>A "Stop macro" step was reached.</summary>
    public sealed class EndException : Exception;
    /// <summary>The question of an IF was not answered in time, and then the macro goes to a label.</summary>
    sealed class GoToException(string label) : Exception
    {
        public string Label => label;
    }

    /// <summary>A step started a branch in its place, so the list that it is in ends here and the other branches go on.</summary>
    sealed class EndListException : Exception;

    const int Look = 100, MostDepth = 10, OpenTime = 30_000;
    /// <summary>In letters. This takes about a tenth of a second.</summary>
    internal const int TextPiece = 200;
    static readonly TimeSpan StillTime = TimeSpan.FromSeconds(1);

    readonly List<Task> _background = [];
    readonly double _factor = options?.PauseFactor ?? 1;
    readonly Common _common = common ?? new();

    IDesktop Desk => player.Desktop ?? throw new InvalidOperationException("This step needs Windows.");

    // --- the person's own keyboard and mouse -------------------------------------------

    /// <summary>Blocks the keyboard or mouse and notices a moving mouse, as the settings ask, until it is disposed.</summary>
    public IDisposable? Guard()
    {
        if (options is not { } o || player.Watcher is not { } watcher || !(o.BlockKeyboard || o.BlockMouse || o.PauseOnMouse)) return null;
        // Without a way to stop, nothing may be blocked.
        bool keys = o.BlockKeyboard && o.StopKeys.Count > 0, mouse = o.BlockMouse && o.StopKeys.Count > 0;
        HashSet<string> through = [.. o.StopKeys, .. o.OtherKeys ?? []];
        var swallowed = new HashSet<object>();
        (int X, int Y)? at = null;
        return watcher.Watch(keys, mouse || o.PauseOnMouse, e =>
        {
            if (e.Made || e.Ours || Volatile.Read(ref _common.Answering) > 0) return false;
            // A paused macro leaves the computer to the person. Only what went down before that and was kept must not come up now.
            if (gate.On && (e.Down || e.Kind is not (SeenKind.Key or SeenKind.Button))) return false;
            if (e.Kind == SeenKind.Move && o.PauseOnMouse)
            {
                // A desk that shakes is not a hand.
                if (at is not var (x, y)) at = (e.X, e.Y);
                else if (Math.Abs(e.X - x) + Math.Abs(e.Y - y) > 4 || Volatile.Read(ref _common.MouseMoved) != long.MinValue)
                {
                    at = (e.X, e.Y);
                    Volatile.Write(ref _common.MouseMoved, Environment.TickCount64);
                }
            }
            if (e.Kind == SeenKind.Key)
            {
                if (!keys || e.Key != null && through.Contains(e.Key)) return false;
                // A key that was down before must be allowed to come up.
                return e.Key == null ? !gate.On : (e.Down ? swallowed.Add(e.Key) || true : swallowed.Remove(e.Key));
            }
            if (!mouse) return false;
            return e.Kind != SeenKind.Button || (e.Down ? swallowed.Add(e.Button) || true : swallowed.Remove(e.Button));
        });
    }

    /// <summary>Waits while the macro is paused, with its keys up. The answer is how many milliseconds that took.</summary>
    async Task<long> WhilePaused(CancellationToken until)
    {
        if (!gate.On) return 0;
        long since = Environment.TickCount64;
        held.Rest();
        while (gate.On) await gate.Going.WaitAsync(until);
        held.GoOn();
        return Environment.TickCount64 - since;
    }

    /// <summary>Waits this long, or without an end. A pause of the macro comes on top of it.</summary>
    public async Task Rest(double ms, CancellationToken until)
    {
        bool endless = ms < 0;
        while (true)
        {
            await WhilePaused(until);
            long since = Stopwatch.GetTimestamp();
            using var over = CancellationTokenSource.CreateLinkedTokenSource(until);
            var wait = Task.Delay(endless ? Timeout.Infinite : (int)Math.Round(ms), over.Token);
            if (wait.IsCompleted || await Task.WhenAny(wait, gate.Pausing) == wait)
            {
                await wait;
                return;
            }
            over.Cancel();
            if (!endless) ms = Math.Max(0, ms - Stopwatch.GetElapsedTime(since).TotalMilliseconds);
        }
    }

    /// <summary>Waits while the macro is paused, and while the person moves the mouse and a little longer. The answer is how long the pause was.</summary>
    async Task<long> Halt()
    {
        long paused = await WhilePaused(stop);
        while (Volatile.Read(ref _common.MouseMoved) is var last && last != long.MinValue)
        {
            if (Environment.TickCount64 - last >= StillTime.TotalMilliseconds)
            {
                Interlocked.CompareExchange(ref _common.MouseMoved, long.MinValue, last);
                continue;
            }
            await Task.Delay(50, stop);
        }
        return paused;
    }

    /// <summary>Does something that Windows does not allow while it is locked. When the lock has paused the macro, it is done again after the pause.</summary>
    async Task<T> Sure<T>(Func<Task<T>> work)
    {
        while (true)
        {
            try { return await work(); }
            catch (Win32Exception) when (locked != null)
            {
                if (!await locked()) throw;
            }
            stop.ThrowIfCancellationRequested();
            await Halt();
        }
    }

    Task Sure(Action work) => Sure(() =>
    {
        work();
        return Task.FromResult(true);
    });

    // --- time --------------------------------------------------------------------------

    /// <summary>A pause of the macro, which the speed changes.</summary>
    async Task Pause(int ms)
    {
        double left = Math.Min(ms * _factor, int.MaxValue / 2);
        await Halt();
        await Rest(left, stop);
        await Halt();
    }

    internal static int Clamp(int? ms) => Math.Clamp(ms ?? 0, 0, 86_400_000);

    /// <summary>Asks again and again until the answer is yes. False when the time runs out.</summary>
    /// <param name="heavy">Asking takes much of the processor, so it rests for as long as the last answer took.</param>
    /// <param name="paused">Called after every pause.</param>
    async Task<bool> Until(Func<bool> done, int timeout, bool heavy = false, Action? paused = null)
    {
        long start = Environment.TickCount64;
        while (true)
        {
            stop.ThrowIfCancellationRequested();
            long asked = Environment.TickCount64;
            if (done()) return true;
            long took = Environment.TickCount64 - asked;
            if (timeout > 0 && Environment.TickCount64 - start >= timeout) return false;
            await Task.Delay(heavy ? (int)Math.Clamp(took, Look, 5000) : Look, stop);
            // The time limit stands still too.
            long pause = await Halt();
            start += pause;
            if (pause > 0) paused?.Invoke();
        }
    }

    async Task Expect(MacroStep s, Func<bool> done, string failure, Action? paused = null)
    {
        if (!await Until(done, Clamp(s.TimeoutMs), s.FindsSizes, paused)) TimeRanOut(s, failure);
    }

    /// <summary>How things were before the step that was just played, when the next one waits for a change. See <see cref="ChangeWatch.CanCause"/>.</summary>
    ChangeWatch? _before;

    async Task WaitChange(MacroStep s, string failure)
    {
        var watch = _before ?? new ChangeWatch(Desk, s);
        await Expect(s, watch.Happened, failure, watch.AfterPause);
    }

    /// <summary>The speed of the macro does not change the clock. It is looked at often, because it can be set and the computer can sleep.</summary>
    async Task WaitTime(MacroStep s)
    {
        var end = ClockTime.Next(s, DateTime.Now);
        while (true)
        {
            await Halt();
            double left = (end - DateTime.Now).TotalMilliseconds;
            if (left <= 0) return;
            await Rest(Math.Min(Math.Ceiling(left), 1000), stop);
        }
    }

    /// <summary>The label that the macro goes to after this step, because its time ran out, its app is not open or its command failed.</summary>
    string? _goTo;

    /// <summary>The branches of the macro whose step is played now, or null when it has none.</summary>
    Together? _together;

    Together Branches => _together ?? throw new InvalidOperationException("This macro has no branches.");

    void TimeRanOut(MacroStep s, string failure)
    {
        if (s.LateBranch != null)
        {
            Branches.Start(s.LateBranch);
            if (s.Label == null && s.GoOn != true) throw new EndListException();
        }
        if (s.Label != null) _goTo = s.Label;
        else if (s.GoOn != true) throw new InvalidOperationException(failure);
    }

    /// <summary>Work that goes on beside the next steps.</summary>
    Task Beside(MacroStep s, Func<Task> work)
    {
        if (s.Finish == true) return work();
        _background.Add(Task.Run(work, CancellationToken.None));
        return Task.CompletedTask;
    }

    public async Task Background()
    {
        await Task.WhenAll(_background);
        _background.Clear();
    }

    // --- the mouse ---------------------------------------------------------------------

    /// <summary>This runner has the mouse and keyboard for the step that it does.</summary>
    bool _hasInput;

    /// <summary>Does something with the mouse or keyboard that another branch must not come in the middle of.</summary>
    async Task Alone(Func<Task> work)
    {
        if (_hasInput)
        {
            await work();
            return;
        }
        await _common.Input.WaitAsync(stop);
        _hasInput = true;
        try
        {
            // It can have been paused while another branch had them.
            await Halt();
            await work();
        }
        finally
        {
            _hasInput = false;
            _common.Input.Release();
        }
    }

    /// <summary>A key or button that is held for a time is not among these, so that one branch can walk while another one clicks.</summary>
    static bool NeedsInput(MacroStep s) => s.Kind is StepKind.MouseDrag or StepKind.TypeSecret or StepKind.KeyPress or StepKind.Click or StepKind.Shortcut or StepKind.Office or StepKind.TypeDate or StepKind.PasteClipboard or StepKind.Scroll
        or StepKind.MousePath or StepKind.VirtualDesktop || s.Kind == StepKind.Text && !(s.Finish == false && s.Ms > 0);

    Task Go((int X, int Y) to, int? wander, int? randomPixels = null) => Alone(() => GoThere(to, wander, randomPixels));

    async Task GoThere((int X, int Y) to, int? wander, int? randomPixels)
    {
        int r = Math.Clamp(randomPixels ?? 0, 0, 1000);
        if (r > 0) to = (to.X + Random.Shared.Next(-r, r + 1), to.Y + Random.Shared.Next(-r, r + 1));
        if (wander is { } w && player.Desktop?.MousePosition() is { } from)
            foreach (var p in MouseTrail.Between(from, to, w, Random.Shared))
            {
                await Sure(() => sender.MoveMouse(p.X, p.Y));
                await Pause(p.Ms);
            }
        else await Sure(() => sender.MoveMouse(to.X, to.Y));
    }

    /// <summary>Clicks can bring the mouse to their spot first.</summary>
    /// <summary>Goes to a button by the picture of it. First to where it was, because it looks the same there with the mouse on it, and from there to wherever the picture is now.</summary>
    async Task GoToPicture(MacroStep s)
    {
        if (Picture.Parse(s.Image) is not { } picture || player.Desktop == null)
        {
            await GoToSpot(s);
            return;
        }
        var aim = s.Aim is [var x, var y] ? (X: x, Y: y) : (X: picture.Width / 2, Y: picture.Height / 2);
        var find = new MacroStep { Kind = StepKind.FindImage, Image = s.Image, Tolerance = s.Tolerance, AnySize = true, TimeoutMs = s.TimeoutMs, GoOn = true };
        bool There()
        {
            if (s.X == null) return false;
            var (at, screens) = (Desk.SpotOf(s), Desk.Screens());
            var area = new Area(at.X - aim.X, at.Y - aim.Y, picture.Width, picture.Height);
            return area.Within(screens) == area && Desk.Look(area).Find(picture, s.Tolerance ?? 0, stop) != null;
        }
        await GoToSpot(s);
        if (There()) return;
        Area? found = null;
        bool old = false;
        await Expect(find, () => (old = There()) || (found = Desk.FindImage(find, stop)) != null, "");
        if (old) return;
        if (found is not { } f)
        {
            if (s.GoOn != true) throw new InvalidOperationException("The button was not found on the screen by its picture.");
            return;
        }
        // It can show in another size now.
        await Go((f.X + aim.X * f.Width / picture.Width, f.Y + aim.Y * f.Height / picture.Height), s.Wander, s.RandomPixels);
        await Task.Delay(MacroPlayer.Settle, stop);
    }

    async Task GoToSpot(MacroStep s)
    {
        if (s.X == null) return;
        await Go(s.InWindow == true ? Desk.SpotOf(s) : (s.X.Value, s.Y ?? 0), s.Wander, s.RandomPixels);
        // Programs need a moment to notice what is under the mouse.
        await Task.Delay(MacroPlayer.Settle, stop);
    }

    /// <param name="saved">What is saved to the variables, when it can be another one of many.</param>
    async Task GoToFound(MacroStep s, Area found, Area? saved = null)
    {
        bool move = s.MoveThere == true;
        var spot = move && s.AnySpot == true ? (found.X + Random.Shared.Next(found.Width), found.Y + Random.Shared.Next(found.Height)) : found.At(move ? s.MouseSpot ?? SpotOn.Middle : SpotOn.Middle);
        SavePlace(s, saved ?? found, saved == null || saved == found ? spot : null);
        if (move) await Go(spot, s.Wander);
    }

    /// <param name="places">All the places where the text or object of the step is.</param>
    /// <param name="name">What is in one of the places.</param>
    async Task GoToOne(MacroStep s, IReadOnlyList<Area> places, Func<Area, string> name)
    {
        if (places.Count == 0) return;
        var (searched, mouse) = (Desk.AreaOf(s), Desk.MousePosition());
        // When both are random, it is the same one.
        Area? saved = s.SavedWhich is { } which && !(which == WhichPlace.Any && s.Which == WhichPlace.Any) ? ScreenText.Choose(places, which, searched, mouse) : null;
        var goes = ScreenText.Choose(places, s.Which ?? WhichPlace.Top, searched, mouse);
        Save(s.FoundVariable, name(saved ?? goes ?? places[0]));
        if (goes is { } place) await GoToFound(s, place, saved);
        // The mouse stays when no place is wanted for it, but something was found all the same.
        else SavePlace(s, saved ?? places[0]);
    }

    /// <summary>Puts the place of what was found in the variables of the step.</summary>
    /// <param name="mouse">Where the mouse goes in it.</param>
    void SavePlace(MacroStep s, Area found, (int X, int Y)? mouse = null)
    {
        void Set(string name, int value) => SetVariable(name, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (MacroVariables.Spot(s) is var (x, y))
        {
            var spot = s.SavedSpot is { } on ? found.At(on) : mouse ?? found.Middle;
            Set(x, spot.X);
            Set(y, spot.Y);
        }
        if (MacroVariables.AreaOf(s) is not var (left, top, width, height)) return;
        Set(left, found.X);
        Set(top, found.Y);
        Set(width, found.Width);
        Set(height, found.Height);
    }

    // --- keys --------------------------------------------------------------------------

    async Task Hold(object what, int ms)
    {
        held.Down(what);
        await Task.Delay(ms, stop);
        held.Up(what);
    }

    /// <summary>With keep, keys and mouse buttons stay down instead of being let go by their own step.</summary>
    async Task Press(MacroStep s, object what, StepKind press, StepKind down, bool keep)
    {
        var modifiers = (s.Modifiers ?? []).Select(InputKeys.Find).OfType<InputKey>().ToList();
        if (s.Kind == press || s.Kind == down)
        {
            foreach (var k in modifiers) held.Down(k);
            if (s.Kind == StepKind.Click && s.Count == 2)
            {
                // Well inside the double click time of Windows, whatever the playing speed is.
                await Hold(what, MacroPlayer.Tap);
                await Task.Delay(MacroPlayer.DoubleClickGap, stop);
            }
            if (keep && (s.Kind == press || !(s.Ms > 0)) || s.Kind == down && !(s.Ms > 0))
            {
                held.Down(what);
                return;
            }
            if (s.Kind == press) await Hold(what, what is GamepadButton ? MacroPlayer.GamepadTap : MacroPlayer.Tap);
            else
            {
                held.Down(what);
                await Pause(Clamp(s.Ms));
                held.Up(what);
            }
        }
        else held.Up(what);
        for (int i = modifiers.Count - 1; i >= 0; i--) held.Up(modifiers[i]);
    }

    /// <summary>The controller is plugged in when the first step needs it.</summary>
    Task ConnectGamepad() => (player.Gamepad ?? throw new InvalidOperationException("The game controller can't be used here.")).Connect(stop);

    async Task PlayShow(MacroStep s)
    {
        var pads = player.Pads.For(slot).ToList();
        if (pads.Count == 0) throw new InvalidOperationException("No Launchpad is connected.");
        if (s.Turn == Turn.Off)
        {
            foreach (var p in pads) p.StopShow(s.Page);
            return;
        }
        var show = player.FindShow?.Invoke(s.Page ?? "") ?? throw new InvalidOperationException("The light show was not found. Choose it again.");
        foreach (var p in pads)
            if (s.Turn == null && p.ShowRuns(show.Id)) p.StopShow(show.Id);
            else p.PlayShow(show, s.Count ?? 1);
        if (s.Finish != true || s.Count == 0) return;
        try { while (pads.Any(p => p.ShowRuns(show.Id))) await Pause(20); }
        catch (OperationCanceledException)
        {
            foreach (var p in pads) p.StopShow(show.Id);
            throw;
        }
    }

    async Task MoveStick(MacroStep s, int ms, bool keep)
    {
        var stick = s.Stick ?? GamepadStick.Left;
        held.Tilt(stick, StickSpot.Of(s.Way ?? StickWay.Up, s.Count ?? 100));
        if (ms == 0 || keep) return;
        await Pause(ms);
        held.Up(stick);
    }

    async Task Type(string text, int ms)
    {
        if (ms <= 0)
        {
            if (text.Length > TextPiece) text = text.ReplaceLineEndings("\n");
            // A long text goes in pieces, so that it can be stopped and paused.
            for (int at = 0; ;)
            {
                int end = Math.Min(text.Length, at + TextPiece);
                if (end < text.Length && char.IsHighSurrogate(text[end - 1])) end--;
                int from = at;
                await Sure(() => sender.Text(text[from..end]));
                if ((at = end) >= text.Length) return;
                stop.ThrowIfCancellationRequested();
                await Halt();
            }
        }
        foreach (var letter in text.ReplaceLineEndings("\n").EnumerateRunes())
        {
            stop.ThrowIfCancellationRequested();
            await Sure(() => sender.Text(letter.ToString()));
            await Pause(ms);
        }
    }

    // --- the steps ---------------------------------------------------------------------

    /// <summary>How many times a REPEAT goes round, and -1 is without an end. A count of 0 that comes from a variable means not even once, because a list or a counter can be empty.</summary>
    int Rounds(MacroStep s) => Filled(s).Count is > 0 and var n ? n : StepNumbers.Any(s, StepNumbers.Count) ? 0 : -1;

    /// <summary>One playing of a macro that has branches: which of them go on, and how each is started and stopped.</summary>
    sealed class Together(MacroRunner from, Macro macro, bool keep, int depth, CancellationToken stop)
    {
        readonly CancellationTokenSource _all = CancellationTokenSource.CreateLinkedTokenSource(stop);
        readonly Dictionary<string, (Task Task, CancellationTokenSource Stop)> _running = new(StringComparer.OrdinalIgnoreCase);
        readonly TaskCompletionSource _over = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception? _problem;

        static string Key(string? name) => (name ?? "").Trim();

        List<MacroStep> Find(string? name) => macro.Lists.FirstOrDefault(l => MacroBlocks.SameLabel(l.Name, name)).Steps
            ?? throw new InvalidOperationException(string.IsNullOrWhiteSpace(name) ? "No branch is chosen." : $"The branch \"{name.Trim()}\" is not in this macro.");

        public bool Runs(string? name)
        {
            Find(name);
            lock (_running) return _running.ContainsKey(Key(name));
        }

        public void Stop(string? name)
        {
            Find(name);
            lock (_running) if (_running.TryGetValue(Key(name), out var b)) b.Stop.Cancel();
        }

        /// <summary>One that goes on already is left alone, so a fork in a loop does not fill the computer with them.</summary>
        public void Start(string? name)
        {
            var steps = Find(name);
            string key = Key(name);
            lock (_running)
            {
                if (_running.ContainsKey(key) || _all.IsCancellationRequested) return;
                var own = CancellationTokenSource.CreateLinkedTokenSource(_all.Token);
                _running[key] = (Task.Run(() => Play(key, steps, own)), own);
            }
        }

        async Task Play(string name, List<MacroStep> steps, CancellationTokenSource own)
        {
            try { await from.PlayBranch(macro, steps, this, keep, depth, own.Token); }
            catch (OperationCanceledException) when (own.IsCancellationRequested) { }
            catch (Exception e)
            {
                // The first one tells why all of them end.
                lock (_running) _problem ??= e;
                _all.Cancel();
            }
            lock (_running)
            {
                _running.Remove(name);
                own.Dispose();
                if (_running.Count == 0) _over.TrySetResult();
            }
        }

        /// <summary>Plays the first list and the branches that it starts, until all have ended.</summary>
        public async Task All()
        {
            lock (_running)
            {
                Start(Macro.MainBranch);
                foreach (var b in macro.Branches!) if (macro.StartsAlone(b)) Start(b.Name);
            }
            // The keys that the first list holds come up for a pause also after its last step.
            while (!_over.Task.IsCompleted)
            {
                try { await from.WhilePaused(_all.Token); }
                catch (OperationCanceledException) { break; }
                await Task.WhenAny(_over.Task, from.Pausing);
            }
            await _over.Task;
            _all.Dispose();
            stop.ThrowIfCancellationRequested();
            if (_problem != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(_problem);
        }
    }

    Task Pausing => gate.Pausing;

    /// <summary>Each branch has keys of its own, so that the end of one does not let go of what another one holds.</summary>
    async Task PlayBranch(Macro m, List<MacroStep> steps, Together together, bool keep, int depth, CancellationToken until)
    {
        bool main = steps == m.Steps;
        var hold = main || keep ? held : held.Another();
        var runner = new MacroRunner(player, sender, slot, hold, options, gate, until, locked, _common);
        try
        {
            await runner.PlaySteps(m, steps, together, keep, depth);
            await runner.Background();
        }
        finally
        {
            if (depth == 0) gate.Places.TryRemove(main ? 0 : 1 + m.Branches!.FindIndex(b => b.Steps == steps), out _);
            // The first list keeps its keys to the end of the macro, unless another branch stopped it.
            if ((hold != held || main && !keep && until.IsCancellationRequested) && hold.ReleaseAll() is { } problem && !until.IsCancellationRequested && !(locked != null && await locked())) throw problem;
        }
    }

    public async Task PlayOnce(Macro m, bool keep = false, int depth = 0)
    {
        m = m.AsPlayed();
        if (m.Branches == null)
        {
            await PlaySteps(m, m.Steps, null, keep, depth);
            return;
        }
        // While a macro is debugged, nothing begins before its first step is let go.
        if (options?.Debug is { Stepping: true }) player.Hold(gate);
        await new Together(this, m, keep, depth, stop).All();
    }

    async Task PlaySteps(Macro m, List<MacroStep> steps, Together? together, bool keep, int depth)
    {
        // What to do with the next failure, or null to end the macro.
        MacroStep? caught = null;
        var partner = MacroBlocks.Partners(steps);
        // For a REPEAT with a round for each line, Lines are its lines and Left tells which one is next.
        var loops = new Stack<(int Start, int Left, List<string>? Lines)>();
        // Which round each REPEAT is on and how many there are, only to be told.
        var rounds = new Dictionary<int, (int Now, int All)>();
        // What another macro does inside this one is told as the step that runs it.
        int list = depth > 0 ? -1 : steps == m.Steps ? 0 : 1 + m.Branches!.FindIndex(b => b.Steps == steps);
        void Tell(int i)
        {
            if (list < 0) return;
            var (from, round) = loops.TryPeek(out var loop) && rounds.TryGetValue(loop.Start, out var its) ? (loop.Start, its) : (0, (0, -1));
            gate.Places[list] = new(i, round.Item1, round.Item2, from, from < partner.Length ? partner[from] : 0);
        }
        // Goes to the first round, or answers that there is none.
        bool Enter(int start)
        {
            var s = steps[start];
            var lines = s.Each == true ? LinesOf(Filled(s)) : null;
            int all = lines?.Count ?? Rounds(s);
            if (all == 0) return false;
            loops.Push((start, all, lines));
            rounds[start] = (1, all);
            TakeLine();
            return true;
        }
        void TakeLine()
        {
            if (loops.Peek() is not (var start, var left, { } lines)) return;
            if (!MacroVariables.IsExcelRows(Filled(steps[start]))) SetVariable(steps[start].Variable, lines[^left]);
            else SetRow(steps[start].Variable, lines[^left].Split('\t'), lines.Count - left + (steps[start].SkipFirst == true ? 2 : 1));
        }
        async Task<int> GoTo(string? label)
        {
            int to = MacroBlocks.FindLabel(steps, label);
            if (to < 0) throw new InvalidOperationException(string.IsNullOrWhiteSpace(label) ? "No label is chosen to go to." : $"The label \"{label.Trim()}\" is not in this macro.");
            Into(to);
            // Going round without any waits must not take all of the processor.
            await Task.Delay(1, stop);
            return to;
        }
        // Loops around the line go on where they were, the others are left, and one that is entered from outside begins its first round.
        void Into(int to)
        {
            var before = loops.ToDictionary(l => l.Start);
            loops.Clear();
            for (int r = 0; r < to; r++)
            {
                if (steps[r].Kind != StepKind.Repeat || partner[r] <= to) continue;
                if (before.TryGetValue(r, out var there)) loops.Push(there);
                else if (!Enter(r)) loops.Push((r, 1, null));
            }
        }
        int first = depth == 0 && list == 0 ? Math.Clamp(m.StartAt, 0, steps.Count) : 0;
        if (first > 0) Into(first);
        for (int i = first; i < steps.Count; i++)
        {
            stop.ThrowIfCancellationRequested();
            var s = steps[i];
            Tell(i);
            var debug = options?.Debug is { } its && steps == m.Steps && MacroDebugger.StopsAt(s) ? its : null;
            if (debug != null)
            {
                debug.Arrive(new(m.Id, m.Name, i, s));
                if (depth == 0 ? debug.Stops.Contains(i) : s.Breakpoint == true) debug.Stepping = true;
                if (debug.Stepping) player.Hold(gate);
            }
            // While a macro is debugged, it is paused before every step.
            if (await Halt() > 0 && options?.Debug == null) _before = null;
            debug?.Begin(player.Variables.All());
            // Another macro that was run has changed it.
            _together = together;
            // The steps of another macro take care of themselves.
            try { i = s.Kind == StepKind.RunMacro ? await Do(i, s) : await Sure(() => Do(i, s)); }
            catch (GoToException e)
            {
                _before = null;
                i = await GoTo(e.Label);
            }
            catch (EndListException) { break; }
            catch (Exception e) when (caught != null && e is not (OperationCanceledException or EndException))
            {
                // Only once, or a failure after the label would go round for ever.
                (var what, caught, _before) = (caught, null, null);
                if (MacroVariables.Clean(what.Variable).Length > 0) SetVariable(what.Variable, e.Message);
                i = await GoTo(what.Label);
            }
        }
        // Answers the line after which the macro goes on.
        async Task<int> Do(int i, MacroStep s)
        {
            switch (s.Kind)
            {
                case StepKind.Else when partner[i] > i: i = partner[i]; break;
                case StepKind.Repeat when s is { If: { } first, Until: not true } && !await IsSo(first): i = partner[i]; break;
                case StepKind.Repeat:
                    if (!Enter(i)) i = partner[i];
                    break;
                case StepKind.EndRepeat when loops.TryPeek(out var loop) && loop.Start == partner[i]:
                    // Also after the last round, because looking can save the place of what it finds.
                    bool over = steps[loop.Start] is { If: { } wanted, Until: true } && await IsSo(wanted) || loop.Left == 1;
                    if (!over)
                    {
                        // A loop without any waits must not take all of the processor.
                        await Task.Delay(1, stop);
                        over = steps[loop.Start] is { If: { } asLongAs, IfOnce: not true, Until: not true } && !await IsSo(asLongAs);
                    }
                    // Only now, because an IF can go to a label inside the loop instead of answering.
                    loops.Pop();
                    if (over) break;
                    loops.Push(loop with { Left = loop.Left < 0 ? -1 : loop.Left - 1 });
                    if (rounds.TryGetValue(loop.Start, out var told)) rounds[loop.Start] = told with { Now = told.Now + 1 };
                    TakeLine();
                    i = loop.Start;
                    break;
                case StepKind.LeaveRepeat when loops.TryPop(out var leave): i = partner[leave.Start]; break;
                case StepKind.Label or StepKind.Group or StepKind.EndGroup: break;
                case StepKind.GoToLabel: i = await GoTo(s.Label); break;
                case StepKind.StopMacro: throw new EndException();
                case StepKind.CatchFailure: caught = s; break;
                case StepKind.Fork: Branches.Start(s.Branch); break;
                // The end of its own list ends the branch.
                case StepKind.StopBranch when s.Branch == null: i = steps.Count; break;
                case StepKind.StopBranch: Branches.Stop(s.Branch); break;
                case StepKind.WaitBranch:
                    _goTo = null;
                    await Expect(Filled(s), () => !Branches.Runs(s.Branch), $"The branch \"{s.Branch?.Trim()}\" did not end in time.");
                    if (_goTo is { } late) i = await GoTo(late);
                    break;
                case StepKind.RunMacro:
                    if (depth >= MostDepth) throw new InvalidOperationException("Macros run each other without an end.");
                    if (Filled(s).MacroId is not { } run || !player.Library.TryGetValue(run, out var other)) throw new InvalidOperationException("The macro to run does not exist any more.");
                    await PlayOnce(other, false, depth + 1);
                    break;
                default:
                    if (!s.IsCondition)
                    {
                        (_goTo, _macro) = (null, m.Id);
                        var filled = Filled(s);
                        var next = i + 1 < steps.Count && ChangeWatch.Is(steps[i + 1]) && ChangeWatch.CanCause(s) ? new ChangeWatch(Desk, Filled(steps[i + 1])) : null;
                        await Play(filled, keep);
                        _common.Done(s, filled);
                        _before = next;
                        if (_goTo is { } label)
                        {
                            _before = null;
                            i = await GoTo(label);
                        }
                    }
                    else if (!await IsSo(s)) i = partner[i];
                    break;
            }
            return i;
        }
    }

    // --- variables ---------------------------------------------------------------------

    /// <summary>Id of the macro that the step is in, which can be one that another macro runs.</summary>
    string _macro = "";

    /// <summary>Every step that gives a variable a value does it through this.</summary>
    void SetVariable(string? name, string value) => player.Variables.Set(name, value);

    /// <summary>The same for a variable that the step can do without.</summary>
    void Save(string? name, string value)
    {
        if (MacroVariables.Clean(name).Length > 0) SetVariable(name, value);
    }

    void Save(string? name, long value) => Save(name, value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Saves each of the many things that the step can tell, in the order of <see cref="MacroVariables.Ends"/>. What is not known is left as it was.</summary>
    void SaveAll(MacroStep s, params object?[] values)
    {
        foreach (var (name, value) in MacroVariables.Own(s).Zip(values))
            if (value != null) SetVariable(name, Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!);
    }

    /// <summary>Whether the window of the step is there. Its title and place are saved if the step wants so.</summary>
    bool SeesWindow(MacroStep s, bool front = false)
    {
        string program = s.Target ?? "", title = s.Title ?? "";
        if (MacroVariables.Own(s).Count == 0) return front ? Desk.IsWindowInFront(program, title) : Desk.IsWindowOpen(program, title);
        if (Desk.SeeWindow(program, title, front) is not { } window) return false;
        SaveAll(s, window.Title, window.Area?.X, window.Area?.Y, window.Area?.Width, window.Area?.Height);
        return true;
    }

    /// <summary>Puts what was read from the screen where the step wants it.</summary>
    void SaveFound(MacroStep s, string text)
    {
        if (s.SaveTo == SaveTo.Variable) SetVariable(s.Variable, text);
        else if (s.SaveTo == SaveTo.File) SaveToFile(s, text);
        else Desk.SetClipboard(text);
    }

    /// <summary>Writes a text to the file of a step, as its settings ask.</summary>
    static void SaveToFile(MacroStep s, string content) => MacroVariables.Save(content, FilePath(s.To), s.Append == true, s.CreateMissing == true);

    string ValueOf(string? name)
    {
        string clean = MacroVariables.Clean(name);
        if (clean.Length == 0) throw new InvalidOperationException("No variable is chosen.");
        return player.Variables.Get(clean) ?? throw new InvalidOperationException($"There is no variable \"{clean}\" yet.");
    }

    MacroStep Filled(MacroStep s) => player.Variables.Fill(s);

    /// <summary>The lines are read once, so that a file that the steps inside write to does not go on for ever.</summary>
    static List<string> LinesOf(MacroStep s) => MacroVariables.Lines(s, s.Target == null ? null : FilePath(s.Target));

    /// <summary>The variables of a row of Excel: the whole row, its number, and each cell by the letter of its column.</summary>
    void SetRow(string? name, IReadOnlyList<string> cells, int? number = null)
    {
        name = MacroVariables.Clean(name);
        SetVariable(name, string.Join('\t', cells).TrimEnd('\t'));
        if (number is { } n) SetVariable(name + "_row", Percent(n));
        for (int i = 0; i < Math.Max(cells.Count, 10); i++) SetVariable($"{name}_{Screenshots.Letters(i + 1)}", i < cells.Count ? cells[i] : "");
    }

    /// <summary>A drag whose first spot is the last one, for what knows only X and Y.</summary>
    internal static MacroStep EndOfDrag(MacroStep s)
    {
        s = s.Copy();
        (s.X, s.Y) = (s.ToX, s.ToY);
        foreach (var (from, to) in new[] { (StepNumbers.ToX, StepNumbers.X), (StepNumbers.ToY, StepNumbers.Y) }) StepNumbers.Set(s, to, StepNumbers.Of(s, from));
        return s;
    }

    /// <summary>Holds the button all the way. Programs notice a drag only from movement, so it is never one jump.</summary>
    async Task Drag(MacroStep s)
    {
        await GoToSpot(s);
        var button = s.Button ?? MouseButton.Left;
        var (from, to) = (Desk.SpotOf(s), Desk.SpotOf(EndOfDrag(s)));
        held.Down(button);
        try
        {
            await Pause(MacroPlayer.Settle);
            int ms = Math.Max(50, Clamp(s.Ms)), steps = Math.Clamp(ms / 10, 5, 2000);
            long begun = Environment.TickCount64;
            for (int i = 1; i <= steps; i++)
            {
                double part = (double)i / steps;
                await Sure(() => sender.MoveMouse((int)Math.Round(from.X + (to.X - from.X) * part), (int)Math.Round(from.Y + (to.Y - from.Y) * part)));
                // The timer of Windows is coarse, so what is late is caught up.
                if (begun + (long)(ms * part) - Environment.TickCount64 is > 0 and var left) await Pause((int)left);
            }
            await Pause(MacroPlayer.Settle);
        }
        finally { held.Up(button); }
    }

    (string Name, byte[] Data)? Attached(MacroStep s) => MacroFiles.ToSend(s, Desk, player.Screenshots);

    async Task SendMail(MacroStep s)
    {
        if (s.InMailProgram == true)
        {
            sender.Launch(Messages.Link(s.Arguments, s.Title ?? "", s.Text ?? ""), "");
            return;
        }
        var by = player.Messages ?? throw new InvalidOperationException("E-mail can't be sent here.");
        var file = Attached(s);
        await by.ByMail(s.Arguments, s.Title ?? "", s.Text ?? "", file, stop);
    }

    async Task MakeCode(MacroStep s)
    {
        if (string.IsNullOrWhiteSpace(s.Arguments)) throw new InvalidOperationException("The QR code has no text.");
        var picture = QrCode.Draw(s.Arguments);
        if (s.Tell == true) await Desk.ShowPicture(picture, "QR code", stop);
        else Save(s.Variable, (player.Screenshots ?? throw new InvalidOperationException("Pictures can't be saved here.")).Save(picture, s));
    }

    void NextLine(MacroStep s)
    {
        // Two branches can take lines from the same list.
        lock (_common.Lines) TakeNextLine(s);
    }

    void TakeNextLine(MacroStep s)
    {
        string name = MacroVariables.Clean(s.Variable);
        if (name.Length == 0) throw new InvalidOperationException("No variable is chosen.");
        string? file = s.Target == null ? null : FilePath(s.Target);
        var lines = MacroVariables.Lines(s, file);
        if (lines.Count == 0) throw new InvalidOperationException("The data list is empty.");
        // Steps are copied when settings change, so a list is known by what is in it.
        string list = string.Join('\n', _macro, name.ToUpperInvariant(), file ?? s.Text);
        if (!_common.Lines.TryGetValue(list, out int next)) next = s.Keep == true ? player.Variables[list] : 0;
        if (next >= lines.Count && s.StartOver == true) next = 0;
        if (next < lines.Count) SetVariable(name, lines[next++]);
        else if (s.Label != null) _goTo = s.Label;
        else if (s.GoOn != true) throw new EndException();
        _common.Lines[list] = next;
        // The next time begins from the top when this one got to the end.
        if (s.Keep == true) player.Variables[list] = next >= lines.Count ? 0 : next;
    }

    IDeviceControl Devices => player.Devices ?? throw new InvalidOperationException("Devices can't be used here.");

    async Task<bool> IsSo(MacroStep s) => await Holds(Filled(s)) != (s.Not == true);

    async Task<bool> Holds(MacroStep s)
    {
        switch (s.Kind)
        {
            case StepKind.IfWindow: return SeesWindow(s);
            case StepKind.IfWindowActive: return SeesWindow(s, true);
            case StepKind.IfFile: return FileExists(s.Target);
            case StepKind.IfVariable: return player.Variables.Matches(s);
            case StepKind.IfProfile: return await Devices.IsActive(s.Part, s.Profile, stop);
            case StepKind.IfDevice: return await Devices.IsConnected(s.Part, stop);
            case StepKind.IfProgram: return Desk.ProgramRuns(s);
            case StepKind.IfBattery or StepKind.IfCharging:
                IReadOnlyList<BatteryLevel> levels = s.Part == DeviceIds.Computer ? Desk.ComputerBattery() is { } own ? [own] : [] : [.. await Devices.Batteries(s.Part, stop)];
                // Of many devices it is the one that makes it so.
                if (levels.Count > 0 && levels.FirstOrDefault(l => Conditions.BatteryIs(s, [l]), levels[0]) is var level) SaveAll(s, level.Percent, level.Charging ? "yes" : "no");
                return Conditions.BatteryIs(s, levels);
            case StepKind.IfNetwork: return Desk.IsOnline(s.Network ?? NetworkKind.Internet);
            case StepKind.IfLoad:
                int? load = await Desk.Load(s.Load ?? Load.Cpu, stop);
                if (load is { } measured) Save(s.Variable, measured);
                return Conditions.LoadIs(s, load);
            case StepKind.IfTime: return ClockTime.IsNow(s, DateTime.Now);
            case StepKind.IfIdle:
                long idle = Desk.IdleTime();
                Save(s.Variable, idle / 1000);
                return idle >= Clamp(s.Ms);
            case StepKind.IfClipboard: return Desk.ClipboardMatches(s);
            case StepKind.IfPing:
                if (await Desk.ServerAnswers(s, stop) is not { } took) return false;
                Save(s.Variable, took);
                return true;
            case StepKind.IfWifi or StepKind.IfBluetooth: return await Desk.Network.IsConnected(NetworkSteps.Of(s), s.Target ?? "", stop);
            case StepKind.IfNearWifi or StepKind.IfNearBluetooth:
                var near = await Desk.Network.Find(s, stop);
                if (s.Kind == StepKind.IfNearWifi && MacroVariables.Clean(s.Variable).Length > 0) SetVariable(s.Variable, Percent(near?.Signal ?? 0));
                return near != null;
            case StepKind.IfSignal: return NetworkSteps.IsBetween(s, Signal(s));
            case StepKind.IfDns:
                if (await Desk.AddressFromDns(s, stop) is not { } ip) return false;
                if (MacroVariables.Clean(s.Variable).Length > 0) SetVariable(s.Variable, ip.ToString());
                return true;
            case StepKind.IfAsk: return await Answered(s, over => Desk.AskYesNo(s.Text ?? "", over)) is (true, var answer) ? answer : NotAnswered(s);
            case StepKind.IfVoice:
                if (s.Aloud != true) Interlocked.Increment(ref _common.Answering);
                try { return await Talking.Ask(s, Voice, Desk, until => Talking.Say(player.Speaker, player.Sounds, s, gate, until), () => gate.On, null, stop) ?? NotAnswered(s); }
                finally { if (s.Aloud != true) Interlocked.Decrement(ref _common.Answering); }
            case StepKind.IfPixel:
                if (!Desk.PixelMatches(s)) return false;
                if (s.MoveThere == true) await Go(Desk.SpotOf(s), s.Wander);
                return true;
            case StepKind.IfText:
                var text = Desk.FindText(s, stop);
                SaveNumber(s, text?.Places.Count ?? 0);
                if (text == null) return false;
                await GoToOne(s, text.Places, _ => text.Text);
                return true;
            case StepKind.IfCode:
                if (Desk.FindCode(s) is not { } code) return false;
                if (MacroVariables.Clean(s.Variable).Length > 0) SetVariable(s.Variable, code.Text);
                await GoToFound(s, code.Area);
                return true;
            case StepKind.IfObject:
                await Desk.PrepareObjects(_ => { }, stop);
                var objects = Desk.FindObjects(s, stop);
                SaveNumber(s, objects.Count);
                if (objects.Count == 0) return false;
                await GoToObject(s, objects);
                return true;
            default:
                if (Desk.FindImage(s, stop) is not { } found) return false;
                await GoToFound(s, found);
                return true;
        }
    }

    /// <summary>No answer in time is a No, like closing the window, unless the step says something else.</summary>
    bool NotAnswered(MacroStep s)
    {
        if (s.LateBranch != null)
        {
            Branches.Start(s.LateBranch);
            if (s.Label == null && s.GoOn == false) throw new EndListException();
        }
        return s.Label != null ? throw new GoToException(s.Label) : s.GoOn == false ? throw new InvalidOperationException("The question was not answered in time.") : false;
    }

    public static bool FileExists(string? path) => FilePath(path) is { Length: > 0 } p && (File.Exists(p) || Directory.Exists(p));

    internal static string FilePath(string? typed) => Environment.ExpandEnvironmentVariables((typed ?? "").Trim().Trim('"'));

    static void Transfer(MacroStep s)
    {
        string from = FilePath(s.Target), to = FilePath(s.To);
        if (from.Length == 0 || to.Length == 0) throw new InvalidOperationException("Choose which file, and where it goes.");
        if (!File.Exists(from)) throw new InvalidOperationException($"The file {from} was not found.");
        if (Directory.Exists(to) || to.EndsWith('\\') || to.EndsWith('/')) to = Path.Combine(to, Path.GetFileName(from));
        if (Path.GetFullPath(from).Equals(Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase)) return;
        if (Path.GetDirectoryName(to) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
        // Moving to another drive copies first and deletes only when that went well.
        if (s.Kind == StepKind.MoveFile) File.Move(from, to, true);
        else File.Copy(from, to, true);
    }

    Task Play(MacroStep s, bool keep) => NeedsInput(s) ? Alone(() => DoStep(s, keep)) : DoStep(s, keep);

    async Task DoStep(MacroStep s, bool keep)
    {
        int ms = Clamp(s.Ms);
        string window = string.IsNullOrWhiteSpace(s.Target) ? s.Title ?? "" : s.Target;
        switch (s.Kind)
        {
            case StepKind.KeyPress or StepKind.KeyDown or StepKind.KeyUp:
                if (InputKeys.Find(s.Key) is { } key) await Press(s, key, StepKind.KeyPress, StepKind.KeyDown, keep);
                break;
            case StepKind.Click or StepKind.MouseDown when s.Image != null: await GoToPicture(s); await Press(s, s.Button ?? MouseButton.Left, StepKind.Click, StepKind.MouseDown, keep); break;
            case StepKind.Click or StepKind.MouseDown or StepKind.MouseUp:
                await GoToSpot(s);
                await Press(s, s.Button ?? MouseButton.Left, StepKind.Click, StepKind.MouseDown, keep);
                break;
            case StepKind.GamepadPress or StepKind.GamepadDown or StepKind.GamepadUp:
                await ConnectGamepad();
                await Press(s, s.Gamepad ?? GamepadButton.Cross, StepKind.GamepadPress, StepKind.GamepadDown, keep);
                // Without a pause, the same button twice would look like one long press.
                if (!keep && s.Kind == StepKind.GamepadPress) await Task.Delay(MacroPlayer.GamepadTap, stop);
                break;
            case StepKind.GamepadStick:
                await ConnectGamepad();
                await MoveStick(s, ms, keep);
                break;
            case StepKind.MouseMove: await Go(Spot(s), s.Wander, s.RandomPixels); break;
            case StepKind.MouseDrag: await Drag(s); break;
            case StepKind.MousePath:
                foreach (var p in MouseTrail.Parse(s.Trail))
                {
                    await Pause(p.Ms);
                    await Sure(() => sender.MoveMouse(p.X, p.Y));
                }
                break;
            case StepKind.MouseDpi: (player.ChangeDpi ?? throw new InvalidOperationException("No supported mouse is connected."))(slot.Split(':')[0], s.Count ?? 800); break;
            case StepKind.SteamMouse: (player.SteamMouse ?? throw new InvalidOperationException("No Steam Controller is connected."))(s.Turn ?? Turn.Toggle); break;
            case StepKind.StickMouse: (player.StickMouse ?? throw new InvalidOperationException("No game controller is connected."))(s.Turn ?? Turn.Toggle); break;
            case StepKind.KeyLight: (player.KeyLights ?? throw new InvalidOperationException("No keyboard with lights that can be changed is connected."))(s); break;
            case StepKind.PadShow: await PlayShow(s); break;
            case StepKind.Headset: (player.Headset ?? throw new InvalidOperationException("The headset is not connected.")).Change(s.Headset ?? HeadsetChange.Noise, s.Count ?? HeadsetSession.Next); break;
            case StepKind.ChangeProfile: await Devices.Change(s.Part, s.Profile, stop); break;
            case StepKind.Obs: await (player.Obs ?? throw new InvalidOperationException("OBS can't be used here.")).Do(s, stop); break;
            case StepKind.Discord: await (player.Discord ?? throw new InvalidOperationException("Discord can't be used here.")).Do(s, stop); break;
            case StepKind.Record:
                if (await (player.Clips ?? throw new InvalidOperationException("Sound can't be recorded here.")).Do(s, stop, t => player.Recorded(slot, t)) is { } recording) Save(s.Variable, recording);
                break;
            case StepKind.RecordScreen:
                var films = player.ScreenRecorder ?? throw new InvalidOperationException("The screen can't be recorded here.");
                Area? wanted = null;
                if (s.Area == SearchArea.Drawn && films.Begins(s) && (wanted = await AreaToRead(s)) == null) break;
                if (await films.Do(s, wanted, stop) is { } film) Save(s.Variable, film);
                break;
            case StepKind.SaveLast: (player.Clips ?? throw new InvalidOperationException("Sound can't be recorded here.")).SaveLast(); break;
            case StepKind.PlayClip:
                string clip = player.Clips?.Latest() ?? throw new InvalidOperationException("There is no clip to play yet. Record one first.");
                player.PlaySound(slot, clip, Math.Clamp(s.Volume ?? 100, 0, 100));
                break;
            case StepKind.Scroll:
                await GoToSpot(s.X == null ? new() : s);
                int by = 120 * Math.Clamp(s.Notches, -100, 100);
                if (s.Sideways == true) sender.Scroll(0, by);
                else sender.Scroll(by, 0);
                break;
            case StepKind.Office:
                // It stays as it is when it is in front, because the program can have many windows.
                if (s.ToFront == true && !Desk.IsWindowInFront(s.Target ?? "", "")) sender.Focus(s.Target ?? "", "");
                goto case StepKind.Shortcut;
            case StepKind.Shortcut:
                var keys = (s.Shortcut ?? []).Select(InputKeys.Find).OfType<InputKey>().ToList();
                foreach (var k in keys) held.Down(k);
                if (keep) break;
                await Task.Delay(MacroPlayer.Tap, stop);
                foreach (var k in Enumerable.Reverse(keys)) held.Up(k);
                break;
            case StepKind.Text:
                // Up to version 0.11 there was no choice, and typing was always finished first.
                // It would stand still whenever a debugged macro waits for the next step, so there it is finished first.
                if (s.Finish == false && ms > 0 && options?.Debug == null) await Beside(s, () => Type(s.Text ?? "", ms));
                else await Type(s.Text ?? "", ms);
                break;
            case StepKind.TypeSecret:
                if (string.IsNullOrEmpty(s.Secret)) throw new InvalidOperationException("No hidden text is written in the step. Hidden texts are left out of backups and exports.");
                await Type((player.Reveal ?? throw new InvalidOperationException("Hidden texts can't be opened here."))(s.Secret), ms);
                break;
            case StepKind.ChangeText: SetVariable(s.Variable, TextWork.Do(s)); break;
            case StepKind.ReadFile: SetVariable(s.Variable, await Task.Run(() => FileWork.Read(FilePath(s.Target)), stop)); break;
            case StepKind.ListFolder: SetVariable(s.Variable, await Task.Run(() => FileWork.List(FilePath(s.Target), s.Arguments, s.Details == true, s.AllMatches == true), stop)); break;
            case StepKind.MakeFolder: FileWork.Make(FilePath(s.Target)); break;
            case StepKind.Zip: await Beside(s, () => Task.Run(() => FileWork.Zip(FilePath(s.Target), FilePath(s.To), stop), CancellationToken.None)); break;
            case StepKind.Unzip: await Beside(s, () => Task.Run(() => FileWork.Unzip(FilePath(s.Target), FilePath(s.To), s.Append != true), CancellationToken.None)); break;
            case StepKind.ReadExcel:
                var cells = await Task.Run(() => OfficeFiles.Read(FilePath(s.Target), s), stop);
                if (s.Cells == ExcelPart.Row) SetRow(s.Variable, cells);
                else SetVariable(s.Variable, cells[0]);
                break;
            case StepKind.WriteExcel:
                string book = FilePath(s.Target);
                if (book.Length == 0) throw new InvalidOperationException("No Excel file is chosen.");
                if (!OfficeFiles.IsExcel(book)) throw new InvalidOperationException("The name of the Excel file must end in .xlsx.");
                if (!File.Exists(book) && s.CreateMissing != true) throw new InvalidOperationException($"The file {book} does not exist.");
                if (Path.GetDirectoryName(Path.GetFullPath(book)) is { Length: > 0 } at) Directory.CreateDirectory(at);
                await Task.Run(() => MacroVariables.ChangeOffice(book, old => OfficeFiles.Write(book, old, s)), CancellationToken.None);
                break;
            case StepKind.SystemVolume:
                if (MacroVariables.Clean(s.Variable).Length > 0 && Desk.SystemVolume() is { } before) Save(s.Variable, before);
                Desk.SetSystemVolume(s.Volume, s.Turn ?? Turn.Toggle);
                break;
            case StepKind.MuteMicrophone: Desk.SetMicrophone(s.Turn ?? Turn.Toggle); break;
            case StepKind.SoundDevice: Desk.UseSoundDevice(s.Target ?? "", s.Playing != false); break;
            case StepKind.Brightness: await Desk.SetBrightness(Math.Clamp(s.Volume ?? 100, 0, 100), stop); break;
            case StepKind.ScreenOff: Desk.TurnScreenOff(); break;
            case StepKind.DarkMode: Desk.SetDarkMode(s.Turn ?? Turn.Toggle); break;
            case StepKind.KeepAwake: Desk.KeepAwake(s.Turn ?? Turn.Toggle); break;
            case StepKind.DiscordMessage: await (player.Messages ?? throw new InvalidOperationException("Messages can't be sent here.")).ToDiscord(s.Title, s.Text ?? "", Attached(s), stop); break;
            case StepKind.Email: await SendMail(s); break;
            case StepKind.MakeCode: await MakeCode(s); break;
            case StepKind.CameraPicture:
                var photos = player.Screenshots ?? throw new InvalidOperationException("Pictures can't be saved here.");
                Save(s.Variable, photos.Save(await Task.Run(() => Desk.TakePhoto(s.Device, stop), stop), s));
                break;
            case StepKind.TypeDate: sender.Text(DateTime.Now.ToString(string.IsNullOrEmpty(s.Format) ? "yyyy-MM-dd HH:mm" : s.Format, System.Globalization.CultureInfo.InvariantCulture)); break;
            case StepKind.Wait:
                int least = Clamp(s.RandomMinMs), most = Math.Max(least, Clamp(s.RandomMs));
                await Pause(ms + Random.Shared.Next(least, most + 1));
                break;
            case StepKind.WaitWindow: await Expect(s, () => SeesWindow(s) != (s.Not == true), $"The window {window} did not {(s.Not == true ? "close" : "appear")} in time."); break;
            case StepKind.WaitProcess: await Expect(s, () => Desk.IsRunning(s.Target ?? "") != (s.Not == true), $"The program {s.Target} did not {(s.Not == true ? "close" : "start")} in time."); break;
            case StepKind.WaitInput: await WaitInput(s); break;
            case StepKind.WaitScreen: await WaitChange(s, "Nothing changed on the screen in time."); break;
            case StepKind.WaitClipboard: await WaitChange(s, "Nothing was copied to the clipboard in time."); break;
            case StepKind.WaitFile: await WaitChange(s, $"The file {s.Target} did not {s.Event switch { FileEvent.Appears => "appear", FileEvent.Gone => "go away", _ => "change" }} in time."); break;
            case StepKind.WaitTime: await WaitTime(s); break;
            case StepKind.Launch:
                var opened = sender.Launch(s.Target ?? "", s.Arguments ?? "", s.AsAdmin == true);
                if (s.Finish == true && !await Until(opened, OpenTime)) throw new InvalidOperationException($"{s.Target} did not open in 30 seconds.");
                break;
            case StepKind.PowerShell: await Beside(s, () => RunCommand(s)); break;
            case StepKind.Url: sender.Launch(MacroPlayer.WebAddress(s.Target ?? ""), ""); break;
            case StepKind.CopyFile or StepKind.MoveFile: await Beside(s, () => Task.Run(() => Transfer(s), CancellationToken.None)); break;
            case StepKind.DeleteFile:
                if (!FileExists(s.Target)) throw new InvalidOperationException($"The file {s.Target} was not found.");
                Desk.Recycle(FilePath(s.Target));
                break;
            case StepKind.Focus: sender.Focus(s.Target ?? "", s.Title ?? ""); break;
            case StepKind.PlaceWindow: Desk.PlaceWindow(s.Target ?? "", s.Title ?? "", s.X, s.Y, s.Width, s.Height); break;
            case StepKind.ChangeWindow:
                Desk.ChangeWindow(s.Target ?? "", s.Title ?? "", s.Change ?? WindowChange.Minimize, s.Turn ?? Turn.Toggle, s.Count ?? IDesktop.UsualSeeThrough);
                break;
            case StepKind.CloseWindow: Desk.CloseWindow(s.Target ?? "", s.Title ?? ""); break;
            case StepKind.ClearClipboard: Desk.SetClipboard(null); break;
            case StepKind.SetClipboard: Desk.SetClipboard(s.Text ?? ""); break;
            case StepKind.PasteClipboard:
                held.Down(InputKeys.Find("ControlLeft")!);
                await Hold(InputKeys.Find("KeyV")!, MacroPlayer.Tap);
                held.Up(InputKeys.Find("ControlLeft")!);
                break;
            case StepKind.WaitPixel:
                bool ready = false;
                await Expect(s, () => ready = Desk.PixelReady(s), $"The pixel at {s.X ?? 0}, {s.Y ?? 0} did not {(s.Not == true ? "change from" : "get")} the color {s.Color} in time.");
                if (ready && s.MoveThere == true) await Go(Desk.SpotOf(s), s.Wander);
                break;
            case StepKind.FindPixel:
                (int X, int Y)? pixel = null;
                await Expect(s, () => (pixel = Desk.FindPixel(s)) != null, $"The color {s.Color} was not found.");
                if (pixel is var (px, py)) await GoToFound(s, new(px, py, 1, 1));
                break;
            case StepKind.FindImage:
                Area? image = null;
                await Expect(s, () => (image = Desk.FindImage(s, stop)) != null, "The image was not found on the screen.");
                if (image is { } found) await GoToFound(s, found);
                break;
            case StepKind.WaitImage when s.Not == true: await Expect(s, () => Desk.ImageGone(s, stop), "The image did not go away in time."); break;
            case StepKind.WaitImage:
                Area? seen = null;
                await Expect(s, () => (seen = Desk.FindImage(s, stop)) != null, "The image did not appear in time.");
                if (seen is { } there) await GoToFound(s, there);
                break;
            case StepKind.FindText:
                FoundText? text = null;
                await Expect(s, () =>
                {
                    text = Desk.FindText(s, stop);
                    SaveNumber(s, text?.Places.Count ?? 0);
                    return text != null;
                }, $"The text {string.Join(" or ", (s.Texts ?? []).Where(t => t.Trim().Length > 0).Select(t => $"\"{t.Trim()}\""))} was not found on the screen.");
                if (text != null) await GoToOne(s, text.Places, _ => text.Text);
                break;
            case StepKind.ScanCode:
                ScreenCode? code = null;
                await Expect(s, () => (code = Desk.FindCode(s)) != null, "No barcode or QR code was found on the screen.");
                if (code == null) break;
                SaveFound(s, code.Text);
                await GoToFound(s, code.Area);
                break;
            case StepKind.ReadText: await ReadText(s); break;
            case StepKind.ReadCode:
                if (await AreaToRead(s) is not { } part) break;
                if (Desk.CodeToRead(s, part) is { } read) SaveFound(s, read.Text);
                else TimeRanOut(s, "No barcode or QR code was found on the screen.");
                break;
            case StepKind.FindObject: await FindObject(s); break;
            case StepKind.WaitObject: await WaitObject(s); break;
            case StepKind.ScanObjects: await ScanObjects(s); break;
            case StepKind.Screenshot:
                var shots = player.Screenshots ?? throw new InvalidOperationException("Screenshots can't be taken here.");
                string? picture = s.Area != SearchArea.Drawn ? shots.Take(Desk, s) : await AreaToRead(s) is { } shot ? shots.Take(Desk, s, shot) : null;
                if (picture != null) Save(s.Variable, picture);
                break;
            case StepKind.Media: sender.Media(s.Media ?? MediaAction.PlayPause); break;
            case StepKind.Sound when !string.IsNullOrWhiteSpace(s.Target): player.PlaySound(slot, s.Target, Math.Clamp(s.Volume ?? 100, 0, 100), s); break;
            case StepKind.AppVolume:
                if (!Desk.ChangeSound(s.Target ?? "", s.Volume, s.Turn ?? Turn.Toggle)) TimeRanOut(s, $"{ProgramRule.NameOf(s.Target ?? "")} has no volume in Windows now. It must be open and have played something.");
                break;
            case StepKind.StopSounds: player.Sounds?.Stop(); break;
            case StepKind.PadColor: foreach (var p in player.Pads.For(slot).Take(1)) p.Recolor(slot, s.Color, s.Effect ?? PadEffect.Steady); break;
            case StepKind.PadPage when s.Page != null: foreach (var p in player.Pads.For(slot, p => p.HasPage(s.Page))) p.GoToPage(s.Page); break;
            case StepKind.DeckStealth: foreach (var d in player.Decks.For(slot)) d.ToggleStealth(); break;
            case StepKind.DeckPage:
                string to = s.Page ?? DeckPage.Next;
                foreach (var d in player.Decks.For(slot, d => d.HasPage(to))) d.GoToPage(to);
                break;
            case StepKind.PadStealth: foreach (var p in player.Pads.For(slot)) p.ToggleStealth(); break;
            case StepKind.CreateVariable:
                if (s.Keep != true && s.Remember != true || player.Variables.Get(s.Variable) == null) SetVariable(s.Variable, s.Text ?? "");
                if (s.Remember == true) player.Variables.Remember(s.Variable);
                break;
            case StepKind.SetVariable:
                if (s.CreateMissing != true) ValueOf(s.Variable);
                SetVariable(s.Variable, s.FromClipboard == true ? Desk.ClipboardText() : s.Text ?? "");
                break;
            case StepKind.Calculate:
                if (s.CreateMissing != true) ValueOf(s.Variable);
                SetVariable(s.Variable, new Calculator(player.Variables.Get).Work(s.Text));
                break;
            case StepKind.SaveVariable when s.To == null: Desk.SetClipboard(ValueOf(s.Variable)); break;
            case StepKind.SaveVariable: SaveToFile(s, ValueOf(s.Variable)); break;
            case StepKind.DataList: NextLine(s); break;
            case StepKind.SaveLoad:
                var what = s.Load ?? Load.Cpu;
                SetVariable(s.Variable, $"{await Desk.Load(what, stop) ?? throw new InvalidOperationException($"Windows does not tell the {what.What()} of this computer.")}");
                break;
            case StepKind.Ask: await Ask(s, over => Desk.AskText(s.Text ?? "", s.Arguments ?? "", over)); break;
            case StepKind.Choose:
                if (s.Choice is null or ChoiceOf.List && Choices.Lines(s).Count == 0) throw new InvalidOperationException("The list has nothing to choose from.");
                await Ask(s, over => Desk.Choose(s, over));
                break;
            case StepKind.ReadZone: SetVariable(s.Variable, ClockTime.Zone(s.Format)); break;
            case StepKind.WheelMenu: (player.OpenWheel ?? throw new InvalidOperationException("The wheel menu is only in DeviceMacro itself."))(); break;
            case StepKind.Notify:
                // It is only news, so a macro that can't tell it goes on. The problem is told when the macro ends.
                try { Desk.Notify(s.Title ?? "", s.Text ?? "", s.Silent == true); }
                catch (Exception e) { _background.Add(Task.FromException(e)); }
                break;
            case StepKind.WaitVoice: await WaitVoice(s); break;
            case StepKind.Dictate: await Dictate(s); break;
            case StepKind.WaitSound:
                var hearing = player.Hearing ?? throw new InvalidOperationException("Sounds can't be heard here.");
                int which = await hearing.Wait(s, stop, () => gate.On);
                if (which < 0) TimeRanOut(s, "The sound was not heard in time.");
                else if (MacroVariables.Clean(s.Variable).Length > 0) SetVariable(s.Variable, s.Hear!.Clips[which].Name);
                break;
            // Like a text that is typed, it would stand still whenever a debugged macro waits for the next step.
            case StepKind.Speak when s.Finish == true || options?.Debug != null: await Talking.Say(player.Speaker, player.Sounds, s, gate, stop); break;
            case StepKind.Speak: await Beside(s, () => Talking.Say(player.Speaker, player.Sounds, s, gate, stop)); break;
            case StepKind.Message: await Desk.Message(s.Text ?? "", stop); break;
            case StepKind.VirtualDesktop: await ChangeDesktop(s); break;
            case StepKind.PrintWindow: await Desk.Print(Desk.LookAtFront(), "DeviceMacro page", s.Printer, stop); break;
            case StepKind.Print: await Desk.Print(MacroFiles.ToPrint(s.Target), s.Printer, stop); break;
            case StepKind.Wifi or StepKind.Bluetooth: await Desk.Network.Switch(NetworkSteps.Of(s), s.Turn ?? Turn.Toggle, stop); break;
            case StepKind.ConnectWifi or StepKind.ConnectBluetooth: await Connect(s); break;
            case StepKind.ReadSignal: SetVariable(s.Variable, Percent(Desk.Network.WifiSignal())); break;
            case StepKind.ScanWifi or StepKind.ScanBluetooth: SetVariable(s.Variable, await Desk.Network.Scan(s, stop)); break;
            case StepKind.WaitSignal: await Expect(s, () => NetworkSteps.IsBetween(s, Signal(s)) != (s.Not == true), "The strength of Wi-Fi did not change enough in time."); break;
            case StepKind.WakeComputer:
                var mac = NetworkSteps.MacToWake(s);
                // A loop without waits must not fill the network.
                await ServerPing.Pace("wake " + mac, stop);
                await Desk.Network.Wake(mac, stop);
                break;
            case StepKind.ScreenKeyboard: await Desk.ScreenKeyboard(s.Turn ?? Turn.Toggle, stop); break;
            case StepKind.Wallpaper: await Desk.Wallpaper(MacroFiles.ToShow(s.Target), s.Fit ?? WallpaperFit.Fill, s.Count, stop); break;
            case StepKind.StartMacro:
                if (s.MacroId == null || !player.Library.TryGetValue(s.MacroId, out var beside)) throw new InvalidOperationException("The macro to run does not exist any more.");
                player.StartBeside(beside);
                break;
            case StepKind.StopOtherMacro:
                if (string.IsNullOrEmpty(s.MacroId)) throw new InvalidOperationException("No macro to stop is chosen.");
                player.StopMacro(s.MacroId);
                break;
            case StepKind.WriteLog: player.Log?.Invoke(s.Text ?? ""); break;
            case StepKind.Power: Desk.Power(s.Power ?? PowerAction.Lock); break;
        }
    }

    static string Percent(int number) => number.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The strength of Wi-Fi now, which the variable of the step gets too.</summary>
    int Signal(MacroStep s)
    {
        int now = Desk.Network.WifiSignal();
        if (MacroVariables.Clean(s.Variable).Length > 0) SetVariable(s.Variable, Percent(now));
        return now;
    }

    /// <summary>Connects to a Wi-Fi network or a Bluetooth device in the time limit of the step, which stands still while the macro is paused.</summary>
    async Task Connect(MacroStep s)
    {
        string name = NetworkSteps.NameToConnect(s), why = $"{name} did not connect in time.";
        int timeout = Clamp(s.TimeoutMs);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var work = Desk.Network.Connect(s, failed => Volatile.Write(ref why, failed), over.Token);
        await Task.WhenAny(work, Rest(timeout > 0 ? timeout : Timeout.Infinite, over.Token));
        over.Cancel();
        try
        {
            await work;
            return;
        }
        catch (OperationCanceledException) { stop.ThrowIfCancellationRequested(); }
        catch (Exception e) when (e is not OutOfMemoryException) { why = e.Message; }
        TimeRanOut(s, why);
    }

    /// <summary>Uses the shortcuts of Windows, because programs have no lasting way to change the desktop.</summary>
    async Task ChangeDesktop(MacroStep s)
    {
        Task Next() => PressTogether("MetaLeft", "ControlLeft", "ArrowRight");
        Task Previous() => PressTogether("MetaLeft", "ControlLeft", "ArrowLeft");
        switch (s.Desktop ?? DesktopAction.Next)
        {
            case DesktopAction.Next: await Next(); break;
            case DesktopAction.Previous: await Previous(); break;
            case DesktopAction.New: await PressTogether("MetaLeft", "ControlLeft", "KeyD"); break;
            case DesktopAction.Close: await PressTogether("MetaLeft", "ControlLeft", "F4"); break;
            case DesktopAction.TaskView: await PressTogether("MetaLeft", "Tab"); break;
            case DesktopAction.GoTo:
                int to = Math.Max(1, s.Count ?? 1);
                while (true)
                {
                    var (now, count) = Desk.VirtualDesktops() ?? throw new InvalidOperationException("Windows did not tell which virtual desktop is open.");
                    if (now == to) break;
                    if (to > count) throw new InvalidOperationException($"There is no virtual desktop {to}. {(count == 1 ? "Only one is" : $"{count} are")} open.");
                    await (now < to ? Next() : Previous());
                    if (!await Until(() => Desk.VirtualDesktops()?.Current != now, 3000)) throw new InvalidOperationException("Windows did not change the virtual desktop.");
                }
                break;
        }
    }

    async Task PressTogether(params string[] ids)
    {
        var keys = ids.Select(id => InputKeys.Find(id)!).ToList();
        foreach (var k in keys) held.Down(k);
        await Task.Delay(MacroPlayer.Tap, stop);
        foreach (var k in Enumerable.Reverse(keys)) held.Up(k);
    }

    async Task RunCommand(MacroStep s)
    {
        if (await Desk.PowerShell(s.Text ?? "", s.AsAdmin == true, stop, MacroVariables.Own(s).Count > 0 ? said => Save(s.Variable, said) : null) is not { } failure) return;
        // The macro is already somewhere else when it did not wait, so only a step that waits can choose where it goes.
        if (s.Finish == true) TimeRanOut(s, failure);
        else throw new InvalidOperationException(failure);
    }

    (int X, int Y) Spot(MacroStep s) => s.InWindow == true ? Desk.SpotOf(s) : (s.X ?? 0, s.Y ?? 0);

    /// <summary>The part of the screen that a step reads, which the person draws first if the step asks for it. Null when they did not, and then the step's choice for that has been followed.</summary>
    async Task<Area?> AreaToRead(MacroStep s)
    {
        if (s.Area != SearchArea.Drawn) return Desk.AreaOf(s);
        var drawn = await Drawn(Clamp(s.TimeoutMs));
        if (drawn is { } a) return a.Within(Desk.Screens());
        TimeRanOut(s, "No area was drawn on the screen.");
        return null;
    }

    /// <summary>A pause takes the sheet that is drawn on away, because the computer is the person's own meanwhile. After it they can draw in the time that was left.</summary>
    /// <param name="timeout">In milliseconds. 0 is without a limit.</param>
    async Task<Area?> Drawn(int timeout)
    {
        double left = timeout;
        while (true)
        {
            await Halt();
            using var over = CancellationTokenSource.CreateLinkedTokenSource(stop);
            long since = Environment.TickCount64;
            Area? drawn = null;
            Interlocked.Increment(ref _common.Answering);
            try
            {
                var drawing = Desk.DrawArea((int)left, over.Token);
                if (await Task.WhenAny(drawing, gate.Pausing) != drawing) over.Cancel();
                drawn = await drawing;
            }
            catch (OperationCanceledException) when (over.IsCancellationRequested) { }
            finally { Interlocked.Decrement(ref _common.Answering); }
            stop.ThrowIfCancellationRequested();
            if (drawn != null || !over.IsCancellationRequested) return drawn;
            if (timeout > 0) left = Math.Max(1000, left - (Environment.TickCount64 - since));
        }
    }

    /// <summary>Saves all the text of an area. What was saved before stays when there is none.</summary>
    async Task ReadText(MacroStep s)
    {
        if (await AreaToRead(s) is not { } area) return;
        string text = area.IsEmpty ? "" : ScreenText.Of(Desk.ReadText(area, stop), s.CleanText == true);
        if (text.Length == 0) TimeRanOut(s, "No text was found on the screen.");
        else SaveFound(s, text);
    }

    async Task FindObject(MacroStep s)
    {
        // A download must not use up the time of the step.
        await Desk.PrepareObjects(_ => { }, stop);
        List<ScreenObject> places = [];
        bool found = await Until(() => (places = Desk.FindObjects(s, stop)).Count > 0, Clamp(s.TimeoutMs));
        SaveNumber(s, places.Count);
        if (found) await GoToObject(s, places);
        else TimeRanOut(s, $"{(s.Texts is { Count: > 0 } names ? $"No {string.Join(" or ", names)}" : "No object")} was found on the screen.");
    }

    Task GoToObject(MacroStep s, List<ScreenObject> found) => GoToOne(s, [.. found.Select(o => o.Area)], a => found.First(o => o.Area == a).Name);

    async Task WaitObject(MacroStep s)
    {
        await Desk.PrepareObjects(_ => { }, stop);
        List<ScreenObject> places = [];
        // An empty area is a window that can't be seen now, which does not tell that the object has gone.
        bool so = await Until(() => (places = Desk.FindObjects(s, stop)).Count > 0 ? s.Not != true : s.Not == true && !Desk.AreaOf(s).IsEmpty, Clamp(s.TimeoutMs), heavy: true);
        if (!so) TimeRanOut(s, $"{(s.Texts is { Count: > 0 } names ? $"The {string.Join(" or ", names)}" : "The object")} did not {(s.Not == true ? "go away" : "appear")} in time.");
        else if (s.Not != true)
        {
            SaveNumber(s, places.Count);
            await GoToObject(s, places);
        }
    }

    /// <summary>Saves how many objects or texts were found. None is a number too, so that a macro can go on and compare it.</summary>
    void SaveNumber(MacroStep s, int count)
    {
        if (MacroVariables.Clean(s.Variable).Length > 0) SetVariable(s.Variable, count.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Tells and saves what is in an area. What was saved before stays when there is nothing, unless only the number is saved.</summary>
    async Task ScanObjects(MacroStep s)
    {
        await Desk.PrepareObjects(_ => { }, stop);
        if (await AreaToRead(s) is not { } area) return;
        List<ScreenObject> found = area.IsEmpty ? [] : [.. ScreenObjects.SureOf(Desk.FindObjects(area, stop), s)];
        var what = s.Objects ?? ObjectList.NamesAndNumbers;
        if (found.Count > 0 || what == ObjectList.Number) SaveFound(s, ScreenObjects.Of(found, what));
        if (found.Count == 0) TimeRanOut(s, "No objects were recognized on the screen.");
        else if (s.Tell == true) await Desk.Message(ScreenObjects.Of(found, ObjectList.NamesAndNumbers), stop);
    }

    /// <summary>Puts the answer in the variable of the step. Without an answer the variable stays as it was.</summary>
    async Task Ask(MacroStep s, Func<CancellationToken, Task<string?>> question)
    {
        var (inTime, answer) = await Answered(s, question);
        if (answer != null) SetVariable(s.Variable, answer);
        else if (!inTime) TimeRanOut(s, "The question was not answered in time.");
        else if (s.LateBranch != null) TimeRanOut(s, "");
        // Giving up is what the person wanted, so it is not told as a problem.
        else if (s.Label != null) _goTo = s.Label;
        else if (s.GoOn != true) throw new EndException();
    }

    /// <summary>Waits for the person's answer in the time limit of the step. The question stays in sight when the macro is paused, and the time limit stands still.</summary>
    async Task<(bool InTime, T? Answer)> Answered<T>(MacroStep s, Func<CancellationToken, Task<T>> question)
    {
        int timeout = Clamp(s.TimeoutMs);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop);
        Interlocked.Increment(ref _common.Answering);
        try
        {
            var asking = question(over.Token);
            await Task.WhenAny(asking, Rest(timeout > 0 ? timeout : Timeout.Infinite, over.Token));
            over.Cancel();
            // Also when it is too late, the window must be gone before the next step.
            try { return (true, await asking); }
            catch (OperationCanceledException) { }
        }
        finally { Interlocked.Decrement(ref _common.Answering); }
        stop.ThrowIfCancellationRequested();
        return (false, default);
    }

    VoiceCommands Voice => player.Voice ?? throw new InvalidOperationException("Voice commands can't be heard here.");

    /// <summary>Saves which one of the words was said. Of many forms of a word it is the first one.</summary>
    async Task WaitVoice(MacroStep s)
    {
        List<string> words = [.. (s.Texts ?? []).Where(t => !string.IsNullOrWhiteSpace(t))];
        int heard = await Voice.Listen(s, words, stop, paused: () => gate.On);
        if (heard < 0) TimeRanOut(s, "No voice command was heard in time.");
        else if (MacroVariables.Clean(s.Variable).Length > 0) SetVariable(s.Variable, words[heard].Split(',').First(w => w.Trim().Length > 0).Trim());
    }

    /// <summary>Saves what the person says. When they say nothing in time, the variable and the file stay as they were.</summary>
    async Task Dictate(MacroStep s)
    {
        // Known before the person speaks, or their words would be lost.
        if (s.SaveTo == SaveTo.File) MacroVariables.Check(FilePath(s.To), s.Append == true, s.CreateMissing == true);
        string? text;
        bool finished = false;
        try
        {
            text = await Voice.Dictate(s, stop, () => gate.On, (doing, part) =>
            {
                gate.Doing = part > 0 ? $"{doing} {part * 100:0} %" : doing;
                if (doing == VoiceCommands.SpeakNow) gate.FinishSpeaking = () => Volatile.Write(ref finished, true);
            }, () => Volatile.Read(ref finished));
        }
        finally { (gate.Doing, gate.FinishSpeaking) = (null, null); }
        if (text == null) TimeRanOut(s, "Nothing was said in time.");
        else
        {
            if (MacroVariables.Clean(s.Variable).Length > 0) SetVariable(s.Variable, text);
            if (s.SaveTo == SaveTo.File) SaveToFile(s, text);
            if (s.SaveTo == SaveTo.Typed)
            {
                await Halt();
                await Type(s.SpaceAfter == true ? text + " " : text, 0);
            }
        }
    }

    async Task WaitInput(MacroStep s)
    {
        if (player.Watcher is not { } watcher) throw new InvalidOperationException("This step needs Windows.");
        var came = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Pausing the macro is not what it waits for.
        HashSet<string> own = s.Key == null ? [.. options?.StopKeys ?? [], .. options?.OtherKeys ?? []] : [];
        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using (watcher.Watch(s.Button == null, s.Key == null, e =>
        {
            if (!e.Ours && !gate.On && !(e.Key != null && own.Contains(e.Key)) && e.Down && (e.Kind == SeenKind.Key && (s.Key == null ? s.Button == null : e.Key == s.Key) || e.Kind == SeenKind.Button && (s.Button == null ? s.Key == null : e.Button == s.Button))) came.TrySetResult(e.Kind == SeenKind.Button ? $"{e.Button} mouse button" : e.Key is { } key ? player.Variables.KeyName(key) : e.Other ?? "Unknown key");
            return false;
        }))
        {
            int timeout = Clamp(s.TimeoutMs);
            var first = await Task.WhenAny(came.Task, Rest(timeout > 0 ? timeout : Timeout.Infinite, over.Token));
            over.Cancel();
            stop.ThrowIfCancellationRequested();
            if (first == came.Task) Save(s.Variable, await came.Task);
            else TimeRanOut(s, "Nothing was pressed in time.");
        }
    }
}
