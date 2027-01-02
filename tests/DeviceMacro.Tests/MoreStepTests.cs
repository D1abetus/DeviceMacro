using System.Net;
using System.Net.Sockets;
using System.Text;
using Avalonia.Headless.XUnit;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>The steps for texts, files, Excel, hidden texts, messages and the settings of the computer.</summary>
public class MoreStepTests
{
    static string Change(TextChange edit, string text, string? find = null, string? to = null, Action<MacroStep>? more = null)
    {
        var s = new MacroStep { Kind = StepKind.ChangeText, Edit = edit, Text = text, Arguments = find, To = to };
        more?.Invoke(s);
        return TextWork.Do(s);
    }

    [Fact]
    public void Texts_are_changed()
    {
        Assert.Equal("b.b.c", Change(TextChange.Replace, "a.A.c", "a", "b"));
        Assert.Equal("b.A.c", Change(TextChange.Replace, "a.A.c", "a", "b", s => s.MatchCase = true));
        Assert.Equal("$1", Change(TextChange.Replace, "x", "x", "$1"));
        Assert.Equal("2-1", Change(TextChange.Replace, "1-2", @"(\d)-(\d)", "$2-$1", s => s.Pattern = true));
        Assert.Equal("42", Change(TextChange.Find, "Total: 42 e, 43", @"(\d+) e", null, s => s.Pattern = true));
        Assert.Equal("42\n43", Change(TextChange.Find, "Total: 42 e, 43", @"\d+", null, s => (s.Pattern, s.AllMatches) = (true, true)));
        Assert.Equal("", Change(TextChange.Find, "abc", "x"));
        Assert.Equal("b", Change(TextChange.Split, "a; b;c", ";", null, s => s.X = 2));
        Assert.Equal("c", Change(TextChange.Split, "a; b;c", ";", null, s => s.X = -1));
        Assert.Equal("a\nb", Change(TextChange.Split, "a\tb", "\\t"));
        Assert.Equal("", Change(TextChange.Split, "a", ";", null, s => s.X = 5));
        Assert.Equal("bc", Change(TextChange.Part, "abcd", null, null, s => (s.X, s.Count) = (2, 2)));
        Assert.Equal("cd", Change(TextChange.Part, "abcd", null, null, s => s.X = -2));
        Assert.Equal(("ÄB", "äb", "a", "3"), (Change(TextChange.Upper, "äb"), Change(TextChange.Lower, "ÄB"), Change(TextChange.Trim, " a\n"), Change(TextChange.Length, "ä🎉x")));
        Assert.Contains("is not right", Assert.Throws<InvalidOperationException>(() => Change(TextChange.Find, "a", "(", null, s => s.Pattern = true)).Message);
        Assert.Contains("too long", Assert.Throws<InvalidOperationException>(() => Change(TextChange.Find, new string('a', 40) + "b", "^(a+)+$", null, s => s.Pattern = true)).Message);
    }

    static async Task<(FakeDesktop Desk, MacroVariables Values, string? Failed, FakeInput Input)> Play(Action<MacroPlayer>? set, params MacroStep[] steps)
    {
        var (desk, input) = (new FakeDesktop(), new FakeInput());
        string home = Directory.CreateTempSubdirectory().FullName;
        using var player = new MacroPlayer(input) { Desktop = desk, Screenshots = new(home, PictureFile.Encode) };
        set?.Invoke(player);
        string? failed = null;
        player.Failed += (_, why) => failed = why;
        player.Press("x", new Macro { Steps = [.. steps] });
        await Wait.Until(() => player.Running.Count == 0, "the macro ends");
        return (desk, player.Variables, failed, input);
    }

    [Fact]
    public async Task Files_are_read_listed_and_zipped()
    {
        string home = Directory.CreateTempSubdirectory().FullName;
        string At(string name) => Path.Combine(home, name);
        File.WriteAllText(At("note.txt"), "päivä\nkaksi");
        var (_, v, failed, _) = await Play(null,
            new() { Kind = StepKind.ReadFile, Target = At("note.txt"), Variable = "t" },
            new() { Kind = StepKind.MakeFolder, Target = At("a/b") },
            new() { Kind = StepKind.CopyFile, Target = At("note.txt"), To = At("a/b/copy.TXT"), Finish = true },
            new() { Kind = StepKind.Zip, Target = At("a"), To = "", Finish = true },
            new() { Kind = StepKind.Unzip, Target = At("a.zip"), To = At("out"), Finish = true, Append = true },
            new() { Kind = StepKind.ListFolder, Target = home, Arguments = "*.txt;*.zip", AllMatches = true, Variable = "all" },
            new() { Kind = StepKind.ListFolder, Target = home, Details = true, Arguments = "*.txt", Variable = "here" },
            new() { Kind = StepKind.Unzip, Target = At("a.zip"), To = At("out"), Finish = true, Append = true });
        Assert.Equal("päivä\nkaksi", v.Get("t"));
        Assert.Equal(["a.zip", Path.Combine("a", "b", "copy.TXT"), "note.txt", Path.Combine("out", "b", "copy.TXT")], v.Get("all")!.Split('\n').Order(StringComparer.Ordinal).OrderBy(x => x == "a.zip" ? 0 : 1));
        Assert.Equal(At("note.txt"), v.Get("here"));
        Assert.Contains("is already in", failed);
        Directory.Delete(home, true);
    }

    [Fact]
    public async Task Excel_is_read_and_written_cell_by_cell()
    {
        string home = Directory.CreateTempSubdirectory().FullName, file = Path.Combine(home, "list.xlsx");
        MacroStep Write(ExcelPart part, string? where, string text) => new() { Kind = StepKind.WriteExcel, Target = file, Cells = part, Arguments = where, Text = text, CreateMissing = true };
        var (_, v, failed, input) = await Play(null,
            Write(ExcelPart.Row, "1", "Name\nAge"), Write(ExcelPart.NewRow, null, "Ann\n31"), Write(ExcelPart.NewRow, null, "=Bob\n007\n-2.5"), Write(ExcelPart.Cell, "D2", "x & <y>"), Write(ExcelPart.Cell, "B5", "last"),
            new() { Kind = StepKind.ReadExcel, Target = file, Cells = ExcelPart.Cell, Arguments = "b2", Variable = "cell" },
            new() { Kind = StepKind.ReadExcel, Target = file, Cells = ExcelPart.Row, Arguments = "2", Variable = "row" },
            new() { Kind = StepKind.ReadExcel, Target = file, Cells = ExcelPart.LastRow, Variable = "last" },
            new() { Kind = StepKind.Repeat, Each = true, Target = file, SkipFirst = true, Variable = "r" },
            new() { Kind = StepKind.Text, Text = "[{r_row}:{r_A}:{r_B}:{r_C}:{r_D}]" },
            new() { Kind = StepKind.EndRepeat });
        Assert.Null(failed);
        Assert.Equal(("31", "Ann\t31\t\tx & <y>", "x & <y>", "5"), (v.Get("cell"), v.Get("row"), v.Get("row_D"), v.Get("last")));
        Assert.Equal("[2:Ann:31::x & <y>][3:=Bob:007:-2.5:][4::::][5::last::]", string.Concat(input.Log.Where(l => l.StartsWith("text:")).Select(l => l[5..])));
        Assert.Equal(["Sheet1"], OfficeFiles.Sheets(file));
        Assert.Contains("has no sheet", Assert.Throws<InvalidOperationException>(() => OfficeFiles.Rows(file, "Nope")).Message);
        Assert.Throws<InvalidOperationException>(() => OfficeFiles.CellAt("2B"));
        Assert.Equal((16384, 1048576), OfficeFiles.CellAt("XFD1048576"));
        if (Environment.GetEnvironmentVariable("SHOTS") is { } shots) File.Copy(file, Path.Combine(shots, "made.xlsx"), true);
        Directory.Delete(home, true);
    }

    [Fact]
    public async Task The_mouse_drags_and_hidden_texts_are_typed_but_not_told()
    {
        var (_, v, failed, input) = await Play(p => p.Reveal = Secrets.Reveal,
            new() { Kind = StepKind.MouseDrag, X = 10, Y = 10, ToX = 110, ToY = 60, Ms = 100 },
            new() { Kind = StepKind.TypeSecret, Secret = Secrets.Hide("s3cret"), Title = "Work" });
        Assert.Null(failed);
        var log = input.Log.ToList();
        int down = log.FindIndex(l => l == "+Left"), up = log.FindIndex(l => l == "-Left");
        Assert.True(down > 0 && up > down + 4, string.Join("\n", log));
        Assert.Contains("110,60", log[up - 1].Replace(" ", ""));
        Assert.Contains(log, l => l.Contains("s3cret"));
        Assert.Empty(v.All());
        var step = new MacroStep { Kind = StepKind.TypeSecret, Secret = Secrets.Hide("s3cret"), Title = "Work" };
        Assert.Equal("Type the hidden text Work", MacroText.Describe(step));
        // An export leaves it out.
        string file = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.zip");
        var c = new Config { Macros = [new() { Id = "a", Name = "a", Steps = [step] }] };
        Backup.Prepare(file, c, c.Macros, Path.GetTempPath(), new(0, 49))();
        Assert.Null(Backup.Read(file, new(0, 49)).Config.Macros[0].Steps[0].Secret);
        Assert.NotNull(step.Secret);
        File.Delete(file);
    }

    [Fact]
    public async Task The_settings_of_the_computer_are_changed()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        var (desk, v, failed, _) = await Play(null,
            new() { Kind = StepKind.SystemVolume, Volume = 30, Variable = "before" }, new() { Kind = StepKind.SystemVolume, Turn = Turn.Off }, new() { Kind = StepKind.MuteMicrophone, Turn = Turn.On },
            new() { Kind = StepKind.SoundDevice, Target = "Head" }, new() { Kind = StepKind.Brightness, Volume = 70 }, new() { Kind = StepKind.ScreenOff }, new() { Kind = StepKind.DarkMode },
            new() { Kind = StepKind.KeepAwake, Turn = Turn.On }, new() { Kind = StepKind.MakeCode, Arguments = "https://example.com/ä", To = folder, Text = "QR", Naming = ShotName.Number, Variable = "code" },
            new() { Kind = StepKind.MakeCode, Arguments = "x", Tell = true }, new() { Kind = StepKind.CameraPicture, To = folder, Text = "Cam", Naming = ShotName.Number, SaveAs = ShotFormat.Jpg, Variable = "photo" });
        Assert.Null(failed);
        Assert.Equal("40", v.Get("before"));
        Assert.Equal(["volume 30", "volume Off", "microphone On", "use Head out", "brightness 70", "screen off", "dark Toggle", "awake On", "show QR code 406", "photo "], desk.Done);
        Assert.Equal((Path.Combine(folder, "QR_1.png"), Path.Combine(folder, "Cam_1.jpg")), (v.Get("code"), v.Get("photo")));
        // The code can be read back.
        var made = ImageFile.Read(v.Get("code")!);
        Assert.Equal("https://example.com/ä", Assert.Single(CodeReader.Read(made)).Text);
        Directory.Delete(folder, true);
    }

    static MacroStep Rec(Turn turn, string? device = null, string? to = null) => new() { Kind = StepKind.Record, Turn = turn, Device = device, After = to == null ? null : ClipAfter.Save, To = to };

    [Fact]
    public async Task A_recording_ends_with_its_macro_only_when_the_macro_has_a_stop_for_it()
    {
        string folder = Directory.CreateTempSubdirectory().FullName, ready = Path.Combine(folder, "ready");
        var audio = new FakeAudio();
        using var clips = new ClipRecorder(audio, () => new(new("Desk"), folder) { Finish = SoundFiles.Finish });
        using var player = new MacroPlayer(new FakeInput()) { Desktop = new FakeDesktop(), Clips = clips };
        List<string> saved = [];
        clips.Saved += (_, file, _) => { lock (saved) saved.Add(file); };
        MacroStep wait = new() { Kind = StepKind.Wait, Ms = 60_000 }, fail = new() { Kind = StepKind.DeleteFile, Target = "/nowhere/x" }, end = new() { Kind = StepKind.StopMacro };
        MacroStep no = new() { Kind = StepKind.IfFile, Target = "/nowhere/x" };
        MacroStep K(StepKind k) => new() { Kind = k };

        async Task<int> After(bool stop, params MacroStep[] steps)
        {
            player.Press("x", new Macro { Id = "m", Steps = [.. steps] });
            await Wait.Until(() => clips.Takes.Count > 0, "the recording");
            audio.Play(FakeAudio.Tone(400, 200));
            await Wait.Until(() => audio.Left == 0, "the sound");
            if (stop) player.StopMacro("m");
            await Wait.Until(() => player.Running.Count == 0, "the end of the macro");
            await Task.Delay(100);
            int left = clips.Takes.Count;
            await clips.Do(Rec(Turn.Off));
            return left;
        }

        // Stopped, failed or ended before its Stop step: the recording ends as that step wants.
        Assert.Equal(0, await After(true, Rec(Turn.On), wait, Rec(Turn.Off, null, ready)));
        Assert.Equal(ready, Path.GetDirectoryName(Assert.Single(saved)));
        Assert.Equal(0, await After(false, Rec(Turn.On), new() { Kind = StepKind.Wait, Ms = 400 }, fail, Rec(Turn.Off)));
        Assert.Equal(0, await After(false, Rec(Turn.On), new() { Kind = StepKind.Wait, Ms = 400 }, end, Rec(Turn.Off)));
        Assert.Equal(0, await After(false, Rec(Turn.On), new() { Kind = StepKind.Wait, Ms = 400 }, no.Copy(), Rec(Turn.Off), K(StepKind.EndIf)));
        // Only a start: it goes on, whatever ends the macro. A Stop step that is turned off, or is for another device, does not count.
        Assert.Equal(1, await After(false, Rec(Turn.On)));
        Assert.Equal(1, await After(true, Rec(Turn.On), wait));
        Assert.Equal(1, await After(true, Rec(Turn.On), wait, Rec(Turn.Off, "Other")));
        var off = Rec(Turn.Off);
        off.Off = true;
        Assert.Equal(1, await After(true, Rec(Turn.On), wait, off));
        // One that starts or stops in turns.
        Assert.Equal(1, await After(false, no.Copy(), Rec(Turn.Off), K(StepKind.Else), Rec(Turn.On), K(StepKind.EndIf)));
        // The stop is in a macro that this one runs.
        player.Library = new Dictionary<string, Macro> { ["s"] = new() { Id = "s", Steps = [Rec(Turn.Off)] } };
        Assert.Equal(0, await After(true, Rec(Turn.On), wait, new() { Kind = StepKind.RunMacro, MacroId = "s" }));
        // What something else has started is left alone.
        await clips.Do(Rec(Turn.On));
        Assert.Equal(1, await After(true, Rec(Turn.On), wait, Rec(Turn.Off)));
        clips.Dispose();
        Directory.Delete(folder, true);
    }

    [Fact]
    public async Task A_recording_with_a_time_goes_on_for_that_time_without_a_stop()
    {
        string folder = Directory.CreateTempSubdirectory().FullName, ready = Path.Combine(folder, "ready");
        var audio = new FakeAudio();
        using var clips = new ClipRecorder(audio, () => new(new("Desk"), folder) { Finish = SoundFiles.Finish });
        using var player = new MacroPlayer(new FakeInput()) { Desktop = new FakeDesktop(), Clips = clips };
        string? saved = null, why = null;
        clips.Saved += (_, file, reason) => (saved, why) = (file, reason);
        var timed = Rec(Turn.On, null, ready);
        timed.Ms = 1;
        StepNumbers.Set(timed, StepNumbers.Ms, "{secs} * 1000");
        player.Variables.Set("secs", "20"); // The test's microphone gives silence 20 times as fast as a real one.
        Assert.True(timed.RecordsFor && timed.EndsRecording);
        // The macro is stopped and has a Stop step too, and still the whole time is recorded.
        player.Press("x", new Macro { Id = "m", Steps = [timed, new() { Kind = StepKind.Wait, Ms = 60_000 }, Rec(Turn.Off)] });
        await Wait.Until(() => clips.Takes.Count > 0, "the recording");
        player.StopMacro("m");
        await Wait.Until(() => player.Running.Count == 0, "the end of the macro");
        await Task.Delay(50);
        Assert.Single(clips.Takes);
        await Wait.Until(() => saved != null, "the end by itself", 60); // Windows sleeps at least 15 ms at a time.
        Assert.Equal((ready, null), (Path.GetDirectoryName(saved), why));
        Assert.Equal(20, SoundFiles.Load(saved!).Seconds, 0.05);
        // A Stop step that is played ends it sooner.
        saved = null;
        timed.Ms = 3_600_000;
        timed.Numbers = null;
        await clips.Do(timed);
        audio.Play(FakeAudio.Tone(400, 300));
        await Wait.Until(() => audio.Left == 0, "the sound");
        Assert.Equal(ready, Path.GetDirectoryName(await clips.Do(Rec(Turn.Off))));
        clips.Dispose();
        Directory.Delete(folder, true);
    }

    [AvaloniaFact]
    public void The_time_of_a_recording_is_chosen_in_its_start()
    {
        using var model = UiTests.Model(new(), new(), new());
        var s = new MacroStep { Kind = StepKind.Record, Turn = Turn.On };
        var d = new StepDialog(model, s, "Record sound");
        d.Show();
        UiTests.Shot(d, "655-record-start");
        Avalonia.Controls.CheckBox Box() => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(d).OfType<Avalonia.Controls.CheckBox>().First(b => b.Content as string == "Stop by itself after a time");
        Box().IsChecked = true;
        UiTests.Shot(d, "656-record-time");
        Assert.Equal((60_000, ClipAfter.Open), (d.Step.Ms, d.Step.After));
        Assert.Contains("ends after 1 min", MacroText.Details(d.Step));
        Box().IsChecked = false;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(((int?)null, (ClipAfter?)null), (d.Step.Ms, d.Step.After));
        d.Close();
    }

    /// <summary>GitHub's Windows has no camera and perhaps no sound. Then the steps must tell so, and not fail in some other way.</summary>
    [Fact]
    public async Task Windows_takes_the_settings_of_the_computer()
    {
        if (!OperatingSystem.IsWindows()) return;
        var desk = new WindowsDesktop();
        static T? Or<T>(Func<T> ask)
        {
            try { return ask(); }
            catch (InvalidOperationException e)
            {
                Assert.DoesNotContain("0x", e.Message);
                return default;
            }
        }
        if (Or(desk.SystemVolume) is { } before)
        {
            desk.SetSystemVolume(37, Turn.On);
            Assert.Equal(37, desk.SystemVolume());
            desk.SetSystemVolume(before, Turn.On);
        }
        Or(() => { desk.SetMicrophone(Turn.Toggle); desk.SetMicrophone(Turn.Toggle); return 0; });
        Assert.Throws<InvalidOperationException>(() => desk.UseSoundDevice("no such device", true));
        foreach (string name in Sounds.Outputs().Where(n => n.Length > 0).Take(1)) Or(() => { desk.UseSoundDevice(name, true); return 0; });
        object? Light() => Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
        desk.SetDarkMode(Turn.On);
        Assert.Equal(0, Light());
        desk.SetDarkMode(Turn.Toggle);
        Assert.Equal(1, Light());
        foreach (var turn in new[] { Turn.On, Turn.On, Turn.Off, Turn.Off, Turn.Toggle, Turn.Toggle }) desk.KeepAwake(turn);
        try { await desk.SetBrightness(80, CancellationToken.None); }
        catch (InvalidOperationException e) { Assert.Contains("No screen lets", e.Message); }
        var cameras = desk.Cameras();
        if (cameras.Count == 0) Assert.Contains("no camera", Assert.Throws<InvalidOperationException>(() => desk.TakePhoto(null, CancellationToken.None)).Message);
    }

    sealed class Web(Func<HttpRequestMessage, string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken stop) => answer(r, await r.Content!.ReadAsStringAsync(stop));
    }

    static ConnectionStore Store() => Secrets.Store(Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.dat"));

    [Fact]
    public async Task Messages_go_to_the_webhook_of_a_channel_and_nowhere_else()
    {
        string hook = "https://discord.com/api/webhooks/123/" + new string('k', 60);
        foreach (string bad in new[] { "http://discord.com/api/webhooks/1/" + new string('k', 60), "https://discord.com.evil.net/api/webhooks/1/" + new string('k', 60), "https://a@discord.com/api/webhooks/1/" + new string('k', 60), "https://discord.com/", "" })
            Assert.False(Messages.IsWebhook(bad), bad);
        var store = Store();
        store.Change(s => s.Channels.Add(new() { Name = "Home", Address = hook }));
        List<(string To, string Body)> sent = [];
        bool refuse = false;
        using var http = new HttpClient(new Web((r, body) =>
        {
            sent.Add((r.RequestUri!.ToString(), body));
            return new(refuse ? HttpStatusCode.NotFound : sent.Count == 1 ? HttpStatusCode.TooManyRequests : HttpStatusCode.NoContent);
        }));
        void Use(MacroPlayer p) => p.Messages = new(store, http);
        var (_, _, failed, _) = await Play(Use, new MacroStep { Kind = StepKind.DiscordMessage, Title = "home", Text = "Hi \"ä\"", Attach = Attachment.Screen });
        Assert.Null(failed);
        Assert.Equal(2, sent.Count); // Discord asked to wait once
        Assert.All(sent, s => Assert.Equal(hook, s.To));
        Assert.Contains("screenshot.png", sent[1].Body);
        Assert.Contains("PNG", sent[1].Body);
        refuse = true;
        (_, _, failed, _) = await Play(Use, new MacroStep { Kind = StepKind.DiscordMessage, Title = "Home", Text = "x" });
        Assert.Contains("does not know the address", failed);
        Assert.DoesNotContain("kkkk", failed);
        (_, _, failed, _) = await Play(Use, new MacroStep { Kind = StepKind.DiscordMessage, Title = "Other", Text = "x" });
        Assert.Contains("is not on this computer", failed);
    }

    [Fact]
    public async Task An_e_mail_goes_to_the_server_of_the_account()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var heard = new StringBuilder();
        var server = Task.Run(async () =>
        {
            using var c = await listener.AcceptTcpClientAsync();
            using var r = new StreamReader(c.GetStream());
            using var w = new StreamWriter(c.GetStream()) { NewLine = "\r\n", AutoFlush = true };
            await w.WriteLineAsync("220 test");
            bool data = false;
            while (await r.ReadLineAsync() is { } line)
            {
                heard.AppendLine(line);
                if (data)
                {
                    if (line != ".") continue;
                    data = false;
                    await w.WriteLineAsync("250 ok");
                }
                else if (line.StartsWith("EHLO")) { await w.WriteLineAsync("250-test"); await w.WriteLineAsync("250 AUTH LOGIN"); }
                else if (line.StartsWith("AUTH")) await w.WriteLineAsync("334 UGFzc3dvcmQ6");
                else if (line == "DATA") { data = true; await w.WriteLineAsync("354 go"); }
                else if (line == "QUIT") { await w.WriteLineAsync("221 bye"); return; }
                else await w.WriteLineAsync(line.Length > 0 && !line.Contains(' ') && heard.ToString().Contains("AUTH") && !heard.ToString().Contains("MAIL") ? "235 ok" : "250 ok");
            }
        });
        var store = Store();
        store.Change(s => s.Mail = new() { Address = "me@example.com", Password = "app word", Server = "127.0.0.1", Port = ((IPEndPoint)listener.LocalEndpoint).Port });
        using var http = new HttpClient();
        var (_, _, failed, input) = await Play(p => p.Messages = new(store, http, false),
            new() { Kind = StepKind.Email, Arguments = "a@example.com, b@example.com", Title = "Hello", Text = "Body text" },
            new() { Kind = StepKind.Email, Arguments = "a@example.com", Title = "Hi & you", Text = "one\ntwo", InMailProgram = true });
        Assert.Null(failed);
        string all = heard.ToString();
        Assert.Contains("RCPT TO:<a@example.com>", all);
        Assert.Contains("RCPT TO:<b@example.com>", all);
        Assert.Contains("Subject: ", all);
        Assert.Contains(input.Log, l => l.Contains("mailto:a@example.com?subject=Hi%20%26%20you&body=one%0D%0Atwo"));
        (_, _, failed, _) = await Play(p => p.Messages = new(Store(), http), new MacroStep { Kind = StepKind.Email, Arguments = "a@example.com", Text = "x" });
        Assert.Contains("No e-mail account", failed);
        Assert.DoesNotContain("app word", Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(failed!)));
    }

    static void Click(Avalonia.Controls.Window w, string text) =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<Avalonia.Controls.Button>().First(b => b.Content as string == text)
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));

    [AvaloniaFact]
    public async Task Examples_become_macros_of_their_own()
    {
        foreach (var e in Example.All)
        {
            var m = new Macro { Id = "e", Name = e.Name, Steps = e.Steps() };
            Assert.Empty(MacroBlocks.Problems(m));
            // Only what the person must choose themselves is missing.
            var wrong = MacroCheck.Of(m, _ => null).Where(p => !p.Note).Select(p => p.Text).ToList();
            Assert.True(wrong.Count == (e.Name is "Find an image and click it" or "Fill in a form from Excel" ? 1 : 0), e.Name + ": " + string.Join(", ", wrong));
            Assert.NotSame(e.Steps()[0], e.Steps()[0]);
            Assert.All(m.Steps, s => Assert.DoesNotContain(s.Kind, new[] { StepKind.DeleteFile, StepKind.Power, StepKind.PowerShell, StepKind.Email }));
        }
        File.Delete(Paths.Config);
        using var model = UiTests.Model(new(), new(), new());
        var page = new MacroFolderPage(model, Config.General);
        Macro? opened = null;
        page.OpenRequested += (m, made) => opened = made ? m : null;
        var w = new Avalonia.Controls.Window { Width = 1100, Height = 700, Content = page };
        w.Show();
        try
        {
            UiTests.Shot(w, "653-folder");
            Click(w, "Examples");
            await Wait.Until(() => { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); return w.OwnedWindows.Count > 0; }, "the examples");
            var d = (ExamplesWindow)w.OwnedWindows[0];
            UiTests.Shot(d, "654-examples");
            Click(d, "Add to this folder");
            await Wait.Until(() => { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); return opened != null; }, "the macro");
            Assert.Equal(("Autoclick", Config.General, 6), (opened!.Name, opened.Folder, opened.Steps.Count));
            Assert.Contains(opened, model.Config.Macros);
        }
        finally { w.Close(); File.Delete(Paths.Config); }
    }

    [AvaloniaFact]
    public void The_windows_of_the_new_steps()
    {
        File.Delete(Paths.Config);
        var model = UiTests.Model(new(), new(), new());
        try
        {
            model.Connections.Change(s => s.Channels.Add(new() { Name = "My server", Address = "x" }));
            StepKind[] kinds = [StepKind.ChangeText, StepKind.ListFolder, StepKind.ReadExcel, StepKind.WriteExcel, StepKind.MouseDrag, StepKind.TypeSecret, StepKind.SystemVolume, StepKind.SoundDevice, StepKind.DiscordMessage, StepKind.Email, StepKind.MakeCode, StepKind.CameraPicture, StepKind.Unzip, StepKind.Brightness];
            var all = StepCatalog.Groups.SelectMany(g => g.Choices).SelectMany(c => c.Ways.Count > 0 ? c.Ways.Select(w => w.Choice) : [c]).ToList();
            foreach (var kind in kinds)
            {
                var c = all.First(x => x.Make().Kind == kind);
                var s = c.Make();
                MacroVariables.GiveNames(s, []);
                var d = new StepDialog(model, s, c.Name);
                d.Show();
                UiTests.Shot(d, $"650-{kind}");
                d.Close();
            }
            var each = new StepDialog(model, new() { Kind = StepKind.Repeat, Each = true, Target = "C:\\list.xlsx", SkipFirst = true, Variable = "row" }, "REPEAT for each line");
            each.Show();
            UiTests.Shot(each, "651-each-row");
            each.Close();
            foreach (var w in new Dialog[] { new ChannelWindow(model), new MailWindow(model), new PictureWindow(QrCode.Draw("https://example.com"), "QR code") })
            {
                w.Show();
                UiTests.Shot(w, $"652-{w.GetType().Name}");
                w.Close();
            }
        }
        finally { model.Dispose(); File.Delete(Paths.Config); File.Delete(Paths.Connections); }
    }
}
