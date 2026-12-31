using Avalonia.Controls;
using Avalonia.Layout;

namespace DeviceMacro.App;

/// <summary>A number in the settings of a step. The button beside it puts a variable in its place, and then it is a calculation, such as {pixel_x} + 10.</summary>
sealed class NumberBox : StackPanel
{
    readonly NumericUpDown _number;
    readonly TextBox _calculation;
    readonly Button _button = new() { Content = "{ }", Padding = new(6, 5), VerticalAlignment = VerticalAlignment.Center };
    readonly Action<int> _set;
    readonly Action<string?> _setCalculation;
    readonly IReadOnlyList<VariableSource> _variables;

    public event Action? ModeChanged;

    /// <summary>A calculation is in the place of the number.</summary>
    public bool Calculates { get; private set; }

    public NumberBox(int now, int min, int max, int step, Action<int> set, string? calculation, Action<string?> setCalculation, IReadOnlyList<VariableSource> variables)
    {
        (_set, _setCalculation, _variables) = (set, setCalculation, variables);
        (Orientation, Spacing) = (Orientation.Horizontal, 4);
        _number = Ui.Number(now, min, max, step, set);
        _calculation = Ui.Input(calculation ?? "", "Such as {count} + 1", v => { if (Calculates) setCalculation(v); });
        _calculation.Width = 180;
        ToolTip.SetTip(_button, "Use a variable instead of a number");
        Avalonia.Automation.AutomationProperties.SetName(_button, "Use a variable");
        _button.Click += (_, _) => BuildMenu().ShowAt(_button);
        Calculates = calculation != null;
        Children.AddRange([_number, _calculation, _button]);
        Show();
    }

    /// <summary>The plain number. Setting it takes a calculation away.</summary>
    public decimal? Value
    {
        get => _number.Value;
        set
        {
            Calculate(null);
            _number.Value = value;
        }
    }

    /// <summary>For places where many are side by side.</summary>
    public void Narrow(double width) => _number.Width = _calculation.Width = width;

    void Show()
    {
        (_number.IsVisible, _calculation.IsVisible) = (!Calculates, Calculates);
        // Without any variables there is nothing to choose.
        _button.IsVisible = Calculates || _variables.Count > 0;
    }

    void Calculate(string? calculation)
    {
        if (calculation == null && !Calculates) return;
        Calculates = calculation != null;
        // The step needs a plain number too, because that tells that the field is in use.
        if (Calculates) _set((int)(_number.Value ?? 0));
        _setCalculation(calculation);
        _calculation.Text = calculation ?? "";
        Show();
        ModeChanged?.Invoke();
    }

    public MenuFlyout BuildMenu()
    {
        var menu = new MenuFlyout();
        foreach (var v in _variables)
        {
            var item = v.Line();
            item.Click += (_, _) =>
            {
                string text = _calculation.Text ?? "";
                int at = Math.Clamp(_calculation.CaretIndex, 0, text.Length);
                Calculate(Calculates ? $"{text[..at]}{{{v.Name}}}{text[at..]}" : $"{{{v.Name}}}");
                _calculation.CaretIndex = at + v.Name.Length + 2;
                _calculation.Focus();
            };
            menu.Items.Add(item);
        }
        if (!Calculates) return menu;
        if (_variables.Count > 0) menu.Items.Add(new Separator());
        var plain = new MenuItem { Header = "Back to a number" };
        plain.Click += (_, _) => Calculate(null);
        menu.Items.Add(plain);
        return menu;
    }
}
