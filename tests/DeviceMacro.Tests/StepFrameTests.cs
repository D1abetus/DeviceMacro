using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public partial class UiTests
{
    /// <summary>The settings of every step, which also saves a picture of each for looking at.</summary>
    [AvaloniaFact]
    public void The_settings_of_every_step_open_and_fit_a_screen()
    {
        File.Delete(Paths.Config);
        using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        foreach (var c in StepCatalog.Groups.SelectMany(g => g.Choices).SelectMany(c => c.Ways.Select(w => w.Choice).Append(c)).Where(c => c.HasSettings).DistinctBy(c => c.Name))
        {
            var step = c.Make();
            MacroVariables.GiveNames(step, []);
            var d = new StepDialog(model, step, c.Name, ["Start"], [], isNew: true, new(["Main", "Side"], "Main", "Branch 1"));
            d.Show();
            Shot(d, $"500-{string.Concat(c.Name.Where(x => char.IsLetterOrDigit(x) || x == ' ')).Replace(' ', '-').ToLowerInvariant()}");
            Assert.True(d.Bounds.Width <= 900, $"{c.Name}: {d.Bounds.Width}");
            d.Close();
        }
    }

    [AvaloniaFact]
    public void Only_steps_that_are_for_it_save_a_variable_before_the_person_chooses_so()
    {
        foreach (var c in StepCatalog.Groups.SelectMany(g => g.Choices).SelectMany(c => c.Ways.Count > 0 ? c.Ways.Select(w => w.Choice) : [c]))
        {
            var s = c.Make();
            MacroVariables.GiveNames(s, []);
            bool forIt = s.Kind is StepKind.ChangeText or StepKind.ReadFile or StepKind.ListFolder or StepKind.ReadExcel or StepKind.ReadSignal or StepKind.ScanWifi or StepKind.ScanBluetooth or StepKind.Ask or StepKind.Choose or StepKind.Dictate or StepKind.ReadZone or StepKind.SaveLoad || s.Each == true;
            if (!forIt) Assert.True(!MacroVariables.MadeBy(s).Any(), c.Name);
        }
    }

    [AvaloniaFact]
    public void Settings_that_are_not_needed_yet_show_when_their_choice_is_on()
    {
        File.Delete(Paths.Config);
        using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        var d = new StepDialog(model, new() { Kind = StepKind.FindPixel, Color = "#FF0000", Area = SearchArea.Screen, TimeoutMs = 0 }, "Pixel", ["Start"]);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        CheckBox Tick(string text) => d.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == text);
        bool Shows(string text)
        {
            Dispatcher.UIThread.RunJobs();
            return d.GetVisualDescendants().OfType<Control>().Any(c => c.IsEffectivelyVisible && (c is TextBlock t && t.Text == text || c is CheckBox b && b.Content as string == text));
        }
        const string Way = "Random way of the mouse instead of a jump", Late = "When the time runs out";
        Assert.False(Shows(Way) || Shows(Late));
        Tick("Move the mouse").IsChecked = true;
        Assert.True(Shows(Way) && !Shows(Late));
        Tick("Time limit").IsChecked = true;
        Assert.True(Shows(Late));
        Assert.Equal(10_000, d.Step.TimeoutMs);
        d.Step.Label = "Start";
        Tick("Time limit").IsChecked = false;
        Assert.Null(d.Step.Label);
        Tick("Time limit").IsChecked = true;
        Assert.Equal("Start", d.Step.Label);
        Tick("Time limit").IsChecked = false;
        Assert.False(Shows(Late));
        Assert.Equal(0, d.Step.TimeoutMs);
        Tick("Move the mouse").IsChecked = false;
        Assert.False(Shows(Way));
        d.Close();

        // A variable that is not needed has no name, and the one that it had comes back.
        d = new StepDialog(model, new() { Kind = StepKind.IfDns, Target = "a", Variable = "mine" }, "DNS", ["Start"]);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        Tick("Save the IP address to a variable").IsChecked = false;
        Assert.Equal("", d.Step.Variable);
        Tick("Save the IP address to a variable").IsChecked = true;
        Assert.Equal("mine", d.Step.Variable);
        d.Close();
    }
}
