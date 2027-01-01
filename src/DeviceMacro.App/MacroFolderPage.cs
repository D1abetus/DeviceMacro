using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>
/// The macros of one folder, or of all. With a choice, a click takes a macro into use for a button; without one, it only marks it.
/// </summary>
public sealed class MacroFolderPage : UserControl
{
    readonly AppModel _model;
    readonly string _home;
    readonly Func<Macro?>? _used;
    readonly HashSet<string> _checked = [];
    readonly Border _place = new();
    /// <summary>The open folder, or null for all of them.</summary>
    string? _folder;
    string? _current;
    Vector _offset;
    ScrollViewer? _scroll;
    /// <summary>A macro that was just made and has to be in sight when the list is drawn.</summary>
    string? _reveal;

    /// <summary>The person wants to see or change this macro. True for one that was just made.</summary>
    public event Action<Macro, bool>? OpenRequested;
    /// <summary>A macro was taken into use, or none.</summary>
    public event Action<Macro?>? Used;

    /// <param name="home">The folder that is open first.</param>
    /// <param name="used">Tells which macro is in use now. Null when nothing is being chosen.</param>
    public MacroFolderPage(AppModel model, string home, Func<Macro?>? used = null)
    {
        (_model, _home, _used) = (model, home, used);
        _folder = home;
        Content = _place;
        AttachedToVisualTree += (_, _) => { model.Changed += Load; Load(); };
        DetachedFromVisualTree += (_, _) => model.Changed -= Load;
        Load();
    }

    Config Config => _model.Config;
    List<Macro> Shown => [.. Config.MacrosOf(_folder)];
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
        if (_folder != null && Config.Folders.All(f => f.Id != _folder)) _folder = Config.Folders.Any(f => f.Id == _home) ? _home : Config.General;
        var shown = Shown;
        _checked.IntersectWith(shown.Select(m => m.Id));
        if (_used != null) _current = _used()?.Id;
        else if (shown.All(m => m.Id != _current)) _current = null;

        // --- the folders
        var folder = Config.Folders.FirstOrDefault(f => f.Id == _folder);
        var folders = Ui.Choice<string?>([("All macros", null), .. Config.Folders.Select(f => ($"{f.Name}  ({Config.Macros.Count(m => m.Folder == f.Id)})", (string?)f.Id))], _folder, v => { _folder = v; _checked.Clear(); Load(); });
        folders.MinWidth = 220;
        var add = new Button { Content = "New folder" };
        add.Click += (_, _) => Ui.AskName(add, "", name => { _folder = Config.AddFolder(name).Id; _model.Touch(); });
        var renameFolder = new Button { Content = "Rename folder", IsEnabled = folder != null };
        renameFolder.Click += (_, _) => Ui.AskName(renameFolder, folder!.Name, name => { if (name != folder.Name) folder.Name = Config.FreeFolderName(name); _model.Touch(); });
        var deleteFolder = new Button { Content = "Delete folder", IsEnabled = folder != null && folder.Id != Config.General };
        deleteFolder.Click += (_, _) => Ui.Confirm(deleteFolder, shown.Count == 0 ? $"Delete the empty folder \"{folder!.Name}\"?" : $"Delete the folder \"{folder!.Name}\"? Its macros move to General.", "Delete folder",
            () => { Config.DeleteFolder(folder); _folder = Config.General; _model.Touch(); });
        var sort = Ui.Choice([("Newest first", MacroSort.Newest), ("Oldest first", MacroSort.Oldest), ("Name A to Z", MacroSort.Name), ("Name Z to A", MacroSort.NameBack)], Config.MacroSort, v =>
        {
            Config.MacroSort = v;
            // From the top, because the macros that were in sight are somewhere else now.
            (_offset, _scroll) = (default, null);
            _model.Touch();
        });
        ToolTip.SetTip(sort, "The order of the macros in every folder");
        Avalonia.Automation.AutomationProperties.SetName(sort, "Sort macros");
        var top = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        top.Children.AddRange([Ui.Row(new TextBlock { Text = "Folder" }, folders, add, renameFolder, deleteFolder), Ui.Row(new TextBlock { Text = "Sort" }, sort)]);

        // --- what can be done to the macros
        var create = Ui.Button("Create", Create, "Makes a new macro in this folder");
        create.Classes.Add("accent");
        var edit = Ui.Button("Edit", () => OpenRequested?.Invoke(Chosen[0], false), "Opens the macro for editing. A double click does the same.");
        var rename = new Button { Content = "Rename" };
        rename.Click += (_, _) => Ui.AskName(rename, Chosen[0].Name, name => { if (Chosen is [var m]) { m.Name = name; _model.Touch(); } });
        var duplicate = Ui.Button("Duplicate", () => Duplicate(Chosen), "Makes a copy of the macro in the same folder, without its shortcut and events");
        var delete = new Button { Content = "Delete" };
        delete.Click += (_, _) => ConfirmDelete(delete, Chosen);
        var move = new Button { Content = "Move to" };
        move.Click += (_, _) =>
        {
            var menu = new MenuFlyout();
            foreach (var item in MoveItems(Chosen)) menu.Items.Add(item);
            menu.ShowAt(move);
        };
        var export = Ui.Button("Export", () => _ = Export(Chosen), "Saves the checked macros to a file, for another computer or a friend");
        var import = Ui.Button("Import", () => _ = Import(), "Adds the macros of an exported file or a backup. Only import files you trust, because macros can open programs and type.");
        // Where a macro is chosen for a button there is only what that needs.
        export.IsVisible = import.IsVisible = _used == null;
        var all = new CheckBox { MinWidth = 0, IsEnabled = shown.Count > 0, IsChecked = shown.Count > 0 && _checked.Count == shown.Count, Margin = new Thickness(12, 0, 4, 0) };
        ToolTip.SetTip(all, "Checks every macro in the folder");
        Avalonia.Automation.AutomationProperties.SetName(all, "Check all macros");
        var count = Ui.Hint("");
        void ShowTools()
        {
            int n = Chosen.Count;
            edit.IsEnabled = rename.IsEnabled = n == 1;
            duplicate.IsEnabled = delete.IsEnabled = export.IsEnabled = n > 0;
            move.IsEnabled = n > 0 && FoldersFor(Chosen).Any();
            count.Text = _checked.Count > 0 ? $"{_checked.Count} checked" : "";
        }
        all.Click += (_, _) =>
        {
            bool on = all.IsChecked == true;
            _checked.Clear();
            if (on) _checked.UnionWith(shown.Select(m => m.Id));
            Load();
        };
        var tools = Ui.Row(all, create, edit, rename, duplicate, delete, move, export, import, count);

        // --- the macros
        var list = new StackPanel { Spacing = 4 };
        var checks = new List<CheckBox>();
        var buttons = new List<Button>();
        Control? reveal = null;
        foreach (var m in shown)
        {
            var check = new CheckBox { MinWidth = 0, IsChecked = _checked.Contains(m.Id), Margin = new Thickness(12, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            Avalonia.Automation.AutomationProperties.SetName(check, $"Check {m.Name}");
            checks.Add(check);
            check.IsCheckedChanged += (_, _) =>
            {
                if (check.IsChecked == true) _checked.Add(m.Id);
                else _checked.Remove(m.Id);
                all.IsChecked = _checked.Count == shown.Count;
                ShowTools();
            };
            var name = new TextBlock { Text = m.Name, FontWeight = FontWeight.SemiBold };
            // Where a macro is chosen for a button, the shortcut is only told.
            if (_used != null && m.HotKey != null) name.Text += $"  ({MacroText.Keys(m.HotKey.Keys)})";
            string where = _folder == null ? $"{Config.Folders.FirstOrDefault(f => f.Id == m.Folder)?.Name}: " : "";
            var row = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 6), Background = m.Id == _current ? Ui.Chosen : Ui.Line,
                Content = new StackPanel { Children = { name, new TextBlock { Text = where + MacroText.Describe(m), Foreground = Ui.Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis } } }
            };
            row.Click += (_, _) =>
            {
                if (_current == m.Id) return;
                _current = m.Id;
                if (_used != null) Used?.Invoke(m);
                else Load();
            };
            // The list is drawn again after the first click, so the second one can land on a new row.
            row.AddHandler(PointerPressedEvent, (_, e) =>
            {
                if (e.ClickCount != 2 || !e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
                e.Handled = true;
                OpenRequested?.Invoke(m, false);
            }, RoutingStrategies.Tunnel);
            buttons.Add(row);
            DockPanel.SetDock(check, Dock.Left);
            var line = new DockPanel { Children = { check } };
            string? keys = m.HotKey is { } hot ? MacroText.Keys(hot.Keys) : null;
            if (_used == null)
            {
                var shortcut = new Button { Content = keys ?? "Add shortcut", MinWidth = 130, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
                if (keys != null) shortcut.FontWeight = FontWeight.SemiBold;
                ToolTip.SetTip(shortcut, keys == null ? "Choose keys that play this macro in any program" : "Plays this macro in any program. Press to change or remove it.");
                Avalonia.Automation.AutomationProperties.SetName(shortcut, $"Shortcut for {m.Name}");
                shortcut.Click += (_, _) => _ = new MacroShortcutWindow(_model, m).Open(shortcut);
                DockPanel.SetDock(shortcut, Dock.Right);
                line.Children.Add(shortcut);
                if (_model.Events != null)
                {
                    bool any = m.Events?.Any(e => e.On) == true;
                    string told = string.Join("\n", m.Events?.Select(e => $"When {MacroText.Event(e)}{(e.On ? "" : " (off)")}") ?? []);
                    var start = new Button
                    {
                        Content = new TextBlock { Text = m.Events switch { null => "Add event", [var one] => any ? $"⚡ {MacroText.Event(one)}" : "Event off", var many => any ? $"⚡ {many.Count(e => e.On)} events" : "Events off" }, TextTrimming = TextTrimming.CharacterEllipsis },
                        Width = 150, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0)
                    };
                    if (any) start.FontWeight = FontWeight.SemiBold;
                    ToolTip.SetTip(start, m.Events == null ? "Choose what starts this macro by itself, such as a program that opens or a device that is connected" : told);
                    Avalonia.Automation.AutomationProperties.SetName(start, $"Events for {m.Name}");
                    start.Click += (_, _) => _ = new MacroEventsWindow(_model, m).Open(start);
                    DockPanel.SetDock(start, Dock.Right);
                    line.Children.Add(start);
                }
            }
            line.Children.Add(row);
            line.ContextRequested += (_, e) =>
            {
                e.Handled = true;
                // As with files in Windows: on a checked macro the menu is for all the checked ones, on another for that one alone.
                if (!_checked.Contains(m.Id))
                {
                    foreach (var c in checks) c.IsChecked = false;
                    if (_used == null)
                    {
                        _current = m.Id;
                        foreach (var b in buttons) b.Background = b == row ? Ui.Chosen : Ui.Line;
                        ShowTools();
                    }
                }
                List<Macro> macros = _checked.Count > 0 ? Chosen : [m];
                MenuOf(macros, name, () => { foreach (var c in checks) c.IsChecked = true; }).ShowAt(line, e.TryGetPosition(line, out Point _));
            };
            if (m.Id == _reveal) reveal = line;
            list.Children.Add(line);
        }
        _reveal = null;
        if (shown.Count == 0) list.Children.Add(Ui.Hint(Config.Macros.Count == 0 ? "No macros yet. Press Create to make the first one." : "This folder is empty. Press Create to make a macro in it."));
        ShowTools();

        var scroll = new ScrollViewer { Content = list };
        if (_scroll != null) _offset = _scroll.Offset;
        _scroll = scroll;
        // Drawing a box over the macros checks them. With Ctrl the earlier ones stay checked.
        var area = new Panel { Background = Brushes.Transparent, Children = { scroll } };
        var paint = new PaintSelect(area, () => scroll, () => checks.Select((c, i) => (i, (Control)c.Parent!)), () => checks.Count,
            on => { for (int i = 0; i < checks.Count; i++) checks[i].IsChecked = on.Contains(i); });
        area.Children.Add(paint.Box);
        area.AddHandler(PointerPressedEvent, (_, e) =>
        {
            paint.End();
            if (e.Pointer.Type == PointerType.Touch || !e.GetCurrentPoint(area).Properties.IsLeftButtonPressed || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Control) || PaintSelect.IsScrollBar(e.Source)) return;
            paint.Begin(e, e.KeyModifiers == KeyModifiers.Control ? [.. Enumerable.Range(0, checks.Count).Where(i => checks[i].IsChecked == true)] : []);
        }, RoutingStrategies.Tunnel, true);
        area.AddHandler(PointerMovedEvent, (_, e) => { if (paint.Move(e)) e.Handled = true; }, RoutingStrategies.Tunnel, true);
        area.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (!paint.End()) return;
            e.Pointer.Capture(null);
            e.Handled = true;
        }, RoutingStrategies.Tunnel, true);
        area.PointerCaptureLost += (_, _) => paint.End();
        area.DetachedFromVisualTree += (_, _) => paint.End();
        var grid = new Grid { RowDefinitions = new("Auto,Auto,Auto,*"), RowSpacing = 12 };
        List<Control> rows = [top, tools];
        if (_used != null)
        {
            var now = _used();
            var none = Ui.Button("Use none", () => Used?.Invoke(null));
            none.IsEnabled = now != null;
            rows.Add(Ui.Row(new TextBlock { Text = now == null ? "No macro is in use. Click one to use it." : $"In use: {now.Name}", FontWeight = FontWeight.SemiBold }, none));
        }
        else rows.Add(new Panel { IsVisible = false });
        rows.Add(area);
        for (int i = 0; i < rows.Count; i++)
        {
            Grid.SetRow(rows[i], i);
            grid.Children.Add(rows[i]);
        }
        _place.Child = grid;
        scroll.LayoutUpdated += Restore;
        void Restore(object? sender, EventArgs e)
        {
            scroll.LayoutUpdated -= Restore;
            scroll.Offset = _offset;
            reveal?.BringIntoView();
        }
    }

    void Create()
    {
        var m = new Macro { Id = Macro.NewId(), Name = Config.FreeMacroName("New macro"), Folder = _folder ?? (Config.Folders.Any(f => f.Id == _home) ? _home : Config.General) };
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
            Item("Rename", () => Ui.AskName(from, macros[0].Name, name => { macros[0].Name = name; _model.Touch(); }), one),
            Item("Duplicate", () => Duplicate(macros)), Item("Delete", () => ConfirmDelete(from, macros)), new Separator(),
            move, Item("Select all", selectAll)
        ];
        // Where a macro is chosen for a button there is no export, as above the list.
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
            item.Click += (_, _) =>
            {
                foreach (var m in macros) m.Folder = f.Id;
                _checked.Clear();
                _model.Touch();
            };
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

    /// <summary>Which buttons play a macro, over all profiles and devices.</summary>
    IEnumerable<string> UsersOf(Macro m) =>
        from p in Config.Profiles
        from d in p.AllButtons
        from b in d.Value
        where b.Value.Kind == ActionKind.Macro && b.Value.MacroId == m.Id
        select $"{_model.ButtonTitle(p, d.Key, b.Key)} ({p.Name})";

    void ConfirmDelete(Control from, List<Macro> gone)
    {
        var users = gone.SelectMany(UsersOf).Distinct().ToList();
        string what = gone.Count == 1 ? $"\"{gone[0].Name}\"" : $"{gone.Count} macros";
        string where = users.Count > 12 ? $"{string.Join(", ", users.Take(12))} and {users.Count - 12} more" : string.Join(", ", users);
        Ui.Confirm(from, users.Count == 0 ? $"Delete {what}? No button uses {(gone.Count == 1 ? "it" : "them")}." : $"Delete {what}? These buttons go back to their default: {where}.", gone.Count == 1 ? "Delete macro" : "Delete macros", () =>
        {
            foreach (var m in gone) Config.DeleteMacro(m);
            _checked.Clear();
            _current = null;
            _model.Touch();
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
        _place.Child = Ui.Card(_folders);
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
            _place.Child = Ui.Card(_folders);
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
