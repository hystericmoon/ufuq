package app.ufuq.android.media

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Color
import android.media.MediaMetadata
import android.media.session.MediaController
import android.media.session.MediaSessionManager
import android.media.session.PlaybackState
import android.os.SystemClock
import android.service.notification.NotificationListenerService
import app.ufuq.android.listener.ListenerCallback
import app.ufuq.android.listener.ListenerRegistry
import app.ufuq.android.listener.UfuqNotificationListener
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch

/**
 * Follows the active media session through the shared notification listener and exposes it as
 * [state]; null when nothing plays or access is off. Reads only media sessions (title, position,
 * state); nothing is stored or sent.
 */
class MediaRepository(
    private val context: Context,
    private val scope: CoroutineScope = CoroutineScope(SupervisorJob() + Dispatchers.Default),
) : ListenerCallback {
    private val _state = MutableStateFlow<MediaState?>(null)
    val state: StateFlow<MediaState?> = _state.asStateFlow()

    private var manager: MediaSessionManager? = null
    private var controller: MediaController? = null
    private var publishJob: Job? = null
    @Volatile private var lastRawArtwork: Bitmap? = null
    @Volatile private var lastScaledArtwork: Bitmap? = null
    @Volatile private var lastAccentArgb: Int = DEFAULT_ACCENT

    private val sessionsListener = MediaSessionManager.OnActiveSessionsChangedListener { select(it.orEmpty()) }
    private val controllerCallback = object : MediaController.Callback() {
        override fun onPlaybackStateChanged(state: PlaybackState?) = publish()
        override fun onMetadataChanged(metadata: MediaMetadata?) = publish()
        override fun onSessionDestroyed() = refresh()
    }

    fun start() = ListenerRegistry.register(this)

    fun accessGranted(): Boolean = UfuqNotificationListener.isAccessGranted(context)

    override fun onConnected(service: NotificationListenerService) {
        val m = context.getSystemService(MediaSessionManager::class.java) ?: return
        manager = m
        runCatching { m.addOnActiveSessionsChangedListener(sessionsListener, UfuqNotificationListener.component(context)) }
        refresh()
    }

    override fun onDisconnected() {
        manager?.let { runCatching { it.removeOnActiveSessionsChangedListener(sessionsListener) } }
        manager = null
        publishJob?.cancel()
        publishJob = null
        bind(null)
    }

    private fun refresh() {
        val m = manager ?: return
        val sessions = try {
            m.getActiveSessions(UfuqNotificationListener.component(context))
        } catch (_: SecurityException) {
            emptyList() // access was revoked: show the empty state, never crash
        }
        select(sessions)
    }

    /** The playing session wins; otherwise the first paused one; stopped or empty ones do not count. */
    private fun select(sessions: List<MediaController>) {
        val usable = sessions.filter { it.playbackState?.state in LIVE_STATES && it.metadata != null }
        bind(usable.firstOrNull { it.playbackState?.state == PlaybackState.STATE_PLAYING } ?: usable.firstOrNull())
    }

    private fun bind(next: MediaController?) {
        if (next?.sessionToken != controller?.sessionToken) {
            controller?.let { runCatching { it.unregisterCallback(controllerCallback) } }
            controller = next
            next?.registerCallback(controllerCallback)
        }
        publish()
    }

    private fun publish() {
        val c = controller
        publishJob?.cancel()
        if (c == null) {
            _state.value = null
            return
        }
        publishJob = scope.launch {
            _state.value = runCatching { build(c) }.getOrNull()
        }
    }

    private fun build(c: MediaController): MediaState? {
        val playback = c.playbackState ?: return null
        val meta = c.metadata ?: return null
        val title = (meta.getString(MediaMetadata.METADATA_KEY_TITLE) ?: meta.getString(MediaMetadata.METADATA_KEY_DISPLAY_TITLE))
            ?.takeIf { it.isNotBlank() } ?: return null
        val rawArtwork = meta.getBitmap(MediaMetadata.METADATA_KEY_ALBUM_ART)
            ?: meta.getBitmap(MediaMetadata.METADATA_KEY_ART)
            ?: meta.getBitmap(MediaMetadata.METADATA_KEY_DISPLAY_ICON)
        val (artwork, accent) = resolveArtworkAndAccent(rawArtwork)
        return MediaState(
            title = title,
            artist = (meta.getString(MediaMetadata.METADATA_KEY_ARTIST) ?: meta.getString(MediaMetadata.METADATA_KEY_DISPLAY_SUBTITLE))?.takeIf { it.isNotBlank() },
            durationMs = meta.getLong(MediaMetadata.METADATA_KEY_DURATION).coerceAtLeast(0),
            positionMs = playback.position.coerceAtLeast(0),
            updatedAtElapsedMs = playback.lastPositionUpdateTime.takeIf { it > 0 } ?: SystemClock.elapsedRealtime(),
            speed = playback.playbackSpeed,
            playing = playback.state == PlaybackState.STATE_PLAYING,
            canSeek = playback.actions and PlaybackState.ACTION_SEEK_TO != 0L,
            packageName = c.packageName,
            album = (meta.getString(MediaMetadata.METADATA_KEY_ALBUM) ?: "").trim(),
            artwork = artwork,
            accentArgb = accent,
        )
    }

    private fun resolveArtworkAndAccent(raw: Bitmap?): Pair<Bitmap?, Int> {
        if (raw == null) return null to DEFAULT_ACCENT
        if (raw === lastRawArtwork) {
            lastScaledArtwork?.let { return it to lastAccentArgb }
        }
        val scaled = scaleDownIfNeeded(raw, MAX_ARTWORK_PX)
        val accent = dominantAccent(scaled)
        lastRawArtwork = raw
        lastScaledArtwork = scaled
        lastAccentArgb = accent
        return scaled to accent
    }

    private fun scaleDownIfNeeded(bitmap: Bitmap, maxDim: Int): Bitmap {
        val w = bitmap.width
        val h = bitmap.height
        if (w <= maxDim && h <= maxDim) return bitmap
        val scale = maxDim.toFloat() / maxOf(w, h).toFloat()
        val targetW = (w * scale).toInt().coerceAtLeast(1)
        val targetH = (h * scale).toInt().coerceAtLeast(1)
        return Bitmap.createScaledBitmap(bitmap, targetW, targetH, true)
    }

    fun togglePlayPause() {
        val c = controller ?: return
        runCatching { if (state.value?.playing == true) c.transportControls.pause() else c.transportControls.play() }
    }

    fun skipNext() {
        val c = controller ?: return
        runCatching { c.transportControls.skipToNext() }
    }

    fun skipPrevious() {
        val c = controller ?: return
        runCatching { c.transportControls.skipToPrevious() }
    }

    fun seekTo(positionMs: Long) {
        val c = controller ?: return
        runCatching { c.transportControls.seekTo(positionMs.coerceAtLeast(0)) }
    }

    private fun dominantAccent(bitmap: Bitmap): Int {
        val w = bitmap.width
        val h = bitmap.height
        if (w <= 0 || h <= 0) return 0xFF4FD1A5.toInt()
        val stepX = (w / 6).coerceAtLeast(1)
        val stepY = (h / 6).coerceAtLeast(1)
        var best = 0xFF4FD1A5.toInt()
        var bestScore = -1f
        val hsv = FloatArray(3)
        var y = stepY / 2
        while (y < h) {
            var x = stepX / 2
            while (x < w) {
                val px = bitmap.getPixel(x, y)
                Color.colorToHSV(px, hsv)
                val sat = hsv[1]
                val v = hsv[2]
                val score = sat * 1.4f + if (v in 0.25f..0.9f) 0.5f else 0f
                if (score > bestScore && sat > 0.15f) {
                    bestScore = score
                    best = px
                }
                x += stepX
            }
            y += stepY
        }
        return best
    }

    private companion object {
        const val MAX_ARTWORK_PX = 256
        const val DEFAULT_ACCENT = 0xFF4FD1A5.toInt()
        val LIVE_STATES = setOf(
            PlaybackState.STATE_PLAYING, PlaybackState.STATE_PAUSED, PlaybackState.STATE_BUFFERING,
            PlaybackState.STATE_FAST_FORWARDING, PlaybackState.STATE_REWINDING,
            PlaybackState.STATE_SKIPPING_TO_NEXT, PlaybackState.STATE_SKIPPING_TO_PREVIOUS, PlaybackState.STATE_SKIPPING_TO_QUEUE_ITEM,
        )
    }
}
