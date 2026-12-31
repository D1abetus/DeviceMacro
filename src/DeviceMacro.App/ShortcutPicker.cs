using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Sets a shortcut by pressing it, or key by key from a list.</summary>
public sealed class ShortcutPicker : UserControl
{
    readonly HashSet<string> _held = [];
    readonly Action<List<string>> _set;
    List<string> _keys;

    public bool Listening { get; private set; }

    public ShortcutPicker(IEnumerable<string>? keys, Action<List<string>> set)
    {
        _keys = [.. keys ?? []];
        _set = set;
        Load();
    }

    void Load()
    {
        var ids = InputKeys.All.Select(k => k.Id).ToArray();
        var more = new ComboBox { PlaceholderText = "Add a key", MinWidth = 130, ItemsSource = ids.Select(KeyLabels.InMacro).ToArray() };
        ToolTip.SetTip(more, "For keys that Windows keeps for itself, such as Win and Print Screen");
        more.SelectionChanged += (_, _) =>
        {
            if (more.SelectedIndex >= 0 && !_keys.Contains(ids[more.SelectedIndex])) Change(_keys.Append(ids[more.SelectedIndex]));
        };
        Content = Ui.Row(
            new TextBlock { Text = Listening ? "Press the keys together now" : MacroText.Keys(_keys), FontWeight = FontWeight.SemiBold, MinWidth = 180 },
            Ui.Button(Listening ? "Cancel" : "Set by pressing keys", () =>
            {
                bool start = !Listening;
                Stop();
                Listening = start;
                Load();
            }),
            more,
            Ui.Button("Clear", () => Change([])));
    }

    void Change(IEnumerable<string> keys)
    {
        _keys = keys.OrderBy(k => InputKeys.IsModifier(k) ? 0 : 1).ToList();
        _set([.. _keys]);
        Load();
    }

    /// <summary>Shows a shortcut that was changed elsewhere.</summary>
    public void Show(IEnumerable<string> keys)
    {
        _keys = [.. keys];
        Load();
    }

    public void Stop()
    {
        if (!Listening) return;
        Listening = false;
        _held.Clear();
        Load();
    }

    /// <summary>Called before any control sees the key.</summary>
    public void OnKey(KeyEventArgs e, bool down)
    {
        if (!Listening) return;
        e.Handled = true;
        string id = MacroEditor.KeyId(e.PhysicalKey);
        if (InputKeys.Find(id) == null) return;
        bool first = _held.Count == 0;
        if (down ? !_held.Add(id) : !_held.Remove(id)) return;
        if (down) Change(first ? [id] : _keys.Append(id));
        else if (_held.Count == 0) Stop();
    }
}
