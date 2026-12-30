using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class PauseTests(Xunit.Abstractions.ITestOutputHelper log)
{
    static float[] Speech(int rate)
    {
        using var file = Core.Assets.Open("prompt_fi.wav");
        return SoundFiles.ToRate(new([Wav.Read(file, 16000)], 16000), rate).Channels[0];
    }

    [Theory]
    [InlineData(16000, 0.03)]
    [InlineData(48000, 0.03)]
    [InlineData(48000, 0.01)]
    public void Breaths_go_and_the_words_stay(int rate, double loud)
    {
        var chance = new Random(2);
        float[] speech = Speech(rate), gap = new float[rate * 8 / 10];
        // A breath: noise in the middle frequencies that swells and fades.
        double low = 0, lower = 0;
        int start = rate / 5, wide = rate * 4 / 10;
        for (int i = 0; i < wide; i++)
        {
            low += (chance.NextDouble() - 0.5 - low) * (1 - Math.Exp(-2 * Math.PI * 2500 / rate));
            lower += (low - lower) * (1 - Math.Exp(-2 * Math.PI * 500 / rate));
            gap[start + i] = (float)((low - lower) * Math.Sin(Math.PI * i / wide));
        }
        float top = gap.Max();
        for (int i = 0; i < gap.Length; i++) gap[i] *= (float)loud * 3 / top;
        float[] x = [.. speech, .. gap, .. speech, .. gap, .. speech];
        for (int i = 0; i < x.Length; i++) x[i] += (float)(chance.NextDouble() - 0.5) * 0.001f;
        var s = new SoundData([x, x], rate);
        var found = Pauses.Breaths(s, 0, x.Length);
        log.WriteLine(string.Join(", ", found.Select(f => $"{(double)f.From / rate:0.00}-{(double)f.To / rate:0.00} x{f.Gain:0.00}")) + $" speech {speech.Length / (double)rate:0.00} s");
        Assert.Equal(2, found.Count);
        var (y, count) = Pauses.QuietBreaths(s, 0, x.Length);
        Assert.Equal((2, x.Length, 2), (count, y.Length, y.Channels.Length));
        double Loud(float[] v, int from, int n) => Math.Sqrt(v.Skip(from).Take(n).Average(a => (double)a * a));
        int at = speech.Length + start + wide / 4;
        Assert.True(Loud(y.Channels[0], at, wide / 2) < Loud(x, at, wide / 2) / 4);
        foreach (int word in new[] { 0, speech.Length + gap.Length, 2 * (speech.Length + gap.Length) })
            Assert.Equal(x[word..(word + speech.Length)], y.Channels[0][word..(word + speech.Length)]);
        // Nothing is taken for a breath in words alone, in silence or in a tone.
        foreach (float[] none in new[] { [.. speech, .. speech], new float[rate], ClipMacroTests.Sine(300, 1), new float[100] })
            Assert.Equal(0, Pauses.QuietBreaths(new([none], rate), 0, none.Length).Count);
    }

    [Fact]
    public void Long_silence_is_shortened()
    {
        const int rate = 48000;
        float[] tone = ClipMacroTests.Sine(440, 1, 0.3);
        float[] Quiet(double seconds) => [.. Enumerable.Range(0, (int)(rate * seconds)).Select(i => i % 2 == 0 ? 0.002f : -0.002f)];
        float[] x = [.. Quiet(1), .. tone, .. Quiet(0.3), .. tone, .. Quiet(2), .. tone, .. Quiet(1)];
        var (y, cuts) = Pauses.Shorten(new([x, x], rate), 0, x.Length, -40, 0.5, 0.2);
        Assert.Equal(3, cuts.Count);
        Assert.Equal(3.9, y.Seconds, 0.03);
        // The tones are whole, and nothing jumps.
        Assert.Equal(3 * tone.Sum(v => (double)v * v), y.Channels[0].Where(v => Math.Abs(v) > 0.0021).Sum(v => (double)v * v), 5.0);
        Assert.True(y.Channels[0].Zip(y.Channels[0].Skip(1), (a, b) => Math.Abs(a - b)).Max() < 0.03);
        // Only a part, and a level that nothing is under.
        var (part, one) = Pauses.Shorten(new([x], rate), 3 * rate, 6 * rate, -40, 0.5, 0);
        Assert.Single(one);
        Assert.Equal(x[..(3 * rate)], part.Channels[0][..(3 * rate)]);
        Assert.Empty(Pauses.Shorten(new([x], rate), 0, x.Length, -70, 0.5, 0.2).Cuts);
        Assert.Throws<InvalidOperationException>(() => Pauses.Shorten(new([new float[rate]], rate), 0, rate, -40, 0.5, 0.2));
    }

    [Fact]
    public void Labels_move_with_the_sound()
    {
        SoundLabel spot = new(100, 100, "spot"), part = new(200, 300, "part");
        IReadOnlyList<SoundLabel> both = [spot, part];
        SoundLabel[] Moved(params Splice[] s) => [.. SoundLabels.Move(both, s)];
        Assert.Equal([spot, part], Moved());
        // Cut before, over, and inside.
        Assert.Equal([new(50, 50, "spot"), new(150, 250, "part")], Moved(new Splice(0, 50, 0)));
        Assert.Equal([new(100, 100, "spot"), new(200, 250, "part")], Moved(new Splice(220, 270, 0)));
        Assert.Equal([new(100, 100, "spot"), new(150, 200, "part")], Moved(new Splice(150, 250, 0)));
        Assert.Equal([new(100, 100, "spot"), new(200, 250, "part")], Moved(new Splice(250, 350, 0)));
        Assert.Equal([new(100, 100, "spot")], Moved(new Splice(150, 350, 0)));
        Assert.Equal([part with { From = 180, To = 280 }], Moved(new Splice(90, 110, 0)));
        // Added before, at the start, inside and at the end.
        Assert.Equal([new(110, 110, "spot"), new(210, 310, "part")], Moved(new Splice(0, 0, 10)));
        Assert.Equal([spot, new(210, 310, "part")], Moved(new Splice(200, 200, 10)));
        Assert.Equal([spot, new(200, 310, "part")], Moved(new Splice(250, 250, 10)));
        Assert.Equal([spot, part], Moved(new Splice(300, 300, 10)));
        // Stretched, only the selection kept, and several cuts.
        Assert.Equal([new(200, 200, "spot"), new(400, 600, "part")], Moved(new Splice(0, 1000, 2000, true)));
        Assert.Equal([new(20, 70, "part")], Moved(new Splice(0, 180, 0), new Splice(250, int.MaxValue, 0)));
        Assert.Equal([new(90, 90, "spot"), new(180, 280, "part")], Moved(new Splice(10, 20, 0), new Splice(150, 160, 0)));

        string folder = Directory.CreateTempSubdirectory().FullName, sound = Path.Combine(folder, "a.wav");
        SoundLabels.Save(sound, both, 1000);
        Assert.Equal("0.100000\t0.100000\tspot\n0.200000\t0.300000\tpart\n", File.ReadAllText(SoundLabels.FileOf(sound)));
        Assert.Equal(both, SoundLabels.Load(sound, 1000, 1000));
        Assert.Equal([new(200, 200, "spot"), new(400, 500, "part")], SoundLabels.Load(sound, 2000, 500));
        SoundLabels.Save(sound, [], 1000);
        Assert.False(File.Exists(SoundLabels.FileOf(sound)));
        File.WriteAllText(SoundLabels.FileOf(sound), "my own notes\nNaN\t1\tx\n");
        Assert.Empty(SoundLabels.Load(sound, 1000, 1000));
        SoundLabels.Save(sound, [], 1000);
        Assert.True(File.Exists(SoundLabels.FileOf(sound)));
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public async Task ClipMacro_has_labels_and_shortens_silence()
    {
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), audio: new FakeAudio());
        var w = new MainWindow(model) { Width = 1390, Height = 900 };
        w.Show();
        model.Start();
        OpenPart(w, "ClipMacro");
        var page = w.ClipMacro;
        async Task Ready() => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return !page.Busy; }, "the work");
        async Task Menu(string menu, string item)
        {
            page.GetVisualDescendants().OfType<Menu>().First().Items.OfType<MenuItem>().First(i => HeaderOf(i) == menu).Items.OfType<MenuItem>().First(i => HeaderOf(i) == item).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            await Ready();
        }
        async Task Write(string text)
        {
            var box = w.GetVisualDescendants().OfType<TextBox>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Label text");
            Assert.True(box.IsFocused);
            box.Text = text;
            w.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await Ready();
        }
        string file = Path.Combine(Directory.CreateTempSubdirectory().FullName, "Talk.wav");
        SoundFiles.Save(new([[.. ClipMacroTests.Sine(440, 1, 0.3), .. new float[96000], .. ClipMacroTests.Sine(300, 1, 0.5)]], 48000), file);
        await page.OpenSound(file);

        page.View.Select(24000, 24000);
        await Menu("Edit", "Add label…");
        await Write("First  word");
        page.View.Select(144000, 192000);
        w.KeyPress(Key.B, RawInputModifiers.Control, PhysicalKey.B, null);
        Dispatcher.UIThread.RunJobs();
        Shot(w, "141-clipmacro-label");
        await Write("Say this again, it was too loud");
        Assert.Equal([new(24000, 24000, "First word"), new(144000, 192000, "Say this again, it was too loud")], page.Labels);
        Assert.False(page.Saved);
        Shot(w, "142-clipmacro-labels");

        // The silence in the middle gets shorter, and the labels stay with their sounds.
        page.View.Select(0, 0);
        await Menu("Effect", "Remove silence…");
        Shot(w, "143-clipmacro-silence");
        Click(w, "Shorten");
        await Ready();
        Assert.Contains("1 silent part shortened, 1.8 s", page.Told);
        Assert.InRange(page.Sound!.Length, 105000, 106500);
        Assert.Equal((24000, page.Sound.Length), (page.Labels[0].From, page.Labels[1].To));
        await Menu("Effect", "Remove breaths");
        Assert.Contains("No breaths", page.Told);

        // They are saved beside the sound, and come back with it.
        Assert.True(await page.SaveTo(file));
        Assert.True(page.Saved);
        Assert.Contains(".labels.txt", page.Told);
        var kept = page.Labels;
        await page.OpenSound(file);
        Assert.Equal(kept, page.Labels);

        // One click selects the place, the second opens the label.
        var place = page.View.TranslatePoint(page.View.LabelPlaces().Last().Place.Center, w)!.Value;
        w.MouseDown(place, Avalonia.Input.MouseButton.Left);
        w.MouseUp(place, Avalonia.Input.MouseButton.Left);
        Assert.Equal((kept[1].From, kept[1].To), (page.View.From, page.View.To));
        w.MouseDown(place, Avalonia.Input.MouseButton.Right);
        w.MouseUp(place, Avalonia.Input.MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        await Write("Good");
        Assert.Equal("Good", page.Labels[1].Text);
        w.MouseDown(place, Avalonia.Input.MouseButton.Right);
        w.MouseUp(place, Avalonia.Input.MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        Click(w, "Delete label");
        await Ready();
        Assert.Equal([kept[0]], page.Labels);
        w.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, null);
        Assert.Equal(2, page.Labels.Count);
        w.Close();
    }
}
