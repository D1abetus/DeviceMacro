using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public partial class UiTests
{
    static StepChoice OfficeChoice(string app) => StepCatalog.Groups.Single(g => g.Name == "Office").Choices.Single(c => c.Name == app);

    [AvaloniaFact]
    public void Every_Office_shortcut_has_keys_on_every_keyboard()
    {
        var before = KeyLabels.Layout;
        try
        {
            foreach (var (_, layout) in KeyLabels.Layouts)
            {
                KeyLabels.Layout = layout;
                foreach (var app in OfficeCatalog.Apps)
                {
                    var all = app.Groups.SelectMany(g => g.Actions).ToList();
                    // The step remembers what was chosen by its name.
                    Assert.Equal(all.Count, all.Select(a => a.Name).Distinct().Count());
                    foreach (var a in all)
                    {
                        var ids = OfficeCatalog.KeyIds(a.Keys);
                        Assert.All(ids, id => Assert.NotNull(InputKeys.Find(id)));
                        Assert.Equal(1, ids.Count(id => !InputKeys.IsModifier(id)));
                        Assert.Equal(ids.Count, ids.Distinct().Count());
                    }
                }
            }
            KeyLabels.Layout = Keyboards.Nordic;
            Assert.Equal(["ControlLeft", "NumPadAdd"], OfficeCatalog.KeyIds("Ctrl+Num +"));
            Assert.Equal(["AltLeft", "ShiftLeft", "Digit0"], OfficeCatalog.KeyIds("Alt+="));
            Assert.Equal(["ControlLeft", "PageDown"], OfficeCatalog.KeyIds("Ctrl+Page Down"));
            KeyLabels.Layout = Keyboards.German;
            Assert.Equal(["ControlLeft", "KeyY"], OfficeCatalog.KeyIds("Ctrl+Z"));
            KeyLabels.Layout = Keyboards.French;
            Assert.Equal(["ControlLeft", "KeyQ"], OfficeCatalog.KeyIds("Ctrl+A"));
        }
        finally { KeyLabels.Layout = before; }
    }

    [Theory]
    [InlineData(true, "", "focus:EXCEL +ControlLeft +KeyB -KeyB -ControlLeft")]
    [InlineData(true, "EXCEL", "+ControlLeft +KeyB -KeyB -ControlLeft")]
    [InlineData(null, "", "+ControlLeft +KeyB -KeyB -ControlLeft")]
    public async Task An_Office_step_brings_the_program_to_the_front_and_presses_its_keys(bool? toFront, string inFront, string done)
    {
        var got = await PlayCommand(new FakeDesktop { InFront = inFront }, new MacroStep { Kind = StepKind.Office, Target = "EXCEL", Text = "Bold", Shortcut = ["ControlLeft", "KeyB"], ToFront = toFront });
        Assert.Equal(done, got.Typed);
        Assert.Empty(got.Problems);
    }

    [AvaloniaFact]
    public void The_Office_pages_choose_a_shortcut()
    {
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: new FakeDesktop());
        foreach (var app in OfficeCatalog.Apps)
        {
            var c = OfficeChoice(app.Name);
            var d = new StepDialog(model, c.Make(), c.Name, []);
            d.Show();
            Dispatcher.UIThread.RunJobs();
            var ok = d.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "OK");
            Assert.False(ok.IsEnabled);
            var list = d.GetVisualDescendants().OfType<ListBox>().Single();
            OfficeAction[] Shown() => [.. list.Items.OfType<ListBoxItem>().Select(i => i.Tag).OfType<OfficeAction>()];
            Assert.Equal(app.Groups.Sum(g => g.Actions.Length), Shown().Length);
            var search = d.GetVisualDescendants().OfType<TextBox>().First();
            search.Text = "bold";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["Bold"], Shown().Select(a => a.Name));
            list.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Assert.True(ok.IsEnabled);
            search.Text = "no such thing";
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(Shown());
            search.Text = "";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Bold", ((OfficeAction)((ListBoxItem)list.SelectedItem!).Tag!).Name);
            Assert.Equal(["ControlLeft", "KeyB"], d.Step.Shortcut);
            Assert.Equal($"{app.Name}: Bold", MacroText.Describe(d.Step));
            Assert.Equal("Ctrl + B", MacroText.Details(d.Step));
            Shot(d, $"200-office-{app.Name.ToLowerInvariant()}");
            d.Close();
        }
    }
}
