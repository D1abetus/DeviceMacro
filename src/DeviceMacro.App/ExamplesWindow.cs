using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Ready macros, with the steps of the chosen one.</summary>
public sealed class ExamplesWindow : Dialog
{
    public Example Chosen { get; private set; } = Example.All[0];

    public ExamplesWindow() : base("Example macros", ok: "Add to this folder")
    {
        var list = new ListBox { Width = 270, Height = 400 };
        AutomationProperties.SetName(list, "Examples");
        foreach (var e in Example.All) list.Items.Add(new ListBoxItem { Content = e.Name });
        var right = new StackPanel { Spacing = 6 };
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            Chosen = Example.All[list.SelectedIndex];
            var steps = Chosen.Steps();
            var depths = MacroBlocks.Depths(steps);
            right.Children.Clear();
            right.Children.AddRange([new TextBlock { Text = Chosen.About, TextWrapping = TextWrapping.Wrap }, Title("What to change"), new TextBlock { Text = Chosen.Change, TextWrapping = TextWrapping.Wrap }, Title("Steps")]);
            foreach (var (i, s) in steps.Index())
                right.Children.Add(new TextBlock { Text = $"{i + 1}  {MacroText.Describe(s)}", TextWrapping = TextWrapping.Wrap, Margin = new(depths[i] * 16, 0, 0, 0), Opacity = s.Kind == StepKind.Comment ? 0.7 : 1 });
        };
        list.DoubleTapped += (_, _) => Close(true);
        var box = new Border { Width = 400, Height = 400, Padding = new(14), BorderBrush = Ui.Line, BorderThickness = new(1), CornerRadius = new(8), Child = new ScrollViewer { Content = right } };
        SetBody(Ui.Column(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { list, box } }, Ui.Hint("The example becomes a macro of your own, and it is not played before you press Play.")));
        list.SelectedIndex = 0;
    }

    static TextBlock Title(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, Margin = new(0, 8, 0, 0) };
}
