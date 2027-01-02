using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DeviceMacro.Core;
using Icon = DeviceMacro.App.MacroEditor.Icon;

namespace DeviceMacro.App;

/// <summary>How big the lines of the steps are drawn.</summary>
/// <param name="Height">Of the card itself.</param>
/// <param name="Gap">Between two cards.</param>
sealed record RowLook(double Height, double Gap, double Tile, double Font, double Round)
{
    public static readonly RowLook Large = new(38, 6, 26, 14, 8), Medium = new(30, 4, 22, 13.5, 7), Small = new(24, 2, 18, 13, 5);
    public double Whole => Height + Gap;

    /// <summary>The biggest one with which so many lines are in sight at once, or the smallest one.</summary>
    public static RowLook Of(RowSize wanted, int lines, double height) => wanted switch
    {
        RowSize.Large => Large, RowSize.Medium => Medium, RowSize.Small => Small,
        // Before the list has a place on the screen.
        _ => height <= 0 || lines * Large.Whole <= height ? Large : lines * Medium.Whole <= height ? Medium : Small
    };
}

/// <summary>What is going on with a step.</summary>
enum RowMark { None, Next, Playing }

/// <summary>Puts parts of a text and boxes after each other on one line. What does not fit is cut off.</summary>
sealed class PartsLine : Panel
{
    /// <summary>In less room than this nothing can be read.</summary>
    const double Least = 14;

    protected override Size MeasureOverride(Size space)
    {
        double left = space.Width, high = 0;
        foreach (var c in Children)
        {
            c.Measure(new(Math.Max(0, left), space.Height));
            left -= c.DesiredSize.Width;
            high = Math.Max(high, c.DesiredSize.Height);
        }
        return new(double.IsInfinity(space.Width) ? Children.Sum(c => c.DesiredSize.Width) : space.Width - Math.Max(0, left), high);
    }

    protected override Size ArrangeOverride(Size size)
    {
        double x = 0;
        foreach (var c in Children)
        {
            double w = Math.Min(c.DesiredSize.Width, Math.Max(0, size.Width - x));
            bool fits = w >= Math.Min(Least, c.DesiredSize.Width);
            c.Opacity = fits ? 1 : 0;
            c.Arrange(new(x, (size.Height - c.DesiredSize.Height) / 2, w, c.DesiredSize.Height));
            // Nothing comes after a part that is not there.
            x = fits ? x + w : size.Width;
        }
        return size;
    }
}

/// <summary>One step in the list: a card in the color of its menu, with the lines of the blocks that it is in.</summary>
sealed partial class StepRow : Panel
{
    internal const string Green = "#3CCB7F";
    const int MostIndents = 8;

    readonly Border _card, _lit;
    readonly ContentControl _end = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0) };
    readonly Control? _pill;
    readonly Func<Control> _tools;
    Control? _made;
    (bool Selected, bool Alone, RowMark Mark)? _now;
    public bool IsLit => _lit.IsVisible;
    public RowMark Mark => _now?.Mark ?? RowMark.None;

    /// <summary>A wide row has the name of its menu at its end.</summary>
    /// <param name="rails">The colors of the blocks around the step, the outermost first.</param>
    /// <param name="arrow">Opens and closes a block, or null.</param>
    /// <param name="more">What is not in the text, in grey after it.</param>
    /// <param name="tools">Makes the buttons of a step that is selected alone.</param>
    /// <param name="off">It is not played, so it is pale.</param>
    public StepRow(MacroStep step, int number, IReadOnlyList<IBrush> rails, RowLook look, bool narrow, Control? arrow, string more, Func<Control> tools, bool off = false)
    {
        _tools = tools;
        var g = StepCatalog.GroupOf(step);
        double indent = narrow ? 14 : 24;
        int depth = Math.Min(rails.Count, MostIndents);
        for (int i = 0; i < depth; i++)
            Children.Add(new Border { Width = 2, Background = rails[i], Opacity = 0.6, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(i * indent + (narrow ? 5 : 10), 0, 0, 0) });

        var tile = new Border { Width = look.Tile, Height = look.Tile, CornerRadius = new(look.Round - 2), Background = FolderLooks.Tint(g.Color, 0.2), Child = Centered(new Icon(g.Shape, g.Brush, look.Tile * 0.68)) };
        var line = new PartsLine { VerticalAlignment = VerticalAlignment.Center, Margin = new(narrow ? 7 : 10, 0, 0, 0) };
        foreach (var c in Text(step, look)) line.Children.Add(c);
        if (StepPicture.Of(step) is { } picture) line.Children.Add(new Border { Child = StepPicture.Shown(picture, 90, look.Height - 8), BorderBrush = Ui.Muted, BorderThickness = new(1), Margin = new(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        if (off) more = more.Length > 0 ? $"off, {more}" : "off";
        if (more.Length > 0) line.Children.Add(new TextBlock { Text = more, Foreground = Ui.Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(14, 0, 0, 0) });
        if (!narrow) _pill = new Border
        {
            CornerRadius = new(10), Padding = new(9, look == RowLook.Small ? 0 : 2), Background = FolderLooks.Tint(g.Color, 0.16),
            Child = new TextBlock { Text = g.Name, FontSize = look == RowLook.Small ? 11 : 12, Foreground = g.Brush }
        };
        var count = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, HorizontalAlignment = HorizontalAlignment.Right };
        if (step.Breakpoint == true)
        {
            var dot = new Avalonia.Controls.Shapes.Ellipse { Width = 8, Height = 8, Fill = BigButton.Red, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(dot, "Debug stops here");
            count.Children.Add(dot);
        }
        count.Children.Add(new TextBlock { Text = $"{number}", Foreground = step.Breakpoint == true ? BigButton.Red : Ui.Muted, FontSize = 12 });
        var inside = new Grid { ColumnDefinitions = new(narrow ? "4,24,18,Auto,*,Auto" : "4,30,24,Auto,*,Auto") };
        Control[] cells = [new Border { Background = g.Brush, CornerRadius = new(2), Margin = new(0, 3) }, count, arrow ?? new Panel(), tile, line, _end];
        foreach (var (i, c) in cells.Index())
        {
            if (i > 0) c.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(c, i);
            inside.Children.Add(c);
        }
        _lit = new() { CornerRadius = new(look.Round - 1), IsVisible = false };
        _card = new()
        {
            Height = look.Height, Margin = new(depth * indent, look.Gap / 2, 0, look.Gap / 2), CornerRadius = new(look.Round), Background = Ui.Panel, BorderBrush = Ui.Line, BorderThickness = new(1),
            Child = new Panel { Children = { _lit, inside } }
        };
        if (off) line.Opacity = tile.Opacity = 0.45;
        Background = Brushes.Transparent;
        Children.Add(_card);
        Avalonia.Automation.AutomationProperties.SetName(this, MacroText.Describe(step) + (off ? " (off)" : ""));
    }

    static Control Centered(Control c)
    {
        (c.HorizontalAlignment, c.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        return c;
    }

    [GeneratedRegex(@"\b(END IF|END REPEAT|REPEAT|UNTIL|ELSE|IF|Label)\b")]
    private static partial Regex Words();

    /// <summary>What the step does, with its values in boxes and the words of IF and REPEAT in bold.</summary>
    static IEnumerable<Control> Text(MacroStep step, RowLook look)
    {
        bool block = step.IsCondition || step.Kind is StepKind.Else or StepKind.EndIf or StepKind.Repeat or StepKind.EndRepeat or StepKind.Label;
        bool group = step.Kind == StepKind.Group;
        TextBlock Plain(string text, bool bold) => new()
        {
            Text = text, FontSize = look.Font, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            FontStyle = step.Kind == StepKind.Comment ? FontStyle.Italic : FontStyle.Normal
        };
        // A space at the end of a text has no width, so the gap is made with an edge.
        bool gap = false;
        foreach (var (text, value) in step.Kind == StepKind.Comment ? [(MacroText.Describe(step), false)] : MacroText.Parts(step))
        {
            if (value)
            {
                yield return new Border
                {
                    Background = Ui.Line, CornerRadius = new(5), Padding = new(6, look == RowLook.Small ? 0 : 2), Margin = new(gap ? 5 : 0, 0, 0, 0),
                    Child = Ui.ColorOf(text) is { } color ? Ui.Row(new Border { Width = 14, Height = 14, CornerRadius = new(3), Background = color, BorderBrush = Ui.Muted, BorderThickness = new(1), VerticalAlignment = VerticalAlignment.Center }, Plain(text, false))
                        : Plain(text.ReplaceLineEndings(" "), false)
                };
                gap = false;
                continue;
            }
            foreach (string part in block ? Words().Split(text) : [text])
            {
                if (part.Trim().Length > 0)
                {
                    var t = Plain(part.Trim(), group || block && Words().IsMatch(part) && part.Trim() == Words().Match(part).Value);
                    t.Margin = new(gap || part[0] == ' ' ? 5 : 0, 0, 0, 0);
                    yield return t;
                    gap = part[^1] == ' ';
                }
                else gap |= part.Length > 0;
            }
        }
    }

    /// <summary>The color of the card, and what is at its end.</summary>
    /// <param name="alone">No other step is selected, so it has its buttons.</param>
    public void Show(bool selected, bool alone, RowMark mark)
    {
        if (_now == (selected, alone, mark)) return;
        _now = (selected, alone, mark);
        string? color = mark switch { RowMark.Playing => Green, RowMark.Next => "#F59E42", _ => null };
        _card.BorderBrush = color != null ? FolderLooks.Tone(color) : selected ? Ui.Accent : Ui.Line;
        _card.BoxShadow = mark == RowMark.Playing ? new(new BoxShadow { Blur = 12, Spread = 1, Color = Color.Parse("#A03CCB7F") }) : default;
        _lit.IsVisible = selected || color != null;
        (_lit.Background, _lit.Opacity) = color != null ? (FolderLooks.Tone(color), 0.14) : (Ui.Accent, 0.2);
        _end.Content = alone ? _made ??= _tools() : color != null ? new TextBlock { Text = mark == RowMark.Playing ? "Playing" : "Next", FontSize = 12, Foreground = FolderLooks.Tone(color) } : _pill;
    }
}
