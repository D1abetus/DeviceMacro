using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DeviceMacro.Core;

/// <summary>What goes along with a message.</summary>
public enum Attachment { None, Screen, Window, File }

/// <summary>A channel of Discord that messages can be sent to. Anyone who has the address can write there, so it is kept like a password.</summary>
public sealed class DiscordChannel
{
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
}

/// <summary>The person's own e-mail account, which messages are sent from.</summary>
public sealed class MailAccount
{
    public const int UsualPort = 587;
    public string Address { get; set; } = "";
    public string Password { get; set; } = "";
    public string Server { get; set; } = "";
    public int Port { get; set; } = UsualPort;
}

/// <summary>Sends messages to Discord and by e-mail for macros. Nothing goes anywhere before a macro or the Test button sends something.</summary>
/// <param name="secure">Off only in tests, whose server is on the same computer.</param>
public sealed class Messages(ConnectionStore store, HttpClient http, bool secure = true)
{
    /// <summary>The longest text and the biggest file that Discord takes.</summary>
    public const int MostLetters = 2000, MostForDiscord = 10_000_000, MostForMail = 20_000_000;

    /// <summary>A loop without waits must not fill a channel or a mailbox.</summary>
    static readonly TimeSpan Between = TimeSpan.FromSeconds(1);
    readonly SemaphoreSlim _one = new(1, 1);
    readonly ConcurrentDictionary<string, long> _sent = [];

    async Task Pace(string where, CancellationToken stop)
    {
        if (_sent.TryGetValue(where, out long last) && Between - TimeSpan.FromMilliseconds(Environment.TickCount64 - last) is { Ticks: > 0 } left) await Task.Delay(left, stop);
        _sent[where] = Environment.TickCount64;
    }

    /// <summary>Whether this is the address of a webhook of Discord. The text goes nowhere else.</summary>
    public static bool IsWebhook(string? address) => Uri.TryCreate((address ?? "").Trim(), UriKind.Absolute, out var u) && u.Scheme == "https" && u.IsDefaultPort && u.UserInfo.Length == 0
        && u.Host.ToLowerInvariant() is "discord.com" or "discordapp.com" or "ptb.discord.com" or "canary.discord.com"
        && u.AbsolutePath.StartsWith("/api/") && u.AbsolutePath.Split('/') is var parts && Array.IndexOf(parts, "webhooks") is > 0 and var at && parts.Length == at + 3 && parts[^1].Length > 20;

    public async Task ToDiscord(string? channel, string text, (string Name, byte[] Data)? file, CancellationToken stop)
    {
        string name = (channel ?? "").Trim();
        var to = store.Get().Channels.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(name.Length == 0 ? "No channel of Discord is chosen." : $"The Discord channel \"{name}\" is not on this computer. Add it in the step's settings.");
        if (!IsWebhook(to.Address)) throw new InvalidOperationException($"The address of the channel \"{name}\" is not a webhook of Discord.");
        if (text.Trim().Length == 0 && file == null) throw new InvalidOperationException("There is nothing to send to Discord.");
        if (text.Length > MostLetters) throw new InvalidOperationException($"The text is too long. Discord takes {MostLetters} letters in one message.");
        if (file?.Data.Length > MostForDiscord) throw new InvalidOperationException("The file is too big. Discord takes 10 MB in one message.");
        await _one.WaitAsync(stop);
        try
        {
            await Pace("discord", stop);
            for (int attempt = 0; ; attempt++)
            {
                using var form = new MultipartFormDataContent { { new StringContent(new JsonObject { ["content"] = text }.ToJsonString(), Encoding.UTF8, "application/json"), "payload_json" } };
                if (file is var (title, data)) form.Add(new ByteArrayContent(data) { Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") } }, "files[0]", title);
                HttpResponseMessage answer;
                try { answer = await http.PostAsync(to.Address.Trim(), form, stop); }
                // The address must not come to the log, so the reason is told without it.
                catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !stop.IsCancellationRequested) { throw new InvalidOperationException("Discord did not answer. Check the internet connection."); }
                using (answer)
                {
                    if (answer.IsSuccessStatusCode) return;
                    if (answer.StatusCode == HttpStatusCode.TooManyRequests && attempt < 2)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(answer.Headers.RetryAfter?.Delta?.TotalSeconds ?? 2, 1, 30)), stop);
                        continue;
                    }
                    throw new InvalidOperationException(answer.StatusCode switch
                    {
                        HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => $"Discord does not know the address of the channel \"{name}\" any more. Make a new webhook there and add the channel again.",
                        HttpStatusCode.RequestEntityTooLarge => "The file is too big for Discord.",
                        HttpStatusCode.TooManyRequests => "Discord does not take more messages right now.",
                        _ => $"Discord did not take the message ({(int)answer.StatusCode})."
                    });
                }
            }
        }
        finally { _one.Release(); }
    }

    /// <summary>The servers of common e-mail services, by what comes after @.</summary>
    public static string? ServerOf(string address) => address[(address.LastIndexOf('@') + 1)..].Trim().ToLowerInvariant() switch
    {
        "gmail.com" or "googlemail.com" => "smtp.gmail.com",
        "icloud.com" or "me.com" or "mac.com" => "smtp.mail.me.com",
        "yahoo.com" or "yahoo.co.uk" or "ymail.com" => "smtp.mail.yahoo.com",
        "fastmail.com" => "smtp.fastmail.com",
        "gmx.com" or "gmx.net" => "mail.gmx.com",
        _ => null
    };

    static List<MailAddress> Receivers(string? to)
    {
        List<MailAddress> all = [];
        foreach (string one in (to ?? "").Split([',', ';', '\n', '\r'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            all.Add(MailAddress.TryCreate(one, out var a) ? a : throw new InvalidOperationException($"\"{one}\" is not an e-mail address."));
        return all.Count > 0 ? all : throw new InvalidOperationException("No e-mail address is given.");
    }

    public async Task ByMail(string? to, string subject, string text, (string Name, byte[] Data)? file, CancellationToken stop)
    {
        var receivers = Receivers(to);
        var account = store.Get().Mail;
        if (account is not { Address.Length: > 0, Server.Length: > 0 }) throw new InvalidOperationException("No e-mail account is set. Set it in the settings of the step.");
        if (file?.Data.Length > MostForMail) throw new InvalidOperationException("The file is too big for an e-mail. The most is 20 MB.");
        using var mail = new MailMessage { From = MailAddress.TryCreate(account.Address, out var me) ? me : throw new InvalidOperationException("The address of your e-mail account is not right."), Subject = subject.ReplaceLineEndings(" "), Body = text, SubjectEncoding = Encoding.UTF8, BodyEncoding = Encoding.UTF8 };
        foreach (var r in receivers) mail.To.Add(r);
        if (file is var (title, data)) mail.Attachments.Add(new System.Net.Mail.Attachment(new MemoryStream(data), title));
        using var server = new SmtpClient(account.Server.Trim(), account.Port) { EnableSsl = secure, UseDefaultCredentials = false, Credentials = new NetworkCredential(account.Address, account.Password) };
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        await _one.WaitAsync(stop);
        try
        {
            await Pace("mail", stop);
            await server.SendMailAsync(mail, limit.Token);
        }
        catch (Exception e) when (e is SmtpException or OperationCanceledException or IOException && !stop.IsCancellationRequested) { throw new InvalidOperationException(Why(e, account), e); }
        finally { _one.Release(); }
    }

    static string Why(Exception e, MailAccount account) => e switch
    {
        OperationCanceledException => $"The e-mail server {account.Server} did not answer in a minute.",
        SmtpException { StatusCode: SmtpStatusCode.MustIssueStartTlsFirst or (SmtpStatusCode)535 or (SmtpStatusCode)534 or SmtpStatusCode.ClientNotPermitted } =>
            "The e-mail server did not accept the address and password. Many services, such as Gmail, want an app password, which you make in the settings of your account there.",
        SmtpFailedRecipientException r => $"The e-mail server did not take the address {r.FailedRecipient}.",
        _ => $"The e-mail could not be sent: {e.InnerException?.Message ?? e.Message}"
    };

    /// <summary>A link that opens a new message in the person's own e-mail program.</summary>
    public static string Link(string? to, string subject, string text) =>
        $"mailto:{string.Join(",", Receivers(to).Select(r => Uri.EscapeDataString(r.Address).Replace("%40", "@")))}?subject={Uri.EscapeDataString(subject.ReplaceLineEndings(" "))}&body={Uri.EscapeDataString(text.ReplaceLineEndings("\r\n"))}";
}
