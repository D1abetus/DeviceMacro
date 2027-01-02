using System.Text;

namespace DeviceMacro.Core;

/// <summary>Makes a recording shorter without changing what it does: keys become texts, long pauses get shorter and movements that lead nowhere go away.</summary>
public static class StepTidy
{
    /// <summary>A key that is held longer is not typing, and neither is one after a longer pause.</summary>
    const int MostHeld = 400, MostBetween = 2000;

    /// <param name="letter">What a key writes, or null when that is not known: the key, and whether Shift is down.</param>
    /// <param name="mostWait">Longer waits get this length, in milliseconds. Null leaves them.</param>
    public static List<MacroStep> Clean(IReadOnlyList<MacroStep> steps, Func<string, bool, string?>? letter, int? mostWait, bool moves)
    {
        List<MacroStep> now = [.. steps];
        if (moves) now = WithoutMoves(now);
        if (letter != null) now = Typed(now, letter);
        if (mostWait is { } most) now = Shortened(now, most);
        return now;
    }

    static bool IsPlain(MacroStep s) => s is { Off: not true, Breakpoint: not true, Numbers: null, Words: null };
    static bool IsWait(MacroStep s) => s.Kind == StepKind.Wait && IsPlain(s) && s.RandomMs is null or 0 && s.RandomMinMs is null or 0;

    static List<MacroStep> Shortened(List<MacroStep> steps, int most)
    {
        var now = new List<MacroStep>();
        foreach (var s in steps)
        {
            if (!IsWait(s)) { now.Add(s); continue; }
            int ms = s.Ms ?? 0;
            // Waits after each other are one.
            if (now is [.., var last] && IsWait(last))
            {
                ms = (int)Math.Min(int.MaxValue, (long)ms + (last.Ms ?? 0));
                now.RemoveAt(now.Count - 1);
            }
            if (ms <= 0) continue;
            ms = Math.Min(ms, most);
            if (ms == s.Ms) now.Add(s);
            else
            {
                var shorter = s.Copy();
                shorter.Ms = ms;
                now.Add(shorter);
            }
        }
        return now;
    }

    /// <summary>A movement is useless when the next thing that the mouse does begins from a spot of its own, and no button is down meanwhile.</summary>
    static List<MacroStep> WithoutMoves(List<MacroStep> steps)
    {
        var gone = new HashSet<int>();
        var down = new HashSet<MouseButton>();
        for (int i = 0; i < steps.Count; i++)
        {
            var s = steps[i];
            if (s.Kind == StepKind.MouseDown && s.Ms is null or 0) down.Add(s.Button ?? MouseButton.Left);
            else if (s.Kind == StepKind.MouseUp) down.Remove(s.Button ?? MouseButton.Left);
            if (down.Count > 0 || s.Kind is not (StepKind.MouseMove or StepKind.MousePath) || !IsPlain(s)) continue;
            int next = i + 1;
            while (next < steps.Count && IsWait(steps[next])) next++;
            if (next < steps.Count && (steps[next].Kind == StepKind.MouseMove || steps[next] is { Kind: StepKind.Click or StepKind.MouseDown, X: not null }) && IsPlain(steps[next])) gone.Add(i);
        }
        return [.. steps.Where((_, i) => !gone.Contains(i))];
    }

    static bool IsShift(string? key) => key is "ShiftLeft" or "ShiftRight";

    static List<MacroStep> Typed(List<MacroStep> steps, Func<string, bool, string?> letter)
    {
        // Nobody knows whether it was on at first, and after it letters would be the wrong size.
        if (steps.Any(s => s.Key == "CapsLock")) return steps;
        var now = new List<MacroStep>();
        for (int i = 0; i < steps.Count;)
        {
            var (text, end) = Word(steps, i, letter);
            if (text.Length >= 2)
            {
                now.Add(new() { Kind = StepKind.Text, Text = text });
                i = end;
            }
            else if (Tap(steps, i) is var after && after > i)
            {
                now.Add(new() { Kind = StepKind.KeyPress, Key = steps[i].Key });
                i = after;
            }
            else now.Add(steps[i++]);
        }
        return now;
    }

    /// <summary>A key that goes down and up with nothing else between. The answer is the step after it, or the same when it is something else.</summary>
    static int Tap(List<MacroStep> steps, int i)
    {
        if (!IsDown(steps[i]) || InputKeys.IsModifier(steps[i].Key!)) return i;
        int up = i + 1, held = 0;
        for (; up < steps.Count && IsWait(steps[up]); up++) held += steps[up].Ms ?? 0;
        return held <= MostHeld && up < steps.Count && steps[up].Kind == StepKind.KeyUp && steps[up].Key == steps[i].Key && IsPlain(steps[up]) ? up + 1 : i;
    }

    static bool IsDown(MacroStep s) => s is { Kind: StepKind.KeyDown, Key: not null, Modifiers: not { Count: > 0 }, Ms: null or 0 } && IsPlain(s);

    /// <summary>The longest text that begins from a step and after which every key is up, and the step after it. In fast typing the next key goes down before the last one comes up.</summary>
    static (string Text, int End) Word(List<MacroStep> steps, int from, Func<string, bool, string?> letter)
    {
        if (!IsDown(steps[from])) return ("", from);
        var text = new StringBuilder();
        var down = new Dictionary<string, int>();
        (string Text, int End) whole = ("", from);
        int time = 0, last = 0;
        for (int i = from; i < steps.Count; i++)
        {
            var s = steps[i];
            if (IsWait(s))
            {
                time += s.Ms ?? 0;
                if (time - last > MostBetween) break;
                continue;
            }
            if (IsDown(s))
            {
                if (IsShift(s.Key)) { down[s.Key!] = time; last = time; continue; }
                if (letter(s.Key!, down.Keys.Any(IsShift)) is not { Length: > 0 } c) break;
                text.Append(c);
                down[s.Key!] = last = time;
            }
            else if (s is { Kind: StepKind.KeyUp, Key: { } key } && IsPlain(s) && down.Remove(key, out int since))
            {
                if (!IsShift(key) && time - since > MostHeld) break;
                last = time;
            }
            else break;
            if (down.Count == 0 && text.Length > 0) whole = (text.ToString(), i + 1);
        }
        return whole;
    }
}
