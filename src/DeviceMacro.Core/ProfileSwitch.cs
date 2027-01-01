using System.Text.Json.Serialization;

namespace DeviceMacro.Core;

/// <summary>The program whose window is in front.</summary>
public readonly record struct FrontProgram(string Program, string Title);

/// <summary>A program that brings its profile into use when its window comes to the front.</summary>
public sealed class ProgramRule
{
    /// <summary>With or without ".exe" or a folder in front.</summary>
    public string Program { get; set; } = "";
    /// <summary>Part of the window title. Empty is any window of the program.</summary>
    public string Title { get; set; } = "";
    /// <summary>What changes its profile: devices, "voice" and "sound" of <see cref="DeviceIds"/>. Null is everything.</summary>
    public List<string>? Parts { get; set; }

    public bool Covers(string part) => Parts == null || Parts.Contains(part);

    [JsonIgnore] public bool IsEmpty => NameOf(Program).Length == 0;

    public bool Matches(FrontProgram front) =>
        !IsEmpty && NameOf(front.Program).Equals(NameOf(Program), StringComparison.OrdinalIgnoreCase) && front.Title.Contains(Title.Trim(), StringComparison.OrdinalIgnoreCase);

    public bool SameAs(ProgramRule other) =>
        NameOf(Program).Equals(NameOf(other.Program), StringComparison.OrdinalIgnoreCase) && Title.Trim().Equals(other.Title.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Both are for the same windows and change some of the same things.</summary>
    public bool Clashes(ProgramRule other) => SameAs(other) && (Parts == null ? other.Parts is not { Count: 0 } : Parts.Any(other.Covers));

    /// <summary>The name of a program without its folder and ".exe".</summary>
    public static string NameOf(string program)
    {
        string name = program.Trim().Trim('"');
        name = name[(name.LastIndexOfAny(['\\', '/']) + 1)..];
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }
}

public sealed partial class Profile
{
    /// <summary>The programs that bring this profile into use.</summary>
    public List<ProgramRule> Programs { get; set; } = [];
    /// <summary>This profile is for every program that no profile has. One profile at most has this.</summary>
    public bool OtherPrograms { get; set; }

    void RepairPrograms()
    {
        Programs = Programs?.Where(r => r != null).ToList() ?? [];
        foreach (var r in Programs) (r.Program, r.Title) = (r.Program ?? "", r.Title ?? "");
        foreach (var r in Programs) r.Parts = r.Parts?.Where(p => p != null).Distinct().ToList();
        Programs.RemoveAll(r => r.IsEmpty);
    }
}

public sealed partial class Config
{
    /// <summary>Lets the programs in the profiles change the profile. Nothing changes until there is one.</summary>
    public bool SwitchProfiles { get; set; } = true;
    /// <summary>What the profile for all other programs changes. Null is everything.</summary>
    public List<string>? OtherProgramsParts { get; set; }
    /// <summary>The profiles of what has another one than <see cref="Active"/>: devices, SoundMacro and VoiceMacro, by <see cref="DeviceIds"/>.</summary>
    public Dictionary<string, int> ActiveIn { get; set; } = [];

    [JsonIgnore] public bool HasPrograms => Profiles.Any(p => p.Programs.Any(r => !r.IsEmpty));

    /// <summary>The profile that a device, "voice" or "sound" uses now.</summary>
    public Profile CurrentOf(string part) => Profiles[ActiveIn.GetValueOrDefault(part, Active)];

    /// <summary>The id that steps of macros know a profile by. It gets one now if it has none.</summary>
    public static string IdOf(Profile profile) => profile.Id ??= Macro.NewId();

    public Profile? FindProfile(string? id) => id == null ? null : Profiles.Find(p => p.Id == id);

    /// <summary>Gives everything the same profile. True when something changed.</summary>
    public bool Use(Profile profile) => Use(new ProfileChange(profile, new Dictionary<string, Profile>()));

    /// <summary>Changes the profile of one device, "voice" or "sound" only. True when something changed.</summary>
    public bool UseIn(string part, Profile profile) => Use(new ProfileChange(null, new Dictionary<string, Profile> { [part] = profile }));

    /// <summary>True when something changed.</summary>
    public bool Use(ProfileChange change)
    {
        var (active, own) = (Active, ActiveIn.ToDictionary());
        if (change.Everything is { } all)
        {
            Active = Profiles.IndexOf(all);
            ActiveIn.Clear();
        }
        foreach (var (part, profile) in change.Parts) ActiveIn[part] = Profiles.IndexOf(profile);
        RepairActive();
        return active != Active || own.Count != ActiveIn.Count || own.Any(o => ActiveIn.GetValueOrDefault(o.Key, -1) != o.Value);
    }

    /// <summary>What used the profile goes to the one that takes its place in the list. One profile always stays.</summary>
    public void Remove(Profile profile)
    {
        int gone = Profiles.IndexOf(profile);
        if (gone < 0 || Profiles.Count < 2) return;
        Profiles.RemoveAt(gone);
        int After(int i) => Math.Min(i > gone ? i - 1 : i, Profiles.Count - 1);
        foreach (string part in ActiveIn.Keys.ToList())
            if (ActiveIn[part] == gone) ActiveIn.Remove(part);
            else ActiveIn[part] = After(ActiveIn[part]);
        Active = After(Active);
        RepairActive();
    }

    void RepairActive()
    {
        ActiveIn ??= [];
        foreach (string part in ActiveIn.Where(a => a.Value == Active || a.Value < 0 || a.Value >= Profiles.Count).Select(a => a.Key).ToList()) ActiveIn.Remove(part);
    }
}

/// <summary>Lets macros look at the devices, and look at and change the profiles. Those of profiles fail when the profile has been deleted.</summary>
public interface IDeviceControl
{
    /// <param name="part">A device, "voice" or "sound" of <see cref="DeviceIds"/>, or null for everything.</param>
    /// <param name="profile">The <see cref="Profile.Id"/>.</param>
    Task<bool> IsActive(string? part, string? profile, CancellationToken stop);
    /// <summary>The profile is in use when the task ends.</summary>
    Task Change(string? part, string? profile, CancellationToken stop);
    Task<bool> IsConnected(string? device, CancellationToken stop);
    /// <summary>The charge of a device, or of all devices for null. Empty when it is not known.</summary>
    Task<IReadOnlyList<BatteryLevel>> Batteries(string? device, CancellationToken stop);
}

/// <summary>Which profiles come into use.</summary>
/// <param name="Everything">The one for all devices and parts, or null to leave those that are not in the list.</param>
public sealed record ProfileChange(Profile? Everything, IReadOnlyDictionary<string, Profile> Parts);

/// <summary>Decides when the program in front changes the profile. A profile chosen by hand stays until another program comes to the front.</summary>
public sealed class ProfileSwitch
{
    /// <summary>What was last acted on: the program with the rules for it. All programs without a rule count as one. Null acts at the next look.</summary>
    string? _last, _seen;

    /// <summary>Call after the programs of a profile change.</summary>
    public void StartOver() => (_last, _seen) = (null, null);

    /// <summary>
    /// The profiles to change to, or null to leave them. Call it a few times a second. Null for the program means that nothing is in front, or this app is.
    /// A program counts when it is seen twice in a row, so that windows that only flash by change nothing.
    /// </summary>
    public ProfileChange? Look(Config config, FrontProgram? front)
    {
        if (front is not { } f)
        {
            _seen = null;
            return null;
        }
        // The rule that asks for more of the title is the closer one, and comes first.
        var found = config.Profiles.SelectMany(p => p.Programs.Where(r => r.Matches(f)).Select(r => (Profile: p, Rule: r))).OrderByDescending(x => x.Rule.Title.Trim().Length).ToList();
        string now = found.Count == 0 ? "" : $"{ProgramRule.NameOf(f.Program).ToLowerInvariant()}|{string.Join('|', found.Select(x => x.Rule.Title.Trim()))}";
        bool steady = _seen == now;
        _seen = now;
        if (!steady || _last == now) return null;
        _last = now;
        if (found.Count == 0)
        {
            if (config.Profiles.Find(p => p.OtherPrograms) is not { } other) return null;
            return config.OtherProgramsParts is { } some ? new(null, some.Distinct().ToDictionary(x => x, _ => other)) : new(other, new Dictionary<string, Profile>());
        }
        var parts = found.SelectMany(x => x.Rule.Parts ?? []).Distinct().ToDictionary(part => part, part => found.First(x => x.Rule.Covers(part)).Profile);
        return new(found.Find(x => x.Rule.Parts == null).Profile, parts);
    }
}
