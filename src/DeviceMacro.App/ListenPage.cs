using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>
/// The page of VoiceMacro or SoundMacro: what to listen to, the words or sounds as cards, what the chosen one does, and a monitor.
/// The words and sounds belong to the profile, and their macros are in the list that all devices share.
/// </summary>
public abstract class ListenPage : Page
{
    static readonly IBrush Go = new SolidColorBrush(Color.Parse("#23824A")), End = new SolidColorBrush(Color.Parse("#B23B3B")), Dark = Ui.Well;
    static readonly IBrush[] NoteColors = [Ui.Ink, Ui.Muted, Themes.Tone("#6FD38A"), Themes.Tone("#E8B04A")];
    const int MostNotes = 300;
    const double WaveHeight = 84, Gap = 12;

    protected readonly AppModel Model;
    protected internal readonly Listener Listener;
    readonly string _device, _one;
    readonly Dictionary<string, int> _hits = [];
    readonly HashSet<string> _checked = [];
    readonly Dictionary<string, TriggerCard> _cards = [];
    readonly Border _list = new() { Background = Dark, CornerRadius = new CornerRadius(8), Padding = new Thickness(8) };
    readonly ScrollViewer _listScroll = new();
    readonly TextBlock _count = new() { Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center };
    readonly Border _views = new() { HorizontalAlignment = HorizontalAlignment.Right };
    readonly LiveWave _wave;
    readonly TextBlock _state = new() { FontSize = 17, FontWeight = FontWeight.SemiBold };
    readonly TextBlock _detail = new() { Foreground = Ui.Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly Button _listen = new() { MinWidth = 170, Height = 48, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
    // As wide for both texts, so that the button keeps its size when it is pressed.
    readonly TextBlock _listenText = new() { MinWidth = 66, VerticalAlignment = VerticalAlignment.Center }, _listenKeys = new() { FontSize = 12, FontWeight = FontWeight.Normal };
    readonly Border _listenCap;
    readonly ContentControl _macro = new(), _tuning = new();
    readonly TextBlock _macroTitle = Ui.Heading("");
    readonly SelectableTextBlock _notes = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Inlines = [] };
    readonly ScrollViewer _noteScroll;
    readonly CheckBox _all = new() { MinWidth = 0 };
    readonly Grid _body = new() { RowDefinitions = new("Auto,Auto,*") };
    readonly Border _offer = Ui.Card(new Panel());
    bool _loading;
    Profile? _shown;

    protected ActionPanel Buttons { get; }
    /// <summary>The start button, the state and the wave of what is heard, above the page.</summary>
    public Control Head { get; }
    /// <summary>Test mode and the hot key, in the row of the profile.</summary>
    public Control Options { get; }
    protected string Selected { get; private set; } = "";
    /// <summary>"voice" or "sound".</summary>
    public string Part => _device;
    public int Number { get; }
    /// <summary>The shortcut that the Listen button shows, or nothing.</summary>
    internal string ListenKeys => _listenCap.IsVisible ? _listenKeys.Text ?? "" : "";
    protected Profile Profile => Model.ProfileOf(_device);
    protected abstract IReadOnlyList<Trigger> Items { get; }
    protected Trigger? Chosen => Items.FirstOrDefault(t => t.Id == Selected);

    /// <param name="one">What one thing in the list is called.</param>
    /// <param name="number">Which window of this part it is, counted from 1. The second and later ones have a source of their own.</param>
    protected ListenPage(AppModel model, Listener listener, string device, string one, int number)
    {
        (Model, Listener, _device, _one, Number) = (model, listener, device, one, number);
        Buttons = new ActionPanel(model, device, id => new(id, Items.FirstOrDefault(t => t.Id == id)?.GetLabel() ?? "", "Nothing"), "") { IsVisible = false };
        _noteScroll = new() { Content = _notes, Padding = new Thickness(10, 6) };

        // Never takes the keyboard, so that a Space in a macro can't press it.
        _listen.Focusable = false;
        // The shortcut is on the button, as on the big buttons of the Macro Recorder.
        _listenCap = new Border { BorderBrush = Brushes.White, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1), VerticalAlignment = VerticalAlignment.Center, Child = _listenKeys };
        _listen.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _listenText, _listenCap } };
        _listen.Click += (_, _) => Listener.Toggle();
        var config = model.Config;
        bool voice = device == DeviceIds.Voice;
        _wave = new LiveWave(listener, voice ? "#EF5350" : "#8B7CF6") { Height = WaveHeight };
        var live = new Grid { ColumnDefinitions = new("Auto,200,*"), ColumnSpacing = 14, Children = { _listen, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _state, _detail } }, _wave } };
        for (int i = 0; i < 3; i++) Grid.SetColumn(live.Children[i], i);
        var head = Ui.Card(live);
        head.Padding = new Thickness(12, 10);
        Head = head;
        // Room for "Hold F7", which is not there while listening, so that the wave stays where it is.
        if (voice) _listen.MinWidth = 200;
        var test = new CheckBox { Content = "Test mode", IsChecked = voice ? config.VoiceTest : config.SoundTest };
        ToolTip.SetTip(test, "Shows what is heard, but runs no macros");
        test.IsCheckedChanged += (_, _) =>
        {
            bool on = test.IsChecked == true;
            if (on == (voice ? config.VoiceTest : config.SoundTest)) return;
            if (voice) config.VoiceTest = on;
            else config.SoundTest = on;
            model.Touch();
        };
        Options = Ui.Row(test, ListenShortcut.ChangeButton(model, voice, "Shortcut"));
        ((StackPanel)Options).Spacing = 16;

        listener.StateChanged += () => Dispatcher.UIThread.Post(ShowState);
        listener.Noted += (kind, text) => Dispatcher.UIThread.Post(() => AddNote(kind, text));
        listener.Hit += id => Dispatcher.UIThread.Post(() =>
        {
            int n = _hits[id] = _hits.GetValueOrDefault(id) + 1;
            if (!_cards.TryGetValue(id, out var card)) return;
            card.ShowHits(n);
            card.Flash();
        });
        model.Changed += () =>
        {
            ShowState();
            test.IsChecked = voice ? config.VoiceTest : config.SoundTest;
            if (!_loading) ShowMacro();
            ShowOthersChanges();
        };
        Buttons.OpenChanged += () =>
        {
            (_body.IsVisible, Buttons.IsVisible) = (!Buttons.IsOpen, Buttons.IsOpen);
            // The macros need the room.
            _wave.Height = Buttons.IsOpen ? _listen.Height : WaveHeight;
            if (!Buttons.IsOpen) Follow();
        };
        _all.Click += (_, _) =>
        {
            bool every = _all.IsChecked == true;
            _checked.Clear();
            if (every) _checked.UnionWith(Items.Select(t => t.Id));
            foreach (var card in _cards.Values) card.Check.IsChecked = every;
            ShowChecks();
        };
    }

    // --- the parts ---------------------------------------------------------------------

    /// <summary>Called once by the page that adds what differs.</summary>
    /// <param name="source">The row that tells what is listened to.</param>
    protected void Build(Control source, string listTitle, Control listTools, Control? picture)
    {
        Avalonia.Automation.AutomationProperties.SetName(_all, $"Check every {_one}");
        ShowViews();
        DockPanel.SetDock(_views, Dock.Right);
        var header = new DockPanel { Children = { _views, Ui.Row(_all, Ui.Heading(listTitle), _count) } };
        _list.Child = _listScroll;
        var listCard = Rows("Auto,Auto,*", header, listTools, _list);
        listCard.RowSpacing = 10;
        var left = Ui.Card(listCard);

        var macro = Ui.Card(Rows("Auto,Auto,*", _macroTitle, _tuning, _macro));
        ((Grid)macro.Child!).RowSpacing = 10;
        var notes = new Border { Background = Dark, CornerRadius = new CornerRadius(6), Child = _noteScroll };
        var monitor = picture == null ? Rows("Auto,*", Ui.Heading("Monitor"), notes) : Rows("Auto,3*,2*", Ui.Heading("Monitor"), picture, notes);
        monitor.RowSpacing = 8;
        var right = Rows("3*,2*", macro, Ui.Card(monitor));
        right.RowSpacing = Gap;
        // In a low window the right side scrolls, so that both of its cards can be used.
        var scroll = new ScrollViewer { Content = right };
        void Fit()
        {
            double least = 210 + _tuning.Bounds.Height, rest = picture == null ? 150 : 230;
            (right.RowDefinitions[0].MinHeight, right.RowDefinitions[1].MinHeight) = (least, rest);
            double all = least + Gap + rest;
            right.Height = Math.Max(scroll.Bounds.Height, all);
            // Room for the bar that scrolls.
            right.Margin = new Thickness(0, 0, all > scroll.Bounds.Height ? 12 : 0, 0);
        }
        scroll.SizeChanged += (_, _) => Fit();
        _tuning.SizeChanged += (_, _) => Fit();

        var columns = new Grid { ColumnDefinitions = new("11*,10*"), ColumnSpacing = Gap, Children = { left, scroll } };
        Grid.SetColumn(scroll, 1);
        var bar = Ui.Card(source);
        bar.Padding = new Thickness(14, 10);
        // Not row spacing, because the offer leaves no gap when it is hidden.
        _offer.Margin = bar.Margin = new Thickness(0, 0, 0, Gap);
        Grid.SetRow(bar, 1);
        Grid.SetRow(columns, 2);
        _body.Children.AddRange([_offer, bar, columns]);
        Content = new Panel { Children = { _body, Buttons } };
        Reload();
        ShowState();
    }

    /// <summary>The source row: fields that are as wide as the window lets them be, and below them a choice and a hint.</summary>
    protected static Control SourceRow(string hint, Control? below, params (string Label, Control Input, Control? After)[] fields)
    {
        var g = new Grid { ColumnDefinitions = new(string.Join(',', fields.Select(_ => "*"))), ColumnSpacing = 14 };
        foreach (var (i, (label, input, after)) in fields.Index())
        {
            (input.MinWidth, input.HorizontalAlignment) = (0, HorizontalAlignment.Stretch);
            var line = new DockPanel();
            if (after != null)
            {
                DockPanel.SetDock(after, Dock.Right);
                after.Margin = new Thickness(6, 0, 0, 0);
                line.Children.Add(after);
            }
            line.Children.Add(input);
            var field = Ui.Field(label, line);
            Grid.SetColumn(field, i);
            g.Children.Add(field);
        }
        var text = Ui.Hint(hint);
        text.FontSize = 12;
        text.VerticalAlignment = VerticalAlignment.Center;
        if (below != null)
        {
            DockPanel.SetDock(below, Dock.Left);
            below.Margin = new Thickness(0, 0, 14, 0);
        }
        var all = Ui.Column(g, below == null ? text : new DockPanel { Children = { below, text } });
        all.Spacing = 6;
        return all;
    }

    protected static Grid Rows(string sizes, params Control[] items)
    {
        var g = new Grid { RowDefinitions = new(sizes) };
        for (int i = 0; i < items.Length; i++)
        {
            Grid.SetRow(items[i], i);
            g.Children.Add(items[i]);
        }
        return g;
    }

    /// <summary>Offers to bring in what the separate app has, for as long as there is nothing here.</summary>
    protected void ShowOffer(bool show, string text, Action bring)
    {
        _offer.IsVisible = show;
        if (!show) return;
        var b = Ui.Button("Bring them in", bring);
        b.Classes.Add("accent");
        DockPanel.SetDock(b, Dock.Right);
        _offer.Padding = new Thickness(12, 8);
        _offer.Child = new DockPanel { Children = { b, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) } } };
    }

    void ShowState()
    {
        bool off = Listener.State == ListenState.Off;
        _listenText.Text = off ? "▶ Listen" : "■ Stop";
        Avalonia.Automation.AutomationProperties.SetName(_listen, off ? "Listen" : "Stop");
        // The theme's own colors for a mouse on the button would hide these.
        foreach (string color in new[] { "ButtonForegroundPointerOver", "ButtonForegroundPressed" }) _listen.Resources[color] = Brushes.White;
        foreach (string color in new[] { "ButtonBackground", "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" }) _listen.Resources[color] = off ? Go : End;
        _listen.IsEnabled = Listener.State != ListenState.Stopping;
        _state.Text = Listener.State switch { ListenState.Off => "Ready", ListenState.On => "Listening", ListenState.Starting => "Starting", _ => "Stopping" };
        string? key = ListenShortcut.InUse(Model.Config, _device == DeviceIds.Voice);
        bool hold = ListenShortcut.Holds(Model.Config, _device == DeviceIds.Voice);
        (_listenKeys.Text, _listenCap.IsVisible) = (hold ? $"Hold {key}" : key ?? "", key != null && (off || !hold));
        _detail.Text = Listener.State switch
        {
            ListenState.Starting => Listener.Detail,
            _ when key != null && hold => Listener.State == ListenState.Off ? $"Hold {key} to listen, also inside a game" : Listener.ByKey ? $"Let go of {key} to close the microphone" : "Listens until you press Stop",
            ListenState.Off => key != null ? $"{key} starts and stops, also inside a game" : "Press Listen to start",
            _ => key != null ? $"{key} stops listening and the running macro" : ""
        };
        ToolTip.SetTip(_detail, _detail.Text.Length > 0 ? _detail.Text : null);
        OnState();
    }

    protected virtual void OnState() { }

    protected void AddNote(NoteKind kind, string text)
    {
        // Following along only when the end is in sight, so that older lines can be read.
        bool end = _noteScroll.Offset.Y >= _noteScroll.Extent.Height - _noteScroll.Viewport.Height - 30;
        var lines = _notes.Inlines!;
        if (lines.Count > 0) lines.Add(new LineBreak());
        lines.Add(new Run($"{DateTime.Now:HH:mm:ss}  ") { Foreground = Ui.Muted });
        lines.Add(new Run(text) { Foreground = NoteColors[(int)kind] });
        while (lines.Count > MostNotes * 3) lines.RemoveRange(0, 3);
        if (end) Dispatcher.UIThread.Post(_noteScroll.ScrollToEnd, DispatcherPriority.Background);
    }

    // --- the list ----------------------------------------------------------------------

    protected void Select(string id)
    {
        Selected = id;
        if (_listed != InList() || _does != InCards()) ShowList();
        else foreach (var card in _cards.Values) card.Chosen = card.Id == id;
        Follow();
    }

    /// <summary>The right side follows the chosen word or sound.</summary>
    void Follow()
    {
        Buttons.Pick(Selected, whileOpen: true);
        ShowTuning();
        ShowMacro();
        OnSelected();
    }

    protected void ShowTuning()
    {
        _tuning.Content = Chosen is { } t ? Tuning(t) : null;
        _tuned = InTuning();
    }

    protected virtual void OnSelected() { }

    /// <summary>What the list and the settings of the chosen one show, to notice what another window changed.</summary>
    string _listed = "", _does = "", _tuned = "";
    string InList() => string.Join('\n', Items.Select(t => $"{t.Id} {t.Active} {t.GetLabel()}"));
    string InTuning() => Chosen is { } t ? $"{t.Id} {t.Threshold} {t.Cooldown} {(t is SoundClip c ? $"{c.MatchSeconds} {string.Join(' ', c.Files)}" : "")}" : "";
    /// <summary>What the cards show of the macros.</summary>
    string InCards() => $"{Model.Config.ListenRows}\n{string.Join('\n', Items.Select(t => LookOf(t) is var l ? $"{l.Does} {l.Sort?.Name} {l.CanPlay} {string.Join(' ', l.Files)}" : ""))}";

    /// <summary>The words and sounds are the same in every window.</summary>
    void ShowOthersChanges()
    {
        // The profile is another one, and all is shown again soon.
        if (_shown != Profile) return;
        if (_listed != InList())
        {
            if (Chosen == null) Selected = Items.FirstOrDefault()?.Id ?? "";
            ShowList();
            Follow();
            return;
        }
        if (_does != InCards()) ShowList();
        // Not under the mouse of the person who is changing it here.
        if (_tuned != InTuning() && TopLevel.GetTopLevel(this) is not Window { IsActive: true })
            ShowTuning();
    }

    /// <summary>What the card of a word or sound shows.</summary>
    private protected virtual TriggerLook LookOf(Trigger t)
    {
        var action = Profile.ButtonsOf(_device).GetValueOrDefault(t.Id);
        return new(t.GetLabel(), [], MacroText.Describe(Model.Config, _device, t.Id, "No macro yet"), SortLook.SortOf(Model.Config, action) is { } sort ? SortLook.Of(sort) : null, t.Active, false, "");
    }

    /// <summary>The round button of a card was pressed.</summary>
    protected abstract void Play(Trigger t);

    protected void ShowList()
    {
        (_listed, _does) = (InList(), InCards());
        _checked.IntersectWith(Items.Select(t => t.Id));
        _count.Text = $"{Items.Count}";
        ToolTip.SetTip(_all, $"Checks every {_one}. Checked ones can get the macro of the chosen one.");
        _cards.Clear();
        bool rows = Model.Config.ListenRows;
        Panel all = rows ? new StackPanel { Spacing = 6 } : new CardGrid(190);
        foreach (var t in Items)
        {
            var card = _cards[t.Id] = new TriggerCard(t.Id, LookOf(t), rows) { Chosen = t.Id == Selected };
            card.Check.IsChecked = _checked.Contains(t.Id);
            card.Check.IsCheckedChanged += (_, _) =>
            {
                if (card.Check.IsChecked == true) _checked.Add(t.Id);
                else _checked.Remove(t.Id);
                ShowChecks();
            };
            card.Active.IsCheckedChanged += (_, _) =>
            {
                t.Active = card.Active.IsChecked == true;
                _listed = InList();
                Model.Touch();
            };
            card.Click += (_, _) => { if (t.Id != Selected) Select(t.Id); };
            card.PlayPressed += () => Play(t);
            card.ShowHits(_hits.GetValueOrDefault(t.Id));
            all.Children.Add(card);
        }
        if (Items.Count == 0) all = new StackPanel { Margin = new Thickness(8), Children = { Ui.Hint(EmptyText) } };
        // Kept away from the bar that scrolls them, and the flash from being cut.
        else all.Margin = new Thickness(3, 3, 12, 3);
        _listScroll.Content = all;
        ShowViews();
        ShowRunning();
        MarkChecks();
    }

    /// <summary>Which cards have a macro that runs now, for a part where the cards play macros.</summary>
    protected virtual bool Runs(Trigger t) => false;
    protected void ShowRunning()
    {
        foreach (var t in Items) if (_cards.TryGetValue(t.Id, out var card)) card.ShowRunning(Runs(t));
    }

    void MarkChecks()
    {
        _all.IsChecked = Items.Count > 0 && _checked.Count == Items.Count;
        _all.IsEnabled = Items.Count > 0;
        foreach (var card in _cards.Values) card.Checks = _checked.Count > 0;
    }

    void ShowChecks()
    {
        MarkChecks();
        ShowMacro();
    }

    /// <summary>The two buttons that choose between cards and rows.</summary>
    void ShowViews() => _views.Child = MacroFolderPage.ViewButtons(Model.Config.ListenRows, rows =>
    {
        Model.Config.ListenRows = rows;
        Model.Touch();
        ShowList();
    });

    protected abstract string EmptyText { get; }

    protected void DeleteChosen(Control from, Action<Trigger> remove)
    {
        if (Chosen is not { } t) return;
        void Delete()
        {
            int at = Items.ToList().IndexOf(t);
            Profile.ButtonsOf(_device).Remove(t.Id);
            remove(t);
            Selected = Items.Count > 0 ? Items[Math.Min(at, Items.Count - 1)].Id : "";
            Model.Touch();
            Reload();
        }
        Ui.Confirm(from, $"Delete \"{t.GetLabel()}\"? A macro that it runs stays in the macro list.", "Delete", Delete);
    }

    // --- what the chosen one does ------------------------------------------------------

    Control Tuning(Trigger t)
    {
        var value = new TextBlock { Text = VoiceScore(t.Threshold), Width = 34 };
        var slider = new Slider { Minimum = LeastThreshold, Maximum = 1, Value = t.Threshold, SmallChange = 0.01, LargeChange = 0.05 };
        ToolTip.SetTip(slider, "Higher needs a more exact match. Lower reacts more easily.");
        slider.ValueChanged += (_, e) =>
        {
            t.Threshold = Math.Round(e.NewValue, 2);
            value.Text = VoiceScore(t.Threshold);
            Quietly(Model.Touch);
        };
        _threshold = slider;
        value.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(value, Dock.Right);
        var label = new TextBlock { Text = "Threshold Level", Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        slider.Margin = new Thickness(0, 0, 10, 0);
        // The slider has a line of its own, so that there is room for it in a narrow window too.
        var all = Ui.Column(new DockPanel { Children = { label, value, slider } });
        var numbers = Ui.Wrap(Ui.Row(Ui.Hint("Cooldown"), Seconds(t.Cooldown, 0, 3600, 0.5m, v => t.Cooldown = v), Ui.Hint("s")));
        numbers.ItemSpacing = 14;
        all.Children.Add(numbers);
        AddTuning(t, numbers, all);
        return all;
    }

    Slider? _threshold;
    protected void SetThreshold(double v)
    {
        if (_threshold != null) _threshold.Value = Math.Clamp(v, LeastThreshold, 1);
    }

    protected virtual double LeastThreshold => 0.05;
    /// <param name="numbers">The line of the cooldown.</param>
    /// <param name="all">All lines, for more of them below.</param>
    protected virtual void AddTuning(Trigger t, WrapPanel numbers, StackPanel all) { }

    static string VoiceScore(double v) => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    protected NumericUpDown Seconds(double now, decimal min, decimal max, decimal step, Action<double> set)
    {
        var n = new NumericUpDown { Value = (decimal)now, Minimum = min, Maximum = max, Increment = step, FormatString = "0.##", Width = 118 };
        n.ValueChanged += (_, e) => { if (e.NewValue is { } v) Quietly(() => { set((double)v); Model.Touch(); }); };
        return n;
    }

    /// <summary>For changes that leave the macro as it was, so that it is not drawn again at every step of a slider.</summary>
    void Quietly(Action change)
    {
        _loading = true;
        try { change(); }
        finally { _loading = false; }
    }

    void ShowMacro()
    {
        if (Buttons.IsOpen) return;
        _macroTitle.Text = Chosen is { } c ? $"What \"{c.GetLabel()}\" does" : $"What the chosen {_one} does";
        if (Chosen is not { } t)
        {
            _macro.Content = null;
            return;
        }
        var action = Profile.ButtonsOf(_device).GetValueOrDefault(t.Id);
        var macro = Model.Config.FindMacro(action is { Kind: ActionKind.Macro } a ? a.MacroId : null);

        var list = new StackPanel { Spacing = 3 };
        if (macro != null)
            foreach (var (i, s) in macro.AllSteps.Index())
                list.Children.Add(new Border { Background = Ui.Line, CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 5), Child = new TextBlock { Text = $"{i + 1}   {MacroText.Describe(s)}", TextTrimming = TextTrimming.CharacterEllipsis } });
        if (macro == null || !macro.AllSteps.Any())
            list.Children.Add(new Border { Padding = new Thickness(8), Child = Ui.Hint(macro != null ? "The macro has no steps yet." : action == null ? "Nothing yet. Press Add to choose or make a macro." : "") });
        var steps = new Border { Background = Dark, CornerRadius = new CornerRadius(6), Padding = new Thickness(4), Child = new ScrollViewer { Content = list } };
        steps.DoubleTapped += (_, _) => { if (macro != null) Buttons.EditMacro(); };

        string does = MacroText.Describe(Model.Config, _device, t.Id, "Nothing");
        var now = new TextBlock { Text = macro != null ? $"Macro: {does}" : does, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        var add = Ui.Button("Add", Buttons.OpenMacros, $"Opens the macro folder, where a macro is chosen or made for this {_one}. A double click on the steps opens the macro itself.");
        if (macro == null) add.Classes.Add("accent");
        var play = Ui.TryButton(() => { if (Model.Config.SetupFor(_device).Buttons.GetValueOrDefault(t.Id) is { } m) Model.Test(m); }, action != null && action.Kind != ActionKind.Disabled && (macro == null || macro.Steps.Count > 0));

        var others = Items.Where(x => _checked.Contains(x.Id) && x.Id != t.Id).ToList();
        var apply = new Button
        {
            Content = others.Count == 0 ? $"Apply this macro to checked {_one}s" : $"Apply this macro to {others.Count} checked {(others.Count == 1 ? _one : _one + "s")}",
            IsEnabled = others.Count > 0 && action != null
        };
        ToolTip.SetTip(apply, $"The checked {_one}s then run the same macro");
        apply.Click += (_, _) =>
        {
            var buttons = Profile.ButtonsOf(_device);
            void Copy()
            {
                // Actions are replaced and never changed, so several can hold the same one.
                foreach (var o in others) buttons[o.Id] = action!;
                Model.Touch();
            }
            var lost = others.Where(o => buttons.ContainsKey(o.Id)).Select(o => o.GetLabel()).ToList();
            if (lost.Count == 0) Copy();
            else Ui.Confirm(apply, $"Replace what {string.Join(", ", lost)} {(lost.Count == 1 ? "does" : "do")} now?", "Replace", Copy);
        };
        var grid = Rows("Auto,*,Auto", now, steps, Ui.Wrap(add, play, apply));
        grid.RowSpacing = 8;
        _macro.Content = grid;
    }

    // --- the window --------------------------------------------------------------------

    protected virtual void LoadSource() { }

    public override void Reload()
    {
        if (_shown != Profile)
        {
            _shown = Profile;
            _hits.Clear();
            _checked.Clear();
        }
        if (Chosen == null) Selected = Items.FirstOrDefault()?.Id ?? "";
        LoadSource();
        ShowList();
        // An open macro stays open.
        if (Buttons.IsOpen)
        {
            Buttons.Pick(Selected, whileOpen: true);
            return;
        }
        Follow();
        Buttons.Reload();
    }

    public override void Refresh()
    {
        Buttons.Refresh();
        ShowMacro();
    }

    public override void OnKey(KeyEventArgs e, bool down) => Buttons.OnKey(e, down);
    public override void StopCapture() => Buttons.StopCapture();

    protected async Task<IReadOnlyList<string>> PickFiles(string title, bool many, params string[] patterns)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return [];
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = many, FileTypeFilter = [new(title) { Patterns = patterns }] });
        return [.. files.Select(f => f.TryGetLocalPath()).OfType<string>()];
    }
}
