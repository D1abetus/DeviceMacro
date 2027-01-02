using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Effect, speed, brightness and the color of the selected keys.</summary>
public sealed class LightsPanel : UserControl
{
    static readonly string[] Swatches =
        ["#FF0000", "#FF6A00", "#FFD000", "#3DFF00", "#00FF9D", "#00E5FF", "#00A3FF", "#1A2BFF", "#8A00FF", "#FF00C8", "#FFFFFF", "#000000"];

    readonly AppModel _model;
    readonly KeyboardSession _keyboard;
    readonly KeyboardView _view;
    readonly ColorSpectrum _shade = new() { Components = ColorSpectrumComponents.SaturationValue, Width = 300, Height = 150 };
    readonly ColorSlider _hue = new() { ColorModel = ColorModel.Hsva, ColorComponent = ColorComponent.Component1, Width = 300, IsAlphaVisible = false };
    readonly TextBox _hex = new() { Width = 110, MaxLength = 7 };
    readonly TextBlock _target = Ui.Heading("");
    readonly ComboBox _effect;
    readonly Slider _speed, _brightness, _rippleTime;
    readonly TextBlock _rippleTimeText = new() { Width = 70 };
    readonly Avalonia.Controls.ColorPicker _rippleColor;
    readonly Control _rippleField;
    readonly TextBlock _speedText = new() { Width = 70 }, _brightnessText = new() { Width = 70 };
    readonly Control _speedField, _colorSide, _twoColors, _meterColorField, _musicHint;
    readonly TextBlock _firstName = Caption(), _secondName = Caption(), _batteryKey = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly Avalonia.Controls.ColorPicker _first, _second, _meterColor;
    readonly ComboBox _meter;
    readonly Button _batterySet, _batteryNone;
    readonly TextBlock _colorNote = Ui.Hint("This effect picks its own colors. Choose Static, Breathing or Ripple to set colors yourself.");
    static TextBlock Caption() => new() { Foreground = Ui.Muted, FontSize = 12 };
    bool _loading;

    Lighting Light => _model.SettingsOf(_keyboard.Device).Lighting;

    static readonly (string, LightEffect)[] Effects =
    [
        ("Static", LightEffect.Static), ("Breathing", LightEffect.Breathing), ("Rainbow wave", LightEffect.Wave),
        ("Color cycle", LightEffect.Cycle), ("Ripple", LightEffect.Ripple), ("Wave from a press", LightEffect.PressWave),
        ("Gradient of two colors", LightEffect.Gradient), ("Rain", LightEffect.Rain), ("Stars", LightEffect.Stars), ("Fire", LightEffect.Fire), ("Music", LightEffect.Music), ("Lights off", LightEffect.Off)
    ];
    static readonly (string, KeyMeter)[] Meters =
        [("Their own colors", KeyMeter.None), ("Volume of the computer", KeyMeter.Volume), ("Timer of the Stream Deck", KeyMeter.Timer), ("CPU load", KeyMeter.Cpu), ("GPU load", KeyMeter.Gpu), ("Memory in use", KeyMeter.Ram)];

    /// <summary>What the two colors of an effect are, when they are not the colors of the keys.</summary>
    internal static (string First, string Second)? ColorsOf(LightEffect e) => e switch
    {
        LightEffect.Gradient => ("Color on the left", "Color on the right"),
        LightEffect.Rain => ("Color behind the rain", "Color of the drops"),
        LightEffect.Stars => ("Color of the sky", "Color of the stars"),
        LightEffect.Music => ("Color of low bars", "Color of high bars"),
        _ => null
    };

    public LightsPanel(AppModel model, KeyboardSession keyboard, KeyboardView view)
    {
        _keyboard = keyboard;
        _model = model;
        _view = view;

        _effect = Ui.Choice(Effects, Light.Effect, v => Change(() => Light.Effect = v));
        _speed = new Slider { Minimum = 0.5, Maximum = 15, Width = 220 };
        _speed.ValueChanged += (_, _) => Change(() => Light.Seconds = Math.Round(_speed.Value, 1));
        _brightness = new Slider { Minimum = 0, Maximum = 100, Width = 220 };
        _brightness.ValueChanged += (_, _) => Change(() => Light.Brightness = (int)_brightness.Value);
        _speedField = Ui.Field("Time for one round", Ui.Row(_speed, _speedText));

        _rippleColor = Ui.PickColor(Light.RippleColor, v => Change(() => Light.RippleColor = v));
        _rippleTime = new Slider { Minimum = 0.3, Maximum = 5, Width = 220 };
        _rippleTime.ValueChanged += (_, _) => Change(() => Light.RippleSeconds = Math.Round(_rippleTime.Value, 1));
        _rippleField = Ui.Column(Ui.Field("Time to cross the keyboard", Ui.Row(_rippleTime, _rippleTimeText)), Ui.Field("Color that a press sends out", _rippleColor),
            Ui.Hint("The keys keep their colors, and a pressed key sends out a ring or a wave. DeviceMacro notices your key presses only for this and keeps none of them."));

        _first = Ui.PickColor(Light.BaseColor, v => Change(() => Light.BaseColor = v));
        _second = Ui.PickColor(Light.SecondColor, v => Change(() => Light.SecondColor = v));
        var two = Ui.Row(new StackPanel { Spacing = 4, Children = { _firstName, _first } }, new StackPanel { Spacing = 4, Children = { _secondName, _second } });
        two.Spacing = 20;
        _musicHint = Ui.Hint("The bars follow everything that the computer plays, low sounds on the left. DeviceMacro listens to the sound only while the lights show it, and nothing is recorded.");
        _twoColors = Ui.Column(two, _musicHint);

        _meter = Ui.Choice(Meters, Light.Meter, v => Change(() => Light.Meter = v));
        _meterColor = Ui.PickColor(Light.MeterColor, v => Change(() => Light.MeterColor = v));
        _meterColorField = Ui.Field("Color", _meterColor);
        _batterySet = Ui.Button("Use the selected key", () => Change(() => Light.BatteryKey = _view.Selected.FirstOrDefault() ?? Light.BatteryKey), "Select one key in the picture first");
        _batteryNone = Ui.Button("None", () => Change(() => Light.BatteryKey = null));
        var shows = Ui.Frame("What keys show", Ui.Panel,
            new WrapPanel { ItemSpacing = 20, LineSpacing = 8, Children = { Ui.Field("F1 to F12", _meter), _meterColorField, Ui.Field("The key that blinks red when a battery is low", Ui.Row(_batteryKey, _batterySet, _batteryNone)) } });

        _shade.ColorChanged += (_, _) => PickColor(_shade.HsvColor);
        _hue.ColorChanged += (_, _) => PickColor(new HsvColor(1, _hue.HsvColor.H, _shade.HsvColor.S, _shade.HsvColor.V));
        _hex.TextChanged += (_, _) =>
        {
            // Avalonia reports text changes late, so only text the person is typing may paint keys.
            if (!_hex.IsKeyboardFocusWithin || !Rgb.TryParse(_hex.Text, out var c)) return;
            ShowColor(c, keepText: true);
            Paint(c.ToHex());
        };

        var swatches = Ui.Wrap(Swatches.Select(Swatch).ToArray());
        swatches.Width = 300;
        var clear = Ui.Button("Use the base color", ClearSelected, "Removes the selected keys' own colors");
        _colorSide = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 20, Children = { Ui.Column(_shade, _hue), Ui.Column(Ui.Hint("Quick colors"), swatches, Ui.Row(Ui.Hint("Color code"), _hex), clear) } };

        Button Pick(string name, Func<KeyInfo, bool> which) => Ui.Button(name, () => _view.SelectWhere(which));
        string[] wasd = ["KeyW", "KeyA", "KeyS", "KeyD"];
        var picks = Ui.Wrap(
            Pick("Select all", _ => true),
            Pick("G-keys", k => k.GNumber > 0),
            Pick("Light bar", k => k.IsLightBar),
            Pick("WASD", k => wasd.Contains(k.Id)),
            Pick("Arrows", k => k.Id.StartsWith("Arrow")),
            Pick("Numbers", k => k.Id.StartsWith("Digit")),
            Pick("F keys", k => k.Id[0] == 'F' && k.Id.Length > 1 && char.IsDigit(k.Id[1])),
            Pick("Numpad", k => k.Id.StartsWith("Num")),
            Pick("Media", k => k.Id.StartsWith("Media") || k.Id == "Mute"),
            Pick("None", _ => false));

        var left = Ui.Column(
            Ui.Field("Effect", _effect), _speedField, _rippleField,
            Ui.Field("Brightness", Ui.Row(_brightness, _brightnessText)),
            Ui.Field("Select", picks),
            Ui.Hint("Click or drag on the keyboard. Ctrl adds more, Ctrl+A selects all. With none selected, you set the base color."));
        left.Width = 400;
        var memory = MemoryButtons();
        DockPanel.SetDock(memory, Dock.Right);
        var right = Ui.Column(new DockPanel { Children = { memory, _target } }, _colorNote, _twoColors, _colorSide, shows);
        var grid = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 14, Children = { Ui.Card(left), Ui.Card(right) } };
        Grid.SetColumn(grid.Children[1], 1);
        Content = new SameLightsPanel(model, keyboard.Device, grid);
        Load();
    }

    /// <summary>Writing replaces something stored on the keyboard, so both buttons ask first.</summary>
    Control MemoryButtons()
    {
        var save = Confirm("Save to keyboard", "Save now", slot => _model.SaveToKeyboard(_keyboard, slot),
            "Replaces the lights stored in the keyboard profile you choose. The whole profile is copied to this PC, cleared and written again with the new lights.",
            "Only lights are saved. Macros work only while DeviceMacro is running.",
            "The memory holds 5 colors besides black. The profile, light and lock keys keep their stored colors, and Rainbow wave plays at full brightness. Ripple, music and the other effects that the keyboard can't play by itself are stored as Static.",
            "Keep the keyboard plugged in until a message says it is done.");
        var restore = Confirm("Old lights", "Put back", slot => _model.RestoreKeyboard(_keyboard, slot),
            "Puts back the lights that the keyboard profile had before you first saved to it here.");
        void ShowBusy()
        {
            save.IsEnabled = restore.IsEnabled = !_model.MemoryBusy;
            save.Content = _model.MemoryBusy ? "Working" : "Save to keyboard";
        }
        _model.MemoryBusyChanged += ShowBusy;
        return Ui.Row(save, restore);
    }

    static Button Confirm(string label, string yes, Func<int, Task> action, params string[] explain)
    {
        int slot = 0;
        var fly = new Flyout();
        var profile = Ui.Choice([("Keyboard profile 1", 0), ("Keyboard profile 2", 1), ("Keyboard profile 3", 2)], slot, v => slot = v);
        var content = Ui.Column([.. explain.Select(Ui.Hint), Ui.Row(profile, Ui.Button(yes, () => { fly.Hide(); _ = action(slot); }))]);
        content.Width = 380;
        fly.Content = content;
        return new Button { Content = label, Flyout = fly };
    }

    Control Swatch(string hex)
    {
        var b = new Button
        {
            Width = 42, Height = 34, Background = new SolidColorBrush(Color.Parse(hex)),
            BorderBrush = Ui.Muted, BorderThickness = new Thickness(1)
        };
        ToolTip.SetTip(b, hex);
        b.Click += (_, _) => { Paint(hex); ShowSelection(); };
        return b;
    }

    void Change(Action a)
    {
        if (_loading) return;
        a();
        _model.Touch();
        ShowState();
    }

    void Paint(string hex) => Change(() =>
    {
        // Painting everything sets one clean base, so old single-key colors don't linger.
        if (_view.Selected.Count >= KeyMap.ForLayout(_model.Config.IsIso).Count) { Light.Keys.Clear(); Light.BaseColor = hex; }
        else if (_view.Selected.Count == 0) Light.BaseColor = hex;
        else foreach (var id in _view.Selected) Light.Keys[id] = hex;
    });

    void ClearSelected()
    {
        Change(() => { foreach (var id in _view.Selected) Light.Keys.Remove(id); });
        ShowSelection();
    }

    public void Load()
    {
        _loading = true;
        _effect.SelectedIndex = Array.FindIndex(Effects, e => e.Item2 == Light.Effect);
        _speed.Value = Light.Seconds;
        _brightness.Value = Light.Brightness;
        _rippleTime.Value = Light.RippleSeconds;
        void Put(Avalonia.Controls.ColorPicker to, string hex) { if (Color.TryParse(hex, out var c)) to.Color = c; }
        Put(_rippleColor, Light.RippleColor);
        Put(_first, Light.BaseColor);
        Put(_second, Light.SecondColor);
        Put(_meterColor, Light.MeterColor);
        _meter.SelectedIndex = Array.FindIndex(Meters, m => m.Item2 == Light.Meter);
        _loading = false;
        ShowState();
        ShowSelection();
    }

    void ShowState()
    {
        _speedText.Text = $"{Light.Seconds:0.0} s";
        _brightnessText.Text = $"{Light.Brightness}%";
        _speedField.IsVisible = LightRenderer.IsMoving(Light);
        _rippleTimeText.Text = $"{Light.RippleSeconds:0.0} s";
        _rippleField.IsVisible = Light.FollowsKeys;
        bool own = Light.Effect is LightEffect.Static or LightEffect.Breathing or LightEffect.Ripple or LightEffect.PressWave;
        var two = ColorsOf(Light.Effect);
        _target.IsVisible = _colorSide.IsVisible = own;
        _twoColors.IsVisible = two != null;
        _colorNote.IsVisible = !own && two == null;
        if (two is var (first, second)) (_firstName.Text, _secondName.Text) = (first, second);
        _musicHint.IsVisible = Light.Effect == LightEffect.Music;
        _meterColorField.IsVisible = Light.Meter != KeyMeter.None;
        _batteryKey.Text = Light.BatteryKey is { } key ? ButtonLabel.OfKey(key).Name : "None";
        _batteryNone.IsVisible = Light.BatteryKey != null;
    }

    /// <summary>Shows the color of the selected keys without changing anything.</summary>
    public void ShowSelection()
    {
        int n = _view.Selected.Count;
        _batterySet.IsEnabled = n == 1;
        _target.Text = n == 0 ? "Base color" : n == 1 ? "Color of 1 key" : $"Color of {n} keys";
        string hex = n > 0 && Light.Keys.TryGetValue(_view.Selected.First(), out var own) ? own : Light.BaseColor;
        if (!Rgb.TryParse(hex, out var c)) return;
        ShowColor(c);
    }

    void PickColor(HsvColor hsv)
    {
        if (_loading) return;
        var c = hsv.ToRgb();
        var rgb = new Rgb(c.R, c.G, c.B);
        _loading = true;
        _shade.HsvColor = hsv;
        _hue.HsvColor = hsv;
        _hex.Text = rgb.ToHex();
        _loading = false;
        Paint(rgb.ToHex());
    }

    void ShowColor(Rgb c, bool keepText = false)
    {
        _loading = true;
        var hsv = Color.FromRgb(c.R, c.G, c.B).ToHsv();
        _shade.HsvColor = hsv;
        _hue.HsvColor = hsv;
        if (!keepText) _hex.Text = c.ToHex();
        _loading = false;
    }
}
