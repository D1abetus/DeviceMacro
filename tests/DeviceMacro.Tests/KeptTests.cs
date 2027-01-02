using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using static DeviceMacro.Tests.UiTests;

namespace DeviceMacro.Tests;

/// <summary>Older versions, the recycle bin, and variables that are kept.</summary>
public class KeptTests
{
    static MacroStep Key(string k) => new() { Kind = StepKind.KeyPress, Key = k };
    static string Home() => Directory.CreateTempSubdirectory("dm-kept").FullName;

    [Fact]
    public void Ten_versions_are_kept_and_the_bin_is_cleaned()
    {
        string home = Home();
        var gone = new List<Macro>();
        var store = new MacroStore(home) { Gone = gone.Add };
        var at = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var m = new Macro { Id = "../../m", Name = "One", Steps = [] };
        store.Keep(m, at);
        Assert.Empty(store.Versions(m.Id));
        for (int i = 0; i < 13; i++)
        {
            m.Steps = [new() { Kind = StepKind.Wait, Ms = i + 1 }];
            store.Keep(m, at.AddMinutes(i));
            // The same again is no new version, and neither is a new name.
            m.Name = $"Name {i}";
            store.Keep(m, at.AddMinutes(i).AddSeconds(5));
        }
        var all = store.Versions(m.Id);
        Assert.Equal(10, all.Count);
        Assert.Equal((13, at.AddMinutes(12)), (all[0].Macro.Steps[0].Ms, all[0].When));
        Assert.Equal(3, gone.Count);
        // An id of a file from elsewhere does not lead out of the folder.
        Assert.All(Directory.GetFiles(home, "*", SearchOption.AllDirectories), f => Assert.Contains("macro-versions", f));

        store.Drop(m, at);
        var b = new Macro { Id = "b", Name = "Two", Steps = [Key("KeyA")] };
        store.Drop(b, at.AddDays(20));
        Assert.Equal(["Two", "Name 12"], store.Dropped().Select(k => k.Macro.Name));
        store.Clean(at.AddDays(31));
        Assert.Equal("b", Assert.Single(store.Dropped()).Macro.Id);
        Assert.Empty(store.Versions(m.Id));
        store.Remove(store.Dropped()[0], true);
        Assert.Equal(0, store.DroppedCount());
        // A broken file is passed over.
        File.WriteAllText(Path.Combine(home, "deleted-macros", "20270101-120000-000-x.json"), "{ nothing");
        Assert.Empty(store.Dropped());
        Directory.Delete(home, true);
    }

    [Fact]
    public async Task A_counter_goes_on_after_the_app_was_closed()
    {
        string home = Home(), file = Path.Combine(home, "variables.json");
        List<MacroStep> steps = [new() { Kind = StepKind.CreateVariable, Variable = "count", Text = "0", Remember = true }, new() { Kind = StepKind.Calculate, Variable = "count", Text = "count + 1" },
            new() { Kind = StepKind.CreateVariable, Variable = "other", Text = "x" }];
        for (int i = 1; i <= 3; i++)
        {
            string? error = null;
            using var player = new MacroPlayer(new FakeInput());
            player.Failed += (_, why) => error = why;
            using var kept = new VariableFile(player.Variables, file);
            Assert.Null(player.Variables.Get("other"));
            player.Press("x", new() { Id = "m", Steps = steps });
            await Wait.Until(() => player.Running.Count == 0, "the end");
            Assert.Null(error);
            Assert.Equal($"{i}", player.Variables.Get("count"));
        }
        var v = new MacroVariables();
        using (new VariableFile(v, file))
        {
            Assert.Equal(["count"], v.Remembered().Keys);
            v.Remember("COUNT", false);
        }
        Assert.Equal("{}", File.ReadAllText(file));
        File.WriteAllText(file, "broken");
        new VariableFile(new(), file).Dispose();
        Directory.Delete(home, true);
    }

    [AvaloniaFact]
    public void Versions_and_the_bin_bring_macros_back()
    {
        foreach (string f in new[] { "macro-versions", "deleted-macros" }) if (Directory.Exists(Path.Combine(Paths.Folder, f))) Directory.Delete(Path.Combine(Paths.Folder, f), true);
        var (w, model, editor, _) = StepToolTests.Open(new() { Id = "m", Name = "Collect", Steps = [Key("KeyA"), new() { Kind = StepKind.Wait, Ms = 500 }, Key("KeyB")], HotKey = new() { Keys = ["ControlLeft", "KeyM"] } });
        using var _ = model;
        try
        {
            editor.AddRecorded([Key("KeyC")]);
            editor.AddRecorded([Key("KeyD")]);
            // One work is one version, until it is saved.
            Assert.Equal(3, Assert.Single(model.Kept.Versions("m")).Macro.Steps.Count);
            Press(w.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Save"));
            editor.AddRecorded([Key("KeyE")]);
            Assert.Equal([5, 3], model.Kept.Versions("m").Select(k => k.Macro.Steps.Count));

            var menu = (MenuFlyout)w.GetVisualDescendants().OfType<StepsPane>().First().List.ContextFlyout!;
            menu.ShowAt(w);
            Dispatcher.UIThread.RunJobs();
            var item = menu.Items.OfType<MenuItem>().Single(i => i.Header as string == "Older versions");
            item.RaiseEvent(new(MenuItem.ClickEvent));
            menu.Hide();
            Dispatcher.UIThread.RunJobs();
            var d = w.OwnedWindows.OfType<VersionsWindow>().Single();
            d.GetVisualDescendants().OfType<ListBox>().Single().SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Shot(d, "m620-versions");
            Press(d.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Go back to this version"));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(3, editor.Macro.Steps.Count);
            Assert.Equal([6, 5, 3], model.Kept.Versions("m").Select(k => k.Macro.Steps.Count));

            var second = new Macro { Id = "n", Name = "Second", Steps = [Key("KeyA")] };
            model.Config.Macros.Add(second);
            model.DeleteMacros([second, editor.Macro]);
            var page = new MacroFolderPage(model, Config.General);
            var win = new Window { Width = 1200, Height = 700, Content = page };
            win.Show();
            page.Load();
            Dispatcher.UIThread.RunJobs();
            Shot(win, "m621-bin-button");
            Press(win.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Recycle bin (2)"));
            Dispatcher.UIThread.RunJobs();
            var bin = win.OwnedWindows.OfType<BinWindow>().Single();
            Shot(bin, "m622-bin");
            Press(bin.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Restore Collect"));
            Dispatcher.UIThread.RunJobs();
            bin.Close();
            Dispatcher.UIThread.RunJobs();
            var back = Assert.Single(model.Config.Macros);
            Assert.Equal(("m", "Collect", 3), (back.Id, back.Name, back.Steps.Count));
            Assert.Equal(["ControlLeft", "KeyM"], back.HotKey!.Keys);
            Assert.Equal(1, model.Kept.DroppedCount());
            win.Close();

            model.Variables.Remember("count");
            model.Variables.Set("count", "12");
            var settings = new RecorderSettingsWindow(model);
            settings.Show();
            settings.GetVisualDescendants().OfType<TabControl>().First().SelectedIndex = 4;
            Dispatcher.UIThread.RunJobs();
            Shot(settings, "m623-variables");
            Press(settings.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Forget count"));
            Assert.Empty(model.Variables.Remembered());
            settings.Close();
        }
        finally { w.Close(); }
    }
}
