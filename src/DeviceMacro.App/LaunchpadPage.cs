using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
    const int MostUndo = 100;

    readonly AppModel _model;
    readonly LaunchpadSession _session;
    readonly WrapPanel _pages = new() { ItemSpacing = 6, LineSpacing = 6 };
    readonly ContentControl _pad = new();
    readonly ToggleButton _stealth = new() { Content = "Stealth" };
    readonly Border _offer;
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
        var sounds = new Button { Content = "Sound outputs" };
        sounds.Click += (_, _) => ShowSounds(sounds);
        var import = new Button { Content = "Import" };
        import.Click += (_, _) => ShowImport(import);
        var tools = Ui.Row(_addPage, rename, delete, new Border { Width = 12 }, _stealth, sounds, import);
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
        var grid = new Grid { RowDefinitions = new("Auto,Auto,*"), RowSpacing = 10, Children = { _offer, top, body } };
        Grid.SetRow(top, 1);
        Grid.SetRow(body, 2);
        Content = new Panel { Children = { grid, Buttons } };

        View.SelectionChanged += Follow;
        // One click is enough to go on to another pad or to its colors.
        View.Clicked += at => Buttons.ShowMenu(View, at, this);
        View.Dropped += (a, b) =>
        {
            Profile.SwapPads(new(_session.Page, a.X, a.Y), new(_session.Page, b.X, b.Y));
            _model.Touch();
        };
        Buttons.OpenChanged += () =>
        {
            (grid.IsVisible, Buttons.IsVisible) = (!IsOpen, IsOpen);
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
        session.ViewChanged += () => Dispatcher.UIThread.Post(() => { ShowPages(); Follow(); });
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

        var choose = new Button { Content = "Choose what it does" };
        choose.Click += (_, _) => Buttons.ShowMenu(choose, new Point(0, choose.Bounds.Height + 4), this);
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

        var paste = Ui.Button("Paste", Paste, "Ctrl+V");
        paste.IsEnabled = _copied != null;
        var undo = Ui.Button("Undo", Undo, "Ctrl+Z");
        undo.IsEnabled = _undo.Count > 0;
        _pad.Content = Ui.Column(
            Ui.Heading(pad.Name),
            Ui.Field("When pressed", new TextBlock { Text = MacroText.Describe(_model.Config, DeviceIds.Launchpad, pad.Id, "Nothing"), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold }),
            choose,
            Ui.Field("Label", label),
            Ui.Field("Color", swatches),
            Ui.Row(Ui.Field("Light", effect), Ui.Field("Other color", own)),
            Ui.Wrap(Ui.Button("Copy", Copy, "Ctrl+C"), Ui.Button("Cut", Cut, "Ctrl+X"), paste, Ui.Button("Clear", Clear, "Delete"), undo),
            Ui.Hint("Click a pad to choose what it does. Drag a pad onto another to swap them. Pads turn white while their macro runs. Grey pads do nothing."));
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

    // --- sounds and import -------------------------------------------------------------

    async void ShowSounds(Button from)
    {
        var fly = new Flyout { Content = Ui.Hint("Looking for sound outputs") };
        fly.ShowAt(from);
        List<string> found;
        try { found = await Task.Run(Sounds.Outputs); }
        catch (Exception e)
        {
            Log.Write($"Sound outputs not read: {e}");
            fly.Content = Ui.Hint($"The sound outputs could not be read: {e.Message}");
            return;
        }
        var config = _model.Config;
        List<(string, string?)> names = [("Windows default", ""), .. found.Distinct().Select(n => (n, (string?)n))];
        // One that is unplugged now stays chosen.
        foreach (string? chosen in new[] { config.SoundOutput, config.SecondSoundOutput })
            if (chosen != null && !names.Any(n => n.Item2 == chosen)) names.Add(($"{chosen} (not connected)", chosen));
        var hint = Ui.Hint("\"Play sound\" steps come out of both at the same time. Other programs are not affected.");
        hint.MaxWidth = 340;
        fly.Content = Ui.Column(
            Ui.Field("Sound output", Ui.Choice(names, config.SoundOutput, v => _model.ChooseSoundOutputs(v ?? "", config.SecondSoundOutput))),
            Ui.Field("Second output", Ui.Choice([("None", null), .. names], config.SecondSoundOutput, v => _model.ChooseSoundOutputs(config.SoundOutput, v))),
            hint);
    }

    void ShowImport(Button from)
    {
        var fly = new Flyout();
        async Task FromFile()
        {
            fly.Hide();
            if (TopLevel.GetTopLevel(this) is not { } top) return;
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose a layout of Launchpad Macro", FileTypeFilter = [new FilePickerFileType("Layouts") { Patterns = ["*.json"] }]
            });
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) _model.ImportPads(path);
        }
        var app = Ui.Button("From Launchpad Macro on this computer", () => { fly.Hide(); if (AppModel.OldPads is { } file) _model.ImportPads(file); });
        app.IsEnabled = AppModel.OldPads != null;
        var hint = Ui.Hint("Brings in profiles, pages and pads. Nothing here is replaced: if this profile has pads already, they come as new profiles. "
            + "Only bring in files you trust, because pads can open programs and type.");
        hint.MaxWidth = 340;
        fly.Content = Ui.Column(hint, app, Ui.Button("From a file", () => _ = FromFile()));
        fly.ShowAt(from);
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
        if (!down || e.Handled || IsOpen || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox) return;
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
