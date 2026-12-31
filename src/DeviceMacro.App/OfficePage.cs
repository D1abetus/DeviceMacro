using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>What a program of Office can do by its shortcuts, with a search. The chosen one goes to the step.</summary>
sealed class OfficePage : DockPanel
{
    readonly OfficeApp _app;
    readonly MacroStep _step;
    readonly Action _picked;
    readonly ListBox _list = new() { Height = 360, Background = Brushes.Transparent };

    /// <param name="picked">Called when another action is chosen.</param>
    /// <param name="done">Called for a double click on an action.</param>
    public OfficePage(OfficeApp app, MacroStep step, Action picked, Action done)
    {
        (_app, _step, _picked) = (app, step, picked);
        var search = new TextBox { Watermark = $"Search the actions of {app.Name}", Margin = new Thickness(0, 0, 0, 10) };
        search.TextChanged += (_, _) => Fill(search.Text ?? "");
        SetDock(search, Dock.Top);
        Children.AddRange([search, new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = _list }]);
        Fill("");
        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedItem is not ListBoxItem { Tag: OfficeAction a } || a.Name == _step.Text) return;
            (_step.Text, _step.Shortcut) = (a.Name, OfficeCatalog.KeyIds(a.Keys));
            _picked();
        };
        _list.DoubleTapped += (_, e) => { if (e.Source is Visual v && Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<ListBoxItem>(v, true) is { Tag: OfficeAction }) done(); };
        // The chosen one can be far down in the list.
        AttachedToVisualTree += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (_list.SelectedIndex >= 0) _list.ScrollIntoView(_list.SelectedIndex); });
    }

    void Fill(string search)
    {
        var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _list.Items.Clear();
        foreach (var (group, actions) in _app.Groups)
        {
            var found = actions.Select(a => (Action: a, Keys: MacroText.Keys(OfficeCatalog.KeyIds(a.Keys))))
                .Where(a => words.All(w => $"{group} {a.Action.Name} {a.Keys} {a.Keys.Replace(" ", "")}".Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToList();
            if (found.Count == 0) continue;
            _list.Items.Add(new ListBoxItem { IsEnabled = false, MinHeight = 0, Padding = new Thickness(10, 10, 10, 4), Content = new TextBlock { Text = group, Foreground = Ui.Muted, FontWeight = FontWeight.SemiBold } });
            foreach (var (action, keys) in found)
            {
                var shown = new TextBlock { Text = keys, Foreground = Ui.Muted, Margin = new Thickness(20, 0, 0, 0) };
                SetDock(shown, Dock.Right);
                var row = new ListBoxItem { Tag = action, MinHeight = 0, Padding = new Thickness(18, 5, 14, 5), HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = new DockPanel { Children = { shown, new TextBlock { Text = action.Name } } } };
                Avalonia.Automation.AutomationProperties.SetName(row, $"{action.Name}, {keys}");
                _list.Items.Add(row);
                if (action.Name == _step.Text) _list.SelectedItem = row;
            }
        }
        if (_list.Items.Count == 0) _list.Items.Add(new ListBoxItem { IsEnabled = false, Content = Ui.Hint("Nothing was found.") });
    }
}
