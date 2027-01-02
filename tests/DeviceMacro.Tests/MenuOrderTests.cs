using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>The menus of the recorder, and the steps that can do many things.</summary>
public partial class UiTests
{
    static string[] WayButtons(Window d, StepChoice join) => [.. d.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string ?? "").Where(t => join.Ways.Any(w => w.Label == t)).Distinct()];
    static string? WayNow(Window d, StepChoice join) => d.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Classes.Contains("accent") && join.Ways.Any(w => w.Label == b.Content as string))?.Content as string;
    static IEnumerable<StepChoice> JoinedSteps => StepCatalog.Groups.SelectMany(g => g.Choices).Where(c => c.Ways.Count > 0).Distinct();

    static StepDialog Settings(AppModel model, MacroStep step, bool isNew)
    {
        var d = new StepDialog(model, step, "Step", [], isNew: isNew);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        return d;
    }

    [AvaloniaFact]
    public void The_menus_are_short_and_in_order()
    {
        Assert.Equal(["Mouse", "Keyboard and text", "Wait", "Screen", "Programs and files", "Computer", "Web and network", "Audio", "User input and messages", "Devices", "Apps", "Variables", "IF and ELSE", "Repeat", "Macro"],
            StepCatalog.Groups.Select(g => g.Name));
        Assert.Equal(["Keyboard and text: Clipboard", "Wait: Screen", "Programs and files: Windows, Files", "Computer: Display and sleep, Date and time", "Devices: Launchpad and Stream Deck, Game controller", "Apps: Office, OBS, Discord", "IF and ELSE: Screen, Programs and files, Computer and devices, Network and Bluetooth", "Macro: Branches"],
            StepCatalog.Groups.Where(g => g.Menus.Any(m => m.Name != "")).Select(g => $"{g.Name}: {string.Join(", ", g.Menus.Where(m => m.Name != "").Select(m => m.Name))}"));
        Assert.All(StepCatalog.Groups, g => Assert.All(g.Menus, m => Assert.InRange(m.Choices.Length, 1, 10)));
        // The same name never means two different steps.
        Assert.All(StepCatalog.Groups.SelectMany(g => g.Choices).Distinct().GroupBy(c => c.Name), g => Assert.Single(g));
        // A step that is in Wait too keeps the color of its own menu.
        Assert.Equal(["Screen", "Audio", "Wait"], new[] { StepKind.WaitPixel, StepKind.WaitSound, StepKind.Wait }.Select(k => StepCatalog.GroupOf(new() { Kind = k }).Name));
        // The Wait and IF menus have all of them.
        var waits = StepCatalog.Groups.Single(g => g.Name == "Wait").Choices;
        foreach (var c in StepCatalog.Groups.SelectMany(g => g.Choices).SelectMany(c => c.Ways.Select(w => w.Choice).Append(c)).Where(c => c.Make().Kind.ToString().StartsWith("Wait")))
            Assert.Contains(waits, w => w == c || w.Ways.Any(x => x.Choice == c) || w.Name == c.Name);
        var ifs = StepCatalog.Groups.Single(g => g.Name == "IF and ELSE").Choices.SelectMany(c => c.Ways.Select(w => w.Choice.Make().Kind).Append(c.Make().Kind)).ToHashSet();
        Assert.All(StepCatalog.Conditions, c => Assert.True(ifs.Contains(c.Make().Kind) || c.Make().Kind == StepKind.IfVoice, c.Name));
    }

    [AvaloniaFact]
    public void Every_step_that_can_be_saved_has_its_menu()
    {
        var made = StepCatalog.Groups.SelectMany(g => g.Choices).SelectMany(c => c.Ways.Select(w => w.Choice).Append(c)).Select(c => c.Make().Kind).ToHashSet();
        StepKind[] others = [StepKind.MouseDown, StepKind.MouseUp, StepKind.MousePath, StepKind.KeyDown, StepKind.KeyUp, StepKind.GamepadDown, StepKind.GamepadUp, StepKind.MoveFile, StepKind.DeleteFile, StepKind.CloseWindow, StepKind.IfWindowActive, StepKind.EndGroup];
        Assert.Empty(Enum.GetValues<StepKind>().Except(made).Except(others));
    }

    [AvaloniaFact]
    public void Every_way_of_a_step_opens_with_it_chosen()
    {
        using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        foreach (var join in JoinedSteps)
        {
            string[] labels = [.. join.Ways.Select(w => w.Label).OfType<string>()];
            Assert.Equal(labels.Length, labels.Distinct().Count());
            Assert.NotNull(join.WayOf(join.Make()));
            foreach (var way in join.Ways)
            {
                var d = Settings(model, way.Choice.Make(), true);
                Assert.Equal(labels.Order(), WayButtons(d, join).Order());
                Assert.Equal(way.Label ?? join.WayOf(way.Choice.Make())!.Label, WayNow(d, join));
                d.Close();
            }
        }
    }

    [AvaloniaFact]
    public void Another_way_keeps_what_was_given()
    {
        using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        var d = Settings(model, new() { Kind = StepKind.Print, Target = "bill.pdf", Printer = "HP LaserJet" }, false);
        Shot(d, "300-print-file");
        Click(d, "Print page");
        Assert.Equal((StepKind.PrintWindow, "HP LaserJet", null), (d.Step.Kind, d.Step.Printer, d.Step.Target));
        Shot(d, "301-print-page");
        Click(d, "Print file");
        Assert.Equal((StepKind.Print, "bill.pdf"), (d.Step.Kind, d.Step.Target));
        d.Close();

        d = Settings(model, new() { Kind = StepKind.Focus, Target = "chrome.exe", Title = "Mail" }, false);
        Click(d, "See-through");
        Assert.Equal((StepKind.ChangeWindow, WindowChange.SeeThrough, "chrome.exe", "Mail"), (d.Step.Kind, d.Step.Change, d.Step.Target, d.Step.Title));
        Shot(d, "302-change-window");
        d.Close();

        var find = Choice("Find an object").Make();
        (find.Texts, find.SpotVariable, find.SavesArea, find.SavedSpot) = (["dog"], "object", true, SpotOn.Top);
        d = Settings(model, find, true);
        Click(d, "IF");
        Assert.Equal((StepKind.IfObject, "dog"), (d.Step.Kind, d.Step.Texts!.Single()));
        Assert.Equal(("object", true, SpotOn.Top), (d.Step.SpotVariable, d.Step.SavesArea, d.Step.SavedSpot));
        Click(d, "Wait");
        Assert.Equal((StepKind.WaitObject, "dog"), (d.Step.Kind, d.Step.Texts!.Single()));
        d.Close();

        d = Settings(model, new() { Kind = StepKind.Ask, Text = "Go on?" }, true);
        Click(d, "Yes or No");
        Assert.Equal((StepKind.IfAsk, "Go on?"), (d.Step.Kind, d.Step.Text));
        Shot(d, "303-ask-user");
        d.Close();
        d = Settings(model, Choice("Find an image").Make(), true);
        Shot(d, "304-find-image");
        d.Close();
    }

    [AvaloniaFact]
    public void An_IF_of_a_macro_stays_an_IF()
    {
        using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        foreach (var join in JoinedSteps)
            foreach (var way in join.Ways.Where(w => w.Label != null))
            {
                var step = way.Choice.Make();
                Assert.All(StepCatalog.WaysFor(step, false), w => Assert.Equal(step.IsCondition, w.Choice.Make().IsCondition));
            }
        var d = Settings(model, Choice("IF image is found").Make(), false);
        Assert.Empty(WayButtons(d, Choice("Find image")));
        d.Close();
        // An IF that is new brings its END IF along, also when it was chosen in the window.
        var macro = new Macro { Id = "m", Name = "m" };
        model.Config.Macros.Add(macro);
        var w = new Window { Width = 1390, Height = 900, Content = new MacroEditor(model, macro) };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        AddStep(w, "Screen", "IF barcode / QR code is found");
        Assert.Equal([StepKind.IfCode, StepKind.EndIf], macro.Steps.Select(s => s.Kind));
        foreach (string name in new[] { "Programs and files", "IF and ELSE" })
        {
            var tool = w.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);
            var menu = (MenuFlyout)tool.Flyout!;
            menu.ShowAt(tool);
            Dispatcher.UIThread.RunJobs();
            var part = menu.Items.OfType<MenuItem>().First(i => i.ItemCount > 0);
            part.IsSubMenuOpen = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(part.IsSubMenuOpen);
            Shot(w, "305-menu-" + name.Split(' ')[0].ToLowerInvariant());
            menu.Hide();
            Dispatcher.UIThread.RunJobs();
        }
        w.Close();
    }

    [AvaloniaFact]
    public void Macros_saved_before_the_new_menus_work_as_they_did()
    {
        using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        const string old = """
            {"Id":"old","Name":"Old","Steps":[
            {"Kind":"Shortcut","Shortcut":["ControlLeft","KeyC"]},{"Kind":"MouseDpi","Count":800},{"Kind":"Power","Power":"Restart"},{"Kind":"Print","Target":"a.pdf"},
            {"Kind":"ReadText","Area":"Drawn","SaveTo":"Clipboard"},{"Kind":"ReadCode","Area":"Drawn"},{"Kind":"WaitInput"},{"Kind":"DataList","Variable":"a","Text":"1\n2"},{"Kind":"AppVolume","Target":"a.exe","Volume":50},
            {"Kind":"CloseWindow","Target":"a.exe"},{"Kind":"ChangeWindow","Change":"OnTop"},{"Kind":"PadPage","Page":"2"},{"Kind":"DeckStealth"},{"Kind":"Obs","Obs":"SaveReplay"},{"Kind":"Discord","Discord":"Leave"},
            {"Kind":"IfPing","Target":"google.com"},{"Kind":"EndIf"},{"Kind":"IfWindowActive","Target":"a.exe"},{"Kind":"Else"},{"Kind":"EndIf"},{"Kind":"Repeat","Count":3},{"Kind":"LeaveRepeat"},{"Kind":"EndRepeat"}]}
            """;
        var macro = JsonSerializer.Deserialize(old, ConfigJson.Default.Macro)!;
        Assert.Equal(23, macro.Steps.Count);
        foreach (var s in macro.Steps)
        {
            Assert.Contains(StepCatalog.GroupOf(s), StepCatalog.Groups);
            Assert.NotEmpty(MacroText.Describe(s));
            var d = Settings(model, s, false);
            Assert.Equal(s.Kind, d.Step.Kind);
            Assert.Equal((s.Target, s.Obs, s.Power, s.Change, s.Page), (d.Step.Target, d.Step.Obs, d.Step.Power, d.Step.Change, d.Step.Page));
            d.Close();
        }
    }
}
