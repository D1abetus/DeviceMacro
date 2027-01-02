using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.App.Images;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>Goes through every step there is, with settings chosen at random.</summary>
public class SweepTests(Xunit.Abstractions.ITestOutputHelper output)
{
    static int Env(string name, int usual) => int.TryParse(Environment.GetEnvironmentVariable(name), out int v) ? v : usual;
    static string Json(MacroStep s)
    {
        var c = new Config();
        c.Macros.Add(new() { Id = "a", Name = "a", Steps = [s] });
        return c.ToJson();
    }
    static string Diff(string a, string b)
    {
        var (x, y) = (a.Split('\n'), b.Split('\n'));
        return "-" + string.Join("|", x.Except(y).Select(l => l.Trim())) + "  +" + string.Join("|", y.Except(x).Select(l => l.Trim()));
    }

    [AvaloniaFact]
    public async Task Every_step_keeps_its_settings_can_be_told_saved_and_played()
    {
        File.Delete(Paths.Config);
        var random = new Random(Env("SWEEP_SEED", 1));
        var desk = new FakeDesktop();
        desk.Open.Add("notepad");
        var input = new FakeInput();
        using var model = new AppModel(new FakeKeyboard(), input, launchpad: new FakeLaunchpad(), deck: new FakeDeck(), sounds: new FakeSounds(), audio: new FakeAudio(), speech: new FakeSpeech(), desktop: desk, watcher: new FakeWatcher());
        model.Config.Macros.Add(new() { Id = "small", Name = "Small", Steps = [new() { Kind = StepKind.KeyPress, Key = "KeyA" }, new() { Kind = StepKind.SetVariable, Variable = "count", Text = "1" }] });
        var faults = new SortedDictionary<string, string>();
        void Fault(string what, string why) => faults.TryAdd(what, why);
        foreach (var choice in StepCatalog.Groups.SelectMany(g => g.Choices).SelectMany(c => c.Ways.Select(w => w.Choice).Append(c)).DistinctBy(c => c.Name))
        for (int round = 0; round < Env("SWEEP_ROUNDS", 1); round++)
        {
            string did = "";
            MacroStep step = choice.Make();
            try
            {
                if (choice.HasSettings || step.IsCondition)
                {
                    var d = new StepDialog(model, step, choice.Name, ["help"], [new() { Kind = StepKind.Label, Label = "help" }], false, new(["Main", "Two"], "Main", "Branch 2"));
                    d.Show();
                    Dispatcher.UIThread.RunJobs();
                    for (int i = 0; i < 12; i++)
                    {
                        var all = d.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.IsEffectivelyEnabled && c is ComboBox or CheckBox or RadioButton or Avalonia.Controls.Primitives.ToggleButton or Slider or TextBox or Button { Content: string }).ToList();
                        if (all.Count == 0) break;
                        var c = all[random.Next(all.Count)];
                        switch (c)
                        {
                            case ComboBox { ItemCount: > 0 } box: box.SelectedIndex = random.Next(box.ItemCount); did += $"; combo {box.SelectedIndex} {box.SelectedItem}"; break;
                            case RadioButton r: r.IsChecked = true; did += $"; radio {r.Content}"; break;
                            case Avalonia.Controls.Primitives.ToggleButton t: t.IsChecked = t.IsChecked != true; did += $"; check {t.Content ?? t.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault()?.Text} {t.IsChecked}"; break;
                            case Slider s: s.Value = s.Minimum + (s.Maximum - s.Minimum) * random.NextDouble(); did += $"; slider {s.Value:0.#}"; break;
                            case TextBox { IsReadOnly: false } b: string text = new[] { "5", "count", "", "-3", "{count}", "count * 2", "hello", "100", "12:30" }[random.Next(9)]; b.Focus(); b.Text = text; did += $"; write {text}"; break;
                            case Button { Content: string and not ("Cancel" or "OK") } p: p.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); did += $"; press {p.Content}"; break;
                        }
                        Dispatcher.UIThread.RunJobs();
                        foreach (var o in d.OwnedWindows.ToList()) o.Close();
                    }
                    d.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Cancel").Focus();
                    Dispatcher.UIThread.RunJobs();
                    step = d.Step.Copy();
                    d.Close();
                    var again = new StepDialog(model, step, choice.Name, ["help"], [new() { Kind = StepKind.Label, Label = "help" }], false, new(["Main", "Two"], "Main", "Branch 2"));
                    again.Show();
                    Dispatcher.UIThread.RunJobs();
                    // A new variable that was not named is the first one the next time.
                    if (Json(again.Step) != Json(step) && !Json(step).Contains("ariable\": \"\"")) Fault($"{choice.Name}: opening again changes it", Diff(Json(step), Json(again.Step)) + did);
                    again.Close();
                }
                string json = Json(step);
                string file = Path.GetTempFileName();
                File.WriteAllText(file, json);
                var back = Config.Load(file, out var problem);
                if (problem != null || Json(back.Macros[0].Steps[0]) != json) Fault($"{choice.Name}: not the same after saving", problem ?? Diff(json, Json(back.Macros[0].Steps[0])) + did);
                File.Delete(file);
                if (string.IsNullOrWhiteSpace(MacroText.Describe(step))) Fault($"{choice.Name}: no text", did);
                MacroText.Details(step);
                // Played with a short time limit, so that nothing waits for ever.
                if (step.Kind is StepKind.Power) continue;
                var play = step.Copy();
                string? failed = null;
                using var player = new MacroPlayer(input) { Desktop = desk, Sounds = new FakeSounds(), Watcher = new FakeWatcher() };
                player.Failed += (_, why) => failed = why;
                player.Library = new Dictionary<string, Macro> { ["small"] = model.Config.Macros[0] };
                List<MacroStep> steps = [new() { Kind = StepKind.CreateVariable, Variable = "count", Text = "2" }, play];
                if (play.IsCondition) steps.Add(new() { Kind = StepKind.EndIf });
                if (play.Kind == StepKind.Repeat) { steps.Add(new() { Kind = StepKind.Wait, Ms = 1 }); steps.Add(new() { Kind = StepKind.EndRepeat }); }
                steps.Add(new() { Kind = StepKind.Label, Label = "help" });
                player.Press("x:1", new() { Id = "m", Name = "m", Steps = steps });
                player.Release("x:1");
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (player.Running.Any() && clock.ElapsedMilliseconds < 150) await Task.Delay(2);
                player.StopAll();
                clock.Restart();
                while (player.Running.Any() && clock.ElapsedMilliseconds < 3000) await Task.Delay(2);
                if (player.Running.Any()) Fault($"{choice.Name}: does not stop", did);
                if (failed != null && (failed.Contains("Object reference") || failed.Contains("Parameter '") || failed.Contains("Sequence") || failed.Contains("Index was") || failed.Contains("Exception"))) Fault($"{choice.Name}: fails badly", failed + did);
                else if (failed != null) output.WriteLine($"{choice.Name}: {failed}");
            }
            catch (Exception e) { Fault($"{choice.Name}: throws", e.ToString()[..Math.Min(900, e.ToString().Length)] + did); }
        }
        Assert.True(faults.Count == 0, string.Join("\n", faults.Select(f => $"{f.Key}\n     {f.Value}")));
    }
}
