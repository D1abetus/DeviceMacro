using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Something that a search can open.</summary>
/// <param name="About">Small text at the right: what it is, or where it is.</param>
/// <param name="Words">Other words that find it.</param>
/// <param name="Order">Among equally good ones, a smaller number comes first.</param>
sealed record SearchItem(string Title, string About, Action Go, string Words = "", int Order = 0);

static class Search
{
    const int None = 99;

    /// <summary>Those that have every word of the text, the best ones first. Nothing for an empty text.</summary>
    public static IReadOnlyList<SearchItem> Find(IEnumerable<SearchItem> all, string text, int most = 60)
    {
        string[] words = Split(text);
        return words.Length == 0 ? [] : [.. all.Select(i => (Item: i, Rank: words.Max(w => Rank(i, w)))).Where(i => i.Rank < None)
            .OrderBy(i => i.Rank).ThenBy(i => i.Item.Order).ThenBy(i => i.Item.Title.Length).Take(most).Select(i => i.Item)];
    }

    static string[] Split(string text) => text.Split([' ', ',', '/', '(', ')', '"', '.', ':'], StringSplitOptions.RemoveEmptyEntries);

    static int Rank(SearchItem i, string word)
    {
        bool Starts(string text) => Split(text).Any(w => w.StartsWith(word, StringComparison.CurrentCultureIgnoreCase));
        return i.Title.StartsWith(word, StringComparison.CurrentCultureIgnoreCase) ? 0 : Starts(i.Title) ? 1 : i.Title.Contains(word, StringComparison.CurrentCultureIgnoreCase) ? 2
            : Starts(i.About) ? 3 : Starts(i.Words) ? 4 : None;
    }
}

/// <summary>A text field and the list of what it finds. The arrows and Enter work while the focus is in the field.</summary>
sealed class SearchField
{
    readonly Func<string, IReadOnlyList<SearchItem>> _find;
    public TextBox Text { get; }
    public ListBox List { get; }
    public TextBlock None { get; } = Ui.Hint("Nothing was found.");
    public event Action? Found;
    /// <summary>One was chosen, and this is before it opens.</summary>
    public event Action? Chosen;
    public event Action? Left;

    public SearchField(string name, string hint, Func<string, IReadOnlyList<SearchItem>> find)
    {
        _find = find;
        Text = new TextBox { Watermark = hint };
        AutomationProperties.SetName(Text, name);
        List = new()
        {
            Background = Brushes.Transparent, Padding = new(0), Focusable = false, ItemContainerTheme = StepsPane.RowTheme(),
            ItemTemplate = new FuncDataTemplate<SearchItem>((i, _) => i == null ? null : Row(i))
        };
        None.Margin = new(8);
        Text.TextChanged += (_, _) => Fill();
        // Before the text field, which would take the arrows for itself.
        Text.AddHandler(InputElement.KeyDownEvent, Pressed, RoutingStrategies.Tunnel);
        List.Tapped += (_, e) => { if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(true)?.DataContext is SearchItem i) Choose(i); };
        Fill();
    }

    public void Fill()
    {
        string text = Text.Text ?? "";
        var found = _find(text);
        List.ItemsSource = found;
        None.IsVisible = found.Count == 0 && text.Trim().Length > 0;
        Select(0);
        Found?.Invoke();
    }

    void Select(int i)
    {
        if (List.ItemCount == 0) return;
        List.SelectedIndex = Math.Clamp(i, 0, List.ItemCount - 1);
        List.ScrollIntoView(List.SelectedIndex);
    }

    void Choose(SearchItem i)
    {
        Chosen?.Invoke();
        i.Go();
    }

    void Pressed(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None) return;
        switch (e.Key)
        {
            case Key.Down: Select(List.SelectedIndex + 1); break;
            case Key.Up: Select(List.SelectedIndex - 1); break;
            case Key.PageDown: Select(List.SelectedIndex + 8); break;
            case Key.PageUp: Select(List.SelectedIndex - 8); break;
            case Key.Enter: if (List.SelectedItem is SearchItem i) Choose(i); break;
            case Key.Escape when Left != null: Left.Invoke(); break;
            default: return;
        }
        e.Handled = true;
    }

    static Control Row(SearchItem i)
    {
        var about = new TextBlock { Text = i.About, Foreground = Ui.Muted, FontSize = 12, Margin = new(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis };
        DockPanel.SetDock(about, Dock.Right);
        return new Border { Background = Brushes.Transparent, Padding = new(10, 7, 14, 7), Child = new DockPanel { Children = { about, new TextBlock { Text = i.Title, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center } } } };
    }
}

/// <summary>Ctrl+K: one field over the page that opens anything in the app.</summary>
sealed class SearchLayer : Panel
{
    readonly SearchField _field;
    /// <summary>They are in the window only while it is open.</summary>
    readonly Control[] _parts;
    IInputElement? _before;

    public SearchLayer(Func<string, IReadOnlyList<SearchItem>> find)
    {
        _field = new("Search everything", "Search for a macro, a device, a setting or a part of the app", find);
        _field.Text.FontSize = 16;
        _field.Text.Padding = new(12, 9);
        var behind = new Border { Background = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)) };
        behind.PointerPressed += (_, _) => Close();
        DockPanel.SetDock(_field.Text, Dock.Top);
        var card = new Border
        {
            Width = 640, MaxHeight = 460, Margin = new(20, 70, 20, 20), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Background = Ui.Panel, BorderBrush = Ui.Edge, BorderThickness = new(1), CornerRadius = new(10), Padding = new(12), BoxShadow = BoxShadows.Parse("0 12 40 0 #80000000"),
            Child = new DockPanel { Children = { _field.Text, new Panel { Margin = new(0, 8, 0, 0), Children = { _field.None, _field.List } } } }
        };
        _parts = [behind, card];
        IsVisible = false;
        _field.Chosen += Close;
        _field.Left += Close;
    }

    public void Open()
    {
        if (!IsVisible)
        {
            _before = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
            Children.AddRange(_parts);
            IsVisible = true;
            Motion.Fade(this);
        }
        _field.Text.Text = "";
        _field.Fill();
        _field.Text.Focus();
    }

    public void Close()
    {
        if (!IsVisible) return;
        IsVisible = false;
        Children.Clear();
        _before?.Focus();
        _before = null;
    }
}

/// <summary>The search at the top of the settings. What it finds is in a list under it.</summary>
sealed class SettingSearchBox : Panel
{
    public SettingSearchBox(Func<string, IReadOnlyList<SearchItem>> find)
    {
        var field = new SearchField("Search the settings", "Search the settings, such as battery", find);
        field.Text.Width = 300;
        var list = new Popup
        {
            PlacementTarget = field.Text, Placement = PlacementMode.BottomEdgeAlignedLeft, IsLightDismissEnabled = true, OverlayDismissEventPassThrough = true,
            Child = new Border
            {
                Width = 520, MaxHeight = 400, Background = Ui.Panel, BorderBrush = Ui.Edge, BorderThickness = new(1), CornerRadius = new(8), Padding = new(6), Margin = new(0, 4, 0, 0),
                Child = new Panel { Children = { field.None, field.List } }
            }
        };
        Children.AddRange([field.Text, list]);
        field.Found += () => list.IsOpen = this.IsAttachedToVisualTree() && !string.IsNullOrWhiteSpace(field.Text.Text);
        field.Chosen += Clear;
        field.Left += Clear;
        void Clear()
        {
            list.IsOpen = false;
            field.Text.Text = "";
        }
    }
}

/// <summary>Reads the settings as the person sees them, so that new ones are found without a list of their own.</summary>
static class SettingsIndex
{
    /// <summary>Other words that people use for a card or a setting. By its text on the page.</summary>
    static readonly IReadOnlyDictionary<string, string> Also = new Dictionary<string, string>
    {
        ["Updates"] = "upgrade new version automatic internet github", ["Statistics"] = "count time saved played numbers", ["Start guide"] = "help tutorial begin first",
        ["Battery"] = "charge low power", ["Theme"] = "color dark light look appearance skin", ["Text size"] = "font zoom scale bigger smaller letters", ["Movement"] = "animation effects fade motion",
        ["Automatic backups"] = "save copy schedule weekly folder", ["Backup"] = "save restore copy export move computer", ["Log"] = "error fault history diagnostics",
        ["Fault report"] = "bug error problem crash help diagnostics support", ["Start with Windows"] = "startup boot autostart sign in", ["Shortcuts"] = "hotkey keyboard keys",
        ["Stop all macros"] = "emergency hotkey", ["Audio"] = "sound microphone speaker output input device", ["Connections"] = "obs discord controller gamepad"
    };

    public static IReadOnlyList<SearchItem> Of(TabControl tabs)
    {
        var all = new List<SearchItem>();
        foreach (var tab in tabs.Items.OfType<TabItem>()) Read(tab, "", all);
        return [.. all.DistinctBy(i => (i.Title, i.About))];
    }

    static void Read(TabItem tab, string path, List<SearchItem> all)
    {
        string name = tab.Header as string ?? "", where = path.Length == 0 ? name : $"{path} › {name}";
        all.Add(new(name, path.Length == 0 ? "Settings" : $"Settings › {path}", () => Show(tab), Also.GetValueOrDefault(name, ""), 2));
        // What is told in grey under a heading also finds it.
        (string Title, Control At, List<string> Words)? card = null;
        void End()
        {
            if (card is not var (title, at, words)) return;
            all.Add(new(title, where, () => Show(at), $"{Also.GetValueOrDefault(title, "")} {string.Join(' ', words)}", 2));
            card = null;
        }
        void Add(string text, Control at) => all.Add(new(text, card is var (title, _, _) && title != name ? $"{where} › {title}" : where, () => Show(at), Also.GetValueOrDefault(text, ""), 3));
        void Walk(ILogical at)
        {
            switch (at)
            {
                case Control { IsVisible: false }: return;
                case TabItem inner:
                    End();
                    Read(inner, name, all);
                    return;
                case SelectableTextBlock: return;
                case TextBlock { Text: { Length: > 0 } text } t:
                    if (t.FontWeight >= FontWeight.SemiBold && t.FontSize >= 15)
                    {
                        End();
                        card = (text, t, []);
                    }
                    else if (t.TextWrapping == TextWrapping.Wrap) card?.Words.Add(text);
                    else Add(text, t.Parent is StackPanel { Children.Count: 2 } field ? field : t);
                    return;
                case ToggleButton { Content: string choice } box: Add(choice, box); return;
                case Button { Content: string press } b when string.IsNullOrEmpty(AutomationProperties.GetName(b)): Add(press, b); return;
                case Button or TextBox or ComboBox or NumericUpDown or ListBox or Slider or ShortcutRow or ListenShortcut: return;
            }
            foreach (var child in at.LogicalChildren) Walk(child);
        }
        if (tab.Content is ILogical content) Walk(content);
        End();
    }

    /// <summary>Opens the tabs around it, scrolls to it, and lights it up for a moment.</summary>
    public static void Show(Control what)
    {
        foreach (var tab in what.GetSelfAndLogicalAncestors().OfType<TabItem>().Reverse()) tab.IsSelected = true;
        if (what is TabItem) return;
        // The page is laid out first.
        Dispatcher.UIThread.Post(() =>
        {
            what.BringIntoView(new Rect(what.Bounds.Size).Inflate(new Thickness(20, 40)));
            Light(what);
        }, DispatcherPriority.Background);
    }

    internal static Border? Lit { get; private set; }

    static void Light(Control what)
    {
        if (AdornerLayer.GetAdornerLayer(what) is not { } layer) return;
        if (Lit is { } old) (old.Parent as Panel)?.Children.Remove(old);
        var frame = Lit = new Border { BorderBrush = Ui.Accent, BorderThickness = new(2), CornerRadius = new(6), Margin = new(-7, -5), IsHitTestVisible = false };
        AdornerLayer.SetAdornedElement(frame, what);
        // It goes around the setting, outside of it.
        AdornerLayer.SetIsClipEnabled(frame, false);
        layer.Children.Add(frame);
        Motion.Fade(frame);
        DispatcherTimer.RunOnce(() =>
        {
            layer.Children.Remove(frame);
            if (Lit == frame) Lit = null;
        }, TimeSpan.FromSeconds(3));
    }
}
