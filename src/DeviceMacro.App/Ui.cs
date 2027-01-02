using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace DeviceMacro.App;

/// <summary>Small helpers that keep the window code short.</summary>
static class Ui
{
    // These follow the theme.
    public static readonly IBrush Muted = Themes.Brush(t => t.Muted), Line = Themes.Brush(t => t.Line), Chosen = Themes.Brush(t => t.Chosen), Panel = Themes.Brush(t => t.Panel),
        Accent = Themes.Brush(t => t.Accent), Back = Themes.Brush(t => t.Back), Well = Themes.Brush(t => t.Well), Edge = Themes.Brush(t => t.Border), Banner = Themes.Brush(t => t.Banner);
    /// <summary>White, or black in a light theme.</summary>
    public static readonly IBrush Ink = Themes.Brush(t => t.Light ? "#000000" : "#FFFFFF");
    /// <summary>Behind the notices at the top.</summary>
    public static readonly IBrush Notice = Themes.Brush(t => t.Light ? "#FBE6AE" : "#4A3A12");
    /// <summary>The outlines of small pictures.</summary>
    public static readonly IBrush Outline = Themes.Tone("#A9B2BD");
    public static readonly IBrush Warning = Themes.Tone("#FFA500"), Good = Themes.Tone("#90EE90");
    // For what is drawn on a picture's own dark background.
    public static readonly IBrush DarkMuted = new SolidColorBrush(Color.Parse("#9AA3AD")), DarkLine = new SolidColorBrush(Color.Parse("#282C32")), DarkAccent = new SolidColorBrush(Color.Parse("#3D9BE9"));

    public static Button Button(string text, Action click, string? tip = null)
    {
        var b = new Button { Content = text };
        b.Click += (_, _) => click();
        if (tip != null) ToolTip.SetTip(b, tip);
        return b;
    }

    /// <summary>A button with three dots that opens a menu, which is made again each time. Null is a line between two parts of it.</summary>
    public static Button More(string name, Func<IEnumerable<(string Text, Action Act, bool On, string? Tip)?>> items)
    {
        var b = new Button { Content = "⋯", Padding = new(12, 5), FontWeight = FontWeight.Bold };
        Avalonia.Automation.AutomationProperties.SetName(b, name);
        ToolTip.SetTip(b, name);
        b.Click += (_, _) =>
        {
            var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            foreach (var item in items())
            {
                if (item is not var (text, act, on, tip))
                {
                    menu.Items.Add(new Separator());
                    continue;
                }
                var line = new MenuItem { Header = text, IsEnabled = on };
                if (tip != null) ToolTip.SetTip(line, tip);
                // After the menu has closed, or its closing would close also what this opens.
                line.Click += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(act, Avalonia.Threading.DispatcherPriority.Background);
                menu.Items.Add(line);
            }
            menu.ShowAt(b);
        };
        return b;
    }

    /// <summary>The color that a text like #FF8800 tells, or null for any other text.</summary>
    public static IBrush? ColorOf(string text) => text.Length == 7 && text[0] == '#' && Core.Rgb.TryParse(text, out var c) ? new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)) : null;

    public static StackPanel Row(params Control[] items) => Stack(Orientation.Horizontal, 8, items);
    public static StackPanel Column(params Control[] items) => Stack(Orientation.Vertical, 10, items);

    static StackPanel Stack(Orientation o, double gap, Control[] items)
    {
        var s = new StackPanel { Orientation = o, Spacing = gap };
        foreach (var i in items)
        {
            if (o == Orientation.Horizontal) i.VerticalAlignment = VerticalAlignment.Center;
            s.Children.Add(i);
        }
        return s;
    }

    public static WrapPanel Wrap(params Control[] items)
    {
        var w = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        w.Children.AddRange(items);
        return w;
    }

    public static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, FontSize = 15 };
    public static TextBlock Hint(string text) => new() { Text = text, Foreground = Muted, TextWrapping = TextWrapping.Wrap };

    public static Control Field(string label, Control input) =>
        new StackPanel { Spacing = 4, Children = { new TextBlock { Text = label, Foreground = Muted, FontSize = 12 }, input } };

    /// <summary>A thin frame around settings that belong together, with their name on its upper edge.</summary>
    public static Control Frame(string title, params Control[] parts) => Frame(title, Back, parts);

    /// <param name="under">The color that the frame is on.</param>
    public static Control Frame(string title, IBrush under, params Control[] parts)
    {
        var name = new TextBlock { Text = title, FontWeight = FontWeight.SemiBold };
        return new Panel
        {
            Children =
            {
                new Border { BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 9, 0, 0), Padding = new Thickness(14, 16, 14, 14), Child = Column(parts) },
                new Border { Background = under, Padding = new Thickness(6, 0), Margin = new Thickness(10, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = name }
            }
        };
    }

    public static Border Card(Control child) => new() { Background = Panel, CornerRadius = new CornerRadius(8), Padding = new Thickness(16), Child = child };

    public static ComboBox Choice<T>(IEnumerable<(string Label, T Value)> options, T current, Action<T> changed)
    {
        var list = options.ToArray();
        var box = new ComboBox { MinWidth = 150, ItemsSource = list.Select(o => o.Label).ToArray() };
        box.SelectedIndex = Array.FindIndex(list, o => EqualityComparer<T>.Default.Equals(o.Value, current));
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) changed(list[box.SelectedIndex].Value); };
        return box;
    }

    public static NumericUpDown Number(int value, int min, int max, int step, Action<int> changed)
    {
        var n = new NumericUpDown { Value = value, Minimum = min, Maximum = max, Increment = step, FormatString = "0", Width = 140 };
        n.ValueChanged += (_, e) => { if (e.NewValue is { } v) changed((int)v); };
        return n;
    }

    /// <summary>A number with a slider beside it.</summary>
    public static StackPanel Slide(int now, int least, int most, int step, string unit, Action<int> changed)
    {
        var bar = new Slider { Minimum = least, Maximum = most, Value = now, Width = 230, TickFrequency = step };
        var number = Number(now, least, most, step, v =>
        {
            if (v == now) return;
            changed(now = v);
            bar.Value = v;
        });
        bar.ValueChanged += (_, e) =>
        {
            // Rounded here, because the slider would count its steps from the lowest value.
            if (bar.IsKeyboardFocusWithin || bar.IsPointerOver) number.Value = Math.Clamp((int)Math.Round(e.NewValue / step) * step, least, most);
        };
        return Row(number, Hint(unit), bar);
    }

    public static Avalonia.Controls.ColorPicker PickColor(string hex, Action<string> changed)
    {
        Color.TryParse(hex, out var start);
        var pick = new Avalonia.Controls.ColorPicker { Color = start, IsAlphaVisible = false, IsAlphaEnabled = false, HorizontalAlignment = HorizontalAlignment.Left };
        pick.ColorChanged += (_, e) => changed($"#{e.NewColor.R:X2}{e.NewColor.G:X2}{e.NewColor.B:X2}");
        return pick;
    }

    /// <summary>Plays a macro after a countdown, so that there is time to go to the right window.</summary>
    public static Button TryButton(Action play, bool enabled)
    {
        const string text = "Try it in 3 seconds";
        var b = new Button { Content = text, IsEnabled = enabled };
        ToolTip.SetTip(b, "Click into another window first, and the macro will play there");
        b.Click += async (_, _) =>
        {
            b.IsEnabled = false;
            for (int i = 3; i > 0; i--)
            {
                b.Content = $"Playing in {i}";
                await Task.Delay(1000);
            }
            play();
            b.Content = text;
            b.IsEnabled = true;
        };
        return b;
    }

    /// <summary>Asks before something is lost.</summary>
    public static void Confirm(Control from, string question, string yes, Action act)
    {
        var fly = new Flyout();
        var text = Hint(question);
        text.MaxWidth = 360;
        fly.Content = Column(text, Button(yes, () => { fly.Hide(); act(); }));
        fly.ShowAt(from);
    }

    /// <summary>Asks for a name in a small box next to the button.</summary>
    public static void AskName(Control from, string current, Action<string> save)
    {
        var box = new TextBox { Text = current, Width = 200 };
        var fly = new Flyout();
        void Save()
        {
            string name = (box.Text ?? "").Trim();
            fly.Hide();
            if (name.Length > 0) save(name);
        }
        box.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Save(); };
        fly.Content = Row(box, Button("Save", Save));
        fly.ShowAt(from);
        box.SelectAll();
        box.Focus();
    }

    public static TextBox Input(string value, string watermark, Action<string> changed)
    {
        var t = new TextBox { Text = value, Watermark = watermark };
        string last = value;
        t.TextChanged += (_, _) =>
        {
            // Avalonia also reports the starting text, which is not a change.
            if ((t.Text ?? "") == last) return;
            changed(last = t.Text ?? "");
        };
        return t;
    }
}
