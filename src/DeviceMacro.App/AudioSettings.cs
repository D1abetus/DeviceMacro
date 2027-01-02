using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The sound settings, which are both on the page of each part and together on the home page.</summary>
static class AudioSettings
{
    public static Task<(List<string> Inputs, List<string> Outputs)> Find() => Task.Run(() => (Sounds.Inputs(), Sounds.Outputs()));

    static ComboBox Devices(IEnumerable<(string Label, string Value)> found, string now, string name, Action<string> set)
    {
        List<(string, string)> all = [.. found];
        // One that is unplugged now stays chosen.
        if (!all.Any(d => d.Item2 == now)) all.Add((now.TrimStart(Mic[0]), now));
        return Named(Ui.Choice(all, now, set), name);
    }

    static ComboBox Named(ComboBox box, string name)
    {
        box.HorizontalAlignment = HorizontalAlignment.Stretch;
        Avalonia.Automation.AutomationProperties.SetName(box, name);
        return box;
    }

    static IEnumerable<(string, string)> WithDefault(IEnumerable<string> names) => [("Windows default", ""), .. names.Distinct().Select(n => (n, n))];

    /// <summary>The output is one setting for the whole app, so it is the same everywhere.</summary>
    public static ComboBox Output(AppModel model, IReadOnlyList<string> outputs, object from)
    {
        var box = Devices(WithDefault(outputs), model.Config.SoundOutput, "Play sounds on", v => model.ChooseSounds(model.Config.SoundInput, v, model.Config.SecondSoundOutput, from));
        ToolTip.SetTip(box, "Where the sounds of macros are heard. The same setting is used by every part of DeviceMacro.");
        return box;
    }

    /// <param name="window">Which window of VoiceMacro it is for, counted from 1.</param>
    public static ComboBox Microphone(AppModel model, IReadOnlyList<string> inputs, object from, int window = 1) =>
        Devices(WithDefault(inputs), model.Config.VoiceInputOf(window), "Microphone", v => { model.Config.SetVoiceInput(window, v); model.SoundsChosen(from); });

    /// <summary>The microphone that one step of a macro listens to.</summary>
    public static ComboBox StepMicrophone(IReadOnlyList<string> inputs, string? now, Action<string?> set) =>
        Devices(WithDefault(inputs), now ?? "", "Microphone", v => set(v.Length > 0 ? v : null));

    /// <summary>The output of one step of a macro. Null is the outputs of all sounds.</summary>
    public static ComboBox StepOutput(IReadOnlyList<string> outputs, string? now, Action<string?> set)
    {
        const string shared = "\u0002";
        return Devices([("Same as other sounds", shared), .. WithDefault(outputs)], now ?? shared, "Play on", v => set(v == shared ? null : v));
    }

    /// <summary>In front of a microphone's name, because a name alone does not tell the kind of the device.</summary>
    const string Mic = "\u0001";

    /// <summary>What SoundMacro listens to in the current profile, and a hint about it.</summary>
    /// <param name="reload">Shows these again after a choice that changes them.</param>
    /// <param name="number">Which window of SoundMacro it is for, counted from 1.</param>
    public static (List<(string Label, Control Input, Control? After)> Lines, string Hint) Source(AppModel model, IReadOnlyList<string> inputs, IReadOnlyList<string> outputs, object from, Action reload, Control? refresh, int number = 1)
    {
        return Source(model.Config.SoundSourceOf(number), inputs, outputs, () => model.SoundsChosen(from), reload, refresh, "run a macro");
    }

    /// <summary>The same for any settings, such as those of a step.</summary>
    /// <param name="chosen">Called after every choice.</param>
    /// <param name="does">What a sound that is heard does, for the hint.</param>
    public static (List<(string Label, Control Input, Control? After)> Lines, string Hint) Source(SoundSettings s, IReadOnlyList<string> inputs, IReadOnlyList<string> outputs, Action chosen, Action reload, Control? refresh, string does)
    {
        var what = Named(Ui.Choice<bool>([("Whole device", false), ("One window only", true)], s.OneWindow, v => { s.OneWindow = v; chosen(); reload(); }), "Listen to");
        string hint = !s.OneWindow ? "Everything that plays on the device, or that the microphone hears, is listened to."
            : AudioFinder.CanHearOneProgram || !OperatingSystem.IsWindows() ? $"Only this program is heard, so music and Discord can't {does}."
            : "Listening to one window needs Windows 10 version 2004 or newer.";
        if (!s.OneWindow)
        {
            var devices = Devices([("Computer sound (default)", ""), .. outputs.Distinct().Select(n => ($"Computer sound: {n}", n)),
                ("Microphone (Windows default)", Mic), .. inputs.Distinct().Select(n => ($"Microphone: {n}", Mic + n))],
                s.Microphone ? Mic + s.Device : s.Device, "Device", v => { (s.Microphone, s.Device) = (v.StartsWith(Mic[0]), v.TrimStart(Mic[0])); chosen(); });
            return ([("Listen to", what, null), ("Device", devices, refresh)], hint);
        }
        var window = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, Content = new TextBlock { Text = string.IsNullOrEmpty(s.Program) ? "Choose an open window" : $"{(string.IsNullOrEmpty(s.Title) ? "" : $"{s.Title} ")}({s.Program})", TextTrimming = TextTrimming.CharacterEllipsis } };
        window.Click += (_, _) => PickWindow(window, w =>
        {
            (s.Program, s.Title) = (w.Program, w.Title);
            chosen();
            reload();
        });
        return ([("Listen to", what, null), ("Window", window, null)], hint);
    }

    /// <summary>The device that clips are recorded from, in the settings and in the sound editor.</summary>
    /// <param name="follow">The text for following the audio input.</param>
    public static ComboBox RecordFrom(AppModel model, IReadOnlyList<string> inputs, IReadOnlyList<string> outputs, object from, string follow)
    {
        var c = model.Config;
        return Recorded(inputs, outputs, c.ClipDevice, c.ClipPlaying, follow, (device, playing) =>
        {
            (c.ClipDevice, c.ClipPlaying) = (device, playing);
            model.SoundsChosen(from);
        });
    }

    /// <summary>Every device that can be recorded: microphones, and what the outputs play.</summary>
    /// <param name="device">Null is the first choice, which is called <paramref name="first"/>.</param>
    public static ComboBox Recorded(IReadOnlyList<string> inputs, IReadOnlyList<string> outputs, string? device, bool playing, string first, Action<string?, bool> set, string name = "Record from")
    {
        const string same = "\u0002";
        return Devices([(first, same), ("Microphone (Windows default)", Mic), .. inputs.Distinct().Select(n => ($"Microphone: {n}", Mic + n)),
            ("Computer sound (Windows default)", ""), .. outputs.Distinct().Select(n => ($"Computer sound: {n}", n))],
            device == null ? same : playing ? device : Mic + device, name, v =>
            {
                if (v == same) set(null, false);
                else set(v.TrimStart(Mic[0]), !v.StartsWith(Mic[0]));
            });
    }

    const string SameAsRecord = "Same as Record from";

    /// <summary>All the settings of ClipMacro together. ClipMacro itself has them on two tabs.</summary>
    public static Control[] Clips(AppModel model, IReadOnlyList<string> inputs, IReadOnlyList<string> outputs, object from, Action reload) =>
        [.. ClipGeneral(model, from, reload), .. ClipSound(model, inputs, outputs, from)];

    /// <summary>What Record does when a sound is open already, how long a clip is, and where the clips go.</summary>
    public static Control[] ClipGeneral(AppModel model, object from, Action reload)
    {
        var c = model.Config;
        var over = Named(Ui.Choice<ClipOver>([("Ask", ClipOver.Ask), ("Cancel", ClipOver.Cancel), ("Save", ClipOver.Save), ("Don't save", ClipOver.DontSave), ("Record to beginning", ClipOver.Start),
            ("Record to selection", ClipOver.Cursor), ("Record to end", ClipOver.End), ("Record on a new track", ClipOver.NewTrack), ("Record in a new tab", ClipOver.NewTab), ("Record in a new window", ClipOver.NewWindow)], c.ClipOver, v => { c.ClipOver = v; model.SoundsChosen(from); reload(); }), "Record default");
        ToolTip.SetTip(over, "What Record in ClipMacro does when a sound is open already");
        string about = c.ClipOver switch
        {
            ClipOver.Cancel => "nothing is recorded, and the open sound stays as it is.",
            ClipOver.Save => "the open sound is saved and closed, and then the recording starts. A sound that has no file yet asks where to save it.",
            ClipOver.DontSave => "the open sound is closed without saving, and the recording starts. Undo brings the old sound back.",
            ClipOver.Start => "the recording is added before it.",
            ClipOver.Cursor => "the recording is added at the cursor, or where the selection starts. Nothing is removed: what is after that place moves later.",
            ClipOver.End => "the recording is added after it.",
            ClipOver.NewTrack => "the recording gets a track of its own under the open sound.",
            ClipOver.NewTab => "the recording is made in a new tab, and the open sound stays in its own.",
            ClipOver.NewWindow => "the recording is made in a new window, and the open sound stays as it is.",
            _ => "ClipMacro asks what to do."
        };
        var length = Named(Ui.Choice<bool>([("Until the button is pressed again", false), ("A set time", true)], c.ClipTimed, v => { c.ClipTimed = v; model.SoundsChosen(from); reload(); }), "Length");
        var seconds = Ui.Number(c.ClipSeconds, 1, 3600, 1, v => { c.ClipSeconds = v; model.Touch(); });
        Avalonia.Automation.AutomationProperties.SetName(seconds, "Seconds");
        var format = Named(Ui.Choice<bool>([("WAV (exact, larger file)", false), ("MP3 (small file)", true)], c.ClipMp3, v => { c.ClipMp3 = v; model.SoundsChosen(from); }), "File format");
        var folder = new TextBlock { Text = model.ClipFolder, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(folder, model.ClipFolder);
        async Task Choose()
        {
            if (TopLevel.GetTopLevel(folder) is not { } window) return;
            if (await window.StorageProvider.OpenFolderPickerAsync(new() { Title = "Choose a folder for the clips" }) is not [var f, ..] || f.TryGetLocalPath() is not { } path) return;
            c.ClipFolder = path;
            model.SoundsChosen(from);
            reload();
        }
        void Open()
        {
            try
            {
                Directory.CreateDirectory(model.ClipFolder);
                model.OpenForTest(model.ClipFolder, "", false);
            }
            catch (Exception e) { model.Say($"The folder can't be opened: {e.Message}"); }
        }
        return [Form(("Record default", over, null), ("Length", length, c.ClipTimed ? Ui.Row(seconds, Ui.Hint("seconds")) : null), ("File format", format, null), ("Save location", folder, Ui.Row(Ui.Button("Choose", () => _ = Choose()), Ui.Button("Open", Open)))),
            Ui.Hint($"Record default: when a sound is open and Record is pressed, {about}" + (c.ClipTimed ? " A recording ends by itself when the time is up." : ""))];
    }

    /// <summary>What ClipMacro, a button or a macro records, and where ClipMacro plays.</summary>
    public static Control[] ClipSound(AppModel model, IReadOnlyList<string> inputs, IReadOnlyList<string> outputs, object from)
    {
        var c = model.Config;
        var device = RecordFrom(model, inputs, outputs, from, "Same as the audio input");
        var channels = Named(Ui.Choice<bool>([("Mono (one channel)", false), ("Stereo (two channels)", true)], c.ClipStereo, v => { c.ClipStereo = v; model.SoundsChosen(from); }), "Channels");
        string About(int rate) => rate switch { 16000 => "speech, smallest file", 22050 => "low", 44100 => "CD", 48000 => "recommended", _ => "largest file" };
        var quality = Named(Ui.Choice<int>(ClipRecorder.Rates.Select(r => ($"{r} Hz ({About(r)})", r)), c.ClipRate, v => { c.ClipRate = v; model.SoundsChosen(from); }), "Quality");
        ToolTip.SetTip(quality, "The sample rate. A higher one keeps higher sounds, and makes a larger file.");
        string Louder() => c.ClipBoost == 0 ? "Off" : $"+{c.ClipBoost} dB";
        var boost = new Slider { Minimum = 0, Maximum = Boost.Most, Value = c.ClipBoost, TickFrequency = 1, IsSnapToTickEnabled = true };
        Avalonia.Automation.AutomationProperties.SetName(boost, "Volume boost");
        ToolTip.SetTip(boost, "Records the sound louder, for example when music is too quiet in the clips. Loud sounds are held back, so that they do not break up. Background noise gets louder too.");
        var boosted = new TextBlock { Text = Louder(), Width = 50, VerticalAlignment = VerticalAlignment.Center };
        boost.ValueChanged += (_, e) =>
        {
            c.ClipBoost = (int)Math.Round(e.NewValue);
            boosted.Text = Louder();
            model.Touch();
        };
        var level = new Slider { Minimum = -60, Maximum = 0, Value = c.ClipLevel, TickFrequency = 1, IsSnapToTickEnabled = true, IsEnabled = c.ClipActivated };
        Avalonia.Automation.AutomationProperties.SetName(level, "Level");
        var decibels = new TextBlock { Text = $"{c.ClipLevel} dB", Width = 50, VerticalAlignment = VerticalAlignment.Center };
        level.ValueChanged += (_, e) =>
        {
            c.ClipLevel = (int)Math.Round(e.NewValue);
            decibels.Text = $"{c.ClipLevel} dB";
            model.Touch();
        };
        var activated = new CheckBox { Content = "Record only while there is sound", IsChecked = c.ClipActivated };
        ToolTip.SetTip(activated, "Quiet moments are left out of the recording. A sound counts when it is louder than the level below.");
        activated.IsCheckedChanged += (_, _) =>
        {
            level.IsEnabled = c.ClipActivated = activated.IsChecked == true;
            model.SoundsChosen(from);
        };
        var (before, after, test) = Levels(model);
        const string shared = "\u0002";
        var output = Devices([("Same as other sounds", shared), .. WithDefault(outputs)], c.ClipOutput ?? shared, "ClipMacro plays on", v => { c.ClipOutput = v == shared ? null : v; model.SoundsChosen(from); });
        ComboBox last = null!;
        last = c.LastSame ? Recorded(inputs, outputs, null, false, SameAsRecord, SetLast, "Keep the sound of") : Recorded(inputs, outputs, c.LastDevice, c.LastPlaying, SameAsRecord, SetLast, "Keep the sound of");
        void SetLast(string? name, bool playing)
        {
            (c.LastSame, c.LastDevice, c.LastPlaying) = name == null ? (true, "", true) : (false, name, playing);
            model.SoundsChosen(from);
        }
        last.IsEnabled = c.KeepLast;
        var keep = new CheckBox { Content = "Keep the last 30 seconds", IsChecked = c.KeepLast, IsEnabled = model.Clips != null };
        ToolTip.SetTip(keep, "The sound stays only in the memory, and older sound is forgotten all the time. \"Last 30 s\" in ClipMacro, a shortcut, a button or a macro saves it.");
        keep.IsCheckedChanged += (_, _) =>
        {
            last.IsEnabled = c.KeepLast = keep.IsChecked == true;
            model.SoundsChosen(from);
        };
        return [Form(("Record from", device, null), ("Channels", channels, null), ("Quality", quality, null), ("Volume boost", boost, boosted), ("Before boost", before.Meter, before.Number), ("After boost", after.Meter, after.Number), ("", test, null), ("Sound activated", activated, null), ("Level", level, decibels), ("ClipMacro plays on", output, null), ("What was just heard", keep, null), ("Keep the sound of", last, null)),
            Ui.Hint("The same settings are used by Record in ClipMacro, and by the recording lines of ClipMacro in the menu of a button. The first press of \"Start / stop recording\" starts recording, and the next one stops it. "
                + "\"Play the latest clip\" plays it from another button. "
                + "Each button and each \"Record sound\" step of a macro can also have a device, a folder and a file format of its own. When the audio input is None, the microphone that Windows uses is recorded.")];
    }

    static void PickWindow(Button from, Action<OpenWindow> picked)
    {
        var menu = new MenuFlyout();
        foreach (var w in Windows.List().DistinctBy(w => w.ProcessId))
        {
            var item = new MenuItem { Header = new TextBlock { Text = $"{(w.Title.Length > 70 ? w.Title[..70] + "…" : w.Title)}  ({w.Program})" } };
            item.Click += (_, _) => picked(w);
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "No open windows found", IsEnabled = false });
        menu.ShowAt(from);
    }

    /// <summary>The outputs of every macro, and the input that is heard on the second one.</summary>
    /// <param name="inputs">Null while Windows has not answered yet.</param>
    public static Control[] Playing(AppModel model, List<string>? inputs, List<string>? outputs, object from)
    {
        var config = model.Config;
        static List<(string, string?)> Names(List<string>? found, params string?[] chosen)
        {
            List<(string, string?)> names = [("Windows default", ""), .. (found ?? []).Distinct().Select(n => (n, (string?)n))];
            // One that is unplugged now stays chosen.
            foreach (string? c in chosen.Distinct())
                if (!string.IsNullOrEmpty(c) && !names.Any(n => n.Item2 == c)) names.Add((found == null ? c : $"{c} (not connected)", c));
            return names;
        }
        Control Pick(string label, IEnumerable<(string, string?)> names, string? now, Action<string?> set)
        {
            var box = Ui.Choice(names, now, set);
            box.Width = 420;
            box.IsEnabled = outputs != null;
            Avalonia.Automation.AutomationProperties.SetName(box, label);
            return Ui.Field(label, box);
        }
        var output = Names(outputs, config.SoundOutput, config.SecondSoundOutput);
        var hint = Ui.Hint("");
        void ShowHint() => hint.Text = config.SoundInput != null && config.SecondSoundOutput == null
            ? "Choose a second output too, because the audio input is heard only there."
            : "\"Play sound\" steps come out of both outputs at the same time. The audio input, such as your microphone, is heard on the second output together with the sounds. "
                + "With a virtual audio cable as the second output, others in a call hear both.";
        void Use(string? i, string o, string? second)
        {
            model.ChooseSounds(i, o, second, from);
            ShowHint();
        }
        ShowHint();
        return [
            Pick("Audio input", [("None", null), .. Names(inputs, config.SoundInput)], config.SoundInput, v => Use(v, config.SoundOutput, config.SecondSoundOutput)),
            Pick("Audio output", output, config.SoundOutput, v => Use(config.SoundInput, v ?? "", config.SecondSoundOutput)),
            Pick("Second output", [("None", null), .. output], config.SecondSoundOutput, v => Use(config.SoundInput, config.SoundOutput, v)),
            hint];
    }

    /// <summary>Labels on the left, inputs on the right, and maybe a button after an input.</summary>
    /// <summary>Two meters, which show without recording what Volume boost does, and the button that starts them. The device is listened to only meanwhile.</summary>
    static ((LevelMeter Meter, TextBlock Number) Before, (LevelMeter Meter, TextBlock Number) After, Control Test) Levels(AppModel model)
    {
        const string help = "Shows how loud the recording would be. Nothing is recorded. Play the sound and move Volume boost: the meters follow at once.";
        static (LevelMeter, TextBlock) Meter(string name, string tip)
        {
            var m = new LevelMeter();
            Avalonia.Automation.AutomationProperties.SetName(m, name);
            ToolTip.SetTip(m, tip);
            return (m, new() { Width = 50, VerticalAlignment = VerticalAlignment.Center });
        }
        var before = Meter("Level before boost", "How loud the sound comes from the device, in decibels");
        var after = Meter("Level after boost", "How loud it is recorded, in decibels. Red is too loud.");
        var about = Ui.Hint(help);
        var button = new Button { Content = "Test the level", IsEnabled = model.Clips != null, HorizontalAlignment = HorizontalAlignment.Left };
        var body = Ui.Column(button, about);
        var levels = new BoostLevels();
        LevelTest? test = null;
        int boost = model.Config.ClipBoost;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        void Stop(string text)
        {
            timer.Stop();
            test?.Dispose();
            test = null;
            levels.Clear();
            foreach (var (meter, number) in new[] { before, after })
            {
                meter.Clear();
                number.Text = "";
            }
            (button.Content, about.Text) = ("Test the level", text);
        }
        timer.Tick += (_, _) =>
        {
            // The microphone is not left open behind a page that can't be seen.
            if (test == null || !body.IsEffectivelyVisible) Stop(help);
            else if (test.Problem is { } problem) Stop($"The level can't be tested: {problem}");
            else
            {
                // Moments with the old boost would make the words wrong for a while.
                if (boost != model.Config.ClipBoost) levels.Clear();
                boost = model.Config.ClipBoost;
                if (test.Take() is var (raw, raised))
                {
                    levels.Add(raw, raised);
                    before.Item1.Show(raw);
                    after.Item1.Show(raised);
                }
                (before.Item2.Text, after.Item2.Text) = (BoostLevels.Text(levels.Before), BoostLevels.Text(levels.After));
                about.Text = levels.About(model.Config.ClipBoost);
            }
        };
        button.Click += (_, _) =>
        {
            if (test != null)
            {
                Stop(help);
                return;
            }
            test = model.Clips?.Listen();
            (button.Content, about.Text) = ("Stop the test", "Listening");
            timer.Start();
        };
        body.DetachedFromVisualTree += (_, _) => Stop(help);
        return (before, after, body);
    }

    public static Grid Form(params IReadOnlyList<(string Label, Control Input, Control? After)> lines)
    {
        var g = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 10, RowSpacing = 8 };
        foreach (var (i, (label, input, after)) in lines.Index())
        {
            g.RowDefinitions.Add(new(GridLength.Auto));
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            Control[] cells = after == null ? [text, input] : [text, input, after];
            for (int c = 0; c < cells.Length; c++)
            {
                Grid.SetRow(cells[c], i);
                Grid.SetColumn(cells[c], c);
                g.Children.Add(cells[c]);
            }
            if (after == null) Grid.SetColumnSpan(input, 2);
        }
        return g;
    }
}
