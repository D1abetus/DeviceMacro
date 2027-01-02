using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DeviceMacro.App.Images;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.App.Videos;

/// <summary>VideoMacro: cuts and joins videos, and adds texts, images and music to them.</summary>
public sealed partial class VideoPart : AppPart
{
    readonly AppModel _model;
    readonly VideoView _view = new() { MinHeight = 120 };
    readonly TimelineView _line = new();
    readonly SoundShelf _shelf = new();
    readonly VideoThumbs _thumbs = new();
    VideoPlayer? _player;
    readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(33) }, _keep = new() { Interval = TimeSpan.FromSeconds(3) };
    readonly Menu _menu = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel _nothing = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly StartScreen _begin;
    readonly TextBlock _tell = Ui.Hint(""), _about = Ui.Hint(""), _time = new() { VerticalAlignment = VerticalAlignment.Center, FontFeatures = [FontFeature.Parse("tnum")], MinWidth = 130 };
    readonly Border _middle = new() { CornerRadius = new CornerRadius(6), ClipToBounds = true }, _cover = new() { IsVisible = false, Background = Ui.Well };
    readonly Border _left = new() { IsVisible = false, Background = Ui.Notice, CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 8), Margin = new Thickness(0, 0, 0, 10) };
    readonly ContentControl _side = new() { Width = 300 };
    readonly Button _undo, _redo, _play;
    readonly MenuItem _menuUndo, _menuRedo;
    /// <summary>What can be used only when a project is open, something is on the timeline, or something of a kind is chosen.</summary>
    readonly List<(Control What, Func<bool> On)> _needs = [];
    /// <summary>Kept, because other threads must not ask for it after the app has ended.</summary>
    readonly Dispatcher _ui = Dispatcher.UIThread;
    bool _busy, _keepSide, _ended;
    CancellationTokenSource? _job;
    static List<TimeClip> _copied = [];

    public override string Title => "VideoMacro";
    public override PartIcon NewIcon() => new VideoIcon();
    protected override Page? Open => null;

    public TimelineView Line => _line;
    public VideoView View => _view;
    internal IReadOnlyList<ImageCommand> Commands => _commands;
    public string Told => _tell.Text ?? "";
    /// <summary>A file can be opened here now.</summary>
    public bool Free => !_busy;
    public bool Busy => _busy;
    public bool IsPlaying => _player?.IsPlaying == true;
    public long Time => _line.Time;

    internal event Action<VideoTab>? MovedOut;
    public event Action? NewWindow;
    /// <summary>What is open, for the title of the window.</summary>
    public event Action<string>? NameChanged;
    /// <summary>A picture of the video goes to ImageMacro.</summary>
    public event Action<SKBitmap, string>? PictureAsked;

    public VideoPart(AppModel model)
    {
        _model = model;
        _undo = ClipTools.Tool("Undo", ClipTools.Undo, "", Undo);
        _redo = ClipTools.Tool("Redo", ClipTools.Redo, "", Redo);
        (_keyTips[_undo], _keyTips[_redo]) = (("Undo", "Undo", "Takes back what was done last"), ("Redo", "Redo", "Does it again"));
        _menuUndo = Item("Undo", Undo, "Ctrl+Z");
        _menuRedo = Item("Redo", Redo, "Ctrl+Y");

        bool Ready() => Doc != null && !_busy;
        bool Some() => Ready() && !Doc!.IsEmpty;
        bool Any() => Ready() && _line.Chosen_.Count > 0;
        bool One(Func<TimeClip, bool> which) => Ready() && ChosenOne is { } c && which(c);
        T Needs<T>(T item, Func<bool> on) where T : Control
        {
            _needs.Add((item, on));
            return item;
        }

        foreach (var menu in new[]
        {
            Sub("File", Item("New window", () => NewWindow?.Invoke(), "Ctrl+Shift+N"), Item("New…", AskNew, "Ctrl+N", "An empty project in the shape that you choose"), Item("Open…", () => _ = PickAndOpen(), "Ctrl+O", "Opens a VideoMacro project, or makes a new one of videos"), Needs(Item("Close", Close, "Ctrl+W"), () => _tab != null), new Separator(),
                Needs(Item("Save", () => _ = Save(), "Ctrl+S", "Saves the project, so that you can go on with it later. The finished video is made with Export video."), Ready), Needs(Item("Save as…", () => _ = SaveAs(), "Ctrl+Shift+S"), Ready), new Separator(),
                Needs(Item("Export video…", () => _ = AskExport(), "Ctrl+E", "Makes the finished MP4 video"), Some), Needs(Item("Export only the sound…", () => _ = ExportSound(), null, "Saves the sound of the whole project as MP3 or another sound file"), Some), Needs(Item("Save the captions…", () => _ = SaveCaptions(), null, "As an SRT file, such as for YouTube"), () => Ready() && Captions.Of(Doc!).Any()), Needs(Item("Save this picture…", () => _ = SavePicture(), "Ctrl+Shift+E", "Saves what shows at the line as an image"), Some)),
            Sub("Edit", Needs(_menuUndo, () => Ready() && _tab!.Undoes != null), Needs(_menuRedo, () => Ready() && _tab!.Redoes != null), new Separator(), Needs(Item("Cut", () => Copy(true), "Ctrl+X"), Any), Needs(Item("Copy", () => Copy(false), "Ctrl+C"), Any), Item("Paste", () => _ = Paste(), "Ctrl+V", "Puts the copied pieces, or copied files, at the line"), Needs(Item("Duplicate", Duplicate, "Ctrl+D", "Makes another one after it"), Any), Needs(Item("Delete", Delete, "Delete", "Takes the chosen pieces away. The main row closes the gap."), Any), new Separator(),
                Needs(Item("Select all", () => _line.Choose(Doc!.All.Select(c => c.Id)), "Ctrl+A"), Some), Needs(Item("All captions…", () => _ = ShowCaptions(), null, "Correct the texts under each other"), () => Ready() && Captions.Of(Doc!).Any()), new Separator(), Item("Settings and shortcuts…", ShowSettings, null, "Choose the keys for everything in VideoMacro")),
            Sub("Add", Item("Files…", () => _ = PickFiles(), "Ctrl+I", "Videos, images and sounds from this computer"), Item("Text", AddText, "T", "Writes on the video"), Item("Color", AddColor, null, "A piece of one color, such as behind a title"), new Separator(), Item("Record the screen…", () => _ = AskScreen(), null, "Makes a video of the screen, a window or an area, with its sound"), Needs(Item("Captions from speech…", () => _ = AskCaptions(), null, "Writes what is said in the video at the right moments"), Some)),
            Sub("Piece", Needs(Item("Split", SplitHere, "S", "Cuts the piece in two at the line"), Some), Needs(Item("Split everything", SplitAll, "Shift+S", "Cuts also the layers and the sounds at the line"), Some), Needs(Item("Cut away the beginning", () => TrimHere(true), "Q", "From the start of the piece to the line"), Some), Needs(Item("Cut away the end", () => TrimHere(false), "W", "From the line to the end of the piece"), Some), new Separator(),
                Needs(Item("Mute or unmute", MuteChosen, "M"), () => Any() && Picked.Any(c => c.Kind == ClipKind.Sound || c.HasSound)), Needs(Item("Move to a layer", () => Do("Move to a layer", d => d.ToLayer(ChosenOne!.Id)), null, "Puts it on top of the main row, for a picture in the picture"), () => One(c => Doc!.InMain(c.Id))), Needs(Item("Move to the main row", () => Do("Move to the main row", d => d.ToMain(ChosenOne!.Id)), null, "Puts it between the others"), () => One(c => c.Kind is not (ClipKind.Text or ClipKind.Sound) && !Doc!.InMain(c.Id))), new Separator(),
                Needs(Item("Find the file…", () => _ = FindFile(), null, "When the file has been moved or another one should be there"), () => One(c => c.File.Length > 0))),
            Sub("View", Item("Play or pause", PlayOrStop, ""), new Separator(), Item("Zoom in", () => _line.Zoom(0.7), "Ctrl+OemPlus"), Item("Zoom out", () => _line.Zoom(1 / 0.7), "Ctrl+OemMinus"), Item("Show all", _line.ShowAll, "Ctrl+D0")),
            Sub("Advanced", Needs(Item("Freeze the picture", FreezeHere, null, "The picture at the line stays still for 2 seconds"), Some), Needs(Item("Take the sound to its own row", () => Do("Take the sound", d => d.TakeSound(ChosenOne!.Id)), null, "Then it can be cut and moved apart from the picture"), () => One(c => c is { Kind: ClipKind.Video, HasSound: true, Muted: false, Still: false })), Needs(Item("Edit the sound in ClipMacro", () => _ = EditSound(), null, "Opens the sound of the chosen piece. Saving it in ClipMacro brings it back to the video."), () => One(c => c.Kind == ClipKind.Sound || c is { Kind: ClipKind.Video, HasSound: true, Muted: false, Still: false })), Needs(Item("Edit the image in ImageMacro", () => _ = EditImage(), null, "Opens the chosen image. Saving it in ImageMacro brings it back to the video."), () => One(c => c.Kind == ClipKind.Image)), Needs(Item("Open this picture in ImageMacro", () => _ = PictureToImages(), null, "Takes what shows at the line"), Some))
        }) _menu.Items.Add(menu);
        _menu.Closed += (_, _) => _view.Focus();

        Button Top(string name, string shape, string tip, Action act, string? id = null, Func<bool>? on = null)
        {
            var b = ClipTools.Tool(name, shape, tip, act);
            if (id != null) _keyTips[b] = (id, name, tip);
            return on == null ? b : Needs(b, on);
        }
        Button Wordy(string text, string shape, string tip, Action act, string id, Func<bool>? on = null)
        {
            var b = Top(text, shape, tip, act, id, on);
            var picture = (Control)b.Content!;
            b.Content = null;
            b.Content = Ui.Row(picture, new TextBlock { Text = text });
            (b.Width, b.Padding) = (double.NaN, new Thickness(10, 0));
            return b;
        }
        static StackPanel Near(params Control[] items)
        {
            var row = Ui.Row(items);
            row.Spacing = 4;
            return row;
        }
        Needs(_undo, () => Ready() && _tab!.Undoes != null);
        Needs(_redo, () => Ready() && _tab!.Redoes != null);
        var export = Ui.Button("Export video", () => _ = AskExport());
        export.Classes.Add("accent");
        _keyTips[export] = ("Export video…", "Export video", "Makes the finished MP4 video");
        Needs(export, Some);
        var quick = new DockPanel { Children = { Docked(export, Dock.Right), Spaced(16,
            Near(Top("New", ImageTools.New, "An empty project", AskNew, "New…"), Top("Open", ImageTools.Open, "Opens a project or videos", () => _ = PickAndOpen(), "Open…"), Top("Save", ImageTools.Save, "Saves the project", () => _ = Save(), "Save", Ready)),
            Near(Wordy("Add files", ImageTools.Plus, "Videos, images and sounds", () => _ = PickFiles(), "Files…"), Wordy("Text", "M3,5 V2 H17 V5 M10,2 V18 M7,18 H13", "Writes on the video", AddText, "Text"), Wordy("Color", "M10,2 C14,7 16,10 16,12.5 A6,5.5 0 0 1 4,12.5 C4,10 6,7 10,2 Z", "A piece of one color", AddColor, "Color"), Wordy("Record", "M2,3 H18 V14 H2 Z M6,18 H14 M10,6.5 A2,2 0 1 0 10.01,6.5 Z", "Makes a video of the screen, a window or an area", () => _ = AskScreen(), "Record the screen…")),
            Near(_undo, _redo)) } };

        _play = ClipTools.Tool("Play", ClipTools.Play, "", PlayOrStop, false);
        _play.Width = 46;
        ((Avalonia.Controls.Shapes.Path)_play.Content!).Fill = Ui.Ink;
        ToolTip.SetTip(_play, "Play or pause (Space)");
        Needs(_play, Some);
        Control moves = Spaced(4, Top("To the beginning", ClipTools.Start, "Home", () => Go(0), null, Some), Top("One frame back", "M13,4 L6,10 L13,16", "Left arrow. Shift and the arrow go a second.", () => Step(-1), null, Some), _play, Top("One frame forward", "M7,4 L14,10 L7,16", "Right arrow. Shift and the arrow go a second.", () => Step(1), null, Some), Top("To the end", ClipTools.End, "End", () => Go(Doc!.Length), null, Some)),
            tools = Spaced(4, Wordy("Split", "M10,1 V19 M7.5,5 H2 V15 H7.5 M12.5,5 H18 V15 H12.5", "Cuts the piece in two at the line", SplitHere, "Split", Some), Top("Cut away the beginning", "M8,2 V18 M12,5 H18 V15 H12 M2,7 L5,13 M5,7 L2,13", "From the start of the piece to the line", () => TrimHere(true), "Cut away the beginning", Some), Top("Cut away the end", "M12,2 V18 M8,5 H2 V15 H8 M15,7 L18,13 M18,7 L15,13", "From the line to the end of the piece", () => TrimHere(false), "Cut away the end", Some), Top("Delete", ClipTools.Delete, "Takes the chosen pieces away", Delete, "Delete", Any)),
            zooms = Spaced(4, Top("Zoom out", ClipTools.ZoomOut, "Ctrl and the mouse wheel do the same", () => _line.Zoom(1 / 0.7), "Zoom out"), Top("Zoom in", ClipTools.ZoomIn, "Ctrl and the mouse wheel do the same", () => _line.Zoom(0.7), "Zoom in"), Top("Show all", ClipTools.ZoomAll, "Fits the whole video to the window", _line.ShowAll, "Show all"));
        moves.HorizontalAlignment = HorizontalAlignment.Center;
        var bar = new Grid { ColumnDefinitions = new("*,Auto,*"), Children = { Spaced(12, tools), moves, Docked(Spaced(14, _time, zooms), Dock.Right) } };
        foreach (var (i, c) in bar.Children.Index()) Grid.SetColumn(c, i);
        bar.Children[2].HorizontalAlignment = HorizontalAlignment.Right;

        _begin = new StartScreen(model, RecentKind.Video, new VideoIcon(), "Make a video", "Add or drop videos, images and music here",
        [
            new("Add files", ImageTools.Plus, "Videos, images and sounds for a new video", () => _ = PickFiles()), new("Open a project", ImageTools.Open, "Opens a VideoMacro project, or makes a new one of videos (Ctrl+O)", () => _ = PickAndOpen()),
            new("New project", ImageTools.New, "An empty project in the shape that you choose (Ctrl+N)", AskNew), new("Paste", ClipTools.Paste, "Takes the files that were copied (Ctrl+V)", () => _ = Paste())
        ], OpenProject, text => Tell(text, true));
        _middle.Child = new Panel { Children = { _view, _begin, _cover } };
        var upper = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12, Children = { _middle, _side } };
        Grid.SetColumn(_side, 1);
        var between = new GridSplitter { Height = 8, Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Rows };
        var lineBox = new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = _line };
        _tell.TextTrimming = _about.TextTrimming = TextTrimming.CharacterEllipsis;
        var bottom = new DockPanel { Children = { Docked(_about, Dock.Right), _tell } };
        var grid = new Grid
        {
            RowDefinitions = [new(GridLength.Auto), new(3, GridUnitType.Star) { MinHeight = 190 }, new(GridLength.Auto), new(GridLength.Auto), new(2, GridUnitType.Star) { MinHeight = 150 }, new(GridLength.Auto)],
            RowSpacing = 6, Children = { quick, upper, between, bar, lineBox, bottom }
        };
        foreach (var (i, c) in grid.Children.Index()) Grid.SetRow(c, i);

        _tabRow.Chosen += key => ShowTab((VideoTab)key);
        _tabRow.CloseAsked += key => CloseTab((VideoTab)key);
        _tabRow.WindowAsked += key => MoveOut((VideoTab)key);
        _tabRow.Moved += MoveTab;
        var title = new TextBlock { Text = Title, FontSize = 20, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
        var hint = Ui.Hint("Add or drop videos, images and music here");
        (hint.TextWrapping, hint.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        _nothing.Children.AddRange([new TextBlock { Text = "No video open", FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, hint]);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10), Children = { Docked(title, Dock.Left), Docked(_menu, Dock.Left), new Panel { Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _nothing, _tabRow } } } };
        var main = Ui.Card(grid);
        main.Padding = new Thickness(14);
        Grid.SetRow(_left, 1);
        Grid.SetRow(main, 2);
        Content = new Grid { RowDefinitions = new("Auto,Auto,*"), Children = { head, _left, main } };

        (_line.Shelf, _line.Thumbs, _line.Snaps, _line.Together) = (_shelf, _thumbs, !model.Config.VideoLoose, !model.Config.VideoApart);
        _shelf.Changed += () => _ui.Post(_line.InvalidateVisual, DispatcherPriority.Background);
        _thumbs.Changed += () => _ui.Post(_line.InvalidateVisual, DispatcherPriority.Background);
        _line.Sought += t => Go(t);
        _line.Edited += (d, what) => Push(d, what);
        _line.Previewed += Preview;
        _line.SelectionChanged += () => { _fresh = true; ShowView(); ShowSide(); ShowButtons(); };
        _line.Opened += id => EditText(id);
        _line.MenuAsked += id => OpenMenu(id);
        _line.JoinAsked += AskPassage;
        _view.Here = () => Doc is not { } d ? [] : [.. d.Places().Where(p => p.Has(Here)).Select(p => p.Clip.At(p.Start, Here)), .. d.Layers.Where(c => c.Start <= Here && Here < c.End).OrderBy(c => c.Row).Select(c => c.At(c.Start, Here))];
        _view.Picked += id => _line.Choose(id == null ? [] : [id]);
        _view.Opened += EditText;
        _view.Changed += (clip, what, done) =>
        {
            if (Doc is not { } d || d.PlaceOf(clip.Id) is not { } was) return;
            clip = was.Clip.Put(was.Start, Here, clip);
            if (done) Push(d.With(clip), what);
            else Preview(d.With(clip), Here);
        };
        _clock.Tick += (_, _) => Tick();
        _keep.Tick += (_, _) =>
        {
            _keep.Stop();
            foreach (var t in _tabs) VideoRescue.Keep(t);
        };

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = !_busy && FilesIn(e).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
            var at = e.GetPosition(_line);
            _line.ShowDrop(e.DragEffects != DragDropEffects.None && new Rect(_line.Bounds.Size).Contains(at) ? at : null);
            e.Handled = true;
        });
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => _line.ShowDrop(null));
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            e.Handled = true;
            _line.ShowDrop(null);
            var at = e.GetPosition(_line);
            if (FilesIn(e) is { Count: > 0 } files) _ = Add(files, new Rect(_line.Bounds.Size).Contains(at) ? _line.DropAt(at) : null);
        });
        AttachedToVisualTree += (_, _) => { model.Changed += ShowKeys; ShowKeys(); ShowLeft(); };
        DetachedFromVisualTree += (_, _) => { model.Changed -= ShowKeys; Stop(); };
        model.FileSaved += OnSaved;
        ShowKeys();
        ShowAll();
    }

    static StackPanel Spaced(double gap, params Control[] items)
    {
        var row = Ui.Row(items);
        row.Spacing = gap;
        return row;
    }

    static Control Docked(Control c, Dock to)
    {
        DockPanel.SetDock(c, to);
        return c;
    }

    /// <summary>A line of the menu, which can have a shortcut.</summary>
    MenuItem Item(string text, Action act, string? keys = null, string? tip = null)
    {
        var item = new MenuItem { Header = text };
        if (tip != null) ToolTip.SetTip(item, tip);
        item.Click += (_, _) => Dispatcher.UIThread.Post(act);
        _commands.Add(_keyItems[item] = new(text, keys ?? "", act, () => item.IsEnabled) { Store = c => c.VideoKeys });
        return item;
    }

    MenuItem Sub(string text, params Control[] items)
    {
        var sub = new MenuItem { Header = text };
        foreach (var i in items)
        {
            sub.Items.Add(i);
            if (i is MenuItem m && _keyItems.TryGetValue(m, out var c)) c.Group = text;
        }
        return sub;
    }

    void Tell(string text, bool wrong = false)
    {
        (_tell.Text, _tell.Foreground) = (text, wrong ? Ui.Warning : Ui.Muted);
        ToolTip.SetTip(_tell, text.Length > 0 ? text : null);
    }

    // --- what shows --------------------------------------------------------------------

    /// <summary>The moment that shows. At the very end it is the last picture.</summary>
    long Here => Doc is { } d ? Math.Clamp(_line.Time, 0, Math.Max(0, d.Length - 1)) : 0;
    IEnumerable<TimeClip> Picked => Doc?.All.Where(c => _line.Chosen_.Contains(c.Id)) ?? [];
    TimeClip? ChosenOne => _line.Chosen_.Count == 1 ? Doc?.Find(_line.Chosen_.First()) : null;

    void ShowAll()
    {
        _nothing.IsVisible = _begin.IsVisible = _tab == null;
        NameChanged?.Invoke(_tab == null ? "" : _tab.Saved ? _tab.Title : _tab.Title + " *");
        ShowTabs();
        ShowPicture();
        ShowView();
        ShowButtons();
        if (!_keepSide) ShowSide();
        ShowTime();
    }

    void ShowTime()
    {
        // The settings of a moving picture are those of its start or its end, whichever is nearer to the line.
        if (_atEnd is { } end && !IsPlaying && ChosenOne is { } moving && end != AtEnd(moving)) Dispatcher.UIThread.Post(ShowSide);
        int fps = Doc?.Fps ?? 30;
        _time.Text = $"{TimelineView.TimeText(_line.Time, fps)} / {TimelineView.TimeText(Doc?.Length ?? 0, fps)}";
        _about.Text = Doc is { } d ? $"{d.Width} x {d.Height}  ·  {d.Fps} frames per second  ·  {(_tab!.Saved ? "saved" : "not saved")}" : "";
    }

    void ShowButtons()
    {
        foreach (var (c, on) in _needs) c.IsEnabled = on();
        _menuUndo.Header = _tab?.Undoes is { } u ? $"Undo: {u}" : "Undo";
        _menuRedo.Header = _tab?.Redoes is { } r ? $"Redo: {r}" : "Redo";
        _view.Locked = _busy;
        _line.IsHitTestVisible = _side.IsEnabled = !_busy;
        bool plays = IsPlaying;
        ((Avalonia.Controls.Shapes.Path)_play.Content!).Data = Geometry.Parse(plays ? ClipTools.Pause : ClipTools.Play);
        AutomationProperties.SetName(_play, plays ? "Pause" : "Play");
    }

    VideoPlayer Player()
    {
        if (_player != null) return _player;
        _player = new(_shelf, () => MakeSpeaker != null ? MakeSpeaker() : OperatingSystem.IsWindows() ? new WindowsVideoSpeaker(_model.Config.ClipOutput ?? _model.Config.SoundOutput) : null);
        _player.Shown += (b, t) => _ui.Post(() => { if (!_ended) _view.Show(b); });
        _player.Ended += why => _ui.Post(() =>
        {
            Stop();
            if (why != null) Tell($"The video could not be played: {why}", true);
        });
        _player.Failed += (file, why) => _ui.Post(() => Tell(file.Length > 0 ? $"{Path.GetFileName(file)} can't be shown: {why}" : why, true));
        return _player;
    }
    /// <summary>Takes the place of the sound device. Used by tests.</summary>
    internal Func<IVideoSpeaker?>? MakeSpeaker { get; set; }

    void ShowPicture()
    {
        if (Doc is not { IsEmpty: false } d)
        {
            _view.Show((Avalonia.Media.Imaging.Bitmap?)null);
            return;
        }
        if (IsPlaying) _player!.Change(d);
        else Player().Show(d, Here);
    }

    /// <summary>The frame around the chosen one shows only when it is in the picture now.</summary>
    void ShowView()
    {
        if (Doc is not { } d) return;
        bool seen = ChosenOne is { HasPicture: true } c && d.PlaceOf(c.Id) is { } p && p.Has(Here);
        _view.Show(d, seen && !IsPlaying ? ChosenOne!.At(d.PlaceOf(ChosenOne!.Id)!.Value.Start, Here) : null);
    }

    void Preview(VideoDoc d, long time)
    {
        if (IsPlaying) _player!.Change(d);
        else Player().Show(d, Math.Clamp(time, 0, Math.Max(0, d.Length - 1)));
    }

    // --- playing -----------------------------------------------------------------------

    void Go(long time)
    {
        if (Doc is not { } d) return;
        bool plays = IsPlaying;
        if (plays) _player!.Stop();
        _line.Time = Math.Clamp(time, 0, d.Length);
        if (plays && _line.Time < d.Length) _player!.Play(d, _line.Time);
        else
        {
            if (plays) Stop();
            ShowPicture();
            ShowView();
        }
        ShowTime();
        if (_line.Time < _line.First || _line.Time > _line.First + _line.Shown) _line.Follow();
    }

    void Step(int pictures)
    {
        if (Doc is not { } d) return;
        Stop();
        Go(d.TimeOf(Math.Max(0, d.FrameAt(_line.Time) + pictures)));
    }

    /// <summary>To the next or the last cut.</summary>
    void Jump(int way)
    {
        if (Doc is not { } d) return;
        var cuts = d.Edges([]).Distinct().Where(t => way > 0 ? t > _line.Time : t < _line.Time).ToList();
        if (cuts.Count > 0) Go(way > 0 ? cuts.Min() : cuts.Max());
    }

    void PlayOrStop()
    {
        if (IsPlaying)
        {
            Stop();
            return;
        }
        if (Doc is not { IsEmpty: false } d || _busy) return;
        Player().Play(d, _line.Time >= d.Length ? 0 : _line.Time);
        _clock.Start();
        ShowView();
        ShowButtons();
    }

    void Stop()
    {
        if (!_clock.IsEnabled) return;
        _clock.Stop();
        _player!.Stop();
        if (Doc is { } d) _line.Time = Math.Min(d.Snap(_player.Now), d.Length);
        ShowTime();
        ShowPicture();
        ShowView();
        ShowButtons();
    }

    void Tick()
    {
        if (!IsPlaying) return;
        _line.Time = Math.Min(_player!.Now, Doc?.Length ?? 0);
        _line.Follow();
        ShowTime();
    }

    // --- the versions ------------------------------------------------------------------

    /// <summary>Something else was chosen after the last edit, so the next one is not a part of it.</summary>
    bool _fresh;
    void Push(VideoDoc doc, string what, bool merge = false, IEnumerable<string>? choose = null)
    {
        if (_tab == null || ReferenceEquals(doc, _tab.Now)) return;
        _tab.Add(doc, what, merge && !_fresh);
        _fresh = false;
        _line.Show(doc, choose);
        if (_line.Time > doc.Length) _line.Time = doc.Length;
        Tell("");
        Kept();
        ShowAll();
    }

    void Kept()
    {
        _keep.Stop();
        _keep.Start();
    }

    /// <summary>Does an edit, and tells why when it can't be done.</summary>
    void Do(string what, Func<VideoDoc, VideoDoc> edit, IEnumerable<string>? choose = null)
    {
        if (Doc is not { } d || _busy) return;
        try
        {
            var made = edit(d);
            if (_line.Together) made = VideoEdit.Follow(d, made);
            Push(made.Tidy(), what, false, choose);
        }
        catch (InvalidOperationException e) { Tell(e.Message, true); }
    }

    void Undo()
    {
        if (!_busy && _tab?.Undo() == true) Back();
    }

    void Redo()
    {
        if (!_busy && _tab?.Redo() == true) Back();
    }

    void Back()
    {
        _line.Show(Doc!);
        if (_line.Time > Doc!.Length) _line.Time = Doc.Length;
        Tell("");
        Kept();
        ShowAll();
    }

    async Task Work(string what, Func<Task> act)
    {
        if (_busy) return;
        _busy = true;
        ShowButtons();
        Tell($"{what}…");
        try
        {
            await act();
            if (_tell.Text == $"{what}…") Tell("");
        }
        catch (OperationCanceledException) { Tell("Cancelled."); }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException or InvalidDataException or System.Runtime.InteropServices.COMException)
        {
            Tell(e.Message, true);
            Log.Write($"VideoMacro, {what}: {e.Message}");
        }
        finally
        {
            _busy = false;
            ShowButtons();
        }
    }

    // --- edits -------------------------------------------------------------------------

    void SplitHere()
    {
        // What is chosen and under the line, or else the main row.
        var ids = Picked.Where(c => Doc!.PlaceOf(c.Id) is { } p && p.Start < _line.Time && _line.Time < p.End).Select(c => c.Id).ToList();
        Do("Split", d => d.Split(_line.Time, ids.Count > 0 ? ids : null));
    }

    void SplitAll() => Do("Split everything", d => d.Split(_line.Time, [.. d.All.Select(c => c.Id)]));

    void TrimHere(bool start)
    {
        if (Doc is not { } d) return;
        long at = d.Snap(_line.Time);
        var under = Picked.Select(c => d.PlaceOf(c.Id)!.Value).Where(p => p.Start < at && at < p.End).ToList();
        if (under.Count == 0) under = [.. d.Places().Where(p => p.Start < at && at < p.End).TakeLast(1)];
        if (under.Count == 0)
        {
            Tell("Move the line inside a piece first.", true);
            return;
        }
        Do(start ? "Cut away the beginning" : "Cut away the end", x => under.Aggregate(x, (now, p) => start ? now.TrimStart(p.Clip.Id, at - p.Start) : now.TrimEnd(p.Clip.Id, at - p.End)));
        // The same picture is under the line also after the cut.
        if (start && under[0] is var first && Doc!.PlaceOf(first.Clip.Id) is { } now) Go(now.Start);
    }

    void Delete()
    {
        var ids = _line.Chosen_.ToList();
        if (ids.Count > 0) Do("Delete", d => d.Remove(ids), []);
    }

    void MuteChosen()
    {
        var ids = Picked.Where(c => c.Kind == ClipKind.Sound || c.HasSound).Select(c => c.Id).ToList();
        bool mute = Picked.Any(c => ids.Contains(c.Id) && !c.Muted);
        Do(mute ? "Mute" : "Unmute", d => d.Change(ids, c => c with { Muted = mute }));
    }

    void Copy(bool cut)
    {
        if (Doc is not { } d || _line.Chosen_.Count == 0) return;
        _copied = [.. Picked.Select(c => c with { Start = d.PlaceOf(c.Id)!.Value.Start, Row = d.InMain(c.Id) ? -1 : c.Row })];
        // So that Paste knows these to be newer than files that were copied before.
        _ = TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(string.Join("\n", _copied.Select(c => c.Kind == ClipKind.Text ? c.Text : c.Name)));
        if (cut) Delete();
        Tell(_copied.Count == 1 ? "Copied 1 piece." : $"Copied {_copied.Count} pieces.");
    }

    async Task Paste()
    {
        if (_busy) return;
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } board)
            try
            {
                if ((await board.TryGetFilesAsync() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().Where(CanAdd).ToList() is { Count: > 0 } files)
                {
                    await Add(files, _tab == null ? null : (_line.Time, true, 0));
                    return;
                }
            }
            catch (Exception e) { Log.Write($"VideoMacro, paste: {e.Message}"); } // Another program can hold the clipboard.
        if (_copied.Count == 0) Tell("There is nothing to paste. Copy pieces here, or files in a folder.", true);
        else if (_tab == null) Tell("Open a project first.", true);
        else Put("Paste", _copied, _line.Time);
    }

    void Put(string what, IReadOnlyList<TimeClip> clips, long at)
    {
        long first = clips.Min(c => c.Start);
        var made = clips.Select(c => c with { Id = TimeClip.NewId() }).ToList();
        Do(what, d =>
        {
            var main = made.Where(c => c.Row < 0).Select(c => c with { Row = 0, Start = 0 }).ToList();
            if (main.Count > 0) d = d.AddMain(d.IndexAt(at), main);
            foreach (var c in made.Where(c => c.Row >= 0))
            {
                var to = c with { Start = d.Snap(at + c.Start - first) };
                d = c.Kind == ClipKind.Sound ? d.AddSound(to, c.Row) : d.AddLayer(to, c.Row);
            }
            return d;
        }, made.Select(c => c.Id));
    }

    void Duplicate()
    {
        if (Doc is not { } d || _line.Chosen_.Count == 0) return;
        var all = Picked.Select(c => c with { Start = d.PlaceOf(c.Id)!.Value.Start, Row = d.InMain(c.Id) ? -1 : c.Row }).ToList();
        Put("Duplicate", all, all.Max(c => c.Start + c.Duration));
        _line.GrowView();
    }

    /// <summary>A new project when none is open.</summary>
    void Begin()
    {
        if (_tab == null) AddTab(new VideoDoc(), "New video");
    }

    void AddText()
    {
        if (_busy) return;
        Begin();
        var clip = new TimeClip { Kind = ClipKind.Text, Name = "Text", Text = "Your text", Length = VideoEdit.TextLength, Start = Doc!.Snap(_line.Time), Y = 0.82, Bold = true, Shadow = true };
        Do("Add a text", d => d.AddLayer(clip), [clip.Id]);
        if (Doc.Find(clip.Id) == null) return;
        if (Doc.Length == clip.Duration) _line.ShowAll();
        EditText(clip.Id);
    }

    /// <summary>Takes the mouse to the field where the text is written.</summary>
    void EditText(string id)
    {
        if (Doc?.Find(id) is not { Kind: ClipKind.Text } c) return;
        // What is written must be seen.
        if (Here < c.Start || Here >= c.End) Go(c.Start);
        Dispatcher.UIThread.Post(() =>
        {
            _textBox?.Focus();
            _textBox?.SelectAll();
        }, DispatcherPriority.Background);
    }

    void AddColor()
    {
        if (_busy) return;
        Begin();
        var clip = new TimeClip { Kind = ClipKind.Color, Name = "Color", Color = "#1F2937", Length = VideoEdit.ImageLength };
        Do("Add a color", d => d.AddMain(d.IndexAt(_line.Time), clip), [clip.Id]);
        _line.GrowView();
    }

    void FreezeHere()
    {
        if (Doc is not { IsEmpty: false } d) return;
        if (d.Places().FindLast(p => p.Has(Here)) is not { Clip: { Kind: ClipKind.Video } c } p)
        {
            Tell("Move the line to a video of the main row first.", true);
            return;
        }
        var still = c.At(p.Start, Here) with { Id = TimeClip.NewId(), Still = true, From = c.InFile(p.Start, Here), Speed = 1, Length = 2 * VideoDoc.Second, FadeIn = 0, FadeOut = 0, Passage = Passage.None };
        Do("Freeze the picture", x => x.Freeze(_line.Time, still), [still.Id]);
    }

    // --- adding files ------------------------------------------------------------------

    static bool CanAdd(string file) => VideoProjects.IsMedia(file) || VideoProjects.IsProject(file);
    static List<string> FilesIn(DragEventArgs e) => [.. (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().Where(CanAdd)];

    /// <summary>Puts files on the timeline, or opens them when they are projects.</summary>
    /// <param name="at">Where they were dropped. Otherwise videos and images go to the end and sounds to the line.</param>
    public async Task Add(IReadOnlyList<string> files, (long Time, bool Main, int Row)? at = null)
    {
        foreach (string file in files.Where(VideoProjects.IsProject)) await OpenProject(file);
        var media = files.Where(f => !VideoProjects.IsProject(f)).ToList();
        if (media.Count == 0) return;
        await Work("Opening", async () =>
        {
            List<TimeClip> made = [];
            List<string> wrong = [];
            foreach (string file in media)
                try { made.Add(await Task.Run(() => VideoExport.Look(file))); }
                catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException) { wrong.Add(e.Message); }
            if (made.Count > 0) Place(made, at);
            if (wrong.Count > 0) Tell(string.Join(" ", wrong), true);
        });
        _line.GrowView();
    }

    void Place(List<TimeClip> made, (long Time, bool Main, int Row)? at)
    {
        bool was = _busy;
        _busy = false; // Only this edit may go on now.
        try
        {
            Begin();
            Do(made.Count == 1 ? "Add a file" : "Add files", d =>
            {
                // The first video tells what shape the project has.
                if (d.IsEmpty && !_sized.Contains(_tab!) && made.FirstOrDefault(c => c.Kind == ClipKind.Video) is { FileWidth: > 0 } first) d = d with { Width = VideoProjects.Even(first.FileWidth), Height = VideoProjects.Even(first.FileHeight), Fps = NearFps(first.FileFps) };
                var main = made.Where(c => c.Kind != ClipKind.Sound).ToList();
                if (at is { Main: false } over)
                {
                    long start = d.Snap(over.Time);
                    foreach (var c in main)
                    {
                        d = d.AddLayer(c with { Start = start }, over.Row);
                        start += c.Duration;
                    }
                }
                else d = d.AddMain(at is { } there ? d.IndexAt(there.Time) : d.Main.Count, main);
                long sound = d.Snap(at?.Time ?? _line.Time);
                foreach (var c in made.Where(c => c.Kind == ClipKind.Sound))
                {
                    d = d.AddSound(c with { Start = sound });
                    sound += c.Duration;
                }
                return d;
            }, made.Select(c => c.Id));
        }
        finally { _busy = was; }
    }
    internal static readonly int[] Rates = [24, 25, 30, 50, 60];
    static int NearFps(double fps) => fps > 0 ? Rates.MinBy(r => Math.Abs(r - fps)) : 30;
    /// <summary>Projects whose shape the person has chosen.</summary>
    readonly HashSet<VideoTab> _sized = [];

    async Task PickFiles()
    {
        if (_busy || TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Add files", AllowMultiple = true, FileTypeFilter = [new("Videos, images and sounds") { Patterns = VideoProjects.Media }] });
        if (files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() is { Count: > 0 } all) await Add(all);
    }

    async Task FindFile()
    {
        if (_busy || ChosenOne is not { File.Length: > 0 } c || TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = $"Find {c.Name}", FileTypeFilter = [new("Videos, images and sounds") { Patterns = VideoProjects.Media }] });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) await UseFile(c.File, path);
    }

    /// <summary>Every piece of the old file uses the new one.</summary>
    internal Task UseFile(string old, string file) => Work("Opening", async () =>
    {
        var now = await Task.Run(() => VideoExport.Look(file));
        if (Doc is not { } d) return;
        var ids = d.All.Where(c => c.File == old).ToList();
        if (ids.Any(c => c.Kind != now.Kind && !(c.Kind == ClipKind.Sound && now.HasSound))) throw new InvalidOperationException($"{now.Name} is not the same kind of file.");
        if (ids.Any(c => c.HasEnd && c.From + c.Length > now.FileLength + VideoDoc.Second / 10)) throw new InvalidOperationException($"{now.Name} is shorter than the part that is used.");
        _player?.Frames.TryAgain();
        _thumbs.Forget(file);
        Push(d.Change([.. ids.Select(c => c.Id)], c => c with { File = file, Name = now.Name, FileLength = c.HasEnd ? now.FileLength : 0, FileWidth = now.FileWidth, FileHeight = now.FileHeight, HasSound = now.HasSound, Length = c.HasEnd ? Math.Min(c.Length, now.FileLength - c.From) : c.Length }), "Find the file");
    });

    // --- opening and saving ------------------------------------------------------------

    async Task PickAndOpen()
    {
        if (_busy || TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Open a project or a video", AllowMultiple = true, FileTypeFilter = [new("Projects and videos") { Patterns = ["*" + VideoProjects.Own, .. VideoProjects.Media] }] });
        if (files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() is { Count: > 0 } all) await OpenFiles(all);
    }

    /// <summary>Opens projects, and makes a new project of other files.</summary>
    public async Task OpenFiles(IReadOnlyList<string> all)
    {
        if (all.Any(f => !VideoProjects.IsProject(f)) && Doc is { IsEmpty: false }) AddTab(new VideoDoc(), "New video");
        await Add(all);
    }

    public Task OpenProject(string file) => Work("Opening", async () =>
    {
        if (_tabs.FirstOrDefault(t => file.Equals(t.File, StringComparison.OrdinalIgnoreCase)) is { } open)
        {
            SwitchTo(open);
            return;
        }
        var doc = await Task.Run(() => VideoProjects.Open(file));
        AddTab(doc, Path.GetFileName(file), file);
        int gone = await Task.Run(() => doc.All.Select(c => c.File).Where(f => f.Length > 0).Distinct().Count(f => !File.Exists(f)));
        if (gone > 0) Tell($"{(gone == 1 ? "1 file was" : $"{gone} files were")} not found. Right-click the red piece and choose Find the file.", true);
    });

    /// <summary>Takes the place of the window that asks where to save. Used by tests.</summary>
    internal Func<FilePickerSaveOptions, Task<string?>>? AskPlace { get; set; }

    async Task<string?> PickPlace(string title, string name, (string Name, string Ending)[] kinds, Environment.SpecialFolder usual)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return null;
        string folder = Path.GetDirectoryName(_tab?.File) ?? Environment.GetFolderPath(usual, Environment.SpecialFolderOption.DoNotVerify);
        IStorageFolder? start = null;
        try { start = await top.StorageProvider.TryGetFolderFromPathAsync(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { } // The dialog then opens where Windows wants.
        var options = new FilePickerSaveOptions { Title = title, SuggestedFileName = name, DefaultExtension = kinds[0].Ending[1..], SuggestedStartLocation = start, FileTypeChoices = [.. kinds.Select(k => new FilePickerFileType(k.Name) { Patterns = ["*" + k.Ending] })] };
        string? path = AskPlace != null ? await AskPlace(options) : (await top.StorageProvider.SaveFilePickerAsync(options))?.TryGetLocalPath();
        return path == null || kinds.Any(k => path.EndsWith(k.Ending, StringComparison.OrdinalIgnoreCase)) ? path : path + kinds[0].Ending;
    }

    string PlainTitle => _tab is { File: not null } t ? Path.GetFileNameWithoutExtension(t.Title) : Doc?.Main.FirstOrDefault(c => c.File.Length > 0) is { } c ? Path.GetFileNameWithoutExtension(c.Name) + " edited" : "My video";

    Task<bool> Save() => _tab?.File is { } file ? SaveTo(file) : SaveAs();

    async Task<bool> SaveAs() => !_busy && _tab != null && await PickPlace("Save the project", PlainTitle, [("VideoMacro project", VideoProjects.Own)], Environment.SpecialFolder.MyVideos) is { } path && await SaveTo(path);

    public async Task<bool> SaveTo(string file)
    {
        if (_tab is not { } tab) return false;
        bool done = false;
        await Work("Saving", async () =>
        {
            var d = tab.Now;
            await Task.Run(() => VideoProjects.Save(d, file));
            (tab.SavedDoc, tab.File, tab.Title, done) = (d, file, Path.GetFileName(file), true);
            VideoRescue.Drop(tab);
            _model.Remember(RecentKind.Video, file);
            ShowAll();
            Tell($"Saved: {file}. Keep the videos, images and sounds in their places, because the project uses them from there.");
        });
        return done;
    }

    /// <summary>For an extra window that closes.</summary>
    public void Leave()
    {
        _job?.Cancel();
        _model.FileSaved -= OnSaved;
        _clock.Stop();
        _keep.Stop();
        foreach (var t in _tabs) VideoRescue.Drop(t);
        // Its pictures go with the player, also those that are still on their way.
        _ended = true;
        _view.Show(null);
        _player?.Dispose();
        _shelf.Dispose();
        _thumbs.Dispose();
    }

    void IfSaved(Action then)
    {
        if (_tab is not { Saved: false } tab)
        {
            then();
            return;
        }
        async Task First(Func<Task<bool>> save)
        {
            // A save that failed or was cancelled keeps the project open.
            if (await save()) then();
        }
        _question?.Hide();
        var fly = _question = new Flyout { Placement = PlacementMode.Center };
        var text = Ui.Hint($"Do you want to save the changes to \"{tab.Title}\"?");
        text.MaxWidth = 360;
        Button Way(string name, Action act) => Ui.Button(name, () => { fly.Hide(); Dispatcher.UIThread.Post(act); });
        var save = Way("Save", () => _ = First(Save));
        save.Classes.Add("accent");
        fly.Content = Ui.Column(text, Ui.Row(save, Way("Save as…", () => _ = First(SaveAs)), Way("Don't save", then), Ui.Button("Cancel", fly.Hide)));
        fly.ShowAt(_middle);
    }
    Flyout? _question;

    /// <summary>Tells about projects that were left unsaved when the program or the computer stopped.</summary>
    void ShowLeft()
    {
        var files = VideoRescue.Left();
        _left.IsVisible = files.Count > 0;
        if (files.Count == 0) return;
        var open = Ui.Button("Open", () =>
        {
            foreach (string file in files)
                try
                {
                    TakeTab(new(VideoProjects.Open(file), "Recovered video") { SavedDoc = null });
                    VideoRescue.Keep(_tab!);
                    VideoRescue.Delete(file);
                }
                catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { Tell(e.Message, true); }
            _left.IsVisible = false;
        });
        var no = Ui.Button("Delete", () =>
        {
            foreach (string file in files) VideoRescue.Delete(file);
            _left.IsVisible = false;
        });
        _left.Child = Ui.Row(new TextBlock { Text = files.Count == 1 ? "VideoMacro closed before a project was saved." : $"VideoMacro closed before {files.Count} projects were saved." }, open, no);
    }

    // --- keys --------------------------------------------------------------------------

    public override void Reload() { }
    public override void Refresh() { }

    /// <summary>Keys that can't be chosen for anything else.</summary>
    internal static bool Fixed(Key key, KeyModifiers with) => with == KeyModifiers.None && key is Key.Escape or Key.Enter or Key.Space or Key.Home or Key.End || with is KeyModifiers.None or KeyModifiers.Shift && key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Tab;

    public override void OnKey(KeyEventArgs e, bool down)
    {
        if (!down || e.Handled || _menu.IsOpen || ImageKeys.OnlyModifier(e.Key)) return;
        var focus = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        if (focus == _textBox && e.Key == Key.Escape)
        {
            e.Handled = true;
            _view.Focus();
            return;
        }
        if (focus is TextBox or ComboBoxItem || focus is ComboBox or Slider && !e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        bool shift = e.KeyModifiers == KeyModifiers.Shift;
        int many = shift ? Doc?.Fps ?? 30 : 1;
        Action? act = e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift && Doc != null && !_busy ? e.Key switch
        {
            Key.Space when !shift => PlayOrStop,
            Key.Left => () => Step(-many),
            Key.Right => () => Step(many),
            Key.Up => () => Jump(-1),
            Key.Down => () => Jump(1),
            Key.Home when !shift => () => Go(0),
            Key.End when !shift => () => Go(Doc.Length),
            Key.Escape when !shift => () => { if (!_line.Cancel()) _line.Choose(); },
            _ => null
        } : null;
        if (act == null && !Fixed(e.Key, e.KeyModifiers))
        {
            string keys = ImageKeys.Text(e.Key, e.KeyModifiers);
            var command = _commands.FirstOrDefault(c => c.Keys(_model.Config) == keys) ?? (keys == "Ctrl+Shift+Z" ? _commands.First(c => c.Name == "Redo") : null);
            if (command?.On() == true && !(_busy && command.Group != "View")) act = command.Act;
        }
        if (act == null) return;
        e.Handled = true;
        act();
    }

    readonly List<ImageCommand> _commands = [];
    readonly Dictionary<MenuItem, ImageCommand> _keyItems = [];
    readonly Dictionary<Button, (string Id, string Name, string Tip)> _keyTips = [];
    string? _keysShown;

    /// <summary>They can be changed in another window and on the home page too.</summary>
    void ShowKeys()
    {
        string now = string.Join("\n", _commands.Select(c => c.Keys(_model.Config)));
        if (now == _keysShown) return;
        _keysShown = now;
        foreach (var (item, c) in _keyItems) item.InputGesture = ImageKeys.Gesture(c.Keys(_model.Config));
        foreach (var (b, (id, name, tip)) in _keyTips)
        {
            string keys = ImageKeys.Show(_commands.First(c => c.Name == id).Keys(_model.Config));
            ToolTip.SetTip(b, $"{name}. {tip}{(keys.Length > 0 ? $" ({keys})" : "")}");
        }
    }
}
