using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>ClipMacro: records, edits and converts sound clips.</summary>
public sealed class ClipPart : AppPart
{
    /// <summary>What is open. File is null until it has one, and Saved tells whether the file has all the edits.</summary>
    sealed record Doc(SoundData Sound, SoundPeaks Peaks, string Name, string? File, bool Saved);

    /// <summary>Edits that can be undone keep the old sound in memory, so there is a limit.</summary>
    const long UndoBytes = 600_000_000;

    readonly AppModel _model;
    readonly WaveView _view = new();
    readonly ScrollBar _scroll = new() { Orientation = Orientation.Horizontal, AllowAutoHide = false, Minimum = 0 };
    readonly ContentControl _source = new();
    readonly TextBlock _name = new() { FontSize = 16, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, _about = Ui.Hint(""), _place = Ui.Hint("");
    readonly SelectableTextBlock _tell = new() { TextWrapping = TextWrapping.Wrap };
    readonly Button _record = new() { MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center }, _open, _play, _playPart, _undo, _redo, _save, _macro, _convert, _noise, _equalizer, _paste, _all;
    readonly Button[] _needSound, _needSelection;
    readonly ComboBox _format;
    readonly NumericUpDown _volume;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    readonly List<Doc> _past = [], _future = [];
    readonly List<float> _levels = [];
    IReadOnlyList<string> _inputs = [], _outputs = [];
    Doc? _doc;
    SoundData? _copied;
    SoundData? _noiseSample;
    NoiseStrength _strength = NoiseStrength.Normal;
    double[] _bands = [.. Equalizer.Presets[0].Decibels];
    string _kind;
    bool _busy, _recording, _scrolling, _partPlays;
    CancellationTokenSource? _playing;

    public override string Title => "ClipMacro";
    public override PartIcon NewIcon() => new ClipIcon();
    protected override Page? Open => null;

    public WaveView View => _view;
    public SoundData? Sound => _doc?.Sound;
    public string? OpenFile => _doc?.File;
    public bool Saved => _doc?.Saved ?? true;
    public bool Busy => _busy;
    public string Told => _tell.Text ?? "";

    public ClipPart(AppModel model)
    {
        _model = model;
        _kind = model.Config.ClipMp3 ? "mp3" : "wav";
        _record.Classes.Add("accent");
        _record.Click += (_, _) => _ = Record();
        _open = Ui.Button("Open file", () => _ = PickAndOpen(), "Opens a sound, or takes the sound of a video such as MP4");
        _play = Ui.Button("Play", () => Play(false), "Plays everything from the start");
        _playPart = Ui.Button("Play selection", () => Play(true), "Plays only what is selected. Space does the same, or plays from the cursor when nothing is selected.");
        _play.MinWidth = 72;
        _playPart.MinWidth = 120;
        _play.HorizontalContentAlignment = _playPart.HorizontalContentAlignment = HorizontalAlignment.Center;
        _undo = Ui.Button("Undo", Undo, "Ctrl+Z");
        _redo = Ui.Button("Redo", Redo, "Ctrl+Y");

        var cut = Ui.Button("Cut", Cut, "Takes the selection away and keeps it for Paste (Ctrl+X)");
        var copy = Ui.Button("Copy", Copy, "Keeps the selection for Paste, also into another sound (Ctrl+C)");
        _paste = Ui.Button("Paste", Paste, "Puts what was cut or copied at the cursor, or in place of the selection (Ctrl+V)");
        var delete = Ui.Button("Delete", Delete, "Takes the selection away (Delete)");
        var keep = Ui.Button("Keep only selection", () => Edit((s, from, to) => (SoundEdit.Keep(s, from, to), 0, 0), true), "Takes away everything around the selection");
        var silence = Ui.Button("Silence", () => Edit((s, from, to) => (SoundEdit.Silence(s, from, to), from, to)), "Makes the selection silent");
        var fadeIn = Ui.Button("Fade in", () => Fade(true), "Starts quietly. Without a selection it is the first second.");
        var fadeOut = Ui.Button("Fade out", () => Fade(false), "Ends quietly. Without a selection it is the last second.");
        _volume = new NumericUpDown { Value = 3, Minimum = -60, Maximum = 40, Increment = 1, FormatString = "+0.#;-0.#;0", Width = 120 };
        Avalonia.Automation.AutomationProperties.SetName(_volume, "Decibels");
        var volume = Ui.Button("Change volume", () => { double db = (double)(_volume.Value ?? 0); Edit((s, from, to) => (SoundEdit.Volume(s, from, to, db), from, to)); }, "Louder with a positive number, quieter with a negative one. 6 dB doubles the height of the curve.");
        var boost = Ui.Button("Volume boost", () => Edit((s, from, to) => (SoundEdit.Boost(s, from, to, 6), from, to)), "Makes it clearly louder (6 dB) on each press. The loudest moments are held back, so that it does not break up.");
        var normalize = Ui.Button("Normalize", () => Edit((s, from, to) => (SoundEdit.Normalize(s, from, to), from, to)), "Makes it as loud as it can be without breaking up");
        _noise = new Button { Content = "Reduce noise" };
        ToolTip.SetTip(_noise, "Takes away steady noise such as a fan, hum or hiss");
        _noise.Click += (_, _) => AskNoise();
        _equalizer = new Button { Content = "Equalizer" };
        ToolTip.SetTip(_equalizer, "More or less bass, middle and treble");
        _equalizer.Click += (_, _) => AskEqualizer();
        var bass = Ui.Button("Bass boost", () => Edit((s, from, to) => (Equalizer.Apply(s, from, to, Equalizer.Presets[0].Decibels), from, to)), "More bass on each press. Equalizer has more choices.");
        var repair = Ui.Button("Repair clicks", Repair, "Takes clicks and pops away. If one stays, zoom in, select only the click and press again.");
        var zoomIn = Ui.Button("+", () => _view.Zoom(0.5), "Zoom in, or turn the mouse wheel");
        var zoomOut = Ui.Button("−", () => _view.Zoom(2), "Zoom out");
        _all = Ui.Button("Show all", () => _view.Look(0, double.MaxValue));

        _format = Ui.Choice([("WAV (exact, larger file)", "wav"), ("MP3 (small file)", "mp3"), ("M4A / AAC (small file)", "m4a"), ("FLAC (exact, smaller than WAV)", "flac"), ("WMA (small file)", "wma")], _kind, v => _kind = v);
        Avalonia.Automation.AutomationProperties.SetName(_format, "File format");
        _save = Ui.Button("Save as", () => _ = PickAndSave(), "Saves the sound in the format on the left (Ctrl+S)");
        _macro = Ui.Button("Make a macro", () => _ = MakeMacro(), "Makes a macro that plays this sound, which you can then choose for any button");
        _convert = Ui.Button("Convert files", () => _ = PickAndConvert(), "Makes copies of sounds or videos in the format on the left, without opening them here. The original files stay as they are.");

        _needSelection = [cut, copy, delete, keep, silence];
        _needSound = [_play, fadeIn, fadeOut, boost, volume, normalize, _noise, repair, _equalizer, bass, zoomIn, zoomOut, _all, _save, _macro];

        _view.SelectionChanged += ShowPlace;
        _view.ViewChanged += () =>
        {
            _scrolling = true;
            (_scroll.Maximum, _scroll.ViewportSize, _scroll.LargeChange, _scroll.SmallChange, _scroll.Value) = (Math.Max(0, (Sound?.Length ?? 0) - _view.Shown), _view.Shown, _view.Shown * 0.9, _view.Shown / 10, _view.First);
            _scroll.IsVisible = _scroll.Maximum > 0;
            _scrolling = false;
        };
        _scroll.ValueChanged += (_, e) => { if (!_scrolling) _view.Look(e.NewValue, _view.Shown); };

        var right = Ui.Row(_undo, _redo);
        DockPanel.SetDock(right, Dock.Right);
        var file = Ui.Row(_record, Ui.Hint("from"), _source, _open);
        var text = new DockPanel { Children = { _place, new StackPanel { Children = { _name, _about } } } };
        DockPanel.SetDock(_place, Dock.Right);
        _place.VerticalAlignment = VerticalAlignment.Bottom;
        _place.TextAlignment = TextAlignment.Right;
        var tools = Ui.Column(
            new DockPanel { Children = { Docked(Ui.Row(zoomOut, zoomIn, _all), Dock.Right), Ui.Row(_play, _playPart) } },
            Ui.Wrap(cut, copy, _paste, delete, keep, silence),
            Ui.Wrap(fadeIn, fadeOut, _noise, repair, bass, _equalizer),
            Ui.Wrap(boost, normalize, _volume, Ui.Hint("dB"), volume));
        foreach (var c in ((WrapPanel)tools.Children[3]).Children) c.VerticalAlignment = VerticalAlignment.Center;
        var output = Ui.Row(Ui.Hint("Format"), _format, _save, _macro, _convert);
        var grid = new Grid
        {
            RowDefinitions = new("Auto,Auto,*,Auto,Auto,Auto,Auto"), RowSpacing = 12,
            Children = { new DockPanel { Children = { right, file } }, text, _view, _scroll, tools, output, _tell }
        };
        foreach (var (i, c) in grid.Children.Index()) Grid.SetRow(c, i);
        var head = new TextBlock { Text = Title, FontSize = 20, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
        var main = Ui.Card(grid);
        Grid.SetRow(main, 1);
        Content = new Grid { RowDefinitions = new("Auto,*"), Children = { head, main } };

        AttachedToVisualTree += (_, _) => { _timer.Start(); _ = FindDevices(); };
        DetachedFromVisualTree += (_, _) => { _timer.Stop(); _playing?.Cancel(); };
        _timer.Tick += (_, _) => Tick();
        model.SoundsChanged += from => { if (from != this) LoadSource(); };
        if (model.Clips is { } clips)
        {
            clips.Saved += (path, why) => Dispatcher.UIThread.Post(() =>
            {
                if (!_recording) return;
                EndRecording();
                _ = OpenSound(path, why);
            });
            clips.Failed += why => Dispatcher.UIThread.Post(() =>
            {
                if (!_recording) return;
                EndRecording();
                Tell(why, true);
            });
        }
        LoadSource();
        ShowDoc(true);
    }

    static Control Docked(Control c, Dock to)
    {
        DockPanel.SetDock(c, to);
        return c;
    }

    void Tell(string text, bool wrong = false) => (_tell.Text, _tell.Foreground) = (text, wrong ? Brushes.Orange : Ui.Muted);

    // --- what shows --------------------------------------------------------------------

    async Task FindDevices()
    {
        try { (_inputs, _outputs) = await AudioSettings.Find(); }
        catch (Exception e) { Tell($"The sound devices could not be read: {e.Message}", true); }
        LoadSource();
    }

    void LoadSource()
    {
        var box = AudioSettings.RecordFrom(_model, _inputs, _outputs, this, "Same as the audio input");
        box.Width = 300;
        _source.Content = box;
        ShowButtons();
    }

    void ShowDoc(bool whole, int from = 0, int to = 0)
    {
        _view.Show(_doc?.Sound, _doc?.Peaks, from, to, whole);
        if (_doc is { } d)
        {
            _name.Text = d.Name;
            string about = $"{WaveView.Time(d.Sound.Seconds)}  ·  {(d.Sound.Channels.Length == 2 ? "stereo" : "mono")}  ·  {(d.Sound.Rate / 1000.0).ToString("0.###", CultureInfo.InvariantCulture)} kHz  ·  {(d.Saved ? "saved" : "not saved")}";
            bool tooLoud = d.Peaks.Loudest > 1.0001f;
            _about.Text = tooLoud ? $"{about}  ·  too loud where it is red, so it will break up. Press Normalize or lower the volume." : about;
            _about.Foreground = tooLoud ? Brushes.Orange : Ui.Muted;
        }
        else (_name.Text, _about.Text, _about.Foreground) = ("No sound open", "Record a clip, or open a sound or a video. The sound is taken out of a video, and the video stays as it is.", Ui.Muted);
        ShowPlace();
    }

    void ShowPlace()
    {
        if (_doc is { Sound: { Length: > 0 } s })
        {
            string At(int sample) => WaveView.Time((double)sample / s.Rate, 3);
            _place.Text = _view.HasSelection ? $"Selected {At(_view.From)} – {At(_view.To)}  ({((_view.To - _view.From) / (double)s.Rate).ToString("0.000", CultureInfo.InvariantCulture)} s)" : $"Cursor {At(_view.From)}";
        }
        else _place.Text = "";
        ShowButtons();
    }

    void ShowButtons()
    {
        bool free = !_busy && !_recording, sound = free && _doc is { Sound.Length: > 0 };
        foreach (var b in _needSound) b.IsEnabled = sound;
        foreach (var b in _needSelection) b.IsEnabled = sound && _view.HasSelection;
        _paste.IsEnabled = free && _copied != null;
        _open.IsEnabled = _convert.IsEnabled = free;
        (_undo.IsEnabled, _redo.IsEnabled) = (free && _past.Count > 0, free && _future.Count > 0);
        _record.IsEnabled = !_busy && _model.Clips != null;
        _record.Content = _recording ? "Stop" : "Record";
        _source.IsEnabled = free;
        // The one that was pressed stops it again.
        bool plays = _playing != null;
        _play.Content = plays && !_partPlays ? "Stop" : "Play";
        _playPart.Content = plays && _partPlays ? "Stop" : "Play selection";
        _play.IsEnabled = sound && !(plays && _partPlays);
        _playPart.IsEnabled = sound && (plays ? _partPlays : _view.HasSelection);
    }

    void Tick()
    {
        if (!_recording || _model.Clips is not { } clips) return;
        _levels.Add(clips.Level);
        // More than fits on any screen.
        if (_levels.Count > 6000) _levels.RemoveRange(0, 3000);
        _about.Text = WaveView.Time(clips.Seconds, 1);
        _view.InvalidateVisual();
    }

    // --- changing the sound ------------------------------------------------------------

    /// <summary>Does slow work beside the window's thread. Nothing else can be started meanwhile.</summary>
    async Task<bool> Work(string doing, Func<Task> work)
    {
        if (_busy || _recording) return false;
        _playing?.Cancel();
        _busy = true;
        Tell("");
        ShowButtons();
        // Most edits are ready at once, and a text that only flashes would disturb.
        var slow = DispatcherTimer.RunOnce(() => Tell(doing), TimeSpan.FromMilliseconds(400));
        string? wrong = null;
        try { await work(); }
        catch (Exception e)
        {
            Log.Write($"ClipMacro: {e}");
            wrong = e is OutOfMemoryException ? "There is not enough memory for this." : e.Message;
        }
        slow.Dispose();
        _busy = false;
        if (wrong != null) Tell(wrong, true);
        else if (_tell.Text == doing) Tell("");
        ShowButtons();
        return wrong == null;
    }

    void Set(Doc? next)
    {
        _past.Add(_doc ?? Nothing);
        _future.Clear();
        _doc = next;
        while (_past.Count > 1 && (_past.Count > 100 || _past.Select(d => d.Sound).Append(next?.Sound).OfType<SoundData>().Distinct(ReferenceEqualityComparer.Instance).Cast<SoundData>().Sum(s => s.Bytes) > UndoBytes)) _past.RemoveAt(0);
    }

    static readonly SoundData Empty = new([[]], 48000);
    static readonly Doc Nothing = new(Empty, new(Empty), "", null, true);

    /// <summary>Changes the selection, or everything when there is none.</summary>
    /// <param name="edit">Gives the new sound and what is selected in it.</param>
    void Edit(Func<SoundData, int, int, (SoundData Sound, int From, int To)> edit, bool whole = false)
    {
        if (_doc is not { Sound.Length: > 0 } d) return;
        var (from, to) = _view.HasSelection ? (_view.From, _view.To) : (0, d.Sound.Length);
        bool selected = _view.HasSelection;
        int cursor = _view.From;
        _ = Work("Working", async () =>
        {
            var (sound, a, b) = await Task.Run(() => edit(d.Sound, from, to));
            await Change(d, sound);
            ShowDoc(whole, selected ? a : cursor, selected ? b : cursor);
        });
    }

    async Task Change(Doc d, SoundData sound)
    {
        var peaks = await Task.Run(() => new SoundPeaks(sound));
        Set(d with { Sound = sound, Peaks = peaks, Saved = false });
    }

    void Fade(bool fadeIn)
    {
        bool selected = _view.HasSelection;
        Edit((s, from, to) =>
        {
            int second = Math.Min(s.Rate, s.Length);
            var (a, b) = selected ? (from, to) : fadeIn ? (0, second) : (s.Length - second, s.Length);
            return (SoundEdit.Fade(s, a, b, fadeIn), from, to);
        });
    }

    void Copy()
    {
        if (_busy || _recording || !_view.HasSelection || _doc is not { } d) return;
        _copied = SoundEdit.Keep(d.Sound, _view.From, _view.To);
        ShowButtons();
    }

    void Cut()
    {
        Copy();
        Delete();
    }

    void Delete()
    {
        if (_view.HasSelection) Edit((s, from, to) => (SoundEdit.Delete(s, from, to), from, from));
    }

    void Paste()
    {
        if (_copied is not { } piece) return;
        var d = _doc ?? Nothing;
        var (from, to) = (_view.From, _view.To);
        _ = Work("Working", async () =>
        {
            // Pasting into nothing makes a new sound.
            var (sound, added) = await Task.Run(() =>
            {
                if (d.Sound.Length == 0) return (piece, piece.Length);
                var fits = SoundFiles.ToRate(piece, d.Sound.Rate);
                if ((long)d.Sound.Length - (to - from) + fits.Length > (long)SoundData.LongestSeconds * d.Sound.Rate) throw new InvalidOperationException($"A sound can be {SoundData.LongestSeconds / 60} minutes long.");
                return (SoundEdit.Replace(d.Sound, from, to, fits), fits.Length);
            });
            await Change(d.Name.Length > 0 ? d : d with { Name = "New sound" }, sound);
            ShowDoc(false, from, from + added);
        });
    }

    void Undo() => Step(_past, _future);
    void Redo() => Step(_future, _past);

    void Step(List<Doc> from, List<Doc> to)
    {
        if (_busy || _recording || from.Count == 0) return;
        _playing?.Cancel();
        to.Add(_doc ?? Nothing);
        var next = from[^1];
        from.RemoveAt(from.Count - 1);
        bool other = next.File != _doc?.File;
        _doc = next == Nothing ? null : next;
        ShowDoc(other, _view.From, _view.To);
    }

    void AskNoise()
    {
        var fly = new Flyout();
        var hint = Ui.Hint("");
        hint.MaxWidth = 380;
        void ShowHint() => hint.Text = _noiseSample is { } n
            ? $"A noise sample of {n.Seconds.ToString("0.00", CultureInfo.InvariantCulture)} s is in use. Select what you want to clean, or nothing to clean everything."
            : "The noise is found from the quietest moments. If that goes wrong, select a spot where only the noise is heard and press Use as noise sample.";
        ShowHint();
        var sample = Ui.Button("Use as noise sample", () =>
        {
            if (_doc == null || !_view.HasSelection) return;
            _noiseSample = SoundEdit.Keep(_doc.Sound, _view.From, _view.To);
            // The sample is hardly ever the part to be cleaned.
            _view.Select(_view.From, _view.From);
            fly.Hide();
            Tell("The noise sample was taken. Now press Reduce noise again to clean everything, or select a part first.");
        });
        sample.IsEnabled = _view.HasSelection;
        var forget = Ui.Button("Forget the sample", () => { _noiseSample = null; ShowHint(); });
        forget.IsVisible = _noiseSample != null;
        var strength = Ui.Choice([("Light", NoiseStrength.Light), ("Normal", NoiseStrength.Normal), ("Strong", NoiseStrength.Strong)], _strength, v => _strength = v);
        var go = Ui.Button("Reduce", () => { fly.Hide(); ReduceNoise(); });
        go.Classes.Add("accent");
        fly.Content = Ui.Column(hint, Ui.Row(sample, forget), Ui.Row(Ui.Hint("Strength"), strength, go));
        fly.ShowAt(_noise);
    }

    void ReduceNoise()
    {
        var (noise, strength) = (_noiseSample, _strength);
        Edit((s, from, to) =>
        {
            if (noise == null) return (SoundEdit.ReduceNoise(s, from, to, null, strength), from, to);
            // The sample can be from another sound. It is put after this one for the time of the work.
            var both = SoundEdit.Replace(s, s.Length, s.Length, SoundFiles.ToRate(noise, s.Rate));
            var done = SoundEdit.ReduceNoise(both, from, to, (s.Length, both.Length), strength);
            return (SoundEdit.Keep(done, 0, s.Length), from, to);
        });
    }

    void AskEqualizer()
    {
        var fly = new Flyout();
        var sliders = new List<Slider>();
        var bands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var (i, (name, _)) in Equalizer.Bands.Index())
        {
            var number = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center };
            var slider = new Slider { Orientation = Orientation.Vertical, Height = 170, Minimum = -Equalizer.Most, Maximum = Equalizer.Most, TickFrequency = 1, IsSnapToTickEnabled = true, HorizontalAlignment = HorizontalAlignment.Center };
            Avalonia.Automation.AutomationProperties.SetName(slider, name);
            void Number() => number.Text = $"{_bands[i].ToString("+0;-0;0", CultureInfo.InvariantCulture)} dB";
            slider.Value = _bands[i];
            Number();
            slider.ValueChanged += (_, e) => { _bands[i] = Math.Round(e.NewValue); Number(); };
            sliders.Add(slider);
            bands.Children.Add(new StackPanel { Width = 62, Children = { number, slider, new TextBlock { Text = name, Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center } } });
        }
        var presets = Ui.Wrap([.. Equalizer.Presets.Select(p => Ui.Button(p.Name, () => { foreach (var (i, s) in sliders.Index()) s.Value = p.Decibels[i]; }))]);
        presets.MaxWidth = 380;
        var go = Ui.Button("Apply", () =>
        {
            fly.Hide();
            double[] wanted = [.. _bands];
            Edit((s, from, to) => (Equalizer.Apply(s, from, to, wanted), from, to));
        });
        go.Classes.Add("accent");
        fly.Content = Ui.Column(presets, bands, go);
        fly.ShowAt(_equalizer);
    }

    void Repair()
    {
        int count = 0;
        if (_doc is not { } d) return;
        bool one = _view.HasSelection && _view.To - _view.From <= SoundRepair.ShortestSearch * d.Sound.Rate;
        var (from, to) = _view.HasSelection ? (_view.From, _view.To) : (0, d.Sound.Length);
        _ = Work("Looking for clicks", async () =>
        {
            (var sound, count) = await Task.Run(() => SoundRepair.Repair(d.Sound, from, to));
            if (count > 0)
            {
                await Change(d, sound);
                ShowDoc(false, _view.From, _view.To);
            }
            Tell(one ? "The selected spot was repaired." : count == 0 ? "No clicks were found. If you hear one, zoom in, select only the click (at most 0.02 s) and press Repair clicks again."
                : $"{AppModel.Count(count, "click")} repaired. If one stays, zoom in, select only the click and press again.");
        });
    }

    // --- recording and playing ---------------------------------------------------------

    /// <summary>The file is written while the recording goes on, so nothing is lost if something goes wrong.</summary>
    async Task Record()
    {
        if (_model.Clips is not { } clips || _busy) return;
        try
        {
            if (_recording)
            {
                await clips.Do(Turn.Off);
                return;
            }
            if (clips.Recording)
            {
                Tell("A button or macro is recording a clip now. Stop that first.", true);
                return;
            }
            _playing?.Cancel();
            _levels.Clear();
            _recording = true;
            (_name.Text, _about.Text, _about.Foreground) = ("Recording", "", Ui.Muted);
            Tell("");
            _view.ShowLive(_levels);
            ShowButtons();
            await clips.Do(Turn.On, default, new(_model.Config.ClipSource, _model.ClipFolder, null, SoundData.LongestSeconds));
        }
        catch (Exception e)
        {
            Log.Write($"Recording failed: {e}");
            EndRecording();
            Tell(e.Message, true);
        }
    }

    void EndRecording()
    {
        _recording = false;
        _view.ShowLive(null);
        ShowDoc(false, _view.From, _view.To);
    }

    /// <param name="part">What is selected, or from the cursor on. Otherwise everything.</param>
    void Play(bool part) => _ = PlayNow(part);

    async Task PlayNow(bool part)
    {
        if (_playing != null)
        {
            _playing.Cancel();
            return;
        }
        if (_busy || _recording || _doc is not { Sound: { Length: > 0 } s }) return;
        var (from, to) = !part ? (0, s.Length) : _view.HasSelection ? (_view.From, _view.To) : (_view.From < s.Length ? _view.From : 0, s.Length);
        _partPlays = part;
        var stop = _playing = new();
        ShowButtons();
        string file = Path.Combine(Path.GetTempPath(), $"devicemacro-{Guid.NewGuid():N}.wav");
        DispatcherTimer? line = null;
        try
        {
            await Task.Run(() => Wav.Write(file, SoundEdit.Keep(s, from, to)));
            if (stop.IsCancellationRequested) return;
            var over = await Task.Factory.StartNew(() => _model.Preview(file, stop.Token), CancellationToken.None, TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);
            var clock = Stopwatch.StartNew();
            line = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => _view.Playing = Math.Min(to, from + clock.Elapsed.TotalSeconds * s.Rate));
            line.Start();
            await over;
        }
        catch (Exception e)
        {
            Log.Write($"ClipMacro could not play: {e}");
            Tell(e.Message, true);
        }
        finally
        {
            line?.Stop();
            _view.Playing = null;
            _playing = null;
            stop.Dispose();
            ShowButtons();
            _ = Task.Run(() =>
            {
                try { File.Delete(file); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write($"A temporary sound was left: {e.Message}"); }
            });
        }
    }

    // --- files -------------------------------------------------------------------------

    static FilePickerFileType[] Types => [new("Sounds and videos") { Patterns = [.. SoundFiles.Patterns, .. SoundFiles.VideoPatterns] }, new("Sounds") { Patterns = SoundFiles.Patterns }, new("Videos") { Patterns = SoundFiles.VideoPatterns }];

    async Task<IReadOnlyList<string>> Pick(string title, bool many)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return [];
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = many, FileTypeFilter = Types });
        return [.. files.Select(f => f.TryGetLocalPath()).OfType<string>()];
    }

    async Task PickAndOpen()
    {
        if (await Pick("Open a sound or a video", false) is [var file]) await OpenSound(file);
    }

    /// <summary>What was open before comes back with Undo.</summary>
    public Task OpenSound(string file, string? note = null) => Work($"Opening {Path.GetFileName(file)}", async () =>
    {
        var (sound, peaks) = await Task.Run(() => SoundFiles.Load(file) is var s ? (s, new SoundPeaks(s)) : default);
        bool video = SoundFiles.IsVideo(file);
        // The sound of a video has no file of its own yet.
        Set(new(sound, peaks, Path.GetFileNameWithoutExtension(file), video ? null : file, !video));
        ShowDoc(true);
        if (note != null) Tell(note);
        else if (video) Tell("This is the sound of the video. Press Save as to make a sound file of it.");
    });

    async Task<string?> PickAndSave()
    {
        if (_busy || _recording || _doc is not { Sound.Length: > 0 } d || TopLevel.GetTopLevel(this) is not { } top) return null;
        string folder = Path.GetDirectoryName(d.File) ?? _model.ClipFolder;
        IStorageFolder? start = null;
        try
        {
            Directory.CreateDirectory(folder);
            start = await top.StorageProvider.TryGetFolderFromPathAsync(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // The dialog then opens where Windows wants.
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the sound", SuggestedFileName = d.Name, DefaultExtension = _kind, SuggestedStartLocation = start,
            FileTypeChoices = [new(_kind.ToUpperInvariant()) { Patterns = [$"*.{_kind}"] }]
        });
        return file?.TryGetLocalPath() is { } path && await SaveTo(path) ? _doc?.File : null;
    }

    public Task<bool> SaveTo(string file)
    {
        if (_doc is not { Sound.Length: > 0 } d) return Task.FromResult(false);
        // Someone may have typed a name with another ending. One that is known is followed.
        if (!SoundFiles.Formats.Contains(Path.GetExtension(file).TrimStart('.').ToLowerInvariant())) file += "." + _kind;
        return Work("Saving", async () =>
        {
            await Task.Run(() => SoundFiles.Save(d.Sound, file));
            // The older versions are not what is in this file any more.
            foreach (var list in new[] { _past, _future })
                for (int i = 0; i < list.Count; i++)
                    if (string.Equals(list[i].File, file, StringComparison.OrdinalIgnoreCase)) list[i] = list[i] with { Saved = list[i].Sound == d.Sound };
            _doc = d with { File = file, Name = Path.GetFileNameWithoutExtension(file), Saved = true };
            ShowDoc(false, _view.From, _view.To);
            Tell($"Saved: {file}");
        });
    }

    async Task PickAndConvert()
    {
        string kind = _kind;
        if (await Pick($"Convert to {kind.ToUpperInvariant()}", true) is { Count: > 0 } files) await Convert(files, kind);
    }

    public async Task Convert(IReadOnlyList<string> files, string kind)
    {
        var made = new List<string>();
        var failed = new List<string>();
        if (!await Work("Converting", async () =>
        {
            foreach (var (i, file) in files.Index())
            {
                Tell($"Converting {i + 1} / {files.Count}: {Path.GetFileName(file)}");
                try { made.Add(await Task.Run(() => SoundFiles.Convert(file, kind))); }
                catch (Exception e)
                {
                    Log.Write($"Not converted: {e}");
                    failed.Add($"{Path.GetFileName(file)}: {e.Message}");
                }
            }
        })) return;
        string done = made.Count == 0 ? "" : made.Count == 1 ? $"Made {made[0]}" : $"Made {made.Count} files beside the originals.";
        Tell(string.Join("\n", new[] { done, failed.Count > 0 ? $"Not converted: {string.Join("\n", failed)}" : "" }.Where(t => t.Length > 0)), failed.Count > 0);
    }

    /// <summary>A macro plays a file, so the sound is saved first.</summary>
    async Task MakeMacro()
    {
        string? file = _doc is { Saved: true, File: { } f } && Path.Exists(f) ? f : await PickAndSave();
        if (file == null) return;
        var c = _model.Config;
        var macro = c.Macros.FirstOrDefault(m => m.Steps is [{ Kind: StepKind.Sound } s] && s.Target == file);
        if (macro == null)
        {
            c.Macros.Add(macro = new() { Id = Macro.NewId(), Name = c.FreeMacroName(Path.GetFileNameWithoutExtension(file)), Folder = Config.General, Steps = [new() { Kind = StepKind.Sound, Target = file, Volume = 100 }] });
            _model.Touch();
        }
        Tell($"The macro \"{macro.Name}\" plays this sound. Choose it for a button of any device from the button's menu.");
    }

    // --- the page ----------------------------------------------------------------------

    public override void Reload() { }
    public override void Refresh() { }
    // A recording goes on while another window is in front, because that is often what is recorded.
    public override void StopCapture() { }

    public override void OnKey(KeyEventArgs e, bool down)
    {
        if (!down || e.Handled || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox or ComboBox or ComboBoxItem or SelectableTextBlock { SelectedText.Length: > 0 }) return;
        Action? act = (e.Key, e.KeyModifiers) switch
        {
            (Key.Space, KeyModifiers.None) => () => Play(true),
            (Key.Delete, KeyModifiers.None) => Delete,
            (Key.A, KeyModifiers.Control) => () => _view.Select(0, _doc?.Sound.Length ?? 0),
            (Key.C, KeyModifiers.Control) => Copy,
            (Key.X, KeyModifiers.Control) => Cut,
            (Key.V, KeyModifiers.Control) => Paste,
            (Key.Z, KeyModifiers.Control) => Undo,
            (Key.Y, KeyModifiers.Control) or (Key.Z, KeyModifiers.Control | KeyModifiers.Shift) => Redo,
            (Key.S, KeyModifiers.Control) => () => _ = PickAndSave(),
            _ => null
        };
        if (act == null) return;
        act();
        e.Handled = true;
    }
}
