using System.Text.Json;

namespace Ufuq.Core.Usage;

public sealed record CodexRateLimits(DateTimeOffset CapturedAt, IReadOnlyList<UsageWindowReading> Readings);

public static class CodexParser
{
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
        var files = new List<byte[]>();
        foreach (var path in rollouts)
        {
            try { files.Add(ClaudeLogParser.ReadTailSafe(path)); }
            catch { /* skip unreadable rollout */ }
        }
        return files.Count == 0 ? null : ParseBytes(files, resolvedNow);
    }

    internal static CodexRateLimits? ParseBytes(IEnumerable<byte[]> files, DateTimeOffset? now = null)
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
                    var root = doc.RootElement;
                    if (!root.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object) continue;
                    if (ClaudeLogParser.GetString(payload, "type") != "token_count") continue;
                    if (!payload.TryGetProperty("rate_limits", out var limits) || limits.ValueKind != JsonValueKind.Object) continue;
                    var ts = ClaudeLogParser.ParseTimestamp(root, "timestamp");
                    if (ts is null || ts > latestAllowed) continue;

                    var readings = ReadLimits(limits, ts.Value);
                    if (readings.Count == 0) continue;
                    if (best is null || ts.Value >= best.CapturedAt)
                    {
                        best = new CodexRateLimits(ts.Value, readings);
                    }
                }
            }
        }
        return best;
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
