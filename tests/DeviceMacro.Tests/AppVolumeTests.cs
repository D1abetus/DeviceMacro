using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using NAudio.CoreAudioApi;

#pragma warning disable CA1416 // The Windows test returns early elsewhere.

namespace DeviceMacro.Tests;

public partial class UiTests
{
    static MacroStep Volume(string app, int? volume, Turn? turn = null) => new() { Kind = StepKind.AppVolume, Target = app, Volume = volume, Turn = turn };

    [Fact]
    public async Task Macros_change_the_volume_of_an_app()
    {
        var desk = new FakeDesktop();
        using var player = new MacroPlayer(new FakeInput()) { Desktop = desk };
        var ended = new TaskCompletionSource();
        player.Ended += _ => ended.TrySetResult();
        player.Press("x", new Macro { Steps = [Volume("spotify", 40), Volume("spotify", null), Volume("spotify", null, Turn.Off), Volume("spotify", null, Turn.On)] });
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["sound spotify 40", "sound spotify Toggle", "sound spotify Off", "sound spotify On"], desk.Done);
    }

    [Theory]
    [InlineData(null, null, "")]
    [InlineData(true, null, "text:next text:there")]
    [InlineData(null, "gone", "text:there")]
    public async Task A_macro_stops_goes_on_or_jumps_when_the_app_is_not_open(bool? goOn, string? label, string typed)
    {
        var input = new FakeInput();
        using var player = new MacroPlayer(input) { Desktop = new FakeDesktop() };
        var (ended, problems) = (new TaskCompletionSource(), new List<string>());
        player.Ended += _ => ended.TrySetResult();
        player.Failed += (_, e) => problems.Add(e);
        var step = Volume("discord", 40);
        (step.GoOn, step.Label) = (goOn, label);
        player.Press("x", new Macro { Steps = [step, new() { Kind = StepKind.Text, Text = "next" }, new() { Kind = StepKind.Label, Label = "gone" }, new() { Kind = StepKind.Text, Text = "there" }] });
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(typed, string.Join(" ", input.Log));
        Assert.Equal(typed.Length == 0 ? 1 : 0, problems.Count);
        Assert.Equal(goOn == true ? "goes on if the app is not open" : label != null ? "goes to label \"gone\" if the app is not open" : "", MacroText.Details(step));
    }

    [AvaloniaFact]
    public void The_step_asks_what_to_do_when_the_app_is_not_open()
    {
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: new FakeDesktop());
        ComboBox? Then(StepDialog d) { d.Show(); Dispatcher.UIThread.RunJobs(); return d.GetVisualDescendants().OfType<ComboBox>().FirstOrDefault(); }
        // A button without a macro has no next step and no labels.
        var alone = new StepDialog(model, Volume("discord", 40), "App volume");
        Assert.Null(Then(alone));
        alone.Close();
        var d = new StepDialog(model, Volume("discord", 40), "App volume", ["Start", "No Discord"]);
        var then = Then(d)!;
        then.SelectedIndex = 1;
        Assert.Equal((true, null), (d.Step.GoOn, d.Step.Label));
        then.SelectedIndex = 2;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((null, "Start"), (d.Step.GoOn, d.Step.Label));
        d.GetVisualDescendants().OfType<ComboBox>().Last().SelectedIndex = 1;
        Assert.Equal("No Discord", d.Step.Label);
        Click(d, "Test");
        Shot(d, "152-app-not-open");
        d.Close();
    }

    [Fact]
    public void App_volume_steps_have_words()
    {
        Assert.Equal("Set the volume of Spotify to 40%", MacroText.Describe(Volume(@"C:\Apps\Spotify.exe", 40)));
        Assert.Equal("", MacroText.Details(Volume("spotify", 40)));
        Assert.Equal("spotify volume 0%", MacroText.LinkText(Volume("spotify", 0)));
        Assert.Equal(["Mute or unmute spotify", "Mute spotify", "Unmute spotify"], new Turn?[] { null, Turn.Off, Turn.On }.Select(t => MacroText.Describe(Volume("spotify", null, t))));
        Assert.Contains("no app chosen", MacroText.Describe(Volume("", 40)));
    }

    [AvaloniaFact]
    public async Task App_volume_has_a_slider_and_a_mute_button()
    {
        File.Delete(Paths.Config);
        var desk = new FakeDesktop();
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: desk);
        var w = new MainWindow(model) { Width = 1280, Height = 860 };
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => Showing(w), "the keyboard");
        MacroStep? Now() => model.Profile.ButtonsOf(DeviceIds.K95).GetValueOrDefault("G1")?.Step;

        Choose(w.Keyboard.Buttons, "Media buttons", "App volume…");
        var d = Asked<StepDialog>(w)!;
        Slider Bar() => d.GetVisualDescendants().OfType<Slider>().Single();
        d.GetVisualDescendants().OfType<TextBox>().First().Text = "spotify";
        Bar().Value = 35;
        Shot(d, "150-app-volume");
        Click(d, "Test");
        Assert.Equal(["sound spotify 35"], desk.Done);
        // Mute and back: the slider keeps its place.
        Click(d, "Mute");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((null, false, 35), (d.Step.Volume, Bar().IsEnabled, (int)Bar().Value));
        Shot(d, "151-app-mute");
        Click(d, "Mute");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((35, true), (d.Step.Volume, Bar().IsEnabled));
        Click(d, "Mute");
        Dispatcher.UIThread.RunJobs();
        Click(d, "OK");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Now() != null; }, "the step");
        Assert.Equal((StepKind.AppVolume, "spotify", null, null), (Now()!.Kind, Now()!.Target, Now()!.Volume, Now()!.Turn));
        Assert.Equal("Mute or unmute spotify", MacroText.Describe(model.Config, DeviceIds.K95, "G1", ""));
        w.Close();
    }

    /// <summary>Does nothing off Windows. The GitHub build runs it on Windows, where the volume can be tried only if the computer has a sound output.</summary>
    [Fact]
    public void Windows_changes_the_volume_of_an_app()
    {
        if (!OperatingSystem.IsWindows()) return;
        var desk = new WindowsDesktop();
        Assert.False(desk.ChangeSound("no-such-program.exe", 50, Turn.Toggle));
        Assert.Contains("No app", Assert.Throws<InvalidOperationException>(() => desk.ChangeSound(" ", 50, Turn.Toggle)).Message);
        Console.WriteLine($"Sound outputs: {Sounds.Outputs().Count}");
        if (Sounds.Outputs().Count == 0) return;
        using var device = Sounds.Find("");
        // Windows makes a volume for a program when it opens a sound, and that is this test itself.
        using var client = device.CreateAudioClient();
        client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.None, 1_000_000, 0, client.MixFormat, Guid.Empty);
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        Assert.Contains(me.ProcessName, desk.SoundPrograms());
        (int, bool) Now()
        {
            var all = device.AudioSessionManager.Sessions;
            var mine = Enumerable.Range(0, all.Count).Select(i => all[i]).First(s => s.GetProcessID == me.Id).SimpleAudioVolume;
            return ((int)Math.Round(mine.Volume * 100), mine.Mute);
        }
        desk.ChangeSound(me.ProcessName + ".exe", 30, Turn.Toggle);
        Assert.Equal((30, false), Now());
        desk.ChangeSound(me.ProcessName, null, Turn.Toggle);
        Assert.Equal((30, true), Now());
        desk.ChangeSound(me.ProcessName, null, Turn.Toggle);
        Assert.Equal((30, false), Now());
        desk.ChangeSound(me.ProcessName, null, Turn.Off);
        desk.ChangeSound(me.ProcessName, 100, Turn.Toggle);
        Assert.Equal((100, false), Now());
    }
}
