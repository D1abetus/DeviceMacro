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
/// The page of VoiceMacro or SoundMacro: what to listen to, a list of words or sounds, what the chosen one does, and a monitor.
/// The words and sounds belong to the profile, and their macros are in the list that all devices share.
/// </summary>
public abstract class ListenPage : Page
{
    static readonly IBrush Go = new SolidColorBrush(Color.Parse("#23824A")), End = new SolidColorBrush(Color.Parse("#B23B3B")), Dark = Ui.Well;
    static readonly IBrush[] NoteColors = [Ui.Ink, Ui.Muted, Themes.Tone("#6FD38A"), Themes.Tone("#E8B04A")];
    const int MostNotes = 300;

    protected readonly AppModel Model;
    protected internal readonly Listener Listener;
    readonly string _device, _one;
    readonly Dictionary<string, int> _hits = [];
    readonly HashSet<string> _checked = [];
    readonly Dictionary<string, TextBlock> _hitTexts = [];
    readonly StackPanel _rows = new() { Spacing = 3 };
    readonly TextBlock _state = new() { FontSize = 17, FontWeight = FontWeight.SemiBold };
    readonly TextBlock _detail = new() { Foreground = Ui.Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 330 };
    readonly Button _listen = new() { MinWidth = 170, Height = 48, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
    // As wide for both texts, so that the button keeps its size when it is pressed.
    readonly TextBlock _listenText = new() { MinWidth = 66, VerticalAlignment = VerticalAlignment.Center }, _listenKeys = new() { FontSize = 12, FontWeight = FontWeight.Normal };
    readonly Border _listenCap;
    readonly ContentControl _macro = new(), _tuning = new();
    readonly TextBlock _macroTitle = Ui.Heading("");
    readonly SelectableTextBlock _notes = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Inlines = [] };
    readonly ScrollViewer _noteScroll;
    readonly CheckBox _all = new() { MinWidth = 0 };
    readonly Grid _body = new() { ColumnDefinitions = new("9*,11*"), ColumnSpacing = 14 };
    readonly Border _offer = Ui.Card(new Panel());
    bool _loading;
    Profile? _shown;

    protected ActionPanel Buttons { get; }
    /// <summary>The start button and the state, above the profile row.</summary>
    public Control Head { get; }
    /// <summary>Test mode and the hot key, in the corner of the window.</summary>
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
        Head = Ui.Row(_listen, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), Children = { _state, _detail } });
        var config = model.Config;
        bool voice = device == DeviceIds.Voice;
        var test = new CheckBox { Content = "Test mode: show hits, don't run macros", IsChecked = voice ? config.VoiceTest : config.SoundTest };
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
            if (_hitTexts.TryGetValue(id, out var t)) t.Text = $"{n}";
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
            if (!Buttons.IsOpen) Follow();
        };
        _all.Click += (_, _) =>
        {
            bool every = _all.IsChecked == true;
            _checked.Clear();
            if (every) _checked.UnionWith(Items.Select(t => t.Id));
            ShowList();
            ShowMacro();
        };
    }

    // --- the parts ---------------------------------------------------------------------

    /// <summary>Called once by the page that adds what differs.</summary>
    protected void Build(string sourceTitle, Control source, string listTitle, Control listTools, Control? monitorTop, Control? picture)
    {
        var header = RowGrid(_all, new TextBlock { Text = char.ToUpperInvariant(_one[0]) + _one[1..], Foreground = Ui.Muted },
            new TextBlock { Text = "Active", Foreground = Ui.Muted }, new TextBlock { Text = "Hits", Foreground = Ui.Muted });
        header.Margin = new Thickness(8, 0);
        var list = new Border { Background = Dark, CornerRadius = new CornerRadius(6), Padding = new Thickness(4), Child = new ScrollViewer { Content = _rows } };
        var listCard = Rows("Auto,Auto,*,Auto", Ui.Heading(listTitle), header, list, listTools);
        listCard.RowSpacing = 8;
        var left = Rows("Auto,Auto,*", _offer, Ui.Card(Ui.Column(Ui.Heading(sourceTitle), source)), Ui.Card(listCard));
        // Not row spacing, because the offer leaves no gap when it is hidden.
        _offer.Margin = new Thickness(0, 0, 0, 12);
        left.Children[1].Margin = new Thickness(0, 0, 0, 12);

        var macro = Ui.Card(Rows("Auto,Auto,*", _macroTitle, _tuning, _macro));
        ((Grid)macro.Child!).RowSpacing = 10;
        var top = new DockPanel();
        if (monitorTop != null)
        {
            DockPanel.SetDock(monitorTop, Dock.Right);
            top.Children.Add(monitorTop);
        }
        top.Children.Add(Ui.Heading("Monitor"));
        var notes = new Border { Background = Dark, CornerRadius = new CornerRadius(6), Child = _noteScroll };
        var monitor = picture == null ? Rows("Auto,*", top, notes) : Rows("Auto,3*,2*", top, picture, notes);
        monitor.RowSpacing = 8;
        var right = Rows("11*,10*", macro, Ui.Card(monitor));
        right.RowSpacing = 12;
        Grid.SetColumn(right, 1);
        _body.Children.AddRange([left, right]);
        Content = new Panel { Children = { _body, Buttons } };
        Reload();
        ShowState();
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

    static Grid RowGrid(Control check, Control name, Control active, Control hits)
    {
        var g = new Grid { ColumnDefinitions = new("30,*,54,40"), Children = { check, name, active, hits } };
        for (int i = 0; i < 4; i++)
        {
            Grid.SetColumn(g.Children[i], i);
            g.Children[i].VerticalAlignment = VerticalAlignment.Center;
        }
        hits.HorizontalAlignment = HorizontalAlignment.Right;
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
        ShowList();
        Follow();
    }

    /// <summary>The right side follows the chosen word or sound.</summary>
    void Follow()
    {
        Buttons.Pick(Selected, whileOpen: true);
        _tuning.Content = Chosen is { } t ? Tuning(t) : null;
        _tuned = InTuning();
        ShowMacro();
        OnSelected();
    }

    protected virtual void OnSelected() { }

    /// <summary>What the list and the settings of the chosen one show, to notice what another window changed.</summary>
    string _listed = "", _tuned = "";
    string InList() => string.Join('\n', Items.Select(t => $"{t.Id} {t.Active} {t.GetLabel()}"));
    string InTuning() => Chosen is { } t ? $"{t.Id} {t.Threshold} {t.Cooldown} {(t as SoundClip)?.MatchSeconds}" : "";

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
        }
        // Not under the mouse of the person who is changing it here.
        else if (_tuned != InTuning() && TopLevel.GetTopLevel(this) is not Window { IsActive: true })
        {
            _tuning.Content = Chosen is { } t ? Tuning(t) : null;
            _tuned = InTuning();
        }
    }

    protected void ShowList()
    {
        _listed = InList();
        _checked.IntersectWith(Items.Select(t => t.Id));
        _all.IsChecked = Items.Count > 0 && _checked.Count == Items.Count;
        _all.IsEnabled = Items.Count > 0;
        ToolTip.SetTip(_all, $"Checks every {_one}. Checked ones can get the macro of the chosen one.");
        _rows.Children.Clear();
        _hitTexts.Clear();
        foreach (var t in Items)
        {
            var check = new CheckBox { IsChecked = _checked.Contains(t.Id), MinWidth = 0 };
            check.IsCheckedChanged += (_, _) =>
            {
                if (check.IsChecked == true) _checked.Add(t.Id);
                else _checked.Remove(t.Id);
                _all.IsChecked = _checked.Count == Items.Count;
                ShowMacro();
            };
            var active = new CheckBox { IsChecked = t.Active, MinWidth = 0 };
            var name = new TextBlock { Text = t.GetLabel(), TextTrimming = TextTrimming.CharacterEllipsis, Opacity = t.Active ? 1 : 0.5 };
            active.IsCheckedChanged += (_, _) =>
            {
                t.Active = active.IsChecked == true;
                name.Opacity = t.Active ? 1 : 0.5;
                _listed = InList();
                Model.Touch();
            };
            Avalonia.Automation.AutomationProperties.SetName(check, $"Check {t.GetLabel()}");
            Avalonia.Automation.AutomationProperties.SetName(active, $"{t.GetLabel()} is active");
            var hits = _hitTexts[t.Id] = new TextBlock { Text = $"{_hits.GetValueOrDefault(t.Id)}" };
            var row = new Border
            {
                Background = t.Id == Selected ? Ui.Chosen : Brushes.Transparent, CornerRadius = new CornerRadius(5), Padding = new Thickness(4, 0), Child = RowGrid(check, name, active, hits)
            };
            row.PointerPressed += (_, e) => { if (!e.Handled && t.Id != Selected) Select(t.Id); };
            _rows.Children.Add(row);
        }
        if (Items.Count == 0) _rows.Children.Add(new Border { Padding = new Thickness(8), Child = Ui.Hint(EmptyText) });
    }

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
        var line = new DockPanel();
        var right = Ui.Row(value, Ui.Hint("Cooldown"), Seconds(t.Cooldown, 0, 3600, 0.5m, v => t.Cooldown = v), Ui.Hint("s"));
        DockPanel.SetDock(right, Dock.Right);
        var label = new TextBlock { Text = "Threshold Level", Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        slider.Margin = right.Margin = new Thickness(0, 0, 10, 0);
        line.Children.AddRange([label, right, slider]);
        return MoreTuning(t) is { } more ? Ui.Column(line, more) : line;
    }

    Slider? _threshold;
    protected void SetThreshold(double v)
    {
        if (_threshold != null) _threshold.Value = Math.Clamp(v, LeastThreshold, 1);
    }

    protected virtual double LeastThreshold => 0.05;
    protected virtual Control? MoreTuning(Trigger t) => null;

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
