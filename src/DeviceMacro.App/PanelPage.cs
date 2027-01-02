using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;
using static DeviceMacro.App.MouseLook;

namespace DeviceMacro.App;

/// <summary>The tab of a keypad, jog wheel, knob, foot pedal or older gaming keyboard.</summary>
public sealed class PanelPage : BoxPage
{
    const string Usual = "Keypad or dial";
    readonly AppModel _model;
    readonly PanelSession _session;
    PanelModel? _shown;

    public override DeviceIcon Icon { get; } = new PanelIcon();
    public override string Title => _model.NameOf(_session.Device) ?? Usual;
    /// <summary>All of them are on the first tab, and the others tell only of themselves.</summary>
    public override IReadOnlyList<SupportedModel> Models =>
        [.. Panels.Models.Where(m => m == Now || DeviceIds.KindOf(_session.Device) == _session.Device).Select(m => new SupportedModel(m.Name, DeviceScan.Support(false), m == Now))];

    PanelModel? Now => ModelOf(_model, _session);
    static PanelModel? ModelOf(AppModel model, PanelSession session) => session.Model ?? Panels.Of(model.Config.KnownAs(session.Device)?.Model);

    public PanelPage(AppModel model, PanelSession session) : base(model, session, Usual, PanelLook.Of(ModelOf(model, session)))
    {
        (_model, _session) = (model, session);
        _shown = Now;
        var hint = Ui.Hint("");
        Info.Children.Add(hint);
        void Update()
        {
            ((PanelIcon)Icon).Show(Now);
            hint.Text = Now switch
            {
                { IsKeyboard: true } => "Press a G-key to find it here. While DeviceMacro uses this keyboard, its G-keys don't type F1, F2 and so on. They do that again when the keyboard is unplugged and plugged back in. Quit Logitech Gaming Software first.",
                { Turns.Count: > 0 } => "Press a button or turn the dial to find it here. Each step of the dial starts its macro once, and a ring or a stick starts it when it leaves the middle.",
                _ => "Press a button on the device to find it here."
            };
            // A macro that is being edited stays open.
            if (Buttons.IsOpen || _shown == Now) return;
            _shown = Now;
            Change(PanelLook.Of(Now));
        }
        session.StatusChanged += _ => Dispatcher.UIThread.Post(Update);
        Buttons.OpenChanged += Update;
        Update();
    }
}

/// <summary>Draws the keys of any <see cref="PanelModel"/> in two columns at a time, and its dial, ring or stick in a picture of their own.</summary>
public static class PanelLook
{
    const int AtOnce = 16;
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string, MouseLook)[]> Made = new();

    public static (string Name, MouseLook Look)[] Of(PanelModel? model) => Made.GetOrAdd((model ?? Panels.Models[0]).Name, _ => Make(model ?? Panels.Models[0]));

    static (string, MouseLook)[] Make(PanelModel m)
    {
        var parts = new List<(string, MouseLook)>();
        // The button in the middle of a knob belongs to the knob.
        var turns = m.Turns.Select(t => t.Id).ToList();
        var keys = m.Keys.Where(k => turns.Count == 0 || k.Id is not ("Dialpressed" or "Stickpressed")).ToList();
        // X-keys have their real columns beside each other. The keys of the others go from left to right.
        var numbered = m.Rows > 0 ? keys.Where(k => k.Id != "Programswitch").ToList() : keys;
        static bool IsG(PanelKey k) => k.Name[0] == 'G' && char.IsDigit(k.Name[^1]);
        var groups = m.Rows == 0 ? [.. keys.Where(IsG).Chunk(AtOnce).Select(g => g.ToList()), .. keys.Where(k => !IsG(k)).Chunk(AtOnce).Select(g => g.ToList())]
            : numbered.GroupBy(k => (k.Byte - 3) / 2).Select(g => g.ToList()).ToList();
        foreach (var g in groups) parts.Add((groups.Count == 1 ? "Buttons" : m.Rows > 0 ? $"Columns {g[0].Byte - 2}-{g[^1].Byte - 2}" : IsG(g[0]) ? $"{g[0].Name}-{g[^1].Name}" : "Other keys", Keys(m, g)));
        if (numbered.Count < keys.Count) parts.Add(("Program switch", Keys(m, [keys[^1]])));
        if (turns.Count > 0) parts.Add((m.StickAt > 0 ? "Stick" : m.Ring > 0 ? "Dial and ring" : "Dial", Turns(m, turns)));
        return [.. parts];
    }

    static DeviceButton Button(PanelModel m, string id) => new(id, m.Keys.FirstOrDefault(k => k.Id == id)?.Name ?? m.Turns.First(t => t.Id == id).Name, "Nothing");

    static MouseLook Keys(PanelModel m, List<PanelKey> keys)
    {
        if (keys.Count == 3 && keys[0].Name.Contains("pedal")) return Feet(m, keys);
        int first = m.Rows > 0 ? (keys[0].Byte - 3) / 2 * 2 + 3 : 0;
        // Which of the two columns, and how far down.
        (int X, int Y) Place(PanelKey k, int i) => m.Rows == 0 || k.Id == "Programswitch" ? (i % 2, i / 2) : (k.Byte - first, System.Numerics.BitOperations.Log2(k.Mask));
        Point At((int X, int Y) p) => new(510 + p.X * 120, 58 + p.Y * 46);
        var at = keys.Select((k, i) => At(Place(k, i))).ToList();
        var body = new Rect(440, 24, 260, Math.Max(160, at.Max(p => p.Y) + 36 - 24));
        return new([.. keys.Select(k => Button(m, k.Id))],
            [.. keys.Select((k, i) => new MouseSpot(k.Id, at[i], at[i].X < 570 ? LabelSide.Left : LabelSide.Right, at[i].Y, at[i].X < 570 ? 60 : 900))],
            [new(R(body.X, body.Y, body.Width, body.Height, 22), Shell, Edge), .. at.Select(p => new MouseShape(R(p.X - 19, p.Y - 17, 38, 34, 7), Small, Edge))], [], [], body);
    }

    /// <summary>Three pedals beside each other.</summary>
    static MouseLook Feet(PanelModel m, List<PanelKey> keys)
    {
        Point At(int i) => new(480 + i * 90, 190);
        return new([.. keys.Select(k => Button(m, k.Id))],
            [new(keys[0].Id, At(0), LabelSide.Left, 190, 60), new(keys[1].Id, new(570, 250), LabelSide.Left, 300, 60), new(keys[2].Id, At(2), LabelSide.Right, 190, 900)],
            [new(R(420, 80, 300, 220, 24), Shell, Edge), .. keys.Select((_, i) => new MouseShape(R(At(i).X - 36, 104, 72, 172, 10), Small, Edge))], [], [], new Rect(420, 80, 300, 220));
    }

    static MouseLook Turns(PanelModel m, List<string> turns)
    {
        const double x = 570, y = 200;
        var at = new Dictionary<string, (Point At, LabelSide Side, double LineY)>
        {
            ["WheelLeft"] = (new(x - 52, y), LabelSide.Left, 150), ["WheelRight"] = (new(x + 52, y), LabelSide.Right, 150), ["Dialpressed"] = (new(x, y), LabelSide.Right, 250),
            ["RingLeft"] = (new(x - 112, y + 20), LabelSide.Left, 260), ["RingRight"] = (new(x + 112, y + 20), LabelSide.Right, 260),
            ["StickUp"] = (new(x, y - 52), LabelSide.Right, 90), ["StickLeft"] = (new(x - 52, y), LabelSide.Left, 150), ["StickRight"] = (new(x + 52, y), LabelSide.Right, 170), ["StickDown"] = (new(x, y + 52), LabelSide.Left, 270), ["Stickpressed"] = (new(x, y), LabelSide.Right, 280)
        };
        var ids = turns.Concat(m.Keys.Select(k => k.Id).Where(at.ContainsKey)).ToList();
        bool ring = m.Ring > 0;
        return new([.. ids.Select(id => Button(m, id))], [.. ids.Select(id => new MouseSpot(id, at[id].At, at[id].Side, at[id].LineY, at[id].Side == LabelSide.Left ? 60 : 900))],
        [
            .. ring ? [new MouseShape(Ellipse(x, y, 134, 134), Shell, Edge)] : Array.Empty<MouseShape>(),
            new(Ellipse(x, y, 86, 86), ring ? Small : Shell, Edge),
            .. ids.Select(id => new MouseShape(Ellipse(at[id].At.X, at[id].At.Y, 15, 15), ring && id.StartsWith("Wheel") ? Shell : Small, Edge))
        ], [], [], new Rect(x - 134, y - 134, 268, 268));
    }
}

/// <summary>A keypad with a knob, or a pedal.</summary>
public sealed class PanelIcon : DeviceIcon
{
    static readonly IBrush Light = Brush("#A9B2BD"), Dark = Brush("#3B4450"), Color = Brush("#5B9DF5");
    PanelModel? _model;

    public PanelIcon() => (Width, Height) = (IconHeight, IconHeight);

    public void Show(PanelModel? model)
    {
        if (model == _model) return;
        _model = model;
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        if (_model is { Keys: [{ Id: "Dialpressed" }] })
        {
            dc.DrawEllipse(Light, null, new Point(30, 30), 25, 25);
            dc.DrawEllipse(Dark, null, new Point(30, 30), 18, 18);
            dc.DrawEllipse(Color, null, new Point(30, 18), 3.5, 3.5);
            return;
        }
        if (_model?.Name.Contains("pedal") == true)
        {
            dc.DrawRectangle(Light, null, new Rect(4, 12, 52, 38), 7, 7);
            for (int i = 0; i < 3; i++) dc.DrawRectangle(i == 1 ? Color : Dark, null, new Rect(9 + i * 15, 18, 12, 26), 3, 3);
            return;
        }
        dc.DrawRectangle(Light, null, new Rect(7, 4, 46, 52), 7, 7);
        for (int i = 0; i < 9; i++) dc.DrawRectangle(i == 2 ? Color : Dark, null, new Rect(12 + i % 3 * 13, 11 + i / 3 * 14, 10, 10), 2.5, 2.5);
    }
}
