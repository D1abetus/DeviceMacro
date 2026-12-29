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

    [JsonIgnore] public bool IsEmpty => NameOf(Program).Length == 0;

    public bool Matches(FrontProgram front) =>
        !IsEmpty && NameOf(front.Program).Equals(NameOf(Program), StringComparison.OrdinalIgnoreCase) && front.Title.Contains(Title.Trim(), StringComparison.OrdinalIgnoreCase);

    public bool SameAs(ProgramRule other) =>
        NameOf(Program).Equals(NameOf(other.Program), StringComparison.OrdinalIgnoreCase) && Title.Trim().Equals(other.Title.Trim(), StringComparison.OrdinalIgnoreCase);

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
        Programs.RemoveAll(r => r.IsEmpty);
    }
}

public sealed partial class Config
{
    /// <summary>Lets the programs in the profiles change the profile. Nothing changes until there is one.</summary>
    public bool SwitchProfiles { get; set; } = true;

    [JsonIgnore] public bool HasPrograms => Profiles.Any(p => p.Programs.Any(r => !r.IsEmpty));
}

/// <summary>Decides when the program in front changes the profile. A profile chosen by hand stays until another program comes to the front.</summary>
public sealed class ProfileSwitch
{
    /// <summary>What was last acted on. All programs without a profile count as one. Null acts at the next look.</summary>
    (Profile? Profile, string Program)? _last;
    (Profile? Profile, string Program)? _seen;

    /// <summary>Call after the programs of a profile change.</summary>
    public void StartOver() => (_last, _seen) = (null, null);

    /// <summary>
    /// The profile to change to, or null to leave it. Call it a few times a second. Null for the program means that nothing is in front, or this app is.
    /// A program counts when it is seen twice in a row, so that windows that only flash by change nothing.
    /// </summary>
    public Profile? Look(Config config, FrontProgram? front)
    {
        if (front is not { } f)
        {
            _seen = null;
            return null;
        }
        // The rule that asks for more of the title is the closer one.
        var found = config.Profiles.SelectMany(p => p.Programs.Where(r => r.Matches(f)).Select(r => (Profile: p, Rule: r))).OrderByDescending(x => x.Rule.Title.Trim().Length).FirstOrDefault();
        (Profile?, string) now = found.Rule == null ? (null, "") : (found.Profile, ProgramRule.NameOf(f.Program).ToLowerInvariant());
        bool steady = _seen == now;
        _seen = now;
        if (!steady || _last == now) return null;
        _last = now;
        var wanted = found.Profile ?? config.Profiles.FirstOrDefault(p => p.OtherPrograms);
        return wanted == config.Current ? null : wanted;
    }
}
