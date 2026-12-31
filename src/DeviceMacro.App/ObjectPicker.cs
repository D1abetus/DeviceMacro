using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Chooses which of the objects that can be recognized a step looks for.</summary>
sealed class ObjectPicker : StackPanel
{
    readonly List<string> _chosen;
    readonly List<(CheckBox Box, string Name)> _boxes = [];
    readonly List<(TextBlock Head, WrapPanel Boxes)> _groups = [];
    readonly TextBlock _summary = Ui.Hint("");

    public ObjectPicker(IReadOnlyList<string>? chosen, Action<List<string>> changed)
    {
        Spacing = 8;
        _chosen = [.. chosen ?? []];
        var all = new StackPanel { Spacing = 4, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, Margin = new Thickness(10, 6, 18, 6) };
        foreach (var (group, names) in ScreenObjects.Groups)
        {
            var head = new TextBlock { Text = group, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) };
            var wrap = new WrapPanel();
            foreach (string name in names)
            {
                var box = new CheckBox { Content = name, Width = 145, IsChecked = _chosen.Contains(name) };
                box.IsCheckedChanged += (_, _) =>
                {
                    _chosen.Remove(name);
                    if (box.IsChecked == true) _chosen.Add(name);
                    changed([.. _chosen]);
                    Tell();
                };
                _boxes.Add((box, name));
                wrap.Children.Add(box);
            }
            _groups.Add((head, wrap));
            all.Children.Add(head);
            all.Children.Add(wrap);
        }
        var search = new TextBox { Watermark = "Search, such as horse", Width = 240, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        search.TextChanged += (_, _) => Show(search.Text?.Trim() ?? "");
        Children.Add(search);
        Children.Add(new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = new ScrollViewer { Content = all, Height = 170, Width = 480 } });
        Children.Add(_summary);
        (_summary.MaxWidth, _summary.HorizontalAlignment) = (480, Avalonia.Layout.HorizontalAlignment.Left);
        Tell();
    }

    void Show(string wanted)
    {
        foreach (var (box, name) in _boxes) box.IsVisible = name.Contains(wanted, StringComparison.OrdinalIgnoreCase);
        foreach (var (head, boxes) in _groups) head.IsVisible = boxes.IsVisible = boxes.Children.Any(b => b.IsVisible);
    }

    void Tell() => _summary.Text = _chosen.Count == 0 ? "Nothing is chosen, so any of these will do." : $"Looks for: {string.Join(" or ", _chosen)}";
}
