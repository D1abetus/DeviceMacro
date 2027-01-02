using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace DeviceMacro.App.Images;

/// <summary>The list of what was done to the image, above the layers. A click goes back to how the image was then.</summary>
public sealed partial class ImagePart
{
    readonly StackPanel _steps = new();
    /// <summary>The steps that have a row now. They are the same objects as in the history, so only what is new gets a row.</summary>
    readonly List<HistoryStep> _rowSteps = [];
    HistoryStep? _shownStep;
    Button _undoBelow = null!, _redoBelow = null!;

    Control HistoryPanel()
    {
        _undoBelow = ClipTools.Tool("Undo", ClipTools.Undo, "", () => Run(Undo));
        _redoBelow = ClipTools.Tool("Redo", ClipTools.Redo, "", () => Run(Redo));
        (_keyTips[_undoBelow], _keyTips[_redoBelow]) = (_keyTips[_undo], _keyTips[_redo]);
        var buttons = Ui.Row(_undoBelow, _redoBelow);
        buttons.Spacing = 4;
        var list = new Border { Background = Ui.Well, CornerRadius = new CornerRadius(6), Padding = new Thickness(6), Child = new ScrollViewer { Content = _steps } };
        // The row of options above can get higher, and then there is less room here. The step that was in sight stays there.
        ((ScrollViewer)list.Child).SizeChanged += (sender, e) =>
        {
            if (_shownStep == null || _rowSteps.IndexOf(_shownStep) is not (>= 0 and var at) || ((ScrollViewer)sender!).Offset.Y is var top && (_steps.Children[at].Bounds.Top > top + e.PreviousSize.Height || _steps.Children[at].Bounds.Bottom < top)) return;
            Dispatcher.UIThread.Post(() => { if (at < _steps.Children.Count) _steps.Children[at].BringIntoView(); }, DispatcherPriority.Background);
        };
        var all = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 8, Children = { Ui.Heading("History"), list, buttons } };
        foreach (var (i, c) in all.Children.Index()) Grid.SetRow(c, i);
        return all;
    }

    void ShowHistory()
    {
        IReadOnlyList<HistoryStep> steps = _history?.Steps ?? [];
        // The oldest ones go first when the memory is full, and the newest ones when something else is done after Undo.
        while (_rowSteps.Count > 0 && (steps.Count == 0 || _rowSteps[0] != steps[0])) Drop(0);
        int same = 0;
        while (same < _rowSteps.Count && same < steps.Count && _rowSteps[same] == steps[same]) same++;
        while (_rowSteps.Count > same) Drop(_rowSteps.Count - 1);
        for (int i = same; i < steps.Count; i++)
        {
            _rowSteps.Add(steps[i]);
            _steps.Children.Add(StepRow(steps[i]));
        }
        int now = _history?.At ?? -1;
        foreach (var (i, c) in _steps.Children.Index())
        {
            ((Border)c).Background = i == now ? Ui.Chosen : Brushes.Transparent;
            // What was taken back can still be done again.
            c.Opacity = i > now ? 0.45 : 1;
        }
        var shown = now < 0 ? null : steps[now];
        if (shown != null && shown != _shownStep) Dispatcher.UIThread.Post(() =>
        {
            if (_rowSteps.IndexOf(shown) is not (>= 0 and var at)) return;
            _steps.Children[at].BringIntoView();
        }, DispatcherPriority.Background);
        _shownStep = shown;

        void Drop(int i)
        {
            _rowSteps.RemoveAt(i);
            _steps.Children.RemoveAt(i);
        }
    }

    Border StepRow(HistoryStep step)
    {
        var row = Ui.Row(new Viewbox { Width = 16, Height = 16, Child = new Canvas { Width = 20, Height = 20, Children = { new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(PictureOf(step)), Stroke = Ui.Outline, StrokeThickness = 1.6, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round } } } },
            new TextBlock { Text = step.What, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 200, VerticalAlignment = VerticalAlignment.Center });
        row.Spacing = 8;
        var all = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 3), Child = row };
        AutomationProperties.SetName(all, "Step " + step.What);
        all.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(all).Properties.IsLeftButtonPressed) return;
            Run(() => GoTo(step));
            _view.Focus();
        };
        return all;
    }

    void GoTo(HistoryStep step)
    {
        if (_busy || _inPanel || _view.Busy || _history is not { } h) return;
        int to = h.Steps.ToList().IndexOf(step);
        if (to < 0 || to == h.At) return;
        while (h.At != to)
        {
            var was = h.Now;
            if (to < h.At) h.Undo();
            else h.Redo();
            // Each size is shown on the way, so that the image stays in its place when its edges were dragged.
            if ((was.Width, was.Height) != (h.Now.Width, h.Now.Height)) _view.Show(h.Now);
        }
        Tell("");
        ShowAll();
    }

    static string PictureOf(HistoryStep step)
    {
        static string Tool(ImageTool t) => ImageTools.Of(t).Shape;
        return step.What switch
        {
            "New image" => ImageTools.New,
            "Open the image" => ImageTools.Open,
            "Select" or "Select all" or "Select the other parts" or "Soft edge" => Tool(ImageTool.SelectBox),
            "Deselect" => "M2,5 V2 H5 M8,2 H12 M15,2 H18 V5 M18,8 V12 M18,15 V18 H15 M12,18 H8 M5,18 H2 V15 M2,12 V8 M7,7 L13,13 M13,7 L7,13",
            "Move selection" => Tool(ImageTool.MoveSelection),
            "Move" or "Move layers" or "Change size" => Tool(ImageTool.Move),
            "Paint" => Tool(ImageTool.Brush),
            "Erase" => Tool(ImageTool.Eraser),
            "Fill" => Tool(ImageTool.Fill),
            "Gradient" => Tool(ImageTool.Gradient),
            "Shadow, glow and border" => "M2,2 H13 V13 H2 Z M15.5,6 V15.5 H6 M18,8.5 V18 H8.5",
            "Clone" => Tool(ImageTool.Clone),
            "Repair" => Tool(ImageTool.Heal),
            "Blur" or "Pixelate" => Tool(ImageTool.Hide),
            "Crop" or "Trim" or "Change the canvas" or "Room around the image" => Tool(ImageTool.Crop),
            "Change the size" => "M8,2 H2 V8 M2,2 L8,8 M12,18 H18 V12 M18,18 L12,12",
            "Turn" or "Turn right" => ImageTools.TurnRight,
            "Turn left" => ImageTools.TurnLeft,
            "Mirror" => "M10,2 V18 M7,5 L2,16 H7 Z M13,5 L18,16 H13 Z",
            "New layer" or "Add a layer" => ImageTools.Plus,
            "Copy the layer" or "Copy layers" => ClipTools.Copy,
            "Move the layer" => "M6,16 V4 M3,7 L6,4 L9,7 M14,4 V16 M11,13 L14,16 L17,13",
            "Add a guide" or "Move a guide" or "Remove a guide" => "M7,2 V18 M2,12 H18",
            "Join layers" => ImageTools.Merge,
            "Join all layers" => ImageTools.MergeAll,
            "Delete" or "Delete the layer" or "Delete layers" => ClipTools.Delete,
            "Hide a layer" => ImageTools.NoEye,
            "Show a layer" => ImageTools.Eye,
            "Rename the layer" or "Change the text" => Tool(ImageTool.Text),
            "Change the opacity" or "Change how layers mix" => "M10,2 C14,7 16,10 16,12.5 A6,6 0 0 1 4,12.5 C4,10 6,7 10,2 Z",
            var w when w.Contains("mask", StringComparison.OrdinalIgnoreCase) => ImageTools.Mask,
            // A mark has the name of its layer, so the picture comes from the mark.
            _ when step.OfMark is { } kind => Tool(Enum.Parse<ImageTool>(kind.ToString())),
            // The rest change the light and the colors.
            _ => "M2,5 H11 M15,5 H18 M15,5 A2,2 0 1 1 11,5 A2,2 0 1 1 15,5 M2,14 H5 M9,14 H18 M9,14 A2,2 0 1 1 5,14 A2,2 0 1 1 9,14"
        };
    }
}
