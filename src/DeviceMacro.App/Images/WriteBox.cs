using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;

namespace DeviceMacro.App.Images;

/// <summary>The field that takes the keys while a text is written on the image. It knows that some letters are bold, so its cursor is where the letters of the image are.</summary>
sealed class WriteBox : TextBox
{
    /// <summary>Called when the cursor or the chosen letters change.</summary>
    public Action? Chose;
    Presenter? _letters;
    Mark? _look;

    protected override Type StyleKeyOverride => typeof(WriteBox);

    public WriteBox()
    {
        Cursor = new Cursor(StandardCursorType.Ibeam);
        Template = Made;
    }

    static readonly FuncControlTemplate<WriteBox> Made = new((box, names) =>
    {
        var p = box._letters = new Presenter { Name = "PART_TextPresenter", Of = box };
        foreach (AvaloniaProperty both in new AvaloniaProperty[] { TextPresenter.TextProperty, TextPresenter.CaretIndexProperty, TextPresenter.SelectionStartProperty, TextPresenter.SelectionEndProperty })
            p[!!both] = box[!!both];
        foreach (AvaloniaProperty one in new AvaloniaProperty[] { TextPresenter.CaretBrushProperty, TextPresenter.SelectionBrushProperty, TextPresenter.SelectionForegroundBrushProperty, TextPresenter.TextWrappingProperty, TextPresenter.LineHeightProperty })
            p[!one] = box[!one];
        names.Register(p.Name, p);
        return new Border { Background = Brushes.Transparent, Child = p };
    });

    /// <summary>The text with its parts.</summary>
    public Mark? Look
    {
        get => _look;
        set
        {
            if (_look == value) return;
            _look = value;
            _letters?.Again();
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == SelectionStartProperty || e.Property == SelectionEndProperty) Chose?.Invoke();
    }

    sealed class Presenter : TextPresenter
    {
        public required WriteBox Of;

        public void Again() { InvalidateTextLayout(); InvalidateMeasure(); }

        protected override TextLayout CreateTextLayout()
        {
            // Letters that are not ready yet, such as the dots before their letter, are only in the usual way of it.
            if (Of.Look is not { Parts.All: { Length: > 0 } parts } look || !string.IsNullOrEmpty(PreeditText) || Text is not { Length: > 0 } text || look.Text != text) return base.CreateTextLayout();
            var faces = parts.Select(p => new ValueSpan<TextRunProperties>(p.Start, p.Length, new GenericTextRunProperties(
                new Typeface(FontFamily, p.Letters.HasFlag(Letters.Italic) ? FontStyle.Italic : FontStyle.Normal, p.Letters.HasFlag(Letters.Bold) ? FontWeight.Bold : FontWeight.Normal), FontFeatures, FontSize, null, Foreground))).ToList();
            return new TextLayout(text, new Typeface(FontFamily, FontStyle, FontWeight, FontStretch), FontFeatures, FontSize, Foreground, TextAlignment, TextWrapping,
                maxWidth: TextWrapping == TextWrapping.Wrap ? Of.Width : double.PositiveInfinity, lineHeight: LineHeight, textStyleOverrides: faces);
        }
    }
}
