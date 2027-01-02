using Avalonia;
using DeviceMacro.Core;
using static DeviceMacro.App.MouseLook;

namespace DeviceMacro.App;

/// <summary>How the three parts of a G27 look.</summary>
public static class G27Look
{
    static readonly Point Hub = new(570, 218);

    /// <summary>By itself each button and pedal is what it is for games, so its default is its own name.</summary>
    static MouseLook Make(IReadOnlyList<MouseSpot> spots, IReadOnlyList<MouseShape> shapes, Rect area) =>
        new([.. spots.Select(s => G27.Find(s.Id).Name is var name ? new DeviceButton(s.Id, name, name) : null!)], spots, shapes, [], [], area);

    public static readonly MouseLook Wheel = Make(
    [
        new("PaddleLeft", new(462, 150), LabelSide.Left, 60, 60),
        new("Left1", new(494, 178), LabelSide.Left, 140, 60),
        new("Left2", new(486, 214), LabelSide.Left, 220, 60),
        new("Left3", new(496, 250), LabelSide.Left, 300, 60),
        new("PaddleRight", new(678, 150), LabelSide.Right, 60, 900),
        new("Right1", new(646, 178), LabelSide.Right, 140, 900),
        new("Right2", new(654, 214), LabelSide.Right, 220, 900),
        new("Right3", new(644, 250), LabelSide.Right, 300, 900)
    ],
    [
        // The rim, its opening, the paddles behind, the spokes, the hub and the six buttons.
        new(Ellipse(Hub.X, Hub.Y, 196, 196), Grip, Edge),
        new(Ellipse(Hub.X, Hub.Y, 160, 160), Brush("#0E1012"), Edge),
        new(G("M 446,120 C 440,146 444,170 452,190 L 480,180 L 480,130 Z"), Small, Edge),
        new(G("M 694,120 C 700,146 696,170 688,190 L 660,180 L 660,130 Z"), Small, Edge),
        new(G("M 412,196 L 500,150 L 640,150 L 728,196 L 728,240 L 640,276 L 594,286 L 592,378 L 548,378 L 546,286 L 500,276 L 412,240 Z"), Shell, Edge),
        new(Ellipse(Hub.X, Hub.Y, 54, 54), Cap, Edge),
        new(R(482, 170, 24, 16, 6), Small, Edge), new(R(474, 206, 24, 16, 6), Small, Edge), new(R(484, 242, 24, 16, 6), Small, Edge),
        new(R(634, 170, 24, 16, 6), Small, Edge), new(R(642, 206, 24, 16, 6), Small, Edge), new(R(632, 242, 24, 16, 6), Small, Edge)
    ], new Rect(370, 18, 400, 400));

    static readonly string[] Reds = ["Red1", "Red2", "Red3", "Red4"], Pad = ["PadUp", "PadLeft", "PadRight", "PadDown"], Blacks = ["Black1", "Black2", "Black3", "Black4"],
        Gears = ["Gear1", "Gear2", "Gear3", "Gear4", "Gear5", "Gear6", "Reverse"];
    static readonly Point[] PadAt = [new(478, 108), new(456, 130), new(500, 130), new(478, 152)], BlackAt = [new(662, 108), new(640, 130), new(684, 130), new(662, 152)],
        GearAt = [new(510, 262), new(510, 366), new(570, 262), new(570, 366), new(630, 262), new(630, 366), new(690, 366)];
    static Point RedAt(int i) => new(498 + i * 48, 200);

    static IEnumerable<MouseSpot> ShifterSpots()
    {
        for (int i = 0; i < 4; i++) yield return new(Blacks[i], BlackAt[i], LabelSide.Top, 40, 300 + i switch { 0 => 1, 1 => 0, _ => i } * 196);
        for (int i = 0; i < 4; i++) yield return new(Pad[i], PadAt[i], LabelSide.Left, 110 + i * 44, 30);
        for (int i = 0; i < 4; i++) yield return new(Reds[i], RedAt(i), LabelSide.Left, 286 + i * 44, 30);
        for (int i = 0; i < 7; i++) yield return new(Gears[i], GearAt[i], LabelSide.Right, 110 + i * 50, 930);
    }

    public static readonly MouseLook Shifter = Make([.. ShifterSpots()],
    [
        new(R(420, 76, 300, 346, 22), Shell, Edge),
        new(G("M 468,92 h 20 v 28 h 28 v 20 h -28 v 28 h -20 v -28 h -28 v -20 h 28 Z"), Small, Edge),
        .. BlackAt.Select(p => new MouseShape(Ellipse(p.X, p.Y, 13, 13), Dark, Edge)),
        .. Enumerable.Range(0, 4).Select(i => new MouseShape(Ellipse(RedAt(i).X, RedAt(i).Y, 13, 13), Brush("#8E2A2A"), Edge)),
        // The gate that the lever moves in.
        new(R(480, 236, 236, 158, 14), Dark, Edge),
        new(G("M 510,262 V 366 M 570,262 V 366 M 630,262 V 366 M 510,314 H 690 V 366"), null!, new Avalonia.Media.Pen(Small, 8))
    ], new Rect(420, 76, 300, 346));

    public static readonly MouseLook Pedals = Make(
    [
        new("Clutch", new(400, 190), LabelSide.Left, 80, 60),
        new("Brake", new(570, 190), LabelSide.Top, 40, 480),
        new("Throttle", new(740, 200), LabelSide.Right, 80, 900)
    ],
    [
        new(G("M 300,310 L 840,310 L 880,410 L 260,410 Z"), Shell, Edge),
        new(R(392, 220, 16, 130, 4), Dark, Edge), new(R(562, 220, 16, 130, 4), Dark, Edge), new(R(732, 240, 16, 110, 4), Dark, Edge),
        new(R(356, 130, 88, 110, 12), Small, Edge), new(R(526, 130, 88, 110, 12), Small, Edge), new(R(706, 110, 68, 170, 12), Small, Edge)
    ], new Rect(260, 100, 620, 310));
}

/// <summary>How the SideWinder X4 looks: S-keys down the left side, and the bank and record keys above them.</summary>
public static class SideWinderLook
{
    const double Left = 316, Top = 176, Step = 36;

    static IEnumerable<MouseShape> Keys()
    {
        yield return new(R(286, 92, 800, 304, 16), Shell, Edge);
        for (int i = 0; i < 6; i++) yield return new(R(Left - 17, Top - 14 + i * Step, 34, 29, 5), Small, Edge);
        yield return new(Ellipse(Left, 128, 15, 15), Small, Edge);
        yield return new(Ellipse(Left + 56, 128, 15, 15), Brush("#8E2A2A"), Edge);
        // The ordinary keys, which are only for show.
        for (int row = 0; row < 6; row++)
            for (int i = 0; i < 20; i++)
                if (row != 5 || i is <= 3 or >= 9) yield return new(R(352 + i * 36, Top - 14 + row * Step, 31, 29, 4), Cap, null);
        yield return new(R(352 + 4 * 36, Top - 14 + 5 * Step, 5 * 36 - 5, 29, 4), Cap, null);
    }

    public static readonly MouseLook Look = new([.. SideWinder.Controls.Select(c => new DeviceButton(c.Id, c.Name, "Nothing"))],
    [
        new("Bank", new(Left, 128), LabelSide.Top, 52, 226), new("Record", new(Left + 56, 128), LabelSide.Top, 52, 426),
        .. Enumerable.Range(0, 6).Select(i => new MouseSpot($"S{i + 1}", new(Left, Top + i * Step), LabelSide.Left, 110 + i * 52, 30))
    ], [.. Keys()], [], [], new Rect(286, 92, 800, 304));
}

/// <summary>How the left end of the older K95 RGB looks: three blocks of six G-keys, and M-keys above them.</summary>
public static class OldK95Look
{
    static Point G(int i) => new(440 + i % 3 * 58, 146 + i / 3 * 42 + i / 6 * 12);
    static Point M(int i) => new(440 + i * 58, 100);

    static IEnumerable<MouseShape> Keys()
    {
        yield return new(R(404, 76, 500, 336, 14), Shell, Edge);
        for (int i = 0; i < 18; i++) yield return new(R(G(i).X - 18, G(i).Y - 17, 36, 34, 5), Small, Edge);
        for (int i = 0; i < 4; i++) yield return new(R(M(i).X - 18, M(i).Y - 9, 36, 18, 4), Small, Edge);
        // The first ordinary keys, which are only for show.
        for (int row = 0; row < 6; row++)
            for (int i = 0; i < 6; i++) yield return new(R(622 + i * 45, 129 + row * 46, 39, 38, 4), Cap, null);
    }

    static IEnumerable<MouseSpot> Spots()
    {
        // Each row has two labels on one side and one on the other, in turns, so that nine fit on both sides.
        // The one further away from its label comes first, and lower down also sits a little higher, so that its line does not go over the other.
        int[] left = [1, 2, 4, 8, 7, 10, 14, 13, 16], right = [3, 5, 6, 9, 11, 12, 15, 17, 18];
        Point At(int n) => n is 14 or 17 ? G(n - 1) - new Point(0, 10) : G(n - 1);
        for (int i = 0; i < 9; i++) yield return new($"G{left[i]}", At(left[i]), LabelSide.Left, 44 + i * 44, 20);
        for (int i = 0; i < 9; i++) yield return new($"G{right[i]}", At(right[i]), LabelSide.Right, 44 + i * 44, 940);
        for (int i = 0; i < 4; i++) yield return new(OldK95.MKeys[i], M(i), LabelSide.Top, 40, 206 + i * 184);
    }

    public static readonly MouseLook Look = new([.. OldK95.GKeys.Concat(OldK95.MKeys).Select(id => new DeviceButton(id, $"{id} key", "Nothing"))], [.. Spots()], [.. Keys()], [], [], new Rect(404, 76, 500, 336));
}

/// <summary>How the Scimitar looks: from above, and its side with the twelve buttons.</summary>
public static class ScimitarLook
{
    static Point Side(int i) => new(570 + i / 3 * 62, 250 - i % 3 * 46);

    static IEnumerable<MouseShape> Shapes()
    {
        yield return new(G("M 300,70 C 330,52 400,52 430,70 C 452,110 456,190 450,270 C 446,350 420,392 365,392 C 306,392 284,350 280,270 C 274,190 278,110 300,70 Z"), Shell, Edge);
        yield return new(G("M 365,58 V 200"), null!, new Avalonia.Media.Pen(PictureTone.Ink("#4A515A"), 2));
        yield return new(R(354, 84, 22, 46, 10), Wheel, Edge);
        yield return new(R(352, 142, 26, 22, 5), Small, Edge);
        yield return new(R(352, 172, 26, 22, 5), Small, Edge);
        // The side, with the front of the mouse on the left.
        yield return new(G("M 490,300 C 496,190 550,110 670,104 C 790,98 890,170 920,300 Z"), Shell, Edge);
        yield return new(R(536, 134, 254, 142, 14), Dark, Edge);
        for (int i = 0; i < 12; i++) yield return new(R(Side(i).X - 25, Side(i).Y - 18, 50, 36, 6), Small, Edge);
    }

    static IEnumerable<MouseSpot> Spots()
    {
        yield return new(Scimitar.DpiUp, new(365, 153), LabelSide.Left, 120, 40);
        yield return new(Scimitar.DpiDown, new(365, 183), LabelSide.Left, 200, 40);
        // The top row has its labels above. The others are on the right, in an order that keeps their lines apart.
        for (int i = 0; i < 4; i++) yield return new($"Side{i * 3 + 3}", Side(i * 3 + 2), LabelSide.Top, 40, 380 + i * 186);
        int[] rest = [2, 5, 8, 11, 10, 7, 4, 1];
        for (int i = 0; i < 8; i++) yield return new($"Side{rest[i]}", Side(rest[i] - 1) + new Point(0, rest[i] == 11 ? 8 : 0), LabelSide.Right, 96 + i * 44, 946);
    }

    public static readonly MouseLook Look = new([.. Scimitar.Controls.Select(c => new DeviceButton(c.Id, c.Name, c.Default))], [.. Spots()], [.. Shapes()], [], [], new Rect(280, 54, 640, 338));
}
