package app.ufuq.desktop

import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.graphics.painter.BitmapPainter
import androidx.compose.ui.graphics.toComposeImageBitmap
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.type
import androidx.compose.ui.unit.DpSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.ApplicationScope
import androidx.compose.ui.window.Tray
import androidx.compose.ui.window.Window
import androidx.compose.ui.window.WindowPosition
import androidx.compose.ui.window.application
import androidx.compose.ui.window.isTraySupported
import androidx.compose.ui.window.rememberWindowState
import app.ufuq.desktop.island.EnglishIslandStrings
import app.ufuq.desktop.island.IslandContent
import app.ufuq.desktop.island.LocalReduceMotion
import app.ufuq.desktop.platform.GlobalHotkey
import app.ufuq.desktop.platform.LaunchAtLogin
import app.ufuq.desktop.platform.Windows
import app.ufuq.desktop.settings.DesktopSettings
import app.ufuq.desktop.settings.SettingsScreen
import app.ufuq.desktop.settings.SettingsStore
import app.ufuq.desktop.update.BuildInfo
import app.ufuq.desktop.update.JdkUpdateHttp
import app.ufuq.desktop.update.UpdateManager
import app.ufuq.desktop.update.UpdateScreen
import app.ufuq.desktop.update.UpdateState
import app.ufuq.desktop.update.autoCheckDue
import app.ufuq.desktop.update.launchMsiexec
import app.ufuq.desktop.usage.UsageRepository
import com.sun.jna.Pointer
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.awt.Color
import java.awt.GraphicsEnvironment
import java.awt.MouseInfo
import java.awt.RenderingHints
import java.awt.Toolkit
import java.awt.event.WindowEvent
import java.awt.event.WindowFocusListener
import java.awt.image.BufferedImage
import java.io.File

/** Remembers the window that had focus before the island opened, so Esc can give it back. */
private class ForegroundKeeper {
    private var previous: Pointer? = null
    fun remember() { previous = Windows.foregroundWindow() }
    fun restore() { Windows.restoreForeground(previous); previous = null }
}

/** The primary screen's area in dp; a fixed 1080p when there is no display (headless). */
private fun primaryScreen(): ScreenRect = try {
    val config = GraphicsEnvironment.getLocalGraphicsEnvironment().defaultScreenDevice.defaultConfiguration
    val b = config.bounds
    ScreenRect(b.x, b.y, b.width, b.height, Toolkit.getDefaultToolkit().getScreenInsets(config).top)
} catch (e: Exception) {
    ScreenRect(0, 0, 1920, 1080)
}

private fun trayImage(): BufferedImage {
    val img = BufferedImage(32, 32, BufferedImage.TYPE_INT_ARGB)
    val g = img.createGraphics()
    g.setRenderingHint(RenderingHints.KEY_ANTIALIASING, RenderingHints.VALUE_ANTIALIAS_ON)
    g.color = Color.BLACK
    g.fillRoundRect(0, 8, 32, 16, 12, 12)
    g.color = Color(0xA8, 0xD8, 0xB9)
    g.fillRoundRect(5, 13, 12, 6, 6, 6)
    g.dispose()
    return img
}

@Composable
private fun ApplicationScope.IslandWindow(controller: IslandController, reduceMotion: Boolean, hoverToOpen: Boolean) {
    val ui by controller.state.collectAsState()
    val kind = ui.mode.kind
    val rows = ui.pages.size
    val placement = remember(kind, rows) { WindowGeometry.place(primaryScreen(), kind, rows) }
    val windowState = rememberWindowState(
        position = WindowPosition(placement.x.dp, placement.y.dp),
        size = DpSize(placement.width.dp, placement.height.dp),
    )
    LaunchedEffect(placement) {
        windowState.position = WindowPosition(placement.x.dp, placement.y.dp)
        windowState.size = DpSize(placement.width.dp, placement.height.dp)
    }
    val expanded = kind == NotchState.Kind.EXPANDED
    val scope = rememberCoroutineScope()
    var hoverOpenJob by remember { mutableStateOf<Job?>(null) }
    var hoverCloseJob by remember { mutableStateOf<Job?>(null) }

    LaunchedEffect(ui.mode) {
        if (ui.mode != NotchState.Collapsed) {
            hoverOpenJob?.cancel()
            hoverOpenJob = null
        }
        if (ui.mode != NotchState.Expanded) {
            hoverCloseJob?.cancel()
            hoverCloseJob = null
        }
    }

    Window(
        onCloseRequest = ::exitApplication,
        state = windowState,
        title = "Ufuq",
        undecorated = true,
        transparent = true,
        resizable = false,
        alwaysOnTop = true,
        // Only the expanded island takes focus; the pill and peeks never steal it from the app you are using.
        focusable = expanded,
    ) {
        fun isCursorInsideWindow(margin: Int = 4): Boolean {
            val pt = runCatching { MouseInfo.getPointerInfo()?.location }.getOrNull() ?: return false
            val loc = runCatching { window.locationOnScreen }.getOrNull() ?: return false
            val w = window.width
            val h = window.height
            if (w <= 0 || h <= 0) return false
            // Top edge uses 0 margin so hovering away/up above the notch collapses immediately.
            return pt.x in (loc.x - margin)..(loc.x + w + margin) &&
                pt.y in loc.y..(loc.y + h + margin)
        }

        DisposableEffect(window) {
            val focusListener = object : WindowFocusListener {
                override fun windowGainedFocus(e: WindowEvent?) = Unit
                override fun windowLostFocus(e: WindowEvent?) {
                    controller.clickedOutside()
                }
            }
            window.addWindowFocusListener(focusListener)
            onDispose { window.removeWindowFocusListener(focusListener) }
        }
        LaunchedEffect(window) {
            delay(300)
            Windows.hideFromTaskbar(window)
        }
        LaunchedEffect(expanded, ui.expandOrigin) {
            if (expanded && ui.expandOrigin != ExpandOrigin.HOVER) {
                window.toFront()
                Windows.bringToForeground(window)
                window.requestFocus()
            }
        }
        // Fallback guard for Windows layered windows that drop WM_MOUSELEAVE on fast upward flicks or resize.
        LaunchedEffect(ui.mode, ui.expandOrigin) {
            if (ui.mode == NotchState.Expanded && ui.expandOrigin == ExpandOrigin.HOVER) {
                var outsideTicks = 0
                while (true) {
                    delay(120)
                    val hasPointer = runCatching { MouseInfo.getPointerInfo() != null }.getOrDefault(false)
                    if (hasPointer && !isCursorInsideWindow()) {
                        outsideTicks++
                        if (outsideTicks >= 2) {
                            controller.hoverExited()
                            break
                        }
                    } else {
                        outsideTicks = 0
                    }
                }
            }
        }
        CompositionLocalProvider(LocalReduceMotion provides reduceMotion) {
            IslandContent(
                mode = ui.mode,
                pill = ui.pill,
                pages = ui.pages,
                strings = EnglishIslandStrings,
                onPillClick = controller::pillClicked,
                onAction = controller::onAction,
                onClose = controller::escape,
                onPeekDismiss = controller::peekDismiss,
                onPeekHold = controller::peekHold,
                onHoverChanged = { inside ->
                    if (inside) {
                        hoverCloseJob?.cancel()
                        hoverCloseJob = null
                        if (hoverToOpen && ui.mode == NotchState.Collapsed && hoverOpenJob?.isActive != true) {
                            hoverOpenJob = scope.launch {
                                delay(200)
                                controller.hoverEntered()
                            }
                        }
                    } else {
                        hoverOpenJob?.cancel()
                        hoverOpenJob = null
                        if (ui.mode == NotchState.Expanded && ui.expandOrigin == ExpandOrigin.HOVER) {
                            hoverCloseJob?.cancel()
                            hoverCloseJob = scope.launch {
                                delay(180)
                                if (!isCursorInsideWindow()) {
                                    controller.hoverExited()
                                }
                            }
                        }
                    }
                },
            )
        }
    }
}

fun main() = application {
    val store = remember { SettingsStore.default() }
    var settings by remember { mutableStateOf(store.load()) }
    var settingsOpen by remember { mutableStateOf(false) }
    val usage = remember { UsageRepository() }
    val foreground = remember { ForegroundKeeper() }
    val controller = remember {
        IslandController(
            initial = settings,
            loadUsage = { s: DesktopSettings, now -> withContext(Dispatchers.IO) { usage.load(s, now) } },
            beforeOpen = foreground::remember,
            afterClose = foreground::restore,
            onOpenSettings = { settingsOpen = true },
        )
    }
    val systemReduce = remember { !Windows.animationsEnabled() }
    val reduceMotion = settings.reduceMotion ?: systemReduce

    fun change(new: DesktopSettings) {
        val loginChanged = new.launchAtLogin != settings.launchAtLogin
        settings = new
        store.save(new)
        controller.updateSettings(new)
        if (loginChanged) Thread { LaunchAtLogin.set(new.launchAtLogin) }.apply { isDaemon = true }.start()
    }

    val build = remember { BuildInfo.current }
    val updater = remember {
        UpdateManager(
            currentVersion = build.version,
            publicKeyBase64 = build.updatePublicKey,
            http = JdkUpdateHttp(),
            tempDir = File(System.getProperty("java.io.tmpdir") ?: "."),
            launchInstaller = { f -> Windows.isWindows && launchMsiexec(f) },
            exitApp = ::exitApplication,
        )
    }
    var updateOpen by remember { mutableStateOf(false) }
    val updateState by updater.state.collectAsState()

    // Checks GitHub off the UI thread and remembers when. A manual check always opens the window;
    // the daily one opens it only when something new is found.
    suspend fun checkForUpdates(manual: Boolean) {
        if (manual) updateOpen = true
        if (!updater.enabled) return
        withContext(Dispatchers.IO) { updater.check(settings.betaUpdates) }
        settings = settings.copy(lastUpdateCheck = System.currentTimeMillis()).also(store::save)
        if (updater.state.value is UpdateState.Available) updateOpen = true
    }
    val scope = rememberCoroutineScope()

    LaunchedEffect(Unit) { controller.run() }
    LaunchedEffect(settings.autoCheckUpdates) {
        while (settings.autoCheckUpdates && updater.enabled) {
            if (autoCheckDue(settings.autoCheckUpdates, updater.enabled, settings.lastUpdateCheck, System.currentTimeMillis())) checkForUpdates(manual = false)
            delay(60 * 60 * 1000L)
        }
    }
    DisposableEffect(Unit) {
        val hotkey = GlobalHotkey { controller.toggleWithHotkey() }
        hotkey.start()
        onDispose { hotkey.close() }
    }

    IslandWindow(controller, reduceMotion, settings.hoverToOpen)

    if (isTraySupported) {
        val icon = remember { BitmapPainter(trayImage().toComposeImageBitmap()) }
        Tray(icon = icon, tooltip = "Ufuq", onAction = controller::pillClicked) {
            Item("Open (Win+Alt+Space)", onClick = controller::pillClicked)
            Item("Settings", onClick = { settingsOpen = true })
            Item("Check for updates…", onClick = { scope.launch { checkForUpdates(manual = true) } })
            CheckboxItem("Launch at login", checked = settings.launchAtLogin, onCheckedChange = { change(settings.copy(launchAtLogin = it)) })
            Separator()
            Item("Quit", onClick = ::exitApplication)
        }
    }

    if (settingsOpen) {
        Window(
            onCloseRequest = { settingsOpen = false },
            title = "Ufuq settings",
            state = rememberWindowState(size = DpSize(520.dp, 720.dp)),
        ) {
            SettingsScreen(settings, ::change, launchAtLoginSupported = LaunchAtLogin.isSupported(), effectiveReduceMotion = reduceMotion, updatesEnabled = updater.enabled, onCheckForUpdates = { scope.launch { checkForUpdates(manual = true) } })
        }
    }

    if (updateOpen) {
        Window(
            onCloseRequest = { updateOpen = false; updater.dismiss() },
            title = "Ufuq updates",
            state = rememberWindowState(size = DpSize(460.dp, 380.dp)),
            // Esc closes the window unless it is mid-download.
            onPreviewKeyEvent = { e ->
                val busy = updateState is UpdateState.Downloading || updateState is UpdateState.Verifying
                if (e.type == KeyEventType.KeyDown && e.key == Key.Escape && !busy) { updateOpen = false; updater.dismiss(); true } else false
            },
        ) {
            UpdateScreen(
                state = updateState,
                currentVersion = build.version,
                onCheck = { scope.launch { checkForUpdates(manual = true) } },
                onDownload = { scope.launch(Dispatchers.IO) { updater.download() } },
                onRestart = { scope.launch(Dispatchers.IO) { updater.install() } },
                onClose = { updateOpen = false; updater.dismiss() },
            )
        }
    }
}
