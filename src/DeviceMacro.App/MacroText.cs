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

    public static readonly (string Name, string[] Keys)[] Shortcuts =
    [
        ("Copy", ["ControlLeft", "KeyC"]), ("Paste", ["ControlLeft", "KeyV"]), ("Cut", ["ControlLeft", "KeyX"]),
        ("Undo", ["ControlLeft", "KeyZ"]), ("Redo", ["ControlLeft", "KeyY"]), ("Select all", ["ControlLeft", "KeyA"]),
        ("Save", ["ControlLeft", "KeyS"]), ("Find", ["ControlLeft", "KeyF"]), ("New tab", ["ControlLeft", "KeyT"]),
        ("Close tab", ["ControlLeft", "KeyW"]), ("Reopen closed tab", ["ControlLeft", "ShiftLeft", "KeyT"]),
        ("Switch window", ["AltLeft", "Tab"]), ("Close window", ["AltLeft", "F4"]), ("Show desktop", ["MetaLeft", "KeyD"]),
        ("Screenshot of an area", ["MetaLeft", "ShiftLeft", "KeyS"]), ("Task Manager", ["ControlLeft", "ShiftLeft", "Escape"])
    ];

    public static string Keys(IReadOnlyCollection<string>? ids) => ids is { Count: > 0 } ? string.Join(" + ", ids.Select(KeyLabels.InMacro)) : "No keys yet";

    public static string Describe(Macro m) => m.Steps.Count == 0 ? "No steps yet"
        : string.Join(", ", m.Steps.Take(4).Select(s => Lower(Describe(s)))) + (m.Steps.Count > 4 ? $" and {m.Steps.Count - 4} more" : "");

    static string Lower(string s) => s.Length > 1 && char.IsLower(s[1]) ? char.ToLowerInvariant(s[0]) + s[1..] : s;

    static string Name(MouseButton? b) => (b ?? MouseButton.Left).ToString().ToLowerInvariant();

    public static string Describe(MacroStep s) => s.Kind switch
    {
        StepKind.KeyPress => $"Press {KeyLabels.InMacro(s.Key)}",
        StepKind.KeyDown => s.Ms > 0 ? $"Hold {KeyLabels.InMacro(s.Key)} for {s.Ms} ms" : $"Press {KeyLabels.InMacro(s.Key)} down",
        StepKind.KeyUp => $"Let {KeyLabels.InMacro(s.Key)} up",
        StepKind.Shortcut => $"Shortcut {Keys(s.Shortcut)}",
        StepKind.Text => $"Type \"{(s.Text ?? "").ReplaceLineEndings(" ")}\"" + (s.Ms > 0 ? $", {s.Ms} ms per letter" : ""),
        StepKind.Wait => $"Wait {s.Ms ?? 0} ms",
        StepKind.Click => $"Click the {Name(s.Button)} mouse button",
        StepKind.MouseDown => s.Ms > 0 ? $"Hold the {Name(s.Button)} mouse button for {s.Ms} ms" : $"Press the {Name(s.Button)} mouse button down",
        StepKind.MouseUp => $"Let the {Name(s.Button)} mouse button up",
        StepKind.MouseMove => $"Move the mouse to {s.X ?? 0}, {s.Y ?? 0}",
        StepKind.Launch => string.IsNullOrWhiteSpace(s.Target) ? "Open a file (none chosen)" : $"Open {s.Target}",
        StepKind.Url => string.IsNullOrWhiteSpace(s.Target) ? "Open a web address (none set)" : $"Open {s.Target}",
        StepKind.Focus => string.IsNullOrEmpty(s.Target) && string.IsNullOrEmpty(s.Title) ? "Activate a window (none chosen)"
            : $"Activate the window {(string.IsNullOrEmpty(s.Target) ? s.Title : s.Target)}",
        _ => Media(s.Media)
    };

    public static string Media(MediaAction? a) => MediaActions.First(x => x.Value == (a ?? MediaAction.PlayPause)).Name;

    /// <summary>The short text for a button on the device picture.</summary>
    public static string Describe(Config config, string device, string button, string standard)
    {
        if (config.Current.Buttons.GetValueOrDefault(device)?.GetValueOrDefault(button) is not { } a) return standard;
        return a.Kind switch
        {
            ActionKind.Disabled => "Disabled",
            ActionKind.Media => Media(a.Media),
            ActionKind.Shortcut => Shortcuts.FirstOrDefault(s => s.Keys.SequenceEqual(a.Shortcut ?? [])).Name ?? Keys(a.Shortcut),
            ActionKind.Macro when config.FindMacro(a.MacroId) is { } m => m.Name,
            _ => standard
        };
    }
}
