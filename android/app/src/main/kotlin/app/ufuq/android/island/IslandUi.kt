package app.ufuq.android.island

import android.provider.Settings
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.ContentTransform
import androidx.compose.animation.SizeTransform
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.VisibilityThreshold
import androidx.compose.animation.core.snap
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.animation.core.updateTransition
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.scaleOut
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutVertically
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.gestures.detectVerticalDragGestures
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.TransformOrigin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.semantics.CustomAccessibilityAction
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.customActions
import androidx.compose.ui.semantics.dismiss
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.setProgress
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.ufuq.android.R
import app.ufuq.android.media.MediaFormat
import app.ufuq.core.PeekEvent
import app.ufuq.core.UsageLevel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.launch
import kotlin.math.roundToInt

/** The island is always black, like the camera it wraps, so these do not follow the theme (spec: android.* tokens). */
object IslandColors {
    val Black = Color(0xFF000000)
    val CardSurface = Color(0xFF0E1310)
    val CardSurfaceWarning = Color(0xFF15120A)
    val CardSurfaceCritical = Color(0xFF180C0C)
    val Track = Color(0xFF222B26)
    val Accent = Color(0xFFA8D8B9)
    val OnAccent = Color(0xFF0F3D25)
    val Ink = Color(0xFFF3F6F3)
    val Ink2 = Color(0xFFA1A7A3)
    val Icon = Color(0xFFC9CFC9)
    val Amber = Color(0xFFFFB340)
    val Red = Color(0xFFFF6B5E)
    val Divider = Color(0xFF1C211E)
    val ShellBorderTop = Color.White.copy(alpha = 0.14f)
    val ShellBorderBottom = Color.White.copy(alpha = 0.05f)

    /** Label ink on the active track: dark green on mint, black on amber and red (each at least 4.5:1). */
    fun onTone(level: UsageLevel): Color = if (level == UsageLevel.NORMAL) OnAccent else Black

    fun tone(level: UsageLevel): Color = when (level) {
        UsageLevel.NORMAL -> Accent
        UsageLevel.WARNING -> Amber
        UsageLevel.CRITICAL -> Red
    }
}

/** Reduce motion: the system's animator scale is 0. Then the island cross-fades instead of morphing. */
val LocalReduceMotion = compositionLocalOf { false }

@Composable
fun rememberReduceMotion(): Boolean {
    val context = LocalContext.current
    return remember {
        runCatching {
            Settings.Global.getFloat(context.contentResolver, Settings.Global.ANIMATOR_DURATION_SCALE, 1f) == 0f
        }.getOrDefault(false)
    }
}

/** What the overlay shows. */
sealed interface IslandMode {
    data object Collapsed : IslandMode
    data class Peek(val event: PeekEvent) : IslandMode
    data object Expanded : IslandMode
}

private val IslandFont = FontFamily.SansSerif

/** The round button; its label is its only accessible text. */
@Composable
fun IslandButton(icon: IslandIcon, label: String, onClick: () -> Unit, modifier: Modifier = Modifier, tonal: Boolean = true) {
    // 48 dp touch target; the drawn circle is 40 dp. Mint when the row has live data, dark otherwise.
    Box(
        modifier
            .size(48.dp)
            .clip(CircleShape)
            .clickable(onClickLabel = label, role = Role.Button, onClick = onClick)
            .semantics { contentDescription = label },
        contentAlignment = Alignment.Center,
    ) {
        Box(Modifier.size(40.dp).clip(CircleShape).background(if (tonal) IslandColors.Accent else IslandColors.Track), contentAlignment = Alignment.Center) {
            Icon(IslandIcons.of(icon), contentDescription = null, tint = if (tonal) IslandColors.OnAccent else IslandColors.Ink, modifier = Modifier.size(20.dp))
        }
    }
}

/**
 * The expanded island: container-free pitch-black OLED Monolith cards anchored near the camera
 * cutout (Prayer, AI Usage, Media, Activity), horizontally swipeable with next-card peek and
 * swipe-up dismiss. All cards remain composed in the scroll row so TalkBack navigates cleanly.
 */
@Composable
fun ExpandedIsland(
    pages: List<IslandPageModel>,
    onAction: (ButtonAction) -> Unit,
    onDismiss: () -> Unit,
    modifier: Modifier = Modifier,
    onInteract: () -> Unit = {},
    onSeek: (Float) -> Unit = {},
) {
    val interact by rememberUpdatedState(onInteract)
    val close = stringResource(R.string.island_close)
    val dismissNow by rememberUpdatedState(onDismiss)
    val scrollState = rememberScrollState()
    val density = LocalDensity.current

    Box(
        modifier
            .fillMaxWidth()
            // A swipe up closes it; TalkBack users get the same as a custom action.
            .pointerInput(Unit) {
                var total = 0f
                detectVerticalDragGestures(
                    onDragStart = { total = 0f },
                    onDragEnd = { if (total < -48.dp.toPx()) dismissNow() },
                ) { _, drag -> total += drag }
            }
            .semantics { customActions = listOf(CustomAccessibilityAction(close) { dismissNow(); true }) },
    ) {
        if (pages.size <= 1) {
            pages.firstOrNull()?.let { single ->
                IslandRow(
                    single,
                    onAction = { interact(); onAction(it) },
                    onSeek = { interact(); onSeek(it) },
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        } else {
            BoxWithConstraints(modifier = Modifier.fillMaxWidth()) {
                val cardSpacing = 10.dp
                val nextCardPeek = 22.dp
                val cardWidth = (maxWidth - nextCardPeek).coerceAtLeast(220.dp)
                val stepPx = with(density) { (cardWidth + cardSpacing).toPx() }
                val activeIndex by remember(pages.size, stepPx) {
                    derivedStateOf {
                        if (stepPx <= 0f) 0
                        else (scrollState.value / stepPx).roundToInt().coerceIn(0, (pages.size - 1).coerceAtLeast(0))
                    }
                }

                // Snap gently to the nearest card once horizontal scrolling settles.
                LaunchedEffect(scrollState.isScrollInProgress, pages.size, stepPx) {
                    if (!scrollState.isScrollInProgress && stepPx > 0f && pages.size > 1) {
                        val target = (activeIndex * stepPx).roundToInt().coerceIn(0, scrollState.maxValue)
                        if (kotlin.math.abs(scrollState.value - target) > 2) {
                            interact()
                            scrollState.animateScrollTo(target)
                        }
                    }
                }

                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .horizontalScroll(scrollState),
                    horizontalArrangement = Arrangement.spacedBy(cardSpacing),
                ) {
                    pages.forEach { page ->
                        IslandRow(
                            page,
                            onAction = { interact(); onAction(it) },
                            onSeek = { interact(); onSeek(it) },
                            modifier = Modifier.width(cardWidth),
                        )
                    }
                }
            }
        }
    }
}

/** One standalone Monolith Bento card in the expanded island. */
@Composable
fun IslandRow(page: IslandPageModel, onAction: (ButtonAction) -> Unit, onSeek: (Float) -> Unit, modifier: Modifier = Modifier) {
    val model = page.slider
    val seek = model.seek
    val setProgressLabel = stringResource(R.string.island_seek_action)
    var dragFraction by remember { mutableStateOf<Float?>(null) }
    val fraction = (dragFraction ?: model.fraction).coerceIn(0f, 1f)
    val commit by rememberUpdatedState(onSeek)
    val toneColor = IslandColors.tone(model.level)
    val cardBackground = when {
        !page.showBar -> IslandColors.Black
        model.level == UsageLevel.CRITICAL -> IslandColors.CardSurfaceCritical
        model.level == UsageLevel.WARNING -> IslandColors.CardSurfaceWarning
        else -> IslandColors.Black
    }
    val topRim = when {
        page.showBar && model.level != UsageLevel.NORMAL -> toneColor.copy(alpha = 0.38f)
        else -> Color.White.copy(alpha = 0.18f)
    }
    val bottomRim = when {
        page.showBar && model.level != UsageLevel.NORMAL -> toneColor.copy(alpha = 0.12f)
        else -> Color.White.copy(alpha = 0.05f)
    }
    val cardShape = RoundedCornerShape(26.dp)
    val dragged = dragFraction?.let { f -> seek?.let { MediaFormat.clock((f * it.durationMs).toLong()) } }

    Box(
        modifier
            .clip(cardShape)
            .background(cardBackground)
            .border(1.dp, Brush.verticalGradient(listOf(topRim, bottomRim)), cardShape)
            .padding(horizontal = 16.dp, vertical = 14.dp),
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Column(
                modifier = Modifier
                    .weight(1f)
                    .clearAndSetSemantics {
                        contentDescription = model.description
                        if (model.stateText.isNotBlank()) stateDescription = model.stateText
                        if (page.showBar) {
                            if (seek != null) {
                                // Compose has no Slider role: range info + setProgress is what makes TalkBack say "adjustable".
                                progressBarRangeInfo = ProgressBarRangeInfo(fraction, 0f..1f, seek.steps)
                                setProgress(label = setProgressLabel) { target -> commit(target.coerceIn(0f, 1f)); true }
                            } else {
                                progressBarRangeInfo = ProgressBarRangeInfo(fraction, 0f..1f)
                            }
                        }
                    },
            ) {
                when {
                    !page.showBar -> MessageMonolithContent(model)
                    page.id == IslandPageId.PRAYER -> PrayerMonolithContent(model, toneColor, fraction, page.footnote)
                    page.id == IslandPageId.AI_USAGE -> AiMonolithContent(model, toneColor, fraction, page.footnote)
                    page.id == IslandPageId.MEDIA -> MediaMonolithContent(
                        model = model,
                        toneColor = toneColor,
                        fraction = fraction,
                        draggedClock = dragged,
                        seek = seek,
                        onDrag = if (seek != null) {
                            { f, done -> if (done) { commit(f); dragFraction = null } else dragFraction = f }
                        } else {
                            null
                        },
                        onDragCancel = { dragFraction = null },
                        footnote = page.footnote,
                    )
                    else -> ActivityMonolithContent(model, toneColor, fraction, page.footnote)
                }
            }
            Spacer(Modifier.width(12.dp))
            IslandButton(page.buttonIcon, page.buttonLabel, onClick = { onAction(page.buttonAction) }, tonal = page.showBar)
        }
    }
}

@Composable
private fun PrayerMonolithContent(
    model: SliderModel,
    toneColor: Color,
    fraction: Float,
    footnote: String?,
) {
    val countdown = model.secondary ?: model.label
    val subtitle = listOfNotNull(model.label.takeIf { it.isNotBlank() }, model.trailing?.takeIf { it.isNotBlank() })
        .joinToString(" · ")
    Column {
        Text(
            text = countdown,
            color = IslandColors.Ink,
            fontFamily = IslandFont,
            fontSize = 30.sp,
            lineHeight = 33.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            style = TabularNums,
        )
        Spacer(Modifier.height(2.dp))
        Text(
            text = subtitle,
            color = toneColor,
            fontFamily = IslandFont,
            fontSize = 12.5.sp,
            lineHeight = 16.sp,
            fontWeight = FontWeight.Medium,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            style = TabularNums,
        )
        Spacer(Modifier.height(10.dp))
        HorizonTrack(fraction = fraction, toneColor = toneColor)
        footnote?.let {
            Spacer(Modifier.height(6.dp))
            Text(
                text = it,
                color = IslandColors.Ink2,
                fontFamily = IslandFont,
                fontSize = 11.5.sp,
                lineHeight = 15.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                style = TabularNums,
            )
        }
    }
}

@Composable
private fun AiMonolithContent(
    model: SliderModel,
    toneColor: Color,
    fraction: Float,
    footnote: String?,
) {
    val headline = model.secondary ?: ""
    Column {
        Row(
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                text = headline,
                color = IslandColors.Ink,
                fontFamily = IslandFont,
                fontSize = 30.sp,
                lineHeight = 33.sp,
                fontWeight = FontWeight.Bold,
                maxLines = 1,
                style = TabularNums,
            )
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = model.label,
                    color = IslandColors.Ink,
                    fontFamily = IslandFont,
                    fontSize = 14.sp,
                    lineHeight = 18.sp,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                model.trailing?.let { meta ->
                    Text(
                        text = meta,
                        color = if (model.level == UsageLevel.NORMAL) IslandColors.Ink2 else toneColor,
                        fontFamily = IslandFont,
                        fontSize = 12.sp,
                        lineHeight = 16.sp,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        style = TabularNums,
                    )
                }
            }
        }
        Spacer(Modifier.height(10.dp))
        SegmentedTelemetryBar(fraction = fraction, toneColor = toneColor)
        footnote?.let {
            Spacer(Modifier.height(6.dp))
            Text(
                text = it,
                color = IslandColors.Ink2,
                fontFamily = IslandFont,
                fontSize = 11.5.sp,
                lineHeight = 15.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                style = TabularNums,
            )
        }
    }
}

@Composable
private fun MediaMonolithContent(
    model: SliderModel,
    toneColor: Color,
    fraction: Float,
    draggedClock: String?,
    seek: SeekSpec?,
    onDrag: ((Float, Boolean) -> Unit)?,
    onDragCancel: () -> Unit,
    footnote: String?,
) {
    val elapsed = draggedClock ?: model.secondary
    val total = model.trailing
    val clockLine = listOfNotNull(elapsed, total).joinToString(" / ")
    Column {
        Row(
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Box(
                modifier = Modifier
                    .size(40.dp)
                    .clip(RoundedCornerShape(12.dp))
                    .background(
                        Brush.linearGradient(
                            listOf(toneColor.copy(alpha = 0.28f), IslandColors.Track),
                        ),
                    )
                    .border(0.8.dp, Color.White.copy(alpha = 0.14f), RoundedCornerShape(12.dp)),
                contentAlignment = Alignment.Center,
            ) {
                Icon(
                    imageVector = IslandIcons.of(IslandIcon.PLAY),
                    contentDescription = null,
                    tint = toneColor,
                    modifier = Modifier.size(18.dp),
                )
            }
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = model.label,
                    color = IslandColors.Ink,
                    fontFamily = IslandFont,
                    fontSize = 15.sp,
                    lineHeight = 19.sp,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                if (clockLine.isNotBlank()) {
                    Text(
                        text = clockLine,
                        color = IslandColors.Ink2,
                        fontFamily = IslandFont,
                        fontSize = 12.sp,
                        lineHeight = 16.sp,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        style = TabularNums,
                    )
                }
            }
        }
        Spacer(Modifier.height(6.dp))
        ProgressLine(
            fraction = fraction,
            level = model.level,
            showThumb = seek != null,
            onDrag = onDrag,
            onDragCancel = onDragCancel,
        )
        footnote?.let {
            Spacer(Modifier.height(4.dp))
            Text(
                text = it,
                color = IslandColors.Ink2,
                fontFamily = IslandFont,
                fontSize = 11.5.sp,
                lineHeight = 15.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                style = TabularNums,
            )
        }
    }
}

@Composable
private fun ActivityMonolithContent(
    model: SliderModel,
    toneColor: Color,
    fraction: Float,
    footnote: String?,
) {
    val value = model.secondary ?: model.label
    val subtitle = if (model.secondary != null) {
        listOfNotNull(model.label.takeIf { it.isNotBlank() }, model.trailing?.takeIf { it.isNotBlank() }).joinToString(" · ")
    } else {
        model.trailing ?: ""
    }
    Column {
        Text(
            text = value,
            color = IslandColors.Ink,
            fontFamily = IslandFont,
            fontSize = 24.sp,
            lineHeight = 28.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            style = TabularNums,
        )
        if (subtitle.isNotBlank()) {
            Spacer(Modifier.height(2.dp))
            Text(
                text = subtitle,
                color = IslandColors.Ink2,
                fontFamily = IslandFont,
                fontSize = 12.5.sp,
                lineHeight = 16.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                style = TabularNums,
            )
        }
        Spacer(Modifier.height(10.dp))
        HorizonTrack(fraction = fraction, toneColor = toneColor)
        footnote?.let {
            Spacer(Modifier.height(6.dp))
            Text(
                text = it,
                color = IslandColors.Ink2,
                fontFamily = IslandFont,
                fontSize = 11.5.sp,
                lineHeight = 15.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                style = TabularNums,
            )
        }
    }
}

@Composable
private fun MessageMonolithContent(model: SliderModel) {
    val heading = model.secondary ?: model.label
    val detail = if (model.secondary != null) model.label else null
    Column {
        Text(
            text = heading,
            color = IslandColors.Ink2,
            fontFamily = IslandFont,
            fontSize = 12.sp,
            lineHeight = 16.sp,
            fontWeight = FontWeight.SemiBold,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
        )
        if (!detail.isNullOrBlank()) {
            Spacer(Modifier.height(3.dp))
            Text(
                text = detail,
                color = IslandColors.Ink,
                fontFamily = IslandFont,
                fontSize = 15.sp,
                lineHeight = 20.sp,
                fontWeight = FontWeight.Medium,
                maxLines = 2,
                overflow = TextOverflow.Ellipsis,
            )
        }
    }
}

@Composable
private fun HorizonTrack(fraction: Float, toneColor: Color) {
    val clamped = fraction.coerceIn(0f, 1f)
    Canvas(
        modifier = Modifier
            .fillMaxWidth()
            .height(12.dp),
    ) {
        val cy = size.height / 2f
        val railHeight = 2.dp.toPx()
        val fillHeight = 3.dp.toPx()
        val dotRadius = 4.dp.toPx()
        val haloRadius = 8.dp.toPx()
        val markerX = (size.width * clamped).coerceIn(dotRadius, (size.width - dotRadius).coerceAtLeast(dotRadius))

        drawRoundRect(
            color = IslandColors.Track,
            topLeft = Offset(0f, cy - railHeight / 2f),
            size = Size(size.width, railHeight),
            cornerRadius = CornerRadius(railHeight / 2f),
        )
        if (clamped > 0f) {
            drawRoundRect(
                color = toneColor,
                topLeft = Offset(0f, cy - fillHeight / 2f),
                size = Size(markerX, fillHeight),
                cornerRadius = CornerRadius(fillHeight / 2f),
            )
        }
        drawCircle(
            color = toneColor.copy(alpha = 0.28f),
            radius = haloRadius,
            center = Offset(markerX, cy),
        )
        drawCircle(
            color = toneColor,
            radius = dotRadius,
            center = Offset(markerX, cy),
        )
    }
}

@Composable
private fun SegmentedTelemetryBar(fraction: Float, toneColor: Color, segments: Int = 14) {
    val clamped = fraction.coerceIn(0f, 1f)
    val filledCount = (clamped * segments).roundToInt().coerceIn(0, segments)
    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(3.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        repeat(segments) { index ->
            val filled = index < filledCount
            Box(
                modifier = Modifier
                    .weight(1f)
                    .height(if (filled) 8.dp else 6.dp)
                    .clip(RoundedCornerShape(3.dp))
                    .background(if (filled) toneColor else IslandColors.Track),
            )
        }
    }
}

private val TabularNums = androidx.compose.ui.text.TextStyle(fontFeatureSettings = "tnum")

/**
 * A 7 dp capsule progress bar: filled part in the row's tone (amber and red always come with the % in text).
 * Draggable when [onDrag] is set; the touch strip is then 24 dp tall. Hidden from TalkBack: the
 * row's text node carries the progress and the seek action.
 */
@Composable
private fun ProgressLine(
    fraction: Float,
    level: UsageLevel,
    modifier: Modifier = Modifier,
    showThumb: Boolean = false,
    onDrag: ((Float, Boolean) -> Unit)? = null,
    onDragCancel: () -> Unit = {},
) {
    val drag by rememberUpdatedState(onDrag)
    val cancelDrag by rememberUpdatedState(onDragCancel)
    val toneColor = IslandColors.tone(level)
    val clamped = fraction.coerceIn(0f, 1f)
    Box(
        modifier
            .fillMaxWidth()
            .height(if (onDrag != null) 24.dp else 14.dp)
            .then(
                if (onDrag != null) {
                    Modifier
                        .pointerInput(Unit) {
                            detectTapGestures { offset -> drag?.invoke((offset.x / size.width).coerceIn(0f, 1f), true) }
                        }
                        .pointerInput(Unit) {
                            var last = 0f
                            detectHorizontalDragGestures(
                                onDragStart = { offset -> last = (offset.x / size.width).coerceIn(0f, 1f); drag?.invoke(last, false) },
                                onDragEnd = { drag?.invoke(last, true) },
                                onDragCancel = { cancelDrag() },
                            ) { change, _ ->
                                change.consume()
                                last = (change.position.x / size.width).coerceIn(0f, 1f)
                                drag?.invoke(last, false)
                            }
                        }
                } else {
                    Modifier
                },
            )
            .drawWithCache {
                val barHeight = 7.dp.toPx()
                val barTop = (size.height - barHeight) / 2f
                val corner = CornerRadius(barHeight / 2f, barHeight / 2f)
                val fillWidth = size.width * clamped
                val fillBrush = Brush.horizontalGradient(
                    colors = listOf(toneColor.copy(alpha = 0.78f), toneColor),
                    startX = 0f,
                    endX = fillWidth.coerceAtLeast(1f),
                )
                val thumbDiameter = 11.dp.toPx()
                val thumbRadius = thumbDiameter / 2f
                val thumbBorderPx = 2.dp.toPx()
                val thumbBorderStyle = Stroke(width = thumbBorderPx)
                val thumbCenterX = ((size.width - thumbDiameter) * clamped).coerceAtLeast(0f) + thumbRadius
                val cy = size.height / 2f

                onDrawBehind {
                    drawRoundRect(
                        color = IslandColors.Track,
                        topLeft = Offset(0f, barTop),
                        size = Size(size.width, barHeight),
                        cornerRadius = corner,
                    )
                    if (clamped > 0f && fillWidth > 0f) {
                        drawRoundRect(
                            brush = fillBrush,
                            topLeft = Offset(0f, barTop),
                            size = Size(fillWidth, barHeight),
                            cornerRadius = corner,
                        )
                    }
                    if (showThumb) {
                        drawCircle(
                            color = Color.White,
                            radius = thumbRadius,
                            center = Offset(thumbCenterX, cy),
                        )
                        drawCircle(
                            color = toneColor,
                            radius = thumbRadius - thumbBorderPx / 2f,
                            center = Offset(thumbCenterX, cy),
                            style = thumbBorderStyle,
                        )
                    }
                }
            }
            .clearAndSetSemantics { },
    )
}

/** The collapsed pill: prayer on the left, the right wing on the other side of the camera gap. */
@Composable
fun IslandPill(
    pill: PillModel,
    gapDp: Int,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    placement: IslandGeometry.Placement = IslandGeometry.Placement(IslandGeometry.PILL_PADDING_DP, IslandGeometry.DEFAULT_PILL_DP),
) {
    val expand = stringResource(R.string.island_expand)
    // The touch target is at least 48 dp tall and starts at the screen edge; the pill drawn in it
    // is centred on the camera hole. Text is fixed at 12 sp so the pill keeps hugging the camera at
    // large font sizes; TalkBack reads the full sentence from the description.
    Box(
        modifier
            .defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
            .clickable(onClickLabel = expand, role = Role.Button, onClick = onClick)
            .semantics { contentDescription = pill.description },
        contentAlignment = Alignment.TopCenter,
    ) {
        val density = LocalDensity.current
        val fixed = with(density) { 12.dp.toSp() }
        Row(
            Modifier
                .padding(top = placement.topDp.dp)
                .width(IntrinsicSize.Max)
                .height(placement.heightDp.dp)
                .clip(RoundedCornerShape(percent = 50))
                .background(IslandColors.Black)
                .border(0.8.dp, IslandColors.ShellBorderTop, RoundedCornerShape(percent = 50))
                .padding(horizontal = 10.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Box(Modifier.weight(1f).defaultMinSize(minWidth = 28.dp), contentAlignment = Alignment.CenterStart) {
                Text(pill.left, color = Color.White, fontFamily = IslandFont, fontSize = fixed, fontWeight = FontWeight.SemiBold, maxLines = 1, style = androidx.compose.ui.text.TextStyle(fontFeatureSettings = "tnum"))
            }
            Spacer(Modifier.width(if (gapDp > 0) gapDp.dp else 8.dp))
            Box(Modifier.weight(1f).defaultMinSize(minWidth = 28.dp), contentAlignment = Alignment.CenterEnd) {
                Text(pill.right, color = IslandColors.tone(pill.rightLevel), fontFamily = IslandFont, fontSize = fixed, fontWeight = FontWeight.SemiBold, maxLines = 1, style = androidx.compose.ui.text.TextStyle(fontFeatureSettings = "tnum"))
            }
        }
    }
}

/** A peek: one alert, auto-dismissed by the queue after 6 s; touch-and-hold keeps it. */
@Composable
fun IslandPeek(event: PeekEvent, onDismiss: () -> Unit, onHold: (Boolean) -> Unit, modifier: Modifier = Modifier) {
    val dismiss = stringResource(R.string.island_dismiss)
    val critical = event.priority == PeekEvent.Priority.CRITICAL
    val holdNow by rememberUpdatedState(onHold)
    val dismissNow by rememberUpdatedState(onDismiss)
    Column(
        modifier
            .fillMaxWidth()
            .defaultMinSize(minHeight = 72.dp)
            .clip(RoundedCornerShape(28.dp))
            .background(IslandColors.Black)
            .border(
                width = 1.dp,
                brush = Brush.verticalGradient(listOf(IslandColors.ShellBorderTop, IslandColors.ShellBorderBottom)),
                shape = RoundedCornerShape(28.dp),
            )
            .pointerInput(Unit) {
                detectTapGestures(
                    onPress = { holdNow(true); tryAwaitRelease(); holdNow(false) },
                    onTap = { dismissNow() },
                )
            }
            .semantics(mergeDescendants = true) {
                contentDescription = event.announcement
                liveRegion = if (critical) LiveRegionMode.Assertive else LiveRegionMode.Polite
                role = Role.Button
                onClick(dismiss) { dismissNow(); true }
            }
            .padding(horizontal = 22.dp, vertical = 14.dp),
        verticalArrangement = Arrangement.Center,
    ) {
        Text(event.title, color = Color.White, fontFamily = IslandFont, fontSize = 17.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
        Text(event.message, color = IslandColors.Ink2, fontFamily = IslandFont, fontSize = 14.sp, maxLines = 2, overflow = TextOverflow.Ellipsis)
    }
}

/**
 * Everything the overlay window draws. Switching mode morphs with an elastic jelly spring
 * (squash-and-stretch + bouncy size transform); with Reduce motion it is a plain cross-fade.
 */
@Composable
fun IslandContent(
    mode: IslandMode,
    pill: PillModel?,
    pages: List<IslandPageModel>,
    gapDp: Int,
    onPillClick: () -> Unit,
    onAction: (ButtonAction) -> Unit,
    onClose: () -> Unit,
    onPeekDismiss: () -> Unit,
    onPeekHold: (Boolean) -> Unit,
    modifier: Modifier = Modifier,
    onInteract: () -> Unit = {},
    reduceMotion: Boolean = LocalReduceMotion.current,
    onSeek: (Float) -> Unit = {},
    placement: IslandGeometry.Placement = IslandGeometry.Placement(IslandGeometry.PILL_PADDING_DP, IslandGeometry.DEFAULT_PILL_DP),
    onTransitionSettled: (IslandMode) -> Unit = {},
) {
    val transition = updateTransition(targetState = mode, label = "island")
    val settledCallback by rememberUpdatedState(onTransitionSettled)
    val jellyScaleX = remember { Animatable(1f) }
    val jellyScaleY = remember { Animatable(1f) }

    LaunchedEffect(mode, reduceMotion) {
        if (reduceMotion) {
            jellyScaleX.snapTo(1f)
            jellyScaleY.snapTo(1f)
            return@LaunchedEffect
        }
        val expanding = mode != IslandMode.Collapsed
        if (expanding) {
            // Stretch wide quickly while height lags & overshoots like liquid jelly.
            jellyScaleX.snapTo(0.84f)
            jellyScaleY.snapTo(0.76f)
            coroutineScope {
                launch {
                    jellyScaleX.animateTo(
                        1f,
                        spring(dampingRatio = 0.56f, stiffness = 430f),
                    )
                }
                launch {
                    jellyScaleY.animateTo(
                        1f,
                        spring(dampingRatio = 0.50f, stiffness = 340f),
                    )
                }
            }
        } else {
            // Subtle horizontal squish & rebound when collapsing back into the camera pill.
            jellyScaleX.snapTo(1.12f)
            jellyScaleY.snapTo(0.88f)
            coroutineScope {
                launch {
                    jellyScaleX.animateTo(
                        1f,
                        spring(dampingRatio = 0.50f, stiffness = 460f),
                    )
                }
                launch {
                    jellyScaleY.animateTo(
                        1f,
                        spring(dampingRatio = 0.54f, stiffness = 420f),
                    )
                }
            }
        }
    }

    LaunchedEffect(transition.isRunning, transition.currentState, transition.targetState) {
        if (!transition.isRunning && transition.currentState == transition.targetState) {
            settledCallback(transition.targetState)
        }
    }

    transition.AnimatedContent(
        modifier = modifier.graphicsLayer {
            scaleX = jellyScaleX.value
            scaleY = jellyScaleY.value
            transformOrigin = TransformOrigin(0.5f, 0f)
        },
        contentKey = { it::class },
        transitionSpec = {
            if (reduceMotion) {
                ContentTransform(
                    fadeIn(tween(150)),
                    fadeOut(tween(150)),
                    sizeTransform = SizeTransform(clip = false) { _, _ -> snap() },
                )
            } else {
                val enter = fadeIn(tween(160, delayMillis = 35)) +
                    scaleIn(
                        animationSpec = spring(dampingRatio = 0.62f, stiffness = 390f),
                        initialScale = 0.68f,
                        transformOrigin = TransformOrigin(0.5f, 0f),
                    ) +
                    slideInVertically(
                        animationSpec = spring(dampingRatio = 0.64f, stiffness = 380f),
                        initialOffsetY = { -it / 5 },
                    )
                val exit = fadeOut(tween(110)) +
                    scaleOut(
                        animationSpec = spring(dampingRatio = 0.78f, stiffness = 520f),
                        targetScale = 0.62f,
                        transformOrigin = TransformOrigin(0.5f, 0f),
                    ) +
                    slideOutVertically(
                        animationSpec = spring(dampingRatio = 0.78f, stiffness = 520f),
                        targetOffsetY = { -it / 6 },
                    )
                ContentTransform(
                    targetContentEnter = enter,
                    initialContentExit = exit,
                    sizeTransform = SizeTransform(clip = false) { _, _ ->
                        spring(
                            dampingRatio = 0.62f,
                            stiffness = 360f,
                            visibilityThreshold = IntSize.VisibilityThreshold,
                        )
                    },
                )
            }
        },
        contentAlignment = Alignment.TopCenter,
    ) { target ->
        when (target) {
            IslandMode.Collapsed -> if (pill != null) IslandPill(pill, gapDp, onPillClick, placement = placement)
            is IslandMode.Peek -> IslandPeek(target.event, onPeekDismiss, onPeekHold)
            IslandMode.Expanded -> ExpandedIsland(pages, onAction, onClose, onInteract = onInteract, onSeek = onSeek)
        }
    }
}

@Composable
fun ProvideIslandMotion(content: @Composable () -> Unit) {
    CompositionLocalProvider(LocalReduceMotion provides rememberReduceMotion(), content = content)
}
