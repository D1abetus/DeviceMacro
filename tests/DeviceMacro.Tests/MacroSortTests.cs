using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class MacroSortTests
{
    [Fact]
    public void Names_go_in_the_order_of_the_alphabet()
    {
        string[] right = ["", "1", "2 b", "02 c", "10", "apple", "Banana", "banana split", "New macro", "New macro 2", "New macro 10", "zebra", "Åbo", "äiti", "Öljy"];
        Assert.Equal(right, right.Reverse().Order(NameOrder.Instance));
        Assert.Equal(0, NameOrder.Instance.Compare("ABC 007", "abc 7"));
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public void Macros_in_the_folders_can_be_sorted_by_date_and_name()
    {
        File.Delete(Paths.Config);
        try
        {
            using var model = new AppModel(new FakeKeyboard(), new FakeInput());
            string other = model.Config.AddFolder("Games").Id;
            foreach (var (name, folder) in new[] { ("Mine", Config.General), ("Äxe", Config.General), ("build 10", Config.General), ("Horn", other), ("Build 2", Config.General) })
                model.Config.Macros.Add(new() { Id = name, Name = name, Folder = folder, Steps = [new() { Kind = StepKind.Wait, Ms = 10 }] });
            var w = new MainWindow(model) { Width = 1090 };
            w.Show();
            OpenPart(w, "Macro Recorder");
            ComboBox Box(Func<ComboBox, bool> which) { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); return w.GetVisualDescendants().OfType<ComboBox>().Single(b => b.IsEffectivelyVisible && which(b)); }
            ComboBox Sort() => Box(b => AutomationProperties.GetName(b) == "Sort macros");
            string[] Names() { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); return [.. w.GetVisualDescendants().OfType<CheckBox>().Where(c => c.IsEffectivelyVisible).Select(c => AutomationProperties.GetName(c)!).Where(n => n != "Check all macros").Select(n => n["Check ".Length..])]; }

            // As before until the person chooses.
            Assert.Equal("Oldest first", Sort().SelectedItem);
            Assert.Equal(["Mine", "Äxe", "build 10", "Build 2"], Names());
            Sort().SelectedItem = "Newest first";
            Assert.Equal(["Build 2", "build 10", "Äxe", "Mine"], Names());
            Sort().SelectedItem = "Name Z to A";
            Assert.Equal(["Äxe", "Mine", "build 10", "Build 2"], Names());
            Sort().SelectedItem = "Name A to Z";
            Assert.Equal(["Build 2", "build 10", "Mine", "Äxe"], Names());
            Shot(w, "103-sorted-macros");
            // In the other folders too, and the list itself stays as it was.
            Press(w.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Folder All macros"));
            Assert.Equal(["Build 2", "build 10", "Horn", "Mine", "Äxe"], Names());
            Assert.Equal("Name A to Z", Sort().SelectedItem);
            Assert.Equal("Mine", model.Config.Macros[0].Name);
            Assert.Equal(MacroSort.Name, Config.Parse(model.Config.ToJson()).MacroSort);
            w.Close();
        }
        finally { File.Delete(Paths.Config); }
    }
}
