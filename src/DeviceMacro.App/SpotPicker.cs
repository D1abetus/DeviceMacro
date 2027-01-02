using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Chooses a spot of a thing from a picture: a square in the middle and an arrow to each side and corner.</summary>
public sealed class SpotPicker : UserControl
{
    static readonly SpotOn[] Order = [SpotOn.TopLeft, SpotOn.Top, SpotOn.TopRight, SpotOn.Left, SpotOn.Middle, SpotOn.Right, SpotOn.BottomLeft, SpotOn.Bottom, SpotOn.BottomRight];
    static readonly double[] Turns = [-45, 0, 45, -90, 0, 90, -135, 180, 135];

    /// <param name="what">What has the spots, such as "object".</param>
    /// <param name="now">Null is a random spot. For variables it is the one that the mouse goes to, which only older macros have.</param>
    /// <param name="mouse">It is for where the mouse goes, and not for X and Y in variables. A random spot can be chosen too.</param>
    public SpotPicker(string what, SpotOn? now, Action<SpotOn?> set, bool mouse = false)
    {
        var chosen = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 220 };
        List<(SpotOn? Value, Button Button)> all = [];
        void Show()
        {
            foreach (var (value, button) in all)
            {
                bool on = value == now;
                button.Background = on ? Ui.Accent : Ui.Well;
                if (button.Content is Shape shape) shape.Fill = on ? Brushes.White : Ui.Muted;
                else button.Foreground = on ? Brushes.White : Ui.Ink;
                AutomationProperties.SetItemStatus(button, on ? "Chosen" : "");
            }
            string spot = now == null ? "" : $"{MacroText.Spots.First(s => s.Value == now).Name} of the {what}.";
            chosen.Text = mouse ? now == null ? $"The mouse goes to a random spot on the {what}." : $"The mouse goes to {spot}"
                : now == null ? "X and Y are the random spot that the mouse goes to." : $"X and Y are {spot}";
        }
        Button Add(SpotOn? value, object content, string name)
        {
            var b = new Button { Content = content };
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) => { now = value; set(value); Show(); };
            all.Add((value, b));
            return b;
        }

        var pad = new Grid { ColumnDefinitions = new("Auto,Auto,Auto"), RowDefinitions = new("Auto,Auto,Auto,Auto"), ColumnSpacing = 4, RowSpacing = 4 };
        for (int i = 0; i < Order.Length; i++)
        {
            string name = MacroText.Spots.First(s => s.Value == Order[i]).Name;
            name = $"{char.ToUpperInvariant(name[0])}{name[1..]}";
            Shape picture = Order[i] == SpotOn.Middle
                ? new Rectangle { Width = 20, Height = 20, RadiusX = 4, RadiusY = 4 }
                : new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M10,1 L17,10 H12 V19 H8 V10 H3 Z"), Width = 20, Height = 20, RenderTransform = new RotateTransform(Turns[i]) };
            var b = Add(Order[i], picture, mouse ? $"Mouse: {name}" : name);
            (b.Width, b.Height, b.Padding) = (38, 38, default);
            (b.HorizontalContentAlignment, b.VerticalContentAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
            ToolTip.SetTip(b, name);
            (b[Grid.RowProperty], b[Grid.ColumnProperty]) = (i / 3, i % 3);
            pad.Children.Add(b);
        }
        if (mouse)
        {
            // Below the arrows and as wide as they are, so that it does not look like the name of one.
            var random = Add(null, "Random spot", "Mouse: Random spot");
            (random.HorizontalAlignment, random.HorizontalContentAlignment) = (HorizontalAlignment.Stretch, HorizontalAlignment.Center);
            (random[Grid.RowProperty], random[Grid.ColumnSpanProperty]) = (3, 3);
            pad.Children.Add(random);
        }
        chosen.VerticalAlignment = VerticalAlignment.Center;
        Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { pad, chosen } };
        Show();
    }
}
