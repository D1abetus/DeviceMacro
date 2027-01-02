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
    sealed record Line(int Number, MacroStep Step, int Depth, int Last, bool? Folded = null, int Point = 0, TrailPoint At = default, bool Off = false)
    {
        /// <summary>The colors of the blocks around it, the outermost first.</summary>
        public IReadOnlyList<IBrush> Rails { get; init; } = [];
    }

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
    readonly Func<RowSize> _rows;
    RowLook _look = RowLook.Large;
    /// <summary>Adds a step between two lines. It is where the mouse is, or below the selected step.</summary>
    readonly Button _plus = new()
    {
        Content = new Icon(Geometry.Parse("M12,5 V19 M5,12 H19"), Brushes.White, 14, 3), Width = PlusSize, Height = PlusSize, Padding = new(0), MinWidth = 0, MinHeight = 0, CornerRadius = new(PlusSize / 2),
        HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, IsVisible = false, Focusable = false
    };
    const double PlusSize = 22;
    /// <summary>The line that the plus is above, and where the mouse is. No mouse is NaN.</summary>
    int _plusAt = -1;
    double _mouseY = double.NaN;
    bool _plusOpen;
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

    public event Action? SelectionChanged, EditAsked, RemoveAsked, PlayAsked, CopyAsked, DeleteAsked;
    /// <summary>The plus was pressed: the button, and the step that the new one comes before. Null is the end.</summary>
    public event Action<Button, MacroStep?>? AddAsked;
    /// <summary>A line was opened or closed.</summary>
    public event Action? Folded;
    /// <summary>Steps were dragged to another place: all steps, and which of them are selected.</summary>
    public event Action<List<MacroStep>, IReadOnlyCollection<int>>? Dropped;
    public event Action<string>? Renamed;
    /// <summary>Tells which other list the mouse is over while steps are dragged.</summary>
    public Func<StepsPane, PointerEventArgs, StepsPane?>? Beside;
    /// <summary>Steps were dragged to another list: which ones, the list, the step there that they go before, and in Block mode the places of their boxes.</summary>
    public event Action<IReadOnlyList<int>, StepsPane, int, IReadOnlyDictionary<int, (int X, int Y)>?>? Given;
    /// <summary>The list that steps are being dragged to.</summary>
    StepsPane? _other;

    public StepsPane(Macro macro, string? id, Func<bool> inBlocks, Func<RowSize> rows)
    {
        (Macro, Id, _inBlocks, _rows) = (macro, id, inBlocks, rows);
        (Background, CornerRadius, ClipToBounds, BorderThickness) = (Ui.Well, new CornerRadius(6), true, new Thickness(0));
        _blocks.SelectionChanged += () => SelectionChanged?.Invoke();
        _blocks.Opened += _ => EditAsked?.Invoke();
        _blocks.Away = e =>
        {
            Over(e == null ? null : Beside?.Invoke(this, e));
            if (_other != null) _other._blocks.Visit(e!, _blocks.Carried);
            return _other != null;
        };
        _blocks.LeftTo = () =>
        {
            if (_other is not { } to || to._blocks.Landing is not var (at, places)) return null;
            var moved = _blocks.Whole;
            return () => Given?.Invoke(moved, to, at, places);
        };
        _list = new ListBox
        {
            SelectionMode = SelectionMode.Multiple, Background = Brushes.Transparent, Padding = new Thickness(8, 5), Focusable = true, FocusAdorner = null,
            ItemTemplate = new FuncDataTemplate<Line>((l, _) => l == null ? null : LineView(l)),
            ItemContainerTheme = CardTheme
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _paint = new PaintSelect(_list, () => _list.Scroll as ScrollViewer, () => _list.GetRealizedContainers().Select(r => (_list.IndexFromContainer(r), r)), () => _lines.Count, SelectRows);
        // The points of a movement are only there to be seen.
        _list.ContainerPrepared += (_, e) =>
        {
            e.Container.IsEnabled = e.Index >= _lines.Count || _lines[e.Index].Point == 0;
        };
        _list.AddHandler(PointerPressedEvent, ListPressed, RoutingStrategies.Tunnel);
        _list.AddHandler(PointerMovedEvent, ListMoved, RoutingStrategies.Tunnel, true);
        _list.AddHandler(PointerReleasedEvent, ListReleased, RoutingStrategies.Tunnel, true);
        _list.PointerCaptureLost += (_, _) => EndDrag();
        _list.SelectionChanged += (_, _) =>
        {
            ShowRows();
            SelectionChanged?.Invoke();
        };
        _list.SizeChanged += (_, _) => { if (!InBlocks && LookNow() != _look) Dispatcher.UIThread.Post(() => { if (!InBlocks && LookNow() != _look) Show(Selected); }); };
        _list.LayoutUpdated += (_, _) =>
        {
            // Lines that were scrolled or put into sight do not know yet that they are selected.
            ShowRows();
            PlacePlus();
        };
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
        Avalonia.Automation.AutomationProperties.SetName(_plus, "Add a step here");
        ToolTip.SetTip(_plus, "Add a step here");
        MacroCard.Fill(_plus, Ui.Accent, Ui.Accent);
        _plus.Click += (_, _) => AddAsked?.Invoke(_plus, StepAt(_plusAt) is var at && at < Steps.Count ? Steps[at] : null);
        var table = new Panel { Background = Brushes.Transparent, Children = { _empty, _list, _dropLine, _paint.Box, _plus } };
        table.AddHandler(PointerMovedEvent, (_, e) => MouseAt(e.GetPosition(_list).Y), RoutingStrategies.Tunnel, true);
        table.PointerExited += (_, _) => MouseAt(double.NaN);
        _table = table;
        Child = new DockPanel { Children = { _head, new Panel { Children = { _table, _blocks } } } };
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

    /// <param name="active">New steps come to this list.</param>
    public void ShowPlace(bool many, bool active)
    {
        BorderThickness = new Thickness(many ? 2 : 0);
        BorderBrush = many && active ? Ui.Accent : Brushes.Transparent;
        _head.IsVisible = many;
        if (_nameBox is { IsFocused: false } box) box.Text = BranchName;
        bool never = false;
        if (Branch is { } b)
        {
            var from = Macro.Lists.Where(l => l.Steps != b.Steps).SelectMany(l => l.Steps.Index().Where(s => s.Item.Starts is { } name && MacroBlocks.SameLabel(name, b.Name)).Select(s => (l.Name, Line: s.Index + 1))).ToList();
            never = from.Count == 0;
            _starts.Text = never ? "no step starts this" : from is [var one] ? $"starts on line {one.Line} of {one.Name}" : $"starts on {from.Count} lines";
        }
        else _starts.Text = "starts with the macro";
        _starts.Foreground = never ? Ui.Warning : Ui.Muted;
        ToolTip.SetTip(_starts, Branch == null ? "The first list of the macro" : "A branch starts when the macro comes to the line Start branch that names it, or when the time of a step that names it runs out. Without such a line it does not play: add Start branch from the Macro menu.");
        if (_many == many) return;
        _many = many;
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

    /// <summary>The cards show by themselves what is selected, so their containers have no colors.</summary>
    static readonly Avalonia.Styling.ControlTheme CardTheme = new(typeof(ListBoxItem))
    {
        Setters =
        {
            new Avalonia.Styling.Setter(FocusAdornerProperty, null),
            new Avalonia.Styling.Setter(ListBoxItem.TemplateProperty, new FuncControlTemplate<ListBoxItem>((item, names) =>
            {
                var inside = new Avalonia.Controls.Presenters.ContentPresenter { Name = "PART_ContentPresenter", Background = Brushes.Transparent };
                inside[!Avalonia.Controls.Presenters.ContentPresenter.ContentProperty] = item[!ContentControl.ContentProperty];
                inside[!Avalonia.Controls.Presenters.ContentPresenter.ContentTemplateProperty] = item[!ContentControl.ContentTemplateProperty];
                inside.RegisterInNameScope(names);
                return inside;
            }))
        }
    };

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

    internal static readonly Geometry Up = Geometry.Parse("M4,16 L12,8 L20,16"), Down = Geometry.Parse("M4,8 L12,16 L20,8");

    /// <summary>The arrow that opens and closes a line. It points up when there is something to close.</summary>
    Control? Arrow(Line l)
    {
        if (l.Folded is not { } folded) return null;
        // Without the focus, so that the keys keep working on the list.
        var b = new Button
        {
            Content = new Icon(folded ? Down : Up, Ui.Muted, 15, 3.2), Padding = new Thickness(0), MinWidth = 0, MinHeight = 0, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Focusable = false, HorizontalAlignment = HorizontalAlignment.Center
        };
        string tip = folded ? "Expand" : "Collapse";
        Avalonia.Automation.AutomationProperties.SetName(b, $"{tip} step {l.Number + 1}");
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => Fold(l.Step, !folded);
        return b;
    }

    /// <summary>This is only about how the macro is shown, so there is nothing to undo.</summary>
    public void Fold(MacroStep step, bool folded)
    {
        if (InBlocks)
        {
            step.Folded = folded ? true : null;
            Show([Steps.IndexOf(step)]);
            Folded?.Invoke();
            return;
        }
        // What was selected inside a block that closes is let go. Otherwise Delete would take the whole block.
        var selected = SelectedRows.Select(i => _lines[i].Step).ToHashSet();
        step.Folded = folded == (step.Kind == StepKind.MousePath) ? null : folded;
        Show([]);
        SelectRows([.. _lines.Index().Where(l => selected.Contains(l.Item.Step)).Select(l => l.Index)]);
        Folded?.Invoke();
    }

    static Control PointView(Line l) => new TextBlock
    {
        Text = $"{l.Point}   Move the mouse to {l.At.X}, {l.At.Y}{(l.At.Ms > 0 ? $"   after {MacroText.Time(l.At.Ms)}" : "")}", Foreground = Ui.Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
        Margin = new Thickness(Math.Min(l.Depth, 8) * 24 + 62, 2, 0, 2)
    };

    Control LineView(Line l)
    {
        if (l.Point > 0) return PointView(l);
        string details = MacroText.Details(l.Step);
        if (l.Last > l.Number) details = $"{(details.Length > 0 ? details + ", " : "")}{l.Last - l.Number} {(l.Last - l.Number == 1 ? "step" : "steps")} hidden";
        var row = new StepRow(l.Step, l.Number + 1, l.Rails, _look, _many, Arrow(l), details, () => QuickTools(l), l.Off);
        return row;
    }

    /// <summary>What is done most often to a step, on its own line.</summary>
    Control QuickTools(Line l)
    {
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = _many ? 0 : 2 };
        void Add(string name, string shape, string tip, Action? act, bool on = true)
        {
            var b = ClipTools.Tool($"{name} step {l.Number + 1}", shape, tip, () => act?.Invoke());
            (b.Width, b.Height, b.MinHeight, b.Focusable, b.IsEnabled) = (_many ? 24 : 28, Math.Min(26, _look.Height - 2), 0, false, on);
            MacroCard.Fill(b, Brushes.Transparent, Ui.Chosen);
            b.Resources["ButtonBackgroundDisabled"] = Brushes.Transparent;
            tools.Children.Add(b);
        }
        Add("Play", ClipTools.Play, "Plays only this step once. An IF and a REPEAT are played with the steps inside them.", () => PlayAsked?.Invoke(), CanPlay(l.Step));
        Add("Edit", ClipTools.Edit, "Opens its settings (Enter or a double click)", () => EditAsked?.Invoke(), StepCatalog.HasSettings(l.Step));
        Add("Copy", ClipTools.Copy, "Keeps it for Paste (Ctrl+C)", () => CopyAsked?.Invoke());
        Add("Delete", ClipTools.Delete, "Takes it away (Delete)", () => DeleteAsked?.Invoke());
        return tools;
    }

    /// <summary>These do nothing without the steps around them.</summary>
    static bool CanPlay(MacroStep s) => s.Kind is not (StepKind.Else or StepKind.EndIf or StepKind.EndRepeat or StepKind.EndGroup or StepKind.LeaveRepeat or StepKind.Label or StepKind.GoToLabel or StepKind.StopMacro or StepKind.Comment or StepKind.CatchFailure or StepKind.WaitBranch or StepKind.StopBranch);

    void ShowRows()
    {
        bool one = _list.Selection.Count == 1;
        foreach (var c in _list.GetRealizedContainers())
        {
            if (c is not ListBoxItem { Presenter.Child: StepRow row } || _list.IndexFromContainer(c) is not (>= 0 and var i)) continue;
            bool selected = _list.Selection.IsSelected(i);
            row.Show(selected, selected && one, i == _marked ? RowMark.Next : i == _playing ? RowMark.Playing : RowMark.None);
        }
    }

    /// <summary>The size of the lines that fits the macro and the window.</summary>
    RowLook LookNow() => RowLook.Of(_rows(), _lines.Count(l => l.Point == 0), _list.Bounds.Height - 10);

    /// <summary>After the settings were changed.</summary>
    public void ShowSize() { if (!InBlocks && LookNow() != _look) Show(Selected); }

    // --- the plus between the lines ----------------------------------------------------

    void MouseAt(double y)
    {
        _mouseY = y;
        PlacePlus();
    }

    /// <summary>The plus stays where it is while its menu is open.</summary>
    public bool PlusOpen { set { _plusOpen = value; PlacePlus(); } }

    void PlacePlus()
    {
        if (_plusOpen) return;
        int at = -1;
        double y = 0;
        if (!InBlocks && _lines.Count > 0 && _pressed < 0 && !_paint.Active)
        {
            // Close to the edge of a line, and a little further when it is there already, so that the mouse can go to it.
            double best = Math.Min(8, _look.Height / 3);
            foreach (var row in _list.GetRealizedContainers())
            {
                int i = _list.IndexFromContainer(row);
                if (i < 0 || i >= _lines.Count || !row.IsVisible || row.TranslatePoint(default, _list) is not { } top) continue;
                // Nothing goes between the points of a movement.
                foreach (var (n, edge) in new[] { (i, top.Y), (i + 1, top.Y + row.Bounds.Height) })
                {
                    if (n < _lines.Count && _lines[n].Point > 0) continue;
                    double far = Math.Abs(_mouseY - edge) - (n == _plusAt ? 5 : 0);
                    // No mouse is near nothing.
                    if (!(far < best)) continue;
                    (best, at, y) = (far, n, edge);
                }
            }
            if (at < 0 && _look == RowLook.Large && SelectedRows is [var one] && _list.ContainerFromIndex(one) is { } chosen && chosen.TranslatePoint(default, _list) is { } its
                && (one + 1 >= _lines.Count || _lines[one + 1].Point == 0)) (at, y) = (one + 1, its.Y + chosen.Bounds.Height);
        }
        bool on = at >= 0 && y > -2 && y < _list.Bounds.Height + 2;
        _plusAt = on ? at : -1;
        if (_plus.IsVisible != on) _plus.IsVisible = on;
        var place = new Thickness(0, Math.Max(0, y - PlusSize / 2), 0, 0);
        if (on && Math.Abs(_plus.Margin.Top - place.Top) > 0.5) _plus.Margin = place;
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
        var off = MacroBlocks.Off(steps);
        // The color of the block that is open at each depth.
        var colors = new List<IBrush>();
        for (int i = 0; i < steps.Count; i++)
        {
            var s = steps[i];
            int end = MacroBlocks.EndOf(steps, partners, i);
            // A block without an end reaches to the end of the macro. Closing it would hide every step that is added.
            bool? folded = end > 0 || s.Kind == StepKind.MousePath ? s.IsFolded : null;
            int last = end > 0 && folded == true ? end : i;
            while (colors.Count <= depths[i]) colors.Add(Ui.Muted);
            lines.Add(new(i, s, depths[i], last, folded, Off: off[i]) { Rails = colors[..depths[i]] });
            if (end > 0 || s.IsCondition || s.Kind is StepKind.Repeat or StepKind.Else or StepKind.Group) colors[depths[i]] = StepCatalog.GroupOf(s).Brush;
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
        if (LookNow() is var look && look != _look)
        {
            _look = look;
            // The old panel would still count with the old height of the lines, and leave gaps.
            _list.ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel());
        }
        _marked = _markedStep < 0 ? -1 : RowOf(_markedStep);
        _playing = _playingStep < 0 ? -1 : RowOf(_playingStep);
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

    /// <summary>The line of the step that a debugged macro does next, and of the one that is played now. -1 is none.</summary>
    int _marked = -1, _playing = -1;
    int _markedStep = -1, _playingStep = -1;

    /// <param name="step">-1 for none.</param>
    public void Mark(int step)
    {
        int old = _marked;
        _markedStep = step;
        _blocks.Mark(InBlocks && step >= 0 ? step : null);
        _marked = InBlocks || step < 0 ? -1 : RowOf(step);
        if (_marked >= 0 && _marked != old) _list.ScrollIntoView(_marked);
        ShowRows();
    }

    /// <summary>The step that is played now glows.</summary>
    /// <param name="step">-1 for none.</param>
    public void Play(int step)
    {
        if (step == _playingStep) return;
        _playingStep = step;
        // The list follows, but not while the person looks at something in it.
        _blocks.Play(InBlocks && step >= 0 ? step : null, !_blocks.IsPointerOver);
        _playing = InBlocks || step < 0 ? -1 : RowOf(step);
        if (_playing >= 0 && !_list.IsPointerOver) _list.ScrollIntoView(_playing);
        ShowRows();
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
        Over(Beside?.Invoke(this, e));
        if (_other != null)
        {
            _dropAt = -1;
            _dropLine.IsVisible = false;
            _dragScroll.Stop();
            _other._dragY = e.GetPosition(_other._list).Y;
            _other._dragScroll.Start();
            _other.ShowDrop();
            e.Handled = true;
            return;
        }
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
        // What is dragged. A closed block goes as a whole.
        List<int> Held() => Selected is var all && all.Contains(_lines[from].Number) ? all : [.. Enumerable.Range(_lines[from].Number, _lines[from].Last - _lines[from].Number + 1)];
        if (from >= 0 && from < _lines.Count && _other is { _dropAt: >= 0 } other)
        {
            int before = other.StepAt(other._dropAt);
            EndDrag();
            e.Pointer.Capture(null);
            e.Handled = true;
            Given?.Invoke(Held(), other, before, null);
            return;
        }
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
        if (from >= _lines.Count) return;
        var moved = Held();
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
        Over(null);
    }

    /// <summary>Another list shows where the dragged steps would land, and the one before it stops showing that.</summary>
    void Over(StepsPane? other)
    {
        if (other == _other) return;
        var old = _other;
        _other = other;
        if (old == null) return;
        old._dropAt = -1;
        old._dropLine.IsVisible = false;
        old._dragScroll.Stop();
        old._blocks.Visit(null, []);
    }

    void ShowDrop()
    {
        double? line = null;
        // Steps from another list can come to an empty one.
        if (_lines.Count == 0) (_dropAt, line) = (0, 8);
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
