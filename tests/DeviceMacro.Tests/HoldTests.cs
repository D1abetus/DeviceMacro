using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>VoiceMacro listens only while a key is down.</summary>
public class HoldTests
{
    static readonly Macro Jump = new() { Steps = [new() { Kind = StepKind.KeyPress, Key = "KeyJ" }] };
    static readonly Macro Forever = new() { Repeat = RepeatMode.Toggle, RepeatDelayMs = 10, Steps = [new() { Kind = StepKind.KeyPress, Key = "KeyR" }] };
    static VoiceSetup Words(Macro m) => new("", VoiceLanguage.English, true, false, [new("a", "jump", true, 0.6, 0, m)]);
    /// <summary>The same speech without the silence that would end it.</summary>
    static float[] Unended() => FakeSpeech.Speech()[..^16000];

    sealed class Rig : IDisposable
    {
        public readonly FakeInput Input = new();
        public readonly FakeAudio Audio = new();
        public readonly FakeSpeech Speech = new() { Says = "Jump." };
        public readonly ConcurrentQueue<string> Notes = new();
        public readonly MacroPlayer Player;
        public readonly VoiceListener Voice;
        public Rig(Macro m)
        {
            Player = new(Input);
            Voice = new(Audio, Speech, Player, Words(m));
            Voice.Noted += (_, text) => Notes.Enqueue(text);
        }
        public int Hits => Notes.Count(n => n.Contains("macro run"));
        public Task Off() => Wait.Until(() => Voice.State == ListenState.Off, "off");
        public void Dispose() { Voice.Dispose(); Player.Dispose(); }
    }

    [Fact]
    public async Task What_was_said_before_the_key_came_up_still_runs_its_macro()
    {
        using var r = new Rig(Jump);
        r.Voice.Hold();
        await Wait.Until(() => r.Voice.State == ListenState.On, "on");
        Assert.True(r.Voice.ByKey);
        r.Audio.Play(Unended());
        await Wait.Until(() => r.Audio.Left == 0, "heard");
        r.Voice.Release();
        await r.Off();
        await Wait.Until(() => r.Input.Log.Contains("-KeyJ"), "macro");
        Assert.Equal(1, r.Hits);
        Assert.False(r.Voice.ByKey);
        // With the key up the microphone is closed, and nothing is heard.
        r.Audio.Play(FakeSpeech.Speech());
        int left = r.Audio.Left;
        await Task.Delay(100);
        Assert.Equal(left, r.Audio.Left);
        Assert.Equal(1, r.Hits);
    }

    [Fact]
    public async Task What_is_said_while_the_model_loads_is_not_lost()
    {
        using var r = new Rig(Jump);
        r.Speech.LoadTime = TimeSpan.FromSeconds(1.5);
        r.Voice.Hold();
        r.Audio.Play(Unended());
        await Wait.Until(() => r.Audio.Left == 0, "heard");
        r.Voice.Release();
        Assert.Equal(0, r.Speech.Loads);
        await r.Off();
        Assert.Equal((1, 1), (r.Hits, r.Speech.Loads));
    }

    [Fact]
    public async Task A_quick_press_never_leaves_the_microphone_open()
    {
        using var r = new Rig(Jump);
        for (int i = 0; i < 30; i++)
        {
            r.Voice.Hold();
            if (i % 3 == 0) await Task.Delay(i);
            r.Voice.Release();
            if (i % 2 == 0) await Task.Delay(i);
        }
        await r.Off();
        await Task.Delay(50);
        Assert.Equal(ListenState.Off, r.Voice.State);
        // And it still works.
        r.Voice.Hold();
        r.Audio.Play(FakeSpeech.Speech());
        await Wait.Until(() => r.Hits == 1, "again");
        r.Voice.Release();
        await r.Off();
    }

    [Fact]
    public async Task A_repeating_macro_goes_on_until_the_word_is_said_again_or_the_window_closes()
    {
        using var r = new Rig(Forever);
        async Task Say()
        {
            r.Voice.Hold();
            r.Audio.Play(FakeSpeech.Speech());
            await Wait.Until(() => r.Audio.Left == 0, "heard");
            r.Voice.Release();
            await r.Off();
        }
        string slot = MacroPlayer.Slot(DeviceIds.Voice, "a");
        await Say();
        await Task.Delay(50);
        Assert.True(r.Player.IsRunning(slot));
        await Say();
        await Wait.Until(() => !r.Player.IsRunning(slot), "stopped by the word");
        await Say();
        Assert.True(r.Player.IsRunning(slot));
        r.Voice.Stop();
        await Wait.Until(() => !r.Player.IsRunning(slot), "stopped");
    }

    [Fact]
    public async Task Problems_and_Stop_end_it_also_when_the_key_stays_down()
    {
        using var r = new Rig(Jump);
        r.Audio.Problem = "No microphone.";
        r.Voice.Hold();
        await Wait.Until(() => r.Notes.Contains("No microphone."), "problem");
        await r.Off();
        await Task.Delay(50);
        Assert.Single(r.Notes, n => n == "No microphone.");
        r.Audio.Problem = null;
        r.Voice.Hold();
        await Wait.Until(() => r.Voice.State == ListenState.On, "on");
        r.Voice.Stop();
        await r.Off();
        await Task.Delay(50);
        Assert.Equal(ListenState.Off, r.Voice.State);
        // The button's listening does not end when the key comes up.
        r.Voice.Start();
        r.Voice.Hold();
        r.Voice.Release();
        await Wait.Until(() => r.Voice.State == ListenState.On, "button");
        await Task.Delay(50);
        Assert.Equal((ListenState.On, false), (r.Voice.State, r.Voice.ByKey));
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public async Task A_word_can_be_tried_when_it_is_added_and_the_shortcut_can_be_held()
    {
        File.Delete(Paths.Config);
        var (input, audio, speech) = (new FakeInput(), new FakeAudio(), new FakeSpeech { Says = "Jump." });
        using var model = new AppModel(new FakeKeyboard(), input, null, null, null, null, audio, speech);
        model.Profile.Voice.Words.Add(new() { Id = "map", Text = "map" });
        model.Config.Macros.Add(new() { Id = "m", Name = "Open map", Steps = [new() { Kind = StepKind.KeyPress, Key = "KeyM" }] });
        model.Profile.ButtonsOf(DeviceIds.Voice)["map"] = new() { Kind = ActionKind.Macro, MacroId = "m" };
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "VoiceMacro");
        static bool Shows(Visual v, string text) => v.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text);

        Click(w, "Add word");
        var add = w.OwnedWindows.OfType<WordWindow>().Single();
        Button Test() => add.GetVisualDescendants().OfType<Button>().Single(b => b.Content is "Test" or "Stop test");
        TextBox Box(Window of) => of.GetVisualDescendants().OfType<TextBox>().First();
        Slider Threshold(Window of) => of.GetVisualDescendants().OfType<Slider>().Single();
        Assert.False(Test().IsEnabled);
        Shot(add, "300-add-word");
        Box(add).Text = "jump, jumping";
        Dispatcher.UIThread.RunJobs();
        // VoiceMacro itself listens too, and runs nothing while a word is tried.
        model.Voice!.Start();
        await Until(() => model.Voice.State == ListenState.On, "the page");
        Click(add, "Test");
        await Until(() => Shows(add, "Say \"jump\" now, a few times."), "trial");
        model.Voice.Stop();
        await Until(() => model.Voice.State == ListenState.Off, "the page off");
        audio.Play(FakeSpeech.Speech());
        await Until(() => Shows(add, "Heard \"Jump.\""), "heard");
        Assert.True(Shows(add, "0.95") && Shows(add, "✓ Runs"));
        speech.Says = "Map";
        audio.Play(FakeSpeech.Speech());
        await Until(() => Shows(add, "✗ \"map\" matched better (0.95)"), "another word");
        speech.Says = "Lamp";
        audio.Play(FakeSpeech.Speech());
        await Until(() => Shows(add, "✗ Under the threshold"), "no match");
        Assert.Empty(input.Log);
        Shot(add, "301-add-word-tested");
        // The threshold decides again about what was said already.
        Threshold(add).Value = 0.97;
        Dispatcher.UIThread.RunJobs();
        Assert.False(Shows(add, "✓ Runs"));
        Threshold(add).Value = 0.7;
        Box(add).Text = "map";
        Dispatcher.UIThread.RunJobs();
        Assert.False(Shows(add, "Heard \"Jump.\""));
        Click(add, "Add");
        Assert.True(add.IsVisible && Shows(add, "\"map\" is already in the list."));
        Box(add).Text = "jump, jumping";
        Dispatcher.UIThread.RunJobs();
        Click(add, "Add");
        await Until(() => !add.IsVisible, "closed");
        var word = model.Profile.Voice.Words.Single(x => x.Id != "map");
        Assert.Equal(("jump, jumping", 0.7), (word.Text, word.Threshold));

        // Cancel leaves the word as it was.
        Click(w, "Edit");
        var edit = w.OwnedWindows.OfType<WordWindow>().Single();
        Assert.Equal("jump, jumping", Box(edit).Text);
        Box(edit).Text = "hop";
        Threshold(edit).Value = 0.5;
        Click(edit, "Cancel");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(("jump, jumping", 0.7), (word.Text, word.Threshold));

        // The shortcut: one press or held down.
        Click(w, "Shortcut");
        var shortcut = w.OwnedWindows.OfType<ListenShortcutWindow>().Single();
        var how = shortcut.GetVisualDescendants().OfType<ComboBox>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "How the shortcut works");
        Assert.Equal(0, how.SelectedIndex);
        how.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Shot(shortcut, "302-hold-shortcut");
        Assert.True(Config.Parse(model.Config.ToJson()).VoiceHold);
        shortcut.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Hold F7", w.Voice!.ListenKeys);
        Assert.True(Shows(w, "Hold F7 to listen, also inside a game"));
        speech.Says = "Map";
        audio.Clear();
        model.OnHotKey(HotKeys.Use.Voice);
        await Until(() => Shows(w, "Let go of F7 to close the microphone"), "held");
        Shot(w, "303-held");
        audio.Play(FakeSpeech.Speech()[..^16000]);
        await Until(() => audio.Left == 0, "said");
        model.OnHotKeyUp(HotKeys.Use.Voice);
        await Until(() => model.Voice.State == ListenState.Off && input.Log.Contains("-KeyM"), "macro after the key came up");
        w.Close();
        File.Delete(Paths.Config);
    }
}
