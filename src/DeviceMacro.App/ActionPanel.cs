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
    ShortcutPicker? _shortcut;
    MenuFlyout? _menu;
    readonly HashSet<Control> _closesMenu = [];

    /// <summary>For a device with pages: those that a button can open, by name and id.</summary>
    public Func<IEnumerable<(string Name, string Page)>>? Pages { get; init; }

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

    void Use(Macro m) => Set(new() { Kind = ActionKind.Macro, MacroId = m.Id });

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
        if (Pages != null)
            menu.Items.Insert(3, Sub("Go to page", a?.Kind == ActionKind.Page, Pages().Select(p =>
                Item(p.Name, a?.Kind == ActionKind.Page && a.Page == p.Page, () => Set(new() { Kind = ActionKind.Page, Page = p.Page })))));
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

    Control MacroPage()
    {
        var page = new MacroFolderPage(_model, _model.Config.FolderFor(_device), () => _model.Config.FindMacro(Action is { Kind: ActionKind.Macro } a ? a.MacroId : null));
        page.Used += m => { if (m != null) Use(m); else Set(null); };
        page.OpenRequested += (m, made) => { if (made) Made(m); else Edit(m); };
        return page;
    }

    /// <summary>A new macro is for the button that is being set up.</summary>
    void Made(Macro m)
    {
        var before = Action;
        var profile = _model.Profile;
        string name = m.Name;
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

    /// <summary>Opens the macro folder of this device, to pick or make a macro for the chosen button.</summary>
    public void OpenMacros() => Go(Place.Macros);

    /// <summary>Opens the macro of the chosen button, or the folder when it has none.</summary>
    public void EditMacro()
    {
        if (_model.Config.FindMacro(Action is { Kind: ActionKind.Macro } a ? a.MacroId : null) is { } m) Edit(m);
        else OpenMacros();
    }

    void Edit(Macro m, Action? closed = null)
    {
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
