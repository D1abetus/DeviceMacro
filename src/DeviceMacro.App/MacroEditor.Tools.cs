using Avalonia.Controls;
using Avalonia.Input;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>What the right-click menu and the shortcuts do to many steps at once: turning off, groups, stops for Debug, playing a part, find and replace, and the check.</summary>
public sealed partial class MacroEditor
{
    readonly Button _check = new() { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Padding = new(10, 3), MinHeight = 0, Focusable = false };

    /// <summary>The lines of the right-click menu that are about the steps and not about the clipboard.</summary>
    IEnumerable<object> StepActions()
    {
        static KeyGesture Ctrl(Key k) => new(k, KeyModifiers.Control);
        var chosen = _pane.Taken;
        if (chosen.Count == 0) yield break;
        var off = MacroBlocks.Off(Steps);
        bool many = _pane.One < 0;
        int first = chosen[0];
        yield return new Separator();
        yield return Item("Play from here", () => PlayFrom(first));
        yield return Item(many ? "Play the selected steps" : "Play only this", many ? PlayChosen : PlaySelected);
        yield return new Separator();
        yield return Item(chosen.All(i => off[i]) ? "Turn on" : "Turn off", TurnOff, Ctrl(Key.D));
        if (chosen.Any(i => MacroDebugger.StopsAt(Steps[i]))) yield return Item(chosen.Any(i => Steps[i].Breakpoint == true) ? "Remove the stop for Debug" : "Stop here in Debug", ToggleStop, Ctrl(Key.B));
        yield return Item("Make a group", MakeGroup, Ctrl(Key.G));
        if (GroupOfChosen() is { } group)
        {
            yield return Item(Steps[group].IsFolded ? "Open the group" : "Close the group", () => _pane.Fold(Steps[group], !Steps[group].IsFolded));
            yield return Item("Take the group away, keep its steps", () => Ungroup(group));
        }
    }

    /// <summary>The group whose first or last line is selected, or -1 as null.</summary>
    int? GroupOfChosen()
    {
        if (_pane.Selected is not [var i, ..]) return null;
        if (Steps[i].Kind == StepKind.Group) return i;
        return Steps[i].Kind == StepKind.EndGroup && MacroBlocks.Partners(Steps)[i] is >= 0 and var start ? start : null;
    }

    /// <summary>Changes steps without moving them, so that what is selected and the mark of Debug stay.</summary>
    void Swap(Func<MacroStep, int, MacroStep> change)
    {
        List<MacroStep> now = [.. Steps.Select(change)];
        if (_pane.Id == null) _debugged = [.. _debugged.Select(d => Steps.IndexOf(d) is >= 0 and var i ? now[i] : d)];
        Change(now, _pane.Selected, scroll: false);
        if (_debugging is { } window) window.Debugger.Stops = StopsOf(_debugged);
    }

    static HashSet<int> StopsOf(MacroStep[] steps) => [.. steps.Index().Where(s => s.Item.Breakpoint == true).Select(s => s.Index)];

    static MacroStep With(MacroStep s, Action<MacroStep> change)
    {
        var now = s.Copy();
        change(now);
        return now;
    }

    void TurnOff()
    {
        var chosen = _pane.Taken.ToHashSet();
        if (chosen.Count == 0) return;
        var off = MacroBlocks.Off(Steps);
        bool on = chosen.All(i => off[i]);
        var partner = MacroBlocks.Partners(Steps);
        // The end of a block is turned off with its beginning.
        foreach (int i in chosen.ToList()) for (int start = Array.IndexOf(partner, i); start >= 0 && Steps[i].Kind is StepKind.Else or StepKind.EndIf or StepKind.EndRepeat or StepKind.EndGroup; start = Array.IndexOf(partner, start)) { chosen.Add(start); if (Steps[start].Kind != StepKind.Else) break; }
        // A step inside a block that is off comes on with the block.
        if (on)
            for (int i = 0; i < Steps.Count; i++)
                if (Steps[i].Off == true && MacroBlocks.EndOf(Steps, partner, i) is var end && end > i && chosen.Any(c => c > i && c <= end)) chosen.Add(i);
        Swap((s, i) => !chosen.Contains(i) || s.Kind is StepKind.Else or StepKind.EndIf or StepKind.EndRepeat or StepKind.EndGroup || (s.Off == true) == !on ? s : With(s, n => n.Off = on ? null : true));
    }

    void ToggleStop()
    {
        var chosen = _pane.Selected.Where(i => MacroDebugger.StopsAt(Steps[i])).ToHashSet();
        if (chosen.Count == 0) return;
        bool any = chosen.Any(i => Steps[i].Breakpoint == true);
        Swap((s, i) => chosen.Contains(i) ? With(s, n => n.Breakpoint = any ? null : true) : s);
    }

    /// <summary>The selected steps go into one group. Whole blocks go along when the selection cuts one.</summary>
    async void MakeGroup()
    {
        var chosen = _pane.Taken;
        if (chosen.Count == 0) return;
        var (pane, first, last) = (_pane, Steps[chosen[0]], Steps[chosen[^1]]);
        var used = Macro.AllSteps.Where(s => s.Kind == StepKind.Group).Select(s => s.Color).ToList();
        var dialog = new StepDialog(_model, new() { Kind = StepKind.Group, Text = "", Color = FolderLooks.Colors.Select(c => c.Hex).FirstOrDefault(c => !used.Contains(c)) ?? FolderLooks.Colors[0].Hex }, "Group", steps: Steps);
        if (!await dialog.Open(this)) return;
        Use(pane);
        if (Steps.IndexOf(first) is not (>= 0 and var from) || Steps.IndexOf(last) is not (>= 0 and var to) || from > to) return;
        (from, to) = MacroBlocks.Whole(Steps, from, to);
        var group = dialog.Step;
        Change([.. Steps.Take(from), group, .. Steps.Skip(from).Take(to - from + 1), EndOfGroup(group), .. Steps.Skip(to + 1)], [from]);
        _pane.TakeFocus();
    }

    static MacroStep EndOfGroup(MacroStep group) => new() { Kind = StepKind.EndGroup, Text = group.Text, Color = group.Color };

    void Ungroup(int start)
    {
        int end = MacroBlocks.EndOf(Steps, MacroBlocks.Partners(Steps), start);
        Change(Steps.Where((_, i) => i != start && i != end), [.. Enumerable.Range(start, Math.Max(0, end - start - 1))]);
    }

    // --- playing a part ----------------------------------------------------------------

    /// <summary>A macro of these steps, once, with the branches that they start.</summary>
    Macro PartOf(List<MacroStep> steps)
    {
        var part = Macro.Copy();
        (part.Steps, part.Branches, part.Repeat) = (steps, null, RepeatMode.Once);
        // The branches that it starts, and those that they start.
        var found = new List<MacroBranch>();
        for (bool more = true; more;)
        {
            var wanted = part.Steps.Concat(found.SelectMany(b => b.Steps)).Select(s => s.Starts).Where(n => n != null).ToList();
            var next = (Macro.Branches ?? []).Where(b => !found.Contains(b) && wanted.Any(n => MacroBlocks.SameLabel(n, b.Name))).ToList();
            found.AddRange(next);
            more = next.Count > 0;
        }
        if (found.Count > 0) part.Branches = found;
        return part;
    }

    /// <summary>Plays the steps alone, also when they are off.</summary>
    static List<MacroStep> On(IEnumerable<MacroStep> steps) => [.. steps.Select(s => s.Off == true ? With(s, n => n.Off = null) : s)];

    /// <summary>Plays the selected step alone, once. An IF and a REPEAT come with the steps inside them, and a step that starts branches with those.</summary>
    void PlaySelected()
    {
        if (_pane.One is not (>= 0 and var i) || i >= Steps.Count) return;
        int end = Math.Max(i, MacroBlocks.EndOf(Steps, MacroBlocks.Partners(Steps), i));
        var steps = Steps.Skip(i).Take(end - i + 1);
        Play(true, PartOf(Steps[i].Off == true ? On(steps) : [.. steps]));
    }

    void PlayChosen()
    {
        if (_pane.Taken is { Count: > 0 } chosen) Play(true, PartOf([.. chosen.Select(i => Steps[i])]));
    }

    /// <summary>Plays from a step to the end, once. Blocks around it go on as if the macro had come there.</summary>
    void PlayFrom(int step)
    {
        var part = PartOf([.. Steps]);
        part.StartAt = step;
        Play(true, part);
    }

    /// <summary>A broom.</summary>
    const string Broom = "M20,3 l-8,9 M8.5,10.5 l5.5,5 M8.5,10.5 q-1,4 -5.5,5.5 l6,5 q4,-1.5 5,-5.5 M6,17.5 l2.5,2";

    /// <summary>Of many selected steps only those are tidied, and otherwise the whole list.</summary>
    async void Tidy()
    {
        var pane = _pane;
        var chosen = _pane.Taken;
        var steps = chosen.Count > 1 ? chosen.Select(i => Steps[i]).ToList() : [.. Steps];
        if (steps.Count == 0) return;
        int from = Steps.IndexOf(steps[0]), to = Steps.IndexOf(steps[^1]);
        // Also those between, because a key goes up after it went down.
        steps = [.. Steps.Skip(from).Take(to - from + 1)];
        var dialog = new TidyWindow(steps);
        if (!await dialog.Open(this) || dialog.Tidied is not { } tidied) return;
        Use(pane);
        // It may have been changed meanwhile.
        if (!Steps.Skip(from).Take(steps.Count).SequenceEqual(steps)) return;
        Change([.. Steps.Take(from), .. tidied, .. Steps.Skip(from + steps.Count)], chosen.Count > 1 ? [.. Enumerable.Range(from, tidied.Count)] : []);
        _pane.TakeFocus();
    }

    async void ShowVersions()
    {
        var w = new VersionsWindow(_model, Macro);
        if (!await w.Open(this) || w.Chosen is not { } old) return;
        // What is here now becomes a version too.
        _model.Kept.Keep(Macro, DateTime.UtcNow);
        _before = null;
        Use(_panes[0]);
        ChangeBranches(() =>
        {
            Macro.Steps = [.. old.Macro.Steps.Select(s => s.Copy())];
            Macro.Branches = old.Macro.Branches is { Count: > 0 } b ? [.. old.Macro.Copy().Branches!] : null;
        });
        _versionFrom = DateTime.UtcNow;
    }

    // --- find and replace, and the check -----------------------------------------------

    async void Replace()
    {
        var dialog = new ReplaceWindow(_model, Macro);
        if (!await dialog.Open(this) || dialog.Change is not { } change) return;
        List<MacroStep> Now(List<MacroStep> steps) => [.. steps.Select(s => change(s) ?? s)];
        ChangeBranches(() =>
        {
            Macro.Steps = Now(Macro.Steps);
            foreach (var b in Macro.Branches ?? []) b.Steps = Now(b.Steps);
        });
    }

    async void Check()
    {
        var found = await Task.Run(() => MacroCheck.Of(Macro, _model.Config.FindMacro, MacroFiles.Exists));
        var window = new ProblemsWindow(found);
        if (!await window.Open(this) || window.Chosen is not { } p) return;
        if (_panes.Find(x => MacroBlocks.SameLabel(x.BranchName, p.Branch)) is not { } pane || p.Line >= pane.Steps.Count) return;
        Use(pane);
        pane.Show([p.Line], true);
        pane.TakeFocus();
    }

    void ShowCheck()
    {
        int n = MacroCheck.Of(Macro, _model.Config.FindMacro).Count(p => !p.Note);
        _check.Content = n == 0 ? "Check" : n == 1 ? "1 problem" : $"{n} problems";
        _check.Foreground = n == 0 ? Ui.Ink : Ui.Warning;
    }
}
