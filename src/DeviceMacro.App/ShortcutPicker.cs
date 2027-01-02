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
    readonly Func<List<string>, Task<bool>>? _allow;
    /// <summary>What is shown, and what was given on last.</summary>
    List<string> _keys, _given;

    public bool Listening { get => _listening; private set => _listening = value; }
    /// <summary>Read from the thread of the keyboard too.</summary>
    volatile bool _listening;

    /// <param name="allow">Asked before the keys are given on, once all of them are up again. False brings the old ones back.</param>
    public ShortcutPicker(IEnumerable<string>? keys, Action<List<string>> set, Func<List<string>, Task<bool>>? allow = null)
    {
        _keys = _given = [.. keys ?? []];
        (_set, _allow) = (set, allow);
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
        if (_allow == null) _set([.. _keys]);
        Load();
        if (!Listening) _ = Offer();
    }

    async Task Offer()
    {
        if (_allow == null) return;
        List<string> wanted = _keys, before = _given;
        _given = wanted;
        if (await _allow([.. wanted])) _set([.. wanted]);
        else _keys = _given = before;
        Load();
    }

    /// <summary>Shows a shortcut that was changed elsewhere.</summary>
    public void Show(IEnumerable<string> keys)
    {
        _keys = _given = [.. keys];
        Load();
    }

    public void Stop()
    {
        if (!Listening) return;
        Listening = false;
        _held.Clear();
        // Keys that are still down have not been chosen.
        if (_allow != null) _keys = _given;
        Load();
    }

    /// <summary>Called before any control sees the key.</summary>
    public void OnKey(KeyEventArgs e, bool down)
    {
        if (!Listening) return;
        e.Handled = true;
        string id = MacroEditor.KeyId(e.PhysicalKey);
        if (InputKeys.Find(id) == null) return;
        Key(id, down);
    }

    /// <summary>While the keys are asked for, Windows does not get them. Otherwise Win + Shift + S would open its own tool, and Win the Start menu.</summary>
    public void HearAll(AppModel model, Window window)
    {
        if (model.Watcher is not { } watcher) return;
        bool front = window.IsActive;
        window.Activated += (_, _) => front = true;
        window.Deactivated += (_, _) => front = false;
        var mine = new HashSet<string>();
        IDisposable? watch = null;
        window.Opened += (_, _) => watch = watcher.Watch(true, false, e =>
        {
            if (e.Key is not { } id || InputKeys.Find(id) == null) return false;
            // What went down here also goes up here.
            bool takes;
            lock (mine) takes = e.Down ? front && Listening && (mine.Add(id) || true) : mine.Remove(id);
            if (takes) Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (Listening) Key(id, e.Down); });
            return takes;
        });
        window.Closed += (_, _) => watch?.Dispose();
    }

    void Key(string id, bool down)
    {
        bool first = _held.Count == 0;
        if (down ? !_held.Add(id) : !_held.Remove(id)) return;
        if (down) Change(first ? [id] : _keys.Append(id));
        else if (_held.Count == 0)
        {
            Listening = false;
            Load();
            _ = Offer();
        }
    }
}
