using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;
using static DeviceMacro.App.MouseLook;

namespace DeviceMacro.App;

/// <summary>How keyboards with macro keys down the left side look.</summary>
public static class MacroKeysLook
{
    const double Left = 316, Top = 176, Step = 36;
    static readonly Point Dial = new(368, 128);

    static MouseLook Make(IReadOnlyList<BoxControl> controls, IEnumerable<(string Id, Point At)> top, int side, bool dial, string letter, double lines = 52, IEnumerable<MouseSpot>? more = null, IEnumerable<MouseShape>? shapes = null)
    {
        var above = top.ToList();
        return new([.. controls.Select(c => new DeviceButton(c.Id, c.Name, c.Default))],
        [
            .. Enumerable.Range(0, side).Select(i => new MouseSpot($"{letter}{i + 1}", new(Left, Top + i * Step), LabelSide.Left, (lines < 52 ? 80 : 110) + i * lines, 30)),
            .. above.Select((t, i) => new MouseSpot(t.Id, t.At, LabelSide.Top, 52, 260 + i * 200)), .. more ?? []
        ],
        [
            new(R(286, 92, 800, 304, 16), Shell, Edge),
            .. Enumerable.Range(0, side).Select(i => new MouseShape(R(Left - 17, Top - 14 + i * Step, 34, 29, 5), Small, Edge)),
            .. dial ? [new MouseShape(Ellipse(Dial.X, Dial.Y, 22, 22), Wheel, Edge), new MouseShape(Ellipse(Dial.X, Dial.Y, 12, 12), Small, Edge)] : Array.Empty<MouseShape>(),
            .. shapes ?? [],
            // The ordinary keys, which are only for show.
            .. from row in Enumerable.Range(0, 6) from i in Enumerable.Range(0, 20) where row != 5 || i is <= 3 or >= 9 select new MouseShape(R(352 + i * 36, Top - 14 + row * Step, 31, 29, 4), Cap, null),
            new(R(352 + 4 * 36, Top - 14 + 5 * Step, 5 * 36 - 5, 29, 4), Cap, null)
        ], [], [], new Rect(286, 92, 800, 304));
    }

    static readonly (string, Point)[] DialTop = [(Bragi.DialLeft, new(350, 128)), (Bragi.DialPress, Dial), (Bragi.DialRight, new(386, 128))];

    static readonly Dictionary<BragiModel, MouseLook> Corsair = new()
    {
        [Bragi.K100] = Make(Bragi.K100.Controls, DialTop, 6, true, "G"),
        [Bragi.K55] = Make(Bragi.K55.Controls, [], 6, false, "G"),
        [Bragi.Vanguard] = Make(Bragi.Vanguard.Controls, [.. DialTop, ("Deck", new(440, 128))], 6, true, "S", shapes: [new(R(424, 114, 32, 28, 5), Small, Edge)])
    };
    public static MouseLook Of(BragiModel model) => Corsair[model];

    public static readonly MouseLook BlackWidow = Make(Core.BlackWidow.Controls, [("DialPress", Dial)], 5, true, "M", 42,
        // On the left edge, below the macro keys.
        Enumerable.Range(0, 3).Select(i => new MouseSpot($"Side{i + 1}", new(286, 340 + i * 20), LabelSide.Left, 80 + (5 + i) * 42, 30)),
        Enumerable.Range(0, 3).Select(i => new MouseShape(R(280, 332 + i * 20, 12, 16, 3), Small, Edge)));

    static Point SlotAt(int i) => new(450 + i % 3 * 120, 126 + i / 3 * 78);

    /// <summary>Not a real keyboard, because the person picks which keys these are.</summary>
    public static readonly MouseLook Slots = new([.. Via.Controls.Select(c => new DeviceButton(c.Id, c.Name, "Its own key"))],
        [.. Enumerable.Range(0, Via.SlotCount).Select(i => new MouseSpot($"Key{i + 1}", SlotAt(i), i % 3 == 1 ? i / 3 % 2 == 0 ? LabelSide.Left : LabelSide.Right : i % 3 == 0 ? LabelSide.Left : LabelSide.Right, Line(i), i % 3 == 0 || i % 3 == 1 && i / 3 % 2 == 0 ? 60 : 900))],
        [new(R(390, 76, 360, 336, 16), Shell, Edge), .. Enumerable.Range(0, Via.SlotCount).Select(i => new MouseShape(R(SlotAt(i).X - 30, SlotAt(i).Y - 28, 60, 56, 8), Small, Edge))], [], [], new Rect(390, 76, 360, 336));

    /// <summary>Six labels on each side: the middle column goes left and right in turns.</summary>
    static double Line(int i)
    {
        int row = i / 3, pair = row / 2 * 3;
        bool left = i % 3 == 0 || i % 3 == 1 && row % 2 == 0;
        // On the first row the one further away comes first, so that its line does not go over the other.
        int place = left ? pair + (row == 0 ? 1 - i : row % 2 == 0 ? i % 3 : 2) : pair + (row % 2 == 0 ? 0 : i % 3 == 1 ? 1 : 2);
        return 80 + place * 62;
    }
}

/// <summary>The tab of one of Corsair's newer keyboards.</summary>
public sealed class BragiPage : BoxPage
{
    readonly BragiSession _session;

    public override string Title => Model.TitleFor(_session.Device, _session.Model.Name);
    public override IReadOnlyList<SupportedModel> Models => Model.NameOf(_session.Device) is { } name ? [new(name, Support)] : [.. Bragi.Models.Select(m => new SupportedModel(m.Name, Support))];
    public override DeviceIcon Icon { get; } = new KeyboardIcon("#E9C23D");
    public override Color? LightNow(double seconds) => LightGlow.Of(Model.SettingsOf(Session.Device).Lighting, seconds);

    public BragiPage(AppModel model, BragiSession session) : base(model, session, "Corsair keyboard", null, b => new(model, session.Device, b, EveryKeyboard), ("Macro keys", MacroKeysLook.Of(session.Model)))
    {
        _session = session;
        session.StatusChanged += _ => Dispatcher.UIThread.Post(() =>
        {
            Change(("Macro keys", MacroKeysLook.Of(session.Model)));
            ShowInfo();
        });
        ShowInfo();
    }

    void ShowInfo()
    {
        Info.Children.Clear();
        Info.Children.AddRange([
            Ui.Hint("Click a key to choose what it does. While DeviceMacro runs, the lights and macros that are stored in the keyboard are not used, and neither are its own key combinations for them."
                + (_session.Model.DialIsVolume ? " The dial changes the volume until something else is set on it." : "")),
            LightRow.Make(Model, Session.Device, false)]);
    }

    public override void Reload()
    {
        base.Reload();
        ShowInfo();
    }
}

/// <summary>The tab of a BlackWidow V4 Pro.</summary>
public sealed class BlackWidowPage : BoxPage
{
    public override DeviceIcon Icon { get; } = new KeyboardIcon("#44D62C");

    public BlackWidowPage(AppModel model, BlackWidowSession session) : base(model, session, BlackWidow.Name, null, b => new(model, session.Device, b, EveryKeyboard), ("Macro keys", MacroKeysLook.BlackWidow)) =>
        Info.Children.Add(Ui.Hint("Click a key to choose what it does. While one of them is set here, the others stop doing what is stored in the keyboard, its Fn combinations do not work and the dial may scroll instead of changing the volume. With nothing set, the keyboard is left alone. The lights stay as they are."));
}

/// <summary>The tab of a keyboard with VIA, such as Keychron's.</summary>
public sealed class ViaPage : BoxPage
{
    readonly ViaSession _session;
    readonly TextBlock _state = Ui.Hint("");
    readonly Button _pick;

    public override string Title => _session.Name;
    public override IReadOnlyList<SupportedModel> Models => [new(_session.Status.Connected ? _session.Name : "Keychron and Lemokey with VIA", Support)];
    public override DeviceIcon Icon { get; } = new KeyboardIcon("#E07B39");

    public ViaPage(AppModel model, ViaSession session) : base(model, session, "Keychron", null, b => new(model, session.Device, b, "For more than twelve keys, or keys that the first page can't choose. " + EveryKeyboard), ("Picked keys", MacroKeysLook.Slots))
    {
        _session = session;
        View.Describe = id =>
        {
            string? key = KeyName(Slot(id)), does = MacroText.Describe(model.Config, session.Device, id, "");
            return does.Length == 0 ? key ?? "No key yet" : $"{key ?? "No key yet"}: {does}";
        };
        _pick = Ui.Button("", Press, "Chooses which key of the keyboard this place is");
        _state.MaxWidth = 800;
        var row = Ui.Row(_pick, _state);
        Info.Children.AddRange([Ui.Hint("Any key of this keyboard can start a macro, up to twelve at a time. Click a place below, choose its key, and then choose what it does."), row]);
        View.SelectionChanged += () => { session.StopPicking(); ShowState(); };
        session.Changed += () => Dispatcher.UIThread.Post(ShowState);
        session.StatusChanged += _ => Dispatcher.UIThread.Post(ShowState);
        ShowState();
    }

    static int Slot(string id) => int.Parse(id[3..]) - 1;
    string? KeyName(int slot) => _session.Keys.GetValueOrDefault(slot) is { } k ? InputKeys.Label(k.Key) : null;

    void Press()
    {
        int slot = Slot(View.Selected);
        if (_session.Picking != null) _session.StopPicking();
        else if (KeyName(slot) is { } key) Ui.Confirm(_pick, $"The keyboard stores {key} on the key again, and its macro stops working.", "Give it back", () => _session.GiveBack(slot));
        else
            Ui.Confirm(_pick, $"After this, press the key that you want. The keyboard then stores the hidden key F{13 + slot} on it, in its own memory. What it has now is copied first, and you can put it back here. The key does not type while DeviceMacro is not running.",
                "Choose the key", () => _session.Pick(slot));
    }

    void ShowState()
    {
        int slot = Slot(View.Selected);
        string place = Via.Controls[slot].Name;
        _pick.IsEnabled = _session.Status.Connected && !_session.Busy;
        _pick.Content = _session.Picking != null ? "Cancel" : KeyName(slot) is { } key ? $"Give {key} back" : $"Choose the key for {place}";
        _state.Text = _session.Busy ? "Writing to the keyboard" : _session.Picking != null ? "Press the key on the keyboard now."
            : !_session.Status.Connected ? "Keys can be chosen when the keyboard is connected."
            : KeyName(slot) is { } mine ? $"{place} is {mine}." : $"{place} has no key yet.";
        View.InvalidateVisual();
    }

    public override void StopCapture()
    {
        _session.StopPicking();
        base.StopCapture();
    }
}
