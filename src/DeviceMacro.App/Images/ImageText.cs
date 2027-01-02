using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <summary>Writing straight on the image.</summary>
public sealed partial class ImagePart
{
    /// <summary>Holds the field that takes the keys. It is over the image.</summary>
    readonly Canvas _writes = new() { ClipToBounds = true };
    /// <summary>Only its cursor and the chosen part show. The letters under it are those of the image, so they look as they will.</summary>
    WriteBox? _box;
    Mark? _written;
    bool _writesNew;

    /// <param name="isNew">It is not in the image yet.</param>
    void Write(Mark mark, bool isNew)
    {
        FinishText();
        if (Image == null) return;
        var clear = Brushes.Transparent;
        var box = _box = new WriteBox
        {
            Text = mark.Text, AcceptsReturn = true, MinWidth = 0, MinHeight = 0, Foreground = clear, SelectionForegroundBrush = clear,
            // The chosen letters stay so while a color is picked for them.
            ClearSelectionOnLostFocus = false, IsInactiveSelectionHighlightEnabled = true,
            SelectionBrush = new SolidColorBrush(Color.Parse("#703D9BE9")), RenderTransformOrigin = RelativePoint.TopLeft
        };
        // Each letter is as wide as in the image only without these.
        box.SetValue(Avalonia.Controls.Documents.TextElement.FontFeaturesProperty, [FontFeature.Parse("-kern"), FontFeature.Parse("-liga"), FontFeature.Parse("-clig"), FontFeature.Parse("-calt")]);
        AutomationProperties.SetName(box, "Text");
        box.TextChanged += (_, _) => { if (box == _box && _written is { } m && m.Text != (box.Text ?? "")) SetWriting(m.WithText(box.Text ?? "")); };
        box.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.KeyModifiers == KeyModifiers.Control && LetterKeys.TryGetValue(e.Key, out var look))
            {
                e.Handled = true;
                // The same as a press of its button, which shows the state too.
                if (_written != null) ChangeLetters(LookNow.Letters ^ look);
                return;
            }
            if (e.Key != Key.Escape && !(e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Control)) return;
            e.Handled = true;
            FinishText();
            _view.Focus();
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        box.Chose = () =>
        {
            // The row above tells the look of what is chosen.
            if (box != _box || LookNow == _shownLook) return;
            ShowOptions();
        };
        box.LostFocus += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            // The color, the size and the font above the image are for this text too.
            if (box == _box && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Visual now && now != box && this.IsVisualAncestorOf(now) && !_options.IsVisualAncestorOf(now) && now != _view) FinishText();
        });
        (_written, _writesNew) = (mark, isNew);
        _writes.Children.Add(box);
        SetWriting(mark);
        ShowOptions();
        // The press that began it takes the focus first.
        Dispatcher.UIThread.Post(() =>
        {
            box.Focus();
            if (!isNew) box.SelectAll();
        }, DispatcherPriority.Background);
    }

    static readonly Dictionary<Key, Letters> LetterKeys = new() { [Key.B] = Letters.Bold, [Key.I] = Letters.Italic, [Key.U] = Letters.Underline };

    /// <summary>For the text that is being written, and for the next ones.</summary>
    void ChangeLetters(Letters look)
    {
        SetLetters(look);
        ShowOptions();
    }

    void SetLetters(Letters look)
    {
        if (_written is not { } m) _view.Settings.Letters = look;
        else if (Part is var (start, length))
        {
            var changed = LookNow.Letters ^ look;
            SetWriting(m.WithPart(start, length, l => l & ~changed | look & changed, c => c));
        }
        else
        {
            _view.Settings.Letters = look;
            SetWriting(m.WithLetters(look));
        }
        _shownLook = LookNow;
    }

    /// <summary>For the letters that are chosen in the text that is being written, or for all of it.</summary>
    void SetColor(Mark m, SKColor color)
    {
        if (Part is var (start, length)) SetWriting(m.WithPart(start, length, l => l, _ => color));
        else
        {
            _view.Settings.Color = color;
            SetWriting(m.WithColor(color));
        }
        _shownLook = LookNow;
    }

    /// <summary>The letters that are chosen, when they are only a part of the text.</summary>
    (int Start, int Length)? Part
    {
        get
        {
            if (_box is not { } box || _written is not { Kind: not MarkKind.Step } m) return null;
            int a = Math.Clamp(Math.Min(box.SelectionStart, box.SelectionEnd), 0, m.Text.Length), b = Math.Clamp(Math.Max(box.SelectionStart, box.SelectionEnd), 0, m.Text.Length);
            return b > a && b - a < m.Text.Length ? (a, b - a) : null;
        }
    }

    (Letters Letters, SKColor Color) LookNow
    {
        get
        {
            if (_written is not { } m) return default;
            var look = Part is var (start, _) ? m.LookAt(start) : (m.Letters, null);
            return (look.Letters, look.Color ?? (Part != null && m.Kind == MarkKind.Bubble ? Mark.On(m.Color) : m.Color));
        }
    }
    (Letters, SKColor) _shownLook;

    /// <summary>The text was written, moved or changed in another way.</summary>
    void SetWriting(Mark mark)
    {
        if (_box == null || Image is not { } d) return;
        _written = mark;
        _view.Preview(_writesNew ? ImageView.With(d, mark) : d.With(d.Layer with { Mark = mark }));
        _view.Writing = mark;
        PlaceWriting();
    }

    void PlaceWriting()
    {
        if (_box is not { } box || _written is not { } m) return;
        double zoom = _view.Zoomed;
        box.FontFamily = m.Font.Length == 0 ? new FontFamily("fonts:Inter#Inter") : new FontFamily(m.Font);
        box.FontWeight = m.Letters.HasFlag(Letters.Bold) ? FontWeight.Bold : FontWeight.Normal;
        box.FontStyle = m.Letters.HasFlag(Letters.Italic) ? FontStyle.Italic : FontStyle.Normal;
        box.FontSize = Math.Max(1, m.FontSize * zoom);
        box.LineHeight = box.FontSize * Mark.LinePart;
        box.Look = m;
        box.TextWrapping = m.Wide > 0 && m.Kind == MarkKind.Text ? TextWrapping.Wrap : TextWrapping.NoWrap;
        // Some more room, or the field would move its text sideways for the cursor at the end.
        box.Width = m.TextRoom.Width * zoom + (m.Wide > 0 ? 1 : box.FontSize + 4);
        box.Height = m.TextRoom.Height * zoom + 2;
        // That room is not for the mouse, or it would cover the right side of the frame.
        box.Clip = new RectangleGeometry(new Rect(-1, 0, m.TextRoom.Width * zoom + 4, box.Height));
        box.CaretBrush = Ui.Accent;
        box.RenderTransform = new RotateTransform(m.Angle);
        var at = _view.ToView(m.TextAt);
        Canvas.SetLeft(box, at.X);
        Canvas.SetTop(box, at.Y);
    }

    /// <summary>The text stays on the image as it is now. An empty one goes away.</summary>
    void FinishText()
    {
        if (_written is not { } m || _box is not { } box) return;
        (_written, _box, _view.Writing) = (null, null, null);
        _writes.Children.Remove(box);
        m = m.WithText(m.Text.TrimEnd());
        if (Image is { } d)
        {
            if (_writesNew && m.Text.Length > 0) Push(ImageView.With(d, m), m.Name);
            else if (!_writesNew && m.Text.Length == 0) Delete();
            else if (!_writesNew && d.Layer.Mark is { } old && old != m) Push(d.With(d.Layer with { Mark = m, Name = d.Layer.Name == old.Name ? m.Name : d.Layer.Name }), "Change the text");
            else _view.Preview(null);
        }
        ShowOptions();
    }
}
