using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The settings of a "Wait for sound" step: what is listened to, the sounds, and a monitor that helps to set their threshold.</summary>
sealed class SoundStepPanel : StackPanel
{
    const double Wide = 560, RowHeight = 30, LeastThreshold = 0.4;
    const string MonitorHint = "Press Listen and let the sound play. The blue curve shows how well it matches the chosen sound. Put the orange line under its highest peaks, but above everything else.";

    readonly AppModel _model;
    readonly MacroStep _step;
    readonly SoundSettings _hear;
    readonly SoundListener? _monitor;
    readonly ScoreView? _view;
    readonly ContentControl _source = new();
    readonly StackPanel _rows = new();
    readonly Button _record, _add, _play, _rename, _delete, _listen;
    readonly TextBlock _about = Ui.Hint("Record the sound while it plays, or add a sound file."), _heard = Ui.Hint(MonitorHint), _value = new() { Width = 34 };
    readonly Slider _threshold = new() { Minimum = LeastThreshold, Maximum = 1, Width = 300, SmallChange = 0.01, LargeChange = 0.05 };
    IReadOnlyList<string> _inputs = [], _outputs = [];
    SoundClip? _chosen;
    /// <summary>Ends the recording that is going on.</summary>
    CancellationTokenSource? _recording;
    bool _closed;

    public SoundStepPanel(AppModel model, MacroStep step)
    {
        (_model, _step, _hear, Spacing, Width) = (model, step, step.Hear ??= new(), 10, Wide);
        _chosen = _hear.Clips.FirstOrDefault();
        _monitor = model.MonitorOf(_hear);

        _record = Ui.Button("Record", () => _ = Record());
        _record.Classes.Add("accent");
        _add = Ui.Button("Add file", () => _ = AddFiles());
        _play = Ui.Button("Play", Play);
        _rename = new Button { Content = "Rename" };
        _rename.Click += (_, _) => { if (_chosen is { } c) Ui.AskName(_rename, c.Name, name => { c.Name = name; Changed(); }); };
        _delete = Ui.Button("Delete", Delete);
        var list = new Border { Background = Ui.Well, CornerRadius = new(6), Padding = new(4), Child = new ScrollViewer { Content = _rows, Height = 4 * RowHeight } };

        AutomationProperties.SetName(_threshold, "Threshold Level");
        ToolTip.SetTip(_threshold, "Higher needs a more exact match. Lower reacts more easily.");
        _threshold.ValueChanged += (_, e) =>
        {
            if (_chosen is not { } c || Math.Round(e.NewValue, 2) is var v && v == c.Threshold) return;
            c.Threshold = v;
            _value.Text = VoiceListener.Score(v);
            Follow();
        };
        _listen = Ui.Button("Listen", () => _monitor?.Toggle());
        (_listen.MinWidth, _listen.HorizontalContentAlignment) = (80, HorizontalAlignment.Center);
        Children.AddRange([_source, new TextBlock { Text = "Sounds to wait for" }, list, Ui.Wrap(_record, _add, _play, _rename, _delete), _about,
            Ui.Row(new TextBlock { Text = "Threshold Level" }, _threshold, _value, _listen)]);
        if (_monitor != null)
        {
            _view = new ScoreView(_monitor) { Height = 130 };
            _view.ThresholdPicked += v => _threshold.Value = Math.Clamp(v, LeastThreshold, 1);
            _monitor.StateChanged += () => Dispatcher.UIThread.Post(ShowMonitor);
            _monitor.Hit += id => Dispatcher.UIThread.Post(() => { if (_hear.Clips.FirstOrDefault(c => c.Id == id) is { } c) _heard.Text = $"{DateTime.Now:HH:mm:ss}  Heard \"{c.Name}\""; });
            _monitor.Noted += (kind, text) => Dispatcher.UIThread.Post(() => { if (kind == NoteKind.Warning) _heard.Text = text; });
            Children.Add(_view);
        }
        Children.Add(_heard);
        ShowSource();
        Changed();
        ShowMonitor();
        AttachedToVisualTree += (_, _) => _ = FindDevices();
        // The window of the step has closed.
        DetachedFromVisualTree += (_, _) =>
        {
            _closed = true;
            _recording?.Cancel();
            // Ending waits for the device, so not on the window's thread.
            if (_monitor != null) Task.Run(_monitor.Dispose);
        };
    }

    // --- the devices -------------------------------------------------------------------

    async Task FindDevices()
    {
        try { (_inputs, _outputs) = await AudioSettings.Find(); }
        catch (Exception e) { _about.Text = $"The sound devices could not be read: {e.Message}"; }
        ShowSource();
    }

    void ShowSource()
    {
        var (lines, hint) = AudioSettings.Source(_hear, _inputs, _outputs, Follow, ShowSource, Ui.Button("Refresh", () => _ = FindDevices()), "be taken for it");
        var output = AudioSettings.StepOutput(_outputs, _step.Output, v => _step.Output = v);
        ToolTip.SetTip(output, "Where you hear the sounds of the list when you press Play here. The macro does not play them.");
        _source.Content = Ui.Column(AudioSettings.Form([.. lines, ("Play sounds on", output, null)]), Ui.Hint(hint));
    }

    // --- the sounds --------------------------------------------------------------------

    /// <summary>The sounds or the chosen one changed.</summary>
    void Changed()
    {
        _rows.Children.Clear();
        foreach (var c in _hear.Clips)
        {
            var row = new Border
            {
                Height = RowHeight, CornerRadius = new(5), Padding = new(8, 0), Background = c == _chosen ? Ui.Chosen : Brushes.Transparent,
                Child = new TextBlock { Text = c.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }
            };
            row.PointerPressed += (_, _) =>
            {
                if (c == _chosen) return;
                _chosen = c;
                Changed();
            };
            _rows.Children.Add(row);
        }
        if (_hear.Clips.Count == 0) _rows.Children.Add(new Border { Padding = new(8), Child = Ui.Hint("No sounds yet. Record one, or add a sound file. One of the sounds is enough for the macro to go on.") });
        foreach (var b in new Control[] { _play, _rename, _delete, _threshold }) b.IsEnabled = _chosen != null;
        _threshold.Value = _chosen?.Threshold ?? new SoundClip().Threshold;
        _value.Text = _chosen is { } now ? VoiceListener.Score(now.Threshold) : "";
        Follow();
    }

    /// <summary>The monitor takes up what was changed, also while it listens.</summary>
    void Follow()
    {
        _monitor?.SetUp(_hear.ToTest());
        _view?.Follow(_chosen, _hear.Clips);
    }

    void Add(string file, string name)
    {
        _hear.Clips.Add(_chosen = new() { Id = Macro.NewId(), File = file, Name = name });
        Changed();
    }

    void Delete()
    {
        if (_chosen is not { } c) return;
        int at = _hear.Clips.IndexOf(c);
        _hear.Clips.RemoveAt(at);
        _chosen = _hear.Clips.Count > 0 ? _hear.Clips[Math.Min(at, _hear.Clips.Count - 1)] : null;
        Changed();
    }

    void Play()
    {
        if (_chosen is not { } c) return;
        try { _model.PlayRecording(c, _step.Output); }
        catch (Exception e) { _about.Text = $"The sound can't be played: {e.Message}"; }
    }

    async Task Record()
    {
        if (_recording != null)
        {
            _recording.Cancel();
            return;
        }
        if (_model.Hearing is not { } hearing) return;
        using var finish = _recording = new();
        (_record.Content, _add.IsEnabled) = ("Stop", false);
        _about.Text = $"Recording what is listened to. Let the sound play, and press Stop. It ends by itself after {SoundWaiter.LongestRecording} seconds.";
        string said;
        try
        {
            var sound = await hearing.Record(_hear.ToSource(), finish.Token);
            if (_closed) return;
            string file = await Task.Run(() => _model.SaveStepSound(sound));
            int n = 1;
            while (_hear.Clips.Any(c => c.Name == $"Sound {n}")) n++;
            Add(file, $"Sound {n}");
            said = $"The loudest sound of the recording was kept, at most {SoundClips.LongestSaved:0} seconds. Press Play to check it.";
        }
        catch (Exception e) { said = $"Nothing was recorded: {e.Message}"; }
        finally
        {
            _recording = null;
            (_record.Content, _add.IsEnabled) = ("Record", true);
        }
        _about.Text = said;
    }

    async Task AddFiles()
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new() { Title = "Choose sounds", AllowMultiple = true, FileTypeFilter = [new("Sounds") { Patterns = ["*.wav", "*.mp3", "*.flac", "*.ogg", "*.m4a", "*.wma"] }] });
        foreach (string path in files.Select(f => f.TryGetLocalPath()).OfType<string>())
            try { Add(await Task.Run(() => _model.SaveStepSound(Sounds.Decode(path))), Path.GetFileNameWithoutExtension(path)); }
            catch (Exception e)
            {
                Log.Write($"Sound not added: {e}");
                _about.Text = $"{Path.GetFileName(path)} could not be added: {e.Message}";
            }
    }

    // --- the monitor -------------------------------------------------------------------

    void ShowMonitor()
    {
        var state = _monitor?.State ?? ListenState.Off;
        _listen.Content = state == ListenState.Off ? "Listen" : "Stop";
        _listen.IsEnabled = _monitor != null && state != ListenState.Stopping;
        if (state == ListenState.On) _heard.Text = MonitorHint;
    }
}
