using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;

namespace DeviceMacro.App;

/// <summary>The menu that the right mouse button opens on the pads of a Launchpad and the keys of a Stream Deck.</summary>
static class KeyMenu
{
    /// <param name="any">Something is chosen for at least one of the keys, so there is something to copy.</param>
    public static MenuFlyout Show(Control view, Point at, bool any, bool canPaste, Action copy, Action cut, Action paste, Action clear)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.AnchorAndGravity, PlacementAnchor = PopupAnchor.TopLeft, PlacementGravity = PopupGravity.BottomRight };
        void Item(string text, Key key, KeyModifiers with, bool on, Action act)
        {
            var item = new MenuItem { Header = text, InputGesture = new KeyGesture(key, with), IsEnabled = on };
            item.Click += (_, _) => act();
            menu.Items.Add(item);
        }
        Item("Copy", Key.C, KeyModifiers.Control, any, copy);
        Item("Cut", Key.X, KeyModifiers.Control, any, cut);
        Item("Paste", Key.V, KeyModifiers.Control, canPaste, paste);
        menu.Items.Add(new Separator());
        Item("Clear", Key.Delete, KeyModifiers.None, any, clear);
        (menu.HorizontalOffset, menu.VerticalOffset) = (at.X, at.Y);
        menu.ShowAt(view);
        return menu;
    }
}
