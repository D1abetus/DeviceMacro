using Avalonia.Controls;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The menu of the icon by the clock: the parts of the app, the button that stops all macros, the profile, listening and batteries.</summary>
sealed class TrayMenu
{
    readonly AppModel _model;
    readonly Action<string?> _open;
    readonly Action _quit;
    string? _shown;
    bool _asked;

    public NativeMenu Menu { get; } = new();

    /// <param name="open">Opens the window, with a part of the app or with what was open.</param>
    public TrayMenu(AppModel model, Action<string?> open, Action quit)
    {
        (_model, _open, _quit) = (model, open, quit);
        model.Changed += Later;
        model.Reloaded += Later;
        model.Batteries.Changed += Later;
        model.DeviceAdded += d => d.StatusChanged += _ => Later();
        foreach (var d in model.Devices) d.StatusChanged += _ => Later();
        if (model.Voice != null) model.Voice.StateChanged += Later;
        if (model.Sound != null) model.Sound.StateChanged += Later;
        Load();
    }

    /// <summary>Many things change at the same time, and from other threads too.</summary>
    void Later()
    {
        if (_asked) return;
        _asked = true;
        Dispatcher.UIThread.Post(Load, DispatcherPriority.Background);
    }

    internal void Load()
    {
        _asked = false;
        var c = _model.Config;
        string stop = Shortcuts.With("Stop all macros", Shortcuts.Keys(c, HotKeys.Use.StopAll));
        var common = _model.CommonProfile;
        var batteries = _model.BatteriesOf(null).Select(b => $"{b.Name}: {b.Level.Percent}%{(b.Level.Charging ? ", charging" : "")}").ToList();
        bool? voice = _model.Voice is { } v ? v.State != ListenState.Off : null, sound = _model.Sound is { } s ? s.State != ListenState.Off : null;
        // The menu can be open, so it is made again only when something in it is different.
        string now = string.Join("\n", [stop, c.Profiles.IndexOf(common!).ToString(), $"{voice} {sound}", .. c.Profiles.Select(p => p.Name), "", .. batteries]);
        if (now == _shown) return;
        _shown = now;

        NativeMenuItem Item(string text, Action act)
        {
            var i = new NativeMenuItem(text);
            i.Click += (_, _) => act();
            return i;
        }
        NativeMenuItem Listening(string part, bool on, HotKeys.Use use)
        {
            var i = Item($"{part} listens", () =>
            {
                _model.OnHotKey(use);
                // Windows may have changed the mark by itself, and nothing else would correct it.
                _shown = null;
                Later();
            });
            (i.ToggleType, i.IsChecked) = (NativeMenuItemToggleType.CheckBox, on);
            return i;
        }
        var profiles = new NativeMenu();
        foreach (var (n, p) in c.Profiles.Index())
        {
            var i = Item(p.Name, () =>
            {
                _model.Select(n);
                _shown = null;
                Later();
            });
            (i.ToggleType, i.IsChecked) = (NativeMenuItemToggleType.Radio, p == common);
            profiles.Items.Add(i);
        }
        var items = new List<NativeMenuItemBase> { Item("Open DeviceMacro", () => _open(null)), Item(stop, _model.StopMacros), new NativeMenuItemSeparator() };
        items.AddRange(AppCards.Names(_model).Select(name => Item(name, () => _open(name))));
        items.Add(new NativeMenuItemSeparator());
        items.Add(new NativeMenuItem($"Profile: {common?.Name ?? "several"}") { Menu = profiles });
        if (sound is { } hears) items.Add(Listening("SoundMacro", hears, HotKeys.Use.Sound));
        if (voice is { } listens) items.Add(Listening("VoiceMacro", listens, HotKeys.Use.Voice));
        if (batteries.Count > 0) items.Add(new NativeMenuItemSeparator());
        items.AddRange(batteries.Select(b => new NativeMenuItem(b) { IsEnabled = false }));
        items.Add(new NativeMenuItemSeparator());
        items.Add(Item("Quit", _quit));
        Menu.Items.Clear();
        foreach (var i in items) Menu.Items.Add(i);
    }
}
