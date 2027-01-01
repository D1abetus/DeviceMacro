using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>Answers like OBS does. The rules are from the obs-websocket protocol document.</summary>
sealed class FakeObs : IDisposable
{
    public const string Password = "supersecretpassword", Salt = "lM1GncleQOaCu9lT1yeUZhFYnqhsLLP1G5lAGo3ixaI=", Challenge = "+IxH4CnCiqpX1rM9scsNynZzbOe4KhDeYcTNS3PDaeY=";
    readonly HttpListener _http = new();
    WebSocket? _socket;
    public readonly int Port;
    public int Connections;
    public readonly ConcurrentQueue<string> Asked = new();
    public string Scene = "Game";
    public bool Streaming, CameraShown = true, Silent;
    public readonly HashSet<string> Muted = [];

    public FakeObs()
    {
        using (var free = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0))
        {
            free.Start();
            Port = ((IPEndPoint)free.LocalEndpoint).Port;
        }
        _http.Prefixes.Add($"http://127.0.0.1:{Port}/");
        _http.Start();
        _ = Task.Run(async () => { while (true) await Serve(await _http.GetContextAsync()); });
    }

    async Task Serve(HttpListenerContext c)
    {
        try
        {
            var s = _socket = (await c.AcceptWebSocketAsync("obswebsocket.json")).WebSocket;
            Connections++;
            await Send(s, new() { ["op"] = 0, ["d"] = new JsonObject { ["rpcVersion"] = 1, ["authentication"] = new JsonObject { ["challenge"] = Challenge, ["salt"] = Salt } } });
            var hello = await Read(s);
            if ((string?)hello!["d"]!["authentication"] != ObsLink.Proof(Password, Salt, Challenge))
            {
                await s.CloseAsync((WebSocketCloseStatus)4009, "Authentication failed.", default);
                return;
            }
            await Send(s, new() { ["op"] = 2, ["d"] = new JsonObject { ["negotiatedRpcVersion"] = 1 } });
            while (await Read(s) is { } m)
            {
                if (Silent) continue;
                var d = m["d"]!;
                int code = 100;
                var data = Answer((string)d["requestType"]!, d["requestData"] as JsonObject ?? [], ref code);
                await Send(s, new() { ["op"] = 7, ["d"] = new JsonObject { ["requestType"] = (string)d["requestType"]!, ["requestId"] = (string)d["requestId"]!,
                    ["requestStatus"] = new JsonObject { ["result"] = code == 100, ["code"] = code }, ["responseData"] = data } });
            }
        }
        catch (Exception e) when (e is WebSocketException or HttpListenerException or IOException or ObjectDisposedException) { }
    }

    JsonObject? Answer(string request, JsonObject d, ref int code)
    {
        Asked.Enqueue(request);
        string input = (string?)d["inputName"] ?? "";
        switch (request)
        {
            case "GetVersion": return new() { ["obsVersion"] = "31.0.0" };
            case "GetSceneList": return new() { ["scenes"] = new JsonArray(new JsonObject { ["sceneName"] = "Pause" }, new JsonObject { ["sceneName"] = "Game" }) };
            case "GetInputList": return new() { ["inputs"] = new JsonArray(new JsonObject { ["inputName"] = "Mic/Aux", ["inputKindCaps"] = 2 }, new JsonObject { ["inputName"] = "Picture", ["inputKindCaps"] = 1 }) };
            case "GetSceneItemList": return new() { ["sceneItems"] = new JsonArray(new JsonObject { ["sourceName"] = $"Camera in {d["sceneName"]}" }) };
            case "GetCurrentProgramScene": return new() { ["currentProgramSceneName"] = Scene };
            case "SetCurrentProgramScene":
                if ((string?)d["sceneName"] is "Game" or "Pause") Scene = (string)d["sceneName"]!;
                else code = 600;
                return null;
            case "ToggleInputMute": if (!Muted.Remove(input)) Muted.Add(input); return new() { ["inputMuted"] = Muted.Contains(input) };
            case "SetInputMute": if ((bool)d["inputMuted"]!) Muted.Add(input); else Muted.Remove(input); return null;
            case "GetSceneItemId": if ((string?)d["sourceName"] != "Camera") code = 600; return new() { ["sceneItemId"] = 7 };
            case "GetSceneItemEnabled": return new() { ["sceneItemEnabled"] = CameraShown };
            case "SetSceneItemEnabled": Assert.Equal(7, (int)d["sceneItemId"]!); CameraShown = (bool)d["sceneItemEnabled"]!; return null;
            case "ToggleStream": Streaming = !Streaming; return null;
            case "StartStream": if (Streaming) code = 500; Streaming = true; return null;
            case "StopStream": if (!Streaming) code = 501; Streaming = false; return null;
            case "SaveReplayBuffer": code = 501; return null;
            default: code = 204; return null;
        }
    }

    static Task Send(WebSocket s, JsonObject m) => s.SendAsync(Encoding.UTF8.GetBytes(m.ToJsonString()), WebSocketMessageType.Text, true, default);

    static async Task<JsonNode?> Read(WebSocket s)
    {
        var b = new byte[65536];
        var got = await s.ReceiveAsync(b, default);
        return got.MessageType == WebSocketMessageType.Close ? null : JsonNode.Parse(b.AsSpan(0, got.Count));
    }

    /// <summary>OBS is closed and opened again.</summary>
    public void Break() => _socket?.CloseOutputAsync(WebSocketCloseStatus.EndpointUnavailable, "Server stopping", default).Wait(1000);
    public void Dispose() { _socket?.Abort(); _http.Close(); }
}

/// <summary>Answers like the Discord program and its website do.</summary>
sealed class FakeDiscord : HttpMessageHandler
{
    public readonly string Pipe = $"dm-test-{Guid.NewGuid():N}-";
    public readonly List<string> Posted = [];
    public readonly ConcurrentQueue<string> Asked = new();
    public string GoodToken = "";
    public bool Mute, Deaf, Refuse, InCall = true, Ponged;
    public string Mode = "VOICE_ACTIVITY";
    public int Seconds = 604800;
    NamedPipeServerStream? _served;
    int _tokens;

    public FakeDiscord()
    {
        NamedPipeServerStream Open() => new(Pipe + "0", PipeDirection.InOut, 5, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        // Open before anyone looks for it. On a busy machine the task below can start later than the link gives up.
        var next = Open();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                var p = next;
                await p.WaitForConnectionAsync();
                next = Open();
                _served = p;
                _ = Task.Run(async () =>
                {
                    try { await Serve(p); }
                    catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { }
                    p.Dispose();
                });
            }
        });
    }

    static async Task Send(Stream p, int kind, JsonObject m)
    {
        byte[] text = Encoding.UTF8.GetBytes(m.ToJsonString()), head = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(head, kind);
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(4), text.Length);
        await p.WriteAsync(head);
        await p.WriteAsync(text);
    }

    async Task Serve(Stream p)
    {
        bool known = false;
        var head = new byte[8];
        while (true)
        {
            await p.ReadExactlyAsync(head);
            var text = new byte[BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(4))];
            await p.ReadExactlyAsync(text);
            int kind = BinaryPrimitives.ReadInt32LittleEndian(head);
            var m = JsonNode.Parse(text)!;
            if (kind == 0)
            {
                if ((string?)m["client_id"] != "42")
                {
                    await Send(p, 2, new() { ["code"] = 4000, ["message"] = "Invalid Client ID" });
                    return;
                }
                await Send(p, 1, new() { ["cmd"] = "DISPATCH", ["evt"] = "READY", ["data"] = new JsonObject() });
                await Send(p, 3, new() { ["hello"] = 1 });
                continue;
            }
            if (kind == 4) { Ponged = true; continue; }
            string cmd = (string)m["cmd"]!;
            Asked.Enqueue(cmd);
            var a = m["args"]!;
            string? error = null;
            JsonObject data = [];
            if (cmd == "AUTHORIZE")
            {
                if (Refuse) error = "OAuth2 Error: access_denied";
                else data["code"] = "the-code";
            }
            else if (cmd == "AUTHENTICATE")
            {
                known = GoodToken.Length > 0 && (string?)a["access_token"] == GoodToken;
                if (!known) error = "Invalid token";
                data["user"] = new JsonObject { ["username"] = "tester" };
            }
            else if (!known) error = "Not authenticated or invalid scope";
            else if (cmd == "GET_VOICE_SETTINGS") data = new() { ["mute"] = Mute, ["deaf"] = Deaf, ["mode"] = new JsonObject { ["type"] = Mode } };
            else if (cmd == "SET_VOICE_SETTINGS") (Mute, Deaf, Mode) = ((bool?)a["mute"] ?? Mute, (bool?)a["deaf"] ?? Deaf, (string?)a["mode"]?["type"] ?? Mode);
            else if (cmd == "SELECT_VOICE_CHANNEL") InCall = a["channel_id"] != null;
            await Send(p, 1, new() { ["cmd"] = cmd, ["nonce"] = (string?)m["nonce"], ["evt"] = error == null ? null : "ERROR", ["data"] = error == null ? data : new JsonObject { ["code"] = 4000, ["message"] = error } });
        }
    }

    public void Break() => _served?.Dispose();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken stop)
    {
        Assert.Equal(DiscordLink.TokenUrl, r.RequestUri!.ToString());
        string body = await r.Content!.ReadAsStringAsync(stop);
        Posted.Add(body);
        if (!body.Contains("client_secret=secret")) return new(HttpStatusCode.Unauthorized) { Content = new StringContent("""{"error":"invalid_client"}""") };
        GoodToken = $"token{++_tokens}";
        return new() { Content = new StringContent($$"""{"access_token":"{{GoodToken}}","refresh_token":"refresh{{_tokens}}","expires_in":{{Seconds}}}""") };
    }
}

public class ConnectionTests
{
    static ConnectionStore Store(Action<ConnectionSettings> set)
    {
        var s = new ConnectionStore(Path.Combine(Directory.CreateTempSubdirectory().FullName, "c.dat"), b => b, b => b);
        s.Change(set);
        return s;
    }

    static MacroStep Obs(ObsAction a, string? target = null, Turn? turn = null) => new() { Kind = StepKind.Obs, Obs = a, Target = target, Turn = turn };
    static MacroStep Discord(DiscordAction a, Turn? turn = null) => new() { Kind = StepKind.Discord, Discord = a, Turn = turn };
    static async Task<string> Fails(Task t) => (await Assert.ThrowsAsync<InvalidOperationException>(() => t)).Message;

    [Fact]
    public async Task Obs_steps_do_what_they_say()
    {
        using var obs = new FakeObs();
        using var link = new ObsLink(Store(s => (s.ObsPort, s.ObsPassword) = (obs.Port, FakeObs.Password)));
        Assert.Equal("31.0.0", await link.Try());
        await link.Do(Obs(ObsAction.Scene, "Pause"), default);
        Assert.Equal("Pause", obs.Scene);
        Assert.Contains("\"Nowhere\" is not in OBS", await Fails(link.Do(Obs(ObsAction.Scene, "Nowhere"), default)));

        // Two at once turn it on and off again.
        await Task.WhenAll(link.Do(Obs(ObsAction.Sound, "Mic/Aux"), default), link.Do(Obs(ObsAction.Sound, "Mic/Aux"), default));
        Assert.Empty(obs.Muted);
        await link.Do(Obs(ObsAction.Sound, "Mic/Aux", Turn.Off), default);
        Assert.Contains("Mic/Aux", obs.Muted);
        await link.Do(Obs(ObsAction.Sound, "Mic/Aux", Turn.On), default);
        Assert.Empty(obs.Muted);

        await link.Do(Obs(ObsAction.Source, "Camera"), default);
        Assert.False(obs.CameraShown);
        await link.Do(Obs(ObsAction.Source, "Camera"), default);
        Assert.True(obs.CameraShown);
        Assert.Contains("not in the OBS scene \"Pause\"", await Fails(link.Do(Obs(ObsAction.Source, "Cat"), default)));

        await link.Do(Obs(ObsAction.Stream, null, Turn.On), default);
        await link.Do(Obs(ObsAction.Stream, null, Turn.On), default);
        Assert.True(obs.Streaming);
        await link.Do(Obs(ObsAction.Stream), default);
        Assert.False(obs.Streaming);
        Assert.Contains("replay buffer", await Fails(link.Do(Obs(ObsAction.SaveReplay), default)));

        Assert.Equal(["Game", "Pause"], await link.Scenes());
        Assert.Equal(["Mic/Aux"], await link.SoundInputs());
        Assert.Equal(["Camera in Pause"], await link.Sources(""));
        Assert.Equal(1, obs.Connections);
    }

    [Fact]
    public async Task Obs_comes_back_after_it_was_closed_and_problems_are_told()
    {
        using var obs = new FakeObs();
        var store = Store(s => (s.ObsPort, s.ObsPassword) = (obs.Port, "wrong"));
        using var link = new ObsLink(store);
        Assert.Contains("did not accept the password", await Fails(link.Try()));
        store.Change(s => s.ObsPassword = "");
        Assert.Contains("asks for a password", await Fails(link.Try()));
        store.Change(s => s.ObsPassword = FakeObs.Password);
        await link.Try();
        int before = obs.Connections;
        obs.Break();
        await Task.Delay(200);
        await link.Do(Obs(ObsAction.Scene, "Pause"), default);
        Assert.Equal((before + 1, "Pause"), (obs.Connections, obs.Scene));
        obs.Silent = true;
        Assert.Contains("in time", await Fails(link.Do(Obs(ObsAction.Scene, "Game"), default)));
        store.Change(s => s.ObsPort = 1);
        Assert.Contains("does not answer", await Fails(link.Try()));
    }

    [Fact]
    public void Obs_password_proof_and_own_settings()
    {
        // Made with openssl by the steps of the protocol document.
        Assert.Equal("1Ct943GAT+6YQUUX47Ia/ncufilbe6+oD6lY+5kaCu4=", ObsLink.Proof(FakeObs.Password, FakeObs.Salt, FakeObs.Challenge));
        string file = Path.GetTempFileName();
        File.WriteAllText(file, """{"server_enabled":true,"server_port":4460,"auth_required":true,"server_password":"abc"}""");
        Assert.Equal((true, 4460, "abc"), ObsLink.ReadOwnSettings(file));
        File.WriteAllText(file, "{");
        Assert.Null(ObsLink.ReadOwnSettings(file));
    }

    [Fact]
    public async Task Discord_asks_once_and_then_does_the_steps()
    {
        var discord = new FakeDiscord();
        var store = Store(s => { });
        using var http = new HttpClient(discord);
        var link = new DiscordLink(store, http, discord.Pipe);
        Assert.Contains("Connect Discord first", await Fails(link.Do(Discord(DiscordAction.Microphone), default)));
        store.Change(s => (s.DiscordId, s.DiscordSecret) = ("7", "bad"));
        Assert.Contains("Invalid Client ID", await Fails(link.Allow()));
        store.Change(s => s.DiscordId = "42");
        Assert.Contains("client secret", await Fails(link.Allow()));
        store.Change(s => s.DiscordSecret = "secret");
        discord.Refuse = true;
        Assert.Contains("did not give permission", await Fails(link.Allow()));
        discord.Refuse = false;
        Assert.Equal("tester", await link.Allow());
        Assert.True(discord.Ponged);

        await link.Do(Discord(DiscordAction.Microphone), default);
        Assert.True(discord.Mute);
        await link.Do(Discord(DiscordAction.Microphone), default);
        Assert.False(discord.Mute);
        await link.Do(Discord(DiscordAction.Deafen, Turn.On), default);
        Assert.True(discord.Deaf);
        // Talking needs hearing.
        await link.Do(Discord(DiscordAction.Microphone, Turn.On), default);
        Assert.Equal((false, false), (discord.Mute, discord.Deaf));
        await link.Do(Discord(DiscordAction.PushToTalk), default);
        Assert.Equal("PUSH_TO_TALK", discord.Mode);
        await link.Do(Discord(DiscordAction.Leave), default);
        Assert.False(discord.InCall);
        link.Dispose();

        // Another start of the program asks nothing, also after Discord was restarted.
        using var again = new DiscordLink(store, http, discord.Pipe);
        await again.Do(Discord(DiscordAction.Microphone), default);
        Assert.True(discord.Mute);
        discord.Break();
        await Task.Delay(200);
        await again.Do(Discord(DiscordAction.Microphone), default);
        Assert.False(discord.Mute);
        Assert.Equal(5, discord.Asked.Count(c => c == "AUTHORIZE") + discord.Posted.Count);

        await again.Forget();
        Assert.Null(store.Get().DiscordToken);
        Assert.Contains("Connect Discord first", await Fails(again.Do(Discord(DiscordAction.Microphone), default)));
    }

    [Fact]
    public async Task Discord_permission_is_renewed()
    {
        var discord = new FakeDiscord();
        var store = Store(s => (s.DiscordId, s.DiscordSecret, s.DiscordToken, s.DiscordRefresh, s.DiscordExpires) = ("42", "secret", "old", "older", DateTime.UtcNow.AddHours(1)));
        using var http = new HttpClient(discord);
        using (var link = new DiscordLink(store, http, discord.Pipe)) await link.Do(Discord(DiscordAction.Microphone), default);
        Assert.Contains("refresh_token=older", Assert.Single(discord.Posted));
        Assert.Equal(("token1", "refresh1"), (store.Get().DiscordToken, store.Get().DiscordRefresh));
        // Taken away on Discord's side before its time.
        discord.GoodToken = "";
        using (var link = new DiscordLink(store, http, discord.Pipe)) await link.Do(Discord(DiscordAction.Microphone), default);
        Assert.Equal(2, discord.Posted.Count);
        Assert.False(discord.Mute);
        using var closed = new DiscordLink(store, http, "nobody-here-");
        Assert.Contains("not open", await Fails(closed.Do(Discord(DiscordAction.Microphone), default)));
    }

    [Fact]
    public void Connections_are_kept_apart_from_the_settings()
    {
        string file = Path.Combine(Directory.CreateTempSubdirectory().FullName, "c.dat");
        static byte[] Turned(byte[] b) => [.. b.Select(x => (byte)(x ^ 255))];
        new ConnectionStore(file, Turned, Turned).Change(s => s.ObsPassword = "hidden");
        Assert.DoesNotContain("hidden", Encoding.UTF8.GetString(File.ReadAllBytes(file)));
        Assert.Equal("hidden", new ConnectionStore(file, Turned, Turned).Get().ObsPassword);
        var broken = new ConnectionStore(file, b => b, b => b);
        string? problem = null;
        broken.Problem += t => problem = t;
        Assert.Equal((4455, ""), (broken.Get().ObsPort, broken.Get().ObsPassword));
        Assert.NotNull(problem);
    }

    [Fact]
    public async Task A_button_mutes_without_a_macro()
    {
        using var obs = new FakeObs();
        using var link = new ObsLink(Store(s => (s.ObsPort, s.ObsPassword) = (obs.Port, FakeObs.Password)));
        var c = Config.Fresh();
        c.Current.ButtonsOf(DeviceIds.K95)["G1"] = new() { Kind = ActionKind.Step, Step = Obs(ObsAction.Sound, "Mic/Aux") };
        c = Config.Parse(c.ToJson());
        Assert.Equal("Mute or unmute Mic/Aux", MacroText.Describe(c, DeviceIds.K95, "G1", ""));
        using var player = new MacroPlayer(new FakeInput()) { Obs = link };
        player.Press("k95:G1", c.SetupFor(DeviceIds.K95).Buttons["G1"]!);
        await Wait.Until(() => obs.Muted.Contains("Mic/Aux"), "muting");
        string? failed = null;
        player.Failed += (_, why) => failed = why;
        player.Press("k95:G2", new() { Steps = [Discord(DiscordAction.Microphone)] });
        await Wait.Until(() => failed != null, "the reason");
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public async Task Obs_and_discord_are_set_up_and_given_to_a_button()
    {
        using var obs = new FakeObs();
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput());
        model.Connections.Change(s => (s.ObsPort, s.ObsPassword) = (obs.Port, FakeObs.Password));
        var w = new MainWindow(model) { Width = 1280, Height = 860 };
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => Showing(w), "the keyboard");
        OpenPart(w, "Home");
        Click(w, "Settings");
        w.GetVisualDescendants().OfType<TabItem>().First(t => t.Header as string == "Connections").IsSelected = true;
        Dispatcher.UIThread.RunJobs();
        Click(w, "Test");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Connected to OBS 31.0.0"); }, "OBS", 10); // the app itself gives OBS 5 seconds
        Shot(w, "95-connections");

        OpenPart(w, "DeviceMacro");
        var panel = w.Keyboard.Buttons;
        Choose(panel, "Discord", "Mute or unmute");
        Assert.Equal(DiscordAction.Microphone, model.Profile.ButtonsOf(DeviceIds.K95)["G1"].Step?.Discord);
        Choose(panel, "OBS", "Switch the scene…");
        var d = Asked<StepDialog>(w)!;
        Click(d, "Choose");
        var choose = d.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Choose");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return choose.IsEnabled; }, "the scenes");
        d.GetVisualDescendants().OfType<TextBox>().First().Text = "Pause";
        Shot(d, "96-obs-scene");
        Click(d, "OK");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Profile.ButtonsOf(DeviceIds.K95)["G1"].Step?.Target == "Pause"; }, "the scene");
        Assert.Equal("Scene Pause", MacroText.Describe(model.Config, DeviceIds.K95, "G1", ""));
        w.Close();
    }

    [AvaloniaFact]
    public void Every_obs_and_discord_step_has_words()
    {
        foreach (var c in StepCatalog.Groups.Where(g => g.Name is "OBS" or "Discord").SelectMany(g => g.Choices))
            foreach (Turn? t in new Turn?[] { null, Turn.On, Turn.Off })
            {
                var s = c.Make();
                s.Turn = t;
                Assert.DoesNotContain("Play or pause", MacroText.Describe(s));
                Assert.Equal(c.HasSettings, StepCatalog.HasSettings(s));
            }
    }
}
