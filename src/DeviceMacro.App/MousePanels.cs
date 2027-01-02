using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>What the sensitivity and lights pages of the mouse share: the settings of the profile, and saving them in the mouse.</summary>
public abstract class MousePanel(AppModel model, MouseSession session) : UserControl
{
    protected readonly AppModel Model = model;
    protected readonly MouseSession Session = session;
    bool _loading;

    Profile Settings => Model.ProfileOf(Session.Device).SettingsOf(Session.Device);
    protected MouseSettings Now => Settings.Mouse ?? new();

    protected void Change(Action<MouseSettings> change, bool redraw = false)
    {
        if (_loading) return;
        var s = Settings.Mouse?.Copy() ?? new();
        change(s);
        // Settings are replaced and never changed, because the mouse's own thread reads them.
        Settings.Mouse = s.IsEmpty ? null : s;
        Model.Touch();
        if (redraw) Load();
    }

    public void Load()
    {
        _loading = true;
        Content = Ui.Card(new ScrollViewer { Content = Draw() });
        _loading = false;
    }

    protected abstract Control Draw();

    /// <summary>Writing replaces something stored in the mouse, so it asks first.</summary>
    protected Control SaveButton()
    {
        if (!Session.Model.IsX) return Ui.Hint($"DeviceMacro uses these settings while it is running. Saving them in the memory of the {Session.Model.Name} is not supported.");
        var b = new Button { Content = "Save to mouse" };
        b.Classes.Add("accent");
        void Show()
        {
            b.IsEnabled = !Model.MouseBusy && Session.Status.Connected && Settings.Mouse != null;
            b.Content = Model.MouseBusy ? "Saving" : "Save to mouse";
        }
        b.Click += (_, _) => Ui.Confirm(b, "This writes the speeds, the report rate and the lights of this profile into the mouse, so that it uses them also without DeviceMacro and on another computer. "
            + "The old settings of the mouse are copied to this PC first. Keep the mouse connected until a message says it is done.", "Save now", () => _ = Model.SaveToMouse(Session));
        // The panel is also drawn while it is out of sight, and a button never shown must not stay listening.
        b.AttachedToVisualTree += (_, _) => { Model.MemoryBusyChanged += Show; Show(); };
        b.DetachedFromVisualTree += (_, _) => Model.MemoryBusyChanged -= Show;
        Show();
        return Ui.Row(b, Ui.Hint(Settings.Mouse == null ? "Nothing is changed here yet, so there is nothing to save." : "DeviceMacro uses these settings at once. Saving is only needed for using the mouse without it."));
    }

    protected static Control Section(string title, params Control[] items) => Ui.Column([Ui.Heading(title), .. items]);
}

public sealed class MouseSpeedPanel : MousePanel
{
    public MouseSpeedPanel(AppModel model, MouseSession session) : base(model, session) => Load();

    protected override Control Draw()
    {
        var own = Session.Abilities;
        var s = Now;
        int most = own?.MostDpi ?? MouseSettings.MostDpi;
        // Before anything is changed, the page shows what the mouse itself has.
        List<int> speeds = [.. s.Dpi ?? (own is { Dpi.Count: > 0 } ? own.Dpi : [400, 800, 1600, 3200])];
        int start = s.Dpi != null ? s.DpiStart : speeds.Contains(own?.DpiNow ?? 0) ? own!.DpiNow : speeds[0];
        int shift = s.Dpi != null ? s.DpiShift : own is { DpiShift: > 0 } ? own.DpiShift : 400;

        void Set(bool redraw = false) => Change(x => (x.Dpi, x.DpiStart, x.DpiShift) = ([.. speeds.Distinct().Order()], speeds.Contains(start) ? start : speeds.Min(), shift), redraw);
        var rows = new StackPanel { Spacing = 6 };
        for (int i = 0; i < speeds.Count; i++)
        {
            int at = i;
            var first = new RadioButton { Content = "Used at the start", GroupName = "start", IsChecked = speeds[at] == start };
            first.IsCheckedChanged += (_, _) => { if (first.IsChecked == true) { start = speeds[at]; Set(); } };
            var bar = new Slider { Minimum = MouseSettings.LeastDpi, Maximum = 6400, Value = speeds[at], Width = 260, TickFrequency = 50, IsSnapToTickEnabled = true };
            var number = Ui.Number(speeds[at], MouseSettings.LeastDpi, Math.Max(most, speeds[at]), 50, v =>
            {
                if (v == speeds[at]) return;
                if (start == speeds[at]) start = v;
                speeds[at] = v;
                bar.Value = v;
                Set();
            });
            bar.ValueChanged += (_, e) => { if (bar.IsKeyboardFocusWithin || bar.IsPointerOver) number.Value = (int)e.NewValue; };
            var remove = Ui.Button("✕", () => { speeds.RemoveAt(at); Set(true); }, "Removes this speed");
            remove.IsEnabled = speeds.Count > 1;
            rows.Children.Add(Ui.Row(new TextBlock { Text = $"{i + 1}", Width = 20, Foreground = Ui.Muted }, number, Ui.Hint("DPI"), bar, first, remove));
        }
        var add = Ui.Button("Add a speed", () => { speeds.Add(Math.Min(speeds.Max() * 2, most)); Set(true); });
        add.IsEnabled = speeds.Count < MouseSettings.MostSteps && speeds.Max() < most;
        var reset = Ui.Button("Use the mouse's own speeds", () => Change(x => x.Dpi = null, true));
        reset.IsEnabled = s.Dpi != null;

        IReadOnlyList<int> rates = own is { Rates.Count: > 0 } ? own.Rates : [1, 2, 4, 8];
        Control Rate(string label, int? now, Action<MouseSettings, int?> set)
        {
            List<(string, int?)> all = [("As the mouse has it", null), .. rates.Order().Select(ms => ($"{1000 / ms} times a second", (int?)ms))];
            if (now != null && !rates.Contains(now.Value)) all.Add(($"{1000 / now} times a second (not on this mouse)", now));
            var box = Ui.Choice(all, now, v => Change(x => set(x, v), true));
            box.Width = 240;
            return Ui.Field(label, box);
        }
        var all = Ui.Column(
            Section("Speeds", Ui.Hint("The DPI up and DPI down buttons step through these, from the slowest to the fastest."), rows, Ui.Row(add, reset)),
            Section("DPI shift", Ui.Row(Ui.Number(shift, MouseSettings.LeastDpi, Math.Max(most, shift), 50, v => { if (v != shift) { shift = v; Set(); } }), Ui.Hint("DPI, for as long as the DPI shift button is held"))),
            Section("Report rate", Ui.Row(Rate("Wireless", s.WirelessRate, (x, v) => x.WirelessRate = v), Rate("With the cable", s.CableRate, (x, v) => x.CableRate = v)),
                Ui.Hint("How often the mouse tells the computer where it is. More often is more exact and uses more battery.")),
            SaveButton());
        all.Spacing = 24;
        return all;
    }
}

/// <summary>The settings of a light: its effect, color, brightness and speed.</summary>
public static class LightEditor
{
    static readonly (string, MouseLightEffect?)[] Effects =
        [("Static", MouseLightEffect.Static), ("Breathing", MouseLightEffect.Breathing), ("Color cycle", MouseLightEffect.Cycle), ("Lights off", MouseLightEffect.Off)];
    static readonly string[] Swatches = ["#FF0000", "#FF6A00", "#FFD000", "#3DFF00", "#00E5FF", "#00A3FF", "#1A2BFF", "#8A00FF", "#FF00C8", "#FFFFFF"];

    /// <param name="own">What the choice that changes nothing is called.</param>
    /// <param name="change">Gets the new settings, or null for that choice, and whether other controls come or go.</param>
    /// <param name="timed">Whether the length of a round can be chosen.</param>
    public static StackPanel Draw(MouseLight? light, string own, Action<MouseLight?, bool> change, bool timed = true)
    {
        // Changes one thing and keeps the rest.
        void Set(Action<MouseLight> set, bool redraw = false)
        {
            var next = light?.Copy() ?? new();
            set(next);
            light = next;
            change(next, redraw);
        }

        var effect = Ui.Choice([(own, null), .. Effects], light?.Effect, v =>
        {
            if (v == null) change(null, true);
            else Set(l => l.Effect = v.Value, true);
        });
        var all = Ui.Column(Ui.Field("Effect", effect));
        if (light is { Effect: MouseLightEffect.Static or MouseLightEffect.Breathing })
        {
            var quick = Ui.Wrap([.. Swatches.Select(hex =>
            {
                var b = new Button { Width = 42, Height = 34, Background = new SolidColorBrush(Color.Parse(hex)), BorderBrush = Ui.Muted, BorderThickness = new Thickness(1) };
                ToolTip.SetTip(b, hex);
                b.Click += (_, _) => Set(l => l.Color = hex, true);
                return (Control)b;
            })]);
            all.Children.Add(Ui.Field("Quick colors", quick));
            all.Children.Add(Ui.Field("Color", Ui.PickColor(light.Color, v => Set(l => l.Color = v))));
        }
        Control Bar(string label, double now, double min, double max, Func<double, string> text, Action<MouseLight, double> set)
        {
            var shown = new TextBlock { Text = text(now), Width = 60 };
            var bar = new Slider { Minimum = min, Maximum = max, Value = now, Width = 260 };
            bar.ValueChanged += (_, e) =>
            {
                shown.Text = text(e.NewValue);
                Set(l => set(l, e.NewValue));
            };
            return Ui.Field(label, Ui.Row(bar, shown));
        }
        if (light != null && light.Effect != MouseLightEffect.Off) all.Children.Add(Bar("Brightness", light.Brightness, 1, 100, v => $"{v:0}%", (l, v) => l.Brightness = (int)Math.Round(v)));
        if (timed && light is { Effect: MouseLightEffect.Breathing or MouseLightEffect.Cycle }) all.Children.Add(Bar("Time for one round", light.Seconds, 1, 20, v => $"{v:0.0} s", (l, v) => l.Seconds = Math.Round(v, 1)));
        all.Spacing = 18;
        all.HorizontalAlignment = HorizontalAlignment.Left;
        return all;
    }
}

public sealed class MouseLightsPanel : MousePanel
{
    public MouseLightsPanel(AppModel model, MouseSession session) : base(model, session) => Load();

    protected override Control Draw()
    {
        if (Session.Abilities is { Lights: false }) return Ui.Column(Ui.Heading("Lights"), Ui.Hint("This mouse has no lights that DeviceMacro can change."));
        var all = LightEditor.Draw(Now.Light, "As the mouse has it", (light, redraw) => Change(x => x.Light = light, redraw));
        all.Children.Add(SaveButton());
        return new SameLightsPanel(Model, Session.Device, all);
    }
}
