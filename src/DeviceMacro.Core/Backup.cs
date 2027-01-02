using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace DeviceMacro.Core;

/// <summary>What stands first in a backup file. It tells such a file from any other zip file.</summary>
public sealed class BackupNote
{
    public const string Mark = "DeviceMacroBackup";
    [System.Text.Json.Serialization.JsonPropertyName(Mark)] public int Format { get; set; }
    /// <summary>The version of the app that made it.</summary>
    public string Version { get; set; } = "";
    public DateTime Made { get; set; }
    /// <summary>Only some macros and their folders, not the settings.</summary>
    public bool MacrosOnly { get; set; }
    /// <summary>The kind of the device when the file has only the buttons and settings of one, and the macros that they play. See <see cref="DeviceFile"/>.</summary>
    public string? Device { get; set; }
    /// <summary>What the device is called, for the person who gets the file.</summary>
    public string? DeviceName { get; set; }
    /// <summary>The names, in the backup, of the sound files that "Play sound" steps play, by their path on the computer it was made on.</summary>
    public Dictionary<string, string> Sounds { get; set; } = [];
}

/// <summary>The settings from a backup file, read and repaired. Nothing is put in place yet.</summary>
public sealed record BackupContent(string File, BackupNote Note, Config Config);

/// <summary>
/// All settings, or some macros, in one zip file with the sounds and pictures that they use. Home is the app's own folder.
/// </summary>
public static class Backup
{
    /// <summary>The app's folders for recorded sounds, pictures on keys, and sounds that came with a backup.</summary>
    public const string Recordings = "sounds", Images = "key-images", MacroSounds = "macro-sounds";
    const string NoteName = "backup.json", SettingsName = "settings.json";
    const int Format = 1;
    /// <summary>Versions that do not know files of one device would put them in the place of all settings. They refuse a newer format.</summary>
    const int DeviceFormat = 2;

    static IEnumerable<MacroStep> SoundSteps(Config c) => c.Macros.SelectMany(m => m.AllSteps)
        .Concat(c.Profiles.SelectMany(p => p.AllButtons).SelectMany(b => b.Value.Values).SelectMany(a => a.All).Select(a => a.Step).OfType<MacroStep>()).Where(s => s.Kind == StepKind.Sound && !string.IsNullOrWhiteSpace(s.Target));
    static string PathOf(string target) => Environment.ExpandEnvironmentVariables(target.Trim().Trim('"'));

    /// <summary>The files in the app's own folders that the settings use, as folder and name.</summary>
    static IEnumerable<(string Folder, string Name)> OwnFiles(Config c) =>
        c.Recordings.Select(f => (Recordings, f))
            .Concat(c.Profiles.SelectMany(p => p.WithOwn).SelectMany(p => p.DeckPages).SelectMany(p => p.Keys.Values).SelectMany(k => new[] { k.Image, k.OnImage }).OfType<string>().Select(i => (Images, i)))
            .Concat(c.Profiles.SelectMany(p => p.FloatingPads).SelectMany(p => p.Keys.Values).Where(k => k.Image != null).Select(k => (Images, k.Image!)))
            .Where(f => IsPlain(f.Item2)).Distinct();

    /// <summary>Only a plain file name, because a backup can come from anywhere and must not reach other folders.</summary>
    static bool IsPlain(string? name) => !string.IsNullOrWhiteSpace(name) && name is not ("." or "..") && name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|', '\0']) < 0;

    /// <summary>Takes a copy of the settings at once, and returns the work that writes them to a file. That can run on any thread.</summary>
    public static Action Prepare(string file, Config config, string home, Version version)
    {
        string settings = config.ToJson();
        return () => Write(file, settings, false, home, version);
    }

    /// <summary>The same for some macros, and for those that they run.</summary>
    public static Action Prepare(string file, Config config, IEnumerable<Macro> macros, string home, Version version)
    {
        var chosen = WithRun(config, macros);
        string settings = new Config { Macros = chosen, Folders = [.. config.Folders.Where(f => chosen.Any(m => m.Folder == f.Id))] }.ToJson();
        return () => Write(file, settings, true, home, version);
    }

    /// <summary>The macros, and after them those that they run.</summary>
    internal static List<Macro> WithRun(Config config, IEnumerable<Macro> macros)
    {
        var all = macros.ToList();
        for (int i = 0; i < all.Count; i++)
            foreach (var s in all[i].AllSteps)
                if (s.Kind.PlaysMacro() && config.FindMacro(s.MacroId) is { } other && !all.Contains(other)) all.Add(other);
        return all;
    }

    internal static void Write(string file, string settings, bool macrosOnly, string home, Version version, (string Kind, string Name)? device = null)
    {
        var config = Config.Parse(settings);
        // They could be opened only on this computer, and a backup can go anywhere.
        var hidden = config.Macros.SelectMany(m => m.AllSteps).Where(s => s.Secret != null).ToList();
        foreach (var s in hidden) s.Secret = null;
        if (hidden.Count > 0) settings = config.ToJson();
        var note = new BackupNote { Format = device == null ? Format : DeviceFormat, Version = version.ToString(), Made = DateTime.Now, MacrosOnly = macrosOnly, Device = device?.Kind, DeviceName = device?.Name };
        var files = new List<(string From, string Name)>();
        foreach (var (folder, name) in OwnFiles(config))
            if (Path.Combine(home, folder, name) is var from && File.Exists(from)) files.Add((from, $"{folder}/{name}"));
        foreach (string target in SoundSteps(config).Select(s => s.Target!).Distinct())
        {
            string from = PathOf(target);
            if (!File.Exists(from)) continue;
            string name = note.Sounds[target] = NameFor(from);
            if (files.All(f => f.Name != $"{MacroSounds}/{name}")) files.Add((from, $"{MacroSounds}/{name}"));
        }
        // An earlier backup of the same name stays whole if this one can't be finished.
        string temp = file + ".tmp";
        try
        {
            File.Delete(temp);
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                Put(zip, NoteName, JsonSerializer.Serialize(note, ConfigJson.Default.BackupNote));
                Put(zip, SettingsName, settings);
                foreach (var (from, name) in files) zip.CreateEntryFromFile(from, name);
            }
            File.Move(temp, file, true);
        }
        finally { File.Delete(temp); }
    }

    static void Put(ZipArchive zip, string name, string text)
    {
        using var w = new StreamWriter(zip.CreateEntry(name).Open());
        w.Write(text);
    }

    /// <summary>The file's own name, with a part that tells apart different sounds of the same name.</summary>
    static string NameFor(string file)
    {
        using var s = File.OpenRead(file);
        return $"{Path.GetFileNameWithoutExtension(file)}-{Convert.ToHexStringLower(SHA256.HashData(s))[..8]}{Path.GetExtension(file)}";
    }

    /// <summary>Reads what is in a backup and changes nothing.</summary>
    /// <exception cref="InvalidDataException">It is not a backup, is damaged, or is from a newer version.</exception>
    public static BackupContent Read(string file, Version version)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            var note = JsonSerializer.Deserialize(Text(zip, NoteName), ConfigJson.Default.BackupNote);
            if (note is not { Format: > 0 }) throw new InvalidDataException("This file is not a backup of DeviceMacro.");
            // An older version would leave out what it does not know.
            if (note.Format > DeviceFormat || Version.TryParse(note.Version, out var made) && made > version)
                throw new InvalidDataException($"It was made with version {note.Version} of DeviceMacro, which is newer than this one. Update DeviceMacro first.");
            note.Sounds ??= [];
            return new(file, note, Config.Parse(Text(zip, SettingsName)));
        }
        catch (JsonException e) { throw new InvalidDataException("The file is damaged.", e); }
    }

    static string Text(ZipArchive zip, string name)
    {
        using var r = new StreamReader((zip.GetEntry(name) ?? throw new InvalidDataException("This file is not a backup of DeviceMacro.")).Open());
        return r.ReadToEnd();
    }

    /// <summary>
    /// Puts the sounds and pictures of a backup in the app's folder, and leads "Play sound" steps to them when this computer
    /// does not have the file in its old place. Nothing is removed.
    /// </summary>
    public static void Unpack(BackupContent backup, string home)
    {
        // A folder for clips that is not on this computer, such as one of another user, would only make recording fail.
        if (backup.Config.ClipFolder is { } clips && !Directory.Exists(clips)) backup.Config.ClipFolder = null;
        if (backup.Config.ScreenRecording.Folder is { } videos && !Directory.Exists(videos)) backup.Config.ScreenRecording.Folder = null;
        if (backup.Config.ImageFolder is { } images && !Directory.Exists(images)) backup.Config.ImageFolder = null;
        if (backup.Config.ShotFolder is { } shots && !Directory.Exists(shots)) backup.Config.ShotFolder = null;
        if (backup.Config.AutoBackup.Folder is { } backups && !Directory.Exists(backups)) backup.Config.AutoBackup.Folder = null;
        using var zip = ZipFile.OpenRead(backup.File);
        foreach (var (folder, name) in OwnFiles(backup.Config)) Extract(zip, folder, name, home);
        foreach (var s in SoundSteps(backup.Config))
        {
            if (File.Exists(PathOf(s.Target!)) || !backup.Note.Sounds.TryGetValue(s.Target!, out var name) || !IsPlain(name)) continue;
            if (Extract(zip, MacroSounds, name, home) is { } here) s.Target = here;
        }
    }

    static string? Extract(ZipArchive zip, string folder, string name, string home)
    {
        if (zip.GetEntry($"{folder}/{name}") is not { } entry) return null;
        string to = Path.Combine(home, folder, name);
        // Names are given by content or by chance, so the same name is the same file. It may be playing right now.
        if (File.Exists(to) && new FileInfo(to).Length == entry.Length) return to;
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        entry.ExtractToFile(to, true);
        return to;
    }

    /// <summary>
    /// Adds the macros of a backup to the settings, and returns how many were new. Those that are there already stay as they are.
    /// </summary>
    /// <param name="isTaken">Whether a shortcut already does something here. A new macro then comes without it.</param>
    public static int AddMacros(Config config, Config from, Func<List<string>, bool>? isTaken = null, Dictionary<string, string>? renamed = null)
    {
        static string Content(Macro m)
        {
            var copy = m.Copy();
            (copy.Id, copy.Folder, copy.HotKey, copy.Events, copy.Starred, copy.Edited) = ("", null, null, null, null, null); // the shortcut may have been left out, and the events turned off
            return JsonSerializer.Serialize(copy, ConfigJson.Default.Macro);
        }
        var added = new List<Macro>();
        var ids = new Dictionary<string, string>();
        foreach (var old in from.Macros)
        {
            var m = old.Copy();
            if (config.FindMacro(m.Id) is { } same)
            {
                if (Content(same) == Content(m)) continue;
                ids[m.Id] = m.Id = Macro.NewId();
            }
            m.Name = config.FreeMacroName(m.Name);
            m.Folder = from.Folders.FirstOrDefault(f => f.Id == m.Folder) is { } folder ? config.SameFolder(folder) : Config.General;
            if (m.HotKey != null && isTaken?.Invoke(m.HotKey.Keys) == true) m.HotKey = null;
            // A macro from somebody else must not begin to start by itself.
            foreach (var e in m.Events ?? []) e.On = false;
            config.Macros.Add(m);
            added.Add(m);
        }
        foreach (var s in added.SelectMany(m => m.AllSteps))
            if (s.MacroId != null && ids.TryGetValue(s.MacroId, out var id)) s.MacroId = id;
        // Buttons that came with them must play the same ones.
        if (renamed != null) foreach (var (old, id) in ids) renamed[old] = id;
        return added.Count;
    }
}
