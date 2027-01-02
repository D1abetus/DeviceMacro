using System.Collections.Concurrent;

namespace DeviceMacro.Core;

public interface IInputSender
{
    void Key(InputKey key, bool down);
    void Text(string text);
    void Mouse(MouseButton button, bool down);
    void MoveMouse(int x, int y);
    /// <summary>Turns the wheel. One notch is 120; up and right are positive.</summary>
    void Scroll(int vertical, int horizontal);
    void Media(MediaAction action);
    /// <summary>Opens a program, file or web address. The answer says whether its window has come up.</summary>
    Func<bool> Launch(string target, string arguments, bool admin = false);
    /// <summary>Brings a window of the program to the front, or throws if there is none.</summary>
    void Focus(string program, string title);
}

/// <summary>How a sound is played, besides its volume.</summary>
/// <param name="Loop">It starts again without a pause until it is stopped.</param>
/// <param name="FadeIn">Milliseconds to come to its volume.</param>
/// <param name="FadeOut">Milliseconds to go quiet when it is stopped.</param>
public sealed record SoundShape(bool Loop, int FadeIn = 0, int FadeOut = 0)
{
    public const int MostFade = 30_000;
    public static SoundShape? Of(MacroStep s) => s.Loops == true || s.FadeInMs > 0 || s.FadeOutMs > 0
        ? new(s.Loops == true, Math.Clamp(s.FadeInMs ?? 0, 0, MostFade), Math.Clamp(s.FadeOutMs ?? 0, 0, MostFade)) : null;
}

/// <summary>Plays sound files. Each sound plays on while the macro goes to its next step.</summary>
public interface ISoundPlayer
{
    /// <summary>The task is ready when the sound has ended or was stopped.</summary>
    /// <param name="pause">While it is on, the sound stands still.</param>
    /// <param name="only">The name of the one output where it is heard, or empty for the one Windows uses. Null is the outputs of the settings.</param>
    Task Play(string file, int volume, CancellationToken stop = default, PauseGate? pause = null, string? only = null, SoundShape? shape = null);
    /// <summary>Lets the person at this computer hear a file. Others in a call don't, because the second output stays out of it.</summary>
    Task Preview(string file, string? output = null, CancellationToken stop = default) => Play(file, 100, stop);
    void Stop();
}

/// <summary>A macro that runs, or whose sound still plays.</summary>
/// <param name="Round">Which round is going on, or 0 when it has none: it only holds keys down, or only its sound is left.</param>
/// <param name="Rounds">How many rounds there will be, or 0 when it goes on until stopped.</param>
/// <param name="Since">When it started, as <see cref="Environment.TickCount64"/>.</param>
/// <param name="Spots">The places on the screen that its steps use.</param>
/// <param name="Slot">What started it, see <see cref="MacroPlayer.Slot"/>.</param>
/// <param name="Steps">What it does. A button that does one thing without a macro has no name to show.</param>
/// <param name="Paused">It stands still and can go on from there.</param>
/// <param name="Doing">See <see cref="PauseGate.Doing"/>.</param>
public sealed record RunningMacro(string Id, string Name, int Round, int Rounds, bool OnlySound, long Since, IReadOnlyList<(int X, int Y)> Spots, string Slot, IReadOnlyList<MacroStep> Steps, bool Paused = false, string? Doing = null);

/// <summary>Plays macros, one at a time per button, and always releases any key or button it pressed.</summary>
public sealed class MacroPlayer(IInputSender sender) : IDisposable
{
    sealed class Run
    {
        public readonly CancellationTokenSource Stop = new();
        /// <summary>The pad was let go, so a repeating macro ends after this round.</summary>
        public readonly CancellationTokenSource LetGo = new();
        /// <summary>For the steps, and for the sounds that go on after them.</summary>
        public readonly PauseGate Gate = new();
        /// <summary>For the sounds. While a macro is debugged they play on when it waits for the next step, and only a real pause makes them quiet.</summary>
        public readonly PauseGate SoundGate = new();
        public bool Pad, HoldsKeys;
        /// <summary>It was stopped because the computer was locked. Windows takes no input then, and that is not worth telling.</summary>
        public volatile bool LockedOut;
        /// <summary>How many times a lock has paused or stopped it.</summary>
        public volatile int Locks;
        public required RepeatMode Mode;
        public required string Slot, Macro, Name;
        public required IReadOnlyList<MacroStep> Steps;
        public required IReadOnlyList<(int X, int Y)> Spots;
        public PlayOptions? Options;
        public readonly long Since = Environment.TickCount64;
        public volatile int Round;
        public int Rounds => Options?.Repeat ?? (Mode == RepeatMode.Once ? 1 : 0);
        /// <summary>The sound recordings that its steps have started.</summary>
        public readonly ConcurrentQueue<ClipTake> Takes = new();
        public Task Task = Task.CompletedTask;
    }

    /// <summary>A sound that a macro started. It plays on after the macro has done its last step.</summary>
    sealed class Sounding(Run run, string file, MacroStep? step)
    {
        public string File => file;
        public bool Loops => step?.Loops == true;
        public string? Group => step?.Group is { Length: > 0 } g ? g : null;
        public Run From => run;
        public string Macro => run.Macro;
        public string Name => run.Name;
        public readonly long Since = Environment.TickCount64;
        public readonly CancellationTokenSource Stop = new();
    }

    readonly Dictionary<string, Run> _runs = [];
    readonly List<Sounding> _sounding = [];
    readonly Lock _lock = new();
    readonly StuckInput _stuck = new();
    bool _disposed;

    public ISoundPlayer? Sounds { get; set; }
    public IReadOnlyList<IPadControl> Pads { get; set; } = [];
    public IReadOnlyList<IDeckControl> Decks { get; set; } = [];
    public IDesktop? Desktop { get; set; }
    public IInputWatcher? Watcher { get; set; }
    /// <summary>Whether the computer is locked, or null when it is not known.</summary>
    public Func<bool?>? Locked { get; set; }
    /// <summary>Changes the speed. The id tells which device started the macro.</summary>
    public Action<string, int>? ChangeDpi { get; set; }
    /// <summary>Turns the mouse and keyboard of the connected Steam Controller on or off.</summary>
    public Action<Turn>? SteamMouse { get; set; }
    /// <summary>Turns on or off that the sticks of the connected game controller move the mouse.</summary>
    public Action<Turn>? StickMouse { get; set; }
    /// <summary>Changes the lights of the keyboards that are connected.</summary>
    public Action<MacroStep>? KeyLights { get; set; }
    /// <summary>The light shows of the Launchpad by their ids.</summary>
    public Func<string, PadShow?>? FindShow { get; set; }
    internal IInputSender Sender => sender;
    public IHeadsetControl? Headset { get; set; }
    public IDeviceControl? Devices { get; set; }
    /// <summary>Opens the circle of macros at the mouse.</summary>
    public Action? OpenWheel { get; set; }
    /// <summary>Opens a <see cref="MacroStep.Secret"/>. Null where nobody can.</summary>
    public Func<string, string>? Reveal { get; set; }
    /// <summary>Sends messages to Discord and by e-mail.</summary>
    public Messages? Messages { get; set; }
    public IObsControl? Obs { get; set; }
    public IDiscordControl? Discord { get; set; }
    public ClipRecorder? Clips { get; set; }
    public Screenshots? Screenshots { get; set; }
    public IScreenRecorder? ScreenRecorder { get; set; }
    /// <summary>Hears the answers of the person.</summary>
    public VoiceCommands? Voice { get; set; }
    /// <summary>Hears the sounds that macros wait for.</summary>
    public SoundWaiter? Hearing { get; set; }
    public ISpeaker? Speaker { get; set; }
    public MacroVariables Variables { get; } = new();
    /// <summary>The game controller that macros press.</summary>
    public Gamepad? Gamepad { get; set; }
    /// <summary>The macros that "Run macro" steps can start. Replaced as a whole, never changed.</summary>
    public IReadOnlyDictionary<string, Macro> Library
    {
        get;
        set
        {
            field = value;
            Variables.MacroNamed = name => value.ContainsKey(name) ? name : value.Values.FirstOrDefault(m => string.Equals(m.Name.Trim(), name, StringComparison.OrdinalIgnoreCase))?.Id;
        }
    } = new Dictionary<string, Macro>();

    /// <summary>Writes a line that a macro asks for in the log.</summary>
    public Action<string>? Log { get; set; }

    /// <summary>The name that macros started by a step of another macro run under.</summary>
    public const string BesideSlot = "beside";

    /// <summary>Starts a macro that goes on by itself. One that was started like this and still goes on is left alone.</summary>
    internal void StartBeside(Macro macro)
    {
        string slot = Slot(BesideSlot, macro.Id);
        if (IsRunning(slot)) return;
        var once = macro.Copy();
        once.Repeat = RepeatMode.Once;
        Press(slot, once);
    }

    /// <summary>Raised when a macro fails, for example because a program was not found.</summary>
    public event Action<string, string>? Failed;
    /// <summary>For a button that does its work without a macro.</summary>
    internal void Fail(string slot, string why) => Failed?.Invoke(slot, why);
    /// <summary>A macro has started, under this name.</summary>
    public event Action<string>? Started;
    /// <summary>A macro has ended, for whatever reason.</summary>
    public event Action<string>? Ended;
    /// <summary>A sound of a macro has ended or was stopped.</summary>
    public event Action? SoundEnded;
    /// <summary>A macro was paused or goes on.</summary>
    public event Action? PauseChanged;
    /// <summary>The lock of the computer has paused or stopped the macro with this name.</summary>
    public event Action<string, LockAction>? LockActed;
    /// <summary>A macro has ended: its id, and about how long its steps would have taken by hand beyond the time that it took. One that is debugged is not told.</summary>
    public event Action<string, double>? Played;

    /// <summary>
    /// Starts a button's macro. On a pad, a second press stops any macro, and a repeating one waits
    /// a moment before it repeats and always finishes its round, so that a tap plays it exactly once.
    /// </summary>
    public void Press(string slot, Macro macro, bool pad = false, PlayOptions? options = null)
    {
        if (macro.Ways != null) Ways.Down(slot, macro, pad);
        else PressOne(slot, macro, pad, options);
    }

    /// <summary>Between the name of a button and the way it was used.</summary>
    public const char WayMark = '|';
    internal WaysOfPress Ways => field ??= new(this);
    /// <summary>A button that holds the second layer went down, or the last one came up.</summary>
    public event Action<bool>? LayerChanged { add => Ways.LayerChanged += value; remove => Ways.LayerChanged -= value; }
    public bool LayerOn => Ways.LayerOn;

    /// <summary>The name of the button itself, whatever way it was used.</summary>
    public static string PlainSlot(string slot) => slot.IndexOf(WayMark) is > 0 and var cut ? slot[..cut] : slot;
    /// <summary>Whether this was started by the button, in any of its ways.</summary>
    static bool Of(string slot, string button) => slot.StartsWith(button) && (slot.Length == button.Length || slot[button.Length] == WayMark);

    internal void PressOne(string slot, Macro macro, bool pad = false, PlayOptions? options = null)
    {
        lock (_lock)
        {
            if (_disposed) return;
            if (_runs.TryGetValue(slot, out var old) && !old.Task.IsCompleted)
            {
                // A second press tells that the person has said all, so they need not wait for the silence that ends a dictation.
                if (old is { Mode: not RepeatMode.Toggle, Gate.FinishSpeaking: { } finish })
                {
                    finish();
                    return;
                }
                // A second press stops a toggled macro. Other macros finish before they can start again.
                if (old.Mode == RepeatMode.Toggle || pad) old.Stop.Cancel();
                return;
            }
            macro = macro.AsPlayed();
            if (!macro.AllSteps.Any()) return;
            // Holding plays the steps only once, so opening a program is fine there.
            var run = new Run { Spots = Spots(macro, Library), Slot = slot, Steps = macro.Branches == null ? macro.Steps : [.. macro.AllSteps], Macro = macro.Id, Name = macro.Name, Mode = macro.CanRepeat || macro.Repeat == RepeatMode.Hold ? macro.Repeat : RepeatMode.Once, Pad = pad, Options = options, HoldsKeys = macro.HoldsUntilRelease || macro.Repeat == RepeatMode.Hold };
            _runs[slot] = run;
            run.Task = Task.Run(() => Play(slot, macro, run));
            if (MindsLock(run)) _ = Task.Run(() => WatchLock(run));
        }
        Started?.Invoke(slot);
    }

    public void Release(string slot)
    {
        Ways.Up(slot);
        ReleaseWays(slot);
    }

    /// <summary>Lets go of everything that the button holds, whatever way it was used.</summary>
    internal void ReleaseWays(string button)
    {
        string[] all;
        lock (_lock) all = [.. _runs.Keys.Where(s => Of(s, button))];
        foreach (string slot in all) ReleaseOne(slot);
    }

    internal void StopWays(string button)
    {
        lock (_lock) foreach (var (slot, run) in _runs) if (Of(slot, button)) run.Stop.Cancel();
    }

    void ReleaseOne(string slot)
    {
        lock (_lock)
            if (_runs.TryGetValue(slot, out var run) && run.Mode is RepeatMode.WhileHeld or RepeatMode.Hold)
                (run.Pad && !run.HoldsKeys ? run.LetGo : run.Stop).Cancel();
    }

    /// <summary>Stops one macro and does not wait for it.</summary>
    public void Stop(string slot)
    {
        lock (_lock) if (_runs.TryGetValue(slot, out var run)) run.Stop.Cancel();
    }

    public bool IsRunning(string slot)
    {
        lock (_lock) return _runs.Any(r => Of(r.Key, slot) && !r.Value.Task.IsCompleted);
    }

    /// <summary>True while what was started under this name runs or a sound of it plays.</summary>
    public bool IsActive(string slot) => Find(r => r.Slot == slot).Count > 0;

    public bool IsPaused(string slot) => Find(r => r.Slot == slot).Any(r => r.Gate.On);

    /// <summary>Those that run or whose sound plays.</summary>
    List<Run> Find(Func<Run, bool> which)
    {
        lock (_lock) return [.. _runs.Values.Where(r => !r.Task.IsCompleted).Concat(_sounding.Select(s => s.From)).Distinct().Where(which)];
    }

    /// <summary>Makes what was started under this name stand still, or go on from where it was. Its keys are up meanwhile, and its sounds are quiet.</summary>
    public void Pause(string slot, bool on) => PauseWhere(r => r.Slot == slot, on);

    public void Pause(RunningMacro running, bool on) => PauseWhere(r => r.Slot == running.Slot && r.Macro == running.Id && r.Name == running.Name, on);

    void PauseWhere(Func<Run, bool> which, bool on)
    {
        bool changed = false;
        foreach (var r in Find(which))
        {
            // Going on is without stops. Step is the other way.
            if (!on && r.Options?.Debug is { } debug) debug.Stepping = false;
            r.SoundGate.Set(on);
            changed |= r.Gate.Set(on);
        }
        if (changed) PauseChanged?.Invoke();
    }

    internal const int LookAtLock = 250;

    bool MindsLock(Run run) => Locked != null && run.Options is { OnLock: not LockAction.KeepPlaying };

    /// <summary>Waits for the computer to be locked, for as long as the macro or a sound of it goes on.</summary>
    async Task WatchLock(Run run)
    {
        bool before = false;
        while (Find(r => r == run).Count > 0)
        {
            // Only the moment of locking counts, so that the person can let the macro go on.
            if (Locked!() is { } now && now != before && (before = now)) ActOnLock(run);
            await Task.Delay(LookAtLock);
        }
    }

    void ActOnLock(Run run)
    {
        var what = run.Options!.OnLock;
        if (what == LockAction.Pause ? run.Gate.On : run.Stop.IsCancellationRequested && run.LockedOut) return;
        if (what == LockAction.Pause) PauseWhere(r => r == run, true);
        else
        {
            run.LockedOut = true;
            StopWhere(r => r == run);
        }
        Interlocked.Increment(ref run.Locks);
        LockActed?.Invoke(run.Name, what);
    }

    /// <summary>
    /// Asked when Windows did not take the input of a macro: the lock can have come after the last look. Then the macro is paused or stopped
    /// as its settings ask, and the answer is true.
    /// </summary>
    async Task<bool> StoppedByLock(Run run)
    {
        if (!MindsLock(run)) return false;
        int locks = run.Locks;
        // Windows closes the desktop a moment before it tells that it is locked.
        for (int i = 0; ; i++)
        {
            if (Locked!() == true)
            {
                ActOnLock(run);
                return true;
            }
            // The watch saw it first, and it may be open again already.
            if (run.Locks != locks) return true;
            if (i == 10) return false;
            await Task.Delay(50);
        }
    }

    /// <summary>Lets a macro that is debugged do its next step, or finish the one that was paused, and stops it before the one after that. Nothing happens while a step is being done.</summary>
    public void Step(string slot)
    {
        bool changed = false;
        foreach (var r in Find(r => r.Slot == slot))
        {
            if (r.Options?.Debug is not { } debug || !r.Gate.On) continue;
            debug.Stepping = true;
            r.SoundGate.Set(false);
            changed |= r.Gate.Set(false);
        }
        if (changed) PauseChanged?.Invoke();
    }

    /// <summary>For a macro that is debugged: it waits before its next step.</summary>
    internal void Hold(PauseGate gate)
    {
        if (gate.Set(true)) PauseChanged?.Invoke();
    }

    /// <summary>For the steps of a macro: plays a sound, which belongs to the macro until it ends.</summary>
    /// <param name="step">How it is played and which others it stops. A sound that loops is stopped when the same button plays it again.</param>
    internal void PlaySound(string slot, string file, int volume, MacroStep? step = null)
    {
        if (Sounds is not { } sounds) return;
        Sounding sound;
        List<Sounding> others;
        bool only;
        lock (_lock)
        {
            sound = new(_runs[slot], file, step);
            var again = sound.Loops ? _sounding.Where(s => s.Loops && s.File == file && s.From.Slot == slot && !s.Stop.IsCancellationRequested).ToList() : [];
            others = again.Count > 0 ? again : sound.Group is { } group ? [.. _sounding.Where(s => string.Equals(s.Group, group, StringComparison.OrdinalIgnoreCase))] : [];
            only = again.Count > 0;
            if (!only) _sounding.Add(sound);
        }
        foreach (var s in others) s.Stop.Cancel();
        if (only) return;
        void Over()
        {
            lock (_lock) _sounding.Remove(sound);
            SoundEnded?.Invoke();
        }
        Task playing;
        try { playing = sounds.Play(file, volume, sound.Stop.Token, sound.From.SoundGate, shape: step == null ? null : SoundShape.Of(step)); }
        catch
        {
            Over();
            throw;
        }
        playing.ContinueWith(_ => Over(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    /// <summary>For the steps of a macro: the recording that one of them started.</summary>
    internal void Recorded(string slot, ClipTake take)
    {
        lock (_lock) if (_runs.TryGetValue(slot, out var run)) run.Takes.Enqueue(take);
    }

    /// <summary>
    /// The recordings of a macro that has a Stop step for them end with the macro, also when it never came to that step. Without a Stop step they go on,
    /// because then the macro was made only to start them. One that was given a length goes on for that time.
    /// </summary>
    void EndTakes(Run run, Macro macro, bool whole)
    {
        if (Clips is not { } clips || run.Takes.IsEmpty) return;
        var lists = new List<List<MacroStep>>();
        var seen = new HashSet<Macro> { macro };
        void Add(Macro m)
        {
            foreach (var (_, steps) in m.AsPlayed().Lists)
            {
                lists.Add(steps);
                foreach (var s in steps) if (s.Kind == StepKind.RunMacro && Library.GetValueOrDefault(s.MacroId ?? "") is { } other && seen.Add(other)) Add(other);
            }
        }
        Add(macro);
        // A macro that either starts or stops, by an IF, has done what it was made for when it ends by itself.
        bool counts(List<MacroStep> steps, int stop)
        {
            if (!whole || run.Round > 1) return true;
            var starts = steps.Index().Where(s => s.Item is { Kind: StepKind.Record, Turn: Turn.On } && s.Item.Pauses != true).Select(s => s.Index).ToList();
            return starts.Count == 0 || !starts.All(i => MacroBlocks.EitherOr(steps, i, stop));
        }
        var stops = lists.SelectMany(steps => steps.Index().Where(s => s.Item is { Kind: StepKind.Record, Turn: Turn.Off } && counts(steps, s.Index)).Select(s => Variables.Fill(s.Item))).ToList();
        foreach (var take in run.Takes.Where(t => !t.Timed))
            if ((stops.Find(s => ClipRecorder.SourceOf(s) == take.Source) ?? stops.Find(s => s.Device == null)) is { } stop) _ = clips.End(take, stop);
    }

    /// <summary>What runs now, the oldest first. A macro that several buttons have started is there once for each of them.</summary>
    public IReadOnlyList<RunningMacro> Running
    {
        get
        {
            lock (_lock)
                return [.. _runs.Values.Where(r => !r.Task.IsCompleted).Select(r => new RunningMacro(r.Macro, r.Name, r.Round, r.Rounds, false, r.Since, r.Spots, r.Slot, r.Steps, r.Gate.On, r.Gate.Doing))
                    .Concat(_sounding.Select(s => new RunningMacro(s.Macro, s.Name, 0, 0, true, s.Since, [], s.From.Slot, s.From.Steps, s.From.Gate.On)))
                    .GroupBy(r => (r.Slot, r.Id, r.Name)).Select(g => g.First() with { Since = g.Min(r => r.Since), Paused = g.Any(r => r.Paused) }).OrderBy(r => r.Since)];
        }
    }

    /// <summary>Which round goes on, of how many (0 is until stopped), and the step of each list. Null when it does not run.</summary>
    public (int Round, int Rounds, IReadOnlyDictionary<int, PlayPlace> Places)? Progress(string slot)
    {
        lock (_lock) return _runs.TryGetValue(slot, out var r) && !r.Task.IsCompleted ? (r.Round, r.Rounds, new Dictionary<int, PlayPlace>(r.Gate.Places)) : null;
    }

    /// <summary>The spots of the macro and of the macros that it starts.</summary>
    static List<(int X, int Y)> Spots(Macro macro, IReadOnlyDictionary<string, Macro> library)
    {
        var spots = new List<(int X, int Y)>();
        var seen = new HashSet<Macro>();
        void Add(Macro m)
        {
            if (!seen.Add(m)) return;
            foreach (var s in m.AllSteps.Select(s => s.If ?? s))
                if (s.Kind == StepKind.RunMacro) { if (library.GetValueOrDefault(s.MacroId ?? "") is { } other) Add(other); }
                else if (s is { X: { } x, Y: { } y } && s.InWindow != true && !StepNumbers.Any(s, StepNumbers.X, StepNumbers.Y)) spots.Add((x, y));
        }
        Add(macro);
        return spots;
    }

    /// <summary>Stops the macro and its sounds, whatever started it, and does not wait for it.</summary>
    public void StopMacro(string id)
    {
        if (id.Length > 0) StopWhere(r => r.Macro == id);
    }

    /// <summary>Like <see cref="StopMacro"/>, but only what the same button, word or other thing started.</summary>
    public void Stop(RunningMacro running) => StopWhere(r => r.Slot == running.Slot && r.Macro == running.Id && r.Name == running.Name);

    /// <summary>Stops what was started under this name and its sounds, and nothing else that plays the same macro.</summary>
    public void StopSlot(string slot) => StopWhere(r => r.Slot == slot);

    void StopWhere(Func<Run, bool> which)
    {
        Sounding[] sounds;
        lock (_lock)
        {
            foreach (var r in _runs.Values) if (which(r)) r.Stop.Cancel();
            sounds = [.. _sounding.Where(s => which(s.From))];
        }
        foreach (var s in sounds) s.Stop.Cancel();
    }

    /// <summary>True while a macro started from the device is running.</summary>
    public bool AnyRunning(string device)
    {
        lock (_lock) return _runs.Any(r => r.Key.StartsWith(Slot(device, "")) && !r.Value.Task.IsCompleted);
    }

    /// <summary>The name a button's macro runs under.</summary>
    public static string Slot(string device, string button) => $"{device}:{button}";

    /// <summary>Stops every macro, or only those started from one device.</summary>
    public void StopAll(string? device = null) => StopAll(slot => device == null || slot.StartsWith(Slot(device, "")));

    internal void StopAll(Func<string, bool> which)
    {
        Ways.Forget(which);
        Task[] tasks;
        lock (_lock)
        {
            var runs = _runs.Where(r => which(r.Key)).Select(r => r.Value).ToList();
            foreach (var r in runs) r.Stop.Cancel();
            tasks = runs.Select(r => r.Task).ToArray();
        }
        Task.WaitAll(tasks, 1000);
    }

    async Task Play(string slot, Macro m, Run run)
    {
        var options = run.Options;
        var path = options?.Path;
        IInputSender send = path == null ? sender : new PathSender(sender, path, Desktop);
        var down = new HeldInput(send, Gamepad, _stuck, MindsLock(run));
        var stop = run.Stop.Token;
        var common = new MacroRunner.Common();
        var runner = new MacroRunner(this, send, slot, down, options, run.Gate, stop, () => StoppedByLock(run), common);
        (int X, int Y)? start = null;
        IDisposable? guard = null;
        bool stopped = false, whole = true;
        string? error = null;
        void Begin()
        {
            if (path == null) return;
            var mouse = Desktop?.MousePosition();
            path.Begin(mouse, PathPlan.Of(m, Library, Desktop, mouse));
        }
        try
        {
            if (options?.RestoreMouse == true) start = Desktop?.MousePosition();
            guard = runner.Guard();
            Begin();
            if (run.HoldsKeys)
            {
                // Pressed even when the button is already up again, so that a quick tap is never lost.
                bool quick = m.Branches == null && m.Steps.All(s => s.Kind is not (StepKind.MouseDrag or StepKind.TypeSecret or StepKind.Zip or StepKind.Unzip or StepKind.ReadExcel or StepKind.WriteExcel or StepKind.Brightness or StepKind.DiscordMessage or StepKind.Email or StepKind.MakeCode or StepKind.CameraPicture or StepKind.Wait or StepKind.WaitWindow or StepKind.WaitInput or StepKind.WaitProcess or StepKind.Text or StepKind.MousePath
                    or StepKind.WaitPixel or StepKind.WaitSignal or StepKind.WaitImage or StepKind.WaitObject or StepKind.WaitScreen or StepKind.WaitClipboard or StepKind.WaitFile or StepKind.WaitTime or StepKind.FindPixel or StepKind.FindImage or StepKind.FindText or StepKind.ScanCode or StepKind.ReadText or StepKind.ReadCode or StepKind.FindObject or StepKind.ScanObjects or StepKind.IfText or StepKind.IfPing or StepKind.IfDns or StepKind.SaveLoad or StepKind.IfLoad or StepKind.ScanWifi or StepKind.IfNearWifi or StepKind.ScanBluetooth or StepKind.IfNearBluetooth or StepKind.ConnectWifi or StepKind.ConnectBluetooth or StepKind.Ask or StepKind.IfAsk or StepKind.WaitVoice or StepKind.Dictate or StepKind.WaitSound or StepKind.IfVoice or StepKind.Speak or StepKind.IfCode or StepKind.IfObject or StepKind.Repeat or StepKind.RunMacro or StepKind.Message or StepKind.Print or StepKind.PrintWindow or StepKind.Choose) && s.Area != SearchArea.Drawn && !(s.Ms > 0) && s.Wander == null && s.Finish != true);
                if (quick && options?.Debug == null) await new MacroRunner(this, send, slot, down, options, new(), CancellationToken.None, common: common).PlayOnce(m, keep: true);
                else await runner.PlayOnce(m, keep: true);
                await Task.Delay(Tap, CancellationToken.None);
                await runner.Rest(Timeout.Infinite, stop);
            }
            using var end = CancellationTokenSource.CreateLinkedTokenSource(stop, run.LetGo.Token);
            for (int round = 1; ; round++)
            {
                run.Round = round;
                if (round > 1) Begin();
                bool ended = false;
                try { await runner.PlayOnce(m); }
                catch (MacroRunner.EndException) { ended = true; }
                // What goes on beside the steps still belongs to the macro, so that it can be stopped.
                await runner.Background();
                if (down.ReleaseAll() is { } problem && !await StoppedByLock(run)) throw problem;
                if (ended) break;
                if (options != null ? options.Repeat > 0 && round >= options.Repeat : run.Mode == RepeatMode.Once) break;
                int pause = Math.Max(10, m.RepeatDelayMs);
                await runner.Rest(round == 1 && run.Pad && run.Mode == RepeatMode.WhileHeld ? Math.Max(FirstPause, pause) : pause, end.Token);
            }
        }
        catch (OperationCanceledException) { (stopped, whole) = (true, false); }
        catch (MacroRunner.EndException) { }
        catch (Exception e)
        {
            // A macro that can't go on does not go on typing beside its steps either.
            run.Stop.Cancel();
            whole = false;
            Failed?.Invoke(slot, error = e.Message);
        }
        finally
        {
            guard?.Dispose();
            if (down.ReleaseAll() is { } problem && error == null && !run.LockedOut) Failed?.Invoke(slot, error = problem.Message);
            if (start is var (x, y))
                try { sender.MoveMouse(x, y); }
                catch (Exception e) { if (!run.LockedOut) Failed?.Invoke(slot, e.Message); }
        }
        EndTakes(run, m, whole);
        options?.Debug?.End(stopped, error);
        if (options?.Debug == null) Played?.Invoke(m.Id, Math.Max(0, common.ByHand - (Environment.TickCount64 - run.Since)));
        // Only now, so that whoever hears of it finds the macro ended.
        _ = Task.Run(async () =>
        {
            await Task.WhenAny(run.Task, Task.Delay(1000));
            Ended?.Invoke(slot);
        });
    }

    /// <summary>Games poll the keyboard, so a key must stay down for a moment to be seen.</summary>
    internal const int Tap = 30, DoubleClickGap = 60;
    /// <summary>Games look at a controller once per picture, and slow ones draw 30 in a second. Both the press and the pause after it must be seen.</summary>
    internal const int GamepadTap = 60;
    /// <summary>Between bringing the mouse to a spot and clicking there.</summary>
    internal const int Settle = 15;
    const int FirstPause = 350;

    /// <summary>People write "example.com", but Windows only opens it in the browser with "https://" in front.</summary>
    public static string WebAddress(string typed)
    {
        typed = typed.Trim();
        return typed.Length == 0 || typed.Contains("://") || typed.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? typed : "https://" + typed;
    }

    public void Dispose()
    {
        lock (_lock) _disposed = true;
        StopAll();
        _stuck.Dispose();
    }
}

/// <summary>How the recorder plays a macro.</summary>
/// <param name="Repeat">How many rounds, or 0 to go on until stopped.</param>
/// <param name="PauseFactor">What every pause is multiplied by.</param>
/// <param name="StopKeys">The shortcut that stops playing. It is never blocked, and without it nothing is.</param>
/// <param name="Path">Where the way of the mouse is written down, if somebody wants to see it.</param>
/// <param name="OtherKeys">Other shortcuts for what plays, such as the one that pauses it. They are not blocked either.</param>
/// <param name="Debug">Plays one step at a time.</param>
/// <param name="OnLock">What happens when the computer is locked.</param>
public sealed record PlayOptions(int Repeat, double PauseFactor, bool BlockKeyboard, bool BlockMouse, bool PauseOnMouse, bool RestoreMouse, IReadOnlyCollection<string> StopKeys, MousePath? Path = null, IReadOnlyCollection<string>? OtherKeys = null, MacroDebugger? Debug = null, LockAction OnLock = LockAction.KeepPlaying);

/// <summary>The keys (InputKey), mouse buttons (MouseButton) and controller buttons (GamepadButton) that a macro has down now, and the sticks (GamepadStick) that it has tilted.</summary>
/// <param name="later">What can't be let go of now is let go of later, and the macro does not fail for it.</param>
sealed class HeldInput(IInputSender sender, Gamepad? gamepad, StuckInput stuck, bool later = false)
{
    /// <summary>For a branch, which holds its own keys.</summary>
    public HeldInput Another() => new(sender, gamepad, stuck, later);

    readonly Lock _lock = new();
    readonly List<object> _down = [];
    readonly Dictionary<GamepadStick, StickSpot> _tilts = [];
    /// <summary>The macro is paused, and what it holds is up for that time.</summary>
    bool _rests;

    /// <summary>Lets go of everything for a pause, so that the person can use the computer.</summary>
    public void Rest()
    {
        lock (_lock)
        {
            if (_rests) return;
            _rests = true;
            for (int i = _down.Count - 1; i >= 0; i--) LetGo(_down[i]);
        }
    }

    /// <summary>Takes hold of the same things again.</summary>
    public void GoOn()
    {
        lock (_lock)
        {
            if (!_rests) return;
            _rests = false;
            foreach (var what in _down)
                if (what is GamepadStick s)
                {
                    stuck.Forget(s);
                    gamepad?.Tilt(s, _tilts[s]);
                }
                else Take(what);
        }
    }

    void Send(object what, bool down)
    {
        if (what is InputKey k) sender.Key(k, down);
        else if (what is GamepadButton b) gamepad?.Press(b, down);
        else if (what is GamepadStick s) gamepad?.Tilt(s, default);
        else sender.Mouse((MouseButton)what, down);
    }

    void Take(object what)
    {
        // It is this macro's from now on, so nothing else may let go of it.
        stuck.Forget(what);
        Send(what, true);
    }

    /// <summary>Lets go of one thing. What Windows does not take now, such as while it is locked, is tried again later. The answer is what was wrong.</summary>
    Exception? LetGo(object what)
    {
        try
        {
            Send(what, false);
            return null;
        }
        catch (Exception e)
        {
            stuck.Add(what, () => Send(what, false));
            return e;
        }
    }

    public void Down(object what)
    {
        Take(what);
        if (!_down.Contains(what)) _down.Add(what);
    }

    public void Up(object what)
    {
        if (later) LetGo(what);
        else Send(what, false);
        _down.Remove(what);
    }

    public void Tilt(GamepadStick stick, StickSpot to)
    {
        stuck.Forget(stick);
        gamepad?.Tilt(stick, to);
        _tilts[stick] = to;
        _down.Remove(stick);
        if (to != default) _down.Add(stick);
    }

    /// <summary>Lets go of everything, also when something of it fails. The answer is the first thing that was wrong.</summary>
    public Exception? ReleaseAll()
    {
        Exception? problem = null;
        lock (_lock)
        {
            if (!_rests)
                for (int i = _down.Count - 1; i >= 0; i--)
                    if (LetGo(_down[i]) is { } e) problem ??= e;
            _down.Clear();
        }
        return problem;
    }
}

/// <summary>
/// Keys and buttons that no macro holds any more but that Windows did not let go of. It takes no input from programs while it is locked or asks
/// for the rights of an administrator, and a key must not stay down after that.
/// </summary>
sealed class StuckInput : IDisposable
{
    internal static int TryEvery { get; set; } = 500;

    readonly Dictionary<object, Action> _all = [];
    readonly Lock _lock = new();
    bool _trying, _disposed;

    public void Add(object what, Action letGo)
    {
        lock (_lock)
        {
            _all[what] = letGo;
            if (_trying || _disposed) return;
            _trying = true;
        }
        _ = Try();
    }

    /// <summary>Somebody holds it again.</summary>
    public void Forget(object what)
    {
        lock (_lock) _all.Remove(what);
    }

    async Task Try()
    {
        while (true)
        {
            await Task.Delay(TryEvery);
            lock (_lock)
            {
                Release();
                if (_trying = !_disposed && _all.Count > 0) continue;
                return;
            }
        }
    }

    void Release()
    {
        foreach (var (what, letGo) in _all.ToList())
            try
            {
                letGo();
                _all.Remove(what);
            }
            catch (Exception) { } // still not
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            Release();
        }
    }
}
