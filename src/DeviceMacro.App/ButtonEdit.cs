using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>A picture of a device whose buttons are chosen by clicking them.</summary>
public interface IButtonPicture
{
    /// <summary>The chosen buttons that are in the picture. Empty when none can be chosen now.</summary>
    IReadOnlyList<string> Group { get; }
    void SelectAll();
    /// <summary>The right mouse button was pressed on a chosen button. Carries the place of the mouse.</summary>
    event Action<Point>? MenuAsked;
}

/// <summary>Copy, Cut, Paste, Clear, Undo and Select all for the buttons in the pictures of one device, from the keyboard and the right mouse button.</summary>
sealed class ButtonEdit
{
    readonly AppModel _model;
    readonly string _device;
    readonly ActionPanel _buttons;
    readonly List<IButtonPicture> _pictures = [];
    readonly KeyMenu _menu;

    public ButtonEdit(AppModel model, string device, ActionPanel buttons)
    {
        (_model, _device, _buttons) = (model, device, buttons);
        _menu = new(Copy, Cut, () => _ = Paste(), () => _ = buttons.Undo(), () => Picture?.SelectAll(), Clear);
        _menu.KeyPressed += OnKey;
        buttons.MenuKeyPressed += OnKey;
    }

    public void Add(IButtonPicture picture)
    {
        _pictures.Add(picture);
        picture.MenuAsked += at =>
        {
            _buttons.CloseMenu();
            _menu.Show((Control)picture, at, Chosen.Any(id => _buttons.ActionOf(id) != null), _model.CopiedButtons != null, _buttons.CanUndo);
        };
    }

    /// <summary>The picture in sight.</summary>
    IButtonPicture? Picture => _pictures.Find(p => ((Control)p).IsEffectivelyVisible && p.Group.Count > 0);
    IReadOnlyList<string> Chosen => Picture?.Group ?? [];

    public void OnKey(KeyEventArgs e)
    {
        if (e.Handled || _buttons.IsOpen || Picture is not Control view || TopLevel.GetTopLevel(view)?.FocusManager?.GetFocusedElement() is TextBox) return;
        if (_menu.For(e) is not { } act) return;
        _buttons.CloseMenu();
        _menu.Close();
        act();
        e.Handled = true;
    }

    public void Close() => _menu.Close();

    /// <summary>What was copied stays when nothing is set for the chosen buttons.</summary>
    void Copy()
    {
        if (Chosen.Any(id => _buttons.ActionOf(id) != null))
            _model.CopiedButtons = new(DeviceIds.KindOf(_device), [.. Chosen.Select(id => (id, _buttons.ActionOf(id)))]);
    }

    void Cut()
    {
        Copy();
        Clear();
    }

    /// <summary>Every chosen button does again what it does by itself.</summary>
    void Clear() => _buttons.Change([.. Chosen.Select(id => (id, (ButtonAction?)null))]);

    /// <summary>One copied button goes to every chosen one, also on another device. Many go back to their own places, for example in another profile.</summary>
    async Task Paste()
    {
        if (_model.CopiedButtons is not { } copied) return;
        bool one = copied.Buttons.Count == 1;
        if (!one && copied.Kind != DeviceIds.KindOf(_device))
        {
            _model.Say("Many buttons can only be pasted on the same kind of device. Copy one button to use it here.");
            return;
        }
        // A macro deleted meanwhile leaves nothing to do.
        static bool Gone(AppModel model, ButtonAction? a) => a?.Kind == ActionKind.Macro && model.Config.FindMacro(a.MacroId) == null;
        var all = (one ? Chosen.Select(id => (Id: id, copied.Buttons[0].Action)) : copied.Buttons.Select(b => (b.Id, b.Action))).Where(c => !Gone(_model, c.Action)).ToList();
        var fits = all.Where(c => _buttons.Takes(c.Id, c.Action)).ToList();
        if (!await _buttons.Accept([.. fits.Where(c => c.Action != null).Select(c => c.Id)])) return;
        _buttons.Change(fits);
        if (all.Count > fits.Count) _model.Say($"{AppModel.Count(all.Count - fits.Count, "button")} can't do what was copied, and stayed as before.");
    }
}
