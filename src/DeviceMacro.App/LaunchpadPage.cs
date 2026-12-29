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

    readonly AppModel _model;
    readonly LaunchpadSession _session;
    readonly WrapPanel _pages = new() { ItemSpacing = 6, LineSpacing = 6 };
    readonly ContentControl _pad = new();
    readonly ToggleButton _stealth = new() { Content = "Stealth" };
    readonly Border _offer;
    readonly Grid _pads;
    /// <summary>The settings, which cover the pads while they are open.</summary>
    readonly ContentControl _settings = new() { IsVisible = false };
    readonly DispatcherTimer _timer;

    // Undoing covers what pads do and look like, and pages. It starts again with each profile.
    readonly List<string> _undo = [];
    readonly Stopwatch _sinceEdit = new();
    Profile? _tracked;
    string _last = "";
    bool _merge;
    (ButtonAction? Action, PadLook? Look)? _copied;

    public ActionPanel Buttons { get; }
    public LaunchpadView View { get; } = new();

    public override string Title => "Launchpad";
    public override DeviceIcon Icon { get; } = new LaunchpadIcon();
    public override SessionStatus Status => _session.Status;
    /// <summary>The macro section covers the pads.</summary>
    bool IsOpen => Buttons.IsOpen;
    bool SettingsOpen => _settings.IsVisible;
    public override void Reconnect() => _session.Reconnect();

    PadPlace Pad => new(_session.Page, View.Selected.X, View.Selected.Y);
    Profile Profile => _model.Profile;
    PadPage Page => Profile.PadPages.FirstOrDefault(p => p.Id == _session.Page) ?? Profile.PadPages[0];

    public LaunchpadPage(AppModel model, LaunchpadSession session)
    {
        (_model, _session) = (model, session);
        MacroText.PageName = id => Profile.PadPages.FirstOrDefault(p => p.Id == id)?.Name;
        View.FaceOf = FaceOf;
        View.MinHeight = 340;
        Buttons = new ActionPanel(model, DeviceIds.Launchpad, id => new(id, PadPlace.Parse(id)!.Value.Name, "Nothing"), Pad.Id) { IsVisible = false };

        var rename = new Button { Content = "Rename" };
        rename.Click += (_, _) => Ui.AskName(rename, Page.Name, name => { Page.Name = name; _model.Touch(); ShowPages(); });
        var delete = new Button { Content = "Delete" };
        delete.Click += (_, _) => ConfirmDelete(delete);
        _deletePage = delete;
        _addPage = Ui.Button("+ Page", AddPage, "Adds a page of pads");
        ToolTip.SetTip(_stealth, "Turns all lights of the Launchpad off. The pads keep working.");
        _stealth.Click += (_, _) => _session.ToggleStealth();
        var settings = Ui.Button("Launchpad settings", OpenSettings, "Audio input and outputs, export and import");
        var tools = Ui.Row(_addPage, rename, delete, new Border { Width = 12 }, _stealth, settings);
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

        var side = Ui.Card(new ScrollViewer { Content = _pad });
        side.Width = 380;
        var body = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 14, Children = { View, side } };
        Grid.SetColumn(side, 1);
        var grid = _pads = new Grid { RowDefinitions = new("Auto,Auto,*"), RowSpacing = 10, Children = { _offer, top, body } };
        Grid.SetRow(top, 1);
        Grid.SetRow(body, 2);
        Content = new Panel { Children = { grid, Buttons, _settings } };

        View.SelectionChanged += Follow;
        // One click is enough to go on to another pad or to its colors.
        View.Clicked += at => Buttons.ShowMenu(View, at, this);
        View.Dropped += (a, b) =>
        {
            Profile.SwapPads(new(_session.Page, a.X, a.Y), new(_session.Page, b.X, b.Y));
            _model.Touch();
        };
        View.SoundsDropped += (at, files, below) => DropSounds(new(_session.Page, at.X, at.Y), files, below);
        Buttons.OpenChanged += () =>
        {
            (_pads.IsVisible, Buttons.IsVisible) = (!IsOpen, IsOpen);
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
        session.ViewChanged += () => Dispatcher.UIThread.Post(() => { Buttons.CloseMenu(); ShowPages(); Follow(); });
        session.PadPressed += p => Dispatcher.UIThread.Post(() =>
        {
            // Pressing a real pad jumps to it.
            if (IsEffectivelyVisible && !IsOpen && p.Page == _session.Page && TopLevel.GetTopLevel(this) is Window { IsActive: true }) View.Select(p.X, p.Y);
        });
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000 / PadLights.FramesPerSecond) };
        _timer.Tick += (_, _) => { if (View.IsEffectivelyVisible) View.Update(); };
        AttachedToVisualTree += (_, _) => { View.Update(); _timer.Start(); };
        DetachedFromVisualTree += (_, _) => _timer.Stop();
        Reload();
    }

    readonly Button _deletePage, _addPage;

    PadFace FaceOf(int x, int y)
    {
        var p = new PadPlace(_session.Page, x, y);
        var look = Profile.LookOf(p);
        var action = Profile.Buttons.GetValueOrDefault(DeviceIds.Launchpad)?.GetValueOrDefault(p.Id);
        string text = look?.Label is { Length: > 0 } label ? label
            : action == null ? "" : MacroText.Describe(_model.Config, DeviceIds.Launchpad, p.Id, "");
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

    void SetLook(PadLook look, bool typing = false)
    {
        _merge = typing;
        Profile.SetLook(Pad, look);
        _model.Touch();
        _merge = false;
        View.Update();
    }

    void ShowPad()
    {
        if (IsOpen) return;
        var pad = Pad;
        var look = Profile.LookOf(pad) ?? new PadLook();
        PadLook Now() => Profile.LookOf(pad) ?? new PadLook();
        // Choosing a color also turns the light on.
        PadLook Lit(string hex) => Now() is var l && l.Effect == PadEffect.Off ? l with { Color = hex, Effect = PadEffect.Steady } : l with { Color = hex };

        var label = Ui.Input(look.Label, "Text on the pad (optional)", v => { if (pad == Pad) SetLook(Now() with { Label = v }, typing: true); });
        label.MaxLength = 40;

        var swatches = Ui.Wrap([.. Swatches.Select(s =>
        {
            bool chosen = look.Effect != PadEffect.Off && look.Color.Equals(s.Hex, StringComparison.OrdinalIgnoreCase);
            var b = new Button
            {
                Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(Color.Parse(s.Hex)),
                BorderBrush = chosen ? Brushes.White : Brushes.Transparent, BorderThickness = new Thickness(2)
            };
            ToolTip.SetTip(b, s.Name);
            b.Click += (_, _) => SetLook(Lit(s.Hex));
            return (Control)b;
        })]);
        var effect = Ui.Choice(MacroText.PadEffects, look.Effect, v => SetLook(Now() with { Effect = v }));
        var own = Ui.PickColor(look.Color, v => { if (pad == Pad) SetLook(Lit(v), typing: true); });

        var action = ActionOf(pad);
        var macro = _model.Config.FindMacro(action is { Kind: ActionKind.Macro } a ? a.MacroId : null);
        var does = new StackPanel { Spacing = 3 };
        if (macro != null)
            foreach (var (i, s) in macro.Steps.Take(MostShown).Index())
                does.Children.Add(new TextBlock { Text = $"{i + 1}   {MacroText.Describe(s)}", FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
        if (macro == null) does.Children.Add(Ui.Hint("No macro on this pad."));
        else if (macro.Steps.Count == 0) does.Children.Add(Ui.Hint("The macro has no steps yet."));
        else if (macro.Steps.Count > MostShown) does.Children.Add(Ui.Hint($"and {macro.Steps.Count - MostShown} more"));

        var paste = Ui.Button("Paste", Paste, "Ctrl+V");
        paste.IsEnabled = _copied != null;
        var undo = Ui.Button("Undo", Undo, "Ctrl+Z");
        undo.IsEnabled = _undo.Count > 0;
        _pad.Content = Ui.Column(
            Ui.Heading(pad.Name),
            Ui.Field("Label", label),
            Ui.Field("Color", swatches),
            Ui.Row(Ui.Field("Light", effect), Ui.Field("Other color", own)),
            Ui.Wrap(Ui.Button("Copy", Copy, "Ctrl+C"), Ui.Button("Cut", Cut, "Ctrl+X"), paste, Ui.Button("Clear", Clear, "Delete"), undo),
            Ui.Field("When pressed", new TextBlock { Text = MacroText.Describe(_model.Config, DeviceIds.Launchpad, pad.Id, "Nothing"), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold }),
            new Border { Background = Ui.Line, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8), Child = does },
            Ui.Button("Macro", Buttons.OpenMacros, "Opens the macro folder, where a macro is chosen or made for this pad"),
            Ui.Hint("Click a pad to choose what it does. Drag a pad onto another to swap them, or drop a sound file on a pad. Pads turn white while their macro runs. Grey pads do nothing."));
    }

    void Copy()
    {
        _copied = (Profile.ButtonsOf(DeviceIds.Launchpad).GetValueOrDefault(Pad.Id), Profile.LookOf(Pad));
        ShowPad();
    }

    void Put(ButtonAction? action, PadLook? look)
    {
        var buttons = Profile.ButtonsOf(DeviceIds.Launchpad);
        // Actions are replaced and never changed, so two pads can hold the same one. A macro deleted meanwhile leaves nothing to do.
        if (action == null || action.Kind == ActionKind.Macro && _model.Config.FindMacro(action.MacroId) == null) buttons.Remove(Pad.Id);
        else buttons[Pad.Id] = action;
        Profile.SetLook(Pad, look);
        _model.Touch();
        Buttons.Reload();
        View.Update();
    }

    void Paste()
    {
        if (_copied is var (action, look)) Put(action, look);
    }

    void Clear() => Put(null, null);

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

    void Undo()
    {
        if (_undo.Count == 0) return;
        _last = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Profile.RestorePads(_last);
        // A macro deleted meanwhile can't come back.
        var buttons = Profile.ButtonsOf(DeviceIds.Launchpad);
        foreach (string id in buttons.Where(b => b.Value.Kind == ActionKind.Macro && _model.Config.FindMacro(b.Value.MacroId) == null).Select(b => b.Key).ToList()) buttons.Remove(id);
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
        string now = MacroText.Describe(_model.Config, DeviceIds.Launchpad, pad.Id, "Nothing");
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
            if (macro == null) config.Macros.Add(macro = new() { Id = Macro.NewId(), Name = config.FreeMacroName(name), Folder = config.FolderFor(DeviceIds.Launchpad), Steps = [SoundStep(file)] });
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
            var (inputs, outputs) = await Task.Run(() => (Sounds.Inputs(), Sounds.Outputs()));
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
        static List<(string, string?)> Names(List<string>? found, params string?[] chosen)
        {
            List<(string, string?)> names = [("Windows default", ""), .. (found ?? []).Distinct().Select(n => (n, (string?)n))];
            // One that is unplugged now stays chosen.
            foreach (string? c in chosen.Distinct())
                if (!string.IsNullOrEmpty(c) && !names.Any(n => n.Item2 == c)) names.Add((found == null ? c : $"{c} (not connected)", c));
            return names;
        }
        Control Pick(string label, IEnumerable<(string, string?)> names, string? now, Action<string?> set)
        {
            var box = Ui.Choice(names, now, set);
            box.Width = 420;
            box.IsEnabled = outputs != null;
            return Ui.Field(label, box);
        }
        var output = Names(outputs, config.SoundOutput, config.SecondSoundOutput);
        var hint = Ui.Hint("");
        void ShowHint() => hint.Text = config.SoundInput != null && config.SecondSoundOutput == null
            ? "Choose a second output too, because the audio input is heard only there."
            : "\"Play sound\" steps come out of both outputs at the same time. The audio input, such as your microphone, is heard on the second output together with the sounds. "
                + "With a virtual audio cable as the second output, others in a call hear both.";
        void Use(string? i, string o, string? second)
        {
            _model.ChooseSounds(i, o, second);
            ShowHint();
        }
        ShowHint();
        var audio = Ui.Column(Ui.Heading("Audio"),
            Pick("Audio input", [("None", null), .. Names(inputs, config.SoundInput)], config.SoundInput, v => Use(v, config.SoundOutput, config.SecondSoundOutput)),
            Pick("Audio output", output, config.SoundOutput, v => Use(config.SoundInput, v ?? "", config.SecondSoundOutput)),
            Pick("Second output", [("None", null), .. output], config.SecondSoundOutput, v => Use(config.SoundInput, config.SoundOutput, v)),
            hint);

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
        if (!down || e.Handled || IsOpen || SettingsOpen || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox) return;
        Action? act = (e.Key, e.KeyModifiers) switch
        {
            (Key.C, KeyModifiers.Control) => Copy,
            (Key.X, KeyModifiers.Control) => Cut,
            (Key.V, KeyModifiers.Control) => Paste,
            (Key.Z, KeyModifiers.Control) => Undo,
            (Key.Delete, KeyModifiers.None) => Clear,
            _ => null
        };
        if (act == null) return;
        act();
        e.Handled = true;
    }

    public override void StopCapture() => Buttons.StopCapture();
}
