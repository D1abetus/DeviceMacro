using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>
/// A small bubble at the edge of the screen: the picture of a device and its new profile or speed. It shows when the change came from elsewhere than this app's own window,
/// takes no clicks from others and never the keyboard. Windows does not show it over a game that has the whole screen for itself.
/// </summary>
public sealed class ChangeBubble : Window
{
    static readonly TimeSpan Time = TimeSpan.FromSeconds(2.5);
    readonly ContentControl _inside = new();
    readonly DispatcherTimer _timer = new() { Interval = Time };

    /// <summary>What it says now, for tests.</summary>
    internal string Text { get; private set; } = "";

    /// <param name="pages">The devices, for their pictures and names.</param>
    /// <param name="busy">True while the person is in this app's window and sees the change there.</param>
    public static void Watch(AppModel model, Func<IReadOnlyList<DevicePage>> pages, Func<bool> busy, Action<ChangeBubble>? shown = null)
    {
        ChangeBubble? open = null;
        Dictionary<string, Profile> Now() => pages().ToDictionary(p => p.Session.Device, p => model.ProfileOf(p.Session.Device));
        var last = Now();
        void Show(IReadOnlyList<DevicePage> which, string title, string detail)
        {
            if (model.Config.NoChangeNotices || busy()) return;
            bool isNew = open == null;
            if (open == null)
            {
                open = new();
                open.Closed += (_, _) => open = null;
            }
            open.Tell(which, title, detail);
            if (isNew) open.Show();
            shown?.Invoke(open);
        }
        model.Changed += () =>
        {
            var now = Now();
            var here = pages().Where(p => p.Status.Present && !p.Session.Off).ToList();
            var changed = here.Where(p => last.TryGetValue(p.Session.Device, out var old) && old != now[p.Session.Device]).ToList();
            last = now;
            // Devices can get different profiles at the same time, and then the first one is told about with its name.
            if (changed.GroupBy(p => now[p.Session.Device]).MaxBy(g => g.Count()) is { } most)
                Show([.. most], most.Key.Name, most.Count() == here.Count && here.Count > 1 ? "Profile on all devices" : most.Count() > 1 ? $"Profile on {most.Count()} devices" : $"Profile of {most.First().Title}");
        };
        // Comes from the threads of the mice.
        model.SpeedChanged += (device, dpi) => Dispatcher.UIThread.Post(() =>
        {
            if (pages().FirstOrDefault(p => p.Session.Device == device) is { } page) Show([page], $"{dpi} DPI", page.Title);
        });
    }

    ChangeBubble()
    {
        Title = "DeviceMacro: change";
        SystemDecorations = SystemDecorations.None;
        (Topmost, ShowActivated, ShowInTaskbar, CanResize, Focusable, IsHitTestVisible) = (true, false, false, false, false, false);
        (SizeToContent, WindowStartupLocation) = (SizeToContent.WidthAndHeight, WindowStartupLocation.Manual);
        (Background, TransparencyLevelHint) = (Brushes.Transparent, [WindowTransparencyLevel.Transparent]);
        Content = new Border { Background = Ui.Panel, BorderBrush = Ui.Accent, BorderThickness = new(1.5), CornerRadius = new(16), Padding = new(16, 10), Child = _inside };
        Motion.FadeIn(this);
        _timer.Tick += (_, _) => Close();
        Opened += (_, _) => Place();
        SizeChanged += (_, _) => Place();
        Closed += (_, _) => _timer.Stop();
    }

    void Tell(IReadOnlyList<DevicePage> which, string title, string detail)
    {
        Text = $"{title} | {detail}";
        var name = new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.SemiBold, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis };
        var under = new TextBlock { Text = detail, Foreground = Ui.Muted, FontSize = 12, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis };
        var row = Ui.Row([.. which.Take(3).Select(p => (Control)new Viewbox { Child = new IconCopy(p.Icon), Height = 38, MaxWidth = 76 }), new StackPanel { Spacing = 1, Children = { name, under } }]);
        row.Spacing = 14;
        _inside.Content = row;
        _timer.Stop();
        _timer.Start();
    }

    /// <summary>In the middle of the upper edge, where it covers neither the clock nor the warnings in the corner.</summary>
    void Place()
    {
        if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is not { } screen) return;
        var area = screen.WorkingArea;
        Position = new PixelPoint(area.X + (area.Width - (int)Math.Ceiling(Bounds.Width * screen.Scaling)) / 2, area.Y + (int)(18 * screen.Scaling));
    }
}

public sealed partial class AppModel
{
    /// <summary>A button or a macro changed the speed of a mouse. Comes from any thread.</summary>
    public event Action<string, int>? SpeedChanged;
    internal void TellSpeed(string device, int dpi) => SpeedChanged?.Invoke(device, dpi);
}
