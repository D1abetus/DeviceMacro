using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;

namespace DeviceMacro.App;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"Crash: {e.ExceptionObject}");
        // Claude Code starts these often, so they come before everything else.
        if (args is [DeviceMacro.Core.ClaudeHook.Ask or DeviceMacro.Core.ClaudeHook.Status])
        {
            using var asked = Console.OpenStandardInput();
            using var answer = Console.OpenStandardOutput();
            DeviceMacro.Core.ClaudeHook.Run(args[0], asked, answer);
            return 0;
        }
        if (CompiledMacro.Find() is { } compiled) return compiled.Run(args);
        if (args is ["--check-compile", var made, var from, var to]) return CompiledMacro.Check(made, from, to);
        if (args is ["--check", var sound]) return Check(sound);
        if (args is ["--check-overlay"])
        {
            App.Checking = true;
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
        }
        using var single = new Mutex(true, @"Local\DeviceMacro.Running", out bool first);
        EventWaitHandle? show = null, quit = null;
        if (OperatingSystem.IsWindows())
        {
            show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DeviceMacro.Show");
            if (!first && args.Contains("--restarted"))
            {
                // The version that started this one is still closing.
                try { first = single.WaitOne(TimeSpan.FromSeconds(15)); }
                catch (AbandonedMutexException) { first = true; }
            }
            if (!first)
            {
                show.Set();
                return 0;
            }
        }
        // The installer and the uninstaller set this one.
        if (OperatingSystem.IsWindows()) quit = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DeviceMacro.Quit");
        App.ShowRequested = show;
        App.QuitRequested = quit;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    /// <summary>Used when a version is built: tries the MIDI and sound functions of Windows and the speech library from the finished program.</summary>
    static int Check(string sound)
    {
        try
        {
            Log.Write($"Check: MIDI in {WinMidi.Inputs().Count}, out {WinMidi.Outputs().Count}");
            Log.Write($"Check: sound outputs {Sounds.Outputs().Count}, inputs {Sounds.Inputs().Count}");
            Log.Write($"Check: samples {Sounds.Measure(sound)}");
            string made = Path.Combine(Path.GetTempPath(), $"devicemacro-check-{Environment.ProcessId}.wav");
            DeviceMacro.Core.Wav.Write(made, new float[DeviceMacro.Core.ClipRecorder.Rate], DeviceMacro.Core.ClipRecorder.Rate);
            SoundFiles.ToMp3(made, Path.ChangeExtension(made, ".mp3"));
            Log.Write($"Check: MP3 made with {Sounds.Measure(Path.ChangeExtension(made, ".mp3"))} samples, {new FileInfo(Path.ChangeExtension(made, ".mp3")).Length} bytes");
            File.Delete(made);
            File.Delete(Path.ChangeExtension(made, ".mp3"));
            foreach (var format in SoundFiles.Formats)
            {
                string file = Path.Combine(Path.GetTempPath(), $"devicemacro-check-{Environment.ProcessId}.{format}");
                SoundFiles.Save(new([new float[44100], new float[44100]], 44100), file);
                Log.Write($"Check: {format} made with {SoundFiles.Load(file).Seconds:0.00} seconds");
                File.Delete(file);
            }
            Log.Write("Check: sound formats work");
            Log.Write($"Check: video works, {Videos.VideoExport.Check(sound)}");
            using (var cutter = new DeviceMacro.Core.SpeechCutter()) cutter.Push(new float[DeviceMacro.Core.SpeechCutter.Block]);
            foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules)
                if (m.ModuleName.ToLowerInvariant() is "onnxruntime.dll" or "msvcp140.dll" or "msvcp140_1.dll" or "vcruntime140.dll" or "vcruntime140_1.dll") Log.Write($"Check: loaded {m.FileName}");
            Log.Write("Check: speech library works");
            var speaker = new WindowsSpeaker();
            var voices = speaker.Voices();
            Log.Write($"Check: voices {string.Join(", ", voices)}");
            foreach (string? voice in voices.Take(1).Select(v => v.Name).Prepend(null).Take(voices.Count + 1))
            {
                if (voices.Count == 0) break;
                speaker.Make("Yes or no? Åäö.", voice, made, default).Wait();
                Log.Write($"Check: {voice ?? "the voice of Windows"} spoke {Sounds.Measure(made)} samples");
                if (Sounds.Measure(made) < 8000) throw new InvalidOperationException("The voice said nothing");
                File.Delete(made);
            }
            DeviceMacro.Core.CodeReader.Read(new(8, 8, new byte[8 * 8 * 4]));
            Log.Write("Check: barcode library works");
            string secrets = Path.Combine(Path.GetTempPath(), $"devicemacro-check-{Environment.ProcessId}.dat");
            Secrets.Store(secrets).Change(s => s.ObsPassword = "check");
            if (Secrets.Store(secrets).Get().ObsPassword != "check" || System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(secrets)).Contains("check")) throw new InvalidOperationException("The passwords were not kept safely");
            File.Delete(secrets);
            if (new System.Text.Json.Nodes.JsonObject { ["a"] = 1, ["b"] = true, ["c"] = new System.Text.Json.Nodes.JsonArray("d") }.ToJsonString() != """{"a":1,"b":true,"c":["d"]}""") throw new InvalidOperationException("Messages can't be written");
            // Tries the connection too, because the finished program has only the parts of .NET that it needs.
            using (var links = new DeviceMacro.Core.ObsLink(Secrets.Store(secrets)))
                try { links.Try().Wait(); }
                catch (AggregateException e) when (e.InnerException is InvalidOperationException) { Log.Write($"Check: OBS says {e.InnerException.Message}"); }
            // The library must load from the finished program, also where the driver is missing.
            try
            {
                using var pad = VigemGamepad.Open(DeviceMacro.Core.GamepadLook.PlayStation);
                Log.Write("Check: game controller works");
            }
            catch (InvalidOperationException e) when (e.InnerException?.GetType().Name == "VigemBusNotFoundException") { Log.Write("Check: game controller has no driver"); }
            var desk = new WindowsDesktop();
            var seen = desk.Look(new DeviceMacro.Core.Area(desk.Screens().X, desk.Screens().Y, 120, 80));
            if (seen.Find(seen.Cut(new(20, 10, 60, 40))) == null) throw new InvalidOperationException("A part of the screen was not found on the screen");
            var reading = System.Diagnostics.Stopwatch.StartNew();
            var text = desk.ReadText(desk.Screens());
            Log.Write($"Check: read {text.Sum(l => l.Count)} words from {desk.Screens().Width} x {desk.Screens().Height} pixels in {reading.ElapsedMilliseconds} ms");
            string kept = desk.ClipboardText();
            uint copies = desk.ClipboardChanges();
            desk.SetClipboard("Åäö check");
            if (desk.ClipboardChanges() == copies) throw new InvalidOperationException("Windows did not tell that the clipboard changed");
            if (desk.ClipboardText() != "Åäö check") throw new InvalidOperationException("The clipboard did not keep its text");
            desk.SetClipboard(kept.Length > 0 ? kept : null);
            string gone = Path.Combine(Path.GetTempPath(), $"devicemacro-check-{Environment.ProcessId}.txt");
            File.WriteAllText(gone, "");
            desk.Recycle(gone);
            if (File.Exists(gone)) throw new InvalidOperationException("A file did not go to the Recycle Bin");
            using (var hooks = new InputHooks())
            {
                int keys = 0, moves = 0;
                using (hooks.Watch(true, true, e => { if (e.Ours && e.Key == "F24") keys++; if (e.Ours && e.Kind == DeviceMacro.Core.SeenKind.Move) moves++; return e.Key == "F24"; }))
                {
                    Thread.Sleep(200);
                    var send = new WindowsInput();
                    send.Key(DeviceMacro.Core.InputKeys.Find("F24")!, true);
                    send.Key(DeviceMacro.Core.InputKeys.Find("F24")!, false);
                    send.MoveMouse(50, 50);
                    Thread.Sleep(300);
                }
                Log.Write($"Check: hooks saw {keys} key events and {moves} moves");
                var nameless = new NamelessButtons();
                using (nameless.Watch(0, "", () => { }))
                {
                    new WindowsInput().MoveMouse(60, 60);
                    Thread.Sleep(300);
                }
                if (nameless.Heard == 0) throw new InvalidOperationException("The mouse was not heard through raw input");
                int before = nameless.Heard;
                new WindowsInput().MoveMouse(70, 70);
                Thread.Sleep(300);
                if (nameless.Heard != before) throw new InvalidOperationException("Raw input did not end");
                Log.Write($"Check: raw input saw {before} mouse events");
            }
            Log.Write($"Check: program in front {desk.ProgramInFront()?.Program ?? "none"}");
            Log.Write("Check: screen, clipboard and files work");
            if (Windows.List() is [var w, ..])
                try
                {
                    using var one = new AudioFinder().Open(new("", true, w.Program, w.Title), 48000);
                    one.Read(new float[4800], default);
                    Log.Write($"Check: sound of one window works, {w.Program}");
                    string clips = Path.Combine(Path.GetTempPath(), $"devicemacro-check-{Environment.ProcessId}");
                    using (var recorder = new DeviceMacro.Core.ClipRecorder(new AudioFinder(), () => new(new("", true, w.Program, w.Title), clips)))
                    {
                        recorder.Do(DeviceMacro.Core.Turn.On).Wait();
                        Thread.Sleep(500);
                        recorder.Do(DeviceMacro.Core.Turn.Off).Wait();
                    }
                    Log.Write($"Check: recorded a clip with {Sounds.Measure(Directory.GetFiles(clips).Single())} samples");
                    Directory.Delete(clips, true);
                }
                catch (Exception e) { Log.Write($"Check: sound of one window: {e}"); }
            return 0;
        }
        catch (Exception e)
        {
            Log.Write($"Check failed: {e}");
            return 1;
        }
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont();
}

public sealed class App : Application
{
    public static EventWaitHandle? ShowRequested, QuitRequested;
    /// <summary>Only the mouse path is tried, and then the program ends.</summary>
    public static bool Checking;
    /// <summary>This program is a macro that was compiled, and only plays it.</summary>
    internal static CompiledMacro? Compiled;
    AppModel? _model;
    MainWindow? _window;

    public override void Initialize()
    {
        RequestedThemeVariant = Themes.VariantOf(Themes.Now);
        Styles.Add(Themes.Styles(Themes.Now));
        var uri = new Uri("avares://Avalonia.Controls.ColorPicker/Themes/Fluent/Fluent.xaml");
        Styles.Add(new StyleInclude(uri) { Source = uri });
        TextZoom.AddTo(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (Compiled != null && ApplicationLifetime is IClassicDesktopStyleApplicationLifetime alone)
        {
            alone.Exit += (_, _) => Compiled.Dispose();
            Dispatcher.UIThread.Post(() => _ = Compiled.Play(alone.Shutdown));
        }
        else if (Checking && ApplicationLifetime is IClassicDesktopStyleApplicationLifetime check)
        {
            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    await MousePathOverlay.Check();
                    await PadWindow.Check();
                    check.Shutdown();
                }
                catch (Exception e)
                {
                    Log.Write($"Check failed: {e}");
                    check.Shutdown(1);
                }
            });
        }
        else if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            WindowsClock.Use();
            _model = new AppModel(new HidKeyboardFinder(), new WindowsInput(), CreateUpdater(), new HidMouseFinder(), new MidiLaunchpadFinder(), new Sounds(),
                new AudioFinder(), new DeviceMacro.Core.SpeechModel(Updater.CreateHttp(), Paths.SpeechModel, Paths.OldSpeechModel),
                new WindowsDesktop { Objects = new DeviceMacro.Core.ObjectFinder(Updater.CreateHttp(), Paths.ObjectModel) }, OperatingSystem.IsWindows() ? new InputHooks() : null, new HidMxFinder(), new HidDeckFinder(), new HidHeadsetFinder(), new HidLogiKeysFinder(), new HidPowerplayFinder(), new HidMarathonFinder(), new HidG27Finder(), new HidSideWinderFinder(), new HidOldK95Finder(), new HidScimitarFinder(),
                new DeviceMacro.Core.VocalSplitter(Updater.CreateHttp(), Paths.VocalModel), new HidNagaFinder(), new HidKeyMouseFinder(), controller: new ControllerFinder(), stick: new HidStickFinder(), panel: new HidPanelFinder(), nameless: OperatingSystem.IsWindows() ? new NamelessButtons() : null,
                bragi: new HidBragiFinder(), blackWidow: new HidBlackWidowFinder(), via: new HidViaFinder(), speaker: new WindowsSpeaker(), events: OperatingSystem.IsWindows() ? new WindowsEvents() : null, songs: OperatingSystem.IsWindows() ? new WindowsSongs() : null) { DeviceCheck = new HidDeviceCheck(), Backgrounds = new DeviceMacro.Core.BackgroundRemover(Updater.CreateHttp(), Paths.BackgroundModel) };
            Motion.Begin();
            _window = new MainWindow(_model);
            FollowWindows.Watch(_model.Config);
            BatteryWindow.Watch(_model);
            ChangeBubble.Watch(_model, () => _window.Pages, () => desktop.Windows.Any(w => w is { IsActive: true, IsVisible: true }));
            if (_model.DeviceCheck is { } plugged)
                NewDeviceWindow.Watch(_model, plugged, () =>
                {
                    PartWindow.BringForward(_window);
                    _window.Open("DeviceMacro");
                });
            PlayingBar.Watch(_model);
            _model.Pads.Watch();
            MousePathOverlay.Watch(_model);
            Videos.ScreenBar.Watch(_model.ScreenRecorder);
            _window.Closing += (_, e) =>
            {
                if (e.CloseReason is WindowCloseReason.OSShutdown or WindowCloseReason.ApplicationShutdown) return;
                // Macros and lights need the app running, so the X button only hides the window.
                e.Cancel = true;
                _window.Hide();
            };
            _window.RestartRequested += () =>
            {
                _model.Updater!.StartNewVersion();
                desktop.Shutdown();
            };
            _model.RestartNeeded += () => _window.IfWorkSaved(() =>
            {
                try
                {
                    Updater.Start(Environment.ProcessPath!, AppModel.RestoredArgument);
                    desktop.Shutdown();
                }
                catch (System.ComponentModel.Win32Exception e) { _model.Say($"The backup is in place, but DeviceMacro could not start again: {e.Message}. Quit it from its icon by the clock, and open it again."); }
            });
            desktop.Exit += (_, _) => _model.Dispose();

            var icon = new WindowIcon(AssetLoader.Open(new Uri("avares://DeviceMacro/icon.ico")));
            _window.Icon = icon;
            var menu = new TrayMenu(_model, ShowPart, () => _window.IfWorkSaved(() => desktop.Shutdown()));
            var tray = new TrayIcon { Icon = icon, ToolTipText = "DeviceMacro", Menu = menu.Menu };
            tray.Clicked += (_, _) => ShowWindow();
            TrayIcon.SetIcons(this, [tray]);

            if (ShowRequested is { } request)
                new Thread(() => { while (true) { request.WaitOne(); Dispatcher.UIThread.Post(ShowWindow); } }) { IsBackground = true }.Start();
            if (QuitRequested is { } quitRequest)
                new Thread(() => { quitRequest.WaitOne(); Dispatcher.UIThread.Post(() => desktop.Shutdown()); }) { IsBackground = true }.Start();
            InstalledApp.ShowVersion(Updater.CurrentVersion);

            if (!(desktop.Args ?? []).Contains("--hidden")) ShowWindow();
            if ((desktop.Args ?? []).Contains(AppModel.RestoredArgument)) _model.SayRestored();
            _model.Start();
            _ = _model.TakeCare();
            // Only when Windows opened the app, not when the person did or after an update.
            if ((desktop.Args ?? []).Contains(WindowsStartup.Mark)) _ = _model.PlayStartMacro();
            if (!_window.IsVisible) _ = _model.CheckForUpdateByItself();
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Only the published program updates itself, not a build that runs from source.</summary>
    static Updater? CreateUpdater() => Updater.FinishedProgram is { } exe ? new Updater(Updater.CreateHttp(), exe, Updater.CurrentVersion) : null;

    void ShowPart(string? part)
    {
        ShowWindow();
        if (part != null) _window?.Open(part);
    }

    void ShowWindow()
    {
        if (_window == null) return;
        // Each time the window opens, not when it only comes to the front.
        if (!_window.IsVisible) _ = _model!.CheckForUpdateByItself();
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        if (_model!.Config.GuideDone == false) _window.ShowGuide();
    }
}
