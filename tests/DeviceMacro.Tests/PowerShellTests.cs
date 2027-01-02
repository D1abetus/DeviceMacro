using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

#pragma warning disable CA1416 // The Windows tests return early elsewhere.

namespace DeviceMacro.Tests;

public partial class UiTests
{
    static MacroStep Command(string text, bool? wait = null, bool? admin = null) => new() { Kind = StepKind.PowerShell, Text = text, Finish = wait, AsAdmin = admin };

    static async Task<(string Typed, List<string> Problems)> PlayCommand(FakeDesktop desk, params MacroStep[] steps)
    {
        var input = new FakeInput();
        using var player = new MacroPlayer(input) { Desktop = desk };
        var (ended, problems) = (new TaskCompletionSource(), new List<string>());
        player.Ended += _ => ended.TrySetResult();
        player.Failed += (_, e) => problems.Add(e);
        player.Press("x", new Macro { Steps = [.. steps] });
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        return (string.Join(" ", input.Log), problems);
    }

    [Fact]
    public async Task Macros_run_PowerShell_commands_and_only_as_administrator_when_asked()
    {
        var desk = new FakeDesktop();
        var (_, problems) = await PlayCommand(desk, Command("one", true), Command("two", true, true));
        Assert.Equal(["powershell one", "admin powershell two"], desk.Done);
        Assert.Empty(problems);
        Assert.Null(Choice("Run PowerShell command").Make().AsAdmin);
        Assert.True(new Macro { Steps = [Command("one")] }.CanRepeat);
        Assert.False(new Macro { Steps = [Command("one", null, true)] }.CanRepeat);
    }

    [Theory]
    [InlineData(true, null, null, "")]
    [InlineData(true, true, null, "text:next text:there")]
    [InlineData(true, null, "gone", "text:there")]
    [InlineData(null, null, null, "text:next text:there")]
    public async Task A_macro_stops_goes_on_or_jumps_when_the_command_fails(bool? wait, bool? goOn, string? label, string typed)
    {
        var step = Command("x", wait);
        (step.GoOn, step.Label) = (goOn, label);
        var desk = new FakeDesktop { Command = async stop => { await Task.Delay(50, stop); return "It failed."; } };
        var got = await PlayCommand(desk, step, new() { Kind = StepKind.Text, Text = "next" }, new() { Kind = StepKind.Label, Label = "gone" }, new() { Kind = StepKind.Text, Text = "there" });
        Assert.Equal(typed, got.Typed);
        // What is not waited for is told at the end.
        Assert.Equal(goOn == true || label != null ? [] : ["It failed."], got.Problems);
    }

    [Fact]
    public void PowerShell_steps_have_words()
    {
        Assert.Equal("Run PowerShell: Get-Date Get-Host", MacroText.Describe(Command("Get-Date\r\nGet-Host\n")));
        Assert.Contains("none given", MacroText.Describe(Command(" ")));
        Assert.Equal("", MacroText.Details(Command("x")));
        var s = Command("x", true, true);
        s.GoOn = true;
        Assert.Equal("as administrator, waits until done, goes on if the command fails", MacroText.Details(s));
    }

    [AvaloniaFact]
    public void The_PowerShell_step_has_its_settings()
    {
        var desk = new FakeDesktop();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: desk);
        var d = new StepDialog(model, Choice("Run PowerShell command").Make(), "Run PowerShell command", ["Failed"]);
        d.Show();
        Dispatcher.UIThread.RunJobs();
        CheckBox Box(string name) => d.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == name);
        d.GetVisualDescendants().OfType<TextBox>().First().Text = "Restart-Service Spooler";
        Assert.False(Box("Run as administrator").IsChecked);
        Assert.Empty(d.GetVisualDescendants().OfType<ComboBox>());
        Shot(d, "153-powershell");
        Box("Run as administrator").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Box("Wait until it is done").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        d.GetVisualDescendants().OfType<ComboBox>().First().SelectedIndex = 2;
        Click(d, "Test");
        Dispatcher.UIThread.RunJobs();
        Shot(d, "154-powershell-admin");
        Assert.Equal(["admin powershell Restart-Service Spooler"], desk.Done);
        Assert.Equal((true, true, "Failed"), (d.Step.AsAdmin, d.Step.Finish, d.Step.Label));
        Box("Wait until it is done").IsChecked = false;
        Assert.Equal((null, null), (d.Step.Finish, d.Step.Label));
        d.Close();
    }

    /// <summary>Does nothing off Windows. The GitHub build runs it on Windows.</summary>
    [Fact]
    public async Task Windows_runs_PowerShell_commands()
    {
        if (!OperatingSystem.IsWindows()) return;
        var desk = new WindowsDesktop();
        string folder = Directory.CreateTempSubdirectory("dm äö").FullName, file = Path.Combine(folder, "out.txt");
        Task<string?> Run(string command, bool admin = false) => desk.PowerShell(command, admin, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(60));

        // Quotation marks, many lines, a backslash before a mark and letters outside ASCII all arrive as written.
        string write = $"$a = \"one \"\"two\"\" ä\"\r\n# a note\r\nif ($a) {{\r\n  [IO.File]::WriteAllText('{file}', $a + 'C:\\\"')\r\n}}";
        Assert.Null(await Run(write));
        Assert.Equal("one \"two\" äC:\\\"", File.ReadAllText(file));

        Assert.Contains("wrong ä here", await Run("throw 'wrong ä here'"));
        Assert.Contains("code 1", await Run("exit 1"));
        // What the command writes, also when it leaves a program open that holds the output.
        string? output = null;
        Assert.Null(await desk.PowerShell("'one ä'; 'two'; Start-Process ping.exe '-n 20 127.0.0.1' -NoNewWindow", false, CancellationToken.None, t => output = t).WaitAsync(TimeSpan.FromSeconds(60)));
        Assert.StartsWith("one ä\ntwo", output);
        Assert.Null(await desk.PowerShell("$null", false, CancellationToken.None, t => output = t).WaitAsync(TimeSpan.FromSeconds(60)));
        Assert.Equal("", output);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(" "));

        // Stopping ends the command.
        using var stop = new CancellationTokenSource();
        var long_ = desk.PowerShell($"[IO.File]::WriteAllText('{file}', \"$PID\"); Start-Sleep 100", false, stop.Token);
        int id = 0;
        // File.ReadAllText keeps others from writing meanwhile, so the command could fail when it writes just then.
        string Written()
        {
            using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            return reader.ReadToEnd();
        }
        await Wait.Until(() => { try { return int.TryParse(Written(), out id); } catch (IOException) { return false; } }, "the command", 60);
        using var process = Process.GetProcessById(id);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => long_.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(process.WaitForExit(10_000));

        // Only the GitHub build's Windows gives the permission without asking.
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        Assert.Null(await Run($"[IO.File]::WriteAllText('{file}', \"\" + ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators'))", true));
        Assert.Equal("True", File.ReadAllText(file));
        Assert.Contains("code 3", await Run("exit 3", true));
    }
}
