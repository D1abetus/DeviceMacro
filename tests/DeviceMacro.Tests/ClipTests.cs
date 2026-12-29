using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class ClipTests
{
    readonly FakeAudio _audio = new();
    readonly string _folder = Path.Combine(Directory.CreateTempSubdirectory().FullName, "clips");

    ClipRecorder Recorder(AudioSource? source = null) => new(_audio, () => new(source ?? new("Desk microphone"), _folder));
    string[] Files() => Directory.Exists(_folder) ? Directory.GetFiles(_folder) : [];

    [Fact]
    public async Task One_press_records_and_the_next_saves()
    {
        using var clips = Recorder();
        using var player = new MacroPlayer(new FakeInput()) { Clips = clips };
        var c = Config.Fresh();
        c.Current.ButtonsOf(DeviceIds.K95)["G1"] = new() { Kind = ActionKind.Step, Step = new() { Kind = StepKind.Record } };
        c = Config.Parse(c.ToJson());
        Assert.Equal("Record sound", MacroText.Describe(c, DeviceIds.K95, "G1", ""));
        var macro = c.SetupFor(DeviceIds.K95).Buttons["G1"]!;
        string? saved = null, ended = "not yet";
        clips.Saved += (file, why) => (ended, saved) = (why, file);
        var tone = FakeAudio.Tone(400, 900);
        _audio.Play(tone);
        player.Press("k95:G1", macro);
        await Wait.Until(() => clips.Recording && !player.IsRunning("k95:G1"), "recording");
        Assert.Equal(new AudioSource("Desk microphone"), Assert.Single(_audio.Opened));
        await Wait.Until(() => _audio.Left == 0, "the whole sound");
        await Task.Delay(50);
        player.Press("k95:G1", macro);
        await Wait.Until(() => saved != null, "the file");
        Assert.False(clips.Recording);
        Assert.Null(ended);
        var x = Wav.Read(Assert.Single(Files()), ClipRecorder.Rate);
        Assert.True(x.Length >= tone.Length);
        for (int i = 0; i < tone.Length; i++) Assert.Equal(tone[i], x[i], 0.001f);
    }

    [Fact]
    public async Task Start_and_stop_can_be_separate_and_clips_are_never_replaced()
    {
        using var clips = Recorder();
        await clips.Do(Turn.Off);
        Assert.False(clips.Recording);
        for (int i = 1; i <= 3; i++)
        {
            await clips.Do(Turn.On);
            await clips.Do(Turn.On);
            await Task.Delay(50);
            await clips.Do(Turn.Off);
            Assert.Equal(i, Files().Length);
        }
        Assert.Equal(3, _audio.Opened.Count);
    }

    [Fact]
    public async Task What_was_recorded_is_kept_when_the_device_goes_away_or_the_app_quits()
    {
        var clips = Recorder();
        string? why = null;
        clips.Saved += (_, w) => why = w;
        await clips.Do(Turn.Toggle);
        await Task.Delay(50);
        _audio.Problem = "Desk microphone stopped sending sound.";
        await Wait.Until(() => !clips.Recording, "the end");
        Assert.Equal(_audio.Problem, why);
        Assert.NotEmpty(Wav.Read(Assert.Single(Files()), ClipRecorder.Rate));

        await Assert.ThrowsAsync<InvalidOperationException>(() => clips.Do(Turn.Toggle));
        Assert.Single(Files());
        _audio.Problem = null;
        await clips.Do(Turn.Toggle);
        await Task.Delay(50);
        clips.Dispose();
        Assert.Equal(2, Files().Length);
        Assert.All(Files(), f => Assert.NotEmpty(Wav.Read(f, ClipRecorder.Rate)));
    }

    [Fact]
    public void The_audio_input_is_recorded_unless_something_else_is_chosen()
    {
        var c = Config.Fresh();
        Assert.Equal(new AudioSource(""), c.ClipSource);
        c.SoundInput = "Headset";
        Assert.Equal(new AudioSource("Headset"), c.ClipSource);
        (c.ClipDevice, c.ClipPlaying) = ("Speakers", true);
        Assert.Equal(new AudioSource("Speakers", true), Config.Parse(c.ToJson()).ClipSource);
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public async Task Recording_is_given_to_a_button_and_set_up()
    {
        File.Delete(Paths.Config);
        var audio = new FakeAudio();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: audio);
        var w = new MainWindow(model) { Width = 1280, Height = 860 };
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => Showing(w), "the keyboard");
        Choose(w.Keyboard.Buttons, "Record sound");
        Assert.Equal(StepKind.Record, model.Profile.ButtonsOf(DeviceIds.K95)["G1"].Step?.Kind);
        Shot(w, "97-record-button");
        var step = new MacroStep { Kind = StepKind.Record };
        Assert.True(StepCatalog.HasSettings(step));
        var macro = new Macro { Steps = [step] };
        model.Test(macro);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Notice == "Recording default"; }, "recording");
        await Task.Delay(100);
        model.StopMacros();
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Notice?.StartsWith("The clip was saved") == true; }, "the clip");

        OpenPart(w, "Home");
        Click(w, "Settings");
        Dispatcher.UIThread.RunJobs();
        var from = w.GetVisualDescendants().OfType<ComboBox>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Record from");
        Assert.Equal(0, from.SelectedIndex);
        Shot(w, "98-record-settings");
        from.SelectedIndex = 2;
        Assert.Equal(new AudioSource("", true), model.Config.ClipSource);
        from.SelectedIndex = 1;
        Assert.Equal(new AudioSource(""), model.Config.ClipSource);
        Assert.NotNull(model.Config.ClipDevice);
        from.SelectedIndex = 0;
        Assert.Null(model.Config.ClipDevice);
        w.Close();
    }
}
