using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace DeviceMacro.App;

/// <summary>What the keyboard and the right mouse button do to the chosen buttons of a device.</summary>
sealed class KeyMenu(Action copy, Action cut, Action paste, Action undo, Action selectAll, Action clear)
{
    MenuFlyout? _open;

    /// <summary>A key pressed while the menu is open.</summary>
    public event Action<KeyEventArgs>? KeyPressed;

    /// <summary>An open menu has the focus and the window does not see its keys, so they are heard from the menu itself.</summary>
    public static void Listen(MenuFlyout menu, Action<KeyEventArgs> pressed) => menu.Opened += (_, _) =>
        menu.Items.OfType<MenuItem>().FirstOrDefault()?.FindAncestorOfType<MenuFlyoutPresenter>()?.AddHandler(InputElement.KeyDownEvent, (_, e) => pressed(e), RoutingStrategies.Tunnel);

    /// <param name="any">Something is chosen for at least one of the keys, so there is something to copy.</param>
    public void Show(Control view, Point at, bool any, bool canPaste, bool canUndo)
    {
        Close();
        var menu = _open = new MenuFlyout { Placement = PlacementMode.AnchorAndGravity, PlacementAnchor = PopupAnchor.TopLeft, PlacementGravity = PopupGravity.BottomRight };
        void Item(string text, Key key, KeyModifiers with, bool on, Action act)
        {
            var item = new MenuItem { Header = text, InputGesture = new KeyGesture(key, with), IsEnabled = on };
            item.Click += (_, _) => act();
            menu.Items.Add(item);
        }
        Item("Undo", Key.Z, KeyModifiers.Control, canUndo, undo);
        menu.Items.Add(new Separator());
        Item("Copy", Key.C, KeyModifiers.Control, any, copy);
        Item("Cut", Key.X, KeyModifiers.Control, any, cut);
        Item("Paste", Key.V, KeyModifiers.Control, canPaste, paste);
        Item("Clear", Key.Delete, KeyModifiers.None, any, clear);
        menu.Items.Add(new Separator());
        Item("Select all", Key.A, KeyModifiers.Control, true, selectAll);
        (menu.HorizontalOffset, menu.VerticalOffset) = (at.X, at.Y);
        Listen(menu, e => KeyPressed?.Invoke(e));
        menu.ShowAt(view);
    }

    public bool Shows => _open?.IsOpen == true;

    public void Close()
    {
        _open?.Hide();
        _open = null;
    }

    /// <summary>The choice that a pressed key makes, or null.</summary>
    public Action? For(KeyEventArgs e) => (e.Key, e.KeyModifiers) switch
    {
        (Key.C, KeyModifiers.Control) => copy,
        (Key.X, KeyModifiers.Control) => cut,
        (Key.V, KeyModifiers.Control) => paste,
        (Key.Z, KeyModifiers.Control) => undo,
        (Key.A, KeyModifiers.Control) => selectAll,
        (Key.Delete, KeyModifiers.None) => clear,
        _ => null
    };
}
