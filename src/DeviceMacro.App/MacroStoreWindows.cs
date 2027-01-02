using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The older versions of a macro, with the steps of the chosen one.</summary>
public sealed class VersionsWindow : Dialog
{
    public KeptMacro? Chosen { get; private set; }

    public VersionsWindow(AppModel model, Macro macro) : base($"Older versions of {macro.Name}", ok: "Go back to this version")
    {
        var all = model.Kept.Versions(macro.Id);
        OkButton.IsEnabled = false;
        if (all.Count == 0)
        {
            SetBody(new TextBlock { Text = $"There are no older versions yet. When you change the macro, how it was before is kept. The {MacroStore.MostVersions} latest are here.", Width = 400, TextWrapping = TextWrapping.Wrap });
            OkButton.IsVisible = false;
            return;
        }
        var steps = new StackPanel { Spacing = 3 };
        var list = new ListBox { Width = 210, Height = 400 };
        AutomationProperties.SetName(list, "Versions");
        foreach (var k in all)
            list.Items.Add(new ListBoxItem { Content = new StackPanel { Children = { new TextBlock { Text = k.When.ToLocalTime().ToString("g") }, Ui.Hint(AppModel.Count(k.Macro.AllSteps.Count(), "step")) } } });
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            Chosen = all[list.SelectedIndex];
            OkButton.IsEnabled = !MacroStore.Same(Chosen.Macro, macro);
            steps.Children.Clear();
            if (!OkButton.IsEnabled) steps.Children.Add(Ui.Hint("This is the same as the macro now."));
            foreach (var (name, its) in Chosen.Macro.Lists)
            {
                if (Chosen.Macro.Branches is { Count: > 0 }) steps.Children.Add(new TextBlock { Text = name, FontWeight = FontWeight.SemiBold, Margin = new(0, 8, 0, 2) });
                var depths = MacroBlocks.Depths(its);
                // A long recording would take long to draw, and nobody reads it all here.
                foreach (var (i, s) in its.Index().Take(MostShown))
                    steps.Children.Add(new TextBlock { Text = $"{i + 1}  {MacroText.Describe(s)}", TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(depths[i] * 16, 0, 0, 0), Opacity = s.Off == true ? 0.45 : 1 });
                if (its.Count > MostShown) steps.Children.Add(Ui.Hint($"and {its.Count - MostShown} more"));
            }
        };
        var right = new Border { Width = 430, Height = 400, Padding = new(12), BorderBrush = Ui.Line, BorderThickness = new(1), CornerRadius = new(8), Child = new ScrollViewer { Content = steps } };
        SetBody(Ui.Column(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { list, right } }, Ui.Hint("The name, the shortcut and the events of the macro stay. Undo (Ctrl+Z) brings back how it was.")));
        list.SelectedIndex = 0;
    }

    const int MostShown = 300;
}

/// <summary>Macros that were deleted.</summary>
public sealed class BinWindow : Dialog
{
    readonly AppModel _model;
    readonly StackPanel _list = new() { Spacing = 6 };
    /// <summary>The one that was taken back last.</summary>
    public Macro? Restored { get; private set; }

    public BinWindow(AppModel model) : base("Recycle bin", false, "Close")
    {
        _model = model;
        Button empty = null!;
        empty = Ui.Button("Empty the recycle bin", () => Ui.Confirm(empty, "Delete all of these macros for good?", "Delete all", () =>
        {
            foreach (var k in _model.Kept.Dropped()) _model.Kept.Remove(k, false);
            Draw();
        }));
        Ends.Children.Insert(0, empty);
        var body = Ui.Column(Ui.Hint($"Deleted macros stay here for {MacroStore.DaysInBin} days. Buttons that used a macro do not get it back by themselves."), new ScrollViewer { MaxHeight = 420, Content = _list });
        body.Width = 560;
        SetBody(body);
        Draw();
    }

    void Draw()
    {
        _list.Children.Clear();
        var all = _model.Kept.Dropped();
        Ends.Children[0].IsEnabled = all.Count > 0;
        if (all.Count == 0) _list.Children.Add(new TextBlock { Text = "The recycle bin is empty." });
        foreach (var k in all)
        {
            int left = Math.Max(1, (int)Math.Ceiling(MacroStore.DaysInBin - (DateTime.UtcNow - k.When).TotalDays));
            var back = Ui.Button("Restore", () => { Restored = _model.Restore(k); Draw(); });
            AutomationProperties.SetName(back, $"Restore {k.Macro.Name}");
            Button gone = null!;
            gone = Ui.Button("Delete", () => Ui.Confirm(gone, $"Delete \"{k.Macro.Name}\" for good?", "Delete for good", () => { _model.Kept.Remove(k, false); Draw(); }));
            AutomationProperties.SetName(gone, $"Delete {k.Macro.Name} for good");
            var buttons = Ui.Row(back, gone);
            DockPanel.SetDock(buttons, Dock.Right);
            var text = new StackPanel { Children = { new TextBlock { Text = k.Macro.Name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                Ui.Hint($"{AppModel.Count(k.Macro.AllSteps.Count(), "step")}, deleted {k.When.ToLocalTime():g}, {AppModel.Count(left, "day")} left") } };
            _list.Children.Add(new DockPanel { Children = { buttons, text } });
        }
    }
}
