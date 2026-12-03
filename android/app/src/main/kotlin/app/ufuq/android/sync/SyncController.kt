package app.ufuq.android.sync

import app.ufuq.core.PeekEvent
import app.ufuq.core.UsageResult
import app.ufuq.core.sync.AesGcmSealer
import app.ufuq.core.sync.HttpSyncClient
import app.ufuq.core.sync.PairingPayload
import app.ufuq.core.sync.SocketTransport
import app.ufuq.core.sync.SyncBeamAck
import app.ufuq.core.sync.SyncBeamItem
import app.ufuq.core.sync.SyncBeamList
import app.ufuq.core.sync.SyncBeamPayload
import app.ufuq.core.sync.SyncClient
import app.ufuq.core.sync.SyncCommand
import app.ufuq.core.sync.SyncCommandAck
import app.ufuq.core.sync.SyncEvent
import java.time.Clock
import java.time.Duration
import java.util.Collections
import java.util.concurrent.ConcurrentHashMap
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.BufferOverflow
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withTimeoutOrNull

data class HostBeamEvent(
    val deviceId: String,
    val hostName: String,
    val item: SyncBeamItem,
)

/**
 * Keeps links alive to all paired desktops while the app or the island is visible: a snapshot
 * every 30 s and a long-poll for events, with backoff on failure. The selected active desktop
 * drives [state], while all saved desktops stay connected for tagged peeks and incoming File Beams.
 */
class SyncController(
    private val source: PairingSource,
    private val scope: CoroutineScope,
    private val strings: SyncStrings,
    private val locator: MacLocator = MacLocator { it },
    /** This phone's name, sent to each desktop so it can show which phone is paired. */
    clientName: String? = null,
    private val clientFactory: (PairingPayload) -> SyncClient = { p ->
        HttpSyncClient(p, AesGcmSealer(p.keyBytes), p.host, transport = SocketTransport(), clientName = clientName)
    },
    private val clock: Clock = Clock.systemUTC(),
    private val online: () -> Boolean = { true },
    private val snapshotInterval: Duration = Duration.ofSeconds(30),
    private val onlineFlow: StateFlow<Boolean>? = null,
) {
    private class HostRuntime(
        var pairing: PairingPayload,
        var job: Job? = null,
        var cursor: Long = 0L,
        @Volatile var client: SyncClient? = null,
        @Volatile var needsRelocate: Boolean = false,
        val clientMutex: Mutex = Mutex(),
        val seenBeamIds: MutableSet<String> = Collections.synchronizedSet(mutableSetOf()),
        val nudge: MutableSharedFlow<Unit> = MutableSharedFlow(extraBufferCapacity = 1, onBufferOverflow = BufferOverflow.DROP_OLDEST),
    )

    private val _state = MutableStateFlow<SyncState>(SyncState.Unpaired)
    val state: StateFlow<SyncState> = _state

    private val _hostStates = MutableStateFlow<Map<String, SyncState>>(emptyMap())
    val hostStates: StateFlow<Map<String, SyncState>> = _hostStates

    private val _peeks = MutableSharedFlow<PeekEvent>(extraBufferCapacity = 16, onBufferOverflow = BufferOverflow.DROP_OLDEST)

    /** Peeks from paired desktops' event logs and agent state changes (tagged when multiple hosts exist). */
    val peeks: SharedFlow<PeekEvent> = _peeks

    private val _events = MutableSharedFlow<SyncEvent>(extraBufferCapacity = 32, onBufferOverflow = BufferOverflow.DROP_OLDEST)

    /** Raw sync events received from paired desktops, for local history persistence. */
    val events: SharedFlow<SyncEvent> = _events

    private val _beamItems = MutableSharedFlow<SyncBeamItem>(extraBufferCapacity = 32, onBufferOverflow = BufferOverflow.DROP_OLDEST)

    /** Items beamed from desktop that haven't been processed yet. */
    val beamItems: SharedFlow<SyncBeamItem> = _beamItems

    private val _freshBeamItems = MutableSharedFlow<SyncBeamItem>(extraBufferCapacity = 32, onBufferOverflow = BufferOverflow.DROP_OLDEST)

    /** Newly beamed items received after initial sync (for tap-to-open notifications). */
    val freshBeamItems: SharedFlow<SyncBeamItem> = _freshBeamItems

    private val _taggedBeamItems = MutableSharedFlow<HostBeamEvent>(extraBufferCapacity = 32, onBufferOverflow = BufferOverflow.DROP_OLDEST)
    val taggedBeamItems: SharedFlow<HostBeamEvent> = _taggedBeamItems

    private val _taggedFreshBeamItems = MutableSharedFlow<HostBeamEvent>(extraBufferCapacity = 32, onBufferOverflow = BufferOverflow.DROP_OLDEST)
    val taggedFreshBeamItems: SharedFlow<HostBeamEvent> = _taggedFreshBeamItems

    private var holders = 0
    private var watchJob: Job? = null
    private val runtimes = ConcurrentHashMap<String, HostRuntime>()
    @Volatile private var activeDeviceId: String? = null
    @Volatile private var multiHostCount: Int = 0

    fun acquire() {
        holders++
        if (watchJob == null) {
            watchJob = scope.launch { watchPairings() }
        }
    }

    /** Fetches a snapshot now on the active host instead of waiting out the interval. */
    fun refreshNow() {
        val activeId = activeDeviceId
        if (activeId != null) {
            runtimes[activeId]?.nudge?.tryEmit(Unit)
        } else {
            runtimes.values.forEach { it.nudge.tryEmit(Unit) }
        }
    }

    fun release() {
        holders = (holders - 1).coerceAtLeast(0)
        if (holders == 0) {
            watchJob?.cancel()
            watchJob = null
            runtimes.values.forEach {
                it.job?.cancel()
                it.job = null
            }
        }
    }

    private suspend fun watchPairings() = coroutineScope {
        launch {
            source.pairing.collect { active ->
                activeDeviceId = active?.deviceId
                publishActiveState()
            }
        }
        launch {
            source.pairings.collect { list ->
                multiHostCount = list.size
                val desiredIds = list.map { it.deviceId }.toSet()

                // Stop removed hosts.
                val removedIds = runtimes.keys.filter { it !in desiredIds }
                removedIds.forEach { id ->
                    runtimes.remove(id)?.let { rt ->
                        rt.job?.cancel()
                        rt.client = null
                    }
                    updateHostState(id, null)
                }

                // Start or update saved hosts.
                list.forEach { pairing ->
                    val existing = runtimes[pairing.deviceId]
                    if (existing == null) {
                        val rt = HostRuntime(pairing)
                        runtimes[pairing.deviceId] = rt
                        updateHostState(pairing.deviceId, SyncState.Connecting(null))
                        rt.job = scope.launch { linkHost(rt) }
                    } else if (existing.pairing != pairing) {
                        existing.job?.cancel()
                        existing.pairing = pairing
                        existing.client = null
                        existing.cursor = 0L
                        existing.seenBeamIds.clear()
                        updateHostState(pairing.deviceId, SyncState.Connecting(_hostStates.value[pairing.deviceId]?.dataOrNull))
                        existing.job = scope.launch { linkHost(existing) }
                    } else if (existing.job == null || existing.job?.isActive == false) {
                        if (_hostStates.value[pairing.deviceId] !is SyncState.Live &&
                            _hostStates.value[pairing.deviceId] !is SyncState.Unreachable
                        ) {
                            updateHostState(pairing.deviceId, SyncState.Connecting(_hostStates.value[pairing.deviceId]?.dataOrNull))
                        }
                        existing.job = scope.launch { linkHost(existing) }
                    }
                }
                if (activeDeviceId == null && list.isNotEmpty()) {
                    activeDeviceId = list.first().deviceId
                }
                publishActiveState()
            }
        }
    }

    private fun isOnline(): Boolean = online() && (onlineFlow?.value != false)

    private suspend fun getOrCreateClient(rt: HostRuntime): SyncClient = rt.clientMutex.withLock {
        val existing = rt.client
        if (existing != null && !rt.needsRelocate) return@withLock existing
        val resolved = locate(rt.pairing)
        rt.needsRelocate = false
        clientFactory(resolved).also { rt.client = it }
    }

    private suspend fun ensureClient(targetDeviceId: String? = null): SyncClient? {
        val id = targetDeviceId ?: activeDeviceId
        val rt = id?.let { runtimes[it] }
        if (rt != null) return getOrCreateClient(rt)
        val pairing = source.pairing.first() ?: return null
        return clientFactory(locate(pairing))
    }

    suspend fun sendBeam(payload: SyncBeamPayload, targetDeviceId: String? = null): UsageResult<SyncBeamAck> {
        if (!isOnline()) return UsageResult.Unavailable("Mac not reachable")
        val client = ensureClient(targetDeviceId) ?: return UsageResult.Unavailable("Pair a Mac first")
        return client.sendBeam(payload)
    }

    suspend fun fetchBeamItems(targetDeviceId: String? = null): UsageResult<SyncBeamList> {
        if (!isOnline()) return UsageResult.Unavailable("Mac not reachable")
        val client = ensureClient(targetDeviceId) ?: return UsageResult.Unavailable("Pair a Mac first")
        return client.beamItems()
    }

    suspend fun fetchBeamFile(id: String, targetDeviceId: String? = null): UsageResult<ByteArray> {
        if (!isOnline()) return UsageResult.Unavailable("Mac not reachable")
        val client = ensureClient(targetDeviceId) ?: return UsageResult.Unavailable("Pair a Mac first")
        return client.beamFile(id)
    }

    suspend fun sendCommand(command: SyncCommand): UsageResult<SyncCommandAck> {
        if (!isOnline()) return UsageResult.Unavailable("Mac not reachable")
        val targetId = activeDeviceId
        val client = ensureClient(targetId) ?: return UsageResult.Unavailable("Pair a Mac first")
        val stamped = command.copy(createdAt = clock.instant())
        val res = client.sendCommand(stamped)
        if (res is UsageResult.Available && res.value.mac != null && targetId != null) {
            val current = _hostStates.value[targetId]
            if (current is SyncState.Live) {
                updateHostState(
                    targetId,
                    SyncState.Live(
                        current.data.copy(
                            snapshot = current.data.snapshot.copy(mac = res.value.mac),
                            fetchedAt = clock.instant(),
                        ),
                    ),
                )
            }
        }
        return res
    }

    private suspend fun linkHost(rt: HostRuntime) = coroutineScope {
        val pairing = rt.pairing
        val hostName = pairing.name?.takeIf { it.isNotBlank() } ?: pairing.host
        var previousAgents: List<app.ufuq.core.sync.SyncAgent>? = null
        var halted = false
        var beamSynced = false

        suspend fun syncBeamList(c: SyncClient, isFresh: Boolean) {
            val list = (c.beamItems() as? UsageResult.Available)?.value ?: return
            list.items.forEach { item ->
                if (rt.seenBeamIds.add(item.id)) {
                    _beamItems.tryEmit(item)
                    _taggedBeamItems.tryEmit(HostBeamEvent(pairing.deviceId, hostName, item))
                    if (isFresh) {
                        _freshBeamItems.tryEmit(item)
                        _taggedFreshBeamItems.tryEmit(HostBeamEvent(pairing.deviceId, hostName, item))
                    }
                }
            }
        }

        // Snapshots every 30 s.
        launch {
            var failures = 0
            while (!halted) {
                if (!isOnline()) {
                    failHost(pairing.deviceId, "Mac not reachable")
                    rt.needsRelocate = true
                    if (onlineFlow != null && !onlineFlow.value) {
                        onlineFlow.first { it }
                        failures = 0
                    } else {
                        withTimeoutOrNull(backoff(++failures)) { rt.nudge.first() }
                    }
                    continue
                }
                val client = getOrCreateClient(rt)
                when (val result = client.snapshot()) {
                    is UsageResult.Available -> {
                        failures = 0
                        val snapshot = result.value
                        updateHostState(pairing.deviceId, SyncState.Live(SyncData(snapshot, clock.instant())))
                        SyncMapper.agentPeeks(previousAgents, snapshot.agents, strings)
                            .map { tagPeek(it, hostName) }
                            .forEach(_peeks::tryEmit)
                        previousAgents = snapshot.agents
                        if (!beamSynced) {
                            beamSynced = true
                            syncBeamList(client, isFresh = false)
                        }
                        val nextWaitMs = if (snapshot.mac?.nowPlaying?.isPlaying == true || snapshot.mac?.timer?.status == "running") {
                            minOf(snapshotInterval.toMillis(), 5_000L)
                        } else {
                            snapshotInterval.toMillis()
                        }
                        withTimeoutOrNull(nextWaitMs) { rt.nudge.first() }
                    }
                    is UsageResult.Unavailable -> {
                        if (failHost(pairing.deviceId, result.reason)) {
                            halted = true
                        } else {
                            rt.needsRelocate = true
                            withTimeoutOrNull(backoff(++failures)) { rt.nudge.first() }
                        }
                    }
                }
            }
        }

        // Events: the server holds each request for up to 30 s.
        launch {
            var failures = 0
            while (!halted) {
                if (!isOnline()) {
                    if (onlineFlow != null && !onlineFlow.value) {
                        onlineFlow.first { it }
                        failures = 0
                    } else {
                        delay(backoff(++failures))
                    }
                    continue
                }
                val client = getOrCreateClient(rt)
                when (val result = client.events(rt.cursor)) {
                    is UsageResult.Available -> {
                        failures = 0
                        val batch = result.value
                        rt.cursor = batch.latestSeq
                        val now = clock.instant()
                        batch.events.map { tagEvent(it, hostName) }.forEach(_events::tryEmit)
                        batch.events.mapNotNull { SyncMapper.peek(it, now) }
                            .map { tagPeek(it, hostName) }
                            .forEach(_peeks::tryEmit)
                        if (batch.events.any { it.moduleId == "beam" }) {
                            syncBeamList(client, isFresh = true)
                        }
                        if (batch.events.isEmpty()) delay(EMPTY_POLL_GAP_MS)
                    }
                    is UsageResult.Unavailable -> {
                        if (result.reason == HttpSyncClient.PAIR_AGAIN) {
                            updateHostState(pairing.deviceId, SyncState.PairAgain)
                            halted = true
                        } else {
                            rt.needsRelocate = true
                            delay(backoff(++failures))
                        }
                    }
                }
            }
        }
    }

    private fun tagPeek(peek: PeekEvent, hostName: String): PeekEvent =
        if (multiHostCount > 1) peek.copy(title = "${peek.title} · $hostName") else peek

    private fun tagEvent(event: SyncEvent, hostName: String): SyncEvent =
        if (multiHostCount > 1) event.copy(title = "${event.title} · $hostName") else event

    private fun updateHostState(deviceId: String, next: SyncState?) {
        val mutable = _hostStates.value.toMutableMap()
        if (next == null) mutable.remove(deviceId) else mutable[deviceId] = next
        _hostStates.value = mutable
        publishActiveState()
    }

    private fun publishActiveState() {
        val activeId = activeDeviceId
        _state.value = if (activeId == null) {
            SyncState.Unpaired
        } else {
            _hostStates.value[activeId] ?: SyncState.Connecting(null)
        }
    }

    /** Records a snapshot failure in host state. Returns true when polling must stop (pair again). */
    private fun failHost(deviceId: String, reason: String): Boolean {
        val last = _hostStates.value[deviceId]?.dataOrNull
        val next = when (reason) {
            HttpSyncClient.PAIR_AGAIN -> SyncState.PairAgain
            "Mac not reachable" -> SyncState.Unreachable(last)
            else -> SyncState.Problem(reason, last)
        }
        updateHostState(deviceId, next)
        return reason == HttpSyncClient.PAIR_AGAIN
    }

    private suspend fun locate(pairing: PairingPayload): PairingPayload =
        try {
            locator.locate(pairing)
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            pairing
        }

    companion object {
        private const val EMPTY_POLL_GAP_MS = 500L

        /** 2 s, 4 s, 8 s ... capped at 60 s. */
        fun backoff(failures: Int): Long = (2_000L shl (failures - 1).coerceIn(0, 5)).coerceAtMost(60_000L)
    }
}
