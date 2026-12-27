using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeviceMacro.Core;

public enum RepeatMode { Once, WhileHeld, Toggle }
public enum StepKind { KeyDown, KeyUp, KeyPress, Shortcut, Text, Wait, Click, MouseDown, MouseUp, MouseMove, Launch, Focus, Media }
public enum MouseButton { Left, Right, Middle }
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
    /// <summary>How long to wait, or how long to hold a key or button. A hold without a time lasts until it is let go.</summary>
    public int? Ms { get; set; }
    /// <summary>Screen position in pixels, for moving the mouse.</summary>
    public int? X { get; set; }
    public int? Y { get; set; }
    public MouseButton? Button { get; set; }
    /// <summary>What to open, or the program whose window to bring to the front.</summary>
    public string? Target { get; set; }
    public string? Arguments { get; set; }
    /// <summary>Part of the window title. Empty matches any window of the program.</summary>
    public string? Title { get; set; }
    public MediaAction? Media { get; set; }
}

public sealed class Macro
{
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
    [JsonIgnore] public bool CanRepeat => Steps.All(s => s.Kind != StepKind.Launch);

    internal void Repair()
    {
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

public sealed class Profile
{
    public string Name { get; set; } = "Default";
    public Macro[] GKeys { get; set; } = NewKeys();
    public Lighting Lighting { get; set; } = new();

    static Macro[] NewKeys() => Enumerable.Range(0, KeyMap.GKeyCount).Select(_ => new Macro()).ToArray();

    public Profile Copy(string name)
    {
        var p = JsonSerializer.Deserialize(JsonSerializer.Serialize(this, ConfigJson.Default.Profile), ConfigJson.Default.Profile)!;
        p.Name = name;
        return p;
    }

    internal void Repair()
    {
        var keys = NewKeys();
        for (int i = 0; i < Math.Min(GKeys?.Length ?? 0, keys.Length); i++) keys[i] = GKeys![i] ?? keys[i];
        GKeys = keys;
        foreach (var m in GKeys) m.Repair();
        Lighting ??= new();
        Lighting.Keys ??= [];
        Lighting.Brightness = Math.Clamp(Lighting.Brightness, 0, 100);
        Lighting.Seconds = Math.Clamp(Lighting.Seconds, 0.5, 30);
    }
}

public sealed class Config
{
    public List<Profile> Profiles { get; set; } = [new()];
    public int Active { get; set; }
    /// <summary>Null until the person chooses.</summary>
    public bool? IsoLayout { get; set; }
    [JsonIgnore] public bool IsNordic => IsoLayout ?? true;
    public bool AutoUpdate { get; set; } = true;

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
            return Parse(File.ReadAllText(path));
        }
        catch (Exception e) when (e is JsonException or InvalidDataException)
        {
            string kept = $"{path}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Copy(path, kept, true);
            problem = $"Your saved settings could not be read, so this is a fresh start. The old file is kept at {kept}";
            return new();
        }
    }

    public static Config Parse(string json)
    {
        var c = JsonSerializer.Deserialize(json, ConfigJson.Default.Config) ?? throw new InvalidDataException("Empty settings file");
        c.Profiles = c.Profiles?.Where(p => p != null).ToList() ?? [];
        if (c.Profiles.Count == 0) c.Profiles.Add(new());
        foreach (var p in c.Profiles) p.Repair();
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
internal partial class ConfigJson : JsonSerializerContext;
