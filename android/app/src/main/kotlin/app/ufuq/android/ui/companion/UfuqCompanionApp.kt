package app.ufuq.android.ui.companion

import android.Manifest
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.SystemClock
import android.provider.OpenableColumns
import android.provider.Settings
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.widthIn
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.AllInbox
import androidx.compose.material.icons.outlined.AutoAwesome
import androidx.compose.material.icons.outlined.Home
import androidx.compose.material.icons.outlined.NightsStay
import androidx.compose.material.icons.rounded.AllInbox
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Home
import androidx.compose.material.icons.rounded.NightsStay
import androidx.compose.material3.Badge
import androidx.compose.material3.BadgedBox
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.NavigationRail
import androidx.compose.material3.NavigationRailItem
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.MutableState
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.LifecycleResumeEffect
import androidx.lifecycle.compose.collectAsStateWithLifecycle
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
import app.ufuq.android.ui.UfuqTheme
import app.ufuq.android.ui.components.DroppyGlassTabBar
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
    val syncUiState = remember(rawSyncState, pairing) { rawSyncState.toCompanionUi(pairing) }

    val rawMedia by graph.media.state.collectAsStateWithLifecycle()
    var mediaAccessGranted by remember { mutableStateOf(graph.media.accessGranted()) }
    val nowPlaying = remember(rawMedia, mediaAccessGranted) { rawMedia.toCompanionMedia(mediaAccessGranted) }

    val shelfItems by graph.companionRepository.shelfItems.collectAsStateWithLifecycle(initialValue = emptyList())
    val clipboardItems by graph.companionRepository.clipboardItems.collectAsStateWithLifecycle(initialValue = emptyList())
    val quickNotes by graph.companionRepository.quickNotes.collectAsStateWithLifecycle(initialValue = emptyList())
    val syncEvents by graph.companionRepository.syncEvents.collectAsStateWithLifecycle(initialValue = emptyList())

    val updateState by graph.updates.state.collectAsState()
    LaunchedEffect(Unit) { graph.updates.autoCheck() }

    var selectedTab by rememberSaveable { mutableStateOf(CompanionTab.HOME) }
    var trayPaneIndex by rememberSaveable { mutableIntStateOf(0) }
    var pulsePaneIndex by rememberSaveable { mutableIntStateOf(0) }
    var showSettingsSheet by remember { mutableStateOf(false) }
    var showNowPlayingSheet by remember { mutableStateOf(false) }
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

    LaunchedEffect(Unit) {
        while (true) {
            telemetry = withContext(Dispatchers.IO) { SystemMonitor.sample(context) }
            now = Instant.now()
            delay(10_000L)
        }
    }

    val notificationLauncher = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { }
    LaunchedEffect(Unit) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
            ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) {
            notificationLauncher.launch(Manifest.permission.POST_NOTIFICATIONS)
        }
    }

    // Focus timer state (25m Pomodoro)
    var focusTimer by remember { mutableStateOf(FocusTimerState()) }
    LaunchedEffect(focusTimer.isRunning) {
        while (focusTimer.isRunning && focusTimer.remainingSeconds > 0) {
            delay(1_000L)
            val next = (focusTimer.remainingSeconds - 1).coerceAtLeast(0)
            focusTimer = if (next == 0) {
                showToast("Focus session complete!")
                FocusTimerState(isRunning = false, totalSeconds = focusTimer.totalSeconds, remainingSeconds = focusTimer.totalSeconds)
            } else {
                focusTimer.copy(remainingSeconds = next)
            }
        }
    }

    // Media live position + LRCLIB synced lyrics
    var mediaPositionMs by remember { mutableLongStateOf(0L) }
    LaunchedEffect(nowPlaying.trackKey, nowPlaying.isPlaying, nowPlaying.positionMs, nowPlaying.updatedAtElapsedMs) {
        if (!nowPlaying.isActive) {
            mediaPositionMs = 0L
            return@LaunchedEffect
        }
        while (true) {
            mediaPositionMs = nowPlaying.currentPositionMs(SystemClock.elapsedRealtime())
            if (!nowPlaying.isPlaying) break
            delay(300L)
        }
    }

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
        buildCompanionPrayerState(now, graph.prayer, settings)
    }

    val waitingAgentCount = remember(syncUiState) {
        syncUiState.snapshotOrNull?.agents?.count { it.resolvedState == SyncAgentState.WAITING } ?: 0
    }

    val toggleDnd: () -> Unit = {
        val next = SystemMonitor.toggleDnd(context)
        if (next == null) {
            context.startActivity(Intent(Settings.ACTION_NOTIFICATION_POLICY_ACCESS_SETTINGS))
        } else {
            telemetry = telemetry.copy(isDndEnabled = next)
            showToast(if (next) "Do Not Disturb enabled" else "Do Not Disturb disabled")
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
                showToast("Saved clip to Tray")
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
            if (count > 0) showToast("Staged $count item(s) to Tray")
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
        onRamadan = { on -> scope.launch { graph.settings.update { it.copy(ramadanManual = on) } } },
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

    if (updateState.prompt) {
        UfuqTheme {
            UpdatePromptDialog(updateState, updateActions, onDismiss = graph.updates::dismissPrompt)
        }
    }

    UfuqCompanionTheme(
        themeMode = settings.themeMode,
        colorTheme = settings.colorTheme,
    ) {
        val scheme = MaterialTheme.colorScheme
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
                            CompanionTab.TRAY -> "Tray"
                            CompanionTab.PULSE -> "Pulse"
                            CompanionTab.PRAYER -> "Prayer"
                        }
                        HostStatusTopBar(
                            screenTitle = title,
                            syncState = syncUiState,
                            focusBadge = if (focusTimer.isRunning) focusTimer.formatted else null,
                            isDndActive = telemetry.isDndEnabled,
                            isFocusRunning = focusTimer.isRunning,
                            onOpenPairing = { pushSubRoute(SubRoute.PAIRING) },
                            onRefreshSync = graph.sync::refreshNow,
                            onToggleDnd = toggleDnd,
                            onToggleFocus = { focusTimer = focusTimer.copy(isRunning = !focusTimer.isRunning) },
                            onOpenSettings = { showSettingsSheet = true },
                        )
                    },
                    bottomBar = {
                        Column(modifier = Modifier.fillMaxWidth()) {
                            if (nowPlaying.isActive) {
                                FloatingNowPlayingBar(
                                    media = nowPlaying,
                                    onTogglePlayPause = graph.media::togglePlayPause,
                                    onSkipNext = graph.media::skipNext,
                                    onExpand = { showNowPlayingSheet = true },
                                    modifier = Modifier.padding(horizontal = 16.dp, vertical = 6.dp),
                                )
                            }
                            if (!useNavRail) {
                                DroppyGlassTabBar(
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
                                    onToggleFocusTimer = { focusTimer = focusTimer.copy(isRunning = !focusTimer.isRunning) },
                                    onToggleDnd = toggleDnd,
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
                                            showToast("Staged note to Tray")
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
                                                    val bytes = context.contentResolver.openInputStream(Uri.parse(uriStr))?.use { it.readBytes() }
                                                    if (bytes == null) {
                                                        null to "Could not read file"
                                                    } else if (bytes.size > 18 * 1024 * 1024) {
                                                        null to "File too large (18 MB max)"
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
                                                showToast(err ?: "Beam failed")
                                            } else {
                                                when (val res = graph.sync.sendBeam(beam)) {
                                                    is UsageResult.Available -> showToast("Beamed \"${item.title}\" to Mac")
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
                                                is UsageResult.Available -> showToast("Beamed clip to Mac")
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
                                                is UsageResult.Available -> showToast("Beamed \"${note.title}\" to Mac")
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
                                    mediaPositionMs = mediaPositionMs,
                                    lyricsState = lyricsState,
                                    telemetry = telemetry,
                                    focusTimer = focusTimer,
                                    ramadanMode = settings.ramadanManual,
                                    onOpenPairing = { pushSubRoute(SubRoute.PAIRING) },
                                    onRefreshSync = graph.sync::refreshNow,
                                    onClearEvents = { scope.launch { graph.companionRepository.clearSyncEvents() } },
                                    onOpenMediaAccess = { pushSubRoute(SubRoute.LISTENER_EXPLAIN) },
                                    onTogglePlayPause = graph.media::togglePlayPause,
                                    onSkipPrevious = graph.media::skipPrevious,
                                    onSkipNext = graph.media::skipNext,
                                    onSeekTo = graph.media::seekTo,
                                    onExpandNowPlaying = { showNowPlayingSheet = true },
                                    onToggleDnd = toggleDnd,
                                    onToggleMuteMedia = {
                                        val muted = SystemMonitor.toggleMuteMedia(context)
                                        telemetry = telemetry.copy(isMediaMuted = muted)
                                    },
                                    onToggleFocusTimer = { focusTimer = focusTimer.copy(isRunning = !focusTimer.isRunning) },
                                    onResetFocusTimer = { focusTimer = FocusTimerState(totalSeconds = focusTimer.totalSeconds, remainingSeconds = focusTimer.totalSeconds) },
                                    onCaptureClipboard = captureClipboard,
                                    onToggleRamadan = { on -> scope.launch { graph.settings.update { it.copy(ramadanManual = on) } } },
                                    onNavigateTab = { selectedTab = it },
                                )

                                CompanionTab.PRAYER -> CompanionPrayerScreen(
                                    prayerState = prayerState,
                                    settings = settings,
                                    hasDndPermission = dndGranted,
                                    locationMessage = locationMessage,
                                    onSelectCity = { city ->
                                        locationMessage = null
                                        scope.launch {
                                            graph.settings.update {
                                                it.copy(
                                                    cityName = city.name,
                                                    latitude = city.latitude,
                                                    longitude = city.longitude,
                                                    zoneId = city.zone.id,
                                                    usesDeviceLocation = false,
                                                )
                                            }
                                        }
                                    },
                                    onUseMyLocation = {
                                        if (granted(context, Manifest.permission.ACCESS_COARSE_LOCATION)) {
                                            findLocation()
                                        } else {
                                            locationLauncher.launch(Manifest.permission.ACCESS_COARSE_LOCATION)
                                        }
                                    },
                                    onSelectMethod = { m -> scope.launch { graph.settings.update { it.copy(method = m) } } },
                                    onSelectAsrMethod = { a -> scope.launch { graph.settings.update { it.copy(asrMethod = a) } } },
                                    onToggleRamadan = { on -> scope.launch { graph.settings.update { it.copy(ramadanManual = on) } } },
                                    onToggleFollowLocation = { on ->
                                        if (!on || granted(context, Manifest.permission.ACCESS_COARSE_LOCATION)) {
                                            scope.launch { graph.settings.update { it.copy(followLocation = on) } }
                                        } else {
                                            followLauncher.launch(Manifest.permission.ACCESS_COARSE_LOCATION)
                                        }
                                    },
                                    onTogglePrayerAlerts = { on -> scope.launch { graph.settings.update { it.copy(prayerAlertsEnabled = on) } } },
                                    onSelectLeadMinutes = { mins -> scope.launch { graph.settings.update { it.copy(adhanLeadMinutes = mins) } } },
                                    onOpenSilenceSettings = { pushSubRoute(SubRoute.SILENCE) },
                                )
                            }
                        }
                    }
                }
            }

            if (showNowPlayingSheet && nowPlaying.isActive) {
                NowPlayingLyricsSheet(
                    media = nowPlaying,
                    positionMs = mediaPositionMs,
                    lyricsState = lyricsState,
                    mediaVolumeFraction = telemetry.mediaVolumeFraction,
                    onTogglePlayPause = graph.media::togglePlayPause,
                    onSkipPrevious = graph.media::skipPrevious,
                    onSkipNext = graph.media::skipNext,
                    onSeekTo = graph.media::seekTo,
                    onVolumeChange = { frac ->
                        SystemMonitor.setMediaVolume(context, frac)
                        telemetry = telemetry.copy(mediaVolumeFraction = frac, isMediaMuted = frac == 0f)
                    },
                    onDismiss = { showNowPlayingSheet = false },
                )
            }

            if (showSettingsSheet) {
                CompanionSettingsSheet(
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
                            showSettingsSheet = false
                            pushSubRoute(SubRoute.OVERLAY_EXPLAIN)
                        }
                    },
                    onToggleLiveUpdate = { on -> scope.launch { graph.settings.update { it.copy(liveUpdateEnabled = on) } } },
                    onOpenOtherApps = { pushSubRoute(SubRoute.OTHER_APPS) },
                    onOpenMediaAccess = { pushSubRoute(SubRoute.LISTENER_EXPLAIN) },
                    onOpenUpdates = { pushSubRoute(SubRoute.UPDATES) },
                    onSelectTheme = { mode -> scope.launch { graph.settings.update { it.copy(themeMode = mode) } } },
                    onSelectColorTheme = { color -> scope.launch { graph.settings.update { it.copy(colorTheme = color) } } },
                    onToggleAlerts = { agent, usage ->
                        scope.launch { graph.settings.update { it.copy(agentAlertsEnabled = agent, usageAlertsEnabled = usage) } }
                    },
                    onDismiss = { showSettingsSheet = false },
                )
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
        CompanionTab.PRAYER -> if (selected) Icons.Rounded.NightsStay else Icons.Outlined.NightsStay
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
