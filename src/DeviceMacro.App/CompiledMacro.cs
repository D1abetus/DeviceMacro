using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Avalonia;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>
/// Plays the macro of a program that "Compile macro to exe" made, the way Play in the recorder does, and ends.
/// It does not touch the devices or the settings of a DeviceMacro on the same computer.
/// </summary>
sealed class CompiledMacro : IRunningMacros, IDisposable
{
    const string Slot = "exe";

    readonly Config _config;
    readonly Macro _macro;
    readonly MacroPlayer _player;
    readonly HotKeys _keys = new();
    readonly TaskCompletionSource _over = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly List<IDisposable> _parts = [];
    IReadOnlyCollection<string> _stopKeys = [];
    string? _failure;

    public IReadOnlyList<RunningMacro> Running => _player.Running;
    public event Action? MacrosRunningChanged;
    public string RunTitle(RunningMacro r) => r.Name.Length > 0 ? r.Name : _macro.Name;
    public void StopMacro(RunningMacro macro) => _player.Stop(macro);
    public IReadOnlyCollection<string>? StopKeys(RunningMacro r) => _stopKeys;
    public IReadOnlyCollection<string>? PauseKeys(RunningMacro r) => Shortcuts.First(_config, [.. PauseUses.Where(_free.Contains)]);
    public void PauseMacro(RunningMacro macro, bool on) => _player.Pause(macro, on);
    static readonly HotKeys.Use[] PauseUses = [HotKeys.Use.OnlyPause, HotKeys.Use.PlayPause];
    /// <summary>The shortcuts that no other program has.</summary>
    readonly HashSet<HotKeys.Use> _free = [];

    internal CompiledMacro(Config config, IInputSender input, ISoundPlayer? sounds, IDesktop? desktop, IInputWatcher? watcher, VoiceCommands? voice = null, ISpeaker? speaker = null, SoundWaiter? hearing = null, Func<bool?>? locked = null)
    {
        _config = config;
        _macro = config.FindMacro(config.StartMacro)!;
        var gamepad = new Gamepad(VigemGamepad.Open) { Look = config.GamepadLook };
        _player = new(input)
        {
            Sounds = sounds, Desktop = desktop, Watcher = watcher, Locked = locked, Voice = voice, Speaker = speaker, Hearing = hearing, Gamepad = gamepad, Screenshots = new(Paths.Screenshots, PictureFile.Encode),
            Messages = null, Library = config.Macros.ToDictionary(m => m.Id), Log = text => Log.Write($"Macro: {text.ReplaceLineEndings(" ")}")
        };
        (_player.Variables.KeyName, _player.Variables.ReadImage) = (KeyLabels.InMacro, ImageFile.Read);
        // Each program has values of its own, because two of them, or the app, would write over each other's.
        _parts.Add(new VariableFile(_player.Variables, Path.Combine(Paths.Folder, "compiled", $"{string.Concat(_macro.Id.Where(char.IsAsciiLetterOrDigit))}-variables.json"), Log.Write));
        _parts.AddRange([_player, gamepad, _keys, .. new object?[] { sounds, watcher, voice }.OfType<IDisposable>()]);
        void Changed()
        {
            MacrosRunningChanged?.Invoke();
            if (_player.Running.Count == 0) _over.TrySetResult();
        }
        _player.Failed += (_, why) => _failure = why;
        _player.Ended += _ => Changed();
        _player.SoundEnded += Changed;
        _player.PauseChanged += () => MacrosRunningChanged?.Invoke();
        _player.Started += _ => MacrosRunningChanged?.Invoke();
        if (sounds is Sounds real) real.Problem += text => _failure ??= text;
        _keys.Pressed += use =>
        {
            if (PauseUses.Contains(use)) _player.Pause(Slot, !_player.IsPaused(Slot));
            // Also those that it has started beside itself, or the program would not end.
            else foreach (var r in _player.Running) _player.Stop(r);
        };
        _keys.Taken += use =>
        {
            _free.Remove(use);
            if (use == HotKeys.Use.Play) _stopKeys = [];
        };
    }

    /// <summary>Plays the macro, tells if it could not go on, and ends the program.</summary>
    public async Task Play(Action<int> end)
    {
        var s = _config.Recorder;
        _stopKeys = s.BlockStopKeys();
        _keys.Set(HotKeys.Use.Play, _stopKeys);
        if (s.PlayKeys.Count > 0) _keys.Set(HotKeys.Use.OnlyStop, s.OnlyStopKeys);
        foreach (var use in PauseUses)
        {
            _free.Add(use);
            _keys.Set(use, Shortcuts.Keys(_config, use));
        }
        // Another program may have the shortcut. Then it must not count as a way to stop, or a macro could block the keyboard for good.
        if (OperatingSystem.IsWindows()) _keys.WaitForChanges();
        PlayingBar.Watch(this);
        _player.Press(Slot, _macro, options: s.Options(_stopKeys));
        await _over.Task;
        if (_failure != null)
        {
            Log.Write($"\"{_macro.Name}\" stopped: {_failure}");
            await MessageWindow.Show($"The macro \"{_macro.Name}\" stopped: {_failure}", CancellationToken.None);
        }
        end(_failure == null ? 0 : 1);
    }

    public void Dispose()
    {
        foreach (var p in _parts) p.Dispose();
    }

    // --- the program -------------------------------------------------------------------

    /// <summary>This program, when it has a macro behind it.</summary>
    public static Start? Find()
    {
        try { return OperatingSystem.IsWindows() && Environment.ProcessPath is { } exe && MacroExe.Has(exe) ? new(exe) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public sealed record Start(string Program)
    {
        public int Run(string[] args)
        {
            Log.File = Path.Combine(Path.GetTempPath(), "DeviceMacro", "exe-log.txt");
            // A second double click must not play the macro twice at the same time.
            string id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Program.ToUpperInvariant())))[..32];
            using var single = new Mutex(true, $@"Local\DeviceMacro.Exe.{id}", out bool first);
            if (!first) return 0;
            string folder = Path.Combine(Path.GetTempPath(), "DeviceMacro", Guid.NewGuid().ToString("N"));
            try
            {
                WindowsClock.Use();
                App.Compiled = new(MacroExe.Read(Program, folder, Updater.CurrentVersion), new WindowsInput(), new Sounds(), new WindowsDesktop { Objects = new ObjectFinder(Updater.CreateHttp(), Paths.ObjectModel) }, new InputHooks(),
                    new VoiceCommands(new AudioFinder(), new SharedSpeech(new SpeechModel(Updater.CreateHttp(), Paths.SpeechModel, Paths.OldSpeechModel))), new WindowsSpeaker(), new SoundWaiter(new AudioFinder(), Path.Combine(folder, Backup.Recordings)), new WindowsEvents().Locked);
                return DeviceMacro.App.Program.BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
            }
            catch (Exception e)
            {
                Log.Write($"Crash: {e}");
                return 1;
            }
            finally
            {
                try { Directory.Delete(folder, true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write($"The macro's files were not removed: {e.Message}"); }
            }
        }
    }

    /// <summary>Used when a version is built: makes a program that copies a file, for trying the finished one.</summary>
    public static int Check(string file, string from, string to)
    {
        try
        {
            var config = Config.Fresh();
            var copy = new Macro { Id = "copy", Name = "Copy", Steps = [new() { Kind = StepKind.CopyFile, Target = from, To = to, Finish = true }] };
            var macro = new Macro { Id = "check", Name = "Compile check", Steps = [new() { Kind = StepKind.Wait, Ms = 50 }, new() { Kind = StepKind.RunMacro, MacroId = "copy" }] };
            config.Macros.AddRange([copy, macro]);
            MacroExe.Prepare(file, Environment.ProcessPath!, config, macro, Paths.Folder, Updater.CurrentVersion)();
            return 0;
        }
        catch (Exception e)
        {
            Log.Write($"Check failed: {e}");
            return 1;
        }
    }
}
