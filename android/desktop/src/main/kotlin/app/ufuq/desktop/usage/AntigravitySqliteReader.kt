package app.ufuq.desktop.usage

import app.ufuq.core.usage.AntigravityDatabaseReader
import app.ufuq.core.usage.AntigravityParser
import app.ufuq.core.usage.AntigravitySummaryRow
import org.sqlite.SQLiteConfig
import java.io.File
import java.sql.DriverManager
import java.sql.ResultSet
import java.time.Instant

/**
 * Reads Antigravity SQLite files read-only via `sqlite-jdbc`, falling back to `immutable=1` URI
 * when a WAL-mode database has no `-shm` file alongside it.
 */
class AntigravitySqliteReader : AntigravityDatabaseReader {
    override fun readSummaries(summaryDbPath: String): List<AntigravitySummaryRow>? =
        queryReadOnly(
            path = summaryDbPath,
            sql = """
                SELECT conversation_id, status, last_modified_time
                FROM conversation_summaries
                WHERE COALESCE(killed, 0) = 0
                ORDER BY last_modified_time DESC
            """.trimIndent(),
        ) { rs ->
            buildList {
                while (rs.next()) {
                    val id = rs.getString(1) ?: continue
                    val status = rs.getString(2).orEmpty()
                    val modifiedAt = parseColumnInstant(rs.getObject(3))
                    add(AntigravitySummaryRow(id, status, modifiedAt))
                }
            }
        }

    override fun readGenMetadataBlobs(conversationDbPath: String): List<ByteArray> =
        queryReadOnly(path = conversationDbPath, sql = "SELECT data FROM gen_metadata") { rs ->
            buildList {
                while (rs.next()) {
                    val bytes = rs.getBytes(1)
                    if (bytes != null && bytes.isNotEmpty()) add(bytes)
                }
            }
        }.orEmpty()

    private fun parseColumnInstant(value: Any?): Instant? = when (value) {
        is Number -> AntigravityParser.parseNumericDate(value.toDouble())
        is String -> AntigravityParser.parseDateString(value)
        else -> null
    }

    private fun <T> queryReadOnly(path: String, sql: String, read: (ResultSet) -> T): T? {
        val file = File(path)
        if (!file.isFile) return null
        val config = SQLiteConfig().apply {
            setReadOnly(true)
            setBusyTimeout(1500)
            enableLoadExtension(false)
        }.toProperties()
        val urls = listOf(
            "jdbc:sqlite:${file.absolutePath}",
            "jdbc:sqlite:${file.toPath().toAbsolutePath().toUri()}?immutable=1",
        )
        for (url in urls) {
            val result = runCatching {
                DriverManager.getConnection(url, config).use { conn ->
                    conn.createStatement().use { stmt ->
                        stmt.queryTimeout = 3
                        stmt.executeQuery(sql).use(read)
                    }
                }
            }
            if (result.isSuccess) return result.getOrNull()
        }
        return null
    }
}
