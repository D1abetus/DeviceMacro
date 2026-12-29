using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class ProfileSwitchTests
{
    static Config Three()
    {
        var c = Config.Fresh();
        c.Profiles = [new() { Name = "Desk" }, new() { Name = "Game", Programs = [new() { Program = @"C:\Games\Game.exe" }] }, new() { Name = "Mine", Programs = [new() { Program = "javaw", Title = "minecraft" }] }];
        return c;
    }

    /// <summary>Looks twice, as a program must stay in front for a moment, and changes the profile like the app does.</summary>
    static string See(ProfileSwitch s, Config c, string program, string title = "")
    {
        for (int i = 0; i < 2; i++)
            if (s.Look(c, new(program, title)) is { } p) c.Active = c.Profiles.IndexOf(p);
        return c.Current.Name;
    }

    [Fact]
    public void Programs_bring_their_profile_and_others_change_nothing()
    {
        var (c, s) = (Three(), new ProfileSwitch());
        Assert.Equal("Desk", See(s, c, "chrome"));
        Assert.Equal("Game", See(s, c, "GAME"));
        Assert.Equal("Game", See(s, c, "chrome"));
        Assert.Equal("Game", See(s, c, "javaw", "Another program"));
        Assert.Equal("Mine", See(s, c, "javaw", "Minecraft 1.21"));
        c.Profiles[0].OtherPrograms = true;
        Assert.Equal("Desk", See(s, c, "chrome"));
        c.Profiles[0].Programs.Add(new() { Program = "javaw" });
        Assert.Equal("Mine", See(s, c, "javaw", "Minecraft 1.21")); // the longer title is the closer one
        Assert.Equal("Desk", See(s, c, "javaw", "Another program"));
    }

    [Fact]
    public void Profile_chosen_by_hand_stays_until_another_program()
    {
        var (c, s) = (Three(), new ProfileSwitch());
        Assert.Equal("Game", See(s, c, "game"));
        c.Active = 0;
        Assert.Equal("Desk", See(s, c, "game"));
        Assert.Null(s.Look(c, null)); // DeviceMacro itself
        Assert.Equal("Desk", See(s, c, "game"));
        See(s, c, "chrome");
        Assert.Equal("Game", See(s, c, "game"));
        c.Active = 0;
        s.StartOver();
        Assert.Equal("Game", See(s, c, "game"));
    }

    [Fact]
    public void Window_that_flashes_by_changes_nothing()
    {
        var (c, s) = (Three(), new ProfileSwitch());
        See(s, c, "chrome");
        Assert.Null(s.Look(c, new("game", "")));
        Assert.Null(s.Look(c, new("chrome", "")));
        Assert.Null(s.Look(c, new("game", "")));
        Assert.NotNull(s.Look(c, new("game", "")));
    }

    [Fact]
    public void Programs_are_saved_and_stay_with_one_profile()
    {
        var c = Three();
        c.Profiles[1].OtherPrograms = true;
        c.Profiles[2].Programs.Add(new());
        var back = Config.Parse(c.ToJson());
        Assert.Equal(@"C:\Games\Game.exe", back.Profiles[1].Programs.Single().Program);
        Assert.Equal("minecraft", back.Profiles[2].Programs.Single().Title); // the empty one is gone
        Assert.True(back.Profiles[1].OtherPrograms);
        var copy = back.Profiles[1].Copy("Copy");
        Assert.Empty(copy.Programs);
        Assert.False(copy.OtherPrograms);
        // Settings of an earlier version, and damaged ones.
        Assert.True(Config.Fresh() is { SwitchProfiles: true, HasPrograms: false });
        Assert.Empty(Config.Parse("""{"Profiles":[{"Name":"A","Programs":[null,{"Program":null}]},{"Name":"B","Programs":null}]}""").Profiles.SelectMany(p => p.Programs));
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public void Profile_is_the_same_on_the_home_page_and_everywhere_else()
    {
        File.Delete(Paths.Config); // the test before may have left its settings
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), launchpad: new FakeLaunchpad(), sounds: new FakeSounds(), audio: new FakeAudio(), speech: new FakeSpeech());
        var w = new MainWindow(model);
        w.Show();
        Dispatcher.UIThread.RunJobs();
        ComboBox Chooser() => w.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible && ToolTip.GetTip(c) as string == "The profile of every device, SoundMacro and VoiceMacro");
        Click(w, "New");
        model.RenameProfile("Game");
        Assert.Equal((2, 1), (Chooser().ItemCount, Chooser().SelectedIndex));
        string[] parts = ["DeviceMacro", "SoundMacro", "VoiceMacro"];
        foreach (string part in parts)
        {
            OpenPart(w, part);
            Assert.Equal((2, 1), (Chooser().ItemCount, Chooser().SelectedIndex));
        }
        OpenPart(w, "Home");
        Shot(w, "35-home-profile");
        Chooser().SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, model.Config.Active);
        foreach (string part in parts)
        {
            OpenPart(w, part);
            Assert.Equal(0, Chooser().SelectedIndex);
        }
        Click(w, "New"); // one made in VoiceMacro is on the home page too
        OpenPart(w, "Home");
        Assert.Equal((3, 2), (Chooser().ItemCount, Chooser().SelectedIndex));
        (w.Width, w.Height) = (1090, 640);
        Shot(w, "36-home-profile-small");
        w.Close();
        File.Delete(Paths.Config);
    }

    [AvaloniaFact]
    public async Task Person_chooses_the_profile_of_each_program()
    {
        File.Delete(Paths.Config); // the test before may have left its settings
        var desk = new FakeDesktop { Program = new("game", "") };
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), desktop: desk);
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        model.AddProfile(false);
        model.RenameProfile("Game");
        model.Select(0);
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => model.Session.Status.Connected && Showing(w), "connect");
        (w.Width, w.Height) = (1090, 640);
        Shot(w, "30-profile-row-small");
        (w.Width, w.Height) = (1390, 900);
        // Nothing changes by itself before a program is added.
        await Task.Delay(700);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, model.Config.Active);

        Click(w, "Automatic");
        var d = Asked<ProgramsWindow>(w)!;
        Shot(d, "31-programs-empty");
        T[] All<T>() where T : Control => [.. d.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible)];
        Click(d, "Write the name");
        All<TextBox>()[0].Text = "game.exe";
        Dispatcher.UIThread.RunJobs();
        All<ComboBox>()[0].SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("game.exe", model.Config.Profiles[1].Programs.Single().Program);
        Assert.Empty(model.Config.Profiles[0].Programs);
        Click(d, "Write the name");
        All<TextBox>()[2].Text = "Game";
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(All<TextBlock>(), t => t.IsEffectivelyVisible && t.Text?.Contains("on the list twice") == true);
        Shot(d, "32-programs-twice");
        All<TextBox>()[2].Text = "chrome";
        All<TextBox>()[3].Text = "YouTube";
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(All<TextBlock>(), t => t.IsEffectivelyVisible && t.Text?.Contains("on the list twice") == true);
        Shot(d, "33-programs");
        Click(d, "✕", last: true);
        Assert.Empty(model.Config.Profiles[0].Programs);
        All<ComboBox>()[^1].SelectedIndex = 1; // in all other programs
        Dispatcher.UIThread.RunJobs();
        Assert.True(model.Config.Profiles[0].OtherPrograms);

        // It waits for the window to close.
        await Task.Delay(700);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, model.Config.Active);
        Click(d, "Close");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Config.Active == 1; }, "the profile of the game");
        Shot(w, "34-profile-changed");
        using (model.KeepProfile())
        {
            desk.Program = new("notepad", "");
            await Task.Delay(700);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, model.Config.Active);
        }
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Config.Active == 0; }, "the profile of other programs");
        model.Config.SwitchProfiles = false;
        model.ProgramsChanged();
        desk.Program = new("game", "");
        await Task.Delay(700);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, model.Config.Active);
        w.Close();
    }
}
