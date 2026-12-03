package app.ufuq.android.ui.companion

import android.os.SystemClock
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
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
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.VolumeUp
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material.icons.rounded.Pause
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.SkipNext
import androidx.compose.material.icons.rounded.SkipPrevious
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.FilledTonalIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.minimumInteractiveComponentSize
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import kotlinx.coroutines.delay
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.ufuq.android.media.LyricsState
import app.ufuq.android.media.SyncedLyricsClient
import app.ufuq.android.ui.components.AudioWaveformIndicator
import app.ufuq.android.ui.components.LiquidGlassSlider
import app.ufuq.android.ui.components.contrastingContentColor
import app.ufuq.android.ui.components.ensureAccessibleAccent
import app.ufuq.android.ui.components.formatTrackDuration
import app.ufuq.android.ui.theme.LocalUfuqColors

@Composable
fun rememberLiveMediaPositionMs(nowPlaying: CompanionNowPlayingState): Long {
    var positionMs by remember { mutableLongStateOf(0L) }
    val lifecycleOwner = LocalLifecycleOwner.current
    LaunchedEffect(
        nowPlaying.trackKey,
        nowPlaying.isActive,
        nowPlaying.isPlaying,
        nowPlaying.positionMs,
        nowPlaying.updatedAtElapsedMs,
        lifecycleOwner,
    ) {
        if (!nowPlaying.isActive) {
            positionMs = 0L
            return@LaunchedEffect
        }
        lifecycleOwner.repeatOnLifecycle(Lifecycle.State.STARTED) {
            while (true) {
                positionMs = nowPlaying.currentPositionMs(SystemClock.elapsedRealtime())
                if (!nowPlaying.isPlaying) break
                delay(300L)
            }
        }
    }
    return positionMs
}

@Composable
fun FloatingNowPlayingBar(
    media: CompanionNowPlayingState,
    onTogglePlayPause: () -> Unit,
    onSkipNext: () -> Unit,
    onExpand: () -> Unit,
    modifier: Modifier = Modifier,
    animateWaveform: Boolean = true,
) {
    val scheme = MaterialTheme.colorScheme
    val ufuq = LocalUfuqColors.current
    val accent = ensureAccessibleAccent(Color(media.accentArgb), ufuq.isDark)
    val artworkBitmap = remember(media.artwork) { media.artwork?.asImageBitmap() }

    Surface(
        onClick = onExpand,
        shape = RoundedCornerShape(16.dp),
        color = scheme.surfaceContainerHigh,
        border = BorderStroke(1.dp, scheme.outlineVariant),
        modifier = modifier
            .fillMaxWidth()
            .testTag("floating_now_playing_bar"),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            if (artworkBitmap != null) {
                Image(
                    bitmap = artworkBitmap,
                    contentDescription = media.title,
                    contentScale = ContentScale.Crop,
                    modifier = Modifier
                        .size(40.dp)
                        .clip(RoundedCornerShape(10.dp)),
                )
            } else {
                Box(
                    modifier = Modifier
                        .size(40.dp)
                        .clip(RoundedCornerShape(10.dp))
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

            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = media.title,
                    style = MaterialTheme.typography.titleSmall,
                    color = scheme.onSurface,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                Text(
                    text = if (media.isRemoteMac) {
                        listOf(media.artist, "Desktop").filter { it.isNotBlank() }.joinToString(" · ")
                    } else {
                        media.artist
                    },
                    style = MaterialTheme.typography.labelSmall,
                    color = scheme.onSurfaceVariant,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }

            AudioWaveformIndicator(isPlaying = media.isPlaying && animateWaveform, color = accent)

            IconButton(
                onClick = onTogglePlayPause,
                modifier = Modifier
                    .minimumInteractiveComponentSize()
                    .testTag("mini_player_play_pause"),
            ) {
                Icon(
                    imageVector = if (media.isPlaying) Icons.Rounded.Pause else Icons.Rounded.PlayArrow,
                    contentDescription = if (media.isPlaying) "Pause" else "Play",
                    tint = scheme.onSurface,
                )
            }
            IconButton(
                onClick = onSkipNext,
                modifier = Modifier.minimumInteractiveComponentSize(),
            ) {
                Icon(
                    imageVector = Icons.Rounded.SkipNext,
                    contentDescription = "Next track",
                    tint = scheme.onSurfaceVariant,
                )
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun NowPlayingLyricsSheet(
    media: CompanionNowPlayingState,
    lyricsState: LyricsState,
    mediaVolumeFraction: Float,
    onTogglePlayPause: () -> Unit,
    onSkipPrevious: () -> Unit,
    onSkipNext: () -> Unit,
    onSeekTo: (Long) -> Unit,
    onVolumeChange: (Float) -> Unit,
    onDismiss: () -> Unit,
    positionMs: Long? = null,
) {
    val scheme = MaterialTheme.colorScheme
    val ufuq = LocalUfuqColors.current
    val rawAccent = Color(media.accentArgb)
    val accent = ensureAccessibleAccent(rawAccent, ufuq.isDark)
    val onAccentTint = contrastingContentColor(rawAccent)
    val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    val artworkBitmap = remember(media.artwork) { media.artwork?.asImageBitmap() }
    val livePositionMs = positionMs ?: rememberLiveMediaPositionMs(media)

    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = sheetState,
        containerColor = scheme.surfaceContainerLow,
        contentColor = scheme.onSurface,
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 20.dp)
                .navigationBarsPadding(),
            verticalArrangement = Arrangement.spacedBy(14.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(14.dp),
            ) {
                if (artworkBitmap != null) {
                    Image(
                        bitmap = artworkBitmap,
                        contentDescription = media.title,
                        contentScale = ContentScale.Crop,
                        modifier = Modifier
                            .size(72.dp)
                            .clip(RoundedCornerShape(16.dp)),
                    )
                } else {
                    Box(
                        modifier = Modifier
                            .size(72.dp)
                            .clip(RoundedCornerShape(16.dp))
                            .background(scheme.primaryContainer),
                        contentAlignment = Alignment.Center,
                    ) {
                        Icon(
                            imageVector = Icons.Rounded.MusicNote,
                            contentDescription = null,
                            tint = scheme.onPrimaryContainer,
                            modifier = Modifier.size(32.dp),
                        )
                    }
                }
                Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                    Text(
                        text = media.title,
                        style = MaterialTheme.typography.titleLarge,
                        color = scheme.onSurface,
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis,
                    )
                    Text(
                        text = media.artist,
                        style = MaterialTheme.typography.bodyMedium,
                        color = accent,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                    if (media.album.isNotBlank()) {
                        Text(
                            text = media.album,
                            style = MaterialTheme.typography.labelSmall,
                            color = scheme.onSurfaceVariant,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                    }
                }
                AudioWaveformIndicator(isPlaying = media.isPlaying, color = accent)
            }

            Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                val safeDuration = media.durationMs.coerceAtLeast(1L)
                val fraction = (livePositionMs.toFloat() / safeDuration.toFloat()).coerceIn(0f, 1f)
                LiquidGlassSlider(
                    value = fraction,
                    onValueChange = { newFrac -> onSeekTo((newFrac * safeDuration).toLong()) },
                    activeColor = accent,
                    modifier = Modifier.testTag("now_playing_seek_slider"),
                )
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                ) {
                    Text(
                        text = formatTrackDuration(livePositionMs),
                        style = MaterialTheme.typography.labelSmall,
                        color = scheme.onSurfaceVariant,
                    )
                    Text(
                        text = formatTrackDuration(media.durationMs),
                        style = MaterialTheme.typography.labelSmall,
                        color = scheme.onSurfaceVariant,
                    )
                }
            }

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.Center,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                FilledTonalIconButton(
                    onClick = onSkipPrevious,
                    modifier = Modifier.size(52.dp),
                ) {
                    Icon(
                        imageVector = Icons.Rounded.SkipPrevious,
                        contentDescription = "Previous track",
                        modifier = Modifier.size(28.dp),
                    )
                }
                Spacer(Modifier.width(18.dp))
                FilledIconButton(
                    onClick = onTogglePlayPause,
                    shape = CircleShape,
                    colors = IconButtonDefaults.filledIconButtonColors(
                        containerColor = rawAccent,
                        contentColor = onAccentTint,
                    ),
                    modifier = Modifier
                        .size(64.dp)
                        .testTag("sheet_play_pause_button"),
                ) {
                    Icon(
                        imageVector = if (media.isPlaying) Icons.Rounded.Pause else Icons.Rounded.PlayArrow,
                        contentDescription = if (media.isPlaying) "Pause" else "Play",
                        modifier = Modifier.size(34.dp),
                    )
                }
                Spacer(Modifier.width(18.dp))
                FilledTonalIconButton(
                    onClick = onSkipNext,
                    modifier = Modifier.size(52.dp),
                ) {
                    Icon(
                        imageVector = Icons.Rounded.SkipNext,
                        contentDescription = "Next track",
                        modifier = Modifier.size(28.dp),
                    )
                }
            }

            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Icon(
                    imageVector = Icons.AutoMirrored.Rounded.VolumeUp,
                    contentDescription = "Volume",
                    tint = scheme.onSurfaceVariant,
                    modifier = Modifier.size(20.dp),
                )
                LiquidGlassSlider(
                    value = mediaVolumeFraction,
                    onValueChange = onVolumeChange,
                    activeColor = accent,
                    modifier = Modifier
                        .weight(1f)
                        .testTag("now_playing_volume_slider"),
                )
            }

            Surface(
                shape = RoundedCornerShape(20.dp),
                color = scheme.surfaceContainer,
                border = BorderStroke(1.dp, scheme.outlineVariant),
                modifier = Modifier
                    .fillMaxWidth()
                    .heightIn(min = 180.dp, max = 300.dp),
            ) {
                SyncedLyricsViewer(
                    lyricsState = lyricsState,
                    positionMs = livePositionMs,
                    accent = accent,
                    onSeekTo = onSeekTo,
                    modifier = Modifier.padding(16.dp),
                )
            }

            Spacer(Modifier.height(12.dp))
        }
    }
}

@Composable
fun SyncedLyricsViewer(
    lyricsState: LyricsState,
    positionMs: Long,
    accent: Color,
    onSeekTo: (Long) -> Unit,
    modifier: Modifier = Modifier,
) {
    val ufuq = LocalUfuqColors.current
    val scheme = MaterialTheme.colorScheme
    when (lyricsState) {
        LyricsState.Idle -> {
            Box(modifier = modifier.fillMaxWidth(), contentAlignment = Alignment.Center) {
                Text(
                    text = "Start playing music to see synced lyrics",
                    style = MaterialTheme.typography.bodyMedium,
                    color = ufuq.mutedText,
                )
            }
        }

        LyricsState.Loading -> {
            Box(modifier = modifier.fillMaxWidth(), contentAlignment = Alignment.Center) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    CircularProgressIndicator(
                        color = accent,
                        strokeWidth = 2.dp,
                        modifier = Modifier.size(18.dp),
                    )
                    Text(
                        text = "Loading synced lyrics…",
                        style = MaterialTheme.typography.bodyMedium,
                        color = ufuq.mutedText,
                    )
                }
            }
        }

        is LyricsState.Unavailable -> {
            Box(modifier = modifier.fillMaxWidth(), contentAlignment = Alignment.Center) {
                Text(
                    text = lyricsState.reason,
                    style = MaterialTheme.typography.bodyMedium,
                    color = ufuq.mutedText,
                )
            }
        }

        is LyricsState.Plain -> {
            LazyColumn(
                modifier = modifier.fillMaxWidth(),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                itemsIndexed(lyricsState.lines) { _, line ->
                    Text(
                        text = line,
                        style = MaterialTheme.typography.bodyLarge,
                        color = scheme.onSurface.copy(alpha = 0.85f),
                    )
                }
            }
        }

        is LyricsState.Synced -> {
            val activeIdx = SyncedLyricsClient.activeLineIndex(lyricsState.lines, positionMs)
            val listState = rememberLazyListState()

            LaunchedEffect(activeIdx) {
                if (activeIdx >= 0) {
                    listState.animateScrollToItem((activeIdx - 1).coerceAtLeast(0))
                }
            }

            LazyColumn(
                state = listState,
                modifier = modifier.fillMaxWidth(),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                itemsIndexed(lyricsState.lines) { idx, line ->
                    val isActive = idx == activeIdx
                    val isPast = activeIdx >= 0 && idx < activeIdx
                    val lineColor = when {
                        isActive -> scheme.onSurface
                        isPast -> accent.copy(alpha = 0.72f)
                        else -> ufuq.mutedText.copy(alpha = 0.72f)
                    }
                    Text(
                        text = line.text,
                        style = if (isActive) {
                            MaterialTheme.typography.titleLarge.copy(
                                fontWeight = FontWeight.Bold,
                                fontSize = 20.sp,
                                lineHeight = 26.sp,
                            )
                        } else {
                            MaterialTheme.typography.bodyLarge
                        },
                        color = lineColor,
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 48.dp)
                            .clip(RoundedCornerShape(8.dp))
                            .clickable { onSeekTo(line.timestampMs) }
                            .padding(vertical = 8.dp),
                    )
                }
            }
        }
    }
}
