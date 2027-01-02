using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public partial class UiTests
{
    static readonly float[] Rise = FakeAudio.Tone(800, 3000), Low = FakeAudio.Tone(300, 250), Quiet = new float[48000];

    /// <summary>A macro that waits for one of two sounds, on a computer that can hear them.</summary>
    sealed class Ears : IDisposable
    {
        public readonly string Folder = Directory.CreateTempSubdirectory().FullName;
        public readonly FakeAudio Audio = new();
        public readonly FakeInput Input = new();
        public readonly List<string> Problems = [];
        public readonly MacroPlayer Player;
        public readonly SoundWaiter Waiter;
        readonly string _rise, _low;

        public Ears()
        {
            Waiter = new(Audio, Folder);
            (_rise, _low) = (Waiter.Save([.. Quiet, .. Rise, .. Quiet]), Waiter.Save(Low));
            Player = new(Input) { Hearing = Waiter };
            Player.Failed += (_, e) => Problems.Add(e);
        }

        public MacroStep Step(Action<MacroStep>? change = null)
        {
            var s = new MacroStep { Kind = StepKind.WaitSound, Variable = "sound", Hear = new() { Clips = [new() { Id = "a", Name = "rise", File = _rise }, new() { Id = "b", Name = "low", File = _low }] } };
            change?.Invoke(s);
            return s;
        }

        public void Start(params MacroStep[] steps)
        {
            lock (Input.Log) Input.Log.Clear();
            Problems.Clear();
            Player.Press("x", new Macro { Steps = [.. steps, Typed("next"), new() { Kind = StepKind.StopMacro }, new() { Kind = StepKind.Label, Label = "Late" }, Typed("late")] });
        }

        public async Task<string> End()
        {
            await Wait.Until(() => Player.Running.Count == 0, "the end of the macro");
            return string.Join(" ", Input.Log);
        }

        public void Dispose() => Player.Dispose();
    }

    [Fact]
    public async Task A_macro_waits_until_one_of_its_sounds_is_heard()
    {
        using var ears = new Ears();
        ears.Start(ears.Step(s => (s.Hear!.Microphone, s.Hear.Device) = (true, "Headset")));
        // Another sound does not count.
        ears.Audio.Play([.. Quiet, .. FakeAudio.Tone(5000, 1000), .. Quiet]);
        await Wait.Until(() => ears.Audio.Left == 0, "the other sound");
        Assert.Empty(ears.Input.Log);
        ears.Audio.Play([.. Low.Select(x => x * 0.3f), .. Quiet]);
        Assert.Equal("text:next", await ears.End());
        Assert.Equal(new AudioSource("Headset"), ears.Audio.Opened.Single());
        // One window.
        ears.Audio.Clear();
        ears.Audio.Play([.. Rise, .. Quiet]);
        ears.Start(ears.Step(s => (s.Hear!.OneWindow, s.Hear.Program) = (true, "game.exe")));
        Assert.Equal("text:next", await ears.End());
        Assert.Equal("game.exe", ears.Audio.Opened.Last().Program);
        // The variable tells which one it was.
        foreach (var (sound, name) in new[] { (Rise, "rise"), (Low, "low") })
        {
            ears.Audio.Clear();
            ears.Audio.Play([.. sound, .. Quiet]);
            ears.Start(ears.Step(), Typed("[{sound}]"));
            Assert.Equal($"text:[{name}] text:next", await ears.End());
        }
        Assert.Empty(ears.Problems);
    }

    [Fact]
    public async Task Waiting_for_a_sound_stops_goes_on_or_goes_to_a_label_when_the_time_runs_out()
    {
        using var ears = new Ears();
        foreach (var (change, typed) in new (Action<MacroStep>, string)[] { (_ => { }, ""), (s => s.GoOn = true, "text:next"), (s => s.Label = "Late", "text:late") })
        {
            ears.Start(ears.Step(s => { s.TimeoutMs = 300; change(s); }));
            Assert.Equal(typed, await ears.End());
            Assert.Equal(typed.Length == 0 ? ["The sound was not heard in time."] : [], ears.Problems);
        }
        // Each sound has its own threshold.
        ears.Audio.Play([.. Rise.Zip(FakeAudio.Tone(2000, 500), (a, b) => a + b), .. Quiet]);
        ears.Start(ears.Step(s => { s.TimeoutMs = 1000; s.Label = "Late"; s.Hear!.Clips.ForEach(c => c.Threshold = 1); }));
        Assert.Equal("text:late", await ears.End());
        ears.Start(ears.Step(s => s.Hear!.Clips.Clear()));
        await ears.End();
        Assert.Equal(["There are no sounds to wait for."], ears.Problems);
        ears.Start(ears.Step(s => s.Hear!.Clips[0].File = "gone.wav"));
        await ears.End();
        Assert.Equal(["The sound \"rise\" is missing. Record or add it again."], ears.Problems);
    }

    [Fact]
    public async Task A_paused_macro_does_not_hear_sounds()
    {
        using var ears = new Ears();
        ears.Start(ears.Step());
        await Wait.Until(() => !ears.Audio.Opened.IsEmpty, "the device");
        ears.Player.Pause("x", true);
        ears.Audio.Play([.. Rise, .. Quiet]);
        await Wait.Until(() => ears.Audio.Left == 0, "the sound");
        ears.Player.Pause("x", false);
        await Task.Delay(50);
        Assert.Empty(ears.Input.Log);
        ears.Audio.Play([.. Rise, .. Quiet]);
        Assert.Equal("text:next", await ears.End());
        ears.Start(ears.Step());
        await Wait.Until(() => ears.Audio.Opened.Count == 2, "the device again");
        ears.Player.StopSlot("x");
        Assert.Equal("", await ears.End());
        Assert.Empty(ears.Problems);
    }

    [Fact]
    public void Sounds_of_steps_are_in_backups_and_programs()
    {
        using var ears = new Ears();
        string away = Directory.CreateTempSubdirectory().FullName, home = Path.Combine(away, "home"), zip = Path.Combine(away, "b.zip"), exe = Path.Combine(away, "app.exe");
        Directory.CreateDirectory(home);
        Directory.Move(ears.Folder, Path.Combine(home, Backup.Recordings));
        var c = Config.Fresh();
        c.Macros.Add(new() { Id = "m", Name = "Wait", Folder = Config.General, Steps = [ears.Step()] });
        // Only a name, whatever the file says.
        var odd = Config.Parse(c.ToJson().Replace(c.StepRecordings.First(), "../../secret.wav"));
        Assert.Equal("secret.wav", odd.StepRecordings.First());
        Backup.Prepare(zip, c, home, new(1, 0))();
        Backup.Unpack(Backup.Read(zip, new(1, 0)), Path.Combine(away, "other"));
        File.WriteAllText(exe, "the program");
        MacroExe.Prepare(Path.Combine(away, "macro.exe"), exe, c, c.Macros[0], home, new(1, 0))();
        MacroExe.Read(Path.Combine(away, "macro.exe"), Path.Combine(away, "out"), new(1, 0));
        foreach (string to in new[] { "other", "out" })
            Assert.Equal(c.StepRecordings.Order(), Directory.GetFiles(Path.Combine(away, to, Backup.Recordings)).Select(f => Path.GetFileName(f)!).Order());
    }

    [AvaloniaFact]
    public void Wait_for_sound_is_in_two_menus_and_tells_what_it_waits_for()
    {
        foreach (string group in new[] { "Wait", "Audio" }) Assert.Single(StepCatalog.Groups.Single(g => g.Name == group).Choices, c => c.Name == "Wait for sound");
        var s = Choice("Wait for sound").Make();
        Assert.Equal("Audio", StepCatalog.GroupOf(s).Name);
        Assert.Equal("Wait for a sound (none given)", MacroText.Describe(s));
        Assert.Equal("computer sound, without a time limit", MacroText.Details(s));
        MacroVariables.GiveNames(s, [new() { Kind = StepKind.WaitSound, Variable = "sound" }]);
        Assert.Null(s.Variable);
        MacroVariables.GiveNames(s, [new() { Kind = StepKind.WaitSound, Variable = "sound" }], true);
        Assert.Equal("sound2", s.Variable);
        s.Hear!.Clips = [new() { Name = "Bell" }, new() { Name = "Horn" }];
        (s.Hear.Microphone, s.Hear.Device, s.TimeoutMs, s.GoOn) = (true, "Headset", 5000, true);
        Assert.Equal("Wait until the sound \"Bell\" or \"Horn\" is heard → sound2", MacroText.Describe(s));
        Assert.Equal("microphone: Headset, at most 5 s, then goes on", MacroText.Details(s));
        (s.Hear.OneWindow, s.Hear.Program) = (true, "game.exe");
        Assert.StartsWith("from game.exe", MacroText.Details(s));
    }

    [AvaloniaFact]
    public void The_sound_step_records_plays_and_shows_how_well_sounds_match()
    {
        File.Delete(Paths.Config);
        var (audio, sounds) = (new FakeAudio(), new FakeSounds());
        string Made(string name) => Path.Combine(Paths.Recordings, name);
        string first, second;
        using (var model = new AppModel(new FakeKeyboard(), new FakeInput(), sounds: sounds, audio: audio))
        {
            var d = new StepDialog(model, Choice("Wait for sound").Make(), "Wait for sound", ["Late"]);
            d.Show();
            void Settle(Func<bool> done)
            {
                for (int i = 0; i < 500 && !done(); i++) { Thread.Sleep(10); Dispatcher.UIThread.RunJobs(); }
                Assert.True(done());
            }
            bool Shows(string text) => d.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains(text) == true);
            var hear = d.Step.Hear!;
            void Record(float[] sound)
            {
                int count = hear.Clips.Count;
                audio.Play([.. Quiet, .. sound, .. Quiet]);
                Click(d, "Record");
                Settle(() => audio.Left == 0);
                Click(d, "Stop");
                Settle(() => hear.Clips.Count > count);
            }
            Record(Rise);
            Record(Low);
            Assert.Equal(["Sound 1", "Sound 2"], hear.Clips.Select(c => c.Name));
            Assert.True(audio.Opened.All(o => o == new AudioSource("", true)));
            (first, second) = (hear.Clips[0].File, hear.Clips[1].File);
            // A silent recording is refused.
            Click(d, "Record");
            Settle(() => audio.Opened.Count == 3);
            Click(d, "Stop");
            Settle(() => Shows("Nothing was recorded"));

            d.Step.Output = "Speakers";
            Click(d, "Play");
            Assert.Equal(("Speakers", $"{Made(second)} 100"), (sounds.Output, sounds.Log.Last()));

            // The threshold is that of the chosen sound.
            var threshold = d.GetVisualDescendants().OfType<Slider>().Single(s => AutomationProperties.GetName(s) == "Threshold Level");
            threshold.Value = 0.9;
            Assert.Equal((0.75, 0.9), (hear.Clips[0].Threshold, hear.Clips[1].Threshold));

            Click(d, "Listen");
            Settle(() => audio.Opened.Count == 4);
            audio.Play([.. Quiet, .. Rise, .. Quiet, .. Low, .. Quiet]);
            Settle(() => Shows("Heard \"Sound 2\""));
            Shot(d, "270-wait-for-sound");
            Click(d, "Stop");
            Settle(() => d.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string == "Listen" && b.IsEnabled));

            Click(d, "Delete");
            Assert.Equal(first, Assert.Single(hear.Clips).File);
            Assert.True(File.Exists(Made(second)));
            d.Close();
            model.Config.Macros.Add(new() { Id = "m", Name = "Wait", Folder = Config.General, Steps = [d.Step.Copy()] });
            model.Touch();
        }
        // What no step needs is gone after the app has closed.
        Assert.Equal((true, false), (File.Exists(Made(first)), File.Exists(Made(second))));
        File.Delete(Paths.Config);
    }
}
