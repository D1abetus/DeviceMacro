using System.Text.Json;

namespace DeviceMacro.Core;

public sealed record ImportResult(int Profiles, int Pads, IReadOnlyList<string> Skipped);

/// <summary>
/// Reads pads that were exported here, or those of the separate Launchpad Macro app. The files are only read, never changed.
/// </summary>
public sealed class LaunchpadImport
{
    internal static readonly Dictionary<string, string> Keys = BuildKeys();
    static readonly Dictionary<string, MediaAction> Media = new()
    {
        ["play_pause"] = MediaAction.PlayPause, ["next_track"] = MediaAction.Next, ["previous_track"] = MediaAction.Previous,
        ["volume_up"] = MediaAction.VolumeUp, ["volume_down"] = MediaAction.VolumeDown, ["mute"] = MediaAction.Mute
    };

    static Dictionary<string, string> BuildKeys()
    {
        var k = new Dictionary<string, string>
        {
            ["ctrl"] = "ControlLeft", ["control"] = "ControlLeft", ["shift"] = "ShiftLeft", ["alt"] = "AltLeft", ["alt_gr"] = "AltRight",
            ["win"] = "MetaLeft", ["cmd"] = "MetaLeft", ["windows"] = "MetaLeft", ["enter"] = "Enter", ["return"] = "Enter", ["esc"] = "Escape", ["escape"] = "Escape",
            ["tab"] = "Tab", ["space"] = "Space", ["backspace"] = "Backspace", ["delete"] = "Delete", ["del"] = "Delete", ["insert"] = "Insert",
            ["home"] = "Home", ["end"] = "End", ["page_up"] = "PageUp", ["page_down"] = "PageDown",
            ["up"] = "ArrowUp", ["down"] = "ArrowDown", ["left"] = "ArrowLeft", ["right"] = "ArrowRight",
            ["caps_lock"] = "CapsLock", ["num_lock"] = "NumLock", ["scroll_lock"] = "ScrollLock",
            ["print_screen"] = "PrintScreen", ["pause"] = "Pause", ["menu"] = "ContextMenu"
        };
        for (int i = 1; i <= 20; i++) k[$"f{i}"] = $"F{i}";
        for (char c = 'a'; c <= 'z'; c++) k[c.ToString()] = $"Key{char.ToUpperInvariant(c)}";
        for (char c = '0'; c <= '9'; c++) k[c.ToString()] = $"Digit{c}";
        return k;
    }

    /// <summary>What a pad does is an action of its own or a macro, or neither.</summary>
    sealed record OldPad(PadPlace Place, PadLook Look, Macro? Macro, ButtonAction? Action = null);
    sealed record OldProfile(string Name, List<PadPage> Pages, List<OldPad> Pads);

    readonly Func<string, string?> _keyFor;
    readonly List<string> _skipped = [];
    readonly List<OldProfile> _profiles = [];
    int _open;

    LaunchpadImport(Func<string, string?> keyFor) => _keyFor = keyFor;

    /// <summary>
    /// Adds the pads to the settings without replacing any. The open profile's pads go to the current profile when that has none.
    /// Every other one becomes a new profile, which keeps the current profile's settings for the other devices.
    /// </summary>
    /// <param name="keyFor">Finds the key that a sign such as "ö" is printed on.</param>
    public static ImportResult Into(Config config, string json, Func<string, string?> keyFor)
    {
        var import = new LaunchpadImport(keyFor);
        // Everything is read before anything is changed.
        try { import.Read(json); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new InvalidDataException("This file has no pads from DeviceMacro or Launchpad Macro.", e);
        }
        import.Add(config);
        return new(import._profiles.Count, import._profiles.Sum(p => p.Pads.Count), import._skipped);
    }

    static string Text(JsonElement e, string name, string standard = "") =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : standard;

    void Read(string json)
    {
        using var file = JsonDocument.Parse(json);
        var root = file.RootElement;
        if (root.TryGetProperty(PadFile.Mark, out _))
        {
            ReadOwn(JsonSerializer.Deserialize(json, ConfigJson.Default.PadFile)!);
            return;
        }
        // Files from before Launchpad Macro 0.9 have only pages.
        if (root.TryGetProperty("profiles", out var profiles))
        {
            foreach (var p in profiles.EnumerateArray()) _profiles.Add(ReadProfile(Text(p, "name"), p.GetProperty("pages")));
            _open = root.TryGetProperty("profile", out var open) && open.TryGetInt32(out int i) && i >= 0 && i < _profiles.Count ? i : 0;
        }
        else _profiles.Add(ReadProfile("Launchpad", root.GetProperty("pages")));
        if (_profiles.Count == 0) throw new FormatException("No profiles");
    }

    /// <summary>All pads as text, for a file that can be imported on this or another computer.</summary>
    public static string Export(Config config)
    {
        var file = new PadFile();
        var used = new HashSet<string>();
        foreach (var p in config.Profiles.Where(p => p.HasPads))
        {
            if (p == config.CurrentOf(DeviceIds.Launchpad)) file.Active = file.Profiles.Count;
            var buttons = p.ButtonsOf(DeviceIds.Launchpad);
            file.Profiles.Add(new() { Name = p.Name, Pads = new() { Pages = p.PadPages, Buttons = buttons } });
            foreach (var a in buttons.Values.SelectMany(b => b.All).Where(a => a.Kind == ActionKind.Macro && a.MacroId != null)) used.Add(a.MacroId!);
        }
        file.Macros = [.. config.Macros.Where(m => used.Contains(m.Id))];
        return JsonSerializer.Serialize(file, ConfigJson.Default.PadFile);
    }

    void ReadOwn(PadFile file)
    {
        if (file.LaunchpadPads > 1) throw new FormatException("From a newer version");
        // The same repairs as for the settings, because a file can be damaged or edited by hand.
        var macros = new Dictionary<string, Macro>();
        foreach (var m in (file.Macros ?? []).Where(m => m != null))
        {
            m.Repair();
            macros.TryAdd(m.Id, m);
        }
        _named = macros;
        foreach (var from in (file.Profiles ?? []).Where(p => p?.Pads != null))
        {
            var clean = new Profile { Name = from.Name, PadPages = from.Pads.Pages, Buttons = new() { [DeviceIds.Launchpad] = from.Pads.Buttons } };
            clean.Repair();
            var p = new OldProfile(clean.Name.Length > 0 ? clean.Name : "Launchpad", clean.PadPages, []);
            var buttons = clean.ButtonsOf(DeviceIds.Launchpad);
            foreach (var page in p.Pages)
                foreach (var (x, y) in PadPlace.All)
                {
                    var place = new PadPlace(page.Id, x, y);
                    var look = clean.LookOf(place);
                    var action = buttons.GetValueOrDefault(place.Id);
                    var macro = action is { Kind: ActionKind.Macro, MacroId: { } id } ? macros.GetValueOrDefault(id)?.Copy() : null;
                    if (action?.Kind == ActionKind.Macro && macro == null) action = null;
                    if (look != null || action != null || macro != null) p.Pads.Add(new(place, look ?? new(), macro, action));
                }
            _profiles.Add(p);
        }
        if (_profiles.Count == 0) throw new FormatException("No profiles");
        _open = Math.Clamp(file.Active, 0, _profiles.Count - 1);
    }

    /// <summary>The macros of a file of this app by the ids they have there, for the other ways of pads.</summary>
    Dictionary<string, Macro> _named = [];

    OldProfile ReadProfile(string name, JsonElement pages)
    {
        var p = new OldProfile(name.Length > 0 ? name : $"Launchpad {_profiles.Count + 1}", [], []);
        foreach (var old in pages.EnumerateArray())
        {
            string id = $"{p.Pages.Count + 1}";
            var page = new PadPage { Id = id, Name = Text(old, "name", $"Page {id}") };
            p.Pages.Add(page);
            if (!old.TryGetProperty("pads", out var pads)) continue;
            foreach (var pad in pads.EnumerateObject())
            {
                if (PadPlace.ParseKey(pad.Name) is not var (x, y)) throw new FormatException($"No such pad: {pad.Name}");
                p.Pads.Add(ReadPad(new(id, x, y), pad.Value, $"{p.Name}, {page.Name}"));
            }
        }
        if (p.Pages.Count == 0) throw new FormatException("No pages");
        return p;
    }

    OldPad ReadPad(PadPlace place, JsonElement pad, string where)
    {
        string label = Text(pad, "label"), color = Text(pad, "color");
        var look = new PadLook
        {
            Label = label,
            Color = Rgb.TryParse(color, out var c) ? c.ToHex() : PadLook.FirstColor,
            Effect = ReadEffect(Text(pad, "effect"))
        };
        var macro = new Macro
        {
            Name = label.Trim().Length > 0 ? label.Trim() : place.Name,
            Repeat = Text(pad, "mode") switch { "hold" => RepeatMode.Hold, "repeat" => RepeatMode.WhileHeld, "toggle" => RepeatMode.Toggle, _ => RepeatMode.Once }
        };
        if (pad.TryGetProperty("steps", out var steps))
            foreach (var s in steps.EnumerateArray())
                try { macro.Steps.AddRange(ReadStep(s)); }
                catch (NotSupportedException e) { _skipped.Add($"{where}, {place.Name}: {e.Message}"); }
        return Simple(macro) is { } simple ? new(place, look, null, simple) : new(place, look, macro.Steps.Count > 0 ? macro : null);
    }

    static PadEffect ReadEffect(string name) => name switch
    {
        "pulse" => PadEffect.Pulse, "blink" => PadEffect.Blink, "rainbow" => PadEffect.Rainbow, "off" => PadEffect.Off, _ => PadEffect.Steady
    };

    IEnumerable<MacroStep> ReadStep(JsonElement s)
    {
        string kind = Text(s, "type"), value = Text(s, "value");
        double Number() => s.GetProperty("value").GetDouble();
        // The old app also skips steps that were never filled in.
        if (kind is "hotkey" or "text" or "open" or "window" or "sound" && value.Trim().Length == 0) return [];
        return kind switch
        {
            "hotkey" => [Hotkey(value)],
            "text" => [new() { Kind = StepKind.Text, Text = value }],
            "open" when value.Contains("://") => [new() { Kind = StepKind.Url, Target = value }],
            "open" => [new() { Kind = StepKind.Launch, Target = value }],
            "window" => [new() { Kind = StepKind.Focus, Target = value, Title = Text(s, "title") }],
            "sound" => [new() { Kind = StepKind.Sound, Target = value.Trim().Trim('"'), Volume = s.TryGetProperty("volume", out var v) ? v.GetInt32() : 100 }],
            "stop_sounds" => [new() { Kind = StepKind.StopSounds }],
            "delay" => [new() { Kind = StepKind.Wait, Ms = (int)Math.Round(Number() * 1000) }],
            "page" => [new() { Kind = StepKind.PadPage, Page = $"{(int)Number() + 1}" }],
            "stealth" => [new() { Kind = StepKind.PadStealth }],
            "color" when value == "normal" => [new() { Kind = StepKind.PadColor }],
            "color" => [new() { Kind = StepKind.PadColor, Color = value.ToUpperInvariant(), Effect = ReadEffect(Text(s, "effect")) }],
            "mouse" => value switch
            {
                "scroll_up" => [new() { Kind = StepKind.Scroll, Y = 1 }],
                "scroll_down" => [new() { Kind = StepKind.Scroll, Y = -1 }],
                "double" => [Click(MouseButton.Left), Click(MouseButton.Left)],
                "right" => [Click(MouseButton.Right)],
                "middle" => [Click(MouseButton.Middle)],
                _ => [Click(MouseButton.Left)]
            },
            _ => throw new NotSupportedException($"unknown step \"{kind}\"")
        };
    }

    static MacroStep Click(MouseButton b) => new() { Kind = StepKind.Click, Button = b };

    MacroStep Hotkey(string text)
    {
        string t = text.Trim().ToLowerInvariant();
        // A plus sign at the end is the key itself.
        var names = t == "+" ? ["+"] : t.EndsWith("++") ? [.. t[..^2].Split('+'), "+"] : t.Split('+');
        var parts = names.Select(n => n.Trim().Replace(' ', '_')).Select(n => n == "plus" ? "+" : n).ToList();
        if (parts.Count == 1 && Media.TryGetValue(parts[0], out var media)) return new() { Kind = StepKind.Media, Media = media };
        var ids = parts.Select(n => Keys.GetValueOrDefault(n) ?? _keyFor(n) ?? throw new NotSupportedException($"the key \"{n}\" in \"{text}\"")).ToList();
        return ids.Count == 1 ? new() { Kind = StepKind.KeyPress, Key = ids[0] } : new() { Kind = StepKind.Shortcut, Shortcut = ids };
    }

    /// <summary>What a pad does without needing a macro of its own, so that the macro list stays short.</summary>
    static ButtonAction? Simple(Macro m)
    {
        if (m.Steps.Count != 1) return null;
        var s = m.Steps[0];
        return (m.Repeat, s.Kind) switch
        {
            (RepeatMode.Once, StepKind.Media) => new() { Kind = ActionKind.Media, Media = s.Media },
            (RepeatMode.Once, StepKind.Shortcut) => new() { Kind = ActionKind.Shortcut, Shortcut = s.Shortcut },
            (RepeatMode.Once, StepKind.KeyPress) => new() { Kind = ActionKind.Shortcut, Shortcut = [s.Key!] },
            (RepeatMode.Hold, StepKind.KeyPress) => new() { Kind = ActionKind.Key, Key = s.Key },
            _ => null
        };
    }

    void Add(Config config)
    {
        static string Content(Macro m)
        {
            var copy = m.Copy();
            copy.Id = "";
            copy.Folder = new Macro().Folder;
            return JsonSerializer.Serialize(copy, ConfigJson.Default.Macro);
        }
        // Copied pads hold the same macro again, and one in the list is enough.
        var known = new Dictionary<string, string>();
        foreach (var m in config.Macros) known.TryAdd(Content(m), m.Id);

        var home = config.CurrentOf(DeviceIds.Launchpad);
        bool intoCurrent = !home.HasPads;
        Profile open = home;
        for (int i = 0; i < _profiles.Count; i++)
        {
            var old = _profiles[i];
            Profile target = home;
            if (i != _open || !intoCurrent)
            {
                string name = old.Name;
                for (int n = 2; config.Profiles.Any(p => p.Name == name); n++) name = $"{old.Name} {n}";
                target = home.Copy(name);
                config.Profiles.Add(target);
                if (i == _open) open = target;
            }
            target.PadPages = old.Pages;
            var buttons = target.Buttons[DeviceIds.Launchpad] = [];
            foreach (var pad in old.Pads)
            {
                target.SetLook(pad.Place, pad.Look);
                string Add(Macro macro)
                {
                    string content = Content(macro);
                    if (known.TryGetValue(content, out var id)) return id;
                    known[content] = id = macro.Id = Macro.NewId();
                    macro.Name = config.FreeMacroName(macro.Name);
                    config.Macros.Add(macro);
                    return id;
                }
                var action = pad.Action;
                if (pad.Macro is { } main) action = ButtonAction.With(action, null, new() { Kind = ActionKind.Macro, MacroId = Add(main), Repeat = action?.Repeat, RepeatDelayMs = action?.RepeatDelayMs });
                foreach (var (way, a) in action?.Ways?.ToList() ?? [])
                    if (a.Kind == ActionKind.Macro) action = ButtonAction.With(action, way, _named.GetValueOrDefault(a.MacroId ?? "")?.Copy() is { } other ? a.Playing(Add(other)) : null);
                if (action != null) buttons[pad.Place.Id] = action;
            }
        }
        if (open != home) config.UseIn(DeviceIds.Launchpad, open);
        config.SettleMacros();
    }
}
