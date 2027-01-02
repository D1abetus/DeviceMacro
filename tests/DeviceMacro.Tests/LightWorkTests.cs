using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>Work that is left out because nobody would see it.</summary>
public class LightWorkTests
{
    static void Draw(Window w) { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); Dispatcher.UIThread.RunJobs(); }

    [AvaloniaFact]
    public void What_moves_sleeps_while_the_window_is_minimized_hidden_or_shows_another_page()
    {
        int drawn = 0;
        var what = new Border();
        // The long time keeps the timer itself from ticking here.
        var timer = SightTimer.For(what, 3_600_000, () => drawn++);
        Assert.False(timer.IsEnabled);
        var w = new Window { Content = what };
        w.Show();
        Assert.True(timer.IsEnabled);

        w.WindowState = WindowState.Minimized;
        Assert.False(timer.IsEnabled);
        int before = drawn;
        w.WindowState = WindowState.Normal;
        // It is up to date at once.
        Assert.Equal((true, before + 1), (timer.IsEnabled, drawn));

        w.Hide();
        Assert.False(timer.IsEnabled);
        w.Show();
        Assert.True(timer.IsEnabled);

        w.Content = null;
        Assert.False(timer.IsEnabled);
        // The window does not wake what is not on it any more.
        w.WindowState = WindowState.Minimized;
        w.WindowState = WindowState.Normal;
        Assert.False(timer.IsEnabled);
        w.Content = what;
        Assert.True(timer.IsEnabled);
        w.Close();
        Assert.False(timer.IsEnabled);
    }

    [AvaloniaFact]
    public void Cards_stay_in_the_window_when_something_else_changes()
    {
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: new FakeDesktop(), watcher: new FakeWatcher());
        var c = model.Config;
        for (int i = 0; i < 40; i++) c.Macros.Add(new() { Id = $"m{i}", Name = $"Macro {i:00}", Folder = Config.General, Steps = [new() { Kind = StepKind.KeyPress, Key = "KeyA" }] });
        c.MacroSort = MacroSort.Name;
        var w = new MainWindow(model) { Width = 1200, Height = 800 };
        w.Show();
        w.Open("Macro Recorder");
        Draw(w);
        List<MacroCard> Cards() => [.. w.GetVisualDescendants().OfType<MacroCard>()];
        string[] Order() => [.. Cards().OrderBy(a => a.Bounds.Y).ThenBy(a => a.Bounds.X).Select(a => a.Macro.Id)];
        string[] Names(IEnumerable<int> all) => [.. all.Select(i => $"m{i}")];
        var first = Cards();
        int left = 0;
        foreach (var card in first) card.DetachedFromVisualTree += (_, _) => left++;
        var scroll = first[0].FindAncestorOfType<ScrollViewer>()!;
        scroll.Offset = new(0, 300);
        Draw(w);

        model.Touch();
        Draw(w);
        Assert.Equal((0, 300), (left, scroll.Offset.Y));
        Assert.Equal(first, Cards());

        // A macro that is renamed gets a new card, and goes to its new place. The others stay.
        c.Macros[0].Name = "Macro 99";
        model.Touch();
        Draw(w);
        Assert.Equal((1, 300), (left, scroll.Offset.Y));
        Assert.Equal(Names([.. Enumerable.Range(1, 39), 0]), Order());

        c.MacroSort = MacroSort.NameBack;
        model.Touch();
        Draw(w);
        Assert.Equal(1, left);
        Assert.Equal(Names([0, .. Enumerable.Range(1, 39).Reverse()]), Order());

        c.Macros.RemoveAll(m => m.Id is "m5" or "m39");
        model.Touch();
        Draw(w);
        Assert.Equal(3, left);
        Assert.Equal(Names([0, .. Enumerable.Range(1, 38).Reverse().Where(i => i != 5)]), Order());

        // The other look has cards of its own.
        c.MacroRows = true;
        model.Touch();
        Draw(w);
        Assert.Equal(38, Cards().Count);
        Assert.Equal(38, Cards().Select(a => a.Bounds.Y).Distinct().Count());

        c.Macros.Clear();
        model.Touch();
        Draw(w);
        Assert.Empty(Cards());
        c.Macros.Add(new() { Id = "new", Name = "New", Folder = Config.General });
        model.Touch();
        Draw(w);
        Assert.Equal("new", Assert.Single(Cards()).Macro.Id);
        w.Close();
    }
}
