package app.ufuq.android

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.os.Build
import kotlinx.coroutines.withContext
import androidx.core.content.FileProvider
import app.ufuq.core.UsageResult
import app.ufuq.core.sync.SyncProtocol
import java.io.File
import app.ufuq.android.activities.ActivitiesListenerAdapter
import app.ufuq.android.activities.AndroidActivityStrings
import app.ufuq.android.activities.OtherAppsModule
import app.ufuq.android.data.CompanionDatabase
import app.ufuq.android.data.CompanionRepository
import app.ufuq.android.live.LiveUpdateController
import app.ufuq.android.island.IslandController
import app.ufuq.android.media.MediaModule
import app.ufuq.android.media.MediaRepository
import app.ufuq.android.settings.AppSettings
import app.ufuq.android.settings.SettingsRepository
import app.ufuq.android.live.LiveUpdateStrategy
import app.ufuq.android.silence.SilenceController
import app.ufuq.android.travel.TravelController
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import app.ufuq.android.island.AndroidIslandStrings
import app.ufuq.android.sync.AndroidSyncStrings
import app.ufuq.android.sync.CompanionAlerts
import app.ufuq.android.sync.NsdMacLocator
import app.ufuq.android.sync.PairingStore
import app.ufuq.android.sync.SyncAgentModule
import app.ufuq.android.sync.SyncController
import app.ufuq.android.sync.SyncUsageModule
import app.ufuq.core.ActivityArbiter
import app.ufuq.core.ModuleRegistry
import app.ufuq.core.PeekQueue
import app.ufuq.core.prayer.PrayerModule
import java.util.Collections
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.launch
import java.time.Duration
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob

/** Manual wiring (no Hilt): one instance per process, built lazily by [UfuqApp]. */
class AppGraph(val context: Context) {
    val settings = SettingsRepository(context)
    val prayer = PrayerModule()
    /** A7: the notification listener calls this adapter (in memory only). */
    val activities = ActivitiesListenerAdapter(context).also { adapter ->
        app.ufuq.android.listener.ListenerRegistry.register(object : app.ufuq.android.listener.ListenerCallback {
            override fun onConnected(service: android.service.notification.NotificationListenerService) =
                adapter.onListenerConnected(runCatching { service.activeNotifications }.getOrNull())
            override fun onDisconnected() = adapter.onListenerDisconnected()
            override fun onPosted(sbn: android.service.notification.StatusBarNotification) = adapter.onNotificationPosted(sbn)
            override fun onRemoved(sbn: android.service.notification.StatusBarNotification) = adapter.onNotificationRemoved(sbn)
        })
    }
    val otherApps = OtherAppsModule(AndroidActivityStrings(context), context.packageName)
    val media = MediaRepository(context).also { it.start() }
    val registry = ModuleRegistry().also {
        it.register(prayer)
        it.register(MediaModule(media))
        it.register(otherApps)
    }
    val arbiter = ActivityArbiter()
    val peeks = PeekQueue()
    val island = IslandController()
    val liveUpdate = LiveUpdateController(context, this)

    // Prayer extras (A4).
    val silence = SilenceController(context) { s, now -> apply(s); prayer.snapshot(now)?.next?.time }
    val travel = TravelController(context, settings)
    val liveStrategies: List<LiveUpdateStrategy> = emptyList()
    // Mac to phone sync (A6): the pairing, the polling loop and the two modules that feed the island.
    val pairings = PairingStore(context)
    val syncStrings = AndroidSyncStrings(context)
    private val connectivityManager = context.getSystemService(ConnectivityManager::class.java)
    private val lanNetworks = Collections.synchronizedSet(mutableSetOf<Network>())
    private val _isLanOnline = MutableStateFlow(checkLanOnline())
    val isLanOnline: StateFlow<Boolean> = _isLanOnline

    val sync = SyncController(
        source = pairings,
        scope = CoroutineScope(SupervisorJob() + Dispatchers.Default),
        strings = syncStrings,
        locator = NsdMacLocator(context),
        clientName = SyncProtocol.phoneName(Build.MANUFACTURER, Build.MODEL),
        online = { isLanOnline.value },
        onlineFlow = isLanOnline,
    )

    // Sideload self-updater (release builds only; see docs/release-android.md).
    val updateRepository = app.ufuq.android.update.UpdateRepository(context)
    val updates = app.ufuq.android.update.UpdateController(updateRepository, CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate))

    // Companion Tray DB (Beam Shelf, Clipboard History, Quick Notes, Sync Event History).
    val companionDatabase: CompanionDatabase by lazy { CompanionDatabase.getInstance(context) }
    val companionRepository: CompanionRepository by lazy {
        CompanionRepository(companionDatabase.dao(), File(context.cacheDir, "beam"))
    }

    init {
        val cm = connectivityManager
        if (cm != null) {
            val request = NetworkRequest.Builder()
                .addTransportType(NetworkCapabilities.TRANSPORT_WIFI)
                .addTransportType(NetworkCapabilities.TRANSPORT_ETHERNET)
                .build()
            runCatching {
                cm.registerNetworkCallback(
                    request,
                    object : ConnectivityManager.NetworkCallback() {
                        override fun onAvailable(network: Network) {
                            lanNetworks.add(network)
                            _isLanOnline.value = true
                        }

                        override fun onLost(network: Network) {
                            lanNetworks.remove(network)
                            _isLanOnline.value = lanNetworks.isNotEmpty() || checkLanOnline()
                        }
                    },
                )
            }
        }
        registry.register(SyncUsageModule(sync, AndroidIslandStrings(context)))
        registry.register(SyncAgentModule(sync, syncStrings))
    }

    private fun checkLanOnline(): Boolean {
        val cm = connectivityManager ?: return true
        val caps = cm.getNetworkCapabilities(cm.activeNetwork) ?: return false
        return caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) ||
            caps.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET)
    }

    /** Points the prayer module at the user's place, method and peek lead time. */
    fun apply(s: AppSettings) {
        prayer.isEnabled = s.prayerEnabled
        prayer.location = s.location
        prayer.settings = s.calculation
        prayer.preAdhanLead = Duration.ofMinutes(s.adhanLeadMinutes.toLong())
    }

    /** A7: keeps the other-apps module in step with the listener and the allow list. */
    fun bindOtherApps(scope: kotlinx.coroutines.CoroutineScope) {
        scope.launch {
            combine(activities.ongoing, settings.settings) { list, s -> Triple(list, s.otherAppsEnabled, s.otherAppsAllowed) }
                .distinctUntilChanged()
                .collect { (list, enabled, allowed) -> otherApps.update(list, enabled, allowed) }
        }
        scope.launch {
            sync.events.collect { event ->
                runCatching { companionRepository.recordSyncEvent(event) }
            }
        }
        scope.launch {
            sync.peeks.collect { event ->
                runCatching {
                    CompanionAlerts.postIfEnabled(context, event, currentSettings())
                }
            }
        }
        scope.launch(Dispatchers.IO) {
            sync.taggedFreshBeamItems.collect { beam ->
                runCatching {
                    CompanionAlerts.postBeamReceived(context, beam.item.title, beam.item.kind, beam.item.id, beam.hostName)
                }
            }
        }
        scope.launch(Dispatchers.IO) {
            sync.taggedBeamItems.collect { beam ->
                val item = beam.item
                val sourceLabel = beam.hostName
                runCatching {
                    when (item.kind) {
                        "file" -> {
                            val bytes = (sync.fetchBeamFile(item.id, targetDeviceId = beam.deviceId) as? UsageResult.Available)?.value ?: return@runCatching
                            val dir = File(context.cacheDir, "beam").apply { mkdirs() }
                            val safeName = item.title.replace(Regex("[^A-Za-z0-9._-]"), "_").ifEmpty { "beamed-file" }
                            val file = File(dir, "${item.id}-$safeName")
                            file.writeBytes(bytes)
                            val uri = FileProvider.getUriForFile(context, "${context.packageName}.files", file)
                            companionRepository.addShelfItem(
                                title = item.title,
                                mimeType = item.mimeType ?: "application/octet-stream",
                                uriString = uri.toString(),
                                byteSize = item.byteSize,
                                sourceLabel = sourceLabel,
                            )
                        }
                        "link" -> {
                            val url = item.text ?: item.title
                            companionRepository.addShelfItem(
                                title = item.title,
                                mimeType = "text/uri-list",
                                textContent = url,
                                byteSize = url.length.toLong(),
                                sourceLabel = sourceLabel,
                            )
                            companionRepository.addClipboardClip(url, originLabel = sourceLabel)
                        }
                        "clipboard" -> {
                            val text = item.text ?: item.title
                            companionRepository.addClipboardClip(text, originLabel = sourceLabel)
                            if (item.id.startsWith("auto-clip-")) {
                                withContext(Dispatchers.Main) {
                                    val cm = context.getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager
                                    cm?.setPrimaryClip(ClipData.newPlainText("Ufuq Desktop Clipboard", text))
                                }
                            }
                        }
                        "note" -> {
                            companionRepository.saveNote(
                                id = null,
                                title = item.title,
                                body = item.text ?: "",
                                isPinned = false,
                            )
                        }
                    }
                }
            }
        }
    }

    suspend fun currentSettings(): AppSettings = settings.current().also(::apply)
}
