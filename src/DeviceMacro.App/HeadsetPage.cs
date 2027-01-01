using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>A headset seen from the front.</summary>
public sealed class HeadsetIcon : DeviceIcon
{
    static readonly IBrush Line = Ui.Outline, Shell = new SolidColorBrush(Color.Parse("#2A2E34"));
    static readonly IPen Band = new Pen(Line, 4, lineCap: PenLineCap.Round), Outline = new Pen(Line, 2), Arm = new Pen(Line, 2.5, lineCap: PenLineCap.Round);

    public HeadsetIcon() => (Width, Height) = (64, IconHeight);

    public override void Render(DrawingContext dc)
    {
        dc.DrawGeometry(null, Band, Geometry.Parse("M10,32 v-4 a22,22 0 0 1 44,0 v4"));
        dc.DrawRectangle(Shell, Outline, new Rect(4, 29, 13, 23), 5, 5);
        dc.DrawRectangle(Shell, Outline, new Rect(47, 29, 13, 23), 5, 5);
        dc.DrawGeometry(null, Arm, Geometry.Parse("M11,52 q3,5 13,4"));
        dc.DrawEllipse(Line, null, new Point(26, 56), 3.2, 2.6);
    }
}

/// <summary>The tab of the Arctis Nova Pro Wireless.</summary>
public sealed class HeadsetPage : DevicePage
{
    readonly AppModel _model;
    readonly HeadsetSession _session;
    readonly SectionBar<NoiseControl> _noise;
    readonly Slider _transparency = new() { Minimum = 1, Maximum = 10, TickFrequency = 1, IsSnapToTickEnabled = true, Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
    readonly StackPanel _live;
    readonly ContentControl _settings = new();
    readonly StackPanel _spare, _batteries;
    bool _loading;

    public BatteryView Battery { get; } = new();
    public BatteryView Spare { get; } = new();
    public override string Title => "Arctis Nova Pro Wireless";
    public override DeviceIcon Icon { get; } = new HeadsetIcon();
    public override IDeviceSession Session => _session;

    public HeadsetPage(AppModel model, HeadsetSession session)
    {
        (_model, _session) = (model, session);
        _noise = new(session.SetNoise, [.. MacroText.NoiseModes.Select(m => (m.Name, (NoiseControl)m.Value))]);
        _transparency.ValueChanged += (_, e) => { if (!_loading) session.SetTransparency((int)e.NewValue); };
        _live = Ui.Column(Ui.Heading("Noise control"), new Border { Background = Ui.Well, CornerRadius = new(8), Padding = new(4), HorizontalAlignment = HorizontalAlignment.Left, Child = _noise }, Ui.Field("How much you hear around you with Transparency", _transparency),
            Ui.Hint("Changes at once, and also shows what you choose on the headset. It is not part of the profile."));
        _spare = Ui.Row(Ui.Hint("In the base station"), Spare);
        var batteries = _batteries = Ui.Row(Ui.Row(Ui.Hint("In the headset"), Battery), _spare);
        (batteries.Spacing, batteries.HorizontalAlignment, batteries.MinHeight) = (16, HorizontalAlignment.Right, 24);
        var rows = Ui.Column(batteries, Ui.Card(_live), _settings);
        Content = new ScrollViewer { Content = rows };
        session.StateChanged += () => Dispatcher.UIThread.Post(ShowState);
        session.StatusChanged += _ => Dispatcher.UIThread.Post(ShowState);
        ShowState();
        ShowSettings();
    }

    void ShowState()
    {
        _loading = true;
        var s = _session.State;
        Battery.Show(s?.Battery);
        Spare.Show(s?.Spare);
        _batteries.IsVisible = s?.Battery != null || s?.Spare != null;
        _spare.IsVisible = s?.Spare != null;
        _live.IsEnabled = _session.Status.Connected;
        _noise.Mark(s?.Noise ?? (NoiseControl)(-1));
        if (s?.Transparency is { } level && !_transparency.IsPointerOver) _transparency.Value = level;
        _loading = false;
    }

    HeadsetSettings Now => _model.ProfileOf(DeviceIds.Headset).Headset ?? new();

    void Set(Action<HeadsetSettings> change)
    {
        change(_model.ProfileOf(DeviceIds.Headset).Headset ??= new());
        _model.Touch();
    }

    static ComboBox Choice(IEnumerable<(string Name, int Value)> all, int? now, Action<int?> set) =>
        Ui.Choice<int?>([("Leave as it is", null), .. all.Select(a => (a.Name, (int?)a.Value))], now, set);

    /// <summary>These belong to the profile.</summary>
    void ShowSettings()
    {
        var s = Now;
        var preset = Choice(NovaPro.Presets.Select((p, i) => (p, i)), s.Equalizer, v => { Set(x => x.Equalizer = v); ShowSettings(); });
        var equalizer = Ui.Column(Ui.Heading("Equalizer"), Ui.Row(preset));
        if (s.Equalizer == NovaPro.Custom) equalizer.Children.Add(Bands(s));
        var microphone = Ui.Column(Ui.Heading("Microphone"),
            Ui.Field("Volume", Choice(Enumerable.Range(1, 10).Select(i => ($"{i}", i)), s.Microphone, v => Set(x => x.Microphone = v))),
            Ui.Field("Your own voice in the headset", Choice(MacroText.SidetoneLevels, s.Sidetone, v => Set(x => x.Sidetone = v))));
        var power = Ui.Column(Ui.Heading("Power and light"),
            Ui.Field("Turn off when not used", Choice(NovaPro.AutoOffMinutes.Select((m, i) => (m == 0 ? "Never" : m == 1 ? "After 1 minute" : $"After {m} minutes", i)), s.AutoOff, v => Set(x => x.AutoOff = v))),
            Ui.Field("Brightness of the microphone's light", Choice(Enumerable.Range(1, 10).Select(i => ($"{i}", i)), s.Light, v => Set(x => x.Light = v))));
        var cards = new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 10, Children = { Ui.Card(equalizer), Ui.Card(microphone), Ui.Card(power) } };
        Grid.SetColumn(cards.Children[1], 1);
        Grid.SetColumn(cards.Children[2], 2);
        _settings.Content = Ui.Column(cards, Ui.Hint("Each profile can have its own. \"Leave as it is\" sends nothing, so the headset keeps what it had last."));
    }

    Control Bands(HeadsetSettings s)
    {
        var values = s.Bands?.ToArray() ?? new int[NovaPro.BandCount];
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        for (int i = 0; i < NovaPro.BandCount; i++)
        {
            int band = i;
            static string Text(int v) => $"{v / 2.0:+0.0;-0.0;0}";
            var number = new TextBlock { Text = Text(values[i]), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center };
            var bar = new Slider { Orientation = Orientation.Vertical, Height = 150, Minimum = -NovaPro.MostBand, Maximum = NovaPro.MostBand, Value = values[i], TickFrequency = 1, IsSnapToTickEnabled = true, HorizontalAlignment = HorizontalAlignment.Center };
            Avalonia.Automation.AutomationProperties.SetName(bar, $"{NovaPro.BandNames[i]} Hz");
            bar.ValueChanged += (_, e) =>
            {
                int v = (int)Math.Round(e.NewValue);
                if (v == values[band]) return;
                values[band] = v;
                number.Text = Text(v);
                Set(x => x.Bands = [.. values]);
            };
            row.Children.Add(new StackPanel { Width = 44, Children = { number, bar, new TextBlock { Text = NovaPro.BandNames[i], FontSize = 12, Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center } } });
        }
        return Ui.Column(row, Ui.Hint("Decibels for each frequency in Hz."));
    }

    public override void Reload()
    {
        ShowState();
        ShowSettings();
    }

    public override void Refresh() { }
    public override void OnKey(KeyEventArgs e, bool down) { }
    public override void StopCapture() { }
}
