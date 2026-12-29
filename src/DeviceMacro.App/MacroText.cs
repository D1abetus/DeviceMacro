using DeviceMacro.Core;
using MouseButton = DeviceMacro.Core.MouseButton;

namespace DeviceMacro.App;

/// <summary>Says in words what steps, macros and buttons do.</summary>
public static class MacroText
{
    public static readonly (string Name, MediaAction Value)[] MediaActions =
    [
        ("Play or pause", MediaAction.PlayPause), ("Next track", MediaAction.Next), ("Previous track", MediaAction.Previous),
        ("Stop", MediaAction.Stop), ("Mute", MediaAction.Mute), ("Volume up", MediaAction.VolumeUp), ("Volume down", MediaAction.VolumeDown)
    ];

    public static readonly (string Name, PadEffect Value)[] PadEffects =
        [("Off", PadEffect.Off), ("Steady", PadEffect.Steady), ("Pulse", PadEffect.Pulse), ("Blink", PadEffect.Blink), ("Rainbow", PadEffect.Rainbow)];

    /// <summary>Pages of the open profile by id, set by the Launchpad's page. Steps name the page they go to.</summary>
    public static Func<string?, string?> PageName { get; set; } = _ => null;

    public static readonly (string Name, string[] Keys)[] Shortcuts =
    [
        ("Copy", ["ControlLeft", "KeyC"]), ("Paste", ["ControlLeft", "KeyV"]), ("Cut", ["ControlLeft", "KeyX"]),
        ("Undo", ["ControlLeft", "KeyZ"]), ("Redo", ["ControlLeft", "KeyY"]), ("Select all", ["ControlLeft", "KeyA"]),
        ("Save", ["ControlLeft", "KeyS"]), ("Find", ["ControlLeft", "KeyF"]), ("New tab", ["ControlLeft", "KeyT"]),
        ("Close tab", ["ControlLeft", "KeyW"]), ("Reopen closed tab", ["ControlLeft", "ShiftLeft", "KeyT"]),
        ("Switch window", ["AltLeft", "Tab"]), ("Close window", ["AltLeft", "F4"]), ("Show desktop", ["MetaLeft", "KeyD"]),
        ("Screenshot of an area", ["MetaLeft", "ShiftLeft", "KeyS"]), ("Task Manager", ["ControlLeft", "ShiftLeft", "Escape"])
    ];

    /// <summary>The key menu's groups. Å, Ä and Ö count as letters on a Nordic keyboard.</summary>
    public static IEnumerable<(string Name, IReadOnlyList<string> Keys)> SpecialKeys()
    {
        string[] Where(Func<InputKey, bool> which) => [.. InputKeys.All.Where(which).Select(k => k.Id)];
        bool Function(string id) => id[0] == 'F' && id.Length > 1 && char.IsDigit(id[1]);
        string[] moves = ["ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight", "Home", "End", "PageUp", "PageDown", "Insert", "Delete"];
        string[] editing = ["Enter", "Space", "Tab", "Backspace", "Escape", "CapsLock", "ContextMenu", "PrintScreen", "ScrollLock", "Pause", "NumLock"];
        var modifiers = Where(k => InputKeys.IsModifier(k.Id));
        var functions = Where(k => Function(k.Id));
        var pad = Where(k => k.Id.StartsWith("NumPad"));
        HashSet<string> taken = [.. moves, .. editing, .. modifiers, .. functions, .. pad, .. Letters(), .. Numbers()];
        yield return ("Ctrl, Shift, Alt and Win", modifiers);
        yield return ("Enter, Space, Esc and others", editing);
        yield return ("Arrows and moving", moves);
        yield return ("F keys", functions);
        yield return ("Number pad", pad);
        yield return ("Signs", Where(k => !taken.Contains(k.Id)));
    }

    public static IReadOnlyList<string> Letters() =>
        [.. "ABCDEFGHIJKLMNOPQRSTUVWXYZ".Select(c => $"Key{c}"), .. KeyLabels.IsNordic ? new[] { "BracketLeft", "Quote", "Semicolon" } : []];

    public static IReadOnlyList<string> Numbers() => [.. "1234567890".Select(c => $"Digit{c}")];

    public static string Keys(IReadOnlyCollection<string>? ids) => ids is { Count: > 0 } ? string.Join(" + ", ids.Select(KeyLabels.InMacro)) : "No keys yet";

    public static string Describe(Macro m) => m.Steps.Count == 0 ? "No steps yet"
        : string.Join(", ", m.Steps.Take(4).Select(s => Lower(Describe(s)))) + (m.Steps.Count > 4 ? $" and {m.Steps.Count - 4} more" : "");

    public static string Lower(string s) => s.Length > 1 && char.IsLower(s[1]) ? char.ToLowerInvariant(s[0]) + s[1..] : s;

    static string Name(MouseButton? b) => (b ?? MouseButton.Left).ToString().ToLowerInvariant();

    public static string Describe(MacroStep s) => s.Kind switch
    {
        StepKind.KeyPress => $"Press {KeyLabels.InMacro(s.Key)}",
        StepKind.KeyDown => s.Ms > 0 ? $"Hold {KeyLabels.InMacro(s.Key)} for {s.Ms} ms" : $"Press {KeyLabels.InMacro(s.Key)} down",
        StepKind.KeyUp => $"Let {KeyLabels.InMacro(s.Key)} up",
        StepKind.Shortcut => $"Shortcut {Keys(s.Shortcut)}",
        StepKind.Text => $"Type \"{(s.Text ?? "").ReplaceLineEndings(" ")}\"" + (s.Ms > 0 ? $", {s.Ms} ms per letter" : ""),
        StepKind.Wait => $"Wait {s.Ms ?? 0} ms" + (s.RandomMs > 0 ? $" and up to {s.RandomMs} ms more" : ""),
        StepKind.Click => $"Click the {Name(s.Button)} mouse button",
        StepKind.MouseDown => s.Ms > 0 ? $"Hold the {Name(s.Button)} mouse button for {s.Ms} ms" : $"Press the {Name(s.Button)} mouse button down",
        StepKind.MouseUp => $"Let the {Name(s.Button)} mouse button up",
        StepKind.MouseMove => $"Move the mouse to {s.X ?? 0}, {s.Y ?? 0}",
        StepKind.Launch => string.IsNullOrWhiteSpace(s.Target) ? "Open a file (none chosen)" : $"Open {s.Target}",
        StepKind.Url => string.IsNullOrWhiteSpace(s.Target) ? "Open a web address (none set)" : $"Open {s.Target}",
        StepKind.Focus => string.IsNullOrEmpty(s.Target) && string.IsNullOrEmpty(s.Title) ? "Activate a window (none chosen)"
            : $"Activate the window {(string.IsNullOrEmpty(s.Target) ? s.Title : s.Target)}",
        StepKind.Scroll => $"Turn the mouse wheel {(s.Y < 0 ? "down" : "up")}{(Math.Abs(s.Y ?? 1) > 1 ? $" {Math.Abs(s.Y!.Value)} notches" : "")}",
        StepKind.Sound => string.IsNullOrWhiteSpace(s.Target) ? "Play a sound (none chosen)" : $"Play {s.Target[(s.Target.LastIndexOfAny(['\\', '/']) + 1)..]}",
        StepKind.StopSounds => "Stop sounds",
        StepKind.PadColor => s.Color == null ? "Give the pad its own color back" : $"Change the pad's color to {Look(s.Color, s.Effect ?? PadEffect.Steady)}",
        StepKind.PadPage => $"Go to Launchpad page {PageName(s.Page) ?? "(not in this profile)"}",
        StepKind.PadStealth => "Launchpad stealth on or off",
        _ => Media(s.Media)
    };

    static string Look(string color, PadEffect effect) =>
        effect is PadEffect.Off or PadEffect.Rainbow ? effect.ToString().ToLowerInvariant() : $"{color}, {effect.ToString().ToLowerInvariant()}";

    public static string Click(MouseButton? b) => b is MouseButton.Forward or MouseButton.Back ? $"{b}" : $"{b ?? MouseButton.Left} click";

    public static string Media(MediaAction? a) => MediaActions.First(x => x.Value == (a ?? MediaAction.PlayPause)).Name;

    /// <summary>The short text for a button on the device picture.</summary>
    public static string Describe(Config config, string device, string button, string standard)
    {
        if (config.Current.Buttons.GetValueOrDefault(device)?.GetValueOrDefault(button) is not { } a) return standard;
        return a.Kind switch
        {
            ActionKind.Disabled => "Disabled",
            ActionKind.Media => Media(a.Media),
            ActionKind.Key => $"Key {KeyLabels.InMacro(a.Key)}",
            ActionKind.Click => Click(a.Button),
            ActionKind.Shortcut => Shortcuts.FirstOrDefault(s => s.Keys.SequenceEqual(a.Shortcut ?? [])).Name ?? Keys(a.Shortcut),
            ActionKind.Macro when config.FindMacro(a.MacroId) is { } m => m.Name,
            _ => standard
        };
    }
}
