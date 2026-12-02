package app.ufuq.android.ui.companion

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.KeyboardArrowRight
import androidx.compose.material.icons.rounded.AllInbox
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.Computer
import androidx.compose.material.icons.rounded.ContentPaste
import androidx.compose.material.icons.rounded.Description
import androidx.compose.material.icons.rounded.DoNotDisturbOn
import androidx.compose.material.icons.rounded.EditNote
import androidx.compose.material.icons.rounded.FileUpload
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material.icons.rounded.NightsStay
import androidx.compose.material.icons.rounded.QrCodeScanner
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.SystemUpdate
import androidx.compose.material.icons.rounded.Timer
import androidx.compose.material.icons.rounded.WarningAmber
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilledTonalIconButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import app.ufuq.android.R
import app.ufuq.android.data.ClipboardEntity
import app.ufuq.android.data.ShelfItemEntity
import app.ufuq.android.system.DeviceTelemetry
import app.ufuq.android.ui.components.CelestialHorizonArc
import app.ufuq.android.ui.components.GlassCard
import app.ufuq.android.ui.components.RollingText
import app.ufuq.android.ui.components.SectionHeader
import app.ufuq.android.ui.components.StatusDot
import app.ufuq.android.ui.components.UsageArcRing
import app.ufuq.android.ui.components.contrastingContentColor
import app.ufuq.android.ui.components.formatRelativeTime
import app.ufuq.android.ui.components.formatResetCountdown
import app.ufuq.android.ui.components.providerColor
import app.ufuq.android.ui.theme.LocalUfuqColors
import app.ufuq.android.update.UpdateUiState
import app.ufuq.core.UsageProvider
import app.ufuq.core.sync.SyncAgent
import app.ufuq.core.sync.SyncAgentState
import app.ufuq.core.sync.SyncReading

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun HubScreen(
    syncState: CompanionSyncUiState,
    prayerState: CompanionPrayerState?,
    shelfItems: List<ShelfItemEntity>,
    clipboardItems: List<ClipboardEntity>,
    focusTimer: FocusTimerState,
    telemetry: DeviceTelemetry,
    updateState: UpdateUiState,
    onOpenPairing: () -> Unit,
    onRefreshSync: () -> Unit,
    onNavigateTab: (CompanionTab) -> Unit,
    onNavigateTrayPane: (Int) -> Unit,
    onNavigatePulsePane: (Int) -> Unit,
    onCaptureClipboard: () -> Unit,
    onToggleFocusTimer: () -> Unit,
    onToggleDnd: () -> Unit,
    onOpenUpdates: () -> Unit,
    onDismissUpdate: () -> Unit,
    modifier: Modifier = Modifier,
    isMacRemote: Boolean = false,
    effectiveDndActive: Boolean = telemetry.isDndEnabled,
    effectiveDndReady: Boolean = telemetry.hasDndPermission,
    onOpenAdhan: () -> Unit = {},
) {
    val scheme = MaterialTheme.colorScheme
    val snapshot = syncState.snapshotOrNull
    val waitingAgents = remember(snapshot) {
        snapshot?.agents?.count { it.resolvedState == SyncAgentState.WAITING } ?: 0
    }
    val readings = snapshot?.readings.orEmpty()
    val agents = snapshot?.agents.orEmpty()
    val availableVersion = updateState.availableVersionOrNull

    PullToRefreshBox(
        isRefreshing = syncState is CompanionSyncUiState.Connecting,
        onRefresh = {
            if (syncState is CompanionSyncUiState.Unpaired) onOpenPairing() else onRefreshSync()
        },
        modifier = modifier.fillMaxSize(),
    ) {
        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 8.dp, bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(14.dp),
        ) {
            if (prayerState != null) {
                item(key = "horizon_hero") {
                    HorizonHeroCard(
                        prayerState = prayerState,
                        onClick = onOpenAdhan,
                    )
                }
            }

            if (updateState.prompt && availableVersion != null) {
                item(key = "update_available_banner") {
                    UpdateAvailableBanner(
                        version = availableVersion,
                        onUpdate = onOpenUpdates,
                        onDismiss = onDismissUpdate,
                    )
                }
            }

            item(key = "quick_toggles") {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    QuickToggleCard(
                        icon = Icons.Rounded.Timer,
                        title = "Focus",
                        status = if (focusTimer.isRunning) focusTimer.formatted else "25m ready",
                        active = focusTimer.isRunning,
                        activeContainer = scheme.primaryContainer,
                        activeContent = scheme.onPrimaryContainer,
                        idleAccent = scheme.primary,
                        testTag = "hub_focus_droplet",
                        onClick = onToggleFocusTimer,
                        modifier = Modifier.weight(1f),
                    )
                    QuickToggleCard(
                        icon = Icons.Rounded.DoNotDisturbOn,
                        title = if (isMacRemote) "Silence Desktop" else "Silence",
                        status = when {
                            !effectiveDndReady -> if (isMacRemote) "Set Shortcut" else "Grant DND"
                            effectiveDndActive -> "DND On"
                            else -> "Off"
                        },
                        active = effectiveDndActive,
                        activeContainer = scheme.secondaryContainer,
                        activeContent = scheme.onSecondaryContainer,
                        idleAccent = scheme.secondary,
                        testTag = "hub_dnd_droplet",
                        onClick = onToggleDnd,
                        modifier = Modifier.weight(1f),
                    )
                }
            }

            item(key = "quick_actions") {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    ActionSquircleTile(
                        icon = Icons.Rounded.FileUpload,
                        label = "Send",
                        badgeCount = shelfItems.size,
                        iconBg = scheme.primaryContainer,
                        iconTint = scheme.onPrimaryContainer,
                        testTag = "hub_quick_beam",
                        onClick = { onNavigateTrayPane(0) },
                        modifier = Modifier.weight(1f),
                    )
                    ActionSquircleTile(
                        icon = Icons.Rounded.ContentPaste,
                        label = "Clip",
                        badgeCount = clipboardItems.size,
                        iconBg = scheme.secondaryContainer,
                        iconTint = scheme.onSecondaryContainer,
                        testTag = "hub_quick_clip",
                        onClick = onCaptureClipboard,
                        modifier = Modifier.weight(1f),
                    )
                    ActionSquircleTile(
                        icon = Icons.Rounded.EditNote,
                        label = "Note",
                        badgeCount = 0,
                        iconBg = scheme.tertiaryContainer,
                        iconTint = scheme.onTertiaryContainer,
                        testTag = "hub_quick_note",
                        onClick = { onNavigateTrayPane(2) },
                        modifier = Modifier.weight(1f),
                    )
                    ActionSquircleTile(
                        icon = Icons.Rounded.MusicNote,
                        label = "Lyrics",
                        badgeCount = 0,
                        iconBg = scheme.surfaceContainerHigh,
                        iconTint = scheme.onSurface,
                        testTag = "hub_quick_lyrics",
                        onClick = { onNavigatePulsePane(1) },
                        modifier = Modifier.weight(1f),
                    )
                }
            }

            item(key = "desktop_bridge_strip") {
                DesktopBridgeStrip(
                    syncState = syncState,
                    waitingAgents = waitingAgents,
                    onOpenPairing = onOpenPairing,
                    onRefreshSync = onRefreshSync,
                )
            }

            if (readings.isNotEmpty()) {
                item(key = "ai_quotas_section") {
                    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        SectionHeader(
                            title = "AI Quotas",
                            trailingLabel = "All Quotas",
                            onTrailingClick = { onNavigatePulsePane(0) },
                        )
                        LazyRow(
                            horizontalArrangement = Arrangement.spacedBy(12.dp),
                        ) {
                            items(readings, key = { "${it.accountId}-${it.provider}-${it.kind}-${it.group.orEmpty()}" }) { reading ->
                                CompactUsageCard(
                                    reading = reading,
                                    onClick = { onNavigatePulsePane(0) },
                                )
                            }
                        }
                    }
                }
            }

            if (agents.isNotEmpty() || shelfItems.isNotEmpty()) {
                item(key = "unified_activity") {
                    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        SectionHeader(
                            title = "Activity",
                            trailingLabel = if (agents.isNotEmpty()) "Agents" else "Open Desk",
                            onTrailingClick = {
                                if (agents.isNotEmpty()) onNavigatePulsePane(0) else onNavigateTrayPane(0)
                            },
                        )
                        GlassCard {
                            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                                if (agents.isNotEmpty()) {
                                    val visibleAgents = agents.take(3)
                                    visibleAgents.forEachIndexed { idx, agent ->
                                        CompactAgentRow(
                                            agent = agent,
                                            onClick = { onNavigatePulsePane(0) },
                                        )
                                        if (idx < visibleAgents.lastIndex) {
                                            HorizontalDivider(color = scheme.outlineVariant)
                                        }
                                    }
                                }
                                if (agents.isNotEmpty() && shelfItems.isNotEmpty()) {
                                    HorizontalDivider(color = scheme.outlineVariant)
                                }
                                if (shelfItems.isNotEmpty()) {
                                    val visibleShelf = shelfItems.take(2)
                                    visibleShelf.forEachIndexed { idx, item ->
                                        CompactShelfRow(
                                            item = item,
                                            onClick = { onNavigateTrayPane(0) },
                                        )
                                        if (idx < visibleShelf.lastIndex) {
                                            HorizontalDivider(color = scheme.outlineVariant)
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            } else {
                item(key = "workspace_shortcuts") {
                    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        SectionHeader(title = "Workspace")
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.spacedBy(12.dp),
                        ) {
                            WorkspaceOverviewCard(
                                icon = Icons.Rounded.AllInbox,
                                iconTint = scheme.primary,
                                title = "Desk & Clips",
                                subtitle = when {
                                    clipboardItems.isNotEmpty() -> "${clipboardItems.size} saved clips"
                                    else -> "Stage files & notes"
                                },
                                onClick = { onNavigateTab(CompanionTab.TRAY) },
                                modifier = Modifier.weight(1f),
                            )
                            WorkspaceOverviewCard(
                                icon = Icons.Rounded.AutoAwesome,
                                iconTint = scheme.tertiary,
                                title = "Pulse Deck",
                                subtitle = "Lyrics & controls",
                                onClick = { onNavigateTab(CompanionTab.PULSE) },
                                modifier = Modifier.weight(1f),
                            )
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun HorizonHeroCard(
    prayerState: CompanionPrayerState?,
    onClick: () -> Unit,
) {
    val scheme = MaterialTheme.colorScheme
    if (prayerState == null) {
        Surface(
            onClick = onClick,
            shape = RoundedCornerShape(28.dp),
            color = scheme.primaryContainer,
            contentColor = scheme.onPrimaryContainer,
            modifier = Modifier
                .fillMaxWidth()
                .testTag("hub_prayer_card"),
        ) {
            Column(
                modifier = Modifier.padding(20.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                Text("Prayer Times", style = MaterialTheme.typography.titleMedium)
                Text(
                    text = "Tap to choose your city or location",
                    style = MaterialTheme.typography.bodySmall,
                    color = scheme.onPrimaryContainer.copy(alpha = 0.8f),
                )
            }
        }
        return
    }

    val nextEntry = prayerState.entries.firstOrNull { it.isNext }
    val firstEntry = prayerState.entries.firstOrNull()
    val lastEntry = prayerState.entries.lastOrNull()

    Surface(
        onClick = onClick,
        shape = RoundedCornerShape(28.dp),
        color = scheme.primaryContainer,
        contentColor = scheme.onPrimaryContainer,
        modifier = Modifier
            .fillMaxWidth()
            .testTag("hub_prayer_card"),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 20.dp, vertical = 18.dp),
            verticalArrangement = Arrangement.spacedBy(14.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Surface(
                    shape = RoundedCornerShape(999.dp),
                    color = scheme.primary.copy(alpha = 0.16f),
                ) {
                    Row(
                        modifier = Modifier.padding(horizontal = 10.dp, vertical = 5.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(5.dp),
                    ) {
                        Icon(
                            imageVector = Icons.Rounded.NightsStay,
                            contentDescription = null,
                            tint = scheme.onPrimaryContainer,
                            modifier = Modifier.size(14.dp),
                        )
                        Text(
                            text = "NEXT · ${prayerState.nextName.uppercase()}",
                            style = MaterialTheme.typography.labelSmall,
                            fontWeight = FontWeight.SemiBold,
                            color = scheme.onPrimaryContainer,
                            maxLines = 1,
                        )
                    }
                }

                Text(
                    text = "${prayerState.locationName} · ${prayerState.hijriFormatted}",
                    style = MaterialTheme.typography.labelMedium,
                    color = scheme.onPrimaryContainer.copy(alpha = 0.80f),
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.padding(start = 10.dp),
                )
            }

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.Bottom,
            ) {
                Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                    RollingText(
                        text = prayerState.countdownLabel,
                        style = MaterialTheme.typography.displayMedium,
                        color = scheme.onPrimaryContainer,
                    )
                    Text(
                        text = "Until ${prayerState.nextName}",
                        style = MaterialTheme.typography.bodySmall,
                        color = scheme.onPrimaryContainer.copy(alpha = 0.78f),
                    )
                }

                if (nextEntry != null) {
                    Column(horizontalAlignment = Alignment.End) {
                        Text(
                            text = nextEntry.formattedTime,
                            style = MaterialTheme.typography.headlineSmall,
                            fontWeight = FontWeight.SemiBold,
                            color = scheme.onPrimaryContainer,
                        )
                        Text(
                            text = prayerState.methodName,
                            style = MaterialTheme.typography.labelSmall,
                            color = scheme.onPrimaryContainer.copy(alpha = 0.75f),
                        )
                    }
                }
            }

            Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                CelestialHorizonArc(
                    progress = prayerState.progressFraction,
                    accentColor = scheme.primary,
                    secondaryColor = scheme.tertiary,
                    strokeWidth = 3.dp,
                    compact = true,
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(44.dp),
                )
                if (firstEntry != null && lastEntry != null) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Text(
                            text = "${firstEntry.name} ${firstEntry.formattedTime}",
                            style = MaterialTheme.typography.labelSmall,
                            color = scheme.onPrimaryContainer.copy(alpha = 0.74f),
                        )
                        Text(
                            text = "${lastEntry.name} ${lastEntry.formattedTime}",
                            style = MaterialTheme.typography.labelSmall,
                            color = scheme.onPrimaryContainer.copy(alpha = 0.74f),
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun UpdateAvailableBanner(
    version: String,
    onUpdate: () -> Unit,
    onDismiss: () -> Unit,
) {
    val scheme = MaterialTheme.colorScheme
    Surface(
        shape = RoundedCornerShape(20.dp),
        color = scheme.secondaryContainer,
        contentColor = scheme.onSecondaryContainer,
        modifier = Modifier
            .fillMaxWidth()
            .testTag("home_update_banner"),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(start = 16.dp, end = 6.dp, top = 10.dp, bottom = 10.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Icon(
                imageVector = Icons.Rounded.SystemUpdate,
                contentDescription = null,
                tint = scheme.onSecondaryContainer,
                modifier = Modifier.size(22.dp),
            )
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = "Update v$version ready",
                    style = MaterialTheme.typography.titleSmall,
                    color = scheme.onSecondaryContainer,
                    maxLines = 1,
                )
                Text(
                    text = "Tap Update to download & install",
                    style = MaterialTheme.typography.labelSmall,
                    color = scheme.onSecondaryContainer.copy(alpha = 0.80f),
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            Button(
                onClick = onUpdate,
                contentPadding = PaddingValues(horizontal = 14.dp, vertical = 8.dp),
                modifier = Modifier.heightIn(min = 48.dp),
            ) {
                Text("Update", maxLines = 1)
            }
            IconButton(onClick = onDismiss) {
                Icon(
                    imageVector = Icons.Rounded.Close,
                    contentDescription = "Dismiss update notice",
                    tint = scheme.onSecondaryContainer,
                )
            }
        }
    }
}

@Composable
private fun QuickToggleCard(
    icon: ImageVector,
    title: String,
    status: String,
    active: Boolean,
    activeContainer: Color,
    activeContent: Color,
    idleAccent: Color,
    testTag: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val scheme = MaterialTheme.colorScheme
    val container = if (active) activeContainer else scheme.surfaceContainerLow
    val titleColor = if (active) activeContent else scheme.onSurface
    val subColor = if (active) activeContent.copy(alpha = 0.82f) else scheme.onSurfaceVariant

    Surface(
        onClick = onClick,
        shape = RoundedCornerShape(20.dp),
        color = container,
        border = if (active) null else BorderStroke(1.dp, scheme.outlineVariant),
        modifier = modifier
            .heightIn(min = 72.dp)
            .testTag(testTag),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 14.dp, vertical = 14.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Box(
                modifier = Modifier
                    .size(40.dp)
                    .clip(CircleShape)
                    .background(
                        if (active) activeContent.copy(alpha = 0.14f) else idleAccent.copy(alpha = 0.14f),
                    ),
                contentAlignment = Alignment.Center,
            ) {
                Icon(
                    imageVector = icon,
                    contentDescription = null,
                    tint = if (active) activeContent else idleAccent,
                    modifier = Modifier.size(20.dp),
                )
            }
            Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(1.dp)) {
                Text(
                    text = title,
                    style = MaterialTheme.typography.titleSmall,
                    color = titleColor,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                Text(
                    text = status,
                    style = MaterialTheme.typography.labelMedium,
                    color = subColor,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        }
    }
}

@Composable
private fun ActionSquircleTile(
    icon: ImageVector,
    label: String,
    badgeCount: Int,
    iconBg: Color,
    iconTint: Color,
    testTag: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val scheme = MaterialTheme.colorScheme
    Surface(
        onClick = onClick,
        shape = RoundedCornerShape(20.dp),
        color = scheme.surfaceContainerLow,
        border = BorderStroke(1.dp, scheme.outlineVariant),
        modifier = modifier
            .heightIn(min = 84.dp)
            .testTag(testTag),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 6.dp, vertical = 12.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Box(contentAlignment = Alignment.TopEnd) {
                Box(
                    modifier = Modifier
                        .size(40.dp)
                        .clip(RoundedCornerShape(14.dp))
                        .background(iconBg),
                    contentAlignment = Alignment.Center,
                ) {
                    Icon(
                        imageVector = icon,
                        contentDescription = null,
                        tint = iconTint,
                        modifier = Modifier.size(20.dp),
                    )
                }
                if (badgeCount > 0) {
                    Surface(
                        shape = RoundedCornerShape(999.dp),
                        color = scheme.primary,
                        modifier = Modifier.defaultMinSize(minWidth = 18.dp, minHeight = 18.dp),
                    ) {
                        Box(
                            modifier = Modifier.padding(horizontal = 4.dp, vertical = 1.dp),
                            contentAlignment = Alignment.Center,
                        ) {
                            Text(
                                text = if (badgeCount > 9) "9+" else badgeCount.toString(),
                                style = MaterialTheme.typography.labelSmall,
                                color = scheme.onPrimary,
                                maxLines = 1,
                            )
                        }
                    }
                }
            }
            Text(
                text = label,
                style = MaterialTheme.typography.labelMedium,
                color = scheme.onSurface,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
    }
}

@Composable
private fun DesktopBridgeStrip(
    syncState: CompanionSyncUiState,
    waitingAgents: Int,
    onOpenPairing: () -> Unit,
    onRefreshSync: () -> Unit,
) {
    val ufuq = LocalUfuqColors.current
    val scheme = MaterialTheme.colorScheme
    val accent = when (syncState) {
        is CompanionSyncUiState.Live -> scheme.tertiary
        is CompanionSyncUiState.Unreachable -> ufuq.warning
        is CompanionSyncUiState.PairAgain -> scheme.error
        else -> scheme.primary
    }

    val containerColor = when (syncState) {
        is CompanionSyncUiState.Live -> scheme.surfaceContainer
        else -> scheme.surfaceContainerLow
    }

    val borderColor = when (syncState) {
        is CompanionSyncUiState.Live -> scheme.tertiary.copy(alpha = 0.35f)
        is CompanionSyncUiState.PairAgain -> scheme.error.copy(alpha = 0.45f)
        is CompanionSyncUiState.Unreachable -> ufuq.warning.copy(alpha = 0.40f)
        else -> scheme.outlineVariant
    }

    Surface(
        onClick = {
            when (syncState) {
                CompanionSyncUiState.Unpaired, is CompanionSyncUiState.PairAgain -> onOpenPairing()
                else -> onRefreshSync()
            }
        },
        shape = RoundedCornerShape(22.dp),
        color = containerColor,
        border = BorderStroke(1.dp, borderColor),
        modifier = Modifier.fillMaxWidth(),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 16.dp, vertical = 14.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Box(
                modifier = Modifier
                    .size(44.dp)
                    .clip(RoundedCornerShape(14.dp))
                    .background(accent.copy(alpha = 0.14f)),
                contentAlignment = Alignment.Center,
            ) {
                Icon(
                    imageVector = when (syncState) {
                        CompanionSyncUiState.Unpaired, is CompanionSyncUiState.PairAgain -> Icons.Rounded.QrCodeScanner
                        else -> Icons.Rounded.Computer
                    },
                    contentDescription = null,
                    tint = accent,
                    modifier = Modifier.size(22.dp),
                )
            }

            Column(
                modifier = Modifier.weight(1f),
                verticalArrangement = Arrangement.spacedBy(2.dp),
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    StatusDot(color = accent, pulse = syncState is CompanionSyncUiState.Live, size = 7.dp)
                    Text(
                        text = when (syncState) {
                            CompanionSyncUiState.Unpaired -> "Pair Ufuq Desktop"
                            is CompanionSyncUiState.Live -> syncState.hostName
                            is CompanionSyncUiState.Connecting -> "Finding ${syncState.hostName}…"
                            is CompanionSyncUiState.Unreachable -> "${syncState.hostName} offline"
                            is CompanionSyncUiState.PairAgain -> "Desktop key rotated"
                        },
                        style = MaterialTheme.typography.titleSmall,
                        color = scheme.onSurface,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                }

                Text(
                    text = when (syncState) {
                        CompanionSyncUiState.Unpaired -> "Encrypted LAN sync for AI quotas & agents"
                        is CompanionSyncUiState.Live -> "LAN Live · ${syncState.snapshot.readings.size} quotas · ${syncState.snapshot.agents.size} agents"
                        is CompanionSyncUiState.Connecting -> "Resolving _ufuq._tcp on Wi-Fi…"
                        is CompanionSyncUiState.Unreachable -> syncState.reason
                        is CompanionSyncUiState.PairAgain -> "Scan updated QR in Ufuq desktop"
                    },
                    style = MaterialTheme.typography.bodySmall,
                    color = scheme.onSurfaceVariant,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )

                if (waitingAgents > 0) {
                    Spacer(Modifier.height(4.dp))
                    Surface(
                        shape = RoundedCornerShape(999.dp),
                        color = scheme.errorContainer,
                    ) {
                        Row(
                            modifier = Modifier.padding(horizontal = 8.dp, vertical = 3.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(4.dp),
                        ) {
                            Icon(
                                imageVector = Icons.Rounded.WarningAmber,
                                contentDescription = null,
                                tint = scheme.onErrorContainer,
                                modifier = Modifier.size(13.dp),
                            )
                            Text(
                                text = "$waitingAgents waiting for input",
                                style = MaterialTheme.typography.labelSmall,
                                color = scheme.onErrorContainer,
                            )
                        }
                    }
                }
            }

            when (syncState) {
                CompanionSyncUiState.Unpaired -> {
                    Button(
                        onClick = onOpenPairing,
                        contentPadding = PaddingValues(horizontal = 16.dp, vertical = 10.dp),
                        modifier = Modifier
                            .heightIn(min = 48.dp)
                            .testTag("hero_pair_desktop_button"),
                    ) {
                        Text("Pair", maxLines = 1)
                    }
                }

                is CompanionSyncUiState.Live -> {
                    FilledTonalIconButton(
                        onClick = onRefreshSync,
                        modifier = Modifier
                            .size(48.dp)
                            .testTag("hero_sync_now_button"),
                    ) {
                        Icon(
                            imageVector = Icons.Rounded.Refresh,
                            contentDescription = "Sync snapshot",
                        )
                    }
                }

                is CompanionSyncUiState.Unreachable -> {
                    Button(
                        onClick = onRefreshSync,
                        colors = ButtonDefaults.buttonColors(
                            containerColor = ufuq.warning,
                            contentColor = contrastingContentColor(ufuq.warning),
                        ),
                        contentPadding = PaddingValues(horizontal = 14.dp, vertical = 10.dp),
                        modifier = Modifier
                            .heightIn(min = 48.dp)
                            .testTag("hero_retry_sync_button"),
                    ) {
                        Text("Retry", maxLines = 1)
                    }
                }

                is CompanionSyncUiState.PairAgain -> {
                    Button(
                        onClick = onOpenPairing,
                        colors = ButtonDefaults.buttonColors(
                            containerColor = scheme.error,
                            contentColor = scheme.onError,
                        ),
                        contentPadding = PaddingValues(horizontal = 14.dp, vertical = 10.dp),
                        modifier = Modifier
                            .heightIn(min = 48.dp)
                            .testTag("hero_repair_button"),
                    ) {
                        Text(stringResource(R.string.status_pair_again), maxLines = 1)
                    }
                }

                is CompanionSyncUiState.Connecting -> Unit
            }
        }
    }
}

@Composable
private fun WorkspaceOverviewCard(
    icon: ImageVector,
    iconTint: Color,
    title: String,
    subtitle: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val scheme = MaterialTheme.colorScheme
    Surface(
        onClick = onClick,
        shape = RoundedCornerShape(20.dp),
        color = scheme.surfaceContainerLow,
        border = BorderStroke(1.dp, scheme.outlineVariant),
        modifier = modifier.heightIn(min = 84.dp),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Box(
                    modifier = Modifier
                        .size(34.dp)
                        .clip(CircleShape)
                        .background(iconTint.copy(alpha = 0.14f)),
                    contentAlignment = Alignment.Center,
                ) {
                    Icon(
                        imageVector = icon,
                        contentDescription = null,
                        tint = iconTint,
                        modifier = Modifier.size(18.dp),
                    )
                }
                Icon(
                    imageVector = Icons.AutoMirrored.Rounded.KeyboardArrowRight,
                    contentDescription = null,
                    tint = scheme.onSurfaceVariant,
                    modifier = Modifier.size(18.dp),
                )
            }
            Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                Text(
                    text = title,
                    style = MaterialTheme.typography.titleSmall,
                    color = scheme.onSurface,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                Text(
                    text = subtitle,
                    style = MaterialTheme.typography.labelSmall,
                    color = scheme.onSurfaceVariant,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        }
    }
}

@Composable
private fun CompactUsageCard(
    reading: SyncReading,
    onClick: () -> Unit,
) {
    val ufuq = LocalUfuqColors.current
    val scheme = MaterialTheme.colorScheme
    val domainProvider = reading.domainProvider() ?: UsageProvider.CLAUDE
    val accent = providerColor(domainProvider)
    val gaugeColor = when {
        reading.fraction >= 0.95 -> scheme.error
        reading.fraction >= 0.80 -> ufuq.warning
        else -> accent
    }

    GlassCard(
        modifier = Modifier.width(156.dp),
        accentGlow = gaugeColor,
        onClick = onClick,
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text(
                text = reading.provider.uppercase(),
                style = MaterialTheme.typography.labelSmall,
                fontWeight = FontWeight.SemiBold,
                color = accent,
            )
            if (reading.isEstimated) {
                Text(
                    text = "EST",
                    style = MaterialTheme.typography.labelSmall,
                    color = scheme.onSurfaceVariant,
                )
            }
        }
        Spacer(Modifier.height(10.dp))
        Box(modifier = Modifier.fillMaxWidth(), contentAlignment = Alignment.Center) {
            UsageArcRing(
                fraction = reading.fraction.toFloat(),
                color = gaugeColor,
                size = 64.dp,
            )
        }
        Spacer(Modifier.height(10.dp))
        Text(
            text = reading.accountName,
            style = MaterialTheme.typography.titleSmall,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
        )
        Text(
            text = formatResetCountdown(reading.resetsAt?.toEpochMilli()) ?: reading.kindDisplayLabel(),
            style = MaterialTheme.typography.labelSmall,
            color = scheme.onSurfaceVariant,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
        )
    }
}

@Composable
private fun CompactAgentRow(
    agent: SyncAgent,
    onClick: () -> Unit,
) {
    val ufuq = LocalUfuqColors.current
    val scheme = MaterialTheme.colorScheme
    val resolved = agent.resolvedState
    val (color, pulse) = when (resolved) {
        SyncAgentState.RUNNING -> scheme.primary to true
        SyncAgentState.WAITING -> ufuq.warning to true
        SyncAgentState.DONE -> scheme.tertiary to false
    }
    val label = when (resolved) {
        SyncAgentState.RUNNING -> "Running"
        SyncAgentState.WAITING -> "Needs Input"
        SyncAgentState.DONE -> "Done"
    }

    Row(
        modifier = Modifier
            .fillMaxWidth()
            .heightIn(min = 48.dp)
            .clickable(onClick = onClick),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        StatusDot(color = color, pulse = pulse)
        Column(modifier = Modifier.weight(1f)) {
            Text(
                text = agent.title,
                style = MaterialTheme.typography.titleSmall,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
            Text(
                text = formatRelativeTime(agent.updatedAt.toEpochMilli()),
                style = MaterialTheme.typography.labelSmall,
                color = scheme.onSurfaceVariant,
            )
        }
        Surface(
            shape = RoundedCornerShape(999.dp),
            color = scheme.surfaceContainerHigh,
        ) {
            Text(
                text = label,
                style = MaterialTheme.typography.labelSmall,
                color = color,
                modifier = Modifier.padding(horizontal = 10.dp, vertical = 4.dp),
            )
        }
    }
}

@Composable
private fun CompactShelfRow(
    item: ShelfItemEntity,
    onClick: () -> Unit,
) {
    val scheme = MaterialTheme.colorScheme
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .heightIn(min = 48.dp)
            .clickable(onClick = onClick),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Box(
            modifier = Modifier
                .size(36.dp)
                .clip(RoundedCornerShape(10.dp))
                .background(scheme.secondaryContainer),
            contentAlignment = Alignment.Center,
        ) {
            Icon(
                imageVector = Icons.Rounded.Description,
                contentDescription = null,
                tint = scheme.onSecondaryContainer,
                modifier = Modifier.size(18.dp),
            )
        }
        Column(modifier = Modifier.weight(1f)) {
            Text(
                text = item.title,
                style = MaterialTheme.typography.titleSmall,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
            Text(
                text = "Staged for Desktop · ${formatRelativeTime(item.createdAtMillis)}",
                style = MaterialTheme.typography.labelSmall,
                color = scheme.onSurfaceVariant,
            )
        }
        Icon(
            imageVector = Icons.AutoMirrored.Rounded.KeyboardArrowRight,
            contentDescription = null,
            tint = scheme.onSurfaceVariant,
            modifier = Modifier.size(18.dp),
        )
    }
}
