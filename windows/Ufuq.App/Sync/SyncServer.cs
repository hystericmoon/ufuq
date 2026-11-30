using System.Net;
using System.Net.Sockets;
using Ufuq.Core.Sync;

namespace Ufuq.App.Sync;

/// <summary>
/// Plain HTTP/1.1 over TCP server matching Mac `SyncServer.swift` (zero admin/netsh ACL required).
/// </summary>
internal sealed class SyncServer : IDisposable
{
    private const int MaxConnections = 16;

    private readonly SyncRouter _router;
    private readonly SemaphoreSlim _connSlots = new(MaxConnections, MaxConnections);
    private readonly CancellationTokenSource _cts = new();
    private TcpListener? _listener;

    public int Port { get; private set; }

    public SyncServer(SyncRouter router)
    {
        _router = router;
    }

    public int Start(int preferredPort)
    {
        if (preferredPort is >= 1 and <= 65535)
        {
            try
            {
                var l = new TcpListener(IPAddress.Any, preferredPort);
                l.Start();
                _listener = l;
            }
            catch
            {
                _listener = null;
            }
        }
        if (_listener is null)
        {
            var l = new TcpListener(IPAddress.Any, 0);
            l.Start();
            _listener = l;
        }

        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
        return Port;
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener is not null)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(ct);
            }
            catch (OperationCanceledException) { break; }
            catch { continue; }

            if (!await _connSlots.WaitAsync(0, ct))
            {
                client.Dispose();
                continue;
            }

            _ = Task.Run(async () =>
            {
                try { await HandleConnectionAsync(client, ct); }
                finally { _connSlots.Release(); client.Dispose(); }
            }, ct);
        }
    }

    private async Task HandleConnectionAsync(TcpClient client, CancellationToken ct)
    {
        using var stream = client.GetStream();
        using var headBuf = new MemoryStream();
        var chunk = new byte[4096];
        var headerEnd = -1;

        using (var headCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            headCts.CancelAfter(TimeSpan.FromSeconds(10));
            while (headerEnd < 0)
            {
                int read;
                try { read = await stream.ReadAsync(chunk, headCts.Token); }
                catch { return; }
                if (read == 0) return;

                headBuf.Write(chunk, 0, read);
                if (headBuf.Length > SyncProtocol.MaxRequestHeadBytes + 4)
                {
                    await SendResponseAsync(stream, SyncHttpResponse.Empty(431), ct);
                    return;
                }
                headerEnd = FindHeaderEnd(headBuf.GetBuffer(), (int)headBuf.Length);
            }
        }

        var allBytes = headBuf.GetBuffer();
        var totalBuffered = (int)headBuf.Length;
        var (req, errStatus, contentLength) = ParseHeadBuffer(allBytes, headerEnd);
        if (errStatus != 0 || req is null)
        {
            await SendResponseAsync(stream, SyncHttpResponse.Empty(errStatus), ct);
            return;
        }

        var body = new byte[contentLength];
        var bodyStart = headerEnd + 4;
        var alreadyHave = Math.Min(contentLength, totalBuffered - bodyStart);
        if (alreadyHave > 0) Buffer.BlockCopy(allBytes, bodyStart, body, 0, alreadyHave);

        if (alreadyHave < contentLength)
        {
            using var bodyCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            bodyCts.CancelAfter(TimeSpan.FromSeconds(60));
            var pos = alreadyHave;
            while (pos < contentLength)
            {
                int read;
                try { read = await stream.ReadAsync(body.AsMemory(pos, contentLength - pos), bodyCts.Token); }
                catch { return; }
                if (read == 0)
                {
                    await SendResponseAsync(stream, SyncHttpResponse.Empty(400), ct);
                    return;
                }
                pos += read;
            }
        }

        var response = await _router.HandleAsync(req with { Body = body }, ct);
        await SendResponseAsync(stream, response, ct);
    }

    private static async Task SendResponseAsync(NetworkStream stream, SyncHttpResponse response, CancellationToken ct)
    {
        try
        {
            var raw = response.Serialize();
            await stream.WriteAsync(raw, ct);
            await stream.FlushAsync(ct);
        }
        catch { }
    }

    private static (SyncHttpRequest? Req, int ErrStatus, int ContentLength) ParseHeadBuffer(byte[] buffer, int headerEnd)
    {
        var (req, err) = HttpRequestParser.ParseHead(new ReadOnlySpan<byte>(buffer, 0, headerEnd), out var cl);
        return (req, err, cl);
    }

    private static int FindHeaderEnd(byte[] buf, int len)
    {
        for (var i = 0; i <= len - 4; i++)
        {
            if (buf[i] == '\r' && buf[i + 1] == '\n' && buf[i + 2] == '\r' && buf[i + 3] == '\n')
                return i;
        }
        return -1;
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener?.Stop(); } catch { }
        _listener = null;
    }
}
