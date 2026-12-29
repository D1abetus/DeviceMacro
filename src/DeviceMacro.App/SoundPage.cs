using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>SoundMacro: runs macros when it hears recorded sounds.</summary>
public sealed class SoundPage : ListenPage
{
    readonly SoundListener _listener;
    readonly ContentControl _source = new();
    readonly TextBlock _recordText = Ui.Hint("");
    readonly Button _record = new(), _add, _play, _rename, _delete;
    readonly ScoreView _view;
    IReadOnlyList<string> _inputs = [], _outputs = [];
    CancellationTokenSource? _recording;

    const string RecordHint = "Press Record and play the sound once when the countdown ends. Silence is cut off.";

    protected override IReadOnlyList<Trigger> Items => Profile.Sound.Clips;
    protected override string EmptyText => "No sounds yet. Record one, or add a sound file.";
    protected override double LeastThreshold => 0.4;

    public SoundPage(AppModel model, SoundListener listener) : base(model, listener, DeviceIds.Sound, "sound", "F8")
    {
        _listener = listener;
        _view = new ScoreView(listener);
        _view.ThresholdPicked += SetThreshold;
        _record.Classes.Add("accent");
        _record.Click += (_, _) => _ = Record();
        _add = Ui.Button("Add file", () => _ = AddFiles());
        _play = Ui.Button("Play", () => { if (Chosen is SoundClip c) model.PlayRecording(c); });
        _rename = new Button { Content = "Rename" };
        _rename.Click += (_, _) => { if (Chosen is SoundClip c) Ui.AskName(_rename, c.Name, name => { c.Name = name; model.Touch(); Reload(); }); };
        _delete = new Button { Content = "Delete" };
        _delete.Click += (_, _) => DeleteChosen(_delete, t =>
        {
            Profile.Sound.Clips.Remove((SoundClip)t);
            model.DropRecordings([((SoundClip)t).File]);
        });
        var seconds = Ui.Number(model.Config.RecordSeconds, 1, 20, 1, v => { model.Config.RecordSeconds = v; model.Touch(); });
        seconds.Width = 110;
        _recordText.Text = RecordHint;
        AttachedToVisualTree += (_, _) => _ = FindDevices();
        Build("Audio source", _source, "Sounds",
            Ui.Column(Ui.Wrap(_record, _add, _play, _rename, _delete), Ui.Row(Ui.Hint("Recording length"), seconds, Ui.Hint("s")), _recordText), null, _view);
        model.Changed += () => _view.Follow(Chosen as SoundClip, Profile.Sound.Clips);
    }

    // --- the source --------------------------------------------------------------------

    async Task FindDevices()
    {
        try { (_inputs, _outputs) = await Task.Run(() => (Sounds.Inputs(), Sounds.Outputs())); }
        catch (Exception e) { AddNote(NoteKind.Warning, $"The sound devices could not be read: {e.Message}"); }
        LoadSource();
    }

    protected override void LoadSource()
    {
        var s = Profile.Sound;
        void Changed(Action change)
        {
            change();
            Model.Touch();
        }
        // The kind of device is part of the value, because a name alone does not tell it.
        const string mic = "\u0001";
        var devices = Devices([("Computer sound (default)", ""), .. _outputs.Distinct().Select(n => ($"Computer sound: {n}", n)),
            ("Microphone (Windows default)", mic), .. _inputs.Distinct().Select(n => ($"Microphone: {n}", mic + n))],
            s.Microphone ? mic + s.Device : s.Device, v => Changed(() => (s.Microphone, s.Device) = (v.StartsWith(mic), v.TrimStart(mic[0]))));
        var window = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, Content = new TextBlock { Text = string.IsNullOrEmpty(s.Program) ? "Choose an open window" : $"{(string.IsNullOrEmpty(s.Title) ? "" : $"{s.Title} ")}({s.Program})", TextTrimming = TextTrimming.CharacterEllipsis } };
        window.Click += (_, _) => PickWindow(window);
        var what = Ui.Choice<bool>([("Whole device", false), ("One window only", true)], s.OneWindow, v => { Changed(() => s.OneWindow = v); LoadSource(); });
        what.HorizontalAlignment = HorizontalAlignment.Stretch;
        var output = Devices([("Windows default", ""), .. _outputs.Distinct().Select(n => (n, n))], Model.Config.SoundOutput, v => Model.ChooseSounds(Model.Config.SoundInput, v, Model.Config.SecondSoundOutput));
        ToolTip.SetTip(output, "Where recordings and the \"Play sound\" steps of macros are heard");
        _source.Content = Ui.Column(Form(("Listen to", what, null), s.OneWindow ? ("Window", window, null) : ("Device", devices, Ui.Button("Refresh", () => _ = FindDevices())), ("Play sounds on", output, null)),
            Ui.Hint(!s.OneWindow ? "Everything that plays on the device, or that the microphone hears, is listened to."
                : AudioFinder.CanHearOneProgram || !OperatingSystem.IsWindows() ? "Only this program is heard, so music and Discord can't run a macro."
                : "Listening to one window needs Windows 10 version 2004 or newer."));
        ShowOffer(Model.Config.Profiles.All(p => p.Sound.Clips.Count == 0), "Do you have sounds in the separate SoundMacro app? Choose its SoundMacro.exe, and they come here with their macros. That app stays as it is.", () => _ = Import());
    }

    void PickWindow(Button from)
    {
        var menu = new MenuFlyout();
        foreach (var w in Windows.List().DistinctBy(w => w.ProcessId))
        {
            var item = new MenuItem { Header = new TextBlock { Text = $"{(w.Title.Length > 70 ? w.Title[..70] + "…" : w.Title)}  ({w.Program})" } };
            item.Click += (_, _) => { (Profile.Sound.Program, Profile.Sound.Title) = (w.Program, w.Title); Model.Touch(); LoadSource(); };
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "No open windows found", IsEnabled = false });
        menu.ShowAt(from);
    }

    async Task Import()
    {
        if (await PickFiles("SoundMacro.exe or its settings.json", false, "SoundMacro.exe", "settings.json") is [var file]) Model.ImportSounds(file);
    }

    // --- the sounds --------------------------------------------------------------------

    protected override void OnSelected()
    {
        _view.Follow(Chosen as SoundClip, Profile.Sound.Clips);
        OnState();
    }

    protected override void OnState()
    {
        if (_play == null) return; // still being built
        bool chosen = Chosen != null, recording = _recording != null;
        _record.Content = recording ? "Cancel" : "Record";
        _record.IsEnabled = recording || Listener.State == ListenState.Off;
        _add.IsEnabled = !recording;
        foreach (var b in new[] { _play, _rename, _delete }) b.IsEnabled = chosen && !recording;
    }

    protected override Control MoreTuning(Trigger t)
    {
        var c = (SoundClip)t;
        var length = Seconds(c.MatchSeconds, 0.1m, 3, 0.1m, v => { c.MatchSeconds = v; });
        ToolTip.SetTip(length, "How much of the start of the recording is compared. Shorter reacts sooner, longer mixes sounds up less.");
        return Ui.Row(Ui.Hint("Match length"), length, Ui.Hint("s"));
    }

    void AddClip(string file, string name)
    {
        var c = new SoundClip { Id = Macro.NewId(), File = file, Name = name };
        Profile.Sound.Clips.Add(c);
        Model.Touch();
        Reload();
        Select(c.Id);
    }

    async Task Record()
    {
        if (_recording != null)
        {
            _recording.Cancel();
            return;
        }
        var stop = _recording = new();
        var profile = Profile;
        OnState();
        _recordText.Foreground = Brushes.Orange;
        void Tell(string text) => Dispatcher.UIThread.Post(() => { if (_recording == stop) _recordText.Text = text; });
        string end = RecordHint;
        try
        {
            string file = await Task.Run(() => _listener.Record(Model.Config.RecordSeconds, Tell, stop.Token));
            if (Profile != profile) Model.DropRecordings([file]);
            else
            {
                int n = 1;
                while (Profile.Sound.Clips.Any(c => c.Name == $"Sound {n}")) n++;
                AddClip(file, $"Sound {n}");
                end = "Saved. Press Play to check it.";
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Log.Write($"Recording failed: {e}");
            end = e.Message;
        }
        _recording = null;
        _recordText.Foreground = Ui.Muted;
        _recordText.Text = end;
        OnState();
    }

    async Task AddFiles()
    {
        foreach (string path in await PickFiles("Choose sounds", true, "*.wav", "*.mp3", "*.flac", "*.ogg", "*.m4a", "*.wma"))
            try
            {
                AddClip(await Task.Run(() => _listener.Save(Sounds.Decode(path))), Path.GetFileNameWithoutExtension(path));
            }
            catch (Exception e)
            {
                Log.Write($"Sound not added: {e}");
                Model.Say($"{Path.GetFileName(path)} could not be added: {e.Message}");
            }
    }
}

/// <summary>
/// How well things match over time. While listening, what is heard. Otherwise the chosen recording against itself, and the
/// most similar other recording. The orange line is the threshold and can be dragged.
/// </summary>
public sealed class ScoreView : Control
{
    static readonly IBrush Back = new SolidColorBrush(Color.Parse("#111316")), Wave = new SolidColorBrush(Color.Parse("#2B3444")), Orange = new SolidColorBrush(Color.Parse("#FFB454"));
    static readonly IPen Lines = new Pen(Ui.Line), Curve = new Pen(new SolidColorBrush(Color.Parse("#5CB8FF")), 2), Other = new Pen(new SolidColorBrush(Color.Parse("#56606F"))),
        HitLine = new Pen(new SolidColorBrush(Color.Parse("#6FCF7C"))), Limit = new Pen(Orange, 2, new DashStyle([3, 2], 0)), Near = new Pen(new SolidColorBrush(Color.Parse("#56606F")), 1, new DashStyle([2, 3], 0));

    sealed record Track(float[] Scores, int Lead, float[] Wave, double Closest, string? ClosestName, string? Problem = null);

    readonly SoundListener _listener;
    readonly DispatcherTimer _timer;
    SoundClip? _clip;
    /// <summary>After listening, the last curve stays until another sound is chosen.</summary>
    bool _live;
    string _key = "";
    Track? _track;

    public event Action<double>? ThresholdPicked;

    public ScoreView(SoundListener listener)
    {
        _listener = listener;
        ClipToBounds = true;
        MinHeight = 90;
        Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.SizeNorthSouth);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += (_, _) => { if (IsEffectivelyVisible && listener.State != ListenState.Off) InvalidateVisual(); };
        AttachedToVisualTree += (_, _) => _timer.Start();
        DetachedFromVisualTree += (_, _) => _timer.Stop();
        listener.StateChanged += () => Dispatcher.UIThread.Post(() => { _live |= listener.State == ListenState.On; InvalidateVisual(); });
        PointerPressed += (_, e) => { e.Pointer.Capture(this); Drag(e.GetPosition(this)); };
        PointerMoved += (_, e) => { if (e.Pointer.Captured == this) Drag(e.GetPosition(this)); };
        PointerReleased += (_, e) => e.Pointer.Capture(null);
    }

    Rect Area => new(34, 10, Math.Max(1, Bounds.Width - 44), Math.Max(1, Bounds.Height - 20));
    void Drag(Point p) { if (_clip != null) ThresholdPicked?.Invoke(Math.Round((Area.Bottom - p.Y) / Area.Height, 2)); }

    /// <summary>Shows this recording. The curve is worked out again only when something in it changed.</summary>
    public void Follow(SoundClip? clip, IReadOnlyList<SoundClip> all)
    {
        if (clip != _clip && _listener.State == ListenState.Off) _live = false;
        _clip = clip;
        string key = clip == null ? "" : $"{clip.File} {clip.MatchSeconds} {string.Join(' ', all.Select(c => c.File + c.Name))}";
        if (key != _key)
        {
            (_key, _track) = (key, null);
            if (clip != null)
            {
                var (file, seconds) = (clip.File, clip.MatchSeconds);
                var others = all.Where(c => c != clip).Select(c => (c.File, c.Name)).ToList();
                Task.Run(() => Work(file, seconds, others, () => _key == key)).ContinueWith(t => Dispatcher.UIThread.Post(() =>
                {
                    if (_key != key) return;
                    _track = t.Result;
                    InvalidateVisual();
                }), TaskContinuationOptions.OnlyOnRanToCompletion);
            }
        }
        InvalidateVisual();
    }

    static Track? Work(string file, double seconds, List<(string File, string Name)> others, Func<bool> wanted)
    {
        static float[] Read(string f) => Wav.Read(Path.Combine(Paths.Recordings, f), SoundFeatures.Rate);
        try
        {
            var x = Read(file);
            var template = SoundTemplate.From(x, seconds);
            var (scores, lead) = SoundMatcher.Track(template, x);
            float loudest = Math.Max(1e-9f, x.Max(Math.Abs));
            float[] wave = [.. x.Chunk(SoundFeatures.Hop).Select(c => c.Max(Math.Abs) / loudest)];
            (double Score, string? Name) closest = (0, null);
            foreach (var o in others)
            {
                if (!wanted()) return null;
                try
                {
                    double best = SoundMatcher.Track(template, Read(o.File)).Scores.Max();
                    if (closest.Name == null || best > closest.Score) closest = (best, o.Name);
                }
                // A broken one is told about when listening starts.
                catch (Exception e) when (e is IOException or InvalidDataException) { }
            }
            return new(scores, lead, wave, closest.Score, closest.Name);
        }
        catch (Exception e) { return new([], 0, [], 0, null, e.Message); }
    }

    static FormattedText Text(string s, IBrush? color = null) => new(s, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 12, color ?? Brushes.White);

    public override void Render(DrawingContext dc)
    {
        var a = Area;
        double Y(double v) => a.Bottom - a.Height * Math.Clamp(v, 0, 1);
        dc.DrawRectangle(Back, null, new Rect(Bounds.Size), 6, 6);
        foreach (double v in new[] { 0, 0.5, 1 })
        {
            dc.DrawLine(Lines, new Point(a.Left, Y(v)), new Point(a.Right, Y(v)));
            dc.DrawText(Text(v == 0.5 ? "0.5" : $"{v:0}", Ui.Muted), new Point(10, Y(v) - 8));
        }
        void Draw(IPen pen, int count, Func<int, Point> at)
        {
            if (count < 2) return;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(at(0), false);
                for (int i = 1; i < count; i++) c.LineTo(at(i));
            }
            dc.DrawGeometry(null, pen, g);
        }
        if (_live || _listener.State == ListenState.On) DrawLive(dc, a, Y, Draw);
        else if (_clip != null) DrawTrack(dc, a, Y, Draw);
        else dc.DrawText(Text("Record a sound to see how well it matches", Ui.Muted), new Point(a.Left + 6, a.Center.Y));
        if (_clip == null) return;
        dc.DrawLine(Limit, new Point(a.Left, Y(_clip.Threshold)), new Point(a.Right, Y(_clip.Threshold)));
    }

    void DrawLive(DrawingContext dc, Rect a, Func<double, double> y, Action<IPen, int, Func<int, Point>> draw)
    {
        var now = _listener.GetCurves();
        double X(int i) => a.Right - a.Width * (now.Rows.Length - 1 - i) / SoundListener.Shown;
        foreach (var (row, _) in now.Hits) dc.DrawLine(HitLine, new Point(X(row), a.Top), new Point(X(row), a.Bottom));
        int mine = Array.IndexOf(now.Ids, _clip?.Id);
        for (int k = 0; k < now.Ids.Length; k++)
            if (k != mine) draw(Other, now.Rows.Length, i => new(X(i), y(now.Rows[i][k])));
        if (mine < 0) return;
        draw(Curve, now.Rows.Length, i => new(X(i), y(now.Rows[i][mine])));
        if (now.Rows.Length > 0) dc.DrawText(Text($"{_clip!.Name}: best {now.Rows.TakeLast(300).Max(r => r[mine]).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}"), new Point(a.Left + 6, a.Bottom - 18));
    }

    void DrawTrack(DrawingContext dc, Rect a, Func<double, double> y, Action<IPen, int, Func<int, Point>> draw)
    {
        void Say(string text, int line = 0) => dc.DrawText(Text(text), new Point(a.Left + 6, a.Bottom - 18 - 16 * line));
        if (_track is not { } t || _clip is not { } clip)
        {
            Say("Reading the recording");
            return;
        }
        if (t.Problem != null)
        {
            Say(t.Problem);
            return;
        }
        double X(int i) => a.Left + a.Width * i / Math.Max(1, t.Scores.Length - 1);
        double one = Math.Max(1, a.Width / t.Scores.Length);
        for (int i = 0; i < t.Wave.Length; i++) dc.FillRectangle(Wave, new Rect(X(t.Lead + i), y(t.Wave[i] * 0.9), one, a.Bottom - y(t.Wave[i] * 0.9)));
        if (t.ClosestName != null) dc.DrawLine(Near, new Point(a.Left, y(t.Closest)), new Point(a.Right, y(t.Closest)));
        draw(Curve, t.Scores.Length, i => new(X(i), y(t.Scores[i])));
        int hit = Array.FindIndex(t.Scores, s => s >= clip.Threshold);
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (hit < 0) Say($"{clip.Name}: never matches this well");
        else
        {
            dc.DrawLine(HitLine, new Point(X(hit), a.Top), new Point(X(hit), a.Bottom));
            Say($"{clip.Name}: heard {(Math.Max(0, hit + 1 - t.Lead) / 100.0).ToString("0.00", culture)} s after it starts");
        }
        if (t.ClosestName != null) Say($"Most similar other sound: {t.ClosestName} {t.Closest.ToString("0.00", culture)}", 1);
    }
}
