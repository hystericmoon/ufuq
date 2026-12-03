package app.ufuq.android.ui.companion

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.VolumeOff
import androidx.compose.material.icons.automirrored.rounded.VolumeUp
import androidx.compose.material.icons.rounded.BatteryChargingFull
import androidx.compose.material.icons.rounded.BatteryStd
import androidx.compose.material.icons.rounded.Bedtime
import androidx.compose.material.icons.rounded.Bolt
import androidx.compose.material.icons.rounded.Computer
import androidx.compose.material.icons.rounded.ContentPaste
import androidx.compose.material.icons.rounded.DoNotDisturbOn
import androidx.compose.material.icons.rounded.FileUpload
import androidx.compose.material.icons.rounded.Lock
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material.icons.rounded.NightsStay
import androidx.compose.material.icons.rounded.Pause
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.QrCodeScanner
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.SkipNext
import androidx.compose.material.icons.rounded.SkipPrevious
import androidx.compose.material.icons.rounded.Storage
import androidx.compose.material.icons.rounded.Timer
import androidx.compose.material.icons.rounded.Wifi
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.minimumInteractiveComponentSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import app.ufuq.android.data.SyncEventEntity
import app.ufuq.android.media.LyricsState
import app.ufuq.android.system.DeviceTelemetry
import app.ufuq.android.ui.components.AudioWaveformIndicator
import app.ufuq.android.ui.components.UfuqCapsuleButton
import app.ufuq.android.ui.components.UfuqSegmentedPill
import app.ufuq.android.ui.components.EmptyGlassState
import app.ufuq.android.ui.components.GlassCard
import app.ufuq.android.ui.components.LiquidGlassSlider
import app.ufuq.android.ui.components.RollingText
import app.ufuq.android.ui.components.SectionHeader
import app.ufuq.android.ui.components.UsageArcRing
import app.ufuq.android.ui.components.contrastingContentColor
import app.ufuq.android.ui.components.ensureAccessibleAccent
import app.ufuq.android.ui.theme.LocalUfuqColors
import java.util.Locale

@Composable
fun PulseScreen(
    activeSegmentIndex: Int,
    onSelectSegment: (Int) -> Unit,
    syncState: CompanionSyncUiState,
    events: List<SyncEventEntity>,
    nowPlaying: CompanionNowPlayingState,
    lyricsState: LyricsState,
    telemetry: DeviceTelemetry,
    focusTimer: FocusTimerState,
    onOpenPairing: () -> Unit,
    onRefreshSync: () -> Unit,
    onClearEvents: () -> Unit,
    onOpenMediaAccess: () -> Unit,
    onTogglePlayPause: () -> Unit,
    onSkipPrevious: () -> Unit,
    onSkipNext: () -> Unit,
    onSeekTo: (Long) -> Unit,
    onExpandNowPlaying: () -> Unit,
    onToggleDnd: () -> Unit,
    onToggleMuteMedia: () -> Unit,
    onToggleFocusTimer: () -> Unit,
    onResetFocusTimer: () -> Unit,
    onCaptureClipboard: () -> Unit,
    onNavigateTab: (CompanionTab) -> Unit,
    modifier: Modifier = Modifier,
    mediaPositionMs: Long = 0L,
    isMacRemote: Boolean = false,
    effectiveDndActive: Boolean = telemetry.isDndEnabled,
    effectiveDndReady: Boolean = telemetry.hasDndPermission,
    effectiveMuted: Boolean = telemetry.isMediaMuted,
    effectiveVolumeFraction: Float = telemetry.mediaVolumeFraction,
    onVolumeChange: (Float) -> Unit = {},
    macShortcuts: List<String> = emptyList(),
    onLockMac: () -> Unit = {},
    onSleepMac: () -> Unit = {},
    onRunShortcut: (String) -> Unit = {},
) {
    val safeIndex = activeSegmentIndex.coerceIn(0, 2)
    val pulseSegments = remember { listOf("AI & Agents", "Now Playing", "Controls") }

    Column(modifier = modifier.fillMaxSize()) {
        UfuqSegmentedPill(
            options = pulseSegments,
            selectedIndex = safeIndex,
            onSelect = onSelectSegment,
            testTagPrefix = "pulse_segment",
            modifier = Modifier.padding(horizontal = 16.dp, vertical = 8.dp),
        )

        Box(modifier = Modifier.weight(1f)) {
            when (safeIndex) {
                0 -> AiAgentsScreen(
                    syncState = syncState,
                    events = events,
                    onOpenPairing = onOpenPairing,
                    onRefreshSync = onRefreshSync,
                    onClearEvents = onClearEvents,
                    modifier = Modifier.fillMaxSize(),
                )

                1 -> MediaLyricsDeck(
                    nowPlaying = nowPlaying,
                    isMacRemote = isMacRemote,
                    positionMs = mediaPositionMs,
                    lyricsState = lyricsState,
                    onOpenMediaAccess = onOpenMediaAccess,
                    onTogglePlayPause = onTogglePlayPause,
                    onSkipPrevious = onSkipPrevious,
                    onSkipNext = onSkipNext,
                    onSeekTo = onSeekTo,
                    onExpandSheet = onExpandNowPlaying,
                    modifier = Modifier.fillMaxSize(),
                )

                else -> StatusAndControlsDeck(
                    syncState = syncState,
                    telemetry = telemetry,
                    focusTimer = focusTimer,
                    isMacRemote = isMacRemote,
                    effectiveDndActive = effectiveDndActive,
                    effectiveDndReady = effectiveDndReady,
                    effectiveMuted = effectiveMuted,
                    effectiveVolumeFraction = effectiveVolumeFraction,
                    macShortcuts = macShortcuts,
                    onToggleDnd = onToggleDnd,
                    onToggleMuteMedia = onToggleMuteMedia,
                    onVolumeChange = onVolumeChange,
                    onToggleFocusTimer = onToggleFocusTimer,
                    onResetFocusTimer = onResetFocusTimer,
                    onCaptureClipboard = onCaptureClipboard,
                    onRefreshSync = onRefreshSync,
                    onOpenPairing = onOpenPairing,
                    onNavigateTab = onNavigateTab,
                    onLockMac = onLockMac,
                    onSleepMac = onSleepMac,
                    onRunShortcut = onRunShortcut,
                    modifier = Modifier.fillMaxSize(),
                )
            }
        }
    }
}

@Composable
private fun MediaLyricsDeck(
    nowPlaying: CompanionNowPlayingState,
    isMacRemote: Boolean,
    positionMs: Long,
    lyricsState: LyricsState,
    onOpenMediaAccess: () -> Unit,
    onTogglePlayPause: () -> Unit,
    onSkipPrevious: () -> Unit,
    onSkipNext: () -> Unit,
    onSeekTo: (Long) -> Unit,
    onExpandSheet: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val ufuq = LocalUfuqColors.current
    val rawAccent = Color(nowPlaying.accentArgb)
    val accent = ensureAccessibleAccent(rawAccent, ufuq.isDark)

    LazyColumn(
        modifier = modifier.fillMaxSize(),
        contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 8.dp, bottom = 24.dp),
        verticalArrangement = Arrangement.spacedBy(16.dp),
    ) {
        if (!nowPlaying.isActive && !nowPlaying.hasMediaAccess && !isMacRemote) {
            item(key = "enable_media_access") {
                EmptyGlassState(
                    icon = Icons.Rounded.MusicNote,
                    title = "Enable Now Playing & Synced Lyrics",
                    description = "Grant Android Notification Access so Ufuq can read live playback from Spotify, YouTube Music, or any player and sync timed lyrics.",
                    accent = ufuq.selectionBlue,
                    actionLabel = "Allow Notification Access",
                    actionTestTag = "enable_media_access_button",
                    onAction = onOpenMediaAccess,
                )
            }
        } else if (!nowPlaying.isActive) {
            item(key = "media_idle") {
                EmptyGlassState(
                    icon = Icons.Rounded.MusicNote,
                    title = "Nothing Playing Right Now",
                    description = if (isMacRemote) {
                        "Play music on your desktop (Spotify, Apple Music, YouTube, etc.) to see live controls and synced lyrics here."
                    } else {
                        "Play music in Spotify, YouTube Music, Apple Music, or your browser. Album-art lighting and live synced lyrics will appear automatically."
                    },
                    accent = ufuq.prayerAccent,
                    actionLabel = if (!nowPlaying.hasMediaAccess) "Allow Phone Media Access" else null,
                    onAction = if (!nowPlaying.hasMediaAccess) onOpenMediaAccess else null,
                )
            }
        } else {
            item(key = "now_playing_card") {
                val scheme = MaterialTheme.colorScheme
                val onAccentTint = contrastingContentColor(rawAccent)

                Surface(
                    onClick = onExpandSheet,
                    shape = RoundedCornerShape(20.dp),
                    color = scheme.surfaceContainerLow,
                    border = BorderStroke(1.dp, scheme.outlineVariant),
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(16.dp),
                        verticalArrangement = Arrangement.spacedBy(14.dp),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(14.dp),
                        ) {
                            val artworkBitmap = remember(nowPlaying.artwork) { nowPlaying.artwork?.asImageBitmap() }
                            if (artworkBitmap != null) {
                                Image(
                                    bitmap = artworkBitmap,
                                    contentDescription = nowPlaying.title,
                                    contentScale = ContentScale.Crop,
                                    modifier = Modifier
                                        .size(64.dp)
                                        .clip(RoundedCornerShape(14.dp)),
                                )
                            } else {
                                Box(
                                    modifier = Modifier
                                        .size(64.dp)
                                        .clip(RoundedCornerShape(14.dp))
                                        .background(scheme.primaryContainer),
                                    contentAlignment = Alignment.Center,
                                ) {
                                    Icon(
                                        Icons.Rounded.MusicNote,
                                        contentDescription = null,
                                        tint = scheme.onPrimaryContainer,
                                    )
                                }
                            }
                            Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                                Text(
                                    text = nowPlaying.title,
                                    style = MaterialTheme.typography.titleMedium,
                                    color = scheme.onSurface,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                                Text(
                                    text = if (nowPlaying.sourceLabel.isNotBlank()) {
                                        "${nowPlaying.artist} · ${nowPlaying.sourceLabel}".trimStart(' ', '·')
                                    } else {
                                        nowPlaying.artist
                                    },
                                    style = MaterialTheme.typography.bodySmall,
                                    color = accent,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                            }
                            AudioWaveformIndicator(isPlaying = nowPlaying.isPlaying, color = accent)
                        }

                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceEvenly,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            IconButton(
                                onClick = onSkipPrevious,
                                modifier = Modifier.minimumInteractiveComponentSize(),
                            ) {
                                Icon(Icons.Rounded.SkipPrevious, contentDescription = "Previous")
                            }
                            Surface(
                                onClick = onTogglePlayPause,
                                shape = CircleShape,
                                color = rawAccent,
                                modifier = Modifier.size(52.dp),
                            ) {
                                Box(contentAlignment = Alignment.Center) {
                                    Icon(
                                        imageVector = if (nowPlaying.isPlaying) Icons.Rounded.Pause else Icons.Rounded.PlayArrow,
                                        contentDescription = if (nowPlaying.isPlaying) "Pause" else "Play",
                                        tint = onAccentTint,
                                    )
                                }
                            }
                            IconButton(
                                onClick = onSkipNext,
                                modifier = Modifier.minimumInteractiveComponentSize(),
                            ) {
                                Icon(Icons.Rounded.SkipNext, contentDescription = "Next")
                            }
                        }
                    }
                }
            }

            item(key = "embedded_lyrics") {
                SectionHeader(
                    title = "Live Synced Lyrics",
                    trailingLabel = "Full Screen",
                    onTrailingClick = onExpandSheet,
                )
                Spacer(Modifier.height(8.dp))
                GlassCard(accentGlow = accent) {
                    LiveSyncedLyricsBox(
                        nowPlaying = nowPlaying,
                        explicitPositionMs = positionMs,
                        lyricsState = lyricsState,
                        accent = accent,
                        onSeekTo = onSeekTo,
                    )
                }
            }
        }
    }
}

@Composable
private fun LiveSyncedLyricsBox(
    nowPlaying: CompanionNowPlayingState,
    explicitPositionMs: Long,
    lyricsState: LyricsState,
    accent: Color,
    onSeekTo: (Long) -> Unit,
) {
    val livePositionMs = if (explicitPositionMs > 0L) explicitPositionMs else rememberLiveMediaPositionMs(nowPlaying)
    Box(modifier = Modifier.heightIn(min = 190.dp, max = 330.dp)) {
        SyncedLyricsViewer(
            lyricsState = lyricsState,
            positionMs = livePositionMs,
            accent = accent,
            onSeekTo = onSeekTo,
        )
    }
}

@Composable
private fun StatusAndControlsDeck(
    syncState: CompanionSyncUiState,
    telemetry: DeviceTelemetry,
    focusTimer: FocusTimerState,
    isMacRemote: Boolean,
    effectiveDndActive: Boolean,
    effectiveDndReady: Boolean,
    effectiveMuted: Boolean,
    effectiveVolumeFraction: Float,
    macShortcuts: List<String>,
    onToggleDnd: () -> Unit,
    onToggleMuteMedia: () -> Unit,
    onVolumeChange: (Float) -> Unit,
    onToggleFocusTimer: () -> Unit,
    onResetFocusTimer: () -> Unit,
    onCaptureClipboard: () -> Unit,
    onRefreshSync: () -> Unit,
    onOpenPairing: () -> Unit,
    onNavigateTab: (CompanionTab) -> Unit,
    onLockMac: () -> Unit,
    onSleepMac: () -> Unit,
    onRunShortcut: (String) -> Unit,
    modifier: Modifier = Modifier,
) {
    val ufuq = LocalUfuqColors.current

    LazyColumn(
        modifier = modifier.fillMaxSize(),
        contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 8.dp, bottom = 24.dp),
        verticalArrangement = Arrangement.spacedBy(16.dp),
    ) {
        item(key = "droplets_grid") {
            SectionHeader(title = if (isMacRemote) "Desktop Remote & Controls" else "Quick Controls")
            Spacer(Modifier.height(10.dp))
            Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    ControlBentoTile(
                        icon = Icons.Rounded.DoNotDisturbOn,
                        title = if (isMacRemote) "Silence Desktop" else "Silence / DND",
                        subtitle = when {
                            !effectiveDndReady -> if (isMacRemote) "Set Shortcut on Desktop" else "Grant access"
                            effectiveDndActive -> "Active"
                            else -> "Off"
                        },
                        accent = if (effectiveDndActive) ufuq.warning else ufuq.antigravityAccent,
                        isActive = effectiveDndActive,
                        testTag = "droplet_dnd",
                        onClick = onToggleDnd,
                        modifier = Modifier.weight(1f),
                    )
                    ControlBentoTile(
                        icon = if (effectiveMuted) Icons.AutoMirrored.Rounded.VolumeOff else Icons.AutoMirrored.Rounded.VolumeUp,
                        title = if (isMacRemote) "Mute Desktop" else "Mute Media",
                        subtitle = if (effectiveMuted) "Muted" else "${(effectiveVolumeFraction * 100).toInt()}% vol",
                        accent = if (effectiveMuted) ufuq.critical else ufuq.horizonCyan,
                        isActive = effectiveMuted,
                        testTag = "droplet_mute_media",
                        onClick = onToggleMuteMedia,
                        modifier = Modifier.weight(1f),
                    )
                }

                GlassCard(accentGlow = ufuq.horizonCyan) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(12.dp),
                    ) {
                        Icon(
                            imageVector = if (effectiveMuted) Icons.AutoMirrored.Rounded.VolumeOff else Icons.AutoMirrored.Rounded.VolumeUp,
                            contentDescription = if (isMacRemote) "Desktop volume" else "Media volume",
                            tint = ufuq.horizonCyan,
                            modifier = Modifier.size(20.dp),
                        )
                        Column(modifier = Modifier.weight(1f)) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Text(
                                    text = if (isMacRemote) "Desktop Volume" else "Phone Volume",
                                    style = MaterialTheme.typography.labelLarge,
                                    color = MaterialTheme.colorScheme.onSurface,
                                )
                                Text(
                                    text = if (effectiveMuted) "Muted" else "${(effectiveVolumeFraction * 100).toInt()}%",
                                    style = MaterialTheme.typography.labelMedium,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                            LiquidGlassSlider(
                                value = if (effectiveMuted) 0f else effectiveVolumeFraction,
                                onValueChange = onVolumeChange,
                                activeColor = ufuq.horizonCyan,
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .testTag("droplet_volume_slider"),
                            )
                        }
                    }
                }

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    ControlBentoTile(
                        icon = Icons.Rounded.Timer,
                        title = "Focus Timer",
                        subtitle = if (focusTimer.isRunning) "${focusTimer.formatted} live" else "${focusTimer.formatted} ready",
                        accent = ufuq.selectionBlue,
                        isActive = focusTimer.isRunning,
                        testTag = "droplet_focus_timer",
                        onClick = onToggleFocusTimer,
                        modifier = Modifier.weight(1f),
                    )
                    ControlBentoTile(
                        icon = Icons.Rounded.ContentPaste,
                        title = "Clip Capture",
                        subtitle = "Snapshot phone",
                        accent = ufuq.claudeAccent,
                        isActive = false,
                        testTag = "droplet_clip_capture",
                        onClick = onCaptureClipboard,
                        modifier = Modifier.weight(1f),
                    )
                }

                ControlBentoTile(
                    icon = Icons.Rounded.FileUpload,
                    title = "Quick Share",
                    subtitle = "Stage files",
                    accent = ufuq.prayerAccent,
                    isActive = false,
                    testTag = "droplet_beam",
                    onClick = { onNavigateTab(CompanionTab.TRAY) },
                    modifier = Modifier.fillMaxWidth(),
                )

                if (isMacRemote) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(12.dp),
                    ) {
                        ControlBentoTile(
                            icon = Icons.Rounded.Lock,
                            title = "Lock Desktop",
                            subtitle = "Instant screen lock",
                            accent = ufuq.critical,
                            isActive = false,
                            testTag = "droplet_lock_mac",
                            onClick = onLockMac,
                            modifier = Modifier.weight(1f),
                        )
                        ControlBentoTile(
                            icon = Icons.Rounded.Bedtime,
                            title = "Sleep Screen",
                            subtitle = "Turn off display",
                            accent = ufuq.antigravityAccent,
                            isActive = false,
                            testTag = "droplet_sleep_mac",
                            onClick = onSleepMac,
                            modifier = Modifier.weight(1f),
                        )
                    }

                    if (macShortcuts.isNotEmpty()) {
                        GlassCard(accentGlow = ufuq.antigravityAccent) {
                            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                                Row(
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                                ) {
                                    Icon(
                                        imageVector = Icons.Rounded.Bolt,
                                        contentDescription = null,
                                        tint = ufuq.antigravityAccent,
                                        modifier = Modifier.size(16.dp),
                                    )
                                    Text(
                                        text = "Desktop Shortcuts",
                                        style = MaterialTheme.typography.titleSmall,
                                    )
                                }
                                LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                    items(macShortcuts, key = { it }) { shortcut ->
                                        UfuqCapsuleButton(
                                            label = shortcut,
                                            primary = false,
                                            onClick = { onRunShortcut(shortcut) },
                                        )
                                    }
                                }
                            }
                        }
                    }
                }
            }

            if (focusTimer.isRunning || focusTimer.remainingSeconds < focusTimer.totalSeconds) {
                Spacer(Modifier.height(12.dp))
                GlassCard(accentGlow = ufuq.selectionBlue) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column {
                            Text("FOCUS SESSION", style = MaterialTheme.typography.labelSmall, color = ufuq.selectionBlue)
                            RollingText(
                                text = focusTimer.formatted,
                                style = MaterialTheme.typography.headlineMedium,
                                color = MaterialTheme.colorScheme.onSurface,
                            )
                        }
                        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            UfuqCapsuleButton(
                                label = "Reset",
                                primary = false,
                                onClick = onResetFocusTimer,
                            )
                            UfuqCapsuleButton(
                                label = if (focusTimer.isRunning) "Pause" else "Resume",
                                primary = true,
                                onClick = onToggleFocusTimer,
                            )
                        }
                    }
                    Spacer(Modifier.height(10.dp))
                    LinearProgressIndicator(
                        progress = { focusTimer.progress },
                        modifier = Modifier
                            .fillMaxWidth()
                            .height(5.dp)
                            .clip(RoundedCornerShape(999.dp)),
                        color = ufuq.selectionBlue,
                        trackColor = ufuq.track,
                    )
                }
            }
        }

        item(key = "device_telemetry") {
            SectionHeader(title = "Live Device Status")
            Spacer(Modifier.height(10.dp))
            GlassCard(accentGlow = ufuq.horizonCyan) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Column {
                        Text(telemetry.deviceName, style = MaterialTheme.typography.titleMedium)
                        Text(
                            text = "${telemetry.androidVersion} · Uptime ${telemetry.uptimeLabel}",
                            style = MaterialTheme.typography.labelSmall,
                            color = ufuq.mutedText,
                        )
                    }
                    Surface(
                        shape = RoundedCornerShape(999.dp),
                        color = if (telemetry.isWifiConnected) ufuq.prayerAccent.copy(alpha = 0.16f) else ufuq.warning.copy(alpha = 0.16f),
                    ) {
                        Row(
                            modifier = Modifier.padding(horizontal = 10.dp, vertical = 4.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(5.dp),
                        ) {
                            Icon(
                                imageVector = Icons.Rounded.Wifi,
                                contentDescription = null,
                                tint = if (telemetry.isWifiConnected) ufuq.prayerAccent else ufuq.warning,
                                modifier = Modifier.size(13.dp),
                            )
                            Text(
                                text = if (telemetry.isWifiConnected) "LAN Ready" else "No Wi-Fi",
                                style = MaterialTheme.typography.labelSmall,
                                color = if (telemetry.isWifiConnected) ufuq.prayerAccent else ufuq.warning,
                            )
                        }
                    }
                }

                Spacer(Modifier.height(16.dp))
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceEvenly,
                ) {
                    Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        UsageArcRing(
                            fraction = telemetry.batteryPercent / 100f,
                            color = if (telemetry.batteryPercent <= 20) ufuq.critical else ufuq.prayerAccent,
                            size = 66.dp,
                            label = "${telemetry.batteryPercent}%",
                        )
                        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(3.dp)) {
                            Icon(
                                imageVector = if (telemetry.isCharging) Icons.Rounded.BatteryChargingFull else Icons.Rounded.BatteryStd,
                                contentDescription = null,
                                tint = ufuq.mutedText,
                                modifier = Modifier.size(14.dp),
                            )
                            Text(
                                text = String.format(Locale.US, "%.1f°C", telemetry.batteryTempC),
                                style = MaterialTheme.typography.labelSmall,
                                color = ufuq.mutedText,
                            )
                        }
                    }

                    Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        UsageArcRing(
                            fraction = telemetry.ramFraction,
                            color = ufuq.antigravityAccent,
                            size = 66.dp,
                        )
                        Text(
                            text = String.format(Locale.US, "RAM %.1f/%.0fG", telemetry.ramUsedGb, telemetry.ramTotalGb),
                            style = MaterialTheme.typography.labelSmall,
                            color = ufuq.mutedText,
                        )
                    }

                    Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        UsageArcRing(
                            fraction = telemetry.storageFraction,
                            color = ufuq.horizonCyan,
                            size = 66.dp,
                        )
                        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(3.dp)) {
                            Icon(Icons.Rounded.Storage, contentDescription = null, tint = ufuq.mutedText, modifier = Modifier.size(13.dp))
                            Text(
                                text = String.format(Locale.US, "%.0f/%.0fG", telemetry.storageUsedGb, telemetry.storageTotalGb),
                                style = MaterialTheme.typography.labelSmall,
                                color = ufuq.mutedText,
                            )
                        }
                    }
                }
            }
        }

        item(key = "desktop_bridge_status") {
            SectionHeader(title = "Paired Desktop Monitor")
            Spacer(Modifier.height(10.dp))
            GlassCard {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    Icon(
                        imageVector = Icons.Rounded.Computer,
                        contentDescription = null,
                        tint = if (syncState is CompanionSyncUiState.Live) ufuq.prayerAccent else ufuq.mutedText,
                    )
                    Column(modifier = Modifier.weight(1f)) {
                        Text(
                            text = when (syncState) {
                                CompanionSyncUiState.Unpaired -> "No Desktop Paired"
                                is CompanionSyncUiState.Live -> syncState.hostName
                                is CompanionSyncUiState.Connecting -> syncState.hostName
                                is CompanionSyncUiState.Unreachable -> syncState.hostName
                                is CompanionSyncUiState.PairAgain -> syncState.hostName
                            },
                            style = MaterialTheme.typography.titleSmall,
                        )
                        Text(
                            text = when (syncState) {
                                is CompanionSyncUiState.Live -> "Sync v1 Live · AES-256-GCM LAN"
                                is CompanionSyncUiState.Unreachable -> syncState.reason
                                is CompanionSyncUiState.PairAgain -> "Desktop sync key changed — pair again"
                                is CompanionSyncUiState.Connecting -> "Resolving _ufuq._tcp on LAN…"
                                CompanionSyncUiState.Unpaired -> "Scan Ufuq QR to stream Mac/PC AI quotas & agent status."
                            },
                            style = MaterialTheme.typography.bodySmall,
                            color = ufuq.mutedText,
                        )
                    }
                    IconButton(
                        onClick = {
                            if (syncState is CompanionSyncUiState.Unpaired) onOpenPairing() else onRefreshSync()
                        },
                        modifier = Modifier.minimumInteractiveComponentSize(),
                    ) {
                        Icon(
                            imageVector = if (syncState is CompanionSyncUiState.Unpaired) Icons.Rounded.QrCodeScanner else Icons.Rounded.Refresh,
                            contentDescription = "Sync or pair",
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun ControlBentoTile(
    icon: ImageVector,
    title: String,
    subtitle: String,
    accent: Color,
    isActive: Boolean,
    testTag: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val scheme = MaterialTheme.colorScheme
    val fill = if (isActive) scheme.secondaryContainer else scheme.surfaceContainerLow
    val titleColor = if (isActive) scheme.onSecondaryContainer else scheme.onSurface
    val subColor = if (isActive) scheme.onSecondaryContainer.copy(alpha = 0.82f) else scheme.onSurfaceVariant

    Surface(
        onClick = onClick,
        shape = RoundedCornerShape(20.dp),
        color = fill,
        border = if (isActive) null else BorderStroke(1.dp, scheme.outlineVariant),
        modifier = modifier
            .heightIn(min = 104.dp)
            .testTag(testTag),
    ) {
        Column(
            modifier = Modifier.padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(7.dp),
        ) {
            Box(
                modifier = Modifier
                    .size(36.dp)
                    .clip(CircleShape)
                    .background(accent.copy(alpha = 0.16f)),
                contentAlignment = Alignment.Center,
            ) {
                Icon(
                    imageVector = icon,
                    contentDescription = null,
                    tint = if (isActive) scheme.onSecondaryContainer else accent,
                    modifier = Modifier.size(19.dp),
                )
            }
            Text(
                text = title,
                style = MaterialTheme.typography.titleSmall,
                color = titleColor,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
            Text(
                text = subtitle,
                style = MaterialTheme.typography.labelSmall,
                color = subColor,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
    }
}
