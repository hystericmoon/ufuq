package app.ufuq.android.ui.components

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.FilledTonalIconButton
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.SegmentedButton
import androidx.compose.material3.SegmentedButtonDefaults
import androidx.compose.material3.SingleChoiceSegmentedButtonRow
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.PathEffect
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import app.ufuq.android.ui.theme.LocalUfuqColors

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun UfuqSegmentedPill(
    options: List<String>,
    selectedIndex: Int,
    onSelect: (Int) -> Unit,
    modifier: Modifier = Modifier,
    testTagPrefix: String = "segment",
) {
    val safeIndex = selectedIndex.coerceIn(0, (options.size - 1).coerceAtLeast(0))
    SingleChoiceSegmentedButtonRow(
        modifier = modifier.fillMaxWidth(),
    ) {
        options.forEachIndexed { idx, label ->
            SegmentedButton(
                shape = SegmentedButtonDefaults.itemShape(index = idx, count = options.size),
                onClick = { onSelect(idx) },
                selected = idx == safeIndex,
                icon = {},
                modifier = Modifier.testTag("${testTagPrefix}_$idx"),
            ) {
                Text(
                    text = label,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        }
    }
}

data class UfuqFilterOption<T>(
    val value: T,
    val label: String,
    val testTag: String? = null,
)

@Composable
fun <T> UfuqPillFilterRow(
    options: List<UfuqFilterOption<T>>,
    selected: T,
    onSelect: (T) -> Unit,
    modifier: Modifier = Modifier,
    activeColor: Color = MaterialTheme.colorScheme.primary,
) {
    val scheme = MaterialTheme.colorScheme
    Row(
        modifier = modifier
            .fillMaxWidth()
            .horizontalScroll(rememberScrollState()),
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        options.forEach { option ->
            val isSelected = option.value == selected
            FilterChip(
                selected = isSelected,
                onClick = { onSelect(option.value) },
                label = { Text(option.label, maxLines = 1) },
                colors = FilterChipDefaults.filterChipColors(
                    selectedContainerColor = if (activeColor == scheme.tertiary) {
                        scheme.tertiaryContainer
                    } else {
                        scheme.secondaryContainer
                    },
                    selectedLabelColor = if (activeColor == scheme.tertiary) {
                        scheme.onTertiaryContainer
                    } else {
                        scheme.onSecondaryContainer
                    },
                    selectedLeadingIconColor = if (activeColor == scheme.tertiary) {
                        scheme.onTertiaryContainer
                    } else {
                        scheme.onSecondaryContainer
                    },
                ),
                modifier = if (option.testTag != null) Modifier.testTag(option.testTag) else Modifier,
            )
        }
    }
}

@Composable
fun UfuqCapsuleButton(
    label: String?,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    icon: ImageVector? = null,
    contentDescription: String? = label,
    primary: Boolean = true,
    accentColor: Color = MaterialTheme.colorScheme.primary,
    enabled: Boolean = true,
) {
    val scheme = MaterialTheme.colorScheme

    if (label == null && icon != null) {
        FilledTonalIconButton(
            onClick = onClick,
            enabled = enabled,
            modifier = modifier.size(48.dp),
        ) {
            Icon(
                imageVector = icon,
                contentDescription = contentDescription,
                modifier = Modifier.size(20.dp),
            )
        }
        return
    }

    if (primary) {
        val contentColor = when (accentColor) {
            scheme.primary -> scheme.onPrimary
            scheme.tertiary -> scheme.onTertiary
            scheme.error -> scheme.onError
            else -> contrastingContentColor(accentColor)
        }
        Button(
            onClick = onClick,
            enabled = enabled,
            colors = ButtonDefaults.buttonColors(
                containerColor = accentColor,
                contentColor = contentColor,
            ),
            contentPadding = PaddingValues(horizontal = 20.dp, vertical = 12.dp),
            modifier = modifier.heightIn(min = 48.dp),
        ) {
            if (icon != null) {
                Icon(
                    imageVector = icon,
                    contentDescription = null,
                    modifier = Modifier.size(18.dp),
                )
                Spacer(Modifier.width(8.dp))
            }
            if (label != null) {
                Text(
                    text = label,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        }
    } else {
        FilledTonalButton(
            onClick = onClick,
            enabled = enabled,
            contentPadding = PaddingValues(horizontal = 20.dp, vertical = 12.dp),
            modifier = modifier.heightIn(min = 48.dp),
        ) {
            if (icon != null) {
                Icon(
                    imageVector = icon,
                    contentDescription = null,
                    modifier = Modifier.size(18.dp),
                )
                Spacer(Modifier.width(8.dp))
            }
            if (label != null) {
                Text(
                    text = label,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        }
    }
}

@Composable
fun LiquidGlassSwitch(
    checked: Boolean,
    onCheckedChange: ((Boolean) -> Unit)?,
    modifier: Modifier = Modifier,
) {
    Switch(
        checked = checked,
        onCheckedChange = onCheckedChange,
        modifier = modifier,
    )
}

@Composable
fun LiquidGlassSlider(
    value: Float,
    onValueChange: (Float) -> Unit,
    modifier: Modifier = Modifier,
    activeColor: Color = MaterialTheme.colorScheme.primary,
) {
    Slider(
        value = value.coerceIn(0f, 1f),
        onValueChange = onValueChange,
        colors = SliderDefaults.colors(
            thumbColor = activeColor,
            activeTrackColor = activeColor,
            inactiveTrackColor = MaterialTheme.colorScheme.surfaceContainerHighest,
        ),
        modifier = modifier.fillMaxWidth(),
    )
}

@Composable
fun CelestialHorizonArc(
    progress: Float,
    accentColor: Color,
    secondaryColor: Color,
    modifier: Modifier = Modifier,
    strokeWidth: Dp = 3.dp,
    compact: Boolean = false,
) {
    val ufuq = LocalUfuqColors.current
    val clampedProgress = progress.coerceIn(0.02f, 0.98f)
    val borderColor = ufuq.glassBorder
    val trackColor = ufuq.track

    Spacer(
        modifier = modifier.drawWithCache {
            val w = size.width
            val h = size.height
            val padX = if (compact) 8.dp.toPx() else 14.dp.toPx()
            val baselineY = h * 0.84f
            val peakY = h * 0.14f
            val startX = padX
            val endX = w - padX
            val controlX = w * 0.5f
            val controlY = peakY - (baselineY - peakY) * 0.65f
            val baselineStroke = 1.dp.toPx()
            val arcStroke = Stroke(width = strokeWidth.toPx(), cap = StrokeCap.Round)

            val fullArc = Path().apply {
                moveTo(startX, baselineY)
                quadraticTo(controlX, controlY, endX, baselineY)
            }

            val steps = 32
            val progressPath = Path()
            var orbX = startX
            var orbY = baselineY
            for (i in 0..steps) {
                val t = (i.toFloat() / steps) * clampedProgress
                val inv = 1f - t
                val px = inv * inv * startX + 2f * inv * t * controlX + t * t * endX
                val py = inv * inv * baselineY + 2f * inv * t * controlY + t * t * baselineY
                if (i == 0) progressPath.moveTo(px, py) else progressPath.lineTo(px, py)
                if (i == steps) {
                    orbX = px
                    orbY = py
                }
            }

            val progressBrush = Brush.horizontalGradient(listOf(secondaryColor, accentColor))
            val orbRadius = if (compact) 4.dp.toPx() else 5.dp.toPx()
            val orbCenter = Offset(orbX, orbY)

            onDrawBehind {
                drawLine(
                    color = borderColor,
                    start = Offset(padX, baselineY),
                    end = Offset(w - padX, baselineY),
                    strokeWidth = baselineStroke,
                )
                drawPath(
                    path = fullArc,
                    color = trackColor,
                    style = arcStroke,
                )
                drawPath(
                    path = progressPath,
                    brush = progressBrush,
                    style = arcStroke,
                )
                drawCircle(
                    color = accentColor,
                    radius = orbRadius,
                    center = orbCenter,
                )
            }
        },
    )
}

@Composable
fun UfuqTransferCard(
    accentColor: Color,
    modifier: Modifier = Modifier,
    content: @Composable BoxScope.() -> Unit,
) {
    val scheme = MaterialTheme.colorScheme
    val cornerRadius = 20.dp
    val dashEffect = remember { PathEffect.dashPathEffect(floatArrayOf(14f, 10f), 0f) }

    Box(
        modifier = modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(cornerRadius))
            .background(scheme.surfaceContainerLow),
    ) {
        Canvas(modifier = Modifier.matchParentSize()) {
            val strokePx = 1.5.dp.toPx()
            val inset = strokePx / 2f
            drawRoundRect(
                color = accentColor.copy(alpha = 0.45f),
                topLeft = Offset(inset, inset),
                size = Size(size.width - strokePx, size.height - strokePx),
                cornerRadius = CornerRadius(cornerRadius.toPx(), cornerRadius.toPx()),
                style = Stroke(width = strokePx, pathEffect = dashEffect),
            )
        }
        Box(
            modifier = Modifier
                .fillMaxWidth()
                .padding(18.dp),
            content = content,
        )
    }
}
