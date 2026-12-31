using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class CompileTests
{
    static readonly Version Now = new(1, 2, 3);
    readonly string _folder = Directory.CreateTempSubdirectory().FullName;
    string At(string name) => Path.Combine(_folder, name);

    Config Macros()
    {
        File.WriteAllText(At("boom.wav"), "boom");
        File.WriteAllText(At("DeviceMacro.exe"), "the program");
        var c = Config.Fresh();
        c.Macros.Add(new() { Id = "m1", Name = "Main", Folder = Config.General, HotKey = new() { Keys = ["F7"] }, Steps = [new() { Kind = StepKind.Sound, Target = At("boom.wav") }, new() { Kind = StepKind.RunMacro, MacroId = "m2" }] });
        c.Macros.Add(new() { Id = "m2", Name = "Other", Folder = Config.General, Steps = [new() { Kind = StepKind.Text, Text = "hello" }] });
        c.Macros.Add(new() { Id = "m3", Name = "Private", Folder = Config.General, Steps = [new() { Kind = StepKind.Text, Text = "secret" }] });
        c.Recorder.Repeat = 2;
        return c;
    }

    [Fact]
    public void Program_has_the_macro_and_what_it_uses_and_nothing_else()
    {
        var c = Macros();
        c.SoundOutput = "My speakers";
        MacroExe.Prepare(At("Main.exe"), At("DeviceMacro.exe"), c, c.Macros[0], _folder, Now)();
        Assert.StartsWith("the program", File.ReadAllText(At("Main.exe")));
        Assert.Equal("the program", File.ReadAllText(At("DeviceMacro.exe")));
        Assert.Equal((true, false), (MacroExe.Has(At("Main.exe")), MacroExe.Has(At("DeviceMacro.exe"))));
        Assert.Equal(["DeviceMacro.exe", "Main.exe", "boom.wav"], Directory.GetFiles(_folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));

        File.Delete(At("boom.wav"));
        var read = MacroExe.Read(At("Main.exe"), At("out"), Now);
        Assert.Equal(("m1", 2, ""), (read.StartMacro, read.Recorder.Repeat, read.SoundOutput));
        Assert.Equal(["Main", "Other"], read.Macros.Select(m => m.Name));
        Assert.Null(read.Macros[0].HotKey);
        Assert.Equal("boom", File.ReadAllText(read.Macros[0].Steps[0].Target!));
        Assert.StartsWith(At("out"), read.Macros[0].Steps[0].Target);
        // The macro in the app is as it was.
        Assert.NotNull(c.Macros[0].HotKey);
        Assert.Throws<InvalidDataException>(() => MacroExe.Read(At("DeviceMacro.exe"), At("out"), Now));
    }

    [AvaloniaFact]
    public async Task Steps_that_need_a_device_are_told_before_anything_is_made()
    {
        File.Delete(Paths.Config);
        try
        {
            using var model = new AppModel(new FakeKeyboard(), new FakeInput());
            var c = Macros();
            model.Config.Macros.AddRange(c.Macros);
            Assert.Contains("finished", model.CompileProblem(c.Macros[0]));
            model.Program = At("DeviceMacro.exe");
            Assert.Null(model.CompileProblem(c.Macros[0]));
            Assert.Contains("no steps", model.CompileProblem(new() { Name = "Empty" }));
            c.Macros[1].Steps.Add(new() { Kind = StepKind.MouseDpi, Count = 800 });
            Assert.Contains(MacroText.Short(c.Macros[1].Steps[1]), model.CompileProblem(c.Macros[0]));
            await model.CompileMacro(At("Private.exe"), c.Macros[2]);
            Assert.True(MacroExe.Has(At("Private.exe")));
            Assert.Contains("Private.exe", model.Notice);
        }
        finally { File.Delete(Paths.Config); }
    }

    [AvaloniaFact]
    public async Task Compiled_macro_plays_with_the_recorders_settings_and_ends()
    {
        var input = new FakeInput();
        var sounds = new FakeSounds { Long = true };
        using var app = new CompiledMacro(Ready(Macros()), input, sounds, new FakeDesktop(), new FakeWatcher());
        int? code = null;
        var playing = app.Play(c => code = c);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return input.Log.Count(l => l == "text:hello") == 2; }, "two rounds");
        // The sounds go on after the last step.
        await Task.Delay(100);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(code);
        app.StopMacro(app.Running.Single());
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return code != null; }, "the end");
        await playing;
        Assert.Equal(0, code);
    }

    static Config Ready(Config c)
    {
        c.StartMacro = "m1";
        return c;
    }
}
