using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>The search above the menus of the recorder.</summary>
public partial class UiTests
{
    [AvaloniaTheory]
    [InlineData("wait", "Wait")]
    [InlineData("restart", "Restart")]
    [InlineData("print", "Print")]
    [InlineData("CLICK", "Mouse click")]
    [InlineData("mou cli", "Mouse click")]
    [InlineData("click mouse", "Mouse click")]
    [InlineData("loop", "REPEAT")]
    [InlineData("scroll", "Mouse wheel")]
    [InlineData("qr", "Find or read barcode / QR code")]
    [InlineData("  excel ", "Excel command")]
    [InlineData("zip", "Zip or unzip")]
    [InlineData("password", "Type a hidden text")]
    [InlineData("webcam", "Take a picture with the camera")]
    [InlineData("drag", "Drag with the mouse")]
    public void The_search_finds_a_step_first(string text, string first) => Assert.Equal(first, StepSearch.Find(text)[0].Choice.Name);

    [AvaloniaFact]
    public void The_search_knows_every_step_of_the_menus_once()
    {
        var all = StepSearch.Find("").Select(f => f.Choice).ToList();
        Assert.Empty(StepCatalog.Groups.SelectMany(g => g.Choices).Distinct().Except(all).Select(c => c.Name));
        Assert.Equal(StepCatalog.Groups.SelectMany(g => g.Choices).Distinct().Count(), all.Count);
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.Equal("Screen, Wait", StepSearch.Find("wait for an image")[0].Menus);
        Assert.Equal(["Change Launchpad page", "Change Stream Deck page"], StepSearch.Find("next page").Select(f => f.Choice.Name));
        Assert.Empty(StepSearch.Find("xyzzy"));
        Assert.Empty(StepSearch.Find("click xyzzy"));
        // A step that gets a new name needs it here too.
        Assert.All(StepSearch.Also.Keys, name => Assert.Contains(all.SelectMany(c => c.Ways.Select(x => x.Choice).Prepend(c)), c => c.Name == name));
    }

    [AvaloniaFact]
    public void A_step_is_added_from_the_search()
    {
        var macro = new Macro { Id = "m", Name = "m", Steps = [new() { Kind = StepKind.Comment, Text = "first" }] };
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: new FakeDesktop());
        model.Config.Macros.Add(macro);
        var editor = new MacroEditor(model, macro);
        var w = new Window { Width = 1390, Height = 760, Content = editor };
        // As in the app's own windows.
        w.AddHandler(InputElement.KeyDownEvent, (_, e) => editor.OnKey(e, true), Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        w.Show();
        Dispatcher.UIThread.RunJobs();
        var button = w.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Search steps");
        var mouse = w.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Mouse");
        Assert.True(button.TranslatePoint(default, w)!.Value.Y < mouse.TranslatePoint(default, w)!.Value.Y);
        var box = (StepSearchBox)((Flyout)button.Flyout!).Content!;
        TextBox Text() => box.Children.OfType<TextBox>().Single();
        ListBox List() => box.GetVisualDescendants().OfType<ListBox>().Single();
        void Push(Key key, RawInputModifiers with = RawInputModifiers.None)
        {
            (TopLevel.GetTopLevel(Text()) ?? w).KeyPress(key, with, PhysicalKey.None, null);
            Dispatcher.UIThread.RunJobs();
        }
        void Type(string text)
        {
            TopLevel.GetTopLevel(Text())!.KeyTextInput(text);
            Dispatcher.UIThread.RunJobs();
        }

        w.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(button.Flyout!.IsOpen);
        Assert.True(Text().IsFocused);
        Shot(w, "260-search-all");
        Type("wait");
        Shot(w, "261-search-wait");
        Push(Key.Escape);
        Assert.False(button.Flyout.IsOpen);

        // The arrows and Enter pick a step, and one without settings goes to the macro at once. The steps behind stay as they are.
        Press(button);
        button.Flyout.ShowAt(button);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("", Text().Text ?? "");
        Type("sleep");
        Push(Key.Delete);
        Push(Key.Down);
        Push(Key.Up);
        Assert.Equal("Sleep", ((FoundStep)List().SelectedItem!).Choice.Name);
        Push(Key.Enter);
        Assert.False(button.Flyout.IsOpen);
        Assert.Equal([StepKind.Comment, StepKind.Power], macro.Steps.Select(s => s.Kind));

        // A click opens the settings of a step that has them.
        button.Flyout.ShowAt(button);
        Dispatcher.UIThread.RunJobs();
        Type("xyzzy");
        Assert.Equal(0, List().ItemCount);
        Push(Key.Enter);
        Assert.True(button.Flyout.IsOpen);
        Text().Text = "scroll";
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
        var row = List().GetRealizedContainers().First();
        var top = TopLevel.GetTopLevel(row)!;
        var at = row.TranslatePoint(new(40, 10), top)!.Value;
        top.MouseDown(at, Avalonia.Input.MouseButton.Left);
        top.MouseUp(at, Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.False(button.Flyout.IsOpen);
        Click(Asked<StepDialog>(w)!, "OK");
        Assert.Equal(StepKind.Scroll, macro.Steps[^1].Kind);
        w.Close();
    }
}
