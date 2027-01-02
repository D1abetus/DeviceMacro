using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>MacroPad: buttons and grids of buttons that are on top of the other windows and play macros.</summary>
public sealed class PadPart : AppPart
{
    readonly MacroPadPage _page;
    readonly ProfileChooser _profiles;

    public override string Title => "MacroPad";
    public override PartIcon NewIcon() => new PadIcon();
    protected override Page Open => _page;
    internal MacroPadPage Page => _page;

    public PadPart(AppModel model)
    {
        _page = new(model);
        _profiles = new ProfileChooser(model, () => DeviceIds.MacroPad);
        var rows = new Grid { RowDefinitions = new("Auto,Auto,*"), RowSpacing = 12, Children = { new EndsPanel { Children = { _profiles, ProfileBar.StopAll(model), _page.Options } }, _page.Head, _page } };
        Grid.SetRow(_page.Head, 1);
        Grid.SetRow(_page, 2);
        Content = rows;
    }

    /// <summary>Opens the settings of a key.</summary>
    public void Choose(DeckPlace place) => _page.Choose(place);

    public override void Reload()
    {
        _profiles.Reload();
        _page.Reload();
    }

    public override void Refresh() => _page.Refresh();
}

/// <summary>The pads of the profile, a picture of the chosen one, and how its keys look and what they do.</summary>
public sealed class MacroPadPage : Page
{
    static readonly (string Name, string Hex)[] Swatches =
    [
        ("Dark grey", FloatLook.FirstColor), ("Black", "#000000"), ("Navy", "#1E3A5F"), ("Red", "#B91C1C"), ("Orange", "#EA580C"), ("Yellow", "#EAB308"),
        ("Green", "#15803D"), ("Cyan", "#0891B2"), ("Blue", "#2563EB"), ("Purple", "#7C3AED"), ("Pink", "#DB2777"), ("White", "#F4F4F5")
    ];
    const int MostUndo = 100;

    readonly AppModel _model;
    readonly WrapPanel _pads = new() { ItemSpacing = 6, LineSpacing = 6 };
    readonly ContentControl _key = new(), _settings = new();
    readonly Control _nothing, _body;
    readonly SetList _list;
    readonly KeyMenu _menu;
    readonly Button _hide = new();

    readonly List<string> _undo = [];
    readonly Stopwatch _sinceEdit = new();
    Profile? _tracked;
    string _last = "", _pad = "";
    bool _merge;
    List<(string Key, ButtonAction? Action, FloatLook? Look)> _copied = [];

    public ActionPanel Buttons { get; }
    public DeckView View { get; }
    public Control Head { get; }
    public Control Options => _hide;

    Profile Profile => _model.ProfileOf(DeviceIds.MacroPad);
    /// <summary>The chosen pad, or null when the profile has none.</summary>
    public FloatingPad? Pad => Profile.FloatingPads.Find(p => p.Id == _pad) ?? Profile.FloatingPads.FirstOrDefault();
    DeckPlace At(string key) => new(Pad?.Id ?? "", key);
    DeckPlace Place => At(View.Selected);
    /// <summary>What the menu and the macro list are for. Empty when there is no pad.</summary>
    string ButtonId => Pad == null ? "" : Place.Id;
    List<DeckPlace> Chosen => Pad == null ? [] : [.. View.Group.Select(At)];
    ButtonAction? ActionOf(DeckPlace p) => Profile.ButtonsOf(DeviceIds.MacroPad).GetValueOrDefault(p.Id);

    public MacroPadPage(AppModel model)
    {
        _model = model;
        View = new(model.DeckPainter)
        {
            MinHeight = 220,
            FaceOf = key => model.Pads.FaceOf(At(key)) is var face && face == new DeckFace("", FloatLook.FirstColor) ? DeckFace.Empty : face,
            SolidOf = key => 1 - (Profile.FloatLookOf(At(key))?.Clear ?? 0) / 100.0,
            IsUsed = key => ActionOf(At(key)) != null || Profile.FloatLookOf(At(key)) != null,
            IdOf = key => At(key).Id
        };
        var life = View.Life = new ButtonLife(model, DeviceIds.MacroPad);
        model.Pads.Pressed += life.Press;
        Buttons = new ActionPanel(model, DeviceIds.MacroPad, id => DeckPlace.Parse(id) is { } p ? new(id, NameOf(p), p.Default) : new(id, id, "Nothing"), ButtonId) { IsVisible = false };

        Button grid = null!;
        grid = Ui.Button("+ Grid", () => AskGrid(grid), "Adds a grid with as many columns and rows as you want");
        Head = Ui.Row(Ui.Button("+ Button", () => Add(1, 1), "Adds a single button that is on top of the other windows"), grid);
        _hide.Click += (_, _) =>
        {
            bool show = Profile.FloatingPads.All(p => !p.Shown);
            foreach (var p in Profile.FloatingPads) p.Shown = show;
            _model.Touch();
            ShowPad();
        };
        ToolTip.SetTip(_hide, "Hides or shows everything that MacroPad has on the screen");

        Button first = null!;
        first = Ui.Button("+ Grid", () => AskGrid(first));
        _nothing = Ui.Card(Ui.Column(Ui.Heading("Put buttons on your screen"),
            Ui.Hint("A MacroPad button is on top of the other windows and plays a macro when you click it. Make a single button, or a grid of any size. Each profile has buttons of its own."),
            Ui.Row(Ui.Button("+ Button", () => Add(1, 1)), first)));
        _nothing.VerticalAlignment = VerticalAlignment.Top;

        var side = Ui.Card(new ScrollViewer { Content = _key });
        side.Width = 380;
        _list = new(model, life, "this pad", "key", id => DeckPlace.Parse(id) is { } p && Pad is { } pad && p.Page == pad.Id && pad.Has(p.Key) && p.Cell is var (x, y) ? new(NameOf(p), null, y * 100 + x) : null,
            id => { if (DeckPlace.Parse(id) is { } p) View.Select(p.Key); });
        _ = new HoverCard(model, life, View, id => DeckPlace.Parse(id) is { } p ? NameOf(p) : id, () => !Buttons.IsOpen && !Buttons.MenuShows && !_menu!.Shows);
        var left = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 12, Children = { _settings, new PicturePanel(View, _list) } };
        Grid.SetRow(left.Children[1], 1);
        var under = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 14, Children = { left, side } };
        Grid.SetColumn(side, 1);
        var all = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 10, Children = { _pads, under } };
        Grid.SetRow(under, 1);
        _body = all;
        Content = new Panel { Children = { _nothing, _body, Buttons } };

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
            Profile.SwapFloatKeys(At(a), At(b));
            _model.Touch();
        };
        View.PictureDropped += (key, file) => SetPicture(At(key), file);
        Buttons.OpenChanged += () =>
        {
            ShowWhat();
            if (!Buttons.IsOpen) Follow();
        };
        _model.Changed += () =>
        {
            Track();
            // The box that the person is typing in must stay.
            if (!_merge) ShowPad();
            View.Update();
        };
        // Moving pictures move here too.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => { if (View.IsEffectivelyVisible) View.Update(); };
        AttachedToVisualTree += (_, _) => { View.Update(); timer.Start(); };
        DetachedFromVisualTree += (_, _) => timer.Stop();
        Reload();
    }

    string NameOf(DeckPlace p) => Profile.FloatingPads.Find(x => x.Id == p.Page) is { IsSingle: true } pad ? pad.Name : p.Name;

    void ShowWhat()
    {
        bool open = Buttons.IsOpen, any = Pad != null;
        (Buttons.IsVisible, _body.IsVisible, _nothing.IsVisible) = (open, !open && any, !open && !any);
    }

    void Add(int columns, int rows)
    {
        var pad = Profile.AddFloatingPad(columns, rows);
        _pad = pad.Id;
        _model.Touch();
        View.Select("0,0");
        Follow();
    }

    void AskGrid(Control from)
    {
        var (columns, rows) = (3, 3);
        var fly = new Flyout();
        fly.Content = Ui.Column(Ui.Row(Ui.Field("Columns", Ui.Number(columns, 1, FloatingPad.Most, 1, v => columns = v)), Ui.Field("Rows", Ui.Number(rows, 1, FloatingPad.Most, 1, v => rows = v))),
            Ui.Button("Make the grid", () =>
            {
                fly.Hide();
                Add(columns, rows);
            }));
        fly.ShowAt(from);
    }

    /// <summary>Opens a pad, and one of its keys for changing.</summary>
    public void Choose(DeckPlace place)
    {
        // A macro that is open is not closed for this.
        if (Buttons.IsOpen || Profile.FloatingPads.All(p => p.Id != place.Page)) return;
        Buttons.CloseMenu();
        _pad = place.Page;
        ShowPad();
        View.Select(place.Key);
        Follow();
    }

    /// <summary>Everything follows the chosen pad and key.</summary>
    void Follow()
    {
        Buttons.Pick(ButtonId);
        ShowKey();
        View.Update();
        View.InvalidateVisual();
    }

    void ShowPad()
    {
        if (Pad is { } pad) View.Show(new("MacroPad", [], pad.Columns, pad.Rows, KeyWidth: 144, KeyHeight: 144));
        _pads.Children.Clear();
        foreach (var p in Profile.FloatingPads)
        {
            var b = new Button { Content = new TextBlock { Text = p.Name, Opacity = p.Shown ? 1 : 0.55 }, Background = p == Pad ? Ui.Chosen : Ui.Line };
            if (!p.Shown) ToolTip.SetTip(b, "Not on the screen now");
            b.Click += (_, _) =>
            {
                _pad = p.Id;
                View.Select(View.Selected); // keys chosen on one pad say nothing about another
                ShowPad();
                Follow();
            };
            _pads.Children.Add(b);
        }
        _hide.Content = Profile.FloatingPads.Any(p => p.Shown) ? "Hide all" : "Show all";
        _hide.IsVisible = Profile.FloatingPads.Count > 0;
        ShowWhat();
        ShowSettings();
        Buttons.Pick(ButtonId, whileOpen: Gone());
        ShowKey();
        _list.Load();

        // The profile can change while a macro is open, and its key may be on a pad that the new one lacks.
        bool Gone() => DeckPlace.Parse(Buttons.Button) is { } p && Profile.FloatingPads.All(x => x.Id != p.Page);
    }

    /// <summary>Changes the pad. What is typed or dragged counts as one change.</summary>
    void Set(Action<FloatingPad> change)
    {
        if (Pad is not { } pad) return;
        _merge = true;
        change(pad);
        _model.Touch();
        _merge = false;
        View.Show(new("MacroPad", [], pad.Columns, pad.Rows, KeyWidth: 144, KeyHeight: 144));
        ShowKey();
        _list.Load();
    }

    void ShowSettings()
    {
        if (Pad is not { } pad) return;
        var rename = new Button { Content = "Rename" };
        rename.Click += (_, _) => Ui.AskName(rename, pad.Name, name => { pad.Name = name; _model.Touch(); });
        var delete = new Button { Content = "Delete" };
        delete.Click += (_, _) => Ui.Confirm(delete, $"Delete \"{pad.Name}\" and what its keys do? Macros stay in their folder, and Ctrl+Z brings it back.", "Delete", () =>
        {
            Profile.DeleteFloatingPad(pad);
            _model.Touch();
            Follow();
        });
        CheckBox Box(string text, string tip, bool on, Action<bool> set)
        {
            var box = new CheckBox { Content = text, IsChecked = on };
            ToolTip.SetTip(box, tip);
            box.IsCheckedChanged += (_, _) =>
            {
                if (Pad != pad) return;
                set(box.IsChecked == true);
                _model.Touch();
            };
            return box;
        }
        NumericUpDown Number(int value, int least, int most, int step, Action<FloatingPad, int> set)
        {
            var n = Ui.Number(value, least, most, step, v => { if (Pad == pad) Set(p => set(p, v)); });
            n.Width = 118;
            n.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
            return n;
        }
        var top = Ui.Wrap(Ui.Heading(pad.Name), rename, delete,
            Box("On the screen", "Shows this on top of the other windows", pad.Shown, v => pad.Shown = v),
            Box("Locked in place", "The mouse does not move it", pad.Locked, v => pad.Locked = v));
        foreach (var c in top.Children) c.VerticalAlignment = VerticalAlignment.Center;
        var sizes = Ui.Wrap(Ui.Field("Columns", Number(pad.Columns, 1, FloatingPad.Most, 1, (p, v) => p.Columns = v)), Ui.Field("Rows", Number(pad.Rows, 1, FloatingPad.Most, 1, (p, v) => p.Rows = v)),
            Ui.Field("Key size", Number(pad.Size, FloatingPad.LeastSize, FloatingPad.MostSize, 8, (p, v) => p.Size = v)), Ui.Field("Gap", Number(pad.Gap, 0, FloatingPad.MostGap, 2, (p, v) => p.Gap = v)),
            Ui.Field("Background transparency %", Number(pad.PlateClear, 0, 100, 10, (p, v) => p.PlateClear = v)), Ui.Field("Background", Ui.PickColor(pad.Plate, v => { if (Pad == pad) Set(p => p.Plate = v); })));
        sizes.ItemSpacing = 12;
        _settings.Content = Ui.Card(Ui.Column(top, sizes));
    }

    // --- the chosen key ----------------------------------------------------------------

    /// <summary>Changes the look of many keys as one change.</summary>
    void SetLooks(IEnumerable<DeckPlace> places, Func<FloatLook, FloatLook> change, bool typing = false)
    {
        _merge = typing;
        foreach (var p in places) Profile.SetFloatLook(p, change(Profile.FloatLookOf(p) ?? new()));
        _model.Touch();
        _merge = false;
    }

    void ShowKey()
    {
        if (Buttons.IsOpen || Pad is not { } pad) return;
        var (place, places) = (Place, Chosen);
        var looks = places.Select(p => Profile.FloatLookOf(p) ?? new()).ToList();
        var look = Profile.FloatLookOf(place) ?? new();
        bool Still() => Chosen.SequenceEqual(places);
        var all = Ui.Column(Ui.Heading(places.Count > 1 ? $"{places.Count} keys" : NameOf(place)));
        if (places.Count == 1)
        {
            var label = Ui.Input(look.Label, "What the key does", v => { if (Still()) SetLooks(places, l => l with { Label = v }, typing: true); });
            label.MaxLength = 60;
            all.Children.Add(Ui.Field("Text", label));
        }
        all.Children.Add(Ui.Field("Color", Ui.Wrap([.. Swatches.Select(s =>
        {
            var b = new Button
            {
                Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(Color.Parse(s.Hex)),
                BorderBrush = looks.All(l => l.Color.Equals(s.Hex, StringComparison.OrdinalIgnoreCase)) ? Ui.Ink : Ui.Line, BorderThickness = new Thickness(2)
            };
            ToolTip.SetTip(b, s.Name);
            b.Click += (_, _) => SetLooks(places, l => l with { Color = s.Hex });
            return (Control)b;
        })])));
        all.Children.Add(Ui.Field("Other color", Ui.PickColor(look.Color, v => { if (Still()) SetLooks(places, l => l with { Color = v }, typing: true); })));
        var remove = Ui.Button("Remove", () => SetLooks(places, l => l with { Image = null }));
        remove.IsEnabled = looks.Any(l => l.Image != null);
        all.Children.Add(Ui.Field("Picture", Ui.Row(Ui.Button("Choose a picture", () => _ = ChoosePicture(places), "Or drop a picture or a GIF on the key"), remove)));
        var clear = Ui.Slide(look.Clear, 0, FloatLook.MostClear, 5, "%", v => { if (Still()) SetLooks(places, l => l with { Clear = v }, typing: true); });
        // The slider has to fit in the card with the number beside it.
        foreach (var bar in clear.Children.OfType<Slider>()) bar.Width = 150;
        all.Children.Add(Ui.Field("Transparency", clear));

        var paste = Ui.Button("Paste", Paste, "Ctrl+V");
        paste.IsEnabled = _copied.Count > 0;
        var undo = Ui.Button("Undo", Undo, "Ctrl+Z");
        undo.IsEnabled = _undo.Count > 0;
        all.Children.Add(Ui.Wrap(Ui.Button("Copy", Copy, "Ctrl+C"), Ui.Button("Cut", Cut, "Ctrl+X"), paste, Ui.Button("Clear", Clear, "Delete"), undo, Ui.Button("Select all", SelectAll, "Ctrl+A")));

        var uses = places.Select(p => MacroText.Describe(_model.Config, DeviceIds.MacroPad, p.Id, p.Default)).Distinct().ToList();
        all.Children.Add(Ui.Field("When clicked", new TextBlock { Text = uses.Count == 1 ? uses[0] : "Different on each", TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold }));
        var does = Ui.Wrap(places.Count > 1
            ? Ui.Button("Macro", () => Buttons.OpenMacros([.. places.Select(p => p.Id)], $"{places.Count} keys"), "Opens the macro folder, where one macro is chosen or made for all chosen keys")
            : Ui.Button("Macro", Buttons.OpenMacros, "Opens the macro folder, where a macro is chosen or made for this key"));
        if (places.Count == 1 && !pad.IsSingle) does.Children.Add(Ui.Button("Take out of the grid", () => TakeOut(place), "Makes this key a button of its own, with its look and its macro"));
        all.Children.Add(does);
        all.Children.Add(Ui.Hint("Click the picture to choose what the key does. On the screen, the left mouse button presses a key, the right one drags the pad to another place, and a right click opens these settings. Typing goes to the program in front, because the pad never takes the keyboard."));
        _key.Content = all;
    }

    void TakeOut(DeckPlace place)
    {
        _pad = Profile.TakeOutFloatKey(place).Id;
        _model.Touch();
        View.Select("0,0");
        Follow();
    }

    async Task ChoosePicture(List<DeckPlace> places)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        var profile = Profile;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose a picture", FileTypeFilter = [new("Pictures") { Patterns = DeckPainter.Types }] });
        // The program in front can change the profile while the window is open.
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path && profile == Profile) SetPicture(places, path);
    }

    public void SetPicture(DeckPlace place, string file) => SetPicture([place], file);

    void SetPicture(List<DeckPlace> places, string file)
    {
        string? name = null;
        try { name = DeckPainter.Keep(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write($"Picture not kept: {e.Message}"); }
        if (name == null) _model.Say($"The picture {Path.GetFileName(file)} can't be read.");
        else SetLooks(places, l => l with { Image = name });
    }

    void Copy()
    {
        if (Pad == null) return;
        _copied = [.. Chosen.Select(p => (p.Key, ActionOf(p), Profile.FloatLookOf(p)))];
        ShowKey();
    }

    void Put(DeckPlace place, ButtonAction? action, FloatLook? look)
    {
        var buttons = Profile.ButtonsOf(DeviceIds.MacroPad);
        // Actions are replaced and never changed, so two keys can hold the same one. A macro deleted meanwhile leaves nothing to do.
        if (action == null || action.Kind == ActionKind.Macro && _model.Config.FindMacro(action.MacroId) == null) buttons.Remove(place.Id);
        else buttons[place.Id] = action;
        Profile.SetFloatLook(place, look);
    }

    /// <summary>Puts what was copied on the chosen keys, as one change. See <see cref="KeyCopy"/>.</summary>
    void Paste()
    {
        if (_copied.Count == 0 || Pad == null) return;
        int left = 0;
        foreach (var (to, i) in KeyCopy.Places([.. _copied.Select(c => c.Key)], View.Group))
        {
            if (View.Has(to)) Put(At(to), _copied[i].Action, _copied[i].Look);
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

    /// <summary>Remembers how the pads were before each change. Changes that quickly follow each other while typing count as one.</summary>
    void Track()
    {
        string now = Profile.SaveFloatingPads();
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
        Profile.RestoreFloatingPads(_last);
        // A macro deleted meanwhile can't come back.
        var buttons = Profile.ButtonsOf(DeviceIds.MacroPad);
        foreach (string id in buttons.Where(b => b.Value.Kind == ActionKind.Macro && _model.Config.FindMacro(b.Value.MacroId) == null).Select(b => b.Key).ToList()) buttons.Remove(id);
        _last = Profile.SaveFloatingPads();
        _model.Touch();
        Reload();
    }

    // --- the window --------------------------------------------------------------------

    public override void Reload()
    {
        Track();
        ShowPad();
        Buttons.Reload();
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

    public override void StopCapture()
    {
        _menu.Close();
        Buttons.StopCapture();
    }
}
