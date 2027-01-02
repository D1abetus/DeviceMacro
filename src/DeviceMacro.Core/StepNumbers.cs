using System.Globalization;

namespace DeviceMacro.Core;

/// <summary>The numbers of a step that a calculation with variables can take the place of.</summary>
public static class StepNumbers
{
    public const string X = nameof(MacroStep.X), Y = nameof(MacroStep.Y), Ms = nameof(MacroStep.Ms), RandomMinMs = nameof(MacroStep.RandomMinMs), RandomMs = nameof(MacroStep.RandomMs),
        TimeoutMs = nameof(MacroStep.TimeoutMs), Count = nameof(MacroStep.Count), Volume = nameof(MacroStep.Volume), Width = nameof(MacroStep.Width), Height = nameof(MacroStep.Height),
        Least = nameof(MacroStep.Least), Most = nameof(MacroStep.Most),
        ToX = nameof(MacroStep.ToX), ToY = nameof(MacroStep.ToY),
        Tolerance = nameof(MacroStep.Tolerance), RandomPixels = nameof(MacroStep.RandomPixels), Alike = nameof(MacroStep.Alike), Sure = nameof(MacroStep.Sure);
    /// <summary>Left, top, width and height of the area that is searched.</summary>
    public static readonly string[] Region = ["Left", "Top", "AreaWidth", "AreaHeight"];

    /// <summary>The calculation in the place of a number, or null when it is a plain number.</summary>
    public static string? Of(MacroStep s, string number) => s.Numbers?.GetValueOrDefault(number);

    public static bool Any(MacroStep s, params string[] numbers) => numbers.Any(n => Of(s, n) != null);

    /// <summary>Null makes it a plain number again.</summary>
    public static void Set(MacroStep s, string number, string? calculation)
    {
        if (calculation != null) (s.Numbers ??= [])[number] = calculation;
        else if (s.Numbers?.Remove(number) == true && s.Numbers.Count == 0) s.Numbers = null;
    }

    /// <summary>Works out the calculations of a step and writes the answers in it. A part of the step that is not in use, such as the place of a click without one, stays so.</summary>
    internal static void Work(MacroStep s, MacroVariables variables)
    {
        if (s.Numbers == null) return;
        var calculator = new Calculator(variables.Get);
        foreach (var (name, text) in s.Numbers)
        {
            int Answer(int least, int most)
            {
                double d = double.Parse(calculator.Work(text), CultureInfo.InvariantCulture);
                return (int)Math.Clamp(Math.Round(d, MidpointRounding.AwayFromZero), least, most);
            }
            const int far = 100_000, day = 86_400_000;
            // A hold or a recording without a time would last until something ends it.
            int shortest = s.Kind is StepKind.Record or StepKind.KeyDown or StepKind.MouseDown or StepKind.GamepadDown or StepKind.GamepadStick ? 1 : 0;
            switch (name)
            {
                case X when s.X != null: s.X = Answer(-far, far); break;
                case Y when s.Y != null: s.Y = Answer(-far, far); break;
                case ToX when s.ToX != null: s.ToX = Answer(-far, far); break;
                case ToY when s.ToY != null: s.ToY = Answer(-far, far); break;
                case Ms when s.Ms != null: s.Ms = Answer(shortest, day); break;
                case RandomMinMs when s.RandomMs != null: s.RandomMinMs = Answer(0, day); break;
                case RandomMs when s.RandomMs != null: s.RandomMs = Answer(0, day); break;
                case TimeoutMs when s.TimeoutMs != null: s.TimeoutMs = Answer(0, day); break;
                case Volume when s.Volume != null: s.Volume = Answer(0, 100); break;
                case Least when s.Least != null: s.Least = Answer(0, 100); break;
                case Most when s.Most != null: s.Most = Answer(0, 100); break;
                case Width when s.Width != null: s.Width = Answer(50, far); break;
                case Height when s.Height != null: s.Height = Answer(50, far); break;
                case Tolerance: s.Tolerance = Answer(0, 255); break;
                case RandomPixels: s.RandomPixels = Answer(0, 1000); break;
                case Alike: s.Alike = Answer(SizeSearch.LeastAlike, 99); break;
                case Sure: s.Sure = Answer(ScreenObjects.LeastSure, 95); break;
                case Count when s.Count != null:
                    s.Count = s.Kind switch
                    {
                        StepKind.MouseDpi => Answer(MouseSettings.LeastDpi, MouseSettings.MostDpi),
                        // The direction is chosen apart from the number.
                        StepKind.Scroll => Answer(0, 100) * (s.Count < 0 ? -1 : 1),
                        StepKind.GamepadStick => Answer(1, 100),
                        StepKind.ChangeWindow => Answer(1, IDesktop.MostSeeThrough),
                        StepKind.VirtualDesktop or StepKind.Wallpaper => Answer(1, 50),
                        _ => Answer(0, 1_000_000)
                    };
                    break;
                default:
                    if (Array.IndexOf(Region, name) is >= 0 and var i && s.Region is { Count: 4 }) s.Region[i] = Answer(i < 2 ? -far : 1, far);
                    break;
            }
        }
        s.Numbers = null;
    }
}
