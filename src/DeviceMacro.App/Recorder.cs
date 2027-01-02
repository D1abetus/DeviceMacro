using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

public enum RecorderState { Idle, Recording, Playing }

/// <summary>Records and plays for the macros that are open in editors, also while another program is in front. Many can play at once, and one is recorded at a time. Used from the UI thread.</summary>
public sealed class Recorder
{
    const string Slot = "recorder";
    static string SlotOf(string macro) => MacroPlayer.Slot(Slot, macro);
    /// <summary>Whether Play in an editor started what runs under this name.</summary>
    public static bool IsSlot(string slot) => slot.StartsWith(SlotOf(""));

    /// <param name="Lasts">It is known to go on for long.</param>
    /// <param name="Debug">It is played one step at a time.</param>
    sealed record Playing(string Macro, bool Blocks, MousePath? Path, bool Lasts, MacroDebugger? Debug);

    readonly AppModel _model;
    readonly MacroPlayer _player;
    readonly HotKeys _keys;
    readonly IInputWatcher? _watcher;
    readonly Lock _lock = new();
    /// <summary>The open editors, the one that was used last at the end.</summary>
    readonly List<MacroEditor> _editors = [];
    /// <summary>Those whose window is in the tray.</summary>
    readonly HashSet<MacroEditor> _hidden = [];
    /// <summary>What plays now, the newest last.</summary>
    readonly List<Playing> _playing = [];
    /// <summary>The one that the shortcuts are for.</summary>
    MacroEditor? Editor => _editors.LastOrDefault(e => !_hidden.Contains(e));
    /// <summary>The one that gets what is being recorded.</summary>
    MacroEditor? _recordingFor;
    MacroRecorder? _recording;
    IDisposable? _watch;
    TaskCompletionSource<bool>? _test;
    List<string> _testKeys = [];
    int _captures, _asides;

    /// <summary>The way of the mouse in what is played, or null when the settings do not ask for it.</summary>
    public MousePath? Path => _playing.LastOrDefault()?.Path;

    /// <summary>What goes on in any of the editors.</summary>
    public RecorderState State => _recording != null ? RecorderState.Recording : _playing.Count > 0 ? RecorderState.Playing : RecorderState.Idle;
    /// <summary>Recording needs Windows.</summary>
    public bool CanRecord => _watcher != null;
    public event Action? StateChanged;
    /// <summary>Some macro has started or ended, whatever started it.</summary>
    public event Action? RunningChanged;
    /// <summary>F2 was pressed while a window asked for it.</summary>
    public event Action? CapturePressed;
    /// <summary>True for spots on the app's own bar, whose clicks are not part of a recording. Asked from the hook's thread.</summary>
    public Func<int, int, bool> OnOwnBar { get; set; } = (_, _) => false;

    /// <summary>What plays keeps the person's keyboard or mouse from working, so its shortcut is the only way to stop it.</summary>
    public bool Blocks => _playing.Any(p => p.Blocks);

    public RecorderSettings Settings => _model.Config.Recorder;
    public int Recorded { get { lock (_lock) return _recording?.Count ?? 0; } }

    public Recorder(AppModel model, MacroPlayer player, HotKeys keys, IInputWatcher? watcher)
    {
        (_model, _player, _keys, _watcher) = (model, player, keys, watcher);
        player.Started += _ => Dispatcher.UIThread.Post(() => RunningChanged?.Invoke());
        player.Ended += _ => Dispatcher.UIThread.Post(() => RunningChanged?.Invoke());
        player.SoundEnded += () => Dispatcher.UIThread.Post(() => RunningChanged?.Invoke());
        player.PauseChanged += () => Dispatcher.UIThread.Post(() => RunningChanged?.Invoke());
        player.Ended += slot => { if (IsSlot(slot)) Dispatcher.UIThread.Post(() => { if (_playing.RemoveAll(p => SlotOf(p.Macro) == slot && !_player.IsRunning(slot)) > 0) Tell(); }); };
    }

    public void OnHotKey(HotKeys.Use use)
    {
        switch (use)
        {
            case HotKeys.Use.Capture: CapturePressed?.Invoke(); break;
            case HotKeys.Use.StopAll: _model.StopMacros(); break;
            case HotKeys.Use.Play when _test != null: _test.TrySetResult(true); break;
            case HotKeys.Use.Record or HotKeys.Use.Play or HotKeys.Use.OnlyStop when State == RecorderState.Recording: StopRecording(); break;
            case HotKeys.Use.RecordPause or HotKeys.Use.OnlyPause when State == RecorderState.Recording: PauseRecording(!RecordingPaused); break;
            case HotKeys.Use.OnlyRecord when State == RecorderState.Recording: PauseRecording(false); break;
            case HotKeys.Use.Record or HotKeys.Use.RecordPause or HotKeys.Use.OnlyRecord when State == RecorderState.Idle: Editor?.Record(); break;
            case HotKeys.Use.Play when Editor is { } open && Runs(open.Macro.Id): StopPlaying(open.Macro.Id); break;
            case HotKeys.Use.Play when Blocks || Editor == null: StopPlaying(); break;
            case HotKeys.Use.OnlyStop: foreach (string m in Targets()) StopPlaying(m); break;
            case HotKeys.Use.OnlyPause:
                var all = Targets();
                bool pause = !all.Any(IsPaused);
                if (pause) all.ForEach(PausePlaying);
                else WhenKeysAreUp(use, () => all.ForEach(ContinuePlaying));
                break;
            case HotKeys.Use.Step:
                var debugged = Targets().Where(Debugs).ToList();
                WhenKeysAreUp(use, () => debugged.ForEach(Step));
                break;
            case HotKeys.Use.Play or HotKeys.Use.PlayPause or HotKeys.Use.OnlyPlay when State != RecorderState.Recording && Editor is { } open:
                string id = open.Macro.Id;
                if (!Runs(id)) WhenKeysAreUp(use, () => open.Play());
                else if (IsPaused(id)) WhenKeysAreUp(use, () => ContinuePlaying(id));
                else if (use == HotKeys.Use.PlayPause) PausePlaying(id);
                break;
        }
    }

    /// <summary>Ctrl and the like of the shortcut would change what the macro types.</summary>
    async void WhenKeysAreUp(HotKeys.Use use, Action act)
    {
        if (Shortcuts.Keys(_model.Config, use).Any(InputKeys.IsModifier))
        {
            for (int i = 0; i < 500 && HotKeys.ModifiersDown(); i++) await Task.Delay(10);
            if (HotKeys.ModifiersDown()) return;
        }
        act();
    }

    /// <summary>The macros that Stop and Pause are for: the open one when it runs, and otherwise all that were started here. Never those that something else has started.</summary>
    List<string> Targets()
    {
        var all = _player.Running.Where(r => IsSlot(r.Slot)).Select(r => r.Id).Distinct().ToList();
        return Editor is { } open && all.Contains(open.Macro.Id) ? [open.Macro.Id] : all;
    }

    void Tell()
    {
        _model.SetHotKeys();
        StateChanged?.Invoke();
    }

    /// <summary>The keys are left to other programs unless a macro is open.</summary>
    public void SetKeys()
    {
        bool on = (Editor != null || State != RecorderState.Idle) && _asides == 0;
        foreach (var use in Shortcuts.OfRecorder)
        {
            bool records = use is HotKeys.Use.Record or HotKeys.Use.RecordPause or HotKeys.Use.OnlyRecord;
            _keys.Set(use, use == HotKeys.Use.Play && _test != null ? _testKeys : on && (CanRecord || !records) && (use != HotKeys.Use.Step || _playing.Any(p => p.Debug != null)) ? Shortcuts.Keys(_model.Config, use) : null);
        }
        _keys.Set(HotKeys.Use.StopAll, _asides == 0 ? Settings.StopAllKeys : null);
        _keys.Set(HotKeys.Use.Capture, _captures > 0 ? ["F2"] : null);
    }

    /// <summary>A window asks for keys itself.</summary>
    public bool Aside => _asides > 0;

    /// <summary>The editor that has this macro open, in any window.</summary>
    public MacroEditor? EditorOf(Macro macro) => _editors.LastOrDefault(e => e.Macro == macro);

    /// <summary>An editor came into sight or is used now, so the shortcuts are for it.</summary>
    public void Open(MacroEditor editor)
    {
        if (Editor == editor) return;
        _editors.Remove(editor);
        _editors.Add(editor);
        SetKeys();
    }

    public void Close(MacroEditor editor)
    {
        if (_recordingFor == editor) StopRecording();
        if (_editors.Remove(editor) && _editors.All(e => e.Macro != editor.Macro) && Plays(editor.Macro.Id)) StopPlaying(editor.Macro.Id);
        _hidden.Remove(editor);
        SetKeys();
    }

    /// <summary>The window of the editor went to the tray or came from there.</summary>
    public void WindowShown(MacroEditor editor, bool shown)
    {
        if (shown) _hidden.Remove(editor);
        else _hidden.Add(editor);
        SetKeys();
    }

    /// <summary>Uses F2 until the result is disposed.</summary>
    public IDisposable UseCaptureKey()
    {
        _captures++;
        SetKeys();
        return new Ending(() => { _captures--; SetKeys(); });
    }

    /// <summary>Leaves the shortcuts alone until the result is disposed, for windows that ask for keys themselves.</summary>
    public IDisposable StepAside()
    {
        _asides++;
        _model.SetHotKeys();
        return new Ending(() => { _asides--; _model.SetHotKeys(); });
    }

    internal sealed class Ending(Action end) : IDisposable
    {
        Action? _end = end;
        public void Dispose() => Interlocked.Exchange(ref _end, null)?.Invoke();
    }

    // --- recording ---------------------------------------------------------------------

    public void StartRecording(MacroEditor editor)
    {
        if (State != RecorderState.Idle || _watcher == null) return;
        var settings = Settings;
        if (!settings.RecordKeyboard && !settings.RecordMouse)
        {
            _model.Say("Nothing is recorded, because both the keyboard and the mouse are off in the recorder's settings.");
            return;
        }
        var ignored = settings.OwnKeys().Where(k => !InputKeys.IsModifier(k)).ToList();
        _recordingFor = editor;
        lock (_lock) _recording = new MacroRecorder(settings, ignored, () => _model.Desktop?.FrontWindow(), around =>
        {
            if (_model.Desktop is not { } desk || around.Within(desk.Screens()) is not { IsEmpty: false } area) return null;
            try { return (area, desk.Look(area)); }
            // Windows lets nobody read the screen now. The click is recorded by its spot alone.
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
        });
        _watch = _watcher.Watch(settings.RecordKeyboard, settings.RecordMouse, e =>
        {
            if (e.Kind == SeenKind.Button && OnOwnBar(e.X, e.Y)) return false;
            lock (_lock) _recording?.Add(e);
            return false;
        });
        Tell();
    }

    public void StopRecording()
    {
        if (State != RecorderState.Recording) return;
        _watch?.Dispose();
        _watch = null;
        List<MacroStep> steps;
        lock (_lock)
        {
            steps = _recording!.Finish();
            _recording = null;
        }
        var editor = _recordingFor;
        _recordingFor = null;
        Tell();
        editor?.AddRecorded(steps);
    }

    public bool RecordingPaused { get { lock (_lock) return _recording?.Paused == true; } }

    /// <summary>What the person does during a pause is not recorded, and the recording goes on from where it was.</summary>
    public void PauseRecording(bool on)
    {
        if (State != RecorderState.Recording || RecordingPaused == on) return;
        lock (_lock) _recording!.Pause(on, Environment.TickCount64);
        StateChanged?.Invoke();
    }

    public bool RecordsFor(MacroEditor editor) => _recordingFor == editor;

    // --- playing -----------------------------------------------------------------------

    /// <param name="debug">Plays it one step at a time, once.</param>
    /// <param name="once">One round, whatever the settings say.</param>
    public void StartPlaying(Macro macro, MacroDebugger? debug = null, bool once = false)
    {
        if (State == RecorderState.Recording || Plays(macro.Id) || !macro.AllSteps.Any()) return;
        var s = Settings;
        _model.LendMacros(macro);
        var path = s.ShowMousePath ? new MousePath() : null;
        // The random parts at their shortest, so that a macro that may end soon is not said to last.
        var time = MacroTime.Of(macro, _model.Config.FindMacro);
        double factor = RecorderSettings.PauseFactor(s.Speed);
        int repeat = once ? 1 : s.Repeat;
        bool lasts = time.Endless || repeat == 0 || time.Least * factor * repeat >= PlayingBar.UsualWait;
        _playing.Add(new(macro.Id, debug == null && (s.BlockKeyboard || s.BlockMouse), path, lasts, debug));
        Tell();
        _player.Press(SlotOf(macro.Id), macro.Copy(), options: debug != null ? s.DebugOptions(debug, path) : s.Options(s.BlockStopKeys(), path) with { Repeat = repeat });
    }

    /// <summary>Where what Play has started is now. See <see cref="MacroPlayer.Progress"/>.</summary>
    public (int Round, int Rounds, IReadOnlyDictionary<int, PlayPlace> Places)? Progress(string macro) => _player.Progress(SlotOf(macro));

    /// <summary>Stops what Play has started, with its sounds. The same macro goes on when something else has started it.</summary>
    /// <param name="macro">Null is all of them.</param>
    public void StopPlaying(string? macro = null)
    {
        foreach (string m in macro != null ? [macro] : _playing.Select(p => p.Macro).ToList()) _player.StopSlot(SlotOf(m));
    }

    /// <summary>The macro stands still, its keys are up and its sounds are quiet.</summary>
    public void PausePlaying(string macro) => _player.Pause(SlotOf(macro), true);

    /// <summary>Goes on from where it was. Its window goes back to where it was during playing first.</summary>
    public async void ContinuePlaying(string macro)
    {
        if (_editors.LastOrDefault(e => e.Macro.Id == macro) is { } editor) await editor.MakeWay();
        _player.Pause(SlotOf(macro), false);
    }

    /// <summary>Does the next step of a macro that is debugged. Nothing happens while a step is being done.</summary>
    public async void Step(string macro)
    {
        if (!Debugs(macro) || !IsPaused(macro)) return;
        if (_editors.LastOrDefault(e => e.Macro.Id == macro) is { } editor) await editor.MakeWay();
        _player.Step(SlotOf(macro));
    }

    /// <summary>True while the macro is played one step at a time. It has a window of its own then.</summary>
    public bool Debugs(string macro) => _playing.Any(p => p.Macro == macro && p.Debug != null);

    /// <summary>The values that the variables have now.</summary>
    public IReadOnlyDictionary<string, string> Variables => _player.Variables.All();

    /// <summary>The places on the screen that a macro played here uses.</summary>
    public IReadOnlyList<(int X, int Y)> SpotsOf(string macro) => [.. _player.Running.Where(r => r.Slot == SlotOf(macro)).SelectMany(r => r.Spots)];

    /// <summary>True while Play in an editor plays the macro.</summary>
    public bool Plays(string macro) => _playing.Any(p => p.Macro == macro);

    /// <summary>True while the macro runs or its sound plays, when Play started it.</summary>
    public bool Runs(string macro) => _player.IsActive(SlotOf(macro));

    public bool IsPaused(string macro) => _player.IsPaused(SlotOf(macro));

    /// <summary>True when the Play / Stop shortcut stops this macro now. It is for the editor that was used last.</summary>
    public bool KeyStops(string macro) => Runs(macro) && (Editor is { } open && Runs(open.Macro.Id) ? open.Macro.Id == macro : Blocks || Editor == null);

    /// <summary>The shortcut that stops this one now, or null.</summary>
    public List<string>? StopKeys(RunningMacro r) => !IsSlot(r.Slot) ? null
        : Targets().Contains(r.Id) && Shortcuts.First(_model.Config, HotKeys.Use.OnlyStop) is { } only ? only : KeyStops(r.Id) ? Shortcuts.First(_model.Config, HotKeys.Use.Play) : null;

    /// <summary>The shortcut that pauses this one now or lets it go on, or null.</summary>
    public List<string>? PauseKeys(RunningMacro r)
    {
        if (!IsSlot(r.Slot) || !Targets().Contains(r.Id)) return null;
        // The others are only for the open macro.
        if (Editor?.Macro.Id != r.Id) return Shortcuts.First(_model.Config, HotKeys.Use.OnlyPause);
        return r.Paused ? Shortcuts.ForPlay(_model.Config, true) : Shortcuts.ForPause(_model.Config, false);
    }

    /// <summary>True when the macro is known to go on for long, so that it can be shown at once.</summary>
    public bool Lasts(RunningMacro r) => IsSlot(r.Slot) && _playing.Any(p => p.Macro == r.Id && p.Lasts);

    /// <summary>Ends the test that is waiting for a key, as not passed.</summary>
    public void EndStopKeyTest() => _test?.TrySetResult(false);

    /// <summary>True when the person presses these keys, which are to stop playing, within the time.</summary>
    public async Task<bool> TestStopKey(List<string> keys, TimeSpan time)
    {
        if (keys.Count == 0) return false;
        EndStopKeyTest();
        _testKeys = keys;
        var test = _test = new(TaskCreationOptions.RunContinuationsAsynchronously);
        SetKeys();
        await Task.WhenAny(test.Task, Task.Delay(time));
        if (_test == test) _test = null;
        SetKeys();
        return test.Task is { IsCompletedSuccessfully: true, Result: true };
    }
}
