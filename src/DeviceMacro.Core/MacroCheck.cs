namespace DeviceMacro.Core;

/// <summary>Looks for everything in a macro that would stop it or that may not be meant, before it is played.</summary>
public static class MacroCheck
{
    /// <param name="find">Finds the macro that a step runs.</param>
    /// <param name="exists">Tells whether a file is there, or null to leave files out.</param>
    public static List<MacroProblem> Of(Macro macro, Func<string, Macro?> find, Func<string, bool>? exists = null)
    {
        var all = MacroBlocks.Problems(macro).ToList();
        macro = macro.AsPlayed();
        bool many = macro.Branches != null, endless = false;
        foreach (var (name, steps) in macro.Lists)
        {
            var partner = MacroBlocks.Partners(steps);
            for (int i = 0; i < steps.Count; i++)
            {
                if (Wrong(steps[i].If ?? steps[i], find, exists) is { } wrong) all.Add(new(name, i, $"{wrong} on line {i + 1}.", many));
                int end = MacroBlocks.EndOf(steps, partner, i);
                if (steps[i].Kind != StepKind.Group && end == i + 1) all.Add(new(name, i, $"There is nothing inside the {(steps[i].Kind == StepKind.Repeat ? "REPEAT" : "IF")} on line {i + 1}.", many, true));
                if (end >= 0 && NeverEnds(steps, partner, i, end))
                {
                    endless = true;
                    all.Add(new(name, i, $"The REPEAT on line {i + 1} never ends by itself. It goes on until you stop the macro.", many, true));
                }
            }
        }
        // Going back to a label without a way out does the same.
        if (!endless && MacroTime.Of(macro, find).Endless)
            foreach (var (name, steps) in macro.Lists)
                for (int i = 0; i < steps.Count; i++)
                    if (steps[i].Kind == StepKind.GoToLabel && MacroBlocks.FindLabel(steps, steps[i].Label) is >= 0 and var to && to < i)
                        all.Add(new(name, i, $"Line {i + 1} goes back to line {to + 1} for ever. It goes on until you stop the macro.", many, true));
        var order = macro.Lists.Select(l => l.Name).ToList();
        return [.. all.OrderBy(p => p.Note).ThenBy(p => order.IndexOf(p.Branch)).ThenBy(p => p.Line)];
    }

    /// <summary>A REPEAT without a number or a condition, and with no step that could leave it.</summary>
    static bool NeverEnds(List<MacroStep> steps, int[] partner, int start, int end)
    {
        if (steps[start] is not { Kind: StepKind.Repeat, If: null, Each: not true, Count: null or <= 0 } || StepNumbers.Any(steps[start], StepNumbers.Count)) return false;
        for (int i = start + 1; i < end; i++)
        {
            var s = steps[i].If ?? steps[i];
            if (s.Kind is StepKind.StopMacro or StepKind.LeaveRepeat or StepKind.GoToLabel or StepKind.CatchFailure or StepKind.DataList || s is { Kind: StepKind.StopBranch, Branch: null } || s.Label != null || s.LateBranch != null) return false;
            // What leaves a REPEAT inside this one does not leave this one.
            if (steps[i].Kind == StepKind.Repeat && partner[i] < end && !Enumerable.Range(i, partner[i] - i).Any(n => steps[n].Kind is StepKind.StopMacro or StepKind.GoToLabel)) i = partner[i];
        }
        return true;
    }

    static string? Wrong(MacroStep s, Func<string, Macro?> find, Func<string, bool>? exists)
    {
        bool given(string what) => StepWords.Of(s, what) != null;
        switch (s.Kind)
        {
            case StepKind.KeyPress or StepKind.KeyDown or StepKind.KeyUp when string.IsNullOrEmpty(s.Key) && !given(StepWords.Key): return "No key is chosen";
            case StepKind.Shortcut when s.Shortcut is not { Count: > 0 }: return "The shortcut has no keys";
            case StepKind.FindImage or StepKind.WaitImage or StepKind.IfImage:
                if (StepWords.Of(s, StepWords.Image) is { } file) return File(file, "image");
                return string.IsNullOrEmpty(s.Image) ? "No image is chosen" : null;
            case StepKind.FindPixel or StepKind.WaitPixel or StepKind.IfPixel when string.IsNullOrWhiteSpace(s.Color) && !given(StepWords.Color): return "No color is chosen";
            case StepKind.FindText or StepKind.IfText when s.Texts is not { Count: > 0 }: return "No text to look for is given";
            case StepKind.Url when string.IsNullOrWhiteSpace(s.Target): return "No web address is given";
            case StepKind.RunMacro or StepKind.StartMacro or StepKind.StopOtherMacro when !given(StepWords.Macro):
                return s.MacroId is not { Length: > 0 } id ? "No macro is chosen" : find(id) == null ? "The macro to run does not exist any more" : null;
            case StepKind.ReadFile or StepKind.ReadExcel: return File(s.Target, "file");
            case StepKind.ListFolder: return File(s.Target, "folder");
            case StepKind.MakeFolder when string.IsNullOrWhiteSpace(s.Target): return "No folder is chosen";
            case StepKind.WriteExcel when string.IsNullOrWhiteSpace(s.Target): return "No Excel file is chosen";
            case StepKind.Zip: return File(s.Target, "file or folder");
            case StepKind.Unzip: return File(s.Target, "zip file");
            case StepKind.ChangeText when s.Edit is null or TextChange.Replace or TextChange.Find && string.IsNullOrEmpty(s.Arguments): return "The text to look for is not given";
            case StepKind.TypeSecret when string.IsNullOrEmpty(s.Secret): return "No hidden text is written";
            case StepKind.SoundDevice when string.IsNullOrWhiteSpace(s.Target): return "No sound device is chosen";
            case StepKind.DiscordMessage when string.IsNullOrWhiteSpace(s.Title): return "No channel of Discord is chosen";
            case StepKind.Email when string.IsNullOrWhiteSpace(s.Arguments): return "No e-mail address is given";
            case StepKind.DiscordMessage or StepKind.Email when s.Attach == Attachment.File: return File(s.Target, "file to send");
            case StepKind.MakeCode when string.IsNullOrWhiteSpace(s.Arguments): return "The QR code has no text";
            case StepKind.Sound: return File(s.Target, "sound");
            case StepKind.Print or StepKind.DeleteFile: return File(s.Target, "file");
            case StepKind.Wallpaper: return File(s.Target, "picture");
            case StepKind.CopyFile or StepKind.MoveFile: return File(s.Target, "file") ?? (string.IsNullOrWhiteSpace(s.To) ? "No place for the file is chosen" : null);
            case StepKind.DataList or StepKind.Repeat when s.Target != null: return File(s.Target, "file");
            // Windows finds many programs by their name alone.
            case StepKind.Launch: return string.IsNullOrWhiteSpace(s.Target) ? "No program is chosen" : s.Target.AsSpan().IndexOfAny('\\', '/') >= 0 && !s.Target.Contains("://") ? File(s.Target, "program or file") : null;
            default: return null;
        }

        string? File(string? path, string what) => string.IsNullOrWhiteSpace(path) ? $"No {what} is chosen"
            // Only the macro knows what the variable will have.
            : exists == null || path.Contains('{') || exists(path) ? null : $"The {what} {path.Trim()} was not found, and it is needed";
    }
}
