using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>
/// The recorder's window for one macro: record and play on top, the steps that can be added on the left, and the steps as a table.
/// Steps are replaced and never changed, so that undo can keep the old ones.
/// </summary>
public sealed partial class MacroEditor : UserControl
{
    const int MostUndo = 200;

    /// <summary>What undo brings back: the steps, the place of the Start box in Block mode, and the branches.</summary>
    sealed record Before(MacroStep[] Steps, List<int>? Start, MacroBranch[] Branches);

    readonly AppModel _model;
    /// <summary>The first list of the macro and its branches, from left to right.</summary>
    readonly List<StepsPane> _panes = [];
    /// <summary>The list that was used last. The buttons, the menus and the recording are for it.</summary>
    StepsPane _pane;
    readonly Grid _lists = new();
    readonly ScrollViewer _across = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    /// <summary>The steps of the list that was used last.</summary>
    List<MacroStep> Steps => _pane.Steps;
    BlockView Blocks => _pane.Blocks;
    /// <summary>Adds a list of steps that plays at the same time.</summary>
    readonly Button _branch = WithSign("Add branch", Forked, Ui.Outline, 36);
    readonly Stack<Before> _undo = new(), _redo = new();
    readonly Border _top = new();
    readonly BigButton _record, _play, _stop;
    /// <summary>Plays the macro one step at a time.</summary>
    readonly Button _debug = WithSign("Debug", Bug, BigButton.Orange, 40);
    readonly Button _save, _copy, _paste, _cut, _delete, _edit, _undoButton, _redoButton, _all, _tidy;
    readonly Control _tools;
    /// <summary>Finds a step from all the menus.</summary>
    readonly Button _search = new();
    /// <summary>Takes the names of the menus away and brings them back.</summary>
    readonly Button _shrink = new() { Width = 32, Height = 34, Padding = new(0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
    readonly Border _side = new() { Background = Ui.Line, CornerRadius = new CornerRadius(8), Padding = new Thickness(6) };
    /// <summary>The names beside the pictures on the left edge.</summary>
    readonly List<TextBlock> _names = [];
    readonly DockPanel _find = new() { Margin = new(0, 0, 0, 6) };
    /// <summary>Shows all the mouse movements of the macro on the screen without playing it.</summary>
    readonly ToggleButton _paths = new() { Height = 36, Padding = new Thickness(14, 0), VerticalContentAlignment = VerticalAlignment.Center, Content = "Mouse path", Focusable = false };
    /// <summary>Changes between the list and the boxes. One of the two is always on.</summary>
    readonly ToggleButton _mode = Half("Block mode"), _listMode = Half("List");
    readonly MousePathOverlay.Preview _preview;
    /// <summary>For the tests.</summary>
    internal static Action<MousePathOverlay>? PreviewShown { get; set; }
    readonly TextBlock _note = Ui.Hint("");
    /// <summary>What is played now, and how far it is.</summary>
    readonly TextBlock _playing = new() { Foreground = FolderLooks.Tone(StepRow.Green), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
    readonly ProgressBar _far = new() { Width = 220, MinWidth = 0, Height = 6, MinHeight = 0, Maximum = 1, CornerRadius = new(3), Foreground = FolderLooks.Tone(StepRow.Green), Background = Ui.Line, VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel _progress = new() { Orientation = Orientation.Horizontal, Spacing = 10, IsVisible = false };
    readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(60) };
    /// <summary>The copied steps. They can also be pasted into another macro.</summary>
    static List<MacroStep> _copied = [];
    /// <summary>Another window has to know that there is something to paste.</summary>
    static event Action? CopiedChanged;
    RecorderBar? _bar;
    internal RecorderBar? Bar => _bar;

    /// <summary>The person is done with this macro.</summary>
    public event Action? Closed;
    public Macro Macro { get; }

    public MacroEditor(AppModel model, Macro macro)
    {
        (_model, Macro) = (model, macro);
        BeginVersion();
        _pane = MakePane(null);
        _panes.Add(_pane);
        var r = model.Recorder;
        // As wide as their longest text, so that Stop does not move under the mouse.
        _record = new() { TextWidth = 72, Steady = true };
        _record.Click += (_, _) => { if (r.RecordsFor(this)) r.PauseRecording(!r.RecordingPaused); else Record(); };
        _stop = new() { Steady = true };
        _stop.Click += (_, _) => { if (r.RecordsFor(this)) r.StopRecording(); else r.StopPlaying(Macro.Id); };
        _play = new() { TextWidth = 72, Steady = true };
        _play.Click += (_, _) =>
        {
            if (!r.Runs(Macro.Id))
            {
                _playPressed = Environment.TickCount64;
                Play(true);
                return;
            }
            // The second half of a double click on Play lands here.
            if (Environment.TickCount64 - _playPressed < DoubleClick) return;
            if (r.IsPaused(Macro.Id)) r.ContinuePlaying(Macro.Id);
            else r.PausePlaying(Macro.Id);
        };

        ToolTip.SetTip(_debug, "Plays the macro one step at a time and shows the values of the variables");
        _debug.Click += (_, _) => Debug();

        Avalonia.Automation.AutomationProperties.SetName(_paths, "Mouse Path Overlay All");
        _preview = new(model, w => PreviewShown?.Invoke(w));
        ToolTip.SetTip(_paths, "Shows all the mouse movements of this macro on the screen without playing it. Press again to hide them.");
        _paths.IsCheckedChanged += (_, _) => { if (ShowPaths() is { Length: > 0 } problem) model.Say(problem); };

        Avalonia.Automation.AutomationProperties.SetName(_mode, "Block mode");
        ToolTip.SetTip(_mode, "Shows the steps as boxes that are joined with lines");
        ToolTip.SetTip(_listMode, "Shows the steps as a list");
        _mode.IsChecked = r.Settings.Blocks;
        _listMode.Click += (_, _) =>
        {
            _mode.IsChecked = false;
            // A press turns it off when it is on already.
            _listMode.IsChecked = true;
        };
        _mode.IsCheckedChanged += (_, _) =>
        {
            r.Settings.Blocks = InBlocks;
            model.SaveSoon();
            ShowMode();
        };
        ToolTip.SetTip(_branch, "Adds a list of steps that plays beside the first one, and the line Start branch that starts it");
        _branch.Click += (_, _) => AddBranch();

        _save = Ui.Button("Save", Save, "Saves the macro now (Ctrl+S). Changes are also saved by themselves.");
        _save.Classes.Add("accent");
        (_save.Height, _save.MinWidth, _save.HorizontalContentAlignment, _save.VerticalContentAlignment) = (40, 84, HorizontalAlignment.Center, VerticalAlignment.Center);
        _savedShown.Tick += (_, _) => ShowUnsaved();

        _copy = ClipTools.Tool("Copy", ClipTools.Copy, "Keeps the selected steps for Paste, also into another macro (Ctrl+C)", Copy);
        _paste = ClipTools.Tool("Paste", ClipTools.Paste, "Puts what was cut or copied below the selected steps, or at the end (Ctrl+V)", Paste);
        _cut = ClipTools.Tool("Cut", ClipTools.Cut, "Takes the selected steps away and keeps them for Paste (Ctrl+X)", Cut);
        _delete = ClipTools.Tool("Delete", ClipTools.Delete, "Takes the selected steps away (Delete)", DeleteSelected);
        _edit = ClipTools.Tool("Edit", ClipTools.Edit, "Opens the settings of the selected step (Enter or a double click). With many steps selected, gives all their waits the same time.", () => { if (_pane.Selected.Count > 1 && _pane.One < 0) EditDelays(); else EditSelected(); });
        _undoButton = ClipTools.Tool("Undo", ClipTools.Undo, "Ctrl+Z", Undo);
        _redoButton = ClipTools.Tool("Redo", ClipTools.Redo, "Ctrl+Y", Redo);
        _all = ClipTools.Tool("Select all", ClipTools.SelectAll, "Ctrl+A", () => _pane.SelectAll());
        _tidy = ClipTools.Tool("Tidy up", Broom, "Tidies a recording: keys become texts, long pauses get shorter and useless movements go away", Tidy);
        foreach (var b in new[] { _undoButton, _redoButton, _copy, _cut, _paste, _delete, _edit, _all, _tidy })
        {
            MacroCard.Fill(b, Brushes.Transparent, Ui.Chosen);
            b.Resources["ButtonBackgroundDisabled"] = Brushes.Transparent;
        }
        _tools = Group(1, _undoButton, _redoButton, _copy, _cut, _paste, _delete, _edit, _all, _tidy);
        var found = new Flyout { Placement = PlacementMode.RightEdgeAlignedTop };
        var search = new StepSearchBox(c =>
        {
            found.Hide();
            _ = Add(c);
        });
        found.Content = search;
        found.Opened += (_, _) => search.Start();
        _search.Flyout = found;
        Avalonia.Automation.AutomationProperties.SetName(_search, "Search steps");
        ToolTip.SetTip(_search, "Search the steps of all the menus (Ctrl+F)");
        (_search.Height, _search.Padding, _search.HorizontalAlignment, _search.VerticalContentAlignment) = (34, new(6, 0), HorizontalAlignment.Stretch, VerticalAlignment.Center);
        MacroCard.Fill(_search, Ui.Well, Ui.Chosen);
        _search.Content = Named("Search steps", new Icon(Glass, Ui.Muted, 20), Ui.Muted);
        _shrink.Click += (_, _) =>
        {
            r.Settings.SmallMenus = !r.Settings.SmallMenus;
            model.SaveSoon();
            ShowSide();
        };
        _find.Children.AddRange([_shrink, _search]);
        var tools = new StackPanel { Spacing = 2 };
        foreach (var g in StepCatalog.Groups)
        {
            var b = new Button { Padding = new Thickness(6, 3), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Content = Named(g.Name, new Icon(g.Shape, g.Brush), Ui.Ink) };
            MacroCard.Fill(b, Brushes.Transparent, Ui.Chosen);
            Avalonia.Automation.AutomationProperties.SetName(b, g.Name);
            b.Flyout = MenuOf(g);
            tools.Children.Add(b);
        }

        _across.Content = _lists;
        _across.SizeChanged += (_, _) => FitLists();
        // Above the menus, and always in sight.
        _side.Child = new DockPanel { Children = { Dock_(_find, Dock.Top), new ScrollViewer { Content = tools } } };
        _progress.Children.AddRange([_playing, _far]);
        _watch.Tick += (_, _) => ShowProgress();
        var bottom = new DockPanel { Children = { Dock_(_check, Dock.Right), Dock_(_progress, Dock.Right), _note } };
        _progress.Margin = new(0, 0, 12, 0);
        _check.Click += (_, _) => Check();
        ToolTip.SetTip(_check, "Lists everything that is wrong with the macro, such as a missing file, before you play it");
        var grid = new Grid { RowDefinitions = new("Auto,*,Auto"), ColumnDefinitions = new("Auto,*"), RowSpacing = 12, ColumnSpacing = 10, Children = { _top, _side, _across, bottom } };
        Grid.SetColumnSpan(_top, 2);
        Grid.SetRow(_side, 1);
        Grid.SetRow(_across, 1);
        Grid.SetColumn(_across, 1);
        Grid.SetRow(bottom, 2);
        Grid.SetColumnSpan(bottom, 2);
        Content = Ui.Card(grid);

        // In the tray the shortcuts are left to other programs.
        IDisposable? host = null;
        Window? window = null;
        void Used(object? sender, EventArgs e) => model.Recorder.Open(this);
        AttachedToVisualTree += (_, _) =>
        {
            model.Recorder.Open(this);
            window = TopLevel.GetTopLevel(this) as Window;
            host = window?.GetObservable(IsVisibleProperty).Subscribe(new Seen(on => { if (!on) _paths.IsChecked = false; model.Recorder.WindowShown(this, on); }));
            if (window != null) window.Activated += Used;
            model.Recorder.StateChanged += OnRecorder;
            model.Recorder.RunningChanged += ShowPlay;
            model.Changed += OnChanged;
            CopiedChanged += ShowTools;
            OnRecorder();
            OnChanged();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            host?.Dispose();
            if (window != null) window.Activated -= Used;
            _paths.IsChecked = false;
            model.Recorder.Close(this);
            model.Recorder.StateChanged -= OnRecorder;
            model.Recorder.RunningChanged -= ShowPlay;
            if (_stays) ComeBack();
            model.Changed -= OnChanged;
            CopiedChanged -= ShowTools;
            _bar?.Close();
            _bar = null;
            _debugging?.Close();
            _watch.Stop();
            ShowUnsaved();
        };
        // Two macros can be open in two windows. The shortcuts belong to the one that was used last.
        AddHandler(PointerPressedEvent, (_, _) => model.Recorder.Open(this), RoutingStrategies.Tunnel, true);
        Load();
    }

    internal sealed class Seen(Action<bool> next) : IObserver<bool>
    {
        public void OnNext(bool value) => next(value);
        public void OnCompleted() { }
        public void OnError(Exception error) { }
    }

    /// <summary>Playing and recording have the screen for themselves. What is wrong, or an empty text.</summary>
    string ShowPaths()
    {
        if (_paths.IsChecked == true && _model.Recorder.State == RecorderState.Idle) return _preview.Show(Macro);
        _preview.Hide();
        return "";
    }

    // --- how it looks ------------------------------------------------------------------

    static Control Dock_(Control c, Dock where)
    {
        DockPanel.SetDock(c, where);
        return c;
    }

    /// <summary>A picture with its name, which the left edge shows only when it is wide.</summary>
    Control Named(string name, Icon sign, IBrush brush)
    {
        var text = new TextBlock { Text = name, FontSize = 13, Foreground = brush, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        _names.Add(text);
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { sign, text } };
    }

    void ShowSide()
    {
        bool small = _model.Recorder.Settings.SmallMenus;
        _side.Width = small ? 48 : 218;
        foreach (var n in _names) n.IsVisible = !small;
        // Below each other when there is no room beside.
        DockPanel.SetDock(_shrink, small ? Dock.Top : Dock.Right);
        _shrink.Content = small ? "»" : "«";
        _shrink.Margin = small ? new(0, 0, 0, 4) : new(4, 0, 0, 0);
        string tip = small ? "Show the names of the menus" : "Show only the pictures";
        ToolTip.SetTip(_shrink, tip);
        Avalonia.Automation.AutomationProperties.SetName(_shrink, tip);
    }

    /// <summary>One half of the choice between the list and the boxes.</summary>
    static ToggleButton Half(string text)
    {
        var b = new ToggleButton { Height = 32, Padding = new Thickness(12, 0), VerticalContentAlignment = VerticalAlignment.Center, Focusable = false, CornerRadius = new(6) };
        b.Resources["ToggleButtonBackground"] = Brushes.Transparent;
        Avalonia.Automation.AutomationProperties.SetName(b, text);
        return b;
    }

    /// <summary>A thin frame around buttons that belong together.</summary>
    static Border Group(double gap, params Control[] parts)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = gap };
        row.Children.AddRange(parts);
        return new() { BorderBrush = Ui.Line, BorderThickness = new(1), CornerRadius = new(9), Padding = new(3), Background = Ui.Well, Child = row, HorizontalAlignment = HorizontalAlignment.Left };
    }

    internal static readonly Geometry Glass = Geometry.Parse("M17,10.5 A6.5,6.5 0 1 1 4,10.5 A6.5,6.5 0 1 1 17,10.5 Z M15.3,15.3 L21,21"),
        Bug = Geometry.Parse("M7,12 A5,5 0 0 1 17,12 L17,15.5 A5,5 0 0 1 7,15.5 Z M7.3,10.5 L16.7,10.5 M12,10.5 L12,20.5 M9,7.5 A3,3 0 0 1 15,7.5 M9.8,4.8 L8,2.5 M14.2,4.8 L16,2.5 M7,11 L3.5,8.5 M17,11 L20.5,8.5 M7,14 L2.8,14 M17,14 L21.2,14 M7.6,17.5 L4,20.5 M16.4,17.5 L20,20.5"),
        Forked = Geometry.Parse("M6,2.5 v5 M6,7.5 v14 M3,18.5 l3,3 l3,-3 M6,7.5 h9 q3,0 3,3 v11 M15,18.5 l3,3 l3,-3"),
        Rows = Geometry.Parse("M8,6 H21 M8,12 H21 M8,18 H21 M3.5,6 h.5 M3.5,12 h.5 M3.5,18 h.5"), Pencil = Geometry.Parse("M3,21 L4.5,15.5 L16,4 A2,2 0 0 1 19,4 L20,5 A2,2 0 0 1 20,8 L8.5,19.5 Z M14,6 L18,10"),
        Boxes = Geometry.Parse("M3,3 h9 v6 h-9 Z M12,15 h9 v6 h-9 Z M7.5,9 v9 h4.5"),
        Gear = Geometry.Parse("M10.2,4.8 L10.4,1.9 L13.6,1.9 L13.8,4.8 L15.8,5.7 L18.0,3.7 L20.3,6.0 L18.3,8.2 L19.2,10.2 L22.1,10.4 L22.1,13.6 L19.2,13.8 L18.3,15.8 L20.3,18.0 L18.0,20.3 L15.8,18.3 L13.8,19.2 L13.6,22.1 L10.4,22.1 L10.2,19.2 L8.2,18.3 L6.0,20.3 L3.7,18.0 L5.7,15.8 L4.8,13.8 L1.9,13.6 L1.9,10.4 L4.8,10.2 L5.7,8.2 L3.7,6.0 L6.0,3.7 L8.2,5.7 Z M15.2,12 A3.2,3.2 0 1 1 8.8,12 A3.2,3.2 0 1 1 15.2,12 Z");

    /// <summary>A button with a sign before its text.</summary>
    static Button WithSign(string text, Geometry shape, IBrush brush, double height)
    {
        var b = new Button { Height = height, Padding = new Thickness(10, 0), VerticalContentAlignment = VerticalAlignment.Center };
        b.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new Icon(shape, brush, 20), new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } } };
        Avalonia.Automation.AutomationProperties.SetName(b, text);
        return b;
    }

    internal sealed class Icon : Control
    {
        readonly Geometry _shape;
        readonly IPen _pen;
        public Icon(Geometry shape, IBrush brush, double size = 24, double thick = 1.8)
        {
            (_shape, _pen) = (shape, new Pen(brush, thick, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round));
            (Width, Height) = (size, size);
        }
        public override void Render(DrawingContext dc)
        {
            using var _ = dc.PushTransform(Matrix.CreateScale(Bounds.Width / 24, Bounds.Height / 24));
            dc.DrawGeometry(null, _pen, _shape);
        }
    }

    static MenuItem Item(string text, Action act, object? key = null)
    {
        var item = new MenuItem { Header = text };
        if (key is KeyGesture g) item.InputGesture = g;
        item.Click += (_, _) => act();
        return item;
    }

    /// <summary>The steps of a group for any menu, with its submenus.</summary>
    internal static IEnumerable<MenuItem> StepItems(StepGroup g, Action<StepChoice> picked) => g.Menus.SelectMany(part =>
    {
        var steps = part.Choices.Select(c => Item(c.Name, () => picked(c))).ToList();
        return part.Name.Length == 0 ? steps : [new MenuItem { Header = part.Name, ItemsSource = steps }];
    });

    MenuFlyout MenuOf(StepGroup g)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.RightEdgeAlignedTop };
        foreach (var i in StepItems(g, c => _ = Add(c))) menu.Items.Add(i);
        if (g.Name == "Wait")
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Edit all selected waits", EditDelays));
        }
        return menu;
    }

    MenuFlyout ContextMenuOf()
    {
        var menu = new MenuFlyout();
        foreach (var i in (object[])
        [
            Item("Edit", EditSelected, new KeyGesture(Key.Enter)), .. StepActions(), new Separator(), Item("Cut", Cut, new KeyGesture(Key.X, KeyModifiers.Control)), Item("Copy", Copy, new KeyGesture(Key.C, KeyModifiers.Control)),
            Item("Paste", Paste, new KeyGesture(Key.V, KeyModifiers.Control)), Item("Delete", DeleteSelected, new KeyGesture(Key.Delete)), new Separator(),
            Item("Select all", () => _pane.SelectAll(), new KeyGesture(Key.A, KeyModifiers.Control)), Item("Edit all selected waits", EditDelays), new Separator(),
            Item("Find and replace", Replace, new KeyGesture(Key.H, KeyModifiers.Control)), Item("Tidy up", Tidy), Item("Older versions", ShowVersions)
        ])
            menu.Items.Add(i);
        return menu;
    }

    void LoadTop()
    {
        var m = Macro;
        var name = Ui.Input(m.Name, "Name", v => { m.Name = v; Changed(); });
        // It looks like a title until it is used.
        (name.MinWidth, name.MaxWidth, name.FontSize, name.FontWeight, name.BorderThickness, name.VerticalAlignment) = (60, 300, 19, FontWeight.Bold, new(0), VerticalAlignment.Center);
        name.Padding = new(8, 5);
        name.Resources["TextControlBackground"] = Brushes.Transparent;
        ToolTip.SetTip(name, "The name of the macro. Click to change it.");
        // An empty name would leave a blank line in the macro list.
        name.LostFocus += (_, _) => NeedName();
        _name = name;
        var settings = WithSign("Settings", Gear, Ui.Muted, 40);
        ToolTip.SetTip(settings, "Playback, recording and shortcuts");
        settings.Click += async (_, _) =>
        {
            await new RecorderSettingsWindow(_model).Open(settings);
            OnRecorder();
        };
        var pencil = new Button { Width = 28, Height = 28, Padding = new(0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Content = new Icon(Pencil, Ui.Muted, 15, 2.2) };
        MacroCard.Fill(pencil, Brushes.Transparent, Ui.Chosen);
        Avalonia.Automation.AutomationProperties.SetName(pencil, "Change the name");
        pencil.Click += (_, _) => { name.Focus(); name.SelectAll(); };
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { name, pencil } };
        if (_model.Config.Folders.Find(f => f.Id == m.Folder) is { } folder)
            title.Children.Add(new TextBlock { Text = folder.Name, Foreground = Ui.Muted, FontSize = 13, MaxWidth = 160, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new(6, 0, 0, 0) });
        // The same buttons go into new rows when the top is made again.
        foreach (Control c in new Control[] { _record, _play, _stop, _debug, _save, _mode, _listMode, _branch, _paths, _tools }) (c.Parent as Panel)?.Children.Remove(c);
        foreach (var b in new[] { _record, _play, _stop })
        {
            b.Height = 36;
            MacroCard.Fill(b, Brushes.Transparent, Ui.Chosen);
            b.Resources["ButtonBackgroundDisabled"] = Brushes.Transparent;
        }
        var back = Ui.Button("← Back", CloseEditor);
        (back.Height, back.VerticalContentAlignment) = (40, VerticalAlignment.Center);
        _top.Child = new StackPanel { Spacing = 10, Children =
        {
            new TwoEnds(Line(back, title), Line(Group(2, _record, _play, _stop), _debug, settings, _save)),
            new TwoEnds(Line(Group(2, _listMode, _mode), _branch), Line(_paths, _tools))
        } };

        static WrapPanel Line(params Control[] parts)
        {
            foreach (var p in parts) p.VerticalAlignment = VerticalAlignment.Center;
            var line = Ui.Wrap(parts);
            line.ItemSpacing = 8;
            return line;
        }
    }

    TextBox? _name;

    void NeedName()
    {
        if (!string.IsNullOrWhiteSpace(Macro.Name)) return;
        Macro.Name = _model.Config.FreeMacroName("Macro");
        _model.Touch();
        _name!.Text = Macro.Name;
    }

    readonly DispatcherTimer _savedShown = new() { Interval = TimeSpan.FromSeconds(2) };
    /// <summary>The person pressed Save, so the macro stays even when it is still empty.</summary>
    public bool Saved { get; private set; }

    void Save()
    {
        NeedName();
        if (!_model.Save()) return;
        Saved = true;
        BeginVersion();
        _save.Content = "Saved ✓";
        _savedShown.Stop();
        _savedShown.Start();
    }

    void ShowUnsaved()
    {
        _savedShown.Stop();
        _save.Content = "Save";
    }

    /// <summary>Draws the macro again, for example after its keys got other names.</summary>
    public void Load()
    {
        LoadTop();
        ShowSide();
        ShowMode();
    }

    // --- Block mode --------------------------------------------------------------------

    bool InBlocks => _mode.IsChecked == true;

    void ShowMode()
    {
        _listMode.IsChecked = !InBlocks;
        foreach (var (b, shape) in new[] { (_listMode, Rows), (_mode, Boxes) })
            b.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new Icon(shape, b.IsChecked == true ? Brushes.White : Ui.Outline, 18), new TextBlock { Text = Avalonia.Automation.AutomationProperties.GetName(b), VerticalAlignment = VerticalAlignment.Center } } };
        SyncPanes();
        foreach (var p in _panes) p.ShowMode();
        ShowMark();
    }

    // --- branches ----------------------------------------------------------------------

    StepsPane MakePane(string? id)
    {
        var p = new StepsPane(Macro, id, () => InBlocks, () => _model.Recorder.Settings.Rows);
        // What it has depends on what is selected.
        var menu = new MenuFlyout();
        menu.Opening += (_, _) =>
        {
            Use(p);
            menu.Items.Clear();
            var now = ContextMenuOf();
            foreach (var i in now.Items.ToList())
            {
                now.Items.Remove(i);
                menu.Items.Add(i);
            }
        };
        p.List.ContextFlyout = menu;
        p.SelectionChanged += () => { if (p == _pane) ShowTools(); };
        p.EditAsked += EditSelected;
        p.PlayAsked += PlaySelected;
        p.CopyAsked += Copy;
        p.DeleteAsked += DeleteSelected;
        p.AddAsked += (plus, before) =>
        {
            Use(p);
            var menu = new MenuFlyout();
            foreach (var i in AllSteps(c => _ = Add(c, above: (true, before)))) menu.Items.Add(i);
            menu.Opened += (_, _) => p.PlusOpen = true;
            menu.Closed += (_, _) => p.PlusOpen = false;
            menu.ShowAt(plus);
        };
        p.Dropped += (steps, selected) => Change(steps, selected);
        p.Beside = PaneUnder;
        p.Given += (steps, to, at, places) => Give(p, steps, to, at, places);
        p.Folded += () =>
        {
            ShowMark();
            _model.SaveSoon();
        };
        p.Renamed += name => RenameBranch(p, name);
        p.RemoveAsked += () => RemoveBranch(p);
        p.Blocks.MenuAsked += ShowBlockMenu;
        p.Blocks.PortPressed += PortPressed;
        p.Blocks.Joined += Join;
        p.Blocks.Moved += MoveBlocks;
        p.Blocks.ArrangePressed += ArrangeBlocks;
        // Before the list itself, so that what the press does is already for this one.
        p.AddHandler(PointerPressedEvent, (_, _) => Use(p), RoutingStrategies.Tunnel, true);
        p.AddHandler(GotFocusEvent, (_, _) => Use(p), RoutingStrategies.Bubble, true);
        return p;
    }

    /// <summary>The buttons and menus are for this list from now on.</summary>
    void Use(StepsPane pane)
    {
        if (pane == _pane || !_panes.Contains(pane)) return;
        var old = _pane;
        _pane = pane;
        // Otherwise it would look as if Delete took those too.
        old.EndDrag();
        old.Select([]);
        ShowPlaces();
        ShowTools();
    }

    void ShowPlaces()
    {
        foreach (var p in _panes) p.ShowPlace(_panes.Count > 1, p == _pane);
    }

    /// <summary>Makes a list for each branch of the macro, and takes away those that are gone.</summary>
    void SyncPanes()
    {
        List<string?> wanted = [null, .. (Macro.Branches ?? []).Select(b => b.Id)];
        if (_lists.Children.Count > 0 && wanted.SequenceEqual(_panes.Select(p => p.Id)))
        {
            ShowPlaces();
            return;
        }
        List<StepsPane> now = [.. wanted.Select(id => _panes.FirstOrDefault(p => p.Id == id) ?? MakePane(id))];
        foreach (var p in now.Except(_panes)) p.ShowMode();
        _panes.Clear();
        _panes.AddRange(now);
        if (!now.Contains(_pane)) _pane = now[0];
        _lists.Children.Clear();
        _lists.ColumnDefinitions.Clear();
        foreach (var (i, p) in now.Index())
        {
            if (i > 0)
            {
                _lists.ColumnDefinitions.Add(new(GridLength.Auto));
                var between = new GridSplitter { Width = 8, Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns };
                ToolTip.SetTip(between, "Drag to make a list wider");
                Avalonia.Automation.AutomationProperties.SetName(between, "Between the lists");
                Grid.SetColumn(between, 2 * i - 1);
                _lists.Children.Add(between);
            }
            _lists.ColumnDefinitions.Add(new(1, GridUnitType.Star) { MinWidth = now.Count > 1 ? StepsPane.Narrowest : 0 });
            Grid.SetColumn(p, 2 * i);
            _lists.Children.Add(p);
        }
        FitLists();
        ShowPlaces();
    }

    /// <summary>Lists that don't fit side by side can be scrolled to.</summary>
    void FitLists()
    {
        bool many = _panes.Count > 1;
        _across.HorizontalScrollBarVisibility = many ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        _lists.Width = many ? Math.Max(_across.Bounds.Width, _panes.Count * StepsPane.Narrowest + (_panes.Count - 1) * 8) : double.NaN;
    }

    /// <summary>Changes that are about more than the steps of one list.</summary>
    void ChangeBranches(Action change)
    {
        Keep(_undo);
        _redo.Clear();
        change();
        if (Macro.Branches is { Count: 0 }) Macro.Branches = null;
        ShowAll();
        Changed();
    }

    /// <summary>Shows what was changed outside the list that is in use.</summary>
    void ShowAll()
    {
        SyncPanes();
        foreach (var p in _panes) if (p.IsOld) p.Show([]);
        ShowMark();
        ShowTools();
    }

    MacroBranch NewBranch(string name)
    {
        var made = new MacroBranch { Id = Macro.NewId(), Name = name, FromStep = true };
        (Macro.Branches ??= []).Add(made);
        return made;
    }

    /// <summary>The first list gets the line that starts the new branch, where any other new step would come.</summary>
    void AddBranch()
    {
        MacroBranch? made = null;
        var main = _panes[0];
        int at = main.Selected is [.., var last] ? last + 1 : Macro.Steps.Count;
        ChangeBranches(() =>
        {
            made = NewBranch(Macro.FreeBranchName());
            var start = new MacroStep { Kind = StepKind.Fork, Branch = made.Name };
            if (InBlocks && at > 0) main.Blocks.Map.PutNear(at - 1, Macro.Steps[at - 1].IsCondition ? BlockPort.Yes : BlockPort.Next, [start]);
            Macro.Steps = [.. Macro.Steps.Take(at), start, .. Macro.Steps.Skip(at)];
        });
        main.Show([at], true);
        if (_panes.Find(p => p.Id == made!.Id) is not { } pane) return;
        Use(pane);
        pane.UpdateLayout();
        pane.BringIntoView();
        pane.TakeFocus();
    }

    /// <summary>The lines that start, wait for or stop the branch go with it.</summary>
    void RemoveBranch(StepsPane pane)
    {
        if (pane.Branch is not { } gone) return;
        ChangeBranches(() =>
        {
            Macro.Branches = [.. Macro.Branches!.Where(b => b != gone)];
            if (Macro.Lists.Any(l => MacroBlocks.SameLabel(l.Name, gone.Name))) return;
            List<MacroStep> Without(List<MacroStep> steps) => steps.Exists(Names) ? [.. steps.Where(s => !Names(s))] : steps;
            bool Names(MacroStep s) => s.Kind is StepKind.Fork or StepKind.WaitBranch or StepKind.StopBranch && s.Branch != null && MacroBlocks.SameLabel(s.Branch, gone.Name);
            Macro.Steps = Without(Macro.Steps);
            foreach (var b in Macro.Branches) b.Steps = Without(b.Steps);
        });
    }

    /// <summary>The other list that the mouse is over while it drags steps. Near the side of the window the lists move along.</summary>
    StepsPane? PaneUnder(StepsPane from, PointerEventArgs e)
    {
        if (_panes.Count < 2) return null;
        var at = e.GetPosition(_across);
        if (!new Rect(_across.Bounds.Size).Contains(at)) return null;
        const double edge = 30;
        double by = at.X < edge ? -12 : at.X > _across.Bounds.Width - edge ? 12 : 0, most = _across.Extent.Width - _across.Viewport.Width;
        if (by != 0 && most > 0) _across.Offset = _across.Offset.WithX(Math.Clamp(_across.Offset.X + by, 0, most));
        return _panes.Find(p => p != from && new Rect(p.Bounds.Size).Contains(e.GetPosition(p)));
    }

    /// <summary>Moves steps to another list. An IF and a REPEAT go with all that is inside them, and their ends do not go alone.</summary>
    void Give(StepsPane from, IReadOnlyList<int> moved, StepsPane to, int at, IReadOnlyDictionary<int, (int X, int Y)>? places)
    {
        if (!_panes.Contains(from) || !_panes.Contains(to)) return;
        var (steps, partners) = (from.Steps, MacroBlocks.Partners(from.Steps));
        var taken = new SortedSet<int>();
        foreach (int i in moved)
            if (i < steps.Count && steps[i].Kind is not (StepKind.Else or StepKind.EndIf or StepKind.EndRepeat)) taken.UnionWith(Enumerable.Range(i, Math.Max(0, MacroBlocks.EndOf(steps, partners, i) - i) + 1));
        if (taken.Count == 0)
        {
            if (moved.Count > 0) _model.Say("ELSE, END IF and END REPEAT go to another list only with their IF or REPEAT.");
            return;
        }
        List<MacroStep> given = [.. taken.Select(i =>
        {
            (int X, int Y)? place = places != null && places.TryGetValue(i, out var p) ? p : null;
            if (place == null && steps[i].BlockAt == null) return steps[i];
            // A copy, so that undo still has the old place.
            var s = steps[i].Copy();
            s.BlockAt = place is var (x, y) ? [x, y] : null;
            return s;
        })];
        at = Math.Clamp(at, 0, to.Steps.Count);
        if (places == null && InBlocks && at > 0) to.Blocks.Map.PutNear(at - 1, to.Steps[at - 1].IsCondition ? BlockPort.Yes : BlockPort.Next, given);
        ChangeBranches(() =>
        {
            from.Steps = [.. steps.Where((_, i) => !taken.Contains(i))];
            to.Steps = [.. to.Steps.Take(at), .. given, .. to.Steps.Skip(at)];
        });
        Use(to);
        to.Show([.. Enumerable.Range(at, given.Count)], true);
        to.TakeFocus();
    }

    /// <summary>The steps that name the branch follow it to its new name.</summary>
    void RenameBranch(StepsPane pane, string name)
    {
        if (pane.Branch is not { } branch) return;
        if (Macro.Lists.Any(l => l.Steps != branch.Steps && MacroBlocks.SameLabel(l.Name, name)))
        {
            _model.Say($"There is already a branch with the name \"{name}\".");
            return;
        }
        string old = branch.Name;
        List<MacroStep> Follow(List<MacroStep> steps) => [.. steps.Select(s =>
        {
            bool Is(string? branch) => branch != null && MacroBlocks.SameLabel(branch, old);
            if (!Is(s.Branch) && !Is((s.If ?? s).LateBranch)) return s;
            var now = s.Copy();
            if (Is(now.Branch)) now.Branch = name;
            if (Is((now.If ?? now).LateBranch)) (now.If ?? now).LateBranch = name;
            return now;
        })];
        ChangeBranches(() =>
        {
            Macro.Steps = Follow(Macro.Steps);
            foreach (var b in Macro.Branches!) b.Steps = Follow(b.Steps);
            branch.Name = name;
        });
    }

    MacroBranches BranchesFor(StepsPane pane) => new([.. Macro.Lists.Select(l => l.Name)], pane.BranchName, Macro.FreeBranchName());

    /// <summary>The name of the branch that a step was just given to start and that is still to be made, or null.</summary>
    string? ToMake(MacroStep step) => step.Starts is { } name && !string.IsNullOrWhiteSpace(name) && !Macro.Lists.Any(l => MacroBlocks.SameLabel(l.Name, name)) ? name.Trim() : null;

    /// <summary>A click on a dot chooses the step that comes next there.</summary>
    void PortPressed(int from, BlockPort port)
    {
        if (port is BlockPort.Jump or BlockPort.Fail)
        {
            Blocks.Select([from]);
            EditSelected();
            return;
        }
        // The macro can change while the settings of the new step are open.
        var source = from >= 0 ? Steps[from] : null;
        var menu = new MenuFlyout();
        foreach (var i in AllSteps(c => _ = Add(c, (source, port)))) menu.Items.Add(i);
        menu.ShowAt(Blocks, true);
    }

    /// <summary>The steps of all menus, each menu as one line.</summary>
    static IEnumerable<MenuItem> AllSteps(Action<StepChoice> picked) => StepCatalog.Groups.Select(g =>
    {
        var item = new MenuItem { Header = g.Name, Icon = new Icon(g.Shape, g.Brush, 16) };
        foreach (var i in StepItems(g, picked)) item.Items.Add(i);
        return item;
    });

    /// <summary>A right click in Block mode: what can be done to the box, or on the empty area the steps, whose box comes there.</summary>
    void ShowBlockMenu(int box, (int X, int Y)? place)
    {
        var menu = box >= 0 ? ContextMenuOf() : new MenuFlyout();
        if (box > -2)
        {
            var source = box >= 0 ? Steps[box] : null;
            int at = 0;
            foreach (var port in Blocks.Map.Ports(box).Where(p => p is not (BlockPort.Jump or BlockPort.Fail)))
            {
                string name = port switch { BlockPort.Yes => "Add a step to YES", BlockPort.No => "Add a step to NO", BlockPort.Round => "Add a step to LOOP", BlockPort.Done => "Add a step to DONE", _ => "Add a step after this" };
                menu.Items.Insert(at++, new MenuItem { Header = name, ItemsSource = AllSteps(c => _ = Add(c, (source, port))).ToList() });
            }
            if (at > 0 && box >= 0) menu.Items.Insert(at, new Separator());
        }
        else
        {
            foreach (var i in AllSteps(c => _ = Add(c, place: place))) menu.Items.Add(i);
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Paste", Paste, new KeyGesture(Key.V, KeyModifiers.Control)));
            menu.Items.Add(Item("Select all", () => _pane.SelectAll(), new KeyGesture(Key.A, KeyModifiers.Control)));
        }
        if (box >= 0) menu.Items.Add(new Separator());
        menu.Items.Add(Item("Arrange all boxes", ArrangeBlocks));
        menu.ShowAt(Blocks, place != null);
    }

    void Join(int from, BlockPort port, int to)
    {
        var moved = to >= 0 && to < Steps.Count ? Steps[to] : null;
        var next = Blocks.Map.Connect(from, port, to, out string? problem);
        if (problem != null) _model.Say(problem);
        if (next != null) Change(next, moved != null ? [next.IndexOf(moved)] : []);
    }

    void MoveBlocks(IReadOnlyDictionary<int, (int X, int Y)> places)
    {
        var selected = _pane.Selected;
        var start = places.TryGetValue(MacroMap.Start, out var s) ? [s.X, s.Y] : _pane.Start;
        // Copies, so that undo still has the old places.
        PlaceBlocks(Steps.Select((step, i) =>
        {
            if (!places.TryGetValue(i, out var to)) return step;
            var moved = step.Copy();
            moved.BlockAt = [to.X, to.Y];
            return moved;
        }), start, selected);
    }

    void ArrangeBlocks()
    {
        if (_pane.Start == null && Steps.All(s => s.BlockAt == null)) return;
        PlaceBlocks(Steps.Select(s =>
        {
            if (s.BlockAt == null) return s;
            var back = s.Copy();
            back.BlockAt = null;
            return back;
        }), null, _pane.Selected);
    }

    void PlaceBlocks(IEnumerable<MacroStep> steps, List<int>? start, List<int> selected)
    {
        List<MacroStep> now = [.. steps];
        Keep(_undo);
        _redo.Clear();
        // The debugger knows the steps themselves, and they are the same ones in another place.
        if (_pane.Id == null) _debugged = [.. _debugged.Select(d => Steps.IndexOf(d) is >= 0 and var i ? now[i] : d)];
        _pane.Start = start;
        Change(now, selected, false, false);
    }

    MacroTime _time;

    void CountTime()
    {
        _time = MacroTime.Of(Macro, _model.Config.FindMacro);
        ToolTip.SetTip(_note, "How long one round takes at the macro's own speed. Random is the longest that it can take with its random times. "
            + (_time.Open ? "\"At least\" is there because some steps wait for something or go to a label, and nobody knows how long that takes. " : "") + "Of an IF, the longer way is counted.");
    }

    void ShowTools()
    {
        CountTime();
        var selected = _pane.Taken;
        _edit.IsEnabled = _pane.One is >= 0 and var one ? one < Steps.Count && StepCatalog.HasSettings(Steps[one]) : _pane.Selected.Any(i => Steps[i].Kind == StepKind.Wait);
        _copy.IsEnabled = _cut.IsEnabled = _delete.IsEnabled = selected.Count > 0;
        _paste.IsEnabled = _copied.Count > 0;
        _undoButton.IsEnabled = _undo.Count > 0;
        _redoButton.IsEnabled = _redo.Count > 0;
        _tidy.IsEnabled = Steps.Count > 0;
        _all.IsEnabled = selected.Count < Steps.Count;
        ShowCheck();
        string? wrong = MacroBlocks.Problem(Macro);
        _note.Foreground = wrong != null ? Ui.Warning : Ui.Muted;
        string steps = selected.Count > 1 ? $"{selected.Count} of {Steps.Count} steps selected" : $"{Macro.AllSteps.Count()} {(Macro.AllSteps.Count() == 1 ? "step" : "steps")}{(Macro.Branches is { } branches ? $" in {branches.Count + 1} lists" : "")}";
        _note.Text = $"{wrong ?? steps + "."} Run time: {_time}";
    }

    // --- changing the steps ------------------------------------------------------------

    /// <summary>The same steps in a list of their own.</summary>
    static MacroBranch Same(MacroBranch b) => new() { Id = b.Id, Name = b.Name, Steps = [.. b.Steps], StartBlockAt = b.StartBlockAt, FromStep = b.FromStep };

    /// <summary>Puts the steps of now on top, and forgets the oldest ones when there are too many.</summary>
    void Keep(Stack<Before> on)
    {
        on.Push(new([.. Macro.Steps], Macro.StartBlockAt, [.. (Macro.Branches ?? []).Select(Same)]));
        if (on.Count <= MostUndo) return;
        var kept = on.Take(MostUndo).Reverse().ToList();
        on.Clear();
        foreach (var k in kept) on.Push(k);
    }

    /// <param name="make">The name of a branch that comes along with a new Fork step.</param>
    void Change(IEnumerable<MacroStep> next, IReadOnlyCollection<int> select, bool undoable = true, bool scroll = true, string? make = null)
    {
        List<MacroStep> now = [.. next];
        if (undoable)
        {
            Keep(_undo);
            _redo.Clear();
        }
        _pane.Steps = now;
        if (make != null) NewBranch(make);
        SyncPanes();
        _pane.Show(select, scroll);
        ShowMark();
        ShowTools();
        // Folding a block is no change of the macro.
        if (undoable) Changed();
        else _model.Touch();
    }

    /// <summary>The same macro can be changed or deleted in another window.</summary>
    void OnChanged()
    {
        if (_model.Config.FindMacro(Macro.Id) == null) CloseEditor();
        else if (!_panes.Select(p => p.Id).SequenceEqual([null, .. (Macro.Branches ?? []).Select(b => b.Id)]) || _panes.Any(p => p.IsOld)) ShowAll();
        else
        {
            // A macro that this one runs may have changed.
            ShowTools();
            ShowPlaces();
        }
        // The settings can be changed in another window too.
        ShowSide();
        foreach (var p in _panes) p.ShowSize();
        ShowPaths();
        // Their shortcuts may be others now.
        ShowButtons();
    }

    /// <summary>New steps go below the selected ones, so a macro can be filled in from the middle.</summary>
    /// <param name="place">In Block mode, where the box of the first one goes.</param>
    void Insert(IReadOnlyList<MacroStep> steps, int select = -1, (int X, int Y)? place = null, string? make = null, int? where = null)
    {
        if (steps.Count == 0) return;
        int at = where ?? (_pane.Selected is [.., var last] ? InBlocks && Steps[last] is { Kind: StepKind.Group, IsFolded: true } ? _pane.Taken[^1] + 1 : last + 1 : Steps.Count);
        if (InBlocks && Steps.Count > 0) Blocks.Map.PutNear(at - 1, Steps[at - 1].IsCondition ? BlockPort.Yes : BlockPort.Next, steps);
        if (place is var (x, y)) steps[0].BlockAt = [x, y];
        Change([.. Steps.Take(at), .. steps, .. Steps.Skip(at)], select >= 0 ? [at + select] : [.. Enumerable.Range(at, steps.Count)], make: make);
        _pane.TakeFocus();
    }

    /// <param name="at">In Block mode, the dot that the step is joined to. The step is null for the Start box.</param>
    /// <param name="above">In the list, the step that the new one comes before, or null for the end.</param>
    async Task Add(StepChoice c, (MacroStep? From, BlockPort Port)? at = null, (int X, int Y)? place = null, (bool Given, MacroStep? Step) above = default)
    {
        var pane = _pane;
        var step = c.Make();
        MacroVariables.GiveNames(step, Macro.AllSteps.Concat(_model.Config.Macros.SelectMany(m => m.AllSteps)));
        var labels = MacroBlocks.Labels(Steps);
        if (step.Kind == StepKind.Label) step.Label = MacroMap.FreeLabel(labels);
        if (c.HasSettings)
        {
            var dialog = new StepDialog(_model, step, c.Name, labels, Steps, isNew: true, BranchesFor(pane));
            if (!await dialog.Open(this)) return;
            step = dialog.Step;
        }
        Use(pane);
        string? make = ToMake(step);
        // The end comes along, and the next steps go between the two.
        MacroStep? end = step.IsCondition ? new() { Kind = StepKind.EndIf } : step.Kind == StepKind.Repeat ? new() { Kind = StepKind.EndRepeat } : step.Kind == StepKind.Group ? EndOfGroup(step) : null;
        List<MacroStep> added = end == null ? [step] : [step, end];
        // It may be gone meanwhile.
        if (at is not var (source, port) || source != null && !Steps.Contains(source))
        {
            Insert(added, 0, place, make, !above.Given ? null : above.Step != null && Steps.IndexOf(above.Step) is >= 0 and var line ? line : Steps.Count);
            return;
        }
        int from = source == null ? MacroMap.Start : Steps.IndexOf(source);
        Blocks.Map.PutNear(from, port, added);
        var next = MacroMap.Insert(Steps, from, port, added);
        Change(next, [next.IndexOf(step)], make: make);
        _pane.TakeFocus();
    }

    async void EditSelected()
    {
        if (_pane.One is not (>= 0 and var i) || i >= Steps.Count || !StepCatalog.HasSettings(Steps[i])) return;
        var (pane, old) = (_pane, Steps[i]);
        var dialog = new StepDialog(_model, old, $"Step {i + 1}: {StepCatalog.GroupOf(old).Name}", MacroBlocks.Labels(Steps), Steps, branches: BranchesFor(pane));
        if (!await dialog.Open(this)) return;
        // It may have moved meanwhile, when a recording ended.
        Use(pane);
        int at = Steps.IndexOf(old);
        dialog.Step.BlockAt = old.BlockAt;
        if (at >= 0) Change(MacroBlocks.Replace(Steps, old, dialog.Step), [at], make: ToMake(dialog.Step));
    }

    async void EditDelays()
    {
        var pane = _pane;
        var waits = pane.Selected.Select(i => Steps[i]).Where(s => s.Kind == StepKind.Wait).ToHashSet();
        if (waits.Count == 0) return;
        var dialog = new StepDialog(_model, waits.First(), $"{waits.Count} selected {(waits.Count == 1 ? "wait" : "waits")}");
        if (!await dialog.Open(this)) return;
        Use(pane);
        var selected = _pane.Selected;
        Change(Steps.Select(s =>
        {
            if (!waits.Contains(s)) return s;
            var now = dialog.Step.Copy();
            (now.BlockAt, now.Off, now.Breakpoint) = (s.BlockAt, s.Off, s.Breakpoint);
            return now;
        }), selected);
    }

    void DeleteSelected()
    {
        var gone = _pane.Taken.ToHashSet();
        if (gone.Count == 0) return;
        int next = Math.Min(gone.Min(), Steps.Count - gone.Count - 1);
        Change(Steps.Where((_, i) => !gone.Contains(i)), next >= 0 ? [next] : []);
        _pane.TakeFocus();
    }

    void Copy()
    {
        if (_pane.Taken is not { Count: > 0 } s) return;
        _copied = [.. s.Select(i => Steps[i])];
        CopiedChanged?.Invoke();
    }
    void Cut() { Copy(); DeleteSelected(); }
    void Paste()
    {
        List<MacroStep> steps = [.. _copied.Select(s => s.Copy())];
        // In the place of the old box the new one would hide it.
        foreach (var s in steps) s.BlockAt = null;
        // The saved form of this macro does not count: what was cut from it keeps its names.
        MacroVariables.Renew(steps, Macro.AllSteps.Concat(_model.Config.Macros.Where(m => m.Id != Macro.Id).SelectMany(m => m.AllSteps)));
        Insert(steps);
    }

    void Undo() => Step(_undo, _redo);
    void Redo() => Step(_redo, _undo);

    void Step(Stack<Before> from, Stack<Before> to)
    {
        if (!from.TryPop(out var before)) return;
        Keep(to);
        (Macro.Steps, Macro.StartBlockAt) = ([.. before.Steps], before.Start);
        Macro.Branches = before.Branches.Length == 0 ? null : [.. before.Branches.Select(Same)];
        ShowAll();
        Changed();
    }

    /// <summary>The macro as it was before the changes that are being made, until it has been kept as an older version.</summary>
    Macro? _before;
    DateTime _versionFrom;
    /// <summary>A long work gets more than one version.</summary>
    static readonly TimeSpan VersionTime = TimeSpan.FromMinutes(15);

    void BeginVersion() => (_before, _versionFrom) = (Macro.Copy(), DateTime.UtcNow);

    void KeepVersion()
    {
        if (_before is { } b)
        {
            _model.Kept.Keep(b, DateTime.UtcNow);
            (_before, _versionFrom) = (null, DateTime.UtcNow);
        }
        else if (DateTime.UtcNow - _versionFrom > VersionTime) BeginVersion();
    }

    void Changed()
    {
        KeepVersion();
        _model.Remember(RecentKind.Macro, Macro.Id);
        _model.Edited(Macro);
    }

    // --- recording and playing ---------------------------------------------------------

    void OnRecorder()
    {
        var r = _model.Recorder;
        ShowPaths();
        ShowButtons();
        if (!_starting && !r.RecordsFor(this) && !r.Plays(Macro.Id) && (_bar != null || _plays || _stays && _started > 0))
        {
            _bar?.Close();
            _bar = null;
            // The window would take the keyboard from what other windows still play, so it waits for them.
            _plays = r.State != RecorderState.Idle && _away is { State: not WindowState.Minimized, Window.WindowState: WindowState.Minimized };
            if (!_plays) ComeBack();
        }
    }

    void ShowButtons()
    {
        var r = _model.Recorder;
        bool records = r.RecordsFor(this), paused = records && r.RecordingPaused;
        if (records && !paused) _record.Show(BigSign.Pause, "PAUSE", Shortcuts.ForPause(_model.Config, true), "Pauses the recording");
        else _record.Show(BigSign.Record, paused ? "RESUME" : "RECORD", Shortcuts.ForRecord(_model.Config, paused), paused ? "Goes on with the same recording" : "Records your keys and mouse until you stop it");
        ShowPlay();
        _record.IsEnabled = r.CanRecord && (r.State == RecorderState.Idle || records);
    }

    /// <summary>Play is Pause while the macro runs, and Stop is beside it. Both are only for what was started here, not for the same macro from a device's button.</summary>
    void ShowPlay()
    {
        var r = _model.Recorder;
        bool runs = r.Runs(Macro.Id), paused = r.IsPaused(Macro.Id), records = r.RecordsFor(this);
        if (runs && !paused) _play.Show(BigSign.Pause, "PAUSE", Shortcuts.ForPause(_model.Config, false), "Pauses the macro and its sounds. It can go on from there.");
        else _play.Show(BigSign.Play, paused ? "RESUME" : "PLAY", Shortcuts.ForPlay(_model.Config, paused), paused ? "Goes on from where the macro was" : "Plays this macro as the recorder's settings say");
        _play.IsEnabled = r.State != RecorderState.Recording;
        _debug.IsEnabled = _play.IsEnabled && !runs;
        _stop.Show(BigSign.Stop, "STOP", Shortcuts.ForStop(_model.Config, records), records ? "Stops the recording" : "Stops this macro when it was started here");
        _stop.IsEnabled = runs || records;
        // A paused macro does not need to see or click through the window.
        if (paused && Through && _away is { } away) LetThrough(away.Window, false);
        _watch.IsEnabled = runs && this.IsAttachedToVisualTree();
        ShowProgress();
    }

    /// <summary>The steps of each list as they were when Play was pressed. They are replaced when they are edited, so an edited one does not glow.</summary>
    (string? Branch, MacroStep[] Steps)[] _played = [];

    /// <summary>The steps that are played now glow, and below the lists is which one it is and on which round.</summary>
    void ShowProgress()
    {
        var r = _model.Recorder;
        var now = r.Runs(Macro.Id) && !r.Debugs(Macro.Id) ? r.Progress(Macro.Id) : null;
        var places = now?.Places;
        var steps = _played.Select((l, i) => places != null && places.TryGetValue(i, out var at) && at.Step < l.Steps.Length ? (l.Branch, Step: l.Steps[at.Step], At: at, l.Steps.Length) : default).Where(l => l.Step != null).ToList();
        foreach (var p in _panes) p.Play(steps.Find(l => l.Branch == p.Id) is { Step: { } step } ? p.Steps.IndexOf(step) : -1);
        _progress.IsVisible = steps.Count > 0;
        if (now is not { } its || steps.Count == 0) return;
        // With branches the first list is told. When it has ended, the next one.
        var (branch, first, place, count) = steps[0];
        int line = _panes.Find(p => p.Id == branch)?.Steps.IndexOf(first) ?? -1;
        var parts = new List<string> { $"{(r.IsPaused(Macro.Id) ? "Paused at" : "Playing")} step {(line >= 0 ? line : place.Step) + 1}" };
        if (place.Round > 0) parts.Add($"REPEAT round {place.Round}{(place.Rounds > 0 ? $" of {place.Rounds}" : "")}");
        if (its.Rounds != 1 && its.Round > 0) parts.Add($"{(place.Round > 0 ? "whole macro " : "")}round {its.Round}{(its.Rounds > 0 ? $" of {its.Rounds}" : "")}");
        _playing.Text = string.Join(" · ", parts);
        // How far the rounds are that were told first.
        static double Part(int done, int all) => all <= 0 ? 0 : Math.Clamp((double)done / all, 0, 1);
        double one = place.Round > 0 ? Part(place.Step - place.First, place.Last - place.First) : Part(place.Step, count);
        var (round, rounds) = place.Round > 0 ? (place.Round, place.Rounds) : (its.Round, its.Rounds);
        _far.Value = rounds > 0 ? Math.Clamp((round - 1 + one) / rounds, 0, 1) : one;
    }

    /// <summary>Before a paused macro goes on: the window goes back to where it was while the macro played, and the keyboard to the program behind it.</summary>
    internal async Task MakeWay()
    {
        if (_debugging is { } d) await d.Hide(true);
        if (TopLevel.GetTopLevel(this) is not Window w) return;
        if (_stays && _through) LetThrough(w, true);
        if (_plays && _wentAway && w.WindowState != WindowState.Minimized)
        {
            w.WindowState = WindowState.Minimized;
            await Task.Delay(ScreenPick.Settle);
        }
        else if (w.IsActive && _model.Desktop is { } desk) await Task.Run(desk.LeaveFront);
    }

    /// <summary>The window was minimized for playing.</summary>
    bool _wentAway;
    /// <summary>The window lets the mouse and what reads the screen through while the macro plays.</summary>
    bool _through;
    (Window Window, WindowState State, bool Active, bool Topmost)? _away;
    /// <summary>The window stays in sight while the macro plays, and since when it plays. 0 is not yet.</summary>
    bool _stays;
    /// <summary>The window is out of the way while the macro plays.</summary>
    bool _plays;
    long _started;
    /// <summary>Between pressing Play or Record and the start, when what other windows play or stop is not about this one.</summary>
    bool _starting;
    /// <summary>For how many milliseconds a button that took another's place under the mouse does nothing yet.</summary>
    internal static int DoubleClick { get; set; } = 300;
    /// <summary>When Play was pressed last.</summary>
    long _playPressed = long.MinValue / 2;

    /// <summary>Whether the window can be in sight while the macro plays. What clicks or looks at the screen would meet this window instead of what is behind it.</summary>
    internal static bool CanStay(Macro m) => m.AsPlayed().AllSteps.Select(s => s.If ?? s).All(s => s.Kind is not (StepKind.MouseDrag or StepKind.DiscordMessage or StepKind.Email or StepKind.Click or StepKind.MouseDown or StepKind.MouseUp or StepKind.MouseMove or StepKind.MousePath or StepKind.Scroll
        or StepKind.WaitPixel or StepKind.WaitImage or StepKind.WaitObject or StepKind.WaitScreen or StepKind.FindPixel or StepKind.FindImage or StepKind.IfPixel or StepKind.IfImage or StepKind.FindText or StepKind.IfText or StepKind.ScanCode or StepKind.ReadText or StepKind.ReadCode or StepKind.FindObject or StepKind.ScanObjects or StepKind.Screenshot or StepKind.PrintWindow or StepKind.RunMacro or StepKind.StartMacro or StepKind.Message or StepKind.Ask or StepKind.Choose or StepKind.IfAsk or StepKind.IfVoice or StepKind.IfCode or StepKind.IfObject));

    /// <summary>
    /// Plays with the window in sight, on top, so that Stop is in Play's place. The keys go to the program behind it. False when that did not work.
    /// When the settings keep the window for a macro that uses the mouse or looks at the screen, that goes through the window.
    /// </summary>
    async Task<bool> PlayHere(bool pressed, MacroDebugger? debug, Macro played)
    {
        var r = _model.Recorder;
        bool through = !CanStay(played);
        if (_model.Desktop is not { } desk || through && !r.Settings.KeepWindow || TopLevel.GetTopLevel(this) is not Window w) return false;
        _away = (w, w.WindowState, w.IsActive, w.Topmost);
        (_stays, _started, _through) = (true, 0, through);
        // Started with the shortcut from another program, the window stays where it is, also behind that program.
        bool onTop = pressed || w.IsActive;
        if (onTop) w.Topmost = true;
        bool left = await Task.Run(desk.LeaveFront);
        // Closed meanwhile.
        if (!_stays) return true;
        // Its own buttons can't be pressed then. Those of PlayingBar can.
        if (left && through) LetThrough(w, true);
        if (left) r.StartPlaying(played, debug, played != Macro);
        if (r.Plays(Macro.Id))
        {
            _started = Environment.TickCount64;
            return true;
        }
        ComeBack();
        return left;
    }

    /// <summary>The mouse and what reads the screen go through the window.</summary>
    internal bool Through { get; private set; }

    void LetThrough(Window w, bool on)
    {
        if (Through == on) return;
        Through = on;
        // The windows of the tests are not real ones.
        if (w.TryGetPlatformHandle() is { HandleDescriptor: "HWND" } its) Windows.LetThrough(its.Handle, on);
    }

    /// <summary>The window goes out of the way, but only when a shortcut can bring it back.</summary>
    async Task GoAway(List<string>? stopKeys)
    {
        if (TopLevel.GetTopLevel(this) is not Window w) return;
        _away = (w, w.WindowState, w.IsActive, w.Topmost);
        _wentAway = false;
        if (stopKeys == null || w.WindowState == WindowState.Minimized) return;
        w.WindowState = WindowState.Minimized;
        _wentAway = true;
        await Task.Delay(ScreenPick.Settle);
    }

    void ComeBack()
    {
        if (_away is not var (w, state, active, topmost)) return;
        _away = null;
        _stays = false;
        LetThrough(w, false);
        if (w.Topmost != topmost) w.Topmost = topmost;
        if (w.WindowState != state) w.WindowState = state;
        // What another window plays goes to the program in front.
        if (active && _model.Recorder.State == RecorderState.Idle) w.Activate();
    }

    public async void Record()
    {
        var r = _model.Recorder;
        if (r.State != RecorderState.Idle || !r.CanRecord || _away != null) return;
        _starting = true;
        await GoAway(Shortcuts.ForStop(_model.Config, true));
        _starting = false;
        r.StartRecording(this);
        if (!r.RecordsFor(this))
        {
            ComeBack();
            return;
        }
        _bar = new RecorderBar(_model);
        _bar.Show();
    }

    /// <param name="pressed">The button was pressed, so this window is in front.</param>
    /// <param name="part">Some of its steps, which are played only once. Null is the whole macro.</param>
    public async void Play(bool pressed = false, Macro? part = null)
    {
        var r = _model.Recorder;
        if (r.State == RecorderState.Recording || r.Plays(Macro.Id) || !Macro.AllSteps.Any() || _starting) return;
        // Brought back by hand while another window was still playing.
        if (_away != null) ComeBack();
        _starting = true;
        try { await Start(pressed, part: part); }
        finally { _starting = false; }
        OnRecorder();
    }

    DebugWindow? _debugging;
    /// <summary>The steps as they were when debugging began. They are replaced when they are edited, so an edited one is not found.</summary>
    MacroStep[] _debugged = [];
    /// <summary>Plays the macro one step at a time, with a window that shows where it is and what the variables are.</summary>
    public async void Debug()
    {
        var r = _model.Recorder;
        if (r.State == RecorderState.Recording || r.Runs(Macro.Id) || r.Plays(Macro.Id) || !Macro.AllSteps.Any() || _starting) return;
        _debugging?.Close();
        if (_away != null) ComeBack();
        _starting = true;
        var debug = new MacroDebugger();
        _debugged = [.. Macro.Steps];
        debug.Stops = StopsOf(_debugged);
        try { await Start(true, debug); }
        finally { _starting = false; }
        // Something kept it from starting.
        if (r.Debugs(Macro.Id) || debug.Now.Ended)
        {
            var window = _debugging = new DebugWindow(_model, Macro, debug);
            void Mark() => Dispatcher.UIThread.Post(() => { if (_debugging == window) ShowMark(debug); });
            debug.Changed += Mark;
            window.Closed += (_, _) =>
            {
                debug.Changed -= Mark;
                if (_debugging != window) return;
                _debugging = null;
                ShowMark(null);
            };
            window.Show();
            ShowMark(debug);
        }
        OnRecorder();
    }

    internal DebugWindow? Debugging => _debugging;

    /// <summary>Marks the step that comes next. While a macro that this one runs is played, that is the step that runs it.</summary>
    void ShowMark(MacroDebugger? debug)
    {
        // The first list is the one that is debugged. The others go on beside it.
        if (debug == null || debug.Now is { Ended: true, Error: null }) _panes[0].Mark(-1);
        else if (debug.Now.At is { } at && at.Macro == Macro.Id && at.Index < _debugged.Length) _panes[0].Mark(Macro.Steps.IndexOf(_debugged[at.Index]));
    }

    /// <summary>After the lines were made again.</summary>
    void ShowMark()
    {
        if (_debugging is { } now) ShowMark(now.Debugger);
    }

    async Task Start(bool pressed, MacroDebugger? debug = null, Macro? part = null)
    {
        var r = _model.Recorder;
        var played = part ?? Macro;
        // A step played alone can be from a branch.
        _played = [(part != null ? _pane.Id : null, [.. played.Steps]), .. (played.Branches ?? []).Select(b => ((string?)b.Id, b.Steps.ToArray()))];
        var keys = Shortcuts.ForStop(_model.Config, false);
        if ((pressed || r.Settings.KeepWindow) && await PlayHere(pressed, debug, played)) return;
        // Without a shortcut the window stays with its own buttons. Otherwise Pause and Stop are on the bar at the top of the screen, PlayingBar.
        await GoAway(keys);
        r.StartPlaying(played, debug, part != null);
        if (r.Plays(Macro.Id))
        {
            _plays = true;
            return;
        }
        ComeBack();
    }

    public void AddRecorded(List<MacroStep> steps) => Insert(steps);

    bool _closed;

    public void Close() => CloseEditor();

    /// <summary>Once only: what follows can change the settings, and that would lead back here.</summary>
    void CloseEditor()
    {
        if (_closed) return;
        _closed = true;
        StopCapture();
        Closed?.Invoke();
    }

    public void StopCapture() => _pane.EndDrag();

    /// <summary>Letters are "A" in Avalonia and "KeyA" here; every other name is the same.</summary>
    public static string KeyId(PhysicalKey key)
    {
        string name = key.ToString();
        return name.Length == 1 ? "Key" + name : name;
    }

    /// <summary>Keys for the selected steps. Inside a text they keep their usual meaning.</summary>
    public void OnKey(KeyEventArgs e, bool down)
    {
        // Also while the name is being typed.
        if (down && !e.Handled && (e.Key, e.KeyModifiers) == (Key.S, KeyModifiers.Control))
        {
            Save();
            e.Handled = true;
        }
        if (down && !e.Handled && (e.Key, e.KeyModifiers) == (Key.F, KeyModifiers.Control))
        {
            _search.Flyout!.ShowAt(_search);
            e.Handled = true;
        }
        // The keys that the search leaves over are not for the steps behind it.
        if (_search.Flyout!.IsOpen) return;
        if (!down || e.Handled || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox or SelectableTextBlock) return;
        Action? act = (e.Key, e.KeyModifiers) switch
        {
            (Key.Escape, KeyModifiers.None) when _pane.Busy => StopCapture,
            (Key.Delete, KeyModifiers.None) => DeleteSelected,
            (Key.Enter, KeyModifiers.None) when _pane.HasFocus => EditSelected,
            (Key.A, KeyModifiers.Control) => _pane.SelectAll,
            (Key.C, KeyModifiers.Control) => Copy,
            (Key.X, KeyModifiers.Control) => Cut,
            (Key.V, KeyModifiers.Control) => Paste,
            (Key.Z, KeyModifiers.Control) => Undo,
            (Key.D, KeyModifiers.Control) => TurnOff,
            (Key.B, KeyModifiers.Control) => ToggleStop,
            (Key.G, KeyModifiers.Control) => MakeGroup,
            (Key.H, KeyModifiers.Control) => Replace,
            (Key.Y, KeyModifiers.Control) or (Key.Z, KeyModifiers.Control | KeyModifiers.Shift) => Redo,
            _ => null
        };
        if (act == null) return;
        act();
        e.Handled = true;
    }
}

enum BigSign { Record, Play, Pause, Stop, Step }

/// <summary>A large button of the recorder with its sign, its text and the shortcut that does the same.</summary>
sealed class BigButton : Button
{
    internal static readonly IBrush Red = new SolidColorBrush(Color.Parse("#F05D5E")), Orange = new SolidColorBrush(Color.Parse("#F59E42"));
    static readonly Geometry PlayShape = Geometry.Parse("M0,0 L16,10 L0,20 Z"), PauseShape = Geometry.Parse("M0,1 L5,1 L5,19 L0,19 Z M11,1 L16,1 L16,19 L11,19 Z"), StopShape = Geometry.Parse("M0,2 L16,2 L16,18 L0,18 Z"),
        StepShape = Geometry.Parse("M0,1 L12,10 L0,19 Z M13,1 L17,1 L17,19 L13,19 Z"),
        RecordShape = new EllipseGeometry(new Rect(0, 0, 20, 20));

    readonly Avalonia.Controls.Shapes.Path _sign = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _text = new() { FontSize = 16, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center }, _keys = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    readonly Border _cap;

    protected override Type StyleKeyOverride => typeof(Button);

    public BigButton()
    {
        (Height, Padding, VerticalContentAlignment) = (46, new Thickness(14, 0), VerticalAlignment.Center);
        _cap = new Border { BorderBrush = Ui.Muted, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1), VerticalAlignment = VerticalAlignment.Center, Child = _keys };
        Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _sign, _text, _cap } };
    }

    /// <summary>It never gets narrower, so that the buttons beside it stay where they are when its text changes.</summary>
    public bool Steady { get; init; }
    double _widest;

    protected override Size MeasureOverride(Size space)
    {
        var size = base.MeasureOverride(space);
        if (!Steady) return size;
        return size.WithWidth(_widest = Math.Max(_widest, size.Width));
    }

    public string Text => _text.Text ?? "";
    public double TextWidth { set => _text.MinWidth = value; }
    public string Shortcut => _cap.IsVisible ? _keys.Text ?? "" : "";

    internal static Geometry Shape(BigSign sign) => sign switch { BigSign.Record => RecordShape, BigSign.Play => PlayShape, BigSign.Step => StepShape, BigSign.Pause => PauseShape, _ => StopShape };

    /// <param name="keys">Null when there is no shortcut.</param>
    public void Show(BigSign sign, string text, List<string>? keys, string tip)
    {
        (_sign.Data, _sign.Fill) = (Shape(sign), sign == BigSign.Record ? Red : Orange);
        (_text.Text, _keys.Text, _cap.IsVisible) = (text, keys == null ? "" : MacroText.Keys(keys), keys != null);
        Avalonia.Automation.AutomationProperties.SetName(this, text);
        ToolTip.SetTip(this, tip);
    }
}

/// <summary>A button of the bars at the top of the screen, with the same signs as the big buttons.</summary>
sealed class BarButton : Button
{
    readonly Avalonia.Controls.Shapes.Path _sign = new() { Width = 11, Height = 13, Stretch = Stretch.Uniform, Fill = BigButton.Orange, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Center };

    protected override Type StyleKeyOverride => typeof(Button);

    public BarButton()
    {
        (Focusable, HorizontalContentAlignment) = (false, HorizontalAlignment.Center);
        Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _sign, _text } };
    }

    public string Text => _text.Text ?? "";

    public void ShowStop(IReadOnlyCollection<string>? keys) => Show(BigSign.Stop, "Stop", keys);
    public void ShowPause(bool paused, IReadOnlyCollection<string>? keys) => Show(paused ? BigSign.Play : BigSign.Pause, paused ? "Resume" : "Pause", keys);

    void Show(BigSign sign, string text, IReadOnlyCollection<string>? keys)
    {
        var shape = BigButton.Shape(sign);
        if (_sign.Data != shape) _sign.Data = shape;
        _text.Text = Shortcuts.With(text, keys);
    }
}

/// <summary>A small bar at the top of the screen while the recorder records, with Pause and Stop.</summary>
sealed class RecorderBar : Window
{
    public RecorderBar(AppModel model)
    {
        var recorder = model.Recorder;
        Title = "DeviceMacro: Recording";
        SystemDecorations = SystemDecorations.None;
        (Topmost, ShowActivated, ShowInTaskbar, CanResize, SizeToContent, WindowStartupLocation) = (true, false, false, false, SizeToContent.WidthAndHeight, WindowStartupLocation.Manual);
        Background = Ui.Panel;
        // After Pause and Resume the keyboard must still be with the program in front.
        const uint noActivate = 0x08000000, toolWindow = 0x80;
        if (OperatingSystem.IsWindows()) Win32Properties.AddWindowStylesCallback(this, (style, extended) => (style, extended | noActivate | toolWindow));
        var dot = new Ellipse { Width = 12, Height = 12, Fill = new SolidColorBrush(Color.Parse("#F05D5E")) };
        var title = new TextBlock { FontWeight = FontWeight.SemiBold };
        // As wide as Resume, so that nothing moves under the mouse.
        BarButton hold = new() { MinWidth = 104 }, end = new();
        end.Click += (_, _) => recorder.StopRecording();
        hold.Click += (_, _) => recorder.PauseRecording(!recorder.RecordingPaused);
        void Refresh()
        {
            bool paused = recorder.RecordingPaused;
            var c = model.Config;
            title.Text = paused ? "Paused" : "Recording";
            dot.Opacity = paused ? 0.35 : 1;
            hold.ShowPause(paused, paused ? Shortcuts.ForRecord(c, true) : Shortcuts.ForPause(c, true));
            end.ShowStop(Shortcuts.ForStop(c, true));
        }
        Refresh();
        recorder.StateChanged += Refresh;
        var count = Ui.Hint("");
        Content = new TextZoom(new Border { BorderBrush = Ui.Muted, BorderThickness = new Thickness(1), Padding = new Thickness(14, 8), Child = Ui.Row(dot, title, count, hold, end) });
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) => count.Text = $"{recorder.Recorded} steps";
        // Written here and read by the hook's thread, as one reference.
        Area[] place = [default];
        void Measure() => Volatile.Write(ref place, [new(Position.X, Position.Y, (int)Math.Ceiling(Bounds.Width * RenderScaling), (int)Math.Ceiling(Bounds.Height * RenderScaling))]);
        // The size can still change after the bar has opened.
        bool open = false, dragged = false;
        void Place()
        {
            if (!open || dragged) return;
            if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is { } screen)
                Position = new PixelPoint(screen.WorkingArea.X + (int)(screen.WorkingArea.Width - Bounds.Width * screen.Scaling) / 2, screen.WorkingArea.Y + 8);
        }
        Opened += (_, _) =>
        {
            open = true;
            Place();
            Measure();
            recorder.OnOwnBar = (x, y) => Volatile.Read(ref place)[0] is var a && x >= a.X && x < a.X + a.Width && y >= a.Y && y < a.Y + a.Height;
            timer.Start();
        };
        PositionChanged += (_, _) => Measure();
        SizeChanged += (_, _) => { Place(); Measure(); };
        Closed += (_, _) =>
        {
            timer.Stop();
            recorder.StateChanged -= Refresh;
            recorder.OnOwnBar = (_, _) => false;
        };
        PointerPressed += (_, e) => { dragged = true; BeginMoveDrag(e); };
    }
}

/// <summary>Two rows of buttons, one at each end. The second one goes below the first when they don't fit side by side.</summary>
sealed class TwoEnds : Panel
{
    const double Gap = 12;
    readonly Control _left, _right;
    public TwoEnds(Control left, Control right) => Children.AddRange([_left = left, _right = right]);

    bool _below;

    protected override Size MeasureOverride(Size space)
    {
        foreach (var c in Children) c.Measure(Size.Infinity);
        double width = _left.DesiredSize.Width + Gap + _right.DesiredSize.Width;
        _below = width > space.Width;
        if (!_below) return new(width, Math.Max(_left.DesiredSize.Height, _right.DesiredSize.Height));
        foreach (var c in Children) c.Measure(space.WithHeight(double.PositiveInfinity));
        return new(Math.Max(_left.DesiredSize.Width, _right.DesiredSize.Width), _left.DesiredSize.Height + 8 + _right.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        double left = _left.DesiredSize.Height, right = _right.DesiredSize.Height;
        if (_below)
        {
            _left.Arrange(new(0, 0, size.Width, left));
            _right.Arrange(new(0, left + 8, size.Width, right));
            return size;
        }
        _left.Arrange(new(0, (size.Height - left) / 2, _left.DesiredSize.Width, left));
        _right.Arrange(new(size.Width - _right.DesiredSize.Width, (size.Height - right) / 2, _right.DesiredSize.Width, right));
        return size;
    }
}
