using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace DeviceMacro.App;

/// <summary>
/// Shows a window in the text size of the settings. Everything around the texts grows with them, so that they always fit.
/// A window that is too small for the size gets the biggest one that fits.
/// </summary>
sealed class TextZoom : Decorator
{
    static event Action? Changed;
    /// <summary>1 is the usual size.</summary>
    public static double Chosen { get; private set; } = 1;

    readonly Size? _least;
    double _now = 1;

    /// <param name="least">The space that the content needs at the usual size. Null for a window that is as big as its content.</param>
    public TextZoom(Control content, Size? least = null) => (_least, Child) = (least, content);

    /// <summary>The same for every window at once.</summary>
    public static void Use(int percent)
    {
        if (percent / 100.0 == Chosen) return;
        Chosen = percent / 100.0;
        Changed?.Invoke();
    }

    /// <summary>Makes an ordinary window big enough for the size, as far as the screen has room.</summary>
    public static void Grow(Window w)
    {
        if (w.WindowState != WindowState.Normal || (w.Screens.ScreenFromWindow(w) ?? w.Screens.Primary) is not { } screen) return;
        // With room for the frame of the window.
        double most(double pixels) => pixels / screen.Scaling - 40;
        w.Width = Math.Max(w.Width, Math.Min(w.MinWidth * Chosen, most(screen.WorkingArea.Width)));
        w.Height = Math.Max(w.Height, Math.Min(w.MinHeight * Chosen, most(screen.WorkingArea.Height)));
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Changed += InvalidateMeasure;
        InvalidateMeasure();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Changed -= InvalidateMeasure;
    }

    protected override Size MeasureOverride(Size space)
    {
        if (Child is not { } child) return default;
        double scale = Chosen;
        if (scale > 1)
        {
            var need = _least ?? Natural(child);
            scale = Math.Min(scale, Math.Max(1, Math.Min(space.Width / need.Width, space.Height / need.Height)));
        }
        if (scale != _now)
        {
            _now = scale;
            child.RenderTransformOrigin = RelativePoint.TopLeft;
            child.RenderTransform = scale == 1 ? null : new ScaleTransform(scale, scale);
        }
        child.Measure(space / scale);
        return child.DesiredSize * scale;
    }

    static Size Natural(Control child)
    {
        child.Measure(Size.Infinity);
        return new(Math.Max(1, child.DesiredSize.Width), Math.Max(1, child.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        Child?.Arrange(new(size / _now));
        return size;
    }

    // --- menus, lists and tips ---------------------------------------------------------

    /// <summary>
    /// Those that open over the windows are small windows of their own. Some of them follow the size of what they belong to by themselves, and the others get it here.
    /// </summary>
    static ITransform? Own(ITransform? followed) => followed ?? (Chosen == 1 ? null : new ScaleTransform(Chosen, Chosen));

    public static void AddTo(Application app)
    {
        foreach (var type in new[] { typeof(PopupRoot), typeof(OverlayPopupHost) })
        {
            if (app.Styles.TryGetResource(type, null, out object? usual) && usual is ControlTheme theme)
                app.Resources[type] = new ControlTheme(type) { BasedOn = theme, Setters = { new Setter(TemplatedControl.TemplateProperty, Popups()) } };
        }
    }

    static FuncControlTemplate Popups() => new((_, names) =>
    {
        ContentPresenter inside = new()
        {
            Name = "PART_ContentPresenter",
            [!ContentPresenter.BackgroundProperty] = new TemplateBinding(TemplatedControl.BackgroundProperty),
            [!ContentPresenter.ContentTemplateProperty] = new TemplateBinding(ContentControl.ContentTemplateProperty),
            [!ContentPresenter.ContentProperty] = new TemplateBinding(ContentControl.ContentProperty),
            [!ContentPresenter.PaddingProperty] = new TemplateBinding(TemplatedControl.PaddingProperty)
        };
        Border behind = new() { Name = "PART_TransparencyFallback", IsHitTestVisible = false };
        names.Register("PART_ContentPresenter", inside);
        names.Register("PART_TransparencyFallback", behind);
        return new LayoutTransformControl
        {
            Child = new Panel { Children = { behind, new VisualLayerManager { IsPopup = true, Child = inside } } },
            [!LayoutTransformControl.LayoutTransformProperty] = new TemplateBinding(PopupRoot.TransformProperty) { Converter = new FuncValueConverter<Transform?, ITransform?>(Own) }
        };
    });
}
