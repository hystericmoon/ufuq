package app.ufuq.android.ui.components

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.animateContentSize
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.spring
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.CheckCircle
import androidx.compose.material.icons.rounded.FileDownload
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import app.ufuq.android.ui.theme.LocalUfuqColors

enum class WelcomePillMode(val label: String) {
    AGENT("Agent"),
    BEAM("Beam"),
    MEDIA("Media"),
}

/**
 * Interactive Dynamic Island preview shown at the top of Welcome onboarding ("Show, don't tell").
 * Tapping the mode pills morphs the live capsule between coding agent, File Beam, and Now Playing.
 */
@Composable
fun LiveIslandStageHero(
    modifier: Modifier = Modifier,
) {
    val scheme = MaterialTheme.colorScheme
    val ufuq = LocalUfuqColors.current
    var mode by remember { mutableStateOf(WelcomePillMode.AGENT) }

    val (icon, title, subtitle, badge, dotColor) = when (mode) {
        WelcomePillMode.AGENT -> HeroPillSpec(
            icon = Icons.Rounded.AutoAwesome,
            title = "Claude needs input",
            subtitle = "Refactor sync · Tap to open",
            badge = "Mac mini",
            dotColor = ufuq.warning,
        )
        WelcomePillMode.BEAM -> HeroPillSpec(
            icon = Icons.Rounded.FileDownload,
            title = "design-v2.fig beamed",
            subtitle = "2.4 MB · Ready in Desk",
            badge = "Windows PC",
            dotColor = scheme.primary,
        )
        WelcomePillMode.MEDIA -> HeroPillSpec(
            icon = Icons.Rounded.MusicNote,
            title = "Midnight City · M83",
            subtitle = "Controlling desktop audio",
            badge = "Now Playing",
            dotColor = scheme.tertiary,
        )
    }

    val animatedDot by animateColorAsState(targetValue = dotColor, label = "island_hero_dot")

    Column(
        modifier = modifier.fillMaxWidth(),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        // Live Dynamic Island pill mockup (dark monolith housing matching the real overlay)
        Surface(
            shape = RoundedCornerShape(999.dp),
            color = Color(0xFF0B0B0F),
            border = BorderStroke(1.dp, scheme.primary.copy(alpha = 0.45f)),
            shadowElevation = 8.dp,
            modifier = Modifier
                .fillMaxWidth()
                .animateContentSize(
                    animationSpec = spring(
                        dampingRatio = Spring.DampingRatioMediumBouncy,
                        stiffness = Spring.StiffnessMediumLow,
                    ),
                )
                .testTag("welcome_live_island_pill"),
        ) {
            AnimatedContent(
                targetState = mode,
                transitionSpec = { fadeIn() togetherWith fadeOut() },
                label = "welcome_pill_content",
            ) { currentMode ->
                val spec = when (currentMode) {
                    WelcomePillMode.AGENT -> HeroPillSpec(Icons.Rounded.AutoAwesome, "Claude needs input", "Refactor sync · Tap to open", "Mac mini", ufuq.warning)
                    WelcomePillMode.BEAM -> HeroPillSpec(Icons.Rounded.FileDownload, "design-v2.fig beamed", "2.4 MB · Ready in Desk", "Windows PC", scheme.primary)
                    WelcomePillMode.MEDIA -> HeroPillSpec(Icons.Rounded.MusicNote, "Midnight City · M83", "Controlling desktop audio", "Now Playing", scheme.tertiary)
                }
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 14.dp, vertical = 12.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    Box(
                        modifier = Modifier
                            .size(30.dp)
                            .clip(CircleShape)
                            .background(animatedDot.copy(alpha = 0.18f)),
                        contentAlignment = Alignment.Center,
                    ) {
                        Icon(
                            imageVector = spec.icon,
                            contentDescription = null,
                            tint = animatedDot,
                            modifier = Modifier.size(16.dp),
                        )
                    }
                    Column(modifier = Modifier.weight(1f)) {
                        Text(
                            text = spec.title,
                            style = MaterialTheme.typography.labelLarge,
                            color = Color(0xFFF5F5F7),
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                        Text(
                            text = spec.subtitle,
                            style = MaterialTheme.typography.bodySmall,
                            color = Color(0xFFA1A1AA),
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                    }
                    Surface(
                        shape = RoundedCornerShape(999.dp),
                        color = scheme.primary.copy(alpha = 0.18f),
                    ) {
                        Text(
                            text = spec.badge,
                            style = MaterialTheme.typography.labelSmall,
                            color = scheme.primary,
                            maxLines = 1,
                            modifier = Modifier.padding(horizontal = 9.dp, vertical = 4.dp),
                        )
                    }
                }
            }
        }

        // Interactive mode selector pills
        Row(
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            WelcomePillMode.entries.forEach { option ->
                val selected = mode == option
                Surface(
                    onClick = { mode = option },
                    shape = RoundedCornerShape(999.dp),
                    color = if (selected) scheme.primaryContainer else scheme.surfaceContainerHigh,
                    border = if (selected) BorderStroke(1.dp, scheme.primary.copy(alpha = 0.45f)) else null,
                    modifier = Modifier
                        .heightIn(min = 36.dp)
                        .testTag("welcome_pill_chip_${option.name.lowercase()}"),
                ) {
                    Box(
                        modifier = Modifier.padding(horizontal = 14.dp, vertical = 7.dp),
                        contentAlignment = Alignment.Center,
                    ) {
                        Text(
                            text = option.label,
                            style = MaterialTheme.typography.labelMedium,
                            color = if (selected) scheme.onPrimaryContainer else scheme.onSurfaceVariant,
                        )
                    }
                }
            }
        }
    }
}

private data class HeroPillSpec(
    val icon: ImageVector,
    val title: String,
    val subtitle: String,
    val badge: String,
    val dotColor: Color,
)

/**
 * Unified Material 3 scaffold for permission rationale & onboarding explain screens.
 * Pairs a visual demonstration hero with scannable privacy bullets and an anchored action dock.
 */
@Composable
fun OnboardingExplainScaffold(
    title: String,
    lead: String,
    bullets: List<String>,
    primaryLabel: String,
    secondaryLabel: String,
    onPrimary: () -> Unit,
    onSecondary: () -> Unit,
    modifier: Modifier = Modifier,
    hero: @Composable ColumnScope.() -> Unit,
) {
    val scheme = MaterialTheme.colorScheme
    Column(
        modifier = modifier
            .fillMaxSize()
            .background(
                Brush.verticalGradient(
                    colors = listOf(
                        scheme.primaryContainer.copy(alpha = 0.22f),
                        scheme.surface,
                        scheme.surface,
                    ),
                ),
            )
            .statusBarsPadding()
            .navigationBarsPadding(),
    ) {
        Column(
            modifier = Modifier
                .weight(1f)
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 24.dp, vertical = 20.dp),
            verticalArrangement = Arrangement.spacedBy(20.dp),
        ) {
            Surface(
                shape = RoundedCornerShape(24.dp),
                color = scheme.surfaceContainerLow,
                border = BorderStroke(1.dp, scheme.outlineVariant.copy(alpha = 0.65f)),
                modifier = Modifier.fillMaxWidth(),
            ) {
                Column(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(18.dp),
                    horizontalAlignment = Alignment.CenterHorizontally,
                    verticalArrangement = Arrangement.spacedBy(12.dp),
                    content = hero,
                )
            }

            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(
                    text = title,
                    style = MaterialTheme.typography.headlineMedium,
                    fontWeight = FontWeight.SemiBold,
                    color = scheme.onSurface,
                    modifier = Modifier.semantics { heading() },
                )
                Text(
                    text = lead,
                    style = MaterialTheme.typography.bodyLarge,
                    color = scheme.onSurfaceVariant,
                )
            }

            if (bullets.isNotEmpty()) {
                Surface(
                    shape = RoundedCornerShape(20.dp),
                    color = scheme.surfaceContainerLow,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(
                        modifier = Modifier.padding(16.dp),
                        verticalArrangement = Arrangement.spacedBy(12.dp),
                    ) {
                        bullets.forEach { bullet ->
                            Row(
                                verticalAlignment = Alignment.Top,
                                horizontalArrangement = Arrangement.spacedBy(10.dp),
                            ) {
                                Icon(
                                    imageVector = Icons.Rounded.CheckCircle,
                                    contentDescription = null,
                                    tint = scheme.primary,
                                    modifier = Modifier.padding(top = 2.dp).size(18.dp),
                                )
                                Text(
                                    text = bullet,
                                    style = MaterialTheme.typography.bodyMedium,
                                    color = scheme.onSurface,
                                )
                            }
                        }
                    }
                }
            }
        }

        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 24.dp, vertical = 16.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Button(
                onClick = onPrimary,
                shape = RoundedCornerShape(999.dp),
                modifier = Modifier
                    .fillMaxWidth()
                    .heightIn(min = 50.dp),
            ) {
                Text(primaryLabel, style = MaterialTheme.typography.labelLarge)
            }
            TextButton(
                onClick = onSecondary,
                shape = RoundedCornerShape(999.dp),
                colors = ButtonDefaults.textButtonColors(contentColor = scheme.onSurfaceVariant),
                modifier = Modifier
                    .fillMaxWidth()
                    .heightIn(min = 48.dp),
            ) {
                Text(secondaryLabel, style = MaterialTheme.typography.labelLarge)
            }
        }
    }
}
