using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ufuq.Core.Sync;

public static class SyncProtocol
{
    public const int Version = 1;
    public const string MdnsType = "_ufuq._tcp";
    public static readonly byte[] AssociatedData = Encoding.ASCII.GetBytes("ufuq-sync-v1");
    public const string AuthHeaderName = "X-Ufuq-Auth";
    public const string ClientHeaderName = "X-Ufuq-Client";
    public const string AuthPrefix = "ufuq-sync-auth:";
    public const int ClockSkewSeconds = 300;
    public const int MaxClientNameLength = 64;
    public const int LongPollSeconds = 30;
    public const int MaxBeamItems = 30;
    public const int MaxBeamFileBytes = 20 * 1024 * 1024;
    public const int MaxRequestHeadBytes = 8 * 1024;
    public const int MaxRequestBodyBytes = 25 * 1024 * 1024;
    public const int MaxReplayEntries = 4096;
    public const int MaxEventLogEntries = 200;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new Iso8601UtcConverter() },
    };

    public static string Base64UrlEncode(ReadOnlySpan<byte> bytes)
    {
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static byte[]? Base64UrlDecode(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = text.Trim().Replace('-', '+').Replace('_', '/');
        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
            case 1: return null;
        }
        try { return Convert.FromBase64String(s); }
        catch { return null; }
    }

    public static string? SanitizeClientName(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return null;
        var sb = new StringBuilder(Math.Min(raw.Length, MaxClientNameLength));
        foreach (var ch in raw)
        {
            if (!char.IsControl(ch) && ch <= 0x7E) sb.Append(ch);
        }
        var trimmed = sb.ToString().Trim();
        if (trimmed.Length == 0) return null;
        return trimmed.Length > MaxClientNameLength ? trimmed[..MaxClientNameLength] : trimmed;
    }

    private sealed class Iso8601UtcConverter : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var s = reader.GetString() ?? throw new JsonException("Missing timestamp");
            return DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        }

        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
        }
    }
}

/// <summary>AES-256-GCM sealer matching Swift CryptoKit `SealedBox.combined` (`nonce(12) || ciphertext || tag(16)`).</summary>
public static class SyncSealer
{
    public const int KeyLength = 32;
    public const int NonceLength = 12;
    public const int TagLength = 16;

    public static byte[] Seal(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> fixedNonce = default)
    {
        if (key.Length != KeyLength) throw new ArgumentException("Key must be 32 bytes.", nameof(key));
        var nonce = new byte[NonceLength];
        if (fixedNonce.IsEmpty) RandomNumberGenerator.Fill(nonce);
        else if (fixedNonce.Length == NonceLength) fixedNonce.CopyTo(nonce);
        else throw new ArgumentException("Nonce must be 12 bytes.", nameof(fixedNonce));

        var outBytes = new byte[NonceLength + plaintext.Length + TagLength];
        nonce.CopyTo(outBytes, 0);
        var ciphertext = outBytes.AsSpan(NonceLength, plaintext.Length);
        var tag = outBytes.AsSpan(NonceLength + plaintext.Length, TagLength);

        using var aes = new AesGcm(key, TagLength);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, SyncProtocol.AssociatedData);
        return outBytes;
    }

    public static byte[]? Open(ReadOnlySpan<byte> key, ReadOnlySpan<byte> sealedBox)
    {
        if (key.Length != KeyLength || sealedBox.Length < NonceLength + TagLength) return null;
        var nonce = sealedBox[..NonceLength];
        var ctLen = sealedBox.Length - NonceLength - TagLength;
        var ciphertext = sealedBox.Slice(NonceLength, ctLen);
        var tag = sealedBox.Slice(NonceLength + ctLen, TagLength);
        var plaintext = new byte[ctLen];
        try
        {
            using var aes = new AesGcm(key, TagLength);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, SyncProtocol.AssociatedData);
            return plaintext;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}

public sealed record PairingPayload
{
    public const string LinkPrefix = "ufuq://pair#";

    [JsonPropertyName("deviceId")] public required string DeviceId { get; init; }
    [JsonPropertyName("host")] public required string Host { get; init; }
    [JsonPropertyName("key")] public required string Key { get; init; }
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("port")] public required int Port { get; init; }
    [JsonPropertyName("v")] public int V { get; init; } = SyncProtocol.Version;

    public string ToJson() => JsonSerializer.Serialize(this, SyncProtocol.JsonOptions);

    public string ToLink() => LinkPrefix + SyncProtocol.Base64UrlEncode(Encoding.UTF8.GetBytes(ToJson()));

    public static bool TryParse(string? raw, out PairingPayload? payload)
    {
        payload = null;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var trimmed = raw.Trim();
        string json;
        if (trimmed.StartsWith(LinkPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var decoded = SyncProtocol.Base64UrlDecode(trimmed[LinkPrefix.Length..]);
            if (decoded is null) return false;
            json = Encoding.UTF8.GetString(decoded);
        }
        else
        {
            json = trimmed;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<PairingPayload>(json, SyncProtocol.JsonOptions);
            if (parsed is null || parsed.V != SyncProtocol.Version) return false;
            if (string.IsNullOrWhiteSpace(parsed.DeviceId) || string.IsNullOrWhiteSpace(parsed.Host)) return false;
            if (parsed.Port is < 1 or > 65535) return false;
            var keyBytes = SyncProtocol.Base64UrlDecode(parsed.Key);
            if (keyBytes is null || keyBytes.Length != SyncSealer.KeyLength) return false;
            payload = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }
}

public sealed record SyncUsageReading
{
    [JsonPropertyName("accountId")] public required string AccountId { get; init; }
    [JsonPropertyName("accountName")] public required string AccountName { get; init; }
    [JsonPropertyName("capturedAt")] public required DateTimeOffset CapturedAt { get; init; }
    [JsonPropertyName("fraction")] public required double Fraction { get; init; }
    [JsonPropertyName("group")] public string? Group { get; init; }
    [JsonPropertyName("isEstimated")] public required bool IsEstimated { get; init; }
    [JsonPropertyName("kind")] public required string Kind { get; init; }
    [JsonPropertyName("provider")] public required string Provider { get; init; }
    [JsonPropertyName("resetsAt")] public DateTimeOffset? ResetsAt { get; init; }
}

public sealed record SyncAgentStatus
{
    [JsonPropertyName("detail")] public string? Detail { get; init; }
    [JsonPropertyName("id")] public required string Id { get; init; }
    [JsonPropertyName("projectName")] public string? ProjectName { get; init; }
    [JsonPropertyName("state")] public required string State { get; init; }
    [JsonPropertyName("title")] public required string Title { get; init; }
    [JsonPropertyName("updatedAt")] public required DateTimeOffset UpdatedAt { get; init; }
}

public sealed record SyncNowPlaying
{
    [JsonPropertyName("album")] public string? Album { get; init; }
    [JsonPropertyName("appName")] public string? AppName { get; init; }
    [JsonPropertyName("artist")] public string? Artist { get; init; }
    [JsonPropertyName("artworkBase64")] public string? ArtworkBase64 { get; init; }
    [JsonPropertyName("artworkUrl")] public string? ArtworkUrl { get; init; }
    [JsonPropertyName("durationSeconds")] public double? DurationSeconds { get; init; }
    [JsonPropertyName("elapsedSeconds")] public double? ElapsedSeconds { get; init; }
    [JsonPropertyName("isPlaying")] public required bool IsPlaying { get; init; }
    [JsonPropertyName("playbackRate")] public double? PlaybackRate { get; init; }
    [JsonPropertyName("timestamp")] public DateTimeOffset? Timestamp { get; init; }
    [JsonPropertyName("title")] public required string Title { get; init; }
}

public sealed record SyncTimerStatus
{
    [JsonPropertyName("cycleCount")] public int CycleCount { get; init; }
    [JsonPropertyName("mode")] public string Mode { get; init; } = "countdown";
    [JsonPropertyName("remainingSeconds")] public double RemainingSeconds { get; init; }
    [JsonPropertyName("status")] public required string Status { get; init; }
    [JsonPropertyName("targetDate")] public DateTimeOffset? TargetDate { get; init; }
    [JsonPropertyName("totalSeconds")] public double TotalSeconds { get; init; }
}

public sealed record SyncMacStatus
{
    [JsonPropertyName("hasDndShortcut")] public bool HasDndShortcut { get; init; }
    [JsonPropertyName("isDndActive")] public bool? IsDndActive { get; init; }
    [JsonPropertyName("isMuted")] public bool? IsMuted { get; init; }
    [JsonPropertyName("nowPlaying")] public SyncNowPlaying? NowPlaying { get; init; }
    [JsonPropertyName("shortcuts")] public IReadOnlyList<string>? Shortcuts { get; init; }
    [JsonPropertyName("timer")] public SyncTimerStatus? Timer { get; init; }
    [JsonPropertyName("volume")] public double? Volume { get; init; }
}

public sealed record SyncSnapshot
{
    [JsonPropertyName("agents")] public required IReadOnlyList<SyncAgentStatus> Agents { get; init; }
    [JsonPropertyName("generatedAt")] public required DateTimeOffset GeneratedAt { get; init; }
    [JsonPropertyName("mac")] public SyncMacStatus? Mac { get; init; }
    [JsonPropertyName("readings")] public required IReadOnlyList<SyncUsageReading> Readings { get; init; }
    [JsonPropertyName("version")] public int Version { get; init; } = SyncProtocol.Version;
}

public sealed record SyncEvent
{
    [JsonPropertyName("createdAt")] public required DateTimeOffset CreatedAt { get; init; }
    [JsonPropertyName("id")] public required string Id { get; init; }
    [JsonPropertyName("message")] public required string Message { get; init; }
    [JsonPropertyName("moduleId")] public required string ModuleId { get; init; }
    [JsonPropertyName("priority")] public required string Priority { get; init; }
    [JsonPropertyName("seq")] public required int Seq { get; init; }
    [JsonPropertyName("title")] public required string Title { get; init; }
}

public sealed record SyncEventBatch
{
    [JsonPropertyName("events")] public required IReadOnlyList<SyncEvent> Events { get; init; }
    [JsonPropertyName("generatedAt")] public required DateTimeOffset GeneratedAt { get; init; }
    [JsonPropertyName("latestSeq")] public required int LatestSeq { get; init; }
    [JsonPropertyName("version")] public int Version { get; init; } = SyncProtocol.Version;
}

public sealed record SyncBeamItem
{
    [JsonPropertyName("byteSize")] public required int ByteSize { get; init; }
    [JsonPropertyName("createdAt")] public required DateTimeOffset CreatedAt { get; init; }
    [JsonPropertyName("id")] public required string Id { get; init; }
    [JsonPropertyName("kind")] public required string Kind { get; init; }
    [JsonPropertyName("mimeType")] public string? MimeType { get; init; }
    [JsonPropertyName("source")] public required string Source { get; init; }
    [JsonPropertyName("text")] public string? Text { get; init; }
    [JsonPropertyName("title")] public required string Title { get; init; }
}

public sealed record SyncBeamList
{
    [JsonPropertyName("generatedAt")] public required DateTimeOffset GeneratedAt { get; init; }
    [JsonPropertyName("items")] public required IReadOnlyList<SyncBeamItem> Items { get; init; }
    [JsonPropertyName("version")] public int Version { get; init; } = SyncProtocol.Version;
}

public sealed record SyncBeamPayload
{
    [JsonPropertyName("createdAt")] public required DateTimeOffset CreatedAt { get; init; }
    [JsonPropertyName("fileBase64")] public string? FileBase64 { get; init; }
    [JsonPropertyName("id")] public required string Id { get; init; }
    [JsonPropertyName("kind")] public required string Kind { get; init; }
    [JsonPropertyName("mimeType")] public string? MimeType { get; init; }
    [JsonPropertyName("text")] public string? Text { get; init; }
    [JsonPropertyName("title")] public required string Title { get; init; }
}

public sealed record SyncBeamAck
{
    [JsonPropertyName("generatedAt")] public required DateTimeOffset GeneratedAt { get; init; }
    [JsonPropertyName("id")] public required string Id { get; init; }
    [JsonPropertyName("version")] public int Version { get; init; } = SyncProtocol.Version;
}

public sealed record SyncCommand
{
    [JsonPropertyName("createdAt")] public required DateTimeOffset CreatedAt { get; init; }
    [JsonPropertyName("kind")] public required string Kind { get; init; }
    [JsonPropertyName("text")] public string? Text { get; init; }
    [JsonPropertyName("value")] public double? Value { get; init; }
}

public sealed record SyncCommandAck
{
    [JsonPropertyName("generatedAt")] public required DateTimeOffset GeneratedAt { get; init; }
    [JsonPropertyName("mac")] public SyncMacStatus? Mac { get; init; }
    [JsonPropertyName("message")] public string? Message { get; init; }
    [JsonPropertyName("ok")] public required bool Ok { get; init; }
    [JsonPropertyName("version")] public int Version { get; init; } = SyncProtocol.Version;
}

public sealed record SyncPeerRequest
{
    [JsonPropertyName("createdAt")] public required DateTimeOffset CreatedAt { get; init; }
    [JsonPropertyName("payload")] public required PairingPayload Payload { get; init; }
}

public sealed record SyncPeerAck
{
    [JsonPropertyName("accepted")] public required bool Accepted { get; init; }
    [JsonPropertyName("deviceId")] public required string DeviceId { get; init; }
    [JsonPropertyName("generatedAt")] public required DateTimeOffset GeneratedAt { get; init; }
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("version")] public int Version { get; init; } = SyncProtocol.Version;
}

public sealed class SyncReplayGuard
{
    private readonly object _lock = new();
    private readonly Dictionary<string, DateTimeOffset> _seen = [];

    public bool Accept(string canonicalToken, DateTimeOffset expiresAt, DateTimeOffset now)
    {
        lock (_lock)
        {
            if (_seen.Count >= SyncProtocol.MaxReplayEntries)
            {
                var expired = _seen.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList();
                foreach (var k in expired) _seen.Remove(k);
                while (_seen.Count >= SyncProtocol.MaxReplayEntries)
                {
                    var oldest = _seen.OrderBy(kv => kv.Value).First().Key;
                    _seen.Remove(oldest);
                }
            }
            if (_seen.TryGetValue(canonicalToken, out var prevExpiry) && prevExpiry > now) return false;
            _seen[canonicalToken] = expiresAt;
            return true;
        }
    }
}

public sealed class SyncEventLog
{
    private readonly object _lock = new();
    private readonly List<SyncEvent> _events = [];
    private TaskCompletionSource<bool> _signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _seq;

    public int LatestSeq { get { lock (_lock) return _seq; } }

    public SyncEvent Append(string id, string moduleId, string title, string message, string priority, DateTimeOffset now)
    {
        SyncEvent ev;
        TaskCompletionSource<bool> prevSignal;
        lock (_lock)
        {
            _seq++;
            ev = new SyncEvent
            {
                Seq = _seq,
                Id = id,
                ModuleId = moduleId,
                Title = title,
                Message = message,
                Priority = priority,
                CreatedAt = now,
            };
            _events.Add(ev);
            if (_events.Count > SyncProtocol.MaxEventLogEntries)
            {
                _events.RemoveAt(0);
            }
            prevSignal = _signal;
            _signal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        prevSignal.TrySetResult(true);
        return ev;
    }

    public (IReadOnlyList<SyncEvent> Events, int LatestSeq) Since(int since)
    {
        var (events, latest, _) = SinceWithSeq(since);
        return (events, latest);
    }

    internal (IReadOnlyList<SyncEvent> Events, int LatestSeq, int CurrentSeq) SinceWithSeq(int since)
    {
        lock (_lock)
        {
            var cursor = (since < 0 || since > _seq) ? 0 : since;
            var list = _events.Where(e => e.Seq > cursor).ToList();
            var latest = list.Count > 0 ? list[^1].Seq : cursor;
            return (list, latest, _seq);
        }
    }

    internal Task WaitForEventAfterAsync(int seenSeq, TimeSpan timeout, CancellationToken ct)
    {
        Task waitTask;
        lock (_lock)
        {
            if (_seq != seenSeq) return Task.CompletedTask;
            waitTask = _signal.Task;
        }
        return waitTask.WaitAsync(timeout, ct);
    }
}

public sealed class SyncBeamStore
{
    private readonly object _lock = new();
    private readonly List<(SyncBeamItem Item, string? FilePath)> _entries = [];

    public void AddItem(SyncBeamItem item, string? filePath = null)
    {
        lock (_lock)
        {
            _entries.RemoveAll(e => e.Item.Id == item.Id);
            _entries.Insert(0, (item, filePath));
            if (_entries.Count > SyncProtocol.MaxBeamItems)
            {
                _entries.RemoveRange(SyncProtocol.MaxBeamItems, _entries.Count - SyncProtocol.MaxBeamItems);
            }
        }
    }

    public IReadOnlyList<SyncBeamItem> List()
    {
        lock (_lock) return _entries.Select(e => e.Item).ToList();
    }

    public byte[]? ReadFileBytes(string id)
    {
        string? path;
        lock (_lock)
        {
            path = _entries.FirstOrDefault(e => e.Item.Id == id).FilePath;
        }
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        try
        {
            var info = new FileInfo(path);
            if (info.Length > SyncProtocol.MaxBeamFileBytes) return null;
            return File.ReadAllBytes(path);
        }
        catch
        {
            return null;
        }
    }
}
