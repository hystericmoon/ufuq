package app.ufuq.android.ui.companion

import android.graphics.Bitmap
import android.os.SystemClock
import app.ufuq.android.media.MediaState
import app.ufuq.android.prayer.PrayerProgress
import app.ufuq.android.settings.AppSettings
import app.ufuq.android.sync.SyncState
import app.ufuq.android.update.UpdateStatus
import app.ufuq.android.update.UpdateUiState
import app.ufuq.core.UsageProvider
import app.ufuq.core.prayer.HijriCalendar
import app.ufuq.core.prayer.PrayerFormat
import app.ufuq.core.prayer.PrayerModule
import app.ufuq.core.prayer.PrayerTimeSlot
import app.ufuq.core.prayer.displayName
import app.ufuq.core.prayer.prayer
import app.ufuq.core.sync.PairingPayload
import app.ufuq.core.sync.SyncAgent
import app.ufuq.core.sync.SyncAgentState
import app.ufuq.core.sync.SyncReading
import app.ufuq.core.sync.SyncSnapshot
import java.time.Duration
import java.time.Instant
import java.util.Locale

enum class CompanionTab(val label: String) {
    HOME("Home"),
    TRAY("Tray"),
    PULSE("Pulse"),
    PRAYER("Prayer"),
}

data class FocusTimerState(
    val isRunning: Boolean = false,
    val totalSeconds: Int = 25 * 60,
    val remainingSeconds: Int = 25 * 60,
) {
    val formatted: String
        get() = String.format(Locale.US, "%02d:%02d", remainingSeconds / 60, remainingSeconds % 60)

    val progress: Float
        get() = if (totalSeconds > 0) 1f - (remainingSeconds.toFloat() / totalSeconds.toFloat()) else 0f
}

/** UI state bridging Ufuq's [SyncState] and [PairingPayload] to Companion screens. */
sealed interface CompanionSyncUiState {
    val snapshotOrNull: SyncSnapshot? get() = null

    data object Unpaired : CompanionSyncUiState
    data class Connecting(
        val hostName: String,
        override val snapshotOrNull: SyncSnapshot? = null,
    ) : CompanionSyncUiState

    data class Live(
        val hostName: String,
        val fingerprint: String,
        val snapshot: SyncSnapshot,
        val fetchedAtMillis: Long,
    ) : CompanionSyncUiState {
        override val snapshotOrNull: SyncSnapshot get() = snapshot
    }

    data class Unreachable(
        val hostName: String,
        val reason: String,
        override val snapshotOrNull: SyncSnapshot? = null,
    ) : CompanionSyncUiState

    data class PairAgain(val hostName: String) : CompanionSyncUiState
}

fun SyncState.toCompanionUi(pairing: PairingPayload?): CompanionSyncUiState {
    val hostName = pairing?.name?.takeIf { it.isNotBlank() } ?: pairing?.host ?: "Mac"
    return when (this) {
        SyncState.Unpaired -> CompanionSyncUiState.Unpaired
        is SyncState.Connecting -> CompanionSyncUiState.Connecting(hostName, data?.snapshot)
        is SyncState.Live -> CompanionSyncUiState.Live(
            hostName = hostName,
            fingerprint = pairing?.deviceId?.take(8) ?: "",
            snapshot = data.snapshot,
            fetchedAtMillis = data.fetchedAt.toEpochMilli(),
        )
        is SyncState.Unreachable -> CompanionSyncUiState.Unreachable(hostName, "Desktop not reachable", data?.snapshot)
        SyncState.PairAgain -> CompanionSyncUiState.PairAgain(hostName)
        is SyncState.Problem -> CompanionSyncUiState.Unreachable(hostName, reason, data?.snapshot)
    }
}

fun SyncReading.domainProvider(): UsageProvider? = when (provider) {
    "claude" -> UsageProvider.CLAUDE
    "codex" -> UsageProvider.CODEX
    "antigravity" -> UsageProvider.ANTIGRAVITY
    else -> null
}

fun SyncReading.kindDisplayLabel(): String = when (kind) {
    "session5h" -> "5-hour session"
    "weekly" -> "Weekly quota"
    "modelGroup" -> group?.takeIf { it.isNotBlank() } ?: "Model group"
    else -> kind
}

val SyncAgent.resolvedState: SyncAgentState
    get() = agentState ?: SyncAgentState.RUNNING

/** UI projection of `:core`'s [PrayerSnapshot] + [HijriCalendar] for [PrayerScreen] & [HubScreen]. */
data class CompanionPrayerEntry(
    val slot: PrayerTimeSlot,
    val name: String,
    val formattedTime: String,
    val isObligatory: Boolean,
    val isNext: Boolean,
    val isPassed: Boolean,
)

data class CompanionPrayerState(
    val locationName: String,
    val methodName: String,
    val hijriFormatted: String,
    val nextName: String,
    val countdownLabel: String,
    val progressFraction: Float,
    val isUnderTenMinutes: Boolean,
    val ramadanActive: Boolean,
    val imsakFormatted: String,
    val iftarFormatted: String,
    val entries: List<CompanionPrayerEntry>,
)

private val HIJRI_MONTHS = listOf(
    "Muharram", "Safar", "Rabiul Awal", "Rabiul Akhir",
    "Jumadil Awal", "Jumadil Akhir", "Rajab", "Syaban",
    "Ramadan", "Syawal", "Dzulkaidah", "Dzulhijjah",
)

fun buildCompanionPrayerState(
    now: Instant,
    module: PrayerModule,
    settings: AppSettings,
): CompanionPrayerState? {
    val snapshot = module.snapshot(now) ?: return null
    val progress = PrayerProgress.at(now, module)
    val zone = snapshot.zone
    val hijri = HijriCalendar.of(snapshot.date, 0)
    val monthName = HIJRI_MONTHS.getOrElse(hijri.month - 1) { "Hijri ${hijri.month}" }
    val hijriFormatted = "${hijri.day} $monthName ${hijri.year} H"

    val nextTime = snapshot.next.time
    val remaining = Duration.between(now, nextTime).coerceAtLeast(Duration.ZERO)
    val totalMin = remaining.toMinutes()
    val hrs = totalMin / 60
    val mins = totalMin % 60
    val countdownLabel = when {
        totalMin < 1L -> "<1m"
        hrs > 0L -> "${hrs}h ${mins}m"
        else -> "${mins}m"
    }

    val fajrTime = snapshot.today.firstOrNull { it.slot == PrayerTimeSlot.FAJR }?.time
    val maghribTime = snapshot.today.firstOrNull { it.slot == PrayerTimeSlot.MAGHRIB }?.time
    val imsakFormatted = fajrTime?.minus(Duration.ofMinutes(10))?.let { PrayerFormat.clock(it, zone) } ?: "--:--"
    val iftarFormatted = maghribTime?.let { PrayerFormat.clock(it, zone) } ?: "--:--"

    val entries = snapshot.today.map { slotTime ->
        val slot = slotTime.slot
        val slotName = when (slot) {
            PrayerTimeSlot.FAJR -> "Subuh"
            PrayerTimeSlot.SUNRISE -> "Terbit"
            PrayerTimeSlot.DHUHR -> "Dzuhur"
            PrayerTimeSlot.ASR -> "Ashar"
            PrayerTimeSlot.MAGHRIB -> "Maghrib"
            PrayerTimeSlot.ISHA -> "Isya"
        }
        CompanionPrayerEntry(
            slot = slot,
            name = if (slot == PrayerTimeSlot.DHUHR && snapshot.next.prayer.name == "JUMUAH") "Jumat" else slotName,
            formattedTime = PrayerFormat.clock(slotTime.time, zone),
            isObligatory = slot.prayer != null,
            isNext = snapshot.nextSlot == slot,
            isPassed = !slotTime.time.isAfter(now),
        )
    }

    return CompanionPrayerState(
        locationName = snapshot.locationName,
        methodName = settings.method.name.lowercase().replaceFirstChar { it.titlecase() }.replace('_', ' '),
        hijriFormatted = hijriFormatted,
        nextName = snapshot.next.displayName,
        countdownLabel = countdownLabel,
        progressFraction = progress?.fraction ?: 0.5f,
        isUnderTenMinutes = remaining < Duration.ofMinutes(10),
        ramadanActive = settings.ramadanManual || hijri.month == 9,
        imsakFormatted = imsakFormatted,
        iftarFormatted = iftarFormatted,
        entries = entries,
    )
}

/** UI projection of [MediaState] for Companion media cards & lyrics sheet. */
data class CompanionNowPlayingState(
    val hasMediaAccess: Boolean = false,
    val isActive: Boolean = false,
    val title: String = "",
    val artist: String = "",
    val album: String = "",
    val artwork: Bitmap? = null,
    val accentArgb: Int = 0xFF4FD1A5.toInt(),
    val isPlaying: Boolean = false,
    val positionMs: Long = 0L,
    val durationMs: Long = 0L,
    val playbackSpeed: Float = 1f,
    val updatedAtElapsedMs: Long = 0L,
) {
    fun currentPositionMs(nowRealtimeMs: Long = SystemClock.elapsedRealtime()): Long {
        if (!isActive) return 0L
        if (!isPlaying) return positionMs.coerceIn(0L, durationMs.coerceAtLeast(positionMs))
        val delta = ((nowRealtimeMs - updatedAtElapsedMs).coerceAtLeast(0L) * playbackSpeed).toLong()
        val computed = positionMs + delta
        return if (durationMs > 0L) computed.coerceIn(0L, durationMs) else computed
    }

    val trackKey: String get() = "$artist::$title::$durationMs"
}

fun MediaState?.toCompanionMedia(hasMediaAccess: Boolean): CompanionNowPlayingState {
    if (this == null) return CompanionNowPlayingState(hasMediaAccess = hasMediaAccess, isActive = false)
    return CompanionNowPlayingState(
        hasMediaAccess = hasMediaAccess,
        isActive = true,
        title = title,
        artist = artist.orEmpty(),
        album = album,
        artwork = artwork,
        accentArgb = accentArgb,
        isPlaying = playing,
        positionMs = positionMs,
        durationMs = durationMs,
        playbackSpeed = speed,
        updatedAtElapsedMs = updatedAtElapsedMs,
    )
}

/** UI projection of Ufuq's [UpdateUiState]. */
val UpdateUiState.availableVersionOrNull: String?
    get() = when (val s = status) {
        is UpdateStatus.Available -> s.update.version
        is UpdateStatus.Downloading -> s.update.version
        is UpdateStatus.Ready -> s.update.version
        else -> null
    }
