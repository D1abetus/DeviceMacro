using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>A button that can be set up: its settings id, its name and what it does by itself.</summary>
public sealed record DeviceButton(string Id, string Name, string Default, bool Locked = false);

/// <summary>The menu for one button: default, disabled, macro, media button or shortcut.</summary>
public sealed class ActionPanel : UserControl
{
    static readonly (string Name, ActionKind Kind)[] Menu =
    [
        ("Use default", ActionKind.Default), ("Disable", ActionKind.Disabled), ("Macro", ActionKind.Macro),
        ("Media buttons", ActionKind.Media), ("Shortcuts", ActionKind.Shortcut)
    ];

    readonly AppModel _model;
    readonly string _device;
    readonly IReadOnlyList<DeviceButton> _buttons;
    DeviceButton _button;
    /// <summary>The open page. Looking at the macros changes nothing until one is picked.</summary>
    ActionKind _page;
    /// <summary>The macro that Delete, Rename and Edit act on.</summary>
    Macro? _macro;
    ShortcutPicker? _shortcut;

    public string Button => _button.Id;
    /// <summary>The macro tool, while it is open.</summary>
    public MacroEditor? Editor { get; private set; }
    public event Action<string>? ButtonChanged;
    /// <summary>The macro tool opened or closed.</summary>
    public event Action? EditorChanged;

    public ActionPanel(AppModel model, string device, IReadOnlyList<DeviceButton> buttons)
    {
        (_model, _device, _buttons, _button) = (model, device, buttons, buttons[0]);
        Reload();
    }

    Dictionary<string, ButtonAction> Actions => _model.Profile.ButtonsOf(_device);
    ButtonAction? Action => Actions.GetValueOrDefault(_button.Id);

    public void Pick(string id)
    {
        if (id == _button.Id || Editor != null) return;
        _shortcut?.Stop();
        _button = _buttons.First(b => b.Id == id);
        Reload();
        ButtonChanged?.Invoke(id);
    }

    /// <summary>Shows what the button does now, after another button or profile was chosen. An open macro stays open.</summary>
    public void Reload()
    {
        if (Editor != null) return;
        _page = Action?.Kind ?? ActionKind.Default;
        _macro = _model.Config.FindMacro(Action?.MacroId);
        Load();
    }

    void Set(ButtonAction? action)
    {
        if (action == null) Actions.Remove(_button.Id);
        else Actions[_button.Id] = action;
        _model.Touch();
    }

    void Use(Macro m)
    {
        _macro = m;
        Set(new() { Kind = ActionKind.Macro, MacroId = m.Id });
        Load();
    }

    void Open(ActionKind page)
    {
        _page = page;
        if (page == ActionKind.Default) Set(null);
        else if (page == ActionKind.Disabled) Set(new() { Kind = page });
        Load();
    }

    public void Load()
    {
        if (Editor != null) return;
        _shortcut = null;
        var title = new TextBlock { Text = _button.Name, FontSize = 18, FontWeight = FontWeight.SemiBold };
        var now = Ui.Hint("Now: " + MacroText.Describe(_model.Config, _device, _button.Id, _button.Default));
        var menu = new StackPanel { Spacing = 4, Width = 190, Children = { title, now } };
        foreach (var (name, kind) in Menu)
        {
            var b = new Button { Content = name, HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = !_button.Locked || kind == ActionKind.Default };
            if (kind == _page) b.Classes.Add("accent");
            b.Click += (_, _) => Open(kind);
            menu.Children.Add(b);
        }

        Control page = _page switch
        {
            ActionKind.Default => Ui.Hint(_button.Locked
                ? $"{_button.Name} always stays as {_button.Default.ToLowerInvariant()}, so that the mouse can always be used."
                : $"By default, {_button.Name} does this: {_button.Default.ToLowerInvariant()}."),
            ActionKind.Disabled => Ui.Hint($"{_button.Name} does nothing."),
            ActionKind.Macro => MacroPage(),
            ActionKind.Media => MediaPage(),
            _ => ShortcutPage()
        };
        var grid = new Grid
        {
            ColumnDefinitions = new("Auto,*"), ColumnSpacing = 14,
            Children = { Ui.Card(new ScrollViewer { Content = menu }), Ui.Card(page) }
        };
        Grid.SetColumn(grid.Children[1], 1);
        Content = grid;
    }

    /// <summary>Which buttons play a macro, over all profiles and devices.</summary>
    List<string> UsersOf(Macro m) =>
        [.. from p in _model.Config.Profiles
            from d in p.Buttons
            from b in d.Value
            where b.Value.Kind == ActionKind.Macro && b.Value.MacroId == m.Id
            select $"{(d.Key == DeviceIds.G502X ? $"mouse {G502X.Find(b.Key).Name}" : b.Key)} ({p.Name})"];

    Control MacroPage()
    {
        var list = new StackPanel { Spacing = 4 };
        foreach (var m in _model.Config.Macros)
        {
            var text = new StackPanel { Children =
            {
                new TextBlock { Text = m.Name, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = MacroText.Describe(m), Foreground = Ui.Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis }
            } };
            bool used = Action is { Kind: ActionKind.Macro } a && a.MacroId == m.Id;
            var row = Choice(text, used, () => Use(m));
            row.DoubleTapped += (_, _) => Edit(m);
            list.Children.Add(row);
        }
        if (_model.Config.Macros.Count == 0) list.Children.Add(Ui.Hint("No macros yet. Press Create to make the first one."));

        var create = Ui.Button("Create", Create, "Makes a new macro for this button");
        create.Classes.Add("accent");
        var delete = new Button { Content = "Delete" };
        delete.Click += (_, _) => ConfirmDelete(delete);
        var rename = new Button { Content = "Rename" };
        rename.Click += (_, _) => { if (_macro is { } m) Ui.AskName(rename, m.Name, name => { m.Name = name; _model.Touch(); Load(); }); };
        var edit = Ui.Button("Edit", () => { if (_macro != null) Edit(_macro); });
        foreach (var b in new[] { delete, rename, edit }) b.IsEnabled = _macro != null;

        var grid = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 12, Children = { new ScrollViewer { Content = list }, Ui.Row(create, delete, rename, edit) } };
        Grid.SetRow(grid.Children[1], 1);
        return grid;
    }

    static Button Choice(Control content, bool chosen, Action pick)
    {
        var b = new Button
        {
            Content = content, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = chosen ? Ui.Chosen : Ui.Line, Padding = new Thickness(12, 6)
        };
        b.Click += (_, _) => pick();
        return b;
    }

    void ConfirmDelete(Button from)
    {
        if (_macro is not { } m) return;
        var users = UsersOf(m);
        var fly = new Flyout();
        var yes = Ui.Button("Delete macro", () =>
        {
            fly.Hide();
            _model.Config.DeleteMacro(m);
            _macro = null;
            _model.Touch();
            Load();
        });
        fly.Content = new StackPanel
        {
            Spacing = 10, MaxWidth = 360,
            Children =
            {
                Ui.Hint(users.Count == 0 ? $"Delete \"{m.Name}\"? No button uses it."
                    : $"Delete \"{m.Name}\"? These buttons go back to their default: {string.Join(", ", users)}."),
                yes
            }
        };
        fly.ShowAt(from);
    }

    void Create()
    {
        var before = Action;
        var profile = _model.Profile;
        var m = new Macro { Id = Macro.NewId(), Name = _model.Config.FreeMacroName("New macro") };
        string name = m.Name;
        _model.Config.Macros.Add(m);
        Use(m);
        Edit(m, () =>
        {
            // Opened by mistake: nothing was put in it, so nothing should remain.
            if (m.Steps.Count > 0 || m.Name != name) return;
            _model.Config.DeleteMacro(m);
            if (_model.Profile == profile) Set(before);
            else _model.Touch();
        });
    }

    void Edit(Macro m, Action? closed = null)
    {
        _macro = m;
        Editor = new MacroEditor(_model, m);
        Editor.Closed += () =>
        {
            closed?.Invoke();
            Editor = null;
            EditorChanged?.Invoke();
            Reload();
        };
        Content = Editor;
        EditorChanged?.Invoke();
    }

    Control MediaPage()
    {
        var now = Action is { Kind: ActionKind.Media } a ? a.Media ?? MediaAction.PlayPause : (MediaAction?)null;
        return Choices(MacroText.MediaActions.Select(m =>
            (m.Name, "", m.Value == now, (Action)(() => Set(new() { Kind = ActionKind.Media, Media = m.Value })))));
    }

    Control ShortcutPage()
    {
        var keys = Action is { Kind: ActionKind.Shortcut } a ? a.Shortcut ?? [] : null;
        _shortcut = new ShortcutPicker(keys, v =>
        {
            Set(v.Count == 0 ? null : new() { Kind = ActionKind.Shortcut, Shortcut = v });
        });
        var ready = Choices(MacroText.Shortcuts.Select(s =>
            (s.Name, MacroText.Keys(s.Keys), keys?.SequenceEqual(s.Keys) == true, (Action)(() => Set(new() { Kind = ActionKind.Shortcut, Shortcut = [.. s.Keys] })))));
        var grid = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 12, Children = { ready, Ui.Row(Ui.Hint("Your own"), _shortcut) } };
        Grid.SetRow(grid.Children[1], 1);
        return grid;
    }

    Control Choices(IEnumerable<(string Name, string Detail, bool Chosen, Action Pick)> items)
    {
        var wrap = Ui.Wrap();
        foreach (var (name, detail, chosen, pick) in items)
        {
            var text = new StackPanel { Children = { new TextBlock { Text = name } } };
            if (detail.Length > 0) text.Children.Add(new TextBlock { Text = detail, Foreground = Ui.Muted, FontSize = 12 });
            var b = Choice(text, chosen, () => { pick(); Load(); });
            b.Width = 200;
            wrap.Children.Add(b);
        }
        return new ScrollViewer { Content = wrap };
    }

    public void StopCapture()
    {
        Editor?.StopCapture();
        _shortcut?.Stop();
    }

    /// <summary>Called by the window before any control sees the key.</summary>
    public void OnKey(KeyEventArgs e, bool down)
    {
        if (Editor != null) Editor.OnKey(e, down);
        else _shortcut?.OnKey(e, down);
    }

    /// <summary>Text on keys changed with the keyboard layout.</summary>
    public void Refresh()
    {
        if (Editor != null) Editor.Load();
        else Load();
    }
}
