using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using DeviceMacro.Core;
using MouseButton = DeviceMacro.Core.MouseButton;

namespace DeviceMacro.App;

/// <summary>A button that can be set up: its settings id, its name and what it does by itself.</summary>
public sealed record DeviceButton(string Id, string Name, string Default, bool Locked = false);

/// <summary>
/// Sets what the buttons of one device do. A menu opens at the chosen button. The macro list, the macro tool
/// and a shortcut of one's own fill the page below the profile row while they are open.
/// </summary>
public sealed class ActionPanel : UserControl
{
    enum Place { Picture, Macros, Shortcut }

    readonly AppModel _model;
    readonly string _device;
    readonly Func<string, DeviceButton> _find;
    DeviceButton _button;
    Place _place;
    /// <summary>The macro that Delete, Rename and Edit act on.</summary>
    Macro? _macro;
    ShortcutPicker? _shortcut;
    MenuFlyout? _menu;
    readonly HashSet<Control> _closesMenu = [];

    public string Button => _button.Id;
    /// <summary>The macro tool, while it is open.</summary>
    public MacroEditor? Editor { get; private set; }
    /// <summary>True while this fills the page.</summary>
    public bool IsOpen => Editor != null || _place != Place.Picture;
    public event Action<string>? ButtonChanged;
    public event Action? OpenChanged;

    public ActionPanel(AppModel model, string device, IReadOnlyList<DeviceButton> buttons)
        : this(model, device, id => buttons.First(b => b.Id == id), buttons[0].Id) { }

    /// <summary>For a device whose buttons come and go, such as pads on pages.</summary>
    public ActionPanel(AppModel model, string device, Func<string, DeviceButton> find, string first)
    {
        (_model, _device, _find, _button) = (model, device, find, find(first));
        Reload();
    }

    Dictionary<string, ButtonAction> Actions => _model.Profile.ButtonsOf(_device);
    ButtonAction? Action => Actions.GetValueOrDefault(_button.Id);

    public void Pick(string id, bool whileOpen = false)
    {
        if (id == _button.Id || IsOpen && !whileOpen) return;
        _button = _find(id);
        Reload();
        ButtonChanged?.Invoke(id);
    }

    /// <summary>Follows another button or profile. An open macro stays open.</summary>
    public void Reload()
    {
        if (Editor != null) return;
        // It may have a new name.
        _button = _find(_button.Id);
        _macro = _model.Config.FindMacro(Action?.MacroId);
        Load();
    }

    void Set(ButtonAction? action)
    {
        // The word or sound was deleted, or the open profile has none.
        if (_button.Id.Length == 0) return;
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

    void Go(Place place)
    {
        _shortcut?.Stop();
        _place = place;
        Reload();
        OpenChanged?.Invoke();
    }

    /// <summary>Everything the chosen button can do, as a menu.</summary>
    public MenuFlyout BuildMenu()
    {
        var a = Action;
        MenuItem Item(string text, bool chosen, Action pick)
        {
            // A plain text block, because a menu header would swallow underscores.
            var item = new MenuItem { Header = new TextBlock { Text = text, MaxWidth = 320, TextTrimming = TextTrimming.CharacterEllipsis } };
            if (chosen) item.Icon = new TextBlock { Text = "✓" };
            item.Click += (_, _) => pick();
            return item;
        }
        MenuItem Sub(string text, bool chosen, IEnumerable<object> items, int columns = 1)
        {
            var sub = new MenuItem { Header = text, IsEnabled = !_button.Locked };
            if (chosen) sub.Icon = new TextBlock { Text = "✓" };
            if (columns > 1) sub.ItemsPanel = new FuncTemplate<Panel?>(() => new UniformGrid { Columns = columns });
            foreach (var i in items) sub.Items.Add(i);
            return sub;
        }
        MenuItem Keys(string text, IReadOnlyList<string> ids, int columns) =>
            Sub(text, a?.Kind == ActionKind.Key && ids.Contains(a.Key ?? ""), ids.Select(id =>
                Item(KeyLabels.InMacro(id), a?.Kind == ActionKind.Key && a.Key == id, () => Set(new() { Kind = ActionKind.Key, Key = id }))), columns);

        var disable = Item("Disable", a?.Kind == ActionKind.Disabled, () => Set(new() { Kind = ActionKind.Disabled }));
        disable.IsEnabled = !_button.Locked;
        bool own = a?.Kind == ActionKind.Shortcut && !MacroText.Shortcuts.Any(s => s.Keys.SequenceEqual(a.Shortcut ?? []));
        // Opens the macro list, where one is picked, made, deleted, renamed or edited.
        var macro = Item("Macro", a?.Kind == ActionKind.Macro, () => Go(Place.Macros));
        macro.IsEnabled = !_button.Locked;

        var menu = new MenuFlyout();
        object[] items =
        [
            Item($"Default ({MacroText.Lower(_button.Default)})", a == null, () => Set(null)),
            disable,
            macro,
            Sub("Media buttons", a?.Kind == ActionKind.Media, MacroText.MediaActions.Select(m =>
                Item(m.Name, a?.Kind == ActionKind.Media && (a.Media ?? MediaAction.PlayPause) == m.Value, () => Set(new() { Kind = ActionKind.Media, Media = m.Value })))),
            Sub("Shortcuts", a?.Kind == ActionKind.Shortcut,
            [
                .. MacroText.Shortcuts.Select(s => Item($"{s.Name} ({MacroText.Keys(s.Keys)})", a?.Kind == ActionKind.Shortcut && s.Keys.SequenceEqual(a.Shortcut ?? []),
                    () => Set(new() { Kind = ActionKind.Shortcut, Shortcut = [.. s.Keys] }))),
                new Separator(),
                Item("Your own shortcut", own, () => Go(Place.Shortcut))
            ]),
            Sub("Key", a?.Kind == ActionKind.Key,
            [
                Keys("Alphabet", MacroText.Letters(), 5),
                Keys("Numbers", MacroText.Numbers(), 5),
                Sub("Special", a?.Kind == ActionKind.Key && !MacroText.Letters().Concat(MacroText.Numbers()).Contains(a.Key),
                    MacroText.SpecialKeys().Select(g => Keys(g.Name, g.Keys, g.Keys.Count > 12 ? 4 : 1)))
            ]),
            Sub("Mouse click", a?.Kind == ActionKind.Click, Enum.GetValues<MouseButton>().Select(b =>
                Item(b.ToString(), a?.Kind == ActionKind.Click && (a.Button ?? MouseButton.Left) == b, () => Set(new() { Kind = ActionKind.Click, Button = b }))))
        ];
        foreach (var i in items) menu.Items.Add(i);
        if (_button.Locked) menu.Items.Add(new MenuItem { Header = "Left click can't be changed, so the mouse always works", IsEnabled = false });
        return menu;
    }

    /// <summary>Opens the menu at a point of the picture.</summary>
    public void ShowMenu(Control picture, Point at, Control? passThrough = null)
    {
        if (IsOpen) return;
        // The menu lets clicks through to what is inside this control, not to the control itself, and nothing else closes it then.
        var through = passThrough ?? picture.GetVisualParent() as Control ?? picture;
        if (_closesMenu.Add(through)) through.AddHandler(PointerPressedEvent, (_, _) => CloseMenu(), RoutingStrategies.Tunnel, true);
        CloseMenu();
        var menu = _menu = BuildMenu();
        menu.Placement = PlacementMode.AnchorAndGravity;
        menu.PlacementAnchor = PopupAnchor.TopLeft;
        menu.PlacementGravity = PopupGravity.BottomRight;
        (menu.HorizontalOffset, menu.VerticalOffset) = (at.X, at.Y);
        // One click is enough to go on to another button.
        menu.OverlayInputPassThroughElement = through;
        menu.ShowAt(picture);
    }

    public void CloseMenu()
    {
        _menu?.Hide();
        _menu = null;
    }

    public void Load()
    {
        if (Editor != null) return;
        _shortcut = null;
        Content = _place switch
        {
            Place.Macros => Page("Macros", MacroPage()),
            Place.Shortcut => Page("Your own shortcut", ShortcutPage()),
            _ => null
        };
    }

    Control Page(string title, Control content)
    {
        var top = Ui.Row(Ui.Button("← Back", () => Go(Place.Picture)), Ui.Heading($"{title}: {_button.Name}"));
        var grid = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 12, Children = { top, content } };
        Grid.SetRow(content, 1);
        return Ui.Card(grid);
    }

    /// <summary>Which buttons play a macro, over all profiles and devices.</summary>
    List<string> UsersOf(Macro m) =>
        [.. from p in _model.Config.Profiles
            from d in p.Buttons
            from b in d.Value
            where b.Value.Kind == ActionKind.Macro && b.Value.MacroId == m.Id
            select $"{AppModel.ButtonName(p, d.Key, b.Key)} ({p.Name})"];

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

    /// <summary>Opens the macro of the chosen button, or a new one.</summary>
    public void EditMacro()
    {
        if (_model.Config.FindMacro(Action is { Kind: ActionKind.Macro } a ? a.MacroId : null) is { } m) Edit(m);
        else Create();
    }

    void Edit(Macro m, Action? closed = null)
    {
        _macro = m;
        Editor = new MacroEditor(_model, m);
        Editor.Closed += () =>
        {
            closed?.Invoke();
            Editor = null;
            Reload();
            OpenChanged?.Invoke();
        };
        Content = Editor;
        OpenChanged?.Invoke();
    }

    Control ShortcutPage()
    {
        _shortcut = new ShortcutPicker(Action is { Kind: ActionKind.Shortcut } a ? a.Shortcut : null,
            v => Set(v.Count == 0 ? null : new() { Kind = ActionKind.Shortcut, Shortcut = v }));
        return Ui.Column(Ui.Hint("Press the keys of the shortcut together, or add them one by one."), _shortcut);
    }

    public void StopCapture()
    {
        CloseMenu();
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
