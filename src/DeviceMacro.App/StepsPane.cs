using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.Core;
using Icon = DeviceMacro.App.MacroEditor.Icon;

namespace DeviceMacro.App;

/// <summary>
/// One list of steps of a macro, as a table and in Block mode as boxes. A macro has one for its first list and one for each branch, side by side.
/// It shows and selects the steps and lets them be dragged. What is done to them belongs to <see cref="MacroEditor"/>.
/// </summary>
sealed class StepsPane : Border
{
    /// <summary>So that many of them side by side can still be read.</summary>
    public const double Narrowest = 330;

    /// <summary>One line of the table. The lines are not the steps: a closed block is one line, and an opened mouse movement is many.</summary>
    /// <param name="Last">The last step that the line stands for. A closed block goes with its first line, so it is moved, copied and deleted as a whole.</param>
    /// <param name="Folded">Null when there is nothing to open or close.</param>
    /// <param name="Point">Which point of a recorded mouse movement this is, from 1. 0 for a step.</param>
    sealed record Line(int Number, MacroStep Step, int Depth, int Last, bool? Folded = null, int Point = 0, TrailPoint At = default);

    readonly Func<bool> _inBlocks;
    bool InBlocks => _inBlocks();
    readonly ListBox _list;
    /// <summary>The same steps as boxes, in Block mode.</summary>
    readonly BlockView _blocks = new() { IsVisible = false };
    readonly Control _table;
    readonly TextBlock _empty = Ui.Hint("No steps yet. Press RECORD, or add steps from the pictures on the left.");
    /// <summary>Shows where dragged steps land.</summary>
    readonly Border _dropLine = new()
    {
        Height = 3, CornerRadius = new CornerRadius(1.5), Background = Brushes.DodgerBlue, VerticalAlignment = VerticalAlignment.Top, IsVisible = false, IsHitTestVisible = false
    };
    readonly PaintSelect _paint;
    readonly DispatcherTimer _dragScroll = new() { Interval = TimeSpan.FromMilliseconds(20) };
    readonly Border _head = new() { IsVisible = false, Background = Ui.Line, BorderBrush = Ui.Well, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(10, 4), MinHeight = 41 };
    readonly Border _columns = new() { Background = Ui.Line };
    readonly TextBlock _starts = Ui.Hint("");
    readonly TextBox? _nameBox;
    List<Line> _lines = [];
    /// <summary>The steps that the lines were made of.</summary>
    MacroStep[] _shown = [];
    List<int>? _shownStart;
    int _pressed = -1, _dropAt = -1;
    bool _keepOnPress;
    Point _pressedAt;
    double _dragY;

    public Macro Macro { get; }
    /// <summary>The id of the branch, or null for the first list of the macro.</summary>
    public string? Id { get; }
    /// <summary>Found again every time, because undo brings back branches as they were.</summary>
    public MacroBranch? Branch => Id == null ? null : Macro.Branches?.FirstOrDefault(b => b.Id == Id);
    public string BranchName => Branch?.Name ?? Macro.MainBranch;
    public BlockView Blocks => _blocks;
    public ListBox List => _list;

    public List<MacroStep> Steps
    {
        get => Id == null ? Macro.Steps : Branch?.Steps ?? [];
        set
        {
            if (Id == null) Macro.Steps = value;
            else if (Branch is { } b) b.Steps = value;
        }
    }

    public List<int>? Start
    {
        get => Id == null ? Macro.StartBlockAt : Branch?.StartBlockAt;
        set
        {
            if (Id == null) Macro.StartBlockAt = value;
            else if (Branch is { } b) b.StartBlockAt = value;
        }
    }

    /// <summary>The steps were changed somewhere else after they were shown here.</summary>
    public bool IsOld => _shownStart != Start || !_shown.SequenceEqual(Steps);

    public event Action? SelectionChanged, EditAsked, RemoveAsked;
    /// <summary>A line was opened or closed.</summary>
    public event Action? Folded;
    /// <summary>Steps were dragged to another place: all steps, and which of them are selected.</summary>
    public event Action<List<MacroStep>, IReadOnlyCollection<int>>? Dropped;
    public event Action<string>? Renamed;

    public StepsPane(Macro macro, string? id, Func<bool> inBlocks)
    {
        (Macro, Id, _inBlocks) = (macro, id, inBlocks);
        (Background, CornerRadius, ClipToBounds, BorderThickness) = (Ui.Well, new CornerRadius(6), true, new Thickness(0));
        _blocks.SelectionChanged += () => SelectionChanged?.Invoke();
        _blocks.Opened += _ => EditAsked?.Invoke();
        _list = new ListBox
        {
            SelectionMode = SelectionMode.Multiple, Background = Brushes.Transparent, Padding = new Thickness(0), Focusable = true, FocusAdorner = null,
            ItemTemplate = new FuncDataTemplate<Line>((l, _) => l == null ? null : LineView(l)),
            ItemContainerTheme = RowTheme()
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
        _list.SelectionChanged += (_, _) => SelectionChanged?.Invoke();
        _dragScroll.Tick += (_, _) => ScrollWhileDragging();
        _empty.Margin = new Thickness(14);

        var name = new DockPanel();
        if (id != null)
        {
            _nameBox = new TextBox { Text = BranchName, Width = 130, MinHeight = 0, Padding = new Thickness(6, 2), VerticalAlignment = VerticalAlignment.Center };
            Avalonia.Automation.AutomationProperties.SetName(_nameBox, "Name of the branch");
            _nameBox.LostFocus += (_, _) => TakeName();
            _nameBox.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                TakeName();
                TakeFocus();
                e.Handled = true;
            };
            var remove = ClipTools.Tool("Remove this branch", ClipTools.Delete, "Takes the branch and its steps away. Undo (Ctrl+Z) brings them back.", () => RemoveAsked?.Invoke());
            DockPanel.SetDock(remove, Dock.Right);
            name.Children.Add(remove);
        }
        Control title = _nameBox != null ? _nameBox : new TextBlock { Text = Macro.MainBranch, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5) };
        DockPanel.SetDock(title, Dock.Left);
        name.Children.Add(title);
        (_starts.Margin, _starts.VerticalAlignment, _starts.TextWrapping, _starts.TextTrimming, _starts.FontSize) = (new Thickness(10, 0), VerticalAlignment.Center, TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, 12);
        name.Children.Add(_starts);
        _head.Child = name;
        DockPanel.SetDock(_head, Dock.Top);
        DockPanel.SetDock(_columns, Dock.Top);
        _table = new DockPanel { Children = { _columns, new Panel { Children = { _empty, _list, _dropLine, _paint.Box } } } };
        Child = new DockPanel { Children = { _head, new Panel { Children = { _table, _blocks } } } };
        ShowColumns();
    }

    void TakeName()
    {
        string now = (_nameBox!.Text ?? "").Trim();
        if (now.Length > 0 && now != BranchName) Renamed?.Invoke(now);
        // It can have been one that was taken.
        _nameBox.Text = BranchName;
    }

    /// <summary>There are other lists beside this one.</summary>
    bool _many;

    void ShowColumns()
    {
        var header = Columns(Head("#"), new Panel(), Head("Command"), Head("What it does"), Head("Settings"));
        header.Margin = new Thickness(10, 6);
        _columns.Child = header;
    }

    /// <param name="active">New steps come to this list.</param>
    public void ShowPlace(bool many, bool active)
    {
        BorderThickness = new Thickness(many ? 2 : 0);
        BorderBrush = many && active ? Ui.Accent : Brushes.Transparent;
        _head.IsVisible = many;
        if (_nameBox is { IsFocused: false } box) box.Text = BranchName;
        _starts.Text = Branch is not { } b || !Macro.StartsByFork(b) ? "starts with the macro" : "starts from a step";
        ToolTip.SetTip(_starts, Branch == null ? "The first list of the macro" : "A branch starts together with the macro, or when a Fork step that names it is played or the time of a step that names it runs out.");
        if (_many == many) return;
        _many = many;
        ShowColumns();
        Show(Selected);
    }

    /// <summary>After the list was changed to boxes or back.</summary>
    public void ShowMode()
    {
        // What is selected is still in the view that was there before.
        var selected = _blocks.IsVisible ? _blocks.Selected : ListSelected;
        EndDrag();
        (_table.IsVisible, _blocks.IsVisible) = (!InBlocks, InBlocks);
        Show(selected, selected.Count > 0);
    }

    static TextBlock Head(string text) => new() { Text = text, Foreground = Ui.Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };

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

    Grid Columns(params Control[] cells)
    {
        var g = new Grid { ColumnDefinitions = new(_many ? "30,18,112,3*,2*" : "44,18,150,3*,2*"), ColumnSpacing = _many ? 6 : 8 };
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
        Show([]);
        SelectRows([.. _lines.Index().Where(l => selected.Contains(l.Item.Step)).Select(l => l.Index)]);
        Folded?.Invoke();
    }

    Control PointView(Line l)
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
        var sign = new Icon(g.Shape, g.Brush, 18) { Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(sign, Dock.Left);
        var command = new DockPanel { Children = { sign, new TextBlock { Text = g.Name, Foreground = g.Brush, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center } } };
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

    List<int> SelectedRows => [.. _list.Selection.SelectedIndexes.Where(i => i >= 0 && i < _lines.Count && _lines[i].Point == 0).Order()];

    /// <summary>The steps of the selected lines, with those that a closed block hides.</summary>
    public List<int> Selected => InBlocks ? _blocks.Selected : ListSelected;
    List<int> ListSelected => [.. SelectedRows.SelectMany(i => Enumerable.Range(_lines[i].Number, _lines[i].Last - _lines[i].Number + 1)).Where(i => i < Steps.Count)];

    /// <summary>The selected steps for copying and deleting. In Block mode an IF or REPEAT goes with the steps inside it, because its ends have no boxes.</summary>
    public List<int> Taken => InBlocks ? _blocks.Whole : Selected;

    /// <summary>The step that is selected alone, or -1.</summary>
    public int One => InBlocks ? _blocks.Selected is [var box] ? box : -1 : SelectedRows is [var row] ? _lines[row].Number : -1;

    /// <summary>The line that shows a step, or the closed block that hides it.</summary>
    int RowOf(int step) => _lines.FindIndex(l => l.Point == 0 && l.Number <= step && step <= l.Last);

    List<Line> MakeLines()
    {
        var steps = Steps;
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

    public void Show(IReadOnlyCollection<int> selected, bool scroll = false)
    {
        _lines = MakeLines();
        _shown = [.. Steps];
        _shownStart = Start;
        if (InBlocks)
        {
            _blocks.Show(_shown, _shownStart);
            _blocks.Select(selected);
            if (scroll && selected.Count > 0) _blocks.ScrollTo(selected.Last());
            SelectionChanged?.Invoke();
            return;
        }
        var place = (_list.Scroll as ScrollViewer)?.Offset;
        _list.ItemsSource = _lines;
        Select(selected);
        _empty.IsVisible = _lines.Count == 0;
        if (scroll && selected.Count > 0) _list.ScrollIntoView(Math.Max(0, RowOf(selected.Last())));
        else if (place is { } p && _list.Scroll is ScrollViewer v) v.Offset = p;
        SelectionChanged?.Invoke();
    }

    public void Select(IReadOnlyCollection<int> steps)
    {
        if (InBlocks)
        {
            _blocks.Select(steps);
            return;
        }
        var wanted = steps.ToHashSet();
        SelectRows([.. _lines.Index().Where(l => Enumerable.Range(l.Item.Number, l.Item.Last - l.Item.Number + 1).Any(wanted.Contains)).Select(l => l.Index)]);
    }

    public void SelectAll()
    {
        if (InBlocks) _blocks.Select(Enumerable.Range(0, Steps.Count));
        else SelectRows([.. Enumerable.Range(0, _lines.Count)]);
    }

    void SelectRows(IReadOnlyCollection<int> rows)
    {
        _list.Selection.BeginBatchUpdate();
        _list.Selection.Clear();
        foreach (int i in rows) if (i < _lines.Count && _lines[i].Point == 0) _list.Selection.Select(i);
        _list.Selection.EndBatchUpdate();
    }

    public void TakeFocus()
    {
        if (InBlocks) _blocks.TakeFocus();
        else if (SelectedRows is [.., var last] && _list.ContainerFromIndex(last) is { } row) row.Focus();
        else _list.Focus();
    }

    // --- the step that a debugged macro does next --------------------------------------

    /// <summary>Its line, or -1.</summary>
    int _marked = -1;

    /// <param name="step">-1 for none.</param>
    public void Mark(int step)
    {
        int old = _marked;
        _blocks.Mark(InBlocks && step >= 0 ? step : null);
        _marked = InBlocks || step < 0 ? -1 : RowOf(step);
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

    // --- dragging ----------------------------------------------------------------------

    int IndexAt(object? source) => (source as Visual)?.FindAncestorOfType<ListBoxItem>(true) is { } row ? _list.IndexFromContainer(row) : -1;

    static bool IsArrow(object? source) => (source as Visual)?.FindAncestorOfType<Button>(true) != null;

    /// <summary>The step that comes after a drop above this line. Nothing lands between the points of a movement.</summary>
    int StepAt(int row) => row >= _lines.Count ? Steps.Count : _lines[row].Point > 0 ? _lines[row].Number + 1 : _lines[row].Number;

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
            Dispatcher.UIThread.Post(() => EditAsked?.Invoke());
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
        var steps = moved.Select(i => Steps[i]).ToList();
        var rest = Steps.Where((_, i) => !moved.Contains(i)).ToList();
        int at = to - moved.Count(i => i < to);
        rest.InsertRange(at, steps);
        if (!rest.SequenceEqual(Steps)) Dropped?.Invoke(rest, [.. Enumerable.Range(at, steps.Count)]);
    }

    /// <summary>The mouse holds something.</summary>
    public bool Busy => _pressed >= 0 || _paint.Active || _blocks.Busy;
    public bool HasFocus => InBlocks ? _blocks.HasFocus : _list.IsKeyboardFocusWithin;

    public void EndDrag()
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
}
