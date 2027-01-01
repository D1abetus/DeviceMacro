using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>The steps that save or compare how busy and how warm the computer is.</summary>
public class LoadTests
{
    static MacroStep If(Load what, TextTest test, int count, bool? not = null) => new() { Kind = StepKind.IfLoad, Load = what, Test = test, Count = count, Not = not };

    [Theory]
    [InlineData(TextTest.More, 80, 81, true)]
    [InlineData(TextTest.More, 80, 80, false)]
    [InlineData(TextTest.AtLeast, 80, 80, true)]
    [InlineData(TextTest.Less, 80, 80, false)]
    [InlineData(TextTest.AtMost, 80, 80, true)]
    [InlineData(TextTest.Less, 80, null, false)]
    public void A_load_is_compared(TextTest test, int wanted, int? now, bool so) => Assert.Equal(so, Conditions.LoadIs(If(Load.Cpu, test, wanted), now));

    [Fact]
    public void Steps_are_told_in_words()
    {
        Assert.Equal("IF the CPU usage is more than 80%", MacroText.Describe(If(Load.Cpu, TextTest.More, 80)));
        Assert.Equal("IF the GPU temperature is not less than 60 °C", MacroText.Describe(If(Load.GpuTemperature, TextTest.Less, 60, true)));
        Assert.Contains("Save the RAM usage to", MacroText.Describe(new MacroStep { Kind = StepKind.SaveLoad, Load = Load.Ram, Variable = "ram" }));
    }

    [Fact]
    public void Variables_are_named_after_what_is_measured()
    {
        List<MacroStep> all = [];
        foreach (var what in new[] { Load.Cpu, Load.Cpu, Load.GpuTemperature })
        {
            var s = new MacroStep { Kind = StepKind.SaveLoad, Load = what };
            MacroVariables.GiveNames(s, all);
            all.Add(s);
        }
        Assert.Equal(["cpu", "cpu2", "gpu_temp"], all.Select(s => s.Variable));
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public async Task Macros_use_the_load_of_the_computer()
    {
        File.Delete(Paths.Config);
        var input = new FakeInput();
        var desk = new FakeDesktop { Loads = { [Load.Cpu] = 91, [Load.Gpu] = 12, [Load.Ram] = 64 } };
        using var model = Model(input, desk, new FakeWatcher());
        MacroStep If(Load what, TextTest test, int count) => new() { Kind = StepKind.IfLoad, Load = what, Test = test, Count = count };
        await PlayToEnd(model, new() { Kind = StepKind.SaveLoad, Load = Load.Ram, Variable = "ram" }, Types("{ram}"),
            If(Load.Cpu, TextTest.More, 90), Types("cpu"), EndsIf, If(Load.Gpu, TextTest.More, 90), Types("gpu"), EndsIf,
            // Not known, so the condition is not so.
            If(Load.GpuTemperature, TextTest.Less, 90), Types("warm"), EndsIf,
            new() { Kind = StepKind.SaveLoad, Load = Load.GpuTemperature, Variable = "t" }, Types("never"));
        Assert.Equal(["text:64", "text:cpu"], input.Log);

        desk.Loads[Load.GpuTemperature] = 58;
        var macro = new Macro { Id = "l", Name = "Load" };
        model.Config.Macros.Add(macro);
        var w = new Window { Width = 1390, Height = 900, Content = new MacroEditor(model, macro) };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        void Tells(StepDialog d, string text)
        {
            Click(d, "Test");
            for (int i = 0; i < 200 && !Seen(); i++) { Thread.Sleep(10); Dispatcher.UIThread.RunJobs(); }
            Assert.True(Seen(), text);
            bool Seen() => d.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains(text) == true);
        }
        void Measure(StepDialog d, Load what)
        {
            d.GetVisualDescendants().OfType<ComboBox>().First().SelectedIndex = (int)what;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(what, d.Step.Load);
        }
        AddStep(w, "Computer", "Save CPU, GPU or RAM to a variable", d =>
        {
            Assert.Equal("cpu", d.Step.Variable);
            Measure(d, Load.GpuTemperature);
            Assert.Equal("gpu_temp", d.Step.Variable);
            Tells(d, "The GPU temperature is 58 °C now.");
            Shot(d, "310-save-load");
        });
        AddStep(w, "Computer", "IF CPU, GPU or RAM", d =>
        {
            Tells(d, "The CPU usage is 91% now. Yes, that is so now.");
            Shot(d, "311-if-load");
        });
        Assert.Equal([StepKind.SaveLoad, StepKind.IfLoad, StepKind.EndIf], model.Config.FindMacro("l")!.Steps.Select(s => s.Kind));
        Shot(w, "312-load-steps");
        w.Close();
        File.Delete(Paths.Config);
    }
}
