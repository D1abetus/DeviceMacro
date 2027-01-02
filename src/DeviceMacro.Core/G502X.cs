namespace DeviceMacro.Core;

/// <summary>What a mouse button does when nothing is set on it.</summary>
public enum BuiltIn { Click, TiltLeft, TiltRight, DpiShift, DpiDown, DpiUp, NextProfile, Wheel, DpiCycle, AsStored }

/// <summary>One button of the mouse. Native is the number Windows knows it by, or 0 when Windows has none.</summary>
public sealed record MouseControl(string Id, string Name, string Default, BuiltIn BuiltIn, byte Native = 0);

/// <summary>One of Logitech's gaming mice. Cable and Paired are its ids on USB and on the radio, or 0 when it has none.</summary>
/// <param name="IsX">The others work the same way, but their stored lights are not known well enough for writing.</param>
/// <param name="Wheel">Whether programs can take the turning of the wheel.</param>
/// <param name="Own">Its buttons, when they are not those of a G502.</param>
public sealed record G502Model(string Name, int Cable, int Paired, bool IsX = false, bool Wheel = false, IReadOnlyList<MouseControl>? Own = null)
{
    public IReadOnlyList<MouseControl> Controls { get; } = [.. (Own ?? G502X.Controls).Where(c => Wheel || c.BuiltIn != BuiltIn.Wheel)];
    /// <summary>Its ids on USB in other versions.</summary>
    public int[] Also { get; init; } = [];
    /// <summary>How many buttons the mouse numbers. They come first in the list.</summary>
    public int ButtonCount => Controls.Count(c => c.BuiltIn != BuiltIn.Wheel);
}

/// <summary>The gaming mice this app knows, and how their stored profiles describe the buttons.</summary>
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

    // Where each number is on these two is from the pictures of the Piper project.
    static readonly IReadOnlyList<MouseControl> Sides =
    [
        new(Left, "Left button", "Left click", BuiltIn.Click, 1),
        new("Right", "Right button", "Right click", BuiltIn.Click, 2),
        new("Middle", "Wheel button", "Middle click", BuiltIn.Click, 3),
        new("Back", "Left side, back", "Back", BuiltIn.Click, 4),
        new("Forward", "Left side, front", "Forward", BuiltIn.Click, 5)
    ];
    static readonly MouseControl RightBack = new("RightBack", "Right side, back", "As the mouse has it", BuiltIn.AsStored),
        RightForward = new("RightForward", "Right side, front", "As the mouse has it", BuiltIn.AsStored);
    static readonly IReadOnlyList<MouseControl> OfG900 =
    [
        .. Sides, RightBack, RightForward,
        new("DpiDown", "Behind the wheel, left", "DPI down", BuiltIn.DpiDown),
        new("DpiUp", "Behind the wheel, right", "DPI up", BuiltIn.DpiUp),
        new("TiltLeft", "Wheel left", "Scroll left", BuiltIn.TiltLeft),
        new("TiltRight", "Wheel right", "Scroll right", BuiltIn.TiltRight)
    ];
    static readonly IReadOnlyList<MouseControl> OfGPro = [.. Sides, new("DpiCycle", "Button under the mouse", "Next DPI", BuiltIn.DpiCycle), RightBack, RightForward];

    static readonly MouseControl DpiButton = new("DpiCycle", "Behind the wheel", "Next DPI", BuiltIn.DpiCycle);
    /// <summary>The small ones with six buttons, in the order of libratbag and Piper.</summary>
    static readonly IReadOnlyList<MouseControl> OfSix = [.. Sides, DpiButton];
    static readonly IReadOnlyList<MouseControl> OfG402 =
    [
        .. Sides,
        new("DpiShift", "Left side, by the thumb tip", "DPI shift", BuiltIn.DpiShift),
        new("DpiDown", "Beside the left button, back", "DPI down", BuiltIn.DpiDown),
        new("DpiUp", "Beside the left button, front", "DPI up", BuiltIn.DpiUp)
    ];

    /// <summary>The button of this model, or of another one when this has none by that name.</summary>
    public static MouseControl Find(string id, G502Model? model = null) =>
        (model?.Controls ?? []).Concat(Controls).Concat(OfG900).Concat(OfGPro).First(c => c.Id == id);

    public const int PlusCable = 0xC095;
    public static readonly G502Model Plus = new("G502 X PLUS", PlusCable, 0x4099, true, true);
    public static readonly G502Model Lightspeed = new("G502 LIGHTSPEED", 0xC08D, 0x407F, Wheel: true);
    public static readonly G502Model[] Models =
    [
        Plus,
        new("G502 X LIGHTSPEED", 0xC098, 0x409F, true, true),
        new("G502 X", 0xC099, 0, true, true),
        new("G502 HERO", 0xC08B, 0),
        Lightspeed,
        new("G502 Proteus Spectrum", 0xC332, 0),
        new("G502 Proteus Core", 0xC07D, 0),
        new("G900", 0xC081, 0x4053, Own: OfG900),
        new("G903", 0xC086, 0x4067, Own: OfG900),
        new("G903 HERO", 0xC091, 0x4087, Own: OfG900),
        new("G703", 0xC087, 0x4070, Own: OfSix),
        new("G703 HERO", 0xC090, 0x4086, Own: OfSix),
        new("G PRO Wireless", 0xC088, 0x4079, Own: OfGPro),
        new("G305", 0, 0x4074, Own: OfSix),
        new("G203", 0xC092, 0, Own: OfSix) { Also = [0xC084, 0xC09D] },
        new("G403", 0xC083, 0, Own: OfSix) { Also = [0xC08F] },
        new("G403 Wireless", 0xC082, 0x405D, Own: OfSix),
        new("G402", 0xC07E, 0, Own: OfG402)
    ];

    /// <summary>How the mice are told apart.</summary>
    public static readonly HidppFamily Family = new(DeviceIds.G502X, id => ByProduct(id)?.Name, name => IsName(name) ? ByName(name).Name : null, 2, "The mouse is asleep or off. Move it to wake it up.") { IsOther = id => ByProduct(id) == null };

    public static bool IsCable(int productId) => productId != 0 && Models.Any(m => m.Cable == productId || m.Also.Contains(productId));
    public static bool IsPaired(int model) => model != 0 && Models.Any(m => m.Paired == model);
    /// <summary>The model with this id on USB or on the radio.</summary>
    public static G502Model? ByProduct(int id) => id == 0 ? null : Models.FirstOrDefault(m => m.Cable == id || m.Paired == id || m.Also.Contains(id));

    /// <summary>The model by the name that the mouse gives. The two oldest call themselves "Tunable RGB Gaming Mouse G502" and "Tunable FPS Gaming Mouse G502".</summary>
    public static G502Model ByName(string name)
    {
        bool Has(string part) => name.Contains(part, StringComparison.OrdinalIgnoreCase);
        string wanted = Has("G305") || Has("G304") ? "G305" : Has("G203") || Has("G102") || Has("G103") ? "G203" : Has("G403") ? Has("Wireless") ? "G403 Wireless" : "G403" : Has("G402") ? "G402" : Has("G900") ? "G900" : Has("G903") ? Has("HERO") ? "G903 HERO" : "G903" : Has("G703") ? Has("HERO") ? "G703 HERO" : "G703" : Has("G PRO") ? "G PRO Wireless" : Has("G502 X") ? Has("PLUS") ? "G502 X PLUS" : Has("LIGHTSPEED") ? "G502 X LIGHTSPEED" : "G502 X"
            : Has("HERO") ? "G502 HERO" : Has("LIGHTSPEED") ? "G502 LIGHTSPEED" : Has("RGB") ? "G502 Proteus Spectrum" : "G502 Proteus Core";
        return Models.First(m => m.Name == wanted);
    }

    public static bool IsReceiver(int productId) => productId is 0xC539 or 0xC53A or 0xC53D or 0xC53F or 0xC541 or 0xC545 or 0xC547 or 0xC54D;
    public static bool IsName(string name) => new[] { "G502", "G900", "G903", "G703", "G PRO Wireless", "G305", "G304", "G203", "G102", "G103", "G403", "G402" }.Any(n => name.Contains(n, StringComparison.OrdinalIgnoreCase));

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

    /// <summary>The same for a mouse whose places are known, where the factory profile only tells which DPI button goes up.</summary>
    public static string[] Order(G502Model model, byte[]? factoryProfile, int count)
    {
        if (model.Own == null) return Order(factoryProfile, count);
        string[] order = [.. model.Controls.Take(model.ButtonCount).Select(c => c.Id).Concat(Enumerable.Repeat("", 16)).Take(count)];
        for (int i = 0; i < count; i++)
            // The two are only ever swapped, so one of them tells about both.
            if (order[i] == "DpiDown" && Function(factoryProfile, i).What == BuiltIn.DpiUp) return [.. order.Select(id => id switch { "DpiDown" => "DpiUp", "DpiUp" => "DpiDown", _ => id })];
        return order;
    }

    /// <summary>What a button does by the factory profile, and the number of its click. Does nothing when that is not known.</summary>
    public static (BuiltIn What, byte Native) Function(byte[]? profile, int number)
    {
        if (profile == null || profile.Length < ButtonsAt + (number + 1) * 4) return (BuiltIn.Click, 0);
        var b = profile.AsSpan(ButtonsAt + number * 4, 4);
        int mask = b[2] << 8 | b[3];
        return (b[0], b[1]) switch
        {
            (0x80, 1) when mask is > 0 and <= 16 => (BuiltIn.Click, (byte)(System.Numerics.BitOperations.Log2((uint)mask) + 1)),
            (0x90, 1) => (BuiltIn.TiltLeft, 0),
            (0x90, 2) => (BuiltIn.TiltRight, 0),
            (0x90, 3) => (BuiltIn.DpiUp, 0),
            (0x90, 4) => (BuiltIn.DpiDown, 0),
            (0x90, 5) => (BuiltIn.DpiCycle, 0),
            (0x90, 7) => (BuiltIn.DpiShift, 0),
            (0x90, 8 or 0x0A) => (BuiltIn.NextProfile, 0),
            _ => (BuiltIn.Click, 0)
        };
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
