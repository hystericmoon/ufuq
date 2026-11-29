package app.ufuq.android.media

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONObject
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.TimeUnit

data class SyncedLyricLine(
    val timestampMs: Long,
    val text: String,
)

sealed interface LyricsState {
    data object Idle : LyricsState
    data object Loading : LyricsState
    data class Synced(val lines: List<SyncedLyricLine>) : LyricsState
    data class Plain(val lines: List<String>) : LyricsState
    data class Unavailable(val reason: String) : LyricsState
}

/**
 * Fetches time-synced LRC lyrics via the open, zero-key LRCLIB API
 * and parses `[mm:ss.xx]` timestamps for live animated lyrics.
 */
object SyncedLyricsClient {
    private val cache = ConcurrentHashMap<String, LyricsState>()

    private val httpClient = OkHttpClient.Builder()
        .connectTimeout(6, TimeUnit.SECONDS)
        .readTimeout(8, TimeUnit.SECONDS)
        .build()

    private val lrcLineRegex = Regex("""\[(\d{1,2}):(\d{2})(?:\.(\d{1,3}))?]""")

    suspend fun fetchLyrics(
        title: String,
        artist: String,
        album: String,
        durationMs: Long,
    ): LyricsState {
        if (title.isBlank()) return LyricsState.Idle
        val cacheKey = "${artist.lowercase()}::${title.lowercase()}::${durationMs / 1000L}"
        cache[cacheKey]?.let { return it }

        val result = withContext(Dispatchers.IO) {
            runCatching {
                val urlBuilder = "https://lrclib.net/api/get".toHttpUrl().newBuilder()
                    .addQueryParameter("track_name", title)
                    .addQueryParameter("artist_name", artist)
                if (album.isNotBlank()) urlBuilder.addQueryParameter("album_name", album)
                if (durationMs > 1_000L) urlBuilder.addQueryParameter("duration", (durationMs / 1000L).toString())

                val req = Request.Builder()
                    .url(urlBuilder.build())
                    .header("User-Agent", "Ufuq/1.0 (Android)")
                    .get()
                    .build()

                httpClient.newCall(req).execute().use { resp ->
                    if (!resp.isSuccessful) {
                        return@runCatching LyricsState.Unavailable("No synced lyrics found for this track")
                    }
                    val body = resp.body?.string().orEmpty()
                    val json = JSONObject(body)
                    val synced = json.optString("syncedLyrics", "").trim()
                    val plain = json.optString("plainLyrics", "").trim()
                    when {
                        synced.isNotEmpty() -> {
                            val parsed = parseLrc(synced)
                            if (parsed.isNotEmpty()) LyricsState.Synced(parsed)
                            else LyricsState.Plain(plain.lines().filter { it.isNotBlank() })
                        }
                        plain.isNotEmpty() -> LyricsState.Plain(plain.lines().filter { it.isNotBlank() })
                        else -> LyricsState.Unavailable("Instrumental or lyrics unavailable")
                    }
                }
            }.getOrElse {
                LyricsState.Unavailable("Could not load lyrics offline")
            }
        }
        cache[cacheKey] = result
        return result
    }

    fun parseLrc(lrcText: String): List<SyncedLyricLine> {
        val result = mutableListOf<SyncedLyricLine>()
        lrcText.lineSequence().forEach { rawLine ->
            val matches = lrcLineRegex.findAll(rawLine).toList()
            if (matches.isEmpty()) return@forEach
            val text = rawLine.replace(lrcLineRegex, "").trim()
            if (text.isEmpty()) return@forEach
            matches.forEach { m ->
                val min = m.groupValues[1].toLongOrNull() ?: 0L
                val sec = m.groupValues[2].toLongOrNull() ?: 0L
                val fracRaw = m.groupValues[3]
                val fracMs = when (fracRaw.length) {
                    1 -> (fracRaw.toLongOrNull() ?: 0L) * 100L
                    2 -> (fracRaw.toLongOrNull() ?: 0L) * 10L
                    3 -> fracRaw.toLongOrNull() ?: 0L
                    else -> 0L
                }
                val ts = min * 60_000L + sec * 1_000L + fracMs
                result.add(SyncedLyricLine(timestampMs = ts, text = text))
            }
        }
        return result.sortedBy { it.timestampMs }
    }

    fun activeLineIndex(lines: List<SyncedLyricLine>, positionMs: Long): Int {
        if (lines.isEmpty()) return -1
        var active = -1
        for (i in lines.indices) {
            if (lines[i].timestampMs <= positionMs + 150L) {
                active = i
            } else {
                break
            }
        }
        return active
    }
}
