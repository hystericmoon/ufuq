using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Ufuq.Core.Usage;

public readonly record struct TokenCounts(long Input = 0, long Output = 0, long CacheCreation = 0, long CacheRead = 0)
{
    public long Total => SaturatingAdd(SaturatingAdd(Input, Output), SaturatingAdd(CacheCreation, CacheRead));

    public static TokenCounts operator +(TokenCounts a, TokenCounts b) => new(
        SaturatingAdd(a.Input, b.Input),
        SaturatingAdd(a.Output, b.Output),
        SaturatingAdd(a.CacheCreation, b.CacheCreation),
        SaturatingAdd(a.CacheRead, b.CacheRead));

    internal static long SaturatingAdd(long a, long b)
    {
        try { return checked(a + b); }
        catch (OverflowException) { return a < 0 ? long.MinValue : long.MaxValue; }
    }
}

public sealed record ClaudeUsageEntry(DateTimeOffset Timestamp, string? Model, TokenCounts Tokens);

public sealed record ClaudeUsageBlock(
    DateTimeOffset Start,
    DateTimeOffset End,
    DateTimeOffset LastActivity,
    TokenCounts Tokens,
    int MessageCount)
{
    public bool IsActive(DateTimeOffset now) => now >= Start && now < End;
}

public sealed record ClaudeUsageReport(
    IReadOnlyList<ClaudeUsageBlock> Blocks,
    IReadOnlyList<ClaudeUsageEntry> Entries,
    int FilesRead,
    int FilesFailed,
    int SkippedLines,
    int DuplicatesDropped)
{
    public ClaudeUsageBlock? CurrentBlock(DateTimeOffset now)
    {
        for (var i = Blocks.Count - 1; i >= 0; i--)
        {
            if (Blocks[i].IsActive(now)) return Blocks[i];
        }
        return null;
    }

    public TokenCounts WeeklyTokens(DateTimeOffset now)
    {
        var from = now - ClaudeLogParser.WeekLength;
        var sum = new TokenCounts();
        foreach (var e in Entries)
        {
            if (e.Timestamp > from && e.Timestamp <= now) sum += e.Tokens;
        }
        return sum;
    }
}

public static class ClaudeLogParser
{
    public static readonly TimeSpan BlockLength = TimeSpan.FromHours(5);
    public static readonly TimeSpan WeekLength = TimeSpan.FromDays(7);

    public static string DefaultConfigDir(string? envOverride = null, string? home = null)
    {
        var env = envOverride ?? Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        if (!string.IsNullOrWhiteSpace(env)) return env;
        var userHome = home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(userHome, ".claude");
    }

    public static string AccountLabel(string configDir)
    {
        var name = configDir.TrimEnd('/', '\\').Split('/', '\\').LastOrDefault() ?? string.Empty;
        var bare = name.StartsWith('.') ? name[1..] : name;
        if (bare.StartsWith("claude", StringComparison.OrdinalIgnoreCase))
        {
            var rest = bare["claude".Length..].TrimStart('-', '_', '.');
            return string.IsNullOrEmpty(rest) ? "Claude" : $"Claude {rest}";
        }
        return string.IsNullOrEmpty(name) ? "Claude" : $"Claude {name}";
    }

    public static string ExpandTilde(string path, string? home = null)
    {
        var userHome = home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (path == "~") return userHome;
        if (path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal))
        {
            var rest = path[2..];
            return string.IsNullOrEmpty(rest) ? userHome : Path.Combine(userHome, rest);
        }
        return path;
    }

    private sealed record FileParse(
        long Length,
        DateTime LastWriteUtc,
        Dictionary<string, ClaudeUsageEntry> ByKey,
        List<ClaudeUsageEntry> Keyless,
        int Skipped,
        int IntraDuplicates,
        int ValidObjects);

    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, FileParse> FileCache = new(StringComparer.OrdinalIgnoreCase);

    public static ClaudeUsageReport? Parse(string configDir)
    {
        string projects;
        try
        {
            projects = Path.Combine(ExpandTilde(configDir), "projects");
        }
        catch
        {
            return null;
        }
        if (!Directory.Exists(projects)) return null;

        string[] paths;
        try
        {
            paths = Directory.GetFiles(projects, "*.jsonl", SearchOption.AllDirectories);
            Array.Sort(paths, StringComparer.Ordinal);
        }
        catch
        {
            return null;
        }

        var fileCutoffUtc = DateTime.UtcNow.AddDays(-7.1);
        var byKey = new Dictionary<string, ClaudeUsageEntry>(StringComparer.Ordinal);
        var keyless = new List<ClaudeUsageEntry>();
        var skipped = 0;
        var duplicates = 0;
        var validObjects = 0;
        var filesRead = 0;
        var failed = 0;

        foreach (var path in paths)
        {
            long length;
            DateTime lastWriteUtc;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) continue;
                lastWriteUtc = info.LastWriteTimeUtc;
                if (lastWriteUtc < fileCutoffUtc) continue;
                length = info.Length;
            }
            catch
            {
                failed++;
                continue;
            }

            FileParse? parsed = null;
            lock (CacheLock)
            {
                if (FileCache.TryGetValue(path, out var cached) &&
                    cached.Length == length &&
                    cached.LastWriteUtc == lastWriteUtc)
                {
                    parsed = cached;
                }
            }

            if (parsed is null)
            {
                try
                {
                    parsed = ParseFileStreaming(path, length, lastWriteUtc);
                }
                catch
                {
                    parsed = null;
                }
                if (parsed is null) { failed++; continue; }

                lock (CacheLock)
                {
                    if (FileCache.Count > 512)
                    {
                        var stale = FileCache
                            .Where(kv => kv.Value.LastWriteUtc < fileCutoffUtc)
                            .Select(kv => kv.Key)
                            .ToList();
                        foreach (var k in stale) FileCache.Remove(k);
                        if (FileCache.Count > 512) FileCache.Clear();
                    }
                    FileCache[path] = parsed;
                }
            }

            filesRead++;
            skipped += parsed.Skipped;
            duplicates += parsed.IntraDuplicates;
            validObjects += parsed.ValidObjects;
            keyless.AddRange(parsed.Keyless);
            foreach (var (key, entry) in parsed.ByKey)
            {
                if (byKey.TryGetValue(key, out var existing))
                {
                    duplicates++;
                    if (entry.Tokens.Total > existing.Tokens.Total) byKey[key] = entry;
                }
                else
                {
                    byKey[key] = entry;
                }
            }
        }

        if (paths.Length > 0 && filesRead == 0 && failed > 0) return null;
        if (validObjects == 0 && skipped > 0) return null;

        var entries = byKey.Values.Concat(keyless).OrderBy(e => e.Timestamp).ToList();
        return new ClaudeUsageReport(BuildBlocks(entries), entries, filesRead, failed, skipped, duplicates);
    }

    public static ClaudeUsageReport? ParseBytes(IEnumerable<byte[]> files)
    {
        var byKey = new Dictionary<string, ClaudeUsageEntry>(StringComparer.Ordinal);
        var keyless = new List<ClaudeUsageEntry>();
        var skipped = 0;
        var duplicates = 0;
        var validObjects = 0;
        var filesRead = 0;
        foreach (var data in files)
        {
            filesRead++;
            Ingest(data, byKey, keyless, ref skipped, ref duplicates, ref validObjects);
        }
        if (validObjects == 0 && skipped > 0) return null;
        var entries = byKey.Values.Concat(keyless).OrderBy(e => e.Timestamp).ToList();
        return new ClaudeUsageReport(BuildBlocks(entries), entries, filesRead, 0, skipped, duplicates);
    }

    private static FileParse ParseFileStreaming(string path, long expectedLength, DateTime expectedLastWriteUtc)
    {
        const long maxBytes = 256L * 1024 * 1024;
        var byKey = new Dictionary<string, ClaudeUsageEntry>(StringComparer.Ordinal);
        var keyless = new List<ClaudeUsageEntry>();
        var skipped = 0;
        var duplicates = 0;
        var validObjects = 0;

        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bufferSize: 65536);
        var endsWithNewline = false;
        if (fs.Length > 0)
        {
            fs.Seek(-1, SeekOrigin.End);
            endsWithNewline = fs.ReadByte() == '\n';
        }
        var truncated = fs.Length > maxBytes;
        fs.Seek(truncated ? fs.Length - maxBytes : 0, SeekOrigin.Begin);

        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: !truncated, bufferSize: 65536);
        if (truncated)
        {
            _ = reader.ReadLine();
        }

        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            JsonDocument? doc = null;
            try
            {
                var parsed = JsonDocument.Parse(line, JsonLinesReader.Options);
                if (parsed.RootElement.ValueKind == JsonValueKind.Object) doc = parsed;
                else parsed.Dispose();
            }
            catch
            {
                doc = null;
            }

            if (doc is null)
            {
                if (!(reader.EndOfStream && !endsWithNewline)) skipped++;
                continue;
            }

            using (doc)
            {
                validObjects++;
                IngestObject(doc.RootElement, byKey, keyless, ref skipped, ref duplicates);
            }
        }

        return new FileParse(expectedLength, expectedLastWriteUtc, byKey, keyless, skipped, duplicates, validObjects);
    }

    private static void Ingest(
        byte[] data,
        Dictionary<string, ClaudeUsageEntry> byKey,
        List<ClaudeUsageEntry> keyless,
        ref int skipped,
        ref int duplicates,
        ref int validObjects)
    {
        foreach (var doc in JsonLinesReader.ReadObjects(data))
        {
            if (doc is null) { skipped++; continue; }
            using (doc)
            {
                validObjects++;
                IngestObject(doc.RootElement, byKey, keyless, ref skipped, ref duplicates);
            }
        }
    }

    private static void IngestObject(
        JsonElement root,
        Dictionary<string, ClaudeUsageEntry> byKey,
        List<ClaudeUsageEntry> keyless,
        ref int skipped,
        ref int duplicates)
    {
        if (GetString(root, "type") != "assistant") return;
        if (!root.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.Object) return;
        if (!msg.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object) return;
        var ts = ParseTimestamp(root, "timestamp");
        if (ts is null) { skipped++; return; }

        var tokens = new TokenCounts(
            Input: Math.Max(0L, GetInt64(usage, "input_tokens")),
            Output: Math.Max(0L, GetInt64(usage, "output_tokens")),
            CacheCreation: Math.Max(0L, GetInt64(usage, "cache_creation_input_tokens")),
            CacheRead: Math.Max(0L, GetInt64(usage, "cache_read_input_tokens")));
        var entry = new ClaudeUsageEntry(ts.Value, GetString(msg, "model"), tokens);

        var msgId = GetString(msg, "id");
        var reqId = GetString(root, "requestId");
        if (msgId is null && reqId is null)
        {
            keyless.Add(entry);
            return;
        }
        var key = (msgId, reqId) switch
        {
            (not null, not null) => $"m:{msgId}|r:{reqId}",
            (not null, null) => $"m:{msgId}",
            (null, not null) => $"r:{reqId}",
            _ => string.Empty,
        };
        if (byKey.TryGetValue(key, out var existing))
        {
            duplicates++;
            if (entry.Tokens.Total > existing.Tokens.Total) byKey[key] = entry;
        }
        else
        {
            byKey[key] = entry;
        }
    }

    internal static List<ClaudeUsageBlock> BuildBlocks(IReadOnlyList<ClaudeUsageEntry> entries)
    {
        var result = new List<ClaudeUsageBlock>();
        foreach (var entry in entries)
        {
            if (result.Count > 0)
            {
                var last = result[^1];
                if (entry.Timestamp < last.End && entry.Timestamp - last.LastActivity <= BlockLength)
                {
                    result[^1] = last with
                    {
                        Tokens = last.Tokens + entry.Tokens,
                        MessageCount = last.MessageCount + 1,
                        LastActivity = entry.Timestamp,
                    };
                    continue;
                }
            }
            var start = FloorToHour(entry.Timestamp);
            result.Add(new ClaudeUsageBlock(start, start + BlockLength, entry.Timestamp, entry.Tokens, 1));
        }
        return result;
    }

    private static DateTimeOffset FloorToHour(DateTimeOffset t)
    {
        var utc = t.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, TimeSpan.Zero);
    }

    internal static byte[] ReadTailSafe(string path, int maxBytes = 256 * 1024 * 1024)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (fs.Length <= maxBytes)
        {
            var buf = new byte[fs.Length];
            fs.ReadExactly(buf);
            return buf;
        }
        fs.Seek(fs.Length - maxBytes, SeekOrigin.Begin);
        var tail = new byte[maxBytes];
        fs.ReadExactly(tail);
        var nl = Array.IndexOf(tail, (byte)'\n');
        return nl >= 0 ? tail[(nl + 1)..] : [];
    }

    internal static string? GetString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    internal static long GetInt64(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var v) ? v : 0L;

    internal static double? GetDouble(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out var v) ? v : null;

    internal static DateTimeOffset? ParseTimestamp(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var el)) return null;
        if (el.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(el.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
        {
            return dto;
        }
        return null;
    }
}

internal static class JsonLinesReader
{
    internal static readonly JsonDocumentOptions Options = new() { MaxDepth = 128 };

    public static IEnumerable<JsonDocument?> ReadObjects(byte[] data)
    {
        var start = data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? 3 : 0;
        var endsWithNewline = data.Length > start && data[^1] == (byte)'\n';
        var from = start;
        while (from < data.Length)
        {
            var to = Array.IndexOf(data, (byte)'\n', from);
            if (to < 0) to = data.Length;
            var next = to + 1;

            if (to > from && !IsBlank(data, from, to))
            {
                var isLast = LastNonEmptySliceEnds(data, to);
                JsonDocument? doc = null;
                try
                {
                    var parsed = JsonDocument.Parse(data.AsMemory(from, to - from), Options);
                    if (parsed.RootElement.ValueKind == JsonValueKind.Object) doc = parsed;
                    else parsed.Dispose();
                }
                catch
                {
                    doc = null;
                }

                if (!(doc is null && !endsWithNewline && isLast))
                {
                    yield return doc;
                }
            }
            from = next;
        }
    }

    private static bool IsBlank(byte[] data, int from, int to)
    {
        for (var i = from; i < to; i++)
        {
            var b = data[i];
            if (b != (byte)' ' && b != (byte)'\r' && b != (byte)'\t') return false;
        }
        return true;
    }

    private static bool LastNonEmptySliceEnds(byte[] data, int end)
    {
        for (var i = end; i < data.Length; i++)
        {
            if (data[i] != (byte)'\n') return false;
        }
        return true;
    }
}
