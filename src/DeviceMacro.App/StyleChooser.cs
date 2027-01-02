using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The ready looks for a whole page of the Stream Deck, with a key drawn in each.</summary>
static class StyleChooser
{
    static readonly (string Name, DeckStyle Style, string Tip)[] Styles =
    [
        ("Plain", DeckStyle.Plain, "A flat color, as at first"), ("Neon", DeckStyle.Neon, "A dark key with a shining edge in its color"),
        ("Glass", DeckStyle.Glass, "A shiny key with the light falling on it"), ("Single color", DeckStyle.Single, "Dark keys with texts and icons in one color")
    ];
    static readonly string[] Colors = ["#00E5FF", "#3D9BE9", "#7C3AED", "#DB2777", "#EF4444", "#EA580C", "#EAB308", "#22C55E", "#E5E7EB"];

    /// <param name="use">Gets the style, the color or null for each key's own, and true for all pages.</param>
    public static void Show(Button from, DeckPainter painter, DeckPage page, bool many, Action<DeckStyle, string?, bool> use)
    {
        var (style, color) = (page.Style == DeckStyle.Plain ? DeckStyle.Neon : page.Style, page.StyleColor ?? Colors[0]);
        bool one = page.StyleColor != null || page.Keys.Values.All(k => k.Color == DeckLook.FirstColor);
        var previews = Ui.Row();
        var fly = new Flyout();
        void Draw()
        {
            previews.Children.Clear();
            foreach (var (name, s, tip) in Styles)
            {
                // Each key keeps its color, so the example shows some of them.
                string shown = one ? color : page.Keys.Values.Select(k => k.Color).FirstOrDefault(c => c != DeckLook.FirstColor) ?? "#2563EB";
                using var drawn = painter.Draw(new("Music", shown) { Icon = "music", Style = s }, 144, 144);
                var b = new Button
                {
                    Padding = new(6), BorderThickness = new(2), BorderBrush = s == style ? Ui.Accent : Brushes.Transparent, Background = Brushes.Transparent,
                    Content = new StackPanel { Spacing = 6, Children = { new Border { CornerRadius = new(10), ClipToBounds = true, Child = new Image { Source = DeckView.ToBitmap(drawn), Width = 76, Height = 76 } }, new TextBlock { Text = name, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center } } }
                };
                AutomationProperties.SetName(b, name);
                ToolTip.SetTip(b, tip);
                b.Click += (_, _) => { style = s; Draw(); };
                previews.Children.Add(b);
            }
        }
        var pick = Ui.PickColor(color, v => { color = v; Draw(); });
        var swatches = Ui.Wrap([.. Colors.Select(hex =>
        {
            var b = new Button { Width = 28, Height = 28, CornerRadius = new(14), Background = new SolidColorBrush(Color.Parse(hex)), BorderBrush = Ui.Line, BorderThickness = new(1) };
            AutomationProperties.SetName(b, hex);
            b.Click += (_, _) => pick.Color = Color.Parse(hex);
            return (Control)b;
        }), pick]);
        var same = new CheckBox { Content = "The same color on every key", IsChecked = one };
        swatches.IsVisible = one;
        same.IsCheckedChanged += (_, _) =>
        {
            swatches.IsVisible = one = same.IsChecked == true;
            Draw();
        };
        Draw();
        void Use(bool all)
        {
            fly.Hide();
            use(style, one ? color : null, all);
        }
        var buttons = Ui.Row(Ui.Button("Use on this page", () => Use(false)));
        if (many) buttons.Children.Add(Ui.Button("Use on all pages", () => Use(true)));
        var hint = Ui.Hint("New keys on the page get the same look. Texts, icons and pictures stay, and Undo brings back the old look.");
        hint.MaxWidth = 400;
        fly.Content = Ui.Column(previews, same, swatches, buttons, hint);
        fly.Placement = PlacementMode.BottomEdgeAlignedRight;
        fly.ShowAt(from);
    }
}
