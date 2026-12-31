using System.Globalization;

namespace DeviceMacro.Core;

/// <summary>Works out calculations such as "(count + 1) * 2". Both 1.5 and 1,5 are numbers. Variables are written as {name}, or as only the name when it is one word.</summary>
/// <param name="value">The value of a variable, or null when there is none.</param>
public sealed class Calculator(Func<string, string?> value)
{
    /// <summary>Brackets in brackets end somewhere, so that no text can fill the stack.</summary>
    const int Deepest = 200;

    static readonly Dictionary<string, Func<double, double>> Functions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ln"] = Math.Log, ["sin"] = Math.Sin, ["cos"] = Math.Cos, ["tan"] = Math.Tan, ["ctg"] = x => 1 / Math.Tan(x), ["abs"] = Math.Abs, ["sqrt"] = Math.Sqrt,
        ["frac"] = x => x - Math.Truncate(x), ["trunc"] = Math.Truncate, ["floor"] = Math.Floor, ["ceil"] = Math.Ceiling, ["round"] = x => Math.Round(x, MidpointRounding.AwayFromZero),
        // A die is rnd(6).
        ["rnd"] = x => x is >= 1 and <= int.MaxValue ? Random.Shared.NextInt64(1, (long)x + 1) : throw new InvalidOperationException("The number in rnd( ) must be 1 or more.")
    };

    string _text = "";
    int _at, _depth;

    /// <summary>The answer as text. Throws with a reason when there is none.</summary>
    public string Work(string? text)
    {
        (_text, _at, _depth) = (text ?? "", 0, 0);
        if (_text.Trim().Length == 0) throw new InvalidOperationException("There is nothing to calculate.");
        double answer = Sum();
        if (Next() != '\0') throw Unexpected();
        return Write(answer);
    }

    /// <summary>Without the tiny errors of computers, so that 0.1 + 0.2 is 0.3.</summary>
    static string Write(double d)
    {
        if (!double.IsFinite(d)) throw new InvalidOperationException("The calculation has no answer, or it is too big.");
        if (Math.Abs(d) < 1e-15) return "0";
        return Math.Abs(d) < 1e27 ? ((decimal)d).ToString("0.#############################", CultureInfo.InvariantCulture) : d.ToString("G15", CultureInfo.InvariantCulture);
    }

    char Next()
    {
        while (_at < _text.Length && char.IsWhiteSpace(_text[_at])) _at++;
        return _at < _text.Length ? _text[_at] : '\0';
    }

    bool Take(string signs)
    {
        if (Next() is '\0' || !signs.Contains(_text[_at])) return false;
        _at++;
        return true;
    }

    InvalidOperationException Unexpected() => new(Next() == '\0' ? "The calculation ends too early." : $"The calculation can't be read from \"{(_text.Length - _at > 20 ? _text[_at..(_at + 20)] + "…" : _text[_at..])}\" on.");

    double Sum()
    {
        double sum = Product();
        while (true)
        {
            if (Take("+")) sum += Product();
            else if (Take("-−")) sum -= Product();
            else return sum;
        }
    }

    double Product()
    {
        double product = Signed();
        while (true)
        {
            // Two stars are a power, which has been taken already.
            if (Take("*×·")) product *= Signed();
            else if (Take("/÷"))
            {
                double by = Signed();
                if (by == 0) throw new InvalidOperationException("The calculation divides by zero.");
                product /= by;
            }
            else return product;
        }
    }

    /// <summary>As in mathematics, -2^2 is -4.</summary>
    double Signed()
    {
        if (++_depth > Deepest) throw new InvalidOperationException("The calculation has too many parts inside each other.");
        double number = Take("-−") ? -Signed() : Take("+") ? Signed() : Power();
        _depth--;
        return number;
    }

    double Power()
    {
        double number = Single();
        while (Take("!")) number = Factorial(number);
        if (Next() == '*' && _at + 1 < _text.Length && _text[_at + 1] == '*') _at += 2;
        else if (!Take("^")) return number;
        return Math.Pow(number, Signed());
    }

    static double Factorial(double n)
    {
        if (n < 0 || n > 170 || n != Math.Truncate(n)) throw new InvalidOperationException("The number before ! must be a whole number from 0 to 170.");
        double all = 1;
        for (int i = 2; i <= n; i++) all *= i;
        return all;
    }

    double Single()
    {
        char c = Next();
        int start = _at;
        if (Take("("))
        {
            double inside = Sum();
            if (!Take(")")) throw new InvalidOperationException("A bracket ) is missing.");
            return inside;
        }
        if (c == '{')
        {
            int end = _text.IndexOf('}', _at);
            if (end < 0) throw new InvalidOperationException("A bracket } is missing.");
            _at = end + 1;
            string name = MacroVariables.Clean(_text[start..end]);
            return Number(name, value(name) ?? throw Unknown(name));
        }
        if (char.IsAsciiDigit(c) || c is '.' or ',')
        {
            while (_at < _text.Length && (char.IsAsciiDigit(_text[_at]) || _text[_at] is '.' or ',')) _at++;
            if (Read(_text[start.._at]) is { } number) return number;
            _at = start;
            throw Unexpected();
        }
        if (!char.IsLetter(c) && c != '_') throw Unexpected();
        while (_at < _text.Length && (char.IsLetterOrDigit(_text[_at]) || _text[_at] == '_')) _at++;
        string word = _text[start.._at];
        if (Next() == '(' && Functions.TryGetValue(word, out var function)) return function(Single());
        if (value(word) is { } known) return Number(word, known);
        return word.ToLowerInvariant() switch
        {
            "pi" => Math.PI,
            "e" => Math.E,
            "rnd" => Random.Shared.NextDouble(),
            _ => throw (Functions.ContainsKey(word) ? new InvalidOperationException($"Put what {word} is taken of in brackets, such as {word}(2).") : Unknown(word))
        };
    }

    static InvalidOperationException Unknown(string name) => new($"There is no variable \"{name}\" yet.");

    internal static double? Read(string text) => double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d) ? d : null;

    internal static double Number(string name, string text) =>
        Read(text) ?? throw new InvalidOperationException($"The variable \"{name}\" is \"{(text.Length > 40 ? text[..40] + "…" : text)}\", which is not a number.");
}
