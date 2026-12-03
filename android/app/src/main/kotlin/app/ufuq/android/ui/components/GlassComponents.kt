package app.ufuq.android.ui.components

import android.provider.Settings
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material.icons.outlined.AllInbox
import androidx.compose.material.icons.outlined.AutoAwesome
import androidx.compose.material.icons.outlined.Home
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material.icons.rounded.AllInbox
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material.icons.rounded.Computer
import androidx.compose.material.icons.rounded.DeleteOutline
import androidx.compose.material.icons.rounded.DoNotDisturbOn
import androidx.compose.material.icons.rounded.Home
import androidx.compose.material.icons.rounded.KeyboardArrowDown
import androidx.compose.material.icons.rounded.QrCodeScanner
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.Settings
import androidx.compose.material.icons.rounded.Timer
import androidx.compose.material3.Badge
import androidx.compose.material3.BadgedBox
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilledTonalIconButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.NavigationBarItemDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.SwipeToDismissBox
import androidx.compose.material3.SwipeToDismissBoxValue
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.material3.minimumInteractiveComponentSize
import androidx.compose.material3.rememberSwipeToDismissBoxState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import app.ufuq.android.sync.SyncState
import app.ufuq.core.sync.PairingPayload
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.TransformOrigin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import app.ufuq.android.ui.companion.CompanionSyncUiState
import app.ufuq.android.ui.companion.CompanionTab
import app.ufuq.android.ui.theme.LocalUfuqColors
import app.ufuq.core.UsageProvider

@Composable
fun UfuqSwipeToDelete(
    onDelete: () -> Unit,
    modifier: Modifier = Modifier,
    content: @Composable () -> Unit,
) {
    val scheme = MaterialTheme.colorScheme
    val dismissState = rememberSwipeToDismissBoxState(
        confirmValueChange = { value ->
            if (value == SwipeToDismissBoxValue.EndToStart) {
                onDelete()
                true
            } else {
                false
            }
        },
    )

    SwipeToDismissBox(
        state = dismissState,
        enableDismissFromStartToEnd = false,
        modifier = modifier,
        backgroundContent = {
            Box(
                modifier = Modifier
                    .fillMaxSize()
                    .clip(RoundedCornerShape(20.dp))
                    .background(scheme.errorContainer)
                    .padding(horizontal = 20.dp),
                contentAlignment = Alignment.CenterEnd,
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    Text(
                        text = "Delete",
                        style = MaterialTheme.typography.labelLarge,
                        color = scheme.onErrorContainer,
                    )
                    Icon(
                        imageVector = Icons.Rounded.DeleteOutline,
                        contentDescription = "Swipe to delete",
                        tint = scheme.onErrorContainer,
                    )
                }
            }
        },
        content = { content() },
    )
}

@Composable
fun RollingText(
    text: String,
    style: TextStyle,
    color: Color,
    modifier: Modifier = Modifier,
) {
    Text(
        text = text,
        style = style,
        color = color,
        maxLines = 1,
        modifier = modifier,
    )
}

@Composable
fun GlassCard(
    modifier: Modifier = Modifier,
    cornerRadius: Dp = 20.dp,
    accentGlow: Color? = null,
    onClick: (() -> Unit)? = null,
    content: @Composable ColumnScope.() -> Unit,
) {
    val scheme = MaterialTheme.colorScheme
    val shape = RoundedCornerShape(cornerRadius)
    val containerColor = if (accentGlow != null) scheme.surfaceContainer else scheme.surfaceContainerLow
    val borderColor = if (accentGlow != null) accentGlow.copy(alpha = 0.32f) else scheme.outlineVariant

    if (onClick != null) {
        Surface(
            onClick = onClick,
            modifier = modifier.fillMaxWidth(),
            shape = shape,
            color = containerColor,
            contentColor = scheme.onSurface,
            border = BorderStroke(1.dp, borderColor),
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(16.dp),
                content = content,
            )
        }
    } else {
        Surface(
            modifier = modifier.fillMaxWidth(),
            shape = shape,
            color = containerColor,
            contentColor = scheme.onSurface,
            border = BorderStroke(1.dp, borderColor),
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(16.dp),
                content = content,
            )
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun HostStatusTopBar(
    screenTitle: String = "Ufuq",
    syncState: CompanionSyncUiState,
    focusBadge: String? = null,
    isDndActive: Boolean = false,
    isFocusRunning: Boolean = false,
    onOpenPairing: () -> Unit,
    onRefreshSync: () -> Unit,
    onToggleDnd: () -> Unit,
    onToggleFocus: () -> Unit,
    onOpenSettings: () -> Unit = {},
    savedHosts: List<PairingPayload> = emptyList(),
    activeHostId: String? = null,
    hostStates: Map<String, SyncState> = emptyMap(),
    onSelectHost: (String) -> Unit = {},
    modifier: Modifier = Modifier,
) {
    val ufuq = LocalUfuqColors.current
    val scheme = MaterialTheme.colorScheme
    var hostMenuExpanded by remember { mutableStateOf(false) }

    val (dotColor, statusText) = when (syncState) {
        CompanionSyncUiState.Unpaired -> scheme.primary to "Pair Desktop"
        is CompanionSyncUiState.Connecting -> ufuq.warning to "Connecting…"
        is CompanionSyncUiState.Live -> scheme.tertiary to syncState.hostName
        is CompanionSyncUiState.Unreachable -> ufuq.warning to "Desktop offline"
        is CompanionSyncUiState.PairAgain -> scheme.error to "Pair again"
    }

    TopAppBar(
        modifier = modifier,
        colors = TopAppBarDefaults.topAppBarColors(
            containerColor = scheme.surface,
            titleContentColor = scheme.onSurface,
            actionIconContentColor = scheme.onSurfaceVariant,
        ),
        title = {
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Text(
                    text = screenTitle,
                    style = MaterialTheme.typography.titleLarge,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                Box {
                    Surface(
                        onClick = {
                            if (savedHosts.isNotEmpty()) {
                                hostMenuExpanded = true
                            } else if (syncState is CompanionSyncUiState.Unpaired || syncState is CompanionSyncUiState.PairAgain) {
                                onOpenPairing()
                            } else {
                                onRefreshSync()
                            }
                        },
                        shape = RoundedCornerShape(999.dp),
                        color = scheme.surfaceContainerHigh,
                        modifier = Modifier
                            .minimumInteractiveComponentSize()
                            .semantics {
                                role = Role.Button
                                contentDescription = "Desktop sync status: $statusText"
                            }
                            .testTag("host_status_pill"),
                    ) {
                        Row(
                            modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(5.dp),
                        ) {
                            StatusDot(color = dotColor, pulse = false, size = 6.dp)
                            Text(
                                text = statusText,
                                style = MaterialTheme.typography.labelMedium,
                                color = scheme.onSurfaceVariant,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                            if (syncState is CompanionSyncUiState.Live) {
                                Icon(
                                    imageVector = Icons.Filled.Lock,
                                    contentDescription = null,
                                    tint = scheme.tertiary,
                                    modifier = Modifier.size(12.dp),
                                )
                            }
                            if (savedHosts.isNotEmpty()) {
                                Icon(
                                    imageVector = Icons.Rounded.KeyboardArrowDown,
                                    contentDescription = "Switch computer",
                                    tint = scheme.onSurfaceVariant,
                                    modifier = Modifier.size(14.dp),
                                )
                            }
                        }
                    }

                    DropdownMenu(
                        expanded = hostMenuExpanded,
                        onDismissRequest = { hostMenuExpanded = false },
                    ) {
                        savedHosts.forEach { host ->
                            val isSelected = host.deviceId == activeHostId
                            val hState = hostStates[host.deviceId]
                            val hDot = when (hState) {
                                is SyncState.Live -> scheme.tertiary
                                SyncState.PairAgain -> scheme.error
                                else -> ufuq.warning
                            }
                            val hLabel = host.name?.takeIf { it.isNotBlank() } ?: host.host
                            val hSub = when (hState) {
                                is SyncState.Live -> "Live"
                                SyncState.PairAgain -> "Pair again"
                                is SyncState.Unreachable, is SyncState.Problem -> "Offline"
                                else -> "Connecting…"
                            }
                            DropdownMenuItem(
                                leadingIcon = {
                                    StatusDot(color = hDot, pulse = false, size = 8.dp)
                                },
                                text = {
                                    Column {
                                        Text(hLabel, style = MaterialTheme.typography.bodyMedium)
                                        Text(hSub, style = MaterialTheme.typography.labelSmall, color = scheme.onSurfaceVariant)
                                    }
                                },
                                trailingIcon = if (isSelected) {
                                    { Icon(Icons.Rounded.Check, contentDescription = "Active", tint = scheme.primary) }
                                } else null,
                                onClick = {
                                    hostMenuExpanded = false
                                    onSelectHost(host.deviceId)
                                },
                            )
                        }
                        HorizontalDivider()
                        DropdownMenuItem(
                            leadingIcon = { Icon(Icons.Rounded.Refresh, contentDescription = null) },
                            text = { Text("Refresh active") },
                            onClick = {
                                hostMenuExpanded = false
                                onRefreshSync()
                            },
                        )
                        DropdownMenuItem(
                            leadingIcon = { Icon(Icons.Rounded.QrCodeScanner, contentDescription = null) },
                            text = { Text("Pair another computer") },
                            onClick = {
                                hostMenuExpanded = false
                                onOpenPairing()
                            },
                        )
                    }
                }
            }
        },
        actions = {
            if (isFocusRunning && focusBadge != null) {
                Surface(
                    onClick = onToggleFocus,
                    shape = RoundedCornerShape(999.dp),
                    color = scheme.primaryContainer,
                    modifier = Modifier
                        .padding(end = 4.dp)
                        .testTag("island_focus_button"),
                ) {
                    Row(
                        modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        Icon(
                            imageVector = Icons.Rounded.Timer,
                            contentDescription = "Focus timer running",
                            tint = scheme.onPrimaryContainer,
                            modifier = Modifier.size(16.dp),
                        )
                        Text(
                            text = focusBadge,
                            style = MaterialTheme.typography.labelMedium,
                            color = scheme.onPrimaryContainer,
                        )
                    }
                }
            } else {
                if (isDndActive) {
                    FilledTonalIconButton(
                        onClick = onToggleDnd,
                        colors = IconButtonDefaults.filledTonalIconButtonColors(
                            containerColor = scheme.tertiaryContainer,
                            contentColor = scheme.onTertiaryContainer,
                        ),
                        modifier = Modifier.testTag("island_dnd_button"),
                    ) {
                        Icon(
                            imageVector = Icons.Rounded.DoNotDisturbOn,
                            contentDescription = "Disable Do Not Disturb",
                        )
                    }
                } else {
                    IconButton(
                        onClick = onToggleDnd,
                        modifier = Modifier.testTag("island_dnd_button"),
                    ) {
                        Icon(
                            imageVector = Icons.Rounded.DoNotDisturbOn,
                            contentDescription = "Enable Do Not Disturb",
                        )
                    }
                }
            }

        },
    )
}

@Composable
fun UfuqGlassTabBar(
    selectedTab: CompanionTab,
    pulseBadgeCount: Int,
    onSelectTab: (CompanionTab) -> Unit,
    modifier: Modifier = Modifier,
) {
    val scheme = MaterialTheme.colorScheme
    NavigationBar(
        modifier = modifier,
        containerColor = scheme.surfaceContainer,
        contentColor = scheme.onSurface,
        tonalElevation = 3.dp,
    ) {
        CompanionTab.entries.forEach { tab ->
            val selected = tab == selectedTab
            val icon: ImageVector = when (tab) {
                CompanionTab.HOME -> if (selected) Icons.Rounded.Home else Icons.Outlined.Home
                CompanionTab.TRAY -> if (selected) Icons.Rounded.AllInbox else Icons.Outlined.AllInbox
                CompanionTab.PULSE -> if (selected) Icons.Rounded.AutoAwesome else Icons.Outlined.AutoAwesome
                CompanionTab.SETTINGS -> if (selected) Icons.Rounded.Settings else Icons.Outlined.Settings
            }
            val badge = if (tab == CompanionTab.PULSE) pulseBadgeCount else 0

            NavigationBarItem(
                selected = selected,
                onClick = { onSelectTab(tab) },
                modifier = Modifier.testTag("nav_tab_${tab.name.lowercase()}"),
                colors = NavigationBarItemDefaults.colors(
                    selectedIconColor = scheme.onSecondaryContainer,
                    selectedTextColor = scheme.onSurface,
                    indicatorColor = scheme.secondaryContainer,
                    unselectedIconColor = scheme.onSurfaceVariant,
                    unselectedTextColor = scheme.onSurfaceVariant,
                ),
                icon = {
                    if (badge > 0) {
                        BadgedBox(
                            badge = {
                                Badge(containerColor = scheme.error, contentColor = scheme.onError) {
                                    Text(badge.toString())
                                }
                            },
                        ) {
                            Icon(imageVector = icon, contentDescription = tab.label)
                        }
                    } else {
                        Icon(imageVector = icon, contentDescription = tab.label)
                    }
                },
                label = { Text(tab.label, maxLines = 1) },
            )
        }
    }
}

@Composable
fun AudioWaveformIndicator(
    isPlaying: Boolean,
    color: Color,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val animationsEnabled = remember(context) {
        runCatching {
            Settings.Global.getFloat(context.contentResolver, Settings.Global.ANIMATOR_DURATION_SCALE, 1f) > 0f
        }.getOrDefault(true)
    }

    val barFractions: List<() -> Float> = if (isPlaying && animationsEnabled) {
        val transition = rememberInfiniteTransition(label = "waveform")
        val bar1 = transition.animateFloat(
            initialValue = 0.25f,
            targetValue = 1.0f,
            animationSpec = infiniteRepeatable(tween(420, easing = FastOutSlowInEasing), RepeatMode.Reverse),
            label = "bar1",
        )
        val bar2 = transition.animateFloat(
            initialValue = 0.9f,
            targetValue = 0.28f,
            animationSpec = infiniteRepeatable(tween(340, easing = FastOutSlowInEasing), RepeatMode.Reverse),
            label = "bar2",
        )
        val bar3 = transition.animateFloat(
            initialValue = 0.4f,
            targetValue = 0.95f,
            animationSpec = infiniteRepeatable(tween(500, easing = FastOutSlowInEasing), RepeatMode.Reverse),
            label = "bar3",
        )
        listOf({ bar1.value }, { bar2.value }, { bar3.value })
    } else if (isPlaying) {
        listOf({ 0.55f }, { 0.9f }, { 0.65f })
    } else {
        listOf({ 0.32f }, { 0.55f }, { 0.32f })
    }

    Row(
        modifier = modifier.height(16.dp),
        horizontalArrangement = Arrangement.spacedBy(2.5.dp),
        verticalAlignment = Alignment.Bottom,
    ) {
        barFractions.forEach { readFrac ->
            Box(
                modifier = Modifier
                    .width(3.dp)
                    .fillMaxHeight()
                    .graphicsLayer {
                        scaleY = readFrac()
                        transformOrigin = TransformOrigin(0.5f, 1f)
                    }
                    .clip(RoundedCornerShape(99.dp))
                    .background(color),
            )
        }
    }
}

@Composable
fun StatusDot(
    color: Color,
    pulse: Boolean = false,
    size: Dp = 8.dp,
) {
    Box(
        modifier = Modifier.size(if (pulse) size * 1.8f else size),
        contentAlignment = Alignment.Center,
    ) {
        if (pulse) {
            Box(
                modifier = Modifier
                    .fillMaxSize()
                    .clip(CircleShape)
                    .background(color.copy(alpha = 0.22f)),
            )
        }
        Box(
            modifier = Modifier
                .size(size)
                .clip(CircleShape)
                .background(color),
        )
    }
}

@Composable
fun UsageArcRing(
    fraction: Float,
    color: Color,
    size: Dp = 64.dp,
    strokeWidth: Dp = 6.dp,
    label: String = "${(fraction * 100).toInt()}%",
) {
    val ufuq = LocalUfuqColors.current
    val clamped = fraction.coerceIn(0f, 1f)

    Box(
        modifier = Modifier.size(size),
        contentAlignment = Alignment.Center,
    ) {
        Canvas(modifier = Modifier.fillMaxSize()) {
            val strokePx = strokeWidth.toPx()
            val inset = strokePx / 2f
            val arcSize = Size(this.size.width - strokePx, this.size.height - strokePx)
            drawArc(
                color = ufuq.track,
                startAngle = -90f,
                sweepAngle = 360f,
                useCenter = false,
                topLeft = Offset(inset, inset),
                size = arcSize,
                style = Stroke(width = strokePx, cap = StrokeCap.Round),
            )
            drawArc(
                color = color,
                startAngle = -90f,
                sweepAngle = 360f * clamped,
                useCenter = false,
                topLeft = Offset(inset, inset),
                size = arcSize,
                style = Stroke(width = strokePx, cap = StrokeCap.Round),
            )
        }
        Text(
            text = label,
            style = MaterialTheme.typography.labelMedium,
            color = MaterialTheme.colorScheme.onSurface,
            fontWeight = FontWeight.SemiBold,
        )
    }
}

@Composable
fun SectionHeader(
    title: String,
    trailingLabel: String? = null,
    onTrailingClick: (() -> Unit)? = null,
    modifier: Modifier = Modifier,
) {
    val scheme = MaterialTheme.colorScheme
    Row(
        modifier = modifier
            .fillMaxWidth()
            .heightIn(min = 40.dp)
            .padding(horizontal = 4.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween,
    ) {
        Text(
            text = title,
            style = MaterialTheme.typography.titleSmall,
            color = scheme.onSurfaceVariant,
        )
        if (trailingLabel != null && onTrailingClick != null) {
            TextButton(onClick = onTrailingClick) {
                Text(
                    text = trailingLabel,
                    style = MaterialTheme.typography.labelLarge,
                    color = scheme.primary,
                )
            }
        }
    }
}

@Composable
fun EmptyGlassState(
    icon: ImageVector,
    title: String,
    description: String,
    accent: Color = MaterialTheme.colorScheme.primary,
    actionLabel: String? = null,
    actionTestTag: String? = null,
    onAction: (() -> Unit)? = null,
) {
    val scheme = MaterialTheme.colorScheme
    GlassCard {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(vertical = 8.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Box(
                modifier = Modifier
                    .size(52.dp)
                    .clip(CircleShape)
                    .background(accent.copy(alpha = 0.14f)),
                contentAlignment = Alignment.Center,
            ) {
                Icon(
                    imageVector = icon,
                    contentDescription = null,
                    tint = accent,
                    modifier = Modifier.size(26.dp),
                )
            }
            Text(
                text = title,
                style = MaterialTheme.typography.titleMedium,
                color = scheme.onSurface,
            )
            Text(
                text = description,
                style = MaterialTheme.typography.bodyMedium,
                color = scheme.onSurfaceVariant,
            )
            if (actionLabel != null && onAction != null) {
                Spacer(Modifier.height(4.dp))
                UfuqCapsuleButton(
                    label = actionLabel,
                    onClick = onAction,
                    primary = true,
                    accentColor = accent,
                    modifier = if (actionTestTag != null) Modifier.testTag(actionTestTag) else Modifier,
                )
            }
        }
    }
}

@Composable
fun providerColor(provider: UsageProvider): Color {
    val ufuq = LocalUfuqColors.current
    return when (provider) {
        UsageProvider.CLAUDE -> ufuq.claudeAccent
        UsageProvider.CODEX -> ufuq.codexAccent
        UsageProvider.ANTIGRAVITY -> ufuq.antigravityAccent
    }
}

fun formatRelativeTime(epochMillis: Long, nowMillis: Long = System.currentTimeMillis()): String {
    val diffSec = ((nowMillis - epochMillis) / 1000L).coerceAtLeast(0L)
    return when {
        diffSec < 10 -> "just now"
        diffSec < 60 -> "${diffSec}s ago"
        diffSec < 3600 -> "${diffSec / 60}m ago"
        diffSec < 86400 -> "${diffSec / 3600}h ago"
        else -> "${diffSec / 86400}d ago"
    }
}

fun formatResetCountdown(resetsAtMillis: Long?, nowMillis: Long = System.currentTimeMillis()): String? {
    if (resetsAtMillis == null) return null
    val remainingSec = ((resetsAtMillis - nowMillis) / 1000L).coerceAtLeast(0L)
    if (remainingSec == 0L) return "Resets soon"
    val days = remainingSec / 86400L
    val hours = (remainingSec % 86400L) / 3600L
    val mins = (remainingSec % 3600L) / 60L
    return when {
        days > 0 -> "Resets in ${days}d ${hours}h"
        hours > 0 -> "Resets in ${hours}h ${mins}m"
        else -> "Resets in ${mins}m"
    }
}

fun formatFileSize(bytes: Long): String = when {
    bytes <= 0L -> "Text"
    bytes < 1024L -> "$bytes B"
    bytes < 1024L * 1024L -> "${bytes / 1024L} KB"
    else -> String.format(java.util.Locale.US, "%.1f MB", bytes / (1024.0 * 1024.0))
}

fun formatTrackDuration(ms: Long): String {
    val totalSec = (ms / 1000L).coerceAtLeast(0L)
    val min = totalSec / 60L
    val sec = totalSec % 60L
    return String.format(java.util.Locale.US, "%d:%02d", min, sec)
}

fun ensureAccessibleAccent(accent: Color, isDark: Boolean): Color {
    val lum = accent.luminance()
    return when {
        isDark && lum < 0.32f -> lerp(accent, Color.White, 0.45f)
        !isDark && lum > 0.28f -> lerp(accent, Color.Black, 0.45f)
        else -> accent
    }
}

fun contrastingContentColor(background: Color): Color =
    if (background.luminance() > 0.42f) Color(0xFF10131A) else Color.White
