using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.Tests;

public class SizeSearchTests
{
    static readonly SKColor Blue = new(37, 99, 235), Grey = new(107, 114, 128);

    /// <summary>A button of 48 x 30 with a plus or a minus in a ring, drawn anew for each size as programs do.</summary>
    static void Button(SKCanvas c, float x, float y, float size, SKColor color, bool plus = true, SKColor? sign = null, SKColor? around = null)
    {
        c.Save();
        c.Translate(x, y);
        c.Scale(size);
        using var fill = new SKPaint { Color = color, IsAntialias = true };
        using var line = new SKPaint { Color = sign ?? SKColors.White, IsAntialias = true, IsStroke = true, StrokeWidth = 2 };
        using var ground = new SKPaint { Color = around ?? new SKColor(245, 245, 245) };
        c.DrawRect(-4, -4, 56, 38, ground);
        c.DrawRoundRect(0, 0, 48, 30, 6, 6, fill);
        c.DrawCircle(16, 15, 8, line);
        c.DrawLine(12, 15, 20, 15, line);
        if (plus) c.DrawLine(16, 11, 16, 19, line);
        c.DrawLine(30, 11, 42, 11, line);
        c.DrawLine(30, 19, 38, 19, line);
        c.Restore();
    }

    static Picture Draw(int width, int height, Action<SKCanvas> draw)
    {
        using var b = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var c = new SKCanvas(b);
        c.Clear(new SKColor(245, 245, 245));
        using var text = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        // Something like lines of text around it.
        for (int y = 8; y < height; y += 60)
            for (int x = 5; x < width; x += 7) c.DrawRect(x, y, 2 + x * y % 4, 7, text);
        draw(c);
        return new(width, height, b.Bytes);
    }

    static FakeDesktop Screen(Action<SKCanvas> draw)
    {
        var desk = new FakeDesktop();
        Draw(400, 300, draw).Pixels.CopyTo(desk.Screen.Pixels, 0);
        return desk;
    }

    static readonly Picture Wanted = Draw(60, 40, c => { c.Clear(new SKColor(245, 245, 245)); Button(c, 4, 4, 1, Blue); }).Cut(new(2, 2, 52, 34));

    static MacroStep Step(Picture? image = null) => new() { Kind = StepKind.FindImage, Image = (image ?? Wanted).ToText(), AnySize = true, TimeoutMs = 10 };

    static void Near(Area wanted, Area? found)
    {
        var f = Assert.NotNull(found);
        Assert.True(Math.Abs(f.X - wanted.X) <= 2 && Math.Abs(f.Y - wanted.Y) <= 2 && Math.Abs(f.Width - wanted.Width) <= 3 && Math.Abs(f.Height - wanted.Height) <= 3, $"{f} is not {wanted}");
    }

    [Theory]
    [InlineData(0.5f), InlineData(0.67f), InlineData(0.8f), InlineData(1.1f), InlineData(1.25f), InlineData(1.5f), InlineData(1.75f), InlineData(2f)]
    public void An_image_is_found_in_other_sizes(float size)
    {
        var desk = Screen(c =>
        {
            Button(c, 20, 30, size, Blue, false);
            Button(c, 150, 150, size, Blue);
            Button(c, 280, 30, size, Grey);
        });
        var step = Step();
        var found = desk.LookForImage(step).Found;
        Near(new((int)(150 - 2 * size), (int)(150 - 2 * size), (int)(52 * size), (int)(34 * size)), found?.Area);
        Assert.InRange(found!.Value.Size, size * 0.96, size * 1.04);

        // The place is counted on the whole screen, and the image can touch the edges of the area.
        (step.Area, step.Region) = (SearchArea.Region, [(int)(150 - 2 * size), (int)(150 - 2 * size), 150, 100]);
        Near(found.Value.Area, desk.FindImage(step));

        step.AnySize = null;
        Assert.Null(desk.FindImage(step));
        (step.AnySize, step.Area, step.X, step.Y) = (true, SearchArea.Place, 148, 148);
        Assert.Null(desk.FindImage(step));
    }

    [Fact]
    public void What_only_resembles_the_image_is_not_taken_for_it()
    {
        var desk = Screen(c =>
        {
            Button(c, 20, 20, 1.5f, Blue, false);
            Button(c, 150, 20, 1.5f, Grey);
            // A button that can't be pressed now.
            Button(c, 20, 150, 1.5f, new(190, 205, 240), true, new(220, 228, 245));
        });
        var (found, nearest) = desk.LookForImage(Step());
        Assert.Null(found);
        // The minus is nearest, and is found when less is enough.
        Near(new(17, 17, 78, 51), nearest?.Area);
        var less = Step();
        less.Alike = (int)(nearest!.Value.Alike * 100);
        Near(nearest.Value.Area, desk.FindImage(less));
        Assert.Null(Screen(_ => { }).FindImage(Step()));
    }

    [Fact]
    public void The_same_size_goes_first_and_of_many_the_topmost()
    {
        var desk = Screen(c => Button(c, 20, 20, 1.5f, Blue));
        for (int y = 0; y < Wanted.Height; y++) Wanted.Pixels.AsSpan(y * Wanted.Width * 4, Wanted.Width * 4).CopyTo(desk.Screen.Pixels.AsSpan(((198 + y) * 400 + 198) * 4));
        Assert.Equal(new Area(198, 198, 52, 34), desk.FindImage(Step()));
        Near(new(147, 77, 78, 51), Screen(c => { Button(c, 30, 200, 1.5f, Blue); Button(c, 150, 80, 1.5f, Blue); }).FindImage(Step()));
    }

    [Fact]
    public void See_through_parts_and_the_frame_count_in_other_sizes_too()
    {
        var desk = Screen(c =>
        {
            using var red = new SKPaint { Color = SKColors.DarkRed };
            c.DrawRect(140, 140, 120, 90, red);
            Button(c, 150, 150, 1.5f, Blue, around: SKColors.DarkRed);
        });
        // The corners around the button are see-through.
        var pixels = Wanted.Pixels.ToArray();
        for (int i = 0; i < pixels.Length; i += 4) pixels[i + 3] = (byte)(pixels[i] == 245 && pixels[i + 2] == 245 ? 0 : 255);
        Near(new(147, 147, 78, 51), desk.FindImage(Step(new Picture(52, 34, pixels, true))));
        var framed = Step();
        framed.Frame = [8, 6, 20, 22];
        Near(new(159, 156, 30, 33), desk.FindImage(framed));
    }

    [Fact]
    public void An_image_of_one_color_has_only_its_own_size()
    {
        var even = new Picture(20, 10, [.. Enumerable.Repeat<byte[]>([30, 30, 200, 255], 200).SelectMany(p => p)]);
        Assert.False(SizeSearch.HasShape(even));
        Assert.True(SizeSearch.HasShape(Wanted));
        var desk = new FakeDesktop();
        desk.Fill(new(50, 50, 15, 8), new(200, 30, 30));
        Assert.Equal((null, null), desk.LookForImage(Step(even)));
        desk.Fill(new(50, 50, 20, 10), new(200, 30, 30));
        Assert.Equal(new Area(50, 50, 20, 10), desk.FindImage(Step(even)));
    }

    [Fact]
    public async Task A_macro_goes_to_the_middle_of_a_bigger_image()
    {
        var input = new FakeInput();
        var failed = new List<string>();
        using var player = new MacroPlayer(input) { Desktop = Screen(c => Button(c, 150, 150, 2, Blue)) };
        player.Failed += (_, why) => failed.Add(why);
        var go = Step();
        go.MoveThere = true;
        var gone = new MacroStep { Kind = StepKind.WaitImage, Image = go.Image, AnySize = true, Not = true, TimeoutMs = 10 };
        player.Press("x", new Macro { Steps = [go, gone] });
        await Wait.Until(() => !player.IsRunning("x"), "the macro");
        var at = Assert.Single(input.Log)["move:".Length..].Split(',').Select(int.Parse).ToArray();
        Assert.InRange(at[0], 196, 200);
        Assert.InRange(at[1], 178, 182);
        Assert.Equal(["The image did not go away in time."], failed);
    }

    [AvaloniaFact]
    public async Task Other_sizes_are_chosen_in_the_window_of_the_step()
    {
        var desk = Screen(c => Button(c, 150, 150, 1.5f, Blue));
        using var model = UiTests.Model(new FakeInput(), desk, new FakeWatcher());
        foreach (string name in new[] { "Find an image", "Wait for an image", "IF image is found" })
        {
            var step = StepCatalog.Groups.SelectMany(g => g.Choices).First(c => c.Name == name).Make();
            (step.Image, step.Area) = (Wanted.ToText(), SearchArea.Screen);
            var d = new StepDialog(model, step, name);
            d.Show();
            Dispatcher.UIThread.RunJobs();
            bool Shows(string text) => d.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains(text) == true);
            async Task Test(string result)
            {
                d.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Test").RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Shows(result); }, result);
            }
            // Old macros and new steps look for one size until the person wants more.
            Assert.Null(d.Step.AnySize);
            await Test("Not found.");
            var any = d.GetVisualDescendants().OfType<CheckBox>().First(c => c.Content as string == "Find it in other sizes too");
            any.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(d.Step.AnySize);
            Assert.True(Shows("% alike. Smaller finds more"));
            Assert.Contains("in any size, 80 % alike", MacroText.Details(d.Step));
            await Test("150 % of its size");
            UiTests.Shot(d, "240-any-size-" + step.Kind);
            d.Close();
        }
        var place = new StepDialog(model, new() { Kind = StepKind.IfImage, Area = SearchArea.Place, Image = Wanted.ToText() }, "IF");
        place.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(place.GetVisualDescendants().OfType<CheckBox>(), c => c.Content as string == "Find it in other sizes too");
        place.Close();
    }
}
