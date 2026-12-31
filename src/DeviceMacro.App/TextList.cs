using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DeviceMacro.App;

/// <summary>A numbered list of texts, where the order matters. Buttons add, change and delete them, and arrows or the mouse move them.</summary>
sealed class TextList : StackPanel
{
    const double RowHeight = 32, DragStart = 6;

    readonly List<string> _texts;
    readonly Action<List<string>> _changed;
    readonly StackPanel _rows = new() { Background = Brushes.Transparent };
    readonly ScrollViewer _scroll;
    readonly Border _frame;
    readonly Button _edit, _delete, _up, _down;
    int _chosen = -1, _editing = -1;
    /// <summary>What the edited text was before. Null for a new one.</summary>
    string? _before;
    double? _pressedAt;
    bool _dragging;

    public TextList(IEnumerable<string>? texts, Action<List<string>> changed)
    {
        (_texts, _changed, Spacing) = ([.. texts ?? []], changed, 8);
        _scroll = new ScrollViewer { Content = _rows, Height = 5 * RowHeight };
        _frame = new Border { Child = _scroll, Width = 460, HorizontalAlignment = HorizontalAlignment.Left, BorderBrush = Ui.Line, BorderThickness = new(1), CornerRadius = new(4), Padding = new(4), Focusable = true };
        var add = Ui.Button("Add", Add);
        add.Classes.Add("accent");
        var buttons = Ui.Row(add, _edit = Ui.Button("Edit", () => Edit(_chosen)), _delete = Ui.Button("Delete", Delete),
            _up = Ui.Button("↑", () => Move(_chosen, _chosen - 1), "Move up"), _down = Ui.Button("↓", () => Move(_chosen, _chosen + 1), "Move down"));
        Children.AddRange([_frame, buttons]);
        _rows.PointerPressed += Pressed;
        _rows.PointerMoved += Moved;
        _rows.PointerReleased += (_, e) =>
        {
            e.Pointer.Capture(null);
            StopDrag();
        };
        _rows.PointerCaptureLost += (_, _) => StopDrag();
        _frame.KeyDown += Keys;
        if (_texts.Count > 0) _chosen = 0;
        Show();
    }

    // --- what the person does ----------------------------------------------------------

    void Add()
    {
        Finish(true);
        _texts.Add("");
        Edit(_texts.Count - 1, true);
    }

    void Edit(int i, bool isNew = false)
    {
        if (i < 0 || i >= _texts.Count || i == _editing) return;
        i = FinishBefore(i);
        (_chosen, _editing, _before) = (i, i, isNew ? null : _texts[i]);
        Show();
    }

    void Delete()
    {
        if (_chosen < 0) return;
        (_editing, _before) = (-1, null);
        _texts.RemoveAt(_chosen);
        _chosen = Math.Min(_chosen, _texts.Count - 1);
        Tell();
        Show();
    }

    void Move(int from, int to)
    {
        Finish(true);
        if (from < 0 || from >= _texts.Count || to < 0 || to >= _texts.Count || from == to) return;
        string text = _texts[from];
        _texts.RemoveAt(from);
        _texts.Insert(to, text);
        _chosen = to;
        Tell();
        Show();
    }

    /// <summary>Ends the editing and tells where the text of a row is after that: an empty text above it goes away.</summary>
    int FinishBefore(int i)
    {
        int count = _texts.Count, at = _editing;
        Finish(true);
        return Math.Min(_texts.Count < count && at < i ? i - 1 : i, _texts.Count - 1);
    }

    /// <summary>Ends the editing of a text. An empty one goes away.</summary>
    void Finish(bool keep)
    {
        if (_editing < 0) return;
        int i = _editing;
        _editing = -1;
        _texts[i] = keep ? _texts[i].Trim() : _before ?? "";
        _before = null;
        if (_texts[i].Length == 0)
        {
            _texts.RemoveAt(i);
            _chosen = Math.Min(_chosen, _texts.Count - 1);
        }
        Tell();
        Show();
    }

    void Tell() => _changed([.. _texts.Select(t => t.Trim()).Where(t => t.Length > 0)]);

    void Keys(object? sender, KeyEventArgs e)
    {
        if (_editing >= 0) return;
        switch (e.Key)
        {
            case Key.Delete: Delete(); break;
            case Key.Up or Key.Down when _texts.Count > 0:
                _chosen = Math.Clamp(_chosen + (e.Key == Key.Up ? -1 : 1), 0, _texts.Count - 1);
                Show();
                break;
            default: return;
        }
        e.Handled = true;
    }

    // --- the mouse ---------------------------------------------------------------------

    void Pressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual v && v.FindAncestorOfType<TextBox>(true) != null || !e.GetCurrentPoint(_rows).Properties.IsLeftButtonPressed) return;
        int i = (int)(e.GetPosition(_rows).Y / RowHeight);
        if (i < 0 || i >= _texts.Count) return;
        i = FinishBefore(i);
        if (i < 0) return;
        _chosen = i;
        if (e.ClickCount == 2)
        {
            Edit(i);
            return;
        }
        _frame.Focus();
        _pressedAt = e.GetPosition(_rows).Y;
        e.Pointer.Capture(_rows);
        Show();
    }

    void Moved(object? sender, PointerEventArgs e)
    {
        if (_pressedAt is not { } from || _chosen < 0) return;
        double y = e.GetPosition(_rows).Y;
        if (!_dragging && Math.Abs(y - from) < DragStart) return;
        _dragging = true;
        Move(_chosen, Math.Clamp((int)Math.Floor(y / RowHeight), 0, _texts.Count - 1));
        _rows.Children[_chosen].Opacity = 0.7;
    }

    void StopDrag()
    {
        if (_pressedAt == null) return;
        (_pressedAt, _dragging) = (null, false);
        Show();
    }

    // --- the look ----------------------------------------------------------------------

    void Show()
    {
        _rows.Children.Clear();
        foreach (var (i, text) in _texts.Index())
        {
            var number = new TextBlock { Text = $"{i + 1}", Width = 30, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Control content = i == _editing ? Editor(text) : new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            DockPanel.SetDock(number, Dock.Left);
            _rows.Children.Add(new Border
            {
                Height = RowHeight, CornerRadius = new(4), Child = new DockPanel { Children = { number, content } },
                Background = i == _chosen ? new SolidColorBrush(((ISolidColorBrush)Ui.Accent).Color, 0.35) : Brushes.Transparent
            });
        }
        if (_texts.Count == 0) _rows.Children.Add(new Border { Padding = new(8, 6), Child = Ui.Hint("Press Add to give the first text") });
        _edit.IsEnabled = _delete.IsEnabled = _chosen >= 0;
        (_up.IsEnabled, _down.IsEnabled) = (_chosen > 0, _chosen >= 0 && _chosen < _texts.Count - 1);
        if (_chosen >= 0 && !_dragging) Dispatcher.UIThread.Post(() => { if (_chosen >= 0 && _chosen < _rows.Children.Count) _rows.Children[_chosen].BringIntoView(); });
    }

    TextBox Editor(string text)
    {
        var box = new TextBox { Text = text, MinHeight = 0, Height = 28, Padding = new(6, 3), VerticalContentAlignment = VerticalAlignment.Center };
        // Counts at once, so that OK and Test work also while the text is being written.
        box.TextChanged += (_, _) =>
        {
            if (_editing < 0 || !box.IsAttachedToVisualTree()) return;
            _texts[_editing] = box.Text ?? "";
            Tell();
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            // Not to the OK and Cancel buttons of the window.
            e.Handled = true;
            if (e.Key == Key.Enter && _editing >= 0) _texts[_editing] = box.Text ?? "";
            Finish(e.Key == Key.Enter);
            _frame.Focus();
        };
        box.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            box.Focus();
            box.SelectAll();
        });
        return box;
    }
}
