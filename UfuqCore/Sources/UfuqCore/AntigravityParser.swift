import Foundation
#if canImport(SQLite3)
import SQLite3
#endif

public struct AntigravityUsageReport: Equatable, Sendable {
    public var tokens: Int
    public var activeCount: Int
    public var recentCount: Int
    public var resetsAt: Date?
    public var weeklyTokens: Int

    public init(tokens: Int, activeCount: Int, recentCount: Int, resetsAt: Date? = nil, weeklyTokens: Int = 0) {
        self.tokens = tokens
        self.activeCount = activeCount
        self.recentCount = recentCount
        self.resetsAt = resetsAt
        self.weeklyTokens = weeklyTokens
    }
}

/// Reads local Antigravity SQLite state read-only without touching any secrets or auth files.
///
/// Fragile undocumented source ("Beta source"): any missing file, unreadable DB, or schema change
/// returns `.unavailable` instead of throwing or crashing.
public enum AntigravityParser {
    public static let windowLength: TimeInterval = 5 * 3600
    public static let weekLength: TimeInterval = 7 * 24 * 3600

    public static func defaultConfigDir(home: String = NSHomeDirectory()) -> String {
        URL(fileURLWithPath: home).appendingPathComponent(".gemini/antigravity").path
    }

    public static func parse(
        configDir: String = defaultConfigDir(),
        now: Date = Date()
    ) -> UsageResult<AntigravityUsageReport> {
        #if canImport(SQLite3)
        let summaryPath = URL(fileURLWithPath: configDir)
            .appendingPathComponent("conversation_summaries.db").path
        guard FileManager.default.fileExists(atPath: summaryPath) else {
            return .unavailable(reason: "Antigravity summary DB missing")
        }

        let sql = """
            SELECT conversation_id, status, last_modified_time
            FROM conversation_summaries
            WHERE COALESCE(killed, 0) = 0
            ORDER BY last_modified_time DESC
            """
        guard let opened = openAndPrepareReadOnly(path: summaryPath, sql: sql) else {
            return .unavailable(reason: "Cannot open Antigravity DB")
        }
        let db = opened.db
        let stmt = opened.stmt
        defer {
            sqlite3_finalize(stmt)
            sqlite3_close(db)
        }

        let cutoff5h = now.addingTimeInterval(-windowLength)
        let cutoff7d = now.addingTimeInterval(-weekLength)
        var activeCount = 0
        var recent5hCount = 0
        var recent7d: [(id: String, in5h: Bool)] = []

        while sqlite3_step(stmt) == SQLITE_ROW {
            guard let idC = sqlite3_column_text(stmt, 0) else { continue }
            let convID = String(cString: idC)
            let status = sqlite3_column_text(stmt, 1).map { String(cString: $0) } ?? ""
            if status == "CASCADE_RUN_STATUS_RUNNING" {
                activeCount += 1
            }
            if let modDate = columnDate(stmt, index: 2), modDate >= cutoff7d {
                let in5h = modDate >= cutoff5h
                if in5h {
                    recent5hCount += 1
                }
                if recent7d.count < 200 {
                    recent7d.append((id: convID, in5h: in5h))
                }
            }
        }

        let convDir = URL(fileURLWithPath: configDir).appendingPathComponent("conversations")
        var tokens5h = 0
        var weeklyTokens = 0
        var activeConvPaths: Set<String> = []
        for item in recent7d {
            let convPath = convDir.appendingPathComponent("\(item.id).db").path
            activeConvPaths.insert(convPath)
            let convTokens = readConversationTokens(at: convPath)
            weeklyTokens = saturatingAdd(weeklyTokens, convTokens)
            if item.in5h {
                tokens5h = saturatingAdd(tokens5h, convTokens)
            }
        }
        ConversationTokenCache.shared.prune(keepingPrefix: convDir.path, activePaths: activeConvPaths)

        return .available(AntigravityUsageReport(
            tokens: tokens5h,
            activeCount: activeCount,
            recentCount: recent5hCount,
            resetsAt: nil,
            weeklyTokens: weeklyTokens
        ))
        #else
        return .unavailable(reason: "Antigravity reader requires macOS SQLite")
        #endif
    }

    #if canImport(SQLite3)
    private static func columnDate(_ stmt: OpaquePointer, index: Int32) -> Date? {
        let type = sqlite3_column_type(stmt, index)
        if type == SQLITE_INTEGER || type == SQLITE_FLOAT {
            let raw = sqlite3_column_double(stmt, index)
            // Normalize milliseconds/microseconds if stored larger than ~year 3000 in seconds.
            let seconds = raw > 1e14 ? raw / 1e6 : (raw > 1e11 ? raw / 1e3 : raw)
            return Date(timeIntervalSince1970: seconds)
        }
        if type == SQLITE_TEXT, let textC = sqlite3_column_text(stmt, index) {
            return parseDateString(String(cString: textC))
        }
        return nil
    }
    #endif

    private final class DateParserCache: @unchecked Sendable {
        static let shared = DateParserCache()
        private let lock = NSLock()
        private let isoFractional: ISO8601DateFormatter = {
            let f = ISO8601DateFormatter()
            f.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
            return f
        }()
        private let isoPlain: ISO8601DateFormatter = {
            let f = ISO8601DateFormatter()
            f.formatOptions = [.withInternetDateTime]
            return f
        }()
        private let dfMicros: DateFormatter = {
            let df = DateFormatter()
            df.locale = Locale(identifier: "en_US_POSIX")
            df.dateFormat = "yyyy-MM-dd'T'HH:mm:ss.SSSSSSXXXXX"
            return df
        }()
        private let dfSeconds: DateFormatter = {
            let df = DateFormatter()
            df.locale = Locale(identifier: "en_US_POSIX")
            df.dateFormat = "yyyy-MM-dd'T'HH:mm:ssXXXXX"
            return df
        }()

        func parse(_ normalized: String) -> Date? {
            lock.lock()
            defer { lock.unlock() }
            if let d = isoFractional.date(from: normalized) { return d }
            if let d = isoPlain.date(from: normalized) { return d }
            if let d = dfMicros.date(from: normalized) { return d }
            return dfSeconds.date(from: normalized)
        }
    }

    static func parseDateString(_ str: String) -> Date? {
        let trimmed = str.trimmingCharacters(in: .whitespacesAndNewlines)
        if let num = Double(trimmed) {
            let seconds = num > 1e14 ? num / 1e6 : (num > 1e11 ? num / 1e3 : num)
            return Date(timeIntervalSince1970: seconds)
        }
        // SQLite datetime strings use a space between date and time ("2026-11-29 06:31:37.121206+00:00").
        let normalized: String
        let utf8 = Array(trimmed.utf8)
        if utf8.count >= 11,
           utf8[4] == 0x2D, utf8[7] == 0x2D, utf8[10] == 0x20,
           (0...3).allSatisfy({ utf8[$0] >= 0x30 && utf8[$0] <= 0x39 }),
           (5...6).allSatisfy({ utf8[$0] >= 0x30 && utf8[$0] <= 0x39 }),
           (8...9).allSatisfy({ utf8[$0] >= 0x30 && utf8[$0] <= 0x39 }) {
            var copy = utf8
            copy[10] = 0x54 // 'T'
            normalized = String(decoding: copy, as: UTF8.self)
        } else {
            normalized = trimmed
        }
        return DateParserCache.shared.parse(normalized)
    }

    #if canImport(SQLite3)

    private final class ConversationTokenCache: @unchecked Sendable {
        static let shared = ConversationTokenCache()
        struct Stamp: Equatable {
            var mtime: Date
            var size: UInt64
            var walMtime: Date?
            var walSize: UInt64
        }
        struct Entry {
            var stamp: Stamp
            var tokens: Int
        }

        private let lock = NSLock()
        private var entries: [String: Entry] = [:]

        func tokens(for path: String, stamp: Stamp) -> Int? {
            lock.lock()
            defer { lock.unlock() }
            guard let entry = entries[path], entry.stamp == stamp else { return nil }
            return entry.tokens
        }

        func store(path: String, stamp: Stamp, tokens: Int) {
            lock.lock()
            defer { lock.unlock() }
            if entries.count > 512 { entries.removeAll(keepingCapacity: true) }
            entries[path] = Entry(stamp: stamp, tokens: tokens)
        }

        func prune(keepingPrefix prefix: String, activePaths: Set<String>) {
            let normalizedPrefix = prefix.hasSuffix("/") ? prefix : prefix + "/"
            lock.lock()
            defer { lock.unlock() }
            for key in entries.keys where key.hasPrefix(normalizedPrefix) && !activePaths.contains(key) {
                entries.removeValue(forKey: key)
            }
        }
    }

    private static func fileStamp(at path: String) -> ConversationTokenCache.Stamp? {
        let fm = FileManager.default
        guard let attrs = try? fm.attributesOfItem(atPath: path),
              let mtime = attrs[.modificationDate] as? Date,
              let sizeNum = attrs[.size] as? NSNumber else {
            return nil
        }
        let walPath = path + "-wal"
        let walAttrs = try? fm.attributesOfItem(atPath: walPath)
        let walMtime = walAttrs?[.modificationDate] as? Date
        let walSize = (walAttrs?[.size] as? NSNumber)?.uint64Value ?? 0
        return ConversationTokenCache.Stamp(
            mtime: mtime,
            size: sizeNum.uint64Value,
            walMtime: walMtime,
            walSize: walSize
        )
    }

    private static func readConversationTokens(at path: String) -> Int {
        guard let stamp = fileStamp(at: path) else { return 0 }
        if let cached = ConversationTokenCache.shared.tokens(for: path, stamp: stamp) {
            return cached
        }
        guard let opened = openAndPrepareReadOnly(path: path, sql: "SELECT data FROM gen_metadata") else {
            return 0
        }
        let db = opened.db
        let stmt = opened.stmt
        defer {
            sqlite3_finalize(stmt)
            sqlite3_close(db)
        }

        var total = 0
        while sqlite3_step(stmt) == SQLITE_ROW {
            guard let bytes = sqlite3_column_blob(stmt, 0) else { continue }
            let count = Int(sqlite3_column_bytes(stmt, 0))
            guard count > 0 else { continue }
            let data = Data(bytes: bytes, count: count)
            total = saturatingAdd(total, decodeGenMetadataTokens(data))
        }
        ConversationTokenCache.shared.store(path: path, stamp: stamp, tokens: total)
        return total
    }

    /// Opens a SQLite database read-only and prepares `sql`. Falls back to `immutable=1` URI
    /// when a WAL-mode database has no `-shm` file alongside it (`SQLITE_CANTOPEN` on prepare).
    private static func openAndPrepareReadOnly(path: String, sql: String) -> (db: OpaquePointer, stmt: OpaquePointer)? {
        var db: OpaquePointer?
        if sqlite3_open_v2(path, &db, SQLITE_OPEN_READONLY, nil) == SQLITE_OK, let liveDB = db {
            sqlite3_busy_timeout(liveDB, 1500)
            var stmt: OpaquePointer?
            if sqlite3_prepare_v2(liveDB, sql, -1, &stmt, nil) == SQLITE_OK, let prepared = stmt {
                return (liveDB, prepared)
            }
            sqlite3_close(liveDB)
        } else if let partial = db {
            sqlite3_close(partial)
        }

        let uri = URL(fileURLWithPath: path).absoluteString + "?immutable=1"
        var immutableDB: OpaquePointer?
        guard sqlite3_open_v2(uri, &immutableDB, SQLITE_OPEN_READONLY | SQLITE_OPEN_URI, nil) == SQLITE_OK,
              let roDB = immutableDB else {
            if let immutableDB { sqlite3_close(immutableDB) }
            return nil
        }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(roDB, sql, -1, &stmt, nil) == SQLITE_OK, let prepared = stmt else {
            sqlite3_close(roDB)
            return nil
        }
        return (roDB, prepared)
    }
    #endif

    /// Decodes `f1.f4` token fields (`f1` base, `f2` input, `f3` output, `f5` cached) from a
    /// `gen_metadata.data` protobuf blob. Returns 0 on any unexpected wire structure.
    static func decodeGenMetadataTokens(_ data: Data) -> Int {
        var total = 0
        for (field, wireType, payload) in ProtoWire.fields(in: data) {
            guard field == 1, wireType == 2 else { continue }
            for (subField, subWire, subPayload) in ProtoWire.fields(in: payload) {
                guard subField == 4, subWire == 2 else { continue }
                for (tokField, tokWire, tokVal) in ProtoWire.varints(in: subPayload) where tokWire == 0 {
                    if tokField == 1 || tokField == 2 || tokField == 3 || tokField == 5 {
                        total = saturatingAdd(total, Int(clamping: tokVal))
                    }
                }
            }
        }
        return total
    }

    private static func saturatingAdd(_ a: Int, _ b: Int) -> Int {
        let (sum, overflow) = a.addingReportingOverflow(b)
        return overflow ? Int.max : sum
    }
}

private enum ProtoWire {
    static func fields(in data: Data) -> [(field: Int, wireType: Int, payload: Data)] {
        var out: [(Int, Int, Data)] = []
        var idx = data.startIndex
        while idx < data.endIndex {
            guard let (tag, next) = readVarint(data, from: idx) else { break }
            idx = next
            let field = Int(tag >> 3)
            let wire = Int(tag & 0x07)
            switch wire {
            case 0:
                guard let (_, after) = readVarint(data, from: idx) else { return out }
                idx = after
            case 1:
                guard idx + 8 <= data.endIndex else { return out }
                idx += 8
            case 2:
                guard let (len, start) = readVarint(data, from: idx), len <= UInt64(data.endIndex - start) else {
                    return out
                }
                let end = start + Int(len)
                out.append((field, wire, data[start..<end]))
                idx = end
            case 5:
                guard idx + 4 <= data.endIndex else { return out }
                idx += 4
            default:
                return out
            }
        }
        return out
    }

    static func varints(in data: Data) -> [(field: Int, wireType: Int, value: UInt64)] {
        var out: [(Int, Int, UInt64)] = []
        var idx = data.startIndex
        while idx < data.endIndex {
            guard let (tag, next) = readVarint(data, from: idx) else { break }
            idx = next
            let field = Int(tag >> 3)
            let wire = Int(tag & 0x07)
            switch wire {
            case 0:
                guard let (val, after) = readVarint(data, from: idx) else { return out }
                out.append((field, wire, val))
                idx = after
            case 1:
                guard idx + 8 <= data.endIndex else { return out }
                idx += 8
            case 2:
                guard let (len, start) = readVarint(data, from: idx), len <= UInt64(data.endIndex - start) else {
                    return out
                }
                idx = start + Int(len)
            case 5:
                guard idx + 4 <= data.endIndex else { return out }
                idx += 4
            default:
                return out
            }
        }
        return out
    }

    private static func readVarint(_ data: Data, from start: Data.Index) -> (UInt64, Data.Index)? {
        var result: UInt64 = 0
        var shift: UInt64 = 0
        var idx = start
        while idx < data.endIndex {
            let byte = data[idx]
            idx = data.index(after: idx)
            result |= UInt64(byte & 0x7F) << shift
            if (byte & 0x80) == 0 { return (result, idx) }
            shift += 7
            if shift >= 64 { return nil }
        }
        return nil
    }
}
