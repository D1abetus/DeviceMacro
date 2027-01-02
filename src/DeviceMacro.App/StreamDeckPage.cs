using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The Stream Deck's tab: its pages, a picture of the keys, and the look of the chosen one.</summary>
public sealed class StreamDeckPage : DevicePage
{
    readonly ToggleButton _stealth = new() { Content = "Stealth" };
    static readonly (string Name, string Hex)[] Swatches =
    [
        ("Black", DeckLook.FirstColor), ("Navy", "#1E3A5F"), ("Grey", "#4B5563"), ("Red", "#B91C1C"), ("Orange", "#EA580C"), ("Yellow", "#EAB308"),
        ("Green", "#15803D"), ("Cyan", "#0891B2"), ("Blue", "#2563EB"), ("Purple", "#7C3AED"), ("Pink", "#DB2777"), ("White", "#F4F4F5")
    ];
    const int MostUndo = 100, MostShown = 12;
    readonly KeyMenu _menu;

    readonly AppModel _model;
    readonly DeckSession _session;
    readonly WrapPanel _pages = new() { ItemSpacing = 6, LineSpacing = 6 };
    readonly ContentControl _key = new();
    readonly KeyTools _tools;
    readonly Button _deletePage, _addPage, _style;
    readonly SetList _list;

    /// <summary>The color that most of the colored keys on this page have.</summary>
    public override Color? LightNow(double seconds) =>
        _session.Stealth || !View.Model.HasImages ? null : LightGlow.Of(Page.Keys.Values.Select(l => l.Color).Where(c => c != DeckLook.FirstColor));
    readonly Slider _brightness = new() { Minimum = 5, Maximum = 100, Width = 130 };
    readonly Control _brightnessField;

    // Undoing covers what keys do and look like, and pages. It starts again with each profile.
    readonly List<string> _undo = [];
    readonly Stopwatch _sinceEdit = new();
    Profile? _tracked;
    string _last = "";
    bool _merge, _loading;
    List<(string Key, ButtonAction? Action, DeckLook? Look)> _copied = [];

    public ActionPanel Buttons { get; }
    public DeckView View { get; }

    public override string Title => _model.TitleFor(_session.Device, "Stream Deck");
    public override string Support => $"XL: {DeviceScan.Support(true)}. Other sizes: {DeviceScan.Support(false)}";
    public override DeviceIcon Icon { get; } = new StreamDeckIcon();
    public override IDeviceSession Session => _session;

    DeckPlace Place => new(_session.Page, View.Selected);
    List<DeckPlace> Chosen => [.. View.Group.Select(k => new DeckPlace(_session.Page, k))];
    Profile Profile => _model.SettingsOf(_session.Device);
    DeckPage Page => Profile.DeckPages.FirstOrDefault(p => p.Id == _session.Page) ?? Profile.DeckPages[0];
    ButtonAction? ActionOf(DeckPlace p) => Profile.ButtonsOf(DeviceIds.StreamDeck).GetValueOrDefault(p.Id);

    public StreamDeckPage(AppModel model, DeckSession session)
    {
        (_model, _session) = (model, session);
        View = new(model.DeckPainter)
        {
            MinHeight = 340,
            FaceOf = key => key == "window" ? new(Page.Name, "#000000") : session.FaceOf(new(session.Page, key)),
            LightOf = key => session.TouchKeyColor(new(session.Page, key)),
            IsUsed = key => new DeckPlace(session.Page, key) is var p && (ActionOf(p) != null || Profile.DeckLookOf(p) != null)
        };
        View.Show(session.Model);
        var life = View.Life = new ButtonLife(model, session.Device);
        View.IdOf = key => new DeckPlace(session.Page, key).Id;
        Buttons = new ActionPanel(model, session.Device, id => DeckPlace.Parse(id) is { } p ? new(id, p.Name, p.Default) : new(id, id, "Nothing"), Place.Id)
        {
            IsVisible = false,
            // Turning and tapping are over at once.
            CanHold = id => DeckPlace.Parse(id) is not { } p || p.Key[0] != 't' && p.Key[^1] is not ('-' or '+'),
            ShowsText = id => DeckPlace.Parse(id) is { } p && View.CanShow(p.Key),
            Pages = () => [.. Profile.DeckPages.Select(p => (p.Name.Length > 0 ? p.Name : $"Page {p.Id}", p.Id))]
        };

        var rename = new Button { Content = "Rename" };
        rename.Click += (_, _) => Ui.AskName(rename, Page.Name, name => { Page.Name = name; _model.Touch(); ShowPages(); });
        var delete = _deletePage = new Button { Content = "Delete" };
        delete.Click += (_, _) => Ui.Confirm(delete, $"Delete the page \"{Page.Name}\" and what its keys do? Ctrl+Z brings it back.", "Delete page", () =>
        {
            Profile.DeleteDeckPage(Page);
            _model.Touch();
            ShowPages();
            Follow();
        });
        _addPage = Ui.Button("+ Page", AddPage, "Adds a page of keys");
        _brightness.ValueChanged += (_, e) =>
        {
            if (_loading) return;
            _model.Config.SetBrightness(session.Device, (int)e.NewValue);
            _model.Touch();
        };
        _style = Ui.Button("Style", () => StyleChooser.Show(_style!, _model.DeckPainter, Page, Profile.DeckPages.Count > 1, (style, color, all) =>
        {
            foreach (var p in all ? Profile.DeckPages : [Page]) p.UseStyle(style, color);
            _model.Touch();
        }), "Gives every key on the page the same look");
        _brightnessField = Ui.Row(new TextBlock { Text = "Brightness", Foreground = Ui.Muted }, _brightness);
        ToolTip.SetTip(_stealth, "Turns all displays and lights of the Stream Deck off. The keys keep working.");
        _stealth.Click += (_, _) => _session.ToggleStealth();
        var tools = Ui.Row(_addPage, rename, delete, _style, new Border { Width = 12 }, _stealth, _brightnessField);
        tools.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(tools, Dock.Right);
        var top = new DockPanel { Children = { tools, _pages } };

        _tools = new(Copy, Cut, Paste, Clear, Undo, SelectAll) { Margin = new(0, 0, 0, 12) };
        DockPanel.SetDock(_tools, Dock.Top);
        _key.Margin = new(0, 0, 14, 0);
        var side = Ui.Card(new DockPanel { Children = { _tools, new ScrollViewer { Content = _key } } });
        side.Width = 390;
        _list = new(model, life, "this page", "key", id => DeckPlace.Parse(id) is { } p && p.Page == session.Page && View.Has(p.Key) ? new(p.Name, null, p.Cell is var (x, y) ? y * 100 + x : 10_000) : null,
            id => { if (DeckPlace.Parse(id) is { } p) View.Select(p.Key); });
        _ = new HoverCard(model, life, View, id => DeckPlace.Parse(id)?.Name ?? id, () => !Buttons.IsOpen && !Buttons.MenuShows && !_menu!.Shows);
        var body = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 14, Children = { new PicturePanel(View, _list), side } };
        Grid.SetColumn(side, 1);
        var grid = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 10, Children = { top, body } };
        Grid.SetRow(body, 1);
        Content = new Panel { Children = { grid, Buttons } };

        _menu = new(Copy, Cut, Paste, Undo, SelectAll, Clear);
        _menu.KeyPressed += e => OnKey(e, true);
        Buttons.MenuKeyPressed += e => OnKey(e, true);
        View.SelectionChanged += Follow;
        View.Clicked += at => Buttons.ShowMenu(View, at, this);
        View.MenuAsked += at =>
        {
            Buttons.CloseMenu();
            _menu.Show(View, at, View.Group.Any(View.IsUsed), _copied.Count > 0, _undo.Count > 0);
        };
        View.Dropped += (a, b) =>
        {
            Profile.SwapDeckKeys(new(_session.Page, a), new(_session.Page, b));
            _model.Touch();
        };
        View.PictureDropped += (key, file) => SetPicture(new(_session.Page, key), file);
        Buttons.OpenChanged += () =>
        {
            (grid.IsVisible, Buttons.IsVisible) = (!Buttons.IsOpen, Buttons.IsOpen);
            // A key may have opened another page meanwhile.
            if (!Buttons.IsOpen) Follow();
            else LeaveMissingPage();
        };
        _model.Changed += () =>
        {
            Track();
            // The box that the person is typing in must stay.
            if (!_merge) ShowKey();
            View.Update();
        };
        string shown = session.Page;
        session.ViewChanged += () => Dispatcher.UIThread.Post(() =>
        {
            Buttons.CloseMenu();
            // Keys chosen on one page say nothing about another.
            if (shown != session.Page) View.Select(View.Selected);
            shown = session.Page;
            View.Show(_session.Model);
            ShowPages();
            _list.Load();
            Follow();
        });
        session.KeyPressed += p => life.Press(p.Id);
        session.KeyPressed += p => Dispatcher.UIThread.Post(() =>
        {
            // Pressing a real key jumps to it.
            if (IsEffectivelyVisible && !Buttons.IsOpen && p.Page == _session.Page && View.Group.Count == 1 && TopLevel.GetTopLevel(this) is Window { IsActive: true }) View.Select(p.Key);
        });
        // Shows which macros are running.
        AttachedToVisualTree += (_, _) => View.Update();
        SightTimer.For(this, 100, () => { if (View.IsEffectivelyVisible) View.Update(); });
        Reload();
    }

    /// <summary>Everything follows the chosen key and the open page.</summary>
    void Follow()
    {
        Buttons.Pick(Place.Id);
        ShowKey();
        View.Update();
        View.InvalidateVisual();
    }

    /// <summary>The profile can change while a macro is open, and its key may be on a page that the new one lacks.</summary>
    void LeaveMissingPage()
    {
        if (DeckPlace.Parse(Buttons.Button) is { } p && !Profile.DeckPages.Any(x => x.Id == p.Page)) Buttons.Pick(Place.Id, whileOpen: true);
    }

    void ShowPages()
    {
        _pages.Children.Clear();
        foreach (var p in Profile.DeckPages)
        {
            var b = new Button { Content = new TextBlock { Text = p.Name.Length > 0 ? p.Name : $"Page {p.Id}" }, Background = p == Page ? Ui.Chosen : Ui.Line };
            b.Click += (_, _) => _session.GoToPage(p.Id);
            _pages.Children.Add(b);
        }
        _deletePage.IsEnabled = Profile.DeckPages.Count > 1;
        _addPage.IsEnabled = Profile.DeckPages.Count < Profile.MaxDeckPages;
        _style.IsVisible = _stealth.IsVisible = _brightnessField.IsVisible = View.Model.HasImages;
        _loading = true;
        _brightness.Value = _model.Config.BrightnessOf(_session.Device);
        _stealth.IsChecked = _session.Stealth;
        _loading = false;
    }

    void AddPage()
    {
        if (Profile.DeckPages.Count >= Profile.MaxDeckPages) return;
        var page = Profile.AddDeckPage($"Page {Profile.DeckPages.Count + 1}");
        _model.Touch();
        _session.GoToPage(page.Id);
    }

    // --- the chosen key ----------------------------------------------------------------

    void SetLook(DeckPlace p, DeckLook look, bool typing = false) => SetLooks([p], _ => look, typing);

    /// <summary>Changes the look of many keys as one change.</summary>
    void SetLooks(IEnumerable<DeckPlace> places, Func<DeckLook, DeckLook> change, bool typing = false)
    {
        _merge = typing;
        foreach (var p in places) Profile.SetDeckLook(p, change(Profile.DeckLookNow(p)));
        _model.Touch();
        _merge = false;
    }

    void ShowKey()
    {
        if (Buttons.IsOpen) return;
        var place = Place;
        DeckLook Now() => Profile.DeckLookNow(place);
        var look = Now();
        var places = Chosen;
        _tools.Show(places.Any(p => View.IsUsed(p.Key)), _copied.Count > 0, _undo.Count > 0);
        var all = Ui.Column(Ui.Heading(places.Count > 1 ? $"{places.Count} keys" : place.Name));
        // Dials have no color.
        var colored = places.Where(p => View.CanShow(p.Key) || p.Key[0] == 'n').ToList();
        var looks = colored.Select(p => Profile.DeckLookNow(p)).ToList();

        if (places.Count == 1 && View.CanShow(place.Key))
        {
            var label = Ui.Input(look.Label, "What the key does", v => { if (place == Place) SetLook(place, Now() with { Label = v }, typing: true); });
            label.MaxLength = 60;
            all.Children.Add(Ui.Field("Text", label));
        }
        if (colored.Count > 0)
        {
            var swatches = Ui.Wrap([.. Swatches.Select(s =>
            {
                var b = new Button
                {
                    Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(Color.Parse(s.Hex)),
                    BorderBrush = looks.All(l => l.Color.Equals(s.Hex, StringComparison.OrdinalIgnoreCase)) ? Ui.Ink : Ui.Line, BorderThickness = new Thickness(2)
                };
                ToolTip.SetTip(b, s.Name);
                b.Click += (_, _) => SetLooks(colored, l => l with { Color = s.Hex });
                return (Control)b;
            })]);
            var other = Ui.PickColor(looks[0].Color, v => { if (Chosen.SequenceEqual(places)) SetLooks(colored, l => l with { Color = v }, typing: true); });
            ToolTip.SetTip(other, "Any other color");
            swatches.Children.Add(other);
            all.Children.Add(Ui.Field("Color", swatches));
        }
        if (places.Count == 1 && View.CanShow(place.Key))
        {
            all.Children.Add(IconField(place, look, Now));
            var remove = Ui.Button("Remove", () => SetLook(place, Now() with { Image = null }));
            remove.IsVisible = look.Image != null;
            all.Children.Add(Ui.Field("Picture", Ui.Row(Ui.Button("Choose a picture", () => _ = ChoosePicture(place), "Or drop a picture or a GIF on the key"), remove)));
            if (ActionOf(place) is { } follows && _model.Config.StateOf(follows) is { } state) all.Children.Add(StateField(place, look, Now, state));
        }

        if (places.Count > 1)
        {
            var uses = places.Select(p => MacroText.Describe(_model.Config, _session.Device, p.Id, p.Default)).Distinct().ToList();
            all.Children.Add(Ui.Field("When used", new TextBlock { Text = uses.Count == 1 ? uses[0] : "Different on each", TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold }));
            all.Children.Add(Ui.Button("Macro", () => Buttons.OpenMacros([.. places.Select(p => p.Id)], $"{places.Count} keys"), "Opens the macro folder, where one macro is chosen or made for all chosen keys"));
            all.Children.Add(Ui.Hint("A color changes on all chosen keys, and their macros, pictures and texts stay. Macro gives them all the same macro. The buttons at the top are for all chosen keys, also with the right mouse button. Click one key to choose only it."));
            _key.Content = all;
            return;
        }

        all.Children.Add(Ui.Field("When used", new TextBlock
        {
            Text = MacroText.Describe(_model.Config, _session.Device, place.Id, place.Default), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold
        }));
        if (ActionOf(place) is { Kind: ActionKind.ClaudeUse or ActionKind.ClaudeAnswer } asks) all.Children.Add(ClaudeField(asks));
        if (ActionOf(place) is { Tool: { } id } tool)
        {
            void Take(int seconds)
            {
                if (place != Place || ActionOf(place)?.Tool != id) return;
                _merge = true;
                Profile.ButtonsOf(DeviceIds.StreamDeck)[place.Id] = new() { Kind = ActionKind.Timer, Tool = id, Seconds = Math.Clamp(seconds, 1, DeckTool.MostSeconds) };
                _model.Touch();
                _merge = false;
                _session.StartToolOver(id);
            }
            int Time() => ActionOf(place)?.Seconds ?? DeckTool.FirstSeconds;
            if (tool.Kind == ActionKind.Timer)
                all.Children.Add(Ui.Field("Minutes and seconds", Ui.Row(Ui.Number(Time() / 60, 0, 5999, 1, v => Take(v * 60 + Time() % 60)), Ui.Number(Time() % 60, 0, 59, 5, v => Take(Time() / 60 * 60 + v)))));
            all.Children.Add(Ui.Button("Reset", () => _session.StartToolOver(id), "Puts it back to its start, like holding the key down"));
            all.Children.Add(Ui.Hint(tool.Kind == ActionKind.Counter ? "Each press adds one. Hold the key down to go back to 0."
                : tool.Kind == ActionKind.Stopwatch ? "A press starts and stops it. Hold the key down to go back to 0."
                : "A press starts and stops it. When the time is up, the key blinks and Windows plays a sound. Hold the key down to start over."));
        }
        if (ActionOf(place) is { Kind: ActionKind.Macro } a && _model.Config.FindMacro(a.MacroId) is { } macro)
        {
            var does = new StackPanel { Spacing = 3 };
            foreach (var (i, s) in macro.AllSteps.Take(MostShown).Index())
                does.Children.Add(new TextBlock { Text = $"{i + 1}   {MacroText.Describe(s)}", FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
            if (!macro.AllSteps.Any()) does.Children.Add(Ui.Hint("The macro has no steps yet."));
            else if (macro.AllSteps.Count() > MostShown) does.Children.Add(Ui.Hint($"and {macro.AllSteps.Count() - MostShown} more"));
            all.Children.Add(new Border { Background = Ui.Line, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8), Child = does });
        }
        all.Children.Add(Ui.Button("Macro", Buttons.OpenMacros, "Opens the macro folder, where a macro is chosen or made for this key"));
        all.Children.Add(Ui.Hint("Click a key to choose what it does. The right mouse button copies, cuts, pastes and clears. Drag a key onto another to swap them, or drop a picture or a GIF on it. To choose many keys, draw a box over them from beside the keys or from an empty key, or hold Ctrl or Shift. A key has a white edge while its macro runs."
            + (View.Model.Dials > 0 ? " On a dial, the arrows are for turning and the middle for pressing." : "")));
        _key.Content = all;
    }

    /// <summary>The icon of a key: the ones that fit what it does, the whole library, and its color and size.</summary>
    Control IconField(DeckPlace place, DeckLook look, Func<DeckLook> now)
    {
        void Put(string? icon) => SetLook(place, now() with { Icon = icon, Image = icon == null ? now().Image : null });
        // The ones on the key do not need to be offered again.
        var ideas = look.Icon != null || look.Image != null ? [] : IconIdeas.For(_model.Config, ActionOf(place));
        var row = Ui.Wrap([.. ideas.Take(5).Select(i => (Control)IconPicture.Choice(i, () => Put(i.Name), 22))]);
        if (DeckIcons.Find(look.Icon) is { } chosen) row.Children.Add(new IconPicture(chosen, 30) { Margin = new(0, 0, 6, 0) });
        Button pick = null!;
        pick = Ui.Button(look.Icon == null ? "All icons" : "Change", async () =>
        {
            var w = new IconWindow(now().Icon);
            if (await w.Open(pick) && place == Place) Put(w.Chosen);
        }, $"{DeckIcons.All.Count} ready icons with search");
        row.Children.Add(pick);
        if (look.Icon != null) row.Children.Add(Ui.Button("Remove", () => Put(null)));
        var all = Ui.Column(Ui.Field(ideas.Count > 0 ? "Icon, these fit what the key does" : "Icon", row));
        if (look.Icon == null) return all;
        var usual = Ui.Button("Usual", () => SetLook(place, now() with { IconColor = null }), "A color that is seen well on the key");
        usual.IsVisible = look.IconColor != null;
        var size = new Slider { Minimum = DeckLook.LeastIconSize, Maximum = DeckLook.MostIconSize, Value = look.IconSize, Width = 130 };
        AutomationProperties.SetName(size, "Size of the icon");
        size.ValueChanged += (_, e) => { if (place == Place) SetLook(place, now() with { IconSize = (int)e.NewValue }, typing: true); };
        var more = Ui.Row(Ui.Field("Icon's color", Ui.Row(Ui.PickColor(look.IconColor ?? "#FFFFFF", v => { if (place == Place) SetLook(place, now() with { IconColor = v }, typing: true); }), usual)), Ui.Field("Size", size));
        more.Spacing = 16;
        all.Children.Add(more);
        return all;
    }

    /// <summary>Connects Claude Code to this app, after telling what is changed.</summary>
    Control ClaudeField(ButtonAction a)
    {
        var setup = _model.ClaudeSetup;
        bool on = setup.IsConnected;
        void Try(Action act)
        {
            try { act(); }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { _model.Say(e.Message); }
            ShowKey();
        }
        Button button = null!;
        button = on
            ? Ui.Button("Disconnect", () => Ui.Confirm(button, "Takes out of the settings of Claude Code what DeviceMacro added there. Everything else in them stays.", "Disconnect", () => Try(setup.Disconnect)))
            : Ui.Button("Connect Claude Code", () => Ui.Confirm(button, $"Adds two lines to your own settings of Claude Code ({ClaudeSettings.UsualFile}): one tells DeviceMacro when Claude Code asks for a permission, and the other how much is used. "
                + "The file is copied first, and Disconnect takes the lines out again. They work only on this computer, and DeviceMacro sends nothing to the internet.", "Connect", () => Try(() =>
            {
                _model.Say(setup.Connect() ? "Claude Code is connected. Start it again, or open a new session, so that it reads its settings."
                    : "Claude Code is connected for permissions. Its use can't be shown, because you have a status line of your own in its settings.");
            })));
        var state = new TextBlock { Text = on ? "Connected" : "Not connected", Foreground = on ? Ui.Good : Ui.Muted, VerticalAlignment = VerticalAlignment.Center };
        string about = a.Kind == ActionKind.ClaudeAnswer
            ? "The key lights up when Claude Code asks for a permission, and a press answers it. While no key for answers is on any Stream Deck that is connected, or nobody presses in time, Claude Code asks in its own window as usual."
            : "Shows how much of the limit is used, and lights up when it is nearly full. Claude Code tells the number while you use it, and only on a plan that has limits.";
        return Ui.Frame("Claude Code", Ui.Panel, Ui.Row(button, state), Ui.Hint(about));
    }

    /// <summary>The look while something in OBS or Discord is on.</summary>
    Control StateField(DeckPlace place, DeckLook look, Func<DeckLook> now, DeckWatch state)
    {
        var follow = new CheckBox { Content = "Change the look by the state", IsChecked = !look.Still };
        ToolTip.SetTip(follow, $"{(state.Obs != null ? "OBS" : "Discord")} tells the state while it is open and connected. Nothing of it goes to the internet.");
        follow.IsCheckedChanged += (_, _) => SetLook(place, now() with { Still = follow.IsChecked != true });
        if (look.Still) return follow;
        Button pick = null!;
        pick = Ui.Button(look.OnIcon == null ? "Choose an icon" : "Change", async () =>
        {
            var w = new IconWindow(now().OnIcon);
            if (await w.Open(pick) && place == Place) SetLook(place, now() with { OnIcon = w.Chosen, OnImage = null });
        });
        var icon = Ui.Row(pick);
        if (DeckIcons.Find(look.OnIcon) is { } own) icon.Children.Insert(0, new IconPicture(own, 26));
        icon.Children.Add(Ui.Button(look.OnImage == null ? "Picture" : "Other picture", () => _ = ChoosePicture(place, whenOn: true)));
        if (look.OnIcon != null || look.OnImage != null) icon.Children.Add(Ui.Button("Remove", () => SetLook(place, now() with { OnIcon = null, OnImage = null })));
        var color = Ui.PickColor(look.OnColor, v => { if (place == Place) SetLook(place, now() with { OnColor = v }, typing: true); });
        return Ui.Frame($"When {state.LitWhen}", Ui.Panel, follow, Ui.Field("Color", color), Ui.Field("Icon or picture", icon),
            Ui.Hint(look.OnIcon == null && look.OnImage == null ? "Without one of its own, the key's icon is crossed over when it can be." : "It takes the place of the key's own icon or picture."));
    }

    async Task ChoosePicture(DeckPlace place, bool whenOn = false)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose a picture", FileTypeFilter = [new("Pictures") { Patterns = DeckPainter.Types }] });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) SetPicture(place, path, whenOn);
    }

    public void SetPicture(DeckPlace place, string file, bool whenOn = false)
    {
        string? name = null;
        try { name = DeckPainter.Keep(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write($"Picture not kept: {e.Message}"); }
        if (name == null) _model.Say($"The picture {Path.GetFileName(file)} can't be read.");
        else SetLook(place, whenOn ? Profile.DeckLookNow(place) with { OnImage = name, OnIcon = null } : Profile.DeckLookNow(place) with { Image = name });
    }

    void Copy()
    {
        _copied = [.. Chosen.Select(p => (p.Key, ActionOf(p), Profile.DeckLookOf(p)))];
        ShowKey();
    }

    void Put(DeckPlace place, ButtonAction? action, DeckLook? look)
    {
        var buttons = Profile.ButtonsOf(DeviceIds.StreamDeck);
        // Actions are replaced and never changed, so two keys can hold the same one. A macro deleted meanwhile leaves nothing to do.
        if ((action = action?.Without(_model.IsGone)) == null) buttons.Remove(place.Id);
        // A copy of a counter counts by itself, and one that was cut goes on.
        else buttons[place.Id] = action.Tool != null && buttons.Any(b => b.Key != place.Id && b.Value.Tool == action.Tool)
            ? new() { Kind = action.Kind, Tool = Macro.NewId(), Seconds = action.Seconds } : action;
        Profile.SetDeckLook(place, look);
    }

    /// <summary>Puts what was copied on the chosen keys, as one change. See <see cref="KeyCopy"/>.</summary>
    void Paste()
    {
        if (_copied.Count == 0) return;
        int left = 0;
        foreach (var (to, i) in KeyCopy.Places([.. _copied.Select(c => c.Key)], View.Group))
        {
            if (View.Has(to)) Put(new(_session.Page, to), _copied[i].Action, _copied[i].Look);
            else left++;
        }
        _model.Touch();
        Buttons.Reload();
        if (left > 0) _model.Say($"{AppModel.Count(left, "key")} did not fit, because the edge came before.");
    }

    /// <summary>Takes away what the chosen keys do and how they look, as one change. Macros stay in their folder.</summary>
    void Clear()
    {
        foreach (var p in Chosen) Put(p, null, null);
        _model.Touch();
        Buttons.Reload();
    }

    void Cut()
    {
        Copy();
        Clear();
    }

    /// <summary>Remembers how the keys were before each change. Changes that quickly follow each other while typing count as one.</summary>
    void Track()
    {
        string now = Profile.SaveDeck();
        if (Profile != _tracked)
        {
            (_tracked, _last) = (Profile, now);
            _undo.Clear();
        }
        if (now == _last) return;
        if (!(_merge && _sinceEdit.IsRunning && _sinceEdit.ElapsedMilliseconds < 1500)) _undo.Add(_last);
        if (_undo.Count > MostUndo) _undo.RemoveAt(0);
        if (_merge) _sinceEdit.Restart();
        else _sinceEdit.Reset();
        _last = now;
    }

    void SelectAll() => View.SelectMany(View.Keys);

    void Undo()
    {
        if (_undo.Count == 0) return;
        _last = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Profile.RestoreDeck(_last);
        // A macro deleted meanwhile can't come back.
        var buttons = Profile.ButtonsOf(DeviceIds.StreamDeck);
        _model.DropGone(buttons);
        _last = Profile.SaveDeck();
        _model.Touch();
        Reload();
    }

    // --- the window --------------------------------------------------------------------

    public override void Reload()
    {
        Track();
        ShowPages();
        Buttons.Pick(Place.Id);
        LeaveMissingPage();
        Buttons.Reload();
        ShowKey();
        View.Update();
    }

    public override void Refresh()
    {
        Buttons.Refresh();
        ShowKey();
        View.Update();
    }

    public override void OnKey(KeyEventArgs e, bool down)
    {
        Buttons.OnKey(e, down);
        if (!down || e.Handled || Buttons.IsOpen || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox) return;
        if (_menu.For(e) is not { } act) return;
        Buttons.CloseMenu();
        _menu.Close();
        act();
        e.Handled = true;
    }

    public override void GoTo(string id)
    {
        if (DeckPlace.Parse(id) is not { } p || !Profile.DeckPages.Any(x => x.Id == p.Page)) return;
        Buttons.Leave();
        _session.GoToPage(p.Page);
        View.Select(p.Key);
    }

    public override void StopCapture()
    {
        _menu.Close();
        Buttons.StopCapture();
    }
}
