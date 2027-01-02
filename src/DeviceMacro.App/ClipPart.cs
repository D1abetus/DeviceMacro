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

/// <summary>Another part wants a sound: it is recorded and edited here, and given to that part when it is ready.</summary>
/// <param name="Source">What is recorded, instead of what is chosen here.</param>
/// <param name="Done">Takes the finished sound. Its errors are shown here, so that the sound can be corrected.</param>
/// <param name="Back">Goes back to the part.</param>
public sealed record ClipOrder(string For, string Text, Func<AudioSource> Source, Func<SoundData, Task> Done, Action Back);

/// <summary>ClipMacro: records, edits and converts sound clips.</summary>
public sealed partial class ClipPart : AppPart
{
    /// <summary>What is open. File is null until it has one, and Saved tells whether the file has all the edits.</summary>
    internal sealed record Doc(SoundData Sound, SoundPeaks Peaks, string Name, string? File, bool Saved, Shape? Shape = null)
    {
        public SoundTags Tags { get; init; } = SoundTags.None;
        public IReadOnlyList<SoundLabel> Labels { get; init; } = [];
        /// <summary>How the chosen track is heard with the others, the other tracks, and the place of the chosen one among them.</summary>
        public TrackMix Mix { get; init; } = new();
        public IReadOnlyList<Lane> Others { get; init; } = [];
        public int Place { get; init; }
        /// <summary>How many decibels the music goes down under speech.</summary>
        public double Duck { get; init; } = TrackMixer.UsualDuck;
        /// <summary>The sound that is in the file. While it is the same, only the metadata has to be saved.</summary>
        public WeakReference<SoundData>? InFile { get; init; }
        public bool SoundIsInFile => InFile != null && InFile.TryGetTarget(out var s) && ReferenceEquals(s, Sound);
    }

    /// <summary>The sound as it was before the envelope, and the points of it. They can be moved until something else is changed.</summary>
    internal sealed record Shape(SoundData Sound, SoundPeaks Peaks, IReadOnlyList<EnvelopePoint> Points);

    /// <summary>One tab: what is open in it, its own Undo, and the place where it was left.</summary>
    internal sealed class Tab
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public Doc? Doc { get; set; }
        /// <summary>The version that there is a copy of for a crash.</summary>
        public Doc? Kept { get; set; }
        public List<Doc> Past { get; } = [];
        public List<Doc> Future { get; } = [];
        public int From { get; set; }
        public int To { get; set; }
        public double First { get; set; }
        /// <summary>0 until it has been left once. Then all of it shows.</summary>
        public double Shown { get; set; }
        public bool Empty => Doc is not { Sound.Length: > 0 };
        public bool Saved => Doc?.Saved ?? true;

        (SoundPeaks Of, IImage Picture)? _picture;
        public IImage? Picture => Empty ? null : (_picture is { } p && p.Of == Doc!.Peaks ? p : (_picture = (Doc!.Peaks, WaveView.Small(Doc.Sound, Doc.Peaks))).Value).Picture;
    }

    /// <summary>Edits that can be undone keep the old sound in memory, so there is a limit.</summary>
    const long UndoBytes = 600_000_000;

    readonly AppModel _model;
    readonly WaveView _view = new();
    readonly ScrollBar _scroll = new() { Orientation = Orientation.Horizontal, AllowAutoHide = false, Minimum = 0 };
    readonly ContentControl _source = new();
    readonly StartScreen _begin;
    readonly TextBlock _about = Ui.Hint(""), _now = new() { FontSize = 26, Text = "0:00.000", VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center }, _length = Ui.Hint("");
    readonly TextBox _from = new() { Width = 104 }, _to = new() { Width = 104 };
    readonly LevelMeter _heard = new(false), _played = new(false);
    readonly SelectableTextBlock _tell = new() { TextWrapping = TextWrapping.Wrap };
    readonly Button _record, _pause, _stop, _start, _end, _zoomPart, _play, _playPart, _undo, _redo, _settings, _paste, _all, _selectTool, _envelopeTool, _stretchTool, _newTab, _last;
    readonly Menu _menu = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly MenuItem _menuUndo, _menuRedo, _menuPaste, _menuPlay, _menuPlayPart, _menuPause, _menuStop, _menuRecord, _menuSettings, _clearEnvelope, _menuClose, _menuNewTab, _menuLast, _menuText, _menuAddTrack, _menuStart, _menuDuck, _menuRemoveTrack;
    readonly Control[] _needSound, _needSelection, _needRest;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    readonly PartTabs _tabRow = new() { OneRow = true };
    readonly List<Tab> _tabs = [new()];
    /// <summary>The tab that shows. Everything on the page is for it.</summary>
    Tab _tab;
    IReadOnlyList<PartTab> _tabsShown = [];
    List<Doc> _past => _tab.Past;
    List<Doc> _future => _tab.Future;
    Doc? _doc { get => _tab.Doc; set => _tab.Doc = value; }
    readonly List<float> _levels = [];
    readonly BoostLevels _boosted = new();
    IReadOnlyList<string> _inputs = [], _outputs = [];
    SoundData? _noiseSample;
    /// <summary>Cancels a long work that can be stopped.</summary>
    CancellationTokenSource? _job;
    /// <summary>The last separated part and its vocals. The other half of it is ready at once.</summary>
    (SoundData Of, int From, int To, SoundData All, SoundData Vocals)? _separated;
    NoiseStrength _strength = NoiseStrength.Normal, _echoStrength = NoiseStrength.Normal;
    readonly double[] _bands = [.. Equalizer.Presets[0].Decibels];
    double _decibels = 3, _speed = 100, _quiet = 1, _silent = -40, _longest = 0.5, _stay = 0.2;
    /// <summary>A slower sound does not get lower.</summary>
    bool _keepPitch = true;
    bool _busy, _recording, _scrolling;
    /// <summary>The page in the main window. The clips that buttons and macros record open there.</summary>
    readonly bool _first;
    readonly List<Action> _leave = [];
    /// <summary>A finished recording that has not been opened yet.</summary>
    (string File, string? Note, bool Mine)? _recorded;
    /// <summary>The recording that shows here now. Null for a moment when this page has just asked for one.</summary>
    ClipTake? _take;
    /// <summary>The next recording goes into this sound, at this place. Null when it is opened as a sound of its own.</summary>
    (SoundData To, int At, bool Track)? _addTo;
    /// <summary>The question about what is done with the open sound when Record is pressed.</summary>
    Flyout? _asking;
    ClipOrder? _order;
    /// <summary>What was open before the order. It comes back afterwards.</summary>
    Doc? _before;
    readonly Border _orderBar = new() { Background = Ui.Banner, CornerRadius = new(6), Padding = new Thickness(12, 8), IsVisible = false };
    readonly TextBlock _orderText = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly Button _done;
    CancellationTokenSource? _playing;
    /// <summary>What plays now, and what is left of it after a pause.</summary>
    (int From, int To) _part;
    (int From, int To)? _paused;
    /// <summary>What is heard of it, for the meter.</summary>
    SoundData? _sounding;

    public override string Title => "ClipMacro";
    public override PartIcon NewIcon() => new ClipIcon();
    protected override Page? Open => null;

    public WaveView View => _view;
    public SoundData? Sound => _doc?.Sound;
    public string? OpenFile => _doc?.File;
    public IReadOnlyList<SoundLabel> Labels => _doc?.Labels ?? [];
    /// <summary>Also the sounds in the other tabs.</summary>
    public bool Saved => _tabs.All(t => t.Saved);
    public bool Busy => _busy;
    /// <summary>Another tab can be shown or opened. A recording, a long work and a sound for another part hold the page.</summary>
    public bool Free => !_busy && !_recording && _order == null;
    public int TabCount => _tabs.Count;
    public string Told => _tell.Text ?? "";

    /// <summary>Another window was asked for.</summary>
    public event Action? NewWindow;
    /// <summary>A tab was taken out of here, and needs a window of its own.</summary>
    internal event Action<Tab>? TabTaken;
    /// <summary>A new recording was asked for in another window, so that the sound here stays open.</summary>
    public event Action? RecordBeside;
    /// <summary>What is open, for the title of the window.</summary>
    public event Action<string>? NameChanged;

    /// <param name="first">False for the pages in the extra windows.</param>
    public ClipPart(AppModel model, bool first = true)
    {
        (_model, _first, _tab) = (model, first, _tabs[0]);
        _record = ClipTools.Tool("Record", ClipTools.Record, "Records a new clip", StartRecording, true, new SolidColorBrush(Color.Parse("#EF5350")));
        _last = ClipTools.Tool("Last 30 s", ClipTools.Last, "Opens the last 30 seconds that were heard, so that they can be saved", TakeLast, true, new SolidColorBrush(Color.Parse("#B794F6")));
        _pause = ClipTools.Tool("Pause", ClipTools.Pause, "", Pause, true);
        _stop = ClipTools.Tool("Stop", ClipTools.Stop, "Stops playing or recording", Stop, true);
        _start = ClipTools.Tool("To start", ClipTools.Start, "Takes the cursor to the start (Home)", () => GoTo(0), true);
        _end = ClipTools.Tool("To end", ClipTools.End, "Takes the cursor to the end (End)", () => GoTo(int.MaxValue), true);
        var green = new SolidColorBrush(Color.Parse("#3CCB7F"));
        _play = ClipTools.Tool("Play", ClipTools.Play, "Plays everything from the start, or goes on after a pause", PlayAll, true, green);
        _playPart = ClipTools.Tool("Selection", ClipTools.PlayPart, "Plays only what is selected", () => Play(true), true, green);
        Avalonia.Automation.AutomationProperties.SetName(_playPart, "Play selection");
        _undo = ClipTools.Tool("Undo", ClipTools.Undo, "Ctrl+Z", Undo);
        _redo = ClipTools.Tool("Redo", ClipTools.Redo, "Ctrl+Y", Redo);

        var cut = ClipTools.Tool("Cut", ClipTools.Cut, "Takes the selection away and keeps it for Paste (Ctrl+X)", Cut);
        var copy = ClipTools.Tool("Copy", ClipTools.Copy, "Keeps the selection for Paste, also into another sound (Ctrl+C)", Copy);
        _paste = ClipTools.Tool("Paste", ClipTools.Paste, "Puts what was cut or copied at the cursor, or in place of the selection (Ctrl+V)", Paste);
        var delete = ClipTools.Tool("Delete", ClipTools.Delete, "Takes the selection away (Delete)", Delete);
        var keep = ClipTools.Tool("Keep only selection", ClipTools.Keep, "Takes away everything around the selection", KeepOnly);
        var silence = ClipTools.Tool("Silence", ClipTools.Silence, "Makes the selection silent", Silence);
        var zoomIn = ClipTools.Tool("Zoom in", ClipTools.ZoomIn, "Ctrl and the mouse wheel do the same", () => _view.Zoom(0.5));
        var zoomOut = ClipTools.Tool("Zoom out", ClipTools.ZoomOut, "Ctrl and the mouse wheel do the same", () => _view.Zoom(2));
        _zoomPart = ClipTools.Tool("Show selection", ClipTools.ZoomPart, "Fits the selection to the window", LookAtSelection);
        _all = ClipTools.Tool("Show all", ClipTools.ZoomAll, "Fits the whole sound to the window", () => _view.Look(0, double.MaxValue));

        _selectTool = ClipTools.Tool("Selection tool", ClipTools.SelectTool, "Drag over the curve to select a part (F1)", () => Use(WaveTool.Select));
        _envelopeTool = ClipTools.Tool("Envelope tool", ClipTools.Envelope, "Changes the volume over time: click the curve to make points, and drag them up or down (F2)", () => Use(WaveTool.Envelope));
        _stretchTool = ClipTools.Tool("Stretch tool", ClipTools.Longer, "Drag the end of the box: longer makes the sound slower, shorter makes it faster (F3)", () => Use(WaveTool.Stretch));

        var removeSilence = ClipTools.Tool("Remove silence", ClipTools.RemoveSilence, "Shortens the long silent parts, in the selection or in everything", AskPauses);

        var addLabel = ClipTools.Tool("Add label", ClipTools.Label, "Puts a text or a comment at the cursor, or over the selection (Ctrl+B)", () => AskLabel());
        var menuLabel = Item("Add label…", () => AskLabel(), "Ctrl+B", "Puts a text or a comment at the cursor, or over the selection. Click a label twice to change it.");
        var level = ClipTools.Tool("Auto normalize", ClipTools.AutoLevel, "Sets the selection, or everything, to a good loudness by itself, without breaking up", AutoLevel);

        _menuClose = Item("Close", Close, "Ctrl+W", "Closes the tab that is open");
        _newTab = ClipTools.Tool("New tab", "M10,3 V17 M3,10 H17", "For another sound, beside this one (Ctrl+T)", NewTab);
        _menuNewTab = Item("New tab", NewTab, "Ctrl+T", "For another sound, beside this one");
        _tabRow.Chosen += key => Go((Tab)key);
        _tabRow.CloseAsked += key => CloseTab((Tab)key);
        _tabRow.WindowAsked += key => TakeOut((Tab)key);
        _tabRow.Moved += (key, before) =>
        {
            _tabs.Remove((Tab)key);
            _tabs.Insert(before is Tab b ? _tabs.IndexOf(b) : _tabs.Count, (Tab)key);
            ShowTabs();
        };

        // Everything is in the menus, and what is used most is also in the buttons below them.
        MenuItem open = Item("Open…", () => _ = PickAndOpen(), "Ctrl+O", "Opens a sound, or takes the sound of a video such as MP4. Each one gets a tab."),
            save = Item("Save", () => _ = Save(), "Ctrl+S", "Saves the edits to the same file. A new sound asks for a place."),
            saveAs = Item("Save as…", () => _ = SaveAs(), "Ctrl+Shift+S", "Saves to a place, name and file type that you choose. The sound that was opened stays as it is."),
            export = Sub("Export as", [.. Kinds.Append(OwnKind).Select(k => Item(k.Name, () => _ = PickAndSave(k.Kind)))]),
            convert = Sub("Convert files to", [.. Kinds.Select(k => Item(k.Name, () => _ = PickAndConvert(k.Kind), null, "Makes copies of sounds or videos beside the originals, without opening them here"))]),
            macro = Item("Make a macro", () => _ = MakeMacro(), null, "Makes a macro that plays this sound, which you can then choose for any button");
        _menuUndo = Item("Undo", Undo, "Ctrl+Z");
        _menuRedo = Item("Redo", Redo, "Ctrl+Y");
        _menuPaste = Item("Paste", Paste, "Ctrl+V");
        MenuItem menuCut = Item("Cut", Cut, "Ctrl+X"), menuCopy = Item("Copy", Copy, "Ctrl+C"), menuDelete = Item("Delete", Delete, "Delete"), menuKeep = Item("Keep only selection", KeepOnly), menuSilence = Item("Silence", Silence), menuAddSilence = Item("Add silence…", AskSilence, null, "Puts silence before the start, after the end or at the cursor");
        MenuItem all = Item("All", () => _view.Select(0, _doc?.Sound.Length ?? 0), "Ctrl+A"), none = Item("None", () => _view.Select(_view.From, _view.From)),
            before = Item("From start to cursor", () => _view.Select(0, _view.From)), after = Item("From cursor to end", () => _view.Select(_view.To, _doc?.Sound.Length ?? 0));
        MenuItem closer = Item("Zoom in", () => _view.Zoom(0.5)), farther = Item("Zoom out", () => _view.Zoom(2)), lookPart = Item("Show selection", LookAtSelection), lookAll = Item("Show all", () => _view.Look(0, double.MaxValue));
        _menuPlay = Item("Play", PlayAll);
        _menuPlayPart = Item("Play selection", () => Play(true));
        _menuStop = Item("Stop", Stop);
        _menuPause = Item("Play or pause", PlayOrPause, "Space", "Plays the selection, or from the cursor when nothing is selected. After a pause it goes on from the same place.");
        MenuItem toStart = Item("To start", () => GoTo(0), "Home"), toEnd = Item("To end", () => GoTo(int.MaxValue), "End");
        _menuRecord = Item("Record", StartRecording);
        _menuSettings = Item("Settings…", ShowSettings);
        _menuLast = Item("Open the last 30 seconds", TakeLast, null, "What was heard just now. It has to be turned on first, and then it is kept only in the memory.");
        _menuText = Item("Speech to text…", AskText, null, "Writes down what is said in this sound or in another recording, with the times");
        if (model.Speech == null) _menuText.IsVisible = false;
        _menuAddTrack = Item("Add a track from a file…", () => _ = PickTracks(), null, "Puts music or another sound under this one. Both are heard together.");
        MenuItem recordTrack = Item("Record on a new track", () => RecordOver(ClipOver.NewTrack), null, "The recording starts at the cursor, and this sound stays as it is"), partTrack = Item("Selection to a new track", SelectionToTrack, null, "It stays at the same time, but can then be edited and made louder or quieter apart");
        _menuStart = Item("Track starts at…", AskStart, null, "Moves the whole track later or earlier");
        _menuDuck = Item("How much quieter under speech…", AskDuck, null, "For the tracks with Quieter under speech");
        _menuRemoveTrack = Item("Remove the track", () => RemoveTrack(_doc?.Place ?? 0), null, "Takes the chosen track away. Undo brings it back.");
        _clearEnvelope = Item("Clear envelope", () => ChangeEnvelope([]), null, "Takes all the points away, and the volume is as it was before them");
        MenuItem[] effects =
        [
            Item("Fade in", () => Fade(true), null, "Starts quietly. Without a selection it is the first second."),
            Item("Fade out", () => Fade(false), null, "Ends quietly. Without a selection it is the last second."),
            Item("Volume boost", () => Edit((s, from, to) => (SoundEdit.Boost(s, from, to, 6), from, to)), null, "Makes it clearly louder (6 dB) each time. The loudest moments are held back, so that it does not break up."),
            Item("Change volume…", AskVolume, null, "Louder or quieter by a number"),
            Item("Auto normalize", AutoLevel, null, "Sets it to a good loudness by itself, the same as in music services. All clips done with this sound equally loud."),
            Item("Normalize", () => Edit((s, from, to) => (SoundEdit.Normalize(s, from, to), from, to)), null, "Makes it as loud as it can be without breaking up"),
            Item("Bass boost", () => Edit((s, from, to) => (Equalizer.Apply(s, from, to, Equalizer.Presets[0].Decibels), from, to)), null, "More bass each time. Equalizer has more choices."),
            Item("Equalizer…", AskEqualizer, null, "More or less bass, middle and treble"),
            Item("Reduce noise…", AskNoise, null, "Takes away steady noise such as a fan, hum or hiss"),
            Item("Remove hum", () => Edit((s, from, to) => (Dehum.Apply(s, from, to), from, to)), null, "Takes away the low hum of the mains, 50 or 60 Hz, and hardly touches anything else"),
            Item("Remove reverb…", AskReverb, null, "Makes the echo of a room quieter"),
            Item("Remove breaths", Breaths, null, "Makes the breaths between the words as quiet as the room"),
            Item("Remove silence…", AskPauses, null, "Shortens the long silent parts"),
            Item("Remove clicks and crackle", Repair, null, "Takes away clicks and pops, and crackle such as on an old record. If one stays, zoom in, select only the click and choose this again.")
        ];
        var speed = Item("Change speed…", AskSpeed, null, "Slower or faster by a number, also only the selection");
        var clipping = new MenuItem { Header = "Show clipping", ToggleType = MenuItemToggleType.CheckBox, IsChecked = _view.ShowClipping = model.Config.ShowClipping };
        ToolTip.SetTip(clipping, "Shows in red where the sound is too loud, so that it breaks up");
        clipping.PropertyChanged += (_, e) =>
        {
            if (e.Property != MenuItem.IsCheckedProperty) return;
            model.Config.ShowClipping = clipping.IsChecked;
            foreach (var v in Views) v.ShowClipping = clipping.IsChecked;
            model.Touch();
        };
        var spectrum = new MenuItem { Header = "Show frequencies", ToggleType = MenuItemToggleType.CheckBox, IsChecked = _view.ShowSpectrum = model.Config.ShowSpectrum };
        ToolTip.SetTip(spectrum, "Shows the frequencies in colors in place of the curve. A hum is a line at the bottom, and a whistle a line higher up.");
        spectrum.PropertyChanged += (_, e) =>
        {
            if (e.Property != MenuItem.IsCheckedProperty) return;
            model.Config.ShowSpectrum = spectrum.IsChecked;
            foreach (var v in Views) v.ShowSpectrum = spectrum.IsChecked;
            model.Touch();
        };
        var window = Item("New window", () => NewWindow?.Invoke(), "Ctrl+N", "Opens another window with a sound of its own. What is copied in one can be pasted in the other.");
        var metadata = Item("Metadata…", AskTags, null, "The title, artist, album and other texts that are saved in the file");
        var voice = Item("Voice changer…", AskVoice, null, "Higher or lower, a robot, an echo, a radio or backwards");
        var vocals = Item("Separate vocals…", AskVocals, null, "Takes the singing apart from the music");
        if (model.Vocals == null) vocals.IsVisible = false;
        foreach (var menu in new[]
        {
            Sub("File", _menuNewTab, window, open, _menuClose, save, saveAs, export, metadata, new Separator(), convert, _menuText, macro),
            Sub("Edit", _menuUndo, _menuRedo, new Separator(), menuCut, menuCopy, _menuPaste, menuDelete, new Separator(), menuKeep, menuSilence, menuAddSilence, new Separator(), menuLabel),
            Sub("Select", all, none, new Separator(), before, after),
            Sub("View", closer, farther, new Separator(), lookPart, lookAll, new Separator(), spectrum, clipping),
            Sub("Track", _menuAddTrack, recordTrack, partTrack, new Separator(), _menuStart, _menuDuck, new Separator(), _menuRemoveTrack),
            Sub("Transport", _menuPlay, _menuPlayPart, _menuPause, _menuStop, new Separator(), toStart, toEnd, new Separator(), _menuRecord, _menuLast, _menuSettings),
            Sub("Effect", [.. effects[..6], new Separator(), .. effects[6..8], new Separator(), .. effects[8..], vocals, new Separator(), voice, new Separator(), Item("Envelope tool", () => Use(WaveTool.Envelope), "F2", "Changes the volume over time with points on the curve"), _clearEnvelope, new Separator(),
                Item("Stretch tool", () => Use(WaveTool.Stretch), "F3", "Makes the sound slower or faster by dragging the end of its box"), speed])
        }) _menu.Items.Add(menu);
        // Or the next Space would open the menu again instead of playing.
        _menu.Closed += (_, _) => _view.Focus();

        _needSelection = [cut, copy, delete, keep, silence, _zoomPart, menuCut, menuCopy, menuDelete, menuKeep, menuSilence, none, lookPart, partTrack];
        _needSound = [zoomIn, zoomOut, _all, _start, _end, _from, _to, save, saveAs, export, macro, all, before, after, closer, farther, lookAll, toStart, toEnd, speed, vocals, metadata, removeSilence, level, addLabel, menuLabel, menuAddSilence, voice, _menuAddTrack, recordTrack, .. effects];
        _needRest = [open, convert, _menuText];
        _view.EnvelopeChanged += ChangeEnvelope;
        _view.Stretched += Stretch;
        _view.LabelOpened += AskLabel;
        _view.CloseAsked += () => { if (TrackCount > 1) RemoveTrack(_doc!.Place); else Close(); };

        _view.SelectionChanged += () =>
        {
            // Another place was chosen, or the sound changed.
            EndPause();
            ShowPlace();
        };
        _view.ViewChanged += () =>
        {
            Follow(_view);
            _scrolling = true;
            (_scroll.Minimum, _scroll.Maximum, _scroll.ViewportSize, _scroll.LargeChange, _scroll.SmallChange, _scroll.Value) = (_view.FirstLeast, _view.FirstMost, _view.Shown, _view.Shown * 0.9, _view.Shown / 10, _view.First);
            _scroll.IsVisible = _scroll.Maximum - _scroll.Minimum > 1;
            _scrolling = false;
        };
        _scroll.ValueChanged += (_, e) => { if (!_scrolling) _view.Look(e.NewValue, _view.Shown); };

        // Placed as in Audacity: playing and recording on the left, then editing and zoom, and the meters on the right.
        // Below them the curve, and the time and the selection at the bottom.
        _settings = new Button { Content = "Settings", FontSize = 11, Padding = new Thickness(8, 3), Width = 156, HorizontalContentAlignment = HorizontalAlignment.Center };
        ToolTip.SetTip(_settings, "The input, channels, quality and sound activation of recordings, where they go, the output that ClipMacro plays on, and the shortcuts");
        _settings.Click += (_, _) => ShowSettings();
        _begin = NewStart();
        var from = new StackPanel { Spacing = 6, Children = { _source, _settings } };
        var tools = Ui.Row(Ui.Row(_play, _playPart, _pause, _stop, _start, _end, _record, _last), ClipTools.TwoRows(_selectTool, _envelopeTool, _stretchTool, removeSilence, level, addLabel), ClipTools.TwoRows(cut, copy, _paste, delete, keep, silence, _undo, _redo), ClipTools.TwoRows(zoomIn, zoomOut, _zoomPart, _all), from);
        tools.Spacing = 10;
        ((StackPanel)tools.Children[0]).Spacing = 4;
        var meters = new Grid { Width = 190, ColumnDefinitions = new("30,*"), RowDefinitions = new("Auto,Auto"), ColumnSpacing = 8, RowSpacing = 4 };
        foreach (var (i, (name, meter)) in new[] { ("Rec", _heard), ("Play", _played) }.Index())
        {
            var label = Ui.Hint(name);
            label.FontSize = 13;
            meter.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(meter, i == 0 ? "How loud the recording is, after Volume boost. Yellow starts at -12 dB, and red at -3 dB is close to too loud. Settings > Audio can test the level without recording." : "How loud the sound that plays is. Yellow starts at -12 dB, and red at -3 dB is close to too loud.");
            Grid.SetRow(label, i);
            Grid.SetRow(meter, i);
            Grid.SetColumn(meter, 1);
            meters.Children.AddRange([label, meter]);
        }
        foreach (var (box, name) in new[] { (_from, "Selection start"), (_to, "Selection end") })
        {
            Avalonia.Automation.AutomationProperties.SetName(box, name);
            ToolTip.SetTip(box, "Write a time, such as 1:02.5, and press Enter");
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) TakeTimes(); };
            box.LostFocus += (_, _) => TakeTimes();
        }
        var time = new Border { Background = Ui.Well, CornerRadius = new(6), Width = 170, Height = 48, Child = _now };
        ToolTip.SetTip(time, "Where the cursor, the playing or the recording is");
        // Always as wide, so that nothing moves while the text changes during a recording.
        (_about.Width, _about.FontSize, _about.VerticalAlignment) = (170, 13, VerticalAlignment.Center);
        var levels = Ui.Row(meters, _about);
        levels.Spacing = 16;
        // The meters go below the rest when the window is narrow.
        var bottom = new EndsPanel { Children = { Ui.Row(time, Ui.Hint("Selection"), _from, Ui.Hint("–"), _to, _length), new Panel(), levels } };
        var grid = new Grid
        {
            RowDefinitions = new("Auto,*,Auto,Auto,Auto"), RowSpacing = 10,
            Children = { tools, new Panel { Children = { _lanes, _begin } }, _scroll, bottom, _tell }
        };
        foreach (var (i, c) in grid.Children.Index()) Grid.SetRow(c, i);

        var title = new TextBlock { Text = Title, FontSize = 20, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
        (_newTab.Width, _newTab.Height, _newTab.CornerRadius, _newTab.Margin, _newTab.VerticalAlignment) = (34, 36, new(9), new Thickness(8, 0, 0, 0), VerticalAlignment.Center);
        _tabRow.VerticalAlignment = VerticalAlignment.Center;
        // Right after the last tab, and always in sight also when the tabs don't fit.
        var tabs = new DockPanel { Margin = new Thickness(12, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Children = { Docked(_newTab, Dock.Right), _tabRow } };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10), Children = { Docked(title, Dock.Left), Docked(_menu, Dock.Left), tabs }, MinHeight = 50 };
        _done = Ui.Button("Done", () => _ = Finish());
        _done.Classes.Add("accent");
        _orderBar.Child = new DockPanel { Children = { Docked(Ui.Row(_done, Ui.Button("Cancel", CancelOrder)), Dock.Right), _orderText } };
        _orderText.Margin = new Thickness(0, 0, 12, 0);
        // On top of everything else on the page, and without room when there is no order.
        var main = Ui.Card(new DockPanel { Children = { Docked(_orderBar, Dock.Top), Docked(_left, Dock.Top), grid } });
        _orderBar.Margin = new Thickness(0, 0, 0, 10);
        Grid.SetRow(main, 1);
        Content = new Grid { RowDefinitions = new("Auto,*"), Children = { head, main } };

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            bool fits = !_busy && !_recording && FilesIn(e).Count > 0;
            e.DragEffects = fits ? DragDropEffects.Copy : DragDropEffects.None;
            _view.Drop = fits && _doc is { Sound.Length: > 0 } && !OnTabs(e) ? PlaceOf(e) : null;
            e.Handled = true;
        });
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => _view.Drop = null);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            _view.Drop = null;
            e.Handled = true;
            if (FilesIn(e) is not { Count: > 0 } files) return;
            if (OnTabs(e)) _ = OpenTabs(files);
            else _ = Add(files, PlaceOf(e));
        });
        void Used(object? sender, EventArgs e) => model.ClipParts.Use(this);
        Window? inside = null;
        IDisposable? host = null;
        AttachedToVisualTree += (_, _) =>
        {
            _timer.Start();
            _ = FindDevices();
            if (_first && !_left.IsVisible) ShowLeft();
            OpenRecorded();
            inside = TopLevel.GetTopLevel(this) as Window;
            // In the tray the window is still there, but not in sight.
            host = inside?.GetObservable(IsVisibleProperty).Subscribe(new MacroEditor.Seen(on =>
            {
                _inSight = on;
                TellShortcuts();
            }));
            if (inside != null) inside.Activated += Used;
            // One that opens minimized is not used yet, so the shortcuts stay with the window that was used last.
            if (_inSight && inside is not { WindowState: WindowState.Minimized }) model.ClipParts.Use(this);
            model.Changed += ShowTips;
            ShowTips();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _timer.Stop();
            _playing?.Cancel();
            host?.Dispose();
            if (inside != null) inside.Activated -= Used;
            model.Changed -= ShowTips;
            _inSight = false;
            TellShortcuts();
        };
        AddHandler(PointerPressedEvent, Used, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        _timer.Tick += (_, _) => Tick();
        _keep.Tick += (_, _) =>
        {
            _keep.Stop();
            _ = KeepCopies();
        };
        void SoundsChanged(object? from) { if (from != this) LoadSource(); }
        model.SoundsChanged += SoundsChanged;
        model.SoundCopied += ShowButtons;
        _leave.Add(() =>
        {
            model.SoundsChanged -= SoundsChanged;
            model.SoundCopied -= ShowButtons;
        });
        if (model.Clips is { } clips)
        {
            // Each window has its own recording. Those of buttons and macros show on the first page while nothing is open there, and never cover an open sound.
            void Started(ClipTake take) => Dispatcher.UIThread.Post(() =>
            {
                if (take.By == this) _take = take;
                else if (take.By == null && _first && !_recording && !_busy && _doc == null && clips.Takes.Contains(take)) ShowRecording(take);
            });
            void Saved(ClipTake take, string path, string? why) => Dispatcher.UIThread.Post(() =>
            {
                if (_recording && _take == take) EndRecording();
                else ShowButtons();
                bool mine = take.By == this;
                // What a step wants to open or save is not taken here, see MainWindow.
                if (!mine && (take.By != null || !_first || take.End != null)) return;
                _recorded = (path, why, mine);
                OpenRecorded();
            });
            void Failed(ClipTake take, string why)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (!_recording || _take != take) return;
                    EndRecording();
                    Tell(why, true);
                });
            }
            void Paused(ClipTake take) => Dispatcher.UIThread.Post(() => { if (_take == take) ShowButtons(); });
            clips.Started += Started;
            clips.PauseChanged += Paused;
            clips.Saved += Saved;
            clips.Failed += Failed;
            _leave.Add(() =>
            {
                clips.Started -= Started;
                clips.PauseChanged -= Paused;
                clips.Saved -= Saved;
                clips.Failed -= Failed;
            });
        }
        LoadSource();
        Use(WaveTool.Select);
        ShowDoc(true);
    }

    static readonly (string Name, string Kind)[] Kinds = [("WAV (exact, larger file)", "wav"), ("MP3 (small file)", "mp3"), ("M4A / AAC (small file)", "m4a"), ("FLAC (exact, smaller than WAV)", "flac")];

    /// <summary>The format of the recordings, when nothing else is chosen.</summary>
    static readonly (string Name, string Kind) OwnKind = ("ClipMacro (exact, keeps the tracks and labels)", ClipProject.Ending[1..]);
    string UsualKind => _model.Config.ClipMp3 ? "mp3" : "wav";

    static MenuItem Item(string text, Action act, string? keys = null, string? tip = null)
    {
        // The keys only show here. OnKey listens to them.
        var item = new MenuItem { Header = text, InputGesture = keys == null ? null : KeyGesture.Parse(keys) };
        if (tip != null) ToolTip.SetTip(item, tip);
        // The menu closes first, or it would take a small window that opens with it.
        item.Click += (_, _) => Dispatcher.UIThread.Post(act);
        return item;
    }

    static MenuItem Sub(string text, params Control[] items)
    {
        var sub = new MenuItem { Header = text };
        foreach (var i in items) sub.Items.Add(i);
        return sub;
    }

    static Control Docked(Control c, Dock to)
    {
        DockPanel.SetDock(c, to);
        return c;
    }

    void Tell(string text, bool wrong = false) => (_tell.Text, _tell.Foreground) = (text, wrong ? Ui.Warning : Ui.Muted);

    // --- what shows --------------------------------------------------------------------

    async Task FindDevices()
    {
        try { (_inputs, _outputs) = await AudioSettings.Find(); }
        catch (Exception e) { Tell($"The sound devices could not be read: {e.Message}", true); }
        LoadSource();
    }

    void LoadSource()
    {
        if (_order is { } order)
        {
            var what = Ui.Hint($"Records what {order.For} listens to");
            what.Width = 156;
            _source.Content = what;
            ShowButtons();
            return;
        }
        var box = AudioSettings.RecordFrom(_model, _inputs, _outputs, this, "Same as the audio input");
        box.Width = 156;
        ToolTip.SetTip(box, "What Record records");
        _source.Content = box;
        ShowButtons();
    }

    const string TooLoud = "It is too loud in some places, so it will break up. Choose Effect > Normalize, or lower the volume.";

    /// <summary>The same settings as on the home page. Buttons and macros record with them too.</summary>
    void ShowSettings() => _ = new ClipSettingsWindow(_model, _inputs, _outputs).Open(_settings);

    void ShowDoc(bool whole, int from = 0, int to = 0)
    {
        ShowLanes();
        _keep.Stop();
        _keep.Start();
        _view.Show(_doc?.Sound, _doc?.Peaks, from, to, whole, _doc?.Shape?.Peaks, _doc?.Shape?.Points);
        _view.Labels = _doc?.Labels ?? [];
        if (_doc is { } d)
        {
            _view.Title = d.Others.Count > 0 ? d.Mix.Name : d.Name;
            string about = $"{WaveView.Time((double)WholeLength(d) / d.Sound.Rate)} · {(d.Others.Count > 0 ? $"{d.Others.Count + 1} tracks · " : "")} {(d.Sound.Channels.Length == 2 ? "stereo" : "mono")}\n{(d.Sound.Rate / 1000.0).ToString("0.###", CultureInfo.InvariantCulture)} kHz · {(d.Saved ? "saved" : "not saved")}";
            _about.Text = about;
            bool tooLoud = d.Peaks.Loudest > 1.0001f;
            if (tooLoud) Tell(TooLoud, true);
            else if (_tell.Text == TooLoud) Tell("");
        }
        else _about.Text = "No sound open";
        ShowTabs();
        NameChanged?.Invoke(_doc == null ? "" : _doc.Saved ? _doc.Name : _doc.Name + " *");
        ShowPlace();
    }

    // --- tabs --------------------------------------------------------------------------

    /// <summary>There is no row before something is open.</summary>
    void ShowTabs()
    {
        PartTab[] tabs = _recording || _tabs.Count > 1 || !_tab.Empty ? [.. _tabs.Select(t => _recording && t == _tab ? new PartTab(t, "Recording", "Press Stop to end it", t.Picture)
            : t.Empty ? new PartTab(t, "New tab", "Nothing is open here yet") : new PartTab(t, t.Doc!.Name, $"{t.Doc.File ?? t.Doc.Name}{(t.Saved ? "" : "\nIt has changes that are not saved")}", t.Picture, !t.Saved))] : [];
        // Made again only when something changed, or a press on a tab could lose its button.
        if (tabs.SequenceEqual(_tabsShown) && _shownTab == _tab) return;
        (_tabsShown, _shownTab) = (tabs, _tab);
        _tabRow.Show(tabs, _tab);
    }

    Tab? _shownTab;

    /// <summary>Shows another tab. What played in the old one stops.</summary>
    bool Go(Tab tab)
    {
        if (tab == _tab) return true;
        if (!Free)
        {
            Tell(_recording ? "Press Stop first." : "Another tab can be shown when this is ready.", true);
            return false;
        }
        LeaveTab();
        ShowTab(tab);
        return true;
    }

    /// <summary>Remembers the place in the tab, for the next time.</summary>
    void LeaveTab()
    {
        _asking?.Hide();
        (_tab.From, _tab.To, _tab.First, _tab.Shown) = (_view.From, _view.To, _view.First, _view.Shown);
        _playing?.Cancel();
        _paused = null;
        Heard(null);
    }

    void ShowTab(Tab tab)
    {
        _tab = tab;
        Tell("");
        ShowDoc(true, tab.From, tab.To);
        if (tab.Shown > 0 && !tab.Empty && _view.Tool != WaveTool.Stretch) _view.Look(tab.First, tab.Shown);
        _view.Focus();
    }

    /// <summary>An empty tab is enough for the next sound, so there is never more than one that was asked for.</summary>
    internal void NewTab()
    {
        if (!Free) return;
        var empty = _tabs.FirstOrDefault(t => t.Empty);
        if (empty == null) _tabs.Insert(_tabs.IndexOf(_tab) + 1, empty = new());
        if (!Go(empty)) return;
        ShowTabs();
        ShowButtons();
    }

    void NextTab(int step) => Go(_tabs[(_tabs.IndexOf(_tab) + step + _tabs.Count) % _tabs.Count]);

    /// <summary>Changes that are not saved are asked about first, with that tab in sight.</summary>
    void CloseTab(Tab tab)
    {
        if (_busy || _recording || tab.Empty && _tabs.Count == 1) return;
        if (tab.Saved) Remove(tab);
        else if (Go(tab)) AskSaved(_tabRow, () => Remove(tab));
    }

    void Remove(Tab tab)
    {
        if (_busy || _recording || !_tabs.Contains(tab)) return;
        // The last one stays, and Undo brings its sound back.
        if (_tabs.Count == 1 || _order != null)
        {
            if (tab == _tab) Clear();
            return;
        }
        int at = _tabs.IndexOf(tab);
        if (tab == _tab) LeaveTab();
        _tabs.Remove(tab);
        DropCopy(tab);
        // It would keep the sound in the memory.
        _separated = null;
        if (tab == _tab) ShowTab(_tabs[Math.Min(at, _tabs.Count - 1)]);
        else ShowTabs();
        ShowButtons();
    }

    /// <summary>Gives the tab to a window of its own, with its changes and its Undo.</summary>
    void TakeOut(Tab tab)
    {
        if (!Free || !_tabs.Contains(tab)) return;
        if (!_first && _tabs.Count == 1)
        {
            Tell("This sound is in a window of its own already.");
            return;
        }
        if (tab == _tab) LeaveTab();
        int at = _tabs.IndexOf(tab);
        _tabs.Remove(tab);
        if (_tabs.Count == 0) _tabs.Add(new());
        if (tab == _tab) ShowTab(_tabs[Math.Min(at, _tabs.Count - 1)]);
        else ShowTabs();
        ShowButtons();
        TabTaken?.Invoke(tab);
    }

    /// <summary>Shows a tab that was taken out of another window. Only for a page where nothing is open yet.</summary>
    internal void Take(Tab tab)
    {
        _tabs.Clear();
        _tabs.Add(tab);
        ShowTab(tab);
    }

    bool OnTabs(DragEventArgs e) => _order == null && _tabRow.IsVisible && new Rect(_tabRow.Bounds.Size).Contains(e.GetPosition(_tabRow));

    async Task OpenTabs(IReadOnlyList<string> files)
    {
        foreach (string file in files)
            if (!await OpenTab(file)) return;
    }

    /// <summary>Shows the tab where the file is open. False when it is in none of them, or they can't be changed now.</summary>
    public bool ShowFile(string file) => _tabs.FirstOrDefault(t => string.Equals(t.Doc?.File, file, StringComparison.OrdinalIgnoreCase)) is { } open && Go(open);

    /// <summary>Opens a file beside the other sounds. One that is open already only comes in sight.</summary>
    public async Task<bool> OpenTab(string file, string? note = null, bool unsaved = false, IReadOnlyList<SoundFix>? fixes = null)
    {
        if (_busy || _recording) return false;
        // A sound for another part is made in the tab that shows.
        if (_order != null) return await OpenSound(file, note, null, unsaved);
        if (!unsaved && ShowFile(file)) return true;
        var was = _tab;
        if (!_tab.Empty) NewTab();
        var tab = _tab;
        if (await OpenSound(file, note, fixes, unsaved)) return true;
        if (tab == was) return false;
        // Nothing came into the new tab, so the old one shows again with the reason.
        string why = Told;
        Remove(tab);
        Go(was);
        Tell(why, true);
        return false;
    }

    /// <summary>For an extra window that closes. A recording that it started is saved.</summary>
    public void Leave()
    {
        foreach (var a in _leave) a();
        _leave.Clear();
        _keep.Stop();
        _playing?.Cancel();
        _job?.Cancel();
        if (_take is { } take) take.Left = true;
        if (_recording) _ = _model.Clips?.Do(Turn.Off, by: this);
        // Nobody tells this page any more that the recording has ended.
        _recording = false;
        TellShortcuts();
    }

    void ShowPlace()
    {
        int rate = _doc?.Sound.Rate ?? 48000;
        (_from.Text, _to.Text) = (WaveView.Time((double)_view.From / rate, 3), WaveView.Time((double)_view.To / rate, 3));
        _length.Text = _view.HasSelection ? $"{((_view.To - _view.From) / (double)rate).ToString("0.000", CultureInfo.InvariantCulture)} s" : "Drag over the curve to select";
        if (_playing == null) _now.Text = _paused is { } p ? WaveView.Time((double)p.From / rate, 3) : _from.Text;
        ShowButtons();
    }

    /// <summary>Selects what was written in the two boxes. What is not a time is put back.</summary>
    void TakeTimes()
    {
        if (_doc is not { Sound: { Length: > 0 } s }) return;
        int? At(TextBox box, int now)
        {
            // The box shows thousandths, so an untouched one would move the end a little.
            if (box.Text == WaveView.Time((double)now / s.Rate, 3)) return now;
            string[] parts = (box.Text ?? "").Trim().Replace(',', '.').Split(':');
            double seconds = 0;
            foreach (string part in parts)
            {
                if (!double.TryParse(part, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double v)) return null;
                seconds = seconds * 60 + v;
            }
            return (int)Math.Min(s.Length, Math.Round(seconds * s.Rate));
        }
        if (At(_from, _view.From) is { } a && At(_to, _view.To) is { } b)
        {
            if ((a, b) == (_view.From, _view.To)) return;
            // Moving the cursor alone does not leave a selection behind it.
            if (b < a) b = a;
            _view.Select(a, b);
        }
        else ShowPlace();
    }

    void GoTo(int sample)
    {
        int at = Math.Min(sample, _doc?.Sound.Length ?? 0);
        _view.Select(at, at);
        if (at < _view.First || at > _view.First + _view.Shown) _view.Look(at - _view.Shown / 2, _view.Shown);
    }

    void Stop()
    {
        if (_recording) _ = StopRecording();
        else if (_job != null) _job.Cancel();
        else
        {
            EndPause();
            _playing?.Cancel();
            ShowPlace();
        }
    }

    /// <summary>Pauses the recording or the clip, or lets it go on.</summary>
    void Pause()
    {
        if (_recording) PauseRecording(_take is not { Paused: true });
        else if (_playing != null || _paused != null) PlayOrPause();
    }

    void PauseRecording(bool on)
    {
        // Nothing to pause yet, when the recording is only about to start.
        if (_take is { } take) _ = _model.Clips?.Pause(take, on);
    }

    internal void StartRecording()
    {
        if (_recording) PauseRecording(false);
        // Another try for SoundMacro takes the place of the one before, which Undo brings back.
        else if (_doc is { Sound.Length: > 0 } && _order == null) RecordOver(_model.Config.ClipOver);
        else _ = Record();
    }

    /// <summary>Records when a sound is open already.</summary>
    void RecordOver(ClipOver how)
    {
        if (_doc is not { } d || _busy || _recording || _model.Clips == null) return;
        // What asks something must be seen, and the shortcut may have been pressed in another program.
        if ((how == ClipOver.Ask || how == ClipOver.Save && !_tab.Saved) && TopLevel.GetTopLevel(this) is Window w) PartWindow.BringForward(w);
        void Close() { if (Clear()) _ = Record(); }
        switch (how)
        {
            case ClipOver.Cancel: Tell("Nothing was recorded, because a sound is open. Settings > General > Record default changes what Record does then."); break;
            case ClipOver.Save: IfSavedNow(Close); break;
            case ClipOver.DontSave: Close(); break;
            case ClipOver.NewTrack:
                if (d.Others.Count + 1 >= MostTracks) Tell($"There can be {MostTracks} tracks.", true);
                else _ = Record((d.Sound, _view.From, true));
                break;
            case ClipOver.NewTab:
                NewTab();
                if (_tab.Empty) _ = Record();
                break;
            case ClipOver.NewWindow:
                _playing?.Cancel();
                RecordBeside?.Invoke();
                break;
            case ClipOver.Start: _ = Record((d.Sound, 0, false)); break;
            case ClipOver.Cursor: _ = Record((d.Sound, _view.From, false)); break;
            case ClipOver.End: _ = Record((d.Sound, d.Sound.Length, false)); break;
            default: AskRecord(d); break;
        }
    }

    void AskRecord(Doc d)
    {
        if (_asking != null) return;
        var fly = _asking = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        fly.Closed += (_, _) => _asking = null;
        Button Choice(string text, ClipOver? how, string? tip = null)
        {
            var b = Ui.Button(text, () => { fly.Hide(); if (how is { } h) RecordOver(h); }, tip);
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            return b;
        }
        var close = Choice(d.Saved ? "Close it" : "Save and close", ClipOver.Save, "The new recording takes its place here");
        close.Classes.Add("accent");
        var text = Ui.Hint($"\"{d.Name}\" is open. What do you want to do?");
        text.MaxWidth = 320;
        var drop = Choice("Don't save", ClipOver.DontSave, "This sound is closed without saving. Undo brings it back.");
        drop.IsVisible = !d.Saved;
        fly.Content = Ui.Column(text, close, drop,
            Choice("Record on a new track", ClipOver.NewTrack, "It starts at the cursor, and both are heard together"),
            Choice("Record in a new tab", ClipOver.NewTab, "This sound stays open in its own tab"),
            Choice("Record in a new window", ClipOver.NewWindow, "This sound stays open here"),
            Choice("Record to beginning", ClipOver.Start, "The new recording goes before this sound"),
            Choice($"Record to selection, {WaveView.Time((double)_view.From / d.Sound.Rate, 3)}", ClipOver.Cursor, "The new recording goes to the cursor, or where the selection starts. What is after that place moves later."),
            Choice("Record to end", ClipOver.End, "The new recording goes after this sound"),
            Choice("Cancel", null));
        fly.ShowAt(_record);
    }

    /// <summary>Saves first when something is not saved. A save that failed or was cancelled stops here.</summary>
    async void IfSavedNow(Action then)
    {
        if (_tab.Saved || await Save()) then();
    }

    /// <summary>The Play button. After a pause it goes on.</summary>
    void PlayAll()
    {
        if (_paused != null && _playing == null) PlayOrPause();
        else Play(false);
    }

    /// <summary>Something goes on that Stop and Pause are for.</summary>
    internal bool Active => _recording || _playing != null || _paused != null;

    /// <summary>One of ClipMacro's shortcuts was pressed, maybe in another program.</summary>
    internal void OnHotKey(HotKeys.Use use)
    {
        switch (use)
        {
            case HotKeys.Use.ClipRecordPause when _recording: Pause(); break;
            case HotKeys.Use.ClipRecordStop when _recording: Stop(); break;
            case HotKeys.Use.ClipRecordPause or HotKeys.Use.ClipRecordStop or HotKeys.Use.ClipRecord: StartRecording(); break;
            case HotKeys.Use.ClipPlayPause: PlayOrPause(); break;
            case HotKeys.Use.ClipPlayStop when !_recording && Active: Stop(); break;
            case HotKeys.Use.ClipPlayStop or HotKeys.Use.ClipPlay when _playing == null: PlayOrPause(); break;
            case HotKeys.Use.ClipStop when Active: Stop(); break;
            case HotKeys.Use.ClipPause: Pause(); break;
        }
    }

    /// <summary>The page can be seen. A window in the tray can't.</summary>
    bool _inSight;

    /// <summary>The shortcuts are for this page while it is in sight, and a recording must be able to be stopped from anywhere.</summary>
    void TellShortcuts() => _model.ClipParts.Set(this, _inSight || _recording);

    /// <summary>The buttons tell their shortcuts.</summary>
    void ShowTips()
    {
        var c = _model.Config;
        bool paused = _recording ? _take is { Paused: true } : _paused != null && _playing == null;
        void Tip(Button b, string text, params HotKeys.Use[] uses) => ToolTip.SetTip(b, Shortcuts.With(text, Shortcuts.First(c, uses)));
        Tip(_record, _recording && paused ? "Record. Goes on with the same recording" : "Record. Records a new clip", HotKeys.Use.ClipRecord, HotKeys.Use.ClipRecordStop, HotKeys.Use.ClipRecordPause);
        Tip(_pause, paused ? "Pause. Goes on from the same place" : "Pause. Pauses the recording or the clip. Press again to go on", HotKeys.Use.ClipPause, _recording ? HotKeys.Use.ClipRecordPause : HotKeys.Use.ClipPlayPause);
        Tip(_stop, "Stop. Stops playing or recording", HotKeys.Use.ClipStop, _recording ? HotKeys.Use.ClipRecordStop : HotKeys.Use.ClipPlayStop);
    }

    void EndPause()
    {
        if (_paused == null) return;
        _paused = null;
        if (_playing == null) Heard(null);
    }

    StartScreen NewStart() => new(_model, RecentKind.Sound, new ClipIcon(), "Record or edit a sound", "Record, open, paste or drop a sound here",
    [
        new("Record", ClipTools.Record, "Records a new clip", StartRecording, new SolidColorBrush(Color.Parse("#EF5350")), true), new("Open", Images.ImageTools.Open, "Opens a sound, or takes the sound of a video such as MP4 (Ctrl+O)", () => _ = PickAndOpen()),
        new("Paste", ClipTools.Paste, "Makes a new sound of what was copied in ClipMacro (Ctrl+V)", () => { if (_model.CopiedSound != null) Paste(); else Tell("No sound has been copied in ClipMacro.", true); })
    ], file => OpenTab(file), text => Tell(text, true));

    void ShowButtons()
    {
        _begin.IsVisible = Free && _tab.Empty;
        bool free = !_busy && !_recording, sound = free && _doc is { Sound.Length: > 0 };
        foreach (var b in _needSound) b.IsEnabled = sound;
        foreach (var b in _needSelection) b.IsEnabled = sound && _view.HasSelection;
        foreach (var b in _needRest) b.IsEnabled = free;
        _paste.IsEnabled = _menuPaste.IsEnabled = free && _model.CopiedSound != null;
        _undo.IsEnabled = _menuUndo.IsEnabled = free && _past.Count > 0;
        _redo.IsEnabled = _menuRedo.IsEnabled = free && _future.Count > 0;
        _clearEnvelope.IsEnabled = sound && _doc?.Shape is { Points.Count: > 0 };
        _view.CanChange = sound;
        _record.IsEnabled = _menuRecord.IsEnabled = (free || _take is { Paused: true }) && _model.Clips != null;
        _last.IsEnabled = _menuLast.IsEnabled = Free && _model.Clips != null;
        _menuStart.IsEnabled = _menuRemoveTrack.IsEnabled = sound && TrackCount > 1;
        _menuDuck.IsEnabled = sound && LanesOf(_doc!).Any(l => l.Mix.Quieter);
        foreach (var head in _lanes.Children.OfType<Border>()) head.IsEnabled = sound;
        _source.IsEnabled = free;
        _settings.IsEnabled = _menuSettings.IsEnabled = free && _order == null;
        _done.IsEnabled = sound;
        _tabRow.IsEnabled = _newTab.IsEnabled = _menuNewTab.IsEnabled = Free;
        _menuClose.IsEnabled = sound || Free && _tabs.Count > 1;
        bool plays = _playing != null;
        _play.IsEnabled = _menuPlay.IsEnabled = sound && !plays;
        _playPart.IsEnabled = _menuPlayPart.IsEnabled = sound && !plays && _view.HasSelection;
        _stop.IsEnabled = _menuStop.IsEnabled = _recording || plays || _paused != null || _job != null;
        _menuPause.IsEnabled = sound;
        _pause.IsEnabled = _recording || plays || _paused != null;
        // It stays down during a pause.
        if (_recording ? _take is { Paused: true } : _paused != null && !plays) _pause.Background = Ui.Chosen;
        else _pause.ClearValue(BackgroundProperty);
        ShowTips();
    }

    void Tick()
    {
        if (!_recording) _heard.Show();
        else
        {
            if (_take is { Waiting: false, Paused: false }) _levels.Add(_take.Level);
            _about.Text = _take is { Paused: true } ? "Paused. Press Pause to go on, or Stop to end it." : _take is { Waiting: true } ? $"Waiting for a sound louder than {_model.Config.ClipLevel} dB. Press Stop to end it." : RecordingHelp;
            if (_take is { Paused: false, Boost: > 0 and var boost } t)
            {
                _boosted.Add(t.Unboosted, t.Level);
                _about.Text += $". Volume boost +{boost} dB: {BoostLevels.Text(_boosted.Before)} before, {BoostLevels.Text(_boosted.After)} after";
            }
            // More than fits on any screen.
            if (_levels.Count > 6000) _levels.RemoveRange(0, 3000);
            _now.Text = WaveView.Time(_take?.Seconds ?? 0, 1);
            _heard.Show(_take?.Level ?? 0);
            _view.InvalidateVisual();
        }
        if (_playing != null && _view.Playing is { } at && _sounding is { } heard)
        {
            _now.Text = WaveView.Time(at / heard.Rate, 3);
            int first = (int)Math.Clamp(at - _part.From, 0, heard.Length - 1), count = Math.Min(heard.Rate / 30, heard.Length - first);
            _played.Show([.. heard.Channels.Select(x => x.AsSpan(first, count).ToArray().Max(Math.Abs))]);
        }
        else _played.Show();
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
        // One may have been finished meanwhile.
        OpenRecorded();
        return wrong == null;
    }

    void Set(Doc? next)
    {
        _past.Add(_doc ?? Nothing);
        _future.Clear();
        _doc = next;
        // The limit is for all tabs together.
        var others = _tabs.Where(t => t != _tab).SelectMany(t => t.Past.Concat(t.Future).Append(t.Doc)).ToList();
        while (_past.Count > 1 && (_past.Count > 100 || others.Concat(_past).Append(next).SelectMany(d => (d == null ? [] : LanesOf(d)).SelectMany(l => new[] { l.Sound, l.Shape?.Sound })).OfType<SoundData>().Distinct(ReferenceEqualityComparer.Instance).Cast<SoundData>().Sum(s => s.Bytes) > UndoBytes)) _past.RemoveAt(0);
    }

    static readonly SoundData Empty = new([[]], 48000);
    static readonly Doc Nothing = new(Empty, new(Empty), "", null, true);

    /// <summary>Changes the selection, or everything when there is none.</summary>
    /// <param name="edit">Gives the new sound and what is selected in it.</param>
    /// <param name="select">Selects that also when nothing was selected before.</param>
    /// <param name="splices">Which parts got another length, from the new sound and the part that was changed.</param>
    void Edit(Func<SoundData, int, int, (SoundData Sound, int From, int To)> edit, bool whole = false, bool select = false, Func<SoundData, int, int, IReadOnlyList<Splice>>? splices = null)
    {
        if (_doc is not { Sound.Length: > 0 } d) return;
        var (from, to) = _view.HasSelection ? (_view.From, _view.To) : (0, d.Sound.Length);
        bool selected = select || _view.HasSelection;
        int cursor = _view.From;
        _ = Work("Working", async () =>
        {
            var (sound, a, b) = await Task.Run(() => edit(d.Sound, from, to));
            await Change(d, sound, splices?.Invoke(sound, from, to));
            ShowDoc(whole, selected ? a : cursor, selected ? b : cursor);
        });
    }

    async Task Change(Doc d, SoundData sound, IReadOnlyList<Splice>? splices = null)
    {
        var peaks = await Task.Run(() => new SoundPeaks(sound));
        Set(d with { Sound = sound, Peaks = peaks, Saved = false, Shape = null, Labels = SoundLabels.Move(d.Labels, splices ?? []) });
    }

    void AutoLevel() => Edit((s, from, to) => (Loudness.Level(s, from, to), from, to));
    void KeepOnly() => Edit((s, from, to) => (SoundEdit.Keep(s, from, to), 0, 0), true, splices: (s, from, to) => [new(0, from, 0), new(to, int.MaxValue, 0)]);
    void Silence() => Edit((s, from, to) => (SoundEdit.Silence(s, from, to), from, to));
    void LookAtSelection() => _view.Look(_view.From - (_view.To - _view.From) * 0.05, (_view.To - _view.From) * 1.1);

    const string EnvelopeHelp = "Click the curve to make a point, and drag it up for louder or down for quieter. A right click takes a point away.";

    const string StretchHelp = "Drag the end of the box. Longer makes the sound slower, shorter makes it faster. Effect > Change speed does the same with a number, and tells whether the pitch stays.";

    void Use(WaveTool tool)
    {
        _view.Tool = tool;
        foreach (var (button, its) in new[] { (_selectTool, WaveTool.Select), (_envelopeTool, WaveTool.Envelope), (_stretchTool, WaveTool.Stretch) })
            if (its == tool) button.Background = Ui.Chosen;
            else button.ClearValue(BackgroundProperty);
        if (tool != WaveTool.Select) Tell(tool == WaveTool.Envelope ? EnvelopeHelp : StretchHelp);
        else if (_tell.Text is EnvelopeHelp or StretchHelp) Tell("");
    }

    /// <summary>Changes the length of a part. The parts around it stay as they are.</summary>
    SoundData Stretched(SoundData s, int from, int to, double times)
    {
        if (SoundData.TooLong((long)(s.Length + (to - from) * (times - 1)), s.Channels.Length, s.Rate)) throw new InvalidOperationException($"A sound can be {SoundData.LongestMinutes(s.Channels.Length)} minutes long.");
        var piece = SoundEdit.Keep(s, from, to);
        piece = _keepPitch ? SoundStretch.Stretch(piece, times) : SoundFiles.Slower(piece, times);
        return SoundEdit.Replace(s, from, to, piece);
    }

    void Stretch(double times)
    {
        if (_doc is not { Sound.Length: > 0 } d) return;
        var (from, to) = (_view.From, _view.To);
        _ = Work("Working", async () =>
        {
            var sound = await Task.Run(() => Stretched(d.Sound, 0, d.Sound.Length, times));
            await Change(d, sound, [new(0, d.Sound.Length, sound.Length, true)]);
            (from, to) = ((int)(from * times), (int)(to * times));
        // Also after a failure, because the box has the new length until then.
        }).ContinueWith(_ => ShowDoc(false, from, to), TaskScheduler.FromCurrentSynchronizationContext());
    }

    void AskSpeed()
    {
        var fly = new Flyout();
        var number = new NumericUpDown { Value = (decimal)_speed, Minimum = 25, Maximum = 400, Increment = 5, FormatString = "0.#", Width = 130 };
        Avalonia.Automation.AutomationProperties.SetName(number, "Speed");
        var pitch = new CheckBox { Content = "Keep the pitch", IsChecked = _keepPitch };
        ToolTip.SetTip(pitch, "Otherwise a slower sound is also lower and a faster one higher, like a tape. The stretch tool does the same.");
        pitch.IsCheckedChanged += (_, _) => _keepPitch = pitch.IsChecked == true;
        var (preview, changed) = Previewed(fly, () =>
        {
            double times = 100 / (double)(number.Value ?? 100);
            return (s, from, to) => Stretched(s, from, to, times);
        });
        var slider = SliderOf(number, 25, 400, 5, changed);
        pitch.IsCheckedChanged += (_, _) => changed();
        var go = Ui.Button("Change", () =>
        {
            double speed = _speed = (double)(number.Value ?? 100);
            fly.Hide();
            if (speed != 100 && _doc is { } d) Edit((s, from, to) => (Stretched(s, from, to, 100 / speed) is var made ? made : s, from, to + made.Length - s.Length), splices: (made, a, b) => [new(a, b, b - a + made.Length - d.Sound.Length, true)]);
        });
        go.Classes.Add("accent");
        var hint = Ui.Hint("100 % is the speed now, 50 % half of it and 200 % twice as fast. It changes the selection, or everything when nothing is selected.");
        hint.MaxWidth = 300;
        fly.Content = Ui.Column(hint, slider, Ui.Row(number, Ui.Hint("%")), pitch, Ui.Row(go, preview));
        ShowInMiddle(fly);
    }

    /// <summary>The sound follows the points at once, but they are always counted from the sound before them.</summary>
    void ChangeEnvelope(IReadOnlyList<EnvelopePoint> points)
    {
        if (_doc is not { Sound.Length: > 0 } d) return;
        _ = Work("Working", async () =>
        {
            var (first, peaks) = d.Shape is { } old ? (old.Sound, old.Peaks) : (d.Sound, d.Peaks);
            var (sound, now) = points.Count == 0 ? (first, peaks) : await Task.Run(() => SoundEdit.Envelope(first, points) is var s ? (s, new SoundPeaks(s)) : default);
            Set(d with { Sound = sound, Peaks = now, Saved = false, Shape = points.Count == 0 ? null : new(first, peaks, points) });
        }).ContinueWith(_ => ShowDoc(false, _view.From, _view.To), TaskScheduler.FromCurrentSynchronizationContext());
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
        _model.CopySound(SoundEdit.Keep(d.Sound, _view.From, _view.To));
    }

    void Cut()
    {
        Copy();
        Delete();
    }

    void Delete()
    {
        if (_view.HasSelection) Edit((s, from, to) => (SoundEdit.Delete(s, from, to), from, from), splices: (_, from, to) => [new(from, to, 0)]);
    }

    void Paste()
    {
        if (_model.CopiedSound is not { } piece) return;
        var d = _doc ?? Nothing;
        var (from, to) = (_view.From, _view.To);
        _ = Work("Working", async () =>
        {
            // Pasting into nothing makes a new sound.
            var (sound, added) = await Task.Run(() =>
            {
                if (d.Sound.Length == 0) return (piece, piece.Length);
                var fits = SoundFiles.ToRate(piece, d.Sound.Rate);
                int channels = Math.Max(d.Sound.Channels.Length, fits.Channels.Length);
                if (SoundData.TooLong((long)d.Sound.Length - (to - from) + fits.Length, channels, d.Sound.Rate)) throw new InvalidOperationException($"A sound can be {SoundData.LongestMinutes(channels)} minutes long.");
                return (SoundEdit.Replace(d.Sound, from, to, fits), fits.Length);
            });
            await Change(d.Name.Length > 0 ? d : d with { Name = "New sound" }, sound, [new(from, to, added)]);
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
        var (preview, changed) = Previewed(fly, () =>
        {
            var (noise, strong) = (_noiseSample, _strength);
            // The quiet moments are looked for in all of it, as when the noise is reduced, and not only in what is heard.
            int? selected = _view.HasSelection ? _view.To - _view.From : null;
            return (s, a, b) => WithoutNoise(s, a, b, noise, strong, selected is { } n ? (a, Math.Min(s.Length, a + n)) : (0, s.Length));
        }, 120);
        var sample = Ui.Button("Use as noise sample", () =>
        {
            if (_doc == null || !_view.HasSelection) return;
            _noiseSample = SoundEdit.Keep(_doc.Sound, _view.From, _view.To);
            // The sample is hardly ever the part to be cleaned.
            _view.Select(_view.From, _view.From);
            fly.Hide();
            Tell("The noise sample was taken. Now choose Effect > Reduce noise again to clean everything, or select a part first.");
        });
        sample.IsEnabled = _view.HasSelection;
        var forget = Ui.Button("Forget the sample", () => { _noiseSample = null; ShowHint(); changed(); });
        forget.IsVisible = _noiseSample != null;
        var strength = Ui.Choice([("Light", NoiseStrength.Light), ("Normal", NoiseStrength.Normal), ("Strong", NoiseStrength.Strong)], _strength, v => { _strength = v; changed(); });
        var go = Ui.Button("Reduce", () => { fly.Hide(); ReduceNoise(); });
        go.Classes.Add("accent");
        fly.Content = Ui.Column(hint, Ui.Row(sample, forget), Ui.Row(Ui.Hint("Strength"), strength, go, preview));
        ShowInMiddle(fly);
    }

    void ReduceNoise()
    {
        var (noise, strength) = (_noiseSample, _strength);
        Edit((s, from, to) => (WithoutNoise(s, from, to, noise, strength), from, to));
    }

    static SoundData WithoutNoise(SoundData s, int from, int to, SoundData? noise, NoiseStrength strength, (int, int)? search = null)
    {
        if (noise == null) return SoundEdit.ReduceNoise(s, from, to, null, strength, search);
        // The sample can be from another sound. It is put after this one for the time of the work.
        var both = SoundEdit.Replace(s, s.Length, s.Length, SoundFiles.ToRate(noise, s.Rate));
        return SoundEdit.Keep(SoundEdit.ReduceNoise(both, from, to, (s.Length, both.Length), strength), 0, s.Length);
    }

    void AskReverb()
    {
        var fly = new Flyout();
        var hint = Ui.Hint("Makes the echo of a room quieter, in the selection or in everything. It works best on speech. Strong takes away more, but a voice can get thin.");
        hint.MaxWidth = 380;
        var (preview, changed) = Previewed(fly, () =>
        {
            var strong = _echoStrength;
            return (s, from, to) => Dereverb.Apply(s, from, to, strong);
        });
        var strength = Ui.Choice([("Light", NoiseStrength.Light), ("Normal", NoiseStrength.Normal), ("Strong", NoiseStrength.Strong)], _echoStrength, v => { _echoStrength = v; changed(); });
        var go = Ui.Button("Remove", () =>
        {
            fly.Hide();
            var chosen = _echoStrength;
            Edit((s, from, to) => (Dereverb.Apply(s, from, to, chosen), from, to));
        });
        go.Classes.Add("accent");
        fly.Content = Ui.Column(hint, Ui.Row(Ui.Hint("Strength"), strength, go, preview));
        ShowInMiddle(fly);
    }

    void AskEqualizer()
    {
        var fly = new Flyout();
        var sliders = new List<Slider>();
        var (preview, changed) = Previewed(fly, () =>
        {
            double[] wanted = [.. _bands];
            return (s, from, to) => Equalizer.Apply(s, from, to, wanted);
        });
        var bands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var (i, (name, _)) in Equalizer.Bands.Index())
        {
            var number = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center };
            var slider = new Slider { Orientation = Orientation.Vertical, Height = 170, Minimum = -Equalizer.Most, Maximum = Equalizer.Most, TickFrequency = 1, IsSnapToTickEnabled = true, HorizontalAlignment = HorizontalAlignment.Center };
            Avalonia.Automation.AutomationProperties.SetName(slider, name);
            void Number() => number.Text = $"{_bands[i].ToString("+0;-0;0", CultureInfo.InvariantCulture)} dB";
            slider.Value = _bands[i];
            Number();
            slider.ValueChanged += (_, e) => { _bands[i] = Math.Round(e.NewValue); Number(); changed(); };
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
        fly.Content = Ui.Column(presets, bands, Ui.Row(go, preview));
        ShowInMiddle(fly);
    }

    void AskVolume()
    {
        var fly = new Flyout();
        var number = new NumericUpDown { Value = (decimal)_decibels, Minimum = -60, Maximum = 40, Increment = 1, FormatString = "+0.#;-0.#;0", Width = 130 };
        Avalonia.Automation.AutomationProperties.SetName(number, "Decibels");
        var (preview, changed) = Previewed(fly, () =>
        {
            double db = (double)(number.Value ?? 0);
            return (s, from, to) => SoundEdit.Volume(s, from, to, db);
        });
        var slider = SliderOf(number, -40, 40, 1, changed);
        var go = Ui.Button("Change", () =>
        {
            double db = _decibels = (double)(number.Value ?? 0);
            fly.Hide();
            Edit((s, from, to) => (SoundEdit.Volume(s, from, to, db), from, to));
        });
        go.Classes.Add("accent");
        var hint = Ui.Hint("Louder with a positive number, quieter with a negative one. 6 dB doubles the height of the curve.");
        hint.MaxWidth = 300;
        fly.Content = Ui.Column(hint, slider, Ui.Row(number, Ui.Hint("dB"), go, preview));
        ShowInMiddle(fly);
    }

    void AskSilence()
    {
        var fly = new Flyout();
        var number = new NumericUpDown { Value = (decimal)_quiet, Minimum = 0.01m, Maximum = 600, Increment = 0.5m, FormatString = "0.##", Width = 130 };
        Avalonia.Automation.AutomationProperties.SetName(number, "Seconds of silence");
        void Add(Func<int> place)
        {
            _quiet = (double)(number.Value ?? 1);
            int at = place();
            fly.Hide();
            AddSilence(at, _quiet);
        }
        fly.Content = Ui.Column(Ui.Row(number, Ui.Hint("seconds of silence")),
            Ui.Row(Ui.Button("At the start", () => Add(() => 0)), Ui.Button("At the cursor", () => Add(() => _view.From)), Ui.Button("At the end", () => Add(() => _doc?.Sound.Length ?? 0))));
        ShowInMiddle(fly);
    }

    /// <summary>The added silence is selected, so that its length can be seen and it can be taken away again.</summary>
    void AddSilence(int at, double seconds) => Edit((s, _, _) =>
    {
        int n = (int)Math.Round(seconds * s.Rate);
        if (SoundData.TooLong((long)s.Length + n, s.Channels.Length, s.Rate)) throw new InvalidOperationException($"A sound can be {SoundData.LongestMinutes(s.Channels.Length)} minutes long.");
        return (SoundEdit.Replace(s, at, at, new([new float[n]], s.Rate)), at, at + n);
    }, true, true, (_, _, _) => [new(at, at, (int)Math.Round(seconds * (_doc?.Sound.Rate ?? 0)))]);

    enum Half { Vocals, Background, Files, Tracks }

    void AskVocals()
    {
        if (_model.Vocals is not { } splitter) return;
        var fly = new Flyout();
        var hint = Ui.Hint("Takes the singing or speaking apart from the music, in the selection or in everything. This can take a few minutes for a whole song. The sound does not leave this computer."
            + (splitter.Ready ? "" : " The first time, the network that does it is downloaded from GitHub (67 MB)."));
        hint.MaxWidth = 400;
        Button To(string text, Half half, string tip) => Ui.Button(text, () => { fly.Hide(); _ = Separate(splitter, half); }, tip);
        fly.Content = Ui.Column(hint, Ui.Row(To("Vocals only", Half.Vocals, "Takes the music away"), To("Background only", Half.Background, "Takes the vocals away, for karaoke for example"),
            To("Both as tracks", Half.Tracks, "The vocals and the music get a track each, so that they can be edited and made louder apart"), To("Both as files", Half.Files, "Makes two WAV files, and this sound stays as it is")));
        ShowInMiddle(fly);
    }

    async Task Separate(IVocalSplitter splitter, Half half)
    {
        if (_busy || _recording || _doc is not { Sound: { Length: > 0 } s } d) return;
        bool selected = _view.HasSelection;
        var (from, to) = selected ? (_view.From, _view.To) : (0, s.Length);
        using var job = _job = new();
        string? end = null;
        int shown = -1;
        void Progress(string text, double part)
        {
            int percent = (int)(part * 100);
            if (Interlocked.Exchange(ref shown, percent) == percent) return;
            Dispatcher.UIThread.Post(() => { if (_job == job) Tell($"{text}: {percent} %. Stop ends it."); });
        }
        await Work("Separating the vocals", async () =>
        {
            try
            {
                if (_separated is not { } known || known.Of != s || (known.From, known.To) != (from, to))
                {
                    known = await Task.Run(() =>
                    {
                        var all = SoundFiles.ToRate(SoundEdit.Keep(s, from, to), VocalSplitter.Rate);
                        return (s, from, to, all, splitter.Vocals(all, Progress, job.Token));
                    });
                    _separated = known;
                }
                // The two halves together are the sound as it was.
                SoundData Made(bool vocals) => SoundEdit.WithLength(SoundFiles.ToRate(vocals ? known.Vocals : SoundEdit.Minus(known.All, known.Vocals), s.Rate), to - from);
                if (half == Half.Files)
                {
                    string folder = Path.GetDirectoryName(d.File) ?? _model.ClipFolder;
                    var files = await Task.Run(() =>
                    {
                        Directory.CreateDirectory(folder);
                        return new[] { true, false }.Select(vocals =>
                        {
                            string start = Path.Combine(folder, $"{d.Name} {(vocals ? "vocals" : "background")}"), file = $"{start}.wav";
                            for (int i = 2; File.Exists(file); i++) file = $"{start} ({i}).wav";
                            SoundFiles.Save(Made(vocals), file);
                            return file;
                        }).ToArray();
                    });
                    end = $"Made {files[0]} and {Path.GetFileName(files[1])}";
                    return;
                }
                if (half == Half.Tracks)
                {
                    if (d.Others.Count + 1 >= MostTracks) throw new InvalidOperationException($"There can be {MostTracks} tracks.");
                    var (sung, music) = await Task.Run(() =>
                    {
                        // Outside the selection everything stays on the track of the music.
                        SoundData a = SoundEdit.Replace(new(s.Channels, s.Rate), from, to, Made(true)), b = SoundEdit.Replace(s, from, to, Made(false));
                        a = SoundEdit.Silence(SoundEdit.Silence(a, 0, from), to, a.Length);
                        return ((a, new SoundPeaks(a)), (b, new SoundPeaks(b)));
                    });
                    var all = LanesOf(d).ToList();
                    all[d.Place] = all[d.Place] with { Mix = d.Mix with { Name = "Vocals" }, Sound = sung.Item1, Peaks = sung.Item2, Shape = null };
                    all.Insert(d.Place + 1, new(new("Music"), music.Item1, music.Item2, []));
                    Set(WithLanes(d, all, d.Place) with { Saved = false });
                    ShowDoc(true);
                    end = "";
                    return;
                }
                await Change(d, await Task.Run(() => SoundEdit.Replace(s, from, to, Made(half == Half.Vocals))));
                ShowDoc(false, _view.From, _view.To);
                end = "";
            }
            catch (OperationCanceledException) when (job.IsCancellationRequested) { end = "The separation was stopped. Nothing was changed."; }
            finally { _job = null; }
        });
        // A warning about the volume stays.
        if (end != null && _tell.Text != TooLoud) Tell(end);
        ShowButtons();
    }

    void AskTags()
    {
        if (_doc is not { } d) return;
        var fly = new Flyout();
        string[] names = ["Title", "Artist", "Album", "Track", "Year", "Genre", "Comment"], now = [d.Tags.Title, d.Tags.Artist, d.Tags.Album, d.Tags.Track, d.Tags.Year, d.Tags.Genre, d.Tags.Comment];
        var boxes = names.Zip(now, (name, text) =>
        {
            var box = new TextBox { Text = text, Width = 300 };
            Avalonia.Automation.AutomationProperties.SetName(box, name);
            return box;
        }).ToList();
        var ok = Ui.Button("OK", () =>
        {
            fly.Hide();
            string T(int i) => (boxes[i].Text ?? "").Trim();
            var tags = new SoundTags(T(0), T(1), T(2), T(3), T(4), T(5), T(6)) { Cover = d.Tags.Cover };
            if (_busy || _recording || _doc != d || tags == d.Tags) return;
            Set(d with { Tags = tags, Saved = false });
            ShowDoc(false, _view.From, _view.To);
            Tell("Save and Export as write the metadata into the file.");
        });
        ok.Classes.Add("accent");
        var clear = Ui.Button("Clear", () => boxes.ForEach(b => b.Text = ""), "Empties every text");
        var hint = Ui.Hint(d.Tags.Cover != null ? "The file also has a cover picture, and it is kept." : "Music players show these. Empty ones are left out of the file.");
        hint.MaxWidth = 370;
        fly.Content = Ui.Column(Ui.Heading("Metadata"), AudioSettings.Form([.. names.Zip(boxes, (name, box) => (name, (Control)box, (Control?)null))]), hint, Ui.Row(ok, clear));
        ShowInMiddle(fly);
    }

    void ShowInMiddle(Flyout fly)
    {
        fly.Placement = PlacementMode.Center;
        fly.ShowAt(_view);
    }

    /// <param name="old">Null makes a new label.</param>
    void AskLabel(SoundLabel? old = null)
    {
        if (_busy || _recording || _doc is not { Sound.Length: > 0 } d) return;
        var (from, to) = old == null ? (_view.From, _view.To) : (old.From, old.To);
        var fly = new Flyout();
        var box = new TextBox { Text = old?.Text ?? "", Width = 300, Watermark = "Text or comment", MaxLength = 1000 };
        Avalonia.Automation.AutomationProperties.SetName(box, "Label text");
        void Put(string? text)
        {
            fly.Hide();
            if (_busy || _recording || _doc != d) return;
            var others = d.Labels.Where(l => !ReferenceEquals(l, old));
            // One label is one line in the file.
            if (text != null) others = others.Append(new(from, to, string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))));
            Set(d with { Labels = [.. others.OrderBy(l => l.From)], Saved = false });
            ShowDoc(false, _view.From, _view.To);
        }
        var ok = Ui.Button("OK", () => { if (!string.IsNullOrWhiteSpace(box.Text)) Put(box.Text); });
        ok.Classes.Add("accent");
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (!string.IsNullOrWhiteSpace(box.Text)) Put(box.Text);
        };
        var delete = Ui.Button("Delete label", () => Put(null));
        delete.IsVisible = old != null;
        string At(int at) => WaveView.Time((double)at / d.Sound.Rate);
        fly.Content = Ui.Column(Ui.Heading(old == null ? "Add label" : "Label"), Ui.Hint(from == to ? $"At {At(from)}" : $"From {At(from)} to {At(to)}"), box, Ui.Row(ok, delete));
        fly.Opened += (_, _) => box.Focus();
        fly.Closed += (_, _) => _view.Focus();
        ShowInMiddle(fly);
    }

    /// <summary>For edits that look for something, and tell how much of it was found.</summary>
    void Find(string doing, Func<SoundData, int, int, (SoundData Sound, IReadOnlyList<Splice> Splices, string Told)> look)
    {
        if (_doc is not { Sound.Length: > 0 } d) return;
        var (from, to) = _view.HasSelection ? (_view.From, _view.To) : (0, d.Sound.Length);
        bool selected = _view.HasSelection;
        int cursor = _view.From;
        _ = Work(doing, async () =>
        {
            var (sound, splices, told) = await Task.Run(() => look(d.Sound, from, to));
            if (sound != d.Sound)
            {
                await Change(d, sound, splices);
                int end = to + sound.Length - d.Sound.Length;
                ShowDoc(sound.Length != d.Sound.Length, selected ? from : cursor, selected ? end : cursor);
            }
            if (_tell.Text != TooLoud) Tell(told);
        });
    }

    void Breaths() => Find("Looking for breaths", (s, from, to) =>
    {
        var (made, count) = Pauses.QuietBreaths(s, from, to);
        return count == 0 ? (s, [], "No breaths were found. If you hear one, select it and choose Edit > Silence.") : (made, [], $"{AppModel.Count(count, "breath")} made quiet. If something else went with them, press Undo and select only the breath.");
    });

    void AskPauses()
    {
        var fly = new Flyout();
        NumericUpDown Box(string name, double value, decimal min, decimal max, decimal step)
        {
            var box = new NumericUpDown { Value = (decimal)value, Minimum = min, Maximum = max, Increment = step, FormatString = "0.##", Width = 130 };
            Avalonia.Automation.AutomationProperties.SetName(box, name);
            return box;
        }
        NumericUpDown level = Box("Quieter than", _silent, -80, -10, 5), longest = Box("Longer than", _longest, 0.05m, 60, 0.1m), leave = Box("Leave", _stay, 0, 10, 0.1m);
        var (preview, changed) = Previewed(fly, () =>
        {
            var (db, least, stay) = ((double)(level.Value ?? -40), (double)(longest.Value ?? 0.5m), (double)(leave.Value ?? 0.2m));
            return (s, from, to) => Pauses.Shorten(s, from, to, db, least, stay).Sound;
        });
        foreach (var box in new[] { level, longest, leave }) box.ValueChanged += (_, _) => changed();
        var go = Ui.Button("Shorten", () =>
        {
            (_silent, _longest, _stay) = ((double)(level.Value ?? -40), (double)(longest.Value ?? 0.5m), (double)(leave.Value ?? 0.2m));
            var (db, least, stay) = (_silent, _longest, _stay);
            fly.Hide();
            Find("Looking for silence", (s, from, to) =>
            {
                var (made, cuts) = Pauses.Shorten(s, from, to, db, least, stay);
                string seconds = ((s.Length - made.Length) / (double)s.Rate).ToString("0.0", CultureInfo.InvariantCulture);
                return (made, cuts, cuts.Count == 0 ? "No silent part was found. If there is noise in it, choose a higher level." : $"{AppModel.Count(cuts.Count, "silent part")} shortened, {seconds} s in all.");
            });
        });
        go.Classes.Add("accent");
        var hint = Ui.Hint("Shortens every silent part, in the selection or in everything. A recording with noise in it needs a higher level, such as -30 dB.");
        hint.MaxWidth = 380;
        fly.Content = Ui.Column(hint, AudioSettings.Form([("Quieter than", level, Ui.Hint("dB")), ("Longer than", longest, Ui.Hint("s")), ("Leave", leave, Ui.Hint("s of each"))]), Ui.Row(go, preview));
        ShowInMiddle(fly);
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
            Tell(one ? "The selected spot was repaired." : count == 0 ? "No clicks were found. If you hear one, zoom in, select only the click (at most 0.02 s) and choose it again."
                : $"{AppModel.Count(count, "click")} removed. If one stays, zoom in, select only the click and choose it again.");
        });
    }

    // --- recording and playing ---------------------------------------------------------

    /// <summary>The file is written while the recording goes on, so nothing is lost if something goes wrong.</summary>
    /// <param name="addTo">The open sound and the place in it where the recording goes.</param>
    async Task Record((SoundData To, int At, bool Track)? addTo = null)
    {
        if (_model.Clips is not { } clips || _busy || _recording) return;
        _addTo = addTo;
        try
        {
            ShowRecording(null);
            // Recordings for another part are kept apart, so that they do not become the latest clip.
            await clips.Do(Turn.On, default, _order is { } o ? new(o.Source(), Path.Combine(_model.ClipFolder, o.For)) : null, this);
        }
        catch (Exception e) { RecordingFailed(e); }
    }

    async Task StopRecording()
    {
        if (_model.Clips is not { } clips) return;
        try { await (_take is { By: null } take ? clips.End(take) : clips.Do(Turn.Off, by: this)); }
        catch (Exception e) { RecordingFailed(e); }
    }

    void RecordingFailed(Exception e)
    {
        Log.Write($"Recording failed: {e}");
        EndRecording();
        Tell(e.Message, true);
    }

    const string RecordingHelp = "Press Stop to end it";

    void ShowRecording(ClipTake? take)
    {
        _take = take;
        EndPause();
        _playing?.Cancel();
        _levels.Clear();
        _boosted.Clear();
        _recording = true;
        TellShortcuts();
        _about.Text = RecordingHelp;
        ShowTabs();
        Tell("");
        _view.ShowLive(_levels);
        ShowButtons();
    }

    /// <summary>
    /// Opens the newest recording. While the page is not in sight it waits, so that recording clips all day does not fill the memory.
    /// One of this page goes into the open sound when that was chosen. What is not saved is not pushed aside: a recording then opens in a tab of its own, and one that a button made is left in its folder.
    /// </summary>
    void OpenRecorded()
    {
        if (_recorded is not var (file, note, mine) || !_timer.IsEnabled || _busy || _recording) return;
        _recorded = null;
        bool unsaved = _doc is { Saved: false, Sound.Length: > 0 };
        if (!File.Exists(file)) return;
        if (mine && _addTo is var (to, at, track) && _doc?.Sound == to) _ = AddRecording(file, note, at, track);
        else if (mine && unsaved && _order == null) _ = RecordingInTab(file, note);
        else if (mine) _ = OpenRecording(file, note);
        else if (!unsaved) _ = OpenSound(file, note);
        else Tell($"A new clip was recorded: {file}. It was not opened, because this sound has edits that are not saved. File > Open opens it.");
    }

    /// <summary>The cursor goes after the new part, so that the next one can go on from there.</summary>
    async Task AddRecording(string file, string? note, int at, bool track)
    {
        _addTo = null;
        if (!await (track ? AddTracks([("Recording", () => SoundFiles.Load(file))], at) : Add([file], at)))
        {
            // Too long together, for example. The recording is not lost.
            await RecordingInTab(file, $"The recording was not added to the other sound. {_tell.Text}");
            return;
        }
        if (!track) GoTo(_view.To);
        if (note != null) Tell(note);
        await RemoveRecording(file);
    }

    internal async Task RecordingInTab(string file, string? note, IReadOnlyList<SoundFix>? fixes = null)
    {
        if (await OpenTab(file, note, true, fixes)) await RemoveRecording(file);
    }

    void EndRecording()
    {
        (_recording, _take) = (false, null);
        TellShortcuts();
        _view.ShowLive(null);
        ShowDoc(false, _view.From, _view.To);
    }

    /// <param name="part">What is selected, or from the cursor on. Otherwise everything.</param>
    void Play(bool part)
    {
        if (_doc is not { Sound: { Length: > 0 } s }) return;
        if (_playing == null) EndPause();
        int whole = WholeLength(_doc);
        _ = PlayNow(!part ? (0, whole) : _view.HasSelection ? (_view.From, _view.To) : (_view.From < s.Length ? _view.From : 0, whole));
    }

    void PlayOrPause()
    {
        if (_busy || _recording) return;
        if (_playing != null)
        {
            int at = (int)(_view.Playing ?? _part.From);
            if (at < _part.To) _paused = (at, _part.To);
            _playing.Cancel();
        }
        else if (_paused is { } rest)
        {
            _paused = null;
            _ = PlayNow(rest);
        }
        else Play(true);
    }

    async Task PlayNow((int From, int To) part)
    {
        if (_playing != null)
        {
            _playing.Cancel();
            return;
        }
        if (_busy || _recording || _doc is not { Sound.Length: > 0 } d) return;
        var (from, to) = _part = part;
        HeardFrom(from);
        var stop = _playing = new();
        ShowButtons();
        string file = Path.Combine(Path.GetTempPath(), $"devicemacro-{Guid.NewGuid():N}.wav");
        DispatcherTimer? line = null;
        try
        {
            _sounding = await Task.Run(() =>
            {
                var heard = Together(d, from, to);
                Wav.Write(file, heard);
                return heard;
            });
            if (stop.IsCancellationRequested) return;
            var over = await Task.Factory.StartNew(() => _model.Preview(file, stop.Token), CancellationToken.None, TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);
            var clock = Stopwatch.StartNew();
            line = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Heard(Math.Min(to, from + clock.Elapsed.TotalSeconds * d.Sound.Rate)));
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
            Heard(_paused?.From);
            (_playing, _sounding) = (null, null);
            stop.Dispose();
            ShowPlace();
            _ = Task.Run(() =>
            {
                try { File.Delete(file); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write($"A temporary sound was left: {e.Message}"); }
            });
        }
    }

    // --- for another part --------------------------------------------------------------

    /// <summary>Starts with nothing open. Another order takes the place of one that was not finished.</summary>
    public void Take(ClipOrder order)
    {
        if (_busy || _recording)
        {
            Tell($"ClipMacro is busy now. Press Record in {order.For} again when this is ready.", true);
            return;
        }
        _playing?.Cancel();
        if (_order == null)
        {
            _before = _doc;
            if (_doc != null) Set(null);
        }
        _order = order;
        _done.Content = $"Done, to {order.For}";
        _orderText.Text = order.Text;
        _orderBar.IsVisible = true;
        Tell("");
        LoadSource();
        ShowDoc(true);
    }

    async Task Finish()
    {
        if (_order is not { } order || _doc is not { Sound.Length: > 0 } d) return;
        if (await Work("Saving", async () => await order.Done(await Task.Run(() => Together(d))))) EndOrder(order);
    }

    void CancelOrder()
    {
        if (_order is not { } order || _busy) return;
        if (_recording)
        {
            Tell("Press Stop first.", true);
            return;
        }
        EndOrder(order);
    }

    void EndOrder(ClipOrder order)
    {
        _playing?.Cancel();
        _order = null;
        _orderBar.IsVisible = false;
        if (_doc != _before) Set(_before);
        _before = null;
        LoadSource();
        ShowDoc(true);
        order.Back();
    }

    // --- files -------------------------------------------------------------------------

    static FilePickerFileType[] Types => [new("Sounds and videos") { Patterns = [.. SoundFiles.Patterns, "*" + ClipProject.Ending, .. SoundFiles.VideoPatterns] }, new("Sounds") { Patterns = SoundFiles.Patterns }, new("Videos") { Patterns = SoundFiles.VideoPatterns }];

    async Task<IReadOnlyList<string>> Pick(string title, bool many)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return [];
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = many, FileTypeFilter = Types });
        return [.. files.Select(f => f.TryGetLocalPath()).OfType<string>()];
    }

    async Task PickAndOpen()
    {
        await OpenTabs(await Pick("Open sounds or videos", true));
    }

    static List<string> FilesIn(DragEventArgs e) =>
        [.. (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().Where(f => ClipProject.Is(f) || SoundFiles.Patterns.Concat(SoundFiles.VideoPatterns).Contains("*" + Path.GetExtension(f).ToLowerInvariant()))];

    /// <summary>The place on the curve under the mouse. Above and below the curve it is the end.</summary>
    int PlaceOf(DragEventArgs e) => e.GetPosition(_view) is var p && new Rect(_view.Bounds.Size).Contains(p) ? _view.SampleAt(p.X) : _doc?.Sound.Length ?? 0;

    /// <summary>Opens the first file when nothing is open. The others go into the open sound one after another, and what was after the place moves later.</summary>
    public async Task<bool> Add(IReadOnlyList<string> files, int at)
    {
        if (_doc is not { Sound.Length: > 0 })
        {
            if (!await OpenSound(files[0]) || _doc is not { } first) return false;
            (files, at) = ([.. files.Skip(1)], first.Sound.Length);
        }
        if (files.Count == 0) return true;
        if (_doc is not { } d) return false;
        return await Work(files.Count == 1 ? $"Adding {Path.GetFileName(files[0])}" : $"Adding {files.Count} files", async () =>
        {
            int to = at;
            var sound = await Task.Run(() =>
            {
                var all = d.Sound;
                foreach (string file in files)
                {
                    var piece = SoundFiles.ToRate(SoundFiles.Load(file), all.Rate);
                    int channels = Math.Max(all.Channels.Length, piece.Channels.Length);
                    if (SoundData.TooLong((long)all.Length + piece.Length, channels, all.Rate)) throw new InvalidOperationException($"A sound can be {SoundData.LongestMinutes(channels)} minutes long.");
                    all = SoundEdit.Replace(all, to, to, piece);
                    to += piece.Length;
                }
                return all;
            });
            await Change(d, sound, [new(at, at, to - at)]);
            ShowDoc(false, at, to);
        });
    }

    /// <summary>Opens it in the tab that shows. What was open before comes back with Undo.</summary>
    /// <param name="fixes">Cleaned at once. Undo brings the sound back as it was.</param>
    /// <param name="unsaved">The sound is not saved yet, and saving it asks for a place.</param>
    public Task<bool> OpenSound(string file, string? note = null, IReadOnlyList<SoundFix>? fixes = null, bool unsaved = false) => Work($"Opening {Path.GetFileName(file)}", async () =>
    {
        if (ClipProject.Is(file))
        {
            var project = await Task.Run(() => FromProject(ClipProject.Load(file), Path.GetFileNameWithoutExtension(file), file, true));
            _separated = null;
            Set(project);
            ShowDoc(true);
            _model.Remember(RecentKind.Sound, file);
            if (note != null) Tell(note);
            return;
        }
        var (sound, peaks, tags, labels) = await Task.Run(() => SoundFiles.Load(file) is var s ? (s, new SoundPeaks(s), SoundFiles.Tags(file), LabelsOf(file, s)) : default);
        bool video = SoundFiles.IsVideo(file);
        // The sound of a video has no file of its own yet either.
        bool own = !video && !unsaved;
        _separated = null;
        Set(new(sound, peaks, Path.GetFileNameWithoutExtension(file), own ? file : null, own) { Tags = tags, Labels = labels, InFile = own ? new(sound) : null });
        ShowDoc(true);
        if (own) _model.Remember(RecentKind.Sound, file);
        if (fixes is { Count: > 0 } && _doc is { } opened)
        {
            await Change(opened, await Task.Run(() => SoundFixes.Apply(sound, fixes)));
            ShowDoc(true);
        }
        if (note != null) Tell(note);
        else if (video) Tell("This is the sound of the video. Choose File > Export as to make a sound file of it.");
    });

    /// <summary>Opens a recording that only the person saves. Its file was there so that nothing is lost while it is recorded, and it stays if it can't be opened.</summary>
    public async Task OpenRecording(string file, string? note = null, IReadOnlyList<SoundFix>? fixes = null)
    {
        if (await OpenSound(file, note, fixes, true)) await RemoveRecording(file);
    }

    /// <summary>The file of a recording goes only when there is a copy for a crash.</summary>
    async Task RemoveRecording(string file)
    {
        if (await KeepCopy(_tab)) Remove(file);
    }

    /// <summary>The sound of the recording is open now, so its file is not needed.</summary>
    static void Remove(string file)
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write($"The recording {file} was not removed: {e.Message}"); }
    }

    static IReadOnlyList<SoundLabel> LabelsOf(string file, SoundData sound)
    {
        try { return SoundLabels.Load(file, sound.Rate, sound.Length); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"The labels of {file} were not read: {e.Message}");
            return [];
        }
    }

    /// <summary>Saves over the file that is open. A sound that has none yet, or one that can't be written, asks for a new one.</summary>
    async Task<bool> Save()
    {
        if (_doc is { File: { } own } && ClipProject.Is(own)) return await SaveTo(own);
        // A sound file has no room for the tracks, so they would be lost in it.
        if (_doc is { Others.Count: > 0 }) return await PickAndSave(OwnKind.Kind, UsualKind) != null;
        if (_doc is { File: { } file } && SoundFiles.Formats.Contains(Path.GetExtension(file).TrimStart('.').ToLowerInvariant())) return await SaveTo(file);
        return await PickAndSave(UsualKind) != null;
    }

    /// <summary>Always asks for the place. The file type is the present one at first, and all can be chosen.</summary>
    async Task<bool> SaveAs()
    {
        string now = Path.GetExtension(_doc?.File ?? "").TrimStart('.').ToLowerInvariant();
        string first = _doc is { Others.Count: > 0 } || ClipProject.Is(_doc?.File) ? OwnKind.Kind : SoundFiles.Formats.Contains(now) ? now : UsualKind;
        return await PickAndSave([first, .. Kinds.Append(OwnKind).Select(k => k.Kind).Where(k => k != first)]) != null;
    }

    /// <summary>Closes the tab that shows. Edits that are not saved are asked about first.</summary>
    void Close() => CloseTab(_tab);

    bool Clear()
    {
        if (_busy || _recording) return false;
        _playing?.Cancel();
        EndPause();
        Set(null);
        Tell("");
        ShowDoc(true);
        return true;
    }

    /// <summary>Goes on at once when everything is saved. Otherwise it asks about each tab that is not, and goes on after the last answer.</summary>
    /// <param name="from">What the question opens at.</param>
    public void IfSaved(Control from, Action then) => IfSaved(from, then, []);

    /// <summary>The same before the program quits. Nothing can be saved while something is recorded or made ready, so that comes first.</summary>
    public void IfSavedToQuit(Action then)
    {
        if (Saved || Free) IfSaved(_view, then);
        else Tell(_recording ? "Press Stop first. There are sounds that are not saved." : "There are sounds that are not saved. Try again when this is ready.", true);
    }

    void IfSaved(Control from, Action then, HashSet<Tab> answered)
    {
        if (_tabs.Where(t => !t.Saved && !answered.Contains(t)).OrderBy(t => t != _tab).FirstOrDefault() is not { } tab) Go();
        else if (this.Go(tab)) AskSaved(from, () =>
        {
            answered.Add(tab);
            // After this question has closed, so that the next one can open.
            if (_tabs.Any(t => !t.Saved && !answered.Contains(t))) Dispatcher.UIThread.Post(() => IfSaved(from, then, answered));
            else Go();
        });
        void Go()
        {
            DropCopies();
            then();
        }
    }

    /// <summary>Asks about the sound that shows, and goes on after a save or without one.</summary>
    void AskSaved(Control from, Action then)
    {
        // When a window closes or the program quits, it is in the middle of the sound, as in ImageMacro.
        var fly = new Flyout { Placement = from == _view ? PlacementMode.Center : PlacementMode.BottomEdgeAlignedRight };
        var text = Ui.Hint($"Do you want to save the changes to \"{_doc?.Name}\"?");
        text.MaxWidth = 360;
        async Task First(Func<Task<bool>> save)
        {
            // A save that failed or was cancelled keeps the sound open.
            if (await save()) then();
        }
        var save = Ui.Button("Save", () => { fly.Hide(); _ = First(Save); });
        var saveAs = Ui.Button("Save as…", () => { fly.Hide(); _ = First(SaveAs); }, "Choose where it is saved, and as what");
        save.Classes.Add("accent");
        fly.Content = Ui.Column(text, Ui.Row(save, saveAs, Ui.Button("Don't save", () => { fly.Hide(); then(); }), Ui.Button("Cancel", fly.Hide)));
        fly.ShowAt(from);
    }

    /// <summary>Takes the place of the window that asks where to save. Used by tests.</summary>
    internal Func<FilePickerSaveOptions, Task<string?>>? AskPlace { get; set; }

    /// <param name="kinds">The file types to choose from. The first one is chosen when the window opens.</param>
    async Task<string?> PickAndSave(params string[] kinds)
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
        var options = new FilePickerSaveOptions
        {
            Title = "Save the sound", SuggestedFileName = d.Name, DefaultExtension = kinds[0], SuggestedStartLocation = start,
            FileTypeChoices = [.. kinds.Select(k => new FilePickerFileType(k.ToUpperInvariant()) { Patterns = [$"*.{k}"] })]
        };
        string? path = AskPlace != null ? await AskPlace(options) : (await top.StorageProvider.SaveFilePickerAsync(options))?.TryGetLocalPath();
        return path != null && await SaveTo(path, kinds[0]) ? _savedTo : null;
    }

    /// <summary>Where the last save went.</summary>
    string? _savedTo;

    public Task<bool> SaveTo(string file, string kind = "wav")
    {
        if (_doc is not { Sound.Length: > 0 } d) return Task.FromResult(false);
        // Someone may have typed a name with another ending. One that is known is followed.
        if (!ClipProject.Is(file) && !SoundFiles.Formats.Contains(Path.GetExtension(file).TrimStart('.').ToLowerInvariant())) file += "." + kind;
        bool own = ClipProject.Is(file);
        return Work("Saving", async () =>
        {
            await Task.Run(() =>
            {
                if (own)
                {
                    ProjectOf(d).Save(file);
                    return;
                }
                if (d.Others.Count > 0) SoundFiles.Save(Together(d), file, d.Tags);
                else if (d.SoundIsInFile && string.Equals(d.File, file, StringComparison.OrdinalIgnoreCase) && File.Exists(file)) SoundFiles.SaveTags(file, d.Tags);
                else SoundFiles.Save(d.Sound, file, d.Tags);
                SoundLabels.Save(file, AllLabels(d), d.Sound.Rate);
            });
            _savedTo = file;
            _model.Remember(RecentKind.Sound, file);
            if (d.Others.Count > 0 && !own)
            {
                // The tracks are not in it, so the work itself is as unsaved as before.
                Tell($"Saved: {file}. The tracks are together in it. To go on with them later, save a ClipMacro file too.");
                return;
            }
            // The older versions are not what is in this file any more.
            foreach (var list in _tabs.SelectMany(t => new[] { t.Past, t.Future }))
                for (int i = 0; i < list.Count; i++)
                    if (string.Equals(list[i].File, file, StringComparison.OrdinalIgnoreCase)) list[i] = list[i] with { Saved = Same(list[i], d), InFile = own ? null : new(d.Sound) };
            foreach (var t in _tabs)
                if (t != _tab && t.Doc is { } o && string.Equals(o.File, file, StringComparison.OrdinalIgnoreCase)) t.Doc = o with { Saved = false, InFile = own ? null : new(d.Sound) };
            _doc = d with { File = file, Name = Path.GetFileNameWithoutExtension(file), Saved = true, InFile = own ? null : new(d.Sound) };
            DropCopy(_tab);
            _model.TellSaved(file);
            ShowDoc(false, _view.From, _view.To);
            Tell($"Saved: {file}" + (d.Labels.Count > 0 && !own ? $". The labels are beside it in {Path.GetFileName(SoundLabels.FileOf(file))}, which Audacity can open too." : ""));
        });
    }

    async Task PickAndConvert(string kind)
    {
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
        string? file = _doc is { Saved: true, File: { } f } && Path.Exists(f) && !ClipProject.Is(f) ? f : await PickAndSave(UsualKind);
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
        if (!down || e.Handled || _menu.IsOpen || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox or ComboBox or ComboBoxItem or SelectableTextBlock { SelectedText.Length: > 0 }) return;
        Action? act = (e.Key, e.KeyModifiers) switch
        {
            (Key.Space, KeyModifiers.None) => PlayOrPause,
            (Key.Delete, KeyModifiers.None) => Delete,
            (Key.Home, KeyModifiers.None) => () => GoTo(0),
            (Key.End, KeyModifiers.None) => () => GoTo(int.MaxValue),
            (Key.A, KeyModifiers.Control) => () => _view.Select(0, _doc?.Sound.Length ?? 0),
            (Key.C, KeyModifiers.Control) => Copy,
            (Key.X, KeyModifiers.Control) => Cut,
            (Key.V, KeyModifiers.Control) => Paste,
            (Key.Z, KeyModifiers.Control) => Undo,
            (Key.Y, KeyModifiers.Control) or (Key.Z, KeyModifiers.Control | KeyModifiers.Shift) => Redo,
            (Key.S, KeyModifiers.Control | KeyModifiers.Shift) => () => { if (!_busy && !_recording) _ = SaveAs(); },
            (Key.S, KeyModifiers.Control) => () => { if (!_busy && !_recording) _ = Save(); },
            (Key.W, KeyModifiers.Control) => Close,
            (Key.T, KeyModifiers.Control) => NewTab,
            (Key.Tab, KeyModifiers.Control) => () => NextTab(1),
            (Key.Tab, KeyModifiers.Control | KeyModifiers.Shift) => () => NextTab(-1),
            (Key.N, KeyModifiers.Control) => () => NewWindow?.Invoke(),
            (Key.O, KeyModifiers.Control) => () => { if (!_busy && !_recording) _ = PickAndOpen(); },
            (Key.B, KeyModifiers.Control) => () => AskLabel(),
            (Key.F1, KeyModifiers.None) => () => Use(WaveTool.Select),
            (Key.F2, KeyModifiers.None) => () => Use(WaveTool.Envelope),
            (Key.F3, KeyModifiers.None) => () => Use(WaveTool.Stretch),
            _ => null
        };
        if (act == null) return;
        act();
        e.Handled = true;
    }
}
