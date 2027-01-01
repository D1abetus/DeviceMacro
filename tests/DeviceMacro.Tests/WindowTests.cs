using System.Collections.Concurrent;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class SharedListeningTests
{
    static VoiceSetup Words(params TriggerSetup[] words) => new("", VoiceLanguage.English, true, false, words);
    static Macro Holding(string key) => new() { Repeat = RepeatMode.Toggle, Steps = [new() { Kind = StepKind.KeyDown, Key = key }, new() { Kind = StepKind.Wait, Ms = 60000 }] };

    [Fact]
    public async Task Two_listeners_share_the_model_and_the_cooldown_and_stop_only_their_own_macros()
    {
        var input = new FakeInput();
        var (speech, one, two) = (new FakeSpeech { Says = "jump" }, new FakeAudio(), new FakeAudio());
        using var player = new MacroPlayer(input);
        var (shared, heard, notes) = (new SharedSpeech(speech), new HeardLately(), new ConcurrentQueue<string>());
        var setup = Words(new TriggerSetup("a", "jump", true, 0.6, 3600, Holding("KeyJ")), new("b", "run", true, 0.6, 0, Holding("KeyR")));
        using var first = new VoiceListener(one, shared, player, setup, heard) { KeepModel = TimeSpan.FromMilliseconds(50) };
        using var second = new VoiceListener(two, shared, player, setup, heard) { KeepModel = TimeSpan.FromMilliseconds(50) };
        second.Noted += (_, text) => notes.Enqueue(text);
        first.Start();
        second.Start();
        await Wait.Until(() => first.State == ListenState.On && second.State == ListenState.On, "both listening");
        Assert.Equal(1, speech.Loads);

        one.Play(FakeSpeech.Speech());
        await Wait.Until(() => input.Log.Contains("+KeyJ"), "the macro");
        // The same word through another microphone would stop the macro that it just started.
        two.Play(FakeSpeech.Speech());
        await Wait.Until(() => notes.Any(n => n.EndsWith("another window just heard it")), "heard twice");
        Assert.DoesNotContain("-KeyJ", input.Log);

        second.Stop();
        await Wait.Until(() => second.State == ListenState.Off, "the second one stopped");
        await Task.Delay(150);
        Assert.DoesNotContain("-KeyJ", input.Log);
        Assert.Equal(0, speech.Disposed);
        first.Stop();
        await Wait.Until(() => first.State == ListenState.Off && input.Log.Contains("-KeyJ"), "the first one stopped");
        await Wait.Until(() => speech.Disposed == 1, "the model is let go");
        second.Start();
        await Wait.Until(() => second.State == ListenState.On && speech.Loads == 2, "again");
    }

    [Fact]
    public async Task Waiting_for_a_model_that_another_window_loads_can_be_stopped()
    {
        var speech = new FakeSpeech { LoadTime = TimeSpan.FromMinutes(1) };
        using var player = new MacroPlayer(new FakeInput());
        var shared = new SharedSpeech(speech);
        using var first = new VoiceListener(new FakeAudio(), shared, player, Words());
        using var second = new VoiceListener(new FakeAudio(), shared, player, Words());
        first.Start();
        await Wait.Until(() => first.Detail.StartsWith("Loading"), "loading");
        second.Start();
        await Wait.Until(() => second.Detail.StartsWith("Loading"), "waiting");
        second.Stop();
        await Wait.Until(() => second.State == ListenState.Off, "the waiting one stopped");
        Assert.Equal(ListenState.Starting, first.State);
    }

    [Fact]
    public void Each_window_keeps_its_own_source()
    {
        var c = Config.Parse("{}");
        c.VoiceInput = "Headset";
        c.SetVoiceInput(3, "Webcam");
        Assert.Equal(("Headset", "Headset", "Webcam"), (c.VoiceSetup().Input, c.VoiceSetup(2).Input, c.VoiceSetup(3).Input));
        c.SoundSourceOf(1).Device = "Speakers";
        c.SoundSourceOf(2).Device = "Line";
        Assert.Equal(("Speakers", "Line", "Speakers"), (c.SoundSetup().Source.Device, c.SoundSetup(2).Source.Device, c.SoundSetup(3).Source.Device));
        c.StartFromHome(DeviceIds.Sound, 2);
        c.StartFromHome(DeviceIds.Voice, 3);
        Assert.Equal(("Speakers", "Headset"), (c.SoundSetup(2).Source.Device, c.VoiceSetup(3).Input));
    }
}

public partial class UiTests
{
    static async Task Until(Func<bool> ready, string what) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return ready(); }, what);
    static ComboBox BoxOf(Window w, string name) => w.GetVisualDescendants().OfType<ComboBox>().Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == name);

    [AvaloniaFact]
    public async Task Each_window_listens_to_its_own_source()
    {
        File.Delete(Paths.Config);
        var audio = new FakeAudio();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: audio, speech: new FakeSpeech());
        model.Profile.Sound.Clips.Add(new() { Id = "bell", Name = "Bell", File = model.Sound!.Save(FakeAudio.Tone(1500, 1200)) });
        model.Profile.Voice.Words.Add(new() { Id = "jump", Text = "jump" });
        (model.Config.VoiceInput, model.Profile.Sound.Device) = ("Headset", "Speakers");
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "Home");

        Press(Named(w, "VoiceMacro in its own window"));
        var two = w.PopOut("VoiceMacro");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("VoiceMacro 3", two.Title); // the main window is the first
        model.Config.SetVoiceInput(2, "Webcam");
        model.Config.SetVoiceInput(3, "Webcam");
        two.Close();
        Dispatcher.UIThread.RunJobs();
        two = w.PopOut("VoiceMacro"); // the closed one is used again
        Assert.Equal("VoiceMacro 3", two.Title);
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
        // A window starts from the settings of the home page, also when an earlier one had something else.
        Assert.Equal("Headset", model.Config.VoiceInputOf(3));
        Assert.Equal(1, BoxOf(two, "Microphone").SelectedIndex);
        BoxOf(two, "Microphone").SelectedIndex = 0;
        Assert.Equal(("Headset", "Webcam", ""), (model.Config.VoiceInput, model.Config.VoiceInputOf(2), model.Config.VoiceInputOf(3)));

        // The shortcut leaves the main window alone while that shows something else.
        model.OnHotKey(HotKeys.Use.Voice);
        await Until(() => model.VoiceOf(2).State == ListenState.On && model.VoiceOf(3).State == ListenState.On, "the two windows");
        Assert.Equal(ListenState.Off, model.VoiceOf(1).State);
        model.OnHotKey(HotKeys.Use.Voice);
        await Until(() => Enumerable.Range(1, 3).All(n => model.VoiceOf(n).State == ListenState.Off), "the two windows off");
        audio.Opened.Clear();

        // The shortcut starts and stops all open windows.
        OpenPart(w, "VoiceMacro");
        model.OnHotKey(HotKeys.Use.Voice);
        await Until(() => Enumerable.Range(1, 3).All(n => model.VoiceOf(n).State == ListenState.On), "all three");
        Assert.Equal(["", "Headset", "Webcam"], audio.Opened.Select(o => o.Device).Order());
        // A closed window does not listen, and the others go on.
        two.Close();
        await Until(() => model.VoiceOf(3).State == ListenState.Off, "the closed one");
        Assert.Equal(ListenState.On, model.VoiceOf(2).State);
        model.OnHotKey(HotKeys.Use.Voice);
        await Until(() => model.VoiceOf(1).State == ListenState.Off && model.VoiceOf(2).State == ListenState.Off, "off");
        model.OnHotKey(HotKeys.Use.Voice);
        await Until(() => model.VoiceOf(2).State == ListenState.On, "on again");
        Assert.Equal(ListenState.Off, model.VoiceOf(3).State);
        model.OnHotKey(HotKeys.Use.Voice);
        await Until(() => model.VoiceOf(1).State == ListenState.Off && model.VoiceOf(2).State == ListenState.Off, "off again");

        audio.Opened.Clear();
        OpenPart(w, "SoundMacro");
        var more = w.PopOut("SoundMacro");
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Speakers", model.Config.SoundSourceOf(2).Device);
        (model.Config.SoundSourceOf(2).Device, model.Config.SoundSourceOf(2).Microphone) = ("Line", true);
        model.SoundsChosen(null);
        Assert.Equal("Speakers", model.Profile.Sound.Device);
        PressListen(more, "Listen");
        await Until(() => model.SoundOf(2).State == ListenState.On, "the second SoundMacro");
        Assert.Equal((ListenState.Off, new AudioSource("Line", false)), (model.SoundOf(1).State, audio.Opened.Single()));
        Shot(more, "200-soundmacro-2");
        Shot(w, "201-left-edge");
        // The sounds are the same in both, and what one changes the other shows.
        model.Profile.Sound.Clips[0].Name = "Doorbell";
        model.Touch();
        Dispatcher.UIThread.RunJobs();
        foreach (var x in new Window[] { w, more }) Assert.Contains(x.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "Doorbell");

        // Every window of ClipMacro has a sound of its own.
        PartWindow clip = w.PopOut("ClipMacro"), another = w.PopOut("ClipMacro");
        Assert.Equal(3, new[] { w.ClipMacro, clip.Part, Assert.IsType<ClipPart>(another.Part) }.Distinct().Count());
        another.Close();
        clip.Close();
        w.Close();
        File.Delete(Paths.Config);
    }

    [AvaloniaFact]
    public async Task Many_macros_are_edited_and_played_in_their_own_windows()
    {
        File.Delete(Paths.Config);
        var input = new FakeInput();
        using var model = Model(input, new FakeDesktop(), new FakeWatcher());
        Macro Long(string id, string key) => new() { Id = id, Name = id, Folder = Config.General, Steps = [new() { Kind = StepKind.KeyDown, Key = key }, new() { Kind = StepKind.Wait, Ms = 60000 }] };
        Macro a = Long("Reel", "KeyA"), b = Long("Cast", "KeyB");
        model.Config.Macros.AddRange([a, b]);
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "Home");
        PartWindow one = w.PopOut("Macro Recorder"), two = w.PopOut("Macro Recorder");
        RecorderPart first = (RecorderPart)one.Part, second = (RecorderPart)two.Part;
        first.Edit(a, false);
        second.Edit(b, false);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(("Reel - Macro Recorder", "Cast - Macro Recorder"), (one.Title, two.Title));
        // The same macro is not opened twice.
        second.Editor!.Close();
        second.Edit(a, false);
        Assert.Null(second.Editor);
        second.Edit(b, false);
        Dispatcher.UIThread.RunJobs();

        string PlayText(Window x) => x.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text is "PLAY" or "PAUSE").Text!;
        Press(WithText(one, "PLAY"));
        await Until(() => input.Log.Contains("+KeyA"), "the first macro");
        Assert.Equal(("PAUSE", "PLAY"), (PlayText(one), PlayText(two)));
        Press(WithText(two, "PLAY"));
        await Until(() => input.Log.Contains("+KeyB"), "the second macro");
        Assert.Equal(("PAUSE", "PAUSE"), (PlayText(one), PlayText(two)));
        Assert.False(model.Running.Count != 2);
        Shot(two, "202-second-macro");
        // The shortcut is for the window that was used last.
        model.Recorder.Open(second.Editor!);
        Assert.Equal((false, true), (model.Recorder.KeyStops("Reel"), model.Recorder.KeyStops("Cast")));
        model.Recorder.OnHotKey(HotKeys.Use.Play);
        await Until(() => PlayText(two) == "PLAY", "the second one stopped");
        Assert.Contains("-KeyB", input.Log);
        Assert.DoesNotContain("-KeyA", input.Log);
        Assert.Equal("PAUSE", PlayText(one));

        // Closing a window stops what it played, and the next window starts from the folders.
        model.Recorder.OnHotKey(HotKeys.Use.Play);
        await Until(() => PlayText(two) == "PAUSE", "again");
        two.Close();
        await Until(() => !model.Recorder.Plays("Cast"), "closed");
        Assert.True(model.Recorder.Plays("Reel"));
        Assert.Null(second.Editor);
        model.Recorder.OnHotKey(HotKeys.Use.Play);
        await Until(() => model.Recorder.State == RecorderState.Idle, "all stopped");

        // A recording goes to the window that started it, also when another one is used meanwhile.
        two = w.PopOut("Macro Recorder");
        Assert.Same(second, two.Part);
        second.Edit(b, false);
        Dispatcher.UIThread.RunJobs();
        first.Editor!.Record();
        await Until(() => model.Recorder.RecordsFor(first.Editor), "recording");
        model.Recorder.Open(second.Editor!);
        Assert.False(WithText(two, "RECORD").IsEffectivelyEnabled);
        model.Recorder.StopRecording();
        await Until(() => model.Recorder.State == RecorderState.Idle, "recorded");
        w.Close();
        File.Delete(Paths.Config);
    }

    [AvaloniaFact]
    public async Task Devices_open_in_windows_of_their_own()
    {
        File.Delete(Paths.Config);
        using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher(), new FakeMouse { Full = true });
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        Button? Tab(Window x, string name) => x.GetVisualDescendants().OfType<Button>().SingleOrDefault(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == name);
        const string keyboard = "K95 RGB Platinum", mouse = "G502 X PLUS";
        await Until(() => model.Session.Status.Connected && model.Mouse!.Status.Connected && Tab(w, keyboard) != null && Tab(w, mouse) != null, "connect");
        Press(Tab(w, keyboard)!);
        PartWindow one = w.PopOut("DeviceMacro"), two = w.PopOut("DeviceMacro");
        Dispatcher.UIThread.RunJobs();
        bool Has(Window x, Page page) => x.GetVisualDescendants().Contains(page);
        Assert.True(Has(one, w.Keyboard) && Has(two, w.Mouse!));
        Assert.Equal(($"{keyboard} - DeviceMacro", $"{mouse} - DeviceMacro"), (one.Title, two.Title));
        Assert.Contains("another window", ToolTip.GetTip(Tab(two, keyboard)!) as string);
        Shot(one, "203-device-1");
        Shot(two, "204-device-2");
        // A device that is open elsewhere stays there.
        Press(Tab(two, keyboard)!);
        Assert.True(Has(one, w.Keyboard) && Has(two, w.Mouse!));
        // The main window has none left, and a press there brings the right window to the front.
        Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "Every connected device is open in another window");
        Shot(w, "205-main-without-devices");
        OpenPart(w, "Home");
        // There are no devices left for a third window until one is closed.
        var three = w.PopOut("DeviceMacro");
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(three.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "Every connected device is open in another window");
        two.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.True(Has(three, w.Mouse!));
        three.Close();
        Dispatcher.UIThread.RunJobs();
        Press(Tab(one, mouse)!);
        Assert.True(Has(one, w.Mouse!));
        one.Close();
        OpenPart(w, "DeviceMacro");
        Assert.True(Has(w, w.Keyboard) || Has(w, w.Mouse!));
        // A window can take a device from the main window while that shows something else.
        OpenPart(w, "Home");
        one = w.PopOut("DeviceMacro");
        two = w.PopOut("DeviceMacro");
        Dispatcher.UIThread.RunJobs();
        Assert.True(Has(one, w.Mouse!) && Has(two, w.Keyboard));
        one.Close();
        Dispatcher.UIThread.RunJobs();
        Press(Tab(two, mouse)!);
        Assert.True(Has(two, w.Mouse!));
        OpenPart(w, "DeviceMacro");
        Dispatcher.UIThread.RunJobs();
        Assert.True(Has(w, w.Keyboard) && Has(two, w.Mouse!));
        w.Close();
        File.Delete(Paths.Config);
    }
}
