using System.Text.Json;

namespace DeviceMacro.Core;

/// <summary>
/// Reads the settings of the separate VoiceMacro and SoundMacro apps. The files are only read, never changed.
/// The open profile goes to the current one when that has no words or sounds. Another goes to the profile with the same name,
/// or becomes a new profile that keeps the current settings for everything else.
/// </summary>
public static class TriggerImport
{
    /// <summary>Finds a key by its Windows key code, such as 65 for A.</summary>
    public delegate string? KeyByCode(int code);

    sealed record Old<T>(string Name, bool Open, List<(T Trigger, List<MacroStep> Steps)> Triggers, Action<Profile> Settings) where T : Trigger;

    static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    static double Number(JsonElement e, string name, double standard = 0) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : standard;
    static bool Flag(JsonElement e, string name, bool standard) => e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : standard;
    static IEnumerable<JsonElement> List(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];
    static int Ms(double seconds) => (int)Math.Round(Math.Clamp(seconds, 0, 3600) * 1000);

    static T Guard<T>(string app, Func<T> read)
    {
        try { return read(); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new InvalidDataException($"This file has no settings from {app}.", e);
        }
    }

    public static ImportResult Voice(Config config, string json, KeyByCode keyByCode)
    {
        var skipped = new List<string>();
        var (profiles, input) = Guard("VoiceMacro", () =>
        {
            using var file = JsonDocument.Parse(json);
            var root = file.RootElement;
            string open = Text(root, "profile");
            var all = new List<Old<VoiceWord>>();
            foreach (var p in root.GetProperty("profiles").EnumerateObject())
            {
                var language = Text(p.Value, "language") == "Finnish" ? VoiceLanguage.Finnish : VoiceLanguage.English;
                bool sentences = Flag(p.Value, "sentences", true);
                all.Add(new(p.Name, p.Name == open, [.. List(p.Value, "words").Select(w =>
                {
                    var word = new VoiceWord { Id = Macro.NewId(), Text = Text(w, "word"), Active = Flag(w, "active", true), Threshold = Number(w, "threshold", 0.6), Cooldown = Number(w, "cooldown", 1) };
                    return (word, Steps(w, $"{p.Name}, {word.Text}", skipped, s => VoiceKeys(s, keyByCode)));
                })], t => (t.Voice.Language, t.Voice.Sentences) = (language, sentences)));
            }
            return (all, Text(root, "device"));
        });
        int count = Add(config, profiles, DeviceIds.Voice, p => p.Voice.Words);
        if (config.VoiceInput.Length == 0) config.VoiceInput = input;
        return new(profiles.Count(p => p.Triggers.Count > 0), count, skipped);
    }

    /// <param name="keyBySign">Finds the key that a sign such as "ö" is printed on.</param>
    /// <param name="copy">Copies a recording by its old file name and returns the new one, or null when it is missing.</param>
    public static ImportResult Sound(Config config, string json, Func<string, string?> keyBySign, Func<string, string?> copy)
    {
        var skipped = new List<string>();
        var profiles = Guard("SoundMacro", () =>
        {
            using var file = JsonDocument.Parse(json);
            var root = file.RootElement;
            // Versions before 0.7 had one list for everything.
            bool old = !root.TryGetProperty("profiles", out _);
            if (old && !root.TryGetProperty("sounds", out _)) throw new FormatException("No sounds");
            string open = Text(root, "profile");
            var all = new List<Old<SoundClip>>();
            foreach (var p in old ? [root] : List(root, "profiles"))
            {
                string name = old ? "Default" : Text(p, "name");
                bool window = Text(p, "mode") == "window";
                var device = p.TryGetProperty("device", out var d) && d.ValueKind == JsonValueKind.Object ? d : default(JsonElement?);
                var program = p.TryGetProperty("window", out var w) && w.ValueKind == JsonValueKind.Object ? w : default(JsonElement?);
                var source = new SoundSettings
                {
                    OneWindow = window, Device = device is { } dev ? Text(dev, "name") : "", Microphone = device is { } mic && !Flag(mic, "loop", true),
                    Program = program is { } exe ? Text(exe, "exe") : null, Title = program is { } t ? Text(t, "title") : null
                };
                all.Add(new(name, old || Text(p, "id") == open, [.. List(p, "sounds").Select(s =>
                {
                    var clip = new SoundClip
                    {
                        Id = Macro.NewId(), Name = Text(s, "name"), File = Text(s, "file"), Active = Flag(s, "enabled", true),
                        Threshold = Number(s, "threshold", 0.75), Cooldown = Number(s, "cooldown", 1), MatchSeconds = Number(s, "max_len", 0.5)
                    };
                    return (clip, Steps(s, $"{name}, {clip.Name}", skipped, x => SoundKeys(x, keyBySign)));
                })], to => (to.Sound.OneWindow, to.Sound.Device, to.Sound.Microphone, to.Sound.Program, to.Sound.Title) =
                    (source.OneWindow, source.Device, source.Microphone, source.Program, source.Title)));
            }
            return all;
        });
        // Files are copied only after everything could be read.
        foreach (var p in profiles)
            p.Triggers.RemoveAll(t =>
            {
                if (copy(Path.GetFileName(t.Trigger.File)) is { } file)
                {
                    t.Trigger.File = file;
                    return false;
                }
                skipped.Add($"{p.Name}, {t.Trigger.Name}: the recording is missing");
                return true;
            });
        int count = Add(config, profiles, DeviceIds.Sound, p => p.Sound.Clips);
        return new(profiles.Count(p => p.Triggers.Count > 0), count, skipped);
    }

    // --- steps -------------------------------------------------------------------------

    static List<MacroStep> Steps(JsonElement trigger, string where, List<string> skipped, Func<JsonElement, List<string>> keys)
    {
        var steps = new List<MacroStep>();
        foreach (var s in List(trigger, "steps"))
            try { steps.AddRange(Step(s, keys)); }
            catch (Exception e) when (e is NotSupportedException or KeyNotFoundException or InvalidOperationException) { skipped.Add($"{where}: {e.Message}"); }
        return steps;
    }

    static List<string> VoiceKeys(JsonElement s, KeyByCode find)
    {
        List<string> keys = [.. List(s, "mods").Select(m => LaunchpadImport.Keys[m.GetString()!.ToLowerInvariant()])];
        int code = (int)Number(s, "vk");
        keys.Add(find(code) ?? throw new NotSupportedException($"the key \"{Text(s, "label")}\" is not known here"));
        return keys;
    }

    static List<string> SoundKeys(JsonElement s, Func<string, string?> find) =>
        [.. Text(s, "keys").Split('+').Select(k => LaunchpadImport.Keys.GetValueOrDefault(k) ?? find(k) ?? throw new NotSupportedException($"the key \"{k}\" is not known here"))];

    static MouseButton Button(JsonElement s) => Text(s, "button") switch { "right" => MouseButton.Right, "middle" => MouseButton.Middle, _ => MouseButton.Left };

    static IEnumerable<MacroStep> Step(JsonElement s, Func<JsonElement, List<string>> keys)
    {
        // VoiceMacro has x and y in the step itself, SoundMacro has a pair called pos.
        MacroStep? Position()
        {
            if (s.TryGetProperty("pos", out var pos) && pos.ValueKind == JsonValueKind.Array) return new() { Kind = StepKind.MouseMove, X = (int)pos[0].GetDouble(), Y = (int)pos[1].GetDouble() };
            return s.TryGetProperty("x", out _) ? new() { Kind = StepKind.MouseMove, X = (int)Number(s, "x"), Y = (int)Number(s, "y") } : null;
        }
        string type = Text(s, "type");
        int time = Ms(Number(s, "seconds"));
        switch (type)
        {
            case "move": return Position() is { } to ? [to] : [];
            case "click":
                var clicks = Enumerable.Range(0, Math.Clamp((int)Number(s, "count", 1), 1, 2)).Select(_ => new MacroStep { Kind = StepKind.Click, Button = Button(s) });
                return Position() is { } at ? [at, .. clicks] : clicks;
            case "key":
                var press = keys(s);
                return [press.Count == 1 ? new() { Kind = StepKind.KeyPress, Key = press[0] } : new() { Kind = StepKind.Shortcut, Shortcut = press }];
            case "hold" when Text(s, "button").Length > 0: return [new() { Kind = StepKind.MouseDown, Button = Button(s), Ms = Math.Max(1, time) }];
            case "hold":
                var held = keys(s);
                return
                [
                    .. held[..^1].Select(k => new MacroStep { Kind = StepKind.KeyDown, Key = k }),
                    new() { Kind = StepKind.KeyDown, Key = held[^1], Ms = Math.Max(1, time) },
                    .. held[..^1].AsEnumerable().Reverse().Select(k => new MacroStep { Kind = StepKind.KeyUp, Key = k })
                ];
            case "wait":
                int random = Ms(Number(s, "random", Number(s, "jitter")));
                return [new() { Kind = StepKind.Wait, Ms = time, RandomMs = random > 0 ? random : null }];
            case "scroll": return [new() { Kind = StepKind.Scroll, Y = (int)Number(s, "amount") }];
            // Titles change all the time, so the program is enough when it is known.
            case "front": return [Text(s, "exe") is { Length: > 0 } exe ? new() { Kind = StepKind.Focus, Target = exe, Title = "" } : new() { Kind = StepKind.Focus, Target = "", Title = Text(s, "title") }];
            default: throw new NotSupportedException($"unknown step \"{type}\"");
        }
    }

    // --- adding ------------------------------------------------------------------------

    static int Add<T>(Config config, List<Old<T>> profiles, string device, Func<Profile, List<T>> listOf) where T : Trigger
    {
        int count = 0;
        // Copied macros are the same again, and one in the list is enough.
        var known = new Dictionary<string, string>();
        var home = config.Current;
        int active = config.Active;
        bool homeFree = listOf(home).Count == 0;
        foreach (var old in profiles.Where(p => p.Triggers.Count > 0))
        {
            var target = old.Open && homeFree ? home
                : config.Profiles.FirstOrDefault(p => p != home && p.Name.Equals(old.Name, StringComparison.OrdinalIgnoreCase) && listOf(p).Count == 0);
            if (target == null)
            {
                string name = old.Name.Length > 0 ? old.Name : "Profile";
                for (int n = 2; config.Profiles.Any(p => p.Name == name); n++) name = $"{old.Name} {n}";
                target = home.Copy(name);
                listOf(target).Clear();
                target.Buttons.Remove(device);
                config.Profiles.Add(target);
            }
            old.Settings(target);
            foreach (var (trigger, steps) in old.Triggers)
            {
                listOf(target).Add(trigger);
                count++;
                if (steps.Count == 0) continue;
                string content = JsonSerializer.Serialize(new Macro { Steps = steps }, ConfigJson.Default.Macro);
                if (!known.TryGetValue(content, out var id))
                {
                    var macro = new Macro { Id = Macro.NewId(), Name = config.FreeMacroName(trigger.GetLabel()), Steps = steps };
                    known[content] = id = macro.Id;
                    config.Macros.Add(macro);
                }
                target.ButtonsOf(device)[trigger.Id] = new() { Kind = ActionKind.Macro, MacroId = id };
            }
            target.Repair();
        }
        config.Active = active;
        config.SettleMacros();
        return count;
    }
}
