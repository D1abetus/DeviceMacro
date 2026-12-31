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
            var d = new StepDialog(model, StepCatalog.Groups.Single(g => g.Name == "Variables").Choices.Single(c => c.Name == name).Make(), name, ["End"], steps);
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
        Assert.Equal(["count", "from_other", "New variable…"], list.ItemsSource!.Cast<string>());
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

        var save = Open("Save a variable to a file or the clipboard", mine);
        Shot(save, "203-variable-save");
        Click(save, "Replace it");
        Assert.Null(save.Step.Append);
        Click(save, "Clipboard");
        Dispatcher.UIThread.RunJobs();
        Assert.Null(save.Step.To);
        save.Close();

        var data = Open("Data list", mine);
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
}
