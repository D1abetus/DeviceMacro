using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace DeviceMacro.App;

/// <summary>The big red button that stops every macro. It looks like the emergency stop of a machine.</summary>
sealed class EmergencyButton : Button
{
    protected override Type StyleKeyOverride => typeof(Button);

    public EmergencyButton(Action stop)
    {
        (Padding, BorderThickness, CornerRadius) = (new Thickness(0), new Thickness(0), new CornerRadius(20));
        // The theme's own colors for a button under the mouse would show around the plate.
        foreach (string state in new[] { "", "PointerOver", "Pressed" }) Resources["ButtonBackground" + state] = Brushes.Transparent;
        Content = new Face(this);
        AutomationProperties.SetName(this, "Stop all macros");
        ToolTip.SetTip(this, "Stops every running macro and sound at once, and lets go of their keys and mouse buttons");
        Click += (_, _) => stop();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsPressedProperty || e.Property == IsPointerOverProperty) (Content as Control)?.InvalidateVisual();
    }

    sealed class Face : Control
    {
        const double Side = 200;
        static readonly Point Middle = new(Side / 2, Side / 2);
        static readonly IBrush Yellow = new SolidColorBrush(Color.Parse("#FFC917")), Ink = new SolidColorBrush(Color.Parse("#17181A")), Collar = new SolidColorBrush(Color.Parse("#2B2D31")), Rim = new SolidColorBrush(Color.Parse("#8E1414"));
        static readonly IBrush Cap = Round("#F4574F", "#D01F1F"), CapLit = Round("#FF7A70", "#E32B2B");
        static readonly Typeface Bold = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
        readonly Button _button;

        public Face(Button button) => (_button, Width, Height) = (button, Side, Side);

        static IBrush Round(string light, string dark) => new RadialGradientBrush
        {
            Center = new RelativePoint(0.38, 0.32, RelativeUnit.Relative), GradientOrigin = new RelativePoint(0.38, 0.32, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.75, RelativeUnit.Relative), RadiusY = new RelativeScalar(0.75, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.Parse(light), 0), new GradientStop(Color.Parse(dark), 1) }
        };

        public override void Render(DrawingContext dc)
        {
            dc.DrawRectangle(Yellow, null, new Rect(0, 0, Side, Side), 20, 20);
            Write(dc, "STOP ALL", 19);
            Write(dc, "MACROS", Side - 19);
            dc.DrawEllipse(Collar, null, Middle, 66, 66);
            // The cap stands above the plate, and goes down when it is pressed.
            double up = _button.IsPressed ? 1 : 6;
            dc.DrawEllipse(Rim, null, Middle, 58, 58);
            dc.DrawEllipse(_button.IsPointerOver ? CapLit : Cap, null, Middle - new Point(0, up), 58, 58);
        }

        static void Write(DrawingContext dc, string text, double y)
        {
            var t = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Bold, 18, Ink);
            dc.DrawText(t, new Point((Side - t.Width) / 2, y - t.Height / 2));
        }
    }
}
