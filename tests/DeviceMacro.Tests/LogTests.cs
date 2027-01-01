using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using Xunit;

namespace DeviceMacro.Tests;

public class LogTests
{
    [Fact]
    public void The_log_tells_a_repeated_line_once_and_keeps_the_last_full_one()
    {
        string old = Paths.LogFile + ".old", mark = Guid.NewGuid().ToString();
        Log.Once(mark);
        Log.Once(mark);
        Assert.Equal(1, File.ReadAllLines(Paths.LogFile).Count(l => l.EndsWith(mark)));

        File.AppendAllText(Paths.LogFile, new string('x', (int)Log.Full) + "\n");
        Log.Write("after");
        Assert.Contains(mark, File.ReadAllText(old));
        Assert.DoesNotContain(mark, File.ReadAllText(Paths.LogFile));
        File.Delete(old);
    }

    [Fact]
    public void Choices_leave_lines_out_but_never_faults()
    {
        string mark = Guid.NewGuid().ToString();
        try
        {
            Log.Use(new() { Macros = false, Devices = false });
            Log.Macro(mark + "macro");
            Log.Device(mark + "device");
            Log.Write(mark + "fault");
            Log.Use(new() { Macros = false });
            Log.Device(mark + "seen");
            Assert.Equal([mark + "fault", mark + "seen"], File.ReadAllLines(Paths.LogFile).Where(l => l.Contains(mark)).Select(l => l[20..]));
        }
        finally { Log.Use(new()); }
    }

    [Fact]
    public void A_smaller_size_keeps_the_newest_lines()
    {
        string old = Paths.LogFile + ".old";
        try
        {
            Log.Use(new() { Megabytes = 50 });
            File.WriteAllLines(Paths.LogFile, Enumerable.Range(0, 300_000).Select(i => $"line {i:000000}"));
            File.WriteAllText(old, "older");
            Log.Write("last");
            Assert.Equal("older", File.ReadAllText(old));
            Log.Use(new());
            Assert.InRange(Log.Size(), 900_000, 1_000_000);
            var kept = File.ReadAllLines(old);
            Assert.EndsWith("last", kept[^1]);
            Assert.Equal("line 299999", kept[^2]);
            Assert.Matches("^line [0-9]{6}$", kept[0]);
        }
        finally
        {
            Log.Use(new());
            File.Delete(old);
        }
    }

    [Fact]
    public void Settings_of_the_log_are_saved_and_older_settings_write_everything()
    {
        Assert.Equal(new LogSettings(), Config.Parse("{}").Log);
        Assert.Equal(new LogSettings(), Config.Parse("""{"Log":null}""").Log);
        Assert.Equal(new LogSettings { Devices = false }, Config.Parse("""{"Log":{"Devices":false}}""").Log);
        Assert.Equal(1, Config.Parse("""{"Log":{"Megabytes":-5}}""").Log.Megabytes);
        var c = Config.Fresh();
        c.Log = new() { Macros = false, Megabytes = 50 };
        Assert.Equal(c.Log, Config.Parse(c.ToJson()).Log);
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public void Log_is_set_in_the_settings_and_its_folder_opens()
    {
        File.Delete(Paths.Config);
        try
        {
            var input = new FakeInput();
            using var model = new AppModel(new FakeKeyboard(), input, null);
            var w = new MainWindow(model);
            w.Show();
            Click(w, "Settings");
            var tabs = w.GetVisualDescendants().OfType<TabControl>().Single(c => c.Items.OfType<TabItem>().Any(i => i.Header as string == "Log"));
            tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(i => i.Header as string == "Log");
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
            Shot(w, "260-log-settings");
            Click(w, "Open the log folder");
            Assert.Contains("open:" + Paths.Folder, input.Log);
            w.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Write when macros start and end").IsChecked = false;
            w.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Write details of devices").IsChecked = false;
            w.GetVisualDescendants().OfType<ComboBox>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Most space for the log").SelectedIndex = 1;
            Assert.Equal(new LogSettings { Macros = false, Devices = false, Megabytes = 10 }, model.Config.Log);
            Assert.Equal(5_000_000, Log.Full);
            Assert.True(model.Save());
            Assert.Equal(model.Config.Log, Config.Load(Paths.Config, out _).Log);
        }
        finally
        {
            Log.Use(new());
            File.Delete(Paths.Config);
        }
    }
}
