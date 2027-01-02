using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>An icon of the library in a window.</summary>
sealed class IconPicture : Control
{
    readonly Geometry _shape;
    readonly IPen _pen;

    public IconPicture(DeckIcon icon, double size, IBrush? ink = null)
    {
        (_shape, _pen, Width, Height) = (Geometry.Parse(icon.Path), new Pen(ink ?? Ui.Ink, 1.8, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), size, size);
    }

    public override void Render(DrawingContext dc)
    {
        using var _ = dc.PushTransform(Matrix.CreateScale(Bounds.Width / 24, Bounds.Height / 24));
        dc.DrawGeometry(null, _pen, _shape);
    }

    /// <summary>A button with only the icon on it.</summary>
    public static Button Choice(DeckIcon icon, Action click, double size = 26)
    {
        var b = new Button { Content = new IconPicture(icon, size), Width = size + 20, Height = size + 18, Padding = new(0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(b, icon.Title);
        ToolTip.SetTip(b, icon.Title);
        b.Click += (_, _) => click();
        return b;
    }
}

/// <summary>The icon library: search, a kind, and a grid of icons. A click chooses one.</summary>
public sealed class IconWindow : Dialog
{
    /// <summary>So many are shown at a time. More would take long to draw, and a word of search finds them.</summary>
    const int Most = 240;
    const string Every = "All kinds";
    readonly WrapPanel _grid = new() { ItemSpacing = 4, LineSpacing = 4 };
    readonly TextBlock _count = Ui.Hint("");
    readonly TextBox _search = new() { Watermark = "Search, such as microphone, play or light", Width = 380 };
    readonly DispatcherTimer _later = new() { Interval = TimeSpan.FromMilliseconds(120) };
    string? _category;

    public string? Chosen { get; private set; }

    public IconWindow(string? now = null) : base("Choose an icon", false, "Cancel")
    {
        Chosen = now;
        var kinds = Ui.Choice(DeckIcons.Categories.Select(c => (c, (string?)c)).Prepend((Every, null)), null, c =>
        {
            _category = c;
            Fill();
        });
        AutomationProperties.SetName(kinds, "Kind of icons");
        _later.Tick += (_, _) => { _later.Stop(); Fill(); };
        _search.TextChanged += (_, _) => { _later.Stop(); _later.Start(); };
        var top = Ui.Row(_search, kinds);
        SetBody(Ui.Column(top, new ScrollViewer { Content = _grid, Height = 400, Width = 700 }, _count));
        Opened += (_, _) => _search.Focus();
        Closed += (_, _) => _later.Stop();
        Fill();
    }

    void Fill()
    {
        var found = DeckIcons.Search(_search.Text ?? "", _category);
        _grid.Children.Clear();
        foreach (var i in found.Take(Most))
        {
            var b = IconPicture.Choice(i, () => { Chosen = i.Name; Close(true); });
            if (i.Name == Chosen) (b.BorderBrush, b.BorderThickness) = (Ui.Accent, new(2));
            _grid.Children.Add(b);
        }
        _count.Text = found.Count == 0 ? "No icon was found. Try another word, in English." : found.Count > Most ? $"{Most} of {found.Count} icons. Write a word to find the others." : AppModel.Count(found.Count, "icon");
    }
}

/// <summary>Which icons fit what a key does.</summary>
static class IconIdeas
{
    /// <summary>The best first. Empty when nothing is known.</summary>
    public static IReadOnlyList<DeckIcon> For(Config config, ButtonAction? a)
    {
        string[] names = a == null ? [] : a.Kind switch
        {
            ActionKind.Macro when config.FindMacro(a.MacroId) is { } m => [.. OfName(m.Name), .. m.AllSteps.Take(4).SelectMany(s => Of(s).Take(2)), "player-play", "bolt"],
            ActionKind.Step when a.Step is { } s => Of(s),
            ActionKind.Key or ActionKind.Shortcut => [.. OfKeys(a), "keyboard", "bolt"],
            ActionKind.Click => ["mouse", "click", "pointer"],
            ActionKind.Media => OfMedia(a.Media),
            ActionKind.Page => a.Page == DeckPage.Next ? ["arrow-right", "chevron-right", "folder"] : a.Page == DeckPage.Previous ? ["arrow-left", "chevron-left", "home"] : ["folder", "layout-grid", "home"],
            ActionKind.Layer => ["stack-2", "switch-horizontal"],
            ActionKind.Song => ["music", "vinyl", "playlist"],
            ActionKind.Variable => ["code-dots", "hash", "list-numbers"],
            ActionKind.ClaudeAnswer => a.Claude == ClaudeKey.Deny ? ["x", "thumb-down", "ban"] : ["check", "thumb-up", "circle-check"],
            _ => []
        };
        return [.. names.Distinct().Select(DeckIcons.Find).OfType<DeckIcon>().Take(6)];
    }

    /// <summary>A word of the macro's name that is the name of an icon too.</summary>
    static IEnumerable<string> OfName(string name) => name.ToLowerInvariant().Split([' ', '-', '_', ','], StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 2).Select(w => DeckIcons.Find(w)?.Name).OfType<string>();

    static IEnumerable<string> OfKeys(ButtonAction a) => (a.Shortcut is [.. , var last] && a.Shortcut.Contains("ControlLeft") ? last : null) switch
    {
        "KeyC" => ["copy"], "KeyV" => ["clipboard"], "KeyX" => ["cut"], "KeyZ" => ["arrow-back-up"], "KeyY" => ["arrow-forward-up"], "KeyS" => ["device-floppy"], "KeyF" => ["search"], "KeyP" => ["printer"], "KeyN" => ["file-plus"], "KeyO" => ["folder-open"], "KeyT" => ["browser-plus"], "KeyW" => ["x"], _ => []
    };

    static string[] OfMedia(MediaAction? m) => m switch
    {
        MediaAction.Next => ["player-track-next", "player-skip-forward"], MediaAction.Previous => ["player-track-prev", "player-skip-back"], MediaAction.Stop => ["player-stop"],
        MediaAction.Mute => ["volume-off", "volume-3"], MediaAction.VolumeUp => ["volume"], MediaAction.VolumeDown => ["volume-2"], _ => ["player-play", "player-pause", "music"]
    };

    static string[] Of(MacroStep s) => s.Kind switch
    {
        StepKind.Discord => s.Discord switch { DiscordAction.Deafen => ["headphones", "headset"], DiscordAction.Leave => ["phone-off", "logout"], _ => ["microphone", "brand-discord"] },
        StepKind.Obs => s.Obs switch { ObsAction.Record => ["player-record", "video"], ObsAction.Stream => ["broadcast", "access-point"], ObsAction.Sound => ["volume", "microphone"], ObsAction.Source => ["eye", "photo"], ObsAction.Pause => ["player-pause"], ObsAction.SaveReplay => ["history", "device-floppy"], _ => ["movie", "device-tv"] },
        StepKind.Sound or StepKind.PlayClip => ["volume", "music", "speakerphone"],
        StepKind.StopSounds => ["volume-off", "player-stop"],
        StepKind.Record => ["microphone", "player-record"],
        StepKind.AppVolume => ["adjustments", "volume"],
        StepKind.Media => OfMedia(s.Media),
        StepKind.Text => ["forms", "typography", "pencil"],
        StepKind.KeyPress or StepKind.Shortcut => ["keyboard"],
        StepKind.Click => ["mouse", "click"],
        StepKind.Wait => ["clock"],
        StepKind.Screenshot => ["screenshot", "camera"],
        StepKind.KeyLight => ["bulb", "palette"],
        StepKind.PadShow => ["sparkles", "layout-grid"],
        StepKind.StickMouse => ["device-gamepad-2", "mouse"],
        StepKind.Url => ["world", "browser"],
        StepKind.Launch or StepKind.Focus => ["app-window", "external-link", "folder"],
        StepKind.Power => ["power", "moon", "lock"],
        StepKind.ChangeProfile => ["user", "switch-horizontal"],
        StepKind.Notify or StepKind.Message => ["message", "bell"],
        _ => []
    };
}
