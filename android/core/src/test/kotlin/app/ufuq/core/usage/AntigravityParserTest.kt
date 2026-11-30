package app.ufuq.core.usage

import app.ufuq.core.UsageResult
import java.io.ByteArrayOutputStream
import java.time.Duration
import java.time.Instant
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertIs
import kotlin.test.assertNotNull

class AntigravityParserTest {
    private val now = Instant.parse("2026-11-29T12:00:00Z")

    private fun varint(value: Int): ByteArray {
        val out = ByteArrayOutputStream()
        var v = value
        while (true) {
            if ((v and 0x7F.inv()) == 0) {
                out.write(v)
                return out.toByteArray()
            }
            out.write((v and 0x7F) or 0x80)
            v = v ushr 7
        }
    }

    private fun fieldVarint(field: Int, value: Int): ByteArray =
        varint((field shl 3) or 0) + varint(value)

    private fun fieldBytes(field: Int, payload: ByteArray): ByteArray =
        varint((field shl 3) or 2) + varint(payload.size) + payload

    private fun metadataBlob(f1: Int, f2: Int, f3: Int, f5: Int): ByteArray {
        val inner = fieldVarint(1, f1) + fieldVarint(2, f2) + fieldVarint(3, f3) + fieldVarint(5, f5)
        val f4 = fieldBytes(4, inner)
        return fieldBytes(1, f4)
    }

    @Test fun decodesGenMetadataProtobufTokensAndIgnoresGarbage() {
        val blob = metadataBlob(1500, 500, 200, 100)
        assertEquals(2300L, AntigravityParser.decodeGenMetadataTokens(blob))
        assertEquals(0L, AntigravityParser.decodeGenMetadataTokens(byteArrayOf(0xff.toByte(), 0xff.toByte(), 0x00)))
    }

    @Test fun parsesSpaceSeparatedAndNumericTimestamps() {
        val parsed = assertNotNull(AntigravityParser.parseDateString("2026-11-29 06:31:37.121206+00:00"))
        assertEquals(Instant.parse("2026-11-29T06:31:37.121206Z"), parsed)
        assertEquals(Instant.ofEpochSecond(1_700_000_000L), AntigravityParser.parseNumericDate(1_700_000_000.0))
        assertEquals(Instant.ofEpochMilli(1_700_000_000_000L), AntigravityParser.parseNumericDate(1_700_000_000_000.0))
        assertEquals(Instant.ofEpochSecond(1_700_000_000L), AntigravityParser.parseNumericDate(1_700_000_000_000_000.0))
    }

    @Test fun separates5HourAndWeeklyTokensAndCountsRunning() {
        val blobs = mapOf(
            "conv-5h" to listOf(metadataBlob(1000, 200, 50, 25)),
            "conv-3d" to listOf(metadataBlob(4000, 100, 0, 0)),
            "conv-old" to listOf(metadataBlob(9999, 0, 0, 0)),
        )
        val reader = object : AntigravityDatabaseReader {
            override fun readSummaries(summaryDbPath: String) = listOf(
                AntigravitySummaryRow("conv-5h", "CASCADE_RUN_STATUS_RUNNING", now.minus(Duration.ofHours(1))),
                AntigravitySummaryRow("conv-3d", "CASCADE_RUN_STATUS_IDLE", now.minus(Duration.ofDays(3))),
                AntigravitySummaryRow("conv-old", "CASCADE_RUN_STATUS_IDLE", now.minus(Duration.ofDays(10))),
            )

            override fun readGenMetadataBlobs(conversationDbPath: String): List<ByteArray> {
                val id = conversationDbPath.substringAfterLast('/').substringAfterLast('\\').removeSuffix(".db")
                return blobs[id].orEmpty()
            }
        }
        val res = AntigravityParser.parse("/tmp/ag", reader, now)
        val report = assertIs<UsageResult.Available<AntigravityUsageReport>>(res).value
        assertEquals(1275L, report.tokens)
        assertEquals(1275L + 4100L, report.weeklyTokens)
        assertEquals(1, report.activeCount)
        assertEquals(1, report.recentCount)
    }

    @Test fun missingSummaryDbIsUnavailable() {
        val reader = object : AntigravityDatabaseReader {
            override fun readSummaries(summaryDbPath: String): List<AntigravitySummaryRow>? = null
            override fun readGenMetadataBlobs(conversationDbPath: String) = emptyList<ByteArray>()
        }
        assertIs<UsageResult.Unavailable>(AntigravityParser.parse("/tmp/missing", reader, now))
    }
}
