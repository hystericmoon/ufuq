using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Ufuq.Core.Sync;

public sealed record SyncHttpRequest(
    string Method,
    string Path,
    IReadOnlyDictionary<string, string> Query,
    IReadOnlyDictionary<string, string> Headers,
    byte[] Body)
{
    public string? Header(string name) =>
        Headers.TryGetValue(name, out var v) ? v : null;
}

public sealed record SyncHttpResponse(int StatusCode, byte[] Body)
{
    public static SyncHttpResponse Empty(int status) => new(status, []);

    public string ReasonPhrase => StatusCode switch
    {
        200 => "OK",
        400 => "Bad Request",
        401 => "Unauthorized",
        404 => "Not Found",
        405 => "Method Not Allowed",
        413 => "Content Too Large",
        431 => "Request Header Fields Too Large",
        _ => "Internal Server Error",
    };

    public byte[] Serialize()
    {
        var sb = new StringBuilder();
        sb.Append($"HTTP/1.1 {StatusCode} {ReasonPhrase}\r\n");
        if (Body.Length > 0)
        {
            sb.Append("Content-Type: application/octet-stream\r\n");
        }
        sb.Append($"Content-Length: {Body.Length}\r\n");
        sb.Append("Cache-Control: no-store\r\n");
        sb.Append("Connection: close\r\n\r\n");
        var head = Encoding.ASCII.GetBytes(sb.ToString());
        if (Body.Length == 0) return head;
        var full = new byte[head.Length + Body.Length];
        head.CopyTo(full, 0);
        Body.CopyTo(full, head.Length);
        return full;
    }
}

public static class HttpRequestParser
{
    public static (SyncHttpRequest? Request, int ErrorStatus) ParseHead(ReadOnlySpan<byte> headBytes, out int contentLength)
    {
        contentLength = 0;
        if (headBytes.Length > SyncProtocol.MaxRequestHeadBytes) return (null, 431);

        string headText;
        try
        {
            headText = Encoding.UTF8.GetString(headBytes);
        }
        catch
        {
            return (null, 400);
        }

        var lines = headText.Split(["\r\n"], StringSplitOptions.None);
        if (lines.Length == 0) return (null, 400);

        var reqLine = lines[0].Split(' ');
        if (reqLine.Length != 3) return (null, 400);
        var method = reqLine[0];
        var rawTarget = reqLine[1];
        var version = reqLine[2];

        if (string.IsNullOrEmpty(method) || method.Any(c => c is < 'A' or > 'Z')) return (null, 400);
        if (!rawTarget.StartsWith('/')) return (null, 400);
        if (!version.StartsWith("HTTP/1.", StringComparison.Ordinal)) return (null, 400);

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrEmpty(line)) continue;
            var colon = line.IndexOf(':');
            if (colon <= 0) return (null, 400);
            var key = line[..colon].Trim();
            var val = line[(colon + 1)..].Trim();
            if (string.IsNullOrEmpty(key)) return (null, 400);
            headers[key] = val;
        }

        if (headers.ContainsKey("Transfer-Encoding")) return (null, 413);

        if (headers.TryGetValue("Content-Length", out var clStr))
        {
            if (!int.TryParse(clStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out contentLength))
                return (null, 400);
            if (contentLength < 0 || contentLength > SyncProtocol.MaxRequestBodyBytes)
                return (null, 413);
        }

        if (method is not ("GET" or "POST")) return (null, 405);
        if (method == "GET" && contentLength != 0) return (null, 413);

        var qIdx = rawTarget.IndexOf('?');
        var path = qIdx >= 0 ? rawTarget[..qIdx] : rawTarget;
        var query = new Dictionary<string, string>(StringComparer.Ordinal);
        if (qIdx >= 0 && qIdx + 1 < rawTarget.Length)
        {
            foreach (var part in rawTarget[(qIdx + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = part.IndexOf('=');
                if (eq >= 0)
                {
                    var k = WebUtility.UrlDecode(part[..eq]);
                    var v = WebUtility.UrlDecode(part[(eq + 1)..]);
                    query[k] = v;
                }
                else
                {
                    query[WebUtility.UrlDecode(part)] = string.Empty;
                }
            }
        }

        return (new SyncHttpRequest(method, path, query, headers, []), 0);
    }
}

public sealed class SyncRouter
{
    private readonly byte[] _key;
    private readonly SyncReplayGuard _replayGuard = new();
    private readonly SyncEventLog _eventLog;
    private readonly SyncBeamStore _beamStore;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<Task<SyncSnapshot>> _snapshotProvider;
    private readonly Func<SyncBeamPayload, Task>? _onBeamReceived;
    private readonly Func<SyncCommand, Task<SyncCommandAck>>? _onCommand;
    private readonly Func<PairingPayload, Task<SyncPeerAck>>? _onPeerReceived;
    private readonly Action<string?>? _onClientAuthenticated;

    public SyncRouter(
        byte[] key,
        SyncEventLog eventLog,
        SyncBeamStore beamStore,
        Func<Task<SyncSnapshot>> snapshotProvider,
        Func<SyncBeamPayload, Task>? onBeamReceived = null,
        Func<SyncCommand, Task<SyncCommandAck>>? onCommand = null,
        Action<string?>? onClientAuthenticated = null,
        Func<DateTimeOffset>? clock = null,
        Func<PairingPayload, Task<SyncPeerAck>>? onPeerReceived = null)
    {
        if (key.Length != SyncSealer.KeyLength) throw new ArgumentException("Key must be 32 bytes.", nameof(key));
        _key = [.. key];
        _eventLog = eventLog;
        _beamStore = beamStore;
        _snapshotProvider = snapshotProvider;
        _onBeamReceived = onBeamReceived;
        _onCommand = onCommand;
        _onClientAuthenticated = onClientAuthenticated;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _onPeerReceived = onPeerReceived;
    }

    public async Task<SyncHttpResponse> HandleAsync(SyncHttpRequest request, CancellationToken ct = default)
    {
        var now = _clock();
        if (!Authenticate(request.Header("X-Ufuq-Auth"), now))
        {
            return SyncHttpResponse.Empty(401);
        }

        _onClientAuthenticated?.Invoke(SyncProtocol.SanitizeClientName(request.Header("X-Ufuq-Client")));

        try
        {
            return request.Path switch
            {
                "/v1/snapshot" => await HandleSnapshotAsync(request),
                "/v1/events" => await HandleEventsAsync(request, ct),
                "/v1/beam" => await HandleBeamAsync(request, now),
                "/v1/beam/file" => HandleBeamFile(request),
                "/v1/command" => await HandleCommandAsync(request, now),
                "/v1/peer" => await HandlePeerAsync(request, now),
                _ => SyncHttpResponse.Empty(404),
            };
        }
        catch
        {
            return SyncHttpResponse.Empty(500);
        }
    }

    private bool Authenticate(string? authHeader, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(authHeader)) return false;
        var rawBytes = SyncProtocol.Base64UrlDecode(authHeader);
        if (rawBytes is null) return false;
        var plainBytes = SyncSealer.Open(_key, rawBytes);
        if (plainBytes is null) return false;

        var plain = Encoding.UTF8.GetString(plainBytes);
        if (!plain.StartsWith(SyncProtocol.AuthPrefix, StringComparison.Ordinal)) return false;
        if (!long.TryParse(plain[SyncProtocol.AuthPrefix.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var unixSec))
            return false;

        var issuedAt = DateTimeOffset.FromUnixTimeSeconds(unixSec);
        if (Math.Abs((now - issuedAt).TotalSeconds) > SyncProtocol.ClockSkewSeconds) return false;

        var canonical = SyncProtocol.Base64UrlEncode(rawBytes);
        return _replayGuard.Accept(canonical, issuedAt.AddSeconds(SyncProtocol.ClockSkewSeconds), now);
    }

    private async Task<SyncHttpResponse> HandleSnapshotAsync(SyncHttpRequest req)
    {
        if (req.Method != "GET") return SyncHttpResponse.Empty(405);
        var snapshot = await _snapshotProvider();
        return SealJson(snapshot);
    }

    private async Task<SyncHttpResponse> HandleEventsAsync(SyncHttpRequest req, CancellationToken ct)
    {
        if (req.Method != "GET") return SyncHttpResponse.Empty(405);
        var since = req.Query.TryGetValue("since", out var s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0;

        var (events, latest, seq) = _eventLog.SinceWithSeq(since);
        if (events.Count == 0)
        {
            var deadline = _clock().AddSeconds(SyncProtocol.LongPollSeconds);
            while (!ct.IsCancellationRequested)
            {
                var remaining = deadline - _clock();
                if (remaining <= TimeSpan.Zero) break;
                try
                {
                    await _eventLog.WaitForEventAfterAsync(seq, remaining, ct).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    break;
                }
                (events, latest, seq) = _eventLog.SinceWithSeq(since);
                if (events.Count > 0) break;
            }
        }

        return SealJson(new SyncEventBatch
        {
            Events = events,
            GeneratedAt = _clock(),
            LatestSeq = latest,
        });
    }

    private async Task<SyncHttpResponse> HandleBeamAsync(SyncHttpRequest req, DateTimeOffset now)
    {
        if (req.Method == "GET")
        {
            return SealJson(new SyncBeamList
            {
                GeneratedAt = now,
                Items = _beamStore.List(),
            });
        }
        if (req.Method != "POST") return SyncHttpResponse.Empty(405);

        var plain = SyncSealer.Open(_key, req.Body);
        if (plain is null) return SyncHttpResponse.Empty(400);
        SyncBeamPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<SyncBeamPayload>(plain, SyncProtocol.JsonOptions);
        }
        catch
        {
            return SyncHttpResponse.Empty(400);
        }

        if (payload is null || string.IsNullOrWhiteSpace(payload.Id) || string.IsNullOrWhiteSpace(payload.Title))
            return SyncHttpResponse.Empty(400);
        if (Math.Abs((now - payload.CreatedAt).TotalSeconds) > SyncProtocol.ClockSkewSeconds)
            return SyncHttpResponse.Empty(400);

        if (_onBeamReceived is not null) await _onBeamReceived(payload);
        return SealJson(new SyncBeamAck { GeneratedAt = _clock(), Id = payload.Id });
    }

    private SyncHttpResponse HandleBeamFile(SyncHttpRequest req)
    {
        if (req.Method != "GET") return SyncHttpResponse.Empty(405);
        if (!req.Query.TryGetValue("id", out var id) || string.IsNullOrWhiteSpace(id))
            return SyncHttpResponse.Empty(404);
        var raw = _beamStore.ReadFileBytes(id);
        if (raw is null) return SyncHttpResponse.Empty(404);
        return new SyncHttpResponse(200, SyncSealer.Seal(_key, raw));
    }

    private async Task<SyncHttpResponse> HandleCommandAsync(SyncHttpRequest req, DateTimeOffset now)
    {
        if (req.Method != "POST") return SyncHttpResponse.Empty(405);
        var plain = SyncSealer.Open(_key, req.Body);
        if (plain is null) return SyncHttpResponse.Empty(400);

        SyncCommand? cmd;
        try
        {
            cmd = JsonSerializer.Deserialize<SyncCommand>(plain, SyncProtocol.JsonOptions);
        }
        catch
        {
            return SyncHttpResponse.Empty(400);
        }

        if (cmd is null || string.IsNullOrWhiteSpace(cmd.Kind)) return SyncHttpResponse.Empty(400);
        if (Math.Abs((now - cmd.CreatedAt).TotalSeconds) > SyncProtocol.ClockSkewSeconds)
            return SyncHttpResponse.Empty(400);

        var ack = _onCommand is not null
            ? await _onCommand(cmd)
            : new SyncCommandAck { GeneratedAt = _clock(), Ok = false, Message = "Not supported" };
        return SealJson(ack);
    }

    private async Task<SyncHttpResponse> HandlePeerAsync(SyncHttpRequest req, DateTimeOffset now)
    {
        if (req.Method != "POST") return SyncHttpResponse.Empty(405);
        var plain = SyncSealer.Open(_key, req.Body);
        if (plain is null) return SyncHttpResponse.Empty(400);

        SyncPeerRequest? peerReq;
        try
        {
            peerReq = JsonSerializer.Deserialize<SyncPeerRequest>(plain, SyncProtocol.JsonOptions);
        }
        catch
        {
            return SyncHttpResponse.Empty(400);
        }

        if (peerReq?.Payload is null || !PairingPayload.TryParse(peerReq.Payload.ToJson(), out var validPayload) || validPayload is null)
            return SyncHttpResponse.Empty(400);
        if (Math.Abs((now - peerReq.CreatedAt).TotalSeconds) > SyncProtocol.ClockSkewSeconds)
            return SyncHttpResponse.Empty(400);

        var ack = _onPeerReceived is not null
            ? await _onPeerReceived(validPayload)
            : new SyncPeerAck { Accepted = false, DeviceId = string.Empty, GeneratedAt = _clock() };
        return SealJson(ack);
    }

    private SyncHttpResponse SealJson<T>(T value)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(value, SyncProtocol.JsonOptions);
        return new SyncHttpResponse(200, SyncSealer.Seal(_key, json));
    }
}
