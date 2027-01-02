using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The cards of one part of the home page. While the page is customized they can be dragged, hidden and made bigger, and a click does not open them.</summary>
sealed class CardSet : UserControl
{
    readonly AppModel _model;
    readonly string _section;
    readonly CardGrid _grid;
    readonly TabDrag _drag;
    readonly TextBlock _none = Ui.Hint("The cards here are hidden. Customize brings them back.");

    /// <summary>A card was dropped right before the second one, or last.</summary>
    public event Action<string, string?>? Moved;
    /// <summary>A card was hidden, brought back or changed its size.</summary>
    public event Action? Changed;
    /// <summary>The mouse holds a card. When it lets go, the cards are asked for again.</summary>
    public bool Busy => _drag.Busy;
    public event Action? Freed;

    public CardSet(AppModel model, string section, double narrowest)
    {
        (_model, _section) = (model, section);
        _grid = new(narrowest);
        _drag = new(_grid, CardGrid.Gap) { Able = false };
        _drag.Dropped += (card, before) => Moved?.Invoke(((Slot)card).Id, (before as Slot)?.Id);
        _drag.Ended += () => Freed?.Invoke();
        Content = new StackPanel { Children = { _drag, _none } };
    }

    HomeLayout Home => _model.Config.Home;

    /// <summary>What of the layout is seen in these cards, to tell whether they must be made again.</summary>
    public string Look(bool editing) => $"{editing} {string.Join('|', Home.Hidden.Concat(["/"]).Concat(Home.Big).Where(x => x == "/" || x.StartsWith(_section + ":")))}";

    public void Show(IEnumerable<(string Id, string Name, Control Card)> cards, bool editing)
    {
        _drag.Cancel();
        _drag.Able = editing;
        _grid.Children.Clear();
        int all = 0;
        foreach (var (id, name, card) in cards)
        {
            all++;
            string key = HomeLayout.Card(_section, id);
            bool hidden = Home.Hidden.Contains(key), big = Home.Big.Contains(key);
            if (hidden && !editing) continue;
            Control c = editing ? new Slot(id, name, card, hidden, big, () => Put(Home.Hidden, key, !hidden), () => Put(Home.Big, key, !big)) : card;
            CardGrid.SetBig(c, big);
            _grid.Children.Add(c);
        }
        _none.IsVisible = all > 0 && _grid.Children.Count == 0;
    }

    void Put(List<string> list, string key, bool on)
    {
        HomeLayout.Put(list, key, on);
        _model.SaveSoon();
        Changed?.Invoke();
    }

    /// <summary>A card while the page is customized.</summary>
    sealed class Slot : Panel
    {
        public string Id { get; }

        public Slot(string id, string name, Control card, bool hidden, bool big, Action hide, Action enlarge)
        {
            Id = id;
            card.IsHitTestVisible = false;
            card.Opacity = hidden ? 0.35 : 1;
            var tools = Ui.Row(HomeTools.Button(big ? HomeTools.Smaller : HomeTools.Bigger, big ? $"Make {name} smaller" : $"Make {name} bigger", enlarge), HomeTools.Button(hidden ? HomeTools.Eye : HomeTools.NoEye, hidden ? $"Show {name}" : $"Hide {name}", hide));
            (tools.Spacing, tools.Margin, tools.HorizontalAlignment, tools.VerticalAlignment) = (4, new(6), HorizontalAlignment.Right, VerticalAlignment.Top);
            Children.AddRange([card, new Border { Background = Brushes.Transparent, Cursor = new(StandardCursorType.SizeAll), BorderBrush = Ui.Accent, BorderThickness = new(1), CornerRadius = new(10), Opacity = hidden ? 0.5 : 1 }, tools]);
            AutomationProperties.SetName(this, name);
        }
    }
}

/// <summary>The small buttons for customizing the home page.</summary>
static class HomeTools
{
    public static readonly Geometry Eye = Geometry.Parse("M2.5,12 q9.5,-12 19,0 q-9.5,12 -19,0 Z M12,9 a3,3 0 1 0 .01,0 Z"), NoEye = Geometry.Parse("M2.5,12 q9.5,-12 19,0 q-9.5,12 -19,0 Z M4,20 L20,4"),
        Bigger = Geometry.Parse("M3,12 h18 M7,8 l-4,4 l4,4 M17,8 l4,4 l-4,4"), Smaller = Geometry.Parse("M2,12 h7 M6,9 l3,3 l-3,3 M22,12 h-7 M18,9 l-3,3 l3,3"),
        Up = Geometry.Parse("M12,20 v-16 M6,10 l6,-6 l6,6"), Down = Geometry.Parse("M12,4 v16 M6,14 l6,6 l6,-6");

    public static Button Button(Geometry shape, string name, Action act)
    {
        var b = Ui.Button("", act, name);
        (b.Content, b.Padding, b.Width, b.Height) = (new MacroEditor.Icon(shape, Ui.Ink, 17), new(0), 28, 28);
        (b.HorizontalContentAlignment, b.VerticalContentAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        MacroCard.Fill(b, Ui.Panel, Ui.Chosen);
        b.Resources["ButtonBackgroundDisabled"] = Ui.Panel;
        AutomationProperties.SetName(b, name);
        return b;
    }
}

/// <summary>A heading and the cards under it. While the page is customized, the whole part can be moved and hidden too.</summary>
sealed class HomeSection : StackPanel
{
    readonly AppModel _model;
    readonly StackPanel _tools = Ui.Row();
    readonly string _name;
    readonly Control _body;
    readonly Func<bool> _has;
    public string Id { get; }
    public event Action? Changed;

    /// <param name="has">Whether there is anything to show.</param>
    public HomeSection(AppModel model, string id, string name, Control body, Func<bool>? has = null)
    {
        (_model, Id, _name, _body, _has) = (model, id, name, body, has ?? (() => true));
        Spacing = 10;
        _tools.Spacing = 4;
        // Lower than its buttons, so that the page does not jump when they come.
        var head = Ui.Heading(name);
        head.VerticalAlignment = VerticalAlignment.Center;
        Children.AddRange([new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { head, _tools } }, body]);
    }

    public void Load(bool editing)
    {
        var home = _model.Config.Home;
        bool hidden = home.Hidden.Contains(Id), big = home.Big.Contains(Id);
        IsVisible = editing || !hidden && _has();
        _body.Opacity = hidden ? 0.35 : 1;
        _tools.Children.Clear();
        if (!editing) return;
        var order = home.SectionsNow.ToList();
        int at = order.IndexOf(Id);
        void Move(int to)
        {
            order.RemoveAt(at);
            order.Insert(to, Id);
            home.Sections = order;
            Done();
        }
        void Put(List<string> list, bool on)
        {
            HomeLayout.Put(list, Id, on);
            Done();
        }
        void Done()
        {
            _model.SaveSoon();
            Changed?.Invoke();
        }
        Button up = HomeTools.Button(HomeTools.Up, $"Move {_name} up", () => Move(at - 1)), down = HomeTools.Button(HomeTools.Down, $"Move {_name} down", () => Move(at + 1));
        (up.IsEnabled, down.IsEnabled) = (at > 0, at < order.Count - 1);
        foreach (var b in new[] { up, down }) b.Opacity = b.IsEnabled ? 1 : 0.35;
        _tools.Children.AddRange([up, down, HomeTools.Button(hidden ? HomeTools.Eye : HomeTools.NoEye, $"{(hidden ? "Show" : "Hide")} {_name}", () => Put(home.Hidden, !hidden))]);
        if (Id == HomeLayout.Recent) _tools.Children.Add(Ui.Button(big ? "Show fewer" : "Show more", () => Put(home.Big, !big)));
    }
}

/// <summary>How many times macros have been played and about how much time that saved.</summary>
sealed class StatisticsCards : UserControl
{
    readonly AppModel _model;
    readonly CardGrid _cards = new(200);
    readonly Avalonia.Threading.DispatcherTimer _later = new() { Interval = TimeSpan.FromMilliseconds(400) };
    public bool Has => _model.Config.Statistics is { Off: false, Times: > 0 };
    /// <summary>The first macro has been counted, or all were forgotten.</summary>
    public event Action? HasChanged;

    public StatisticsCards(AppModel model)
    {
        _model = model;
        Content = _cards;
        bool had = Has;
        // Macros can end many times in a second.
        _later.Tick += (_, _) =>
        {
            _later.Stop();
            Load();
            if (had == Has) return;
            had = Has;
            HasChanged?.Invoke();
        };
        model.StatisticsChanged += () => { if (!_later.IsEnabled) _later.Start(); };
        AttachedToVisualTree += (_, _) => Load();
    }

    public void Load()
    {
        var s = _model.Config.Statistics;
        _cards.Children.Clear();
        if (!Has)
        {
            _cards.Children.Add(Ui.Card(Ui.Hint(s.Off ? "The statistics are turned off in the settings." : "Play a macro, and the numbers come here.")));
            return;
        }
        Card("Macros played", s.Times == 1 ? "1 time" : $"{s.Times:N0} times", s.Since is { } since ? $"Since {since.ToLocalTime():d MMMM yyyy}" : "");
        Card("Time saved", $"About {StatisticsText.Time(s.SavedMs)}", "An estimate", StatisticsText.About);
        var most = s.Macros.Select(m => (Macro: _model.Config.FindMacro(m.Key), m.Value.Times)).Where(m => m.Macro != null).OrderByDescending(m => m.Times).Take(3).ToList();
        if (most.Count == 0) return;
        var lines = new StackPanel { Spacing = 3, Margin = new(0, 2, 0, 0) };
        foreach (var (m, times) in most)
        {
            var n = new TextBlock { Text = $"{times:N0}", Foreground = Ui.Muted, Margin = new(10, 0, 0, 0) };
            DockPanel.SetDock(n, Dock.Right);
            lines.Children.Add(new DockPanel { Children = { n, new TextBlock { Text = m!.Name, TextTrimming = TextTrimming.CharacterEllipsis } } });
        }
        _cards.Children.Add(Frame(new StackPanel { Spacing = 2, Children = { Small("Played most"), lines } }));
    }

    static TextBlock Small(string text) => new() { Text = text, Foreground = Ui.Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
    static Border Frame(Control inside) => new() { Background = Ui.Panel, CornerRadius = new(10), BorderThickness = new(1.5), BorderBrush = Ui.Line, Padding = new(14, 12), Child = inside };

    void Card(string what, string value, string more, string? tip = null)
    {
        var card = Frame(new StackPanel { Spacing = 2, Children = { Small(what), new TextBlock { Text = value, FontSize = 20, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, Small(more) } });
        if (tip != null) ToolTip.SetTip(card, tip);
        _cards.Children.Add(card);
    }
}
