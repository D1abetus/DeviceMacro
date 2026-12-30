using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The row at the bottom of the home page: the macros that run now, and the connected devices with their batteries.</summary>
sealed class StatusRow : Grid
{
    static readonly IBrush On = new SolidColorBrush(Color.Parse("#3CCB7F"));
    readonly AppModel _model;
    readonly List<DevicePage> _pages;
    readonly Ellipse _dot = Dot(Ui.Muted);
    readonly TextBlock _macro = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    readonly WrapPanel _devices = new() { ItemSpacing = 8, LineSpacing = 8 };
    (string Name, BatteryLevel? Battery)[]? _shown;

    public StatusRow(AppModel model, DevicePage[] pages)
    {
        (_model, _pages) = (model, [.. pages]);
        ColumnDefinitions = new("Auto,*");
        ColumnSpacing = 8;
        VerticalAlignment = VerticalAlignment.Bottom;
        AutomationProperties.SetAutomationId(_macro, "RunningMacros");
        // A fixed width, so that the devices stay in place while macros come and go.
        var macro = Box(new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 8, Children = { _dot, _macro } });
        (macro.Width, macro.VerticalAlignment) = (280, VerticalAlignment.Top);
        SetColumn(_macro, 1);
        // In the lowest window, the row must not grow over the logo.
        var devices = new ScrollViewer { Content = _devices, MaxHeight = 88 };
        SetColumn(devices, 1);
        Children.AddRange([macro, devices]);
        model.MacrosRunningChanged += () => Dispatcher.UIThread.Post(ShowMacros);
        model.Batteries.Changed += ShowDevices;
        foreach (var p in pages) Follow(p);
        ShowMacros();
        ShowDevices();
    }

    void Follow(DevicePage p) => p.Session.StatusChanged += _ => Dispatcher.UIThread.Post(ShowDevices);

    /// <summary>One more device, after the one that is before it in the tabs.</summary>
    public void Add(DevicePage page, DevicePage after)
    {
        _pages.Insert(_pages.IndexOf(after) + 1, page);
        Follow(page);
        ShowDevices();
    }

    static Ellipse Dot(IBrush fill) => new() { Width = 10, Height = 10, Fill = fill, VerticalAlignment = VerticalAlignment.Center };

    static Border Box(Control child) => new() { Background = Ui.Panel, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 0), Height = 40, Child = child };

    void ShowMacros()
    {
        var names = _model.RunningMacros;
        _dot.Fill = names.Count > 0 ? On : Ui.Muted;
        _macro.Foreground = names.Count > 0 ? Brushes.White : Ui.Muted;
        _macro.Text = names.Count == 0 ? "No macro is running" : $"Running: {string.Join(", ", names)}";
        ToolTip.SetTip(_macro, names.Count == 0 ? null : string.Join("\n", names));
    }

    void ShowDevices()
    {
        (string Name, BatteryLevel? Battery)[] now = [.. _pages.Where(p => p.Status.Connected).Select(p => (p.Title, _model.Batteries.LevelOf(p.Session.Device)))];
        if (_shown != null && now.SequenceEqual(_shown)) return;
        _shown = now;
        _devices.Children.Clear();
        if (now.Length == 0) _devices.Children.Add(Box(new TextBlock { Text = "No device is connected", Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center }));
        foreach (var (name, level) in now)
        {
            var battery = new BatteryView();
            battery.Show(level);
            var line = Ui.Row(Dot(On), new TextBlock { Text = name }, battery);
            _devices.Children.Add(Box(line));
        }
    }
}
