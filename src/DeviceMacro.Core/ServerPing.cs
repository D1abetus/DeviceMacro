using System.Collections.Concurrent;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace DeviceMacro.Core;

/// <summary>Asks a server whether it answers, for <see cref="StepKind.IfPing"/>.</summary>
public static class ServerPing
{
    public const int UsualTime = 4000;
    /// <summary>The least time between two pings to the same server, or two questions to DNS about the same name, so that a loop without waits does not flood it.</summary>
    const int Gap = 1000;

    static readonly ConcurrentDictionary<string, long> Last = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The name or IP address of the server. A whole web address will do too. Empty when there is none.</summary>
    public static string HostOf(string? typed)
    {
        string t = (typed ?? "").Trim();
        if (Uri.CheckHostName(t) != UriHostNameType.Unknown) return t;
        return t.Length > 0 && Uri.TryCreate(t.Contains("://") ? t : "http://" + t, UriKind.Absolute, out var u) && u.HostNameType is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6 ? u.DnsSafeHost : "";
    }

    /// <summary>Waits until the same thing can be asked again.</summary>
    public static async Task Pace(string what, CancellationToken stop)
    {
        long now = Environment.TickCount64;
        if (Last.TryGetValue(what, out long last) && now - last < Gap) await Task.Delay((int)(Gap - (now - last)), stop);
        Last[what] = Environment.TickCount64;
    }

    /// <summary>How many milliseconds the answer took, or null when none came in time. One ping can get lost on the way, so a second one is sent before giving up.</summary>
    public static async Task<int?> Answers(string host, int timeout, CancellationToken stop)
    {
        await Pace(host, stop);

        using var end = CancellationTokenSource.CreateLinkedTokenSource(stop);
        // Finding the server's address takes from the same time.
        end.CancelAfter(timeout);
        try
        {
            for (int i = 0; i < 2; i++)
            {
                using var ping = new Ping();
                if (await ping.SendPingAsync(host, TimeSpan.FromMilliseconds(Math.Max(1, timeout / 2)), cancellationToken: end.Token) is { Status: IPStatus.Success } answer) return (int)answer.RoundtripTime;
            }
            return null;
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { return null; }
        // No such server, or no network.
        catch (Exception e) when (e is PingException or SocketException && !stop.IsCancellationRequested) { return null; }
    }
}
