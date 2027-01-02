using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DeviceMacro.Core;

/// <summary>What a macro step does in Discord.</summary>
public enum DiscordAction { Microphone, Deafen, PushToTalk, Leave }

public interface IDiscordControl
{
    Task Do(MacroStep s, CancellationToken stop);
}

/// <summary>
/// Controls the Discord program on this computer through its own local connection (RPC). Discord wants an application
/// of the person's own for this, and asks the person once whether it may be used.
/// It connects when it is first needed and stays connected, because Discord takes the changes back when the connection ends.
/// </summary>
public sealed class DiscordLink(ConnectionStore store, HttpClient http, string pipe = "discord-ipc-") : IDiscordControl, IDisposable
{
    public const string TokenUrl = "https://discord.com/api/oauth2/token";
    const int Handshake = 0, Frame = 1, CloseIt = 2, Ping = 3, Pong = 4, MostBytes = 16_000_000;
    static readonly TimeSpan Limit = TimeSpan.FromSeconds(5), PersonLimit = TimeSpan.FromMinutes(3);

    /// <summary>Discord does not accept the token.</summary>
    sealed class TokenException(string text) : InvalidOperationException(text);

    readonly SemaphoreSlim _one = new(1, 1);
    Wire? _wire;
    bool _ready;

    // --- the connection ----------------------------------------------------------------

    /// <summary>Messages with a kind and a length in front of them.</summary>
    sealed class Frames(Stream stream) : IDisposable
    {
        readonly SemaphoreSlim _write = new(1, 1);
        /// <summary>Why Discord closed the connection.</summary>
        public string? Reason;

        public async Task Write(int kind, JsonObject m)
        {
            byte[] text = Encoding.UTF8.GetBytes(m.ToJsonString()), all = new byte[8 + text.Length];
            BinaryPrimitives.WriteInt32LittleEndian(all, kind);
            BinaryPrimitives.WriteInt32LittleEndian(all.AsSpan(4), text.Length);
            text.CopyTo(all, 8);
            await _write.WaitAsync();
            try
            {
                await stream.WriteAsync(all);
                await stream.FlushAsync();
            }
            finally { _write.Release(); }
        }

        public async Task<JsonObject?> Read()
        {
            var head = new byte[8];
            while (true)
            {
                try { await stream.ReadExactlyAsync(head); }
                catch (EndOfStreamException) { return null; }
                int kind = BinaryPrimitives.ReadInt32LittleEndian(head), length = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(4));
                if (length is < 0 or > MostBytes) return null;
                var text = new byte[length];
                await stream.ReadExactlyAsync(text);
                var m = length == 0 ? null : JsonNode.Parse(text) as JsonObject;
                if (kind == Frame && m != null) return m;
                // Not waited for: a pipe can be without a buffer, and if both sides only wrote, neither would read.
                if (kind == Ping) _ = Write(Pong, m ?? []).ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                if (kind != CloseIt) continue;
                Reason = (string?)m?["message"];
                return null;
            }
        }

        public void Dispose() => stream.Dispose();
    }

    /// <summary>Connected, but Discord does not know yet who asks.</summary>
    async Task<Wire> Connect(ConnectionSettings s, CancellationToken stop)
    {
        if (_wire is { Open: true } open) return open;
        Drop();
        if (s.DiscordId.Length == 0) throw new InvalidOperationException("Connect Discord first, in Settings > Connections on the home page.");
        // Each program of the Discord family that is open has the next number.
        for (int i = 0; i < 10; i++)
        {
            var stream = new NamedPipeClientStream(".", pipe + i, PipeDirection.InOut, PipeOptions.Asynchronous);
            try { await stream.ConnectAsync(100, stop); }
            catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
            {
                stream.Dispose();
                continue;
            }
            catch
            {
                stream.Dispose();
                throw;
            }
            var frames = new Frames(stream);
            JsonObject? ready;
            try
            {
                await frames.Write(Handshake, new() { ["v"] = 1, ["client_id"] = s.DiscordId });
                ready = await frames.Read().WaitAsync(Limit, stop);
            }
            catch (Exception e)
            {
                frames.Dispose();
                if (e is TimeoutException or IOException or JsonException) throw new InvalidOperationException("Discord does not answer. If it was just opened, try again in a moment.");
                throw;
            }
            if ((string?)ready?["evt"] != "READY")
            {
                frames.Dispose();
                throw new InvalidOperationException($"Discord refused the connection. {frames.Reason ?? (string?)ready?["data"]?["message"]}".Trim());
            }
            _wire = new Wire(frames.Read, m => frames.Write(Frame, m), m => (string?)m["nonce"], frames, "Discord closed the connection.");
            _wire.Listen();
            return _wire;
        }
        throw new InvalidOperationException("Discord is not open on this computer.");
    }

    void Drop()
    {
        _wire?.Dispose();
        (_wire, _ready) = (null, false);
    }

    /// <summary>One command, and the data of its answer.</summary>
    async Task<JsonObject> Ask(Wire wire, string command, JsonObject args, TimeSpan limit, CancellationToken stop)
    {
        string id = Guid.NewGuid().ToString();
        JsonObject answer;
        try { answer = await wire.Ask(id, new() { ["cmd"] = command, ["args"] = args, ["nonce"] = id }, limit, stop); }
        catch (TimeoutException)
        {
            Drop();
            throw new InvalidOperationException(command == "AUTHORIZE" ? "Nobody answered Discord's question in time." : "Discord did not answer in time.");
        }
        if ((string?)answer["evt"] != "ERROR") return answer["data"] as JsonObject ?? [];
        string why = (string?)answer["data"]?["message"] ?? "";
        if (command == "AUTHENTICATE") throw new TokenException(why);
        throw new InvalidOperationException(command == "AUTHORIZE" ? $"Discord did not give permission. {why}".Trim() : $"Discord could not do it. {why}".Trim());
    }

    // --- the permission ----------------------------------------------------------------

    /// <summary>Gets a token for the code that Discord gave, or a new one before the old one ends.</summary>
    async Task<ConnectionSettings> GetToken(ConnectionSettings s, string grant, string field, string value, CancellationToken stop)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = grant, [field] = value, ["client_id"] = s.DiscordId, ["client_secret"] = s.DiscordSecret });
        JsonObject? got;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromSeconds(20));
            using var reply = await http.PostAsync(TokenUrl, form, limit.Token);
            got = JsonNode.Parse(await reply.Content.ReadAsStringAsync(limit.Token)) as JsonObject;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or OperationCanceledException)
        {
            stop.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Discord's website could not be reached.");
        }
        if ((string?)got?["access_token"] is not { Length: > 0 } token)
        {
            string error = (got?["error"] as JsonValue)?.ToString() ?? "";
            if (error == "invalid_client") throw new InvalidOperationException("Discord did not accept the client secret. Copy it again from the OAuth2 page of your application.");
            throw new TokenException($"Discord did not give access. {error}".Trim());
        }
        store.Change(now =>
        {
            now.DiscordToken = token;
            now.DiscordRefresh = (string?)got["refresh_token"];
            now.DiscordExpires = DateTime.UtcNow.AddSeconds((long?)got["expires_in"] ?? 0);
        });
        return store.Get();
    }

    static JsonObject Token(ConnectionSettings s) => new() { ["access_token"] = s.DiscordToken };
    static string NameOf(JsonObject login) => (string?)login["user"]?["global_name"] ?? (string?)login["user"]?["username"] ?? "";

    /// <summary>Asks the person in Discord for permission, and keeps it. Returns the name of the person's account.</summary>
    public Task<string> Allow(CancellationToken stop = default) => Alone(async () =>
    {
        Drop();
        var s = store.Get();
        if (s.DiscordId.Length == 0 || s.DiscordSecret.Length == 0) throw new InvalidOperationException("Fill in the client ID and the client secret first.");
        var wire = await Connect(s, stop);
        var allowed = await Ask(wire, "AUTHORIZE", new() { ["client_id"] = s.DiscordId, ["scopes"] = new JsonArray("rpc", "identify") }, PersonLimit, stop);
        s = await GetToken(s, "authorization_code", "code", (string?)allowed["code"] ?? "", stop);
        var login = await Ask(wire, "AUTHENTICATE", Token(s), Limit, stop);
        _ready = true;
        return NameOf(login);
    }, stop);

    /// <summary>Forgets the permission on this computer.</summary>
    public Task Forget() => Alone(() =>
    {
        Drop();
        store.Change(s => (s.DiscordId, s.DiscordSecret, s.DiscordToken, s.DiscordRefresh) = ("", "", null, null));
        return Task.FromResult(true);
    }, default);

    /// <summary>Connected and allowed.</summary>
    async Task<Wire> LogIn(CancellationToken stop)
    {
        if (_ready && _wire is { Open: true } open) return open;
        var s = store.Get();
        if (s.DiscordToken == null) throw new InvalidOperationException("Connect Discord first, in Settings > Connections on the home page.");
        var wire = await Connect(s, stop);
        try
        {
            bool renewed = false;
            if (s.DiscordRefresh != null && s.DiscordExpires < DateTime.UtcNow.AddDays(1))
            {
                renewed = true;
                try { s = await GetToken(s, "refresh_token", "refresh_token", s.DiscordRefresh, stop); }
                // The old one may still do for now.
                catch (InvalidOperationException) when (s.DiscordExpires > DateTime.UtcNow) { }
            }
            try { await Ask(wire, "AUTHENTICATE", Token(s), Limit, stop); }
            catch (TokenException) when (!renewed && s.DiscordRefresh != null)
            {
                s = await GetToken(s, "refresh_token", "refresh_token", s.DiscordRefresh, stop);
                await Ask(wire, "AUTHENTICATE", Token(s), Limit, stop);
            }
        }
        catch (TokenException) { throw new InvalidOperationException("Discord's permission has ended. Press Connect again in Settings > Connections on the home page."); }
        _ready = true;
        return wire;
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
        var wire = await LogIn(stop);
        var action = s.Discord ?? DiscordAction.Microphone;
        if (action == DiscordAction.Leave)
        {
            await Ask(wire, "SELECT_VOICE_CHANNEL", new() { ["channel_id"] = null, ["force"] = true }, Limit, stop);
            return true;
        }
        var now = await Ask(wire, "GET_VOICE_SETTINGS", [], Limit, stop);
        bool deaf = (bool?)now["deaf"] == true, muted = (bool?)now["mute"] == true || deaf, push = (string?)now["mode"]?["type"] == "PUSH_TO_TALK";
        bool On(bool before) => s.Turn switch { Turn.On => true, Turn.Off => false, _ => !before };
        var change = new JsonObject();
        if (action == DiscordAction.Microphone)
        {
            bool heard = On(!muted);
            change["mute"] = !heard;
            // As in Discord itself, nobody talks without hearing the others.
            if (heard && deaf) change["deaf"] = false;
        }
        else if (action == DiscordAction.Deafen) change["deaf"] = On(deaf);
        else change["mode"] = new JsonObject { ["type"] = On(push) ? "PUSH_TO_TALK" : "VOICE_ACTIVITY" };
        await Ask(wire, "SET_VOICE_SETTINGS", change, Limit, stop);
        return true;
    }, stop);

    /// <summary>Whether the microphone is muted, the sound is off or push to talk is on, as Discord has it now.</summary>
    public Task<bool?> StateOf(DeckWatch w, CancellationToken stop) => Alone<bool?>(async () =>
    {
        var now = await Ask(await LogIn(stop), "GET_VOICE_SETTINGS", [], Limit, stop);
        bool deaf = (bool?)now["deaf"] == true;
        return w.Discord switch
        {
            DiscordAction.Microphone => deaf || (bool?)now["mute"] == true,
            DiscordAction.Deafen => deaf,
            DiscordAction.PushToTalk => (string?)now["mode"]?["type"] == "PUSH_TO_TALK",
            _ => null
        };
    }, stop);

    public void Dispose() => _wire?.Dispose();
}
