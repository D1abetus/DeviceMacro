using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DeviceMacro.Core;
using DeviceIds = DeviceMacro.Core.DeviceIds;

namespace DeviceMacro.App;

/// <summary>The colors and pictures of macro folders.</summary>
static class FolderLooks
{
    public static readonly IReadOnlyList<(string Name, string Hex)> Colors =
    [
        ("Blue", "#3D9BE9"), ("Green", "#3CCB7F"), ("Orange", "#F59E42"), ("Purple", "#8B7CF6"), ("Red", "#EF5350"), ("Turquoise", "#2EC4D6"),
        ("Pink", "#F2789F"), ("Yellow", "#E8C53A"), ("Lime", "#A3C644"), ("Grey", "#A9B2BD")
    ];

    /// <summary>Drawn with lines on a canvas of 24 by 24. The names are kept in the settings, so they must not change.</summary>
    public static readonly IReadOnlyDictionary<string, Geometry> Icons = new Dictionary<string, string>
    {
        ["Folder"] = "M3,6.5 q0,-1.5 1.5,-1.5 h4.5 l2,2.5 h8.5 q1.5,0 1.5,1.5 v8.5 q0,1.5 -1.5,1.5 h-15 q-1.5,0 -1.5,-1.5 Z",
        ["Keyboard"] = "M3,6 h18 v12 h-18 Z M6.5,10 h1 M10.5,10 h1 M14.5,10 h1 M17,10 h1 M8,14.5 h8",
        ["Mouse"] = "M12,3 a6,6 0 0 1 6,6 v6 a6,6 0 0 1 -12,0 v-6 a6,6 0 0 1 6,-6 Z M12,3 v7 M6,10 h12",
        ["Pads"] = "M4,4 h6 v6 h-6 Z M14,4 h6 v6 h-6 Z M4,14 h6 v6 h-6 Z M14,14 h6 v6 h-6 Z",
        ["Controller"] = "M7.5,7 h9 a5,5 0 0 1 5,5.5 l-.6,4 a2.3,2.3 0 0 1 -4.2,.8 l-1.6,-2.3 h-6.2 l-1.6,2.3 a2.3,2.3 0 0 1 -4.2,-.8 l-.6,-4 a5,5 0 0 1 5,-5.5 Z M8,9.5 v3.5 M6.2,11.2 h3.6 M15.5,11.2 h.1 M17.5,11.2 h.1",
        ["Wheel"] = "M12,3 a9,9 0 1 0 .01,0 Z M12,10 a2,2 0 1 0 .01,0 Z M3.2,11 h6.9 M13.9,11 h6.9 M12,14 v7",
        ["Voice"] = "M12,3 a3,3 0 0 1 3,3 v5 a3,3 0 0 1 -6,0 v-5 a3,3 0 0 1 3,-3 Z M6,11 a6,6 0 0 0 12,0 M12,17 v4 M9,21 h6",
        ["Sound"] = "M4,9.5 h3.5 l5,-4.5 v14 l-5,-4.5 h-3.5 Z M16,9 q2.5,3 0,6 M18.5,6.5 q5,5.5 0,11",
        ["Work"] = "M3,8 h18 v11 h-18 Z M9,8 v-3 h6 v3 M3,13 h18",
        ["Home"] = "M3.5,11.5 l8.5,-7.5 l8.5,7.5 M6,9.5 v10 h12 v-10 M10,19.5 v-5.5 h4 v5.5",
        ["Web"] = "M12,3 a9,9 0 1 0 .01,0 Z M3,12 h18 M12,3 q-7,9 0,18 M12,3 q7,9 0,18",
        ["Video"] = "M3,6 h12 v12 h-12 Z M15,11 l6,-4 v10 l-6,-4",
        ["Picture"] = "M3,5 h18 v14 h-18 Z M3,16 l5,-5 l4,4 l3,-3 l6,5 M16,9 h.5",
        ["Code"] = "M8,7 l-5,5 l5,5 M16,7 l5,5 l-5,5 M13.5,5 l-3,14",
        ["Lightning"] = "M13,3 l-8,11 h6 l-1,7 l8,-11 h-6 Z",
        ["Heart"] = "M12,20 l-7.2,-7 a4.6,4.6 0 0 1 6.5,-6.5 l.7,.7 l.7,-.7 a4.6,4.6 0 0 1 6.5,6.5 Z",
        ["Flag"] = "M6,21 v-17 M6,4.5 h12 l-3.5,4 l3.5,4 h-12"
    }.ToDictionary(i => i.Key, i => Geometry.Parse(i.Value));

    public static readonly Geometry All = Geometry.Parse("M5,4 h14 M4,8 h16 M3,12 h18 v8 h-18 Z");
    public static readonly Geometry Star = Geometry.Parse("M12,3.5 l2.6,5.4 l5.9,.8 l-4.3,4.1 l1.1,5.9 l-5.3,-2.9 l-5.3,2.9 l1.1,-5.9 l-4.3,-4.1 l5.9,-.8 Z");

    /// <summary>What the person has chosen, or what fits the device. Own folders get a color by their id, so that it stays when others are deleted.</summary>
    public static (string Hex, string Icon) Of(MacroFolder f)
    {
        (string hex, string icon) = f.Id == Config.General ? ("#3D9BE9", "Folder") : DeviceIds.KindOf(f.Id) switch
        {
            DeviceIds.K95 or DeviceIds.OldK95 => ("#2EC4D6", "Keyboard"),
            DeviceIds.LogiKeys or DeviceIds.Bragi or DeviceIds.BlackWidow or DeviceIds.Via or DeviceIds.SideWinder => ("#A3C644", "Keyboard"),
            DeviceIds.G502X or DeviceIds.MxMaster4 or DeviceIds.Marathon or DeviceIds.Naga or DeviceIds.KeyMouse or DeviceIds.Scimitar => ("#3CCB7F", "Mouse"),
            DeviceIds.Launchpad => ("#F2789F", "Pads"),
            DeviceIds.StreamDeck => ("#F59E42", "Pads"),
            DeviceIds.Controller => ("#E8C53A", "Controller"),
            DeviceIds.G27 or DeviceIds.Stick => ("#A9B2BD", "Wheel"),
            DeviceIds.Voice => ("#EF5350", "Voice"),
            DeviceIds.Sound => ("#8B7CF6", "Sound"),
            _ => (Colors[f.Id.Sum(c => c) % Colors.Count].Hex, "Folder")
        };
        return (Color.TryParse(f.Color, out _) ? f.Color! : hex, f.Icon != null && Icons.ContainsKey(f.Icon) ? f.Icon : icon);
    }

    /// <summary>A color that no folder has yet, or the one that the fewest have.</summary>
    public static string Free(IEnumerable<MacroFolder> folders)
    {
        var used = folders.Select(f => Of(f).Hex).ToList();
        return Colors.MinBy(c => used.Count(u => u == c.Hex)).Hex;
    }

    // Each color has one brush, which follows the theme.
    static readonly Dictionary<string, IBrush> Tones = [];
    public static IBrush Tone(string hex) => Tones.TryGetValue(hex, out var b) ? b : Tones[hex] = Themes.Tone(hex);
    public static IBrush Tint(string hex, double strength = 0.18) => new SolidColorBrush(Color.Parse(hex), strength).ToImmutable();
}

/// <summary>The picture of a folder on a small square of its color.</summary>
sealed class FolderTile : Border
{
    public FolderTile(string hex, Geometry icon, double size = 32)
    {
        (Width, Height, CornerRadius) = (size, size, new(size / 4));
        VerticalAlignment = VerticalAlignment.Center;
        Show(hex, icon);
    }

    public void Show(string hex, Geometry icon)
    {
        Background = FolderLooks.Tint(hex, 0.22);
        Child = new MacroEditor.Icon(icon, FolderLooks.Tone(hex), Width * 0.62) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    }
}

/// <summary>Takes the room that is left over and asks for none, so that a long text does not make its row wider.</summary>
sealed class Rest : Panel
{
    protected override Size MeasureOverride(Size space) => base.MeasureOverride(space).WithWidth(0);
}

/// <summary>Columns of the same width, as many as fit.</summary>
sealed class CardGrid(double narrowest) : Panel
{
    const double Gap = 12;

    (int Columns, double Width) Fit(double width)
    {
        if (double.IsInfinity(width)) return (Math.Max(1, Children.Count), narrowest);
        int n = Math.Max(1, (int)((width + Gap) / (narrowest + Gap)));
        return (n, Math.Max(0, (width - (n - 1) * Gap) / n));
    }

    protected override Size MeasureOverride(Size space)
    {
        var (n, w) = Fit(space.Width);
        foreach (var c in Children) c.Measure(new(w, double.PositiveInfinity));
        double height = Children.Chunk(n).Sum(row => row.Max(c => c.DesiredSize.Height) + Gap) - Gap;
        return new(Math.Min(n, Children.Count) * (w + Gap) - (Children.Count > 0 ? Gap : 0), Math.Max(0, height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        var (n, w) = Fit(size.Width);
        double y = 0;
        foreach (var row in Children.Chunk(n))
        {
            double h = row.Max(c => c.DesiredSize.Height);
            foreach (var (i, c) in row.Index()) c.Arrange(new(i * (w + Gap), y, w, h));
            y += h + Gap;
        }
        return size;
    }
}

/// <summary>What starts a macro, for a badge of its card.</summary>
/// <param name="Act">What a click does. Null is nothing.</param>
sealed record StartBadge(string Hex, Geometry Icon, string Text, string Tip, bool Off = false, string? Name = null, Action<Control>? Act = null);

/// <summary>A macro in the folders, as a card or as a row. It glows while the macro runs.</summary>
sealed class MacroCard : Button
{
    const string Running = "#3CCB7F", Gold = "#E8C53A";
    const int MostIcons = 8, MostBadges = 3;
    static readonly Geometry StartShape = Geometry.Parse("M0,0 L16,10 L0,20 Z"), StopShape = Geometry.Parse("M0,2 L16,2 L16,18 L0,18 Z");

    protected override Type StyleKeyOverride => typeof(Button);
    readonly Border _face;
    /// <summary>The color of a chosen card. It is over the plain one, so that the badges can still be seen.</summary>
    readonly Border _lit;
    readonly Button _play, _star;
    readonly Avalonia.Controls.Shapes.Path _sign = new() { Width = 11, Height = 13, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly bool _row;
    bool _chosen, _checks;
    bool? _runs;

    public Macro Macro { get; }
    public CheckBox Check { get; }
    /// <summary>Questions about the macro are shown beside it.</summary>
    public TextBlock Title { get; }
    /// <summary>Play or Stop was pressed.</summary>
    public event Action? PlayPressed;
    public event Action? StarPressed;

    /// <param name="folder">The name of the folder when macros of many folders are shown.</param>
    /// <param name="time">How long it takes.</param>
    public MacroCard(Macro m, string? folder, MacroTime time, IReadOnlyList<StartBadge> triggers, bool row)
    {
        // The glow goes over its edges.
        (Macro, _row, ClipToBounds) = (m, row, false);
        (Padding, BorderThickness, CornerRadius, Focusable) = (new(0), new(0), new(10), true);
        (HorizontalAlignment, HorizontalContentAlignment) = (HorizontalAlignment.Stretch, HorizontalAlignment.Stretch);
        (VerticalAlignment, VerticalContentAlignment) = (VerticalAlignment.Stretch, VerticalAlignment.Stretch);
        Fill(this, Brushes.Transparent, Brushes.Transparent);
        AutomationProperties.SetName(this, m.Name);

        Title = new TextBlock { Text = m.Name, FontWeight = FontWeight.SemiBold, FontSize = row ? 14 : 15, TextTrimming = TextTrimming.CharacterEllipsis };
        Check = new CheckBox { MinWidth = 0, MinHeight = 0, Padding = new(0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(Check, $"Check {m.Name}");
        Check.IsCheckedChanged += (_, _) => Look();

        bool empty = !m.AllSteps.Any();
        _play = Round(_sign, 34);
        Fill(_play, FolderLooks.Tint(Running), FolderLooks.Tint(Running, 0.4));
        (_play.IsEnabled, _play.Opacity) = (!empty, empty ? 0.35 : 1);
        _play.Click += (_, e) => { e.Handled = true; PlayPressed?.Invoke(); };
        bool starred = m.Starred == true;
        _star = Round(new Avalonia.Controls.Shapes.Path { Data = FolderLooks.Star, Stretch = Stretch.Uniform, Width = 16, Height = 16, Stroke = starred ? FolderLooks.Tone(Gold) : Ui.Muted, StrokeThickness = 1.5, Fill = starred ? FolderLooks.Tone(Gold) : null }, 28);
        Fill(_star, Brushes.Transparent, Ui.Line);
        AutomationProperties.SetName(_star, starred ? $"Remove {m.Name} from favourites" : $"Add {m.Name} to favourites");
        ToolTip.SetTip(_star, starred ? "A favourite, which stays on top. Press to remove it from the favourites." : "Adds it to the favourites, which are always on top");
        _star.Click += (_, e) => { e.Handled = true; StarPressed?.Invoke(); };

        // A row tells the steps in words.
        var icons = row ? null : Icons(m);
        string length = empty ? "No steps yet" : $"{Count(m)} · {Short(time)}";
        string when = m.Edited is { } at ? Ago(at, DateTime.UtcNow) : "";
        var badges = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, VerticalAlignment = VerticalAlignment.Center };
        foreach (var t in triggers.Take(MostBadges)) badges.Children.Add(Badge(t));
        if (triggers.Count > MostBadges)
        {
            var more = Ui.Hint($"+{triggers.Count - MostBadges}");
            more.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(more, string.Join("\n", triggers.Skip(MostBadges).Select(t => t.Tip)));
            badges.Children.Add(more);
        }
        string steps = MacroText.Describe(m);
        ToolTip.SetTip(Title, steps);
        var info = new TextBlock { Text = when.Length > 0 && !row ? $"{length} · {when}" : length, Foreground = Ui.Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(info, $"{(empty ? "No steps yet" : $"Takes {time}")}{(m.Edited is { } last ? $"\nEdited {last.ToLocalTime():g}" : "")}");

        _lit = new Border { Background = Ui.Accent, CornerRadius = new(8.5) };
        _face = new Border { Background = Ui.Panel, CornerRadius = new(10), BorderThickness = new(1.5), Child = new Panel { Children = { _lit, new Border { Padding = row ? new(12, 8) : new(14, 12), Child = row ? Row() : Card() } } } };
        Content = _face;
        ShowRunning(false);
        Look();

        Control Card()
        {
            var name = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { Title } };
            if (folder != null) name.Children.Add(Small(folder));
            var top = new Grid { ColumnDefinitions = new("Auto,*,Auto,Auto"), ColumnSpacing = 8 };
            Put(top, _play, name, _star, Check);
            return new StackPanel { Spacing = 10, Children = { top, icons!, info, badges } };
        }

        Control Row()
        {
            var name = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { Title, Small(folder == null ? steps : $"{folder}: {steps}") } };
            (badges.MaxWidth, info.Width) = (300, 118);
            var side = new StackPanel { Width = 118, VerticalAlignment = VerticalAlignment.Center, Children = { info } };
            if (when.Length > 0) side.Children.Add(Small(when));
            var line = new DockPanel();
            foreach (var c in new Control[] { Check, _play, _star })
            {
                DockPanel.SetDock(c, Dock.Left);
                c.Margin = new(0, 0, 10, 0);
            }
            foreach (var c in new Control[] { side, badges })
            {
                DockPanel.SetDock(c, Dock.Right);
                c.Margin = new(10, 0, 0, 0);
            }
            line.Children.AddRange([Check, _play, _star, side, badges, new Rest { Children = { name }, Margin = new(0, 0, 10, 0) }]);
            return line;
        }
    }

    static TextBlock Small(string text) => new() { Text = text, Foreground = Ui.Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };

    static void Put(Grid grid, params Control[] parts)
    {
        foreach (var (i, c) in parts.Index())
        {
            Grid.SetColumn(c, i);
            grid.Children.Add(c);
        }
    }

    /// <summary>The colors of a button, which the buttons inside it would take after otherwise.</summary>
    static void Fill(Button b, IBrush usual, IBrush under) => (b.Resources["ButtonBackground"], b.Resources["ButtonBackgroundPointerOver"], b.Resources["ButtonBackgroundPressed"]) = (usual, under, under);

    static Button Round(Control sign, double size) => new()
    {
        Content = sign, Width = size, Height = size, Padding = new(0), CornerRadius = new(size / 2), VerticalAlignment = VerticalAlignment.Center,
        HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
    };

    /// <summary>A picture for each kind of step, in the order that the macro uses them.</summary>
    static StackPanel Icons(Macro m)
    {
        var groups = m.AllSteps.Where(s => s.Kind is not (StepKind.Else or StepKind.EndIf or StepKind.EndRepeat)).GroupBy(StepCatalog.GroupOf).ToList();
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, MinHeight = 24, VerticalAlignment = VerticalAlignment.Center };
        foreach (var g in groups.Take(MostIcons))
        {
            var icon = new Border { Width = 24, Height = 24, CornerRadius = new(6), Background = g.Key.Tint, Child = new MacroEditor.Icon(g.Key.Shape, g.Key.Brush, 16) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            ToolTip.SetTip(icon, $"{g.Key.Name}: {Steps(g.Count())}");
            row.Children.Add(icon);
        }
        if (groups.Count > MostIcons) row.Children.Add(new TextBlock { Text = $"+{groups.Count - MostIcons}", Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    static Control Badge(StartBadge t)
    {
        var color = t.Off ? Ui.Muted : FolderLooks.Tone(t.Hex);
        var text = new TextBlock { Text = t.Text, FontSize = 12, Foreground = color, MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var inside = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { new MacroEditor.Icon(t.Icon, color, 14) { VerticalAlignment = VerticalAlignment.Center }, text } };
        Control badge;
        if (t.Act is { } act)
        {
            var b = new Button { Content = inside, Padding = new(8, 2), MinHeight = 0, CornerRadius = new(10), BorderThickness = new(0) };
            Fill(b, FolderLooks.Tint(t.Hex), FolderLooks.Tint(t.Hex, 0.4));
            b.Click += (_, e) => { e.Handled = true; act(b); };
            badge = b;
        }
        else badge = new Border { Child = inside, Padding = new(8, 2), CornerRadius = new(10), Background = FolderLooks.Tint(t.Hex) };
        ToolTip.SetTip(badge, t.Tip);
        AutomationProperties.SetName(badge, t.Name ?? t.Tip);
        return badge;
    }

    static string Steps(int n) => n == 1 ? "1 step" : $"{n} steps";
    static string Count(Macro m) => Steps(m.AllSteps.Count());

    /// <summary>The length in a few letters. The whole truth is in the tip.</summary>
    internal static string Short(MacroTime t)
    {
        if (t.Endless) return "until stopped";
        static string Of(double ms) => ms switch
        {
            < 60_000 => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{ms / 1000:0.#} s"),
            < 3_600_000 => $"{(int)(ms / 60_000)} min{((int)(ms / 1000) % 60 is > 0 and var s ? $" {s} s" : "")}",
            _ => $"{(int)(ms / 3_600_000)} h{((int)(ms / 60_000) % 60 is > 0 and var min ? $" {min} min" : "")}"
        };
        return (t.Open ? "over " : "") + (t.Most > t.Least && Of(t.Most) != Of(t.Least) ? $"{Of(t.Least)} to {Of(t.Most)}" : Of(t.Least));
    }

    internal static string Ago(DateTime at, DateTime now)
    {
        static string Of(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")} ago";
        var gone = now - at;
        if (gone < TimeSpan.FromMinutes(1)) return "just now";
        if (gone < TimeSpan.FromHours(1)) return Of((int)gone.TotalMinutes, "minute");
        if (gone < TimeSpan.FromDays(1)) return Of((int)gone.TotalHours, "hour");
        return gone < TimeSpan.FromDays(7) ? Of((int)gone.TotalDays, "day") : at.ToLocalTime().ToString("d");
    }

    public bool Chosen { get => _chosen; set { _chosen = value; Look(); } }
    /// <summary>The boxes of all cards are in sight when one of them is checked. Otherwise only that under the mouse.</summary>
    public bool Checks { set { _checks = value; Look(); } }
    public bool IsRunning => _runs == true;

    public void ShowRunning(bool on)
    {
        if (_runs == on) return;
        _runs = on;
        (_sign.Data, _sign.Fill) = (on ? StopShape : StartShape, on ? BigButton.Red : FolderLooks.Tone(Running));
        AutomationProperties.SetName(_play, on ? $"Stop {Macro.Name}" : $"Play {Macro.Name}");
        ToolTip.SetTip(_play, on ? "Stops the macro" : "Plays the macro without opening it, as Play in the editor does");
        if (_face != null) Look();
    }

    void Look()
    {
        if (_face == null) return;
        bool picked = _chosen || Check.IsChecked == true;
        _face.BorderBrush = IsRunning ? FolderLooks.Tone(Running) : picked || IsPointerOver ? Ui.Accent : Ui.Line;
        _lit.Opacity = picked ? 0.2 : 0;
        _face.BoxShadow = IsRunning ? new BoxShadows(new BoxShadow { Blur = 14, Spread = 2, Color = Color.Parse("#B03CCB7F") }) : default;
        if (_row) return;
        Check.Opacity = _checks || Check.IsChecked == true || IsPointerOver || IsKeyboardFocusWithin ? 1 : 0;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsPointerOverProperty || e.Property == IsKeyboardFocusWithinProperty) Look();
    }
}

/// <summary>Plays a macro from its card. The window goes out of the way and comes back, as when Play is pressed in the editor.</summary>
sealed class CardPlayer
{
    readonly AppModel _model;
    (Window Window, WindowState State, bool Topmost)? _away;
    bool _starting, _through;

    public CardPlayer(AppModel model) => _model = model;

    /// <summary>Whether the macro is playing now, whatever started it.</summary>
    public bool Runs(Macro m) => _model.Running.Any(r => r.Id == m.Id);

    public void Toggle(Macro m, Window? w)
    {
        if (Runs(m))
        {
            foreach (var r in _model.Running.Where(r => r.Id == m.Id)) _model.StopMacro(r);
            return;
        }
        _ = Play(m, w);
    }

    async Task Play(Macro m, Window? w)
    {
        var r = _model.Recorder;
        if (_starting || r.Plays(m.Id) || !m.AllSteps.Any()) return;
        if (r.State == RecorderState.Recording)
        {
            _model.Say("Stop the recording first.");
            return;
        }
        _starting = true;
        try
        {
            if (w != null && await StepAside(m, w)) r.StartPlaying(m);
        }
        finally { _starting = false; }
        Look();
    }

    async Task<bool> StepAside(Macro m, Window w)
    {
        _away ??= (w, w.WindowState, w.Topmost);
        bool sees = !MacroEditor.CanStay(m);
        // The window can stay in sight, and the keys go to the program behind it.
        if (_model.Desktop is { } desk && (!sees || _model.Recorder.Settings.KeepWindow))
        {
            w.Topmost = true;
            if (await Task.Run(desk.LeaveFront))
            {
                if (sees) LetThrough(w, true);
                return w.IsVisible;
            }
        }
        // Without a shortcut that stops the macro, the window stays with its own button.
        if (Shortcuts.ForStop(_model.Config, false) != null && w.WindowState != WindowState.Minimized)
        {
            w.WindowState = WindowState.Minimized;
            await Task.Delay(ScreenPick.Settle);
        }
        return true;
    }

    void LetThrough(Window w, bool on)
    {
        if (_through == on) return;
        _through = on;
        if (w.TryGetPlatformHandle() is { HandleDescriptor: "HWND" } its) Windows.LetThrough(its.Handle, on);
    }

    /// <summary>Brings the window back when nothing plays any more.</summary>
    public void Look()
    {
        if (_starting || _model.Recorder.State != RecorderState.Idle || _away is not var (w, state, topmost)) return;
        _away = null;
        LetThrough(w, false);
        if (!w.IsVisible) return;
        if (w.Topmost != topmost) w.Topmost = topmost;
        if (w.WindowState != state) w.WindowState = state;
        w.Activate();
    }
}
