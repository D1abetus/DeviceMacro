using Avalonia;
using DeviceMacro.Core;
using static DeviceMacro.App.MouseLook;

namespace DeviceMacro.App;

/// <summary>How the G900 and the G PRO Wireless look. Both are the same on the left and on the right.</summary>
public static class SymmetricLook
{
    static readonly MouseShape[] Body =
    [
        // Shell, palm, the two main buttons, the middle strip and the wheel, then the side buttons.
        new(G("M 368,50 C 412,50 444,60 450,92 C 456,132 448,180 450,222 C 454,270 466,310 460,350 C 450,406 410,428 368,428 C 326,428 286,406 276,350 C 270,310 282,270 286,222 C 288,180 280,132 286,92 C 292,60 324,50 368,50 Z"), Shell, Edge),
        new(G("M 290,226 C 330,248 406,248 446,226 C 450,280 458,310 452,346 C 442,396 406,416 368,416 C 330,416 294,396 284,346 C 278,310 286,280 290,226 Z"), Cap, null),
        new(G("M 350,54 C 320,56 298,66 294,92 C 288,132 294,180 292,220 C 310,230 330,236 350,238 Z"), Cap, Groove),
        new(G("M 386,54 C 416,56 438,66 442,92 C 448,132 442,180 444,220 C 426,230 406,236 386,238 Z"), Cap, Groove),
        new(R(350, 53, 36, 190, 6), Dark, Edge),
        new(R(356, 84, 24, 76, 9), Wheel, Edge),
        new(R(277, 136, 11, 46, 5), Small, Groove),
        new(R(277, 188, 11, 46, 5), Small, Groove),
        new(R(448, 136, 11, 46, 5), Small, Groove),
        new(R(448, 188, 11, 46, 5), Small, Groove)
    ];
    /// <summary>Without the buttons on the sides, for mice that have them elsewhere, and then those of the left side.</summary>
    internal static readonly MouseShape[] PlainBody = Body[..^4], LeftButtons = Body[^4..^2];
    internal static readonly (Point, double)[] Grooves = [.. Enumerable.Range(0, 12).Select(i => (new Point(358, 90 + i * 6), 20.0))];
    static readonly Rect Area = new(270, 45, 196, 388);

    static readonly MouseSpot[] Common =
    [
        new(G502X.Left, new(318, 110), LabelSide.Left, 56, 40),
        new("Forward", new(282, 159), LabelSide.Left, 176, 40),
        new("Back", new(282, 211), LabelSide.Left, 232, 40),
        new("Right", new(418, 110), LabelSide.Right, 112, 480),
        new("Middle", new(368, 122), LabelSide.Right, 56, 480),
        new("RightForward", new(454, 159), LabelSide.Right, 176, 480),
        new("RightBack", new(454, 211), LabelSide.Right, 232, 480)
    ];

    static IReadOnlyList<DeviceButton> Buttons(string model) => [.. G502X.Models.First(m => m.Name == model).Controls.Select(c => new DeviceButton(c.Id, c.Name, c.Default, c.Id == G502X.Left))];

    internal static readonly MouseShape[] G900Side =
    [
        // The body from the left, its top shell, then the two buttons of this side.
        new(Ellipse(1048, 104, 13, 24), Wheel, Edge),
        new(G("M 992,24 C 1012,30 1030,62 1046,100 C 1064,150 1076,200 1074,240 C 1072,280 1064,310 1050,338 C 1034,376 1010,398 976,402 C 956,390 950,352 942,330 C 930,300 930,250 934,200 C 938,150 950,84 992,24 Z"), Shell, Edge),
        new(G("M 992,26 C 1008,60 1030,110 1040,160 C 1050,214 1050,270 1036,330 C 1062,306 1074,270 1072,232 C 1068,180 1048,110 1032,80 C 1020,54 1006,32 992,26 Z"), Cap, Groove),
        new(G("M 980,120 L 998,116 C 1006,138 1010,160 1012,182 L 994,186 C 986,164 982,142 980,120 Z"), Small, Groove),
        new(G("M 995,194 L 1013,190 C 1018,214 1020,238 1020,260 L 1002,262 C 998,240 996,216 995,194 Z"), Small, Groove)
    ];

    public static readonly MouseLook G900 = new(Buttons("G900"),
    [
        .. Common.Where(s => s.Id is not ("Forward" or "Back")),
        new("TiltLeft", new(351, 122), LabelSide.Left, 112, 40),
        new("TiltRight", new(385, 122), LabelSide.Right, 288, 480),
        new("DpiDown", new(361, 200), LabelSide.Left, 176, 40),
        new("DpiUp", new(375, 200), LabelSide.Top, 30, 278),
        new("Forward", new(996, 150), LabelSide.Left, 150, 716),
        new("Back", new(1008, 226), LabelSide.Left, 226, 716)
    ], [.. Body, new(R(354, 180, 13, 40, 5), Small, Edge), new(R(369, 180, 13, 40, 5), Small, Edge)], G900Side, Grooves, Area);

    internal static readonly MouseShape[] Underside =
    [
        // The bottom with its feet, the sensor, the power switch and the round DPI button.
        new(G("M 1000,50 C 1044,50 1076,60 1082,92 C 1088,132 1080,180 1082,222 C 1086,270 1098,310 1092,350 C 1082,406 1042,428 1000,428 C 958,428 918,406 908,350 C 902,310 914,270 918,222 C 920,180 912,132 918,92 C 924,60 956,50 1000,50 Z"), Grip, Edge),
        new(R(950, 62, 100, 22, 9), Dark, Edge),
        new(G("M 926,340 C 940,392 968,412 1000,412 C 1032,412 1060,392 1074,340 C 1050,372 1030,384 1000,384 C 970,384 950,372 926,340 Z"), Dark, Edge),
        new(Ellipse(1000, 210, 20, 20), Dark, Edge),
        new(R(944, 262, 22, 40, 10), Small, Edge),
        new(Ellipse(1044, 280, 14, 14), Small, Edge)
    ];

    public static readonly MouseLook GPro = new(Buttons("G PRO Wireless"), [.. Common, new("DpiCycle", new(1044, 280), LabelSide.Left, 150, 716)], Body, Underside, Grooves, Area);
}

/// <summary>How the M705 looks.</summary>
public static class MarathonLook
{
    static readonly MouseShape[] FromAbove =
    [
        // Thumb rest, shell, the two main buttons, the middle strip, the wheel and the button behind it.
        new(G("M 300,190 C 272,206 256,240 254,276 C 252,308 266,330 290,334 L 316,340 L 320,190 Z"), Grip, Edge),
        new(G("M 306,92 C 316,62 340,50 380,48 C 424,48 450,62 458,94 C 470,150 478,210 476,262 C 472,350 446,424 380,426 C 326,424 300,384 292,330 C 286,260 290,150 306,92 Z"), Shell, Edge),
        new(G("M 310,96 C 318,68 336,56 362,53 L 362,208 C 334,210 312,214 295,222 C 296,180 300,136 310,96 Z"), Cap, Groove),
        new(G("M 396,52 C 430,54 448,68 454,96 C 464,140 470,184 471,222 C 446,212 422,208 396,208 Z"), Cap, Groove),
        new(R(362, 50, 34, 160, 6), Dark, Edge),
        new(R(367, 72, 24, 78, 9), Wheel, Edge),
        new(R(369, 166, 20, 26, 7), Small, Edge)
    ];

    static readonly MouseShape[] FromSide =
    [
        // The body from the left, top shell, thumb rest, then the two side buttons.
        new(Ellipse(1034, 98, 13, 25), Wheel, Edge),
        new(G("M 962,52 C 992,42 1018,56 1036,90 C 1066,144 1086,200 1084,260 C 1082,322 1046,388 992,404 C 960,408 944,392 938,364 C 926,300 926,124 942,70 C 946,58 952,54 962,52 Z"), Shell, Edge),
        new(G("M 1000,56 C 1016,62 1026,74 1034,90 C 1060,142 1080,200 1078,260 C 1076,316 1048,372 1002,396 C 1032,336 1044,288 1040,236 C 1036,172 1024,104 1000,56 Z"), Cap, Groove),
        new(G("M 934,132 C 952,144 970,154 976,178 C 982,220 982,266 974,306 C 968,332 954,344 938,342 C 928,286 928,192 934,132 Z"), Grip, Edge),
        new(G("M 986,134 C 994,128 1002,130 1004,138 L 1010,184 C 1004,190 996,192 990,188 Z"), Small, Groove),
        new(G("M 992,196 C 998,192 1006,192 1011,196 L 1016,244 C 1010,250 1002,250 996,246 Z"), Small, Groove)
    ];

    static readonly MouseSpot[] Spots =
    [
        new("Left", new(326, 124), LabelSide.Left, 56, 40),
        new(Marathon.TiltLeft, new(362, 112), LabelSide.Left, 130, 40),
        new(Marathon.TiltRight, new(396, 112), LabelSide.Right, 112, 490),
        new("Right", new(434, 124), LabelSide.Right, 168, 490),
        new("Middle", new(379, 179), LabelSide.Right, 224, 490),
        new("Forward", new(998, 160), LabelSide.Left, 110, 716),
        new("Back", new(1004, 220), LabelSide.Left, 180, 716),
        new(Marathon.Thumb, new(956, 248), LabelSide.Left, 250, 716)
    ];

    static MouseLook Make(IReadOnlyList<MxControl> controls) => new([.. controls.Select(c => new DeviceButton(c.Id, c.Name, c.Default, c.Locked))], [.. Spots.Where(s => controls.Any(c => c.Id == s.Id))],
        FromAbove, FromSide, [.. Enumerable.Range(0, 12).Select(i => (new Point(369, 78 + i * 6), 20.0))], new Rect(248, 43, 234, 388));

    static readonly MouseLook Old = Make(Marathon.OfOld), New = Make(Marathon.OfNew), Silent = Make(Marathon.OfSilent);
    public static MouseLook Of(IReadOnlyList<MxControl> controls) => controls == Marathon.OfSilent ? Silent : controls == Marathon.OfNew ? New : Old;
}
