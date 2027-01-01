using Avalonia.Controls;
using Avalonia.Input;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Which page of ClipMacro the shortcuts are for: the one that was used last.</summary>
/// <param name="changed">Called when the shortcuts may have to be taken, or left to other programs.</param>
sealed class ClipParts(Action changed)
{
    /// <summary>Those in sight, and those that record out of sight. The one that was used last is at the end.</summary>
    readonly List<ClipPart> _parts = [];

    /// <summary>The keys are left to other programs when there is none.</summary>
    public bool Any => _parts.Count > 0;

    /// <summary>A page came into sight or is used now.</summary>
    public void Use(ClipPart part)
    {
        if (_parts.LastOrDefault() == part) return;
        bool any = Any;
        _parts.Remove(part);
        _parts.Add(part);
        if (!any) changed();
    }

    /// <summary>A page came into sight or went away, or its recording started or ended.</summary>
    public void Set(ClipPart part, bool on)
    {
        if (on == _parts.Contains(part)) return;
        bool any = Any;
        // One that only records is not the one that is used.
        if (on) _parts.Insert(0, part);
        else _parts.Remove(part);
        if (any != Any) changed();
    }

    public void OnHotKey(HotKeys.Use use)
    {
        // Stop and Pause also reach what goes on in another window.
        var part = use is HotKeys.Use.ClipStop or HotKeys.Use.ClipPause ? _parts.LastOrDefault(p => p.Active) : _parts.LastOrDefault();
        part?.OnHotKey(use);
    }
}

/// <summary>The settings of ClipMacro: general ones, recording and playing, and the shortcuts, each on a tab. Changes are kept as they are made.</summary>
public sealed class ClipSettingsWindow : Dialog
{
    internal const string WhenKeysWork = "Works while ClipMacro is open or records, also inside another program. The other program does not get the key then.";

    readonly Dictionary<HotKeys.Use, ShortcutPicker> _pickers = [];

    public ClipSettingsWindow(AppModel model, IReadOnlyList<string> inputs, IReadOnlyList<string> outputs) : base("ClipMacro settings", false, "Close")
    {
        var general = new ContentControl();
        void Load() => general.Content = Ui.Column(AudioSettings.ClipGeneral(model, general, Load));
        Load();
        // Not from ClipMacro's page, so that its own list of devices follows a choice that is made here.
        var audio = new ContentControl();
        audio.Content = Ui.Column(AudioSettings.ClipSound(model, inputs, outputs, audio));
        static TabItem Tab(string name, Control body) => new() { Header = name, FontSize = 16, Content = new ScrollViewer { Content = body, FontSize = 14 } };
        var tabs = new TabControl { Width = 560, Height = 570, Padding = new Avalonia.Thickness(0, 14, 0, 0), Items = { Tab("General", general), Tab("Audio", audio), Tab("Shortcuts", Keys(model)) } };
        void StopPickers()
        {
            foreach (var p in _pickers.Values) p.Stop();
        }
        // Choices inside a tab come here too.
        tabs.SelectionChanged += (_, e) => { if (e.Source == tabs) StopPickers(); };
        SetBody(tabs);
        // A shortcut that is chosen here must not run what it is for.
        var aside = model.Recorder.StepAside();
        Closed += (_, _) =>
        {
            StopPickers();
            aside.Dispose();
        };
    }

    Control Keys(AppModel model)
    {
        var note = Ui.Hint("");
        Control Picker(HotKeys.Use use)
        {
            Action? room = null;
            var p = new ShortcutPicker(Shortcuts.Keys(model.Config, use), keys =>
            {
                room?.Invoke();
                Shortcuts.Set(model.Config, use, keys);
                model.Touch();
                note.Text = Shortcuts.Shape(keys);
                // Making room for one can change another.
                foreach (var (u, other) in _pickers) other.Show(Shortcuts.Keys(model.Config, u));
            }, async keys => (room = await Shortcuts.MakeRoom(model.Config, this, keys, Shortcuts.Keys(model.Config, use))) != null);
            ToolTip.SetTip(p, Shortcuts.About(use));
            _pickers[use] = p;
            return Ui.Field(Shortcuts.NameOf(use), p);
        }
        return Ui.Column([note, ShortcutRow.StopAll(model), .. Shortcuts.OfClips.Select(Picker),
            Ui.Hint("These work while ClipMacro is open or records, also inside another program. The other program does not get the key then. With several windows they are for the one that you used last. "
                + "Play plays the selection, or from the cursor when nothing is selected.")]);
    }

    protected override void OnKey(KeyEventArgs e, bool down)
    {
        foreach (var p in _pickers.Values) p.OnKey(e, down);
    }
}
