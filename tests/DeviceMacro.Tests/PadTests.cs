using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using SkiaSharp;
using MouseButton = Avalonia.Input.MouseButton;

namespace DeviceMacro.Tests;

public class PadTests
{
    [AvaloniaFact]
    public void The_logo_goes_with_the_others()
    {
        var all = new StackPanel { Spacing = 24, Margin = new Thickness(28) };
        PartIcon[] Icons() => [new DevicesIcon(), new RecorderIcon(), new PadIcon(), new SoundIcon(), new VoiceIcon(), new ClipIcon(), new ImageIcon(), new VideoIcon()];
        all.Children.Add(new Viewbox { Width = 264, Height = 216, Child = new PadIcon(), HorizontalAlignment = HorizontalAlignment.Center });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 22, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var i in Icons()) row.Children.Add(new Viewbox { Width = 88, Height = 72, Child = i });
        all.Children.Add(row);
        var w = new Window { Width = 940, Height = 400, Background = new SolidColorBrush(Color.Parse("#1D2024")), Content = all };
        w.Show();
        UiTests.Shot(w, "macropad-logo");
        w.Close();
    }

    static Macro Typing(string id, string key, int wait = 0) => new() { Id = id, Name = $"Macro {id}", Steps = [new() { Kind = StepKind.KeyPress, Key = key }, .. wait > 0 ? [new MacroStep { Kind = StepKind.Wait, Ms = wait }] : Array.Empty<MacroStep>()] };
    static ButtonAction Plays(string id) => new() { Kind = ActionKind.Macro, MacroId = id };

    [Fact]
    public void Pads_are_saved_and_damaged_ones_repaired()
    {
        var c = Config.Fresh();
        c.Macros.Add(Typing("m", "KeyA"));
        var pad = c.Current.AddFloatingPad(3, 2);
        var one = c.Current.AddFloatingPad(1, 1);
        Assert.Equal(("Grid 1", "Button 1", 6), (pad.Name, one.Name, pad.Places.Count()));
        c.Current.SetFloatLook(new(pad.Id, "2,1"), new() { Label = "Hei", Color = "#FF0000", Image = "a.png", Clear = 40 });
        c.Current.ButtonsOf(DeviceIds.MacroPad)[$"{pad.Id}/2,1"] = Plays("m");
        var back = Config.Parse(c.ToJson());
        Assert.Equal(c.Current.SaveFloatingPads(), back.Current.SaveFloatingPads());
        Assert.Contains(back.Folders, f => f.Name == "MacroPad");
        Assert.NotNull(back.SetupFor(DeviceIds.MacroPad).Buttons[$"{pad.Id}/2,1"]);
        // The text of a key with a picture is only what the person wrote.
        Assert.Equal(new DeckFace("Hei", "#FF0000", "a.png"), back.Current.FloatFaceOf(new(pad.Id, "2,1"), _ => "what it does"));
        back.Current.SetFloatLook(new(pad.Id, "2,1"), null);
        Assert.Equal("what it does", back.Current.FloatFaceOf(new(pad.Id, "2,1"), _ => "what it does").Text);

        var bad = Config.Parse("""{"Profiles":[{"FloatingPads":[null,{"Id":""},{"Id":"a","Columns":99,"Rows":0,"Size":1,"Gap":-5,"Plate":"x","PlateClear":300,"X":5,"Keys":{"0,0":{"Color":"?","Clear":100},"77,1":{},"1,0":null}}]}]}""").Current.FloatingPads.Single();
        Assert.Equal((16, 1, FloatingPad.LeastSize, 0, FloatingPad.FirstPlate, 100, null), (bad.Columns, bad.Rows, bad.Size, bad.Gap, bad.Plate, bad.PlateClear, bad.X));
        Assert.Equal(new FloatLook { Clear = FloatLook.MostClear }, bad.Keys.Single().Value);
    }

    [Fact]
    public void Keys_are_taken_out_swapped_deleted_and_brought_back()
    {
        var p = new Profile();
        var pad = p.AddFloatingPad(2, 2);
        var buttons = p.ButtonsOf(DeviceIds.MacroPad);
        buttons[$"{pad.Id}/0,0"] = Plays("a");
        buttons[$"{pad.Id}/1,1"] = Plays("b");
        p.SetFloatLook(new(pad.Id, "1,1"), new() { Color = "#00FF00" });
        p.SwapFloatKeys(new(pad.Id, "0,0"), new(pad.Id, "1,1"));
        Assert.Equal(("b", "a", "#00FF00"), (buttons[$"{pad.Id}/0,0"].MacroId, buttons[$"{pad.Id}/1,1"].MacroId, pad.Keys["0,0"].Color));
        (pad.X, pad.Y) = (10, 20);
        string saved = p.SaveFloatingPads();
        var one = p.TakeOutFloatKey(new(pad.Id, "0,0"));
        Assert.Equal(("b", "#00FF00", false), (buttons[$"{one.Id}/0,0"].MacroId, one.Keys["0,0"].Color, buttons.ContainsKey($"{pad.Id}/0,0")));
        (pad.X, pad.Y) = (30, 40);
        p.DeleteFloatingPad(one);
        Assert.Equal([$"{pad.Id}/1,1"], buttons.Keys);
        p.RestoreFloatingPads(saved);
        Assert.Equal((2, 30, 40), (p.ButtonsOf(DeviceIds.MacroPad).Count, p.FloatingPads.Single().X, p.FloatingPads.Single().Y));
    }

    [Fact]
    public void Pictures_go_to_a_backup()
    {
        string home = Directory.CreateTempSubdirectory().FullName, file = Path.Combine(home, "b.zip");
        Directory.CreateDirectory(Path.Combine(home, Backup.Images));
        File.WriteAllText(Path.Combine(home, Backup.Images, "a.png"), "x");
        var c = Config.Fresh();
        c.Current.SetFloatLook(new(c.Current.AddFloatingPad(1, 1).Id, "0,0"), new() { Image = "a.png" });
        Backup.Prepare(file, c, home, new(1, 0))();
        using var zip = System.IO.Compression.ZipFile.OpenRead(file);
        Assert.NotNull(zip.GetEntry($"{Backup.Images}/a.png"));
    }

    [AvaloniaFact]
    public async Task Pads_on_the_screen_press_move_and_ask()
    {
        File.Delete(Paths.Config);
        var input = new FakeInput();
        using var model = new AppModel(new FakeKeyboard(), input);
        model.Config.Macros.AddRange([Typing("a", "KeyA"), new() { Id = "h", Name = "Held", Repeat = RepeatMode.WhileHeld, RepeatDelayMs = 10, Steps = [new() { Kind = StepKind.KeyPress, Key = "KeyB" }] }]);
        var profile = model.Config.Current;
        var pad = profile.AddFloatingPad(2, 1);
        profile.ButtonsOf(DeviceIds.MacroPad)[$"{pad.Id}/0,0"] = Plays("a");
        profile.ButtonsOf(DeviceIds.MacroPad)[$"{pad.Id}/1,0"] = Plays("h");
        DeckPlace? asked = null;
        model.Pads.Asked += p => asked = p;
        model.Pads.Watch();
        var w = model.Pads.Open[pad.Id];
        Assert.True(w is { IsVisible: true, Topmost: true, ShowActivated: false, ShowInTaskbar: false });
        int Presses(string key) => input.Log.Count(l => l == $"+{key}");

        var (first, second) = (w.PointOf("0,0"), w.PointOf("1,0"));
        w.MouseDown(first, MouseButton.Left);
        w.MouseUp(first, MouseButton.Left);
        await Wait.Until(() => Presses("KeyA") == 1, "a press");
        w.MouseDown(second, MouseButton.Left);
        await Wait.Until(() => Presses("KeyB") > 2, "repeating");
        Assert.Equal("MacroPad Grid 1 key 2, row 1: Held", model.RunTitle(model.Running.Single()));
        w.MouseUp(second, MouseButton.Left);
        await Wait.Until(() => model.Running.Count == 0, "let go");

        // The right button moves it, and asks for the settings when it was not moved.
        w.MouseDown(second, MouseButton.Right);
        w.MouseUp(second, MouseButton.Right);
        Assert.Equal(new DeckPlace(pad.Id, "1,0"), asked);
        asked = null;
        var before = w.Position;
        w.MouseDown(first, MouseButton.Right);
        w.MouseMove(first + new Point(-60, 30));
        w.MouseUp(first, MouseButton.Right);
        Assert.Equal((before + new PixelPoint(-60, 30), null), (w.Position, asked));
        Assert.Equal((w.Position.X, w.Position.Y), (pad.X, pad.Y));
        pad.Locked = true;
        w.MouseDown(first, MouseButton.Right);
        w.MouseMove(first + new Point(60, 30));
        w.MouseUp(first, MouseButton.Right);
        Assert.Equal(before + new PixelPoint(-60, 30), w.Position);
        Assert.Equal(1, Presses("KeyA"));

        // Sizes follow, and a pad that is hidden while its key is down lets go.
        double width = w.Width;
        pad.Columns = 3;
        model.Touch();
        Assert.Equal(width + pad.Size + pad.Gap, w.Width);
        w.MouseDown(second, MouseButton.Left);
        await Wait.Until(() => model.Running.Count == 1, "pressed");
        pad.Shown = false;
        model.Touch();
        Assert.Empty(model.Pads.Open);
        await Wait.Until(() => model.Running.Count == 0, "let go of when hidden");

        // Another profile has pads of its own, and two new ones do not cover each other.
        pad.Shown = true;
        model.Touch();
        Assert.Single(model.Pads.Open);
        model.AddProfile(null, DeviceIds.MacroPad);
        Assert.Empty(model.Pads.Open);
        var mine = model.ProfileOf(DeviceIds.MacroPad);
        Assert.NotEqual(profile, mine);
        var (x, y) = (mine.AddFloatingPad(1, 1), mine.AddFloatingPad(1, 1));
        y.Shown = true;
        model.Touch();
        Assert.True(Math.Abs(x.Y!.Value - y.Y!.Value) >= x.Size || Math.Abs(x.X!.Value - y.X!.Value) >= x.Size);

        // One whose screen is gone is brought into sight, and its own place stays in the settings.
        y.Shown = false;
        model.Touch();
        (y.Shown, y.X, y.Y) = (true, 50_000, 300);
        model.Touch();
        var far = model.Pads.Open[y.Id];
        Assert.Contains(far.Screens.All, s => s.WorkingArea.Contains(far.Position));
        Assert.Equal(50_000, y.X);
        foreach (var p in mine.FloatingPads) p.Shown = false;
        model.Touch();
    }

    static IEnumerable<Button> Named(Window w, string text) => w.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Content as string == text);

    [AvaloniaFact]
    public void Page_makes_and_changes_pads()
    {
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput());
        model.Config.Macros.AddRange([Typing("a", "KeyA"), Typing("b", "KeyB")]);
        var w = new MainWindow(model);
        w.Show();
        model.Pads.Watch();
        UiTests.OpenPart(w, "MacroPad");
        var page = w.MacroPad.Page;
        UiTests.Shot(w, "pad-1-empty");
        UiTests.Click(w, "+ Button");
        Dispatcher.UIThread.RunJobs();
        var profile = model.Config.Current;
        var one = profile.FloatingPads.Single();
        Assert.Equal(one, page.Pad);
        Assert.Single(model.Pads.Open);

        var grid = profile.AddFloatingPad(4, 3);
        string picture = Path.Combine(Directory.CreateTempSubdirectory().FullName, "p.png");
        using (var b = new SKBitmap(64, 64))
        {
            b.Erase(SKColors.Transparent);
            using (var c = new SKCanvas(b)) c.DrawCircle(32, 32, 26, new SKPaint { Color = SKColors.Gold, IsAntialias = true });
            using (var data = b.Encode(SKEncodedImageFormat.Png, 100)) File.WriteAllBytes(picture, data.ToArray());
        }
        model.Touch();
        page.Choose(new(grid.Id, "1,0"));
        Assert.Equal((grid, $"{grid.Id}/1,0"), (page.Pad, page.Buttons.Button));
        var buttons = profile.ButtonsOf(DeviceIds.MacroPad);
        string[] colors = ["#B91C1C", "#EA580C", "#15803D", "#0891B2", "#2563EB", "#7C3AED"];
        foreach (var (i, key) in grid.Places.Take(6).Index())
        {
            buttons[$"{grid.Id}/{key}"] = Plays(i % 2 == 0 ? "a" : "b");
            profile.SetFloatLook(new(grid.Id, key), new() { Color = colors[i], Clear = i * 15 });
        }
        page.SetPicture(new(grid.Id, "1,0"), picture);
        Assert.NotNull(grid.Keys["1,0"].Image);
        UiTests.Shot(w, "pad-2-grid");
        UiTests.Shot(model.Pads.Open[grid.Id], "pad-3-on-screen");

        // Many keys at once, and back.
        page.View.SelectMany(["0,0", "1,0"]);
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
        var black = w.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && ToolTip.GetTip(b) as string == "Black");
        UiTests.Press(black);
        Assert.Equal(("#000000", "#000000"), (grid.Keys["0,0"].Color, grid.Keys["1,0"].Color));
        UiTests.Click(w, "Undo");
        Assert.Equal(("#B91C1C", "#EA580C"), (page.Pad!.Keys["0,0"].Color, page.Pad.Keys["1,0"].Color));

        // A key becomes a button of its own.
        page.View.Select("1,0");
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
        UiTests.Click(w, "Take out of the grid");
        Assert.Equal((3, true, "b"), (profile.FloatingPads.Count, page.Pad!.IsSingle, profile.ButtonsOf(DeviceIds.MacroPad)[$"{page.Pad.Id}/0,0"].MacroId));
        Assert.Equal(3, model.Pads.Open.Count);
        UiTests.Shot(w, "pad-4-taken-out");

        // Copy to another pad.
        page.OnKey(new KeyEventArgs { Key = Key.C, KeyModifiers = KeyModifiers.Control }, true);
        page.Choose(new(one.Id, "0,0"));
        page.OnKey(new KeyEventArgs { Key = Key.V, KeyModifiers = KeyModifiers.Control }, true);
        Assert.Equal("b", profile.ButtonsOf(DeviceIds.MacroPad)[$"{one.Id}/0,0"].MacroId);

        UiTests.Click(w, "Hide all");
        Assert.Empty(model.Pads.Open);
        Assert.Single(Named(w, "Show all"));

        // The macro list opens for the key, and another window of the part works beside this one.
        page.Buttons.OpenMacros();
        Dispatcher.UIThread.RunJobs();
        Assert.True(page.Buttons.IsVisible);
        model.AddProfile(null, DeviceIds.MacroPad);
        Dispatcher.UIThread.RunJobs();
        UiTests.Click(w, "← Back");
        Assert.Null(page.Pad);
        var second = w.PopOut("MacroPad");
        second.Close();
        foreach (var t in Themes.All.Skip(1).Append(Themes.All[0]))
        {
            Themes.Use(t);
            if (t.Id == "light") UiTests.Shot(w, "pad-5-light");
        }
        UiTests.OpenPart(w, "Home");
        UiTests.Shot(w, "pad-6-home");
        w.Close();
    }
}
