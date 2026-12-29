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
    void Launch(string target, string arguments);
    /// <summary>Brings a window of the program to the front, or throws if there is none.</summary>
    void Focus(string program, string title);
}

/// <summary>Plays sound files. Each sound plays on while the macro goes to its next step.</summary>
public interface ISoundPlayer
{
    void Play(string file, int volume);
    void Stop();
}

/// <summary>Plays macros, one at a time per button, and always releases any key or button it pressed.</summary>
public sealed class MacroPlayer(IInputSender sender) : IDisposable
{
    sealed class Run
    {
        public readonly CancellationTokenSource Stop = new();
        /// <summary>The pad was let go, so a repeating macro ends after this round.</summary>
        public readonly CancellationTokenSource LetGo = new();
        public bool Pad, HoldsKeys;
        public required RepeatMode Mode;
        public Task Task = Task.CompletedTask;
    }

    readonly Dictionary<string, Run> _runs = [];
    readonly Lock _lock = new();
    bool _disposed;

    public ISoundPlayer? Sounds { get; set; }
    public IPadControl? Pads { get; set; }

    /// <summary>Raised when a macro fails, for example because a program was not found.</summary>
    public event Action<string, string>? Failed;

    /// <summary>
    /// Starts a button's macro. On a pad, a second press stops any macro, and a repeating one waits
    /// a moment before it repeats and always finishes its round, so that a tap plays it exactly once.
    /// </summary>
    public void Press(string slot, Macro macro, bool pad = false)
    {
        lock (_lock)
        {
            if (_disposed) return;
            if (_runs.TryGetValue(slot, out var old) && !old.Task.IsCompleted)
            {
                // A second press stops a toggled macro. Other macros finish before they can start again.
                if (old.Mode == RepeatMode.Toggle || pad) old.Stop.Cancel();
                return;
            }
            if (macro.Steps.Count == 0) return;
            // Holding plays the steps only once, so opening a program is fine there.
            var run = new Run { Mode = macro.CanRepeat || macro.Repeat == RepeatMode.Hold ? macro.Repeat : RepeatMode.Once, Pad = pad, HoldsKeys = macro.HoldsUntilRelease || macro.Repeat == RepeatMode.Hold };
            _runs[slot] = run;
            run.Task = Task.Run(() => Play(slot, macro, run));
        }
    }

    public void Release(string slot)
    {
        lock (_lock)
            if (_runs.TryGetValue(slot, out var run) && run.Mode is RepeatMode.WhileHeld or RepeatMode.Hold)
                (run.Pad && !run.HoldsKeys ? run.LetGo : run.Stop).Cancel();
    }

    public bool IsRunning(string slot)
    {
        lock (_lock) return _runs.TryGetValue(slot, out var run) && !run.Task.IsCompleted;
    }

    /// <summary>True while a macro started from the device is running.</summary>
    public bool AnyRunning(string device)
    {
        lock (_lock) return _runs.Any(r => r.Key.StartsWith(Slot(device, "")) && !r.Value.Task.IsCompleted);
    }

    /// <summary>The name a button's macro runs under.</summary>
    public static string Slot(string device, string button) => $"{device}:{button}";

    /// <summary>Stops every macro, or only those started from one device.</summary>
    public void StopAll(string? device = null)
    {
        Task[] tasks;
        lock (_lock)
        {
            var runs = _runs.Where(r => device == null || r.Key.StartsWith(Slot(device, ""))).Select(r => r.Value).ToList();
            foreach (var r in runs) r.Stop.Cancel();
            tasks = runs.Select(r => r.Task).ToArray();
        }
        Task.WaitAll(tasks, 1000);
    }

    async Task Play(string slot, Macro m, Run run)
    {
        var down = new Held(sender);
        var stop = run.Stop.Token;
        try
        {
            if (run.HoldsKeys)
            {
                // Pressed even when the button is already up again, so that a quick tap is never lost.
                bool quick = m.Steps.All(s => s.Kind is not (StepKind.Wait or StepKind.Text) && !(s.Ms > 0));
                await PlayOnce(slot, m, down, quick ? CancellationToken.None : stop, keep: true);
                await Task.Delay(Tap, CancellationToken.None);
                await Task.Delay(Timeout.Infinite, stop);
            }
            using var end = CancellationTokenSource.CreateLinkedTokenSource(stop, run.LetGo.Token);
            for (bool first = true; ; first = false)
            {
                await PlayOnce(slot, m, down, stop);
                down.ReleaseAll();
                if (run.Mode == RepeatMode.Once) break;
                int pause = Math.Max(10, m.RepeatDelayMs);
                await Task.Delay(first && run.Pad && run.Mode == RepeatMode.WhileHeld ? Math.Max(FirstPause, pause) : pause, end.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Failed?.Invoke(slot, e.Message); }
        finally { down.ReleaseAll(); }
    }

    /// <summary>The keys (InputKey) and mouse buttons (MouseButton) that a macro has down now.</summary>
    sealed class Held(IInputSender sender)
    {
        readonly List<object> _down = [];

        void Send(object what, bool down)
        {
            if (what is InputKey k) sender.Key(k, down);
            else sender.Mouse((MouseButton)what, down);
        }

        public void Down(object what)
        {
            Send(what, true);
            if (!_down.Contains(what)) _down.Add(what);
        }

        public void Up(object what)
        {
            Send(what, false);
            _down.Remove(what);
        }

        public async Task Hold(object what, int ms, CancellationToken stop)
        {
            Down(what);
            await Task.Delay(ms, stop);
            Up(what);
        }

        public void ReleaseAll()
        {
            for (int i = _down.Count - 1; i >= 0; i--) Send(_down[i], false);
            _down.Clear();
        }
    }

    /// <summary>Games poll the keyboard, so a key must stay down for a moment to be seen.</summary>
    const int Tap = 30;
    const int FirstPause = 350;

    /// <summary>With keep, keys and mouse buttons stay down instead of being let go by their own step.</summary>
    async Task PlayOnce(string slot, Macro m, Held held, CancellationToken stop, bool keep = false)
    {
        foreach (var s in m.Steps)
        {
            stop.ThrowIfCancellationRequested();
            var key = InputKeys.Find(s.Key);
            var button = s.Button ?? MouseButton.Left;
            int ms = Math.Clamp(s.Ms ?? 0, 0, 3_600_000);
            switch (s.Kind)
            {
                case StepKind.KeyPress when key != null && keep: held.Down(key); break;
                case StepKind.Click when keep: held.Down(button); break;
                case StepKind.KeyPress when key != null: await held.Hold(key, Tap, stop); break;
                case StepKind.KeyDown when key != null && ms > 0: await held.Hold(key, ms, stop); break;
                case StepKind.KeyDown when key != null: held.Down(key); break;
                case StepKind.KeyUp when key != null: held.Up(key); break;
                case StepKind.Click: await held.Hold(button, Tap, stop); break;
                case StepKind.MouseDown when ms > 0: await held.Hold(button, ms, stop); break;
                case StepKind.MouseDown: held.Down(button); break;
                case StepKind.MouseUp: held.Up(button); break;
                case StepKind.MouseMove: sender.MoveMouse(s.X ?? 0, s.Y ?? 0); break;
                case StepKind.Shortcut:
                    var keys = (s.Shortcut ?? []).Select(InputKeys.Find).OfType<InputKey>().ToList();
                    foreach (var k in keys) held.Down(k);
                    if (keep) break;
                    await Task.Delay(Tap, stop);
                    foreach (var k in Enumerable.Reverse(keys)) held.Up(k);
                    break;
                case StepKind.Text when ms > 0:
                    foreach (var letter in (s.Text ?? "").ReplaceLineEndings("\n").EnumerateRunes())
                    {
                        sender.Text(letter.ToString());
                        await Task.Delay(ms, stop);
                    }
                    break;
                case StepKind.Text: sender.Text(s.Text ?? ""); break;
                case StepKind.Wait: await Task.Delay(ms + Random.Shared.Next(Math.Clamp(s.RandomMs ?? 0, 0, 3_600_000) + 1), stop); break;
                case StepKind.Launch: sender.Launch(s.Target ?? "", s.Arguments ?? ""); break;
                case StepKind.Url: sender.Launch(WebAddress(s.Target ?? ""), ""); break;
                case StepKind.Focus: sender.Focus(s.Target ?? "", s.Title ?? ""); break;
                case StepKind.Media: sender.Media(s.Media ?? MediaAction.PlayPause); break;
                case StepKind.Scroll: sender.Scroll(120 * Math.Clamp(s.Y ?? 1, -100, 100), 0); break;
                case StepKind.Sound when !string.IsNullOrWhiteSpace(s.Target): Sounds?.Play(s.Target, Math.Clamp(s.Volume ?? 100, 0, 100)); break;
                case StepKind.StopSounds: Sounds?.Stop(); break;
                case StepKind.PadColor: Pads?.Recolor(slot, s.Color, s.Effect ?? PadEffect.Steady); break;
                case StepKind.PadPage when s.Page != null: Pads?.GoToPage(s.Page); break;
                case StepKind.PadStealth: Pads?.ToggleStealth(); break;
            }
        }
    }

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
    }
}
