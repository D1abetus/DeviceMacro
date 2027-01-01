using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using DeviceMacro.Core;
using Calendar = Avalonia.Controls.Calendar;

namespace DeviceMacro.App;

/// <summary>What the "Choose" steps show: a list, a file or folder, a date or time, a duration, or a color.</summary>
public sealed class ChooseWindow : QuestionWindow
{
    readonly MacroStep _step;
    /// <summary>What is chosen now, or null when that is nothing yet.</summary>
    Func<string?> _now = () => null;
    readonly TextBlock _problem = new() { Foreground = Ui.Warning, TextWrapping = TextWrapping.Wrap, MaxWidth = 480, IsVisible = false };
    string? _chosen;
    bool _browsing, _gaveUp;

    ChooseWindow(MacroStep s) : base("OK")
    {
        _step = s;
        Control body = s.Choice switch
        {
            ChoiceOf.File or ChoiceOf.Folder => Files(),
            ChoiceOf.Date => Date(),
            ChoiceOf.Color => Colors(),
            ChoiceOf.Duration => Duration(),
            _ => Lines()
        };
        Show(s.Text ?? "", 200, body, _problem);
    }

    /// <summary>What the person chose, as it goes to the variable, or null when they gave up.</summary>
    public static async Task<string?> Ask(MacroStep s, CancellationToken stop)
    {
        var w = new ChooseWindow(s);
        await w.Wait(stop);
        return w.Accepted ? w._chosen : null;
    }

    protected override bool Accept()
    {
        if (_now() is not { } chosen) return false;
        _chosen = chosen;
        return base.Accept();
    }

    Control Lines()
    {
        var list = new ListBox { ItemsSource = Choices.Lines(_step), SelectedIndex = 0, MinWidth = 320, MaxWidth = 560, MaxHeight = 400, IsTextSearchEnabled = true, Background = Brushes.Transparent, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4) };
        AutomationProperties.SetName(list, "List");
        // The list would keep Enter to itself.
        list.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Finish();
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        list.DoubleTapped += (_, e) => { if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(true) != null) Finish(); };
        Opened += (_, _) => (list.ContainerFromIndex(0) ?? list).Focus();
        _now = () => list.SelectedItem as string;
        return list;
    }

    void Finish() { if (Accept()) Close(true); }

    Control Date()
    {
        string format = Choices.FormatOf(_step);
        var now = DateTime.Now;
        var parts = Ui.Column();
        Calendar? day = null;
        TimePicker? time = null;
        if (Choices.HasDate(format))
        {
            day = new Calendar { SelectedDate = now.Date, DisplayDate = now.Date, FirstDayOfWeek = DayOfWeek.Monday, HorizontalAlignment = HorizontalAlignment.Left };
            parts.Children.Add(day);
        }
        if (Choices.HasTime(format))
        {
            bool seconds = format.Contains('s');
            time = new TimePicker { SelectedTime = new(now.Hour, now.Minute, seconds ? now.Second : 0), ClockIdentifier = format.Contains('h') ? "12HourClock" : "24HourClock", UseSeconds = seconds, HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(time, "Time");
            parts.Children.Add(time);
        }
        _now = () => day is { SelectedDate: null } ? null : ((day?.SelectedDate ?? now.Date).Date + (time?.SelectedTime ?? default)).ToString(format, CultureInfo.InvariantCulture);
        Opened += (_, _) => OkButton.Focus();
        return parts;
    }

    Control Duration()
    {
        var first = TimeSpan.FromMilliseconds(Math.Max(0, _step.Ms ?? Choices.UsualDurationMs));
        NumericUpDown Part(string name, int now, int most)
        {
            var n = Ui.Number(now, 0, most, 1, _ => { });
            AutomationProperties.SetName(n, name);
            return n;
        }
        // A day is the longest wait of a macro.
        NumericUpDown hours = Part("Hours", (int)first.TotalHours, 24), minutes = Part("Minutes", first.Minutes, 59), seconds = Part("Seconds", first.Seconds, 59);
        _now = () =>
        {
            var chosen = new TimeSpan((int)(hours.Value ?? 0), (int)(minutes.Value ?? 0), (int)(seconds.Value ?? 0));
            (_problem.Text, _problem.IsVisible) = ("The longest duration is 24 hours.", chosen > TimeSpan.FromDays(1));
            return _problem.IsVisible ? null : Choices.Duration(chosen, _step.Format);
        };
        Opened += (_, _) => OkButton.Focus();
        return Ui.Row(Ui.Field("Hours", hours), Ui.Field("Minutes", minutes), Ui.Field("Seconds", seconds));
    }

    Control Colors()
    {
        var view = new ColorView { Color = Color.TryParse(_step.Color, out var first) ? first : Color.Parse("#FF0000"), IsAlphaEnabled = false, IsAlphaVisible = false, HorizontalAlignment = HorizontalAlignment.Left };
        _now = () => $"#{view.Color.R:X2}{view.Color.G:X2}{view.Color.B:X2}";
        Opened += (_, _) => OkButton.Focus();
        return view;
    }

    // --- files and folders -------------------------------------------------------------

    Control Files()
    {
        bool folder = _step.Choice == ChoiceOf.Folder;
        var path = Ui.Input("", folder ? "Folder" : "File", _ => _problem.IsVisible = false);
        path.Width = 400;
        AutomationProperties.SetName(path, folder ? "Folder" : "File");
        var browse = Ui.Button("Browse", () => _ = Browse(path, folder));
        _now = () =>
        {
            // Copied from Windows, a path has quotes around it.
            string typed = (path.Text ?? "").Trim().Trim('"');
            var types = Types;
            string? problem = typed.Length == 0 ? $"Choose a {(folder ? "folder" : "file")} first, or press Cancel."
                : !(folder ? Directory.Exists(typed) : File.Exists(typed)) ? $"The {(folder ? "folder" : "file")} was not found."
                : !folder && types.Count > 0 && !types.Any(t => typed.EndsWith("." + t, StringComparison.OrdinalIgnoreCase)) ? $"Choose a file of the type {string.Join(" or ", types)}."
                : null;
            (_problem.Text, _problem.IsVisible) = (problem, problem != null);
            return problem == null ? Path.GetFullPath(typed) : null;
        };
        // Browse is what most people want, so Enter or Space opens it.
        Opened += (_, _) => browse.Focus();
        return Ui.Row(path, browse);
    }

    List<string> Types => Choices.Types(string.Join(",", _step.Texts ?? []));

    async Task Browse(TextBox path, bool folder)
    {
        if (_browsing) return;
        _browsing = true;
        try
        {
            var start = string.IsNullOrWhiteSpace(_step.Arguments) ? null : await StorageProvider.TryGetFolderFromPathAsync(_step.Arguments.Trim());
            IReadOnlyList<IStorageItem> chosen = folder
                ? await StorageProvider.OpenFolderPickerAsync(new() { Title = "Choose a folder", SuggestedStartLocation = start })
                : await StorageProvider.OpenFilePickerAsync(new() { Title = "Choose a file", SuggestedStartLocation = start, FileTypeFilter = Types is { Count: > 0 } types ? [new(string.Join(", ", types)) { Patterns = [.. types.Select(t => "*." + t)] }] : null });
            if (chosen is not [var one, ..] || one.TryGetLocalPath() is not { } place || _gaveUp) return;
            path.Text = place;
            Finish();
        }
        catch (Exception e) { (_problem.Text, _problem.IsVisible) = (e.Message, true); }
        finally
        {
            _browsing = false;
            if (_gaveUp) Close();
        }
    }

    /// <summary>The window of Windows that chooses the file must go first, because this one is under it.</summary>
    protected override async void GiveUp()
    {
        _gaveUp = true;
        if (!_browsing)
        {
            Close();
            return;
        }
        nint own = TryGetPlatformHandle() is { HandleDescriptor: "HWND", Handle: var handle } ? handle : 0;
        while (_browsing)
        {
            Windows.CancelOver(own);
            await Task.Delay(100);
        }
    }
}
