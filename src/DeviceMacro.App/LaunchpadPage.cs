using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The Launchpad's tab: its pages, a picture of the pads, and the look of the chosen pad.</summary>
public sealed class LaunchpadPage : DevicePage
{
    static readonly (string Name, string Hex)[] Swatches =
    [
        ("Red", "#EF4444"), ("Orange", "#F97316"), ("Yellow", "#EAB308"), ("Green", "#22C55E"), ("Cyan", "#06B6D4"),
        ("Blue", "#2563EB"), ("Purple", "#8B5CF6"), ("Pink", "#EC4899"), ("White", "#D4D4D8")
    ];
    const int MostUndo = 100, MostShown = 12;
    readonly KeyMenu _menu;

    readonly AppModel _model;
    readonly LaunchpadSession _session;
    readonly WrapPanel _pages = new() { ItemSpacing = 6, LineSpacing = 6 };
    readonly ContentControl _pad = new();
    readonly ToggleButton _stealth = new() { Content = "Stealth" };
    readonly Border _offer;
    readonly Grid _pads;
    /// <summary>The settings, which cover the pads while they are open.</summary>
    readonly ContentControl _settings = new() { IsVisible = false };
    /// <summary>Light shows are drawn in it, and it covers the pads too.</summary>
    readonly ShowEditor _shows;
    readonly KeyTools _tools;

    // Undoing covers what pads do and look like, and pages. It starts again with each profile.
    readonly List<string> _undo = [];
    readonly Stopwatch _sinceEdit = new();
    Profile? _tracked;
    string _last = "";
    bool _merge;
    List<(string Key, ButtonAction? Action, PadLook? Look)> _copied = [];

    public ActionPanel Buttons { get; }
    public LaunchpadView View { get; } = new();

    public override string Title => _model.TitleFor(_session.Device, "Launchpad");
    public override string Support => $"Mini MK3: {DeviceScan.Support(true)}. Other models: {DeviceScan.Support(false)}";
    public override DeviceIcon Icon { get; } = new LaunchpadIcon();
    public override IDeviceSession Session => _session;
    /// <summary>The macro section covers the pads.</summary>
    bool IsOpen => Buttons.IsOpen;
    bool SettingsOpen => _settings.IsVisible;
    bool ShowsOpen => _shows.IsVisible;

    PadPlace Pad => new(_session.Page, View.Selected.X, View.Selected.Y);
    Profile Profile => _model.SettingsOf(_session.Device);
    PadPage Page => Profile.PadPages.FirstOrDefault(p => p.Id == _session.Page) ?? Profile.PadPages[0];

    public LaunchpadPage(AppModel model, LaunchpadSession session)
    {
        (_model, _session) = (model, session);
        View.FaceOf = FaceOf;
        View.MinHeight = 340;
        var life = View.Life = new ButtonLife(model, session.Device);
        View.IdOf = (x, y) => new PadPlace(session.Page, x, y).Id;
        Buttons = new ActionPanel(model, session.Device, id => new(id, PadPlace.Parse(id)!.Value.Name, "Nothing"), Pad.Id)
        {
            IsVisible = false,
            // Older models and the Pro ones have no memory that can be written.
            SendsMidi = id => PadPlace.Parse(id) is { IsRound: false } && session.Model is not { MemorySlots.Count: 0 }
        };

        var rename = new Button { Content = "Rename" };
        rename.Click += (_, _) => Ui.AskName(rename, Page.Name, name => { Page.Name = name; _model.Touch(); ShowPages(); });
        var delete = new Button { Content = "Delete" };
        delete.Click += (_, _) => ConfirmDelete(delete);
        _deletePage = delete;
        _addPage = Ui.Button("+ Page", AddPage, "Adds a page of pads");
        ToolTip.SetTip(_stealth, "Turns all lights of the Launchpad off. The pads keep working.");
        _stealth.Click += (_, _) => _session.ToggleStealth();
        _shows = new(model, session, CloseShows) { IsVisible = false };
        Button lights = null!;
        lights = Ui.Button("Lights", () => ShowLights(lights), "Brightness, bars of the music, and the same lights on all devices");
        var shows = Ui.Button("Light shows", OpenShows, "Small films for the pads, drawn image by image and played from a pad or a macro");
        var settings = Ui.Button("Launchpad settings", OpenSettings, "Audio input and outputs, export and import");
        _save = Ui.Button("Save to Launchpad", () => _ = SaveToMemory(), "Saves the keys, shortcuts and MIDI of this page in the Launchpad itself");
        var tools = Ui.Row(_addPage, rename, delete, new Border { Width = 12 }, _stealth, lights, shows, settings, _save);
        tools.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(tools, Dock.Right);
        var top = new DockPanel { Children = { tools, _pages } };

        var bring = Ui.Button("Bring them in", () => { if (AppModel.OldPads is { } file) _model.ImportPads(file); });
        bring.Classes.Add("accent");
        DockPanel.SetDock(bring, Dock.Right);
        _offer = Ui.Card(new DockPanel { Children = { bring, new TextBlock
        {
            Text = "Your pads from Launchpad Macro were found on this computer. Bringing them in leaves that app as it is.",
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
        } } });
        _offer.Padding = new Thickness(12, 8);

        _list = new(model, life, "this page", "pad", id => PadPlace.Parse(id) is { } p && p.Page == session.Page ? new(p.Name, null, p.Y * PadPlace.Size + p.X) : null,
            id => { if (PadPlace.Parse(id) is { } p) View.Select(p.X, p.Y); }, legend: false) { MaxHeight = 210 };
        _ = new HoverCard(model, life, View, id => PadPlace.Parse(id)?.Name ?? id, () => !IsOpen && !Buttons.MenuShows && !_menu!.Shows);
        Grid.SetRow(_list, 1);
        _tools = new(Copy, Cut, Paste, Clear, Undo, SelectAll) { Margin = new(0, 0, 0, 12) };
        DockPanel.SetDock(_tools, Dock.Top);
        // Room for the scroll bar.
        _pad.Margin = new(0, 0, 14, 0);
        var pad = new DockPanel { Children = { _tools, new ScrollViewer { Content = _pad } } };
        var side = new Grid { Width = 380, RowDefinitions = new("*,Auto"), RowSpacing = 12, Children = { Ui.Card(pad), _list } };
        var body = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 14, Children = { View, side } };
        Grid.SetColumn(side, 1);
        var grid = _pads = new Grid { RowDefinitions = new("Auto,Auto,*"), RowSpacing = 10, Children = { _offer, top, body } };
        Grid.SetRow(top, 1);
        Grid.SetRow(body, 2);
        Content = new Panel { Children = { grid, Buttons, _settings, _shows } };
        model.SoundsChanged += from => { if (from != this && SettingsOpen) _ = FindSounds(); };

        model.MemoryBusyChanged += () => Dispatcher.UIThread.Post(ShowSave);
        session.StatusChanged += _ => Dispatcher.UIThread.Post(ShowSave);
        _menu = new(Copy, Cut, Paste, Undo, SelectAll, Clear);
        _menu.KeyPressed += e => OnKey(e, true);
        Buttons.MenuKeyPressed += e => OnKey(e, true);
        View.SelectionChanged += Follow;
        // One click is enough to go on to another pad or to its colors.
        View.Clicked += at => Buttons.ShowMenu(View, at, this);
        View.MenuAsked += at =>
        {
            Buttons.CloseMenu();
            _menu.Show(View, at, Chosen.Any(p => ActionOf(p) != null || Profile.LookOf(p) != null), _copied.Count > 0, _undo.Count > 0);
        };
        View.Dropped += (a, b) =>
        {
            Profile.SwapPads(new(_session.Page, a.X, a.Y), new(_session.Page, b.X, b.Y));
            _model.Touch();
        };
        View.SoundsDropped += (at, files, below) => DropSounds(new(_session.Page, at.X, at.Y), files, below);
        Buttons.OpenChanged += () =>
        {
            (_pads.IsVisible, Buttons.IsVisible) = (!IsOpen && !ShowsOpen && !SettingsOpen, IsOpen);
            // A pad may have opened another page meanwhile.
            if (!IsOpen) Follow();
            else LeaveMissingPage();
        };
        _model.Changed += () =>
        {
            Track();
            ShowOffer();
            // The boxes that the person is typing in must stay.
            if (!_merge) ShowPad();
        };
        string shown = session.Page;
        session.ViewChanged += () => Dispatcher.UIThread.Post(() =>
        {
            Buttons.CloseMenu();
            // Pads chosen on one page say nothing about another.
            if (shown != session.Page) View.Select(View.Selected.X, View.Selected.Y);
            shown = session.Page;
            ShowPages();
            _list.Load();
            Follow();
        });
        session.PadPressed += p => life.Press(p.Id);
        session.PadPressed += p => Dispatcher.UIThread.Post(() =>
        {
            // Pressing a real pad jumps to it.
            if (IsEffectivelyVisible && !IsOpen && p.Page == _session.Page && View.Group.Count == 1 && TopLevel.GetTopLevel(this) is Window { IsActive: true }) View.Select(p.X, p.Y);
        });
        AttachedToVisualTree += (_, _) => View.Update();
        SightTimer.For(this, 1000 / PadLights.FramesPerSecond, () => { if (View.IsEffectivelyVisible) View.Update(); });
        Reload();
    }

    readonly Button _deletePage, _addPage, _save;
    readonly SetList _list;

    /// <summary>The color that most of the lit pads on this page have.</summary>
    public override Color? LightNow(double seconds) =>
        _session.Stealth ? null : LightGlow.Of(Page.Pads.Values.Where(l => l.Effect != PadEffect.Off).Select(l => l.Color));

    void ShowSave()
    {
        _save.IsVisible = _session.Model is not { MemorySlots.Count: 0 };
        _save.IsEnabled = _session.Status.Connected && !_model.PadsBusy;
        _save.Content = _model.PadsBusy ? "Saving" : "Save to Launchpad";
    }

    async Task SaveToMemory()
    {
        if (_session.Model is not { MemorySlots.Count: > 0 } launchpad || _model.PadsBusy) return;
        Buttons.CloseMenu();
        var (page, buttons) = (Page, Profile.ButtonsOf(DeviceIds.Launchpad));
        var window = new SavePadsWindow(_model, launchpad, page, buttons, AppModel.BackupsOf(_session));
        if (!await window.Open(this)) return;
        int slot = _model.Config.PadSlot;
        var save = window.PutBack ? null : PadMode.Build(launchpad, page, buttons, _model.Config.PadPressed);
        if (await _model.UseLaunchpadMemory(_session, slot, save)) return;
        if (await new NoCopyWindow(launchpad.MemorySlots[slot]).Open(this)) await _model.UseLaunchpadMemory(_session, slot, save, withoutCopy: true);
    }

    PadFace FaceOf(int x, int y)
    {
        var p = new PadPlace(_session.Page, x, y);
        var look = Profile.LookOf(p);
        var action = Profile.Buttons.GetValueOrDefault(DeviceIds.Launchpad)?.GetValueOrDefault(p.Id);
        string text = look?.Label is { Length: > 0 } label ? label
            : action == null ? "" : MacroText.Describe(_model.Config, _session.Device, p.Id, "");
        return new(text, _session.ColorOf(p), action != null && action.Kind != ActionKind.Disabled, action != null || look != null);
    }

    /// <summary>Everything follows the chosen pad and the open page.</summary>
    void Follow()
    {
        Buttons.Pick(Pad.Id);
        ShowPad();
        View.Update();
    }

    /// <summary>The profile can change while the macro section is open, and its pad may be on a page that the new one lacks.</summary>
    void LeaveMissingPage()
    {
        if (PadPlace.Parse(Buttons.Button) is { } p && !Profile.PadPages.Any(x => x.Id == p.Page)) Buttons.Pick(Pad.Id, whileOpen: true);
    }

    void ShowPages()
    {
        _pages.Children.Clear();
        foreach (var p in Profile.PadPages)
        {
            var b = new Button { Content = new TextBlock { Text = p.Name.Length > 0 ? p.Name : $"Page {p.Id}" }, Background = p == Page ? Ui.Chosen : Ui.Line };
            b.Click += (_, _) => _session.GoToPage(p.Id);
            _pages.Children.Add(b);
        }
        _deletePage.IsEnabled = Profile.PadPages.Count > 1;
        _addPage.IsEnabled = Profile.PadPages.Count < Profile.MaxPadPages;
        _stealth.IsChecked = _session.Stealth;
        ShowSave();
    }

    void AddPage()
    {
        if (Profile.PadPages.Count >= Profile.MaxPadPages) return;
        var page = Profile.AddPadPage($"Page {Profile.PadPages.Count + 1}");
        _model.Touch();
        _session.GoToPage(page.Id);
    }

    void ConfirmDelete(Button from)
    {
        var page = Page;
        var fly = new Flyout();
        var yes = Ui.Button("Delete page", () =>
        {
            fly.Hide();
            Profile.DeletePadPage(page);
            _model.Touch();
            ShowPages();
            Follow();
        });
        var text = Ui.Hint($"Delete the page \"{page.Name}\" and what its pads do? Ctrl+Z brings it back.");
        text.MaxWidth = 320;
        fly.Content = Ui.Column(text, yes);
        fly.ShowAt(from);
    }

    void ShowOffer() => _offer.IsVisible = AppModel.OldPads != null && !_model.Config.Profiles.Any(p => p.HasPads);

    // --- the chosen pad ----------------------------------------------------------------

    List<PadPlace> Chosen => [.. View.Group.Select(p => new PadPlace(_session.Page, p.X, p.Y))];

    /// <summary>Changes the look of all chosen pads as one change. What they do stays.</summary>
    void SetLook(Func<PadLook, PadLook> change, bool typing = false)
    {
        _merge = typing;
        foreach (var p in Chosen) Profile.SetLook(p, change(Profile.LookOf(p) ?? new PadLook()));
        _model.Touch();
        _merge = false;
        View.Update();
    }

    void ShowPad()
    {
        if (IsOpen) return;
        var pad = Pad;
        var look = Profile.LookOf(pad) ?? new PadLook();
        var pads = Chosen;
        var looks = pads.Select(p => Profile.LookOf(p) ?? new PadLook()).ToList();
        // Choosing a color also turns the light on.
        Func<PadLook, PadLook> Lit(string hex) => l => l with { Color = hex, Effect = l.Effect == PadEffect.Off ? PadEffect.Steady : l.Effect };

        var label = Ui.Input(look.Label, "Text on the pad (optional)", v => { if (Chosen is [var p] && p == pad) SetLook(l => l with { Label = v }, typing: true); });
        label.MaxLength = 40;

        var swatches = Ui.Wrap([.. Swatches.Select(s =>
        {
            bool chosen = looks.All(l => l.Effect != PadEffect.Off && l.Color.Equals(s.Hex, StringComparison.OrdinalIgnoreCase));
            var b = new Button
            {
                Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(Color.Parse(s.Hex)),
                BorderBrush = chosen ? Ui.Ink : Brushes.Transparent, BorderThickness = new Thickness(2)
            };
            ToolTip.SetTip(b, s.Name);
            b.Click += (_, _) => SetLook(Lit(s.Hex));
            return (Control)b;
        })]);
        var own = Ui.PickColor(look.Color, v => { if (Chosen.SequenceEqual(pads)) SetLook(Lit(v), typing: true); });
        ToolTip.SetTip(own, "Any other color");
        swatches.Children.Add(own);
        // Nothing is shown as chosen while the pads differ.
        var effect = Ui.Choice(MacroText.PadEffects.Select(e => (e.Name, (PadEffect?)e.Value)), looks.All(l => l.Effect == look.Effect) ? look.Effect : null, v => SetLook(l => l with { Effect = v!.Value }));
        effect.PlaceholderText = "Different";
        ToolTip.SetTip(effect, "When you press the pad, Ripple sends a ring of light from it, and the Lines effects send lines of light. With the ones that end in Off, the pad itself stays dark.");

        Control[] light =
        [
            Ui.Field("Color", swatches),
            Ui.Field("Light", effect)
        ];
        _tools.Show(pads.Any(p => ActionOf(p) != null || Profile.LookOf(p) != null), _copied.Count > 0, _undo.Count > 0);
        if (pads.Count > 1)
        {
            var all = pads.Select(p => MacroText.Describe(_model.Config, _session.Device, p.Id, "Nothing")).Distinct().ToList();
            _pad.Content = Ui.Column([Ui.Heading($"{pads.Count} pads"), .. light,
                Ui.Field("When pressed", new TextBlock { Text = all.Count == 1 ? all[0] : "Different on each", TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold }),
                Ui.Button("Macro", () => Buttons.OpenMacros([.. pads.Select(p => p.Id)], $"{pads.Count} pads"), "Opens the macro folder, where one macro is chosen or made for all chosen pads"),
                Ui.Hint("A color or light changes on all chosen pads, and their macros, sounds and labels stay. Macro gives them all the same macro. Copy, Cut and Clear are for all chosen pads, also with the right mouse button, and Undo brings them back. Click one pad to choose only it.")]);
            return;
        }

        var action = ActionOf(pad);
        var macro = _model.Config.FindMacro(action is { Kind: ActionKind.Macro } a ? a.MacroId : null);
        var does = new StackPanel { Spacing = 3 };
        if (macro != null)
            foreach (var (i, s) in macro.AllSteps.Take(MostShown).Index())
                does.Children.Add(new TextBlock { Text = $"{i + 1}   {MacroText.Describe(s)}", FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
        if (action != null && PadMode.Problem(pad, action) == null && _session.Model is not { MemorySlots.Count: 0 }) does.Children.Add(Ui.Hint("Can be saved in the Launchpad's memory."));
        else if (macro == null) does.Children.Add(Ui.Hint("No macro on this pad."));
        else if (!macro.AllSteps.Any()) does.Children.Add(Ui.Hint("The macro has no steps yet."));
        else if (macro.AllSteps.Count() > MostShown) does.Children.Add(Ui.Hint($"and {macro.AllSteps.Count() - MostShown} more"));

        _pad.Content = Ui.Column([
            Ui.Heading(pad.Name),
            Ui.Field("Label", label),
            .. light,
            Ui.Field("When pressed", new TextBlock { Text = MacroText.Describe(_model.Config, _session.Device, pad.Id, "Nothing"), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold }),
            new Border { Background = Ui.Line, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8), Child = does },
            Ui.Button("Macro", Buttons.OpenMacros, "Opens the macro folder, where a macro is chosen or made for this pad"),
            Ui.Hint("Click a pad to choose what it does. The right mouse button copies, cuts, pastes and clears. Drag a pad onto another to swap them, or drop a sound file on a pad. To color many pads at once, draw a box over them from beside the pads or from a grey pad, or hold Ctrl or Shift. Pads turn white while their macro runs. Grey pads do nothing.")]);
    }

    void Copy()
    {
        _copied = [.. Chosen.Select(p => (p.Key, ActionOf(p), Profile.LookOf(p)))];
        ShowPad();
    }

    /// <summary>Puts what was copied on the chosen pads, as one change. See <see cref="KeyCopy"/>.</summary>
    void Paste()
    {
        if (_copied.Count == 0) return;
        var buttons = Profile.ButtonsOf(DeviceIds.Launchpad);
        int left = 0;
        foreach (var (to, i) in KeyCopy.Places([.. _copied.Select(c => c.Key)], [.. Chosen.Select(p => p.Key)]))
        {
            if (PadPlace.ParseKey(to) is not var (x, y) || !PadPlace.Exists(x, y))
            {
                left++;
                continue;
            }
            var pad = new PadPlace(_session.Page, x, y);
            var (_, action, look) = _copied[i];
            // Actions are replaced and never changed, so two pads can hold the same one. A macro deleted meanwhile leaves nothing to do.
            if (action?.Without(_model.IsGone) is { } real) buttons[pad.Id] = real;
            else buttons.Remove(pad.Id);
            Profile.SetLook(pad, look);
        }
        _model.Touch();
        Buttons.Reload();
        View.Update();
        if (left > 0) _model.Say($"{AppModel.Count(left, "pad")} did not fit, because the edge came before.");
    }

    /// <summary>Takes away what the chosen pads do and how they look, as one change. Macros stay in their folder.</summary>
    void Clear()
    {
        var buttons = Profile.ButtonsOf(DeviceIds.Launchpad);
        foreach (var p in Chosen)
        {
            buttons.Remove(p.Id);
            Profile.SetLook(p, null);
        }
        _model.Touch();
        Buttons.Reload();
        View.Update();
    }

    void Cut()
    {
        Copy();
        Clear();
    }

    /// <summary>Remembers how the pads were before each change. Changes that quickly follow each other while typing count as one.</summary>
    void Track()
    {
        string now = Profile.SavePads();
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

    void SelectAll() => View.SelectMany(PadPlace.All);

    void Undo()
    {
        if (_undo.Count == 0) return;
        _last = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Profile.RestorePads(_last);
        // A macro deleted meanwhile can't come back.
        var buttons = Profile.ButtonsOf(DeviceIds.Launchpad);
        _model.DropGone(buttons);
        _last = Profile.SavePads();
        _model.Touch();
        Reload();
    }

    // --- sounds dropped on pads --------------------------------------------------------

    /// <summary>A pad that does something already is only changed after a choice. More files go to the next pads that do nothing.</summary>
    void DropSounds(PadPlace pad, IReadOnlyList<string> files, Point below)
    {
        Buttons.CloseMenu();
        if (ActionOf(pad) is not { } old)
        {
            SetSounds(pad, files);
            return;
        }
        var menu = new MenuFlyout { Placement = PlacementMode.AnchorAndGravity, PlacementAnchor = PopupAnchor.TopLeft, PlacementGravity = PopupGravity.BottomRight };
        void Item(string text, Action? pick)
        {
            // A plain text block, because a menu header would swallow underscores.
            var item = new MenuItem { Header = new TextBlock { Text = text, MaxWidth = 360, TextTrimming = TextTrimming.CharacterEllipsis } };
            if (pick != null) item.Click += (_, _) => pick();
            menu.Items.Add(item);
        }
        string now = MacroText.Describe(_model.Config, _session.Device, pad.Id, "Nothing");
        Item($"Replace \"{now}\" with the sound", () => SetSounds(pad, files));
        if (old.Kind == ActionKind.Macro && _model.Config.FindMacro(old.MacroId) is { } m)
            Item($"Add the sound to the end of the macro \"{m.Name}\"", () =>
            {
                m.Steps.AddRange(files.Select(SoundStep));
                _model.Touch();
            });
        Item("Cancel", null);
        (menu.HorizontalOffset, menu.VerticalOffset) = (below.X, below.Y);
        menu.ShowAt(View);
    }

    ButtonAction? ActionOf(PadPlace p) => Profile.ButtonsOf(DeviceIds.Launchpad).GetValueOrDefault(p.Id);

    static MacroStep SoundStep(string file) => new() { Kind = StepKind.Sound, Target = file, Volume = 100 };

    void SetSounds(PadPlace first, IReadOnlyList<string> files)
    {
        var after = PadPlace.All.SkipWhile(p => p != (first.X, first.Y)).Skip(1).Select(p => new PadPlace(first.Page, p.X, p.Y)).Where(p => ActionOf(p) == null);
        List<PadPlace> pads = [first, .. after.Take(files.Count - 1)];
        var config = _model.Config;
        foreach (var (pad, file) in pads.Zip(files))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            // The same sound on many pads is one macro.
            var macro = config.Macros.FirstOrDefault(m => m.Repeat == RepeatMode.Once && m.Steps is [{ Kind: StepKind.Sound, Volume: null or 100 } s] && s.Target == file);
            if (macro == null) config.Macros.Add(macro = new() { Id = Macro.NewId(), Name = config.FreeMacroName(name), Folder = config.FolderFor(_session.Device), Steps = [SoundStep(file)] });
            bool replaced = ActionOf(pad) != null;
            Profile.ButtonsOf(DeviceIds.Launchpad)[pad.Id] = new() { Kind = ActionKind.Macro, MacroId = macro.Id };
            var look = Profile.LookOf(pad) ?? new PadLook();
            if (look.Label.Length == 0 || replaced) Profile.SetLook(pad, look with { Label = name.Length > 40 ? name[..40] : name });
        }
        _model.Touch();
        Buttons.Reload();
        View.Update();
        if (files.Count > pads.Count) _model.Say($"{files.Count - pads.Count} sounds did not fit, because the pads after this one already do something.");
    }

    // --- lights ------------------------------------------------------------------------

    void OpenShows()
    {
        Buttons.CloseMenu();
        (_pads.IsVisible, _shows.IsVisible) = (false, true);
        _shows.Open();
    }

    void CloseShows()
    {
        _shows.Close();
        (_pads.IsVisible, _shows.IsVisible) = (true, false);
        Reload();
    }

    /// <summary>What belongs to the whole Launchpad or page, and not to one pad.</summary>
    void ShowLights(Button from)
    {
        var page = Page;
        void Change(Action change)
        {
            change();
            _merge = true;
            _model.Touch();
            _merge = false;
            View.Update();
        }
        var bright = Ui.Slide(_model.Config.BrightnessOf(_session.Device), Config.LeastPadBrightness, 100, 1, "%", v => Change(() => _model.Config.SetBrightness(_session.Device, v)));
        ToolTip.SetTip(bright, "How bright the lights of the real Launchpad are, on every pad and page. The picture stays as it is.");
        var colors = Ui.Row(Ui.Field("Quiet", Ui.PickColor(page.MusicLow, v => Change(() => page.MusicLow = v))), Ui.Field("Loud", Ui.PickColor(page.MusicHigh, v => Change(() => page.MusicHigh = v))));
        colors.Spacing = 20;
        colors.IsVisible = page.Music;
        var music = new CheckBox { Content = $"Bars of the music on the page \"{page.Name}\"", IsChecked = page.Music };
        ToolTip.SetTip(music, "The pads follow the sound that the computer plays. They still do what they are set to do.");
        music.IsCheckedChanged += (_, _) =>
        {
            Change(() => page.Music = music.IsChecked == true);
            colors.IsVisible = page.Music;
        };
        var own = Ui.Column(music, colors);
        var fly = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        fly.Content = new Border { Width = 425, Child = Ui.Column(Ui.Field("Brightness of all lights", bright), new SameLightsPanel(_model, _session.Device, own)) };
        fly.ShowAt(from);
    }

    // --- settings ----------------------------------------------------------------------

    void OpenSettings()
    {
        Buttons.CloseMenu();
        ShowSettings(null, null);
        (_pads.IsVisible, _settings.IsVisible) = (false, true);
        _ = FindSounds();
    }

    void CloseSettings()
    {
        (_pads.IsVisible, _settings.IsVisible) = (true, false);
        Reload();
    }

    /// <summary>The lists follow when Windows has answered.</summary>
    async Task FindSounds()
    {
        try
        {
            var (inputs, outputs) = await AudioSettings.Find();
            if (SettingsOpen) ShowSettings(inputs, outputs);
        }
        catch (Exception e)
        {
            Log.Write($"Sound devices not read: {e}");
            _model.Say($"The sound devices could not be read: {e.Message}");
        }
    }

    void ShowSettings(List<string>? inputs, List<string>? outputs)
    {
        var config = _model.Config;
        var audio = Ui.Column([Ui.Heading("Audio"), .. AudioSettings.Playing(_model, inputs, outputs, this)]);

        var files = Ui.Row(Ui.Button("Export", () => _ = Export(), "Saves the pads of all profiles and their macros to a file"),
            Ui.Button("Import", () => _ = Import(), "Brings in pads from a file of DeviceMacro or Launchpad Macro"));
        files.Children[0].IsEnabled = config.Profiles.Any(p => p.HasPads);
        // Only where that app has pads on this computer.
        if (AppModel.OldPads is { } old)
            files.Children.Add(Ui.Button("Import from Launchpad Macro", () => { CloseSettings(); _model.ImportPads(old); }, "Brings in the pads of that app and leaves it as it is"));
        var pads = Ui.Column(Ui.Heading("Pads"), files,
            Ui.Hint("Importing replaces nothing. If this profile has pads already, the new ones come as new profiles. Only import files you trust, because pads can open programs and type."));

        var all = Ui.Column(Ui.Row(Ui.Button("← Back", CloseSettings), Ui.Heading("Launchpad settings")), audio, pads);
        (all.Spacing, all.MaxWidth, all.HorizontalAlignment) = (24, 760, HorizontalAlignment.Left);
        _settings.Content = Ui.Card(new ScrollViewer { Content = all });
    }

    static readonly FilePickerFileType PadFiles = new("Launchpad pads") { Patterns = ["*.json"] };

    async Task Export()
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Launchpad pads", SuggestedFileName = "launchpad-pads", DefaultExtension = "json", FileTypeChoices = [PadFiles]
        });
        if (file?.TryGetLocalPath() is { } path) _model.ExportPads(path);
    }

    async Task Import()
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Import Launchpad pads", FileTypeFilter = [PadFiles] });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        CloseSettings();
        _model.ImportPads(path);
    }

    // --- the window --------------------------------------------------------------------

    public override void Reload()
    {
        Track();
        ShowOffer();
        ShowPages();
        Buttons.Pick(Pad.Id);
        LeaveMissingPage();
        Buttons.Reload();
        ShowPad();
        View.Update();
    }

    public override void Refresh()
    {
        Buttons.Refresh();
        ShowPad();
        View.Update();
    }

    public override void OnKey(KeyEventArgs e, bool down)
    {
        Buttons.OnKey(e, down);
        if (down && !e.Handled && ShowsOpen) _shows.OnKey(e);
        if (!down || ShowsOpen || e.Handled || IsOpen || SettingsOpen || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox) return;
        if (_menu.For(e) is not { } act) return;
        Buttons.CloseMenu();
        _menu.Close();
        act();
        e.Handled = true;
    }

    public override void GoTo(string id)
    {
        if (PadPlace.Parse(id) is not { } p || !Profile.PadPages.Any(x => x.Id == p.Page)) return;
        Buttons.Leave();
        if (ShowsOpen) CloseShows();
        if (SettingsOpen) CloseSettings();
        _session.GoToPage(p.Page);
        View.Select(p.X, p.Y);
    }

    public override void StopCapture()
    {
        _menu.Close();
        Buttons.StopCapture();
    }
}
