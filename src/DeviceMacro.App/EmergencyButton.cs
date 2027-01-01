using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace DeviceMacro.App;

/// <summary>The big red button that stops every macro. It has the shape of the app's logo, with a stop sign in it.</summary>
sealed class EmergencyButton : Button
{
    protected override Type StyleKeyOverride => typeof(Button);
    readonly Face _face;

    public EmergencyButton(Action stop)
    {
        (Padding, BorderThickness, CornerRadius) = (new(10, 0, 10, 4), new(0), new(20));
        // The theme's own colors for a button under the mouse would show around the hexagon.
        foreach (string state in new[] { "", "PointerOver", "Pressed" }) Resources["ButtonBackground" + state] = Brushes.Transparent;
        _face = new Face(this);
        Content = new StackPanel
        {
            Spacing = 4,
            Children = { _face, new TextBlock { Text = "Stop all macros", FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = Ui.Ink, HorizontalAlignment = HorizontalAlignment.Center } }
        };
        AutomationProperties.SetName(this, "Stop all macros");
        ToolTip.SetTip(this, "Stops every running macro and sound at once, and lets go of their keys and mouse buttons");
        Click += (_, _) => stop();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsPressedProperty || e.Property == IsPointerOverProperty) _face?.InvalidateVisual();
    }

    sealed class Face : Control
    {
        const double Side = 160;
        static readonly Geometry Hexagon = Geometry.Parse("M50,8 L86.4,29 L86.4,71 L50,92 L13.6,71 L13.6,29 Z");
        static readonly IBrush Inside = new SolidColorBrush(Color.Parse("#1B1216")), InsideLit = new SolidColorBrush(Color.Parse("#3A1822")), InsidePressed = new SolidColorBrush(Color.Parse("#6B1B30"));
        static readonly IPen Edge = new Pen(new LinearGradientBrush
        {
            StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(1, 1, RelativeUnit.Relative),
            GradientStops = { new(Color.Parse("#FF7A5C"), 0), new(Color.Parse("#E0245E"), 1) }
        }, 9, lineJoin: PenLineJoin.Round);
        readonly Button _button;

        public Face(Button button) => (_button, Width, Height) = (button, Side, Side);

        public override void Render(DrawingContext dc)
        {
            // It goes in a little when it is pressed.
            double size = Side / 100 * (_button.IsPressed ? 0.95 : 1), at = (Side - size * 100) / 2;
            using var _ = dc.PushTransform(Matrix.CreateScale(size, size) * Matrix.CreateTranslation(at, at));
            dc.DrawGeometry(_button.IsPressed ? InsidePressed : _button.IsPointerOver ? InsideLit : Inside, Edge, Hexagon);
            dc.DrawRectangle(Brushes.White, null, new Rect(36, 36, 28, 28), 5, 5);
        }
    }
}
