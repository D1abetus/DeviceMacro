using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;
using static DeviceMacro.App.MouseLook;

namespace DeviceMacro.App;

/// <summary>The tab of a game controller whose buttons start macros.</summary>
public sealed class ControllerPage : BoxPage
{
    public override DeviceIcon Icon { get; } = new ControllerIcon();
    public override string Support => $"Steam Controller (2015): {DeviceScan.Support(true)}. Others: {DeviceScan.Support(false)}";

    static readonly (string, MouseLook)[] Common = [("Controller", ControllerLook.Look), ("Back and pads", ControllerLook.Back)], Old = [("Controller", ControllerLook.Steam2015)];
    const string Names = "Press a button on the controller to find it here. ";

    public ControllerPage(AppModel model, ControllerSession session) : base(model, session, "Game controller", ("Sticks as a mouse", new StickPanel(model, session.Device)), null, Common)
    {
        var quiet = new CheckBox { Content = "Stop the Steam Controller from working as a mouse and keyboard while DeviceMacro uses it", IsChecked = model.Config.SteamQuiet };
        quiet.IsCheckedChanged += (_, _) =>
        {
            model.Config.SteamQuiet = session.Quiet = quiet.IsChecked == true;
            model.Touch();
        };
        var games = new CheckBox { Content = "Let games see the Steam Controller as a game controller", IsChecked = model.Config.SteamInGames };
        games.IsCheckedChanged += (_, _) =>
        {
            model.Config.SteamInGames = session.PassOn = games.IsChecked == true;
            model.Touch();
        };
        var hint = Ui.Hint("");
        var inGames = Ui.Hint("");
        Info.Children.AddRange([hint, games, inGames, quiet]);
        // The first one shows the picture of the controller that was used last, also before it is connected.
        bool first = DeviceIds.KindOf(session.Device) == session.Device;
        ControllerKind? Last() => first ? model.Config.LastController : session.Kind ?? Enum.GetValues<ControllerKind>().FirstOrDefault(k => Controllers.TitleOf(k) == model.Config.KnownAs(session.Device)?.Model);
        void Update()
        {
            quiet.IsVisible = games.IsVisible = inGames.IsVisible = session.Status.Connected && session.IsSteam;
            inGames.Text = !session.PassOn ? "Its buttons only start what you have chosen for them."
                : session.PassProblem is { } problem ? $"Games can't see it yet. {problem}"
                : "Buttons, sticks and triggers work as themselves in games. If you play through Steam, switch this off, or games get every press twice.";
            if (first && session.Kind is { } kind && kind != model.Config.LastController)
            {
                model.Config.LastController = kind;
                model.Touch();
            }
            bool old = Last() == ControllerKind.Steam2015;
            hint.Text = Names + (Last() is ControllerKind.Steam or ControllerKind.Steam2015 ? "" : "Games go on seeing the buttons too. ") + (old ? "The left pad works as arrows: press it down at its edge."
                : "The names are the ones of PlayStation and Xbox. A Switch Pro controller goes by the place of the button, so its B is Cross / A. The same goes for 8BitDo controllers with Nintendo's names.");
            // A macro that is being edited stays open.
            if (!Buttons.IsOpen) Change(old ? Old : Common);
        }
        // A button or a macro can turn it too.
        session.QuietTurned += () => Dispatcher.UIThread.Post(() => quiet.IsChecked = session.Quiet);
        games.IsCheckedChanged += (_, _) => Update();
        session.PassChanged += () => Dispatcher.UIThread.Post(Update);
        Buttons.OpenChanged += Update;
        session.StatusChanged += _ => Dispatcher.UIThread.Post(Update);
        Update();
    }
}

/// <summary>How a game controller looks from above. The same picture is for all but the first Steam Controller.</summary>
public static class ControllerLook
{
    static readonly Geometry Body = G("M 420,78 C 460,66 500,84 520,88 L 620,88 C 640,84 680,66 720,78 C 770,92 806,190 822,290 C 832,356 800,384 768,366 C 736,346 716,304 690,290 L 450,290 C 424,304 404,346 372,366 C 340,384 308,356 318,290 C 334,190 370,92 420,78 Z");

    static IEnumerable<MouseShape> Shapes()
    {
        yield return new(R(400, 50, 80, 40, 10), Small, Edge);
        yield return new(R(660, 50, 80, 40, 10), Small, Edge);
        yield return new(Body, Shell, Edge);
        yield return new(R(516, 104, 108, 74, 8), Cap, Edge);
        yield return new(R(484, 116, 16, 26, 6), Small, Edge);
        yield return new(R(640, 116, 16, 26, 6), Small, Edge);
        yield return new(G("M 420,144 h 20 v 26 h 26 v 20 h -26 v 26 h -20 v -26 h -26 v -20 h 26 Z"), Small, Edge);
        foreach (var (x, y) in new[] { (710, 152), (738, 180), (682, 180), (710, 208) }) yield return new(Ellipse(x, y, 14, 14), Dark, Edge);
        foreach (int x in new[] { 502, 638 })
        {
            yield return new(Ellipse(x, 250, 34, 34), Dark, Edge);
            yield return new(Ellipse(x, 250, 22, 22), Cap, Edge);
        }
        yield return new(Ellipse(570, 250, 13, 13), Small, Edge);
    }

    static IReadOnlyList<DeviceButton> Buttons(IEnumerable<(GamepadButton Button, string Name)> which, Func<GamepadButton, string?>? own = null) => [.. which.Select(b => new DeviceButton(b.Button.ToString(), b.Name, own?.Invoke(b.Button) ?? (Controllers.OwnButton(null, b.Button) == null ? "Nothing" : b.Name)))];

    static MouseSpot Spot(GamepadButton b, double x, double y, LabelSide side, double lineY, double labelX) => new(b.ToString(), new(x, y), side, lineY, labelX);
    static MouseSpot Left(GamepadButton b, double x, double y, int row) => Spot(b, x, y, LabelSide.Left, 44 + row * 44, 60);
    static MouseSpot Right(GamepadButton b, double x, double y, int row) => Spot(b, x, y, LabelSide.Right, 44 + row * 44, 900);

    public static readonly MouseLook Look = new(Buttons(Controllers.Names),
    [
        // In an order that keeps the lines apart.
        Left(GamepadButton.L2, 440, 60, 0), Left(GamepadButton.L1, 440, 82, 1), Left(GamepadButton.Share, 492, 129, 2), Left(GamepadButton.Up, 430, 156, 3),
        Left(GamepadButton.Left, 406, 180, 4), Left(GamepadButton.Right, 454, 180, 5), Left(GamepadButton.Down, 430, 204, 6), Left(GamepadButton.L3, 502, 250, 7),
        Spot(GamepadButton.Touchpad, 570, 141, LabelSide.Top, 40, 480),
        Right(GamepadButton.R2, 700, 60, 0), Right(GamepadButton.R1, 700, 82, 1), Right(GamepadButton.Options, 648, 129, 2), Right(GamepadButton.Triangle, 710, 152, 3),
        Right(GamepadButton.Circle, 738, 180, 4), Right(GamepadButton.Square, 682, 180, 5), Right(GamepadButton.Cross, 710, 208, 6), Right(GamepadButton.R3, 638, 250, 7),
        Right(GamepadButton.Ps, 570, 250, 8)
    ], [.. Shapes()], [], [], new Rect(310, 46, 520, 330));

    static IEnumerable<MouseShape> SteamShapes()
    {
        yield return new(R(392, 40, 92, 40, 12), Small, Edge);
        yield return new(R(656, 40, 92, 40, 12), Small, Edge);
        yield return new(R(400, 66, 100, 30, 10), Cap, Edge);
        yield return new(R(640, 66, 100, 30, 10), Cap, Edge);
        yield return new(R(328, 250, 40, 84, 14), Small, Edge);
        yield return new(R(772, 250, 40, 84, 14), Small, Edge);
        yield return new(G("M 424,86 C 470,76 520,96 570,96 C 620,96 670,76 716,86 C 772,98 796,170 798,240 C 802,310 792,384 752,386 C 716,388 700,330 662,306 C 634,290 606,286 570,286 C 534,286 506,290 478,306 C 440,330 424,388 388,386 C 348,384 338,310 342,240 C 344,170 368,98 424,86 Z"), Shell, Edge);
        foreach (int x in new[] { 440, 700 })
        {
            yield return new(Ellipse(x, 164, 62, 62), Dark, Edge);
            yield return new(Ellipse(x, 164, 50, 50), Cap, Edge);
        }
        // The cross that is pressed into the left pad.
        yield return new(G("M 430,126 h 20 v 28 h 28 v 20 h -28 v 28 h -20 v -28 h -28 v -20 h 28 Z"), Dark, Edge);
        yield return new(Ellipse(570, 124, 17, 17), Small, Edge);
        yield return new(R(516, 114, 28, 20, 8), Small, Edge);
        yield return new(R(596, 114, 28, 20, 8), Small, Edge);
        yield return new(Ellipse(508, 252, 28, 28), Dark, Edge);
        yield return new(Ellipse(508, 252, 19, 19), Cap, Edge);
        foreach (var (x, y) in new[] { (640, 222), (668, 250), (612, 250), (640, 278) }) yield return new(Ellipse(x, y, 13, 13), Dark, Edge);
    }

    /// <summary>The first Steam Controller: two round pads, one stick, and a lever on the back of each grip. The buttons keep their ids, so macros follow to another controller.</summary>
    public static readonly MouseLook Steam2015 = new(Buttons([
        (GamepadButton.L2, "Left trigger"), (GamepadButton.L1, "Left bumper"), (GamepadButton.Up, "Left pad, up"), (GamepadButton.Left, "Left pad, left"), (GamepadButton.Right, "Left pad, right"),
        (GamepadButton.Down, "Left pad, down"), (GamepadButton.L3, "Stick pressed"), (GamepadButton.L4, "Left grip"), (GamepadButton.Share, "Back"), (GamepadButton.Ps, "Steam button"),
        (GamepadButton.Options, "Start"), (GamepadButton.R2, "Right trigger"), (GamepadButton.R1, "Right bumper"), (GamepadButton.PadRight, "Right pad pressed"), (GamepadButton.Triangle, "Y"),
        (GamepadButton.Circle, "B"), (GamepadButton.Square, "X"), (GamepadButton.Cross, "A"), (GamepadButton.R4, "Right grip")],
        // In games the left pad is the arrows, and the right one is the right stick.
        b => b switch { GamepadButton.Up => "Arrow up", GamepadButton.Down => "Arrow down", GamepadButton.Left => "Arrow left", GamepadButton.Right => "Arrow right", GamepadButton.PadRight => "Right stick pressed", _ => null }),
    [
        Left(GamepadButton.L2, 426, 52, 0), Left(GamepadButton.L1, 426, 80, 1), Left(GamepadButton.Share, 530, 124, 2), Left(GamepadButton.Up, 440, 136, 3), Left(GamepadButton.Left, 412, 164, 4),
        Left(GamepadButton.Right, 468, 164, 5), Left(GamepadButton.Down, 440, 192, 6), Left(GamepadButton.L3, 508, 252, 7), Left(GamepadButton.L4, 334, 292, 8),
        Spot(GamepadButton.Ps, 570, 124, LabelSide.Top, 40, 480),
        Right(GamepadButton.R2, 714, 52, 0), Right(GamepadButton.R1, 714, 80, 1), Right(GamepadButton.Options, 610, 124, 2), Right(GamepadButton.PadRight, 700, 164, 3), Right(GamepadButton.Triangle, 640, 222, 4),
        Right(GamepadButton.Circle, 668, 250, 5), Right(GamepadButton.Square, 612, 250, 6), Right(GamepadButton.Cross, 640, 278, 7), Right(GamepadButton.R4, 806, 307, 8)
    ], [.. SteamShapes()], [], [], new Rect(310, 36, 520, 356));

    /// <summary>What only some controllers have. The back buttons are drawn where the fingers are, as if seen through the controller.</summary>
    public static readonly MouseLook Back = new(Buttons(Controllers.Extras),
    [
        Left(GamepadButton.L4, 372, 226, 2), Left(GamepadButton.L5, 362, 282, 4), Left(GamepadButton.PadLeft, 500, 232, 6),
        Right(GamepadButton.R4, 768, 226, 4), Right(GamepadButton.R5, 778, 282, 6), Right(GamepadButton.PadRight, 640, 232, 8),
        Right(GamepadButton.CUp, 710, 122, 0), Right(GamepadButton.CRight, 738, 150, 1), Spot(GamepadButton.CLeft, 682, 150, LabelSide.Top, 40, 682), Right(GamepadButton.CDown, 710, 178, 3),
        Spot(GamepadButton.Quick, 570, 140, LabelSide.Top, 40, 480)
    ],
    [
        new(Body, Shell, Edge),
        new(R(360, 204, 24, 44, 8), Small, Edge), new(R(350, 260, 24, 44, 8), Small, Edge), new(R(756, 204, 24, 44, 8), Small, Edge), new(R(766, 260, 24, 44, 8), Small, Edge),
        new(R(458, 190, 84, 84, 14), Dark, Edge), new(R(598, 190, 84, 84, 14), Dark, Edge), new(R(554, 131, 32, 18, 8), Small, Edge),
        .. new[] { (710, 122), (738, 150), (682, 150), (710, 178) }.Select(p => new MouseShape(Ellipse(p.Item1, p.Item2, 12, 12), Dark, Edge))
    ], [], [], new Rect(310, 46, 520, 330));
}

/// <summary>A game controller in small: its outline, the arrows and the four buttons.</summary>
public sealed class ControllerIcon : DeviceIcon
{
    static readonly IBrush Shell = Brush("#2A2E34"), Light = Brush("#A9B2BD");
    static readonly IPen Outline = new Pen(Ui.Outline, 2.5);
    static readonly Geometry Body = G("M 22,10 C 30,7 36,12 40,12 L 48,12 C 52,12 58,7 66,10 C 76,14 84,36 85,46 C 86,56 78,58 72,52 L 63,42 L 25,42 L 16,52 C 10,58 2,56 3,46 C 4,36 12,14 22,10 Z"),
        Arrows = G("M 24,18 h 5 v 5 h 5 v 5 h -5 v 5 h -5 v -5 h -5 v -5 h 5 Z");

    public ControllerIcon() => (Width, Height) = (88, IconHeight);

    public override void Render(DrawingContext dc)
    {
        dc.DrawGeometry(Shell, Outline, Body);
        dc.DrawGeometry(Light, null, Arrows);
        foreach (var (x, y) in new (double, double)[] { (61.5, 19), (68, 25.5), (55, 25.5), (61.5, 32) }) dc.DrawEllipse(Light, null, new Point(x, y), 3, 3);
    }
}
