using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Ufuq.Core.Usage;

public sealed record AntigravityUsageReport(
    long Tokens,
    int ActiveCount,
    int RecentCount,
    DateTimeOffset? ResetsAt = null,
    long WeeklyTokens = 0L);

public sealed record AntigravitySummaryRow(string ConversationId, string Status, DateTimeOffset? ModifiedAt);

public interface IAntigravityDatabaseReader
{
    IReadOnlyList<AntigravitySummaryRow>? ReadSummaries(string summaryDbPath);
    IReadOnlyList<byte[]> ReadGenMetadataBlobs(string conversationDbPath);
}

public sealed class SqliteAntigravityReader : IAntigravityDatabaseReader
{
    public IReadOnlyList<AntigravitySummaryRow>? ReadSummaries(string summaryDbPath) =>
        QueryReadOnly(
            summaryDbPath,
            """
            SELECT conversation_id, status, last_modified_time
            FROM conversation_summaries
            WHERE COALESCE(killed, 0) = 0
            ORDER BY last_modified_time DESC
            """,
            reader =>
            {
                var rows = new List<AntigravitySummaryRow>();
                while (reader.Read())
                {
                    if (reader.IsDBNull(0)) continue;
                    var id = reader.GetString(0);
                    var status = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
                    DateTimeOffset? mod = null;
                    if (!reader.IsDBNull(2))
                    {
                        var val = reader.GetValue(2);
                        mod = val switch
                        {
                            double d => AntigravityParser.ParseNumericDate(d),
                            long l => AntigravityParser.ParseNumericDate(l),
                            int i => AntigravityParser.ParseNumericDate(i),
                            string s => AntigravityParser.ParseDateString(s),
                            _ => null,
                        };
                    }
                    rows.Add(new AntigravitySummaryRow(id, status, mod));
                }
                return rows;
            });

    public IReadOnlyList<byte[]> ReadGenMetadataBlobs(string conversationDbPath) =>
        QueryReadOnly(
            conversationDbPath,
            "SELECT data FROM gen_metadata",
            reader =>
            {
                var blobs = new List<byte[]>();
                while (reader.Read())
                {
                    if (reader.IsDBNull(0)) continue;
                    if (reader.GetValue(0) is byte[] bytes && bytes.Length > 0) blobs.Add(bytes);
                }
                return blobs;
            }) ?? [];

    private static T? QueryReadOnly<T>(string path, string sql, Func<SqliteDataReader, T> map) where T : class
    {
        if (!File.Exists(path)) return null;
        var fullPath = Path.GetFullPath(path);
        var uri = new Uri(fullPath).AbsoluteUri + "?immutable=1";
        var connectionStrings = new[]
        {
            new SqliteConnectionStringBuilder { DataSource = fullPath, Mode = SqliteOpenMode.ReadOnly, DefaultTimeout = 2, Pooling = false }.ToString(),
            new SqliteConnectionStringBuilder { DataSource = uri, Mode = SqliteOpenMode.ReadOnly, DefaultTimeout = 2, Pooling = false }.ToString(),
        };

        foreach (var cs in connectionStrings)
        {
            try
            {
                using var conn = new SqliteConnection(cs);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = sql;
                cmd.CommandTimeout = 3;
                using var reader = cmd.ExecuteReader();
                return map(reader);
            }
            catch
            {
                // Retry with ?immutable=1 URI if WAL lacks -shm
            }
        }
        return null;
    }
}

public static partial class AntigravityParser
{
    private sealed record CachedConversation(
        long Length,
        DateTime LastWriteUtc,
        long WalLength,
        DateTime WalLastWriteUtc,
        DateTimeOffset ModifiedAt,
        long Tokens);

    private static readonly object ConvCacheLock = new();
    private static readonly Dictionary<string, CachedConversation> ConvCache = new(StringComparer.OrdinalIgnoreCase);

    public static readonly TimeSpan WindowLength = TimeSpan.FromHours(5);
    public static readonly TimeSpan WeekLength = TimeSpan.FromDays(7);
    public const int MaxConversations = 200;

    [GeneratedRegex(@"^(\d{4}-\d{2}-\d{2}) ")]
    private static partial Regex SpaceDateRegex();

    public static string DefaultConfigDir(string? home = null)
    {
        var userHome = home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(userHome, ".gemini", "antigravity");
    }

    public static AntigravityUsageReport? Parse(
        string? configDir = null,
        IAntigravityDatabaseReader? reader = null,
        DateTimeOffset? now = null)
    {
        var dir = ClaudeLogParser.ExpandTilde(configDir ?? DefaultConfigDir());
        var useFileCache = reader is null;
        var dbReader = reader ?? new SqliteAntigravityReader();
        var summaryPath = Path.Combine(dir, "conversation_summaries.db");
        var summaries = dbReader.ReadSummaries(summaryPath);
        if (summaries is null) return null;

        var resolvedNow = now ?? DateTimeOffset.UtcNow;
        var cutoff5h = resolvedNow - WindowLength;
        var cutoff7d = resolvedNow - WeekLength;
        var activeCount = 0;
        var recent5hCount = 0;
        var recent7d = new List<(string Id, bool In5h, DateTimeOffset ModifiedAt)>();

        foreach (var row in summaries)
        {
            if (row.Status == "CASCADE_RUN_STATUS_RUNNING") activeCount++;
            if (row.ModifiedAt is not DateTimeOffset mod || mod < cutoff7d) continue;
            var in5h = mod >= cutoff5h;
            if (in5h) recent5hCount++;
            if (recent7d.Count < MaxConversations) recent7d.Add((row.ConversationId, in5h, mod));
        }

        var convDir = Path.Combine(dir, "conversations");
        var tokens5h = 0L;
        var weeklyTokens = 0L;
        foreach (var (id, in5h, mod) in recent7d)
        {
            var convPath = Path.Combine(convDir, $"{id}.db");
            var convTokens = ReadConversationTokens(convPath, mod, dbReader, useFileCache);
            weeklyTokens = TokenCounts.SaturatingAdd(weeklyTokens, convTokens);
            if (in5h) tokens5h = TokenCounts.SaturatingAdd(tokens5h, convTokens);
        }

        return new AntigravityUsageReport(tokens5h, activeCount, recent5hCount, null, weeklyTokens);
    }

    private static long ReadConversationTokens(
        string convPath,
        DateTimeOffset modifiedAt,
        IAntigravityDatabaseReader dbReader,
        bool useFileCache)
    {
        if (useFileCache)
        {
            var (len, mtime, walLen, walMtime) = ReadDbStamp(convPath);
            if (len > 0)
            {
                lock (ConvCacheLock)
                {
                    if (ConvCache.TryGetValue(convPath, out var cached) &&
                        cached.Length == len &&
                        cached.LastWriteUtc == mtime &&
                        cached.WalLength == walLen &&
                        cached.WalLastWriteUtc == walMtime &&
                        cached.ModifiedAt == modifiedAt)
                    {
                        return cached.Tokens;
                    }
                }
            }

            var blobs = dbReader.ReadGenMetadataBlobs(convPath);
            var total = SumBlobs(blobs);
            if (len > 0)
            {
                lock (ConvCacheLock)
                {
                    if (ConvCache.Count > 512) ConvCache.Clear();
                    ConvCache[convPath] = new CachedConversation(len, mtime, walLen, walMtime, modifiedAt, total);
                }
            }
            return total;
        }

        return SumBlobs(dbReader.ReadGenMetadataBlobs(convPath));
    }

    private static long SumBlobs(IReadOnlyList<byte[]> blobs)
    {
        var total = 0L;
        foreach (var blob in blobs)
        {
            total = TokenCounts.SaturatingAdd(total, DecodeGenMetadataTokens(blob));
        }
        return total;
    }

    private static (long Len, DateTime Mtime, long WalLen, DateTime WalMtime) ReadDbStamp(string dbPath)
    {
        try
        {
            var info = new FileInfo(dbPath);
            if (!info.Exists) return (0, DateTime.MinValue, 0, DateTime.MinValue);
            var wal = new FileInfo(dbPath + "-wal");
            return wal.Exists
                ? (info.Length, info.LastWriteTimeUtc, wal.Length, wal.LastWriteTimeUtc)
                : (info.Length, info.LastWriteTimeUtc, 0, DateTime.MinValue);
        }
        catch
        {
            return (0, DateTime.MinValue, 0, DateTime.MinValue);
        }
    }

    public static DateTimeOffset? ParseNumericDate(double raw)
    {
        if (!double.IsFinite(raw)) return null;
        var seconds = raw > 1e14 ? raw / 1e6 : (raw > 1e11 ? raw / 1e3 : raw);
        var whole = (long)Math.Floor(seconds);
        var ticks = (long)Math.Clamp((seconds - whole) * TimeSpan.TicksPerSecond, 0, TimeSpan.TicksPerSecond - 1);
        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(whole).AddTicks(ticks);
        }
        catch
        {
            return null;
        }
    }

    public static DateTimeOffset? ParseDateString(string str)
    {
        var trimmed = str.Trim();
        if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var num))
        {
            return ParseNumericDate(num);
        }
        var normalized = SpaceDateRegex().Replace(trimmed, "$1T");
        return DateTimeOffset.TryParse(normalized, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
            ? dto
            : null;
    }

    /// <summary>Decodes `f1.f4` token fields (`f1` base, `f2` input, `f3` output, `f5` cached) from a protobuf blob.</summary>
    public static long DecodeGenMetadataTokens(ReadOnlySpan<byte> data)
    {
        var total = 0L;
        foreach (var (field, wire, start, end) in ReadFields(data, 0, data.Length))
        {
            if (field != 1 || wire != 2) continue;
            foreach (var (subField, subWire, subStart, subEnd) in ReadFields(data, start, end))
            {
                if (subField != 4 || subWire != 2) continue;
                foreach (var (tokField, tokVal) in ReadVarints(data, subStart, subEnd))
                {
                    if (tokField is 1 or 2 or 3 or 5)
                    {
                        var clamped = tokVal > long.MaxValue ? long.MaxValue : (long)tokVal;
                        total = TokenCounts.SaturatingAdd(total, clamped);
                    }
                }
            }
        }
        return total;
    }

    private static List<(int Field, int Wire, int Start, int End)> ReadFields(ReadOnlySpan<byte> data, int start, int end)
    {
        var outList = new List<(int, int, int, int)>();
        var idx = start;
        while (idx < end)
        {
            if (!TryReadVarint(data, ref idx, end, out var tag)) break;
            var field = (int)(tag >> 3);
            var wire = (int)(tag & 0x07UL);
            switch (wire)
            {
                case 0:
                    if (!TryReadVarint(data, ref idx, end, out _)) return outList;
                    break;
                case 1:
                    if (idx + 8 > end) return outList;
                    idx += 8;
                    break;
                case 2:
                    if (!TryReadVarint(data, ref idx, end, out var len) || len > (ulong)(end - idx)) return outList;
                    var sliceStart = idx;
                    var sliceEnd = sliceStart + (int)len;
                    outList.Add((field, wire, sliceStart, sliceEnd));
                    idx = sliceEnd;
                    break;
                case 5:
                    if (idx + 4 > end) return outList;
                    idx += 4;
                    break;
                default:
                    return outList;
            }
        }
        return outList;
    }

    private static List<(int Field, ulong Value)> ReadVarints(ReadOnlySpan<byte> data, int start, int end)
    {
        var outList = new List<(int, ulong)>();
        var idx = start;
        while (idx < end)
        {
            if (!TryReadVarint(data, ref idx, end, out var tag)) break;
            var field = (int)(tag >> 3);
            var wire = (int)(tag & 0x07UL);
            switch (wire)
            {
                case 0:
                    if (!TryReadVarint(data, ref idx, end, out var val)) return outList;
                    outList.Add((field, val));
                    break;
                case 1:
                    if (idx + 8 > end) return outList;
                    idx += 8;
                    break;
                case 2:
                    if (!TryReadVarint(data, ref idx, end, out var len) || len > (ulong)(end - idx)) return outList;
                    idx += (int)len;
                    break;
                case 5:
                    if (idx + 4 > end) return outList;
                    idx += 4;
                    break;
                default:
                    return outList;
            }
        }
        return outList;
    }

    private static bool TryReadVarint(ReadOnlySpan<byte> data, ref int idx, int end, out ulong value)
    {
        value = 0;
        var shift = 0;
        while (idx < end)
        {
            var b = data[idx++];
            value |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) return true;
            shift += 7;
            if (shift >= 64) return false;
        }
        return false;
    }
}
