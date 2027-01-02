using System.Text.Json;

namespace DeviceMacro.Core;

/// <summary>What the person needs to give for OBS and Discord, and what Discord gave back.</summary>
public sealed class ConnectionSettings
{
    public const int UsualPort = 4455;

    public int ObsPort { get; set; } = UsualPort;
    public string ObsPassword { get; set; } = "";
    /// <summary>The person's own application on Discord's developer site. Discord lets only its maker use it for the voice settings.</summary>
    public string DiscordId { get; set; } = "";
    public string DiscordSecret { get; set; } = "";
    public string? DiscordToken { get; set; }
    public string? DiscordRefresh { get; set; }
    public DateTime DiscordExpires { get; set; }

    /// <summary>The channels of Discord that macros can send messages to.</summary>
    public List<DiscordChannel> Channels { get; set; } = [];
    public MailAccount Mail { get; set; } = new();

    internal ConnectionSettings Copy()
    {
        var c = (ConnectionSettings)MemberwiseClone();
        c.Channels = [.. Channels.Select(x => new DiscordChannel { Name = x.Name, Address = x.Address })];
        c.Mail = new() { Address = Mail.Address, Password = Mail.Password, Server = Mail.Server, Port = Mail.Port };
        return c;
    }
}

/// <summary>
/// Keeps the passwords in a file of their own, so that they are never in the settings, in an exported file or in the log.
/// Used from any thread.
/// </summary>
/// <param name="protect">Makes the file unreadable for other users and computers.</param>
/// <param name="unprotect">Undoes it, or throws.</param>
public sealed class ConnectionStore(string file, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect)
{
    readonly Lock _lock = new();
    ConnectionSettings? _now;

    /// <summary>The file could not be read or written.</summary>
    public event Action<string>? Problem;

    ConnectionSettings Load()
    {
        if (_now != null) return _now;
        try
        {
            if (File.Exists(file)) _now = JsonSerializer.Deserialize(unprotect(File.ReadAllBytes(file)), ConfigJson.Default.ConnectionSettings);
        }
        // Such as after moving to another computer. The passwords must then be given again.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or System.Security.Cryptography.CryptographicException)
        {
            Problem?.Invoke($"The OBS and Discord connections must be set again: {e.Message}");
        }
        _now ??= new();
        (_now.ObsPassword, _now.DiscordId, _now.DiscordSecret) = (_now.ObsPassword ?? "", _now.DiscordId ?? "", _now.DiscordSecret ?? "");
        (_now.Channels, _now.Mail) = (_now.Channels ?? [], _now.Mail ?? new());
        _now.ObsPort = Math.Clamp(_now.ObsPort, 1, 65535);
        return _now;
    }

    public ConnectionSettings Get()
    {
        lock (_lock) return Load().Copy();
    }

    public void Change(Action<ConnectionSettings> change)
    {
        lock (_lock)
        {
            change(Load());
            try
            {
                SafeFile.Write(file, protect(JsonSerializer.SerializeToUtf8Bytes(_now!, ConfigJson.Default.ConnectionSettings)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
            {
                Problem?.Invoke($"The OBS and Discord connections could not be saved: {e.Message}");
            }
        }
    }
}
