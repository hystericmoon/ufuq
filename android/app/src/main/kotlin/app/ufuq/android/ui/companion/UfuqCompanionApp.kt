package app.ufuq.android.ui.companion

import android.Manifest
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.provider.OpenableColumns
import android.provider.Settings
import java.io.ByteArrayOutputStream
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.AllInbox
import androidx.compose.material.icons.outlined.AutoAwesome
import androidx.compose.material.icons.outlined.Home
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material.icons.rounded.AllInbox
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Devices
import androidx.compose.material.icons.rounded.Home
import androidx.compose.material.icons.rounded.NightsStay
import androidx.compose.material.icons.rounded.QrCodeScanner
import androidx.compose.material.icons.rounded.Settings
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Badge
import androidx.compose.material3.BadgedBox
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.NavigationRail
import androidx.compose.material3.NavigationRailItem
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.ui.draw.clip
import androidx.compose.ui.semantics.Role
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.MutableState
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleResumeEffect
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.repeatOnLifecycle
import app.ufuq.android.R
import app.ufuq.android.activities.ActivityAllowList
import app.ufuq.android.graph
import app.ufuq.android.media.LyricsState
import app.ufuq.android.media.SyncedLyricsClient
import app.ufuq.android.settings.AppSettings
import app.ufuq.android.silence.BackgroundLocationExplainScreen
import app.ufuq.android.silence.ExtrasActions
import app.ufuq.android.silence.ExtrasState
import app.ufuq.android.silence.SilenceExplainScreen
import app.ufuq.android.sync.PairingRoute
import app.ufuq.android.system.DeviceTelemetry
import app.ufuq.android.system.SystemMonitor
import app.ufuq.android.ui.ListenerExplainScreen
import app.ufuq.android.ui.LocationFinder
import app.ufuq.android.ui.OtherAppsExplainScreen
import app.ufuq.android.ui.OtherAppsPage
import app.ufuq.android.ui.OverlayExplainScreen
import app.ufuq.android.ui.SettingsActions
import app.ufuq.android.ui.SilencePage
import app.ufuq.android.ui.components.LiveIslandStageHero
import app.ufuq.android.ui.components.UfuqGlassTabBar
import app.ufuq.android.ui.components.HostStatusTopBar
import app.ufuq.android.ui.theme.UfuqCompanionTheme
import app.ufuq.android.update.UpdateActions
import app.ufuq.android.update.UpdatePromptDialog
import app.ufuq.android.update.UpdateScreen
import app.ufuq.core.sync.SyncAgentState
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import java.util.Base64
import java.util.UUID
import kotlinx.coroutines.launch
import app.ufuq.core.UsageResult
import app.ufuq.core.sync.SyncBeamPayload
import app.ufuq.core.sync.SyncCommand
import app.ufuq.core.sync.SyncCommandKind
import kotlinx.coroutines.Job
import kotlinx.coroutines.withContext
import java.time.Instant
import java.time.ZoneId

private enum class SubRoute {
    NONE,
    PAIRING,
    UPDATES,
    SILENCE,
    OTHER_APPS,
    OVERLAY_EXPLAIN,
    OTHER_APPS_EXPLAIN,
    SILENCE_EXPLAIN,
    BACKGROUND_EXPLAIN,
    LISTENER_EXPLAIN,
}

@Composable
fun UfuqCompanionApp(
    pairRequests: Int,
    openMediaAccess: MutableState<Boolean>,
    pairLink: MutableState<String?>,
    openTrayRequests: Int,
) {
    val context = LocalContext.current
    val graph = context.graph
    val scope = rememberCoroutineScope()

    val settings by graph.settings.settings.collectAsStateWithLifecycle(initialValue = AppSettings())
    val rawSyncState by graph.sync.state.collectAsStateWithLifecycle()
    val pairing by graph.pairings.pairing.collectAsStateWithLifecycle(initialValue = null)
    val savedHosts by graph.pairings.pairings.collectAsStateWithLifecycle(initialValue = emptyList())
    val hostStates by graph.sync.hostStates.collectAsStateWithLifecycle()
    val syncUiState = remember(rawSyncState, pairing) { rawSyncState.toCompanionUi(pairing) }

    val rawMedia by graph.media.state.collectAsStateWithLifecycle()
    var mediaAccessGranted by remember { mutableStateOf(graph.media.accessGranted()) }
    val macStatus = syncUiState.snapshotOrNull?.mac
    val isMacRemote = syncUiState is CompanionSyncUiState.Live && macStatus != null
    val remoteNowPlaying = macStatus?.nowPlaying
    val artworkKey = remoteNowPlaying?.artworkKey()
    val decodedMacArtwork by produceState<DecodedArtwork?>(initialValue = null, key1 = artworkKey) {
        val encoded = remoteNowPlaying?.artworkBase64
        value = if (encoded.isNullOrBlank()) {
            null
        } else {
            withContext(Dispatchers.Default) {
                decodeSampledArtwork(encoded, targetPx = 256)
            }
        }
    }
    val macNowPlaying = remember(remoteNowPlaying, mediaAccessGranted, decodedMacArtwork) {
        remoteNowPlaying?.toCompanionMedia(
            hasMediaAccess = mediaAccessGranted,
            decodedArtwork = decodedMacArtwork,
        )
    }
    val localNowPlaying = remember(rawMedia, mediaAccessGranted) { rawMedia.toCompanionMedia(mediaAccessGranted) }
    val nowPlaying = macNowPlaying ?: localNowPlaying
    var optimisticMacVolume by remember { mutableStateOf<Float?>(null) }
    LaunchedEffect(macStatus?.volume) {
        optimisticMacVolume = null
    }

    val shelfItems by graph.companionRepository.shelfItems.collectAsStateWithLifecycle(initialValue = emptyList())
    val clipboardItems by graph.companionRepository.clipboardItems.collectAsStateWithLifecycle(initialValue = emptyList())
    val quickNotes by graph.companionRepository.quickNotes.collectAsStateWithLifecycle(initialValue = emptyList())
    val syncEvents by graph.companionRepository.syncEvents.collectAsStateWithLifecycle(initialValue = emptyList())

    val updateState by graph.updates.state.collectAsState()
    LaunchedEffect(Unit) { graph.updates.autoCheck() }

    var selectedTab by rememberSaveable { mutableStateOf(CompanionTab.HOME) }
    var trayPaneIndex by rememberSaveable { mutableIntStateOf(0) }
    var pulsePaneIndex by rememberSaveable { mutableIntStateOf(0) }
    var showNowPlayingSheet by remember { mutableStateOf(false) }
    var showAdhanDialog by remember { mutableStateOf(false) }
    val subRouteStack = remember { mutableStateListOf(SubRoute.NONE) }
    val activeSubRoute = subRouteStack.last()

    fun pushSubRoute(route: SubRoute) {
        if (subRouteStack.last() != route) subRouteStack.add(route)
    }

    fun popSubRoute() {
        if (subRouteStack.size > 1) subRouteStack.removeAt(subRouteStack.lastIndex)
    }

    LaunchedEffect(pairRequests) {
        if (pairRequests > 0) pushSubRoute(SubRoute.PAIRING)
    }
    LaunchedEffect(openMediaAccess.value) {
        if (openMediaAccess.value) {
            openMediaAccess.value = false
            pushSubRoute(SubRoute.LISTENER_EXPLAIN)
        }
    }
    LaunchedEffect(openTrayRequests) {
        if (openTrayRequests > 0) {
            selectedTab = CompanionTab.TRAY
            trayPaneIndex = 0
        }
    }

    val snackbarHostState = remember { SnackbarHostState() }
    fun showToast(message: String) {
        scope.launch { snackbarHostState.showSnackbar(message) }
    }

    // Permissions & hardware state refreshed on resume
    var overlayGranted by remember { mutableStateOf(Settings.canDrawOverlays(context)) }
    var wantOverlay by remember { mutableStateOf(false) }
    var listenerGranted by remember { mutableStateOf(isListenerEnabled(context)) }
    var wantSilence by remember { mutableStateOf(false) }
    var dndGranted by remember { mutableStateOf(graph.silence.hasDndAccess()) }
    var fineGranted by remember { mutableStateOf(granted(context, Manifest.permission.ACCESS_FINE_LOCATION)) }
    var backgroundGranted by remember { mutableStateOf(granted(context, Manifest.permission.ACCESS_BACKGROUND_LOCATION)) }
    var exactAllowed by remember { mutableStateOf(graph.silence.canScheduleExact()) }
    val seenApps by graph.activities.seenApps.collectAsState(initial = emptyList())
    val mosques by graph.silence.mosques.collectAsState()
    var mosqueMessage by remember { mutableStateOf<String?>(null) }
    var locationMessage by remember { mutableStateOf<String?>(null) }

    var telemetry by remember { mutableStateOf(DeviceTelemetry()) }
    var now by remember { mutableStateOf(Instant.now()) }

    LifecycleResumeEffect(Unit) {
        overlayGranted = Settings.canDrawOverlays(context)
        listenerGranted = isListenerEnabled(context)
        mediaAccessGranted = graph.media.accessGranted()
        dndGranted = graph.silence.hasDndAccess()
        fineGranted = granted(context, Manifest.permission.ACCESS_FINE_LOCATION)
        backgroundGranted = granted(context, Manifest.permission.ACCESS_BACKGROUND_LOCATION)
        exactAllowed = graph.silence.canScheduleExact()
        now = Instant.now()
        if (wantOverlay && overlayGranted) {
            wantOverlay = false
            scope.launch { graph.settings.update { it.copy(overlayEnabled = true) } }
            if (subRouteStack.last() == SubRoute.OVERLAY_EXPLAIN) popSubRoute()
        }
        if (wantSilence && dndGranted) {
            wantSilence = false
            scope.launch { graph.settings.update { it.copy(silenceEnabled = true) } }
            if (subRouteStack.last() == SubRoute.SILENCE_EXPLAIN) popSubRoute()
        }
        onPauseOrDispose { }
    }

    val lifecycleOwner = LocalLifecycleOwner.current
    LaunchedEffect(lifecycleOwner) {
        lifecycleOwner.repeatOnLifecycle(Lifecycle.State.STARTED) {
            while (true) {
                telemetry = withContext(Dispatchers.IO) { SystemMonitor.sample(context) }
                now = Instant.now()
                delay(10_000L)
            }
        }
    }

    // Focus timer state (mirrors Mac TimerModule when paired, or local 25m Pomodoro fallback)
    var localFocusTimer by remember { mutableStateOf(FocusTimerState()) }
    LaunchedEffect(localFocusTimer.isRunning, isMacRemote, lifecycleOwner) {
        if (isMacRemote || !localFocusTimer.isRunning) return@LaunchedEffect
        lifecycleOwner.repeatOnLifecycle(Lifecycle.State.STARTED) {
            while (localFocusTimer.isRunning && localFocusTimer.remainingSeconds > 0) {
                delay(1_000L)
                val next = (localFocusTimer.remainingSeconds - 1).coerceAtLeast(0)
                localFocusTimer = if (next == 0) {
                    showToast("Focus session complete!")
                    FocusTimerState(isRunning = false, totalSeconds = localFocusTimer.totalSeconds, remainingSeconds = localFocusTimer.totalSeconds)
                } else {
                    localFocusTimer.copy(remainingSeconds = next)
                }
            }
        }
    }
    var macTimerTick by remember { mutableLongStateOf(System.currentTimeMillis()) }
    val remoteTimer = macStatus?.timer
    LaunchedEffect(remoteTimer?.status, remoteTimer?.targetDate, lifecycleOwner) {
        if (remoteTimer?.status == "running") {
            lifecycleOwner.repeatOnLifecycle(Lifecycle.State.STARTED) {
                while (true) {
                    macTimerTick = System.currentTimeMillis()
                    delay(1_000L)
                }
            }
        }
    }
    val focusTimer = remember(isMacRemote, remoteTimer, macTimerTick, localFocusTimer) {
        if (!isMacRemote || remoteTimer == null) {
            localFocusTimer
        } else {
            val totalSec = remoteTimer.totalSeconds.toInt().coerceAtLeast(1)
            val running = remoteTimer.status == "running"
            val targetMs = remoteTimer.targetDate?.toEpochMilli()
            val remSec = if (running && targetMs != null) {
                ((targetMs - macTimerTick).coerceAtLeast(0L) / 1000L).toInt()
            } else {
                remoteTimer.remainingSeconds.toInt().coerceAtLeast(0)
            }
            FocusTimerState(isRunning = running, totalSeconds = totalSec, remainingSeconds = remSec)
        }
    }

    // LRCLIB synced lyrics (live position ticks live inside MediaLyricsDeck / NowPlayingLyricsSheet)
    var lyricsState by remember { mutableStateOf<LyricsState>(LyricsState.Idle) }
    LaunchedEffect(nowPlaying.trackKey, nowPlaying.isActive) {
        if (!nowPlaying.isActive || nowPlaying.title.isBlank()) {
            lyricsState = LyricsState.Idle
            return@LaunchedEffect
        }
        lyricsState = LyricsState.Loading
        lyricsState = SyncedLyricsClient.fetchLyrics(
            title = nowPlaying.title,
            artist = nowPlaying.artist,
            album = nowPlaying.album,
            durationMs = nowPlaying.durationMs,
        )
    }

    // Location & Mosque helpers
    val locationFailed = stringResource(R.string.settings_location_failed)
    val myLocationLabel = stringResource(R.string.settings_my_location)
    val findingLabel = stringResource(R.string.settings_location_finding)
    fun findLocation() {
        locationMessage = findingLabel
        scope.launch {
            val fix = LocationFinder.find(context)
            if (fix == null) {
                locationMessage = locationFailed
            } else {
                locationMessage = null
                graph.settings.update {
                    it.copy(
                        cityName = myLocationLabel,
                        latitude = fix.latitude,
                        longitude = fix.longitude,
                        zoneId = ZoneId.systemDefault().id,
                        usesDeviceLocation = true,
                    )
                }
            }
        }
    }

    val locationLauncher = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { ok ->
        if (ok) findLocation() else locationMessage = locationFailed
    }
    val followLauncher = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { ok ->
        if (ok) scope.launch { graph.settings.update { it.copy(followLocation = true) } }
    }
    val mosqueSaved = stringResource(R.string.mosque_added)
    val mosqueFailed = stringResource(R.string.mosque_failed)
    fun addMosque(name: String) {
        mosqueMessage = findingLabel
        scope.launch {
            val fix = LocationFinder.find(context)
            if (fix == null) {
                mosqueMessage = mosqueFailed
            } else {
                val m = graph.silence.addMosque(name, fix.latitude, fix.longitude)
                mosqueMessage = mosqueSaved.format(m.name)
                graph.liveUpdate.refresh(graph.currentSettings())
            }
        }
    }
    var pendingMosqueName by remember { mutableStateOf("") }
    val fineLauncher = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { ok ->
        fineGranted = ok
        if (ok) addMosque(pendingMosqueName) else mosqueMessage = mosqueFailed
    }
    val backgroundLauncher = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { ok ->
        backgroundGranted = ok
    }

    val prayerState = remember(now, settings) {
        graph.apply(settings)
        if (settings.prayerEnabled) buildCompanionPrayerState(now, graph.prayer, settings) else null
    }

    val openAdhanAppOrPrompt: () -> Unit = {
        val launchIntent = context.packageManager.getLaunchIntentForPackage("id.haho.adwam")
            ?: context.packageManager.getLaunchIntentForPackage("id.haho.adwam.debug")
        if (launchIntent != null) {
            context.startActivity(launchIntent)
        } else {
            showAdhanDialog = true
        }
    }

    val waitingAgentCount = remember(syncUiState) {
        syncUiState.snapshotOrNull?.agents?.count { it.resolvedState == SyncAgentState.WAITING } ?: 0
    }

    val effectiveDndActive = macStatus?.isDndActive ?: telemetry.isDndEnabled
    val effectiveDndReady = if (isMacRemote) (macStatus?.hasDndShortcut == true) else telemetry.hasDndPermission
    val effectiveMuted = macStatus?.isMuted ?: telemetry.isMediaMuted
    val effectiveVolumeFraction = optimisticMacVolume ?: macStatus?.volume?.toFloat() ?: telemetry.mediaVolumeFraction

    var volumeJob by remember { mutableStateOf<Job?>(null) }
    fun sendMacCommand(kind: String, value: Double? = null, text: String? = null, showAckToast: Boolean = false) {
        scope.launch {
            when (val res = graph.sync.sendCommand(SyncCommand(kind = kind, value = value, text = text))) {
                is UsageResult.Available -> {
                    val msg = res.value.message
                    if ((!res.value.ok || showAckToast) && !msg.isNullOrBlank()) {
                        showToast(msg)
                    }
                }
                is UsageResult.Unavailable -> showToast(res.reason)
            }
        }
    }

    val toggleDnd: () -> Unit = {
        if (isMacRemote) {
            sendMacCommand(SyncCommandKind.TOGGLE_DND, showAckToast = true)
        } else {
            val next = SystemMonitor.toggleDnd(context)
            if (next == null) {
                context.startActivity(Intent(Settings.ACTION_NOTIFICATION_POLICY_ACCESS_SETTINGS))
            } else {
                telemetry = telemetry.copy(isDndEnabled = next)
                showToast(if (next) "Do Not Disturb enabled" else "Do Not Disturb disabled")
            }
        }
    }

    val toggleMute: () -> Unit = {
        if (isMacRemote) {
            sendMacCommand(SyncCommandKind.TOGGLE_MUTE, showAckToast = true)
        } else {
            val muted = SystemMonitor.toggleMuteMedia(context)
            telemetry = telemetry.copy(isMediaMuted = muted)
        }
    }

    val changeVolume: (Float) -> Unit = { frac ->
        val clamped = frac.coerceIn(0f, 1f)
        if (isMacRemote) {
            optimisticMacVolume = clamped
            volumeJob?.cancel()
            volumeJob = scope.launch {
                delay(80L)
                when (val res = graph.sync.sendCommand(SyncCommand(SyncCommandKind.SET_VOLUME, value = clamped.toDouble()))) {
                    is UsageResult.Available -> {
                        val msg = res.value.message
                        if (!res.value.ok && !msg.isNullOrBlank()) showToast(msg)
                    }
                    is UsageResult.Unavailable -> showToast(res.reason)
                }
            }
        } else {
            SystemMonitor.setMediaVolume(context, clamped)
            telemetry = telemetry.copy(mediaVolumeFraction = clamped, isMediaMuted = clamped == 0f)
        }
    }

    val togglePlayPauseAction: () -> Unit = {
        if (nowPlaying.isRemoteMac) sendMacCommand(SyncCommandKind.MEDIA_PLAY_PAUSE)
        else graph.media.togglePlayPause()
    }
    val skipPreviousAction: () -> Unit = {
        if (nowPlaying.isRemoteMac) sendMacCommand(SyncCommandKind.MEDIA_PREVIOUS)
        else graph.media.skipPrevious()
    }
    val skipNextAction: () -> Unit = {
        if (nowPlaying.isRemoteMac) sendMacCommand(SyncCommandKind.MEDIA_NEXT)
        else graph.media.skipNext()
    }
    val seekToAction: (Long) -> Unit = { ms ->
        if (nowPlaying.isRemoteMac) sendMacCommand(SyncCommandKind.MEDIA_SEEK, value = ms / 1000.0)
        else graph.media.seekTo(ms)
    }

    val toggleFocusTimerAction: () -> Unit = {
        if (isMacRemote) {
            sendMacCommand(SyncCommandKind.TIMER_TOGGLE, showAckToast = true)
        } else {
            localFocusTimer = localFocusTimer.copy(isRunning = !localFocusTimer.isRunning)
        }
    }
    val resetFocusTimerAction: () -> Unit = {
        if (isMacRemote) {
            sendMacCommand(SyncCommandKind.TIMER_RESET, showAckToast = true)
        } else {
            localFocusTimer = FocusTimerState(totalSeconds = localFocusTimer.totalSeconds, remainingSeconds = localFocusTimer.totalSeconds)
        }
    }

    val captureClipboard: () -> Unit = {
        val cm = context.getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager
        val clipText = cm?.primaryClip?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.coerceToText(context)?.toString()?.trim()
        if (clipText.isNullOrEmpty()) {
            showToast("Clipboard is empty")
        } else {
            scope.launch {
                graph.companionRepository.addClipboardClip(clipText, originLabel = "This Phone")
                showToast("Saved clip to Desk")
            }
        }
    }

    val copyToClipboard: (String) -> Unit = { text ->
        val cm = context.getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager
        cm?.setPrimaryClip(ClipData.newPlainText("Ufuq", text))
        showToast("Copied to clipboard")
    }

    val stageUris: (List<Uri>) -> Unit = { uris ->
        scope.launch {
            var count = 0
            uris.forEach { uri ->
                val (title, size) = queryDisplayMeta(context, uri)
                val mime = context.contentResolver.getType(uri) ?: "application/octet-stream"
                runCatching {
                    context.contentResolver.takePersistableUriPermission(uri, Intent.FLAG_GRANT_READ_URI_PERMISSION)
                }
                graph.companionRepository.addShelfItem(
                    title = title,
                    mimeType = mime,
                    uriString = uri.toString(),
                    byteSize = size,
                )
                count++
            }
            if (count > 0) showToast("Staged $count item(s) to Desk")
        }
    }

    val updateActions = UpdateActions(
        onBack = ::popSubRoute,
        onCheck = graph.updates::checkNow,
        onDownload = graph.updates::download,
        onInstall = {
            graph.updates.readyApk()?.let { apk ->
                val repo = graph.updateRepository
                context.startActivity(if (repo.canInstall()) repo.installIntent(apk) else repo.installPermissionIntent())
            }
        },
        onAutoCheck = graph.updates::setAutoCheck,
        onBetaChannel = graph.updates::setBetaChannel,
    )

    val settingsActions = SettingsActions(
        onBack = ::popSubRoute,
        onOtherApps = { on ->
            if (on) pushSubRoute(SubRoute.OTHER_APPS_EXPLAIN) else scope.launch { graph.settings.update { it.copy(otherAppsEnabled = false) } }
        },
        onOtherAppAllow = { pkg, on ->
            scope.launch { graph.settings.update { it.copy(otherAppsAllowed = if (on) it.otherAppsAllowed + pkg else it.otherAppsAllowed - pkg) } }
        },
        onOtherAppsLearnMore = { pushSubRoute(SubRoute.OTHER_APPS_EXPLAIN) },
        onOtherAppsGrant = { context.startActivity(Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS)) },
        onPairMac = { pushSubRoute(SubRoute.PAIRING) },
        onForgetMac = { scope.launch { graph.pairings.forget() } },
    )

    val extrasState = ExtrasState(dndGranted, mosques, fineGranted, backgroundGranted, exactAllowed, mosqueMessage)
    val extrasActions = ExtrasActions(
        onSilence = { on ->
            if (!on) {
                wantSilence = false
                scope.launch { graph.settings.update { it.copy(silenceEnabled = false) } }
            } else if (graph.silence.hasDndAccess()) {
                scope.launch { graph.settings.update { it.copy(silenceEnabled = true) } }
            } else {
                pushSubRoute(SubRoute.SILENCE_EXPLAIN)
            }
        },
        onSilenceMinutes = { m -> scope.launch { graph.settings.update { it.copy(silenceMinutes = m) } } },
        onGrantDnd = { pushSubRoute(SubRoute.SILENCE_EXPLAIN) },
        onExactAlarms = {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
                context.startActivity(Intent(Settings.ACTION_REQUEST_SCHEDULE_EXACT_ALARM, Uri.parse("package:${context.packageName}")))
            }
        },
        onAddMosque = { name ->
            if (fineGranted) addMosque(name) else {
                pendingMosqueName = name
                fineLauncher.launch(Manifest.permission.ACCESS_FINE_LOCATION)
            }
        },
        onRemoveMosque = { id ->
            graph.silence.removeMosque(id)
            scope.launch { graph.liveUpdate.refresh(graph.currentSettings()) }
        },
        onBackgroundLocation = { pushSubRoute(SubRoute.BACKGROUND_EXPLAIN) },
        onFollowLocation = { on ->
            if (!on || granted(context, Manifest.permission.ACCESS_COARSE_LOCATION)) {
                scope.launch { graph.settings.update { it.copy(followLocation = on) } }
            } else {
                followLauncher.launch(Manifest.permission.ACCESS_COARSE_LOCATION)
            }
        },
    )

    BackHandler(enabled = activeSubRoute != SubRoute.NONE || selectedTab != CompanionTab.HOME) {
        if (activeSubRoute != SubRoute.NONE) popSubRoute() else selectedTab = CompanionTab.HOME
    }

    if (activeSubRoute != SubRoute.NONE) {
        UfuqCompanionTheme(
            themeMode = settings.themeMode,
            colorTheme = settings.colorTheme,
        ) {
            when (activeSubRoute) {
                SubRoute.PAIRING -> PairingRoute(
                    initialCode = pairLink.value,
                    onClose = {
                        pairLink.value = null
                        popSubRoute()
                    },
                )
                SubRoute.UPDATES -> UpdateScreen(updateState, updateActions)
                SubRoute.SILENCE -> SilencePage(settings, extrasState, extrasActions, onBack = ::popSubRoute)
                SubRoute.OTHER_APPS -> OtherAppsPage(
                    settings = settings,
                    actions = settingsActions,
                    accessGranted = listenerGranted,
                    apps = ActivityAllowList.listed(seenApps, settings.otherAppsAllowed),
                )
                SubRoute.OVERLAY_EXPLAIN -> OverlayExplainScreen(
                    onContinue = {
                        wantOverlay = true
                        context.startActivity(Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION, Uri.parse("package:${context.packageName}")))
                    },
                    onCancel = ::popSubRoute,
                )
                SubRoute.OTHER_APPS_EXPLAIN -> OtherAppsExplainScreen(
                    accessGranted = listenerGranted,
                    onContinue = {
                        scope.launch { graph.settings.update { it.copy(otherAppsEnabled = true) } }
                        if (listenerGranted) popSubRoute() else context.startActivity(Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS))
                    },
                    onCancel = ::popSubRoute,
                )
                SubRoute.SILENCE_EXPLAIN -> SilenceExplainScreen(
                    onContinue = {
                        wantSilence = true
                        context.startActivity(Intent(Settings.ACTION_NOTIFICATION_POLICY_ACCESS_SETTINGS))
                    },
                    onCancel = {
                        wantSilence = false
                        popSubRoute()
                    },
                )
                SubRoute.BACKGROUND_EXPLAIN -> BackgroundLocationExplainScreen(
                    onContinue = {
                        popSubRoute()
                        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
                            context.startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:${context.packageName}")))
                        } else {
                            backgroundLauncher.launch(Manifest.permission.ACCESS_BACKGROUND_LOCATION)
                        }
                    },
                    onCancel = ::popSubRoute,
                )
                SubRoute.LISTENER_EXPLAIN -> ListenerExplainScreen(
                    onContinue = { context.startActivity(Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS)) },
                    onCancel = ::popSubRoute,
                )
                SubRoute.NONE -> Unit
            }
        }
        return
    }

    UfuqCompanionTheme(
        themeMode = settings.themeMode,
        colorTheme = settings.colorTheme,
    ) {
        val scheme = MaterialTheme.colorScheme

        if (updateState.prompt) {
            UpdatePromptDialog(updateState, updateActions, onDismiss = graph.updates::dismissPrompt)
        }

        if (!settings.onboardingCompleted) {
            WelcomeOnboardingScreen(
                prayerEnabled = settings.prayerEnabled,
                onTogglePrayer = { enabled ->
                    scope.launch { graph.settings.update { it.copy(prayerEnabled = enabled) } }
                },
                onPairMac = {
                    scope.launch { graph.settings.update { it.copy(onboardingCompleted = true) } }
                    pushSubRoute(SubRoute.PAIRING)
                },
                onContinue = {
                    scope.launch { graph.settings.update { it.copy(onboardingCompleted = true) } }
                },
            )
            return@UfuqCompanionTheme
        }

        BoxWithConstraints(modifier = Modifier.fillMaxSize()) {
            val useNavRail = maxWidth >= 600.dp

            Row(modifier = Modifier.fillMaxSize()) {
                if (useNavRail) {
                    NavigationRail(
                        containerColor = scheme.surfaceContainer,
                        windowInsets = WindowInsets.safeDrawing.only(
                            WindowInsetsSides.Vertical + WindowInsetsSides.Start,
                        ),
                        modifier = Modifier.fillMaxHeight(),
                    ) {
                        CompanionTab.entries.forEach { tab ->
                            val selected = selectedTab == tab
                            NavigationRailItem(
                                selected = selected,
                                onClick = { selectedTab = tab },
                                modifier = Modifier.testTag("rail_tab_${tab.name.lowercase()}"),
                                icon = {
                                    RailTabIconWithBadge(
                                        tab = tab,
                                        selected = selected,
                                        badgeCount = if (tab == CompanionTab.PULSE) waitingAgentCount else 0,
                                    )
                                },
                                label = { Text(tab.label) },
                            )
                        }
                    }
                }

                Scaffold(
                    modifier = Modifier
                        .weight(1f)
                        .fillMaxHeight(),
                    containerColor = scheme.surface,
                    contentWindowInsets = if (useNavRail) {
                        WindowInsets.safeDrawing.only(WindowInsetsSides.Vertical + WindowInsetsSides.End)
                    } else {
                        WindowInsets.safeDrawing
                    },
                    snackbarHost = { SnackbarHost(hostState = snackbarHostState) },
                    topBar = {
                        val title = when (selectedTab) {
                            CompanionTab.HOME -> "Ufuq"
                            CompanionTab.TRAY -> "Desk"
                            CompanionTab.PULSE -> "Pulse"
                            CompanionTab.SETTINGS -> "Settings"
                        }
                        HostStatusTopBar(
                            screenTitle = title,
                            syncState = syncUiState,
                            focusBadge = if (focusTimer.isRunning) focusTimer.formatted else null,
                            isDndActive = effectiveDndActive,
                            isFocusRunning = focusTimer.isRunning,
                            onOpenPairing = { pushSubRoute(SubRoute.PAIRING) },
                            onRefreshSync = graph.sync::refreshNow,
                            onToggleDnd = toggleDnd,
                            onToggleFocus = toggleFocusTimerAction,
                            onOpenSettings = { selectedTab = CompanionTab.SETTINGS },
                            savedHosts = savedHosts,
                            activeHostId = pairing?.deviceId,
                            hostStates = hostStates,
                            onSelectHost = { id -> scope.launch { graph.pairings.select(id) } },
                        )
                    },
                    bottomBar = {
                        Column(modifier = Modifier.fillMaxWidth()) {
                            if (nowPlaying.isActive) {
                                FloatingNowPlayingBar(
                                    media = nowPlaying,
                                    animateWaveform = !showNowPlayingSheet,
                                    onTogglePlayPause = togglePlayPauseAction,
                                    onSkipNext = skipNextAction,
                                    onExpand = { showNowPlayingSheet = true },
                                    modifier = Modifier.padding(horizontal = 16.dp, vertical = 6.dp),
                                )
                            }
                            if (!useNavRail) {
                                UfuqGlassTabBar(
                                    selectedTab = selectedTab,
                                    pulseBadgeCount = waitingAgentCount,
                                    onSelectTab = { selectedTab = it },
                                )
                            }
                        }
                    },
                ) { innerPadding ->
                    Box(
                        modifier = Modifier
                            .fillMaxSize()
                            .padding(innerPadding),
                        contentAlignment = Alignment.TopCenter,
                    ) {
                        Box(
                            modifier = Modifier
                                .fillMaxSize()
                                .widthIn(max = 900.dp),
                        ) {
                            when (selectedTab) {
                                CompanionTab.HOME -> HubScreen(
                                    syncState = syncUiState,
                                    prayerState = prayerState,
                                    shelfItems = shelfItems,
                                    clipboardItems = clipboardItems,
                                    focusTimer = focusTimer,
                                    telemetry = telemetry,
                                    updateState = updateState,
                                    onOpenPairing = { pushSubRoute(SubRoute.PAIRING) },
                                    onRefreshSync = graph.sync::refreshNow,
                                    onNavigateTab = { selectedTab = it },
                                    onNavigateTrayPane = { pane ->
                                        trayPaneIndex = pane
                                        selectedTab = CompanionTab.TRAY
                                    },
                                    onNavigatePulsePane = { pane ->
                                        pulsePaneIndex = pane
                                        selectedTab = CompanionTab.PULSE
                                    },
                                    onCaptureClipboard = captureClipboard,
                                    onToggleFocusTimer = toggleFocusTimerAction,
                                    onToggleDnd = toggleDnd,
                                    isMacRemote = isMacRemote,
                                    effectiveDndActive = effectiveDndActive,
                                    effectiveDndReady = effectiveDndReady,
                                    onOpenAdhan = openAdhanAppOrPrompt,
                                    onOpenUpdates = { pushSubRoute(SubRoute.UPDATES) },
                                    onDismissUpdate = graph.updates::dismissPrompt,
                                )

                                CompanionTab.TRAY -> TrayScreen(
                                    syncState = syncUiState,
                                    activePaneIndex = trayPaneIndex,
                                    onSelectPane = { trayPaneIndex = it },
                                    shelfItems = shelfItems,
                                    clipboardItems = clipboardItems,
                                    notes = quickNotes,
                                    onStageUris = stageUris,
                                    onStageText = { text ->
                                        scope.launch {
                                            graph.companionRepository.addShelfItem(
                                                title = text.trim().lines().firstOrNull()?.take(48) ?: "Note",
                                                mimeType = "text/plain",
                                                textContent = text.trim(),
                                                byteSize = text.length.toLong(),
                                            )
                                            showToast("Staged note to Desk")
                                        }
                                    },
                                    onToggleShelfPin = { item -> scope.launch { graph.companionRepository.toggleShelfPin(item) } },
                                    onDeleteShelfItem = { item -> scope.launch { graph.companionRepository.deleteShelfItem(item.id) } },
                                    onClearUnpinnedShelf = { scope.launch { graph.companionRepository.clearUnpinnedShelf() } },
                                    onCaptureClipboard = captureClipboard,
                                    onAddManualClip = { text ->
                                        scope.launch {
                                            graph.companionRepository.addClipboardClip(text, originLabel = "Manual")
                                        }
                                    },
                                    onCopyText = copyToClipboard,
                                    onToggleClipPin = { item -> scope.launch { graph.companionRepository.toggleClipboardPin(item) } },
                                    onDeleteClip = { item -> scope.launch { graph.companionRepository.deleteClipboardItem(item.id) } },
                                    onClearUnpinnedClips = { scope.launch { graph.companionRepository.clearUnpinnedClipboard() } },
                                    onSaveNote = { id, title, body, pinned ->
                                        scope.launch { graph.companionRepository.saveNote(id, title, body, pinned) }
                                    },
                                    onToggleNotePin = { note -> scope.launch { graph.companionRepository.toggleNotePin(note) } },
                                    onDeleteNote = { note -> scope.launch { graph.companionRepository.deleteNote(note.id) } },
                                    onBeamShelfItem = { item ->
                                        scope.launch {
                                            val payload = withContext(Dispatchers.IO) {
                                                val uriStr = item.uriString
                                                if (uriStr != null) {
                                                    val (bytes, readErr) = readBoundedBeamBytes(context, Uri.parse(uriStr))
                                                    if (bytes == null) {
                                                        null to (readErr ?: "Could not read file")
                                                    } else {
                                                        SyncBeamPayload(
                                                            id = UUID.randomUUID().toString(),
                                                            kind = "file",
                                                            title = item.title,
                                                            mimeType = item.mimeType,
                                                            fileBase64 = Base64.getEncoder().encodeToString(bytes),
                                                            createdAt = Instant.now(),
                                                        ) to null
                                                    }
                                                } else {
                                                    val text = item.textContent ?: item.title
                                                    val kind = if (text.startsWith("http://", true) || text.startsWith("https://", true)) "link" else "note"
                                                    SyncBeamPayload(
                                                        id = UUID.randomUUID().toString(),
                                                        kind = kind,
                                                        title = item.title,
                                                        mimeType = item.mimeType,
                                                        text = text,
                                                        createdAt = Instant.now(),
                                                    ) to null
                                                }
                                            }
                                            val (beam, err) = payload
                                            if (beam == null) {
                                                showToast(err ?: "Send failed")
                                            } else {
                                                when (val res = graph.sync.sendBeam(beam)) {
                                                    is UsageResult.Available -> showToast("Sent \"${item.title}\" to Desktop")
                                                    is UsageResult.Unavailable -> showToast(res.reason)
                                                }
                                            }
                                        }
                                    },
                                    onBeamClip = { clip ->
                                        scope.launch {
                                            val kind = if (clip.kind == "LINK") "link" else "clipboard"
                                            val payload = SyncBeamPayload(
                                                id = UUID.randomUUID().toString(),
                                                kind = kind,
                                                title = clip.content.take(80),
                                                mimeType = "text/plain",
                                                text = clip.content,
                                                createdAt = Instant.now(),
                                            )
                                            when (val res = graph.sync.sendBeam(payload)) {
                                                is UsageResult.Available -> showToast("Sent clip to Desktop")
                                                is UsageResult.Unavailable -> showToast(res.reason)
                                            }
                                        }
                                    },
                                    onBeamNote = { note ->
                                        scope.launch {
                                            val payload = SyncBeamPayload(
                                                id = UUID.randomUUID().toString(),
                                                kind = "note",
                                                title = note.title,
                                                mimeType = "text/plain",
                                                text = note.body.ifBlank { note.title },
                                                createdAt = Instant.now(),
                                            )
                                            when (val res = graph.sync.sendBeam(payload)) {
                                                is UsageResult.Available -> showToast("Sent \"${note.title}\" to Desktop")
                                                is UsageResult.Unavailable -> showToast(res.reason)
                                            }
                                        }
                                    },
                                )

                                CompanionTab.PULSE -> PulseScreen(
                                    activeSegmentIndex = pulsePaneIndex,
                                    onSelectSegment = { pulsePaneIndex = it },
                                    syncState = syncUiState,
                                    events = syncEvents,
                                    nowPlaying = nowPlaying,
                                    lyricsState = lyricsState,
                                    telemetry = telemetry,
                                    focusTimer = focusTimer,
                                    onOpenPairing = { pushSubRoute(SubRoute.PAIRING) },
                                    onRefreshSync = graph.sync::refreshNow,
                                    onClearEvents = { scope.launch { graph.companionRepository.clearSyncEvents() } },
                                    onOpenMediaAccess = { pushSubRoute(SubRoute.LISTENER_EXPLAIN) },
                                    onTogglePlayPause = togglePlayPauseAction,
                                    onSkipPrevious = skipPreviousAction,
                                    onSkipNext = skipNextAction,
                                    onSeekTo = seekToAction,
                                    onExpandNowPlaying = { showNowPlayingSheet = true },
                                    onToggleDnd = toggleDnd,
                                    onToggleMuteMedia = toggleMute,
                                    onToggleFocusTimer = toggleFocusTimerAction,
                                    onResetFocusTimer = resetFocusTimerAction,
                                    onCaptureClipboard = captureClipboard,
                                    onNavigateTab = { selectedTab = it },
                                    isMacRemote = isMacRemote,
                                    effectiveDndActive = effectiveDndActive,
                                    effectiveDndReady = effectiveDndReady,
                                    effectiveMuted = effectiveMuted,
                                    effectiveVolumeFraction = effectiveVolumeFraction,
                                    onVolumeChange = changeVolume,
                                    macShortcuts = macStatus?.shortcuts.orEmpty(),
                                    onLockMac = { sendMacCommand(SyncCommandKind.LOCK_SCREEN, showAckToast = true) },
                                    onSleepMac = { sendMacCommand(SyncCommandKind.SLEEP_DISPLAY, showAckToast = true) },
                                    onRunShortcut = { name -> sendMacCommand(SyncCommandKind.RUN_SHORTCUT, text = name, showAckToast = true) },
                                )

                                CompanionTab.SETTINGS -> CompanionSettingsContent(
                                    syncState = syncUiState,
                                    pairing = pairing,
                                    settings = settings,
                                    overlayPermissionGranted = overlayGranted,
                                    mediaAccessGranted = mediaAccessGranted,
                                    updateState = updateState,
                                    onOpenPairing = { pushSubRoute(SubRoute.PAIRING) },
                                    onForgetDesktop = { scope.launch { graph.pairings.forget() } },
                                    onToggleOverlay = { on ->
                                        if (!on) {
                                            scope.launch { graph.settings.update { it.copy(overlayEnabled = false) } }
                                        } else if (Settings.canDrawOverlays(context)) {
                                            scope.launch { graph.settings.update { it.copy(overlayEnabled = true) } }
                                        } else {
                                            pushSubRoute(SubRoute.OVERLAY_EXPLAIN)
                                        }
                                    },
                                    onToggleLiveUpdate = { on -> scope.launch { graph.settings.update { it.copy(liveUpdateEnabled = on) } } },
                                    onTogglePrayerEnabled = { on -> scope.launch { graph.settings.update { it.copy(prayerEnabled = on) } } },
                                    onOpenAdhan = openAdhanAppOrPrompt,
                                    onOpenOtherApps = { pushSubRoute(SubRoute.OTHER_APPS) },
                                    onOpenMediaAccess = { pushSubRoute(SubRoute.LISTENER_EXPLAIN) },
                                    onOpenUpdates = { pushSubRoute(SubRoute.UPDATES) },
                                    onSelectTheme = { mode -> scope.launch { graph.settings.update { it.copy(themeMode = mode) } } },
                                    onSelectColorTheme = { color -> scope.launch { graph.settings.update { it.copy(colorTheme = color) } } },
                                    onToggleAlerts = { agent, usage ->
                                        scope.launch { graph.settings.update { it.copy(agentAlertsEnabled = agent, usageAlertsEnabled = usage) } }
                                    },
                                    onToggleBackgroundSync = { enabled ->
                                        scope.launch { graph.settings.update { it.copy(backgroundSyncEnabled = enabled) } }
                                    },
                                    savedHosts = savedHosts,
                                    hostStates = hostStates,
                                    onSelectHost = { id -> scope.launch { graph.pairings.select(id) } },
                                    onForgetHost = { id -> scope.launch { graph.pairings.forget(id) } },
                                    modifier = Modifier
                                        .fillMaxSize()
                                        .verticalScroll(rememberScrollState())
                                        .padding(horizontal = 16.dp, vertical = 8.dp),
                                )
                            }
                        }
                    }
                }
            }

            if (showNowPlayingSheet && nowPlaying.isActive) {
                NowPlayingLyricsSheet(
                    media = nowPlaying,
                    lyricsState = lyricsState,
                    mediaVolumeFraction = effectiveVolumeFraction,
                    onTogglePlayPause = togglePlayPauseAction,
                    onSkipPrevious = skipPreviousAction,
                    onSkipNext = skipNextAction,
                    onSeekTo = seekToAction,
                    onVolumeChange = changeVolume,
                    onDismiss = { showNowPlayingSheet = false },
                )
            }

            if (showAdhanDialog) {
                AlertDialog(
                    onDismissRequest = { showAdhanDialog = false },
                    icon = { Icon(Icons.Rounded.NightsStay, contentDescription = null) },
                    title = { Text("Install Adhan") },
                    text = {
                        Text(
                            "Adhan is our dedicated prayer companion app with full prayer schedules, adhan alerts, Qibla, and mosque silencing.",
                        )
                    },
                    confirmButton = {
                        Button(
                            onClick = {
                                showAdhanDialog = false
                                runCatching {
                                    context.startActivity(
                                        Intent(
                                            Intent.ACTION_VIEW,
                                            Uri.parse("https://github.com/hystericmoon/muslimdaily/releases/latest"),
                                        ),
                                    )
                                }
                            },
                        ) { Text("Install Adhan") }
                    },
                    dismissButton = {
                        TextButton(onClick = { showAdhanDialog = false }) { Text("Not now") }
                    },
                )
            }
        }
    }
}

@Composable
private fun WelcomeOnboardingScreen(
    prayerEnabled: Boolean,
    onTogglePrayer: (Boolean) -> Unit,
    onPairMac: () -> Unit,
    onContinue: () -> Unit,
) {
    val scheme = MaterialTheme.colorScheme
    Scaffold(
        containerColor = scheme.surface,
        contentWindowInsets = WindowInsets.safeDrawing,
    ) { padding ->
        Column(
            modifier = Modifier
                .fillMaxSize()
                .background(
                    Brush.verticalGradient(
                        colors = listOf(
                            scheme.primaryContainer.copy(alpha = 0.28f),
                            scheme.surface,
                            scheme.surface,
                        ),
                    ),
                )
                .padding(padding),
        ) {
            Column(
                modifier = Modifier
                    .weight(1f)
                    .verticalScroll(rememberScrollState())
                    .padding(horizontal = 24.dp, vertical = 16.dp),
                verticalArrangement = Arrangement.spacedBy(20.dp),
            ) {
                LiveIslandStageHero()

                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(
                        text = "Your desk, right on your notch.",
                        style = MaterialTheme.typography.headlineLarge,
                        fontWeight = FontWeight.SemiBold,
                        color = scheme.onSurface,
                        modifier = Modifier.semantics { heading() },
                    )
                    Text(
                        text = "Encrypted local Wi-Fi bridge for Mac & Windows—quotas, coding agents, File Beam & media.",
                        style = MaterialTheme.typography.bodyLarge,
                        color = scheme.onSurfaceVariant,
                    )
                }

                Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    Surface(
                        color = scheme.surfaceContainerLow,
                        shape = RoundedCornerShape(20.dp),
                        border = BorderStroke(1.dp, scheme.outlineVariant.copy(alpha = 0.55f)),
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(16.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(12.dp),
                        ) {
                            Box(
                                modifier = Modifier
                                    .size(40.dp)
                                    .clip(RoundedCornerShape(12.dp))
                                    .background(scheme.primaryContainer),
                                contentAlignment = Alignment.Center,
                            ) {
                                Icon(
                                    imageVector = Icons.Rounded.Devices,
                                    contentDescription = null,
                                    tint = scheme.onPrimaryContainer,
                                    modifier = Modifier.size(20.dp),
                                )
                            }
                            Column(modifier = Modifier.weight(1f)) {
                                Text(
                                    text = "Mac & Windows Multi-Host",
                                    style = MaterialTheme.typography.titleSmall,
                                    color = scheme.onSurface,
                                )
                                Text(
                                    text = "Switch computers in 1 tap · AES-256-GCM",
                                    style = MaterialTheme.typography.bodySmall,
                                    color = scheme.onSurfaceVariant,
                                )
                            }
                        }
                    }

                    Surface(
                        color = scheme.surfaceContainerLow,
                        shape = RoundedCornerShape(20.dp),
                        border = BorderStroke(
                            width = 1.dp,
                            color = if (prayerEnabled) scheme.primary.copy(alpha = 0.65f) else scheme.outlineVariant.copy(alpha = 0.55f),
                        ),
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .clip(RoundedCornerShape(20.dp))
                                .toggleable(
                                    value = prayerEnabled,
                                    role = Role.Switch,
                                    onValueChange = onTogglePrayer,
                                )
                                .padding(16.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(12.dp),
                        ) {
                            Box(
                                modifier = Modifier
                                    .size(40.dp)
                                    .clip(RoundedCornerShape(12.dp))
                                    .background(scheme.tertiaryContainer),
                                contentAlignment = Alignment.Center,
                            ) {
                                Icon(
                                    imageVector = Icons.Rounded.NightsStay,
                                    contentDescription = null,
                                    tint = scheme.onTertiaryContainer,
                                    modifier = Modifier.size(20.dp),
                                )
                            }
                            Column(modifier = Modifier.weight(1f)) {
                                Text(
                                    text = "Show Prayer Times",
                                    style = MaterialTheme.typography.titleSmall,
                                    color = scheme.onSurface,
                                )
                                Text(
                                    text = "Optional · Horizon countdown on Home",
                                    style = MaterialTheme.typography.bodySmall,
                                    color = scheme.onSurfaceVariant,
                                )
                            }
                            Switch(checked = prayerEnabled, onCheckedChange = null)
                        }
                    }
                }
            }

            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 24.dp, vertical = 16.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Button(
                    onClick = onPairMac,
                    shape = RoundedCornerShape(999.dp),
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(min = 50.dp)
                        .testTag("welcome_pair_button"),
                ) {
                    Icon(Icons.Rounded.QrCodeScanner, contentDescription = null, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.size(8.dp))
                    Text("Pair with Desktop", style = MaterialTheme.typography.labelLarge)
                }

                FilledTonalButton(
                    onClick = onContinue,
                    shape = RoundedCornerShape(999.dp),
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(min = 48.dp)
                        .testTag("welcome_continue_button"),
                ) {
                    Text("Get Started", style = MaterialTheme.typography.labelLarge)
                }
            }
        }
    }
}

@Composable
private fun RailTabIconWithBadge(
    tab: CompanionTab,
    selected: Boolean,
    badgeCount: Int,
) {
    val icon: ImageVector = when (tab) {
        CompanionTab.HOME -> if (selected) Icons.Rounded.Home else Icons.Outlined.Home
        CompanionTab.TRAY -> if (selected) Icons.Rounded.AllInbox else Icons.Outlined.AllInbox
        CompanionTab.PULSE -> if (selected) Icons.Rounded.AutoAwesome else Icons.Outlined.AutoAwesome
        CompanionTab.SETTINGS -> if (selected) Icons.Rounded.Settings else Icons.Outlined.Settings
    }
    if (badgeCount > 0) {
        BadgedBox(
            badge = {
                Badge(containerColor = MaterialTheme.colorScheme.error) {
                    Text(badgeCount.toString())
                }
            },
        ) {
            Icon(imageVector = icon, contentDescription = tab.label)
        }
    } else {
        Icon(imageVector = icon, contentDescription = tab.label)
    }
}

private const val MAX_BEAM_FILE_BYTES = 18 * 1024 * 1024

private fun readBoundedBeamBytes(
    context: Context,
    uri: Uri,
    maxBytes: Int = MAX_BEAM_FILE_BYTES,
): Pair<ByteArray?, String?> {
    val resolver = context.contentResolver
    val (_, metaSize) = queryDisplayMeta(context, uri)
    if (metaSize > maxBytes) {
        return null to "File too large (18 MB max)"
    }
    val afdLength = runCatching {
        resolver.openAssetFileDescriptor(uri, "r")?.use { it.length }
    }.getOrNull() ?: -1L
    if (afdLength > maxBytes) {
        return null to "File too large (18 MB max)"
    }
    return resolver.openInputStream(uri)?.use { input ->
        val out = ByteArrayOutputStream()
        val buffer = ByteArray(8192)
        var total = 0
        while (true) {
            val read = input.read(buffer)
            if (read < 0) break
            total += read
            if (total > maxBytes) {
                return@use null to "File too large (18 MB max)"
            }
            out.write(buffer, 0, read)
        }
        out.toByteArray() to null
    } ?: (null to "Could not read file")
}

private fun queryDisplayMeta(context: Context, uri: Uri): Pair<String, Long> {
    var name = uri.lastPathSegment?.substringAfterLast('/') ?: "Shared item"
    var size = 0L
    runCatching {
        context.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE), null, null, null)?.use { c ->
            if (c.moveToFirst()) {
                val nIdx = c.getColumnIndex(OpenableColumns.DISPLAY_NAME)
                val sIdx = c.getColumnIndex(OpenableColumns.SIZE)
                if (nIdx >= 0) c.getString(nIdx)?.takeIf { it.isNotBlank() }?.let { name = it }
                if (sIdx >= 0) size = c.getLong(sIdx)
            }
        }
    }
    return name to size
}

private fun isListenerEnabled(context: Context): Boolean =
    NotificationManagerCompat.getEnabledListenerPackages(context).contains(context.packageName)

private fun granted(context: Context, permission: String): Boolean =
    ContextCompat.checkSelfPermission(context, permission) == PackageManager.PERMISSION_GRANTED
