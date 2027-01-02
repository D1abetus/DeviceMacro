using Avalonia.Controls;

namespace DeviceMacro.App;

/// <summary>Copy, Cut, Paste, Clear, Undo and Select all as small pictures in a row, for the pages whose keys are chosen many at a time.</summary>
sealed class KeyTools : StackPanel
{
    readonly Button _copy, _cut, _paste, _clear, _undo;

    public KeyTools(Action copy, Action cut, Action paste, Action clear, Action undo, Action all)
    {
        (Orientation, Spacing) = (Avalonia.Layout.Orientation.Horizontal, 3);
        _copy = ClipTools.Tool("Copy", ClipTools.Copy, "Ctrl+C", copy);
        _cut = ClipTools.Tool("Cut", ClipTools.Cut, "Ctrl+X", cut);
        _paste = ClipTools.Tool("Paste", ClipTools.Paste, "Ctrl+V", paste);
        _clear = ClipTools.Tool("Clear", ClipTools.Delete, "Takes away what the chosen ones do and how they look (Delete)", clear);
        _undo = ClipTools.Tool("Undo", ClipTools.Undo, "Ctrl+Z", undo);
        Children.AddRange([_copy, _cut, _paste, _clear, _undo, ClipTools.Tool("Select all", ClipTools.SelectAll, "Ctrl+A", all)]);
    }

    /// <param name="any">Something is chosen for at least one of the keys.</param>
    public void Show(bool any, bool canPaste, bool canUndo) =>
        (_copy.IsEnabled, _cut.IsEnabled, _clear.IsEnabled, _paste.IsEnabled, _undo.IsEnabled) = (any, any, any, canPaste, canUndo);
}
