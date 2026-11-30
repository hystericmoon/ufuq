package app.ufuq.core.usage

import app.ufuq.core.UsageResult
import java.nio.file.Path
import java.time.Duration
import java.time.Instant
import java.time.OffsetDateTime
import kotlin.math.floor

data class AntigravityUsageReport(
    val tokens: Long,
    val activeCount: Int,
    val recentCount: Int,
    val resetsAt: Instant? = null,
    val weeklyTokens: Long = 0L,
)

data class AntigravitySummaryRow(
    val conversationId: String,
    val status: String,
    val modifiedAt: Instant?,
)

/** Abstraction over SQLite access so `:core` stays free of JDBC/Android driver dependencies. */
interface AntigravityDatabaseReader {
    /** Returns non-killed summary rows ordered newest-first, or `null` if the DB is missing or unreadable. */
    fun readSummaries(summaryDbPath: String): List<AntigravitySummaryRow>?

    /** Returns `gen_metadata.data` blobs for one conversation DB, or an empty list if missing/unreadable. */
    fun readGenMetadataBlobs(conversationDbPath: String): List<ByteArray>
}

/**
 * Reads local Antigravity SQLite state read-only without touching any secrets or auth files.
 * Port of `UfuqCore/AntigravityParser.swift`.
 */
object AntigravityParser {
    val WINDOW_LENGTH: Duration = Duration.ofHours(5)
    val WEEK_LENGTH: Duration = Duration.ofDays(7)
    const val MAX_CONVERSATIONS = 200

    private val SPACE_DATE_RE = Regex("""^(\d{4}-\d{2}-\d{2}) """)

    fun defaultConfigDir(home: String = userHome()): String =
        Path.of(home, ".gemini", "antigravity").toString()

    fun parse(
        configDir: String = defaultConfigDir(),
        reader: AntigravityDatabaseReader,
        now: Instant = Instant.now(),
    ): UsageResult<AntigravityUsageReport> {
        val root = try {
            Path.of(expandTilde(configDir))
        } catch (e: Exception) {
            return UsageResult.Unavailable("Antigravity config dir invalid: $configDir")
        }
        val summaryPath = root.resolve("conversation_summaries.db").toString()
        val summaries = try {
            reader.readSummaries(summaryPath)
        } catch (e: Exception) {
            null
        } ?: return UsageResult.Unavailable("Antigravity summary DB missing or unreadable")

        val cutoff5h = now.minus(WINDOW_LENGTH)
        val cutoff7d = now.minus(WEEK_LENGTH)
        var activeCount = 0
        var recent5hCount = 0
        val recent7d = ArrayList<Pair<String, Boolean>>()

        for (row in summaries) {
            if (row.status == "CASCADE_RUN_STATUS_RUNNING") activeCount++
            val mod = row.modifiedAt ?: continue
            if (!mod.isBefore(cutoff7d)) {
                val in5h = !mod.isBefore(cutoff5h)
                if (in5h) recent5hCount++
                if (recent7d.size < MAX_CONVERSATIONS) {
                    recent7d += row.conversationId to in5h
                }
            }
        }

        val convDir = root.resolve("conversations")
        var tokens5h = 0L
        var weeklyTokens = 0L
        for ((id, in5h) in recent7d) {
            val convPath = runCatching { convDir.resolve("$id.db").toString() }.getOrNull() ?: continue
            val blobs = runCatching { reader.readGenMetadataBlobs(convPath) }.getOrDefault(emptyList())
            var convTokens = 0L
            for (blob in blobs) {
                convTokens = saturatingAdd(convTokens, decodeGenMetadataTokens(blob))
            }
            weeklyTokens = saturatingAdd(weeklyTokens, convTokens)
            if (in5h) tokens5h = saturatingAdd(tokens5h, convTokens)
        }

        return UsageResult.Available(
            AntigravityUsageReport(
                tokens = tokens5h,
                activeCount = activeCount,
                recentCount = recent5hCount,
                resetsAt = null,
                weeklyTokens = weeklyTokens,
            ),
        )
    }

    fun parseNumericDate(raw: Double): Instant? {
        if (!raw.isFinite()) return null
        // Normalize milliseconds/microseconds if stored larger than ~year 3000 in seconds.
        val seconds = when {
            raw > 1e14 -> raw / 1e6
            raw > 1e11 -> raw / 1e3
            else -> raw
        }
        val whole = floor(seconds).toLong()
        val nanos = ((seconds - whole) * 1_000_000_000.0).toLong().coerceIn(0L, 999_999_999L)
        return runCatching { Instant.ofEpochSecond(whole, nanos) }.getOrNull()
    }

    fun parseDateString(str: String): Instant? {
        val trimmed = str.trim()
        trimmed.toDoubleOrNull()?.let { return parseNumericDate(it) }
        val normalized = SPACE_DATE_RE.replaceFirst(trimmed, "$1T")
        runCatching { return Instant.parse(normalized) }
        runCatching { return OffsetDateTime.parse(normalized).toInstant() }
        return null
    }

    /**
     * Decodes `f1.f4` token fields (`f1` base, `f2` input, `f3` output, `f5` cached) from a
     * `gen_metadata.data` protobuf blob. Returns 0 on any unexpected wire structure.
     */
    fun decodeGenMetadataTokens(data: ByteArray): Long {
        var total = 0L
        for ((field, wire, payload) in ProtoWire.fields(data, 0, data.size)) {
            if (field != 1 || wire != 2) continue
            for ((subField, subWire, subPayload) in ProtoWire.fields(data, payload.start, payload.end)) {
                if (subField != 4 || subWire != 2) continue
                for ((tokField, tokWire, tokVal) in ProtoWire.varints(data, subPayload.start, subPayload.end)) {
                    if (tokWire == 0 && (tokField == 1 || tokField == 2 || tokField == 3 || tokField == 5)) {
                        val clamped = if (tokVal > Long.MAX_VALUE.toULong()) Long.MAX_VALUE else tokVal.toLong()
                        total = saturatingAdd(total, clamped)
                    }
                }
            }
        }
        return total
    }

    private fun saturatingAdd(a: Long, b: Long): Long = try {
        Math.addExact(a, b)
    } catch (e: ArithmeticException) {
        if (a < 0) Long.MIN_VALUE else Long.MAX_VALUE
    }
}

private data class ByteSlice(val start: Int, val end: Int)
private data class WireField(val field: Int, val wireType: Int, val slice: ByteSlice)
private data class WireVarint(val field: Int, val wireType: Int, val value: ULong)

private object ProtoWire {
    fun fields(data: ByteArray, start: Int, end: Int): List<WireField> {
        val out = ArrayList<WireField>()
        var idx = start
        while (idx < end) {
            val (tag, next) = readVarint(data, idx, end) ?: break
            idx = next
            val field = (tag shr 3).toInt()
            val wire = (tag and 0x07UL).toInt()
            when (wire) {
                0 -> {
                    val (_, after) = readVarint(data, idx, end) ?: return out
                    idx = after
                }
                1 -> {
                    if (idx + 8 > end) return out
                    idx += 8
                }
                2 -> {
                    val (len, sliceStart) = readVarint(data, idx, end) ?: return out
                    if (len > (end - sliceStart).toULong()) return out
                    val sliceEnd = sliceStart + len.toInt()
                    out += WireField(field, wire, ByteSlice(sliceStart, sliceEnd))
                    idx = sliceEnd
                }
                5 -> {
                    if (idx + 4 > end) return out
                    idx += 4
                }
                else -> return out
            }
        }
        return out
    }

    fun varints(data: ByteArray, start: Int, end: Int): List<WireVarint> {
        val out = ArrayList<WireVarint>()
        var idx = start
        while (idx < end) {
            val (tag, next) = readVarint(data, idx, end) ?: break
            idx = next
            val field = (tag shr 3).toInt()
            val wire = (tag and 0x07UL).toInt()
            when (wire) {
                0 -> {
                    val (valBits, after) = readVarint(data, idx, end) ?: return out
                    out += WireVarint(field, wire, valBits)
                    idx = after
                }
                1 -> {
                    if (idx + 8 > end) return out
                    idx += 8
                }
                2 -> {
                    val (len, sliceStart) = readVarint(data, idx, end) ?: return out
                    if (len > (end - sliceStart).toULong()) return out
                    idx = sliceStart + len.toInt()
                }
                5 -> {
                    if (idx + 4 > end) return out
                    idx += 4
                }
                else -> return out
            }
        }
        return out
    }

    private fun readVarint(data: ByteArray, start: Int, end: Int): Pair<ULong, Int>? {
        var result = 0UL
        var shift = 0
        var idx = start
        while (idx < end) {
            val byte = data[idx++].toInt() and 0xFF
            result = result or ((byte and 0x7F).toULong() shl shift)
            if ((byte and 0x80) == 0) return result to idx
            shift += 7
            if (shift >= 64) return null
        }
        return null
    }
}
