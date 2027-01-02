using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>
/// The macros of one folder, or of all, with the folders on the left. With a choice, a click takes a macro into use for a button; without one, it only marks it.
/// </summary>
public sealed class MacroFolderPage : UserControl
{
    /// <summary>How far the mouse moves before a press is a drag.</summary>
    const double Shake = 8;

    readonly AppModel _model;
    readonly string _home;
    readonly Func<Macro?>? _used;
    readonly HashSet<string> _checked = [];
    readonly CardPlayer _player;
    readonly TextBox _search = new() { Watermark = "Search all macros", MinWidth = 110 };
    readonly Border _side = new(), _order = new(), _tools = new() { MinHeight = 34 }, _inUse = new();
    readonly ScrollViewer _scroll = new();
    readonly Panel _area = new() { Background = Brushes.Transparent };
    /// <summary>What is dragged is drawn here, over everything.</summary>
    readonly Canvas _over = new() { IsHitTestVisible = false };
    readonly Border _ghost = new() { Background = Ui.Chosen, BorderBrush = Ui.Accent, BorderThickness = new(1.5), CornerRadius = new(8), Padding = new(12, 6), Opacity = 0.9, IsVisible = false };
    readonly Border _line = new() { Background = Ui.Accent, CornerRadius = new(1.5), IsVisible = false };
    readonly PaintSelect _paint;
    readonly DispatcherTimer _roll = new() { Interval = TimeSpan.FromMilliseconds(20) };
    readonly List<MacroCard> _cards = [];
    /// <summary>Cards that were made earlier, with what they show. One that would look the same is used again, because many take long to make.</summary>
    Dictionary<string, (string Shows, MacroCard Card)> _made = [];
    readonly List<(MacroFolder? Folder, Button Row)> _rows = [];
    /// <summary>The open folder, or null for all of them.</summary>
    string? _folder;
    string? _current;
    /// <summary>A macro that was just made and has to be in sight when the list is drawn.</summary>
    string? _reveal;

    /// <summary>The person wants to see or change this macro. True for one that was just made.</summary>
    public event Action<Macro, bool>? OpenRequested;
    /// <summary>A macro was taken into use, or none.</summary>
    public event Action<Macro?>? Used;
    readonly Button _bin = new() { Content = "Recycle bin", IsVisible = false };

    /// <param name="home">The folder that is open first.</param>
    /// <param name="used">Tells which macro is in use now. Null when nothing is being chosen.</param>
    public MacroFolderPage(AppModel model, string home, Func<Macro?>? used = null)
    {
        (_model, _home, _used, _player) = (model, home, used, new(model));
        _folder = home;

        var create = Ui.Button("Create", Create, "Makes a new macro in this folder");
        create.Classes.Add("accent");
        var examples = Ui.Button("Examples", () => _ = AddExample(), "Ready macros to begin from, such as an autoclick");
        var import = Ui.Button("Import", () => _ = Import(), "Adds the macros of an exported file or a backup. Only import files you trust, because macros can open programs and type.");
        // Where a macro is chosen for a button there is only what that needs.
        import.IsVisible = used == null;
        var tools = new DropDownButton { Content = "Tools", IsVisible = used == null };
        ToolTip.SetTip(tools, "Auto clicker, text abbreviations and the wheel menu");
        MenuItem Tool(string text, string about, Action open)
        {
            var i = new MenuItem { Header = text };
            ToolTip.SetTip(i, about);
            i.Click += (_, _) => open();
            return i;
        }
        tools.Flyout = new MenuFlyout
        {
            Items =
            {
                Tool("Auto clicker", "Clicks again and again without a macro", () => _model.OpenClicker(TopLevel.GetTopLevel(this) as Window)),
                Tool("Text abbreviations", "A few letters turn into a text or start a macro", () => _ = new AbbreviationsWindow(_model).Open(this)),
                Tool("Wheel menu", "A circle of eight macros at the mouse", () => _ = new WheelSettingsWindow(_model).Open(this))
            }
        };
        _bin.Click += async (_, _) =>
        {
            var w = new BinWindow(_model);
            await w.Open(_bin);
            if (w.Restored is { } back)
            {
                (_folder, _current, _reveal) = (back.Folder, back.Id, back.Id);
                _search.Text = "";
            }
            Load();
        };
        ToolTip.SetTip(_bin, $"Deleted macros can be taken back for {MacroStore.DaysInBin} days");
        AutomationProperties.SetName(_search, "Search macros");
        ToolTip.SetTip(_search, "Finds macros by their name in every folder");
        string last = "";
        _search.TextChanged += (_, _) =>
        {
            if (last == (last = _search.Text ?? "")) return;
            _checked.Clear();
            _scroll.Offset = default;
            Load();
        };
        _search.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || string.IsNullOrEmpty(_search.Text)) return;
            _search.Text = "";
            e.Handled = true;
        };
        var top = new Grid { ColumnDefinitions = new("Auto,Auto,Auto,Auto,Auto,*,Auto"), ColumnSpacing = 8 };
        Place(top, [create, examples, import, tools, _bin, _search, _order], Grid.SetColumn);

        // Drawing a box over the macros checks them, when it begins beside them. With Ctrl the earlier ones stay checked.
        _scroll.Padding = new(0, 0, 14, 0);
        _paint = new PaintSelect(_area, () => _scroll, () => _cards.Select((c, i) => (i, (Control)c)), () => _cards.Count,
            on => CheckOnly(on.Contains), true);
        _area.Children.AddRange([_scroll, _paint.Box]);

        var list = new Grid { RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 12 };
        Place(list, [top, _inUse, _area, _tools], Grid.SetRow);
        var page = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 14 };
        Place(page, [_side, list], Grid.SetColumn);
        _over.Children.AddRange([_line, _ghost]);
        Content = new Panel { Background = Brushes.Transparent, Children = { page, _over } };

        AddHandler(PointerPressedEvent, Pressed, RoutingStrategies.Tunnel, true);
        AddHandler(PointerMovedEvent, Moved, RoutingStrategies.Tunnel, true);
        AddHandler(PointerReleasedEvent, Released, RoutingStrategies.Tunnel, true);
        PointerCaptureLost += (_, _) => EndDrag();
        _area.PointerCaptureLost += (_, _) => _paint.End();
        _roll.Tick += (_, _) => Roll();

        AttachedToVisualTree += (_, _) =>
        {
            model.Changed += Load;
            model.MacrosRunningChanged += LookLater;
            model.Recorder.StateChanged += _player.Look;
            Load();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            model.Changed -= Load;
            model.MacrosRunningChanged -= LookLater;
            model.Recorder.StateChanged -= _player.Look;
            _paint.End();
            EndDrag();
            _player.Look();
        };
        Load();

        static void Place(Grid grid, Control[] parts, Action<Control, int> put)
        {
            foreach (var (i, c) in parts.Index())
            {
                put(c, i);
                grid.Children.Add(c);
            }
        }
    }

    Config Config => _model.Config;
    string Sought => (_search.Text ?? "").Trim();
    /// <summary>A search goes through every folder.</summary>
    List<Macro> Shown => Sought is { Length: > 0 } text ? [.. Config.MacrosOf(null).Where(m => m.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase))] : [.. Config.MacrosOf(_folder)];
    /// <summary>The checked macros, or the marked one when none is checked.</summary>
    List<Macro> Chosen => Shown.Where(m => _checked.Contains(m.Id)).ToList() is { Count: > 0 } many ? many : [.. Shown.Where(m => m.Id == _current)];

    public void Mark(Macro m)
    {
        _current = m.Id;
        if (_folder != null) _folder = m.Folder ?? _folder;
        Load();
    }

    public void Load()
    {
        // What is dragged must not go from under the mouse.
        if (_dragged.Count > 0)
        {
            _late = true;
            return;
        }
        if (_folder != null && Config.Folders.All(f => f.Id != _folder)) _folder = Config.Folders.Any(f => f.Id == _home) ? _home : Config.General;
        var shown = Shown;
        _checked.IntersectWith(shown.Select(m => m.Id));
        if (_used != null) _current = _used()?.Id;
        else if (shown.All(m => m.Id != _current)) _current = null;
        _paint.End();
        ShowFolders();
        ShowOrder();
        ShowMacros(shown);
        ShowInUse();
        int dropped = _used != null ? 0 : _model.Kept.DroppedCount();
        (_bin.IsVisible, _bin.Content) = (dropped > 0, $"Recycle bin ({dropped})");
        ShowTools();
    }

    // --- the folders --------------------------------------------------------------------

    void ShowFolders()
    {
        _rows.Clear();
        var list = new StackPanel { Spacing = 4 };
        void Add(MacroFolder? f, string hex, Geometry icon, string name, int count, Panel into)
        {
            bool open = f?.Id == _folder && Sought.Length == 0;
            var tile = new FolderTile(hex, icon, 30);
            var text = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontWeight = open ? FontWeight.SemiBold : FontWeight.Normal };
            var number = new TextBlock { Text = $"{count}", Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center };
            var inside = new Grid { ColumnDefinitions = new("Auto,*,Auto,Auto"), ColumnSpacing = 10, Children = { tile, text, number } };
            Grid.SetColumn(text, 1);
            Grid.SetColumn(number, 2);
            var row = new Button
            {
                Content = inside, Padding = new(8, 5), CornerRadius = new(8), BorderThickness = new(1.5), BorderBrush = open ? FolderLooks.Tone(hex) : Brushes.Transparent, Background = open ? Ui.Panel : Brushes.Transparent,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetName(row, $"Folder {name}");
            ToolTip.SetTip(row, $"{name}: {(count == 1 ? "1 macro" : $"{count} macros")}");
            row.Click += (_, _) => Open(f?.Id);
            if (f != null)
            {
                row.ContextRequested += (_, e) =>
                {
                    e.Handled = true;
                    FolderMenu(f, tile, row).ShowAt(row, e.TryGetPosition(row, out Point _));
                };
                if (open)
                {
                    var more = new Button { Content = "⋯", Padding = new(6, 0), MinHeight = 0, CornerRadius = new(6) };
                    AutomationProperties.SetName(more, "Change the folder");
                    ToolTip.SetTip(more, "Name, color and icon of the folder, and deleting it. The right mouse button opens the same menu.");
                    more.Click += (_, e) =>
                    {
                        e.Handled = true;
                        FolderMenu(f, tile, row).ShowAt(more);
                    };
                    Grid.SetColumn(more, 3);
                    inside.Children.Add(more);
                }
            }
            _rows.Add((f, row));
            into.Children.Add(row);
        }
        Add(null, "#A9B2BD", FolderLooks.All, "All macros", Config.Macros.Count, list);
        var counts = Config.Macros.CountBy(m => m.Folder ?? "").ToDictionary();
        void AddFolder(MacroFolder f, Panel into)
        {
            var (hex, icon) = FolderLooks.Of(f);
            Add(f, hex, FolderLooks.Icons[icon], f.Name, counts.GetValueOrDefault(f.Id), into);
        }
        foreach (var f in Config.Folders.Where(f => counts.ContainsKey(f.Id))) AddFolder(f, list);
        ShowEmpty([.. Config.Folders.Where(f => !counts.ContainsKey(f.Id))], list, AddFolder);
        var add = new Button { Content = "New folder", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        add.Click += (_, _) => Ui.AskName(add, "", name =>
        {
            string color = FolderLooks.Free(Config.Folders);
            var f = Config.AddFolder(name);
            (f.Color, _folder) = (color, f.Id);
            _model.Touch();
        });
        DockPanel.SetDock(add, Dock.Bottom);
        var offset = (_side.Child as DockPanel)?.Children.OfType<ScrollViewer>().First().Offset ?? default;
        var scroll = new ScrollViewer { Content = list, Margin = new(0, 0, 0, 8) };
        _side.Width = _used == null ? 220 : 190;
        _side.Child = new DockPanel { Children = { add, scroll } };
        if (offset != default) Dispatcher.UIThread.Post(() => scroll.Offset = offset, DispatcherPriority.Loaded);
    }

    /// <summary>Opens the line of the empty folders while a macro is dragged over it, and its place. Null without such folders.</summary>
    (Button Line, Action Open)? _empty;

    /// <summary>The folders without macros are behind one line, which the person opens and closes.</summary>
    void ShowEmpty(List<MacroFolder> folders, StackPanel list, Action<MacroFolder, Panel> add)
    {
        _empty = null;
        if (folders.Count == 0) return;
        var inside = new StackPanel { Spacing = 4 };
        foreach (var f in folders) add(f, inside);
        var arrow = new ContentControl { VerticalAlignment = VerticalAlignment.Center, Width = 30, HorizontalContentAlignment = HorizontalAlignment.Center };
        var content = new Grid
        {
            ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 10,
            Children = { arrow, new TextBlock { Text = "Empty folders", Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = $"{folders.Count}", Margin = new(0, 0, 10, 0), Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center } }
        };
        foreach (var (i, part) in content.Children.Index()) Grid.SetColumn(part, i);
        var line = new Button
        {
            Content = content, Padding = new(8, 5), MinHeight = 34, CornerRadius = new(8), BorderThickness = new(1.5), BorderBrush = Brushes.Transparent, Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        void Show(bool on)
        {
            arrow.Content = new MacroEditor.Icon(on ? StepsPane.Up : StepsPane.Down, Ui.Muted, 15, 3.2);
            AutomationProperties.SetName(line, on ? "Collapse empty folders" : "Expand empty folders");
            ToolTip.SetTip(line, on ? "Collapse" : "Expand");
            foreach (var (f, row) in _rows)
                // The open folder is never out of sight.
                if (inside.Children.Contains(row)) row.IsVisible = on || f?.Id == _folder && Sought.Length == 0;
            inside.IsVisible = inside.Children.Any(c => c.IsVisible);
        }
        Show(Config.ShowEmptyFolders);
        line.Click += (_, _) =>
        {
            Config.ShowEmptyFolders = !Config.ShowEmptyFolders;
            Show(Config.ShowEmptyFolders);
            _model.SaveSoon();
        };
        _empty = (line, () => Show(true));
        list.Children.Add(line);
        list.Children.Add(inside);
    }

    void Open(string? folder)
    {
        bool same = folder == _folder && Sought.Length == 0;
        _folder = folder;
        if (same) return;
        _checked.Clear();
        _scroll.Offset = default;
        if (Sought.Length > 0) _search.Text = "";
        else Load();
    }

    MenuFlyout FolderMenu(MacroFolder f, FolderTile tile, Control from)
    {
        var menu = new MenuFlyout();
        void Item(string text, Action act, bool enabled = true)
        {
            var item = new MenuItem { Header = text, IsEnabled = enabled };
            item.Click += (_, _) => Dispatcher.UIThread.Post(act);
            menu.Items.Add(item);
        }
        Item("Rename folder", () => Ui.AskName(from, f.Name, name => { if (name != f.Name) f.Name = Config.FreeFolderName(name); _model.Touch(); }));
        Item("Color and icon", () => AskLooks(f, tile, from));
        Item("Delete folder", () =>
        {
            int n = Config.Macros.Count(m => m.Folder == f.Id);
            Ui.Confirm(from, n == 0 ? $"Delete the empty folder \"{f.Name}\"?" : $"Delete the folder \"{f.Name}\"? Its macros move to General.", "Delete folder", () =>
            {
                Config.DeleteFolder(f);
                if (_folder == f.Id) _folder = Config.General;
                _model.Touch();
            });
        }, f.Id != Config.General);
        return menu;
    }

    /// <summary>The folder shows each choice at once.</summary>
    void AskLooks(MacroFolder f, FolderTile tile, Control from)
    {
        WrapPanel colors = new() { ItemSpacing = 6, LineSpacing = 6, Width = 250 }, icons = new() { ItemSpacing = 6, LineSpacing = 6, Width = 250 };
        void Show()
        {
            var (hex, icon) = FolderLooks.Of(f);
            tile.Show(hex, FolderLooks.Icons[icon]);
            colors.Children.Clear();
            icons.Children.Clear();
            Button Pick(string name, Control what, bool on, Action act)
            {
                var b = new Button { Content = what, Width = 44, Height = 36, Padding = new(0), CornerRadius = new(8), BorderThickness = new(2), BorderBrush = on ? Ui.Accent : Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(b, name);
                ToolTip.SetTip(b, name);
                b.Click += (_, _) => { act(); Show(); };
                return b;
            }
            foreach (var (name, c) in FolderLooks.Colors) colors.Children.Add(Pick(name, new Border { Width = 22, Height = 22, CornerRadius = new(11), Background = FolderLooks.Tone(c) }, c == hex, () => f.Color = c));
            foreach (var (name, shape) in FolderLooks.Icons) icons.Children.Add(Pick(name, new MacroEditor.Icon(shape, FolderLooks.Tone(hex), 20), name == icon, () => f.Icon = name));
        }
        Show();
        var fly = new Flyout { Content = Ui.Column(Ui.Field("Color", colors), Ui.Field("Icon", icons)), Placement = PlacementMode.RightEdgeAlignedTop };
        // The folders are drawn again after the change, so it waits until the box is closed.
        fly.Closed += (_, _) => _model.Touch();
        fly.ShowAt(from);
    }

    // --- the order and the look ----------------------------------------------------------

    void ShowOrder()
    {
        var sort = Ui.Choice([("Newest first", MacroSort.Newest), ("Oldest first", MacroSort.Oldest), ("Name A to Z", MacroSort.Name), ("Name Z to A", MacroSort.NameBack), ("My own order", MacroSort.Own)], Config.MacroSort, v =>
        {
            // It begins from what is seen now. Later the same order comes back.
            if (v == MacroSort.Own && Config.MacroOrder.Count == 0) Config.PlaceMacros([], null);
            Config.MacroSort = v;
            // From the top, because the macros that were in sight are somewhere else now.
            _scroll.Offset = default;
            _model.Touch();
        });
        ToolTip.SetTip(sort, "The order of the macros in every folder. Favourites are always first. Drag a macro to put it where you like.");
        AutomationProperties.SetName(sort, "Sort macros");
        _order.Child = Ui.Row(sort, ViewButtons(Config.MacroRows, rows =>
        {
            Config.MacroRows = rows;
            _model.Touch();
        }));
    }

    /// <summary>Two buttons that choose between cards and rows.</summary>
    /// <param name="now">Whether rows are shown now.</param>
    internal static StackPanel ViewButtons(bool now, Action<bool> choose)
    {
        Button Look(string name, string shape, bool rows)
        {
            bool on = now == rows;
            var b = new Button { Content = new MacroEditor.Icon(Geometry.Parse(shape), on ? Ui.Accent : Ui.Muted, 18), Padding = new(8, 6), Background = on ? Ui.Chosen : null };
            AutomationProperties.SetName(b, name);
            ToolTip.SetTip(b, name);
            b.Click += (_, _) => { if (!on) choose(rows); };
            return b;
        }
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { Look("Show as cards", "M4,4 h6 v6 h-6 Z M14,4 h6 v6 h-6 Z M4,14 h6 v6 h-6 Z M14,14 h6 v6 h-6 Z", false), Look("Show as rows", "M4,6 h16 M4,12 h16 M4,18 h16", true) } };
    }

    // --- the macros ----------------------------------------------------------------------

    void ShowMacros(List<Macro> shown)
    {
        _cards.Clear();
        bool rows = Config.MacroRows;
        var users = Users();
        MacroCard? reveal = null;
        var made = new Dictionary<string, (string, MacroCard)>();
        _many = true;
        foreach (var m in shown)
        {
            string? folder = _folder == null || Sought.Length > 0 ? Config.Folders.FirstOrDefault(f => f.Id == m.Folder)?.Name : null;
            var time = MacroTime.Of(m, Config.FindMacro);
            var starts = Triggers(m, users);
            string shows = string.Join('\n', [m.Name, folder ?? "", $"{rows} {m.Starred} {time} {m.AllSteps.Count()} {m.Edited?.Ticks} {(m.Edited is { } at ? RecentList.Ago(at, DateTime.UtcNow) : "")}", .. starts.Select(s => $"{s.Hex} {s.Off} {s.Text} {s.Tip}")]);
            bool again = _made.TryGetValue(m.Id, out var old) && old.Shows == shows && old.Card.Macro == m;
            var card = again ? old.Card : NewCard(m, folder, time, starts, rows);
            made[m.Id] = (shows, card);
            (card.Chosen, card.Opacity) = (m.Id == _current, 1);
            card.Check.IsChecked = _checked.Contains(m.Id);
            card.Checks = _checked.Count > 0;
            card.ShowRunning(_player.Runs(m));
            if (m.Id == _reveal) reveal = card;
            _cards.Add(card);
        }
        (_made, _many) = (made, false);
        _reveal = null;
        var before = _scroll.Content as Panel;
        // Most changes leave the macros where they are. Cards that stay in the window need no new styles and sizes, which is most of the work.
        bool keep = shown.Count > 0 && before == _list && _list != null && _list is CardGrid != rows;
        if (keep && before!.Children.SequenceEqual(_cards) && reveal == null) return;
        var offset = _scroll.Offset;
        if (keep) Arrange(before!.Children);
        else
        {
            before?.Children.Clear();
            _scroll.Content = shown.Count == 0 ? Nothing() : _list = NewList(rows);
        }
        EventHandler? restore = null;
        restore = (_, _) =>
        {
            _scroll.LayoutUpdated -= restore;
            _scroll.Offset = offset;
            reveal?.BringIntoView();
        };
        _scroll.LayoutUpdated += restore;
    }

    /// <summary>What holds the cards now.</summary>
    Panel? _list;

    Panel NewList(bool rows)
    {
        // Room for the glow of a macro that runs, and for its color not to touch the edge.
        Panel list = rows ? new StackPanel { Spacing = 6, Margin = new(6) } : new CardGrid(250) { Margin = new(6) };
        list.Children.AddRange(_cards);
        return list;
    }

    /// <summary>Only the cards that are new or in another place are touched.</summary>
    void Arrange(Controls now)
    {
        var stay = _cards.ToHashSet<Control>();
        for (int i = now.Count - 1; i >= 0; i--) if (!stay.Contains(now[i])) now.RemoveAt(i);
        for (int i = 0; i < _cards.Count; i++)
        {
            if (i < now.Count && now[i] == _cards[i]) continue;
            int at = now.IndexOf(_cards[i]);
            if (at >= 0) now.Move(at, i);
            else now.Insert(i, _cards[i]);
        }
    }

    Panel Nothing() => new StackPanel { Children = { Ui.Hint(Sought.Length > 0 ? $"No macro has \"{Sought}\" in its name." : Config.Macros.Count == 0 ? "No macros yet. Press Create to make the first one, or Examples to begin from a ready one." : "This folder is empty. Press Create to make a macro in it, or drag one here from another folder.") }, Margin = new(6) };

    MacroCard NewCard(Macro m, string? folder, MacroTime time, List<StartBadge> starts, bool rows)
    {
        var card = new MacroCard(m, folder, time, starts, rows);
        card.Check.IsCheckedChanged += (_, _) =>
        {
            if (card.Check.IsChecked == true) _checked.Add(m.Id);
            else _checked.Remove(m.Id);
            if (!_many) ShowChecked();
        };
        card.PlayPressed += () => _player.Toggle(m, TopLevel.GetTopLevel(this) as Window);
        card.StarPressed += () => Star([m], m.Starred != true);
        card.Click += (_, _) =>
        {
            // With Ctrl more macros are taken along, as with files in Windows.
            if (_control)
            {
                card.Check.IsChecked = card.Check.IsChecked != true;
                return;
            }
            if (_current == m.Id) return;
            Choose(m);
            if (_used != null) Used?.Invoke(m);
        };
        card.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.ClickCount != 2 || !e.GetCurrentPoint(card).Properties.IsLeftButtonPressed || CardAt(e.Source) != card) return;
            e.Handled = true;
            OpenRequested?.Invoke(m, false);
        }, RoutingStrategies.Tunnel);
        card.ContextRequested += (_, e) =>
        {
            e.Handled = true;
            // As with files in Windows: on a checked macro the menu is for all the checked ones, on another for that one alone.
            if (!_checked.Contains(m.Id))
            {
                Uncheck();
                if (_used == null) Choose(m);
            }
            List<Macro> macros = _checked.Count > 0 ? Chosen : [m];
            MenuOf(macros, card.Title, CheckAll).ShowAt(card, e.TryGetPosition(card, out Point _));
        };
        return card;
    }

    void Choose(Macro m)
    {
        _current = m.Id;
        foreach (var c in _cards) c.Chosen = c.Macro.Id == _current;
        ShowTools();
    }

    /// <summary>Many boxes change at once, and what follows from them is shown after the last one.</summary>
    bool _many;

    void CheckAll() => CheckOnly(_ => true);
    void Uncheck() => CheckOnly(_ => false);

    void CheckOnly(Func<int, bool> which)
    {
        _many = true;
        foreach (var (i, c) in _cards.Index()) c.Check.IsChecked = which(i);
        _many = false;
        ShowChecked();
    }

    void ShowChecked()
    {
        foreach (var c in _cards) c.Checks = _checked.Count > 0;
        ShowTools();
    }

    void Star(List<Macro> macros, bool on)
    {
        foreach (var m in macros) m.Starred = on ? true : null;
        _model.Touch();
    }

    void LookLater() => Dispatcher.UIThread.Post(() =>
    {
        var running = _model.Running.Select(r => r.Id).ToHashSet();
        foreach (var c in _cards) c.ShowRunning(running.Contains(c.Macro.Id));
        _player.Look();
    });

    /// <summary>What starts the macro: its shortcut, its events, buttons of devices, words and sounds, and the start of Windows.</summary>
    List<StartBadge> Triggers(Macro m, ILookup<string, (string Device, string Button, string Title, string Profile)> users)
    {
        var all = new List<StartBadge>();
        bool here = _used == null;
        if (m.HotKey is { } hot)
            all.Add(new("#3D9BE9", FolderLooks.Icons["Keyboard"], MacroText.Keys(hot.Keys), $"{MacroText.Keys(hot.Keys)} plays this macro in any program.{(here ? " Press to change or remove it." : "")}", Name: $"Shortcut for {m.Name}", Act: here ? c => AskShortcut(m, c) : null));
        if (_model.Events != null && m.Events is { } events)
        {
            bool any = events.Any(e => e.On);
            string told = string.Join("\n", events.Select(e => $"When {MacroText.Event(e)}{(e.On ? "" : " (off)")}"));
            all.Add(new("#F59E42", FolderLooks.Icons["Lightning"], events is [var one] ? any ? MacroText.Event(one) : "Event off" : any ? $"{events.Count(e => e.On)} events" : "Events off", told, !any, $"Events for {m.Name}", here ? c => AskEvents(m, c) : null));
        }
        string Told(IEnumerable<(string Device, string Button, string Title, string Profile)> who) =>
            string.Join("\n", who.GroupBy(u => (u.Device, u.Button)).Select(g => $"{char.ToUpperInvariant(g.First().Title[0])}{g.First().Title[1..]} plays this macro in the profile {string.Join(", ", g.Select(u => u.Profile).Distinct())}"));
        // All words and all sounds have one badge with the name of their app, and its tip tells which they are.
        foreach (var g in users[m.Id].GroupBy(u => DeviceIds.KindOf(u.Device) is DeviceIds.Voice or DeviceIds.Sound ? (DeviceIds.KindOf(u.Device), "") : (u.Device, u.Button)))
        {
            var (hex, icon) = FolderLooks.Of(new() { Id = g.Key.Item1 });
            // Where a macro is chosen for a button, a click on its card chooses it.
            var first = g.First();
            Action<Control>? open = here ? _ => _model.AskButton(first.Device, first.Button) : null;
            string Opens(string what) => here ? $"\nPress to go to {what}." : "";
            all.Add(g.Key.Item1 switch
            {
                DeviceIds.Voice => new(hex, FolderLooks.Icons[icon], "VoiceMacro", Told(g) + Opens("VoiceMacro"), Name: $"VoiceMacro of {m.Name}", Act: open),
                DeviceIds.Sound => new(hex, FolderLooks.Icons[icon], "SoundMacro", Told(g) + Opens("SoundMacro"), Name: $"SoundMacro of {m.Name}", Act: open),
                _ => new("#B48CF2", FolderLooks.Icons[icon == "Folder" ? "Pads" : icon], g.First().Title, Told(g) + Opens("this button"), Name: $"{g.First().Title} of {m.Name}", Act: open)
            });
        }
        if (Config.StartMacro == m.Id) all.Add(new("#3CCB7F", FolderLooks.Icons["Home"], "Windows start", "Plays when Windows starts"));
        return all;
    }

    void AskShortcut(Macro m, Control from) => _ = new MacroShortcutWindow(_model, m).Open(from);
    void AskEvents(Macro m, Control from) => _ = new MacroEventsWindow(_model, m).Open(from);

    // --- what can be done to the chosen macros -------------------------------------------

    void ShowInUse()
    {
        if (_used == null) return;
        var now = _used();
        var none = Ui.Button("Use none", () => Used?.Invoke(null));
        none.IsEnabled = now != null;
        _inUse.Child = Ui.Row(new TextBlock { Text = now == null ? "No macro is in use. Click one to use it." : $"In use: {now.Name}", FontWeight = FontWeight.SemiBold }, none);
    }

    /// <summary>The buttons are there only when there is something to use them on.</summary>
    void ShowTools()
    {
        var chosen = Chosen;
        if (chosen.Count == 0)
        {
            var hint = Ui.Hint(_cards.Count == 0 ? "" : "Click a macro to see what can be done to it, or double-click it to edit.");
            hint.VerticalAlignment = VerticalAlignment.Center;
            _tools.Child = hint;
            return;
        }
        bool one = chosen.Count == 1;
        var first = chosen[0];
        var all = new CheckBox { MinWidth = 0, IsChecked = _checked.Count == 0 ? false : _checked.Count == _cards.Count ? true : null };
        ToolTip.SetTip(all, "Checks every macro that is shown, or none");
        AutomationProperties.SetName(all, "Check all macros");
        all.Click += (_, _) => { if (_checked.Count == _cards.Count) Uncheck(); else CheckAll(); };
        var tools = Ui.Wrap(all);
        if (_checked.Count > 0) tools.Children.Add(new TextBlock { Text = $"{_checked.Count} checked", FontWeight = FontWeight.SemiBold, Margin = new(0, 0, 6, 0) });
        if (one)
        {
            var rename = new Button { Content = "Rename" };
            rename.Click += (_, _) => Ui.AskName(rename, first.Name, name => Rename(first, name));
            tools.Children.AddRange([Ui.Button("Edit", () => OpenRequested?.Invoke(first, false), "Opens the macro for editing. A double click does the same."), rename]);
            if (_used == null)
            {
                var keys = new Button { Content = "Shortcut" };
                ToolTip.SetTip(keys, "Keys that play this macro in any program");
                keys.Click += (_, _) => AskShortcut(first, keys);
                tools.Children.Add(keys);
                if (_model.Events != null)
                {
                    var events = new Button { Content = "Events" };
                    ToolTip.SetTip(events, "What starts this macro by itself, such as a program that opens or a device that is connected");
                    events.Click += (_, _) => AskEvents(first, events);
                    tools.Children.Add(events);
                }
            }
        }
        var move = new Button { Content = "Move to", IsEnabled = FoldersFor(chosen).Any() };
        move.Click += (_, _) =>
        {
            var menu = new MenuFlyout();
            foreach (var item in MoveItems(Chosen)) menu.Items.Add(item);
            menu.ShowAt(move);
        };
        tools.Children.AddRange([Ui.Button("Duplicate", () => Duplicate(Chosen), "Makes a copy of the macro in the same folder, without its shortcut and events"), move]);
        if (_used == null) tools.Children.Add(Ui.Button("Export", () => _ = Export(Chosen), "Saves the chosen macros to a file, for another computer or a friend"));
        var delete = new Button { Content = "Delete" };
        delete.Click += (_, _) => ConfirmDelete(delete, Chosen);
        tools.Children.Add(delete);
        foreach (var c in tools.Children) c.VerticalAlignment = VerticalAlignment.Center;
        _tools.Child = tools;
    }

    void Rename(Macro m, string name)
    {
        if (m.Name == name) return;
        m.Name = name;
        _model.Edited(m);
    }

    // --- dragging ------------------------------------------------------------------------

    MacroCard? _pressed;
    List<Macro> _dragged = [];
    Point _from, _at;
    bool _late, _control, _beside;
    /// <summary>The folder that the macros would go to.</summary>
    MacroFolder? _into;
    /// <summary>The place among the macros that they would go to.</summary>
    (bool Here, Macro? Before, Macro? Last) _spot;

    /// <summary>The card under the mouse, when it is not on a button or a box of the card.</summary>
    static MacroCard? CardAt(object? source)
    {
        for (var v = source as Visual; v != null; v = v.GetVisualParent())
        {
            if (v is MacroCard card) return card;
            if (v is Button or CheckBox) return null;
        }
        return null;
    }

    void Pressed(object? sender, PointerPressedEventArgs e)
    {
        EndDrag();
        _paint.End();
        _beside = false;
        _control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (e.Pointer.Type == PointerType.Touch || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _from = e.GetPosition(_over);
        _pressed = CardAt(e.Source);
        if (_pressed != null || e.Source is not Visual v || v != _area && !_area.IsVisualAncestorOf(v) || v.FindAncestorOfType<Button>(true) != null || PaintSelect.IsScrollBar(v)) return;
        _beside = true;
        _paint.Begin(e, _control ? [.. Enumerable.Range(0, _cards.Count).Where(i => _cards[i].Check.IsChecked == true)] : []);
    }

    void Moved(object? sender, PointerEventArgs e)
    {
        if (_beside)
        {
            if (_paint.Move(e)) e.Handled = true;
            return;
        }
        if (_pressed is not { } card) return;
        // Let go of somewhere that did not tell.
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            EndDrag();
            return;
        }
        _at = e.GetPosition(_over);
        if (_dragged.Count == 0)
        {
            if (Point.Distance(_at, _from) <= Shake) return;
            _dragged = _checked.Contains(card.Macro.Id) ? Chosen : [card.Macro];
            // The card lets go, so that it is not clicked.
            e.Pointer.Capture(this);
            foreach (var c in _cards.Where(c => _dragged.Contains(c.Macro))) c.Opacity = 0.4;
            _ghost.Child = new TextBlock { Text = _dragged is [var one] ? one.Name : $"{_dragged.Count} macros", FontWeight = FontWeight.SemiBold };
            _roll.Start();
        }
        Aim();
        e.Handled = true;
    }

    void Released(object? sender, PointerReleasedEventArgs e)
    {
        if (_beside)
        {
            _beside = false;
            if (_paint.End())
            {
                e.Pointer.Capture(null);
                e.Handled = true;
            }
            // A click beside the macros lets go of them.
            else if (!_control && _used == null)
            {
                _current = null;
                Uncheck();
                foreach (var c in _cards) c.Chosen = false;
                ShowTools();
            }
            return;
        }
        var (macros, into, spot) = (_dragged, _into, _spot);
        if (macros.Count == 0)
        {
            _pressed = null;
            return;
        }
        // Here before the pointer is let go, because that ends the drag.
        EndDrag();
        e.Pointer.Capture(null);
        e.Handled = true;
        if (into != null) MoveTo(macros, into);
        else if (spot.Here)
        {
            Config.PlaceMacros(macros, spot.Before, spot.Last);
            _model.Touch();
        }
    }

    void EndDrag()
    {
        bool was = _dragged.Count > 0;
        (_pressed, _dragged, _into, _spot) = (null, [], null, default);
        _roll.Stop();
        (_ghost.IsVisible, _line.IsVisible) = (false, false);
        foreach (var (_, row) in _rows) row.ClearValue(OpacityProperty);
        if (!was) return;
        foreach (var c in _cards) c.Opacity = 1;
        Light(null);
        if (!_late) return;
        _late = false;
        Load();
    }

    void Light(MacroFolder? to)
    {
        foreach (var (f, row) in _rows) row.Background = f != null && f == to ? Ui.Chosen : f?.Id == _folder && Sought.Length == 0 ? Ui.Panel : Brushes.Transparent;
    }

    /// <summary>Finds the folder or the place between the macros that is under the mouse.</summary>
    void Aim()
    {
        Canvas.SetLeft(_ghost, _at.X + 14);
        Canvas.SetTop(_ghost, _at.Y + 10);
        _ghost.IsVisible = true;
        (_into, _spot, _line.IsVisible) = (null, default, false);
        Rect Of(Visual v) => v.TranslatePoint(default, _over) is { } p ? new(p, v.Bounds.Size) : default;
        if (Of(_side).Contains(_at))
        {
            // A macro can be dropped in an empty folder too.
            if (_empty is var (line, open) && Of(line).Contains(_at)) open();
            _into = _rows.FirstOrDefault(r => r.Folder != null && r.Row.IsEffectivelyVisible && Of(r.Row).Contains(_at) && _dragged.Any(m => m.Folder != r.Folder.Id)).Folder;
            Light(_into);
            return;
        }
        Light(null);
        var area = Of(_area);
        if (!area.Contains(_at) || _cards.Count < 2) return;
        var places = _cards.Select(c => (Card: c, At: Of(c))).ToList();
        bool rows = Config.MacroRows;
        int at;
        if (rows) at = places.FindIndex(p => p.At.Center.Y > _at.Y);
        else
        {
            double y = places.MinBy(p => Math.Abs(p.At.Center.Y - _at.Y)).At.Y;
            at = places.FindIndex(p => p.At.Y == y && p.At.Center.X > _at.X);
            if (at < 0) at = places.FindLastIndex(p => p.At.Y == y) + 1;
            if (at == places.Count) at = -1;
        }
        // The line is beside the card that the mouse is nearest to.
        bool end = at < 0 || !rows && places[at].At.Y > _at.Y && at > 0 && places[at - 1].At.Y <= _at.Y && places[at - 1].At.Y != places[at].At.Y && places[at - 1].At.Bottom > _at.Y;
        var near = places[at < 0 ? ^1 : end ? at - 1 : at].At;
        (double x, double top, _line.Width, _line.Height) = rows ? (near.X, end ? near.Bottom + 1.5 : near.Y - 4.5, near.Width, 3.0) : (end ? near.Right + 4.5 : near.X - 7.5, near.Y, 3.0, near.Height);
        Canvas.SetLeft(_line, x);
        Canvas.SetTop(_line, top);
        _line.IsVisible = top >= area.Y - 4 && top < area.Bottom;
        // The next one that stays where it is.
        var before = at < 0 ? null : _cards.Skip(at).Select(c => c.Macro).FirstOrDefault(m => !_dragged.Contains(m));
        var last = _cards.Take(at < 0 ? _cards.Count : at).Select(c => c.Macro).LastOrDefault(m => !_dragged.Contains(m));
        // Back in its own place nothing changes, so the order that is in use stays.
        var now = _cards.Select(c => c.Macro).ToList();
        var next = now.Except(_dragged).ToList();
        next.InsertRange(before == null ? next.Count : next.IndexOf(before), now.Where(_dragged.Contains));
        _spot = (!next.SequenceEqual(now), before, last);
    }

    /// <summary>A long list moves along at its edges.</summary>
    void Roll()
    {
        if (_dragged.Count == 0 || _area.TranslatePoint(default, _over) is not { } top) return;
        double y = _at.Y - top.Y, x = _at.X - top.X, height = _area.Bounds.Height;
        if (x < 0 || x > _area.Bounds.Width || y < -Edge || y > height + Edge) return;
        double by = y < Edge ? y - Edge : Math.Max(0, y - (height - Edge));
        double to = Math.Clamp(_scroll.Offset.Y + Math.Clamp(by / 3, -14, 14), 0, Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height));
        if (to == _scroll.Offset.Y) return;
        _scroll.Offset = _scroll.Offset.WithY(to);
        Aim();
    }
    const double Edge = 30;

    void MoveTo(List<Macro> macros, MacroFolder f)
    {
        foreach (var m in macros) m.Folder = f.Id;
        _checked.Clear();
        _model.Touch();
    }

    void Create() => Add("New macro", []);

    async Task AddExample()
    {
        var w = new ExamplesWindow();
        if (await w.Open(this)) Add(w.Chosen.Name, w.Chosen.Steps());
    }

    void Add(string name, List<MacroStep> steps)
    {
        var m = new Macro { Id = Macro.NewId(), Name = Config.FreeMacroName(name), Steps = steps, Folder = _folder ?? (Config.Folders.Any(f => f.Id == _home) ? _home : Config.General) };
        Config.Macros.Add(m);
        _current = m.Id;
        OpenRequested?.Invoke(m, true);
    }

    /// <summary>The menu of the right mouse button.</summary>
    /// <param name="from">Where the questions of the menu are shown.</param>
    MenuFlyout MenuOf(List<Macro> macros, Control from, Action selectAll)
    {
        // Later, because the closing menu would take the focus from a question that is already open.
        MenuItem Item(string text, Action act, bool enabled = true)
        {
            var item = new MenuItem { Header = text, IsEnabled = enabled };
            item.Click += (_, _) => Dispatcher.UIThread.Post(act);
            return item;
        }
        bool one = macros.Count == 1;
        var move = new MenuItem { Header = "Move to" };
        foreach (var item in MoveItems(macros)) move.Items.Add(item);
        move.IsEnabled = move.Items.Count > 0;
        var menu = new MenuFlyout();
        List<Control> items =
        [
            Item("Edit", () => OpenRequested?.Invoke(macros[0], false), one),
            Item("Rename", () => Ui.AskName(from, macros[0].Name, name => Rename(macros[0], name)), one),
            Item("Duplicate", () => Duplicate(macros)), Item("Delete", () => ConfirmDelete(from, macros)), new Separator(),
            move, Item("Select all", selectAll)
        ];
        bool starred = macros.All(m => m.Starred == true);
        items.Insert(6, Item(starred ? "Remove from favourites" : "Add to favourites", () => Star(macros, !starred)));
        // Where a macro is chosen for a button there is no export, as below the list.
        if (_used == null) items.InsertRange(3, _model.Events == null ? [Item("Shortcut", () => AskShortcut(macros[0], from), one)] : [Item("Shortcut", () => AskShortcut(macros[0], from), one), Item("Events", () => AskEvents(macros[0], from), one)]);
        if (_used == null) items.AddRange([Item("Export", () => _ = Export(macros)), new Separator(), Item("Compile macro to exe", () => _ = Compile(macros[0]), one)]);
        foreach (var i in items) menu.Items.Add(i);
        return menu;
    }

    /// <summary>The folders that at least one of the macros is not in yet.</summary>
    IEnumerable<MacroFolder> FoldersFor(List<Macro> macros) => Config.Folders.Where(f => macros.Any(m => m.Folder != f.Id));

    IEnumerable<MenuItem> MoveItems(List<Macro> macros)
    {
        foreach (var f in FoldersFor(macros))
        {
            var item = new MenuItem { Header = new TextBlock { Text = f.Name } };
            item.Click += (_, _) => MoveTo(macros, f);
            yield return item;
        }
    }

    /// <summary>The copies are marked after this, so that they can be moved or renamed at once.</summary>
    void Duplicate(List<Macro> macros)
    {
        var copies = macros.Select(Config.Duplicate).ToList();
        _checked.Clear();
        if (copies.Count > 1) _checked.UnionWith(copies.Select(m => m.Id));
        else _current = copies[0].Id;
        _reveal = copies[0].Id;
        _model.Touch();
    }

    async Task Export(List<Macro> macros)
    {
        string name = macros is [var one] ? string.Concat(one.Name.Split(Path.GetInvalidFileNameChars())).Trim() : "";
        if (await BackupFiles.Save(this, "Export macros", name.Length > 0 ? name : "DeviceMacro-macros") is { } file) await _model.ExportMacros(file, macros);
    }

    async Task Compile(Macro macro)
    {
        if (_model.CompileProblem(macro) is { } problem)
        {
            _model.Say(problem);
            return;
        }
        string name = string.Concat(macro.Name.Split(Path.GetInvalidFileNameChars())).Trim();
        if (await BackupFiles.SaveProgram(this, "Compile macro to exe", name.Length > 0 ? name : "Macro") is { } file) await _model.CompileMacro(file, macro);
    }

    async Task Import()
    {
        if (await BackupFiles.Open(this, "Import macros") is { } file) await _model.ImportMacros(file);
    }

    /// <summary>Which buttons play each macro, over all profiles and devices.</summary>
    ILookup<string, (string Device, string Button, string Title, string Profile)> Users() =>
        (from p in Config.Profiles
         from d in p.AllButtons
         from b in d.Value
         from a in b.Value.All
         where a.Kind == ActionKind.Macro && a.MacroId != null
         select (a.MacroId, User: (d.Key, b.Key, _model.ButtonTitle(p, d.Key, b.Key), p.Name))).Distinct().ToLookup(u => u.MacroId!, u => u.User);

    void ConfirmDelete(Control from, List<Macro> gone)
    {
        var all = Users();
        var users = gone.SelectMany(m => all[m.Id]).Select(u => $"{u.Title} ({u.Profile})").Distinct().ToList();
        string what = gone.Count == 1 ? $"\"{gone[0].Name}\"" : $"{gone.Count} macros";
        string where = users.Count > 12 ? $"{string.Join(", ", users.Take(12))} and {users.Count - 12} more" : string.Join(", ", users);
        Ui.Confirm(from, users.Count == 0 ? $"Delete {what}? No button uses {(gone.Count == 1 ? "it" : "them")}." : $"Delete {what}? These buttons go back to their default: {where}.", gone.Count == 1 ? "Delete macro" : "Delete macros", () =>
        {
            _checked.Clear();
            _current = null;
            _model.DeleteMacros(gone);
        });
    }
}

/// <summary>The Macro Recorder: folders of macros, and the editor for the open one.</summary>
public sealed class RecorderPart : AppPart
{
    readonly AppModel _model;
    readonly MacroFolderPage _folders;
    readonly Border _place = new();

    public MacroEditor? Editor { get; private set; }
    public override string Title => "Macro Recorder";
    public override PartIcon NewIcon() => new RecorderIcon();
    protected override Page? Open => null;
    public override string WindowTitle => Editor is { } e ? $"{e.Macro.Name} - {Title}" : Title;

    public RecorderPart(AppModel model)
    {
        _model = model;
        _folders = new MacroFolderPage(model, Config.General);
        _folders.OpenRequested += Edit;
        var grid = new Grid { RowDefinitions = new("Auto,*"), Children = { _head, _place } };
        Grid.SetRow(_place, 1);
        Content = grid;
        _place.Child = new Border { Child = _folders };
        model.Changed += TellTitle;
    }

    /// <summary>The next window starts from the folders.</summary>
    public override void Left() => Editor?.Close();

    // The settings are about recording and playing, so their button is in the editor and not here.
    readonly TextBlock _head = new() { Text = "Macro Recorder", FontSize = 20, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 10) };

    public void Edit(Macro m, bool made)
    {
        // One macro is open in one window at a time.
        if (_model.Recorder.EditorOf(m) is { } open && TopLevel.GetTopLevel(open) is Window { IsVisible: true } its)
        {
            PartWindow.BringForward(its);
            return;
        }
        _model.Remember(RecentKind.Macro, m.Id);
        string name = m.Name;
        Editor = new MacroEditor(_model, m);
        Editor.Closed += () =>
        {
            // Opened by mistake: nothing was put in it, so nothing should remain.
            if (made && !Editor.Saved && !m.AllSteps.Any() && m.Name == name) _model.Config.DeleteMacro(m);
            Editor = null;
            _head.IsVisible = true;
            _place.Child = new Border { Child = _folders };
            _model.Touch();
        };
        // The editor has its own top row.
        _head.IsVisible = false;
        if (_place.Child is Border card) card.Child = null;
        _place.Child = Editor;
        _model.Touch();
    }

    public override void Reload() => Refresh();

    public override void Refresh()
    {
        if (Editor != null) Editor.Load();
        else _folders.Load();
    }

    public override void OnKey(Avalonia.Input.KeyEventArgs e, bool down) => Editor?.OnKey(e, down);
    public override void StopCapture() => Editor?.StopCapture();
}
