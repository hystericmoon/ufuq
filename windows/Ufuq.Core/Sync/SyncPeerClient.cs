using System.Buffers;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Ufuq.Core.Sync;

public sealed class SyncPeerStore
{
    private readonly string _filePath;
    private readonly object _lock = new();

    public SyncPeerStore(string filePath)
    {
        _filePath = filePath;
    }

    public static SyncPeerStore Default()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = string.IsNullOrWhiteSpace(appData)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "ufuq")
            : Path.Combine(appData, "Ufuq");
        return new SyncPeerStore(Path.Combine(dir, "sync-peers.json"));
    }

    public IReadOnlyList<PairingPayload> LoadPeers()
    {
        lock (_lock)
        {
            try
            {
                if (!File.Exists(_filePath)) return [];
                var json = File.ReadAllText(_filePath);
                var parsed = JsonSerializer.Deserialize<List<PairingPayload>>(json, SyncProtocol.JsonOptions);
                if (parsed is null) return [];
                var valid = new List<PairingPayload>();
                foreach (var item in parsed)
                {
                    if (PairingPayload.TryParse(item.ToJson(), out var ok) && ok is not null)
                        valid.Add(ok);
                }
                return valid;
            }
            catch
            {
                return [];
            }
        }
    }

    public void SavePeers(IEnumerable<PairingPayload> peers)
    {
        lock (_lock)
        {
            try
            {
                var dir = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var json = JsonSerializer.Serialize(peers.ToList(), SyncProtocol.JsonOptions);
                File.WriteAllText(_filePath, json);
            }
            catch
            {
            }
        }
    }

    public IReadOnlyList<PairingPayload> Upsert(PairingPayload payload)
    {
        lock (_lock)
        {
            var next = LoadPeers().Where(p => !string.Equals(p.DeviceId, payload.DeviceId, StringComparison.Ordinal)).ToList();
            next.Add(payload);
            SavePeers(next);
            return next;
        }
    }

    public IReadOnlyList<PairingPayload> Remove(string deviceId)
    {
        lock (_lock)
        {
            var next = LoadPeers().Where(p => !string.Equals(p.DeviceId, deviceId, StringComparison.Ordinal)).ToList();
            SavePeers(next);
            return next;
        }
    }
}

public sealed record SyncPeerResult<T>
{
    public bool IsAvailable { get; init; }
    public bool NeedsPairAgain { get; init; }
    public string? Error { get; init; }
    public T? Value { get; init; }

    public static SyncPeerResult<T> Available(T value) => new() { IsAvailable = true, Value = value };
    public static SyncPeerResult<T> PairAgain() => new() { NeedsPairAgain = true, Error = "Pair again" };
    public static SyncPeerResult<T> Unreachable(string reason) => new() { Error = reason };
}

public interface ISyncPeerTransport
{
    Task<SyncHttpResponse> SendAsync(
        string host,
        int port,
        byte[] requestBytes,
        int readTimeoutMs,
        CancellationToken ct = default);
}

public static class SyncHttpWire
{
    private static readonly byte[] HeaderTerminator = "\r\n\r\n"u8.ToArray();

    public static byte[] SerializeRequest(
        string method,
        string target,
        string hostHeader,
        IReadOnlyDictionary<string, string> headers,
        byte[]? body = null)
    {
        var sb = new StringBuilder();
        sb.Append($"{method} {target} HTTP/1.1\r\n");
        sb.Append($"Host: {hostHeader}\r\n");
        sb.Append("Connection: close\r\n");
        foreach (var kv in headers.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            sb.Append($"{kv.Key}: {kv.Value}\r\n");
        }
        if (body is not null)
        {
            sb.Append("Content-Type: application/octet-stream\r\n");
            sb.Append($"Content-Length: {body.Length}\r\n");
        }
        sb.Append("\r\n");
        var head = Encoding.UTF8.GetBytes(sb.ToString());
        if (body is null || body.Length == 0) return head;
        var full = new byte[head.Length + body.Length];
        head.CopyTo(full, 0);
        body.CopyTo(full, head.Length);
        return full;
    }

    public static SyncHttpResponse? TryParseResponse(ReadOnlySpan<byte> data, bool streamClosed)
    {
        var idx = data.IndexOf(HeaderTerminator);
        if (idx < 0) return null;

        var headText = Encoding.UTF8.GetString(data[..idx]);
        var lines = headText.Split(["\r\n"], StringSplitOptions.None);
        if (lines.Length == 0) return null;
        var statusParts = lines[0].Split(' ', 3, StringSplitOptions.None);
        if (statusParts.Length < 2 || !statusParts[0].StartsWith("HTTP/1.", StringComparison.Ordinal)) return null;
        if (!int.TryParse(statusParts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var status)) return null;

        int? contentLength = null;
        for (var i = 1; i < lines.Length; i++)
        {
            var colon = lines[i].IndexOf(':');
            if (colon <= 0) continue;
            var name = lines[i][..colon].Trim();
            var value = lines[i][(colon + 1)..].Trim();
            if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var len) &&
                len >= 0 && len <= 32 * 1024 * 1024)
            {
                contentLength = len;
            }
        }

        var bodyStart = idx + HeaderTerminator.Length;
        var available = data.Length - bodyStart;
        if (contentLength is int expected)
        {
            if (available < expected) return null;
            return new SyncHttpResponse(status, data.Slice(bodyStart, expected).ToArray());
        }
        if (!streamClosed) return null;
        return new SyncHttpResponse(status, data[bodyStart..].ToArray());
    }
}

public sealed class TcpSyncPeerTransport : ISyncPeerTransport
{
    public async Task<SyncHttpResponse> SendAsync(
        string host,
        int port,
        byte[] requestBytes,
        int readTimeoutMs,
        CancellationToken ct = default)
    {
        using var tcp = new TcpClient();
        using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        connectCts.CancelAfter(5000);
        await tcp.ConnectAsync(host, port, connectCts.Token).ConfigureAwait(false);

        using var stream = tcp.GetStream();
        await stream.WriteAsync(requestBytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);

        using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        readCts.CancelAfter(readTimeoutMs);

        using var ms = new MemoryStream();
        var buf = ArrayPool<byte>.Shared.Rent(16 * 1024);
        try
        {
            while (true)
            {
                var n = await stream.ReadAsync(buf, readCts.Token).ConfigureAwait(false);
                if (n == 0)
                {
                    var final = SyncHttpWire.TryParseResponse(ms.GetBuffer().AsSpan(0, (int)ms.Length), streamClosed: true);
                    return final ?? throw new IOException("Incomplete HTTP response");
                }
                ms.Write(buf, 0, n);
                if (ms.Length > 32 * 1024 * 1024) throw new IOException("Response too large");
                var parsed = SyncHttpWire.TryParseResponse(ms.GetBuffer().AsSpan(0, (int)ms.Length), streamClosed: false);
                if (parsed is not null) return parsed;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
        }
    }
}

public sealed class SyncPeerClient
{
    private readonly PairingPayload _pairing;
    private readonly byte[] _key;
    private readonly string _host;
    private readonly int _port;
    private readonly string? _clientName;
    private readonly ISyncPeerTransport _transport;
    private readonly Func<DateTimeOffset> _clock;

    public SyncPeerClient(
        PairingPayload pairing,
        string? resolvedHost = null,
        int? resolvedPort = null,
        string? clientName = null,
        ISyncPeerTransport? transport = null,
        Func<DateTimeOffset>? clock = null)
    {
        _pairing = pairing;
        _key = SyncProtocol.Base64UrlDecode(pairing.Key) ?? throw new ArgumentException("Invalid pairing key", nameof(pairing));
        if (_key.Length != SyncSealer.KeyLength) throw new ArgumentException("Invalid key length", nameof(pairing));
        _host = string.IsNullOrWhiteSpace(resolvedHost) ? pairing.Host : resolvedHost;
        _port = resolvedPort is > 0 and <= 65535 ? resolvedPort.Value : pairing.Port;
        _clientName = SyncProtocol.SanitizeClientName(clientName);
        _transport = transport ?? new TcpSyncPeerTransport();
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public Task<SyncPeerResult<SyncSnapshot>> GetSnapshotAsync(CancellationToken ct = default) =>
        SendJsonAsync<SyncSnapshot>("GET", "/v1/snapshot", null, 10_000, s => (s.Version, s.GeneratedAt), ct);

    public Task<SyncPeerResult<SyncEventBatch>> GetEventsAsync(int since, CancellationToken ct = default) =>
        SendJsonAsync<SyncEventBatch>("GET", $"/v1/events?since={since}", null, 35_000, b => (b.Version, b.GeneratedAt), ct);

    public Task<SyncPeerResult<SyncBeamList>> GetBeamItemsAsync(CancellationToken ct = default) =>
        SendJsonAsync<SyncBeamList>("GET", "/v1/beam", null, 10_000, b => (b.Version, b.GeneratedAt), ct);

    public async Task<SyncPeerResult<byte[]>> GetBeamFileAsync(string id, CancellationToken ct = default)
    {
        try
        {
            var wire = BuildWireRequest("GET", $"/v1/beam/file?id={Uri.EscapeDataString(id)}", null);
            var resp = await _transport.SendAsync(_host, _port, wire, 60_000, ct).ConfigureAwait(false);
            if (resp.StatusCode == 401) return SyncPeerResult<byte[]>.PairAgain();
            if (resp.StatusCode != 200) return SyncPeerResult<byte[]>.Unreachable($"HTTP {resp.StatusCode}");
            var plain = SyncSealer.Open(_key, resp.Body);
            return plain is null ? SyncPeerResult<byte[]>.PairAgain() : SyncPeerResult<byte[]>.Available(plain);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return SyncPeerResult<byte[]>.Unreachable("Computer not reachable");
        }
    }

    public Task<SyncPeerResult<SyncBeamAck>> SendBeamAsync(SyncBeamPayload payload, CancellationToken ct = default)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(payload, SyncProtocol.JsonOptions);
        return SendJsonAsync<SyncBeamAck>("POST", "/v1/beam", json, 60_000, a => (a.Version, a.GeneratedAt), ct);
    }

    public Task<SyncPeerResult<SyncPeerAck>> RegisterPeerAsync(PairingPayload myPayload, CancellationToken ct = default)
    {
        var req = new SyncPeerRequest { CreatedAt = _clock(), Payload = myPayload };
        var json = JsonSerializer.SerializeToUtf8Bytes(req, SyncProtocol.JsonOptions);
        return SendJsonAsync<SyncPeerAck>("POST", "/v1/peer", json, 10_000, a => (a.Version, a.GeneratedAt), ct);
    }

    private async Task<SyncPeerResult<T>> SendJsonAsync<T>(
        string method,
        string target,
        byte[]? plainBody,
        int timeoutMs,
        Func<T, (int Version, DateTimeOffset GeneratedAt)> meta,
        CancellationToken ct)
    {
        try
        {
            var sealedBody = plainBody is null ? null : SyncSealer.Seal(_key, plainBody);
            var wire = BuildWireRequest(method, target, sealedBody);
            var resp = await _transport.SendAsync(_host, _port, wire, timeoutMs, ct).ConfigureAwait(false);
            if (resp.StatusCode == 401) return SyncPeerResult<T>.PairAgain();
            if (resp.StatusCode != 200) return SyncPeerResult<T>.Unreachable($"HTTP {resp.StatusCode}");

            var plain = SyncSealer.Open(_key, resp.Body);
            if (plain is null) return SyncPeerResult<T>.PairAgain();

            var value = JsonSerializer.Deserialize<T>(plain, SyncProtocol.JsonOptions);
            if (value is null) return SyncPeerResult<T>.Unreachable("Unexpected reply");

            var (version, generatedAt) = meta(value);
            if (version > SyncProtocol.Version) return SyncPeerResult<T>.Unreachable("Update Ufuq on this PC");
            if (Math.Abs((_clock() - generatedAt).TotalSeconds) > SyncProtocol.ClockSkewSeconds)
                return SyncPeerResult<T>.Unreachable("Clocks differ by more than 5 minutes");

            return SyncPeerResult<T>.Available(value);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return SyncPeerResult<T>.Unreachable("Computer not reachable");
        }
    }

    private byte[] BuildWireRequest(string method, string target, byte[]? sealedBody)
    {
        var nowSec = _clock().ToUnixTimeSeconds();
        var tokenBytes = SyncSealer.Seal(_key, Encoding.UTF8.GetBytes($"{SyncProtocol.AuthPrefix}{nowSec}"));
        var headers = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SyncProtocol.AuthHeaderName] = SyncProtocol.Base64UrlEncode(tokenBytes),
        };
        if (_clientName is not null)
        {
            headers[SyncProtocol.ClientHeaderName] = _clientName;
        }
        var hostHeader = _pairing.Host.Contains(':') && !_pairing.Host.StartsWith('[')
            ? $"[{_host}]:{_port}"
            : $"{_host}:{_port}";
        return SyncHttpWire.SerializeRequest(method, target, hostHeader, headers, sealedBody);
    }
}
