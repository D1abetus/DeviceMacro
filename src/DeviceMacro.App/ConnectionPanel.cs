using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Sets up the connections to OBS and Discord and the game controller, on the home page.</summary>
public sealed class ConnectionPanel : UserControl
{
    const string DiscordSite = "https://discord.com/developers/applications", Redirect = "http://localhost";

    readonly AppModel _model;
    readonly TextBlock _obsResult = Ui.Hint(""), _discordResult = Ui.Hint(""), _padResult = Ui.Hint("");

    public ConnectionPanel(AppModel model)
    {
        _model = model;
        var cards = Ui.Column(Ui.Card(Obs()), Ui.Card(Discord()), Ui.Card(Controller()));
        (cards.Spacing, cards.Width, cards.HorizontalAlignment) = (14, 760, HorizontalAlignment.Left);
        Content = cards;
    }

    static TextBox Named(TextBox box, string name, bool secret = false)
    {
        if (secret) box.PasswordChar = '•';
        (box.Width, box.HorizontalAlignment) = (420, HorizontalAlignment.Left);
        Avalonia.Automation.AutomationProperties.SetName(box, name);
        return box;
    }

    /// <summary>A button that is off while it works, and says how it went.</summary>
    static Button Work(string text, TextBlock result, string busy, Func<Task<string>> work)
    {
        var b = new Button { Content = text };
        b.Click += async (_, _) =>
        {
            b.IsEnabled = false;
            result.Text = busy;
            try { result.Text = await work(); }
            catch (Exception e) { result.Text = e is InvalidOperationException ? e.Message : $"It did not work: {e.Message}"; }
            b.IsEnabled = true;
        };
        return b;
    }

    Control Obs()
    {
        var now = _model.Connections.Get();
        var port = Ui.Number(now.ObsPort, 1, 65535, 1, v => _model.Connections.Change(s => s.ObsPort = v));
        port.HorizontalAlignment = HorizontalAlignment.Left;
        Avalonia.Automation.AutomationProperties.SetName(port, "OBS port");
        var password = Named(Ui.Input(now.ObsPassword, "", v => _model.Connections.Change(s => s.ObsPassword = v.Trim())), "OBS password", true);
        Task<string> Get()
        {
            if (ObsLink.ReadOwnSettings(Paths.ObsSettings) is not var (on, p, word))
                return Task.FromResult("The settings of OBS were not found. In OBS, open Tools > WebSocket Server Settings and press OK there once.");
            (port.Value, password.Text) = (p, word);
            return on ? Test() : Task.FromResult("The port and password are here. Now switch on Enable WebSocket server in OBS, under Tools > WebSocket Server Settings.");
        }
        async Task<string> Test() => $"Connected to OBS {await Task.Run(() => _model.Obs.Try())}";
        return Ui.Column(Ui.Heading("OBS Studio"),
            Ui.Hint("In OBS, open Tools > WebSocket Server Settings and switch on Enable WebSocket server. Then press Get from OBS here. OBS 28 or newer is needed, on this computer."),
            Ui.Field("Port", port), Ui.Field("Password", password),
            Ui.Row(Work("Get from OBS", _obsResult, "Looking", Get), Work("Test", _obsResult, "Connecting", Test)), _obsResult);
    }

    Control Controller()
    {
        if (_model.Gamepad.Connected) _padResult.Text = "The controller is connected.";
        var look = Ui.Choice<GamepadLook>([("PlayStation 4 controller", GamepadLook.PlayStation), ("Xbox 360 controller", GamepadLook.Xbox)], _model.Config.GamepadLook, v =>
        {
            if (v == _model.Config.GamepadLook) return;
            bool was = _model.Gamepad.Connected;
            _model.Gamepad.Look = _model.Config.GamepadLook = v;
            _model.Touch();
            if (was) _padResult.Text = "The controller was disconnected. The new kind connects when it is needed, or with Connect.";
        });
        look.HorizontalAlignment = HorizontalAlignment.Left;
        Avalonia.Automation.AutomationProperties.SetName(look, "Kind of controller");
        return Ui.Column(Ui.Heading("Game controller"),
            Ui.Hint("Macros can press the buttons of a game controller, such as Circle, R1 and R2. Games on this computer see it as a real controller. It does not reach a console."),
            Ui.Hint("Windows needs the free ViGEmBus driver for this. Its maker ended the work on it in 2023, so it gets no fixes any more. Everything else in DeviceMacro works without it. You can remove it in the Windows settings, under Installed apps."),
            Ui.Row(Ui.Button("Get the driver", () => _model.OpenForTest(VigemGamepad.DriverSite, "", false), VigemGamepad.DriverSite)),
            Ui.Field("Games see it as", look),
            Ui.Hint("If a game does not react to the PlayStation controller, choose Xbox."),
            Ui.Row(Work("Connect", _padResult, "Connecting", async () =>
            {
                await Task.Run(() => _model.Gamepad.Connect());
                return "The controller is connected.";
            }), Ui.Button("Disconnect", () =>
            {
                _model.Gamepad.Disconnect();
                _padResult.Text = "The controller is disconnected.";
            })),
            Ui.Hint("The controller connects by itself when a macro first needs it, or when a Steam Controller is connected, and stays until DeviceMacro closes. Some games find it only if it is connected before the game starts, so press Connect first."),
            _padResult);
    }

    Control Discord()
    {
        var now = _model.Connections.Get();
        var id = Named(Ui.Input(now.DiscordId, "", v => _model.Connections.Change(s => s.DiscordId = v.Trim())), "Discord client ID");
        var secret = Named(Ui.Input(now.DiscordSecret, "", v => _model.Connections.Change(s => s.DiscordSecret = v.Trim())), "Discord client secret", true);
        if (now.DiscordToken != null) _discordResult.Text = "Discord has given permission.";
        var redirect = new SelectableTextBlock { Text = Redirect };
        var forget = Ui.Button("Forget", async () =>
        {
            await _model.Discord.Forget();
            (id.Text, secret.Text) = ("", "");
            _discordResult.Text = "The connection to Discord was removed from this computer.";
        }, "Removes the client ID, the client secret and the permission from this computer");
        return Ui.Column(Ui.Heading("Discord"),
            Ui.Hint("Discord lets a program change your microphone only through an application of your own. It is free and made once:"),
            Ui.Hint("1. Open Discord's developer site and press New Application. Any name will do."),
            Ui.Row(Ui.Button("Open the site", () => _model.OpenForTest(DiscordSite, "", false))),
            Ui.Hint("2. On its OAuth2 page, add this address under Redirects and save:"), redirect,
            Ui.Hint("3. Copy the client ID and the client secret from the same page to here. Keep the secret to yourself."),
            Ui.Field("Client ID", id), Ui.Field("Client secret", secret),
            Ui.Hint("4. Press Connect while Discord is open, and accept the question in Discord."),
            Ui.Row(Work("Connect", _discordResult, "Look at Discord, which asks for your permission", async () =>
                await Task.Run(() => _model.Discord.Allow()) is { Length: > 0 } name ? $"Connected to Discord as {name}" : "Connected to Discord"), forget),
            _discordResult);
    }
}
