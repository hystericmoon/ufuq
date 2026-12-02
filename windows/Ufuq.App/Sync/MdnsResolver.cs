using System.Net;
using System.Net.Sockets;
using System.Text;
using Ufuq.Core.Sync;

namespace Ufuq.App.Sync;

/// <summary>
/// Lightweight RFC 6762/6763 one-shot mDNS resolver for `ufuq-&lt;deviceId&gt;._ufuq._tcp.local`
/// so Windows finds a paired Mac's current port/IP even after a restart. Falls back to the
/// host and port stored in <see cref="PairingPayload"/>.
/// </summary>
internal static class MdnsResolver
{
    private static readonly IPAddress MdnsMulticast = IPAddress.Parse("224.0.0.251");
    private const int MdnsPort = 5353;

    public static async Task<(string Host, int Port)> ResolveAsync(
        PairingPayload pairing,
        int timeoutMs = 1500,
        CancellationToken ct = default)
    {
        var targetInstance = $"ufuq-{pairing.DeviceId.ToLowerInvariant()}._ufuq._tcp.local";
        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
            udp.JoinMulticastGroup(MdnsMulticast);

            var query = BuildSrvQuery(targetInstance);
            await udp.SendAsync(query, new IPEndPoint(MdnsMulticast, MdnsPort), ct).ConfigureAwait(false);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeoutMs);

            string? srvTarget = null;
            int? srvPort = null;
            var aRecords = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            while (!timeoutCts.IsCancellationRequested)
            {
                var res = await udp.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
                ParseResponse(res.Buffer, targetInstance, ref srvTarget, ref srvPort, aRecords);
                if (srvPort is > 0 and <= 65535 && srvTarget is not null && aRecords.TryGetValue(srvTarget, out var ip))
                {
                    return (ip, srvPort.Value);
                }
            }
        }
        catch
        {
        }

        return (pairing.Host, pairing.Port);
    }

    private static byte[] BuildSrvQuery(string qname)
    {
        using var ms = new MemoryStream();
        // Header: ID=0, Flags=0, QD=1, AN=0, NS=0, AR=0
        ms.Write([0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0]);
        foreach (var label in qname.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var bytes = Encoding.UTF8.GetBytes(label);
            ms.WriteByte((byte)Math.Min(63, bytes.Length));
            ms.Write(bytes, 0, Math.Min(63, bytes.Length));
        }
        ms.WriteByte(0);
        // QTYPE = ANY (255), QCLASS = IN (1) + QU bit (0x8001)
        ms.Write([0x00, 0xFF, 0x80, 0x01]);
        return ms.ToArray();
    }

    private static void ParseResponse(
        byte[] pkt,
        string targetInstance,
        ref string? srvTarget,
        ref int? srvPort,
        Dictionary<string, string> aRecords)
    {
        if (pkt.Length < 12) return;
        var flags = (pkt[2] << 8) | pkt[3];
        if ((flags & 0x8000) == 0) return;

        var qd = (pkt[4] << 8) | pkt[5];
        var an = (pkt[6] << 8) | pkt[7];
        var ns = (pkt[8] << 8) | pkt[9];
        var ar = (pkt[10] << 8) | pkt[11];

        var pos = 12;
        for (var i = 0; i < qd && pos < pkt.Length; i++)
        {
            _ = ReadDnsName(pkt, ref pos);
            pos += 4;
        }

        var totalRr = an + ns + ar;
        for (var i = 0; i < totalRr && pos + 10 <= pkt.Length; i++)
        {
            var name = ReadDnsName(pkt, ref pos);
            if (pos + 10 > pkt.Length) break;
            var type = (pkt[pos] << 8) | pkt[pos + 1];
            var rdLen = (pkt[pos + 8] << 8) | pkt[pos + 9];
            pos += 10;
            if (pos + rdLen > pkt.Length) break;

            if (type == 33 && rdLen >= 7 && string.Equals(name, targetInstance, StringComparison.OrdinalIgnoreCase))
            {
                var port = (pkt[pos + 4] << 8) | pkt[pos + 5];
                var targetPos = pos + 6;
                var target = ReadDnsName(pkt, ref targetPos);
                if (!string.IsNullOrWhiteSpace(target))
                {
                    srvPort = port;
                    srvTarget = target;
                }
            }
            else if (type == 1 && rdLen == 4)
            {
                var ip = new IPAddress(pkt.AsSpan(pos, 4)).ToString();
                aRecords[name] = ip;
            }
            pos += rdLen;
        }
    }

    private static string ReadDnsName(byte[] pkt, ref int pos)
    {
        var sb = new StringBuilder();
        var jumped = false;
        var returnPos = pos;
        var guard = 0;
        while (pos < pkt.Length && guard++ < 64)
        {
            var len = pkt[pos];
            if (len == 0)
            {
                pos++;
                break;
            }
            if ((len & 0xC0) == 0xC0)
            {
                if (pos + 1 >= pkt.Length) break;
                var ptr = ((len & 0x3F) << 8) | pkt[pos + 1];
                if (!jumped) returnPos = pos + 2;
                pos = ptr;
                jumped = true;
                continue;
            }
            pos++;
            if (pos + len > pkt.Length) break;
            if (sb.Length > 0) sb.Append('.');
            sb.Append(Encoding.UTF8.GetString(pkt, pos, len));
            pos += len;
        }
        if (jumped) pos = returnPos;
        return sb.ToString();
    }
}
