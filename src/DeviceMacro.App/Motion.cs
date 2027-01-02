using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace DeviceMacro.App;

/// <summary>Short fades when something opens. They only change how it is drawn, so nothing waits for them and a click always works at once.</summary>
static partial class Motion
{
    static readonly TimeSpan Short = TimeSpan.FromMilliseconds(130);
    static bool _able, _off;

    /// <summary>Off in tests, in the person's settings, and when Windows is told to show no animations.</summary>
    public static bool On => _able && !_off;

    /// <summary>For the whole program, once.</summary>
    public static void Begin()
    {
        if (_able) return;
        _able = WindowsWantsThem();
        // Menus, lists and tips are small windows of their own, or a layer of the window.
        Control.LoadedEvent.AddClassHandler<PopupRoot>((p, _) => Fade(p.GetVisualChildren().FirstOrDefault()), RoutingStrategies.Direct);
        Control.LoadedEvent.AddClassHandler<OverlayPopupHost>((p, _) => Fade(p), RoutingStrategies.Direct);
    }

    public static void Use(bool off) => _off = off;

    /// <summary>Comes into sight from nothing.</summary>
    /// <param name="from">How much of it can be seen at once.</param>
    public static void Fade(Visual? what, float from = 0)
    {
        if (!On || what == null || ElementComposition.GetElementVisual(what) is not { } visual) return;
        var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, from);
        fade.InsertKeyFrame(1, 1, new CubicEaseOut());
        fade.Duration = Short;
        visual.StartAnimation("Opacity", fade);
    }

    /// <summary>Comes a short way from the right into its place and into sight, when one page gives place to another.</summary>
    public static void Slide(Control? what)
    {
        if (!On || what == null || TopLevel.GetTopLevel(what) == null) return;
        Fade(what, 0.2f);
        var slide = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(170), Easing = new CubicEaseOut(),
            Children =
            {
                new KeyFrame { Cue = new(0), Setters = { new Setter(TranslateTransform.XProperty, 26.0) } },
                new KeyFrame { Cue = new(1), Setters = { new Setter(TranslateTransform.XProperty, 0.0) } }
            }
        };
        _ = slide.RunAsync(what);
    }

    /// <summary>The window fades in when it opens.</summary>
    public static void FadeIn(Window w) => w.Opened += (_, _) => Fade(w.Content as Visual);

    /// <summary>The color of an edge changes softly.</summary>
    public static Transitions? Edge() => On ? [new BrushTransition { Property = Border.BorderBrushProperty, Duration = Short }] : null;

    static bool WindowsWantsThem()
    {
        if (!OperatingSystem.IsWindows()) return true;
        const uint getClientAreaAnimation = 0x1042;
        int on = 1;
        return !SystemParametersInfo(getClientAreaAnimation, 0, ref on, 0) || on != 0;
    }

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint what, uint n, ref int value, uint how);
}
