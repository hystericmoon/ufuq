package app.ufuq.android.ui.companion

import android.Manifest
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.KeyboardArrowRight
import androidx.compose.material.icons.rounded.Apps
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material.icons.rounded.Computer
import androidx.compose.material.icons.rounded.DeleteForever
import androidx.compose.material.icons.rounded.Lock
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material.icons.rounded.NightsStay
import androidx.compose.material.icons.rounded.NotificationsActive
import androidx.compose.material.icons.rounded.PictureInPictureAlt
import androidx.compose.material.icons.rounded.QrCodeScanner
import androidx.compose.material.icons.rounded.SystemUpdate
import androidx.compose.material.icons.rounded.Wallpaper
import app.ufuq.android.sync.SyncState
import app.ufuq.android.ui.components.StatusDot
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import app.ufuq.android.BuildConfig
import app.ufuq.android.R
import app.ufuq.android.settings.AppSettings
import app.ufuq.android.settings.ColorThemeOption
import app.ufuq.android.settings.ThemeMode
import app.ufuq.android.ui.components.UfuqCapsuleButton
import app.ufuq.android.ui.components.UfuqFilterOption
import app.ufuq.android.ui.components.UfuqPillFilterRow
import app.ufuq.android.ui.components.GlassCard
import app.ufuq.android.ui.components.LiquidGlassSwitch
import app.ufuq.android.ui.components.SectionHeader
import app.ufuq.android.ui.components.contrastingContentColor
import app.ufuq.android.ui.theme.LocalUfuqColors
import app.ufuq.android.ui.theme.previewColorsForTheme
import app.ufuq.android.update.UpdateStatus
import app.ufuq.android.update.UpdateUiState
import app.ufuq.core.sync.PairingPayload

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun CompanionSettingsSheet(
    syncState: CompanionSyncUiState,
    pairing: PairingPayload?,
    settings: AppSettings,
    overlayPermissionGranted: Boolean,
    mediaAccessGranted: Boolean,
    updateState: UpdateUiState,
    onOpenPairing: () -> Unit,
    onForgetDesktop: () -> Unit,
    onToggleOverlay: (Boolean) -> Unit,
    onToggleLiveUpdate: (Boolean) -> Unit,
    onOpenOtherApps: () -> Unit,
    onOpenMediaAccess: () -> Unit,
    onOpenUpdates: () -> Unit,
    onSelectTheme: (ThemeMode) -> Unit,
    onSelectColorTheme: (ColorThemeOption) -> Unit,
    onToggleAlerts: (agentAlerts: Boolean, usageAlerts: Boolean) -> Unit,
    onDismiss: () -> Unit,
    onTogglePrayerEnabled: (Boolean) -> Unit = {},
    onOpenAdhan: () -> Unit = {},
    onToggleBackgroundSync: (Boolean) -> Unit = {},
) {
    val scheme = MaterialTheme.colorScheme
    val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)

    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = sheetState,
        containerColor = scheme.surfaceContainerLow,
    ) {
        CompanionSettingsContent(
            syncState = syncState,
            pairing = pairing,
            settings = settings,
            overlayPermissionGranted = overlayPermissionGranted,
            mediaAccessGranted = mediaAccessGranted,
            updateState = updateState,
            onOpenPairing = { onDismiss(); onOpenPairing() },
            onForgetDesktop = onForgetDesktop,
            onToggleOverlay = onToggleOverlay,
            onToggleLiveUpdate = onToggleLiveUpdate,
            onTogglePrayerEnabled = onTogglePrayerEnabled,
            onOpenAdhan = { onDismiss(); onOpenAdhan() },
            onOpenOtherApps = { onDismiss(); onOpenOtherApps() },
            onOpenMediaAccess = { onDismiss(); onOpenMediaAccess() },
            onOpenUpdates = { onDismiss(); onOpenUpdates() },
            onSelectTheme = onSelectTheme,
            onSelectColorTheme = onSelectColorTheme,
            onToggleAlerts = onToggleAlerts,
            onToggleBackgroundSync = onToggleBackgroundSync,
            modifier = Modifier
                .fillMaxWidth()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .navigationBarsPadding(),
            showHeader = true,
        )
    }
}

@Composable
fun CompanionSettingsContent(
    syncState: CompanionSyncUiState,
    pairing: PairingPayload?,
    settings: AppSettings,
    overlayPermissionGranted: Boolean,
    mediaAccessGranted: Boolean,
    updateState: UpdateUiState,
    onOpenPairing: () -> Unit,
    onForgetDesktop: () -> Unit,
    onToggleOverlay: (Boolean) -> Unit,
    onToggleLiveUpdate: (Boolean) -> Unit,
    onOpenOtherApps: () -> Unit,
    onOpenMediaAccess: () -> Unit,
    onOpenUpdates: () -> Unit,
    onSelectTheme: (ThemeMode) -> Unit,
    onSelectColorTheme: (ColorThemeOption) -> Unit,
    onToggleAlerts: (agentAlerts: Boolean, usageAlerts: Boolean) -> Unit,
    modifier: Modifier = Modifier,
    onTogglePrayerEnabled: (Boolean) -> Unit = {},
    onOpenAdhan: () -> Unit = {},
    onToggleBackgroundSync: (Boolean) -> Unit = {},
    savedHosts: List<PairingPayload> = listOfNotNull(pairing),
    hostStates: Map<String, SyncState> = emptyMap(),
    onSelectHost: (String) -> Unit = {},
    onForgetHost: (String) -> Unit = { onForgetDesktop() },
    showHeader: Boolean = false,
) {
    val ufuq = LocalUfuqColors.current
    val scheme = MaterialTheme.colorScheme
    val onDismiss: () -> Unit = {}

    val notifPermissionLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.RequestPermission(),
    ) { _ -> }

    val themeOptions = remember {
        ThemeMode.entries.map { mode ->
            UfuqFilterOption(mode, mode.label, "theme_chip_${mode.name.lowercase()}")
        }
    }

    Column(
        modifier = modifier,
        verticalArrangement = Arrangement.spacedBy(16.dp),
    ) {
        if (showHeader) {
            Text(
                text = "Settings",
                style = MaterialTheme.typography.headlineSmall,
                color = scheme.onSurface,
            )
        }

            // 1. Island & Live Features (preserves Ufuq's overlay, Live Update, Other Apps & Media access)
            SectionHeader(title = "Island & Live Features")
            GlassCard {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(12.dp))
                        .toggleable(
                            value = settings.overlayEnabled,
                            role = Role.Switch,
                            onValueChange = { enabled ->
                                if (enabled && Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                                    notifPermissionLauncher.launch(Manifest.permission.POST_NOTIFICATIONS)
                                }
                                onToggleOverlay(enabled)
                            },
                        )
                        .padding(horizontal = 4.dp, vertical = 10.dp)
                        .testTag("toggle_island_overlay"),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Row(
                        modifier = Modifier.weight(1f).padding(end = 12.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        Icon(Icons.Rounded.PictureInPictureAlt, contentDescription = null, tint = scheme.primary)
                        Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                            Text(stringResource(R.string.settings_overlay), style = MaterialTheme.typography.titleSmall)
                            Text(
                                text = if (overlayPermissionGranted) {
                                    stringResource(R.string.settings_overlay_hint)
                                } else {
                                    stringResource(R.string.settings_overlay_hint_needs_permission)
                                },
                                style = MaterialTheme.typography.bodySmall,
                                color = scheme.onSurfaceVariant,
                            )
                        }
                    }
                    LiquidGlassSwitch(checked = settings.overlayEnabled, onCheckedChange = null)
                }

                Spacer(Modifier.height(8.dp))
                HorizontalDivider(color = scheme.outlineVariant.copy(alpha = 0.5f))
                Spacer(Modifier.height(10.dp))

                Surface(
                    onClick = {
                        onDismiss()
                        onOpenMediaAccess()
                    },
                    shape = RoundedCornerShape(12.dp),
                    color = scheme.surfaceContainerHigh,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 12.dp, vertical = 10.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        Icon(Icons.Rounded.MusicNote, contentDescription = null, tint = scheme.primary)
                        Column(modifier = Modifier.weight(1f)) {
                            Text(stringResource(R.string.settings_media), style = MaterialTheme.typography.titleSmall)
                            Text(
                                text = if (mediaAccessGranted) stringResource(R.string.settings_media_on) else stringResource(R.string.settings_media_off),
                                style = MaterialTheme.typography.bodySmall,
                                color = scheme.onSurfaceVariant,
                            )
                        }
                        Icon(Icons.AutoMirrored.Rounded.KeyboardArrowRight, contentDescription = null, tint = scheme.onSurfaceVariant)
                    }
                }

                Spacer(Modifier.height(8.dp))

                Surface(
                    onClick = {
                        onDismiss()
                        onOpenOtherApps()
                    },
                    shape = RoundedCornerShape(12.dp),
                    color = scheme.surfaceContainerHigh,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 12.dp, vertical = 10.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        Icon(Icons.Rounded.Apps, contentDescription = null, tint = scheme.secondary)
                        Column(modifier = Modifier.weight(1f)) {
                            Text(stringResource(R.string.other_title_short), style = MaterialTheme.typography.titleSmall)
                            Text(
                                text = if (settings.otherAppsEnabled) {
                                    "On · ${settings.otherAppsAllowed.size} allowed apps"
                                } else {
                                    "Show rides & deliveries in the island"
                                },
                                style = MaterialTheme.typography.bodySmall,
                                color = scheme.onSurfaceVariant,
                            )
                        }
                        Icon(Icons.AutoMirrored.Rounded.KeyboardArrowRight, contentDescription = null, tint = scheme.onSurfaceVariant)
                    }
                }
            }

            // 1.5 Optional Prayer Times (links to Adhan)
            SectionHeader(title = "Optional Modules")
            GlassCard {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(12.dp))
                        .toggleable(
                            value = settings.prayerEnabled,
                            role = Role.Switch,
                            onValueChange = onTogglePrayerEnabled,
                        )
                        .padding(horizontal = 4.dp, vertical = 10.dp)
                        .testTag("toggle_prayer_enabled"),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Row(
                        modifier = Modifier.weight(1f).padding(end = 12.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        Icon(Icons.Rounded.NightsStay, contentDescription = null, tint = scheme.primary)
                        Column {
                            Text("Prayer Times", style = MaterialTheme.typography.titleSmall)
                            Text(
                                text = if (settings.prayerEnabled) {
                                    "Shown on Home · taps open Adhan"
                                } else {
                                    "Off by default · optional for Muslim users"
                                },
                                style = MaterialTheme.typography.bodySmall,
                                color = scheme.onSurfaceVariant,
                            )
                        }
                    }
                    LiquidGlassSwitch(checked = settings.prayerEnabled, onCheckedChange = null)
                }

                if (settings.prayerEnabled) {
                    Spacer(Modifier.height(8.dp))
                    HorizontalDivider(color = scheme.outlineVariant.copy(alpha = 0.5f))
                    Spacer(Modifier.height(8.dp))

                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clip(RoundedCornerShape(12.dp))
                            .toggleable(
                                value = settings.liveUpdateEnabled,
                                role = Role.Switch,
                                onValueChange = { enabled ->
                                    if (enabled && Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                                        notifPermissionLauncher.launch(Manifest.permission.POST_NOTIFICATIONS)
                                    }
                                    onToggleLiveUpdate(enabled)
                                },
                            )
                            .padding(horizontal = 4.dp, vertical = 10.dp)
                            .testTag("toggle_live_update"),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Row(
                            modifier = Modifier.weight(1f).padding(end = 12.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(10.dp),
                        ) {
                            Icon(Icons.Rounded.NotificationsActive, contentDescription = null, tint = scheme.primary)
                            Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                                Text(stringResource(R.string.settings_live_update), style = MaterialTheme.typography.titleSmall)
                                Text(
                                    text = stringResource(R.string.settings_live_update_hint),
                                    style = MaterialTheme.typography.bodySmall,
                                    color = scheme.onSurfaceVariant,
                                )
                            }
                        }
                        LiquidGlassSwitch(checked = settings.liveUpdateEnabled, onCheckedChange = null)
                    }

                    Spacer(Modifier.height(8.dp))
                    Surface(
                        onClick = onOpenAdhan,
                        shape = RoundedCornerShape(12.dp),
                        color = scheme.surfaceContainerHigh,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 12.dp, vertical = 10.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(10.dp),
                        ) {
                            Icon(Icons.Rounded.NightsStay, contentDescription = null, tint = scheme.secondary)
                            Column(modifier = Modifier.weight(1f)) {
                                Text("Adhan — Prayer Companion", style = MaterialTheme.typography.titleSmall)
                                Text(
                                    text = "Open Adhan or install it for full prayer settings & alerts",
                                    style = MaterialTheme.typography.bodySmall,
                                    color = scheme.onSurfaceVariant,
                                )
                            }
                            Icon(Icons.AutoMirrored.Rounded.KeyboardArrowRight, contentDescription = null, tint = scheme.onSurfaceVariant)
                        }
                    }
                }
            }

            // 2. Material 3 Color Theme & Appearance
            SectionHeader(title = "Color Theme & Appearance")
            GlassCard {
                Text(
                    text = "APPEARANCE",
                    style = MaterialTheme.typography.labelSmall,
                    color = scheme.onSurfaceVariant,
                )
                Spacer(Modifier.height(6.dp))
                UfuqPillFilterRow(
                    options = themeOptions,
                    selected = settings.themeMode,
                    onSelect = onSelectTheme,
                    activeColor = scheme.primary,
                )

                Spacer(Modifier.height(14.dp))
                HorizontalDivider(color = scheme.outlineVariant.copy(alpha = 0.5f))
                Spacer(Modifier.height(12.dp))

                Text(
                    text = "COLOR PALETTE (MATERIAL 3)",
                    style = MaterialTheme.typography.labelSmall,
                    color = scheme.onSurfaceVariant,
                )
                Spacer(Modifier.height(10.dp))
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .horizontalScroll(rememberScrollState()),
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    ColorThemeOption.entries.forEach { option ->
                        ColorThemeSwatchCard(
                            option = option,
                            selected = settings.colorTheme == option,
                            isDark = ufuq.isDark,
                            onClick = { onSelectColorTheme(option) },
                        )
                    }
                }
            }

            // 3. App Updates (wires into Ufuq's real APK sideload UpdateScreen)
            SectionHeader(title = "App Updates")
            GlassCard(
                accentGlow = if (updateState.availableVersionOrNull != null) scheme.primary else null,
                onClick = {
                    onDismiss()
                    onOpenUpdates()
                },
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    Box(
                        modifier = Modifier
                            .size(40.dp)
                            .clip(CircleShape)
                            .background(scheme.primaryContainer),
                        contentAlignment = Alignment.Center,
                    ) {
                        Icon(
                            imageVector = Icons.Rounded.SystemUpdate,
                            contentDescription = null,
                            tint = scheme.onPrimaryContainer,
                            modifier = Modifier.size(20.dp),
                        )
                    }
                    Column(modifier = Modifier.weight(1f)) {
                        Text(
                            text = "Ufuq v${BuildConfig.VERSION_NAME}",
                            style = MaterialTheme.typography.titleSmall,
                            color = scheme.onSurface,
                        )
                        val statusLine = when (val st = updateState.status) {
                            UpdateStatus.Idle -> "Check GitHub Releases & install updates"
                            UpdateStatus.Checking -> "Checking…"
                            UpdateStatus.UpToDate -> "Ufuq is up to date"
                            is UpdateStatus.Available -> "Version ${st.update.version} available"
                            is UpdateStatus.Downloading -> "Downloading… ${(st.progress * 100).toInt().coerceAtLeast(0)}%"
                            is UpdateStatus.Ready -> "Version ${st.update.version} ready to install"
                            is UpdateStatus.Failed -> "Update check failed — tap to retry"
                        }
                        Text(
                            text = statusLine,
                            style = MaterialTheme.typography.bodySmall,
                            color = if (updateState.availableVersionOrNull != null) scheme.primary else scheme.onSurfaceVariant,
                        )
                    }
                    Icon(Icons.AutoMirrored.Rounded.KeyboardArrowRight, contentDescription = null, tint = scheme.onSurfaceVariant)
                }
            }

            // 4. Paired Desktops Section
            SectionHeader(title = if (savedHosts.size > 1) "Paired Computers" else "Paired Ufuq Desktop")
            GlassCard(accentGlow = if (syncState is CompanionSyncUiState.Live) scheme.primary else null) {
                if (savedHosts.isEmpty()) {
                    Text("No desktop paired yet", style = MaterialTheme.typography.titleMedium)
                    Spacer(Modifier.height(4.dp))
                    Text(
                        text = "Scan the QR code in Ufuq on your Mac or Windows desktop to start encrypted Sync v1.",
                        style = MaterialTheme.typography.bodySmall,
                        color = scheme.onSurfaceVariant,
                    )
                    Spacer(Modifier.height(14.dp))
                    UfuqCapsuleButton(
                        label = stringResource(R.string.action_pair_desktop),
                        icon = Icons.Rounded.QrCodeScanner,
                        primary = true,
                        onClick = {
                            onDismiss()
                            onOpenPairing()
                        },
                        modifier = Modifier
                            .fillMaxWidth()
                            .testTag("settings_pair_button"),
                    )
                } else {
                    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                        savedHosts.forEach { host ->
                            val isActive = pairing?.deviceId == host.deviceId
                            val hState = hostStates[host.deviceId]
                            val dotColor = when (hState) {
                                is SyncState.Live -> scheme.tertiary
                                SyncState.PairAgain -> scheme.error
                                else -> ufuq.warning
                            }
                            val statusLabel = when (hState) {
                                is SyncState.Live -> "Live"
                                SyncState.PairAgain -> "Pair again"
                                is SyncState.Unreachable, is SyncState.Problem -> "Offline"
                                else -> "Connecting…"
                            }
                            Surface(
                                onClick = { onSelectHost(host.deviceId) },
                                shape = RoundedCornerShape(14.dp),
                                color = if (isActive) scheme.primaryContainer.copy(alpha = 0.35f) else ufuq.glassControl,
                                border = BorderStroke(
                                    width = if (isActive) 1.2.dp else 0.8.dp,
                                    color = if (isActive) scheme.primary else ufuq.glassBorder,
                                ),
                            ) {
                                Row(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .padding(horizontal = 12.dp, vertical = 10.dp),
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                                ) {
                                    StatusDot(color = dotColor, pulse = false, size = 8.dp)
                                    Column(modifier = Modifier.weight(1f)) {
                                        Row(
                                            verticalAlignment = Alignment.CenterVertically,
                                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                                        ) {
                                            Text(
                                                text = host.name?.takeIf { it.isNotBlank() } ?: host.host,
                                                style = MaterialTheme.typography.titleSmall,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                            )
                                            if (isActive) {
                                                Text(
                                                    text = "Active",
                                                    style = MaterialTheme.typography.labelSmall,
                                                    color = scheme.primary,
                                                )
                                            }
                                        }
                                        Text(
                                            text = "$statusLabel · ${host.host}:${host.port} · ${host.deviceId.take(8)}…",
                                            style = MaterialTheme.typography.labelSmall,
                                            color = scheme.onSurfaceVariant,
                                            maxLines = 1,
                                            overflow = TextOverflow.Ellipsis,
                                        )
                                    }
                                    Surface(
                                        onClick = { onForgetHost(host.deviceId) },
                                        shape = CircleShape,
                                        color = scheme.errorContainer.copy(alpha = 0.55f),
                                        modifier = Modifier.testTag("settings_forget_${host.deviceId}"),
                                    ) {
                                        Icon(
                                            imageVector = Icons.Rounded.DeleteForever,
                                            contentDescription = "Forget ${host.name ?: host.host}",
                                            tint = scheme.error,
                                            modifier = Modifier.padding(6.dp).size(16.dp),
                                        )
                                    }
                                }
                            }
                        }
                    }
                    Spacer(Modifier.height(14.dp))
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        UfuqCapsuleButton(
                            label = "Add Computer",
                            icon = Icons.Rounded.QrCodeScanner,
                            primary = true,
                            onClick = {
                                onDismiss()
                                onOpenPairing()
                            },
                            modifier = Modifier
                                .weight(1f)
                                .testTag("settings_repair_button"),
                        )
                        if (savedHosts.size == 1) {
                            UfuqCapsuleButton(
                                label = "Forget",
                                icon = Icons.Rounded.DeleteForever,
                                primary = false,
                                accentColor = scheme.error,
                                onClick = onForgetDesktop,
                                modifier = Modifier
                                    .weight(1f)
                                    .testTag("settings_forget_button"),
                            )
                        }
                    }
                }
            }

            // 5. Desktop Alerts Section
            SectionHeader(title = "Live Desktop Alerts")
            GlassCard {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(12.dp))
                        .toggleable(
                            value = settings.agentAlertsEnabled,
                            role = Role.Switch,
                            onValueChange = { enabled ->
                                if (enabled && Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                                    notifPermissionLauncher.launch(Manifest.permission.POST_NOTIFICATIONS)
                                }
                                onToggleAlerts(enabled, settings.usageAlertsEnabled)
                            },
                        )
                        .padding(horizontal = 4.dp, vertical = 8.dp)
                        .testTag("toggle_agent_alerts"),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Column(modifier = Modifier.weight(1f).padding(end = 12.dp)) {
                        Text("Coding Agent Alerts", style = MaterialTheme.typography.titleSmall)
                        Text(
                            text = "Notify when Claude Code or Codex waits for input",
                            style = MaterialTheme.typography.bodySmall,
                            color = scheme.onSurfaceVariant,
                        )
                    }
                    LiquidGlassSwitch(checked = settings.agentAlertsEnabled, onCheckedChange = null)
                }
                Spacer(Modifier.height(10.dp))
                HorizontalDivider(color = scheme.outlineVariant.copy(alpha = 0.5f))
                Spacer(Modifier.height(10.dp))
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(12.dp))
                        .toggleable(
                            value = settings.usageAlertsEnabled,
                            role = Role.Switch,
                            onValueChange = { enabled ->
                                if (enabled && Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                                    notifPermissionLauncher.launch(Manifest.permission.POST_NOTIFICATIONS)
                                }
                                onToggleAlerts(settings.agentAlertsEnabled, enabled)
                            },
                        )
                        .padding(horizontal = 4.dp, vertical = 8.dp)
                        .testTag("toggle_usage_alerts"),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Column(modifier = Modifier.weight(1f).padding(end = 12.dp)) {
                        Text("AI Quota Threshold Peeks", style = MaterialTheme.typography.titleSmall)
                        Text(
                            text = "Notify on 80% / 95% session limits from /v1/events",
                            style = MaterialTheme.typography.bodySmall,
                            color = scheme.onSurfaceVariant,
                        )
                    }
                    LiquidGlassSwitch(checked = settings.usageAlertsEnabled, onCheckedChange = null)
                }
                Spacer(Modifier.height(10.dp))
                HorizontalDivider(color = scheme.outlineVariant.copy(alpha = 0.5f))
                Spacer(Modifier.height(10.dp))
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(12.dp))
                        .toggleable(
                            value = settings.backgroundSyncEnabled,
                            role = Role.Switch,
                            onValueChange = { enabled ->
                                if (enabled && Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                                    notifPermissionLauncher.launch(Manifest.permission.POST_NOTIFICATIONS)
                                }
                                onToggleBackgroundSync(enabled)
                            },
                        )
                        .padding(horizontal = 4.dp, vertical = 8.dp)
                        .testTag("toggle_background_sync"),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Column(modifier = Modifier.weight(1f).padding(end = 12.dp)) {
                        Text("Background Desktop Sync", style = MaterialTheme.typography.titleSmall)
                        Text(
                            text = "Keep alerts & File Beam active when the app and Island are closed",
                            style = MaterialTheme.typography.bodySmall,
                            color = scheme.onSurfaceVariant,
                        )
                    }
                    LiquidGlassSwitch(checked = settings.backgroundSyncEnabled, onCheckedChange = null)
                }
            }

            Surface(
                shape = RoundedCornerShape(16.dp),
                color = ufuq.glassControl,
                border = BorderStroke(0.8.dp, ufuq.glassBorder),
                modifier = Modifier.fillMaxWidth(),
            ) {
                Row(
                    modifier = Modifier.padding(12.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    Icon(
                        imageVector = Icons.Rounded.NotificationsActive,
                        contentDescription = null,
                        tint = scheme.primary,
                        modifier = Modifier.size(18.dp),
                    )
                    Text(
                        text = "Ufuq Desktop Sync v1 (_ufuq._tcp, AES-256-GCM, /v1/snapshot, /v1/events).",
                        style = MaterialTheme.typography.labelSmall,
                        color = scheme.onSurfaceVariant,
                    )
                }
            }

            Spacer(Modifier.height(16.dp))
        }
}

@Composable
private fun ColorThemeSwatchCard(
    option: ColorThemeOption,
    selected: Boolean,
    isDark: Boolean,
    onClick: () -> Unit,
) {
    val scheme = MaterialTheme.colorScheme
    val (swatchPrimary, swatchContainer) = previewColorsForTheme(option, isDark)
    val checkTint = contrastingContentColor(swatchPrimary)

    Surface(
        onClick = onClick,
        shape = RoundedCornerShape(18.dp),
        color = if (selected) scheme.secondaryContainer else scheme.surfaceContainerHigh,
        border = if (selected) BorderStroke(1.5.dp, scheme.primary) else BorderStroke(1.dp, scheme.outlineVariant),
        modifier = Modifier
            .width(92.dp)
            .testTag("color_theme_${option.name.lowercase()}"),
    ) {
        Column(
            modifier = Modifier.padding(horizontal = 8.dp, vertical = 10.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Box(
                modifier = Modifier
                    .size(40.dp)
                    .clip(CircleShape)
                    .background(if (option == ColorThemeOption.DYNAMIC) scheme.primaryContainer else swatchContainer),
                contentAlignment = Alignment.Center,
            ) {
                if (option == ColorThemeOption.DYNAMIC) {
                    Icon(
                        imageVector = if (selected) Icons.Rounded.Check else Icons.Rounded.Wallpaper,
                        contentDescription = null,
                        tint = scheme.onPrimaryContainer,
                        modifier = Modifier.size(20.dp),
                    )
                } else {
                    Box(
                        modifier = Modifier
                            .size(26.dp)
                            .clip(CircleShape)
                            .background(swatchPrimary),
                        contentAlignment = Alignment.Center,
                    ) {
                        if (selected) {
                            Icon(
                                imageVector = Icons.Rounded.Check,
                                contentDescription = null,
                                tint = checkTint,
                                modifier = Modifier.size(16.dp),
                            )
                        }
                    }
                }
            }
            Text(
                text = option.label,
                style = MaterialTheme.typography.labelSmall,
                color = if (selected) scheme.onSecondaryContainer else scheme.onSurface,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
    }
}
