using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;
using HidSharp;

namespace DeviceMacro.App;

/// <summary>What is plugged in, and what a Logitech device tells about itself. The calls take time, so they are for another thread.</summary>
public interface IDeviceCheck
{
    /// <summary>Something was plugged in or taken out. From any thread.</summary>
    event Action? Changed;
    IReadOnlyList<ConnectedDevice> List();
    /// <summary>Asks a Logitech device, or what is behind its receiver, with questions that change nothing.</summary>
    IReadOnlyList<LogiAnswer> Ask(ConnectedDevice device);
    void Try(ConnectedDevice device, LogiAnswer who, Action<string> pressed, CancellationToken stop);
}

sealed class HidDeviceCheck : IDeviceCheck
{
    const int ReceiverPage = 0xFF00, BluetoothPage = 0xFF43;
    public event Action? Changed;

    public HidDeviceCheck() => DeviceList.Local.Changed += (_, _) => Changed?.Invoke();

    public IReadOnlyList<ConnectedDevice> List() => DeviceScan.List();

    /// <summary>Logitech's receivers have numbers of their own.</summary>
    static bool IsReceiver(int product) => product is >= 0xC500 and <= 0xC5FF;

    static List<IHidppLink> Open(ConnectedDevice device)
    {
        var links = new List<IHidppLink>();
        if (!device.IsLogitech) return links;
        int product = Convert.ToInt32(device.Code[5..], 16);
        foreach (var g in DeviceList.Local.GetHidDevices(LightspeedFinder.Logitech, product).GroupBy(d => Containers.PlugOf(d.DevicePath)))
        {
            var (brief, full, _) = LightspeedFinder.OpenChannel(g, page => page is ReceiverPage or BluetoothPage, new());
            if (full != null) links.Add(new HidMouseLink(brief, full, IsReceiver(product), product, g.Key));
            else brief?.Dispose();
        }
        foreach (var l in links) l.Start();
        return links;
    }

    public IReadOnlyList<LogiAnswer> Ask(ConnectedDevice device)
    {
        var links = Open(device);
        try { return [.. links.SelectMany(l => LogiCheck.Ask(l))]; }
        finally { foreach (var l in links) l.Dispose(); }
    }

    public void Try(ConnectedDevice device, LogiAnswer who, Action<string> pressed, CancellationToken stop)
    {
        var links = Open(device);
        try { LogiCheck.Try(links.FirstOrDefault() ?? throw new HidppException("The device is not connected any more.", true), who, pressed, stop); }
        finally { foreach (var l in links) l.Dispose(); }
    }
}

/// <summary>
/// A small window in the corner that tells about a device that was plugged in for the first time: it is ready, it is a Logitech device
/// that answers, or it can't be used. Devices of other makers that are not known are never sent anything.
/// </summary>
public sealed class NewDeviceWindow : Window
{
    static readonly TimeSpan Time = TimeSpan.FromSeconds(25);
    /// <summary>A device comes in many parts, and the sessions take it into use first.</summary>
    internal static TimeSpan Settle { get; set; } = TimeSpan.FromSeconds(4);
    internal static TimeSpan TryTime { get; set; } = TimeSpan.FromSeconds(20);

    readonly AppModel _model;
    readonly IDeviceCheck _check;
    readonly Action? _open;
    /// <summary>The ones on the screen, from the lowest up.</summary>
    static readonly List<NewDeviceWindow> _all = [];
    readonly StackPanel _body = Ui.Column();
    readonly DispatcherTimer _timer = new() { Interval = Time };
    CancellationTokenSource? _trying;

    /// <param name="open">Opens DeviceMacro in the main window.</param>
    public static void Watch(AppModel model, IDeviceCheck check, Action open, Action<NewDeviceWindow>? shown = null)
    {
        bool waiting = false, again = false;
        async void Look()
        {
            if (waiting) { again = true; return; }
            waiting = true;
            try
            {
                do
                {
                    again = false;
                    await Task.Delay(Settle);
                } while (again);
                var all = await Task.Run(check.List);
                var seen = model.Config.SeenDevices;
                var news = all.Where(d => seen?.Contains(d.Key) != true).ToList();
                if (news.Count == 0) return;
                model.Config.SeenDevices = [.. seen ?? [], .. news.Select(d => d.Key).Distinct()];
                model.Touch();
                // Everything that was there when the app was first used is no news.
                if (seen == null || model.Config.NoNewDeviceNotices) return;
                foreach (var d in news.DistinctBy(d => d.Key).Where(d => d.Supported || d.Input || d.IsLogitech))
                {
                    var window = new NewDeviceWindow(model, check, open);
                    await window.Load(d);
                    window.Show();
                    shown?.Invoke(window);
                }
            }
            catch (Exception e) { Log.Write($"Looking for new devices failed: {e}"); }
            finally { waiting = false; }
        }
        check.Changed += () => Dispatcher.UIThread.Post(Look);
        Look();
    }

    /// <summary>For a device that the person chose from the list.</summary>
    public static async Task<NewDeviceWindow> Check(AppModel model, IDeviceCheck check, Action? open, ConnectedDevice device)
    {
        var window = new NewDeviceWindow(model, check, open);
        await window.Load(device);
        window.Show();
        return window;
    }

    NewDeviceWindow(AppModel model, IDeviceCheck check, Action? open)
    {
        (_model, _check, _open) = (model, check, open);
        Title = "DeviceMacro: new device";
        SystemDecorations = SystemDecorations.None;
        (Topmost, ShowActivated, ShowInTaskbar, CanResize, SizeToContent, WindowStartupLocation) = (true, false, false, false, SizeToContent.WidthAndHeight, WindowStartupLocation.Manual);
        Background = Ui.Panel;
        _body.Width = 380;
        Content = new TextZoom(new Border { BorderBrush = Ui.Accent, BorderThickness = new Thickness(1), Padding = new Thickness(16, 14), Child = _body });
        Motion.FadeIn(this);
        // It stays while the person is reading it or trying the buttons.
        _timer.Tick += (_, _) => { if (!IsPointerOver && _trying == null) Close(); };
        Opened += (_, _) => { _all.Add(this); Place(); _timer.Start(); };
        SizeChanged += (_, _) => Place();
        Closed += (_, _) => { _all.Remove(this); _timer.Stop(); _trying?.Cancel(); };
    }

    async Task Load(ConnectedDevice d)
    {
        IReadOnlyList<LogiAnswer> answers = [];
        if (!d.Supported && d.IsLogitech)
        {
            try { answers = await Task.Run(() => _check.Ask(d)); }
            catch (Exception e) { Log.Write($"Asking {d.Code} failed: {e.Message}"); }
        }
        if (answers.FirstOrDefault(a => !a.Known) is { } news) ShowAnswer(d, news);
        else if (d.Supported || answers.Count > 0)
        {
            var go = Ui.Button("Open DeviceMacro", () => { _open?.Invoke(); Close(); });
            go.Classes.Add("accent");
            Show($"{d.Name} is ready", "DeviceMacro knows this device. Choose what its buttons do on its page.", _open == null ? [] : [go]);
        }
        else Show(d.Name, d.IsLogitech
            ? "This device is not supported, and it told nothing about itself. If it is wireless, wake it up and press Check beside it in the list that the Devices button shows. It works in Windows as before."
            : "DeviceMacro can't use this device yet. It works in Windows as before, and DeviceMacro sends nothing to it.");
    }

    void Show(string title, string text, params Control[] buttons)
    {
        _body.Children.Clear();
        var close = Ui.Button("Close", Close);
        _body.Children.AddRange([new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap }, Ui.Hint(text), Ui.Wrap([.. buttons, close])]);
        foreach (var b in buttons.Append(close)) b.Focusable = false;
    }

    void ShowAnswer(ConnectedDevice d, LogiAnswer who, string? tried = null)
    {
        string can = who.Can.Count == 0 ? "It has nothing that DeviceMacro could use."
            : $"It answered, and it has: {string.Join(", ", who.Can)}. Support for it can be added, because other Logitech devices work the same way.";
        List<Control> buttons = [];
        if (who.CanTry) buttons.Add(Ui.Button(tried == null ? "Try its buttons" : "Try again", () => _ = TryButtons(d, who), "For 20 seconds its buttons only tell this window that they were pressed. Nothing is saved in the device."));
        if (who.Can.Count > 0) buttons.Add(Ui.Button("Copy what it told", () => _ = Copy(who, tried), "The model and its features as text, which is needed for adding support. It has nothing about you or the number of your own device."));
        Show($"{who.Name} is not supported yet", tried ?? can, [.. buttons]);
    }

    async Task Copy(LogiAnswer who, string? tried)
    {
        if (Clipboard is { } board) await board.SetTextAsync(who.Report + (tried == null ? "" : $"\n{tried}"));
        _model.Say($"What {who.Name} told is on the clipboard. Paste it where you ask for support for the device.");
    }

    /// <summary>Only when the person presses for it, because the buttons do nothing else meanwhile.</summary>
    async Task TryButtons(ConnectedDevice d, LogiAnswer who)
    {
        if (_trying != null) return;
        using var stop = _trying = new();
        var pressed = new List<string>();
        void Tell() => Show($"Press the buttons of {who.Name}", pressed.Count == 0 ? "Nothing has come yet. The left and the right button stay as they are." : $"These came: {string.Join(", ", pressed)}", Ui.Button("Stop", stop.Cancel));
        Tell();
        string result;
        try
        {
            stop.CancelAfter(TryTime);
            await Task.Run(() => _check.Try(d, who, name => Dispatcher.UIThread.Post(() =>
            {
                if (stop.IsCancellationRequested || pressed.Contains(name)) return;
                pressed.Add(name);
                Tell();
            }), stop.Token));
            result = pressed.Count > 0 ? $"These buttons work: {string.Join(", ", pressed)}. They are back to normal now." : "No button came through. They are back to normal now.";
        }
        catch (Exception e) { result = $"Trying did not work: {e.Message}"; }
        finally { _trying = null; }
        _timer.Stop();
        _timer.Start();
        if (IsVisible) ShowAnswer(d, who, result);
    }

    void Place()
    {
        if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is not { } screen) return;
        var area = screen.WorkingArea;
        int gap = (int)(16 * screen.Scaling), under = _all.TakeWhile(w => w != this).Sum(w => (int)Math.Ceiling(w.Bounds.Height * screen.Scaling) + gap / 2);
        Position = new PixelPoint(area.Right - (int)Math.Ceiling(Bounds.Width * screen.Scaling) - gap, area.Bottom - under - (int)Math.Ceiling(Bounds.Height * screen.Scaling) - gap);
    }
}
