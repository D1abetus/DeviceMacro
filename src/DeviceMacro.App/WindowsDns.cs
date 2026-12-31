using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using DeviceMacro.Core;

namespace DeviceMacro.App;

public sealed partial class WindowsDesktop
{
    [LibraryImport("dnsapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int DnsQuery_W(string name, ushort type, uint options, nint extra, out DnsRecord* records, nint reserved);
    [LibraryImport("dnsapi.dll")]
    private static unsafe partial void DnsFree(DnsRecord* records, int how);

    /// <summary>The start of a record. Its data comes right after.</summary>
    [StructLayout(LayoutKind.Sequential)]
    unsafe struct DnsRecord { public DnsRecord* Next; public nint Name; public ushort Type, Length; public uint Flags, TimeToLive, Reserved; }

    const ushort Ipv4 = 1, Ipv6 = 28;
    /// <summary>Asks the DNS server itself: not what Windows remembers, the hosts file, or other computers of the home network.</summary>
    const uint OnlyDns = 0x8 | 0x40 | 0x80 | 0x800;
    const int RecordList = 1;

    public async Task<IPAddress?> Lookup(string name, int timeout, CancellationToken stop)
    {
        await ServerPing.Pace("dns " + name, stop);
        // Windows has no way to end the question, so one that takes too long is left behind.
        try { return await Task.Run(() => AskDns(name, Ipv4) ?? AskDns(name, Ipv6), stop).WaitAsync(TimeSpan.FromMilliseconds(timeout), stop); }
        catch (TimeoutException) { return null; }
    }

    static unsafe IPAddress? AskDns(string name, ushort type)
    {
        // Letters outside ASCII are written in their own way in DNS.
        try { name = new IdnMapping().GetAscii(name); }
        catch (ArgumentException) { }
        int failed = DnsQuery_W(name, type, OnlyDns, 0, out var records, 0);
        try
        {
            if (failed != 0) return null;
            // Other names of the same server can come before its address.
            for (var r = records; r != null; r = r->Next)
                if (r->Type == type) return new IPAddress(new ReadOnlySpan<byte>(r + 1, type == Ipv4 ? 4 : 16));
            return null;
        }
        finally { if (records != null) DnsFree(records, RecordList); }
    }
}
