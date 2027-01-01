using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public partial class UiTests
{
    static (AppModel Model, FakeInput Input, string Game) WithGameProfile()
    {
        File.Delete(Paths.Config);
        var input = new FakeInput();
        var model = new AppModel(new FakeKeyboard(), input);
        model.Config.Profiles.Add(new() { Name = "Game" });
        return (model, input, Config.IdOf(model.Config.Profiles[1]));
    }

    static MacroStep ToProfile(string? part, string? profile) => new() { Kind = StepKind.ChangeProfile, Part = part, Profile = profile };
    static MacroStep IfProfile(string? part, string? profile, bool not = false) => new() { Kind = StepKind.IfProfile, Part = part, Profile = profile, Not = not ? true : null };
    static MacroStep Types(string text) => new() { Kind = StepKind.Text, Text = text };
    static readonly MacroStep EndsIf = new() { Kind = StepKind.EndIf };

    static async Task PlayToEnd(AppModel model, params MacroStep[] steps)
    {
        model.Test(new Macro { Name = "Profiles", Steps = [.. steps] });
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Running.Count == 0; }, "the end of the macro");
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task Macros_change_profiles_and_look_which_one_is_active()
    {
        var (model, input, game) = WithGameProfile();
        using var _ = model;
        // One part only, and the very next step already sees it.
        await PlayToEnd(model, IfProfile(DeviceIds.K95, game), Types("early"), EndsIf, ToProfile(DeviceIds.K95, game),
            IfProfile(DeviceIds.K95, game), Types("keyboard"), EndsIf, IfProfile(DeviceIds.Sound, game, not: true), Types("not sound"), EndsIf, IfProfile(null, game), Types("all"), EndsIf);
        Assert.Equal(["text:keyboard", "text:not sound"], input.Log);
        Assert.Equal(("Game", "Default", "Default"), (model.ProfileOf(DeviceIds.K95).Name, model.ProfileOf(DeviceIds.Sound).Name, model.ProfileOf(DeviceIds.Voice).Name));
        input.Log.Clear();
        await PlayToEnd(model, ToProfile(null, game), IfProfile(null, game), Types("all"), EndsIf);
        Assert.Equal(["text:all"], input.Log);
        Assert.Equal((1, 0), (model.Config.Active, model.Config.ActiveIn.Count));
    }

    [AvaloniaFact]
    public async Task A_deleted_profile_stops_the_macro_and_a_renamed_one_is_found()
    {
        var (model, input, game) = WithGameProfile();
        using var _ = model;
        model.RenameProfile(model.Config.Profiles[1], "Racing");
        Assert.Equal("Change all to the profile \"Racing\"", MacroText.Describe(ToProfile(null, game)));
        Assert.Equal("IF the profile \"Racing\" is not active on SoundMacro", MacroText.Describe(IfProfile(DeviceIds.Sound, game, true)));
        Assert.Equal("Change the profile of VoiceMacro to \"Racing\"", MacroText.Describe(ToProfile(DeviceIds.Voice, game)));
        // The id is saved, and a copy is another profile.
        Assert.Equal("Racing", Config.Parse(model.Config.ToJson()).FindProfile(game)?.Name);
        Assert.Null(model.Config.Profiles[1].Copy("Copy").Id);
        model.DeleteProfile(model.Config.Profiles[1]);
        await PlayToEnd(model, ToProfile(null, game), Types("after"));
        Assert.Empty(input.Log);
        Assert.Contains("has been deleted", model.Notice);
        Assert.Contains("(deleted)", MacroText.Describe(ToProfile(null, game)));
    }

    [AvaloniaFact]
    public async Task Macros_look_whether_a_device_is_connected()
    {
        File.Delete(Paths.Config);
        var input = new FakeInput();
        using var model = new AppModel(new FakeKeyboard(), input, launchpad: new FakeLaunchpad { Present = false });
        static MacroStep If(string device, bool not = false) => new() { Kind = StepKind.IfDevice, Part = device, Not = not ? true : null };
        model.Start();
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Session.Status.Connected; }, "connect");
        await PlayToEnd(model, If(DeviceIds.K95), Types("keyboard"), EndsIf, If(DeviceIds.Launchpad), Types("pads"), EndsIf, If(DeviceIds.Launchpad, true), Types("no pads"), EndsIf);
        Assert.Equal(["text:keyboard", "text:no pads"], input.Log);
        model.SetOff(model.Session, true);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return !model.IsConnected(DeviceIds.K95); }, "disabled");
        Assert.EndsWith(" is not connected", MacroText.Describe(If(DeviceIds.K95, true)));
        await PlayToEnd(model, If(""), Types("after"), EndsIf);
        Assert.Contains("No device is chosen", model.Notice);
        File.Delete(Paths.Config);
    }

    [Fact]
    public void Profile_steps_do_not_fit_in_a_program_of_their_own()
    {
        var c = Config.Fresh();
        var until = new MacroStep { Kind = StepKind.Repeat, If = IfProfile(null, "x") };
        Assert.Equal(3, MacroExe.Unfit(c, new() { Steps = [ToProfile(null, "x"), IfProfile(null, "x"), Types("a"), EndsIf, until] }).Count);
    }

    [AvaloniaFact]
    public async Task Device_menu_has_the_profile_step()
    {
        var (model, _, game) = WithGameProfile();
        using var m = model;
        model.Start();
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Session.Status.Connected; }, "connect");
        model.TitleOf = id => id == DeviceIds.K95 ? "K95 RGB Platinum" : id; // the main window does this
        var macro = new Macro { Id = "p", Name = "Profiles" };
        model.Config.Macros.Add(macro);
        var w = new Window { Width = 1390, Height = 900, Content = new MacroEditor(model, macro) };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        ComboBox[] Lists(StepDialog d) => [.. d.GetVisualDescendants().OfType<ComboBox>()];
        AddStep(w, "Devices", "Device profile", d =>
        {
            Assert.Equal(DeviceIds.K95, d.Step.Part);
            Lists(d)[1].SelectedItem = "Game";
            Shot(d, "260-change-profile");
        });
        AddStep(w, "Devices", "Device profile", d =>
        {
            Click(d, "Change all to profile");
            Dispatcher.UIThread.RunJobs();
            Assert.Single(Lists(d)).SelectedItem = "Game";
            Shot(d, "261-change-all");
        });
        AddStep(w, "Devices", "Device profile", d =>
        {
            Click(d, "Is profile active");
            Dispatcher.UIThread.RunJobs();
            Lists(d)[0].SelectedItem = "Everything";
            Click(d, "Test");
            Assert.Contains(d.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "The profile is active.");
            Shot(d, "262-is-active");
        });
        AddStep(w, "Devices", "IF device is connected", d =>
        {
            Assert.Equal(DeviceIds.K95, d.Step.Part);
            Click(d, "Test");
            Assert.Contains(d.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "The device is connected.");
            Shot(d, "264-is-connected");
        });
        var steps = model.Config.FindMacro("p")!.Steps;
        Assert.Equal([StepKind.ChangeProfile, StepKind.ChangeProfile, StepKind.IfProfile, StepKind.IfDevice, StepKind.EndIf, StepKind.EndIf], steps.Select(s => s.Kind));
        Assert.Equal([(DeviceIds.K95, game), (null, game), (null, Config.IdOf(model.Config.Profiles[0]))], steps.Take(3).Select(s => (s.Part, s.Profile!)));
        Shot(w, "263-device-menu");
        // In the macro an IF stays an IF, and a change does not become one.
        string[] Choices(MacroStep s)
        {
            var d = new StepDialog(model, s, "Device", []);
            d.Show();
            Dispatcher.UIThread.RunJobs();
            string[] names = [.. d.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string).OfType<string>().Where(n => n.Contains("profile"))];
            d.Close();
            return names;
        }
        Assert.Equal(["Change profile", "Change all to profile"], Choices(steps[0]));
        Assert.Empty(Choices(steps[2]));
        w.Close();
        File.Delete(Paths.Config);
    }
}
