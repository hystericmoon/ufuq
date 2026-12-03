using System.Text;
using System.Text.Json;

namespace Ufuq.Core.Usage;

public sealed record CodexRateLimits(DateTimeOffset CapturedAt, IReadOnlyList<UsageWindowReading> Readings);

public static class CodexParser
{
    private sealed record CachedFile(long Length, DateTime LastWriteUtc, CodexRateLimits? Summary);

    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, CachedFile> FileCache = new(StringComparer.OrdinalIgnoreCase);

    public static string DefaultSessionsDir(string? home = null)
    {
        var userHome = home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(userHome, ".codex", "sessions");
    }

    public static CodexRateLimits? Parse(string? sessionsDir = null, int maxFiles = 20, DateTimeOffset? now = null)
    {
        var dir = ClaudeLogParser.ExpandTilde(sessionsDir ?? DefaultSessionsDir());
        if (!Directory.Exists(dir)) return null;

        string[] rollouts;
        try
        {
            rollouts = Directory.GetFiles(dir, "rollout-*.jsonl", SearchOption.AllDirectories)
                .OrderByDescending(p => p, StringComparer.Ordinal)
                .Take(Math.Max(maxFiles, 0))
                .ToArray();
        }
        catch
        {
            return null;
        }
        if (rollouts.Length == 0) return null;

        var resolvedNow = now ?? DateTimeOffset.UtcNow;
        var latestAllowed = resolvedNow.AddDays(1);
        CodexRateLimits? best = null;
        var anyRead = false;

        foreach (var path in rollouts)
        {
            long length;
            DateTime lastWriteUtc;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) continue;
                length = info.Length;
                lastWriteUtc = info.LastWriteTimeUtc;
            }
            catch
            {
                continue;
            }

            anyRead = true;
            CachedFile? cached = null;
            lock (CacheLock)
            {
                if (FileCache.TryGetValue(path, out var hit) &&
                    hit.Length == length &&
                    hit.LastWriteUtc == lastWriteUtc &&
                    (hit.Summary is null || hit.Summary.CapturedAt <= latestAllowed))
                {
                    cached = hit;
                }
            }

            CodexRateLimits? fileBest;
            if (cached is not null)
            {
                fileBest = cached.Summary;
            }
            else
            {
                try
                {
                    fileBest = ParseFileStreaming(path, latestAllowed);
                }
                catch
                {
                    continue;
                }

                lock (CacheLock)
                {
                    if (FileCache.Count > 128) FileCache.Clear();
                    FileCache[path] = new CachedFile(length, lastWriteUtc, fileBest);
                }
            }

            if (fileBest is not null && (best is null || fileBest.CapturedAt >= best.CapturedAt))
            {
                best = fileBest;
            }
        }
        return anyRead ? best : null;
    }

    public static CodexRateLimits? ParseBytes(IEnumerable<byte[]> files, DateTimeOffset? now = null)
    {
        var resolvedNow = now ?? DateTimeOffset.UtcNow;
        var latestAllowed = resolvedNow.AddDays(1);
        CodexRateLimits? best = null;

        foreach (var data in files)
        {
            foreach (var doc in JsonLinesReader.ReadObjects(data))
            {
                if (doc is null) continue;
                using (doc)
                {
                    if (TryExtractRateLimits(doc.RootElement, latestAllowed) is { } found &&
                        (best is null || found.CapturedAt >= best.CapturedAt))
                    {
                        best = found;
                    }
                }
            }
        }
        return best;
    }

    private static CodexRateLimits? ParseFileStreaming(string path, DateTimeOffset latestAllowed)
    {
        const long tailBytes = 256L * 1024;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bufferSize: 65536);
        if (fs.Length > tailBytes)
        {
            var tailBest = ScanStream(fs, fs.Length - tailBytes, skipFirstPartialLine: true, latestAllowed);
            if (tailBest is not null) return tailBest;
            fs.Seek(0, SeekOrigin.Begin);
        }
        return ScanStream(fs, 0, skipFirstPartialLine: false, latestAllowed);
    }

    private static CodexRateLimits? ScanStream(
        FileStream fs,
        long startOffset,
        bool skipFirstPartialLine,
        DateTimeOffset latestAllowed)
    {
        fs.Seek(startOffset, SeekOrigin.Begin);
        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: startOffset == 0, bufferSize: 65536, leaveOpen: true);
        if (skipFirstPartialLine)
        {
            _ = reader.ReadLine();
        }

        CodexRateLimits? best = null;
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                using var doc = JsonDocument.Parse(line, JsonLinesReader.Options);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) continue;
                if (TryExtractRateLimits(doc.RootElement, latestAllowed) is { } found &&
                    (best is null || found.CapturedAt >= best.CapturedAt))
                {
                    best = found;
                }
            }
            catch
            {
                // skip malformed/incomplete line
            }
        }
        return best;
    }

    private static CodexRateLimits? TryExtractRateLimits(JsonElement root, DateTimeOffset latestAllowed)
    {
        if (!root.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object) return null;
        if (ClaudeLogParser.GetString(payload, "type") != "token_count") return null;
        if (!payload.TryGetProperty("rate_limits", out var limits) || limits.ValueKind != JsonValueKind.Object) return null;
        var ts = ClaudeLogParser.ParseTimestamp(root, "timestamp");
        if (ts is null || ts > latestAllowed) return null;

        var readings = ReadLimits(limits, ts.Value);
        return readings.Count == 0 ? null : new CodexRateLimits(ts.Value, readings);
    }

    private static List<UsageWindowReading> ReadLimits(JsonElement limits, DateTimeOffset capturedAt)
    {
        var outList = new List<UsageWindowReading>(2);
        var slots = new (string Name, UsageWindowKind Fallback)[]
        {
            ("primary", UsageWindowKind.Session5hInstance),
            ("secondary", UsageWindowKind.WeeklyInstance),
        };
        foreach (var (name, fallback) in slots)
        {
            if (!limits.TryGetProperty(name, out var window) || window.ValueKind != JsonValueKind.Object) continue;
            var pct = ClaudeLogParser.GetDouble(window, "used_percent");
            if (pct is null || !double.IsFinite(pct.Value)) continue;

            var minutes = ClaudeLogParser.GetDouble(window, "window_minutes");
            var kind = minutes is double m && double.IsFinite(m)
                ? (m <= 360 ? UsageWindowKind.Session5hInstance : UsageWindowKind.WeeklyInstance)
                : fallback;

            DateTimeOffset? resetsAt = null;
            var epoch = ClaudeLogParser.GetDouble(window, "resets_at");
            var secs = ClaudeLogParser.GetDouble(window, "resets_in_seconds");
            if (epoch is double ep && double.IsFinite(ep))
            {
                var normalized = ep > 1e11 ? ep / 1e3 : ep;
                resetsAt = DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round(normalized * 1000.0));
            }
            else if (secs is double s && double.IsFinite(s) && Math.Abs(s) < 1e9)
            {
                resetsAt = capturedAt.AddSeconds(s);
            }

            outList.Add(new UsageWindowReading(kind, new UsageSnapshot(Math.Clamp(pct.Value / 100.0, 0.0, 1.0), capturedAt, resetsAt)));
        }
        return outList;
    }
}
