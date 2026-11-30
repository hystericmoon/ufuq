package app.ufuq.core.sync

import app.ufuq.core.UsageAccount
import app.ufuq.core.UsageProvider
import app.ufuq.core.UsageSnapshot
import app.ufuq.core.UsageWindowKind
import app.ufuq.core.UsageWindowReading
import java.time.Instant
import kotlinx.serialization.KSerializer
import kotlinx.serialization.Serializable
import kotlinx.serialization.descriptors.PrimitiveKind
import kotlinx.serialization.descriptors.PrimitiveSerialDescriptor
import kotlinx.serialization.encoding.Decoder
import kotlinx.serialization.encoding.Encoder
import kotlinx.serialization.json.Json

/** Wire constants of the Mac to phone sync; the spec is `docs/sync.md`. */
object SyncProtocol {
    const val VERSION = 1
    const val AAD = "ufuq-sync-v1"
    const val NONCE_LENGTH = 12
    const val TAG_LENGTH = 16
    const val KEY_LENGTH = 32
    const val MAX_CLOCK_SKEW_SECONDS = 5 * 60L
    const val AUTH_HEADER = "X-Ufuq-Auth"
    /** Optional short phone name (e.g. "Samsung SM-S928B") the Mac shows after pairing. */
    const val CLIENT_HEADER = "X-Ufuq-Client"
    const val MAX_CLIENT_NAME_LENGTH = 64
    const val AUTH_PREFIX = "ufuq-sync-auth:"
    const val BONJOUR_TYPE = "_ufuq._tcp"

    /**
     * A readable phone name from `Build.MANUFACTURER` and `Build.MODEL`: "samsung" + "SM-S928B"
     * gives "Samsung SM-S928B"; a model that already starts with the maker is not doubled.
     */
    fun phoneName(manufacturer: String?, model: String?): String? {
        val maker = manufacturer?.trim().orEmpty().replaceFirstChar { it.titlecase() }
        val device = model?.trim().orEmpty().replaceFirstChar { it.titlecase() }
        val name = when {
            device.isEmpty() -> maker
            maker.isEmpty() || device.startsWith(maker, ignoreCase = true) -> device
            else -> "$maker $device"
        }
        return clientHeaderValue(name)
    }

    /** [name] as a header value: printable ASCII only, trimmed, at most [MAX_CLIENT_NAME_LENGTH]; null when empty. */
    fun clientHeaderValue(name: String?): String? {
        val cleaned = name.orEmpty().filter { it in ' '..'~' }.trim().take(MAX_CLIENT_NAME_LENGTH).trim()
        return cleaned.ifEmpty { null }
    }
}

/** ISO 8601 UTC, whole seconds on the wire; any ISO instant is accepted on read. */
object InstantIso : KSerializer<Instant> {
    override val descriptor = PrimitiveSerialDescriptor("app.ufuq.core.sync.InstantIso", PrimitiveKind.STRING)
    override fun serialize(encoder: Encoder, value: Instant) = encoder.encodeString(value.toString())
    override fun deserialize(decoder: Decoder): Instant = Instant.parse(decoder.decodeString())
}

internal val SyncJson = Json {
    ignoreUnknownKeys = true
    explicitNulls = false
    encodeDefaults = true
}

@Serializable
data class SyncReading(
    val accountId: String,
    val accountName: String,
    /** `claude`, `codex` or `antigravity`. */
    val provider: String,
    /** `session5h`, `weekly` or `modelGroup`. */
    val kind: String,
    val group: String? = null,
    val fraction: Double,
    @Serializable(with = InstantIso::class) val capturedAt: Instant,
    @Serializable(with = InstantIso::class) val resetsAt: Instant? = null,
    val isEstimated: Boolean = false,
) {
    /** The shared usage model, or null for a provider or kind this app version does not know. */
    fun toDomain(): Pair<UsageAccount, UsageWindowReading>? {
        val usageProvider = when (provider) {
            "claude" -> UsageProvider.CLAUDE
            "codex" -> UsageProvider.CODEX
            "antigravity" -> UsageProvider.ANTIGRAVITY
            else -> return null
        }
        val windowKind = when (kind) {
            "session5h" -> UsageWindowKind.Session5h
            "weekly" -> UsageWindowKind.Weekly
            "modelGroup" -> UsageWindowKind.ModelGroup(group ?: return null)
            else -> return null
        }
        return UsageAccount(accountId, usageProvider, accountName) to
            UsageWindowReading(windowKind, UsageSnapshot(fraction, capturedAt, resetsAt), isEstimated)
    }
}

enum class SyncAgentState { RUNNING, WAITING, DONE }

@Serializable
data class SyncAgent(
    val id: String,
    val title: String,
    /** `running`, `waiting` or `done`; see [agentState]. */
    val state: String,
    @Serializable(with = InstantIso::class) val updatedAt: Instant,
    val projectName: String? = null,
    val detail: String? = null,
) {
    /** Null for a state a newer Mac app added. */
    val agentState: SyncAgentState?
        get() = SyncAgentState.entries.firstOrNull { it.name.equals(state, ignoreCase = true) }
}

@Serializable
data class SyncNowPlaying(
    val title: String,
    val artist: String? = null,
    val album: String? = null,
    val durationSeconds: Double? = null,
    val elapsedSeconds: Double? = null,
    @Serializable(with = InstantIso::class) val timestamp: Instant? = null,
    val isPlaying: Boolean = true,
    val playbackRate: Double = 1.0,
    val appName: String? = null,
    val artworkBase64: String? = null,
    val artworkUrl: String? = null,
)

@Serializable
data class SyncTimerStatus(
    val mode: String,
    val status: String,
    val totalSeconds: Double,
    val remainingSeconds: Double,
    @Serializable(with = InstantIso::class) val targetDate: Instant? = null,
    val cycleCount: Int = 0,
)

@Serializable
data class SyncMacStatus(
    val volume: Double? = null,
    val isMuted: Boolean? = null,
    val isDndActive: Boolean? = null,
    val hasDndShortcut: Boolean = false,
    val nowPlaying: SyncNowPlaying? = null,
    val timer: SyncTimerStatus? = null,
    val shortcuts: List<String>? = null,
)

object SyncCommandKind {
    const val SET_VOLUME = "setVolume"
    const val TOGGLE_MUTE = "toggleMute"
    const val TOGGLE_DND = "toggleDnd"
    const val MEDIA_PLAY_PAUSE = "mediaPlayPause"
    const val MEDIA_NEXT = "mediaNext"
    const val MEDIA_PREVIOUS = "mediaPrevious"
    const val MEDIA_SEEK = "mediaSeek"
    const val TIMER_TOGGLE = "timerToggle"
    const val TIMER_RESET = "timerReset"
    const val LOCK_SCREEN = "lockScreen"
    const val SLEEP_DISPLAY = "sleepDisplay"
    const val RUN_SHORTCUT = "runShortcut"
}

@Serializable
data class SyncCommand(
    val kind: String,
    val value: Double? = null,
    val text: String? = null,
    @Serializable(with = InstantIso::class) val createdAt: Instant = Instant.now(),
)

@Serializable
data class SyncCommandAck(
    val version: Int = SyncProtocol.VERSION,
    @Serializable(with = InstantIso::class) val generatedAt: Instant,
    val ok: Boolean,
    val message: String? = null,
    val mac: SyncMacStatus? = null,
)

@Serializable
data class SyncSnapshot(
    val version: Int,
    @Serializable(with = InstantIso::class) val generatedAt: Instant,
    val readings: List<SyncReading>,
    val agents: List<SyncAgent>,
    val mac: SyncMacStatus? = null,
)

@Serializable
data class SyncEvent(
    val seq: Long,
    val id: String,
    val moduleId: String,
    val title: String,
    val message: String,
    /** `normal` or `critical`. */
    val priority: String,
    @Serializable(with = InstantIso::class) val createdAt: Instant,
) {
    val isCritical: Boolean get() = priority == "critical"
}

@Serializable
data class SyncEventBatch(
    val version: Int,
    @Serializable(with = InstantIso::class) val generatedAt: Instant,
    /** The cursor: pass it as `since` next time. */
    val latestSeq: Long,
    val events: List<SyncEvent>,
)

@Serializable
data class SyncBeamItem(
    val id: String,
    /** `file`, `link`, `clipboard` or `note`. */
    val kind: String,
    val title: String,
    val mimeType: String? = null,
    val text: String? = null,
    val byteSize: Long = 0L,
    @Serializable(with = InstantIso::class) val createdAt: Instant,
    val source: String = "mac",
)

@Serializable
data class SyncBeamList(
    val version: Int = SyncProtocol.VERSION,
    @Serializable(with = InstantIso::class) val generatedAt: Instant,
    val items: List<SyncBeamItem>,
)

@Serializable
data class SyncBeamPayload(
    val id: String,
    /** `file`, `link`, `clipboard` or `note`. */
    val kind: String,
    val title: String,
    val mimeType: String? = null,
    val text: String? = null,
    val fileBase64: String? = null,
    @Serializable(with = InstantIso::class) val createdAt: Instant,
)

@Serializable
data class SyncBeamAck(
    val version: Int = SyncProtocol.VERSION,
    @Serializable(with = InstantIso::class) val generatedAt: Instant,
    val id: String,
)
