using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The tab of a device that only has buttons, in one picture or in several that are chosen from the top.</summary>
public abstract class BoxPage : PicturePage
{
    readonly IDeviceSession _session;
    (string Name, MouseLook Look)[] _parts;
    SectionBar<int>? _bar;
    readonly string? _extraName;
    readonly Control? _extra;
    readonly Border _place = new();

    public override ActionPanel Buttons { get; }
    public override MouseView View { get; }
    /// <summary>The line under the parts.</summary>
    protected StackPanel Info { get; } = new() { Spacing = 8, Margin = new Avalonia.Thickness(0, 0, 0, 10) };
    /// <summary>What stays under the picture and the settings.</summary>
    protected Border Below { get; } = new();
    public override IDeviceSession Session => _session;
    /// <summary>The picture of the ordinary keys, for a keyboard where they can be set.</summary>
    public OrdinaryKeys? Keys { get; }
    protected AppModel Model { get; }
    public override Control? Sections => _bar;
    protected override bool Picking => _place.Child == View || Keys != null && _place.Child == Keys;
    protected override (string, string) Words => Keys != null ? ("this keyboard", "key") : ("this device", "button");
    protected override ButtonLabel? LabelOf(string id) => Keys != null && KeyMap.IsKey(id) ? ButtonLabel.OfKey(id) : ButtonLabel.In(_parts.SelectMany(p => p.Look.Buttons), id);
    readonly string _usual;
    public override string Title => Model.TitleFor(_session.Device, _usual);

    protected BoxPage(AppModel model, IDeviceSession session, string title, params (string Name, MouseLook Look)[] parts) : this(model, session, title, null, null, parts) { }

    /// <param name="title">What it is called while it is the only one of its kind.</param>
    /// <param name="extra">One more choice at the top, for settings instead of a picture.</param>
    /// <param name="keys">For a keyboard whose ordinary keys can be set too: makes their picture, which is one more choice at the top.</param>
    protected BoxPage(AppModel model, IDeviceSession session, string title, (string Name, Control Content)? extra, Func<ActionPanel, OrdinaryKeys>? keys, params (string Name, MouseLook Look)[] parts)
    {
        (_extra, _extraName) = (extra?.Content, extra?.Name);
        string device = session.Device;
        (Model, _usual) = (model, title);
        (_session, _parts) = (session, parts);
        View = new(parts[0].Look) { Describe = id => MacroText.Describe(model.Config, device, id, Find(id).Default) };
        Buttons = new ActionPanel(model, device, Find, parts[0].Look.Buttons[0].Id) { IsVisible = false, HasDepth = id => DeviceIds.KindOf(device) == DeviceIds.G27 && G27.IsPedal(id) };
        if (keys != null) (_extraName, _extra) = ("All keys", Keys = keys(Buttons));
        MakeBar();
        var grid = new Grid { RowDefinitions = new("Auto,*,Auto"), Children = { Info, _place, Below } };
        _place.Child = View;
        Grid.SetRow(_place, 1);
        Grid.SetRow(Below, 2);
        Fill(model, grid, Keys);
        if (session is BoxSession box)
        {
            box.ButtonPressed += Life.Press;
            box.ButtonPressed += Jump;
        }
        if (session is KeyboardSession corsair)
        {
            corsair.GKeyPressed += Life.Press;
            corsair.GKeyPressed += Jump;
        }
        void Jump(string id) => Dispatcher.UIThread.Post(() =>
        {
            // Pressing a real button jumps to it, also on another picture.
            if (!IsEffectivelyVisible || Buttons.IsOpen || !Picking || TopLevel.GetTopLevel(this) is not Window { IsActive: true }) return;
            Reveal(id);
        });
    }

    protected override void Reveal(string id)
    {
        bool key = Keys != null && KeyMap.IsKey(id);
        int part = key ? _parts.Length : Array.FindIndex(_parts, p => p.Look.Buttons.Any(b => b.Id == id));
        if (part < 0) return;
        Show(part);
        Buttons.Pick(id);
        if (key) Keys!.View.Select([id]);
        else View.Select(id);
    }

    /// <summary>For keyboards whose ordinary keys are taken from Windows, see <see cref="TakenKeys"/>.</summary>
    public const string EveryKeyboard = "Click any key to choose what it does. Colored keys have something set. Windows does not tell which keyboard a key came from, so a key that is set here changes on every keyboard you type with.";

    DeviceButton Find(string id) => Keys != null && KeyMap.IsKey(id) ? OrdinaryKeys.Button(id) : _parts.SelectMany(p => p.Look.Buttons).First(b => b.Id == id);

    /// <summary>For a device whose models look different. With one picture there is nothing to choose at the top.</summary>
    protected void Change(params (string Name, MouseLook Look)[] parts)
    {
        if (parts.SequenceEqual(_parts)) return;
        // Both old and new are there while the open button changes.
        var old = _parts;
        _parts = [.. parts, .. old];
        Show(0);
        Buttons.Pick(View.Selected, true);
        _parts = parts;
        MakeBar();
        Buttons.Reload();
    }

    /// <summary>The names of the parts at the top. With one part and nothing more there is nothing to choose.</summary>
    void MakeBar()
    {
        _bar = _parts.Length < 2 && _extraName == null ? null : new(Show, [.. _parts.Select((p, i) => (p.Name, i)), .. _extraName is { } e ? [(e, _parts.Length)] : Array.Empty<(string, int)>()]);
        _bar?.Mark(0);
        TellSections();
    }

    public void Show(int part)
    {
        Buttons.StopCapture();
        _bar?.Mark(part);
        bool picture = part < _parts.Length;
        Info.IsVisible = picture;
        _place.Child = picture ? View : _extra;
        if (picture) View.Show(_parts[part].Look);
        ShowList();
    }
}

/// <summary>The tab of a G27 with its pedals and shifter.</summary>
public sealed class G27Page : BoxPage
{
    readonly WheelForcePanel _force;
    readonly WheelMeters _meters;

    public override string Support => DeviceScan.Support(true);
    public override DeviceIcon Icon { get; } = new WheelIcon();

    public G27Page(AppModel model, G27Session session) : this(model, session, new WheelForcePanel(model, session)) { }

    G27Page(AppModel model, G27Session session, WheelForcePanel force) : base(model, session, "G27", ("Force", force), null, ("Wheel", G27Look.Wheel), ("Shifter", G27Look.Shifter), ("Pedals", G27Look.Pedals))
    {
        _force = force;
        model.Changed += () => _meters?.InvalidateVisual();
        Below.Child = _meters = new WheelMeters(model, session);
        var hint = Ui.Hint("Press a button on the wheel or the shifter to find it here. By default each button and pedal is itself in games. Games go on seeing it also when it has a macro. Drag the red knob beside a pedal's bar to choose how deep the pedal has to be before its macro starts. A pedal can also move a trigger or stick of a game controller, for games that do not know the wheel.");
        Info.Children.AddRange([hint, WheelForcePanel.FullMode(model, session, "")]);
    }

    public override void Reload()
    {
        base.Reload();
        _force.Load();
        _meters.InvalidateVisual();
    }
}

/// <summary>The tab of a SideWinder X4.</summary>
public sealed class SideWinderPage : BoxPage
{
    public override string Support => DeviceScan.Support(true);
    public override DeviceIcon Icon { get; } = new KeyboardIcon("#E5484D");

    public SideWinderPage(AppModel model, SideWinderSession session) : base(model, session, "SideWinder X4", null, b => new(model, session.Device, b, EveryKeyboard), ("Macro keys", SideWinderLook.Look)) =>
        Info.Children.Add(Ui.Hint("Click a key to choose what it does. The bank key can be set like the others. Profiles are switched in DeviceMacro."));
}

/// <summary>The tab of the older K95 RGB. Its lights follow the same settings as the ones of the K95 Platinum, without colors for single keys.</summary>
public sealed class OldK95Page : BoxPage
{

    public override DeviceIcon Icon { get; } = new KeyboardIcon("#E9C23D");
    public override Color? LightNow(double seconds) => LightGlow.Of(Model.SettingsOf(Session.Device).Lighting, seconds);

    public OldK95Page(AppModel model, KeyboardSession session) : base(model, session, "K95 RGB", null, b => new(model, session.Device, b, "Click any key to choose what it does. Colored keys have something set.", "Brightness", "WinLock"), ("G-keys", OldK95Look.Look)) =>
        ShowLights(model, session.Device);

    void ShowLights(AppModel model, string device)
    {
        Info.Children.Clear();
        Info.Children.AddRange([Ui.Hint("Click a key to choose what it does. This keyboard shows 512 colors, so some shades change a little."), LightRow.Make(model, device, true)]);
    }

    public override void Reload()
    {
        base.Reload();
        ShowLights(Model, Session.Device);
    }
}

/// <summary>The light settings of a keyboard without colors for single keys.</summary>
static class LightRow
{
    static readonly (string Name, LightEffect Effect)[] Effects =
    [
        ("Static", LightEffect.Static), ("Breathing", LightEffect.Breathing), ("Rainbow wave", LightEffect.Wave), ("Color cycle", LightEffect.Cycle), ("Gradient of two colors", LightEffect.Gradient),
        ("Rain", LightEffect.Rain), ("Stars", LightEffect.Stars), ("Fire", LightEffect.Fire), ("Music", LightEffect.Music), ("Lights off", LightEffect.Off)
    ];

    /// <param name="waves">False when all lights have the same color.</param>
    public static Control Make(AppModel model, string device, bool waves)
    {
        Lighting Light() => model.SettingsOf(device).Lighting;
        void Change(Action change)
        {
            change();
            model.Touch();
        }
        var bright = new Slider { Minimum = 0, Maximum = 100, Width = 180, Value = Light().Brightness };
        bright.ValueChanged += (_, _) => Change(() => Light().Brightness = (int)bright.Value);
        var can = Effects.Where(e => waves || e.Effect is LightEffect.Static or LightEffect.Breathing or LightEffect.Cycle or LightEffect.Music or LightEffect.Off).ToList();
        LightEffect Now() => Light().Effect is var e && can.Any(c => c.Effect == e) ? e : e == LightEffect.Wave ? LightEffect.Cycle : LightEffect.Static;
        var color = Ui.Field("Color", Ui.PickColor(Light().BaseColor, v => Change(() => Light().BaseColor = v)));
        var second = Ui.Field("Second color", Ui.PickColor(Light().SecondColor, v => Change(() => Light().SecondColor = v)));
        void Show()
        {
            color.IsVisible = Now() is not (LightEffect.Wave or LightEffect.Cycle or LightEffect.Fire or LightEffect.Off);
            second.IsVisible = LightsPanel.ColorsOf(Now()) != null;
        }
        var row = Ui.Row(
            Ui.Field("Lights", Ui.Choice(can, Now(), v => { Change(() => Light().Effect = v); Show(); })), color, second,
            Ui.Field("Brightness", bright));
        row.Spacing = 20;
        Show();
        return new SameLightsPanel(model, device, row);
    }
}

/// <summary>The tab of a Scimitar.</summary>
public sealed class ScimitarPage : BoxPage
{
    public override DeviceIcon Icon { get; } = new MouseIcon(ScimitarLook.Look);

    public ScimitarPage(AppModel model, ScimitarSession session) : base(model, session, "Scimitar", ("Mouse", ScimitarLook.Look)) =>
        Info.Children.Add(Ui.Hint("Click a button to choose what it does. A button with nothing set works as before. The lights stay as they are stored in the mouse."));
}
