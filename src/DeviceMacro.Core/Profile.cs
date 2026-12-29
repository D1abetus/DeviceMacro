using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeviceMacro.Core;

/// <summary>Hold plays the steps once and keeps their keys and mouse buttons down until the button is let go.</summary>
public enum RepeatMode { Once, WhileHeld, Toggle, Hold }
public enum StepKind { KeyDown, KeyUp, KeyPress, Shortcut, Text, Wait, Click, MouseDown, MouseUp, MouseMove, Launch, Focus, Media, Url, Scroll, Sound, StopSounds, PadColor, PadPage, PadStealth }
public enum MouseButton { Left, Right, Middle, Forward, Back }
public enum MediaAction { PlayPause, Next, Previous, Stop, Mute, VolumeUp, VolumeDown }
public enum LightEffect { Static, Breathing, Wave, Cycle, Off }

/// <summary>One line of a macro. Each kind uses only the fields it needs; the rest stay out of the file.</summary>
public sealed class MacroStep
{
    public StepKind Kind { get; set; }
    /// <summary>Key id, for key steps.</summary>
    public string? Key { get; set; }
    /// <summary>Key ids pressed together, modifiers first.</summary>
    public List<string>? Shortcut { get; set; }
    public string? Text { get; set; }
    /// <summary>How long to wait, or how long to hold a key or button. A hold without a time lasts until it is let go.
    /// For text, the pause after each letter.</summary>
    public int? Ms { get; set; }
    /// <summary>For waiting: up to this many milliseconds more, by chance.</summary>
    public int? RandomMs { get; set; }
    /// <summary>Screen position in pixels, for moving the mouse. For the wheel, Y is the number of notches, up being positive.</summary>
    public int? X { get; set; }
    public int? Y { get; set; }
    public MouseButton? Button { get; set; }
    /// <summary>What to open, the sound file to play, or the program whose window to bring to the front.</summary>
    public string? Target { get; set; }
    public string? Arguments { get; set; }
    /// <summary>Part of the window title. Empty matches any window of the program.</summary>
    public string? Title { get; set; }
    public MediaAction? Media { get; set; }
    /// <summary>0 to 100, for sounds.</summary>
    public int? Volume { get; set; }
    /// <summary>For a pad's look. No color means the pad's own look.</summary>
    public string? Color { get; set; }
    public PadEffect? Effect { get; set; }
    /// <summary>Id of the Launchpad page to open.</summary>
    public string? Page { get; set; }
}

public sealed class Macro
{
    /// <summary>Buttons point to a macro by this, so it can be renamed.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<MacroStep> Steps { get; set; } = [];
    public RepeatMode Repeat { get; set; }
    public int RepeatDelayMs { get; set; } = 50;

    // Up to version 0.2 a macro was one action with a kind. These are read once and turned into steps.
    [JsonInclude] internal string? Kind { get; set; }
    [JsonInclude] internal string? Text { get; set; }
    [JsonInclude] internal List<string>? Shortcut { get; set; }
    [JsonInclude] internal string? Target { get; set; }
    [JsonInclude] internal string? Arguments { get; set; }
    [JsonInclude] internal MediaAction? Media { get; set; }

    /// <summary>Opening a program over and over is never what someone wants.</summary>
    [JsonIgnore] public bool CanRepeat => Steps.All(s => s.Kind is not (StepKind.Launch or StepKind.Url));

    /// <summary>The button stands in for a key or mouse button: down together, up together.</summary>
    [JsonIgnore] public bool HoldsUntilRelease { get; private init; }

    public static Macro Holding(MacroStep down) => new() { HoldsUntilRelease = true, Repeat = RepeatMode.WhileHeld, Steps = [down] };

    public static string NewId() => Guid.NewGuid().ToString("N");

    public static MacroStep Copy(MacroStep s) => new Macro { Steps = [s] }.Copy().Steps[0];
    public Macro Copy() => JsonSerializer.Deserialize(JsonSerializer.Serialize(this, ConfigJson.Default.Macro), ConfigJson.Default.Macro)!;

    internal void Repair()
    {
        Id ??= "";
        Name ??= "";
        Steps = Steps?.Where(s => s != null).ToList() ?? [];
        MacroStep? old = Kind switch
        {
            "Text" => new() { Kind = StepKind.Text, Text = Text },
            "Shortcut" => new() { Kind = StepKind.Shortcut, Shortcut = Shortcut },
            "Launch" => new() { Kind = StepKind.Launch, Target = Target, Arguments = Arguments },
            "Media" => new() { Kind = StepKind.Media, Media = Media },
            _ => null
        };
        if (old != null) Steps = [old];
        else if (Kind == "None") Steps = [];
        (Kind, Text, Shortcut, Target, Arguments, Media) = (null, null, null, null, null, null);
    }
}

public sealed class Lighting
{
    public LightEffect Effect { get; set; } = LightEffect.Static;
    /// <summary>Seconds for one full round of a moving effect.</summary>
    public double Seconds { get; set; } = 4;
    public int Brightness { get; set; } = 100;
    /// <summary>Color of every light that has no color of its own.</summary>
    public string BaseColor { get; set; } = "#00A3FF";
    /// <summary>Colors by key id.</summary>
    public Dictionary<string, string> Keys { get; set; } = [];
}

public sealed partial class Profile
{
    public string Name { get; set; } = "Default";
    /// <summary>What the buttons do, by device and then by button. A button that is missing has its default.</summary>
    public Dictionary<string, Dictionary<string, ButtonAction>> Buttons { get; set; } = [];
    public Lighting Lighting { get; set; } = new();

    /// <summary>Read once from settings of version 0.6 and older.</summary>
    [JsonInclude] internal Macro?[]? GKeys { get; set; }

    public Dictionary<string, ButtonAction> ButtonsOf(string device)
    {
        if (!Buttons.TryGetValue(device, out var b)) Buttons[device] = b = [];
        return b;
    }

    public Profile Copy(string name)
    {
        var p = JsonSerializer.Deserialize(JsonSerializer.Serialize(this, ConfigJson.Default.Profile), ConfigJson.Default.Profile)!;
        p.Name = name;
        return p;
    }

    internal void Repair()
    {
        Name ??= "Profile";
        Buttons ??= [];
        foreach (string device in Buttons.Keys.ToList())
            Buttons[device] = (Buttons[device] ?? []).Where(b => b.Value != null).ToDictionary();
        Lighting ??= new();
        Lighting.Keys ??= [];
        Lighting.Brightness = Math.Clamp(Lighting.Brightness, 0, 100);
        Lighting.Seconds = Math.Clamp(Lighting.Seconds, 0.5, 30);
        RepairPads();
        RepairTriggers();
    }
}

public sealed partial class Config
{
    /// <summary>Every macro, shared by all devices and profiles.</summary>
    public List<Macro> Macros { get; set; } = [];
    public List<Profile> Profiles { get; set; } = [new()];
    public int Active { get; set; }
    /// <summary>Null until the person chooses.</summary>
    public bool? IsoLayout { get; set; }
    /// <summary>A microphone that is heard on the second output together with the sounds. Empty is what Windows uses, null is none.</summary>
    public string? SoundInput { get; set; }
    /// <summary>Where "Play sound" steps are heard. Empty is what Windows uses.</summary>
    public string SoundOutput { get; set; } = "";
    /// <summary>A second output that plays the same sounds, or null for none.</summary>
    public string? SecondSoundOutput { get; set; }
    [JsonIgnore] public bool IsNordic => IsoLayout ?? true;

    [JsonIgnore] public Profile Current => Profiles[Active];

    /// <summary>
    /// Loads saved settings. A file that can't be read is kept beside the new one, never overwritten.
    /// </summary>
    public static Config Load(string path, out string? problem)
    {
        problem = null;
        if (!File.Exists(path)) return new();
        try
        {
            var c = Parse(File.ReadAllText(path), out bool converted);
            // Older versions can't read the new file, so the last one they wrote stays beside it.
            if (converted) File.Copy(path, $"{path}.before-0.7", true);
            return c;
        }
        catch (Exception e) when (e is JsonException or InvalidDataException)
        {
            string kept = $"{path}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Copy(path, kept, true);
            problem = $"Your saved settings could not be read, so this is a fresh start. The old file is kept at {kept}";
            return new();
        }
    }

    public static Config Parse(string json) => Parse(json, out _);

    static Config Parse(string json, out bool converted)
    {
        var c = JsonSerializer.Deserialize(json, ConfigJson.Default.Config) ?? throw new InvalidDataException("Empty settings file");
        c.Profiles = c.Profiles?.Where(p => p != null).ToList() ?? [];
        if (c.Profiles.Count == 0) c.Profiles.Add(new());
        c.Macros = c.Macros?.Where(m => m != null).ToList() ?? [];
        foreach (var m in c.Macros)
        {
            m.Repair();
            if (m.Id.Length == 0) m.Id = Macro.NewId();
        }
        foreach (var p in c.Profiles) p.Repair();
        c.SoundOutput ??= "";
        c.VoiceInput ??= "";
        c.RecordSeconds = Math.Clamp(c.RecordSeconds, 1, 20);
        converted = c.Profiles.Any(p => p.GKeys != null);
        c.MoveOldMacros();
        c.Active = Math.Clamp(c.Active, 0, c.Profiles.Count - 1);
        return c;
    }

    public string ToJson() => JsonSerializer.Serialize(this, ConfigJson.Default.Config);

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, ToJson());
        File.Move(temp, path, true);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, UseStringEnumConverter = true)]
[JsonSerializable(typeof(Config))]
[JsonSerializable(typeof(Profile))]
[JsonSerializable(typeof(Macro))]
[JsonSerializable(typeof(PadState))]
[JsonSerializable(typeof(PadFile))]
internal partial class ConfigJson : JsonSerializerContext;
