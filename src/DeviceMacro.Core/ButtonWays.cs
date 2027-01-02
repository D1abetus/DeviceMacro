using System.Text.Json.Serialization;

namespace DeviceMacro.Core;

/// <summary>The ways to use a button besides a plain press. The last four are moves of the mouse while the button is held.</summary>
public enum ButtonWay { Long, Double, Second, Up, Down, Left, Right }

public sealed partial class ButtonAction
{
    /// <summary>What the button does when it is used in another way than a plain press. These have no ways of their own. Null when there are none.</summary>
    public Dictionary<ButtonWay, ButtonAction>? Ways { get; set; }

    /// <summary>This and what the other ways do.</summary>
    [JsonIgnore] public IEnumerable<ButtonAction> All => Ways == null ? [this] : Ways.Values.Prepend(this);

    /// <summary>Kinds that show or follow something, or hold the second layer, work only as the plain press, and a button with one has no other ways.</summary>
    public static bool IsWhole(ActionKind kind) => DeckTool.Is(kind) || kind is ActionKind.Clock or ActionKind.Load or ActionKind.Axis or ActionKind.Midi or ActionKind.Layer
        or ActionKind.Variable or ActionKind.Song or ActionKind.ClaudeUse or ActionKind.ClaudeAnswer;

    /// <summary>The same action with another one in this way, as an object of its own. Null for the way takes it off, and null comes back when nothing is left.</summary>
    public static ButtonAction? With(ButtonAction? now, ButtonWay? way, ButtonAction? action)
    {
        var ways = now?.Ways?.ToDictionary() ?? [];
        ButtonAction? main = way == null ? action : now;
        if (way is { } w)
        {
            if (action == null) ways.Remove(w);
            else ways[w] = action.With(null);
        }
        if (main != null && IsWhole(main.Kind)) ways.Clear();
        if (ways.Count == 0) return main == null || main.Kind == ActionKind.Default ? null : main.With(null);
        return (main ?? new()).With(ways);
    }

    ButtonAction With(Dictionary<ButtonWay, ButtonAction>? ways)
    {
        var a = (ButtonAction)MemberwiseClone();
        a.Ways = ways;
        return a;
    }

    /// <summary>The same without what is no longer there, such as a deleted macro. Null when nothing is left.</summary>
    public ButtonAction? Without(Func<ButtonAction, bool> gone)
    {
        if (!All.Any(gone)) return this;
        var ways = Ways?.Where(w => !gone(w.Value)).ToDictionary();
        if (ways is { Count: 0 }) ways = null;
        return !gone(this) ? With(ways) : ways == null ? null : new() { Ways = ways };
    }

    /// <summary>The same with another macro.</summary>
    internal ButtonAction Playing(string macro)
    {
        var a = With(Ways);
        a.MacroId = macro;
        return a;
    }

    public bool Uses(Macro macro) => All.Any(a => a.Kind == ActionKind.Macro && a.MacroId == macro.Id);

    internal void RepairWays()
    {
        if (Ways == null) return;
        Ways = Ways.Where(w => w.Value != null && !IsWhole(w.Value.Kind) && w.Value.Kind != ActionKind.Default).ToDictionary();
        foreach (var a in Ways.Values) a.Ways = null;
        if (Ways.Count == 0 || IsWhole(Kind)) Ways = null;
    }
}

/// <summary>What a button plays in its other ways. The macro that has this is the plain press. Never changed.</summary>
public sealed record MacroWays(IReadOnlyDictionary<ButtonWay, Macro?> Plays, bool IsLayer = false)
{
    public static readonly MacroWays Layer = new(new Dictionary<ButtonWay, Macro?>(), true);

    /// <summary>A press can turn out to be something else, so it must wait.</summary>
    public bool Waits { get; } = Plays.Keys.Any(w => w != ButtonWay.Second);
    public bool Moves { get; } = Plays.Keys.Any(w => w >= ButtonWay.Up);

    /// <summary>For a notch of a wheel, which can't be held.</summary>
    internal MacroWays? ForNotch() => Plays.TryGetValue(ButtonWay.Second, out var second) ? new(new Dictionary<ButtonWay, Macro?> { [ButtonWay.Second] = second?.ForNotch() }) : null;
}

/// <summary>Finds out in which way a button is used, and then plays what belongs to it.</summary>
sealed class WaysOfPress(MacroPlayer player)
{
    /// <summary>In milliseconds, and in pixels of the screen.</summary>
    internal const int LongMs = 400, DoubleMs = 250, MoveBy = 60, LookEvery = 10;

    sealed class Press(Macro macro, bool pad)
    {
        public Macro Macro => macro;
        public MacroWays Ways => macro.Ways!;
        public bool Pad => pad;
        public bool Up;
        public readonly CancellationTokenSource Over = new();
    }

    readonly Lock _lock = new();
    /// <summary>The buttons whose press has not been found out yet.</summary>
    readonly Dictionary<string, Press> _open = [];
    /// <summary>Those that are down and had to wait, also when it is known already what they are.</summary>
    readonly Dictionary<string, Press> _down = [];
    readonly HashSet<string> _layers = [];

    /// <summary>The second layer came or went.</summary>
    public event Action<bool>? LayerChanged;
    public bool LayerOn { get { lock (_lock) return _layers.Count > 0; } }

    /// <summary>The name that another way than the plain press runs under.</summary>
    static string SlotOf(string slot, ButtonWay way) => $"{slot}{MacroPlayer.WayMark}{way}";

    public void Down(string slot, Macro macro, bool pad)
    {
        var ways = macro.Ways!;
        if (ways.IsLayer)
        {
            bool first;
            lock (_lock) first = _layers.Add(slot) && _layers.Count == 1;
            if (first) LayerChanged?.Invoke(true);
            return;
        }
        // A second press of a pad stops what it started, in whatever way.
        if (pad && player.IsRunning(slot))
        {
            player.StopWays(slot);
            return;
        }
        Press press;
        bool twice = false, second;
        lock (_lock)
        {
            second = _layers.Count > 0 && ways.Plays.ContainsKey(ButtonWay.Second);
            if (_open.Remove(slot, out var before))
            {
                before.Over.Cancel();
                twice = before.Up && !second;
            }
            press = new(macro, pad);
            if (!twice && !second && ways.Waits) _open[slot] = _down[slot] = press;
        }
        if (second) Play(slot, press, ButtonWay.Second);
        else if (twice) Play(slot, press, ButtonWay.Double);
        else if (ways.Waits) _ = Watch(slot, press);
        else player.PressOne(slot, macro, pad);
    }

    void Play(string slot, Press press, ButtonWay way)
    {
        if (press.Ways.Plays.GetValueOrDefault(way) is not { } macro) return;
        // The move is over at once.
        player.PressOne(SlotOf(slot, way), way >= ButtonWay.Up ? macro.ForNotch() : macro, press.Pad);
    }

    /// <summary>True for the first one to end the wait.</summary>
    bool Close(string slot, Press press)
    {
        lock (_lock)
        {
            if (_open.GetValueOrDefault(slot) != press) return false;
            _open.Remove(slot);
        }
        press.Over.Cancel();
        return true;
    }

    async Task Watch(string slot, Press press)
    {
        try
        {
            var plays = press.Ways.Plays;
            var from = press.Ways.Moves ? player.Desktop?.MousePosition() : null;
            long start = Environment.TickCount64;
            if (from is var (x, y))
                while (true)
                {
                    await Task.Delay(LookEvery, press.Over.Token);
                    var (dx, dy) = player.Desktop?.MousePosition() is var (nowX, nowY) ? (nowX - x, nowY - y) : (0, 0);
                    int far = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    if (far >= MoveBy)
                    {
                        var way = Math.Abs(dx) > Math.Abs(dy) ? dx > 0 ? ButtonWay.Right : ButtonWay.Left : dy > 0 ? ButtonWay.Down : ButtonWay.Up;
                        if (Close(slot, press)) Play(slot, press, way);
                        return;
                    }
                    // A hand that has set off is on its way to a move. Without a long press, the button can be held as long as one likes before it.
                    if (plays.ContainsKey(ButtonWay.Long) && far < MoveBy / 4 && Environment.TickCount64 - start >= LongMs) break;
                }
            else await Task.Delay(LongMs, press.Over.Token);
            if (!Close(slot, press)) return;
            if (plays.ContainsKey(ButtonWay.Long)) Play(slot, press, ButtonWay.Long);
            // Held on without anything for it, so it is a plain press after all.
            else player.PressOne(slot, press.Macro, press.Pad);
            // It may have come up between the two.
            bool up;
            lock (_lock) up = press.Up;
            if (up) player.ReleaseWays(slot);
        }
        catch (OperationCanceledException) { }
    }

    public void Up(string slot)
    {
        Press? press;
        bool last;
        lock (_lock)
        {
            last = _layers.Remove(slot) && _layers.Count == 0;
            if (_down.Remove(slot, out press)) press.Up = true;
            if (_open.GetValueOrDefault(slot) != press) press = null;
        }
        if (last) LayerChanged?.Invoke(false);
        if (press == null) return;
        if (!press.Ways.Plays.ContainsKey(ButtonWay.Double))
        {
            if (Close(slot, press)) player.PressOne(slot, press.Macro.ForTap(), press.Pad);
            return;
        }
        // The end of the wait for a long press belongs to this one no more.
        lock (_lock)
        {
            if (_open.GetValueOrDefault(slot) != press) return;
            var after = new Press(press.Macro, press.Pad) { Up = true };
            _open[slot] = after;
            press.Over.Cancel();
            _ = Again(slot, after);
        }
    }

    async Task Again(string slot, Press press)
    {
        try { await Task.Delay(DoubleMs, press.Over.Token); }
        catch (OperationCanceledException) { return; }
        if (Close(slot, press)) player.PressOne(slot, press.Macro.ForTap(), press.Pad);
    }

    /// <summary>The device is gone, or everything is stopped.</summary>
    public void Forget(Func<string, bool> which)
    {
        bool last;
        lock (_lock)
        {
            foreach (var (slot, press) in _open.Where(o => which(o.Key)).ToList())
            {
                _open.Remove(slot);
                press.Over.Cancel();
            }
            foreach (string slot in _down.Keys.Where(which).ToList()) _down.Remove(slot);
            last = _layers.RemoveWhere(s => which(s)) > 0 && _layers.Count == 0;
        }
        if (last) LayerChanged?.Invoke(false);
    }
}

public sealed partial class Config
{
    /// <summary>What a plain press does on a button that has only other ways, because the app has taken the button from Windows. Null when the app can't do it.</summary>
    static Macro? OwnPress(string device, string id)
    {
        string kind = DeviceIds.KindOf(device);
        static Macro Media(MediaAction a) => new() { Steps = [new() { Kind = StepKind.Media, Media = a }] };
        static Macro Click(MouseButton b) => Macro.Holding(new() { Kind = StepKind.MouseDown, Button = b });
        static Macro Scroll(int by, bool sideways = false) => new() { Steps = [new() { Kind = StepKind.Scroll, Count = by, Sideways = sideways ? true : null }] };
        if (kind == DeviceIds.StreamDeck)
            return DeckPlace.Parse(id)?.Key switch
            {
                "n1" => new() { Steps = [new() { Kind = StepKind.DeckPage, Page = DeckPage.Previous }] },
                "n2" => new() { Steps = [new() { Kind = StepKind.DeckPage, Page = DeckPage.Next }] },
                _ => null
            };
        if (kind is DeviceIds.Naga) return Naga.Controls.ToList().FindIndex(c => c.Id == id) is >= 0 and var i ? Macro.Holding(new() { Kind = StepKind.KeyDown, Key = Naga.OwnKey(i) }) : null;
        if (kind is DeviceIds.KeyMouse) return KeyMouse.Models.SelectMany(m => m.Buttons).FirstOrDefault(b => b.Id == id) is { } b ? KeyMouse.OwnAction(b) : null;
        if (kind is DeviceIds.G502X or DeviceIds.MxMaster4 or DeviceIds.Marathon)
            return id switch
            {
                "Left" => Click(MouseButton.Left), "Right" => Click(MouseButton.Right), "Middle" => Click(MouseButton.Middle),
                "Back" => Click(MouseButton.Back), "Forward" => Click(MouseButton.Forward),
                "WheelUp" => Scroll(1), "WheelDown" => Scroll(-1),
                "TiltLeft" or "ThumbForward" => Scroll(-1, true), "TiltRight" or "ThumbBack" => Scroll(1, true),
                "Gesture" => new() { Steps = [new() { Kind = StepKind.Shortcut, Shortcut = ["MetaLeft", "Tab"] }] },
                _ => null
            };
        if (!KeyMap.IsKey(id)) return null;
        return id switch
        {
            "Mute" => Media(MediaAction.Mute), "MediaStop" => Media(MediaAction.Stop), "MediaTrackPrevious" => Media(MediaAction.Previous),
            "MediaPlayPause" => Media(MediaAction.PlayPause), "MediaTrackNext" => Media(MediaAction.Next),
            _ when KeyMap.IsSpecial(id) => null,
            // Windows calls the key beside a tall Enter by the name of the American backslash.
            _ => Macro.Holding(new() { Kind = StepKind.KeyDown, Key = id == "IsoHash" ? "Backslash" : id })
        };
    }

    /// <summary>Whether the app can do what the button does by itself, when it also has other ways.</summary>
    public static bool KeepsOwnPress(string device, string id) => OwnPress(device, id) != null;
}
