using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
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
        var edit = Ui.Button("Open", () => OpenRequested?.Invoke(Chosen[0], false), "Opens the macro for editing. A double click does the same.");
        var rename = new Button { Content = "Rename" };
        rename.Click += (_, _) => Ui.AskName(rename, Chosen[0].Name, name => { if (Chosen is [var m]) { m.Name = name; _model.Touch(); } });
        var delete = new Button { Content = "Delete" };
        delete.Click += (_, _) => ConfirmDelete(delete);
        var move = new Button { Content = "Move to" };
        move.Click += (_, _) =>
        {
            var menu = new MenuFlyout();
            foreach (var f in Config.Folders)
            {
                if (f.Id == _folder) continue;
                var item = new MenuItem { Header = new TextBlock { Text = f.Name } };
                item.Click += (_, _) =>
                {
                    foreach (var m in Chosen) m.Folder = f.Id;
                    _checked.Clear();
                    _model.Touch();
                };
                menu.Items.Add(item);
            }
            menu.ShowAt(move);
        };
        var export = Ui.Button("Export", () => _ = Export(), "Saves the checked macros to a file, for another computer or a friend");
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
            delete.IsEnabled = export.IsEnabled = n > 0;
            move.IsEnabled = n > 0 && Config.Folders.Count > (_folder == null ? 0 : 1);
            count.Text = _checked.Count > 0 ? $"{_checked.Count} checked" : "";
        }
        all.Click += (_, _) =>
        {
            bool on = all.IsChecked == true;
            _checked.Clear();
            if (on) _checked.UnionWith(shown.Select(m => m.Id));
            Load();
        };
        var tools = Ui.Row(all, create, edit, rename, delete, move, export, import, count);

        // --- the macros
        var list = new StackPanel { Spacing = 4 };
        var checks = new List<CheckBox>();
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
            }
            line.Children.Add(row);
            list.Children.Add(line);
        }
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
        }
    }

    void Create()
    {
        var m = new Macro { Id = Macro.NewId(), Name = Config.FreeMacroName("New macro"), Folder = _folder ?? (Config.Folders.Any(f => f.Id == _home) ? _home : Config.General) };
        Config.Macros.Add(m);
        _current = m.Id;
        OpenRequested?.Invoke(m, true);
    }

    async Task Export()
    {
        var macros = Chosen;
        string name = macros is [var one] ? string.Concat(one.Name.Split(Path.GetInvalidFileNameChars())).Trim() : "";
        if (await BackupFiles.Save(this, "Export macros", name.Length > 0 ? name : "DeviceMacro-macros") is { } file) await _model.ExportMacros(file, macros);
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

    void ConfirmDelete(Button from)
    {
        var gone = Chosen;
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

    public RecorderPart(AppModel model)
    {
        _model = model;
        _folders = new MacroFolderPage(model, Config.General);
        _folders.OpenRequested += Edit;
        var grid = new Grid { RowDefinitions = new("Auto,*"), Children = { _head, _place } };
        Grid.SetRow(_place, 1);
        Content = grid;
        _place.Child = Ui.Card(_folders);
    }

    // The settings are about recording and playing, so their button is in the editor and not here.
    readonly TextBlock _head = new() { Text = "Macro Recorder", FontSize = 20, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 10) };

    public void Edit(Macro m, bool made)
    {
        string name = m.Name;
        Editor = new MacroEditor(_model, m);
        Editor.Closed += () =>
        {
            // Opened by mistake: nothing was put in it, so nothing should remain.
            if (made && !Editor.Saved && m.Steps.Count == 0 && m.Name == name) _model.Config.DeleteMacro(m);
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
