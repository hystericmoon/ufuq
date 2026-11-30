using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Ufuq.App.Sync;

/// <summary>
/// Lightweight RFC 6762/6763 mDNS responder advertising `_ufuq._tcp.local` so Android NSD
/// discovers the Windows PC automatically on the LAN (matching Mac Bonjour).
/// </summary>
internal sealed class MdnsAdvertiser : IDisposable
{
    private static readonly IPAddress MdnsMulticast = IPAddress.Parse("224.0.0.251");
    private const int MdnsPort = 5353;

    private readonly string _instanceName;
    private readonly string _serviceType = "_ufuq._tcp.local";
    private readonly string _hostLabel;
    private readonly int _port;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<UdpClient> _sockets = [];

    public MdnsAdvertiser(string instanceName, int port)
    {
        _instanceName = instanceName;
        _port = port;
        var rawHost = Dns.GetHostName();
        var clean = new string(rawHost.Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray());
        _hostLabel = (string.IsNullOrWhiteSpace(clean) ? "ufuq-pc" : clean) + ".local";
    }

    public void Start()
    {
        try
        {
            var client = new UdpClient(AddressFamily.InterNetwork);
            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            client.Client.Bind(new IPEndPoint(IPAddress.Any, MdnsPort));
            client.JoinMulticastGroup(MdnsMulticast);
            _sockets.Add(client);
            _ = Task.Run(() => ListenLoopAsync(client, _cts.Token));
        }
        catch
        {
            // Fallback send-only socket if port 5353 is held without SO_REUSEADDR by another process.
            try
            {
                var sender = new UdpClient(AddressFamily.InterNetwork);
                sender.JoinMulticastGroup(MdnsMulticast);
                _sockets.Add(sender);
            }
            catch { }
        }

        _ = Task.Run(() => AnnounceLoopAsync(_cts.Token));
    }

    private async Task AnnounceLoopAsync(CancellationToken ct)
    {
        for (var i = 0; i < 3 && !ct.IsCancellationRequested; i++)
        {
            SendAnnouncement(ttl: 120);
            try { await Task.Delay(1000, ct); } catch { break; }
        }
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(45), ct); } catch { break; }
            SendAnnouncement(ttl: 120);
        }
    }

    private async Task ListenLoopAsync(UdpClient client, CancellationToken ct)
    {
        var fullInstance = $"{_instanceName}.{_serviceType}";
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var res = await client.ReceiveAsync(ct);
                if (IsRelevantQuery(res.Buffer, fullInstance))
                {
                    SendAnnouncement(ttl: 120);
                }
            }
            catch (OperationCanceledException) { break; }
            catch { }
        }
    }

    private bool IsRelevantQuery(byte[] pkt, string fullInstance)
    {
        if (pkt.Length < 12) return false;
        var flags = (pkt[2] << 8) | pkt[3];
        if ((flags & 0x8000) != 0) return false; // response, not query
        var qdCount = (pkt[4] << 8) | pkt[5];
        if (qdCount == 0) return false;

        var pos = 12;
        for (var i = 0; i < qdCount && pos < pkt.Length; i++)
        {
            var name = ReadDnsName(pkt, ref pos);
            if (pos + 4 > pkt.Length) break;
            pos += 4;
            if (string.Equals(name, _serviceType, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, fullInstance, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "_services._dns-sd._udp.local", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, _hostLabel, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private void SendAnnouncement(uint ttl)
    {
        if (_sockets.Count == 0) return;
        var ips = GetLanIPv4Addresses();
        if (ips.Count == 0) return;

        var packet = BuildResponsePacket(ttl, ips);
        var ep = new IPEndPoint(MdnsMulticast, MdnsPort);
        foreach (var sock in _sockets)
        {
            try { sock.Send(packet, packet.Length, ep); } catch { }
        }
    }

    private byte[] BuildResponsePacket(uint ttl, IReadOnlyList<IPAddress> ips)
    {
        using var ms = new MemoryStream();
        // Header: ID=0, Flags=0x8400 (Response + Authoritative), QD=0, AN=3+ips, NS=0, AR=0
        var anCount = (ushort)(3 + ips.Count);
        WriteU16(ms, 0);
        WriteU16(ms, 0x8400);
        WriteU16(ms, 0);
        WriteU16(ms, anCount);
        WriteU16(ms, 0);
        WriteU16(ms, 0);

        var fullInstance = $"{_instanceName}.{_serviceType}";

        // 1. PTR _services._dns-sd._udp.local -> _ufuq._tcp.local
        WriteRecord(ms, "_services._dns-sd._udp.local", 12, 0x0001, ttl, EncodeName(_serviceType));
        // 2. PTR _ufuq._tcp.local -> <instance>._ufuq._tcp.local
        WriteRecord(ms, _serviceType, 12, 0x0001, ttl, EncodeName(fullInstance));
        // 3. SRV <instance>._ufuq._tcp.local -> priority=0 weight=0 port target
        using (var srv = new MemoryStream())
        {
            WriteU16(srv, 0);
            WriteU16(srv, 0);
            WriteU16(srv, (ushort)_port);
            srv.Write(EncodeName(_hostLabel));
            WriteRecord(ms, fullInstance, 33, 0x8001, ttl, srv.ToArray());
        }
        // 4. A <host>.local -> IPv4
        foreach (var ip in ips)
        {
            WriteRecord(ms, _hostLabel, 1, 0x8001, ttl, ip.GetAddressBytes());
        }
        return ms.ToArray();
    }

    private static void WriteRecord(Stream s, string name, ushort type, ushort cls, uint ttl, byte[] rdata)
    {
        var n = EncodeName(name);
        s.Write(n);
        WriteU16(s, type);
        WriteU16(s, cls);
        WriteU32(s, ttl);
        WriteU16(s, (ushort)rdata.Length);
        s.Write(rdata);
    }

    private static byte[] EncodeName(string name)
    {
        using var ms = new MemoryStream();
        foreach (var label in name.TrimEnd('.').Split('.'))
        {
            var bytes = Encoding.UTF8.GetBytes(label);
            if (bytes.Length > 63) continue;
            ms.WriteByte((byte)bytes.Length);
            ms.Write(bytes);
        }
        ms.WriteByte(0);
        return ms.ToArray();
    }

    private static string ReadDnsName(byte[] pkt, ref int pos)
    {
        var parts = new List<string>();
        var jumped = false;
        var endPos = pos;
        var guard = 0;
        while (pos < pkt.Length && guard++ < 64)
        {
            var len = pkt[pos];
            if (len == 0)
            {
                if (!jumped) endPos = pos + 1;
                break;
            }
            if ((len & 0xC0) == 0xC0)
            {
                if (pos + 1 >= pkt.Length) break;
                var ptr = ((len & 0x3F) << 8) | pkt[pos + 1];
                if (!jumped) endPos = pos + 2;
                pos = ptr;
                jumped = true;
                continue;
            }
            pos++;
            if (pos + len > pkt.Length) break;
            parts.Add(Encoding.UTF8.GetString(pkt, pos, len));
            pos += len;
            if (!jumped) endPos = pos;
        }
        pos = endPos;
        return string.Join('.', parts);
    }

    public static List<IPAddress> GetLanIPv4Addresses()
    {
        var list = new List<IPAddress>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ua.Address))
                    {
                        list.Add(ua.Address);
                    }
                }
            }
        }
        catch { }
        return list;
    }

    private static void WriteU16(Stream s, ushort v) { s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)(v & 0xFF)); }
    private static void WriteU32(Stream s, uint v) { s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)(v & 0xFF)); }

    public void Dispose()
    {
        _cts.Cancel();
        SendAnnouncement(ttl: 0);
        foreach (var s in _sockets) { try { s.Dispose(); } catch { } }
        _sockets.Clear();
    }
}
