using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The big red button that stops every macro. It has the shape of the app's logo, with a stop sign and its shortcut in it.</summary>
sealed class EmergencyButton : Button
{
    protected override Type StyleKeyOverride => typeof(Button);
    readonly Face _face;
    readonly Panel _sign;
    readonly Border _stop = new() { Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
    readonly StackPanel _keys = new() { Spacing = 5 };
    readonly AppModel _model;

    public EmergencyButton(AppModel model)
    {
        _model = model;
        (Padding, BorderThickness, CornerRadius) = (new(10, 0, 10, 4), new(0), new(20));
        // The theme's own colors for a button under the mouse would show around the hexagon.
        foreach (string state in new[] { "", "PointerOver", "Pressed" }) Resources["ButtonBackground" + state] = Brushes.Transparent;
        _face = new Face(this);
        // Long shortcuts get smaller, so that they never go over the edge.
        var inside = new StackPanel
        {
            Spacing = 12, VerticalAlignment = VerticalAlignment.Center,
            Children = { _stop, new Viewbox { Child = _keys, MaxWidth = 128, StretchDirection = StretchDirection.DownOnly } }
        };
        _sign = new Panel { Children = { _face, inside } };
        Content = new StackPanel
        {
            Spacing = 8,
            Children = { _sign, new TextBlock { Text = "Stop all macros", FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = Ui.Ink, HorizontalAlignment = HorizontalAlignment.Center } }
        };
        AutomationProperties.SetName(this, "Stop all macros");
        Click += (_, _) => model.StopMacros();
        ContextRequested += (_, e) =>
        {
            e.Handled = true;
            ShortcutRow.Change(model, HotKeys.Use.StopAll, this);
        };
        ShowKeys();
        model.Changed += ShowKeys;
    }

    List<string>? _shown;

    void ShowKeys()
    {
        var keys = Shortcuts.Keys(_model.Config, HotKeys.Use.StopAll);
        if (_shown != null && keys.SequenceEqual(_shown)) return;
        _shown = [.. keys];
        var names = keys.Select(KeyLabels.InMacro).ToArray();
        // One row for a short shortcut, otherwise two.
        var rows = names.Length < 2 || names.Length == 2 && names.Sum(n => n.Length) <= 14 ? [names] : names.Chunk((names.Length + 1) / 2).ToArray();
        _keys.Children.Clear();
        if (names.Length > 0)
            foreach (var row in rows)
            {
                var line = Ui.Row([.. row.Select(Cap)]);
                (line.Spacing, line.HorizontalAlignment) = (5, HorizontalAlignment.Center);
                _keys.Children.Add(line);
            }
        ((Control)_keys.Parent!).IsVisible = names.Length > 0;
        double side = rows.Length > 1 ? 48 : 60;
        (_stop.Width, _stop.Height, _stop.CornerRadius) = (side, side, new(side / 5.4));
        ToolTip.SetTip(this, "Stops every running macro and sound at once, and lets go of their keys and mouse buttons. " + (names.Length > 0 ? "A right-click changes the shortcut." : "A right-click adds a shortcut."));
        AutomationProperties.SetHelpText(this, names.Length > 0 ? $"Shortcut: {MacroText.Keys(keys)}" : "No shortcut");
    }

    static Border Cap(string name) => new()
    {
        Background = CapFill, BorderBrush = CapEdge, BorderThickness = new(1), CornerRadius = new(5), Padding = new(8, 3),
        Child = new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White }
    };

    // The button is dark inside in every theme.
    static readonly IBrush CapFill = new SolidColorBrush(Color.Parse("#3A2A30")), CapEdge = new SolidColorBrush(Color.Parse("#6B555C"));

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_sign == null || e.Property != IsPressedProperty && e.Property != IsPointerOverProperty) return;
        _face.InvalidateVisual();
        // It goes in a little when it is pressed.
        _sign.RenderTransform = IsPressed ? new ScaleTransform(0.95, 0.95) : null;
    }

    sealed class Face : Control
    {
        /// <summary>The hexagon is narrower than it is high.</summary>
        const double High = 222, Wide = 196, Size = 2.38;
        static readonly Geometry Hexagon = Geometry.Parse("M50,8 L86.4,29 L86.4,71 L50,92 L13.6,71 L13.6,29 Z");
        static readonly IBrush Inside = new SolidColorBrush(Color.Parse("#1B1216")), InsideLit = new SolidColorBrush(Color.Parse("#3A1822")), InsidePressed = new SolidColorBrush(Color.Parse("#6B1B30"));
        static readonly IPen Edge = new Pen(new LinearGradientBrush
        {
            StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(1, 1, RelativeUnit.Relative),
            GradientStops = { new(Color.Parse("#FF7A5C"), 0), new(Color.Parse("#E0245E"), 1) }
        }, 6.5, lineJoin: PenLineJoin.Round);
        readonly Button _button;

        public Face(Button button) => (_button, Width, Height) = (button, Wide, High);

        public override void Render(DrawingContext dc)
        {
            using var _ = dc.PushTransform(Matrix.CreateScale(Size, Size) * Matrix.CreateTranslation(Wide / 2 - 50 * Size, High / 2 - 50 * Size));
            dc.DrawGeometry(_button.IsPressed ? InsidePressed : _button.IsPointerOver ? InsideLit : Inside, Edge, Hexagon);
        }
    }
}
