using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App.Videos;

/// <summary>What of the screen is recorded, and how.</summary>
public sealed class RecordScreenWindow : Dialog
{
    const int All = 0, OneWindow = -1, Drawn = -2;
    static int _chosen = 1;

    readonly AppModel _model;
    readonly ScreenRecorder _recorder;
    readonly IReadOnlyList<OpenWindow> _windows;
    readonly IReadOnlyList<Area> _screens;
    readonly StackPanel _which = new();
    nint _window;

    /// <summary>The person draws the area after this.</summary>
    public bool Draws => _chosen == Drawn;
    /// <summary>The chosen window comes to the front first.</summary>
    public nint Window => _chosen == OneWindow ? _window : 0;
    internal ScreenPlace Place => _chosen == OneWindow ? _recorder.WindowPlace(_window) : _recorder.Screen(_chosen);

    public RecordScreenWindow(AppModel model, ScreenRecorder recorder) : base("Record the screen", true, "Start recording")
    {
        (_model, _recorder, _windows, _screens) = (model, recorder, recorder.Eyes.Windows(), recorder.Eyes.Screens());
        var s = model.Config.ScreenRecording;
        if (_chosen > _screens.Count || _chosen == OneWindow && _windows.Count == 0 || _chosen == All && _screens.Count < 2) _chosen = 1;
        _window = _windows.FirstOrDefault()?.Handle ?? 0;
        List<(string, int)> places = [.. _screens.Select((a, i) => ($"{(_screens.Count == 1 ? "The whole screen" : $"Screen {i + 1}")} ({a.Width} × {a.Height})", i + 1))];
        if (_screens.Count > 1) places.Add(("All screens", All));
        if (_windows.Count > 0) places.Add(("One window", OneWindow));
        places.Add(("An area that I draw", Drawn));
        var what = Named(Ui.Choice(places, _chosen, v => { _chosen = v; ShowWhich(); }), "Record");
        ShowWhich();

        CheckBox Tick(string text, bool on, Action<bool> set)
        {
            var box = new CheckBox { Content = text, IsChecked = on };
            box.IsCheckedChanged += (_, _) => { set(box.IsChecked == true); model.Touch(); };
            return box;
        }
        var device = new ContentControl { IsVisible = s.Microphone, Margin = new Thickness(28, 0, 0, 0) };
        void Devices(IReadOnlyList<string> found)
        {
            var box = AudioSettings.StepMicrophone(found, s.MicrophoneName, v => { s.MicrophoneName = v ?? ""; model.Touch(); });
            device.Content = box;
        }
        Devices([]);
        _ = Load();
        async Task Load()
        {
            try { Devices((await AudioSettings.Find()).Inputs); }
            catch (Exception e) { Log.Write($"The sound devices could not be read: {e.Message}"); }
        }
        var size = Named(Ui.Choice([("As on the screen", 0), ("1440p at most", 1440), ("1080p at most", 1080), ("720p at most", 720)], s.Height, v => { s.Height = v; model.Touch(); }), "Size of the picture");
        var fps = Named(Ui.Choice([("30 in a second", 30), ("60 in a second", 60), ("15 in a second", 15)], s.Fps, v => { s.Fps = v; model.Touch(); }), "Pictures");
        var folder = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Width = 330 };
        void ShowFolder() => ToolTip.SetTip(folder, folder.Text = s.Folder ?? Paths.Videos);
        ShowFolder();
        var choose = Ui.Button("Choose", async () =>
        {
            if (await StorageProvider.OpenFolderPickerAsync(new() { Title = "Choose a folder for the recordings" }) is not [var f, ..] || f.TryGetLocalPath() is not { } path) return;
            s.Folder = path;
            model.Touch();
            ShowFolder();
        });
        var hint = Ui.Hint("A small bar with Pause and Stop comes to the corner of the screen. It does not show in the video. After Stop the video opens here. The recording stays on this computer.");
        hint.MaxWidth = 420;
        SetBody(Ui.Column(
            Ui.Field("Record", what), _which,
            Tick("The sound of the computer", s.ComputerSound, v => s.ComputerSound = v),
            Tick("The microphone", s.Microphone, v => device.IsVisible = s.Microphone = v), device,
            Ui.Row(Ui.Field("Size of the picture", size), Ui.Field("Pictures", fps)),
            Tick("Show the mouse", s.Cursor, v => s.Cursor = v),
            Tick("Use the graphics card", s.Hardware, v => s.Hardware = v),
            Ui.Field("Save in this folder", Ui.Row(folder, choose)), hint));
    }

    static ComboBox Named(ComboBox box, string name)
    {
        AutomationProperties.SetName(box, name);
        return box;
    }

    void ShowWhich()
    {
        _which.Children.Clear();
        if (_chosen != OneWindow) return;
        var box = Named(Ui.Choice([.. _windows.Select(w => (w.Title.Length > 60 ? w.Title[..60] + "…" : w.Title, w.Handle))], _window, v => _window = v), "Window");
        box.Width = 420;
        _which.Children.AddRange([box, Ui.Hint("The recording follows the window. What is on top of it shows too.")]);
    }
}

/// <summary>A small bar in the corner of the screen while it is recorded, with Pause and Stop. It is not in the video.</summary>
sealed class ScreenBar : Window
{
    readonly TextBlock _time = new() { FontFeatures = [FontFeature.Parse("tnum")], FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, MinWidth = 64 };

    /// <summary>Opens and closes the bar as recordings start and end.</summary>
    public static void Watch(ScreenRecorder? recorder, Action<ScreenBar>? shown = null)
    {
        if (recorder == null) return;
        ScreenBar? open = null;
        var ui = Dispatcher.UIThread;
        recorder.Started += take => ui.Post(() =>
        {
            open?.Close();
            if (recorder.Now != take) return;
            open = new ScreenBar(recorder, take);
            open.Show();
            shown?.Invoke(open);
        });
        recorder.Ended += _ => ui.Post(() =>
        {
            open?.Close();
            open = null;
        });
    }

    ScreenBar(ScreenRecorder recorder, ScreenTake take)
    {
        Title = "VideoMacro: recording the screen";
        SystemDecorations = SystemDecorations.None;
        (Topmost, ShowActivated, ShowInTaskbar, CanResize, SizeToContent, WindowStartupLocation) = (true, false, false, false, SizeToContent.WidthAndHeight, WindowStartupLocation.Manual);
        Background = Ui.Panel;
        // A click on Pause must not take the keyboard from a game.
        const uint noActivate = 0x08000000, toolWindow = 0x80;
        if (OperatingSystem.IsWindows()) Win32Properties.AddWindowStylesCallback(this, (style, extended) => (style, extended | noActivate | toolWindow));
        var dot = new Ellipse { Width = 12, Height = 12, Fill = new SolidColorBrush(Color.Parse("#F05D5E")), VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = $"Recording {take.Place.Name}", MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var pause = new BarButton { MinWidth = 104 };
        AutomationProperties.SetName(pause, "Pause the screen recording");
        pause.Click += (_, _) => recorder.SetPaused(take, !take.Paused);
        var stop = new BarButton();
        AutomationProperties.SetName(stop, "Stop the screen recording");
        stop.ShowStop(null);
        stop.Click += (_, _) => { stop.IsEnabled = false; _ = recorder.End(take); };
        void Look()
        {
            _time.Text = TimeSpan.FromSeconds(take.Seconds).ToString(take.Seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss");
            pause.ShowPause(take.Paused, null);
            dot.Opacity = take.Paused ? 0.35 : 1;
        }
        Look();
        Content = new Border { BorderBrush = Ui.Muted, BorderThickness = new Thickness(1), Padding = new Thickness(14, 8), Child = Ui.Row(dot, _time, name, pause, stop) };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += (_, _) => Look();
        Opened += (_, _) =>
        {
            if (OperatingSystem.IsWindows() && TryGetPlatformHandle()?.Handle is { } handle) Windows.HideFromScreenReading(handle, true);
            if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is { } screen)
                Position = new(screen.WorkingArea.X + 8, screen.WorkingArea.Bottom - (int)Math.Ceiling(Bounds.Height * screen.Scaling) - 8);
            timer.Start();
        };
        Closed += (_, _) => timer.Stop();
        PointerPressed += (_, e) => BeginMoveDrag(e);
    }
}

/// <summary>Recording the screen from VideoMacro.</summary>
public sealed partial class VideoPart
{
    async Task AskScreen()
    {
        if (_model.ScreenRecorder is not { } recorder)
        {
            Tell("The screen can't be recorded here.", true);
            return;
        }
        if (recorder.Now is { } now)
        {
            Tell($"{now.Place.Name} is being recorded already. The small bar in the corner of the screen has Stop.".FirstBig(), true);
            return;
        }
        var ask = new RecordScreenWindow(_model, recorder);
        if (!await Ask(ask)) return;
        Stop();
        var top = TopLevel.GetTopLevel(this) as Window;
        try
        {
            Area? drawn = null;
            if (ask.Draws && (drawn = (await ScreenPick.Area(this, _model))?.Area) == null)
            {
                Tell("No area was drawn, so nothing is recorded.");
                return;
            }
            // VideoMacro is out of the way, and comes back after the recording.
            if (top != null) top.WindowState = WindowState.Minimized;
            if (ask.Window != 0) Windows.Show(ask.Window);
            await Task.Delay(ScreenPick.Settle);
            await recorder.Start(drawn is { } a ? new("an area", a) : ask.Place, null, this, true, false);
        }
        catch (Exception e)
        {
            Log.Write($"The screen could not be recorded: {e}");
            if (top != null) PartWindow.BringForward(top);
            Tell($"The screen could not be recorded: {e.Message}", true);
        }
    }

    /// <summary>A recording opens on a tab of its own, or on the one that is empty.</summary>
    public async Task OpenRecording(string file, string? note)
    {
        if (Doc is not { IsEmpty: true }) AddTab(new(), System.IO.Path.GetFileNameWithoutExtension(file));
        await Add([file]);
        if (Told.Length == 0) Tell(note ?? $"The recording is in {file}", note != null);
    }
}

static class Texts
{
    public static string FirstBig(this string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
