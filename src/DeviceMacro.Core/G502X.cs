namespace DeviceMacro.Core;

/// <summary>What a mouse button does when nothing is set on it.</summary>
public enum BuiltIn { Click, TiltLeft, TiltRight, DpiShift, DpiDown, DpiUp, NextProfile, Wheel }

/// <summary>One button of the mouse. Native is the number Windows knows it by, or 0 when Windows has none.</summary>
public sealed record MouseControl(string Id, string Name, string Default, BuiltIn BuiltIn, byte Native = 0);

/// <summary>The buttons of the G502 X family, and how its stored profiles describe them.</summary>
public static class G502X
{
    public const string Left = "Left", WheelUp = "WheelUp", WheelDown = "WheelDown";

    /// <summary>The first eleven are in the order in which the mouse is expected to number them.</summary>
    public static readonly IReadOnlyList<MouseControl> Controls =
    [
        new(Left, "G1", "Left click", BuiltIn.Click, 1),
        new("Right", "G2", "Right click", BuiltIn.Click, 2),
        new("Middle", "G3", "Middle click", BuiltIn.Click, 3),
        new("Back", "G4", "Back", BuiltIn.Click, 4),
        new("Forward", "G5", "Forward", BuiltIn.Click, 5),
        new("DpiShift", "G6", "DPI shift", BuiltIn.DpiShift),
        new("DpiDown", "G7", "DPI down", BuiltIn.DpiDown),
        new("DpiUp", "G8", "DPI up", BuiltIn.DpiUp),
        new("Profile", "G9", "Next profile", BuiltIn.NextProfile),
        new("TiltLeft", "Wheel left", "Scroll left", BuiltIn.TiltLeft),
        new("TiltRight", "Wheel right", "Scroll right", BuiltIn.TiltRight),
        new(WheelUp, "Wheel up", "Scroll up", BuiltIn.Wheel),
        new(WheelDown, "Wheel down", "Scroll down", BuiltIn.Wheel)
    ];

    public const int ButtonCount = 11;

    public static MouseControl Find(string id) => Controls.First(c => c.Id == id);

    public const int PlusCable = 0xC095;
    /// <summary>The wired G502 X, and the cable connections of the PLUS and LIGHTSPEED.</summary>
    public static bool IsCable(int productId) => productId is PlusCable or 0xC098 or 0xC099;
    /// <summary>The radio ids of the PLUS and LIGHTSPEED.</summary>
    public static bool IsPaired(int model) => model is 0x4099 or 0x409F;
    public static bool IsReceiver(int productId) => productId is 0xC539 or 0xC53A or 0xC53D or 0xC53F or 0xC541 or 0xC545 or 0xC547 or 0xC54D;
    public static bool IsName(string name) => name.Contains("G502 X", StringComparison.OrdinalIgnoreCase);

    const int DpiAt = 3, ButtonsAt = 32;

    static string? FactoryButton(ReadOnlySpan<byte> b) => (b[0], b[1]) switch
    {
        (0x80, 1) => ((b[2] << 8) | b[3]) switch { 1 => Left, 2 => "Right", 4 => "Middle", 8 => "Back", 16 => "Forward", _ => null },
        (0x90, 1) => "TiltLeft",
        (0x90, 2) => "TiltRight",
        (0x90, 3) => "DpiUp",
        (0x90, 4) => "DpiDown",
        (0x90, 7) => "DpiShift",
        (0x90, 5 or 8 or 0x0A or 0x0C) => "Profile",
        _ => null
    };

    /// <summary>
    /// Which button each number means. The mouse's factory profile tells it, because every button has its own function there.
    /// Anything it leaves open follows the expected order.
    /// </summary>
    public static string[] Order(byte[]? factoryProfile, int count = ButtonCount)
    {
        count = Math.Clamp(count, 1, 16);
        var found = new string?[count];
        if (factoryProfile?.Length >= ButtonsAt + count * 4)
            for (int i = 0; i < count; i++)
            {
                var id = FactoryButton(factoryProfile.AsSpan(ButtonsAt + i * 4, 4));
                if (id != null && !found.Contains(id)) found[i] = id;
            }
        var expected = Controls.Take(ButtonCount).Select(c => c.Id).ToList();
        for (int i = 0; i < Math.Min(count, ButtonCount); i++)
            if (found[i] == null && !found.Contains(expected[i])) found[i] = expected[i];
        var rest = new Queue<string>(expected.Where(id => !found.Contains(id)));
        return found.Select(id => id ?? (rest.TryDequeue(out var next) ? next : "")).ToArray();
    }

    /// <summary>True when the buttons stored on the mouse are not the factory ones.</summary>
    public static bool ButtonsDiffer(byte[] a, byte[] b, int count) =>
        !a.AsSpan(ButtonsAt, count * 4).SequenceEqual(b.AsSpan(ButtonsAt, count * 4));

    /// <summary>The speeds stored in a profile, slowest first, and the one used while DPI shift is held.</summary>
    public static (int[] Steps, int Shift) ReadDpi(byte[]? profile)
    {
        (int[], int) standard = ([800, 1200, 1600, 2400, 3200], 400);
        if (profile == null || profile.Length < DpiAt + 10) return standard;
        var all = Enumerable.Range(0, 5).Select(i => profile[DpiAt + i * 2] | profile[DpiAt + 1 + i * 2] << 8).ToArray();
        bool Real(int d) => d is >= 100 and <= 25600;
        var steps = all.Where(Real).Distinct().Order().ToArray();
        if (steps.Length == 0) return standard;
        int shift = profile[2] < 5 && Real(all[profile[2]]) ? all[profile[2]] : steps[0];
        return (steps, shift);
    }
}
