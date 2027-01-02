using System.IO.Pipes;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DeviceMacro.Core;

/// <summary>What Claude Code asks permission for.</summary>
/// <param name="What">In a few words, such as "Bash: npm test".</param>
public sealed record ClaudeQuestion(string What, string Folder, DateTime Since);

/// <summary>How much of the limits is used, in percent, and when they start over.</summary>
public sealed record ClaudeLimits(double? FiveHours, DateTimeOffset? FiveHoursEnd, double? Week, DateTimeOffset? WeekEnd)
{
    public static ClaudeLimits? Read(JsonNode? status)
    {
        if (status?["rate_limits"] is not JsonObject limits) return null;
        static (double?, DateTimeOffset?) One(JsonNode? n) => ((double?)n?["used_percentage"], n?["resets_at"] is { } at ? DateTimeOffset.FromUnixTimeSeconds((long)(double)at) : null);
        var ((five, fiveEnd), (week, weekEnd)) = (One(limits["five_hour"]), One(limits["seven_day"]));
        return five == null && week == null ? null : new(five, fiveEnd, week, weekEnd);
    }
}

/// <summary>
/// Claude Code starts this program with "--claude-ask" when it asks for permission and with "--claude-status" when it draws its status line,
/// and those give the message to the app that is open through a pipe of Windows. Nothing goes to the network.
/// </summary>
public static class ClaudeHook
{
    public const string Ask = "--claude-ask", Status = "--claude-status";
    public static string PipeName => $"DeviceMacro.Claude.{Environment.UserName}";
    /// <summary>How long a key has time to answer. After that Claude Code asks in its own window, as always.</summary>
    public const int AnswerMs = 60_000;
    const int MostBytes = 4_000_000;

    /// <summary>What Claude Code starts. Whatever goes wrong, it prints nothing and Claude Code goes on by itself.</summary>
    public static void Run(string what, Stream input, Stream output, string? pipe = null)
    {
        try
        {
            using var all = new MemoryStream();
            input.CopyTo(all);
            string message = Encoding.UTF8.GetString(all.ToArray()).TrimStart('\uFEFF');
            string answer = "";
            try { answer = Send(what, message, pipe ?? PipeName); }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException) { }
            if (what == Status) answer = StatusLine(JsonNode.Parse(message));
            output.Write(Encoding.UTF8.GetBytes(answer));
            output.Flush();
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or FormatException) { }
    }

    static string Send(string what, string message, string pipe)
    {
        using var to = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
        to.Connect(300);
        Write(to, $"{what}\n{message}");
        return Read(to);
    }

    internal static void Write(Stream to, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        to.Write(BitConverter.GetBytes(bytes.Length));
        to.Write(bytes);
        to.Flush();
    }

    internal static string Read(Stream from)
    {
        var head = new byte[4];
        from.ReadExactly(head);
        int length = BitConverter.ToInt32(head);
        if (length is < 0 or > MostBytes) throw new IOException("The message is too long.");
        var text = new byte[length];
        from.ReadExactly(text);
        return Encoding.UTF8.GetString(text);
    }

    internal static string StatusLine(JsonNode? status)
    {
        var parts = new List<string>();
        if ((string?)status?["model"]?["display_name"] is { Length: > 0 } model) parts.Add(model);
        if (ClaudeLimits.Read(status) is { } l)
        {
            if (l.FiveHours is { } five) parts.Add($"5 h {five:0}%");
            if (l.Week is { } week) parts.Add($"week {week:0}%");
        }
        return string.Join(" | ", parts);
    }

    internal static string Decision(bool allow) => new JsonObject
    {
        ["hookSpecificOutput"] = new JsonObject
        {
            ["hookEventName"] = "PermissionRequest",
            ["decision"] = allow ? new JsonObject { ["behavior"] = "allow" } : new JsonObject { ["behavior"] = "deny", ["message"] = "The person pressed Deny on their device." }
        }
    }.ToJsonString();
}

/// <summary>Listens to what Claude Code tells, and lets keys answer it.</summary>
public sealed class ClaudeLink : IDisposable
{
    /// <summary>A key that is pressed just when a question comes was not meant for it.</summary>
    internal const int TooSoonMs = 600;
    /// <summary>These want more than a yes or no.</summary>
    static readonly string[] NotByKey = ["AskUserQuestion", "ExitPlanMode"];

    sealed class Waiting(ClaudeQuestion question)
    {
        public readonly ClaudeQuestion Question = question;
        public readonly long Since = Environment.TickCount64;
        public readonly TaskCompletionSource<bool?> Answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    readonly string _pipe;
    readonly Lock _lock = new();
    readonly List<Waiting> _waiting = [];
    readonly CancellationTokenSource _quit = new();
    bool _started;

    public ClaudeLink(string? pipe = null) => _pipe = pipe ?? ClaudeHook.PipeName;

    /// <summary>Without a key that answers, Claude Code asks by itself at once.</summary>
    public Func<bool> HasKeys { get; set; } = () => true;
    public ClaudeLimits? Limits { get; private set; }
    public event Action? Changed;

    /// <summary>The question that came first and waits for an answer.</summary>
    public ClaudeQuestion? Question { get { lock (_lock) return _waiting.FirstOrDefault()?.Question; } }

    public void Start()
    {
        lock (_lock)
        {
            if (_started) return;
            _started = true;
        }
        _ = Task.Run(Listen);
    }

    /// <summary>Answers the first question. False when none waits, or it has only just come.</summary>
    public bool Answer(bool allow)
    {
        lock (_lock)
        {
            if (_waiting.FirstOrDefault() is not { } first || Environment.TickCount64 - first.Since < TooSoonMs) return false;
            _waiting.Remove(first);
            first.Answer.TrySetResult(allow);
        }
        Changed?.Invoke();
        return true;
    }

    async Task Listen()
    {
        while (!_quit.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = new(_pipe, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_quit.Token);
                var one = pipe;
                _ = Task.Run(() => Serve(one));
            }
            catch (OperationCanceledException) { pipe?.Dispose(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                pipe?.Dispose();
                try { await Task.Delay(2000, _quit.Token); }
                catch (OperationCanceledException) { }
            }
        }
    }

    async Task Serve(NamedPipeServerStream pipe)
    {
        using var _ = pipe;
        try
        {
            string all = ClaudeHook.Read(pipe);
            int cut = all.IndexOf('\n');
            if (cut < 0) return;
            var message = JsonNode.Parse(all[(cut + 1)..]);
            if (all[..cut] == ClaudeHook.Status)
            {
                if (ClaudeLimits.Read(message) is { } limits)
                {
                    Limits = limits;
                    Changed?.Invoke();
                }
                ClaudeHook.Write(pipe, "");
            }
            else ClaudeHook.Write(pipe, await Decide(message) is { } allow ? ClaudeHook.Decision(allow) : "");
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or FormatException or ObjectDisposedException) { }
    }

    async Task<bool?> Decide(JsonNode? m)
    {
        string tool = (string?)m?["tool_name"] ?? "";
        if (tool.Length == 0 || NotByKey.Contains(tool) || !HasKeys()) return null;
        var one = new Waiting(new(Describe(tool, m?["tool_input"]), ((string?)m?["cwd"] ?? "").Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).LastOrDefault(""), DateTime.Now));
        lock (_lock) _waiting.Add(one);
        Changed?.Invoke();
        try { return await one.Answer.Task.WaitAsync(TimeSpan.FromMilliseconds(ClaudeHook.AnswerMs), _quit.Token); }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException) { return null; }
        finally
        {
            lock (_lock) _waiting.Remove(one);
            Changed?.Invoke();
        }
    }

    internal static string Describe(string tool, JsonNode? input)
    {
        string? about = new[] { "command", "file_path", "url", "query", "pattern", "description" }.Select(k => input is JsonObject o && o[k] is JsonValue v && v.TryGetValue(out string? s) ? k == "file_path" ? Path.GetFileName(s.Replace('\\', '/')) : s : null).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
        return about == null ? tool : $"{tool}: {about.ReplaceLineEndings(" ")}";
    }

    /// <summary>What a key shows.</summary>
    public DeckFact Fact(ClaudeKey key)
    {
        if (key is ClaudeKey.Allow or ClaudeKey.Deny)
            return Question is { } q ? new(key == ClaudeKey.Allow ? $"Allow\n{q.What}" : "Deny", true) : new(key == ClaudeKey.Allow ? "Allow" : "Deny");
        var l = Limits;
        var (used, end) = key == ClaudeKey.Week ? (l?.Week, l?.WeekEnd) : (l?.FiveHours, l?.FiveHoursEnd);
        // The window has started over since it was told.
        if (end < DateTimeOffset.Now) used = null;
        string name = key == ClaudeKey.Week ? "week" : "5 h";
        return new(used is { } u ? $"{u:0}%\n{name}" : $"–\n{name}", used >= 80);
    }

    public void Dispose() => _quit.Cancel();
}

/// <summary>Adds this program to the person's settings of Claude Code, and takes it out again. Everything else in the file stays.</summary>
public sealed class ClaudeSettings(string file, string program)
{
    public static string UsualFile => Path.Combine(Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } own ? own : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude"), "settings.json");

    static readonly JsonSerializerOptions Nice = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    JsonObject Load()
    {
        if (!File.Exists(file)) return [];
        string text = File.ReadAllText(file);
        try { return text.Trim().Length == 0 ? [] : JsonNode.Parse(text) as JsonObject ?? throw new InvalidOperationException($"The settings of Claude Code in {file} are not in the form that was expected, so they were not changed."); }
        catch (JsonException) { throw new InvalidOperationException($"The settings of Claude Code in {file} could not be read, so they were not changed."); }
    }

    static bool IsOurs(JsonNode? hook) => hook is JsonObject h && (h["args"] as JsonArray)?.Any(a => (string?)a == ClaudeHook.Ask) == true;
    static bool IsOurLine(JsonNode? line) => ((string?)line?["command"])?.Contains(ClaudeHook.Status) == true;

    public bool IsConnected
    {
        get
        {
            try { return (Load()["hooks"]?["PermissionRequest"] as JsonArray)?.Any(g => (g?["hooks"] as JsonArray)?.Any(IsOurs) == true) == true; }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { return false; }
        }
    }

    /// <summary>Returns false when the person has a status line of their own, which stays. Then the keys can't show how much is used.</summary>
    public bool Connect()
    {
        var all = Load();
        TakeOut(all);
        if (all["hooks"] is not JsonObject hooks) all["hooks"] = hooks = [];
        if (hooks["PermissionRequest"] is not JsonArray asks) hooks["PermissionRequest"] = asks = [];
        asks.Add((JsonNode)new JsonObject
        {
            ["matcher"] = "*",
            ["hooks"] = new JsonArray(new JsonObject { ["type"] = "command", ["command"] = program, ["args"] = new JsonArray(ClaudeHook.Ask), ["timeout"] = ClaudeHook.AnswerMs / 1000 + 15, ["onFailure"] = "continue" })
        });
        bool free = all["statusLine"] == null;
        // Forward slashes, because Git Bash would eat the others.
        if (free) all["statusLine"] = new JsonObject { ["type"] = "command", ["command"] = $"\"{program.Replace('\\', '/')}\" {ClaudeHook.Status}" };
        Save(all);
        return free;
    }

    public void Disconnect()
    {
        var all = Load();
        TakeOut(all);
        Save(all);
    }

    static void TakeOut(JsonObject all)
    {
        if (IsOurLine(all["statusLine"])) all.Remove("statusLine");
        if (all["hooks"] is not JsonObject hooks || hooks["PermissionRequest"] is not JsonArray asks) return;
        foreach (var group in asks.ToList())
            if (group?["hooks"] is JsonArray list && list.Any(IsOurs))
            {
                foreach (var h in list.Where(IsOurs).ToList()) list.Remove(h);
                if (list.Count == 0) asks.Remove(group);
            }
        if (asks.Count == 0) hooks.Remove("PermissionRequest");
        if (hooks.Count == 0) all.Remove("hooks");
    }

    void Save(JsonObject all)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        // The file as it was before the first change.
        string kept = file + ".before-devicemacro";
        if (File.Exists(file) && !File.Exists(kept)) File.Copy(file, kept);
        SafeFile.Write(file, all.ToJsonString(Nice));
    }
}
