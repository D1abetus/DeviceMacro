using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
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
public sealed class MacroEditor : UserControl
{
    const int MostUndo = 200;

    /// <summary>One line of the table. The lines are not the steps: a closed block is one line, and an opened mouse movement is many.</summary>
    /// <param name="Last">The last step that the line stands for. A closed block goes with its first line, so it is moved, copied and deleted as a whole.</param>
    /// <param name="Folded">Null when there is nothing to open or close.</param>
    /// <param name="Point">Which point of a recorded mouse movement this is, from 1. 0 for a step.</param>
    sealed record Line(int Number, MacroStep Step, int Depth, int Last, bool? Folded = null, int Point = 0, TrailPoint At = default);

    /// <summary>What undo brings back: the steps, and the place of the Start box in Block mode.</summary>
    sealed record Before(MacroStep[] Steps, List<int>? Start);

    readonly AppModel _model;
    readonly ListBox _list;
    /// <summary>The same steps as boxes, in Block mode.</summary>
    readonly BlockView _blocks = new() { IsVisible = false };
    readonly Control _table;
    readonly Stack<Before> _undo = new(), _redo = new();
    readonly Border _top = new();
    readonly BigButton _record, _play, _stop;
    /// <summary>Plays the macro one step at a time.</summary>
    readonly Button _debug = WithSign("Debug", Bug, BigButton.Orange);
    readonly Button _save, _copy, _paste, _cut, _delete, _edit, _undoButton, _redoButton, _all;
    readonly Grid _tools;
    /// <summary>Finds a step from all the menus.</summary>
    readonly Button _search = Tool("Search steps", Glass, Ui.Ink, "Search the steps of all the menus (Ctrl+F)");
    /// <summary>Shows all the mouse movements of the macro on the screen without playing it.</summary>
    readonly ToggleButton _paths = new() { Height = 46, Padding = new Thickness(14, 0), VerticalContentAlignment = VerticalAlignment.Center, Content = new TextBlock { Text = "Mouse Path\nOverlay All", FontSize = 13 }, Focusable = false };
    /// <summary>Changes between the list and the boxes.</summary>
    readonly ToggleButton _mode = new() { Height = 46, Padding = new Thickness(12, 0), VerticalContentAlignment = VerticalAlignment.Center, Focusable = false };
    readonly MousePathOverlay.Preview _preview;
    /// <summary>For the tests.</summary>
    internal static Action<MousePathOverlay>? PreviewShown { get; set; }
    readonly TextBlock _note = Ui.Hint(""), _empty = Ui.Hint("No steps yet. Press RECORD, or add steps from the pictures on the left.");
    /// <summary>Shows where dragged steps land.</summary>
    readonly Border _dropLine = new()
    {
        Height = 3, CornerRadius = new CornerRadius(1.5), Background = Brushes.DodgerBlue, VerticalAlignment = VerticalAlignment.Top, IsVisible = false, IsHitTestVisible = false
    };
    readonly PaintSelect _paint;
    readonly DispatcherTimer _dragScroll = new() { Interval = TimeSpan.FromMilliseconds(20) };
    /// <summary>The copied steps. They can also be pasted into another macro.</summary>
    static List<MacroStep> _copied = [];
    /// <summary>Another window has to know that there is something to paste.</summary>
    static event Action? CopiedChanged;
    List<Line> _lines = [];
    /// <summary>The steps that the lines were made of.</summary>
    MacroStep[] _shown = [];
    List<int>? _shownStart;
    int _pressed = -1, _dropAt = -1;
    bool _keepOnPress;
    Point _pressedAt;
    double _dragY;
    RecorderBar? _bar;
    internal RecorderBar? Bar => _bar;

    /// <summary>The person is done with this macro.</summary>
    public event Action? Closed;
    public Macro Macro { get; }

    public MacroEditor(AppModel model, Macro macro)
    {
        (_model, Macro) = (model, macro);
        var r = model.Recorder;
        // As wide as their longest text, so that Stop does not move under the mouse.
        _record = new() { TextWidth = 72 };
        _record.Click += (_, _) => { if (r.RecordsFor(this)) r.PauseRecording(!r.RecordingPaused); else Record(); };
        _stop = new();
        _stop.Click += (_, _) => { if (r.RecordsFor(this)) r.StopRecording(); else r.StopPlaying(Macro.Id); };
        _play = new() { TextWidth = 72 };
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
        ToolTip.SetTip(_mode, "Shows the steps as boxes that are joined with lines. Press again for the list.");
        _mode.IsChecked = r.Settings.Blocks;
        _mode.IsCheckedChanged += (_, _) =>
        {
            r.Settings.Blocks = InBlocks;
            model.SaveSoon();
            ShowMode();
        };
        _blocks.MenuAsked += ShowBlockMenu;
        _blocks.SelectionChanged += ShowTools;
        _blocks.Opened += _ => EditSelected();
        _blocks.PortPressed += PortPressed;
        _blocks.Joined += Join;
        _blocks.Moved += MoveBlocks;
        _blocks.ArrangePressed += ArrangeBlocks;

        _save = Ui.Button("Save", Save, "Saves the macro now (Ctrl+S). Changes are also saved by themselves.");
        (_save.Height, _save.MinWidth, _save.HorizontalContentAlignment, _save.VerticalContentAlignment) = (46, 84, HorizontalAlignment.Center, VerticalAlignment.Center);
        _savedShown.Tick += (_, _) => ShowUnsaved();

        _copy = ClipTools.Tool("Copy", ClipTools.Copy, "Keeps the selected steps for Paste, also into another macro (Ctrl+C)", Copy);
        _paste = ClipTools.Tool("Paste", ClipTools.Paste, "Puts what was cut or copied below the selected steps, or at the end (Ctrl+V)", Paste);
        _cut = ClipTools.Tool("Cut", ClipTools.Cut, "Takes the selected steps away and keeps them for Paste (Ctrl+X)", Cut);
        _delete = ClipTools.Tool("Delete", ClipTools.Delete, "Takes the selected steps away (Delete)", DeleteSelected);
        _edit = ClipTools.Tool("Edit", ClipTools.Edit, "Opens the settings of the selected step (Enter or a double click). With many steps selected, gives all their waits the same time.", () => { if (Selected.Count > 1 && One < 0) EditDelays(); else EditSelected(); });
        _undoButton = ClipTools.Tool("Undo", ClipTools.Undo, "Ctrl+Z", Undo);
        _redoButton = ClipTools.Tool("Redo", ClipTools.Redo, "Ctrl+Y", Redo);
        _all = ClipTools.Tool("Select all", ClipTools.SelectAll, "Ctrl+A", SelectAll);
        _tools = ClipTools.TwoRows(_copy, _paste, _cut, _delete, _edit, _undoButton, _redoButton, _all);
        var found = new Flyout { Placement = PlacementMode.RightEdgeAlignedTop };
        var search = new StepSearchBox(c =>
        {
            found.Hide();
            _ = Add(c);
        });
        found.Content = search;
        found.Opened += (_, _) => search.Start();
        _search.Flyout = found;
        var tools = new StackPanel { Spacing = 3 };
        foreach (var g in StepCatalog.Groups)
        {
            var b = Tool(g.Name, g.Shape, g.Brush, g.Name);
            b.Flyout = MenuOf(g);
            tools.Children.Add(b);
        }

        _list = new ListBox
        {
            SelectionMode = SelectionMode.Multiple, Background = Brushes.Transparent, Padding = new Thickness(0),
            ItemTemplate = new FuncDataTemplate<Line>((l, _) => l == null ? null : LineView(l)),
            ItemContainerTheme = RowTheme(), ContextFlyout = ContextMenuOf()
        };
        _paint = new PaintSelect(_list, () => _list.Scroll as ScrollViewer, () => _list.GetRealizedContainers().Select(r => (_list.IndexFromContainer(r), r)), () => _lines.Count, SelectRows);
        // The points of a movement are only there to be seen.
        _list.ContainerPrepared += (_, e) =>
        {
            e.Container.IsEnabled = e.Index >= _lines.Count || _lines[e.Index].Point == 0;
            MarkRow(e.Container, e.Index);
        };
        _list.AddHandler(PointerPressedEvent, ListPressed, RoutingStrategies.Tunnel);
        _list.AddHandler(PointerMovedEvent, ListMoved, RoutingStrategies.Tunnel, true);
        _list.AddHandler(PointerReleasedEvent, ListReleased, RoutingStrategies.Tunnel, true);
        _list.PointerCaptureLost += (_, _) => EndDrag();
        _list.SelectionChanged += (_, _) => ShowTools();
        _dragScroll.Tick += (_, _) => ScrollWhileDragging();

        var header = Columns(Head("#"), new Panel(), Head("Command"), Head("What it does"), Head("Settings"));
        header.Margin = new Thickness(10, 6);
        _empty.Margin = new Thickness(14);
        var table = new Border
        {
            Background = Ui.Well, CornerRadius = new CornerRadius(6), ClipToBounds = true,
            Child = new Panel { Children = { (_table = new DockPanel { Children = { Dock_(new Border { Background = Ui.Line, Child = header }, Dock.Top), new Panel { Children = { _empty, _list, _dropLine, _paint.Box } } } }), _blocks } }
        };
        var side = new Border { Background = Ui.Line, CornerRadius = new CornerRadius(6), Padding = new Thickness(4), Child = new DockPanel
        {
            // Above the menus, and always in sight.
            Children = { Dock_(_search, Dock.Top), Dock_(new Border { Height = 1, Background = Ui.Muted, Opacity = 0.5, Margin = new Thickness(4) }, Dock.Top), new ScrollViewer { Content = tools } }
        } };
        var grid = new Grid { RowDefinitions = new("Auto,*,Auto"), ColumnDefinitions = new("Auto,*"), RowSpacing = 12, ColumnSpacing = 10, Children = { _top, side, table, _note } };
        Grid.SetColumnSpan(_top, 2);
        Grid.SetRow(side, 1);
        Grid.SetRow(table, 1);
        Grid.SetColumn(table, 1);
        Grid.SetRow(_note, 2);
        Grid.SetColumnSpan(_note, 2);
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

    static TextBlock Head(string text) => new() { Text = text, Foreground = Ui.Muted, FontSize = 12 };

    static Button Tool(string name, string shape, IBrush brush, string tip) => Tool(name, Geometry.Parse(shape), brush, tip);

    static Button Tool(string name, Geometry shape, IBrush brush, string tip)
    {
        var b = new Button { Padding = new Thickness(6, 3), Background = Brushes.Transparent, Content = new Icon(shape, brush) };
        Avalonia.Automation.AutomationProperties.SetName(b, name);
        ToolTip.SetTip(b, tip);
        return b;
    }

    static readonly Geometry Glass = Geometry.Parse("M17,10.5 A6.5,6.5 0 1 1 4,10.5 A6.5,6.5 0 1 1 17,10.5 Z M15.3,15.3 L21,21"),
        Bug = Geometry.Parse("M7,12 A5,5 0 0 1 17,12 L17,15.5 A5,5 0 0 1 7,15.5 Z M7.3,10.5 L16.7,10.5 M12,10.5 L12,20.5 M9,7.5 A3,3 0 0 1 15,7.5 M9.8,4.8 L8,2.5 M14.2,4.8 L16,2.5 M7,11 L3.5,8.5 M17,11 L20.5,8.5 M7,14 L2.8,14 M17,14 L21.2,14 M7.6,17.5 L4,20.5 M16.4,17.5 L20,20.5"),
        Boxes = Geometry.Parse("M3,3 h9 v6 h-9 Z M12,15 h9 v6 h-9 Z M7.5,9 v9 h4.5"),
        Gear = Geometry.Parse("M10.2,4.8 L10.4,1.9 L13.6,1.9 L13.8,4.8 L15.8,5.7 L18.0,3.7 L20.3,6.0 L18.3,8.2 L19.2,10.2 L22.1,10.4 L22.1,13.6 L19.2,13.8 L18.3,15.8 L20.3,18.0 L18.0,20.3 L15.8,18.3 L13.8,19.2 L13.6,22.1 L10.4,22.1 L10.2,19.2 L8.2,18.3 L6.0,20.3 L3.7,18.0 L5.7,15.8 L4.8,13.8 L1.9,13.6 L1.9,10.4 L4.8,10.2 L5.7,8.2 L3.7,6.0 L6.0,3.7 L8.2,5.7 Z M15.2,12 A3.2,3.2 0 1 1 8.8,12 A3.2,3.2 0 1 1 15.2,12 Z");

    /// <summary>A button as high as the big ones, with a sign before its text.</summary>
    static Button WithSign(string text, Geometry shape, IBrush brush)
    {
        var b = new Button { Height = 46, Padding = new Thickness(10, 0), VerticalContentAlignment = VerticalAlignment.Center };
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
        foreach (var i in new object[]
        {
            Item("Edit", EditSelected, new KeyGesture(Key.Enter)), new Separator(), Item("Cut", Cut, new KeyGesture(Key.X, KeyModifiers.Control)), Item("Copy", Copy, new KeyGesture(Key.C, KeyModifiers.Control)),
            Item("Paste", Paste, new KeyGesture(Key.V, KeyModifiers.Control)), Item("Delete", DeleteSelected, new KeyGesture(Key.Delete)), new Separator(),
            Item("Select all", SelectAll, new KeyGesture(Key.A, KeyModifiers.Control)), Item("Edit all selected waits", EditDelays)
        }) menu.Items.Add(i);
        return menu;
    }

    internal static Avalonia.Styling.ControlTheme RowTheme()
    {
        // Thinner than the theme's own rows, which are made for fingers.
        Application.Current!.TryGetResource(typeof(ListBoxItem), null, out var basis);
        return new(typeof(ListBoxItem))
        {
            BasedOn = basis as Avalonia.Styling.ControlTheme,
            Setters = { new Avalonia.Styling.Setter(PaddingProperty, new Thickness(0)), new Avalonia.Styling.Setter(MinHeightProperty, 0.0) }
        };
    }

    static Grid Columns(params Control[] cells)
    {
        var g = new Grid { ColumnDefinitions = new("44,18,150,3*,2*"), ColumnSpacing = 8 };
        for (int i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn(cells[i], i);
            cells[i].VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(cells[i]);
        }
        return g;
    }

    static readonly Geometry Up = Geometry.Parse("M4,16 L12,8 L20,16"), Down = Geometry.Parse("M4,8 L12,16 L20,8");

    /// <summary>The arrow that opens and closes a line. It points up when there is something to close.</summary>
    Control Arrow(Line l)
    {
        if (l.Folded is not { } folded) return new Panel();
        // Without the focus, so that the keys keep working on the list.
        var b = new Button
        {
            Content = new Icon(folded ? Down : Up, Ui.Muted, 18, 3.5), Padding = new Thickness(0), MinWidth = 0, MinHeight = 0, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Focusable = false
        };
        string tip = folded ? "Expand" : "Collapse";
        Avalonia.Automation.AutomationProperties.SetName(b, $"{tip} step {l.Number + 1}");
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => Fold(l.Step, !folded);
        return b;
    }

    /// <summary>This is only about how the macro is shown, so there is nothing to undo.</summary>
    void Fold(MacroStep step, bool folded)
    {
        // What was selected inside a block that closes is let go. Otherwise Delete would take the whole block.
        var selected = SelectedRows.Select(i => _lines[i].Step).ToHashSet();
        step.Folded = folded == (step.Kind == StepKind.MousePath) ? null : folded;
        ShowLines([]);
        SelectRows([.. _lines.Index().Where(l => selected.Contains(l.Item.Step)).Select(l => l.Index)]);
        _model.SaveSoon();
    }

    static Control PointView(Line l)
    {
        var line = Columns(new Panel(), new Panel(), new TextBlock { Text = $"{l.Point}", Foreground = Ui.Muted, FontSize = 12, Margin = new Thickness(26, 0, 0, 0) },
            new TextBlock { Text = $"Move the mouse to {l.At.X}, {l.At.Y}", Foreground = Ui.Muted, FontSize = 12, Margin = new Thickness((l.Depth + 1) * 24, 0, 0, 0) },
            new TextBlock { Text = l.At.Ms > 0 ? $"after {MacroText.Time(l.At.Ms)}" : "", Foreground = Ui.Muted, FontSize = 12 });
        return new Border { Background = StepCatalog.GroupOf(l.Step).Tint, Padding = new Thickness(10, 2), Child = line };
    }

    Control LineView(Line l)
    {
        if (l.Point > 0) return PointView(l);
        var g = StepCatalog.GroupOf(l.Step);
        var command = Ui.Row(new Icon(g.Shape, g.Brush, 18), new TextBlock { Text = g.Name, Foreground = g.Brush, FontSize = 13 });
        bool block = l.Step.IsCondition || l.Step.Kind is StepKind.Else or StepKind.EndIf or StepKind.Repeat or StepKind.EndRepeat or StepKind.Label;
        var what = new TextBlock
        {
            Text = MacroText.Describe(l.Step), Margin = new Thickness(l.Depth * 24, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = block ? FontWeight.SemiBold : FontWeight.Normal,
            FontStyle = l.Step.Kind == StepKind.Comment ? FontStyle.Italic : FontStyle.Normal
        };
        string details = MacroText.Details(l.Step);
        if (l.Last > l.Number) details = $"{(details.Length > 0 ? details + ", " : "")}{l.Last - l.Number} {(l.Last - l.Number == 1 ? "step" : "steps")} hidden";
        var more = new TextBlock { Text = details, Foreground = Ui.Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        var line = Columns(new TextBlock { Text = $"{l.Number + 1}", Foreground = Ui.Muted }, Arrow(l), command, what, more);
        return new Border { Background = g.Tint, Padding = new Thickness(10, 5), BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = line };
    }

    void LoadTop()
    {
        var m = Macro;
        var name = Ui.Input(m.Name, "Name", v => { m.Name = v; _model.Touch(); });
        name.Width = 155;
        // An empty name would leave a blank line in the macro list.
        name.LostFocus += (_, _) => NeedName();
        _name = name;
        var settings = WithSign("Settings", Gear, Ui.Muted);
        ToolTip.SetTip(settings, "Playback, recording and shortcuts");
        settings.Click += async (_, _) =>
        {
            await new RecorderSettingsWindow(_model).Open(settings);
            OnRecorder();
        };
        var right = Ui.Row(new TextBlock { Text = "Name", Foreground = Ui.Muted }, name);
        (_record.Parent as Panel)?.Children.Clear();
        var wrap = Ui.Wrap(Ui.Button("← Back", CloseEditor), _mode, _record, _play, _stop, _debug, settings, right, _save, _tools, _paths);
        wrap.ItemSpacing = 10;
        foreach (var c in wrap.Children) c.VerticalAlignment = VerticalAlignment.Center;
        _top.Child = wrap;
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
        ShowMode();
    }

    // --- Block mode --------------------------------------------------------------------

    bool InBlocks => _mode.IsChecked == true;

    void ShowMode()
    {
        // What is selected is still in the view that was there before.
        var selected = _blocks.IsVisible ? _blocks.Selected : ListSelected;
        EndDrag();
        (_table.IsVisible, _blocks.IsVisible) = (!InBlocks, InBlocks);
        // The button has the accent color when it is on.
        _mode.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new Icon(Boxes, InBlocks ? Brushes.White : Ui.Outline, 20), new TextBlock { Text = "Block mode", VerticalAlignment = VerticalAlignment.Center } } };
        ShowLines(selected, selected.Count > 0);
    }

    /// <summary>A click on a dot chooses the step that comes next there.</summary>
    void PortPressed(int from, BlockPort port)
    {
        if (port is BlockPort.Jump or BlockPort.Fail)
        {
            _blocks.Select([from]);
            EditSelected();
            return;
        }
        // The macro can change while the settings of the new step are open.
        var source = from >= 0 ? Macro.Steps[from] : null;
        var menu = new MenuFlyout();
        foreach (var i in AllSteps(c => _ = Add(c, (source, port)))) menu.Items.Add(i);
        menu.ShowAt(_blocks, true);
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
            var source = box >= 0 ? Macro.Steps[box] : null;
            int at = 0;
            foreach (var port in _blocks.Map.Ports(box).Where(p => p is not (BlockPort.Jump or BlockPort.Fail)))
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
            menu.Items.Add(Item("Select all", SelectAll, new KeyGesture(Key.A, KeyModifiers.Control)));
        }
        if (box >= 0) menu.Items.Add(new Separator());
        menu.Items.Add(Item("Arrange all boxes", ArrangeBlocks));
        menu.ShowAt(_blocks, place != null);
    }

    void Join(int from, BlockPort port, int to)
    {
        var moved = to >= 0 && to < Macro.Steps.Count ? Macro.Steps[to] : null;
        var next = _blocks.Map.Connect(from, port, to, out string? problem);
        if (problem != null) _model.Say(problem);
        if (next != null) Change(next, moved != null ? [next.IndexOf(moved)] : []);
    }

    void MoveBlocks(IReadOnlyDictionary<int, (int X, int Y)> places)
    {
        var selected = Selected;
        var start = places.TryGetValue(MacroMap.Start, out var s) ? [s.X, s.Y] : Macro.StartBlockAt;
        // Copies, so that undo still has the old places.
        PlaceBlocks(Macro.Steps.Select((step, i) =>
        {
            if (!places.TryGetValue(i, out var to)) return step;
            var moved = step.Copy();
            moved.BlockAt = [to.X, to.Y];
            return moved;
        }), start, selected);
    }

    void ArrangeBlocks()
    {
        if (Macro.StartBlockAt == null && Macro.Steps.All(s => s.BlockAt == null)) return;
        PlaceBlocks(Macro.Steps.Select(s =>
        {
            if (s.BlockAt == null) return s;
            var back = s.Copy();
            back.BlockAt = null;
            return back;
        }), null, Selected);
    }

    void PlaceBlocks(IEnumerable<MacroStep> steps, List<int>? start, List<int> selected)
    {
        List<MacroStep> now = [.. steps];
        Keep(_undo);
        _redo.Clear();
        // The debugger knows the steps themselves, and they are the same ones in another place.
        _debugged = [.. _debugged.Select(d => Macro.Steps.IndexOf(d) is >= 0 and var i ? now[i] : d)];
        Macro.StartBlockAt = start;
        Change(now, selected, false, false);
    }

    MacroTime _time;

    List<int> SelectedRows => [.. _list.Selection.SelectedIndexes.Where(i => i >= 0 && i < _lines.Count && _lines[i].Point == 0).Order()];

    /// <summary>The steps of the selected lines, with those that a closed block hides.</summary>
    List<int> Selected => InBlocks ? _blocks.Selected : ListSelected;
    List<int> ListSelected => [.. SelectedRows.SelectMany(i => Enumerable.Range(_lines[i].Number, _lines[i].Last - _lines[i].Number + 1)).Where(i => i < Macro.Steps.Count)];

    /// <summary>The selected steps for copying and deleting. In Block mode an IF or REPEAT goes with the steps inside it, because its ends have no boxes.</summary>
    List<int> Taken => InBlocks ? _blocks.Whole : Selected;

    /// <summary>The step that is selected alone, or -1.</summary>
    int One => InBlocks ? _blocks.Selected is [var box] ? box : -1 : SelectedRows is [var row] ? _lines[row].Number : -1;

    /// <summary>The line that shows a step, or the closed block that hides it.</summary>
    int RowOf(int step) => _lines.FindIndex(l => l.Point == 0 && l.Number <= step && step <= l.Last);

    List<Line> MakeLines()
    {
        var steps = Macro.Steps;
        var (partners, depths) = (MacroBlocks.Partners(steps), MacroBlocks.Depths(steps));
        var lines = new List<Line>();
        for (int i = 0; i < steps.Count; i++)
        {
            var s = steps[i];
            int end = MacroBlocks.EndOf(steps, partners, i);
            // A block without an end reaches to the end of the macro. Closing it would hide every step that is added.
            bool? folded = end > 0 || s.Kind == StepKind.MousePath ? s.IsFolded : null;
            int last = end > 0 && folded == true ? end : i;
            lines.Add(new(i, s, depths[i], last, folded));
            if (s.Kind == StepKind.MousePath && folded == false) lines.AddRange(MouseTrail.Parse(s.Trail).Select((p, n) => new Line(i, s, depths[i], i, null, n + 1, p)));
            i = last;
        }
        return lines;
    }

    void ShowLines(IReadOnlyCollection<int> selected, bool scroll = false)
    {
        _lines = MakeLines();
        _shown = [.. Macro.Steps];
        _shownStart = Macro.StartBlockAt;
        if (InBlocks)
        {
            _blocks.Show(_shown, _shownStart);
            _blocks.Select(selected);
            if (scroll && selected.Count > 0) _blocks.ScrollTo(selected.Last());
            CountTime();
            if (_debugging is { } now) ShowMark(now.Debugger);
            ShowTools();
            return;
        }
        var place = (_list.Scroll as ScrollViewer)?.Offset;
        _list.ItemsSource = _lines;
        Select(selected);
        _empty.IsVisible = _lines.Count == 0;
        CountTime();
        if (scroll && selected.Count > 0) _list.ScrollIntoView(Math.Max(0, RowOf(selected.Last())));
        else if (place is { } p && _list.Scroll is ScrollViewer v) v.Offset = p;
        if (_debugging is { } d) ShowMark(d.Debugger);
        ShowTools();
    }

    void CountTime()
    {
        _time = MacroTime.Of(Macro, _model.Config.FindMacro);
        ToolTip.SetTip(_note, "How long one round takes at the macro's own speed. Random is the longest that it can take with its random times. "
            + (_time.Open ? "\"At least\" is there because some steps wait for something or go to a label, and nobody knows how long that takes. " : "") + "Of an IF, the longer way is counted.");
    }

    void Select(IReadOnlyCollection<int> steps)
    {
        if (InBlocks)
        {
            _blocks.Select(steps);
            return;
        }
        var wanted = steps.ToHashSet();
        SelectRows([.. _lines.Index().Where(l => Enumerable.Range(l.Item.Number, l.Item.Last - l.Item.Number + 1).Any(wanted.Contains)).Select(l => l.Index)]);
    }

    void SelectAll()
    {
        if (InBlocks) _blocks.Select(Enumerable.Range(0, Macro.Steps.Count));
        else SelectRows([.. Enumerable.Range(0, _lines.Count)]);
    }

    void SelectRows(IReadOnlyCollection<int> rows)
    {
        _list.Selection.BeginBatchUpdate();
        _list.Selection.Clear();
        foreach (int i in rows) if (i < _lines.Count && _lines[i].Point == 0) _list.Selection.Select(i);
        _list.Selection.EndBatchUpdate();
    }

    void ShowTools()
    {
        var selected = Taken;
        _edit.IsEnabled = One is >= 0 and var one ? one < Macro.Steps.Count && StepCatalog.HasSettings(Macro.Steps[one]) : Selected.Any(i => Macro.Steps[i].Kind == StepKind.Wait);
        _copy.IsEnabled = _cut.IsEnabled = _delete.IsEnabled = selected.Count > 0;
        _paste.IsEnabled = _copied.Count > 0;
        _undoButton.IsEnabled = _undo.Count > 0;
        _redoButton.IsEnabled = _redo.Count > 0;
        _all.IsEnabled = selected.Count < Macro.Steps.Count;
        string? wrong = MacroBlocks.Problem(Macro.Steps);
        _note.Foreground = wrong != null ? Ui.Warning : Ui.Muted;
        string steps = selected.Count > 1 ? $"{selected.Count} of {Macro.Steps.Count} steps selected" : $"{Macro.Steps.Count} {(Macro.Steps.Count == 1 ? "step" : "steps")}";
        _note.Text = $"{wrong ?? steps + "."} Run time: {_time}";
    }

    // --- changing the steps ------------------------------------------------------------

    /// <summary>Puts the steps of now on top, and forgets the oldest ones when there are too many.</summary>
    void Keep(Stack<Before> on)
    {
        on.Push(new([.. Macro.Steps], Macro.StartBlockAt));
        if (on.Count <= MostUndo) return;
        var kept = on.Take(MostUndo).Reverse().ToList();
        on.Clear();
        foreach (var k in kept) on.Push(k);
    }

    void Change(IEnumerable<MacroStep> next, IReadOnlyCollection<int> select, bool undoable = true, bool scroll = true)
    {
        List<MacroStep> now = [.. next];
        if (undoable)
        {
            Keep(_undo);
            _redo.Clear();
        }
        Macro.Steps = now;
        ShowLines(select, scroll);
        _model.Touch();
    }

    /// <summary>The same macro can be changed or deleted in another window.</summary>
    void OnChanged()
    {
        if (_model.Config.FindMacro(Macro.Id) == null) CloseEditor();
        else if (_shownStart != Macro.StartBlockAt || !_shown.SequenceEqual(Macro.Steps)) ShowLines([]);
        else
        {
            // A macro that this one runs may have changed.
            CountTime();
            ShowTools();
        }
        ShowPaths();
        // Their shortcuts may be others now.
        ShowButtons();
    }

    /// <summary>New steps go below the selected ones, so a macro can be filled in from the middle.</summary>
    /// <param name="place">In Block mode, where the box of the first one goes.</param>
    void Insert(IReadOnlyList<MacroStep> steps, int select = -1, (int X, int Y)? place = null)
    {
        if (steps.Count == 0) return;
        int at = Selected is [.., var last] ? last + 1 : Macro.Steps.Count;
        if (InBlocks && Macro.Steps.Count > 0) _blocks.Map.PutNear(at - 1, Macro.Steps[at - 1].IsCondition ? BlockPort.Yes : BlockPort.Next, steps);
        if (place is var (x, y)) steps[0].BlockAt = [x, y];
        Change([.. Macro.Steps.Take(at), .. steps, .. Macro.Steps.Skip(at)], select >= 0 ? [at + select] : [.. Enumerable.Range(at, steps.Count)]);
        FocusList();
    }

    void FocusList()
    {
        if (InBlocks) _blocks.TakeFocus();
        else if (SelectedRows is [.., var last] && _list.ContainerFromIndex(last) is { } row) row.Focus();
        else _list.Focus();
    }

    /// <param name="at">In Block mode, the dot that the step is joined to. The step is null for the Start box.</param>
    async Task Add(StepChoice c, (MacroStep? From, BlockPort Port)? at = null, (int X, int Y)? place = null)
    {
        var step = c.Make();
        MacroVariables.GiveNames(step, Macro.Steps.Concat(_model.Config.Macros.SelectMany(m => m.Steps)));
        var labels = MacroBlocks.Labels(Macro.Steps);
        if (step.Kind == StepKind.Label) step.Label = MacroMap.FreeLabel(labels);
        if (c.HasSettings)
        {
            var dialog = new StepDialog(_model, step, c.Name, labels, Macro.Steps, isNew: true);
            if (!await dialog.Open(this)) return;
            step = dialog.Step;
        }
        // The end comes along, and the next steps go between the two.
        MacroStep? end = step.IsCondition ? new() { Kind = StepKind.EndIf } : step.Kind == StepKind.Repeat ? new() { Kind = StepKind.EndRepeat } : null;
        List<MacroStep> added = end == null ? [step] : [step, end];
        // It may be gone meanwhile.
        if (at is not var (source, port) || source != null && !Macro.Steps.Contains(source))
        {
            Insert(added, 0, place);
            return;
        }
        int from = source == null ? MacroMap.Start : Macro.Steps.IndexOf(source);
        _blocks.Map.PutNear(from, port, added);
        var next = MacroMap.Insert(Macro.Steps, from, port, added);
        Change(next, [next.IndexOf(step)]);
        FocusList();
    }

    async void EditSelected()
    {
        if (One is not (>= 0 and var i) || i >= Macro.Steps.Count || !StepCatalog.HasSettings(Macro.Steps[i])) return;
        var old = Macro.Steps[i];
        var dialog = new StepDialog(_model, old, $"Step {i + 1}: {StepCatalog.GroupOf(old).Name}", MacroBlocks.Labels(Macro.Steps), Macro.Steps);
        if (!await dialog.Open(this)) return;
        // It may have moved meanwhile, when a recording ended.
        int at = Macro.Steps.IndexOf(old);
        dialog.Step.BlockAt = old.BlockAt;
        if (at >= 0) Change(MacroBlocks.Replace(Macro.Steps, old, dialog.Step), [at]);
    }

    async void EditDelays()
    {
        var waits = Selected.Select(i => Macro.Steps[i]).Where(s => s.Kind == StepKind.Wait).ToHashSet();
        if (waits.Count == 0) return;
        var dialog = new StepDialog(_model, waits.First(), $"{waits.Count} selected {(waits.Count == 1 ? "wait" : "waits")}");
        if (!await dialog.Open(this)) return;
        var selected = Selected;
        Change(Macro.Steps.Select(s =>
        {
            if (!waits.Contains(s)) return s;
            var now = dialog.Step.Copy();
            now.BlockAt = s.BlockAt;
            return now;
        }), selected);
    }

    void DeleteSelected()
    {
        var gone = Taken.ToHashSet();
        if (gone.Count == 0) return;
        int next = Math.Min(gone.Min(), Macro.Steps.Count - gone.Count - 1);
        Change(Macro.Steps.Where((_, i) => !gone.Contains(i)), next >= 0 ? [next] : []);
        FocusList();
    }

    void Copy()
    {
        if (Taken is not { Count: > 0 } s) return;
        _copied = [.. s.Select(i => Macro.Steps[i])];
        CopiedChanged?.Invoke();
    }
    void Cut() { Copy(); DeleteSelected(); }
    void Paste()
    {
        List<MacroStep> steps = [.. _copied.Select(s => s.Copy())];
        // In the place of the old box the new one would hide it.
        foreach (var s in steps) s.BlockAt = null;
        // The saved form of this macro does not count: what was cut from it keeps its names.
        MacroVariables.Renew(steps, Macro.Steps.Concat(_model.Config.Macros.Where(m => m.Id != Macro.Id).SelectMany(m => m.Steps)));
        Insert(steps);
    }

    void Undo() => Step(_undo, _redo);
    void Redo() => Step(_redo, _undo);

    void Step(Stack<Before> from, Stack<Before> to)
    {
        if (!from.TryPop(out var before)) return;
        Keep(to);
        Macro.StartBlockAt = before.Start;
        Change(before.Steps, [], false);
    }

    // --- dragging ----------------------------------------------------------------------

    int IndexAt(object? source) => (source as Visual)?.FindAncestorOfType<ListBoxItem>(true) is { } row ? _list.IndexFromContainer(row) : -1;

    static bool IsArrow(object? source) => (source as Visual)?.FindAncestorOfType<Button>(true) != null;

    /// <summary>The step that comes after a drop above this line. Nothing lands between the points of a movement.</summary>
    int StepAt(int row) => row >= _lines.Count ? Macro.Steps.Count : _lines[row].Point > 0 ? _lines[row].Number + 1 : _lines[row].Number;

    bool _opening;

    void ListPressed(object? sender, PointerPressedEventArgs e)
    {
        EndDrag();
        if (IsArrow(e.Source)) return;
        // DoubleTapped does not come when the first click was taken here, as it is with many steps selected.
        _opening = e.ClickCount == 2 && e.GetCurrentPoint(_list).Properties.IsLeftButtonPressed && e.KeyModifiers == KeyModifiers.None && IndexAt(e.Source) >= 0;
        if (!e.GetCurrentPoint(_list).Properties.IsLeftButtonPressed || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Control) || PaintSelect.IsScrollBar(e.Source)) return;
        int i = IndexAt(e.Source);
        // Selected steps are moved. From anywhere else the mouse draws a box that selects, and with Ctrl it adds to the selection.
        if (i < 0 || e.KeyModifiers != KeyModifiers.None || !_list.Selection.IsSelected(i))
        {
            _paint.Begin(e, e.KeyModifiers == KeyModifiers.Control ? SelectedRows : []);
            if (i < 0 && e.KeyModifiers == KeyModifiers.None) _list.Selection.Clear();
            return;
        }
        (_pressed, _pressedAt) = (i, e.GetPosition(_list));
        // Pressing one of many selected steps may start dragging them all, so the others are let go only on release.
        _keepOnPress = _list.Selection.Count > 1 && _list.Selection.IsSelected(i);
        if (!_keepOnPress) return;
        e.Handled = true;
        e.Pointer.Capture(_list);
    }

    void ListMoved(object? sender, PointerEventArgs e)
    {
        if (_paint.Move(e))
        {
            e.Handled = true;
            return;
        }
        if (_pressed < 0) return;
        _dragY = e.GetPosition(_list).Y;
        // A hand that shakes a little during a click is not dragging.
        if (_dropAt < 0 && Math.Abs(_dragY - _pressedAt.Y) < 8) return;
        _dragScroll.Start();
        ShowDrop();
        e.Handled = true;
    }

    void ListReleased(object? sender, PointerReleasedEventArgs e)
    {
        var (from, to, kept) = (_pressed, _dropAt, _keepOnPress);
        var (painted, opening) = (_paint.Active, _opening);
        EndDrag();
        if (painted)
        {
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }
        if (opening && to < 0)
        {
            if (kept) e.Pointer.Capture(null);
            // After this click is over, so that the window does not open in the middle of it.
            Avalonia.Threading.Dispatcher.UIThread.Post(EditSelected);
            return;
        }
        if (from < 0) return;
        if (kept) e.Pointer.Capture(null);
        if (to < 0)
        {
            if (kept) _list.SelectedIndex = from;
            return;
        }
        e.Handled = true;
        to = StepAt(to);
        var moved = Selected;
        if (from >= _lines.Count) return;
        if (!moved.Contains(_lines[from].Number)) moved = [.. Enumerable.Range(_lines[from].Number, _lines[from].Last - _lines[from].Number + 1)];
        var steps = moved.Select(i => Macro.Steps[i]).ToList();
        var rest = Macro.Steps.Where((_, i) => !moved.Contains(i)).ToList();
        int at = to - moved.Count(i => i < to);
        rest.InsertRange(at, steps);
        if (!rest.SequenceEqual(Macro.Steps)) Change(rest, [.. Enumerable.Range(at, steps.Count)]);
    }

    void EndDrag()
    {
        (_pressed, _dropAt, _keepOnPress, _opening) = (-1, -1, false, false);
        _paint.End();
        _dropLine.IsVisible = false;
        _dragScroll.Stop();
        _blocks.Cancel();
    }

    void ShowDrop()
    {
        double? line = null;
        foreach (var row in _list.GetRealizedContainers().OrderBy(_list.IndexFromContainer))
        {
            if (row.TranslatePoint(default, _list) is not { } top) continue;
            int i = _list.IndexFromContainer(row);
            if (i < _lines.Count && _lines[i].Point == 0 && top.Y + row.Bounds.Height / 2 >= _dragY)
            {
                (_dropAt, line) = (i, top.Y);
                break;
            }
            (_dropAt, line) = (i + 1, top.Y + row.Bounds.Height);
        }
        if (line is not { } y) return;
        _dropLine.Margin = new Thickness(0, Math.Max(0, y - 1.5), 0, 0);
        _dropLine.IsVisible = true;
    }

    /// <summary>Near the edge of a long list, the list moves along.</summary>
    void ScrollWhileDragging()
    {
        const double edge = 30;
        if (_list.Scroll is not ScrollViewer v) return;
        double by = _dragY < edge ? _dragY - edge : Math.Max(0, _dragY - (_list.Bounds.Height - edge));
        if (by == 0) return;
        v.Offset = v.Offset.WithY(Math.Clamp(v.Offset.Y + Math.Clamp(by / 3, -14, 14), 0, Math.Max(0, v.Extent.Height - v.Viewport.Height)));
        ShowDrop();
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
    static bool CanStay(Macro m) => m.Steps.Select(s => s.If ?? s).All(s => s.Kind is not (StepKind.Click or StepKind.MouseDown or StepKind.MouseUp or StepKind.MouseMove or StepKind.MousePath or StepKind.Scroll
        or StepKind.WaitPixel or StepKind.WaitImage or StepKind.WaitObject or StepKind.WaitScreen or StepKind.FindPixel or StepKind.FindImage or StepKind.IfPixel or StepKind.IfImage or StepKind.FindText or StepKind.IfText or StepKind.ScanCode or StepKind.ReadText or StepKind.ReadCode or StepKind.FindObject or StepKind.ScanObjects or StepKind.Screenshot or StepKind.PrintWindow or StepKind.RunMacro or StepKind.Message or StepKind.Ask or StepKind.Choose or StepKind.IfAsk or StepKind.IfVoice or StepKind.IfCode or StepKind.IfObject));

    /// <summary>
    /// Plays with the window in sight, on top, so that Stop is in Play's place. The keys go to the program behind it. False when that did not work.
    /// When the settings keep the window for a macro that uses the mouse or looks at the screen, that goes through the window.
    /// </summary>
    async Task<bool> PlayHere(bool pressed, MacroDebugger? debug)
    {
        var r = _model.Recorder;
        bool through = !CanStay(Macro);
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
        if (left) r.StartPlaying(Macro, debug);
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
    public async void Play(bool pressed = false)
    {
        var r = _model.Recorder;
        if (r.State == RecorderState.Recording || r.Plays(Macro.Id) || Macro.Steps.Count == 0 || _starting) return;
        // Brought back by hand while another window was still playing.
        if (_away != null) ComeBack();
        _starting = true;
        try { await Start(pressed); }
        finally { _starting = false; }
        OnRecorder();
    }

    DebugWindow? _debugging;
    /// <summary>The steps as they were when debugging began. They are replaced when they are edited, so an edited one is not found.</summary>
    MacroStep[] _debugged = [];
    /// <summary>The line of the step that a debugged macro does next, or -1.</summary>
    int _marked = -1;

    /// <summary>Plays the macro one step at a time, with a window that shows where it is and what the variables are.</summary>
    public async void Debug()
    {
        var r = _model.Recorder;
        if (r.State == RecorderState.Recording || r.Runs(Macro.Id) || r.Plays(Macro.Id) || Macro.Steps.Count == 0 || _starting) return;
        _debugging?.Close();
        if (_away != null) ComeBack();
        _starting = true;
        var debug = new MacroDebugger();
        _debugged = [.. Macro.Steps];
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
        int old = _marked;
        if (debug == null || debug.Now is { Ended: true, Error: null })
        {
            _marked = -1;
            _blocks.Mark(null);
        }
        else if (debug.Now.At is { } at && at.Macro == Macro.Id && at.Index < _debugged.Length)
        {
            int step = Macro.Steps.IndexOf(_debugged[at.Index]);
            if (InBlocks) _blocks.Mark(step);
            else _marked = RowOf(step);
        }
        if (_marked >= 0 && _marked != old) _list.ScrollIntoView(_marked);
        foreach (var row in _list.GetRealizedContainers()) MarkRow(row, _list.IndexFromContainer(row));
    }

    void MarkRow(Control row, int index)
    {
        if (row is not ListBoxItem item) return;
        if (index == _marked && index >= 0) (item.BorderBrush, item.BorderThickness) = (BigButton.Orange, new Thickness(4, 0, 0, 0));
        else
        {
            item.ClearValue(BorderBrushProperty);
            item.ClearValue(BorderThicknessProperty);
        }
    }

    async Task Start(bool pressed, MacroDebugger? debug = null)
    {
        var r = _model.Recorder;
        var keys = Shortcuts.ForStop(_model.Config, false);
        if ((pressed || r.Settings.KeepWindow) && await PlayHere(pressed, debug)) return;
        // Without a shortcut the window stays with its own buttons. Otherwise Pause and Stop are on the bar at the top of the screen, PlayingBar.
        await GoAway(keys);
        r.StartPlaying(Macro, debug);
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

    public void StopCapture() => EndDrag();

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
            (Key.Escape, KeyModifiers.None) when _pressed >= 0 || _paint.Active || _blocks.Busy => EndDrag,
            (Key.Delete, KeyModifiers.None) => DeleteSelected,
            (Key.Enter, KeyModifiers.None) when (InBlocks ? _blocks.HasFocus : _list.IsKeyboardFocusWithin) => EditSelected,
            (Key.A, KeyModifiers.Control) => SelectAll,
            (Key.C, KeyModifiers.Control) => Copy,
            (Key.X, KeyModifiers.Control) => Cut,
            (Key.V, KeyModifiers.Control) => Paste,
            (Key.Z, KeyModifiers.Control) => Undo,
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
        Content = new Border { BorderBrush = Ui.Muted, BorderThickness = new Thickness(1), Padding = new Thickness(14, 8), Child = Ui.Row(dot, title, count, hold, end) };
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
