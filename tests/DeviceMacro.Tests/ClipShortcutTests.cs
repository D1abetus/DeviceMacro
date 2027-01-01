using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class ClipShortcutTests
{
    static Button Find(ClipPart page, string name) => page.GetVisualDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b) == name);
    static async Task Until(Func<bool> ready, string what) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return ready(); }, what);
    static IEnumerable<float> Tone(double seconds) => ClipMacroTests.Sine(300, seconds, 0.3);

    static void Press(Button b)
    {
        Assert.True(b.IsEnabled);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task Pause_and_the_eight_shortcuts()
    {
        File.Delete(Paths.Config);
        var (audio, sounds) = (new FakeAudio(), new FakeSounds { Long = true });
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), sounds: sounds, audio: audio);
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        void Hit(HotKeys.Use use) { model.OnHotKey(use); Dispatcher.UIThread.RunJobs(); }
        var clips = model.Clips!;
        bool Paused() => clips.Takes is [{ Paused: true }];

        // Nothing happens, and no key is taken, before ClipMacro is open.
        Assert.All(Shortcuts.OfClips, u => Assert.Empty(Shortcuts.Keys(model.Config, u)));
        Assert.False(model.ClipParts.Any);
        Hit(HotKeys.Use.ClipRecord);
        Assert.False(clips.Recording);
        w.Open("ClipMacro");
        Dispatcher.UIThread.RunJobs();
        Assert.True(model.ClipParts.Any);
        var page = w.ClipMacro;
        Button pause = Find(page, "Pause"), stop = Find(page, "Stop"), record = Find(page, "Record"), play = Find(page, "Play");
        // To the left of Stop.
        Assert.Equal(1, ((Panel)stop.Parent!).Children.IndexOf(stop) - ((Panel)pause.Parent!).Children.IndexOf(pause));
        Assert.False(pause.IsEnabled);

        // A recording is paused with the button. What is heard meanwhile is left out.
        audio.Play(Tone(1));
        Hit(HotKeys.Use.ClipRecordPause);
        await Until(() => audio.Left == 0 && clips.Takes is [{ Seconds: > 0.9 }] && pause.IsEnabled, "the recording");
        await Until(() => { if (!Paused()) Press(pause); return Paused(); }, "the pause");
        await Until(() => record.IsEnabled, "Record to go on with");
        audio.Play(Tone(2));
        await Until(() => audio.Left == 0, "the sound in the pause");
        UiTests.Shot(w, "230-clipmacro-paused");
        Press(record);
        await Until(() => !Paused(), "going on with Record");
        foreach (var use in new[] { HotKeys.Use.ClipRecordPause, HotKeys.Use.ClipPause })
        {
            Hit(use);
            await Until(Paused, $"{use} pauses");
            Hit(use);
            await Until(() => !Paused(), $"{use} goes on");
        }
        Hit(HotKeys.Use.ClipPause);
        await Until(Paused, "another pause");
        Hit(HotKeys.Use.ClipRecord);
        await Until(() => !Paused(), "Record goes on");
        // Those for playing do nothing to a recording.
        Hit(HotKeys.Use.ClipPlayPause);
        Hit(HotKeys.Use.ClipPlayStop);
        Hit(HotKeys.Use.ClipPlay);
        Assert.True(clips.Recording && !Paused());
        // It can be stopped from another page, and then the keys are left to others.
        w.Open("Home");
        Dispatcher.UIThread.RunJobs();
        Assert.True(model.ClipParts.Any);
        Hit(HotKeys.Use.ClipStop);
        await Until(() => !clips.Recording && !model.ClipParts.Any, "the stop from another page");
        w.Open("ClipMacro");
        await Until(() => page.Sound != null && !page.Busy, "the clip");
        Assert.InRange(page.Sound!.Seconds, 1, 2.5);

        // Playing.
        Hit(HotKeys.Use.ClipPlayPause);
        await Until(() => page.View.Playing > 4800, "playing");
        Press(pause);
        await Until(() => play.IsEnabled, "the pause of the clip");
        double at = page.View.Playing!.Value;
        Assert.True(at > 4800);
        UiTests.Shot(w, "232-clipmacro-clip-paused");
        Press(play);
        await Until(() => page.View.Playing > at, "Play goes on");
        foreach (var (first, next) in new[] { (HotKeys.Use.ClipPlayPause, HotKeys.Use.ClipPlayPause), (HotKeys.Use.ClipPause, HotKeys.Use.ClipPlay), (HotKeys.Use.ClipPause, HotKeys.Use.ClipPause) })
        {
            Hit(first);
            await Until(() => play.IsEnabled, $"{first} pauses");
            at = page.View.Playing!.Value;
            Hit(next);
            await Until(() => page.View.Playing > at, $"{next} goes on");
        }
        Hit(HotKeys.Use.ClipPlayStop);
        await Until(() => play.IsEnabled && page.View.Playing == null, "Play / Stop stops");
        Hit(HotKeys.Use.ClipPlayStop);
        await Until(() => page.View.Playing > 0, "Play / Stop plays");
        Hit(HotKeys.Use.ClipStop);
        await Until(() => play.IsEnabled && page.View.Playing == null, "Stop");
        Assert.False(pause.IsEnabled || stop.IsEnabled);

        // Record / Stop, in the window that was used last. Stop reaches the other one too.
        var two = w.NewClipWindow();
        Dispatcher.UIThread.RunJobs();
        Hit(HotKeys.Use.ClipRecordStop);
        await Until(() => clips.Takes is [{ By: var by }] && by == two.Part, "the second window");
        model.ClipParts.Use(page);
        Hit(HotKeys.Use.ClipStop);
        await Until(() => !clips.Recording, "Stop for the other window");
        await Until(() => Find((ClipPart)two.Part, "Record").IsEnabled && !Find((ClipPart)two.Part, "Stop").IsEnabled, "the end of that recording");
        model.ClipParts.Use((ClipPart)two.Part);
        // One that opens minimized, with a recording of a button, does not take the shortcuts.
        var waiting = w.NewClipWindow(true);
        Dispatcher.UIThread.RunJobs();
        Hit(HotKeys.Use.ClipRecordStop);
        // A sound is open there, so it asks first. Another press does not ask twice.
        Hit(HotKeys.Use.ClipRecordStop);
        Assert.False(clips.Recording);
        Press(two.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Record to end"));
        await Until(() => clips.Takes is [{ By: var by }] && by == two.Part && Find((ClipPart)two.Part, "Pause").IsEnabled, "recording again");
        // A window that closes lets go of the keys, also when it was recording.
        two.Close();
        Dispatcher.UIThread.RunJobs();
        // It has a recording that is not saved, so it asks first.
        Press(two.GetVisualDescendants().OfType<Button>().Concat(((ClipPart)two.Part).View.GetVisualDescendants().OfType<Button>()).First(b => b.Content as string == "Don't save"));
        waiting.Close();
        w.Open("Home");
        await Until(() => !clips.Recording, "the end with the window");
        Assert.False(model.ClipParts.Any);
        w.Close();
    }

    [AvaloniaFact]
    public void The_shortcuts_are_chosen_in_the_settings()
    {
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: new FakeAudio());
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        w.Open("ClipMacro");
        Dispatcher.UIThread.RunJobs();
        var page = w.ClipMacro;
        Press(page.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Settings"));
        var settings = w.OwnedWindows.OfType<ClipSettingsWindow>().Single();
        Assert.True(model.Recorder.Aside);
        var tabs = settings.GetVisualDescendants().OfType<TabControl>().Single();
        Assert.Equal(["General", "Audio", "Shortcuts"], tabs.Items.OfType<TabItem>().Select(t => t.Header));
        tabs.SelectedIndex = 2;
        Dispatcher.UIThread.RunJobs();
        var pickers = settings.GetVisualDescendants().OfType<ShortcutPicker>().ToList();
        Assert.Equal(8, pickers.Count);
        void Choose(int picker, string key)
        {
            var box = pickers[picker].GetVisualDescendants().OfType<ComboBox>().Single();
            box.SelectedIndex = InputKeys.All.Select(k => k.Id).ToList().IndexOf(key);
            Dispatcher.UIThread.RunJobs();
        }
        Choose(0, "F6");
        Assert.Equal(["F6"], model.Config.ClipKeys.RecordPause);
        UiTests.Shot(settings, "231-clipmacro-shortcuts");

        // F9 is Record / Stop of the Macro Recorder. Unbind takes it from there.
        Choose(1, "F9");
        Assert.Empty(model.Config.ClipKeys.RecordStop);
        var clash = settings.OwnedWindows.OfType<ShortcutClashWindow>().Single();
        Assert.Contains(clash.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "F9 is already used for: Record / Stop in the Macro Recorder.");
        Press(clash.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Unbind"));
        Assert.Equal(["F9"], model.Config.ClipKeys.RecordStop);
        Assert.Empty(model.Config.Recorder.RecordKeys);
        Assert.Equal("Record / Pause in ClipMacro", Shortcuts.Clashes(model.Config, ["F6"], []).Single().Name);
        settings.Close();
        Assert.False(model.Recorder.Aside);
        Assert.EndsWith("(F9)", ToolTip.GetTip(Find(page, "Record")) as string);

        // They are kept, and a file from before them has none.
        model.Save();
        var read = Config.Load(Paths.Config, out _);
        Assert.Equal("F6 F9", string.Join(' ', read.ClipKeys.RecordPause.Concat(read.ClipKeys.RecordStop)));
        w.Close();
        File.Delete(Paths.Config);
        Assert.Empty(Config.Load(Paths.Config, out _).ClipKeys.Stop);
    }
}
