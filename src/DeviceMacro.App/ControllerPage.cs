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
    public override string Title => "Game controller";
    public override DeviceIcon Icon { get; } = new ControllerIcon();

    public ControllerPage(AppModel model, ControllerSession session) : base(model, session, DeviceIds.Controller, ("Controller", ControllerLook.Look), ("Back and pads", ControllerLook.Back))
    {
        var quiet = new CheckBox { Content = "Stop the Steam Controller from working as a mouse and keyboard while DeviceMacro uses it", IsChecked = model.Config.SteamQuiet };
        quiet.IsCheckedChanged += (_, _) =>
        {
            model.Config.SteamQuiet = session.Quiet = quiet.IsChecked == true;
            model.Touch();
        };
        Info.Children.AddRange([Ui.Hint("Press a button on the controller to find it here. Games go on seeing the buttons too. The names are the ones of PlayStation and Xbox. A Switch Pro controller goes by the place of the button, so its B is Cross / A."), quiet]);
        void Update() => quiet.IsVisible = session.Status.Connected && session.IsSteam;
        session.StatusChanged += _ => Dispatcher.UIThread.Post(Update);
        Update();
    }
}

/// <summary>How a game controller looks from above. The same picture is for all of them.</summary>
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

    static IReadOnlyList<DeviceButton> Buttons(IEnumerable<(GamepadButton Button, string Name)> which) => [.. which.Select(b => new DeviceButton(b.Button.ToString(), b.Name, "Nothing"))];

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

    /// <summary>What only some controllers have. The back buttons are drawn where the fingers are, as if seen through the controller.</summary>
    public static readonly MouseLook Back = new(Buttons(Controllers.Extras),
    [
        Left(GamepadButton.L4, 372, 226, 2), Left(GamepadButton.L5, 362, 282, 4), Left(GamepadButton.PadLeft, 500, 232, 6),
        Right(GamepadButton.R4, 768, 226, 2), Right(GamepadButton.R5, 778, 282, 4), Right(GamepadButton.PadRight, 640, 232, 6),
        Spot(GamepadButton.Quick, 570, 140, LabelSide.Top, 40, 480)
    ],
    [
        new(Body, Shell, Edge),
        new(R(360, 204, 24, 44, 8), Small, Edge), new(R(350, 260, 24, 44, 8), Small, Edge), new(R(756, 204, 24, 44, 8), Small, Edge), new(R(766, 260, 24, 44, 8), Small, Edge),
        new(R(458, 190, 84, 84, 14), Dark, Edge), new(R(598, 190, 84, 84, 14), Dark, Edge), new(R(554, 131, 32, 18, 8), Small, Edge)
    ], [], [], new Rect(310, 46, 520, 330));
}

/// <summary>A game controller in small: its outline, the arrows and the four buttons.</summary>
public sealed class ControllerIcon : DeviceIcon
{
    static readonly IBrush Shell = Brush("#2A2E34"), Light = Brush("#A9B2BD");
    static readonly IPen Outline = new Pen(Light, 2.5);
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
