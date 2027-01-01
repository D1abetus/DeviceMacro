using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using Calendar = Avalonia.Controls.Calendar;

namespace DeviceMacro.Tests;

public partial class UiTests
{
    static MacroStep ChooseStep(ChoiceOf what, Action<MacroStep>? change = null)
    {
        var s = new MacroStep { Kind = StepKind.Choose, Choice = what, Text = "Which one?", Variable = "choice" };
        change?.Invoke(s);
        return s;
    }

    [Fact]
    public async Task The_choice_goes_to_the_variable()
    {
        string? lines = null;
        var desk = new FakeDesktop { Answers = (_, l, _) => { lines = l; return Task.FromResult<string?>("b"); } };
        var got = await PlayCommand(desk, new() { Kind = StepKind.CreateVariable, Variable = "more", Text = "b\r\n\r\nc\na" }, ChooseStep(ChoiceOf.List, s => s.Texts = ["a", "{more}"]), Typed("{choice}"));
        Assert.Equal("text:b", got.Typed);
        Assert.Empty(got.Problems);
        Assert.Equal("a|b|c", lines);
        Assert.Equal(["choose List Which one?"], desk.Done);
        // Nobody can choose from nothing.
        got = await PlayCommand(desk, ChooseStep(ChoiceOf.List, s => s.Texts = [" "]), Typed("next"));
        Assert.Equal(("", "The list has nothing to choose from."), (got.Typed, Assert.Single(got.Problems)));
    }

    [Fact]
    public async Task Without_a_choice_the_macro_stops_goes_on_or_goes_to_a_label()
    {
        var desk = new FakeDesktop();
        MacroStep[] Steps(Action<MacroStep>? change = null) => [ChooseStep(ChoiceOf.File, change), Typed("next"), new() { Kind = StepKind.StopMacro }, new() { Kind = StepKind.Label, Label = "None" }, Typed("label")];
        var stopped = await PlayCommand(desk, Steps());
        Assert.Equal("", stopped.Typed);
        Assert.Empty(stopped.Problems);
        Assert.Equal("text:next", (await PlayCommand(desk, Steps(s => s.GoOn = true))).Typed);
        Assert.Equal("text:label", (await PlayCommand(desk, Steps(s => s.Label = "None"))).Typed);
        desk.Answers = async (_, _, stop) => { await Task.Delay(Timeout.Infinite, stop); return null; };
        Assert.Equal(["The question was not answered in time."], (await PlayCommand(desk, Steps(s => s.TimeoutMs = 50))).Problems);
    }

    [Fact]
    public async Task A_notification_never_stops_the_macro()
    {
        var desk = new FakeDesktop();
        var news = new MacroStep { Kind = StepKind.Notify, Title = "Copied", Text = "{count} files", Silent = true };
        var got = await PlayCommand(desk, new() { Kind = StepKind.CreateVariable, Variable = "count", Text = "3" }, news, Typed("next"));
        Assert.Equal("text:next", got.Typed);
        Assert.Equal(["notify Copied: 3 files silently"], desk.Done);
        desk.Notifies = () => "Turned off.";
        Assert.Empty((await PlayCommand(desk, news, Typed("next"))).Problems);
        // What went wrong is told at the end.
        desk.Notifies = () => throw new InvalidOperationException("Broken.");
        got = await PlayCommand(desk, news, Typed("next"));
        Assert.Equal(("text:next", "Broken."), (got.Typed, Assert.Single(got.Problems)));
    }

    [AvaloniaFact]
    public void Choices_say_what_they_do_and_get_their_own_variables()
    {
        MacroStep New(string name)
        {
            var s = StepCatalog.Groups.Single(g => g.Name == "User input").Choices.Single(c => c.Name == name).Make();
            MacroVariables.GiveNames(s, []);
            s.Text = "Which?";
            return s;
        }
        var list = New("Choose from a list");
        list.Texts = ["one", "two"];
        Assert.Equal("Choose from a list: \"Which?\" → choice", MacroText.Describe(list));
        Assert.Equal("one / two, without a time limit", MacroText.Details(list));
        MacroStep[] pasted = [list.Copy(), Typed("{choice}")];
        MacroVariables.Renew(pasted, [list]);
        Assert.Equal(("choice2", "{choice2}"), (pasted[0].Variable, pasted[1].Text));
        var file = New("Choose a file or folder");
        (file.Texts, file.Arguments) = (Choices.Types("*.PNG; .jpg"), "C:\\Pictures");
        Assert.Equal("Choose a file: \"Which?\" → file", MacroText.Describe(file));
        Assert.Equal("opens in C:\\Pictures, only png, jpg, without a time limit", MacroText.Details(file));
        var date = New("Choose a date or time");
        Assert.Equal("Choose a date: \"Which?\" → date", MacroText.Describe(date));
        date.Format = "HH:mm";
        Assert.StartsWith("Choose a time:", MacroText.Describe(date));
        Assert.Equal("Choose a color: \"Which?\" → color", MacroText.Describe(New("Choose a color")));
        Assert.Equal("No variable is chosen on line 1.", MacroBlocks.Problem([ChooseStep(ChoiceOf.List, s => s.Variable = "")]));
        var news = StepCatalog.Groups.Single(g => g.Name == "Other").Choices.Single(c => c.Name == "Show a Windows notification").Make();
        (news.Title, news.Text, news.Silent) = ("Ready", "All is copied", true);
        Assert.Equal(("Show the notification \"Ready: All is copied\"", "without a sound"), (MacroText.Describe(news), MacroText.Details(news)));
    }

    [AvaloniaFact]
    public void The_windows_for_choosing_give_what_was_chosen()
    {
        List<Window> seen = [];
        using var _ = Window.WindowOpenedEvent.AddClassHandler<ChooseWindow>((w, _) => seen.Add(w));
        (Task<string?> Answer, ChooseWindow W) Open(MacroStep s, CancellationToken stop = default)
        {
            var answer = ChooseWindow.Ask(s, stop);
            Dispatcher.UIThread.RunJobs();
            return (answer, (ChooseWindow)seen[^1]);
        }
        string? Done(Task<string?> t) { Dispatcher.UIThread.RunJobs(); Assert.True(t.IsCompleted); return t.GetAwaiter().GetResult(); }
        static void Key(Window w, Key key, PhysicalKey physical) => w.KeyPress(key, RawInputModifiers.None, physical, null);
        T In<T>(Window w) where T : Control => w.GetVisualDescendants().OfType<T>().First();

        // The arrows and Enter are enough.
        var list = ChooseStep(ChoiceOf.List, s => (s.Text, s.Texts) = ("Which server do you want to open?", ["Test server", "Office server", "Home server"]));
        var (answer, w) = Open(list);
        Shot(w, "270-choose-list");
        Key(w, Avalonia.Input.Key.Down, PhysicalKey.ArrowDown);
        Key(w, Avalonia.Input.Key.Enter, PhysicalKey.Enter);
        Assert.Equal("Office server", Done(answer));
        (answer, w) = Open(list);
        Key(w, Avalonia.Input.Key.Escape, PhysicalKey.Escape);
        Assert.Null(Done(answer));

        (answer, w) = Open(ChooseStep(ChoiceOf.Date, s => (s.Text, s.Format) = ("When is the meeting?", "d.M.yyyy HH:mm")));
        In<Calendar>(w).SelectedDate = new(2027, 2, 3);
        In<TimePicker>(w).SelectedTime = new(9, 5, 0);
        Shot(w, "271-choose-date");
        Click(w, "OK");
        Assert.Equal("3.2.2027 09:05", Done(answer));
        (answer, w) = Open(ChooseStep(ChoiceOf.Date, s => s.Format = "h:mm:ss tt"));
        Assert.Empty(w.GetVisualDescendants().OfType<Calendar>());
        In<TimePicker>(w).SelectedTime = new(15, 4, 5);
        Click(w, "OK");
        Assert.Equal("3:04:05 PM", Done(answer));

        (answer, w) = Open(ChooseStep(ChoiceOf.Color, s => (s.Text, s.Color) = ("Which color do the lights get?", "#3D9BE9")));
        Shot(w, "272-choose-color");
        In<ColorView>(w).Color = Avalonia.Media.Color.Parse("#12AB34");
        Click(w, "OK");
        Assert.Equal("#12AB34", Done(answer));

        string file = Path.Combine(Path.GetTempPath(), $"choose-{Guid.NewGuid():N}.txt");
        File.WriteAllText(file, "");
        try
        {
            (answer, w) = Open(ChooseStep(ChoiceOf.File, s => (s.Text, s.Texts) = ("Which picture is sent?", ["png"])));
            Click(w, "OK");
            Assert.False(answer.IsCompleted);
            Shot(w, "273-choose-file");
            In<TextBox>(w).Text = file;
            Dispatcher.UIThread.RunJobs();
            Click(w, "OK");
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.IsVisible && t.Text == "Choose a file of the type png.");
            w.Close();
            Assert.Null(Done(answer));
            (answer, w) = Open(ChooseStep(ChoiceOf.File));
            In<TextBox>(w).Text = $"\"{file}\"";
            Click(w, "OK");
            Assert.Equal(file, Done(answer));
        }
        finally { File.Delete(file); }
        (answer, w) = Open(ChooseStep(ChoiceOf.Folder));
        In<TextBox>(w).Text = Path.GetTempPath();
        Click(w, "OK");
        Assert.Equal(Path.GetTempPath(), Done(answer));

        using var stop = new CancellationTokenSource();
        (answer, w) = Open(list, stop.Token);
        stop.Cancel();
        Dispatcher.UIThread.RunJobs();
        Assert.False(w.IsVisible);
        Assert.True(answer.IsCanceled);
    }

    [AvaloniaTheory]
    [InlineData("Choose from a list", "274-choose-list-settings")]
    [InlineData("Choose a file or folder", "275-choose-file-settings")]
    [InlineData("Choose a date or time", "276-choose-date-settings")]
    [InlineData("Choose a color", "277-choose-color-settings")]
    public void The_choosing_steps_have_their_settings(string name, string shot)
    {
        var desk = new FakeDesktop { Answers = (_, _, _) => Task.FromResult<string?>("this") };
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: desk);
        var step = StepCatalog.Groups.Single(g => g.Name == "User input").Choices.Single(c => c.Name == name).Make();
        MacroVariables.GiveNames(step, []);
        if (step.Choice == ChoiceOf.List) step.Texts = ["Test server", "Office server"];
        var d = new StepDialog(model, step, name, []);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        d.GetVisualDescendants().OfType<TextBox>().First().Text = "Well?";
        Click(d, "Test");
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(d.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "You chose \"this\".");
        Assert.Equal("Well?", d.Step.Text);
        Shot(d, shot);
        d.Close();
    }

    [AvaloniaFact]
    public void The_notification_step_has_its_settings()
    {
        var desk = new FakeDesktop { Notifies = () => "Turned off." };
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: desk);
        var d = new StepDialog(model, new() { Kind = StepKind.Notify, Title = "Copying", Text = "All files are copied" }, "Show a Windows notification", []);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        Click(d, "Test");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["notify Copying: All files are copied"], desk.Done);
        Assert.Contains(d.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Turned off.");
        Shot(d, "278-notification-settings");
        d.Close();
    }

    [AvaloniaFact]
    public void Windows_takes_the_notifications()
    {
        Assert.Equal("<toast><visual><binding template=\"ToastGeneric\"><text>a &lt;b&gt; &amp; c</text></binding></visual><audio silent=\"true\"/></toast>", WindowsNotifier.Content(" ", "a <b> &\u0001 c", true));
        using (var icon = Avalonia.Platform.AssetLoader.Open(new Uri("avares://DeviceMacro/icon.ico")))
        using (var all = new MemoryStream())
        {
            icon.CopyTo(all);
            using var picture = new Avalonia.Media.Imaging.Bitmap(new MemoryStream(WindowsNotifier.Biggest(all.ToArray())));
            Assert.Equal(256, picture.PixelSize.Width);
        }
        if (!OperatingSystem.IsWindows()) return;
        // Whether they are turned on is up to the computer. That Windows takes them is what matters here.
        new WindowsDesktop().Notify("Test & <title>", "Ä 🎉\nline", true);
        new WindowsDesktop().Notify("", "Another", false);
        Assert.True(File.Exists(Paths.NotificationIcon));
    }
}
