using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DeviceMacro.Core;

/// <summary>What a macro step does in OBS.</summary>
public enum ObsAction { Scene, Sound, Source, Stream, Record, Pause, Replay, SaveReplay, Camera }

/// <summary>For steps that turn something on or off.</summary>
public enum Turn { Toggle, On, Off }

public interface IObsControl
{
    Task Do(MacroStep s, CancellationToken stop);
}

/// <summary>
/// Controls OBS Studio on this computer through the WebSocket server that is built into it (version 28 and newer).
/// It connects when it is first needed and stays connected.
/// </summary>
public sealed class ObsLink(ConnectionStore store) : IObsControl, IDisposable
{
    const int WrongPassword = 4009, Running = 500, NotRunning = 501, IsPaused = 502, NotPaused = 503, Disabled = 504, NotFound = 600;
    const int SoundCap = 2;
    static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    sealed class RequestException(int code, string text) : InvalidOperationException(text) { public int Code => code; }

    readonly SemaphoreSlim _one = new(1, 1);
    Wire? _wire;
    int _next;

    // --- the connection ----------------------------------------------------------------

    static async Task<JsonObject?> Read(ClientWebSocket socket, CancellationToken stop = default)
    {
        using var all = new MemoryStream();
        var part = new byte[8192];
        while (true)
        {
            var got = await socket.ReceiveAsync(part.AsMemory(), stop);
            if (got.MessageType == WebSocketMessageType.Close) return null;
            all.Write(part, 0, got.Count);
            if (got.EndOfMessage) return JsonNode.Parse(all.GetBuffer().AsSpan(0, (int)all.Length)) as JsonObject;
        }
    }

    static Task Write(ClientWebSocket socket, JsonObject m, CancellationToken stop = default) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(m.ToJsonString()), WebSocketMessageType.Text, true, stop);

    /// <summary>The answer that proves the password without sending it.</summary>
    internal static string Proof(string password, string salt, string challenge)
    {
        static string Hash(string s) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
        return Hash(Hash(password + salt) + challenge);
    }

    async Task<Wire> Connect(CancellationToken stop)
    {
        if (_wire is { Open: true } open) return open;
        _wire?.Dispose();
        _wire = null;
        var settings = store.Get();
        var socket = new ClientWebSocket();
        socket.Options.AddSubProtocol("obswebsocket.json");
        // It is on this computer, so never through a proxy.
        socket.Options.Proxy = null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(Limit);
        try
        {
            await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{settings.ObsPort}"), limit.Token);
            var hello = await Read(socket, limit.Token) ?? throw new WebSocketException("Closed");
            var identify = new JsonObject { ["rpcVersion"] = 1, ["eventSubscriptions"] = 0 };
            if (hello["d"]?["authentication"] is JsonObject asked)
            {
                if (settings.ObsPassword.Length == 0) throw new InvalidOperationException("OBS asks for a password. Give it in Settings > Connections on the home page.");
                identify["authentication"] = Proof(settings.ObsPassword, (string?)asked["salt"] ?? "", (string?)asked["challenge"] ?? "");
            }
            await Write(socket, new() { ["op"] = 1, ["d"] = identify }, limit.Token);
            if (await Read(socket, limit.Token) == null)
                throw new InvalidOperationException((int?)socket.CloseStatus == WrongPassword ? "OBS did not accept the password. Check it in Settings > Connections on the home page." : $"OBS refused the connection. {socket.CloseStatusDescription}".Trim());
        }
        catch (Exception e)
        {
            socket.Dispose();
            stop.ThrowIfCancellationRequested();
            if (e is WebSocketException or OperationCanceledException or JsonException)
                throw new InvalidOperationException("OBS does not answer. Open OBS, and switch on its WebSocket server under Tools > WebSocket Server Settings.");
            throw;
        }
        _wire = new Wire(() => Read(socket), m => Write(socket, m), m => (int?)m["op"] == 7 ? (string?)m["d"]?["requestId"] : null, socket, "OBS closed the connection.");
        _wire.Listen();
        return _wire;
    }

    /// <summary>One request of the OBS WebSocket protocol, and the data of its answer.</summary>
    async Task<JsonObject> Ask(string request, JsonObject? data, CancellationToken stop)
    {
        var wire = await Connect(stop);
        string id = $"{++_next}";
        var d = new JsonObject { ["requestType"] = request, ["requestId"] = id };
        if (data != null) d["requestData"] = data;
        JsonObject answer;
        try { answer = await wire.Ask(id, new() { ["op"] = 6, ["d"] = d }, Limit, stop); }
        catch (TimeoutException)
        {
            // It may be stuck, so the next time starts afresh.
            wire.Dispose();
            throw new InvalidOperationException("OBS did not answer in time.");
        }
        var status = answer["d"]?["requestStatus"];
        if ((bool?)status?["result"] != true) throw new RequestException((int?)status?["code"] ?? 0, $"OBS could not do it. {(string?)status?["comment"]}".Trim());
        return answer["d"]?["responseData"] as JsonObject ?? [];
    }

    /// <summary>One thing at a time, so that two quick presses turn something on and off again.</summary>
    async Task<T> Alone<T>(Func<Task<T>> work, CancellationToken stop)
    {
        await _one.WaitAsync(stop);
        try { return await work(); }
        finally { _one.Release(); }
    }

    // --- the steps ---------------------------------------------------------------------

    public Task Do(MacroStep s, CancellationToken stop) => Alone(async () =>
    {
        var turn = s.Turn ?? Turn.Toggle;
        string name = s.Target ?? "";
        switch (s.Obs ?? ObsAction.Scene)
        {
            case ObsAction.Scene:
                if (name.Length == 0) throw new InvalidOperationException("Choose which OBS scene to open.");
                await Named($"The scene \"{name}\" is not in OBS.", Ask("SetCurrentProgramScene", new() { ["sceneName"] = name }, stop));
                break;
            case ObsAction.Sound:
                if (name.Length == 0) throw new InvalidOperationException("Choose which sound of OBS to mute.");
                await Named($"The sound \"{name}\" is not in OBS.", turn == Turn.Toggle
                    ? Ask("ToggleInputMute", new() { ["inputName"] = name }, stop)
                    : Ask("SetInputMute", new() { ["inputName"] = name, ["inputMuted"] = turn == Turn.Off }, stop));
                break;
            case ObsAction.Source: await ShowSource(name, s.Title ?? "", turn, stop); break;
            case ObsAction.Stream: await Output(turn, "Stream", stop); break;
            case ObsAction.Record: await Output(turn, "Record", stop); break;
            case ObsAction.Replay: await Replay(Output(turn, "ReplayBuffer", stop)); break;
            case ObsAction.Camera: await Output(turn, "VirtualCam", stop); break;
            case ObsAction.SaveReplay: await Replay(Ask("SaveReplayBuffer", null, stop)); break;
            case ObsAction.Pause:
                try { await Ask(turn switch { Turn.On => "PauseRecord", Turn.Off => "ResumeRecord", _ => "ToggleRecordPause" }, null, stop); }
                catch (RequestException e) when (e.Code == IsPaused && turn == Turn.On || e.Code == NotPaused && turn == Turn.Off) { }
                catch (RequestException e) when (e.Code == NotRunning) { throw new InvalidOperationException("OBS is not recording, so there is nothing to pause."); }
                break;
        }
        return true;
    }, stop);

    static async Task Named(string missing, Task<JsonObject> ask)
    {
        try { await ask; }
        catch (RequestException e) when (e.Code == NotFound) { throw new InvalidOperationException(missing); }
    }

    /// <summary>Already being on when it is turned on is fine.</summary>
    async Task Output(Turn turn, string what, CancellationToken stop)
    {
        try { await Ask($"{turn switch { Turn.On => "Start", Turn.Off => "Stop", _ => "Toggle" }}{what}", null, stop); }
        catch (RequestException e) when (e.Code == Running && turn == Turn.On || e.Code == NotRunning && turn == Turn.Off) { }
    }

    static async Task Replay(Task work)
    {
        try { await work; }
        catch (RequestException e) when (e.Code == NotRunning) { throw new InvalidOperationException("The replay buffer of OBS is not running, so there is nothing to save."); }
        catch (RequestException e) when (e.Code is Disabled or 604) { throw new InvalidOperationException("The replay buffer is off in the output settings of OBS."); }
    }

    async Task<string> SceneNow(CancellationToken stop) => (string?)(await Ask("GetCurrentProgramScene", null, stop))["currentProgramSceneName"] ?? "";

    async Task ShowSource(string name, string scene, Turn turn, CancellationToken stop)
    {
        if (name.Length == 0) throw new InvalidOperationException("Choose which source of OBS to show or hide.");
        if (scene.Length == 0) scene = await SceneNow(stop);
        JsonObject Item(int id) => new() { ["sceneName"] = scene, ["sceneItemId"] = id };
        int id;
        try { id = (int?)(await Ask("GetSceneItemId", new() { ["sceneName"] = scene, ["sourceName"] = name }, stop))["sceneItemId"] ?? 0; }
        catch (RequestException e) when (e.Code == NotFound) { throw new InvalidOperationException($"The source \"{name}\" is not in the OBS scene \"{scene}\"."); }
        bool on = turn == Turn.On || turn == Turn.Toggle && (bool?)(await Ask("GetSceneItemEnabled", Item(id), stop))["sceneItemEnabled"] != true;
        var set = Item(id);
        set["sceneItemEnabled"] = on;
        await Ask("SetSceneItemEnabled", set, stop);
    }

    /// <summary>Whether what the key turns on or off is on now: a sound that is muted, a source that is hidden and a scene that is open count as on.</summary>
    public Task<bool?> StateOf(DeckWatch w, CancellationToken stop) => Alone<bool?>(async () =>
    {
        async Task<bool> Runs(string what) => (bool?)(await Ask($"Get{what}Status", null, stop))["outputActive"] == true;
        switch (w.Obs)
        {
            case ObsAction.Scene: return await SceneNow(stop) == w.Name;
            case ObsAction.Sound: return (bool?)(await Ask("GetInputMute", new() { ["inputName"] = w.Name }, stop))["inputMuted"];
            case ObsAction.Source:
                string scene = w.Scene.Length > 0 ? w.Scene : await SceneNow(stop);
                int id = (int?)(await Ask("GetSceneItemId", new() { ["sceneName"] = scene, ["sourceName"] = w.Name }, stop))["sceneItemId"] ?? 0;
                return (bool?)(await Ask("GetSceneItemEnabled", new() { ["sceneName"] = scene, ["sceneItemId"] = id }, stop))["sceneItemEnabled"] == false;
            case ObsAction.Stream: return await Runs("Stream");
            case ObsAction.Record: return await Runs("Record");
            case ObsAction.Pause: return (bool?)(await Ask("GetRecordStatus", null, stop))["outputPaused"];
            case ObsAction.Replay: return await Runs("ReplayBuffer");
            case ObsAction.Camera: return await Runs("VirtualCam");
            default: return null;
        }
    }, stop);

    // --- names to choose from ----------------------------------------------------------

    static List<string> Names(JsonNode? list, string name, Func<JsonNode, bool>? which = null) =>
        [.. (list as JsonArray ?? []).OfType<JsonNode>().Where(n => which?.Invoke(n) != false).Select(n => (string?)n[name]).OfType<string>()];

    /// <summary>In the order of OBS, which gives the lowest one first.</summary>
    public Task<List<string>> Scenes(CancellationToken stop = default) =>
        Alone(async () => Enumerable.Reverse(Names((await Ask("GetSceneList", null, stop))["scenes"], "sceneName")).ToList(), stop);

    /// <summary>What can be muted. Older versions of OBS do not tell what has a sound, and give everything.</summary>
    public Task<List<string>> SoundInputs(CancellationToken stop = default) =>
        Alone(async () => Names((await Ask("GetInputList", null, stop))["inputs"], "inputName", n => n["inputKindCaps"] is not { } caps || ((long)caps & SoundCap) != 0), stop);

    /// <param name="scene">Empty for the scene that is open in OBS.</param>
    public Task<List<string>> Sources(string scene, CancellationToken stop = default) => Alone(async () =>
    {
        if (scene.Length == 0) scene = await SceneNow(stop);
        return Enumerable.Reverse(Names((await Ask("GetSceneItemList", new() { ["sceneName"] = scene }, stop))["sceneItems"], "sourceName")).Distinct().ToList();
    }, stop);

    /// <summary>Connects with the settings as they are now, and returns the version of OBS.</summary>
    public Task<string> Try(CancellationToken stop = default) => Alone(async () =>
    {
        _wire?.Dispose();
        return (string?)(await Ask("GetVersion", null, stop))["obsVersion"] ?? "";
    }, stop);

    /// <summary>The port and password in the settings file of OBS, or null when OBS has none yet.</summary>
    public static (bool On, int Port, string Password)? ReadOwnSettings(string file)
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(file)) is not JsonObject o) return null;
            return ((bool?)o["server_enabled"] == true, (int?)o["server_port"] ?? ConnectionSettings.UsualPort, (bool?)o["auth_required"] == false ? "" : (string?)o["server_password"] ?? "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException) { return null; }
    }

    public void Dispose() => _wire?.Dispose();
}
