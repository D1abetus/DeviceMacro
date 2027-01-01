using System.Collections.Concurrent;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>Writes the text to the file instead of a sound.</summary>
sealed class FakeSpeaker : ISpeaker
{
    public readonly ConcurrentQueue<string> Said = new();
    public IReadOnlyList<SpeakerVoice> Voices() => [new("Microsoft Heidi", "fi-FI"), new("Microsoft Zira", "en-US")];
    public Task Make(string text, string? voice, string file, CancellationToken stop)
    {
        Said.Enqueue($"{voice ?? "default"}: {text}");
        return File.WriteAllTextAsync(file, text, stop);
    }
}

public partial class UiTests
{
    /// <summary>A computer where somebody can speak.</summary>
    sealed class Room : IDisposable
    {
        public readonly FakeAudio Audio = new();
        public readonly FakeSpeech Speech = new();
        public readonly FakeSounds Sounds = new();
        public readonly FakeSpeaker Speaker = new();
        public readonly FakeDesktop Desk = new() { Answers = async (_, _, stop) => { await Task.Delay(Timeout.Infinite, stop); return null; } };
        public readonly FakeInput Input = new();
        public readonly List<string> Problems = [];
        public readonly MacroPlayer Player;
        readonly VoiceCommands _voice;

        public Room()
        {
            _voice = new(Audio, Speech);
            Player = new(Input) { Desktop = Desk, Sounds = Sounds, Speaker = Speaker, Voice = _voice };
            Player.Failed += (_, e) => Problems.Add(e);
        }

        public void Say(string word)
        {
            Speech.Says = word;
            Audio.Play(FakeSpeech.Speech());
        }

        public async Task<string> Play(params MacroStep[] steps)
        {
            lock (Input.Log) Input.Log.Clear();
            Problems.Clear();
            Player.Press("x", new Macro { Steps = [.. steps] });
            await Wait.Until(() => Player.Running.Count == 0, "the end of the macro");
            return string.Join(" ", Input.Log);
        }

        public void Dispose()
        {
            Player.Dispose();
            _voice.Dispose();
        }
    }

    static MacroStep WaitVoice(params string[] words) => new() { Kind = StepKind.WaitVoice, Texts = [.. words], Variable = "command" };
    static MacroStep[] YesNo(MacroStep question) => [question, Typed("yes"), new() { Kind = StepKind.Else }, Typed("no"), new() { Kind = StepKind.EndIf }, Typed("after"), new() { Kind = StepKind.StopMacro },
        new() { Kind = StepKind.Label, Label = "Late" }, Typed("late")];

    [Theory]
    [InlineData(StepKind.WaitVoice, null, "text:after")]
    [InlineData(StepKind.WaitVoice, 0.96, "text:late")]
    [InlineData(StepKind.IfVoice, null, "text:yes text:after")]
    [InlineData(StepKind.IfVoice, 0.96, "text:late")]
    public async Task A_word_must_match_as_exactly_as_the_step_says(StepKind kind, double? threshold, string typed)
    {
        using var room = new Room();
        var step = kind == StepKind.WaitVoice ? WaitVoice("yes") : new MacroStep { Kind = kind, Text = "Go on?", Aloud = true };
        (step.Threshold, step.TimeoutMs, step.Label) = (threshold, 20000, "Late");
        var steps = YesNo(step);
        // The word matches with 0.95. What comes after it is silence, until the time runs out.
        var play = room.Play(kind == StepKind.WaitVoice ? [step, .. steps[5..]] : steps);
        room.Say("yes");
        for (int i = 0; i < 20 && threshold != null; i++) room.Audio.Play(new float[16000]);
        Assert.Equal(typed, await play);
        Assert.Empty(room.Problems);
    }

    [Fact]
    public async Task A_macro_waits_for_one_of_the_words_and_tells_which()
    {
        using var room = new Room();
        room.Say("hopping");
        var step = WaitVoice("stop", "jump, hopping");
        step.Device = "Headset";
        Assert.Equal("text:[jump]", await room.Play(step, Typed("[{command}]")));
        Assert.Empty(room.Problems);
        Assert.Equal(new AudioSource("Headset"), room.Audio.Opened.Single());
        // The word can also be in a sentence. Other words do not count.
        room.Audio.Clear();
        room.Say("please stop now");
        Assert.Equal("text:[stop]", await room.Play(step, Typed("[{command}]")));
        // Unless the step wants it on its own.
        room.Audio.Clear();
        (step.Sentences, step.TimeoutMs, step.GoOn) = (false, 20000, true);
        var play = room.Play(step, Typed("end"));
        room.Say("please stop now");
        for (int i = 0; i < 20; i++) room.Audio.Play(new float[16000]);
        Assert.Equal("text:end", await play);
    }

    [Fact]
    public async Task Waiting_for_a_word_stops_goes_on_or_goes_to_a_label_when_the_time_runs_out()
    {
        using var room = new Room();
        MacroStep Step(Action<MacroStep>? change = null)
        {
            var s = WaitVoice("jump");
            s.TimeoutMs = 300;
            change?.Invoke(s);
            return s;
        }
        MacroStep[] rest = [Typed("next"), new() { Kind = StepKind.StopMacro }, new() { Kind = StepKind.Label, Label = "Late" }, Typed("late")];
        Assert.Equal("", await room.Play([Step(), .. rest]));
        Assert.Equal(["No voice command was heard in time."], room.Problems);
        Assert.Equal("text:next", await room.Play([Step(s => s.GoOn = true), .. rest]));
        Assert.Equal("text:late", await room.Play([Step(s => s.Label = "Late"), .. rest]));
        Assert.Empty(room.Problems);
        // What was begun in time counts, also when it ends later. The sound begins with half a second of silence.
        room.Say("jump");
        Assert.Equal("text:next", await room.Play([Step(s => s.TimeoutMs = 1200), .. rest]));
        // Another word does not.
        room.Audio.Clear();
        room.Say("walk");
        Assert.Equal("", await room.Play([Step(s => s.TimeoutMs = 1200), .. rest]));
        Assert.Equal("", await room.Play(WaitVoice("r2d7")));
        Assert.Equal(["The speech model can't spell \"r2d7\", so it can't be heard. Use only letters."], room.Problems);
        await room.Play(WaitVoice());
        Assert.Equal(["There are no words to listen for."], room.Problems);
    }

    [Fact]
    public async Task A_paused_macro_hears_nothing_and_a_stopped_one_lets_the_microphone_go()
    {
        using var room = new Room();
        room.Player.Press("x", new Macro { Steps = [WaitVoice("jump"), Typed("heard")] });
        await Wait.Until(() => !room.Audio.Opened.IsEmpty, "the microphone");
        room.Player.Pause("x", true);
        room.Say("jump");
        await Wait.Until(() => room.Audio.Left == 0, "the sound");
        room.Player.Pause("x", false);
        await Task.Delay(50);
        Assert.Empty(room.Input.Log);
        room.Say("jump");
        await Wait.Until(() => room.Player.Running.Count == 0, "the word");
        Assert.Equal(["text:heard"], room.Input.Log);
        room.Player.Press("x", new Macro { Steps = [WaitVoice("jump")] });
        await Wait.Until(() => room.Audio.Opened.Count == 2, "the microphone again");
        room.Player.StopSlot("x");
        await Wait.Until(() => room.Player.Running.Count == 0, "the end");
        Assert.Empty(room.Problems);
    }

    static MacroStep Dictation(Action<MacroStep>? change = null)
    {
        var s = new MacroStep { Kind = StepKind.Dictate, Ms = 1000, Variable = "dictation" };
        change?.Invoke(s);
        return s;
    }

    static float[] Silence(double seconds) => new float[(int)(seconds * ParakeetEngine.Rate)];

    [Theory]
    [InlineData(null, "text:[Call Ada, it's 8.30!]")]
    [InlineData(true, "text:[call ada it's 8.30]")]
    public async Task What_is_dictated_goes_to_a_variable(bool? plain, string typed)
    {
        using var room = new Room();
        room.Say("Call Ada, it's 8.30!");
        room.Audio.Play(Silence(1));
        Assert.Equal(typed, await room.Play(Dictation(s => (s.Device, s.PlainWords) = ("Headset", plain)), Typed("[{dictation}]")));
        Assert.Empty(room.Problems);
        Assert.Equal(new AudioSource("Headset"), room.Audio.Opened.Single());
    }

    [Theory]
    [InlineData(true, "text:Call Ada. ")]
    [InlineData(null, "text:Call Ada.")]
    public async Task Speech_to_text_types_what_was_said(bool? space, string typed)
    {
        using var room = new Room();
        room.Say("Call Ada.");
        room.Audio.Play(Silence(2));
        var step = StepCatalog.SpeechToText();
        step.SpaceAfter = space;
        Assert.Equal(typed, await room.Play(step));
        Assert.Empty(room.Problems);
        // Nothing is typed when nothing is said, and it is not a fault.
        room.Audio.Clear();
        step.TimeoutMs = 300;
        Assert.Equal("text:next", await room.Play(step, Typed("next")));
        Assert.Empty(room.Problems);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_second_press_ends_the_speech_at_once(bool pad)
    {
        using var room = new Room();
        var step = StepCatalog.SpeechToText();
        (step.Ms, step.TimeoutMs) = (60_000, 0);
        var macro = new Macro { Steps = [step] };
        async Task Begin()
        {
            room.Player.Press("x", macro, pad);
            await Wait.Until(() => room.Player.Running.SingleOrDefault()?.Doing == "Speak now", "the microphone");
        }
        await Begin();
        room.Say("Call Ada.");
        await Wait.Until(() => room.Audio.Left == 0, "the sound");
        room.Player.Press("x", macro, pad);
        await Wait.Until(() => room.Player.Running.Count == 0, "the end");
        Assert.Equal(["text:Call Ada. "], room.Input.Log);
        // Before anything is said it only closes the microphone.
        await Begin();
        room.Player.Press("x", macro, pad);
        await Wait.Until(() => room.Player.Running.Count == 0, "the end without words");
        Assert.Single(room.Input.Log);
        Assert.Empty(room.Problems);
    }

    [AvaloniaFact]
    public async Task A_button_of_a_device_types_what_is_said()
    {
        File.Delete(Paths.Config);
        try
        {
            using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: new FakeAudio(), speech: new FakeSpeech());
            var w = new MainWindow(model) { Width = 1280, Height = 860 };
            w.Show();
            model.Start();
            OpenPart(w, "DeviceMacro");
            await Wait.Until(() => Showing(w), "the keyboard");
            var menu = w.Keyboard.Buttons.BuildMenu();
            menu.ShowAt(w.Keyboard.Buttons);
            Dispatcher.UIThread.RunJobs();
            Shot(w, "267-speech-button-menu");
            menu.Hide();
            Choose(w.Keyboard.Buttons, "Speech to text…");
            var d = w.OwnedWindows.OfType<StepDialog>().Single();
            // There is no macro that could stop or use a variable.
            Assert.DoesNotContain(d.GetVisualDescendants().OfType<TextBlock>(), t => t.Text is "When the time runs out" or "Save the text to a variable too (optional)");
            Shot(d, "268-speech-button");
            Click(d, "OK");
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return !d.IsVisible; }, "the button");
            Assert.Equal((StepKind.Dictate, SaveTo.Typed), (model.Profile.ButtonsOf(DeviceIds.K95)["G1"].Step!.Kind, model.Profile.ButtonsOf(DeviceIds.K95)["G1"].Step!.SaveTo));
            Assert.Equal("Speech to text", MacroText.Describe(model.Config, DeviceIds.K95, "G1", ""));
            w.Close();
        }
        finally { File.Delete(Paths.Config); }
    }

    [Fact]
    public async Task A_dictation_goes_on_over_short_pauses_and_a_long_one_is_written_in_parts()
    {
        using var room = new Room();
        room.Say("one");
        room.Say("one");
        room.Audio.Play(Silence(3));
        // The pause between them is shorter than what ends it, so they are written as one.
        Assert.Equal("text:one", await room.Play(Dictation(s => s.Ms = 2500), Typed("{dictation}")));
        room.Audio.Clear();
        double one = FakeSpeech.Speech().Length / (double)ParakeetEngine.Rate;
        int times = (int)Math.Ceiling(45 / one);
        for (int i = 0; i < times; i++) room.Say("part");
        room.Audio.Play(Silence(3));
        string log = await room.Play(Dictation(s => s.Ms = 2500), Typed("{dictation}"));
        Assert.Matches("^text:part( part)+$", log);
    }

    [Fact]
    public async Task Saying_nothing_in_time_stops_goes_on_or_goes_to_a_label_and_keeps_the_variable()
    {
        using var room = new Room();
        room.Player.Variables.Set("dictation", "old");
        MacroStep[] rest = [Typed("{dictation}"), new() { Kind = StepKind.StopMacro }, new() { Kind = StepKind.Label, Label = "Late" }, Typed("late")];
        Assert.Equal("", await room.Play([Dictation(s => s.TimeoutMs = 300), .. rest]));
        Assert.Equal(["Nothing was said in time."], room.Problems);
        Assert.Equal("text:old", await room.Play([Dictation(s => (s.TimeoutMs, s.GoOn) = (300, true)), .. rest]));
        Assert.Equal("text:late", await room.Play([Dictation(s => (s.TimeoutMs, s.Label) = (300, "Late")), .. rest]));
        // A cough has no words.
        room.Say(" . ");
        Assert.Equal("text:late", await room.Play([Dictation(s => (s.TimeoutMs, s.Label) = (1200, "Late")), .. rest]));
        // The time limit does not cut off what was begun in time.
        room.Audio.Clear();
        room.Say("new");
        Assert.Equal("text:new", await room.Play([Dictation(s => s.TimeoutMs = 1200), .. rest]));
    }

    [Fact]
    public async Task A_dictation_keeps_what_was_said_before_a_pause_and_tells_when_to_speak()
    {
        using var room = new Room();
        string? Doing() => room.Player.Running.SingleOrDefault()?.Doing;
        room.Player.Press("x", new Macro { Steps = [Dictation(s => s.Ms = 60_000), Typed("{dictation}")] });
        await Wait.Until(() => Doing() == "Speak now", "the microphone");
        room.Say("before");
        await Wait.Until(() => room.Audio.Left == 0, "the sound");
        room.Player.Pause("x", true);
        await Task.Delay(50);
        room.Say("during");
        await Wait.Until(() => room.Audio.Left == 0, "the sound in the pause");
        room.Speech.Says = "before";
        room.Player.Pause("x", false);
        await Task.Delay(100);
        room.Say("after");
        // An empty sound queue sleeps at every read, which is slow on Windows, so the silence that ends it is played.
        room.Audio.Play(Silence(61));
        await Wait.Until(() => room.Player.Running.Count == 0, "the end");
        Assert.Equal(["text:before after"], room.Input.Log);
        Assert.Empty(room.Problems);
    }

    [Theory]
    [InlineData(VoiceLanguage.English, "Yeah", "text:yes text:after")]
    [InlineData(VoiceLanguage.English, "no", "text:no text:after")]
    [InlineData(VoiceLanguage.Finnish, "Kyllä", "text:yes text:after")]
    [InlineData(VoiceLanguage.Finnish, "ei kyllä", "text:no text:after")]
    public async Task A_question_is_answered_by_voice(VoiceLanguage language, string answer, string typed)
    {
        using var room = new Room();
        foreach (bool aloud in new[] { false, true })
        {
            room.Audio.Clear();
            room.Say(answer);
            Assert.Equal(typed, await room.Play(YesNo(new() { Kind = StepKind.IfVoice, Text = "Go on?", Language = language, Aloud = aloud, Voice = "Microsoft Zira", Output = "Speakers" })));
            Assert.Empty(room.Problems);
        }
        Assert.Equal(["yes or no Go on?"], room.Desk.Done);
        Assert.Equal(["Microsoft Zira: Go on?"], room.Speaker.Said);
        Assert.Equal("Speakers", room.Sounds.Output);
    }

    [Fact]
    public async Task The_buttons_of_a_spoken_question_work_too()
    {
        using var room = new Room();
        room.Desk.Answers = (_, _, _) => Task.FromResult<string?>("yes");
        Assert.Equal("text:yes text:after", await room.Play(YesNo(new() { Kind = StepKind.IfVoice, Text = "?" })));
        // Without a microphone nobody can answer aloud, and that is told.
        room.Desk.Answers = async (_, _, stop) => { await Task.Delay(Timeout.Infinite, stop); return null; };
        room.Audio.Problem = "The sound device is not connected.";
        Assert.Equal("", await room.Play(YesNo(new() { Kind = StepKind.IfVoice, Text = "?" })));
        Assert.Equal(["The sound device is not connected."], room.Problems);
    }

    [Theory]
    [InlineData(StepKind.IfAsk)]
    [InlineData(StepKind.IfVoice)]
    public async Task No_answer_in_time_is_a_No_or_stops_or_goes_to_a_label(StepKind kind)
    {
        using var room = new Room();
        MacroStep Question(bool? goOn = null, string? label = null) => new() { Kind = kind, Text = "?", TimeoutMs = 100, GoOn = goOn, Label = label };
        Assert.Equal("text:no text:after", await room.Play(YesNo(Question())));
        Assert.Empty(room.Problems);
        Assert.Equal("", await room.Play(YesNo(Question(goOn: false))));
        Assert.Equal(["The question was not answered in time."], room.Problems);
        Assert.Equal("text:late", await room.Play(YesNo(Question(label: "Late"))));
        Assert.Empty(room.Problems);
        // In the conditions of a REPEAT as well. The loop around the label goes on with the rounds that it has left.
        foreach (bool until in new[] { false, true })
            Assert.Equal(until ? "text:a text:late" : "text:late", await room.Play(new() { Kind = StepKind.Repeat, Count = 3, Until = until ? true : null, If = Question(label: "Late") }, Typed("a"), new() { Kind = StepKind.EndRepeat }, Typed("b"),
                new() { Kind = StepKind.StopMacro }, new() { Kind = StepKind.Label, Label = "Late" }, Typed("late")));
        int asked = 0;
        room.Desk.Answers = async (_, _, stop) => { if (++asked == 2) return "yes"; await Task.Delay(Timeout.Infinite, stop); return null; };
        Assert.Equal("text:a text:b text:b", await room.Play(new() { Kind = StepKind.Repeat, Count = 5, Until = true, If = Question(label: "In") }, Typed("a"), new() { Kind = StepKind.Label, Label = "In" }, Typed("b"), new() { Kind = StepKind.EndRepeat }));
    }

    [Fact]
    public void A_label_of_a_question_follows_its_new_name_and_is_missed()
    {
        MacroStep label = new() { Kind = StepKind.Label, Label = "Old" }, question = new() { Kind = StepKind.Repeat, If = new() { Kind = StepKind.IfVoice, Label = "Old" } };
        var next = MacroBlocks.Replace([label, question], label, new() { Kind = StepKind.Label, Label = "New" });
        Assert.Equal("New", next[1].If!.Label);
        Assert.Equal("Line 1 goes to the label \"Old\", which is not in this macro.", MacroBlocks.Problem([question, new() { Kind = StepKind.EndRepeat }]));
    }

    [Fact]
    public async Task A_text_is_said_and_its_file_goes_away()
    {
        using var room = new Room();
        room.Player.Variables.Set("who", "Ada");
        MacroStep Speak(bool? finish) => new() { Kind = StepKind.Speak, Text = "Hi {who}", Finish = finish };
        room.Sounds.Long = true;
        room.Player.Press("x", new Macro { Steps = [Speak(true), Typed("next")] });
        await Wait.Until(() => !room.Sounds.Log.IsEmpty, "the sound");
        string file = room.Sounds.Log.Single()[..^" 100".Length];
        Assert.True(File.Exists(file));
        Assert.Empty(room.Input.Log);
        room.Sounds.End();
        await Wait.Until(() => room.Player.Running.Count == 0, "the end");
        Assert.Equal(["text:next"], room.Input.Log);
        Assert.False(File.Exists(file));
        Assert.Equal(["default: Hi Ada"], room.Speaker.Said);
        Assert.Null(room.Sounds.Output);
        // Beside the next steps, and stopped with the macro.
        room.Player.Press("x", new Macro { Steps = [Speak(null), Typed("beside")] });
        await Wait.Until(() => room.Input.Log.Count == 2 && room.Sounds.Log.Count == 2, "both");
        room.Player.StopSlot("x");
        await Wait.Until(() => room.Player.Running.Count == 0, "the end again");
        Assert.Contains("one stopped", room.Sounds.Log);
        Assert.Empty(room.Problems);
    }

    [Fact]
    public async Task The_model_is_let_go_a_while_after_the_last_use()
    {
        var (audio, speech) = (new FakeAudio(), new FakeSpeech());
        using var voice = new VoiceCommands(audio, new SharedSpeech(speech)) { KeepModel = TimeSpan.FromMilliseconds(300) };
        var step = new MacroStep { TimeoutMs = 32 };
        await voice.Listen(step, ["jump"], default);
        await voice.Listen(step, ["jump"], default);
        Assert.Equal((1, 0), (speech.Loads, speech.Disposed));
        await Wait.Until(() => speech.Disposed == 1, "the model to go");
    }

    [AvaloniaFact]
    public void The_menus_and_lines_of_the_new_steps()
    {
        StepGroup Group(string name) => StepCatalog.Groups.Single(g => g.Name == name);
        Assert.Equal(["Wait for user input", "Wait for user voice command", "Ask for a text", "Speech to text", "Dictate a text", "Speak to file", "Ask Yes or No", "Voice command Yes or No"], Group("User input").Choices.Select(c => c.Name));
        Assert.All(Group("User input").Choices.Where(c => !c.Make().IsCondition), c => Assert.Equal("User input", StepCatalog.GroupOf(c.Make()).Name));
        Assert.DoesNotContain(Group("Wait").Choices.Concat(Group("Other").Choices), c => c.Name.StartsWith("Ask") || c.Name == "Wait for user input");
        Assert.Equal("Audio", StepCatalog.GroupOf(new() { Kind = StepKind.Speak }).Name);
        Assert.Contains(Group("Audio").Choices, c => c.Name == "Text to speech");
        Assert.Contains(StepCatalog.Conditions, c => c.Name == "Voice command Yes or No");
        var order = StepCatalog.Groups.Select(g => g.Name).ToList();
        Assert.Equal(order.IndexOf("Discord") + 1, order.IndexOf("Variables"));
        // It is a wait too.
        Assert.Contains(Group("Wait").Choices, c => c.Name == "Wait for user voice command");
        foreach (var menu in new[] { "Wait", "Pixel color" }) Assert.Contains(Group(menu).Choices, c => c.Name == "Wait for pixel color" && c.Make().Kind == StepKind.WaitPixel);
        foreach (var menu in new[] { "Wait", "Image" }) Assert.Contains(Group(menu).Choices, c => c.Name == "Wait for an image" && c.Make().Kind == StepKind.WaitImage);
        foreach (var menu in new[] { "Wait", "Clipboard" }) Assert.Contains(Group(menu).Choices, c => c.Name == "Wait for a change on the clipboard" && c.Make().Kind == StepKind.WaitClipboard);

        var wait = WaitVoice("jump", "stop");
        (wait.Device, wait.TimeoutMs, wait.GoOn) = ("Headset", 5000, true);
        Assert.DoesNotContain("threshold level", MacroText.Details(wait));
        Assert.Contains("threshold level 0.80", MacroText.Details(new() { Kind = StepKind.WaitVoice, Threshold = 0.8 }));
        Assert.Equal("Wait until you say \"jump\" or \"stop\" → command", MacroText.Describe(wait));
        Assert.Equal("microphone: Headset, at most 5 s, then goes on", MacroText.Details(wait));
        var dictate = Dictation(d => (d.Device, d.PlainWords) = ("Headset", true));
        Assert.Equal("Write down what you say → dictation", MacroText.Describe(dictate));
        Assert.Equal("Type what you say", MacroText.Describe(StepCatalog.SpeechToText()));
        Assert.Equal("ends after 1 s of silence, small letters without punctuation, microphone: Headset, without a time limit", MacroText.Details(dictate));
        var ask = new MacroStep { Kind = StepKind.IfVoice, Text = "Go on?", TimeoutMs = 5000, Aloud = true, Voice = "Microsoft Heidi", Output = "" };
        Assert.Equal("IF the spoken answer to \"Go on?\" is Yes", MacroText.Describe(ask));
        Assert.Equal("asked aloud, Microsoft Heidi, on the output of Windows, at most 5 s, then No", MacroText.Details(ask));
        Assert.Equal("at most 5 s, then stops", MacroText.Details(new() { Kind = StepKind.IfAsk, TimeoutMs = 5000, GoOn = false }));
        Assert.Equal("Say \"Hello\"", MacroText.Describe(new MacroStep { Kind = StepKind.Speak, Text = "Hello" }));
    }

    [AvaloniaFact]
    public async Task The_bar_at_the_top_tells_at_once_when_to_speak()
    {
        File.Delete(Paths.Config);
        try
        {
            using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: new FakeDesktop(), sounds: new FakeSounds(), audio: new FakeAudio(), speech: new FakeSpeech());
            PlayingBar.Wait = 600_000;
            PlayingBar? bar = null;
            PlayingBar.Watch(model, b => { bar = b; b.Closed += (_, _) => bar = null; });
            model.Config.Macros.Add(new() { Id = "a", Name = "Search by voice", HotKey = new() { Keys = ["F6"] }, Steps = [Dictation()] });
            async Task Until(Func<bool> what, string text) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return what(); }, text);
            model.OnMacroKey("a");
            await Until(() => bar?.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsVisible && t.Text == "Speak now") == true, "the bar");
            Shot(bar!, "266-speak-now");
            model.StopMacros();
            await Until(() => bar == null, "the bar to go");
        }
        finally { PlayingBar.Wait = PlayingBar.UsualWait; File.Delete(Paths.Config); }
    }

    [AvaloniaFact]
    public void The_question_window_tells_when_it_listens()
    {
        List<Window> seen = [];
        using var _ = Window.WindowOpenedEvent.AddClassHandler<AskWindow>((w, _) => seen.Add(w));
        var ready = new TaskCompletionSource();
        using var stop = new CancellationTokenSource();
        var answer = AskWindow.YesNo("Delete the old files?", stop.Token, ready.Task);
        Dispatcher.UIThread.RunJobs();
        bool Shows(string text) => seen[^1].GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains(text) == true);
        Assert.True(Shows("Getting ready"));
        ready.SetResult();
        for (int i = 0; i < 100 && !Shows("Say your answer"); i++) { Thread.Sleep(10); Dispatcher.UIThread.RunJobs(); }
        Assert.True(Shows("Say your answer"));
        Shot(seen[^1], "260-voice-yes-no");
        stop.Cancel();
        Dispatcher.UIThread.RunJobs();
        Assert.True(answer.IsCanceled);
    }

    [AvaloniaTheory]
    [InlineData("Wait for user voice command", false, "jump", "Heard \"jump\".", "261-wait-voice")]
    [InlineData("Voice command Yes or No", false, "no", "The answer was No.", "262-voice-question-window")]
    [InlineData("Voice command Yes or No", true, "yes", "The answer was Yes.", "263-voice-question-aloud")]
    [InlineData("Text to speech", false, "", "", "264-text-to-speech")]
    [InlineData("Speech to text", false, "Call Ada at noon.", "You said: Call Ada at noon.", "269-speech-to-text")]
    [InlineData("Dictate a text", false, "Call Ada at noon.", "You said: Call Ada at noon.", "265-dictate")]
    [InlineData("Speak to file", false, "Call Ada at noon.", "You said: Call Ada at noon.", "267-speak-to-file")]
    public void The_speech_steps_have_their_settings_and_a_test(string name, bool aloud, string word, string says, string shot)
    {
        var (audio, speech, speaker) = (new FakeAudio(), new FakeSpeech { Says = word }, new FakeSpeaker());
        var desk = new FakeDesktop { Answers = async (_, _, stop) => { await Task.Delay(Timeout.Infinite, stop); return null; } };
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: desk, sounds: new FakeSounds(), audio: audio, speech: speech, speaker: speaker);
        var step = StepCatalog.Groups.SelectMany(g => g.Choices).First(c => c.Name == name).Make();
        MacroVariables.GiveNames(step, []);
        if (step.SaveTo == SaveTo.File) (step.To, step.Variable) = (@"C:\Notes\Ideas.docx", Assert.IsType<string>(step.Variable));
        if (step.Kind == StepKind.WaitVoice) step.Texts = ["jump", "stop, halt"];
        else if (step.Kind != StepKind.Dictate) step.Text = "Start the next level?";
        var d = new StepDialog(model, step, name, ["Late"]);
        d.Show();
        void Settle(Func<bool> done)
        {
            for (int i = 0; i < 500 && !done(); i++) { Thread.Sleep(10); Dispatcher.UIThread.RunJobs(); }
            Assert.True(done());
        }
        if (aloud) Click(d, "Text to speech");
        bool speaks = aloud || step.Kind == StepKind.Speak;
        List<ComboBox> Boxes() => [.. d.GetVisualDescendants().OfType<ComboBox>()];
        if (speaks) Settle(() => Boxes().Any(b => b.Items.Contains("Microsoft Heidi (fi-FI)")));
        audio.Play(FakeSpeech.Speech());
        if (step.Kind == StepKind.Dictate) audio.Play(Silence(2));
        Click(d, step.Kind == StepKind.WaitVoice ? "Test for 10 s" : "Test");
        Settle(() => speaks && says.Length == 0 ? speaker.Said.Count > 0 : d.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == says));
        if (speaks) Assert.Equal(["default: Start the next level?"], speaker.Said);
        if (step.Kind is not (StepKind.Speak or StepKind.Dictate))
        {
            var threshold = d.GetVisualDescendants().OfType<Slider>().Single();
            threshold.Value = 0.8;
            Assert.Equal(0.8, d.Step.Threshold);
            threshold.Value = 0.6;
            var sentences = d.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Also react when a word is part of a longer sentence");
            Assert.True(sentences.IsChecked);
            sentences.IsChecked = false;
            Assert.False(d.Step.Sentences);
            sentences.IsChecked = true;
            Assert.Null(d.Step.Sentences);
            Assert.Null(d.Step.Threshold);
        }
        if (step.Kind == StepKind.IfVoice)
        {
            // What happens when nobody answers.
            var then = Boxes().Single(b => b.Items.Contains("the answer is No"));
            then.SelectedItem = "stop the macro";
            Assert.False(d.Step.GoOn);
            then.SelectedItem = "go to label";
            Assert.Equal((null, "Late"), (d.Step.GoOn, d.Step.Label));
            then.SelectedItem = "the answer is No";
            Assert.Equal((null, null), (d.Step.GoOn, d.Step.Label));
        }
        Dispatcher.UIThread.RunJobs();
        Shot(d, shot);
        d.Close();
    }
}
