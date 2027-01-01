using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace DeviceMacro.App;

/// <summary>One thing that is open in a part of the app, such as an image or a sound.</summary>
/// <param name="Key">What the part knows it by.</param>
/// <param name="Picture">A small picture of it, or null for only the name.</param>
/// <param name="Changed">It has changes that are not saved.</param>
public sealed record PartTab(object Key, string Name, string Tip, IImage? Picture = null, bool Changed = false);

/// <summary>The tabs above what is open. Each has a button for a window of its own and one that closes it, and they can be dragged into another order. It only tells what was asked for: the part does it and shows the tabs again.</summary>
public sealed class PartTabs : UserControl
{
    const string Window = "M2,6 H13 V18 H2 Z M6,6 V2 H18 V13 H13", Cross = "M4,4 L16,16 M16,4 L4,16";
    static readonly IBrush Red = new SolidColorBrush(Color.Parse("#E0483E"));

    readonly WrapPanel _tabs = new() { ItemSpacing = 6, LineSpacing = 6 };

    static readonly IBrush GreenBack = Themes.Brush(t => t.Light ? "#CFF1DC" : "#1B3A2A"), GreenEdge = Themes.Brush(t => t.Light ? "#1E9E58" : "#37C978");
    /// <summary>The open tab is green instead of the color of the theme.</summary>
    public bool Green { get; init; }

    readonly ScrollViewer _scroll;
    bool _oneRow;
    object? _chosen;

    public event Action<object>? Chosen;
    public event Action<object>? CloseAsked;
    public event Action<object>? WindowAsked;
    /// <summary>The first one was dropped before the second one, or at the end when that is null.</summary>
    public event Action<object, object?>? Moved;

    public PartTabs()
    {
        var drag = new TabDrag(_tabs);
        drag.Dropped += (tab, before) => Moved?.Invoke(tab.Tag!, before?.Tag);
        // Many tabs must leave room for what is below them.
        Content = _scroll = new ScrollViewer { Content = drag, MaxHeight = 104, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        IsVisible = false;
        // While the tabs can't be changed, the buttons in them must not turn into grey boxes.
        Styles.Add(new Style(x => x.OfType<Button>().Class(":disabled").Template().OfType<ContentPresenter>()) { Setters = { new Setter(ContentPresenter.BackgroundProperty, Brushes.Transparent), new Setter(ContentPresenter.BorderBrushProperty, Brushes.Transparent) } });
        _scroll.SizeChanged += (_, _) => { if (_oneRow) Reveal(); };
        _scroll.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (!_oneRow || _scroll.Extent.Width <= _scroll.Viewport.Width) return;
            _scroll.Offset = new(_scroll.Offset.X - (e.Delta.X + e.Delta.Y) * 80, 0);
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    /// <summary>All tabs are on one row, for a low place such as beside the menus. The wheel goes along it when they don't fit.</summary>
    public bool OneRow
    {
        get => _oneRow;
        set
        {
            _oneRow = value;
            _scroll.HorizontalScrollBarVisibility = value ? Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden : Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        }
    }

    /// <summary>Shows these tabs in this order. Without any there is no row at all.</summary>
    public void Show(IReadOnlyList<PartTab> tabs, object? chosen)
    {
        IsVisible = tabs.Count > 0;
        _tabs.Children.Clear();
        foreach (var t in tabs) _tabs.Children.Add(Row(t, Equals(t.Key, chosen)));
        // After the new tabs have their places.
        _chosen = chosen;
        if (_oneRow) Dispatcher.UIThread.Post(Reveal, DispatcherPriority.Background);
    }

    /// <summary>The chosen tab is always in sight on one row.</summary>
    void Reveal() => _tabs.Children.FirstOrDefault(c => Equals(c.Tag, _chosen))?.BringIntoView();

    Border Row(PartTab t, bool chosen)
    {
        var name = new TextBlock { Text = t.Changed ? t.Name + " *" : t.Name, MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontWeight = chosen ? FontWeight.SemiBold : FontWeight.Normal };
        var inside = Ui.Row(name);
        if (t.Picture != null) inside.Children.Insert(0, new Image { Source = t.Picture, Height = 36, MaxWidth = 90, Stretch = Stretch.Uniform });
        var open = new Button { Content = inside, Background = Brushes.Transparent, Padding = new Thickness(8, 4, 4, 4), MinHeight = 32 };
        AutomationProperties.SetName(open, "Tab " + t.Name);
        ToolTip.SetTip(open, t.Tip);
        open.Click += (_, _) => Chosen?.Invoke(t.Key);
        Button Small(string what, string shape, string tip, IBrush? color, Action click)
        {
            var b = ClipTools.Tool(what, shape, tip, click);
            (b.Width, b.Height, b.Background, b.VerticalAlignment) = (22, 20, Brushes.Transparent, VerticalAlignment.Center);
            var picture = (Avalonia.Controls.Shapes.Path)b.Content!;
            (picture.Width, picture.Height) = (10, 10);
            if (color != null) picture.Stroke = color;
            AutomationProperties.SetName(b, $"{what} {t.Name}");
            return b;
        }
        var ends = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Top,
            Children = { Small("Close", Cross, "The middle mouse button on the tab does the same", Red, () => CloseAsked?.Invoke(t.Key)), Small("Own window", Window, "Takes it to a window of its own", null, () => WindowAsked?.Invoke(t.Key)) }
        };
        var row = Ui.Row(open, ends);
        row.Spacing = 0;
        var all = new Border { Tag = t.Key, Child = row, Padding = new Thickness(0, 0, 2, 0), CornerRadius = new CornerRadius(Green ? 10 : 6), Background = !chosen ? Ui.Well : Green ? GreenBack : Ui.Chosen, BorderBrush = !chosen ? Ui.Edge : Green ? GreenEdge : Ui.Accent, BorderThickness = new Thickness(1) };
        all.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Middle) CloseAsked?.Invoke(t.Key); };
        return all;
    }
}
