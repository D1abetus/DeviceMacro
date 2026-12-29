using Avalonia;
using DeviceMacro.Core;
using static DeviceMacro.App.MouseLook;

namespace DeviceMacro.App;

/// <summary>How the MX Masters look.</summary>
public static class MxLook
{
    // The view from above starts at x 0 and the one from the side at x 690.
    static readonly MouseSpot[] Spots =
    [
        new("Left", new(322, 122), LabelSide.Left, 56, 40),
        new(MxMaster4.ThumbForward, new(273, 196), LabelSide.Left, 130, 40),
        new(MxMaster4.ThumbBack, new(270, 228), LabelSide.Left, 204, 40),
        new(MxMaster4.WheelUp, new(378, 84), LabelSide.Top, 32, 288),
        new("Middle", new(378, 112), LabelSide.Right, 56, 490),
        new("Right", new(432, 128), LabelSide.Right, 112, 490),
        new(MxMaster4.WheelDown, new(378, 140), LabelSide.Right, 168, 490),
        new("WheelMode", new(378, 188), LabelSide.Right, 224, 490),
        new("Gesture", new(994, 156), LabelSide.Left, 94, 716),
        new("Forward", new(999, 200), LabelSide.Left, 162, 716),
        new("Back", new(1005, 246), LabelSide.Left, 230, 716),
        new("Haptic", new(955, 246), LabelSide.Left, 298, 716)
    ];

    static readonly MouseShape[] FromAbove =
    [
        // Thumb rest, thumb wheel, shell, palm, the two main buttons, the middle strip, the wheel and its button.
        new(G("M 288,196 C 262,214 242,244 236,280 C 230,318 244,346 276,352 L 320,360 L 320,196 Z"), Grip, Edge),
        new(R(260, 180, 26, 66, 11), Small, Edge),
        new(G("M 296,92 C 304,62 336,46 380,44 C 426,44 458,58 468,90 C 480,136 488,200 486,264 C 484,340 456,420 384,424 C 322,424 290,380 280,320 C 274,262 282,150 296,92 Z"), Shell, Edge),
        new(G("M 284,236 C 330,214 432,212 486,240 C 488,330 460,412 384,416 C 326,416 296,374 287,318 C 283,292 283,262 284,236 Z"), Cap, null),
        new(G("M 300,94 C 306,68 330,54 360,50 L 360,212 C 330,214 306,220 285,230 C 284,184 290,136 300,94 Z"), Cap, Groove),
        new(G("M 396,49 C 432,50 456,62 464,92 C 474,132 484,184 485,234 C 460,220 428,213 396,212 Z"), Cap, Groove),
        new(R(360, 48, 36, 164, 6), Dark, Edge),
        new(R(365, 70, 26, 84, 10), Wheel, Edge),
        new(R(367, 172, 22, 32, 8), Small, Edge)
    ];

    static readonly MouseShape[] FromSide =
    [
        // The main wheel, body, top shell, thumb rest with the haptic panel, thumb wheel, then the three thumb buttons.
        new(Ellipse(1033, 92, 13, 26), Wheel, Edge),
        new(G("M 958,46 C 990,38 1020,52 1038,84 C 1070,140 1092,200 1090,262 C 1088,326 1050,392 992,410 C 960,414 944,398 938,368 C 926,300 924,120 938,66 C 942,54 948,48 958,46 Z"), Shell, Edge),
        new(G("M 1000,52 C 1016,58 1028,70 1036,86 C 1066,140 1088,200 1086,262 C 1084,320 1052,380 1004,402 C 1036,340 1050,290 1046,236 C 1042,170 1026,100 1000,52 Z"), Cap, Groove),
        new(G("M 932,128 C 950,140 972,150 978,176 C 984,220 984,270 976,312 C 970,340 954,352 936,350 C 926,290 926,190 932,128 Z"), Grip, Edge),
        new(G("M 940,196 C 958,196 968,206 970,226 C 972,250 971,274 966,292 C 960,304 950,308 940,306 C 936,270 936,232 940,196 Z"), Cap, Groove),
        new(R(1016, 158, 16, 72, 8), Small, Edge),
        new(G("M 984,138 C 992,132 1000,134 1002,142 L 1006,172 C 1002,178 994,180 988,177 Z"), Small, Groove),
        new(G("M 989,184 C 995,180 1003,180 1008,184 L 1011,216 C 1006,221 998,222 992,220 Z"), Small, Groove),
        new(G("M 993,228 C 999,224 1007,224 1012,228 C 1016,246 1016,258 1013,268 C 1008,273 1000,273 995,268 Z"), Small, Groove)
    ];

    /// <summary>The older ones have the gesture button in the thumb rest, where the newest has the haptic panel.</summary>
    static MouseLook Older(bool thumbWheel) => Look with
    {
        Spots = [.. Spots.Where(s => s.Id is not ("Haptic" or "Gesture") && (thumbWheel || s.Id is not (MxMaster4.ThumbForward or MxMaster4.ThumbBack))), new("Gesture", new(955, 246), LabelSide.Left, 298, 716)],
        FromSide = [.. FromSide.Where((_, i) => i != TopThumbButton)]
    };

    static MouseLook? _three, _two;
    public static MouseLook Of(MxModel model) => model.Haptic ? Look : model.ThumbWheel ? _three ??= Older(true) : _two ??= Older(false);

    const int TopThumbButton = 6;

    public static readonly MouseLook Look = new([.. MxMaster4.Controls.Select(c => new DeviceButton(c.Id, c.Name, c.Default, c.Locked))], Spots, FromAbove, FromSide,
        [.. Enumerable.Range(0, 13).Select(i => (new Point(367, 76 + i * 6), 22.0)), .. Enumerable.Range(0, 10).Select(i => (new Point(262, 187 + i * 6), 14.0))], new Rect(230, 41, 260, 386));
}
