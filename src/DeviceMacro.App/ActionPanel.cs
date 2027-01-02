using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using DeviceMacro.Core;
using MouseButton = DeviceMacro.Core.MouseButton;

namespace DeviceMacro.App;

/// <summary>A button that can be set up: its settings id, its name and what it does by itself.</summary>
/// <param name="Locked">The device does not let programs change it.</param>
/// <param name="Warning">Shown before the button is changed from its default, for one that the computer is hard to use without.</param>
public sealed record DeviceButton(string Id, string Name, string Default, bool Locked = false, ChangeWarning? Warning = null);

/// <summary>
/// Sets what the buttons of one device do. A menu opens at the chosen button. The macro list, the macro tool
/// and a shortcut of one's own fill the page below the profile row while they are open.
/// </summary>
public sealed class ActionPanel : UserControl
{
    enum Place { Picture, Macros, Shortcut }

    readonly AppModel _model;
    readonly string _device;
    readonly Func<string, DeviceButton> _find;
    DeviceButton _button;
    Place _place;
    ShortcutPicker? _shortcut;
    MenuFlyout? _menu;
    readonly HashSet<Control> _closesMenu = [];

    /// <summary>For a device with pages: those that a button can open, by name and id.</summary>
    public Func<IEnumerable<(string Name, string Page)>>? Pages { get; init; }

    /// <summary>False for a button that is over at once, such as a notch of a dial.</summary>
    public Func<string, bool> CanHold { get; init; } = _ => true;
    /// <summary>Whether the button is a small display, which can show the open page.</summary>
    public Func<string, bool> ShowsText { get; init; } = _ => false;

    /// <summary>Whether the button has a depth that a game can follow, such as a pedal.</summary>
    public Func<string, bool> HasDepth { get; init; } = _ => false;

    /// <summary>Whether the button can send MIDI from the device's own memory.</summary>
    public Func<string, bool> SendsMidi { get; init; } = _ => false;

    public string Button => _button.Id;
    /// <summary>The macro tool, while it is open.</summary>
    public MacroEditor? Editor { get; private set; }
    /// <summary>A key pressed while the menu at a button is open.</summary>
    public event Action<KeyEventArgs>? MenuKeyPressed;
    /// <summary>True while this fills the page.</summary>
    public bool IsOpen => Editor != null || _place != Place.Picture;
    public event Action<string>? ButtonChanged;
    public event Action? OpenChanged;

    public ActionPanel(AppModel model, string device, IReadOnlyList<DeviceButton> buttons)
        : this(model, device, id => buttons.First(b => b.Id == id), buttons[0].Id) { }

    /// <summary>For a device whose buttons come and go, such as pads on pages.</summary>
    public ActionPanel(AppModel model, string device, Func<string, DeviceButton> find, string first)
    {
        (_model, _device, _find, _button) = (model, device, find, find(first));
        Reload();
    }

    Dictionary<string, ButtonAction> Actions => _model.ProfileOf(_device).ButtonsOf(_device);
    ButtonAction? Action => Now(_button.Id);

    /// <summary>The way of using the button that is being set. Null is a plain press.</summary>
    ButtonWay? _way;
    /// <summary>What a button does in that way, or null when nothing is set.</summary>
    ButtonAction? Now(string id) => Actions.GetValueOrDefault(id) is not { } a ? null : _way is { } w ? a.Ways?.GetValueOrDefault(w) : a.Kind == ActionKind.Default ? null : a;
    /// <summary>A word or a sound is over at once and comes alone.</summary>
    bool HasWays => _device is not (DeviceIds.Voice or DeviceIds.Sound) && !_button.Locked && !(Actions.GetValueOrDefault(_button.Id) is { } a && ButtonAction.IsWhole(a.Kind));
    string ButtonName => _way is { } w ? $"{_button.Name}, {MacroText.Lower(MacroText.Way(w))}" : _button.Name;

    /// <summary>Several buttons that get the same macro, while the macro folder is open for them. They belong to one profile.</summary>
    (Profile Profile, IReadOnlyList<string> Ids, string Name)? _many;
    bool ForMany => _many is { } m && m.Profile == _model.ProfileOf(_device);
    IReadOnlyList<string> Targets => ForMany ? _many!.Value.Ids : [_button.Id];

    public void Pick(string id, bool whileOpen = false)
    {
        if (id == _button.Id || IsOpen && !whileOpen) return;
        (_button, _many, _way) = (_find(id), null, null);
        Reload();
        ButtonChanged?.Invoke(id);
    }

    /// <summary>Follows another button or profile. An open macro stays open.</summary>
    public void Reload()
    {
        if (Editor != null) return;
        // It may have a new name.
        _button = _find(_button.Id);
        Load();
    }

    void Set(ButtonAction? action)
    {
        // The word or sound was deleted, or the open profile has none.
        if (_button.Id.Length == 0) return;
        SetEach(_ => action);
    }

    void SetEach(Func<string, ButtonAction?> action)
    {
        Change([.. Targets.Select(id => (id, ButtonAction.With(Actions.GetValueOrDefault(id), _way, action(id))))]);
    }

    public ButtonAction? ActionOf(string id) => Actions.GetValueOrDefault(id);

    /// <summary>Whether the button can be changed to do this.</summary>
    public bool Takes(string id, ButtonAction? action) => !_find(id).Locked && (action?.Kind != ActionKind.Axis || HasDepth(id));

    /// <summary>Changes many buttons as one step of undoing. Null puts back what a button does by itself.</summary>
    public void Change(IReadOnlyList<(string Id, ButtonAction? Action)> changes)
    {
        var real = changes.Where(c => ActionOf(c.Id) != c.Action).ToList();
        if (real.Count > 0)
        {
            _undo.Add((_model.ProfileOf(_device), [.. real.Select(c => (c.Id, ActionOf(c.Id)))]));
            if (_undo.Count > MostUndo) _undo.RemoveAt(0);
            Put(real);
        }
        _model.Touch();
    }

    void Put(IEnumerable<(string Id, ButtonAction? Action)> changes)
    {
        foreach (var (id, action) in changes)
        {
            if (action != null) Actions[id] = action;
            else Actions.Remove(id);
        }
    }

    const int MostVariables = 30;
    const int MostUndo = 100;
    /// <summary>What the changed buttons did before each change.</summary>
    readonly List<(Profile Profile, IReadOnlyList<(string Id, ButtonAction? Action)> Before)> _undo = [];

    /// <summary>Only the changes of the open profile are taken back.</summary>
    public bool CanUndo => _undo.Count > 0 && _undo[^1].Profile == _model.ProfileOf(_device);

    public async Task Undo()
    {
        if (!CanUndo) return;
        var last = _undo[^1];
        // A macro deleted meanwhile can't come back.
        var before = last.Before.Select(b => (b.Id, Action: b.Action?.Without(_model.IsGone))).ToList();
        if (!await Accept([.. before.Where(b => b.Action != null).Select(b => b.Id)]) || !_undo.Remove(last)) return;
        Put(before);
        _model.Touch();
    }

    /// <summary>The macro of the button, or the one that several buttons share.</summary>
    Macro? InUse
    {
        get
        {
            var used = Targets.Select(id => Now(id) is { Kind: ActionKind.Macro } a ? a.MacroId : null).Distinct().ToList();
            return _model.Config.FindMacro(used.Count == 1 ? used[0] : null);
        }
    }

    /// <summary>Another macro is played the way that was chosen for this button.</summary>
    void Use(Macro m)
    {
        if (_button.Id.Length > 0)
            SetEach(id => Now(id) is var old ? new() { Kind = ActionKind.Macro, MacroId = m.Id, Repeat = old?.Repeat, RepeatDelayMs = old?.RepeatDelayMs } : null);
    }

    void Go(Place place)
    {
        _shortcut?.Stop();
        _place = place;
        if (place == Place.Picture) (_many, _way) = (null, null);
        Reload();
        OpenChanged?.Invoke();
    }

    /// <summary>Everything the chosen button can do, as a menu.</summary>
    public MenuFlyout BuildMenu() => BuildMenu(null);

    /// <param name="way">For another way to use the button than a plain press.</param>
    public MenuFlyout BuildMenu(ButtonWay? way)
    {
        _way = way;
        var a = Action;
        MenuItem Item(string text, bool chosen, Action pick, bool ask = true)
        {
            // A plain text block, because a menu header would swallow underscores.
            var item = new MenuItem { Header = new TextBlock { Text = text, MaxWidth = 320, TextTrimming = TextTrimming.CharacterEllipsis } };
            if (chosen) item.Icon = new TextBlock { Text = "✓" };
            item.Click += (_, _) => { if (ask) _ = AskFirst(pick); else pick(); };
            return item;
        }
        MenuItem Sub(string text, bool chosen, IEnumerable<object> items, int columns = 1)
        {
            var sub = new MenuItem { Header = text, IsEnabled = !_button.Locked };
            if (chosen) sub.Icon = new TextBlock { Text = "✓" };
            if (columns > 1) sub.ItemsPanel = new FuncTemplate<Panel?>(() => new UniformGrid { Columns = columns });
            foreach (var i in items) sub.Items.Add(i);
            return sub;
        }
        MenuItem Keys(string text, IReadOnlyList<string> ids, int columns) =>
            Sub(text, a?.Kind == ActionKind.Key && ids.Contains(a.Key ?? ""), ids.Select(id =>
                Item(KeyLabels.InMacro(id), a?.Kind == ActionKind.Key && a.Key == id, () => Set(new() { Kind = ActionKind.Key, Key = id }))), columns);

        var disable = Item("Disable", a?.Kind == ActionKind.Disabled, () => Set(new() { Kind = ActionKind.Disabled }));
        disable.IsEnabled = !_button.Locked;
        bool own = a?.Kind == ActionKind.Shortcut && !MacroText.Shortcuts.Any(s => s.Keys.SequenceEqual(a.Shortcut ?? []));
        // Opens the macro list, where one is picked, made, deleted, renamed or edited.
        var macro = Item("Macro", a?.Kind == ActionKind.Macro, () => Go(Place.Macros));
        macro.IsEnabled = !_button.Locked;

        var menu = new MenuFlyout();
        object[] items =
        [
            way == null ? Item($"Default ({MacroText.Lower(_button.Default)})", a == null, () => Set(null), false) : Item("Not used", a == null, () => Set(null), false),
            disable,
            macro,
            Sub("Media buttons", a?.Kind == ActionKind.Media || a?.Step?.Kind == StepKind.AppVolume,
            [
                .. MacroText.MediaActions.Select(m =>
                Item(m.Name, a?.Kind == ActionKind.Media && (a.Media ?? MediaAction.PlayPause) == m.Value, () => Set(new() { Kind = ActionKind.Media, Media = m.Value }))),
                new Separator(),
                Do("App volume", new() { Kind = StepKind.AppVolume, Target = "", Volume = 100 }, true)
            ]),
            Sub("Shortcuts", a?.Kind == ActionKind.Shortcut,
            [
                .. MacroText.Shortcuts.Select(s => Item($"{s.Name} ({MacroText.Keys(s.Keys)})", a?.Kind == ActionKind.Shortcut && s.Keys.SequenceEqual(a.Shortcut ?? []),
                    () => Set(new() { Kind = ActionKind.Shortcut, Shortcut = [.. s.Keys] }))),
                new Separator(),
                Item("Your own shortcut", own, () => Go(Place.Shortcut))
            ]),
            Sub("Key", a?.Kind == ActionKind.Key,
            [
                Keys("Alphabet", MacroText.Letters(), 5),
                Keys("Numbers", MacroText.Numbers(), 5),
                Sub("Special", a?.Kind == ActionKind.Key && !MacroText.Letters().Concat(MacroText.Numbers()).Contains(a.Key),
                    MacroText.SpecialKeys().Select(g => Keys(g.Name, g.Keys, g.Keys.Count > 12 ? 4 : 1)))
            ]),
            Sub("Mouse click", a?.Kind == ActionKind.Click, Enum.GetValues<MouseButton>().Select(b =>
                Item(b.ToString(), a?.Kind == ActionKind.Click && (a.Button ?? MouseButton.Left) == b, () => Set(new() { Kind = ActionKind.Click, Button = b }))))
        ];
        foreach (var i in items) menu.Items.Add(i);
        if (HasDepth(_button.Id) && way == null)
            menu.Items.Insert(3, Sub("Game controller", a?.Kind == ActionKind.Axis, MacroText.Axes.Select(x =>
                Item(x.Name, a?.Kind == ActionKind.Axis && a.Axis == x.Value, () => Set(new() { Kind = ActionKind.Axis, Axis = x.Value })))));
        if (SendsMidi(_button.Id) && way == null)
            menu.Items.Add(Sub("MIDI", a?.Kind == ActionKind.Midi, MacroText.MidiKinds.Select(k =>
                Item($"{k.Name}…", a?.Midi?.Kind == k.Value, () => _ = SetMidi(a?.Midi is { } now && now.Kind == k.Value ? now : new() { Kind = k.Value, Number = k.Value == MidiKind.Note ? 60 : 0 })))));
        // Without a macro. What has a name, or is not a plain on and off, is chosen in the settings window of the step.
        MenuItem Do(string name, MacroStep step, bool asks)
        {
            bool now = a is { Kind: ActionKind.Step, Step: { } s } && (s.Kind, s.Obs, s.Discord) == (step.Kind, step.Obs, step.Discord)
                // These have a line for each of their ways.
                && (s.Kind is not (StepKind.Record or StepKind.RecordScreen or StepKind.SteamMouse or StepKind.StickMouse) || (s.Turn ?? Turn.Toggle, s.Pauses == true) == (step.Turn ?? Turn.Toggle, step.Pauses == true));
            return Item(asks ? $"{name}…" : MacroText.LinkText(now ? a!.Step! : step), now, () => _ = SetStep(now ? a!.Step! : step, name, asks));
        }
        var speech = Do("Speech to text", StepCatalog.SpeechToText(), true);
        speech.IsEnabled = !_button.Locked;
        menu.Items.Add(speech);
        menu.Items.Add(Sub("OBS", a?.Step?.Kind == StepKind.Obs, MacroText.ObsActions.Select(o => Do(o.Name, new() { Kind = StepKind.Obs, Obs = o.Value }, o.Value is ObsAction.Scene or ObsAction.Sound or ObsAction.Source))));
        menu.Items.Add(Sub("Discord", a?.Step?.Kind == StepKind.Discord, MacroText.DiscordActions.Select(d => Do(d.Name, new() { Kind = StepKind.Discord, Discord = d.Value }, false))));
        menu.Items.Add(Sub("ClipMacro", a?.Step?.Kind is StepKind.Record or StepKind.PlayClip or StepKind.SaveLast,
        [
            .. new (Turn? Turn, bool? Pauses)[] { (null, null), (null, true), (Turn.On, null), (Turn.On, true), (Turn.Off, null) }
                .Select(r => new MacroStep { Kind = StepKind.Record, Turn = r.Turn, Pauses = r.Pauses }).Select(s => Do(MacroText.LinkText(s), s, true)),
            Do("Save the last 30 seconds", new() { Kind = StepKind.SaveLast }, false),
            Do("Play the latest clip", new() { Kind = StepKind.PlayClip }, false)
        ]));
        string kindOf = DeviceIds.KindOf(_device);
        if (a?.Step?.Kind == StepKind.StickMouse || kindOf == DeviceIds.Controller)
            menu.Items.Add(Sub("Sticks as a mouse", a?.Step?.Kind == StepKind.StickMouse, new Turn[] { Turn.Toggle, Turn.On, Turn.Off }.Select(t =>
                Do("", new() { Kind = StepKind.StickMouse, Turn = t == Turn.Toggle ? null : t }, false))));
        if (kindOf is DeviceIds.Launchpad or DeviceIds.StreamDeck) menu.Items.Add(Do("Play a sound", new() { Kind = StepKind.Sound, Target = "", Volume = 100 }, true));
        if (kindOf == DeviceIds.Launchpad)
            menu.Items.Add(Sub("Light show", a?.Step?.Kind == StepKind.PadShow, _model.Config.PadShows.Count == 0
                ? [new MenuItem { Header = "None yet. Draw one with Light shows above the pads.", IsEnabled = false }]
                : _model.Config.PadShows.Select(x => Item(x.Name, a?.Step is { Kind: StepKind.PadShow } now && now.Page == x.Id,
                    () => _ = SetStep(a?.Step is { Kind: StepKind.PadShow } now && now.Page == x.Id ? now : new() { Kind = StepKind.PadShow, Page = x.Id, Count = 1 }, "Light show", true), false))));
        menu.Items.Add(Sub("VideoMacro", a?.Step?.Kind == StepKind.RecordScreen, new (Turn? Turn, bool? Pauses)[] { (null, null), (null, true), (Turn.Off, null) }
            .Select(r => new MacroStep { Kind = StepKind.RecordScreen, Turn = r.Turn, Pauses = r.Pauses, Area = SearchArea.Screen, Shot = r.Pauses == true ? null : ShotAfter.SaveAndOpen }).Select(s => Do(MacroText.LinkText(s), s, true))));
        if (a?.Step?.Kind == StepKind.SteamMouse || _model.Config.LastController is ControllerKind.Steam or ControllerKind.Steam2015)
            menu.Items.Add(Sub("Steam Controller", a?.Step?.Kind == StepKind.SteamMouse, new Turn[] { Turn.Toggle, Turn.On, Turn.Off }.Select(t =>
                Do("", new() { Kind = StepKind.SteamMouse, Turn = t == Turn.Toggle ? null : t }, false))));
        if (Pages != null)
        {
            string? open = a?.Kind == ActionKind.Page ? a.Page ?? DeckPage.Next : null;
            MenuItem To(string name, string page) => Item(name, open == page, () => Set(new() { Kind = ActionKind.Page, Page = page }));
            List<object> pages = [To("Next page", DeckPage.Next), To("Previous page", DeckPage.Previous),
                Sub("Go to page", Pages().Any(p => p.Page == open), Pages().Select(p => To(p.Name, p.Page)))];
            if (ShowsText(_button.Id) && way == null) pages.Add(To("Page indicator", DeckPage.Indicator));
            menu.Items.Insert(3, Sub("Pages", open != null, pages));
            menu.Items.Insert(4, Item("Stealth on or off", a?.Kind == ActionKind.Stealth, () => Set(new() { Kind = ActionKind.Stealth })));
        }
        if (ShowsText(_button.Id) && way == null)
        {
            // What it has reached stays when the same thing is chosen again.
            MenuItem Tool(string name, ActionKind kind, int? seconds = null) => Item(name, a?.Kind == kind && a.Seconds == seconds, () =>
            {
                if (a?.Kind != kind || a.Seconds != seconds) Set(new() { Kind = kind, Tool = Macro.NewId(), Seconds = seconds });
            });
            menu.Items.Insert(4, Sub("Clock, timer and counter", a != null && (a.Kind == ActionKind.Clock || DeckTool.Is(a.Kind)),
            [
                Sub("Clock", a?.Kind == ActionKind.Clock, MacroText.Clocks.Select(c =>
                    Item(c.Name, a?.Kind == ActionKind.Clock && (a.Clock ?? ClockStyle.Time) == c.Value, () => Set(new() { Kind = ActionKind.Clock, Clock = c.Value })))),
                Tool("Stopwatch", ActionKind.Stopwatch),
                Sub("Timer", a?.Kind == ActionKind.Timer, new[] { 1, 3, 5, 10, 15, 25, 30, 45, 60 }.Select(m => Tool(m == 1 ? "1 minute" : $"{m} minutes", ActionKind.Timer, m * 60))),
                Tool("Counter", ActionKind.Counter)
            ]));
            menu.Items.Insert(5, Sub("CPU, GPU and RAM", a?.Kind == ActionKind.Load, Enum.GetValues<Core.Load>().Select(l =>
                Item(l == Core.Load.GpuTemperature ? "GPU temperature" : $"{l.Name()} %", a?.Kind == ActionKind.Load && (a.Load ?? Core.Load.Cpu) == l, () => Set(new() { Kind = ActionKind.Load, Load = l })))));
        }
        if (ShowsText(_button.Id) && way == null)
        {
            var known = VariableSource.All([], _model.Config.Macros).Select(v => v.Name).Order(StringComparer.OrdinalIgnoreCase).Take(MostVariables).ToList();
            menu.Items.Insert(6, Sub("Shows what happens", a?.Kind is ActionKind.Variable or ActionKind.Song,
            [
                Item("Playing song (a press pauses and goes on)", a?.Kind == ActionKind.Song, () => Set(new() { Kind = ActionKind.Song })),
                Sub("Value of a variable", a?.Kind == ActionKind.Variable, known.Count == 0 ? [new MenuItem { Header = "No macro has a variable yet", IsEnabled = false }]
                    : known.Select(v => Item(v, a?.Kind == ActionKind.Variable && a.Variable == v, () => Set(new() { Kind = ActionKind.Variable, Variable = v }))))
            ]));
            menu.Items.Insert(7, Sub("Claude Code", a?.Kind is ActionKind.ClaudeUse or ActionKind.ClaudeAnswer, Enum.GetValues<ClaudeKey>().Select(k =>
                Item(MacroText.ClaudeText(k)["Claude Code: ".Length..] is var t ? char.ToUpperInvariant(t[0]) + t[1..] : "", a?.Claude == k,
                    () => Set(new() { Kind = k is ClaudeKey.Allow or ClaudeKey.Deny ? ActionKind.ClaudeAnswer : ActionKind.ClaudeUse, Claude = k })))));
        }
        if (way != null) AddHead(menu, way.Value);
        else if (HasWays) menu.Items.Insert(HasDepth(_button.Id) ? 4 : 3, WaysMenu(Sub, Item));
        else if (a?.Kind == ActionKind.Layer) menu.Items.Insert(3, HoldsLayer(Item));
        if (_button.Locked) menu.Items.Add(new MenuItem { Header = $"The mouse does not let programs change its {MacroText.Lower(_button.Name)}", IsEnabled = false });
        return menu;
    }

    MenuItem HoldsLayer(Func<string, bool, Action, bool, MenuItem> item) =>
        item("Hold for the second layer", Action?.Kind == ActionKind.Layer, () => Set(new() { Kind = ActionKind.Layer }), true);

    /// <summary>The other ways to use the button. Each opens this menu again, for that way.</summary>
    MenuItem WaysMenu(Func<string, bool, IEnumerable<object>, int, MenuItem> sub, Func<string, bool, Action, bool, MenuItem> item)
    {
        var all = Actions.GetValueOrDefault(_button.Id)?.Ways;
        MenuItem Way(ButtonWay w)
        {
            var now = all?.GetValueOrDefault(w);
            return item(now == null ? $"{MacroText.Way(w)}…" : $"{MacroText.Way(w)}: {MacroText.Describe(_model.Config, now, "not used")}", now != null, () => Reopen(w), true);
        }
        List<object> items = [];
        if (CanHold(_button.Id))
            items.AddRange([Way(ButtonWay.Long), Way(ButtonWay.Double), new Separator(), .. new[] { ButtonWay.Up, ButtonWay.Down, ButtonWay.Left, ButtonWay.Right }.Select(Way), new Separator()]);
        items.Add(Way(ButtonWay.Second));
        if (CanHold(_button.Id)) items.Add(HoldsLayer(item));
        return sub("Long press, double press and more", all != null, items, 1);
    }

    /// <summary>Tells which way the menu is for, and what it changes in the plain press.</summary>
    void AddHead(MenuFlyout menu, ButtonWay way)
    {
        string about = way switch
        {
            ButtonWay.Double => "A plain press waits a moment for the second one.",
            ButtonWay.Second => "While a button with \"Hold for the second layer\" is held.",
            ButtonWay.Long => "Held for about half a second.",
            _ => "Hold the button and move the mouse."
        };
        if (way != ButtonWay.Second && Actions.GetValueOrDefault(_button.Id) is null or { Kind: ActionKind.Default } && !Config.KeepsOwnPress(_device, _button.Id) && _button.Default != "Nothing")
            about += $" The app can't do \"{MacroText.Lower(_button.Default)}\" itself, so choose also what a plain press does.";
        menu.Items.Insert(0, new MenuItem
        {
            IsEnabled = false,
            Header = Ui.Column(new TextBlock { Text = $"{_button.Name}: {MacroText.Lower(MacroText.Way(way))}", FontWeight = FontWeight.SemiBold }, new TextBlock { Text = about, FontSize = 12, MaxWidth = 300, TextWrapping = TextWrapping.Wrap })
        });
        menu.Items.Insert(1, new Separator());
    }

    (Control Picture, Point At, Control? Through)? _shownAt;
    void Reopen(ButtonWay way)
    {
        // The menu that was clicked closes first.
        if (_shownAt is { } s) Avalonia.Threading.Dispatcher.UIThread.Post(() => ShowMenu(s.Picture, s.At, s.Through, way));
        else _way = way;
    }

    /// <summary>
    /// Shows the warning of these buttons before they stop doing their own work. Not for one that has been changed already,
    /// or when the same warning was accepted a short while ago.
    /// </summary>
    /// <returns>False when the answer was no, or the profile changed meanwhile.</returns>
    public async Task<bool> Accept(IReadOnlyList<string> buttons)
    {
        var profile = _model.ProfileOf(_device);
        foreach (var warning in buttons.Where(id => ActionOf(id) is null or { Kind: ActionKind.Default } or { Kind: ActionKind.Click, Button: null or MouseButton.Left }).Select(id => _find(id).Warning).OfType<ChangeWarning>().Distinct().ToList())
        {
            if (_model.Accepted(warning)) continue;
            if (!await new ChangeWarningWindow(warning).Open(this)) return false;
            _model.Accept(warning);
        }
        // A key of the keyboard can change the profile while the window is open.
        return profile == _model.ProfileOf(_device);
    }

    async Task AskFirst(Action pick)
    {
        string button = _button.Id;
        if (await Accept([button]) && button == _button.Id) pick();
    }

    async Task SetMidi(PadMidi midi)
    {
        string button = _button.Id;
        var profile = _model.ProfileOf(_device);
        var dialog = new MidiWindow(midi, _button.Name);
        if (!await dialog.Open(this)) return;
        if (button == _button.Id && profile == _model.ProfileOf(_device)) Set(new() { Kind = ActionKind.Midi, Midi = dialog.Midi });
    }

    async Task SetStep(MacroStep step, string name, bool asks)
    {
        string button = _button.Id;
        var profile = _model.ProfileOf(_device);
        if (asks)
        {
            var dialog = new StepDialog(_model, step, $"{ButtonName}: {name}");
            if (!await dialog.Open(this)) return;
            step = dialog.Step;
        }
        // A key of the keyboard can change the profile while the window is open.
        if (button == _button.Id && profile == _model.ProfileOf(_device)) Set(new() { Kind = ActionKind.Step, Step = step });
    }

    /// <summary>Opens the menu at a point of the picture.</summary>
    public void ShowMenu(Control picture, Point at, Control? passThrough = null, ButtonWay? way = null)
    {
        if (IsOpen) return;
        _shownAt = (picture, at, passThrough);
        // The menu lets clicks through to what is inside this control, not to the control itself, and nothing else closes it then.
        var through = passThrough ?? picture.GetVisualParent() as Control ?? picture;
        if (_closesMenu.Add(through)) through.AddHandler(PointerPressedEvent, (_, _) => CloseMenu(), RoutingStrategies.Tunnel, true);
        CloseMenu();
        var menu = _menu = BuildMenu(way);
        menu.Placement = PlacementMode.AnchorAndGravity;
        menu.PlacementAnchor = PopupAnchor.TopLeft;
        menu.PlacementGravity = PopupGravity.BottomRight;
        (menu.HorizontalOffset, menu.VerticalOffset) = (at.X, at.Y);
        // One click is enough to go on to another button.
        menu.OverlayInputPassThroughElement = through;
        KeyMenu.Listen(menu, e => MenuKeyPressed?.Invoke(e));
        menu.ShowAt(picture);
    }

    /// <summary>The menu of a button is on the screen.</summary>
    public bool MenuShows => _menu?.IsOpen == true;

    public void CloseMenu()
    {
        _menu?.Hide();
        _menu = null;
    }

    public void Load()
    {
        if (Editor != null) return;
        _shortcut = null;
        Content = _place switch
        {
            Place.Macros => Page("Macros", MacroPage(), HowPlayed()),
            Place.Shortcut => Page("Your own shortcut", ShortcutPage()),
            _ => null
        };
    }

    Control Page(string title, Control content, Control? more = null)
    {
        var top = Ui.Wrap(Ui.Button("← Back", () => Go(Place.Picture)), Ui.Heading($"{title}: {(ForMany ? _many!.Value.Name : ButtonName)}"));
        if (more != null) top.Children.Add(more);
        top.ItemSpacing = 10;
        foreach (var c in top.Children) c.VerticalAlignment = VerticalAlignment.Center;
        var grid = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 12, Children = { top, content } };
        Grid.SetRow(content, 1);
        return Ui.Card(grid);
    }

    static readonly (string, RepeatMode)[] Held =
        [("Once per press", RepeatMode.Once), ("Repeat while held", RepeatMode.WhileHeld), ("Press to start, press to stop", RepeatMode.Toggle), ("Keep keys down while held", RepeatMode.Hold)];
    // A word or a sound is over at once, so nothing can be held.
    static readonly (string, RepeatMode)[] Heard = [("Once", RepeatMode.Once), ("Start, and stop the next time", RepeatMode.Toggle)];

    /// <summary>How the button plays the macro that is in use. It belongs to the button, so the same macro can work differently on another one.</summary>
    Control HowPlayed()
    {
        var place = new Border();
        (string?, bool, RepeatMode)? shown = null;
        void Show()
        {
            var (m, a) = (InUse, Action);
            var now = (a?.Repeat ?? m?.Repeat) ?? RepeatMode.Once;
            // Drawn again only when something else is to be shown, so that a number can be typed in peace.
            if (shown == (m?.Id, m?.CanRepeat ?? true, now)) return;
            shown = (m?.Id, m?.CanRepeat ?? true, now);
            if (m is { CanRepeat: false })
            {
                place.Child = Ui.Hint("Plays once per press, because it opens or prints something.");
                return;
            }
            void Change(RepeatMode mode, int? delay) => Set(new() { Kind = ActionKind.Macro, MacroId = m!.Id, Repeat = mode, RepeatDelayMs = delay });
            var modes = _device is DeviceIds.Voice or DeviceIds.Sound || !CanHold(_button.Id) || _way >= ButtonWay.Up ? Heard : Held;
            if (modes == Heard && now != RepeatMode.Toggle) now = RepeatMode.Once;
            var choice = Ui.Choice(modes, now, v => Change(v, Action?.RepeatDelayMs));
            choice.IsEnabled = m != null;
            ToolTip.SetTip(choice, m == null ? "Choose a macro first" : "How this button plays the macro");
            Avalonia.Automation.AutomationProperties.SetName(choice, "How it plays");
            var row = Ui.Row(new TextBlock { Text = _device is DeviceIds.Voice or DeviceIds.Sound ? "When heard" : "When pressed", Foreground = Ui.Muted }, choice);
            if (m != null && now is RepeatMode.WhileHeld or RepeatMode.Toggle)
                row.Children.AddRange([Ui.Hint("Pause"), Ui.Number(a?.RepeatDelayMs ?? m!.RepeatDelayMs, 10, 60000, 10, v => Change(now, v)), Ui.Hint("ms")]);
            foreach (var c in row.Children) c.VerticalAlignment = VerticalAlignment.Center;
            place.Child = row;
        }
        place.AttachedToVisualTree += (_, _) => { _model.Changed += Show; Show(); };
        place.DetachedFromVisualTree += (_, _) => _model.Changed -= Show;
        Show();
        return place;
    }

    Control MacroPage()
    {
        var page = new MacroFolderPage(_model, _model.Config.FolderFor(_device), () => InUse);
        page.Used += m => { if (m != null) Use(m); else Set(null); };
        page.OpenRequested += (m, made) => { if (made) Made(m); else Edit(m); };
        return page;
    }

    /// <summary>A new macro is for the button that is being set up.</summary>
    void Made(Macro m)
    {
        int changes = _undo.Count;
        var before = Targets.ToDictionary(id => id, id => Actions.GetValueOrDefault(id));
        var profile = _model.ProfileOf(_device);
        string name = m.Name;
        Use(m);
        Edit(m, () =>
        {
            // Opened by mistake: nothing was put in it, so nothing should remain.
            if (m.AllSteps.Any() || m.Name != name || Editor?.Saved == true) return;
            _model.Config.DeleteMacro(m);
            if (_model.ProfileOf(_device) == profile && Targets.All(before.ContainsKey)) Change([.. before.Select(b => (b.Key, b.Value))]);
            else _model.Touch();
            if (_undo.Count > changes) _undo.RemoveRange(changes, _undo.Count - changes);
        });
    }

    /// <summary>Opens the macro folder of this device, to pick or make a macro for the chosen button.</summary>
    public void OpenMacros() => Go(Place.Macros);

    /// <summary>Opens the macro folder to pick or make one macro for all these buttons.</summary>
    public void OpenMacros(IReadOnlyList<string> buttons, string name)
    {
        _many = (_model.ProfileOf(_device), buttons, name);
        Go(Place.Macros);
    }

    /// <summary>Back to the picture. A macro that is open is saved all the time, so nothing is lost.</summary>
    public void Leave()
    {
        if (!IsOpen) return;
        Editor?.Close();
        Go(Place.Picture);
    }

    /// <summary>Opens the macro of the chosen button, or the folder when it has none.</summary>
    public void EditMacro()
    {
        if (InUse is { } m) Edit(m);
        else OpenMacros();
    }

    void Edit(Macro m, Action? closed = null)
    {
        Editor = new MacroEditor(_model, m);
        Editor.Closed += () =>
        {
            closed?.Invoke();
            Editor = null;
            Reload();
            OpenChanged?.Invoke();
        };
        Content = Editor;
        OpenChanged?.Invoke();
    }

    Control ShortcutPage()
    {
        _shortcut = new ShortcutPicker(Action is { Kind: ActionKind.Shortcut } a ? a.Shortcut : null,
            v => Set(v.Count == 0 ? null : new() { Kind = ActionKind.Shortcut, Shortcut = v }));
        return Ui.Column(Ui.Hint("Press the keys of the shortcut together, or add them one by one."), _shortcut);
    }

    public void StopCapture()
    {
        CloseMenu();
        Editor?.StopCapture();
        _shortcut?.Stop();
    }

    /// <summary>Called by the window before any control sees the key.</summary>
    public void OnKey(KeyEventArgs e, bool down)
    {
        if (Editor != null) Editor.OnKey(e, down);
        else _shortcut?.OnKey(e, down);
    }

    /// <summary>Text on keys changed with the keyboard layout.</summary>
    public void Refresh()
    {
        if (Editor != null) Editor.Load();
        else Load();
    }
}
