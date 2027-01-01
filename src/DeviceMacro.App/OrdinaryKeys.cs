using Avalonia.Controls;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The keys that every keyboard has. All of them can be set, like G-keys.</summary>
public sealed class OrdinaryKeys : UserControl
{
    /// <summary>One for all keys, so that after a yes it stays away for a while also for the next key.</summary>
    public static readonly ChangeWarning Warning = new("This key will stop working as usual",
        "The key will only do what you choose here, in every program. You can't type its letter or use it as Enter, Ctrl or Shift until you change it back, so take care with keys that you need for passwords and shortcuts.\n\n"
        + "To change it back, click the key in the keyboard picture and choose Default. That needs only the mouse. Macros can still press the key. On the lock screen of Windows it works as usual.");

    static readonly Lighting Plain = new() { BaseColor = "#3D9BE9" };

    /// <summary>What the menu needs to know of a key.</summary>
    public static DeviceButton Button(string id) => id switch
    {
        "Profile" => new(id, "Profile key", "Next profile"),
        "Brightness" => new(id, "Brightness key", "Brightness of the lights"),
        "WinLock" => new(id, "Lock key", "Windows key on or off"),
        "Mute" => new(id, "Mute key", "Mute"),
        "MediaStop" => new(id, "Stop key", "Stop"),
        "MediaTrackPrevious" => new(id, "Previous key", "Previous track"),
        "MediaPlayPause" => new(id, "Play key", "Play or pause"),
        "MediaTrackNext" => new(id, "Next key", "Next track"),
        _ => $"Key {KeyLabels.InMacro(id == "IsoHash" ? "Backslash" : id)}" is var name ? new(id, name, name, Warning: Warning) : null!
    };

    public KeyboardView View { get; }
    public ButtonLife Life { get; }

    /// <param name="shown">Which of the special keys above the others this keyboard has.</param>
    public OrdinaryKeys(AppModel model, string device, ActionPanel buttons, string hint, params string[] shown)
    {
        View = new() { Lighting = () => Plain, OneKey = true, Shows = k => k.GNumber == 0 && !k.IsLightBar && (!KeyMap.IsSpecial(k.Id) || shown.Contains(k.Id)) };
        View.Follow(model, Life = new(model, device));
        View.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        View.SelectionChanged += () => { if (View.Selected.FirstOrDefault() is { } id) buttons.Pick(id); };
        View.KeyClicked += (_, at) => buttons.ShowMenu(View, at);
        buttons.ButtonChanged += id => { if (!View.Selected.Contains(id)) View.Select(KeyMap.IsKey(id) ? [id] : []); };
        model.LayoutChanged += () => View.SetLayout(model.Config.IsIso);
        var text = Ui.Hint(hint);
        text.Margin = new(0, 0, 0, 10);
        var grid = new Grid { RowDefinitions = new("Auto,*"), Children = { text, View } };
        Grid.SetRow(View, 1);
        Content = grid;
    }
}
