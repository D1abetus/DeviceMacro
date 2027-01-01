using System.Text.Json.Serialization;

namespace DeviceMacro.Core;

/// <summary>What can start a macro by itself.</summary>
public enum MacroEventKind { ProgramOpens, ProgramCloses, DeviceConnects, DeviceLeaves, FileChanges, FileAppears, FileGone, Unlock, Lock }

/// <summary>Something on the computer that starts a macro.</summary>
public sealed class MacroEvent
{
    /// <summary>What a <see cref="Target"/> begins with: a device of this app by its id, or the model of any device in a USB port.</summary>
    public const string OwnDevice = "app:", UsbDevice = "usb:";

    public MacroEventKind Kind { get; set; }
    /// <summary>The name of the program, the device, or the path of the file or folder.</summary>
    public string Target { get; set; } = "";
    /// <summary>What a device is called, to tell it also while it is away.</summary>
    public string? Name { get; set; }
    /// <summary>An event that is turned off stays in the list and starts nothing.</summary>
    public bool On { get; set; } = true;

    [JsonIgnore] public bool IsProgram => Kind is MacroEventKind.ProgramOpens or MacroEventKind.ProgramCloses;
    [JsonIgnore] public bool IsDevice => Kind is MacroEventKind.DeviceConnects or MacroEventKind.DeviceLeaves;
    [JsonIgnore] public bool IsFile => Kind is MacroEventKind.FileChanges or MacroEventKind.FileAppears or MacroEventKind.FileGone;
    /// <summary>It is not yet told which program, device or file.</summary>
    [JsonIgnore] public bool IsEmpty => IsProgram ? ProgramRule.NameOf(Target).Length == 0 : IsFile ? MacroRunner.FilePath(Target).Length == 0 : IsDevice && Target.Length == 0;

    /// <summary>The name of the file or folder without its path.</summary>
    [JsonIgnore] public string FileName => Path.GetFileName(MacroRunner.FilePath(Target).TrimEnd('\\', '/')) is { Length: > 0 } name ? name : Target;

    public MacroEvent Copy() => (MacroEvent)MemberwiseClone();
}

/// <summary>What is going on in Windows. Used from a thread of its own.</summary>
public interface IEventSource
{
    /// <summary>The names of the programs that run, without ".exe".</summary>
    IReadOnlySet<string> Programs();
    /// <summary>The models of the devices in USB ports, or null when they can't be read.</summary>
    IReadOnlySet<string>? Plugged();
    /// <summary>The same with names, for choosing one.</summary>
    IReadOnlyList<(string Model, string Name)> PluggedNames();
    /// <summary>Null when it is not known.</summary>
    bool? Locked();
}

/// <summary>
/// Tells which macros an event starts. It looks at how things are, and something happens when they are no longer as at the last look,
/// so nothing starts for what was so already when the app or the event came.
/// </summary>
public sealed class EventWatch(IEventSource source)
{
    /// <summary>In milliseconds: how long devices may take to connect after the start and after sleep, and how long what a macro did may still come after its end.</summary>
    internal const int DevicesSettle = 15_000, MacroSettles = 2_000, Asleep = 10_000;

    sealed class Memory
    {
        /// <summary>How it was when it was last acted on, and at the last look. Null is not known yet.</summary>
        public string? Acted, Seen;
        public long QuietUntil;
    }

    readonly Dictionary<(string Macro, MacroEventKind Kind, string Target), Memory> _memory = [];
    readonly long _start = Environment.TickCount64;
    long _last = long.MinValue, _quietOwn = long.MinValue, _quietAll = long.MinValue;

    /// <summary>Call it about once a second, and not before the last call has ended.</summary>
    /// <param name="events">Those that are turned on, with the ids of their macros.</param>
    /// <param name="connected">How the devices of this app are, by id. Null is disabled. One that is missing is not connected.</param>
    /// <param name="busy">The macros that run. What happens meanwhile does not start them again, because they may have done it themselves.</param>
    /// <param name="aside">Nothing starts now.</param>
    /// <param name="now">As <see cref="Environment.TickCount64"/>.</param>
    public List<(string Macro, MacroEvent Event)> Look(IEnumerable<(string Macro, MacroEvent Event)> events, IReadOnlyDictionary<string, bool?> connected, IReadOnlySet<string> busy, bool aside, long now)
    {
        if (_last == long.MinValue) _quietOwn = _start + DevicesSettle;
        // The computer has slept, and its devices come back one by one.
        else if (now - _last > Asleep) _quietAll = now + DevicesSettle;
        _last = now;
        var programs = new Lazy<IReadOnlySet<string>>(source.Programs);
        var plugged = new Lazy<IReadOnlySet<string>?>(source.Plugged);
        var locked = new Lazy<bool?>(source.Locked);
        var found = new List<(string, MacroEvent)>();
        var here = new HashSet<(string, MacroEventKind, string)>();
        foreach (var (macro, e) in events)
        {
            if (e.IsEmpty || !here.Add((macro, e.Kind, e.Target))) continue;
            if (!_memory.TryGetValue((macro, e.Kind, e.Target), out var m)) _memory[(macro, e.Kind, e.Target)] = m = new();
            bool own = e.IsDevice && e.Target.StartsWith(MacroEvent.OwnDevice);
            string? value = Value(e);
            if (value == null)
            {
                // A device that was disabled takes its time to connect again. A file may only be away for a moment, while a program saves it.
                if (own) (m.Acted, m.QuietUntil) = (null, now + DevicesSettle);
                continue;
            }
            if (busy.Contains(macro)) m.QuietUntil = Math.Max(m.QuietUntil, now + MacroSettles);
            if (m.Acted == null || aside || now < m.QuietUntil || e.IsDevice && now < _quietAll || own && now < _quietOwn)
            {
                m.Acted = m.Seen = value;
                continue;
            }
            // Devices flicker and files are written in pieces, so these must stay the same for two looks.
            bool steady = !(e.IsDevice || e.IsFile) || m.Seen == value;
            m.Seen = value;
            if (!steady || m.Acted == value || e.Kind == MacroEventKind.FileAppears && value == Yes && ChangeWatch.IsWritten(MacroRunner.FilePath(e.Target))) continue;
            m.Acted = value;
            if (e.Kind == MacroEventKind.FileChanges || value == (e.Kind is MacroEventKind.ProgramCloses or MacroEventKind.DeviceLeaves or MacroEventKind.FileGone or MacroEventKind.Unlock ? No : Yes)) found.Add((macro, e));
        }
        foreach (var gone in _memory.Keys.Where(k => !here.Contains(k)).ToList()) _memory.Remove(gone);
        return found;

        string? Value(MacroEvent e) => e.Kind switch
        {
            MacroEventKind.ProgramOpens or MacroEventKind.ProgramCloses => Is(programs.Value.Contains(ProgramRule.NameOf(e.Target))),
            MacroEventKind.DeviceConnects or MacroEventKind.DeviceLeaves => e.Target.StartsWith(MacroEvent.OwnDevice)
                ? Is(connected.TryGetValue(e.Target[MacroEvent.OwnDevice.Length..], out bool? on) ? on : false)
                : Is(plugged.Value?.Contains(e.Target[MacroEvent.UsbDevice.Length..])),
            MacroEventKind.FileChanges => State(e.Target),
            MacroEventKind.FileAppears or MacroEventKind.FileGone => Is(MacroRunner.FileExists(e.Target)),
            _ => Is(locked.Value)
        };
    }

    const string Yes = "yes", No = "no";
    static string? Is(bool? so) => so switch { true => Yes, false => No, _ => null };

    static string? State(string target)
    {
        try { return ChangeWatch.StateOf(MacroRunner.FilePath(target)); }
        // Not allowed, or the drive is away.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }
}
