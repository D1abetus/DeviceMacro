using System.Text.Json;

namespace DeviceMacro.Core;

public enum ActionKind { Default, Disabled, Macro, Media, Shortcut, Key, Click, Page, Step, Clock, Counter, Stopwatch, Timer, Stealth, Load, Axis, Midi }

/// <summary>What one button of a device does.</summary>
public sealed class ButtonAction
{
    public ActionKind Kind { get; set; }
    /// <summary>The macro from the shared list.</summary>
    public string? MacroId { get; set; }
    /// <summary>How this button plays the macro. Null follows the macro itself, where this was chosen up to version 0.12.0.</summary>
    public RepeatMode? Repeat { get; set; }
    public int? RepeatDelayMs { get; set; }
    public MediaAction? Media { get; set; }
    /// <summary>Key ids pressed together, modifiers first.</summary>
    public List<string>? Shortcut { get; set; }
    /// <summary>The key that is down for as long as the button is.</summary>
    public string? Key { get; set; }
    /// <summary>The mouse button that is down for as long as this one is.</summary>
    public MouseButton? Button { get; set; }
    /// <summary>The Stream Deck page to open: an id, <see cref="DeckPage.Next"/> or <see cref="DeckPage.Previous"/>. <see cref="DeckPage.Indicator"/> only shows the open one.</summary>
    public string? Page { get; set; }
    /// <summary>One step that is done without a macro, for OBS, Discord and sound clips.</summary>
    public MacroStep? Step { get; set; }
    /// <summary>What a clock on a key shows.</summary>
    public ClockStyle? Clock { get; set; }
    /// <summary>Which part of the computer a key watches.</summary>
    public Load? Load { get; set; }
    /// <summary>What a pedal moves on the game controller, as deep as the pedal is.</summary>
    public GamepadAxis? Axis { get; set; }
    /// <summary>What a Launchpad pad sends to music programs from the Launchpad's own memory. It does nothing while the app uses the Launchpad.</summary>
    public PadMidi? Midi { get; set; }
    /// <summary>Under which name a counter, stopwatch or timer keeps what it has reached.</summary>
    public string? Tool { get; set; }
    /// <summary>How long a timer runs.</summary>
    public int? Seconds { get; set; }
}

/// <summary>The names that settings use for devices. Never change them, or saved buttons are lost.</summary>
public static partial class DeviceIds
{
    public const string K95 = "k95", OldK95 = "k95old", Scimitar = "scimitar", G502X = "g502x", MxMaster4 = "mxmaster4", Marathon = "m705", Naga = "naga", KeyMouse = "keymouse", G27 = "g27", Stick = "stick", Panel = "panel", SideWinder = "sidewinder", Controller = "controller", LogiKeys = "logikeys", Powerplay = "powerplay", Launchpad = "launchpad", StreamDeck = "streamdeck", Headset = "novapro", Bragi = "corsairkeys", BlackWidow = "blackwidow", Via = "viakeys", Voice = "voice", Sound = "sound";
}

/// <summary>
/// What a device plays, handed to its session. Nobody changes it afterwards.
/// A button that is missing keeps its default, and one without a macro does nothing.
/// </summary>
public sealed record DeviceSetup(Lighting Lighting, IReadOnlyDictionary<string, Macro?> Buttons, MouseSettings? Mouse = null, int? Dpi = null, MxTuning? Mx = null, MouseLight? Light = null, WheelTuning? Wheel = null, PedalPoints? Pedals = null, IReadOnlyDictionary<string, GamepadAxis>? Axes = null)
{
    public static readonly DeviceSetup Empty = new(new(), new Dictionary<string, Macro?>());
}

public sealed partial class Config
{
    public Macro? FindMacro(string? id) => id == null ? null : Macros.FirstOrDefault(m => m.Id == id);

    public string FreeMacroName(string wanted)
    {
        string name = wanted;
        for (int i = 2; Macros.Any(m => m.Name == name); i++) name = $"{wanted} {i}";
        return name;
    }

    /// <summary>A copy in the same folder. It has no shortcut, because one shortcut can play only one macro, and no events, because both would start at the same time.</summary>
    public Macro Duplicate(Macro macro)
    {
        var m = macro.Copy();
        (m.Id, m.Name, m.HotKey, m.Events, m.Starred, m.Edited) = (Macro.NewId(), FreeMacroName($"{macro.Name} copy"), null, null, null, DateTime.UtcNow);
        Macros.Add(m);
        return m;
    }

    /// <summary>Removes a macro from the list. Buttons that used it go back to their default.</summary>
    public void DeleteMacro(Macro macro)
    {
        Macros.Remove(macro);
        MacroOrder.Remove(macro.Id);
        if (StartMacro == macro.Id) StartMacro = null;
        foreach (var p in Profiles)
            foreach (var (_, buttons) in p.AllButtons)
                foreach (string id in buttons.Where(b => b.Value.Kind == ActionKind.Macro && b.Value.MacroId == macro.Id).Select(b => b.Key).ToList())
                    buttons.Remove(id);
    }

    /// <summary>A private copy of everything the device needs from the profile it uses.</summary>
    public DeviceSetup SetupFor(string device)
    {
        var profile = CurrentOf(device);
        var own = profile.SettingsOf(device);
        var buttons = new Dictionary<string, Macro?>();
        foreach (var (id, a) in profile.AllButtons.FirstOrDefault(b => b.Key == device).Value ?? [])
        {
            if (a.Kind == ActionKind.Disabled || a is { Kind: ActionKind.Page, Page: DeckPage.Indicator } or { Kind: ActionKind.Clock or ActionKind.Load or ActionKind.Axis or ActionKind.Midi } || DeckTool.Is(a.Kind)) buttons[id] = null;
            else if (a.Kind == ActionKind.Media) buttons[id] = new() { Steps = [new() { Kind = StepKind.Media, Media = a.Media ?? MediaAction.PlayPause }] };
            else if (a.Kind == ActionKind.Shortcut) buttons[id] = new() { Steps = [new() { Kind = StepKind.Shortcut, Shortcut = [.. a.Shortcut ?? []] }] };
            else if (a.Kind == ActionKind.Key) buttons[id] = Macro.Holding(new() { Kind = StepKind.KeyDown, Key = a.Key });
            else if (a.Kind == ActionKind.Click) buttons[id] = Macro.Holding(new() { Kind = StepKind.MouseDown, Button = a.Button ?? MouseButton.Left });
            else if (a.Kind == ActionKind.Stealth) buttons[id] = new() { Steps = [new() { Kind = StepKind.DeckStealth }] };
            else if (a.Kind == ActionKind.Page) buttons[id] = new() { Steps = [new() { Kind = StepKind.DeckPage, Page = a.Page ?? DeckPage.Next }] };
            else if (a is { Kind: ActionKind.Step, Step: { } step }) buttons[id] = new() { Steps = [step.Copy()] };
            else if (a.Kind == ActionKind.Macro && FindMacro(a.MacroId) is { } m)
            {
                var copy = m.Copy();
                (copy.Repeat, copy.RepeatDelayMs) = (a.Repeat ?? m.Repeat, a.RepeatDelayMs ?? m.RepeatDelayMs);
                buttons[id] = copy;
            }
        }
        string kind = DeviceIds.KindOf(device);
        return new(own.Copy("").Lighting, buttons, kind == DeviceIds.G502X && own.Mouse is { IsEmpty: false } mouse ? mouse.Copy() : null,
            kind switch { DeviceIds.MxMaster4 => own.MxDpi, DeviceIds.Naga => own.NagaDpi, _ => null }, kind == DeviceIds.MxMaster4 && own.MxTuning is { } mx ? mx with { } : null, kind == DeviceIds.Naga ? own.NagaLight?.Copy() : null,
            kind == DeviceIds.G27 && own.WheelTuning is { } wheel ? wheel with { } : null, kind == DeviceIds.G27 && own.PedalPoints is { } points ? points with { } : null,
            kind == DeviceIds.G27 ? (own.Buttons.GetValueOrDefault(kind) ?? []).Where(b => b.Value is { Kind: ActionKind.Axis, Axis: not null } && G27.IsPedal(b.Key)).ToDictionary(b => b.Key, b => b.Value.Axis!.Value) : null);
    }

    /// <summary>Up to version 0.6 each G-key held its own macro. They move to the shared list, and the G-keys point to them.</summary>
    void MoveOldMacros()
    {
        var known = new Dictionary<string, string>();
        foreach (var p in Profiles)
        {
            for (int i = 0; i < (p.GKeys?.Length ?? 0); i++)
            {
                if (p.GKeys![i] is not { } m) continue;
                m.Repair();
                if (!m.AllSteps.Any()) continue;
                if (m.Name.Length == 0) m.Name = $"G{i + 1} macro";
                m.Id = "";
                // Copied profiles hold the same macro again, and one in the list is enough.
                string content = JsonSerializer.Serialize(m, ConfigJson.Default.Macro);
                if (!known.TryGetValue(content, out var id))
                {
                    known[content] = id = m.Id = Macro.NewId();
                    m.Name = FreeMacroName(m.Name);
                    Macros.Add(m);
                }
                p.ButtonsOf(DeviceIds.K95)[$"G{i + 1}"] = new() { Kind = ActionKind.Macro, MacroId = id };
            }
            p.GKeys = null;
        }
    }
}
