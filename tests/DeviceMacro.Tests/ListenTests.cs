using Avalonia;
using Avalonia.Headless;
using System.Collections.Concurrent;
using System.Formats.Tar;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using ICSharpCode.SharpZipLib.BZip2;

namespace DeviceMacro.Tests;

public class ListenTests
{
    static Macro Press(string key, RepeatMode repeat = RepeatMode.Once, int wait = 0) =>
        new() { Repeat = repeat, RepeatDelayMs = 10, Steps = [new() { Kind = StepKind.KeyPress, Key = key }, .. wait > 0 ? new MacroStep[] { new() { Kind = StepKind.Wait, Ms = wait } } : []] };

    static VoiceSetup Voice(params TriggerSetup[] words) => new("", VoiceLanguage.English, true, false, words);

    // --- words -------------------------------------------------------------------------

    [Fact]
    public void Words_are_compared_by_their_spellings()
    {
        Assert.Equal(["kala", "iso kala"], Words.Spellings("Kala, ,Iso  kala!"));
        Assert.Equal(0.9, Words.Match("kala", "kala, kalaa"));
        Assert.Equal(0, Words.Match("kela", "kala"));
        Assert.InRange(Words.Match("salamaniskut", "salamanisku"), 0.8, 0.85);
        Assert.Equal([1, 0], Words.InSentence("Nyt avaa kartta, ja hyppää", ["hyppää", "kartta", "kart"]));
    }

    [Fact]
    public void The_best_word_over_its_own_threshold_wins()
    {
        TriggerSetup[] words = [new("a", "jump", true, 0.6, 1, null), new("b", "map", true, 0.9, 1, null)];
        List<string> Heard(string text, double a, double b, bool sentences = true) => [.. VoiceListener.Decide(text, [a, b], words, sentences).Select(f => f.Word.Id)];
        Assert.Equal(["a"], Heard("", 0.7, 0.8));
        Assert.Equal(["b"], Heard("", 0.7, 0.95));
        Assert.Equal(["b", "a"], Heard("Open the map and jump", 0, 0));
        Assert.Empty(Heard("Open the map and jump", 0, 0, false));
        Assert.Empty(Heard("Map", 0, 0));
    }

    [Fact]
    public async Task A_word_runs_its_macro_with_a_cooldown_and_stopping_lets_go_of_keys()
    {
        var input = new FakeInput();
        var (audio, speech) = (new FakeAudio(), new FakeSpeech { Says = "Jump." });
        using var player = new MacroPlayer(input);
        var jump = new TriggerSetup("a", "jump", true, 0.6, 3600, Press("KeyJ"));
        var notes = new ConcurrentQueue<string>();
        using var v = new VoiceListener(audio, speech, player, Voice(jump, new("b", "run7", true, 0.6, 0, null))) { KeepModel = TimeSpan.FromMilliseconds(50) };
        v.Noted += (_, text) => notes.Enqueue(text);
        v.Start();
        await Wait.Until(() => v.State == ListenState.On, "listening");
        audio.Play(FakeSpeech.Speech());
        await Wait.Until(() => input.Log.Contains("-KeyJ"), "macro");
        Assert.Contains("jump (0.95): macro run", notes);
        Assert.Contains(notes, n => n.Contains("can't spell \"run7\""));
        audio.Play(FakeSpeech.Speech());
        await Wait.Until(() => notes.Any(n => n.EndsWith("still in cooldown")), "cooldown");
        Assert.Equal(2, input.Log.Count);

        speech.Says = "Something else";
        audio.Play(FakeSpeech.Speech());
        await Wait.Until(() => notes.Any(n => n.StartsWith("\"Something else\": no match, closest jump")), "no match");

        // Another microphone is taken into use without a restart.
        v.SetUp(Voice(new TriggerSetup("c", "hold", true, 0.6, 0, Macro.Holding(new() { Kind = StepKind.KeyDown, Key = "KeyH" })), new("d", "long", true, 0.6, 0, new() { Steps = [new() { Kind = StepKind.KeyDown, Key = "KeyL" }, new() { Kind = StepKind.Wait, Ms = 60000 }] })) with { Input = "Headset" });
        await Wait.Until(() => audio.Opened.Any(s => s.Device == "Headset"), "microphone");
        speech.Says = "hold";
        audio.Play(FakeSpeech.Speech());
        await Wait.Until(() => input.Log.Contains("-KeyH"), "a key action is a tap");
        speech.Says = "long";
        audio.Play(FakeSpeech.Speech());
        await Wait.Until(() => input.Log.Contains("+KeyL"), "long macro");
        speech.Says = "hold";
        audio.Play(FakeSpeech.Speech());
        await Wait.Until(() => notes.Any(n => n.Contains("another macro is still running")), "one at a time");
        v.Stop();
        await Wait.Until(() => v.State == ListenState.Off && input.Log.Contains("-KeyL"), "stop");
        await Wait.Until(() => speech.Disposed == 1, "the model is let go");
        v.Start();
        await Wait.Until(() => v.State == ListenState.On && speech.Loads == 2, "again");
    }

    [Fact]
    public async Task Test_mode_runs_nothing_and_problems_end_listening()
    {
        var input = new FakeInput();
        var (audio, speech) = (new FakeAudio(), new FakeSpeech { Says = "jump" });
        using var player = new MacroPlayer(input);
        var notes = new ConcurrentQueue<string>();
        using var v = new VoiceListener(audio, speech, player, Voice(new TriggerSetup("a", "jump", true, 0.6, 0, Press("KeyJ"))) with { Test = true });
        v.Noted += (_, text) => notes.Enqueue(text);
        v.Start();
        audio.Play(FakeSpeech.Speech());
        await Wait.Until(() => notes.Any(n => n.EndsWith("test mode, macro not run")), "hit");
        audio.Problem = "Headset stopped sending sound.";
        await Wait.Until(() => v.State == ListenState.Off, "end");
        Assert.Contains(audio.Problem, notes);
        Assert.Empty(input.Log);
    }

    [Fact]
    public async Task Stopping_works_while_the_model_loads()
    {
        var speech = new FakeSpeech { LoadTime = TimeSpan.FromMinutes(1) };
        using var player = new MacroPlayer(new FakeInput());
        using var v = new VoiceListener(new FakeAudio(), speech, player, Voice());
        v.Toggle();
        await Wait.Until(() => v.Detail.StartsWith("Loading"), "loading");
        v.Toggle();
        await Wait.Until(() => v.State == ListenState.Off, "stop");
        Assert.Equal(0, speech.Loads);
    }

    [Fact]
    public void Speech_is_cut_out_of_silence()
    {
        using var cutter = new SpeechCutter();
        var parts = FakeSpeech.Speech().Chunk(SpeechCutter.Block).Where(b => b.Length == SpeechCutter.Block).Select(cutter.Push).OfType<float[]>().ToList();
        Assert.InRange(Assert.Single(parts).Length, 10000, 30000);
    }

    // --- the model ---------------------------------------------------------------------

    sealed class Web(byte[] body) : HttpMessageHandler
    {
        public int Downloads;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            Downloads++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
        }
    }

    [Fact]
    public async Task The_speech_model_is_downloaded_checked_and_unpacked()
    {
        var archive = new MemoryStream();
        using (var zip = new BZip2OutputStream(archive) { IsStreamOwner = false })
        using (var tar = new TarWriter(zip))
            foreach (string f in new[] { "encoder.int8.onnx", "encoder.int8.weights", "decoder.int8.onnx", "joiner.int8.onnx", "tokens.txt", "bpe.vocab", "README.md" })
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "model/" + f) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes("this is " + f)) });
        var web = new Web(archive.ToArray());
        string folder = Path.Combine(Directory.CreateTempSubdirectory().FullName, "model");
        var damaged = new SpeechModel(new HttpClient(web), folder);
        await Assert.ThrowsAsync<InvalidDataException>(() => damaged.Download((_, _) => { }, default));
        Assert.Empty(Directory.GetFiles(folder));

        var model = new SpeechModel(new HttpClient(web), folder) { Sha256 = Convert.ToHexStringLower(SHA256.HashData(archive.ToArray())) };
        Assert.Null(model.Find());
        await model.Download((_, part) => Assert.InRange(part, 0, 1), default);
        Assert.Equal(folder, model.Find());
        Assert.Equal(6, Directory.GetFiles(folder).Length);
        Assert.Equal("this is tokens.txt", File.ReadAllText(Path.Combine(folder, "tokens.txt")));
        // VoiceMacro's own copy is good enough.
        Assert.Equal(folder, new SpeechModel(new HttpClient(web), folder + "-none", folder).Find());
        Assert.Equal(2, web.Downloads);
    }

    // --- sounds ------------------------------------------------------------------------

    [Fact]
    public void Quiet_parts_are_cut_away()
    {
        var tone = FakeAudio.Tone(800, 2000);
        var x = SoundClips.Trim([.. new float[20000], .. tone, .. new float[30000]], 3);
        Assert.InRange(x.Length, tone.Length - 1000, tone.Length + 1500);
        Assert.Equal(4800, SoundClips.Trim(x, 0.1).Length);
        Assert.Throws<InvalidDataException>(() => SoundTemplate.From(new float[48000], 0.5));
    }

    [Fact]
    public async Task A_recorded_sound_runs_its_macro_and_others_do_not()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        var input = new FakeInput();
        var audio = new FakeAudio();
        using var player = new MacroPlayer(input);
        SoundSetup Setup(params ClipSetup[] clips) => new(new("", true), false, clips);
        using var s = new SoundListener(audio, player, folder, Setup());
        float[] rise = FakeAudio.Tone(800, 3000), low = FakeAudio.Tone(300, 250);
        await Assert.ThrowsAsync<InvalidDataException>(() => Task.Run(() => s.Save(new float[48000])));
        string first = s.Save([.. new float[9600], .. rise, .. new float[40000]]), second = s.Save(low);
        Assert.Equal(2, Directory.GetFiles(folder).Length);

        var notes = new ConcurrentQueue<string>();
        s.Noted += (_, text) => notes.Enqueue(text);
        ClipSetup a = new(new("a", "rise", true, 0.75, 1, Press("KeyA")), first, 0.5), b = new(new("b", "low", true, 0.75, 1, Press("KeyB")), second, 0.5);
        s.SetUp(Setup(a, b, new(new("c", "gone", true, 0.75, 1, null), "gone.wav", 0.5)));
        s.Start();
        await Wait.Until(() => s.State == ListenState.On, "listening");
        Assert.Contains(notes, n => n.StartsWith("gone was skipped"));
        audio.Play([.. new float[4800], .. rise.Select(x => x * 0.3f), .. new float[48000]]);
        await Wait.Until(() => input.Log.Count == 2, "rise");
        audio.Play([.. low, .. new float[48000]]);
        await Wait.Until(() => input.Log.Count == 4, "low");
        Assert.Equal(["+KeyA", "-KeyA", "+KeyB", "-KeyB"], input.Log);
        var curves = s.GetCurves();
        Assert.Equal(["a", "b"], curves.Ids);
        Assert.InRange(curves.Rows.Length, 1, SoundListener.Shown);

        // Switched off while listening, without opening the device again.
        s.SetUp(Setup(a with { Trigger = a.Trigger with { Active = false } }, b, new(new("c", "gone", true, 0.75, 1, null), "gone.wav", 0.5)));
        audio.Play([.. rise, .. new float[48000], .. low, .. new float[48000]]);
        await Wait.Until(() => input.Log.Count == 6, "low again");
        Assert.Equal("-KeyB", input.Log.Last());
        Assert.Equal(1, audio.Opened.Count(o => o.Playing));
        s.SetUp(Setup(b) with { Source = new("", true, "game.exe") });
        await Wait.Until(() => audio.Opened.Last().Program == "game.exe", "the other source");
        s.Stop();
        await Wait.Until(() => s.State == ListenState.Off, "stop");
    }

    // --- importing ---------------------------------------------------------------------

    const string OldVoice = """
        {"profile":"Peli","device":"Headset","test_mode":false,"profiles":{
          "Default":{"language":"English","sentences":true,"words":[]},
          "Peli":{"language":"Finnish","sentences":false,"words":[
            {"word":"hyppää, hyppy","active":true,"threshold":0.7,"cooldown":2.5,"steps":[
              {"type":"key","vk":65,"label":"A","mods":["Ctrl","Shift"]},{"type":"hold","vk":32,"label":"Space","seconds":1.5},{"type":"wait","seconds":0.5,"random":0.2},
              {"type":"click","button":"right"},{"type":"move","x":10,"y":-20},{"type":"scroll","amount":-3},{"type":"front","title":"Notepad","exe":"notepad.exe"},{"type":"key","vk":255,"label":"Key 255"}]},
            {"word":"tyhjä","active":false,"threshold":0.6,"cooldown":1,"steps":[]}]},
          "Toinen":{"language":"English","words":[{"word":"go","steps":[{"type":"key","vk":13,"label":"Enter"}]}]}}}
        """;

    [Fact]
    public void Words_of_VoiceMacro_are_brought_in()
    {
        var c = new Config();
        c.Profiles.Add(new() { Name = "toinen" });
        var r = TriggerImport.Voice(c, OldVoice, WindowsInput.KeyByCode);
        Assert.Equal((2, 3), (r.Profiles, r.Pads));
        Assert.Contains("Key 255", Assert.Single(r.Skipped));
        // The open profile came to the current one, and the other to the one with its name.
        Assert.Equal(["Default", "toinen"], c.Profiles.Select(p => p.Name));
        Assert.Equal((VoiceLanguage.Finnish, false, "Headset"), (c.Current.Voice.Language, c.Current.Voice.Sentences, c.VoiceInput));
        var word = c.Current.Voice.Words[0];
        Assert.Equal(("hyppää, hyppy", 0.7, 2.5), (word.Text, word.Threshold, word.Cooldown));
        Assert.False(c.Current.Voice.Words[1].Active);
        var steps = c.VoiceSetup().Words[0].Macro!.Steps;
        Assert.Equal([StepKind.Shortcut, StepKind.KeyDown, StepKind.Wait, StepKind.Click, StepKind.MouseMove, StepKind.Scroll, StepKind.Focus], steps.Select(s => s.Kind));
        Assert.Equal(["ControlLeft", "ShiftLeft", "KeyA"], steps[0].Shortcut!);
        Assert.Equal(("Space", 1500), (steps[1].Key, steps[1].Ms));
        Assert.Equal((500, 200), (steps[2].Ms, steps[2].RandomMs));
        // What is saved can be read again.
        Assert.Equal("go", Config.Parse(c.ToJson()).Profiles[1].Voice.Words[0].Text);
        Assert.Throws<InvalidDataException>(() => TriggerImport.Voice(c, "{}", WindowsInput.KeyByCode));
    }

    [Fact]
    public void Sounds_of_SoundMacro_are_brought_in_with_their_recordings()
    {
        const string json = """
            {"profile":"p2","profiles":[
              {"id":"p1","name":"Music","mode":"device","device":{"name":"Speakers","loop":true},"window":null,"sounds":[
                {"id":"x","name":"bell","ext":".wav","file":"bell.wav","enabled":true,"threshold":0.8,"cooldown":3,"max_len":0.4,"steps":[{"type":"click","button":"left","count":2,"pos":[5,6]}]},
                {"id":"y","name":"copy","ext":".wav","file":"copy.wav","steps":[{"type":"click","button":"left","count":2,"pos":[5,6]}]}]},
              {"id":"p2","name":"Game","mode":"window","device":{"name":null,"loop":true},"window":{"exe":"game.exe","title":"Game"},"sounds":[
                {"id":"z","name":"hit","ext":".wav","file":"hit.wav","steps":[{"type":"key","keys":"ctrl+ö"},{"type":"hold","keys":"shift+w","seconds":2}]},
                {"id":"w","name":"lost","ext":".wav","file":"lost.wav","steps":[]}]}]}
            """;
        var c = new Config();
        var r = TriggerImport.Sound(c, json, sign => sign == "ö" ? "Semicolon" : null, f => f == "lost.wav" ? null : "new-" + f);
        Assert.Equal((2, 3), (r.Profiles, r.Pads));
        Assert.Contains("lost", Assert.Single(r.Skipped));
        Assert.Equal(["Default", "Music"], c.Profiles.Select(p => p.Name));
        Assert.Equal(new AudioSource("", true, "game.exe", "Game"), c.SoundSetup().Source);
        var hit = Assert.Single(c.SoundSetup().Clips);
        Assert.Equal("new-hit.wav", hit.File);
        Assert.Equal(["ControlLeft", "Semicolon"], hit.Trigger.Macro!.Steps[0].Shortcut!);
        Assert.Equal([StepKind.KeyDown, StepKind.KeyDown, StepKind.KeyUp], hit.Trigger.Macro.Steps.Skip(1).Select(s => s.Kind));
        // The same macro on two sounds is one in the list.
        Assert.Equal(["hit", "bell"], c.Macros.OrderByDescending(m => m.Name).Select(m => m.Name));
        c.Active = 1;
        Assert.Equal(new AudioSource("Speakers", true), c.SoundSetup().Source);
        Assert.Equal([StepKind.MouseMove, StepKind.Click, StepKind.Click], c.SoundSetup().Clips[1].Trigger.Macro!.Steps.Select(s => s.Kind));
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public async Task VoiceMacro_and_SoundMacro_open_from_the_left_edge()
    {
        File.Delete(Paths.Config); // the test before may have left its settings
        File.WriteAllText(Paths.OldVoice, """{"profile":"Default","profiles":{"Default":{"language":"Finnish","words":[{"word":"kartta","steps":[{"type":"key","vk":77,"label":"M"},{"type":"wait","seconds":0.5,"random":0.3},{"type":"click","button":"left"}]},{"word":"hyppää, hyppy","steps":[]},{"word":"juokse"}]}}}""");
        var (input, audio, speech) = (new FakeInput(), new FakeAudio(), new FakeSpeech { Says = "Kartta." });
        using var model = new AppModel(new FakeKeyboard(), input, null, null, null, null, audio, speech);
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => Showing(w), "connect");
        Shot(w, "30-parts");
        void Part(string name) => Press(w.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == name));
        bool Shows(string text) => w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == text);

        Part("VoiceMacro");
        Assert.DoesNotContain(w.Keyboard, w.GetVisualDescendants());
        model.ChooseSounds(null, "Headset", "Cable");
        w.Voice!.Reload();
        Dispatcher.UIThread.RunJobs();
        Shot(w, "31-voice-empty");
        var output = w.GetVisualDescendants().OfType<ComboBox>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Play sounds on");
        Assert.Equal(1, output.SelectedIndex);
        output.SelectedIndex = 0;
        Assert.Equal(("", "Cable"), (model.Config.SoundOutput, model.Config.SecondSoundOutput));
        Click(w, "Bring them in");
        Assert.Equal(3, model.Profile.Voice.Words.Count);
        Assert.True(Shows("Macro: kartta"));
        PressListen(w, "Listen");
        await Wait.Until(() => model.Voice!.State == ListenState.On, "listening");
        audio.Play(FakeSpeech.Speech());
        await Wait.Until(() => input.Log.Contains("-KeyM"), "macro");
        Dispatcher.UIThread.RunJobs();
        Shot(w, "32-voice");
        PressListen(w, "Stop");
        await Wait.Until(() => model.Voice!.State == ListenState.Off, "stop");
        Dispatcher.UIThread.RunJobs();

        // The macro tool is the same as for buttons.
        Click(w, "Add");
        var used = w.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "kartta" && t.IsEffectivelyVisible);
        Assert.Equal(DeviceIds.Voice, model.Config.Macros.Single(m => m.Name == "kartta").Folder);
        var at = used.TranslatePoint(new Point(5, 5), w)!.Value;
        bool Editor() => w.GetVisualDescendants().OfType<Button>().Any(b => b.IsEffectivelyVisible && b.Flyout is MenuFlyout && Avalonia.Automation.AutomationProperties.GetName(b) == "Keyboard and text");
        // A double click. On a busy computer the clicks can be too far from each other for it, and then the next one counts.
        for (int clicks = 0; clicks < 20 && !Editor(); clicks++) { w.MouseDown(at, Avalonia.Input.MouseButton.Left); w.MouseUp(at, Avalonia.Input.MouseButton.Left); Dispatcher.UIThread.RunJobs(); }
        AddStep(w, "Keyboard and text", "Type text");
        Click(w, "← Back");
        Click(w, "← Back");
        Assert.True(Shows("4   Type \"\""));
        var jump = model.Profile.Voice.Words[1];
        w.Voice!.GetVisualDescendants().OfType<CheckBox>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Check hyppää, hyppy").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Click(w, "Apply this macro to 1 checked word");
        Assert.Equal(model.Config.Macros.Single(m => m.Name == "kartta").Id, model.Profile.ButtonsOf(DeviceIds.Voice)[jump.Id].MacroId);

        // Another profile has words of its own.
        model.AddProfile();
        Dispatcher.UIThread.RunJobs();
        Assert.False(Shows("Macro: kartta"));
        model.Select(0);
        Dispatcher.UIThread.RunJobs();
        Assert.True(Shows("Macro: kartta"));

        Part("SoundMacro");
        Shot(w, "33-sound-empty");
        Directory.CreateDirectory(Paths.Recordings);
        var clips = new[] { ("Fish bite", FakeAudio.Tone(800, 3000)), ("Bell", FakeAudio.Tone(1500, 1200)) };
        foreach (var (name, x) in clips) model.Profile.Sound.Clips.Add(new() { Id = name, Name = name, File = model.Sound!.Save(x) });
        model.Config.Macros.Add(new() { Id = "reel", Name = "Reel in", Steps = [new() { Kind = StepKind.Click }, new() { Kind = StepKind.Wait, Ms = 700 }] });
        model.Profile.ButtonsOf(DeviceIds.Sound)["Fish bite"] = new() { Kind = ActionKind.Macro, MacroId = "reel" };
        model.Touch();
        w.Sound!.Reload();
        Dispatcher.UIThread.RunJobs();
        await Task.Delay(500);
        Shot(w, "34-sound");
        PressListen(w, "Listen");
        await Wait.Until(() => model.Sound!.State == ListenState.On, "listening");
        audio.Play([.. new float[9600], .. clips[0].Item2, .. new float[48000], .. clips[1].Item2, .. new float[24000]]);
        await Wait.Until(() => input.Log.Contains("-Left"), "sound macro");
        await Wait.Until(() => model.Sound!.GetCurves().Hits.Length == 2, "both");
        Shot(w, "35-sound-listening");
        PressListen(w, "Stop");
        await Wait.Until(() => model.Sound!.State == ListenState.Off, "stop");

        // A copied profile shares the recordings, so they stay until both are gone.
        model.AddProfile(model.Profile);
        model.DeleteProfile(model.Profile);
        Assert.Equal(2, Directory.GetFiles(Paths.Recordings).Length);
        Dispatcher.UIThread.RunJobs();
        model.Select(0);
        model.DeleteProfile(model.Profile);
        Assert.Empty(Directory.GetFiles(Paths.Recordings));
        Dispatcher.UIThread.RunJobs();

        var startup = new FakeStartup();
        model.Startup = startup;
        // The home page has the sound settings of every part, and the parts show what is chosen there.
        Part("Home");
        Click(w, "Settings");
        w.GetVisualDescendants().OfType<TabItem>().Single(t => t.Header as string == "Audio").IsSelected = true;
        Dispatcher.UIThread.RunJobs();
        ComboBox Box(Visual inside, string name) => inside.GetVisualDescendants().OfType<ComboBox>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);
        model.Config.VoiceInput = "USB mic";
        var voiceWindow = w.PopOut("VoiceMacro");
        Dispatcher.UIThread.RunJobs();
        model.SoundsChosen(null);
        Dispatcher.UIThread.RunJobs();
        await Task.Delay(100);
        Shot(w, "36-sound-settings");
        Assert.Equal(1, Box(w, "Microphone").SelectedIndex);
        Box(w, "Microphone").SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("", model.Config.VoiceInput);
        // The other window started from the setting before the change, and keeps it.
        Assert.Equal(1, Box(voiceWindow, "Microphone").SelectedIndex);
        Box(w, "Listen to").SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.True(model.Profile.Sound.OneWindow);
        Assert.True(Shows("Choose an open window"));
        Shot(w, "37-sound-settings-window");
        var tabs = w.GetVisualDescendants().OfType<TabControl>().Single(c => c.Items.OfType<TabItem>().Any(i => i.Header as string == "Audio"));
        Assert.Equal(["General", "Audio", "Shortcuts", "Connections", "Battery", "Theme", "Backup", "Log", "Windows"], tabs.Items.OfType<TabItem>().Select(i => i.Header));
        tabs.SelectedIndex = 2;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, w.GetVisualDescendants().OfType<ListenShortcut>().Count());
        tabs.SelectedIndex = 8;
        Dispatcher.UIThread.RunJobs();
        var open = w.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Open DeviceMacro when Windows starts");
        Assert.False(open.IsChecked);
        open.IsChecked = true;
        Assert.True(startup.On);
        // A macro for the start of Windows, chosen here and played when the app is opened by Windows.
        var first = new Macro { Id = "first", Name = "Open my programs", Repeat = RepeatMode.Toggle, Steps = [new() { Kind = StepKind.KeyPress, Key = "KeyB" }] };
        model.Config.Macros.Add(first);
        model.Touch();
        Dispatcher.UIThread.RunJobs();
        await model.PlayStartMacro();
        Assert.DoesNotContain("+KeyB", input.Log);
        var starts = Box(w, "Macro when Windows starts");
        Assert.True(starts.IsEffectivelyEnabled);
        starts.SelectedIndex = starts.Items.IndexOf("Open my programs");
        Assert.Equal("first", Config.Parse(model.Config.ToJson()).StartMacro);
        Dispatcher.UIThread.RunJobs();
        Shot(w, "39-windows");
        await model.PlayStartMacro();
        await Wait.Until(() => input.Log.Contains("-KeyB") && model.Running.Count == 0, "start macro, once");
        Assert.Single(input.Log, l => l == "+KeyB");
        // A device that never comes is waited for, and then the macro tells why it stopped.
        first.Steps.Insert(0, new() { Kind = StepKind.MouseDpi, Count = 800 });
        model.StartWait = TimeSpan.FromMilliseconds(300);
        var waited = System.Diagnostics.Stopwatch.StartNew();
        await model.PlayStartMacro();
        Assert.True(waited.ElapsedMilliseconds >= 290);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Notice?.Contains("The macro \"Open my programs\"") == true; }, "reason");
        model.Config.DeleteMacro(first);
        model.Touch();
        Dispatcher.UIThread.RunJobs();
        Assert.Null(model.Config.StartMacro);
        Assert.Equal(0, Box(w, "Macro when Windows starts").SelectedIndex);
        open.IsChecked = false;
        Assert.False(startup.On);
        startup.Refuses = true;
        open.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.False(open.IsChecked);
        tabs.SelectedIndex = 2;
        Dispatcher.UIThread.RunJobs();
        // A change elsewhere leaves the same tab open.
        model.SoundsChosen(null);
        Assert.Equal(2, tabs.SelectedIndex);

        // The shortcut can be changed there and on the part's own page.
        var picker = new ListenShortcutWindow(model, true);
        picker.Show();
        Assert.True(model.Recorder.Aside);
        Click(picker, "Set by pressing keys");
        picker.KeyPressQwerty(Avalonia.Input.PhysicalKey.F8, Avalonia.Input.RawInputModifiers.None);
        picker.KeyReleaseQwerty(Avalonia.Input.PhysicalKey.F8, Avalonia.Input.RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        var asks = picker.OwnedWindows.OfType<ShortcutClashWindow>().Single();
        Assert.Contains(asks.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "F8 is already used for: SoundMacro.");
        Click(asks, "Cancel");
        Shot(picker, "38-shortcut");
        Click(picker, "Set by pressing keys");
        picker.KeyPressQwerty(Avalonia.Input.PhysicalKey.F6, Avalonia.Input.RawInputModifiers.None);
        picker.KeyReleaseQwerty(Avalonia.Input.PhysicalKey.F6, Avalonia.Input.RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        picker.Close();
        Assert.False(model.Recorder.Aside);
        Assert.Equal(["F6"], Config.Parse(model.Config.ToJson()).VoiceKeys);
        Assert.Contains(w.GetVisualDescendants().OfType<CheckBox>(), c => c.Content as string == "F6 starts and stops");
        // The part's own page has only the button. A key that is chosen comes into use.
        Assert.DoesNotContain(voiceWindow.GetVisualDescendants().OfType<CheckBox>(), c => c.Content is string t && t.EndsWith("starts and stops"));
        model.Config.VoiceKey = false;
        Click(voiceWindow, "Shortcut");
        var own = voiceWindow.OwnedWindows.OfType<ListenShortcutWindow>().Single();
        Assert.False(model.Config.VoiceKey);
        Click(own, "Set by pressing keys");
        own.KeyPressQwerty(Avalonia.Input.PhysicalKey.F6, Avalonia.Input.RawInputModifiers.None);
        own.KeyReleaseQwerty(Avalonia.Input.PhysicalKey.F6, Avalonia.Input.RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.True(model.Config.VoiceKey);
        own.Close();
        // The Macro Recorder's shortcuts are there too, and the same key in two places is told on both.
        bool Clash(string with) => w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == $"This shortcut is already used for: {with}." && t.IsEffectivelyVisible);
        // Each part has a page of its own.
        var pages = w.GetVisualDescendants().OfType<TabControl>().Single(c => c.Items.OfType<TabItem>().Any(i => i.Header as string == "ImageMacro"));
        Assert.Equal(["General", "Macro Recorder", "ClipMacro", "ImageMacro", "VideoMacro"], pages.Items.OfType<TabItem>().Select(i => i.Header));
        int Rows(string page)
        {
            pages.SelectedItem = pages.Items.OfType<TabItem>().Single(i => i.Header as string == page);
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
            Shot(w, "39-shortcuts-" + page.Replace(" ", "").ToLowerInvariant());
            return w.GetVisualDescendants().OfType<ShortcutRow>().Count();
        }
        Assert.Equal((1, 9, 3, 0, 9), (Rows("General"), Rows("ClipMacro"), Rows("ImageMacro"), Rows("VideoMacro"), Rows("Macro Recorder")));
        Assert.False(Clash("VoiceMacro"));
        model.Config.Recorder.BlockKeyboard = true;
        Press(w.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Change the shortcut: Play / Stop"));
        var play = w.OwnedWindows.OfType<ShortcutWindow>().Single();
        Click(play, "Set by pressing keys");
        play.KeyPressQwerty(Avalonia.Input.PhysicalKey.F6, Avalonia.Input.RawInputModifiers.None);
        play.KeyReleaseQwerty(Avalonia.Input.PhysicalKey.F6, Avalonia.Input.RawInputModifiers.None);
        // Told where it is used. Swap gives the old key to VoiceMacro.
        var clash = play.OwnedWindows.OfType<ShortcutClashWindow>().Single();
        Shot(clash, "210-shortcut-in-use");
        Assert.Contains(clash.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "F6 is already used for: VoiceMacro.");
        Click(clash, "Swap");
        play.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["F6"], model.Config.Recorder.PlayKeys);
        Assert.False(model.Config.Recorder.BlockKeyboard); // the new key has not been tested
        Assert.Equal(["F10"], model.Config.VoiceKeys);
        Assert.False(Clash("VoiceMacro") || Clash("Play / Stop in the Macro Recorder"));
        Shot(w, "39-shortcuts-home");
        // A clash from an older version is told on both, as long as both are in use.
        model.Config.VoiceKeys = ["F6"];
        model.Touch();
        Dispatcher.UIThread.RunJobs();
        Assert.True(Clash("VoiceMacro"));
        Rows("General");
        Assert.True(Clash("Play / Stop in the Macro Recorder"));
        model.Config.VoiceKey = false;
        model.Touch();
        Dispatcher.UIThread.RunJobs();
        Assert.False(Clash("Play / Stop in the Macro Recorder"));
        Rows("Macro Recorder");
        Assert.False(Clash("VoiceMacro"));
        model.Config.VoiceKey = true;
        model.Touch();
        // The Listen button shows the shortcut, and nothing when it is not in use.
        var listenPage = voiceWindow.GetVisualDescendants().OfType<VoicePage>().Single();
        Assert.Equal("F6", listenPage.ListenKeys);
        model.Config.VoiceKey = false;
        model.Touch();
        Assert.Equal("", listenPage.ListenKeys);
        model.Config.VoiceKey = true;
        model.Config.VoiceKeys = ["ControlLeft", "ShiftLeft", "F6"];
        model.Touch();
        Assert.Equal(MacroText.Keys(model.Config.VoiceKeys), listenPage.ListenKeys);
        Shot(voiceWindow, "39-listen-long-shortcut");
        model.Config.VoiceKeys = ["F6"];
        model.Touch();
        Shot(voiceWindow, "39-shortcuts-voice");
        voiceWindow.Close();
        Click(w, "← Back");

        Part("DeviceMacro");
        Assert.Contains(w.Keyboard, w.GetVisualDescendants());
        w.Close();
        File.Delete(Paths.Config);
        File.Delete(Paths.OldVoice);
    }
}
