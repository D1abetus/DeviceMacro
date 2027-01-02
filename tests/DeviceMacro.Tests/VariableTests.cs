using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public partial class UiTests
{
    static MacroStep Var(StepKind kind, string name, string? text = null) => new() { Kind = kind, Variable = name, Text = text, CreateMissing = true };
    static MacroStep Says(string text) => new() { Kind = StepKind.Text, Text = text };

    /// <summary>Plays the macro as often as wanted with the same player, and gives what it typed and what went wrong.</summary>
    static async Task<(string Typed, List<string> Problems)> PlayVars(FakeDesktop desk, int times, params MacroStep[] steps)
    {
        var input = new FakeInput();
        using var player = new MacroPlayer(input) { Desktop = desk };
        var problems = new List<string>();
        player.Failed += (_, e) => problems.Add(e);
        for (int i = 0; i < times; i++)
        {
            player.Press("x", new Macro { Id = "m", Steps = [.. steps.Select(s => s.Copy())] });
            await Wait.Until(() => !player.IsRunning("x"), "the macro");
        }
        return (string.Join(" ", input.Log.Select(l => l.Replace("text:", ""))), problems);
    }

    [Theory]
    [InlineData("1 + 2 * 3", "7")]
    [InlineData("(1 + 2) * 3", "9")]
    [InlineData("0.1 + 0,2", "0.3")]
    [InlineData("-2^2", "-4")]
    [InlineData("2 ** 3 ^ 2", "512")]
    [InlineData("2 ^ -1", "0.5")]
    [InlineData("3! * 2", "12")]
    [InlineData("10 - 4 - 3", "3")]
    [InlineData("round(2.5) + floor(-1.5) + ceil(1.2) + trunc(-1.9)", "2")]
    [InlineData("SQRT(16) + abs(-3) + frac(1.25)", "7.25")]
    [InlineData("ln(e) + cos(0) + sin(pi)", "2")]
    [InlineData("count + {Two Words} * 2", "11")]
    [InlineData("count - {below}", "7")]
    [InlineData("1000000 * 1000000", "1000000000000")]
    public void Calculations_have_the_right_answer(string text, string answer)
    {
        var all = new MacroVariables();
        all.Set("Count", "5");
        all.Set("two words", " 3 ");
        all.Set("below", "-2");
        Assert.Equal(answer, new Calculator(all.Get).Work(text));
    }

    [Theory]
    [InlineData("", "nothing to calculate")]
    [InlineData("1 +", "ends too early")]
    [InlineData("(1 + 2", ") is missing")]
    [InlineData("1 / 0", "divides by zero")]
    [InlineData("2 2", "can't be read from \"2\"")]
    [InlineData("1.2.3", "can't be read")]
    [InlineData("other + 1", "no variable \"other\"")]
    [InlineData("name + 1", "is \"Bob\", which is not a number")]
    [InlineData("sqrt(0-1)", "no answer")]
    [InlineData("sqrt 4", "in brackets")]
    [InlineData("1.5!", "whole number")]
    public void Calculations_tell_what_is_wrong(string text, string why)
    {
        var all = new MacroVariables();
        all.Set("name", "Bob");
        Assert.Contains(why, Assert.Throws<InvalidOperationException>(() => new Calculator(all.Get).Work(text)).Message);
    }

    [Fact]
    public void Calculations_stay_in_their_limits()
    {
        var sum = new Calculator(_ => null);
        Assert.Throws<InvalidOperationException>(() => sum.Work(new string('(', 100_000)));
        Assert.Throws<InvalidOperationException>(() => sum.Work(new string('-', 100_000) + "1"));
        for (int i = 0; i < 100; i++) Assert.InRange(int.Parse(sum.Work("rnd(6)")), 1, 6);
        for (int i = 0; i < 100; i++) Assert.InRange(double.Parse(sum.Work("rnd"), System.Globalization.CultureInfo.InvariantCulture), 0, 1);
    }

    [Fact]
    public async Task Variables_are_made_set_and_counted_and_go_into_the_texts_of_steps()
    {
        var desk = new FakeDesktop { Clipboard = "from outside" };
        var keep = Var(StepKind.CreateVariable, "count", "0");
        keep.Keep = true;
        var clip = Var(StepKind.SetVariable, "clip");
        clip.FromClipboard = true;
        MacroStep[] steps = [keep, Var(StepKind.Calculate, "COUNT", "{count} + 1"), Var(StepKind.SetVariable, "word", "no.{Count}"), clip, Says("{word}/{clip}/{other}"), new() { Kind = StepKind.SetClipboard, Text = "{count}" }];
        var (typed, problems) = await PlayVars(desk, 1, steps);
        Assert.Empty(problems);
        Assert.Equal("no.1/from outside/{other}", typed);
        Assert.Equal("1", desk.Clipboard);
        // The next press goes on counting, unless the variable is made anew.
        desk.Clipboard = "x";
        Assert.StartsWith("no.1/x/{other} no.2/1/", (await PlayVars(desk, 2, steps)).Typed);
        keep.Keep = null;
        Assert.DoesNotContain("no.2", (await PlayVars(desk, 2, steps)).Typed);
    }

    [Fact]
    public async Task A_value_never_becomes_a_part_of_a_command_and_missing_variables_are_told()
    {
        var desk = new FakeDesktop();
        await PlayVars(desk, 1, Var(StepKind.CreateVariable, "x", "; bad"), Command("echo {x}", true));
        Assert.Equal(["powershell echo {x}"], desk.Done);
        var strict = Var(StepKind.SetVariable, "gone", "1");
        strict.CreateMissing = null;
        Assert.Equal(["There is no variable \"gone\" yet."], (await PlayVars(desk, 1, strict)).Problems);
        Assert.Equal(["No variable is chosen."], (await PlayVars(desk, 1, Var(StepKind.SetVariable, " "))).Problems);
        Assert.Equal("No variable is chosen on line 1.", MacroBlocks.Problem([Var(StepKind.Calculate, "", "1")]));
        Assert.Null(MacroBlocks.Problem([Var(StepKind.Calculate, "a", "1")]));
    }

    [Fact]
    public async Task Variables_are_saved_to_a_file_or_the_clipboard()
    {
        var desk = new FakeDesktop();
        string folder = Directory.CreateTempSubdirectory("dm").FullName;
        MacroStep Save(string file, bool append, bool create = true) => new() { Kind = StepKind.SaveVariable, Variable = "v", To = Path.Combine(folder, file), Append = append ? true : null, CreateMissing = create ? true : null };
        var make = Var(StepKind.CreateVariable, "v", "ääni");
        string nl = Environment.NewLine;
        Assert.Empty((await PlayVars(desk, 2, make, Save("new/{v}.txt", true))).Problems);
        Assert.Equal($"ääni{nl}ääni{nl}", File.ReadAllText(Path.Combine(folder, "new", "ääni.txt")));
        // A file that ends in the middle of a line, in another encoding.
        File.WriteAllText(Path.Combine(folder, "old.txt"), "öö", Encoding.Unicode);
        await PlayVars(desk, 1, make, Save("old.txt", true, false));
        Assert.Equal($"öö{nl}ääni{nl}", File.ReadAllText(Path.Combine(folder, "old.txt")));
        await PlayVars(desk, 1, make, Save("old.txt", false, false));
        Assert.Equal("ääni", File.ReadAllText(Path.Combine(folder, "old.txt")));
        Assert.Contains("does not exist", Assert.Single((await PlayVars(desk, 1, make, Save("none.txt", true, false))).Problems));
        Assert.False(File.Exists(Path.Combine(folder, "none.txt")));
        await PlayVars(desk, 1, make, new() { Kind = StepKind.SaveVariable, Variable = "v" });
        Assert.Equal("ääni", desk.Clipboard);
        Directory.Delete(folder, true);
    }

    [Theory]
    [InlineData(null, null, null, null, 1, "a b c")]
    [InlineData(true, null, null, null, 1, "a b c a b")]
    [InlineData(null, true, null, null, 1, "a b c c c after")]
    [InlineData(null, null, "end", null, 1, "a b c after")]
    [InlineData(null, null, null, null, 2, "a b c a b c")]
    public async Task A_data_list_gives_its_next_line_every_time(bool? again, bool? goOn, string? label, bool? keep, int times, string typed)
    {
        var list = Var(StepKind.DataList, "line", "a\r\nb\nc\n\n");
        (list.StartOver, list.GoOn, list.Label, list.Keep) = (again, goOn, label, keep);
        MacroStep[] after = label == null && goOn == null ? [] : [new() { Kind = StepKind.Label, Label = "end" }, Says("after")];
        var got = await PlayVars(new(), times, [new() { Kind = StepKind.Repeat, Count = 5 }, list, Says("{line}"), new() { Kind = StepKind.EndRepeat }, .. after]);
        Assert.Empty(got.Problems);
        Assert.Equal(typed, got.Typed);
    }

    [Fact]
    public async Task A_data_list_from_a_file_can_go_on_at_the_next_press()
    {
        string file = Path.GetTempFileName();
        File.WriteAllText(file, "yksi\nkäksi\nkolme\n");
        var list = new MacroStep { Kind = StepKind.DataList, Variable = "line", Target = file, Keep = true };
        Assert.Equal("yksi käksi kolme yksi", (await PlayVars(new(), 4, list, Says("{line}"))).Typed);
        list.Keep = null;
        Assert.Equal("yksi yksi", (await PlayVars(new(), 2, list, Says("{line}"))).Typed);
        File.Delete(file);
        Assert.Contains("was not found", Assert.Single((await PlayVars(new(), 1, list)).Problems));
        Assert.Equal(["The data list is empty."], (await PlayVars(new(), 1, Var(StepKind.DataList, "line", " \n"))).Problems);
    }

    [Fact]
    public async Task A_repeat_goes_through_the_lines_of_a_file()
    {
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "yksi\n\nkäksi {x}\n\n");
            MacroStep Each(string name = "line") => new() { Kind = StepKind.Repeat, Each = true, Variable = name, Target = "{file}" };
            MacroStep end = new() { Kind = StepKind.EndRepeat }, path = Var(StepKind.CreateVariable, "file", file), after = Says("end");
            // The steps inside add to the same file, which does not make more rounds.
            MacroStep more = new() { Kind = StepKind.SaveVariable, Variable = "line", To = "{file}", Append = true };
            Assert.Equal(("[yksi] [] [käksi {x}] end", 0), (await PlayVars(new(), 1, path, Each(), Says("[{line}]"), more, end, after)) is var (typed, problems) ? (typed, problems.Count) : default);
            // One inside another, and a jump that stays inside goes on from its line.
            File.WriteAllText(file, "a\nb");
            Assert.Equal("aa ab ba bb end", (await PlayVars(new(), 1, path, Each(), Each("other"), Says("{line}{other}"), end, end, after)).Typed);
            MacroStep label = new() { Kind = StepKind.Label, Label = "in" }, go = new() { Kind = StepKind.GoToLabel, Label = "in" };
            Assert.Equal("a b end", (await PlayVars(new(), 1, path, Each(), go, Says("never"), label, Says("{line}"), end, after)).Typed);
            // A jump from outside begins with the first line.
            Assert.Equal("a b end", (await PlayVars(new(), 1, path, go, Each(), label, Says("{line}"), end, after)).Typed);
            File.WriteAllText(file, " \n");
            Assert.Equal("end", (await PlayVars(new(), 1, path, Each(), Says("never"), end, after)).Typed);
        }
        finally { File.Delete(file); }
        var lost = await PlayVars(new(), 1, new() { Kind = StepKind.Repeat, Each = true, Variable = "line", Target = file }, Says("never"));
        Assert.Equal("", lost.Typed);
        Assert.Contains("was not found", Assert.Single(lost.Problems));
        var written = new MacroStep { Kind = StepKind.Repeat, Each = true, Variable = "line", Text = "a\r\nb" };
        Assert.Equal("a b", (await PlayVars(new(), 1, written, Says("{line}"), new() { Kind = StepKind.EndRepeat })).Typed);
    }

    [Fact]
    public void A_repeat_for_each_line_has_words_a_variable_and_a_time()
    {
        MacroStep each = new() { Kind = StepKind.Repeat, Each = true, Target = @"C:\Lists\names.txt" }, end = new() { Kind = StepKind.EndRepeat }, wait = new() { Kind = StepKind.Wait, Ms = 1000 };
        Assert.Equal("No variable is chosen on line 1.", MacroBlocks.Problem([each, end]));
        MacroVariables.GiveNames(each, []);
        Assert.Equal("REPEAT for each line of names.txt to line", MacroText.Describe(each));
        Assert.Equal(["line"], MacroVariables.Of([each]));
        // A pasted copy has a variable of its own, which the steps inside follow.
        List<MacroStep> pasted = [each.Copy(), Says("{line}")];
        MacroVariables.Renew(pasted, [each]);
        Assert.Equal(("line2", "{line2}"), (pasted[0].Variable, pasted[1].Text));
        string Time(params MacroStep[] steps) => MacroTime.Of(new() { Steps = [.. steps] }, _ => null).ToString();
        Assert.Equal("at least 2sec", Time(each, wait, end, wait));
        MacroStep Written(string text) => new() { Kind = StepKind.Repeat, Each = true, Variable = "v", Text = text };
        // Only one variable alone is taken for its value.
        Assert.Equal("at least 1sec", Time(Written("{x}"), wait, end, new() { Kind = StepKind.Comment }));
        Assert.Equal([true, true, false, false, false], new[] { "{x}", " {x} ", "{x} {y}", "{x}\nb", null }.Select(MacroVariables.IsOneVariable));
        Assert.Equal(("4sec", "1sec"), (Time(Written("a\nb\nc"), wait, end, wait), Time(Written(""), wait, end, wait)));
        MacroStep Until(int count) => new() { Kind = StepKind.Repeat, Until = true, Count = count, If = new() { Kind = StepKind.IfWindow } };
        Assert.Equal(("at least 2sec", "4sec"), (Time(Until(0), wait, end, wait), Time(Until(3), wait, end, wait)));
        var m = new Macro { Steps = [each, Until(3)] };
        var back = System.Text.Json.JsonSerializer.Deserialize(System.Text.Json.JsonSerializer.Serialize(m, ConfigJson.Default.Macro), ConfigJson.Default.Macro)!.Steps;
        Assert.Equal((true, "line", true, StepKind.IfWindow), (back[0].Each, back[0].Variable, back[1].Until, back[1].If!.Kind));
    }

    [Fact]
    public void Variable_steps_have_words_and_are_kept_in_the_settings()
    {
        Assert.Equal("Create the variable count = \"1\"", MacroText.Describe(Var(StepKind.CreateVariable, "count", "1")));
        Assert.Equal("Calculate count = {count} + 1", MacroText.Describe(Var(StepKind.Calculate, "count", "{count} + 1")));
        Assert.Equal("Put count on the clipboard", MacroText.Describe(Var(StepKind.SaveVariable, "count")));
        Assert.Equal("Next line of the list to (no variable chosen)", MacroText.Describe(Var(StepKind.DataList, "")));
        Assert.Equal("then stops", MacroText.Details(Var(StepKind.DataList, "a", "x")));
        Assert.Equal(["a", "b"], MacroVariables.Of([Var(StepKind.CreateVariable, "a"), Var(StepKind.SetVariable, "A"), Var(StepKind.DataList, "{b}"), Var(StepKind.SaveVariable, "c")]));
        var m = new Macro { Steps = [new() { Kind = StepKind.SaveVariable, Variable = "v", To = "x", Append = true, CreateMissing = true }] };
        string json = System.Text.Json.JsonSerializer.Serialize(m, ConfigJson.Default.Macro);
        var back = System.Text.Json.JsonSerializer.Deserialize(json, ConfigJson.Default.Macro)!.Steps[0];
        Assert.Equal((StepKind.SaveVariable, "v", "x", true, true), (back.Kind, back.Variable, back.To, back.Append, back.CreateMissing));
    }

    [AvaloniaFact]
    public void Variable_steps_have_their_settings()
    {
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: new FakeDesktop());
        model.Config.Macros.Add(new() { Id = "o", Name = "Other", Steps = [Var(StepKind.CreateVariable, "from_other")] });
        MacroStep[] mine = [Var(StepKind.CreateVariable, "count", "0")];
        StepDialog Open(string name, params MacroStep[] steps)
        {
            var d = new StepDialog(model, Choice(name).Make(), name, ["End"], steps);
            d.Show();
            Dispatcher.UIThread.RunJobs();
            return d;
        }
        static T[] All<T>(Control c) => [.. c.GetVisualDescendants().OfType<T>().Where(x => x is Control { IsEffectivelyVisible: true })];

        var create = Open("Create a variable", mine);
        Assert.Equal("", create.Step.Variable);
        All<TextBox>(create)[0].Text = "{total}";
        All<TextBox>(create)[1].Text = "10";
        Shot(create, "200-variable-create");
        Assert.Equal(("total", "10"), (create.Step.Variable, create.Step.Text));
        create.Close();

        var set = Open("Set a variable", mine);
        var list = All<ComboBox>(set)[0];
        Assert.Equal(["count  (line 1: Create the variable count = \"0\")", "from_other  (in Other: Create the variable from_other)", "New variable…"], list.ItemsSource!.Cast<string>());
        Assert.Equal("count", set.Step.Variable);
        list.SelectedIndex = 2;
        Dispatcher.UIThread.RunJobs();
        All<TextBox>(set).Single(t => t.Watermark == "Name of the new variable").Text = "fresh";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("fresh", set.Step.Variable);
        var insert = All<Button>(set).Single(b => b.Content as string == "Insert a variable");
        var value = All<TextBox>(set).Single(t => t.AcceptsReturn);
        value.Text = "ab";
        Press(insert);
        Dispatcher.UIThread.RunJobs();
        Shot(set, "201-variable-set");
        Click(set, "What is on the clipboard");
        Assert.True(set.Step.FromClipboard);
        set.Close();

        var sum = Open("Calculate", mine);
        model.Variables.Set("count", "4");
        All<TextBox>(sum)[0].Text = "({count} + 1) * 2";
        Dispatcher.UIThread.RunJobs();
        Click(sum, "Test");
        Dispatcher.UIThread.RunJobs();
        Shot(sum, "202-variable-calculate");
        Assert.Contains(All<TextBlock>(sum), t => t.Text == "= 10");
        sum.Close();

        var save = Open("Save a variable", mine);
        Shot(save, "203-variable-save");
        Click(save, "Replace it");
        Assert.Null(save.Step.Append);
        Click(save, "Clipboard");
        Dispatcher.UIThread.RunJobs();
        Assert.Null(save.Step.To);
        save.Close();

        var data = Open("Next line of a list", mine);
        All<TextBox>(data)[0].Text = "Anna\nBen\nCarla";
        All<ComboBox>(data)[1].SelectedIndex = 3;
        Dispatcher.UIThread.RunJobs();
        Shot(data, "204-variable-data-list");
        Assert.Equal("End", data.Step.Label);
        Click(data, "From a text file");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(("", null), (data.Step.Target, data.Step.Text));
        Click(data, "Write them here");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((null, "Anna\nBen\nCarla"), (data.Step.Target, data.Step.Text));
        data.Close();
        File.Delete(Paths.Config);
    }

    static MacroStep Calc(MacroStep s, params (string Name, string Text)[] numbers)
    {
        foreach (var (name, text) in numbers) StepNumbers.Set(s, name, text);
        return s;
    }

    [Fact]
    public async Task What_is_found_puts_its_place_in_the_variables_of_its_own_step()
    {
        var desk = new FakeDesktop();
        desk.Fill(new(40, 50, 1, 1), new(1, 2, 3));
        desk.Fill(new(200, 100, 1, 1), new(9, 8, 7));
        MacroStep Find(string color) => new() { Kind = StepKind.FindPixel, Color = color, TimeoutMs = 10 };
        MacroStep first = Find("#010203"), second = Find("#090807");
        MacroVariables.GiveNames(first, [], true);
        MacroVariables.GiveNames(second, [first], true);
        Assert.Equal(("pixel", "pixel2"), (first.SpotVariable, second.SpotVariable));
        Assert.EndsWith("→ pixel2_x, pixel2_y", MacroText.Describe(second));
        var move = Calc(new() { Kind = StepKind.MouseMove, X = 0, Y = 0 }, ("X", "{pixel_x} + 10"), ("Y", "pixel_y"));
        var (typed, problems) = await PlayVars(desk, 1, first, second, Says("{pixel_x},{pixel_y} {pixel2_x},{pixel2_y}"), move);
        Assert.Empty(problems);
        Assert.StartsWith("40,50 200,100", typed);
        Assert.Contains("50,50", typed);
        Assert.Equal("Move the mouse to {pixel_x} + 10, pixel_y", MacroText.Describe(move));
        // A name that a step of another macro has is not given again, and other kinds have their own.
        var image = new MacroStep { Kind = StepKind.IfImage };
        MacroVariables.GiveNames(image, [first, second]);
        Assert.Null(image.SpotVariable);
        MacroVariables.GiveNames(image, [first, second], true);
        Assert.Equal("image", image.SpotVariable);
        Assert.Equal(["image_x", "image_y"], MacroVariables.Of([new() { Kind = StepKind.Repeat, If = image }]));
    }

    [Fact]
    public void Pasted_steps_get_variables_of_their_own()
    {
        var find = new MacroStep { Kind = StepKind.FindPixel, SpotVariable = "pixel" };
        MacroStep[] Copied() => [find.Copy(), Calc(new() { Kind = StepKind.Click, X = 0, Y = 0 }, ("X", "{pixel_x}")), Says("{pixel_y} {other}")];
        var pasted = Copied();
        MacroVariables.Renew(pasted, [find]);
        Assert.Equal(("pixel2", "{pixel2_x}", "{pixel2_y} {other}"), (pasted[0].SpotVariable, StepNumbers.Of(pasted[1], "X"), pasted[2].Text));
        // What was cut is not there any more, so it keeps its name.
        var moved = Copied();
        MacroVariables.Renew(moved, []);
        Assert.Equal("pixel", moved[0].SpotVariable);
        var twice = new[] { find.Copy(), new MacroStep { Kind = StepKind.FindPixel, SpotVariable = "pixel2" } };
        MacroVariables.Renew(twice, [find]);
        Assert.Equal(("pixel3", "pixel2"), (twice[0].SpotVariable, twice[1].SpotVariable));
    }

    [Fact]
    public async Task Numbers_can_come_from_variables_and_stay_in_their_limits()
    {
        var all = new MacroVariables();
        all.Set("n", "2,6");
        all.Set("big", "9999999999");
        MacroStep Done(MacroStep s, params (string, string)[] numbers) => all.Fill(Calc(s, numbers));
        Assert.Equal(1003, Done(new() { Kind = StepKind.Wait, Ms = 0 }, ("Ms", "1000 + n")).Ms);
        Assert.Equal(86_400_000, Done(new() { Kind = StepKind.Wait, Ms = 0 }, ("Ms", "{big}")).Ms);
        Assert.Equal(1, Done(new() { Kind = StepKind.KeyDown, Ms = 500 }, ("Ms", "0")).Ms);
        Assert.Equal(100, Done(new() { Kind = StepKind.Sound, Volume = 5 }, ("Volume", "big")).Volume);
        Assert.Equal([3, 0, 1, 300], Done(new() { Kind = StepKind.FindPixel, Region = [0, 0, 400, 300] }, ("Left", "n"), ("AreaWidth", "0")).Region!);
        // Without its place, a click stays where the mouse is.
        Assert.Null(Done(new() { Kind = StepKind.Click }, ("X", "n")).X);
        Assert.Contains("no variable", Assert.Throws<InvalidOperationException>(() => Done(new() { Kind = StepKind.Wait, Ms = 0 }, ("Ms", "{gone}"))).Message);

        MacroStep Round(string count) => Calc(new() { Kind = StepKind.Repeat, Count = 5 }, ("Count", count));
        MacroStep end = new() { Kind = StepKind.EndRepeat };
        var (typed, problems) = await PlayVars(new(), 1, Var(StepKind.CreateVariable, "n", "2"), Round("n"), Says("a"), end, Round("n - 2"), Says("never"), end, Says("b"));
        Assert.Empty(problems);
        Assert.Equal("a a b", typed);
        Assert.Equal("REPEAT n - 2 times", MacroText.Describe(Round("n - 2")));
        Assert.StartsWith("at least", MacroTime.Of(new() { Steps = [Round("n"), new() { Kind = StepKind.Wait, Ms = 100 }, end] }, _ => null).ToString());
        string json = System.Text.Json.JsonSerializer.Serialize(new Macro { Steps = [Round("n")] }, ConfigJson.Default.Macro);
        Assert.Equal("n", StepNumbers.Of(System.Text.Json.JsonSerializer.Deserialize(json, ConfigJson.Default.Macro)!.Steps[0], "Count"));
    }

    [Theory]
    [InlineData(TextTest.Equals, "5", "5,0", true)]
    [InlineData(TextTest.Equals, "Yes", "yes", false)]
    [InlineData(TextTest.Contains, "Yes", "ye", true)]
    [InlineData(TextTest.Empty, "", null, true)]
    [InlineData(TextTest.More, "10", "9", true)]
    [InlineData(TextTest.Less, "10", "9", false)]
    [InlineData(TextTest.AtLeast, "9", "{limit}", true)]
    [InlineData(TextTest.AtMost, "9.5", "9", false)]
    public async Task IF_variable_compares_the_value(TextTest test, string value, string? with, bool yes)
    {
        var got = await PlayVars(new(), 1, Var(StepKind.CreateVariable, "limit", "9"), Var(StepKind.CreateVariable, "v", value),
            new() { Kind = StepKind.IfVariable, Variable = "v", Test = test, Text = with }, Says("yes"), new() { Kind = StepKind.Else }, Says("no"), new() { Kind = StepKind.EndIf });
        Assert.Empty(got.Problems);
        Assert.Equal(yes ? "yes" : "no", got.Typed);
    }

    [AvaloniaFact]
    public void IF_variable_has_words_and_is_in_the_menus()
    {
        var all = new MacroVariables();
        MacroStep If(TextTest t, string? text = null) => new() { Kind = StepKind.IfVariable, Variable = "v", Test = t, Text = text };
        Assert.True(all.Matches(If(TextTest.Empty)));
        Assert.False(all.Matches(If(TextTest.Less, "5")));
        all.Set("v", "abc");
        Assert.Contains("not a number", Assert.Throws<InvalidOperationException>(() => all.Matches(If(TextTest.Less, "5"))).Message);
        Assert.Equal("IF v is \"a\"", MacroText.Describe(If(TextTest.Equals, "a")));
        var not = If(TextTest.More, "{n}");
        not.Not = true;
        Assert.Equal("IF v is not more than {n}", MacroText.Describe(not));
        Assert.Equal("IF v is empty", MacroText.Describe(If(TextTest.Empty)));
        Assert.Contains(StepCatalog.Conditions, c => c.Name == "IF variable");
        Assert.Empty(MacroVariables.Of([If(TextTest.Empty)]));
        Assert.Equal("No variable is chosen on line 1.", MacroBlocks.Problem([new() { Kind = StepKind.IfVariable }, new() { Kind = StepKind.EndIf }]));
    }

    [AvaloniaFact]
    public void Number_fields_take_variables_and_go_back_to_numbers()
    {
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: new FakeDesktop());
        MacroStep[] mine = [new() { Kind = StepKind.FindPixel, Color = "#FF0000", SpotVariable = "pixel" }, new() { Kind = StepKind.FindPixel, Color = "#00FF00", SpotVariable = "pixel2" }];
        StepDialog Open(MacroStep s, string name)
        {
            var d = new StepDialog(model, s, name, [], mine);
            d.Show();
            Dispatcher.UIThread.RunJobs();
            return d;
        }
        void Pick(StepDialog d, int field, string start)
        {
            var box = d.GetVisualDescendants().OfType<NumberBox>().ElementAt(field);
            box.BuildMenu().Items.OfType<MenuItem>().First(i => (i.Header as string ?? ((TextBlock)((StackPanel)i.Header!).Children[0]).Text!) == start).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        var move = Open(new() { Kind = StepKind.MouseMove, X = 7, Y = 8 }, "Move mouse");
        Pick(move, 0, "pixel2_x");
        Pick(move, 1, "pixel2_y");
        Assert.Equal(("{pixel2_x}", "{pixel2_y}"), (StepNumbers.Of(move.Step, "X"), StepNumbers.Of(move.Step, "Y")));
        Press(move.GetVisualDescendants().OfType<NumberBox>().First().GetVisualDescendants().OfType<Button>().Last(b => b.Content as string == "{ }"));
        Shot(move, "210-number-variable");
        Pick(move, 0, "Back to a number");
        Assert.Null(StepNumbers.Of(move.Step, "X"));
        Assert.Equal(7, move.Step.X);
        move.Close();

        var wait = Open(new() { Kind = StepKind.Wait, Ms = 1000 }, "Wait");
        Pick(wait, 0, "pixel_x");
        Shot(wait, "211-wait-variable");
        wait.Close();
        var find = Open(new() { Kind = StepKind.FindPixel, Color = "#0000FF", Area = SearchArea.Screen, SpotVariable = "pixel3", MoveThere = true }, "Find a pixel color");
        Shot(find, "212-find-pixel");
        var save = find.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Save variable");
        save.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(find.Step.SpotVariable);
        find.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Save variable").IsChecked = true;
        Assert.Equal("pixel3", find.Step.SpotVariable);
        find.Close();
        var check = Open(new() { Kind = StepKind.IfVariable, Variable = "pixel2_x", Test = TextTest.More, Text = "100" }, "IF variable");
        model.Variables.Set("pixel2_x", "150");
        Click(check, "Test");
        Shot(check, "213-if-variable");
        Assert.Contains(check.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Yes, that is so now.");
        check.Close();
        File.Delete(Paths.Config);
    }

    [AvaloniaFact]
    public async Task The_wheel_keeps_its_notches_apart_from_the_spot()
    {
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: new FakeDesktop());
        var d = new StepDialog(model, new() { Kind = StepKind.Scroll, Y = -3 }, "Mouse wheel");
        d.Show();
        Dispatcher.UIThread.RunJobs();
        d.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Move the mouse to a spot first").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        d.GetVisualDescendants().OfType<NumberBox>().ElementAt(2).Value = 70;
        Dispatcher.UIThread.RunJobs();
        var s = d.Step;
        Assert.Equal((-3, 0, 70), (s.Notches, s.X, s.Y));
        Assert.Equal("Turn the mouse wheel down 3 notches at 0, 70", MacroText.Describe(s));
        d.Close();
        Assert.Contains("scroll:-360,0", (await PlayVars(new(), 1, s)).Typed);
        // Without a spot, older and recorded steps have the notches in Y.
        Assert.Contains("scroll:240,0", (await PlayVars(new(), 1, new MacroStep { Kind = StepKind.Scroll, Y = 2 })).Typed);
        Assert.Contains("scroll:-600,0", (await PlayVars(new(), 1, Var(StepKind.CreateVariable, "n", "5"), Calc(new() { Kind = StepKind.Scroll, Count = -1 }, ("Count", "n")))).Typed);
    }
}
