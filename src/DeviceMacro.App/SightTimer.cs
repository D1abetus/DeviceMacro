using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace DeviceMacro.App;

/// <summary>Draws what moves on a page again and again, and sleeps while nobody can see it: when another page is open, and when the window is minimized or hidden beside the clock.</summary>
static class SightTimer
{
    /// <param name="what">What moves. The timer lives as long as it does.</param>
    public static DispatcherTimer For(Control what, double milliseconds, Action tick)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => tick();
        Window? window = null;
        void Look()
        {
            bool seen = window is not { } w || w.IsVisible && w.WindowState != WindowState.Minimized;
            if (seen == timer.IsEnabled) return;
            timer.IsEnabled = seen;
            // What changed meanwhile shows at once.
            if (seen) tick();
        }
        void Changed(object? _, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == Visual.IsVisibleProperty || e.Property == Window.WindowStateProperty) Look();
        }
        what.AttachedToVisualTree += (_, _) =>
        {
            window = TopLevel.GetTopLevel(what) as Window;
            if (window != null) window.PropertyChanged += Changed;
            Look();
        };
        what.DetachedFromVisualTree += (_, _) =>
        {
            if (window != null) window.PropertyChanged -= Changed;
            window = null;
            timer.Stop();
        };
        return timer;
    }
}
