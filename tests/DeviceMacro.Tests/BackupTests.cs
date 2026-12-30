using System.IO.Compression;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class BackupTests
{
    static readonly Version Now = new(1, 2, 3);
    readonly string _home = Directory.CreateTempSubdirectory().FullName, _other = Directory.CreateTempSubdirectory().FullName, _away = Directory.CreateTempSubdirectory().FullName;
    string Zip => Path.Combine(_away, "backup.zip");

    string Put(string folder, string name, string text)
    {
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, name);
        File.WriteAllText(file, text);
        return file;
    }

    Config Full(out string sound)
    {
        sound = Put(Path.Combine(_away, "music"), "boom.wav", "boom");
        Put(Path.Combine(_home, "sounds"), "a1.wav", "recording");
        Put(Path.Combine(_home, "sounds"), "unused.wav", "unused");
        Put(Path.Combine(_home, "key-images"), "b2.png", "picture");
        var c = Config.Fresh();
        c.Macros.Add(new() { Id = "m1", Name = "Boom", Folder = Config.General, Steps = [new() { Kind = StepKind.Sound, Target = sound }, new() { Kind = StepKind.RunMacro, MacroId = "m2" }] });
        c.Macros.Add(new() { Id = "m2", Name = "Hello", Folder = c.AddFolder("Games").Id, Steps = [new() { Kind = StepKind.Text, Text = "hello" }] });
        c.Macros.Add(new() { Id = "m3", Name = "Private", Folder = Config.General, Steps = [new() { Kind = StepKind.Text, Text = "secret" }] });
        c.Current.Name = "Mine";
        c.Current.Sound.Clips.Add(new() { Id = "c", Name = "Bell", File = "a1.wav" });
        c.Current.DeckPages[0].Keys["0,0"] = new() { Image = "b2.png" };
        return c;
    }

    [Fact]
    public void Backup_brings_everything_to_another_computer()
    {
        var c = Full(out string sound);
        Backup.Prepare(Zip, c, _home, Now)();
        File.Delete(sound);
        var b = Backup.Read(Zip, Now);
        Assert.False(b.Note.MacrosOnly);
        Assert.Equal(c.ToJson(), b.Config.ToJson());
        Backup.Unpack(b, _other);
        Assert.Equal("recording", File.ReadAllText(Path.Combine(_other, "sounds", "a1.wav")));
        Assert.Equal("picture", File.ReadAllText(Path.Combine(_other, "key-images", "b2.png")));
        Assert.False(File.Exists(Path.Combine(_other, "sounds", "unused.wav")));
        string here = b.Config.FindMacro("m1")!.Steps[0].Target!;
        Assert.StartsWith(Path.Combine(_other, "macro-sounds", "boom-"), here);
        Assert.Equal("boom", File.ReadAllText(here));
        Assert.Equal([Zip], Directory.GetFiles(_away));
    }

    [Fact]
    public void Backup_has_the_settings_of_every_part_and_device()
    {
        var c = Config.Fresh();
        (c.WheelFull, c.BatteryWarnAt) = (true, 35);
        c.BatteryWarningsOff.Add(DeviceIds.MxMaster4);
        c.DeviceOrder = [DeviceIds.G502X, DeviceIds.K95];
        c.MacroSort = MacroSort.NameBack;
        c.Macros.Add(new() { Id = "m1", Name = "Boom", Folder = Config.General, HotKey = new() { Keys = ["ControlLeft", "F7"], Repeats = true, RepeatDelayMs = 70 } });
        c.Current.Programs.Add(new() { Program = "game.exe" });
        c.Current.OtherPrograms = true;
        c.Current.WheelTuning = new() { Stiffness = 45, Play = 12 };
        c.Current.PedalPoints = new() { Clutch = 20, Throttle = 85 };
        c.Current.ButtonsOf(DeviceIds.G27)["Gear1"] = new() { Kind = ActionKind.Step, Step = new() { Kind = StepKind.Obs, Obs = ObsAction.Scene, Target = "Game" } };
        c.Current.ButtonsOf(DeviceIds.G27)["Clutch"] = new() { Kind = ActionKind.Axis, Axis = GamepadAxis.RightStickUp };
        c.Current.ButtonsOf(DeviceIds.StreamDeck)["0,0"] = new() { Kind = ActionKind.Counter, Tool = "t1" };
        c.DeckTallies["t1"] = new(4);
        c = Config.Parse(c.ToJson());
        Backup.Prepare(Zip, c, _home, Now)();
        var b = Backup.Read(Zip, Now).Config;
        Assert.Equal(c.ToJson(), b.ToJson());
        Assert.True(b.WheelFull);
        Assert.Equal((35, "F7", "game.exe", true), (b.BatteryWarnAt, b.FindMacro("m1")!.HotKey!.Keys[1], b.Current.Programs[0].Program, b.Current.OtherPrograms));
        Assert.Equal([DeviceIds.MxMaster4], b.BatteryWarningsOff);
        Assert.Equal([DeviceIds.G502X, DeviceIds.K95], b.DeviceOrder);
        Assert.Equal(MacroSort.NameBack, b.MacroSort);
        Assert.Equal(new WheelTuning { Stiffness = 45, Play = 12 }, b.Current.WheelTuning);
        Assert.Equal(new PedalPoints { Clutch = 20, Brake = 50, Throttle = 85 }, b.Current.PedalPoints);
        Assert.Equal("Game", b.Current.ButtonsOf(DeviceIds.G27)["Gear1"].Step!.Target);
        Assert.Equal(GamepadAxis.RightStickUp, b.SetupFor(DeviceIds.G27).Axes!["Clutch"]);
        Assert.Equal(4, b.DeckTallies["t1"].Value);
    }

    [Fact]
    public void Folder_for_clips_is_kept_only_where_it_exists()
    {
        foreach (var (folder, stays) in new[] { (_other, true), (Path.Combine(_other, "gone"), false) })
        {
            var c = Config.Fresh();
            c.ClipFolder = folder;
            Backup.Prepare(Zip, c, _home, Now)();
            var b = Backup.Read(Zip, Now);
            Backup.Unpack(b, _home);
            Assert.Equal(stays ? folder : null, b.Config.ClipFolder);
        }
    }

    [Fact]
    public void Imported_macro_leaves_out_a_shortcut_that_is_in_use()
    {
        Macro Keyed(string id, string key) => new() { Id = id, Name = id, Folder = Config.General, HotKey = new() { Keys = ["ControlLeft", key] } };
        var from = new Config { Macros = [Keyed("a", "F7"), Keyed("b", "F8"), Keyed("c", "F8")] };
        var here = Config.Fresh();
        here.Macros.Add(Keyed("mine", "F7"));
        bool Taken(List<string> keys) => ListenShortcut.Problem(here, keys, []).Length > 0;
        Assert.Equal(3, Backup.AddMacros(here, from, Taken));
        Assert.Null(here.FindMacro("a")!.HotKey);
        Assert.Equal(["ControlLeft", "F8"], here.FindMacro("b")!.HotKey!.Keys);
        Assert.Null(here.FindMacro("c")!.HotKey);
        // The same file again brings nothing, though the macros differ by the shortcut now.
        Assert.Equal(0, Backup.AddMacros(here, from, Taken));
    }

    [Fact]
    public void Sound_that_is_still_in_its_place_is_played_from_there()
    {
        Backup.Prepare(Zip, Full(out string sound), _home, Now)();
        var b = Backup.Read(Zip, Now);
        Backup.Unpack(b, _other);
        Assert.Equal(sound, b.Config.FindMacro("m1")!.Steps[0].Target);
    }

    [Fact]
    public void Exported_macros_come_with_those_they_run_and_nothing_else()
    {
        var c = Full(out _);
        Backup.Prepare(Zip, c, [c.FindMacro("m1")!], _home, Now)();
        using (var zip = ZipFile.OpenRead(Zip))
        {
            Assert.DoesNotContain(zip.Entries, e => e.FullName.StartsWith("sounds/") || e.FullName.StartsWith("key-images/"));
            using var r = new StreamReader(zip.GetEntry("settings.json")!.Open());
            string text = r.ReadToEnd();
            Assert.DoesNotContain("secret", text);
            Assert.DoesNotContain("Mine", text);
        }
        var b = Backup.Read(Zip, Now);
        Assert.True(b.Note.MacrosOnly);

        // Another macro already has one of the ids, and one of the names is taken.
        var friend = Config.Fresh();
        friend.Macros.Add(new() { Id = "m2", Name = "Boom", Folder = Config.General });
        Assert.Equal(2, Backup.AddMacros(friend, b.Config));
        var boom = friend.FindMacro("m1")!;
        var hello = friend.FindMacro(boom.Steps[1].MacroId)!;
        Assert.Equal(("Boom 2", "Hello"), (boom.Name, hello.Name));
        Assert.NotEqual("m2", hello.Id);
        Assert.Equal("Games", friend.Folders.Single(f => f.Id == hello.Folder).Name);

        // On the computer that they came from, they are there already.
        Assert.Equal(0, Backup.AddMacros(c, b.Config));
        Assert.Equal(3, c.Macros.Count);
    }

    [Fact]
    public void Other_newer_and_damaged_files_are_refused()
    {
        string Why() => Assert.Throws<InvalidDataException>(() => Backup.Read(Zip, Now)).Message;
        Backup.Prepare(Zip, Config.Fresh(), _home, new Version(1, 3, 0))();
        Assert.Contains("Update DeviceMacro first", Why());
        File.WriteAllText(Zip, "not a zip");
        Why();
        File.Delete(Zip);
        using (var zip = ZipFile.Open(Zip, ZipArchiveMode.Create)) zip.CreateEntry("holiday.jpg");
        Assert.Contains("not a backup", Why());
        File.Delete(Zip);
        using (var zip = ZipFile.Open(Zip, ZipArchiveMode.Create))
            foreach (string name in new[] { "backup.json", "settings.json" })
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write(name == "backup.json" ? """{"DeviceMacroBackup":1,"Version":"1.0.0"}""" : "{");
            }
        Assert.Contains("damaged", Why());
    }

    [Theory]
    [InlineData("../evil.wav")]
    [InlineData("..\\evil.wav")]
    [InlineData("C:evil.wav")]
    public void Backup_can_not_write_outside_its_folders(string name)
    {
        var c = Config.Fresh();
        c.Current.Sound.Clips.Add(new() { Id = "c", File = name });
        c.Macros.Add(new() { Id = "m", Steps = [new() { Kind = StepKind.Sound, Target = "gone.wav" }] });
        using (var zip = ZipFile.Open(Zip, ZipArchiveMode.Create))
            foreach (string folder in new[] { "sounds", "macro-sounds" }) zip.CreateEntry($"{folder}/{name}");
        Backup.Unpack(new(Zip, new() { Sounds = { ["gone.wav"] = name } }, c), _other);
        Assert.Empty(Directory.GetFileSystemEntries(_other));
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public async Task Backup_replaces_the_settings_after_a_yes_and_keeps_the_old_ones()
    {
        File.Delete(Paths.Config);
        string file = Path.Combine(Directory.CreateTempSubdirectory().FullName, "mine.zip");
        using (var model = new AppModel(new FakeKeyboard(), new FakeInput()))
        {
            var w = new MainWindow(model);
            w.Show();
            int restarts = 0;
            model.RestartNeeded += () => restarts++;
            model.Config.Macros.Add(new() { Id = "one", Name = "One" });
            model.RenameProfile("Before");
            Click(w, "Settings");
            var tabs = w.GetVisualDescendants().OfType<TabControl>().Single();
            tabs.SelectedIndex = tabs.Items.Count - 1;
            Shot(w, "100-backup");
            await model.SaveBackup(file);
            Assert.Contains("mine.zip", model.Notice);
            Shot(w, "101-backup-saved");

            model.Config.Macros.Add(new() { Id = "two", Name = "Two" });
            model.RenameProfile("After");
            var home = w.GetVisualDescendants().OfType<HomePage>().Single();
            async Task Answer(string button)
            {
                var asking = home.AskToRestore(file);
                await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Asked<RestoreWindow>(w) != null; }, "question");
                Shot(Asked<RestoreWindow>(w)!, "102-restore");
                Click(Asked<RestoreWindow>(w)!, button);
                await asking;
            }
            await Answer("Cancel");
            Assert.Equal(0, restarts);
            Assert.False(Directory.Exists(Paths.Backups));
            await Answer("Restore");
            Assert.Equal(1, restarts);
            // Closing must not save what was open over what was restored.
            model.Touch();
            w.Close();
        }
        using (var model = new AppModel(new FakeKeyboard(), new FakeInput()))
        {
            Assert.Equal("Before", model.Profile.Name);
            Assert.Equal(["One"], model.Config.Macros.Select(m => m.Name));
            string kept = Directory.GetFiles(Paths.Backups).Single();
            Assert.Equal("After", Backup.Read(kept, Updater.CurrentVersion).Config.Current.Name);
            model.SayRestored();
            Assert.Contains(kept, model.Notice);

            // The macros of a backup can also be added without replacing anything.
            await model.ImportMacros(kept);
            Assert.Equal(["One", "Two"], model.Config.Macros.Select(m => m.Name));
            Assert.Equal("Before", model.Profile.Name);
            Assert.Equal("1 macro was brought in. 1 was here already.", model.Notice);
            var w = new MainWindow(model);
            w.Show();
            OpenPart(w, "Macro Recorder");
            Shot(w, "103-macro-export");
            await model.ExportMacros(file, [model.Config.Macros[0]]);
            await w.GetVisualDescendants().OfType<HomePage>().Concat([new HomePage(model)]).First().AskToRestore(file);
            Assert.Contains("only macros", model.Notice);
            await model.ImportMacros(Paths.Config);
            Assert.Contains("nothing was changed", model.Notice);
            w.Close();
        }
        Directory.Delete(Paths.Backups, true);
        File.Delete(Paths.Config);
    }
}
