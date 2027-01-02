using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>A battery that is low.</summary>
public sealed record LowBattery(string Device, string Name, BatteryLevel Level)
{
    public string Advice => DeviceIds.KindOf(Device) == DeviceIds.Marathon ? "Battery low. Change the batteries soon." : "Battery low. Charge it soon.";
}

/// <summary>Follows the batteries of all devices. Used from the UI thread.</summary>
public sealed class BatteryWarnings
{
    readonly AppModel _model;
    readonly BatteryWatch _watch = new();
    readonly List<(string Device, Func<string> Name, Func<BatteryLevel?> Level)> _all = [];

    public BatteryHistory History { get; } = new(Paths.Batteries);

    public event Action<LowBattery>? Low;
    /// <summary>The charge of some device may have changed.</summary>
    public event Action? Changed;

    public BatteryWarnings(AppModel model)
    {
        _model = model;
        foreach (var d in model.Devices) Add(d);
        model.DeviceAdded += Add;
    }

    void Add(IDeviceSession session)
    {
        string id = session.Device;
        Func<string> Named(Func<string> usual) => () => _model.TitleFor(id, usual());
        switch (session)
        {
            case MouseSession mouse: mouse.BatteryChanged += Follow(id, () => _model.NameOf(id) ?? mouse.Model.Name, () => mouse.Battery); break;
            case MxSession mx: mx.BatteryChanged += Follow(id, Named(() => mx.Model.Name), () => mx.Battery); break;
            case MarathonSession m705: m705.BatteryChanged += Follow(id, Named(() => Marathon.Name), () => m705.Battery); break;
            case NagaSession naga: naga.BatteryChanged += Follow(id, () => Naga.Name, () => naga.Battery); break;
            case KeyMouseSession other: other.BatteryChanged += Follow(id, () => other.Model.Name, () => other.Battery); break;
            case LogiKeysSession keys: keys.BatteryChanged += Follow(id, Named(() => keys.Model.Name), () => keys.Battery); break;
            // The spare one is in the charger, so it is never the one to charge.
            case HeadsetSession headset: headset.StateChanged += Follow(id, () => "Arctis Nova Pro Wireless", () => headset.State is { On: true } s ? s.Battery : null); break;
        }
    }

    Action Follow(string device, Func<string> name, Func<BatteryLevel?> level)
    {
        _all.Add((device, name, level));
        return () => Dispatcher.UIThread.Post(() =>
        {
            Look(device, name, level);
            Keep(device, level());
            Changed?.Invoke();
        });
    }

    /// <summary>The device's charge, or null when it is not known or the device has no battery.</summary>
    public BatteryLevel? LevelOf(string device) => _all.FirstOrDefault(a => a.Device == device).Level?.Invoke();

    void Keep(string device, BatteryLevel? level)
    {
        if (level == null) return;
        try { History.Add(device, level, DateTime.UtcNow); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write($"Battery level not saved: {e.Message}"); }
    }

    /// <summary>How long the battery lasts, in words, or null while it is not known.</summary>
    public string? LeftOf(string device) =>
        LevelOf(device) is { } level && History.Left(device, level, DateTime.UtcNow) is { } left ? About(left) : null;

    internal static string About(TimeSpan t) => t.TotalHours < 1 ? "less than an hour"
        : t.TotalHours < 36 ? $"about {AppModel.Count((int)Math.Round(t.TotalHours), "hour")}"
        : t.TotalDays < 60 ? $"about {AppModel.Count((int)Math.Round(t.TotalDays), "day")}" : $"about {AppModel.Count((int)Math.Round(t.TotalDays / 30.4), "month")}";

    /// <summary>Some device that is not being charged is as low as the warning tells.</summary>
    public bool AnyLow => _all.Any(a => !IsOff(a.Device) && a.Level() is { Charging: false } now && now.Percent <= WarnAt);

    /// <summary>The app can ask this device for its charge, if it has a battery.</summary>
    public bool CanTell(string device) => _all.Any(a => a.Device == device);

    void Look(string device, Func<string> name, Func<BatteryLevel?> level)
    {
        var now = level();
        if (IsOff(device) || !_watch.IsNews(device, now, _model.Config.BatteryWarnAt)) return;
        var low = new LowBattery(device, name(), now!);
        // The line in the window stays, for a person who was away.
        _model.Say($"{low.Name}: battery {now!.Percent}%. {low.Advice}");
        Low?.Invoke(low);
    }

    public bool IsOff(string device) => _model.Config.BatteryWarningsOff.Contains(device);

    public void SetOff(string device, bool off)
    {
        if (off == IsOff(device)) return;
        if (off) _model.Config.BatteryWarningsOff.Add(device);
        else _model.Config.BatteryWarningsOff.Remove(device);
        _model.Touch();
        Again(d => d == device);
    }

    public int WarnAt
    {
        get => _model.Config.BatteryWarnAt;
        set
        {
            if (value == WarnAt) return;
            _model.Config.BatteryWarnAt = value;
            _model.Touch();
            Again(_ => true);
        }
    }

    /// <summary>A battery that is low by the new choice is told about at once.</summary>
    void Again(Func<string, bool> which)
    {
        foreach (var (device, name, level) in _all.Where(a => which(a.Device)))
        {
            _watch.Forget(device);
            Look(device, name, level);
        }
    }
}

/// <summary>The settings of the warnings, on the home page.</summary>
sealed class BatterySettings : Border
{
    public BatterySettings(AppModel model)
    {
        var warnings = model.Batteries;
        int[] levels = [10, 15, 20, 25, 30];
        var at = Ui.Choice(levels.Append(warnings.WarnAt).Distinct().Order().Select(p => ($"{p}%", p)), warnings.WarnAt, p => warnings.WarnAt = p);
        Avalonia.Automation.AutomationProperties.SetName(at, "Battery level");
        (Child, Width, HorizontalAlignment, VerticalAlignment) = (Ui.Card(Ui.Column(Ui.Heading("Warning about a low battery"), Ui.Field("Warn at", at),
            Ui.Hint("A small window in the corner of the screen tells when the battery of a wireless mouse, keyboard or headset is this low, and once more at half of it. The headset tells its charge in steps of an eighth."),
            Ui.Hint("Each device's page has a button beside its battery that disables the warning for that device."))), 760, HorizontalAlignment.Left, VerticalAlignment.Top);
    }
}

/// <summary>A small window in the corner that tells about low batteries, also while the main window is hidden. It does not take the keyboard from a game.</summary>
public sealed class BatteryWindow : Window
{
    static readonly TimeSpan Time = TimeSpan.FromSeconds(20);
    readonly AppModel _model;
    readonly Dictionary<string, Control> _lines = [];
    readonly StackPanel _list = Ui.Column();
    readonly DispatcherTimer _timer = new() { Interval = Time };

    /// <summary>Shows a window for each warning, or adds to the one that is open.</summary>
    public static void Watch(AppModel model, Action<BatteryWindow>? shown = null)
    {
        BatteryWindow? open = null;
        model.Batteries.Low += low =>
        {
            bool isNew = open == null;
            if (open == null)
            {
                open = new BatteryWindow(model);
                open.Closed += (_, _) => open = null;
            }
            open.Add(low);
            if (!isNew) return;
            open.Show();
            shown?.Invoke(open);
        };
    }

    BatteryWindow(AppModel model)
    {
        Title = "DeviceMacro: low battery";
        SystemDecorations = SystemDecorations.None;
        (Topmost, ShowActivated, ShowInTaskbar, CanResize, SizeToContent, WindowStartupLocation) = (true, false, false, false, SizeToContent.WidthAndHeight, WindowStartupLocation.Manual);
        Background = Ui.Panel;
        _model = model;
        var close = Ui.Button("Close", Close);
        (close.HorizontalAlignment, close.Focusable) = (HorizontalAlignment.Right, false);
        Content = new TextZoom(new Border { BorderBrush = Ui.Muted, BorderThickness = new Thickness(1), Padding = new Thickness(16, 14), Child = Ui.Column(_list, close) });
        _timer.Tick += (_, _) => Close();
        Opened += (_, _) => Place();
        SizeChanged += (_, _) => Place();
        Closed += (_, _) => _timer.Stop();
    }

    void Add(LowBattery low)
    {
        Remove(low.Device);
        var battery = new BatteryView();
        battery.Show(low.Level);
        var text = new StackPanel { Spacing = 2, Children = { Ui.Heading(low.Name), Ui.Hint(low.Advice) } };
        text.MinWidth = 210;
        var disable = Ui.Button("Disable warning", () =>
        {
            _model.Batteries.SetOff(low.Device, true);
            _model.Say($"The battery warning of {low.Name} is disabled. Enable it on the device's page.");
            Remove(low.Device);
            if (_lines.Count == 0) Close();
        }, "No more warnings about the battery of this device");
        disable.Focusable = false;
        var line = Ui.Row(battery, text, disable);
        line.Spacing = 16;
        _list.Children.Add(_lines[low.Device] = line);
        _timer.Stop();
        _timer.Start();
    }

    void Remove(string device)
    {
        if (_lines.Remove(device, out var old)) _list.Children.Remove(old);
    }

    void Place()
    {
        if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is not { } screen) return;
        var (area, gap) = (screen.WorkingArea, (int)(16 * screen.Scaling));
        Position = new PixelPoint(area.Right - (int)Math.Ceiling(Bounds.Width * screen.Scaling) - gap, area.Bottom - (int)Math.Ceiling(Bounds.Height * screen.Scaling) - gap);
    }
}
