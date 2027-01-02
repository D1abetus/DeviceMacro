using Avalonia;
using Avalonia.Controls;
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
    readonly Button _record, _add, _rename, _delete;
    readonly ScoreView _view;
    /// <summary>The sound whose level is being looked for.</summary>
    string? _finding;
    LevelPanel? _levels;
    /// <summary>The sound that gets the next recording as one more sample. Null makes a new sound.</summary>
    string? _sampleOf;
    IReadOnlyList<string> _inputs = [], _outputs = [];

    const string RecordHint = "Record opens ClipMacro. Record the sound there, cut it to what should be heard and press Done.";

    protected override IReadOnlyList<Trigger> Items => Profile.Sound.Clips;
    protected override string EmptyText => "No sounds yet. Record one, or add a sound file.";
    protected override double LeastThreshold => 0.4;

    public SoundPage(AppModel model, int window = 1) : base(model, model.SoundOf(window), DeviceIds.Sound, "sound", window)
    {
        _listener = model.SoundOf(window);
        _view = new ScoreView(_listener);
        _view.ThresholdPicked += SetThreshold;
        _record = Ui.Button("Record", () => Record(null), "Opens ClipMacro, where the sound is recorded and edited");
        _record.Classes.Add("accent");
        _add = Ui.Button("Add file", () => _ = AddFiles(null));
        _rename = new Button { Content = "Rename" };
        _rename.Click += (_, _) => { if (Chosen is SoundClip c) Ui.AskName(_rename, c.Name, name => { c.Name = name; model.Touch(); Reload(); }); };
        _delete = new Button { Content = "Delete" };
        _delete.Click += (_, _) => DeleteChosen(_delete, t =>
        {
            Profile.Sound.Clips.Remove((SoundClip)t);
            model.DropRecordings(((SoundClip)t).Files);
        });
        _recordText.Text = RecordHint;
        AttachedToVisualTree += (_, _) => _ = FindDevices();
        model.SoundsChanged += from => { if (from != this) LoadSource(); };
        Build(_source, "Sounds", Ui.Column(Ui.Wrap(_record, _add, _rename, _delete), _recordText), _view);
        model.Changed += () => _view.Follow(Chosen as SoundClip, Profile.Sound.Clips);
    }

    private protected override TriggerLook LookOf(Trigger t) => base.LookOf(t) with { Files = ((SoundClip)t).Files, CanPlay = true, PlayTip = "Plays the recording" };
    protected override void Play(Trigger t) => Model.PlayRecording(((SoundClip)t).File);

    // --- the source --------------------------------------------------------------------

    async Task FindDevices()
    {
        try { (_inputs, _outputs) = await AudioSettings.Find(); }
        catch (Exception e) { AddNote(NoteKind.Warning, $"The sound devices could not be read: {e.Message}"); }
        LoadSource();
    }

    protected override void LoadSource()
    {
        var (lines, hint) = AudioSettings.Source(Model, _inputs, _outputs, this, LoadSource, Ui.Button("Refresh", () => _ = FindDevices()), Number);
        _source.Content = SourceRow(hint, null, [.. lines, ("Play sounds on", AudioSettings.Output(Model, _outputs, this), null)]);
        ShowOffer(Model.Config.Profiles.All(p => p.Sound.Clips.Count == 0), "Do you have sounds in the separate SoundMacro app? Choose its SoundMacro.exe, and they come here with their macros. That app stays as it is.", () => _ = Import());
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
        if (_delete == null) return; // still being built
        _record.IsEnabled = Listener.State == ListenState.Off;
        foreach (var b in new[] { _rename, _delete }) b.IsEnabled = Chosen != null;
    }

    protected override void AddTuning(Trigger t, WrapPanel numbers, StackPanel all)
    {
        var c = (SoundClip)t;
        var length = Seconds(c.MatchSeconds, 0.1m, 3, 0.1m, v => { c.MatchSeconds = v; });
        ToolTip.SetTip(length, "How much of the start of the recording is compared. Shorter reacts sooner, longer mixes sounds up less.");
        if (_finding != c.Id) _finding = null;
        var find = Ui.Button("Find the level", () =>
        {
            _finding = c.Id;
            ShowTuning();
        }, "You play the sound a few times, and a Threshold Level that separates it from other sounds is suggested");
        find.IsEnabled = _finding == null;
        numbers.Children.Add(Ui.Row(Ui.Hint("Match length"), length, Ui.Hint("s")));
        _levels = null;
        if (_finding != null) all.Children.Add(FindLevel(c));
        var samples = Samples(c);
        samples.Children.Add(find);
        all.Children.Add(samples);
    }

    LevelPanel FindLevel(SoundClip c)
    {
        LevelPanel panel = null!;
        _levels = panel = new LevelPanel(Model, _listener, Model.Config.SoundSourceOf(Number), c, Profile.Sound.Clips, SetThreshold, () =>
        {
            // Another one may have taken its place.
            if (_levels != panel) return;
            _finding = null;
            ShowTuning();
        });
        return panel;
    }

    /// <summary>The recordings of one sound. Each can be played and taken away, and more can be added.</summary>
    WrapPanel Samples(SoundClip c)
    {
        var row = Ui.Wrap(new TextBlock { Text = "Samples", Foreground = Ui.Muted, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
        foreach (var (i, file) in c.Files.Index())
        {
            var play = Small($"▶ {i + 1}", $"Play sample {i + 1}", () => Model.PlayRecording(file));
            var parts = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Children = { play } };
            if (c.Files.Count > 1)
                parts.Children.Add(Small("✕", $"Remove sample {i + 1}", () =>
                {
                    if (!c.RemoveFile(file)) return;
                    Model.DropRecordings([file]);
                    SamplesChanged();
                }));
            row.Children.Add(new Border { Background = Ui.Line, CornerRadius = new(6), Child = parts });
        }
        if (c.Files.Count < SoundClip.MostFiles)
        {
            var record = Line("Record", () => Record(c.Id));
            var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft, Items = { record, Line("Add file", () => _ = AddFiles(c.Id)) } };
            menu.Opening += (_, _) => record.IsEnabled = Listener.State == ListenState.Off;
            var more = new Button { Content = "+ Sample", Flyout = menu };
            ToolTip.SetTip(more, $"Adds another recording of the same sound, such as one from farther away. A sound can have {SoundClip.MostFiles} of them, and the one that matches best counts.");
            row.Children.Add(more);
        }
        return row;

        static Button Small(string text, string name, Action click)
        {
            var b = Ui.Button(text, click, name);
            (b.Background, b.Padding, b.FontSize) = (Brushes.Transparent, new(8, 4), 12);
            Avalonia.Automation.AutomationProperties.SetName(b, name);
            return b;
        }

        static MenuItem Line(string text, Action act)
        {
            var line = new MenuItem { Header = text };
            // After the menu has closed, or its closing would close also what this opens.
            line.Click += (_, _) => Dispatcher.UIThread.Post(act, DispatcherPriority.Background);
            return line;
        }
    }

    void SamplesChanged()
    {
        Model.Touch();
        ShowTuning();
    }

    void Record(string? sampleOf)
    {
        _sampleOf = sampleOf;
        RecordRequested?.Invoke();
    }

    /// <summary>Adds a recording to a sound. False when that sound is gone or full.</summary>
    bool AddSample(Profile profile, string id, string file)
    {
        if (profile.Sound.Clips.Find(c => c.Id == id) is not { Files.Count: < SoundClip.MostFiles } c) return false;
        c.AddFile(file);
        if (profile == Profile && Selected != id) Select(id);
        SamplesChanged();
        return true;
    }

    void AddClip(string file, string name)
    {
        var c = new SoundClip { Id = Macro.NewId(), File = file, Name = name };
        Profile.Sound.Clips.Add(c);
        Model.Touch();
        Reload();
        Select(c.Id);
    }

    /// <summary>The person wants to record a sound, which is done in ClipMacro.</summary>
    public event Action? RecordRequested;

    /// <summary>What ClipMacro records for this page, and where the finished sound goes. The profile can change meanwhile, so it is the one of now.</summary>
    public ClipOrder Order(Action back)
    {
        var profile = Profile;
        string? sampleOf = _sampleOf;
        _sampleOf = null;
        string what = sampleOf != null && profile.Sound.Clips.Find(c => c.Id == sampleOf) is { } of ? $"Record \"{of.Name}\" once more" : "Record the sound that should run a macro";
        return new("SoundMacro", $"{what}, cut it to what should be heard, and press Done. SoundMacro keeps its first {SoundClips.LongestSaved:0} seconds, without the silence around it.",
            () => Model.Config.SoundSourceOf(Number).ToSource(), async sound =>
            {
                string file = await Task.Run(() => _listener.Save(SoundFiles.ToOneChannel(sound, SoundFeatures.Rate)));
                if (!Model.Config.Profiles.Contains(profile)) profile = Profile;
                if (sampleOf != null && AddSample(profile, sampleOf, file))
                {
                    _recordText.Text = "The sample was added. Press its number to check it.";
                    return;
                }
                var clips = profile.Sound.Clips;
                int n = 1;
                while (clips.Any(c => c.Name == $"Sound {n}")) n++;
                if (profile == Profile) AddClip(file, $"Sound {n}");
                else
                {
                    clips.Add(new SoundClip { Id = Macro.NewId(), File = file, Name = $"Sound {n}" });
                    Model.Touch();
                }
                _recordText.Text = profile == Profile ? "Saved. Press Play to check it." : $"Saved in the profile {profile.Name}, which was open when you pressed Record.";
            }, back);
    }

    /// <param name="sampleOf">The sound that gets them as samples. Null makes a new sound of each.</param>
    async Task AddFiles(string? sampleOf)
    {
        var profile = Profile;
        foreach (string path in await PickFiles("Choose sounds", true, "*.wav", "*.mp3", "*.flac", "*.ogg", "*.m4a", "*.wma"))
            try
            {
                string file = await Task.Run(() => _listener.Save(Sounds.Decode(path)));
                if (sampleOf == null) AddClip(file, Path.GetFileNameWithoutExtension(path));
                else if (!AddSample(profile, sampleOf, file))
                {
                    Model.DropRecordings([file]);
                    Model.Say($"{Path.GetFileName(path)} was not added. A sound can have {SoundClip.MostFiles} samples.");
                    return;
                }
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
    static readonly IPen Lines = new Pen(Ui.DarkLine), Curve = new Pen(new SolidColorBrush(Color.Parse("#5CB8FF")), 2), Other = new Pen(new SolidColorBrush(Color.Parse("#56606F"))),
        HitLine = new Pen(new SolidColorBrush(Color.Parse("#6FCF7C"))), Limit = new Pen(Orange, 2, new DashStyle([3, 2], 0)), Near = new Pen(new SolidColorBrush(Color.Parse("#56606F")), 1, new DashStyle([2, 3], 0));

    sealed record Track(float[] Scores, int Lead, float[] Wave, double Closest, string? ClosestName, string? Problem = null);

    readonly SoundListener _listener;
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
        SightTimer.For(this, 50, () => { if (IsEffectivelyVisible && listener.State != ListenState.Off) InvalidateVisual(); });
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
        string key = clip == null ? "" : $"{string.Join(' ', clip.Files)} {clip.MatchSeconds} {string.Join(' ', all.Select(c => string.Join(' ', c.Files) + c.Name))}";
        if (key != _key)
        {
            (_key, _track) = (key, null);
            if (clip != null)
            {
                var (mine, others) = (clip.Copy(), all.Where(c => c != clip).Select(c => c.Copy()).ToList());
                Task.Run(() => Work(mine, others, () => _key == key)).ContinueWith(t => Dispatcher.UIThread.Post(() =>
                {
                    if (_key != key) return;
                    _track = t.Result;
                    InvalidateVisual();
                }), TaskContinuationOptions.OnlyOnRanToCompletion);
            }
        }
        InvalidateVisual();
    }

    static float[] Read(string file) => Wav.Read(Path.Combine(Paths.Recordings, file), SoundFeatures.Rate);
    static List<SoundTemplate> Templates(SoundClip c) => [.. c.Files.Select(f => SoundTemplate.From(Read(f), c.MatchSeconds))];

    /// <summary>The other sound that is most like this one, and how well it matches. Takes a while.</summary>
    /// <param name="wanted">False when nobody waits for the answer any more.</param>
    internal static (string? Name, double Score) Closest(SoundClip clip, IReadOnlyList<SoundClip> others, Func<bool> wanted)
    {
        var templates = Templates(clip);
        (string? Name, double Score) closest = (null, 0);
        foreach (var o in others)
            foreach (string file in o.Files)
            {
                if (!wanted()) return closest;
                try
                {
                    double best = SoundMatcher.Track(templates, Read(file)).Scores.Max();
                    if (closest.Name == null || best > closest.Score) closest = (o.Name, best);
                }
                // A broken one is told about when listening starts.
                catch (Exception e) when (e is IOException or InvalidDataException) { }
            }
        return closest;
    }

    static Track? Work(SoundClip clip, IReadOnlyList<SoundClip> others, Func<bool> wanted)
    {
        try
        {
            var x = Read(clip.File);
            var (scores, lead) = SoundMatcher.Track(Templates(clip), x);
            float loudest = Math.Max(1e-9f, x.Max(Math.Abs));
            float[] wave = [.. x.Chunk(SoundFeatures.Hop).Select(c => c.Max(Math.Abs) / loudest)];
            var closest = Closest(clip, others, wanted);
            return wanted() ? new(scores, lead, wave, closest.Score, closest.Name) : null;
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
            dc.DrawText(Text(v == 0.5 ? "0.5" : $"{v:0}", Ui.DarkMuted), new Point(10, Y(v) - 8));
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
        else dc.DrawText(Text("Record a sound to see how well it matches", Ui.DarkMuted), new Point(a.Left + 6, a.Center.Y));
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
