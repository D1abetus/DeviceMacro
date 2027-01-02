using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The shortcut that starts and stops VoiceMacro or SoundMacro: on or off, and a button to change it.</summary>
public sealed class ListenShortcut : UserControl
{
    readonly AppModel _model;
    readonly bool _voice;
    readonly CheckBox _on = new();
    readonly TextBlock _clash = ShortcutRow.Clash();

    public ListenShortcut(AppModel model, bool voice)
    {
        (_model, _voice) = (model, voice);
        ToolTip.SetTip(_on, "It works also inside a game. Other programs don't get the key then.");
        _on.IsCheckedChanged += (_, _) =>
        {
            bool on = _on.IsChecked == true;
            if (on == IsOn(model.Config, voice)) return;
            if (voice) model.Config.VoiceKey = on;
            else model.Config.SoundKey = on;
            model.Touch();
        };
        Content = Ui.Row(_on, ChangeButton(model, voice, "Change"), _clash);
        Show();
        AttachedToVisualTree += (_, _) => { model.Changed += Show; Show(); };
        DetachedFromVisualTree += (_, _) => model.Changed -= Show;
    }

    /// <summary>Opens the window where the shortcut is changed.</summary>
    public static Button ChangeButton(AppModel model, bool voice, string text)
    {
        var change = new Button { Content = text };
        Avalonia.Automation.AutomationProperties.SetName(change, $"Change the {PartName(voice)} shortcut");
        change.Click += (_, _) => _ = new ListenShortcutWindow(model, voice).Open(change);
        return change;
    }

    public static string PartName(bool voice) => voice ? "VoiceMacro" : "SoundMacro";
    public static List<string> Keys(Config c, bool voice) => voice ? c.VoiceKeys : c.SoundKeys;
    /// <summary>It listens only while the shortcut is held down. VoiceMacro has the choice.</summary>
    public static bool Holds(Config c, bool voice) => voice && c.VoiceHold;
    static bool IsOn(Config c, bool voice) => voice ? c.VoiceKey : c.SoundKey;

    /// <summary>The shortcut in words, or null when there is none in use.</summary>
    public static string? InUse(Config c, bool voice) => IsOn(c, voice) && HotKeys.Parse(Keys(c, voice)) != null ? MacroText.Keys(Keys(c, voice)) : null;

    void Show()
    {
        var keys = Keys(_model.Config, _voice);
        _on.Content = keys.Count == 0 ? "No shortcut" : Holds(_model.Config, _voice) ? $"Listens while {MacroText.Keys(keys)} is held down" : $"{MacroText.Keys(keys)} starts and stops";
        _on.IsEnabled = keys.Count > 0;
        _on.IsChecked = IsOn(_model.Config, _voice);
        _clash.Text = IsOn(_model.Config, _voice) ? Shortcuts.Problem(_model.Config, keys, keys, true) : "";
    }
}

/// <summary>One of the shortcuts of the Macro Recorder or ClipMacro, and a button to change it.</summary>
public sealed class ShortcutRow : UserControl
{
    public ShortcutRow(AppModel model, HotKeys.Use use)
    {
        var now = new TextBlock { MinWidth = 90, FontWeight = FontWeight.SemiBold };
        var clash = Clash();
        var change = ChangeButton(model, use);
        change.Content = "Change";
        Content = Ui.Row(now, change, clash);
        void Show()
        {
            var keys = Shortcuts.Keys(model.Config, use);
            now.Text = keys.Count == 0 ? "No shortcut" : MacroText.Keys(keys);
            clash.Text = Shortcuts.Problem(model.Config, keys, keys, true);
        }
        Show();
        AttachedToVisualTree += (_, _) => { model.Changed += Show; Show(); };
        DetachedFromVisualTree += (_, _) => model.Changed -= Show;
    }

    /// <summary>A button that opens the window where the shortcut is changed.</summary>
    public static Button ChangeButton(AppModel model, HotKeys.Use use)
    {
        var change = new Button();
        bool clips = Shortcuts.OfClips.Contains(use);
        Avalonia.Automation.AutomationProperties.SetName(change, $"Change the shortcut: {(clips ? Shortcuts.FullName(use) : Shortcuts.NameOf(use))}");
        change.Click += (_, _) => Change(model, use, change);
        return change;
    }

    /// <summary>Opens the window where the shortcut is changed.</summary>
    public static void Change(AppModel model, HotKeys.Use use, Control from)
    {
        bool clips = Shortcuts.OfClips.Contains(use);
        if (Shortcuts.OfScreen.Contains(use))
        {
            _ = new ShortcutWindow(model, Shortcuts.NameOf(use), () => Shortcuts.Keys(model.Config, use), keys => Shortcuts.Set(model.Config, use, keys),
                $"{Shortcuts.About(use)} Works in every program and game while DeviceMacro is running, also from the tray. The picture opens in ImageMacro and is copied. Windows' own shortcuts, such as Win + Shift + S, can be used too: Windows does not get them then.", "ImageMacro shortcut").Open(from);
            return;
        }
        _ = new ShortcutWindow(model, Shortcuts.NameOf(use), () => Shortcuts.Keys(model.Config, use), keys => Shortcuts.Set(model.Config, use, keys), $"{Shortcuts.About(use)} " + (use == HotKeys.Use.StopAll
            ? "The same shortcut is used in every part of the app. The key does not reach other programs."
            : use is HotKeys.Use.Wheel or HotKeys.Use.AutoClick ? "The key does not reach other programs then." : clips ? ClipSettingsWindow.WhenKeysWork : "Works while a macro is open in the Macro Recorder, also inside another program. The other program does not get the key then."), clips ? "ClipMacro shortcut" : use == HotKeys.Use.StopAll ? "Stop all macros" : use is HotKeys.Use.Wheel or HotKeys.Use.AutoClick ? "Shortcut" : null).Open(from);
    }

    /// <summary>The shortcut of Stop all macros, for the settings of each part. It is the same one everywhere.</summary>
    public static Control StopAll(AppModel model) => Ui.Field("Stop all macros, in every part of the app", new ShortcutRow(model, HotKeys.Use.StopAll));

    internal static TextBlock Clash() => new() { Foreground = new SolidColorBrush(Color.Parse("#E0A030")), TextWrapping = TextWrapping.Wrap, MaxWidth = 430 };
}

/// <summary>Asks for one shortcut. It is kept as it is chosen.</summary>
public class ShortcutWindow : Dialog
{
    readonly ShortcutPicker _picker;

    /// <param name="set">Takes the new keys, and answers what else changed because of them, or nothing.</param>
    public ShortcutWindow(AppModel model, string label, Func<List<string>> now, Func<List<string>, string> set, string about, string? title = null, Control? more = null) : base(title ?? "Macro Recorder shortcut", false, "Close")
    {
        var problem = Ui.Hint("");
        Action? room = null;
        _picker = new ShortcutPicker(now(), keys =>
        {
            room?.Invoke();
            problem.Text = $"{Shortcuts.Shape(keys)} {set(keys)}".Trim();
            model.Touch();
        }, async keys => (room = await Shortcuts.MakeRoom(model.Config, this, keys, now())) != null);
        var hint = Ui.Hint(about);
        (hint.Width, problem.Width) = (530, 530);
        var body = Ui.Column(Ui.Field(label, _picker), problem, hint);
        if (more != null) body.Children.Add(more);
        SetBody(body);
        // The shortcut that is chosen here must not start anything yet.
        var aside = model.Recorder.StepAside();
        _picker.HearAll(model, this);
        Closed += (_, _) =>
        {
            _picker.Stop();
            aside.Dispose();
        };
    }

    protected override void OnKey(KeyEventArgs e, bool down) => _picker.OnKey(e, down);
}

/// <summary>Asks for the shortcut of VoiceMacro or SoundMacro.</summary>
public sealed class ListenShortcutWindow(AppModel model, bool voice) : ShortcutWindow(model, voice ? "Shortcut of VoiceMacro" : "Start and stop SoundMacro", () => ListenShortcut.Keys(model.Config, voice), keys =>
{
    var c = model.Config;
    // Someone who chooses a key wants to use it, also when the shortcut had been turned off.
    if (voice) (c.VoiceKeys, c.VoiceKey) = (keys, c.VoiceKey || keys.Count > 0);
    else (c.SoundKeys, c.SoundKey) = (keys, c.SoundKey || keys.Count > 0);
    return "";
}, $"{(voice ? "Works" : "Starts and stops listening,")} also inside a game. The key does not reach other programs while there is something to listen for.", $"{ListenShortcut.PartName(voice)} shortcut",
    voice ? Ui.Column(HowItWorks(model), ShortcutRow.StopAll(model)) : ShortcutRow.StopAll(model))
{
    static Control HowItWorks(AppModel model)
    {
        var how = Ui.Choice<bool>([("Press: one press starts listening, the next one stops", false), ("Hold: listens only while the key is down", true)], model.Config.VoiceHold, hold =>
        {
            model.Config.VoiceHold = hold;
            model.Touch();
        });
        Avalonia.Automation.AutomationProperties.SetName(how, "How the shortcut works");
        var about = Ui.Hint("With Hold the microphone is closed until you press the key. What you said is still recognized after you let go, and its macro plays to the end. The Listen button listens all the time, as before.");
        about.Width = 530;
        return Ui.Column(Ui.Field("How the shortcut works", how), about);
    }
}
