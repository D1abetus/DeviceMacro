namespace DeviceMacro.Core;

/// <summary>
/// The buttons and settings of one device, with the macros, sounds and pictures that they use, in one file that can be given to somebody else.
/// It is a backup file with a mark of its own.
/// </summary>
public static class DeviceFile
{
    static IEnumerable<MacroStep> StepsOf(ButtonAction a) => a.Step == null ? [] : a.Step.If is { } inner ? [a.Step, inner] : [a.Step];

    /// <summary>Takes a copy at once, and returns the work that writes it to a file.</summary>
    /// <param name="name">What the device is called.</param>
    public static Action Prepare(string file, Config config, Profile profile, string device, string name, string home, Version version)
    {
        string kind = DeviceIds.KindOf(device);
        var only = profile.Only(device);
        only.Name = profile.Name;
        var actions = only.Buttons.Values.SelectMany(b => b.Values).SelectMany(a => a.All).ToList();
        var played = actions.Select(a => a.MacroId).Concat(actions.SelectMany(StepsOf).Where(s => s.Kind.PlaysMacro()).Select(s => s.MacroId));
        var macros = Backup.WithRun(config, played.Distinct().Select(config.FindMacro).OfType<Macro>());
        var shows = actions.SelectMany(StepsOf).Concat(macros.SelectMany(m => m.AllSteps)).Where(s => s.Kind == StepKind.PadShow).Select(s => s.Page).ToHashSet();
        string settings = new Config
        {
            Profiles = [only], Macros = macros, Folders = [.. config.Folders.Where(f => macros.Any(m => m.Folder == f.Id))], PadShows = [.. config.PadShows.Where(s => shows.Contains(s.Id))]
        }.ToJson();
        return () => Backup.Write(file, settings, false, home, version, (kind, name));
    }

    /// <summary>
    /// Brings the buttons and settings to a device of the same kind in this profile, in the place of those there. Macros are added to the ones here.
    /// Call <see cref="Backup.Unpack"/> first.
    /// </summary>
    /// <returns>How many macros were new.</returns>
    public static int Into(Config config, Profile profile, string device, Config from, Func<List<string>, bool>? isTaken = null)
    {
        string kind = DeviceIds.KindOf(device);
        var renamed = new Dictionary<string, string>();
        int added = Backup.AddMacros(config, from, isTaken, renamed);
        // A show that is here already is the same one, or it has been changed since, and then both stay.
        foreach (var show in from.PadShows)
        {
            if (config.FindShow(show.Id) is { } same && Same(same, show)) continue;
            var copy = show.Copy();
            if (config.FindShow(show.Id) != null)
            {
                string id = Macro.NewId();
                foreach (var s in from.Profiles[0].Buttons.Values.SelectMany(b => b.Values).SelectMany(a => a.All).SelectMany(StepsOf).Concat(config.Macros.Where(m => from.Macros.Any(f => (renamed.GetValueOrDefault(f.Id) ?? f.Id) == m.Id)).SelectMany(m => m.AllSteps)))
                    if (s.Kind == StepKind.PadShow && s.Page == show.Id) s.Page = id;
                copy.Id = id;
            }
            config.PadShows.Add(copy);
        }
        foreach (var a in from.Profiles[0].Buttons.Values.SelectMany(b => b.Values).SelectMany(a => a.All))
        {
            if (a.MacroId != null && renamed.TryGetValue(a.MacroId, out var id)) a.MacroId = id;
            foreach (var s in StepsOf(a))
                if (s.MacroId != null && renamed.TryGetValue(s.MacroId, out var other)) s.MacroId = other;
        }
        profile.SettingsOf(device).Take(kind, from.Profiles[0]);
        return added;
    }

    static bool Same(PadShow a, PadShow b) => a.FrameMs == b.FrameMs && a.Over == b.Over && a.Frames.Count == b.Frames.Count
        && a.Frames.Zip(b.Frames).All(f => f.First.Count == f.Second.Count && f.First.All(p => f.Second.GetValueOrDefault(p.Key) == p.Value));
}
