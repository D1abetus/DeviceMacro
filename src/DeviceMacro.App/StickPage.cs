using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;
using static DeviceMacro.App.MouseLook;

namespace DeviceMacro.App;

/// <summary>The tab of a wheel, shifter or flight stick other than a G27. Its buttons are in a plain box by their numbers, as many as the device has.</summary>
public sealed class StickPage : BoxPage
{
    const string Usual = "Wheel or flight stick";
    readonly AppModel _model;
    readonly StickSession _session;
    (StickModel? Model, int Count) _shown;

    public override DeviceIcon Icon { get; } = new StickIcon();
    public override string Title => _model.NameOf(_session.Device) ?? Usual;
    /// <summary>All of them are on the first tab, and the others tell only of themselves.</summary>
    public override IReadOnlyList<SupportedModel> Models
    {
        get
        {
            string? mine = Now?.Name;
            var all = DeviceIds.KindOf(_session.Device) != _session.Device ? [] : Sticks.Models.Select(m => m.Name).Append("Thrustmaster Sol-R throttle").ToList();
            if (mine != null && !all.Contains(mine)) all.Insert(0, mine);
            return [.. all.Select(name => new SupportedModel(name, DeviceScan.Support(false), name == mine))];
        }
    }

    StickModel? Now => _session.Model ?? Sticks.Of(_model.Config.KnownAs(_session.Device)?.Model);

    public StickPage(AppModel model, StickSession session) : base(model, session, Usual, StickLook.Of(ModelOf(model, session), 0))
    {
        (_model, _session) = (model, session);
        _shown = (Now, 0);
        Info.Children.Add(Ui.Hint("Press a button on the device to find it here. By default each button is itself in games, and games go on seeing it also when it has a macro. Levers, sticks and the steering can't start macros. A pedal starts its macro half way down."));
        void Update()
        {
            ((StickIcon)Icon).Show(Now?.IsWheel != false);
            // A macro that is being edited stays open.
            if (Buttons.IsOpen || _shown == (Now, _session.Count)) return;
            _shown = (Now, _session.Count);
            Change(StickLook.Of(Now, _session.Count));
        }
        session.StatusChanged += _ => Dispatcher.UIThread.Post(Update);
        session.Counted += () => Dispatcher.UIThread.Post(Update);
        Buttons.OpenChanged += Update;
        Update();
    }

    static StickModel? ModelOf(AppModel model, StickSession session) => session.Model ?? Sticks.Of(model.Config.KnownAs(session.Device)?.Model);
}

/// <summary>Draws the buttons of any wheel or stick as a box with two rows of eight at a time.</summary>
public static class StickLook
{
    const int AtOnce = 16;
    static readonly StickModel Any = new("", true, AtOnce);

    /// <param name="count">How many buttons the device has told, or zero when it has not.</param>
    public static (string Name, MouseLook Look)[] Of(StickModel? model, int count)
    {
        var m = model ?? Any;
        if (count == 0) count = m.Count;
        return [.. Enumerable.Range(0, (count + AtOnce - 1) / AtOnce).Select(i => Numbers(m, i * AtOnce + 1, Math.Min(count, (i + 1) * AtOnce))), (m.Pedals == null ? "D-pad" : "D-pad and pedals", Rest(m))];
    }

    static DeviceButton Button(StickModel m, string id) => m.NameOf(id) is var name ? new(id, name, name) : null!;

    static (string, MouseLook) Numbers(StickModel m, int from, int to)
    {
        static Point At(int i) => new(i % 2 == 0 ? 510 : 630, 58 + i / 2 * 46);
        var ids = Enumerable.Range(from, to - from + 1).Select(n => $"B{n}").ToList();
        return ($"{from}-{to}", new([.. ids.Select(id => Button(m, id))],
            [.. ids.Select((id, i) => new MouseSpot(id, At(i), i % 2 == 0 ? LabelSide.Left : LabelSide.Right, At(i).Y, i % 2 == 0 ? 60 : 900))],
            [new(R(440, 24, 260, 390, 22), Shell, Edge), .. ids.Select((_, i) => new MouseShape(Ellipse(At(i).X, At(i).Y, 17, 17), Small, Edge))], [], [], new Rect(440, 24, 260, 390)));
    }

    static MouseLook Rest(StickModel m)
    {
        var at = new Dictionary<string, (Point At, LabelSide Side, double LineY)>
        {
            ["PadUp"] = (new(500, 150), LabelSide.Left, 80), ["PadLeft"] = (new(462, 188), LabelSide.Left, 150), ["PadRight"] = (new(538, 188), LabelSide.Left, 220), ["PadDown"] = (new(500, 226), LabelSide.Left, 290),
            ["Clutch"] = (new(620, 160), LabelSide.Right, 100), ["Brake"] = (new(680, 188), LabelSide.Right, 180), ["Throttle"] = (new(740, 216), LabelSide.Right, 260)
        };
        var ids = m.Rest.Select(c => c.Id).ToList();
        return new([.. ids.Select(id => Button(m, id))], [.. ids.Select(id => new MouseSpot(id, at[id].At, at[id].Side, at[id].LineY, at[id].Side == LabelSide.Left ? 60 : 900))],
        [
            new(R(420, 96, 360, 190, 22), Shell, Edge),
            new(G("M 482,132 h 36 v 38 h 38 v 36 h -38 v 38 h -36 v -38 h -38 v -36 h 38 Z"), Small, Edge),
            .. ids.Where(G27.IsPedal).Select(id => new MouseShape(R(at[id].At.X - 20, 130, 40, 116, 9), Small, Edge))
        ], [], [], new Rect(420, 96, 360, 190));
    }
}

/// <summary>A steering wheel, or a flight stick on its base.</summary>
public sealed class StickIcon : DeviceIcon
{
    static readonly IBrush Light = Brush("#A9B2BD");
    static readonly IPen Rim = new Pen(Light, 7), Spoke = new Pen(Light, 6);
    static readonly Geometry Stick = G("M 26,6 C 34,3 42,6 42,14 L 38,42 L 28,42 L 24,16 C 23,11 23,8 26,6 Z M 16,44 H 50 L 56,56 H 10 Z");
    bool _wheel = true;

    public StickIcon() => (Width, Height) = (IconHeight, IconHeight);

    public void Show(bool wheel)
    {
        if (wheel == _wheel) return;
        _wheel = wheel;
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        if (!_wheel)
        {
            using var _ = dc.PushTransform(Matrix.CreateScale(IconHeight / 62, IconHeight / 62));
            dc.DrawGeometry(Light, null, Stick);
            return;
        }
        var c = new Point(IconHeight / 2, IconHeight / 2);
        double r = IconHeight / 2 - 5;
        dc.DrawEllipse(null, Rim, c, r, r);
        dc.DrawLine(Spoke, new(c.X - r, c.Y), new(c.X + r, c.Y));
        dc.DrawEllipse(Light, null, c, 9, 9);
    }
}
