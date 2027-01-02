using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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
            if (s.Look(c, new(program, title)) is { } change) c.Use(change);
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
    public void A_program_can_change_only_some_devices()
    {
        var (c, s) = (Three(), new ProfileSwitch());
        string Now() => string.Join(" ", new[] { DeviceIds.K95, DeviceIds.G502X, DeviceIds.Voice }.Select(p => c.CurrentOf(p).Name).Prepend(c.Current.Name));
        c.Profiles[1].Programs[0].Parts = [DeviceIds.K95];
        c.Profiles[1].ButtonsOf(DeviceIds.K95)["G1"] = new() { Kind = ActionKind.Disabled };
        See(s, c, "game");
        Assert.Equal("Desk Game Desk Desk", Now());
        Assert.True(c.SetupFor(DeviceIds.K95).Buttons.ContainsKey("G1"));
        c = Config.Parse(c.ToJson()); // also after a restart
        Assert.Equal("Desk Game Desk Desk", Now());
        // Another line of the same program for another device, and one for the rest.
        c.Profiles[2].Programs.Add(new() { Program = "game", Parts = [DeviceIds.G502X, DeviceIds.K95], Title = "level" });
        See(s, c, "chrome");
        See(s, c, "game", "Level 1");
        Assert.Equal("Desk Mine Mine Desk", Now());
        c.Profiles[0].Programs.Add(new() { Program = "game" });
        c.Use(c.Profiles[2]);
        Assert.Equal("Mine Mine Mine Mine", Now());
        See(s, c, "chrome");
        See(s, c, "game", "Menu");
        Assert.Equal("Desk Desk Desk Desk", Now()); // the first line for the keyboard is the one for everything
        // All other programs, for the keyboard only.
        (c.Profiles[2].OtherPrograms, c.OtherProgramsParts) = (true, [DeviceIds.K95]);
        See(s, c, "chrome");
        Assert.Equal("Desk Mine Desk Desk", Now());
        c.Remove(c.Profiles[1]);
        Assert.Equal("Desk Mine Desk Desk", Now());
        c.Remove(c.Profiles[0]);
        Assert.Equal("Mine Mine Mine Mine", Now());
        Assert.Empty(c.ActiveIn);
    }

    [Fact]
    public void Each_device_and_part_keeps_its_own_profile()
    {
        var (c, s) = (Three(), new ProfileSwitch());
        string Now() => string.Join(" ", new[] { DeviceIds.K95, DeviceIds.G502X, DeviceIds.Sound, DeviceIds.Voice }.Select(p => c.CurrentOf(p).Name));
        Assert.True(c.UseIn(DeviceIds.Voice, c.Profiles[1]));
        Assert.False(c.UseIn(DeviceIds.Voice, c.Profiles[1]));
        Assert.Equal("Desk Desk Desk Game", Now());
        c.UseIn(DeviceIds.K95, c.Profiles[2]);
        Assert.Equal("Mine Desk Desk Game", Now());
        c = Config.Parse(c.ToJson());
        Assert.Equal("Mine Desk Desk Game", Now());
        c.UseIn(DeviceIds.G502X, c.Profiles[1]);
        Assert.Equal("Mine Game Desk Game", Now());
        c.UseIn(DeviceIds.G502X, c.Profiles[0]);
        c.UseIn(DeviceIds.K95, c.Profiles[1]);
        c.UseIn(DeviceIds.K95, c.Profiles[0]);
        Assert.Equal("Desk Desk Desk Game", Now());
        // A device that a program changed stays so when another device changes.
        c.Profiles[2].Programs[0].Parts = [DeviceIds.K95];
        See(s, c, "javaw", "minecraft");
        Assert.Equal("Mine Desk Desk Game", Now());
        c.UseIn(DeviceIds.G502X, c.Profiles[1]);
        Assert.Equal("Mine Game Desk Game", Now());
        c.Use(c.Profiles[2]);
        Assert.Equal("Mine Mine Mine Mine", Now());
        Assert.Empty(c.ActiveIn);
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
    /// <summary>The cards on the home page that have a profile, with its name.</summary>
    static string[] Cards(Window w)
    {
        Dispatcher.UIThread.RunJobs();
        return [.. w.GetVisualDescendants().OfType<HomeCard>().Select(c => (Name: Avalonia.Automation.AutomationProperties.GetName(c)![5..], Profile: c.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text?.StartsWith("Profile: ") == true)?.Text![9..]))
            .Where(c => c.Profile != null).Select(c => $"{c.Name}: {c.Profile}")];
    }

    [AvaloniaFact]
    public async Task Home_page_changes_every_profile_and_a_part_only_its_own()
    {
        File.Delete(Paths.Config); // the test before may have left its settings
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), launchpad: new FakeLaunchpad(), sounds: new FakeSounds(), audio: new FakeAudio(), speech: new FakeSpeech());
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Session.Status.Connected && model.Launchpad!.Status.Connected; }, "connect");
        Dispatcher.UIThread.RunJobs();
        // The page hears of a device a moment after its status has changed.
        Task Listed(params string[] lines) => Wait.Until(() => Cards(w).SequenceEqual(lines), string.Join(", ", lines));
        // Also while all have the same one.
        await Listed("K95 RGB Platinum: Default", "Launchpad: Default", "MacroPad: Default", "SoundMacro: Default", "VoiceMacro: Default");
        ComboBox Chooser() => w.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible && (ToolTip.GetTip(c) as string)?.StartsWith("Changes the profile ") == true);
        More(w, "profile", "New");
        model.RenameProfile("Game");
        Assert.Equal((2, 1), (Chooser().ItemCount, Chooser().SelectedIndex));
        string[] parts = ["DeviceMacro", "MacroPad", "SoundMacro", "VoiceMacro"];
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
        More(w, "profile", "New"); // one made in VoiceMacro is in every list, and in use only there
        void Shows(string part, int index)
        {
            OpenPart(w, part);
            Assert.Equal((3, index), (Chooser().ItemCount, Chooser().SelectedIndex));
        }
        Shows("DeviceMacro", 0);
        // The tab that opened first is of the device that connected first.
        void Tab(string device) => Press(w.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b) == device));
        Tab("K95 RGB Platinum");
        Chooser().SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Tab("Launchpad");
        Assert.Equal(0, Chooser().SelectedIndex);
        Tab("K95 RGB Platinum");
        Shot(w, "35-device-own-profile");
        Shows("SoundMacro", 0);
        Shows("VoiceMacro", 2);
        Shot(w, "35-voice-own-profile");
        Shows("DeviceMacro", 1);
        Shows("Home", -1);
        await Listed("K95 RGB Platinum: Game", "Launchpad: Default", "MacroPad: Default", "SoundMacro: Default", "VoiceMacro: New profile");
        Shot(w, "35-home-own-profiles");
        // With several in use there is no one to rename or delete.
        Assert.Equal(["New", "Automatic"], Lines(w, "profile").Where(i => i.IsEnabled).Select(i => i.Header as string));
        Shot(w, "35-home-profile-menu");
        w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();
        // Deleting asks first, because the profile goes from every part.
        OpenPart(w, "VoiceMacro");
        More(w, "profile", "Delete");
        Assert.Equal(3, model.Config.Profiles.Count);
        Shot(w, "35-delete-profile");
        w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();
        OpenPart(w, "Home");
        Chooser().SelectedIndex = 2;
        Dispatcher.UIThread.RunJobs();
        foreach (string part in parts) Shows(part, 2);
        Shows("Home", 2);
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
        model.AddProfile();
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

        More(w, "profile", "Automatic");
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
        // The second line for some devices only.
        Press(All<Button>().Last(b => (b.Content as TextBlock)?.Text == "Everything"));
        CheckBox Tick(string name) => d.GetVisualDescendants().OfType<CheckBox>().First(c => c.Content as string == name || (c.Content as TextBlock)?.Text == name);
        Tick("Everything").IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(All<TextBlock>(), t => t.Text?.Contains("changes nothing yet") == true);
        Tick("K95 RGB Platinum").IsChecked = true;
        Tick("SoundMacro").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal([DeviceIds.K95, DeviceIds.Sound], model.Config.Profiles[0].Programs.Single().Parts!);
        Shot(d, "33-programs-parts");
        d.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();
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
        // Only for the keyboard: its page has the game's profile, and the home page tells about it.
        model.Config.Profiles[1].Programs.Single().Parts = [DeviceIds.K95];
        model.ProgramsChanged();
        desk.Program = new("game", "");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.ProfileOf(DeviceIds.K95).Name == "Game"; }, "the profile of the keyboard");
        Assert.Equal(0, model.Config.Active);
        ComboBox Shown() => w.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible);
        Assert.Equal(1, Shown().SelectedIndex);
        OpenPart(w, "Home");
        Assert.Equal(-1, Shown().SelectedIndex);
        Assert.Equal(["K95 RGB Platinum: Game", "MacroPad: Default"], Cards(w));
        Shot(w, "37-home-several");
        Shown().SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(model.Config.ActiveIn);
        Assert.Equal("Default", model.ProfileOf(DeviceIds.K95).Name);
        desk.Program = new("notepad", "");
        await Task.Delay(700);
        model.Config.SwitchProfiles = false;
        model.ProgramsChanged();
        desk.Program = new("game", "");
        await Task.Delay(700);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, model.Config.Active);
        w.Close();
    }
}
