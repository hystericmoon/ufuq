package app.ufuq.android.island

import android.app.Notification
import androidx.core.app.ServiceCompat
import app.ufuq.android.live.LiveUpdate
import app.ufuq.android.live.LiveUpdateContent
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.ServiceInfo
import android.content.res.Configuration
import android.graphics.PixelFormat
import android.os.Build
import android.os.IBinder
import android.os.PowerManager
import android.os.SystemClock
import android.provider.Settings
import android.view.Gravity
import android.view.HapticFeedbackConstants
import android.view.View
import android.view.WindowManager
import android.view.accessibility.AccessibilityManager
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.spring
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.statusBars
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.ComposeView
import androidx.compose.ui.platform.ViewCompositionStrategy
import androidx.compose.ui.unit.dp
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.LifecycleRegistry
import androidx.lifecycle.ViewModelStore
import androidx.lifecycle.ViewModelStoreOwner
import androidx.lifecycle.setViewTreeLifecycleOwner
import androidx.lifecycle.setViewTreeViewModelStoreOwner
import androidx.savedstate.SavedStateRegistry
import androidx.savedstate.SavedStateRegistryController
import androidx.savedstate.SavedStateRegistryOwner
import androidx.savedstate.setViewTreeSavedStateRegistryOwner
import app.ufuq.android.R
import app.ufuq.android.graph
import app.ufuq.android.prayer.PrayerProgress
import app.ufuq.android.sync.SyncMapper
import app.ufuq.android.sync.SyncState
import app.ufuq.android.ui.MainActivity
import app.ufuq.android.ui.companion.resolvedState
import app.ufuq.core.PeekEvent
import app.ufuq.core.sync.SyncAgentState
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collect
import kotlinx.coroutines.launch
import java.time.Duration
import java.time.Instant

/**
 * The island: a foreground service that draws a Compose overlay at the camera cutout. Collapsed it
 * is a pill (prayer left, AI or the rotating activity right, from [app.ufuq.core.ActivityArbiter]);
 * a tap expands it into the three-page island; peeks from [app.ufuq.core.PeekQueue] replace the pill
 * for 6 s. Off by default: it needs "Display over other apps" and the user's switch in Settings.
 * The Live Update chip stays the accessible, system-owned way to see the same prayer.
 */
class IslandService : Service(), LifecycleOwner, SavedStateRegistryOwner, ViewModelStoreOwner {
    private val registry = LifecycleRegistry(this)
    private val savedState = SavedStateRegistryController.create(this)
    private val store = ViewModelStore()
    private var scope: CoroutineScope? = null
    private var collapseJob: Job? = null
    private var tickJob: Job? = null
    private var screenReceiver: BroadcastReceiver? = null
    private var screenOn = true
    private var view: View? = null
    private var params: WindowManager.LayoutParams? = null

    private var pill by mutableStateOf<PillModel?>(null)
    private var pages by mutableStateOf<List<IslandPageModel>>(emptyList())
    private var peek by mutableStateOf<PeekEvent?>(null)
    private var expanded by mutableStateOf(false)
    private var closingWindow by mutableStateOf(false)
    private var gapDp by mutableIntStateOf(0)
    private var placement by mutableStateOf(IslandGeometry.Placement(IslandGeometry.PILL_PADDING_DP, IslandGeometry.DEFAULT_PILL_DP))
    private var startedAt: Instant = Instant.now()
    private var lastPeekId: String? = null
    private var muted = false
    private var syncHeld = false
    private var lastMinuteKey: String? = null

    private val strings by lazy { AndroidIslandStrings(this) }

    override val lifecycle: Lifecycle get() = registry
    override val savedStateRegistry: SavedStateRegistry get() = savedState.savedStateRegistry
    override val viewModelStore: ViewModelStore get() = store

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        savedState.performAttach()
        savedState.performRestore(null)
        registry.currentState = Lifecycle.State.CREATED
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        startInForeground()
        if (!Settings.canDrawOverlays(this)) {
            stopSelf()
            return START_NOT_STICKY
        }
        if (view == null) {
            registry.currentState = Lifecycle.State.RESUMED
            addOverlay()
            startedAt = Instant.now()
            val s = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate).also { scope = it }
            val graph = graph
            graph.island.isShowing = view != null
            // The Mac link polls only while the island or the app is visible, and not at all when unpaired.
            graph.sync.acquire()
            syncHeld = true
            s.launch { graph.sync.state.collect { if (screenOn) tick() } }
            s.launch {
                graph.pairings.pairing.collect { pairing ->
                    val subtitle = pairing?.let {
                        val label = it.name?.takeIf { n -> n.isNotBlank() } ?: it.host
                        "Paired with $label · Turn off in Settings."
                    }
                    val nm = androidx.core.app.NotificationManagerCompat.from(this@IslandService)
                    if (nm.areNotificationsEnabled()) {
                        runCatching { nm.notify(LiveUpdate.ISLAND_NOTIFICATION_ID, LiveUpdate.fallback(this@IslandService, subtitle)) }
                    }
                }
            }
            // The window stays full-width while open AND during the collapse jelly spring so nothing clips.
            s.launch { snapshotFlow { expanded || peek != null || closingWindow }.collect { applyLayout() } }
            s.launch { graph.island.expandRequests.collect { expand() } }
            // A track change or play/pause updates the page and the pill at once.
            s.launch { graph.media.state.collect { if (screenOn) tick() } }
            s.launch {
                // Switching the island off in Settings stops the service.
                graph.settings.settings.collect { if (!it.overlayEnabled) stopSelf() }
            }
            // One flow per module's peeks; the queue decides what shows and when.
            for (module in graph.registry.enabledModules) {
                s.launch {
                    module.peekEvents().collect { event ->
                        // No pop-up just because the island was switched on or the phone restarted.
                        if (event.priority == PeekEvent.Priority.NORMAL && Duration.between(startedAt, Instant.now()) < QUIET_START) return@collect
                        graph.peeks.enqueue(event, Instant.now())
                        if (screenOn) tick()
                    }
                }
            }
            registerScreenReceiver()
            startTickLoop()
        }
        if (intent?.action == ACTION_EXPAND) expand()
        return START_STICKY
    }

    override fun onDestroy() {
        graph.island.isShowing = false
        ServiceCompat.stopForeground(this, ServiceCompat.STOP_FOREGROUND_REMOVE)
        if (syncHeld) graph.sync.release()
        syncHeld = false
        screenReceiver?.let { runCatching { unregisterReceiver(it) } }
        screenReceiver = null
        tickJob?.cancel()
        tickJob = null
        scope?.cancel()
        scope = null
        removeOverlay()
        registry.currentState = Lifecycle.State.DESTROYED
        store.clear()
        super.onDestroy()
    }

    private fun registerScreenReceiver() {
        if (screenReceiver != null) return
        val pm = getSystemService(PowerManager::class.java)
        screenOn = pm?.isInteractive != false
        val receiver = object : BroadcastReceiver() {
            override fun onReceive(context: Context, intent: Intent) {
                when (intent.action) {
                    Intent.ACTION_SCREEN_OFF -> {
                        screenOn = false
                        tickJob?.cancel()
                        tickJob = null
                    }
                    Intent.ACTION_SCREEN_ON -> {
                        screenOn = true
                        startTickLoop()
                    }
                }
            }
        }
        val filter = IntentFilter().apply {
            addAction(Intent.ACTION_SCREEN_OFF)
            addAction(Intent.ACTION_SCREEN_ON)
        }
        ContextCompat.registerReceiver(this, receiver, filter, ContextCompat.RECEIVER_NOT_EXPORTED)
        screenReceiver = receiver
    }

    private fun startTickLoop() {
        val s = scope ?: return
        if (!screenOn) return
        tickJob?.cancel()
        tickJob = s.launch {
            while (screenOn) {
                val soon = tick()
                delay(if (expanded || peek != null || soon) 1_000L else 15_000L)
            }
        }
    }

    /** Recomputes what the island shows. Returns true when the next prayer is under 10 minutes away (so it ticks each second). */
    private suspend fun tick(): Boolean {
        val graph = graph
        val settings = graph.currentSettings()
        muted = settings.adhanMuted
        val now = Instant.now()
        graph.peeks.tick(now)
        val syncState = graph.sync.state.value
        val waitingAgents = (syncState as? SyncState.Live)?.data?.snapshot?.agents?.count { it.resolvedState == SyncAgentState.WAITING } ?: 0
        val fallbackPill = if (settings.prayerEnabled) null else PillMapper.companionFallback(
            isPaired = syncState != SyncState.Unpaired,
            isLive = syncState is SyncState.Live,
            waitingAgents = waitingAgents,
        )
        val nextPill = PillMapper.from(
            graph.arbiter.layout(graph.registry.activities(now), now),
            now,
            defaultLeft = if (settings.prayerEnabled) null else "Ufuq",
            fallback = fallbackPill,
        )
        if (nextPill != pill) pill = nextPill
        val progress = if (settings.prayerEnabled) PrayerProgress.at(now, graph.prayer) else null
        // The notification's countdown is in whole minutes: repost only if Prayer Live Update is enabled.
        val minuteKey = if (settings.prayerEnabled && settings.liveUpdateEnabled) {
            progress?.let { "${it.name}|${LiveUpdateContent.inWords(it.remaining)}" }
        } else null
        if (minuteKey != lastMinuteKey) {
            lastMinuteKey = minuteKey
            graph.liveUpdate.post(settings, now)
        }
        // Page B shows the Desktop's usage (or its pairing / offline state) from the sync link.
        val nextPages = IslandPages.visible(SyncMapper.withPageB(
            IslandPages.all(
                progress, muted, usage = null, strings = strings,
                mediaState = graph.media.state.value, mediaAccess = graph.media.accessGranted(), elapsedNowMs = SystemClock.elapsedRealtime(),
            ),
            syncState, now, strings, graph.syncStrings,
        ), unpaired = syncState == SyncState.Unpaired) + listOfNotNull(graph.otherApps.page(now))
        if (nextPages != pages) pages = nextPages
        val current = graph.peeks.current
        if (current?.id != lastPeekId) {
            lastPeekId = current?.id
            if (current != null) onPeekShown(current)
        }
        if (peek != null && current == null && !expanded) {
            closingWindow = true
        }
        peek = current
        return progress?.remaining?.let { it < Duration.ofMinutes(10) } == true
    }

    private fun onPeekShown(event: PeekEvent) {
        val v = view ?: return
        // The peek is also a live region; the announcement makes sure TalkBack speaks it at once.
        @Suppress("DEPRECATION")
        v.announceForAccessibility(event.announcement)
        if (event.priority == PeekEvent.Priority.CRITICAL && !muted) v.performHapticFeedback(if (Build.VERSION.SDK_INT >= 30) HapticFeedbackConstants.CONFIRM else HapticFeedbackConstants.CONTEXT_CLICK)
    }

    private fun addOverlay() {
        val wm = getSystemService(WindowManager::class.java)
        updateCutoutMetrics(wm)
        val composeView = ComposeView(this).apply {
            setViewTreeLifecycleOwner(this@IslandService)
            setViewTreeSavedStateRegistryOwner(this@IslandService)
            setViewTreeViewModelStoreOwner(this@IslandService)
            setViewCompositionStrategy(ViewCompositionStrategy.DisposeOnDetachedFromWindow)
            setContent {
                ProvideIslandMotion {
                    val mode = when {
                        expanded -> IslandMode.Expanded
                        peek != null -> IslandMode.Peek(peek!!)
                        else -> IslandMode.Collapsed
                    }
                    val open = mode != IslandMode.Collapsed
                    val fullSpan = open || closingWindow
                    LaunchedEffect(open) {
                        if (open) closingWindow = false
                    }
                    LaunchedEffect(closingWindow, open) {
                        if (closingWindow && !open) {
                            delay(550L)
                            closingWindow = false
                        }
                    }
                    val expandedTop = maxOf(
                        WindowInsets.statusBars.asPaddingValues().calculateTopPadding(),
                        (placement.topDp + placement.heightDp).dp,
                    ) + 6.dp
                    val targetTop = when (mode) {
                        IslandMode.Expanded -> expandedTop
                        is IslandMode.Peek -> 8.dp
                        IslandMode.Collapsed -> 0.dp
                    }
                    val reduceMotion = LocalReduceMotion.current
                    val animatedTop by animateDpAsState(
                        targetValue = targetTop,
                        animationSpec = if (reduceMotion) {
                            androidx.compose.animation.core.snap()
                        } else {
                            spring(dampingRatio = 0.62f, stiffness = 360f)
                        },
                        label = "islandTop",
                    )
                    val targetSidePad = if (open) 10.dp else 0.dp
                    val animatedSidePad by animateDpAsState(
                        targetValue = targetSidePad,
                        animationSpec = if (reduceMotion) {
                            androidx.compose.animation.core.snap()
                        } else {
                            spring(dampingRatio = 0.66f, stiffness = 380f)
                        },
                        label = "islandSidePad",
                    )
                    Box(
                        modifier = if (fullSpan) {
                            Modifier.fillMaxWidth().padding(start = animatedSidePad, end = animatedSidePad, top = animatedTop)
                        } else {
                            Modifier
                        },
                        contentAlignment = androidx.compose.ui.Alignment.TopCenter,
                    ) {
                        IslandContent(
                            mode = mode,
                            pill = pill,
                            pages = pages,
                            gapDp = gapDp,
                            onPillClick = ::expand,
                            onAction = ::onAction,
                            onClose = ::collapse,
                            onPeekDismiss = {
                                if (!expanded) closingWindow = true
                                graph.peeks.dismissCurrent(Instant.now())
                                peek = graph.peeks.current
                            },
                            onPeekHold = { graph.peeks.setHovering(it, Instant.now()) },
                            onInteract = ::armCollapse,
                            onSeek = ::onSeek,
                            placement = placement,
                            onTransitionSettled = { settled ->
                                if (settled == IslandMode.Collapsed) closingWindow = false
                            },
                        )
                    }
                }
            }
        }
        val p = WindowManager.LayoutParams(
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_HARDWARE_ACCELERATED or
                WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or
                WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL or
                WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN or
                WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS,
            PixelFormat.TRANSLUCENT,
        ).apply {
            gravity = Gravity.TOP or Gravity.CENTER_HORIZONTAL
            if (Build.VERSION.SDK_INT >= 30) {
                layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS
            } else if (Build.VERSION.SDK_INT >= 28) {
                layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES
            }
            title = getString(R.string.app_name)
        }
        params = p
        runCatching { wm.addView(composeView, p) }.onSuccess { view = composeView }.onFailure { stopSelf() }
    }

    private fun applyLayout() {
        val v = view ?: return
        val p = params ?: return
        val fullSpan = expanded || peek != null || closingWindow
        val targetWidth = if (fullSpan) WindowManager.LayoutParams.MATCH_PARENT else WindowManager.LayoutParams.WRAP_CONTENT
        if (p.width == targetWidth) return
        p.width = targetWidth
        p.y = 0
        runCatching { getSystemService(WindowManager::class.java).updateViewLayout(v, p) }
    }

    private fun updateCutoutMetrics(wm: WindowManager = getSystemService(WindowManager::class.java)) {
        val density = resources.displayMetrics.density
        val nextGap = IslandGeometry.gapDp(cutoutWidthPx(wm), density)
        if (nextGap != gapDp) gapDp = nextGap
        val hole = cutoutRect(wm)
        val nextPlacement = IslandGeometry.placement(hole?.top, hole?.bottom, density)
        if (nextPlacement != placement) placement = nextPlacement
    }

    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        updateCutoutMetrics()
        applyLayout()
    }

    private fun removeOverlay() {
        val v = view ?: return
        view = null
        runCatching { getSystemService(WindowManager::class.java).removeView(v) }
    }

    /** The camera cutout at the top edge; null before Android 11 or without one. */
    private fun cutoutRect(wm: WindowManager): android.graphics.Rect? =
        if (Build.VERSION.SDK_INT < 30) null else wm.currentWindowMetrics.windowInsets.displayCutout?.boundingRectTop?.takeIf { !it.isEmpty }

    /** Width of the camera cutout; null before Android 11 (the pill then keeps a default gap) or without one. */
    private fun cutoutWidthPx(wm: WindowManager): Int? =
        if (Build.VERSION.SDK_INT < 30) null else wm.currentWindowMetrics.windowInsets.displayCutout?.boundingRectTop?.width()?.takeIf { it > 0 }

    private fun expand() {
        closingWindow = false
        expanded = true
        armCollapse()
        scope?.launch { tick() }
    }

    private fun collapse() {
        if (expanded && peek == null) closingWindow = true
        expanded = false
        collapseJob?.cancel()
    }

    /** Collapses 10 s after the last touch, unless a screen reader is on: those users need no timeout. */
    private fun armCollapse() {
        collapseJob?.cancel()
        val am = getSystemService(AccessibilityManager::class.java)
        if (am?.isTouchExplorationEnabled == true) return
        collapseJob = scope?.launch {
            delay(EXPANDED_SECONDS * 1000L)
            collapse()
        }
    }

    private fun onAction(action: ButtonAction) {
        when (action) {
            ButtonAction.TOGGLE_MUTE -> scope?.launch {
                graph.settings.update { it.copy(adhanMuted = !it.adhanMuted) }
                tick()
            }
            ButtonAction.OPEN_APP -> {
                collapse()
                startActivity(
                    Intent(this, MainActivity::class.java)
                        .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP),
                )
            }
            ButtonAction.REFRESH -> {
                graph.sync.refreshNow()
                scope?.launch { tick() }
            }
            ButtonAction.OPEN_SOURCE -> {
                collapse()
                graph.otherApps.openCurrent()
            }
            ButtonAction.PLAY_PAUSE -> graph.media.togglePlayPause()
            ButtonAction.ALLOW_MEDIA_ACCESS -> {
                collapse()
                startActivity(
                    Intent(this, MainActivity::class.java).setAction(MainActivity.ACTION_ALLOW_MEDIA)
                        .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP),
                )
            }
            ButtonAction.PAIR_MAC -> {
                collapse()
                startActivity(
                    Intent(this, MainActivity::class.java)
                        .putExtra(MainActivity.EXTRA_OPEN_PAIRING, true)
                        .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP),
                )
            }
        }
    }

    /** A drag or TalkBack step on the media slider: [fraction] of the track. */
    private fun onSeek(fraction: Float) {
        val media = graph.media
        val duration = media.state.value?.takeIf { it.seekable }?.durationMs ?: return
        media.seekTo((fraction.coerceIn(0f, 1f) * duration).toLong())
        scope?.launch { tick() }
    }

    /**
     * Android requires a foreground notification while the overlay service runs. Use a quiet
     * IMPORTANCE_MIN companion notice instead of an always-on prayer card.
     */
    private fun startInForeground() {
        LiveUpdate.ensureIslandChannel(this)
        getSystemService(NotificationManager::class.java).deleteNotificationChannel(OLD_CHANNEL)
        val notification = LiveUpdate.fallback(this)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
            startForeground(LiveUpdate.ISLAND_NOTIFICATION_ID, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE)
        } else {
            startForeground(LiveUpdate.ISLAND_NOTIFICATION_ID, notification)
        }
    }

    companion object {
        const val ACTION_EXPAND = "app.ufuq.android.action.EXPAND_ISLAND"
        private const val OLD_CHANNEL = "island"
        private const val EXPANDED_SECONDS = 10
        private val QUIET_START: Duration = Duration.ofSeconds(20)

        /** Starts the island when [wanted] and the permission is granted, stops it otherwise. Safe to call often. */
        fun sync(context: Context, wanted: Boolean) {
            val intent = Intent(context, IslandService::class.java)
            if (wanted && Settings.canDrawOverlays(context)) {
                runCatching { ContextCompat.startForegroundService(context, intent) }
            } else {
                context.stopService(intent)
            }
        }

        /** Starts the island with the expanded card open (the Quick Settings tile). */
        fun expand(context: Context): Boolean {
            if (!Settings.canDrawOverlays(context)) return false
            return runCatching {
                ContextCompat.startForegroundService(context, Intent(context, IslandService::class.java).setAction(ACTION_EXPAND))
            }.isSuccess
        }
    }
}
