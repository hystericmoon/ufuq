package app.ufuq.android.media

import android.util.LruCache
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONArray
import org.json.JSONObject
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
    private val cache = LruCache<String, LyricsState>(50)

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
        cache.get(cacheKey)?.let { return it }

        var shouldCache = true
        val result = withContext(Dispatchers.IO) {
            runCatching {
                val exact = fetchExact(title, artist, album, durationMs)
                if (exact != null) return@runCatching exact
                val searched = fetchSearch(cleanQuery("$title $artist"))
                if (searched != null) return@runCatching searched
                LyricsState.Unavailable("No synced lyrics found for this track")
            }.getOrElse {
                shouldCache = false
                LyricsState.Unavailable("Could not load lyrics offline")
            }
        }
        if (shouldCache) {
            cache.put(cacheKey, result)
        }
        return result
    }

    private fun fetchExact(
        title: String,
        artist: String,
        album: String,
        durationMs: Long,
    ): LyricsState? {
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

        return httpClient.newCall(req).execute().use { resp ->
            if (!resp.isSuccessful) return@use null
            parseTrackObject(JSONObject(resp.body?.string().orEmpty()))
        }
    }

    private fun fetchSearch(query: String): LyricsState? {
        if (query.isBlank()) return null
        val url = "https://lrclib.net/api/search".toHttpUrl().newBuilder()
            .addQueryParameter("q", query)
            .build()
        val req = Request.Builder()
            .url(url)
            .header("User-Agent", "Ufuq/1.0 (Android)")
            .get()
            .build()

        return httpClient.newCall(req).execute().use { resp ->
            if (!resp.isSuccessful) return@use null
            val array = JSONArray(resp.body?.string().orEmpty())
            var plainFallback: LyricsState? = null
            for (i in 0 until minOf(array.length(), 8)) {
                val parsed = parseTrackObject(array.optJSONObject(i) ?: continue)
                if (parsed is LyricsState.Synced) return@use parsed
                if (plainFallback == null && parsed is LyricsState.Plain) plainFallback = parsed
            }
            plainFallback
        }
    }

    private fun parseTrackObject(json: JSONObject): LyricsState? {
        val synced = json.optString("syncedLyrics", "").trim()
        val plain = json.optString("plainLyrics", "").trim()
        return when {
            synced.isNotEmpty() -> {
                val parsed = parseLrc(synced)
                if (parsed.isNotEmpty()) LyricsState.Synced(parsed)
                else if (plain.isNotEmpty()) LyricsState.Plain(plain.lines().filter { it.isNotBlank() })
                else null
            }
            plain.isNotEmpty() -> LyricsState.Plain(plain.lines().filter { it.isNotBlank() })
            else -> null
        }
    }

    private fun cleanQuery(raw: String): String = raw
        .replace(Regex("""\((official|lyric|music|audio|video|hd|4k|remaster(ed)?).*?\)""", RegexOption.IGNORE_CASE), "")
        .replace(Regex("""\[.*?]"""), "")
        .replace(Regex("""\s+"""), " ")
        .trim()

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
