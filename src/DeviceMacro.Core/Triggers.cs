namespace DeviceMacro.Core;

/// <summary>Something heard that can run a macro. What it does is a button of the "voice" or "sound" device in the profile.</summary>
public abstract class Trigger
{
    public string Id { get; set; } = "";
    public bool Active { get; set; } = true;
    /// <summary>How well it must match, from 0 to 1.</summary>
    public double Threshold { get; set; }
    /// <summary>Seconds before it can run its macro again.</summary>
    public double Cooldown { get; set; } = 1;
    public abstract string GetLabel();
}

public sealed class VoiceWord : Trigger
{
    /// <summary>A word or short phrase. Commas separate other accepted forms.</summary>
    public string Text { get; set; } = "";
    public VoiceWord() => Threshold = 0.6;
    public override string GetLabel() => Text;
}

public sealed class SoundClip : Trigger
{
    public string Name { get; set; } = "";
    /// <summary>File name in the folder of recordings. Copied profiles share the file.</summary>
    public string File { get; set; } = "";
    /// <summary>Seconds from the start of the recording that are compared.</summary>
    public double MatchSeconds { get; set; } = 0.5;
    /// <summary>Other recordings of the same sound, like <see cref="File"/>. The one that matches best counts.</summary>
    public List<string>? More { get; set; }
    /// <summary>How many recordings one sound can have.</summary>
    public const int MostFiles = 5;
    [System.Text.Json.Serialization.JsonIgnore] public IReadOnlyList<string> Files => [File, .. More ?? []];
    public SoundClip() => Threshold = 0.75;
    public override string GetLabel() => Name;
    public SoundClip Copy()
    {
        var c = (SoundClip)MemberwiseClone();
        c.More = More?.ToList();
        return c;
    }

    public void AddFile(string file) => (More ??= []).Add(file);

    /// <summary>Takes one recording away, but never the last one.</summary>
    public bool RemoveFile(string file)
    {
        if (More is not { Count: > 0 }) return false;
        var left = Files.ToList();
        if (!left.Remove(file)) return false;
        (File, More) = (left[0], left.Count > 1 ? left[1..] : null);
        return true;
    }
}

public sealed class VoiceSettings
{
    public VoiceLanguage Language { get; set; }
    /// <summary>Also react when a word is part of a longer sentence.</summary>
    public bool Sentences { get; set; } = true;
    public List<VoiceWord> Words { get; set; } = [];
}

public sealed class SoundSettings
{
    /// <summary>Listen to one program instead of a device.</summary>
    public bool OneWindow { get; set; }
    /// <summary>Empty is the output that Windows uses.</summary>
    public string Device { get; set; } = "";
    /// <summary>The device is a microphone, not an output.</summary>
    public bool Microphone { get; set; }
    public string? Program { get; set; }
    public string? Title { get; set; }
    public List<SoundClip> Clips { get; set; } = [];

    public AudioSource ToSource() => OneWindow ? new("", true, Program ?? "", Title) : new(Device, !Microphone);

    /// <summary>For trying the sounds of a step: what is heard is only shown.</summary>
    public SoundSetup ToTest() => new(ToSource(), true, [.. Clips.Select(c => new ClipSetup(new(c.Id, c.Name, true, c.Threshold, c.Cooldown, null), c.File, c.MatchSeconds, c.More?.ToList()))]);

    /// <summary>The copy shares the recordings.</summary>
    public SoundSettings Copy()
    {
        var s = (SoundSettings)MemberwiseClone();
        s.Clips = [.. Clips.Select(c => c.Copy())];
        return s;
    }

    internal void Repair()
    {
        Clips = Profile.Repair(Clips);
        Device ??= "";
        foreach (var c in Clips)
        {
            c.Name ??= "";
            // Only ever a name in the folder of recordings, also in a file edited by hand.
            c.File = Path.GetFileName(c.File ?? "");
            c.More = c.More?.Select(f => Path.GetFileName(f ?? "")).Where(f => f.Length > 0 && f != c.File).Distinct().Take(SoundClip.MostFiles - 1).ToList() is { Count: > 0 } more ? more : null;
            c.MatchSeconds = Math.Clamp(c.MatchSeconds, 0.1, 3);
        }
    }
}

public sealed partial class Profile
{
    public VoiceSettings Voice { get; set; } = new();
    public SoundSettings Sound { get; set; } = new();

    internal static List<T> Repair<T>(List<T>? all) where T : Trigger
    {
        var good = all?.Where(t => t != null).ToList() ?? [];
        foreach (var t in good)
        {
            if (string.IsNullOrEmpty(t.Id)) t.Id = Macro.NewId();
            t.Threshold = Math.Clamp(t.Threshold, 0.05, 1);
            t.Cooldown = Math.Clamp(t.Cooldown, 0, 3600);
        }
        return [.. good.DistinctBy(t => t.Id)];
    }

    void RepairTriggers()
    {
        Voice ??= new();
        Sound ??= new();
        Voice.Words = Repair(Voice.Words);
        Sound.Repair();
        foreach (var w in Voice.Words) w.Text ??= "";
    }
}

public sealed partial class Config
{
    /// <summary>The files of the sounds that SoundMacro and the steps of macros listen for.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public IEnumerable<string> Recordings => Profiles.SelectMany(p => p.Sound.Clips).SelectMany(c => c.Files).Concat(StepRecordings);
    [System.Text.Json.Serialization.JsonIgnore] public IEnumerable<string> StepRecordings => Macros.SelectMany(m => m.AllSteps).SelectMany(s => s.Hear?.Clips ?? []).SelectMany(c => c.Files);

    /// <summary>The microphone for words. Empty is the one Windows uses.</summary>
    public string VoiceInput { get; set; } = "";
    /// <summary>In test mode what is heard is only shown.</summary>
    public bool VoiceTest { get; set; }
    public bool SoundTest { get; set; }
    /// <summary>Shortcuts start and stop listening, also when another program is in front.</summary>
    public bool VoiceKey { get; set; } = true;
    public bool SoundKey { get; set; } = true;
    /// <summary>The shortcut of VoiceMacro listens only while it is held down. Otherwise one press starts and the next one stops.</summary>
    public bool VoiceHold { get; set; }
    public List<string> VoiceKeys { get; set; } = ["F7"];
    public List<string> SoundKeys { get; set; } = ["F8"];
    /// <summary>VoiceMacro and SoundMacro show their words and sounds as rows instead of cards.</summary>
    public bool ListenRows { get; set; }
    /// <summary>What the second, third and later window of SoundMacro listen to, while they are open. The first one has it in the profile.</summary>
    readonly Dictionary<int, SoundSettings> _soundSources = [];
    /// <summary>The microphones of the second, third and later window of VoiceMacro.</summary>
    readonly Dictionary<int, string> _voiceInputs = [];

    /// <summary>What a window of SoundMacro listens to. Its sounds are always those of the profile.</summary>
    /// <param name="window">Counted from 1. The settings on the home page are those of the first one.</param>
    public SoundSettings SoundSourceOf(int window)
    {
        var home = CurrentOf(DeviceIds.Sound).Sound;
        if (window <= 1) return home;
        if (!_soundSources.TryGetValue(window, out var own))
            _soundSources[window] = own = new() { OneWindow = home.OneWindow, Device = home.Device, Microphone = home.Microphone, Program = home.Program, Title = home.Title };
        return own;
    }

    public string VoiceInputOf(int window)
    {
        if (window <= 1) return VoiceInput;
        if (!_voiceInputs.TryGetValue(window, out var own)) _voiceInputs[window] = own = VoiceInput;
        return own;
    }

    public void SetVoiceInput(int window, string input)
    {
        if (window <= 1) VoiceInput = input;
        else _voiceInputs[window] = input;
    }

    /// <summary>A window that opens starts from the settings on the home page.</summary>
    /// <param name="part">SoundMacro or VoiceMacro, one of <see cref="DeviceIds"/>.</param>
    public void StartFromHome(string part, int window)
    {
        if (part == DeviceIds.Sound) _soundSources.Remove(window);
        else _voiceInputs.Remove(window);
    }

    public VoiceSetup VoiceSetup(int window = 1)
    {
        var v = CurrentOf(DeviceIds.Voice).Voice;
        return new(VoiceInputOf(window), v.Language, v.Sentences, VoiceTest, ToTriggers(DeviceIds.Voice, v.Words, w => w.Text));
    }

    public SoundSetup SoundSetup(int window = 1)
    {
        var s = CurrentOf(DeviceIds.Sound).Sound;
        var clips = ToTriggers(DeviceIds.Sound, s.Clips, c => c.Name);
        return new(SoundSourceOf(window).ToSource(), SoundTest, [.. s.Clips.Zip(clips, (c, t) => new ClipSetup(t, c.File, c.MatchSeconds, c.More?.ToList()))]);
    }

    List<TriggerSetup> ToTriggers<T>(string device, List<T> from, Func<T, string> name) where T : Trigger
    {
        var macros = SetupFor(device).Buttons;
        return [.. from.Select(t => new TriggerSetup(t.Id, name(t), t.Active, t.Threshold, t.Cooldown, macros.GetValueOrDefault(t.Id)))];
    }
}

// Private copies for the listening threads. Nobody changes them afterwards.
public sealed record TriggerSetup(string Id, string Name, bool Active, double Threshold, double Cooldown, Macro? Macro);
public sealed record VoiceSetup(string Input, VoiceLanguage Language, bool Sentences, bool Test, IReadOnlyList<TriggerSetup> Words);
/// <param name="More">Other recordings of the same sound.</param>
public sealed record ClipSetup(TriggerSetup Trigger, string File, double MatchSeconds, IReadOnlyList<string>? More = null)
{
    public IEnumerable<string> Files => [File, .. More ?? []];
}
public sealed record SoundSetup(AudioSource Source, bool Test, IReadOnlyList<ClipSetup> Clips);

public enum ListenState { Off, Starting, On, Stopping }
public enum NoteKind { Plain, Quiet, Good, Warning }

/// <summary>What the windows of VoiceMacro, or those of SoundMacro, have run. They have the same words or sounds, so two of them can hear the same one at the same time.</summary>
public sealed class HeardLately
{
    internal readonly Lock Lock = new();
    /// <summary>What is heard is only shown, such as while the level of a sound is being looked for.</summary>
    internal volatile bool OnlyShow;
    /// <summary>Which listener ran the macro of each word or sound last, and when.</summary>
    internal readonly Dictionary<string, (Listener By, long At)> Runs = [];
}

/// <summary>Listens on a thread of its own and runs the macros of what it hears, one at a time.</summary>
/// <param name="heard">Shared by the listeners that have the same words or sounds.</param>
public abstract class Listener(MacroPlayer player, string device, HeardLately? heard = null) : IDisposable
{
    readonly HeardLately _heard = heard ?? new();
    readonly Lock _lock = new();
    CancellationTokenSource? _stop;
    Thread? _thread;
    bool _disposed;

    public ListenState State { get; private set; }
    /// <summary>What is going on while it starts.</summary>
    public string Detail { get; private set; } = "";
    /// <summary>The state or its detail changed. Comes from any thread, like the others.</summary>
    public event Action? StateChanged;
    /// <summary>A line for the monitor.</summary>
    public event Action<NoteKind, string>? Noted;
    /// <summary>Something in the list was heard.</summary>
    public event Action<string>? Hit;

    /// <summary>The sound that is listened to, for showing it.</summary>
    public SoundTrail Trail { get; } = new();
    /// <summary>True runs no macros for a while, in any window of the same part.</summary>
    public bool OnlyShow { get => _heard.OnlyShow; set => _heard.OnlyShow = value; }

    protected abstract void Listen(CancellationToken stop);

    /// <summary>It listens because a key is held down, and ends by itself when the key comes up.</summary>
    public virtual bool ByKey => false;
    /// <summary>The macros go on when listening ends. The same word or sound can still stop them, with the key down again.</summary>
    protected virtual bool LeavesMacros => false;
    /// <summary>The thread has ended, and listening can start again.</summary>
    protected virtual void Ended() { }

    protected void Note(NoteKind kind, string text) => Noted?.Invoke(kind, text);

    protected void Show(ListenState state, string detail = "")
    {
        lock (_lock)
        {
            // Stop was pressed while it was starting.
            if (State == ListenState.Stopping && state is ListenState.Starting or ListenState.On && _stop is { IsCancellationRequested: true }) return;
            (State, Detail) = (state, detail);
        }
        StateChanged?.Invoke();
    }

    public void Toggle()
    {
        if (State == ListenState.Off) Start();
        else Stop();
    }

    public void Start()
    {
        lock (_lock)
        {
            if (_disposed || State != ListenState.Off) return;
            var stop = _stop = new();
            State = ListenState.Starting;
            Detail = "";
            _thread = new Thread(() => Run(stop)) { IsBackground = true, Name = $"Listening for {device}" };
            _thread.Start();
        }
        StateChanged?.Invoke();
    }

    /// <summary>Also stops the macro that is running and lets go of its keys.</summary>
    public void Stop()
    {
        lock (_lock)
        {
            if (State == ListenState.Stopping || State == ListenState.Off && !LeavesMacros) return;
            if (State != ListenState.Off)
            {
                State = ListenState.Stopping;
                _stop!.Cancel();
            }
        }
        StateChanged?.Invoke();
        Task.Run(StopMine);
    }

    /// <summary>What another window started goes on.</summary>
    void StopMine()
    {
        HashSet<string> mine;
        lock (_heard.Lock) mine = [.. _heard.Runs.Where(r => r.Value.By == this).Select(r => MacroPlayer.Slot(device, r.Key))];
        player.StopAll(mine.Contains);
    }

    void Run(CancellationTokenSource stop)
    {
        Trail.Clear();
        try { Listen(stop.Token); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception e) { Note(NoteKind.Warning, e.Message); }
        // Without listening nothing could stop a repeating macro by voice or sound.
        bool leaves = LeavesMacros;
        if (!leaves) StopMine();
        Show(ListenState.Off);
        if (!leaves) Note(NoteKind.Quiet, "Listening stopped");
        Ended();
    }

    /// <summary>Runs the macro, unless something speaks against it, and says what happened.</summary>
    protected (NoteKind Kind, string Text) React(TriggerSetup t, bool test)
    {
        Trail.Mark(t.Name);
        Hit?.Invoke(t.Id);
        if (_heard.OnlyShow) return (NoteKind.Good, "macro not run while the level is being set");
        if (test) return (NoteKind.Good, "test mode, macro not run");
        if (t.Macro is not { } m || !m.AllSteps.Any() && !m.HoldsUntilRelease) return (NoteKind.Warning, "no macro is set");
        lock (_heard.Lock)
        {
            if (_heard.Runs.TryGetValue(t.Id, out var last) && last.By != this && System.Diagnostics.Stopwatch.GetElapsedTime(last.At).TotalSeconds < t.Cooldown)
                return (NoteKind.Warning, "skipped, another window just heard it");
            var result = Run(t, m);
            if (result.Kind == NoteKind.Good) _heard.Runs[t.Id] = (this, System.Diagnostics.Stopwatch.GetTimestamp());
            return result;
        }
    }

    (NoteKind Kind, string Text) Run(TriggerSetup t, Macro m)
    {
        string slot = MacroPlayer.Slot(device, t.Id);
        if (player.IsRunning(slot) && m.Repeat == RepeatMode.Toggle)
        {
            player.Press(slot, m);
            return (NoteKind.Good, "macro stopped");
        }
        if (player.AnyRunning(device)) return (NoteKind.Warning, "skipped, another macro is still running");
        // Nothing is held here, so a macro for holding plays once.
        if (!m.HoldsUntilRelease && m.Repeat is RepeatMode.Hold or RepeatMode.WhileHeld)
        {
            m = m.Copy();
            m.Repeat = RepeatMode.Once;
        }
        player.Press(slot, m);
        if (m.HoldsUntilRelease) player.Release(slot);
        return (NoteKind.Good, "macro run");
    }

    public virtual void Dispose()
    {
        lock (_lock) _disposed = true;
        Stop();
        _thread?.Join(3000);
        GC.SuppressFinalize(this);
    }
}
