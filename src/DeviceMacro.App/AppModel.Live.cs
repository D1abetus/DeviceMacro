using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>What lights and keys show by themselves, and what macros do to them.</summary>
public sealed partial class AppModel
{
    /// <summary>What is plugged in, and the questions to devices that are not known. Null when nothing is looked at.</summary>
    public IDeviceCheck? DeviceCheck { get; init; }
    readonly LightFeed _feed;
    readonly DeckFacts _facts;
    /// <summary>What Claude Code on this computer tells and asks. Nothing of it goes to the network.</summary>
    public ClaudeLink Claude { get; }
    /// <summary>The person's own settings of Claude Code, where the connection is made only when they ask for it.</summary>
    public ClaudeSettings ClaudeSetup { get; init; } = new(ClaudeSettings.UsualFile, Environment.ProcessPath ?? "DeviceMacro.exe");
    /// <summary>For the pictures of the lights in the window, which move like the real ones.</summary>
    public ILightFeed Feed => _feed;
    public IDeckFacts Facts => _facts;
    /// <summary>The light shows as macros play them, on threads of their own. Replaced as a whole.</summary>
    volatile IReadOnlyDictionary<string, PadShow> _shows = new Dictionary<string, PadShow>();

    Task<bool?> StateOf(DeckWatch w, CancellationToken stop) => w.Obs != null ? Obs.StateOf(w, stop) : Discord.StateOf(w, stop);

    void FollowLive()
    {
        _player.StickMouse = TurnStickMouse;
        _player.KeyLights = ChangeKeyLights;
        _player.FindShow = id => _shows.GetValueOrDefault(id);
        Claude.HasKeys = () => All<DeckSession>().Any(d => d.ShowsClaude);
        Batteries.Changed += ShowLive;
        ShowLive();
    }

    /// <summary>Call after any change. Gives copies to those that read them on other threads.</summary>
    void ShowLive()
    {
        _feed.UseTimers(Config.DeckTallies.Values);
        _feed.BatteryLow = Batteries.AnyLow;
        _shows = Config.PadShows.ToDictionary(s => s.Id, s => s.Copy());
        // Without a key for it, Claude Code finds nobody here.
        if (Config.Profiles.SelectMany(p => p.AllButtons).SelectMany(b => b.Value.Values).Any(a => a.Kind is ActionKind.ClaudeUse or ActionKind.ClaudeAnswer)) Claude.Start();
    }

    /// <summary>For macros and buttons: the sticks of the controllers that are here start or stop moving the mouse.</summary>
    void TurnStickMouse(Turn turn)
    {
        var pads = All<ControllerSession>().Where(c => c.Status.Connected).Select(c => c.Device).ToList();
        if (pads.Count == 0) throw new InvalidOperationException("No game controller is connected.");
        Post(() =>
        {
            if (_disposed) return;
            bool on = turn == Turn.On || turn == Turn.Toggle && !pads.Any(p => SettingsOf(p).StickMouse is { On: true });
            foreach (string p in pads) (SettingsOf(p).StickMouse ??= new()).On = on;
            Touch();
            Reloaded?.Invoke();
            Say(on ? "The sticks of the game controller move the mouse now" : "The sticks of the game controller do not move the mouse any more");
        });
    }

    public void ChangeKeyLights(MacroStep s)
    {
        var what = s.Light ?? LightStep.Color;
        var keys = s.Texts is { Count: > 0 } some ? some : null;
        if (!Rgb.TryParse(s.Color, out var color)) color = new(255, 255, 255);
        int ms = Math.Max(0, s.Ms ?? 0), times = s.Count ?? 3;
        var boards = All<KeyboardSession>().Where(k => k.Status.Connected).ToList();
        var plain = All<BragiSession>().Where(k => k.Status.Connected).ToList();
        if (boards.Count + plain.Count == 0) throw new InvalidOperationException("No keyboard with lights that can be changed is connected.");
        if (boards.Count == 0 && keys != null) throw new InvalidOperationException("All keys of this keyboard have the same color. Choose the whole keyboard in the step.");
        foreach (var k in boards) k.Light(what, keys, color, ms, times);
        foreach (var k in plain) k.Light(what, keys, color, ms, times);
    }

    /// <summary>A macro that is stopped or tried in the editor gives the lights back.</summary>
    public void LightsBack()
    {
        foreach (var k in All<KeyboardSession>()) k.Light(LightStep.Back, null, default, 0, 0);
        foreach (var k in All<BragiSession>()) k.Light(LightStep.Back, null, default, 0, 0);
        foreach (var p in All<LaunchpadSession>()) p.StopShow();
    }
}
